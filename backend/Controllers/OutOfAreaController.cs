using backend.Data;
using backend.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace backend.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/[controller]")]
    public class OutOfAreaController(AppDbContext context) : ControllerBase
    {
        [HttpGet]
        public async Task<IActionResult> GetAll(string? listType)
        {
            var query = context.OutOfAreaRecords.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(listType)) query = query.Where(x => x.ListType == listType);
            return Ok(await query.OrderBy(x => x.Id).ToListAsync());
        }

        [HttpPost("import")]
        public async Task<IActionResult> Import([FromBody] List<OutOfAreaRecord>? rows)
        {
            if (rows == null || rows.Count == 0)
                return BadRequest(new { message = "Không có dữ liệu ngoài địa bàn để lưu." });

            foreach (var row in rows)
            {
                row.Id = 0;
                row.ListType = string.IsNullOrWhiteSpace(row.ListType) ? "outOfArea" : row.ListType.Trim();
                row.Stt = (row.Stt ?? "").Trim();
                row.NgayKham = (row.NgayKham ?? "").Trim();
                row.HoTen = (row.HoTen ?? "").Trim();
                row.GioiTinh = (row.GioiTinh ?? "").Trim();
                row.NgaySinh = (row.NgaySinh ?? "").Trim();
                row.NamSinh = (row.NamSinh ?? "").Trim();
                row.Cccd = (row.Cccd ?? "").Trim();
                row.DiaChi = (row.DiaChi ?? "").Trim();
                row.ThanhTien = (row.ThanhTien ?? "").Trim();
                row.GhiChu = (row.GhiChu ?? "").Trim();
                row.NgayVao = (row.NgayVao ?? "").Trim();
                row.DiaChiKhamSucKhoe = "";
                row.SourceFileName = (row.SourceFileName ?? "").Trim();
                row.ImportedAt = DateTime.UtcNow;
            }
            await context.OutOfAreaRecords.AddRangeAsync(rows);
            await context.SaveChangesAsync();
            return Ok(new { message = "Đã lưu danh sách ngoài địa bàn vào cơ sở dữ liệu.", savedCount = rows.Count });
        }

        [HttpPost("process")]
        public async Task<IActionResult> Process()
        {
            var rows = await context.OutOfAreaRecords.Where(x => x.ListType == "outOfArea").ToListAsync();
            if (rows.Count == 0)
                return BadRequest(new { message = "Chưa có danh sách ngoài địa bàn để xử lý." });

            static string NormalizeCode(string? value) => new string((value ?? "").Where(char.IsDigit).ToArray());
            var codes = rows.Select(x => NormalizeCode(x.Cccd)).Where(x => x.Length > 0).ToHashSet();
            var customers = await context.Customers.AsNoTracking()
                .Where(x => x.Code != "")
                .OrderByDescending(x => x.ExaminationDate).ThenByDescending(x => x.Id)
                .Select(x => new { x.Code, x.Address }).ToListAsync();
            var addressByCode = new Dictionary<string, string>();
            foreach (var customer in customers)
            {
                var code = NormalizeCode(customer.Code);
                if (codes.Contains(code) && code.Length > 0 && !addressByCode.ContainsKey(code))
                    addressByCode[code] = customer.Address;
            }

            var matched = 0;
            foreach (var row in rows)
            {
                addressByCode.TryGetValue(NormalizeCode(row.Cccd), out var address);
                row.DiaChiKhamSucKhoe = address ?? "";
                if (!string.IsNullOrWhiteSpace(row.DiaChiKhamSucKhoe)) matched++;
            }
            await context.SaveChangesAsync();
            return Ok(new { message = "Đã đối chiếu CCCD với dữ liệu khám sức khỏe.", total = rows.Count, matched });
        }

        [HttpPost("process-company-cccd")]
        public async Task<IActionResult> ProcessCompanyCccd()
        {
            var companyRows = await context.OutOfAreaRecords
                .Where(x => x.ListType == "companyWorkers").ToListAsync();
            if (companyRows.Count == 0)
                return BadRequest(new { message = "Chưa có danh sách doanh nghiệp để xử lý." });

            var ttkvRows = await context.OutOfAreaRecords.AsNoTracking()
                .Where(x => x.ListType == "ttytKvTc").OrderBy(x => x.Id)
                .Select(x => new { x.HoTen, x.NamSinh, x.Cccd, x.NgayVao }).ToListAsync();
            if (ttkvRows.Count == 0)
                return BadRequest(new { message = "Chưa import danh sách TTYTKV để đối chiếu." });

            static string NormalizeName(string? value)
            {
                var decomposed = (value ?? "").Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
                var builder = new StringBuilder();
                foreach (var character in decomposed)
                    if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                        builder.Append(character);
                return new string(builder.ToString().Replace('đ', 'd').Where(character => !char.IsWhiteSpace(character)).ToArray());
            }

            static string Year(string? value)
            {
                var match = Regex.Match(value ?? "", @"(?<!\d)(?:19|20)\d{2}(?!\d)");
                return match.Success ? match.Value : "";
            }

            static string Key(string? name, string? dateOrYear)
            {
                var normalizedName = NormalizeName(name);
                var year = Year(dateOrYear);
                return normalizedName.Length > 0 && year.Length > 0 ? $"{normalizedName}|{year}" : "";
            }

            static string ExaminationDay(string? value)
            {
                var match = Regex.Match(value ?? "", @"(?<!\d)(\d{1,2})[/-](\d{1,2})[/-](\d{4})(?!\d)");
                return match.Success
                    ? $"{int.Parse(match.Groups[1].Value):D2}/{int.Parse(match.Groups[2].Value):D2}/{match.Groups[3].Value}"
                    : "";
            }

            static string NormalizeCode(string? value) => new((value ?? "").Where(char.IsDigit).ToArray());
            var candidates = new Dictionary<string, List<(string Code, string ExaminationDate)>>();
            foreach (var source in ttkvRows)
            {
                var key = Key(source.HoTen, source.NamSinh);
                var code = NormalizeCode(source.Cccd);
                if (key.Length == 0 || code.Length == 0) continue;
                if (!candidates.TryGetValue(key, out var matches)) candidates[key] = matches = [];
                matches.Add((code, ExaminationDay(source.NgayVao)));
            }

            var matched = 0;
            var ambiguous = 0;
            foreach (var row in companyRows)
            {
                var key = Key(row.HoTen, row.NgaySinh);
                var code = "";
                if (key.Length > 0 && candidates.TryGetValue(key, out var matches))
                {
                    var date = ExaminationDay(row.NgayKham);
                    var dateCodes = date.Length == 0
                        ? []
                        : matches.Where(x => x.ExaminationDate == date).Select(x => x.Code).Distinct().ToArray();
                    var allCodes = matches.Select(x => x.Code).Distinct().ToArray();
                    if (dateCodes.Length == 1) code = dateCodes[0];
                    else if (dateCodes.Length > 1)
                    {
                        code = string.Join(" hoặc ", dateCodes);
                        ambiguous++;
                    }
                    else if (allCodes.Length == 1) code = allCodes[0];
                    else if (allCodes.Length > 1)
                    {
                        code = string.Join(" hoặc ", allCodes);
                        ambiguous++;
                    }
                }
                row.Cccd = code;
                if (code.Length > 0) matched++;
            }

            await context.SaveChangesAsync();
            return Ok(new { message = "Đã đối chiếu họ tên và năm sinh; ưu tiên ngày khám để phân biệt trường hợp trùng.", total = companyRows.Count, matched, ambiguous });
        }

        [HttpDelete("all")]
        public async Task<IActionResult> DeleteAll()
        {
            var count = await context.OutOfAreaRecords.ExecuteDeleteAsync();
            return Ok(new { message = "Đã xóa danh sách ngoài địa bàn.", count });
        }
    }
}
