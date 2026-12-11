import { useEffect, useMemo, useRef, useState } from "react";
import * as XLSX from "xlsx";
import api from "./api";

const normalize = (value) => String(value ?? "").trim().normalize("NFD")
  .replace(/[\u0300-\u036f]/g, "").replace(/[đĐ]/g, "d").toLowerCase()
  .replace(/[^a-z0-9]/g, "");
const valueText = (value) => String(value ?? "").trim();
const fieldAliases = {
  stt: ["stt", "sothutu"],
  name: ["hovaten", "hoten", "ten"],
  gender: ["gioitinh"],
  birthDate: ["ngaythangnamsinh", "ngaysinh"],
  citizenId: ["socancuoc", "cccd", "socccd", "socancuoccongdan", "cancuoc"],
  address: ["diachi"],
  note: ["ghichu"],
};
const headers = ["STT", "Họ và tên", "Giới tính", "Ngày tháng năm sinh", "Số căn cước", "Địa chỉ", "Ghi chú"];

function displayed(cell) {
  if (!cell || cell.v == null) return "";
  return valueText(cell.w ?? cell.v);
}

function OutOfAreaProcessingPage({ initialTab = "import", hideTabs = false }) {
  const inputRef = useRef(null);
  const [tab, setTab] = useState(initialTab);
  const [rows, setRows] = useState([]);
  const [previewRows, setPreviewRows] = useState([]);
  const [fileName, setFileName] = useState("");
  const [message, setMessage] = useState("");
  const [processing, setProcessing] = useState(false);
  const [saving, setSaving] = useState(false);
  const [loading, setLoading] = useState(true);

  const loadRows = async () => {
    try {
      const { data } = await api.get("/OutOfArea", { params: { listType: "outOfArea" } });
      setRows((data || []).map((row) => ({
        id: row.id, excelLine: row.id, stt: row.stt, name: row.hoTen, gender: row.gioiTinh,
        birthDate: row.ngaySinh, citizenId: row.cccd, address: row.diaChi, note: row.ghiChu,
        healthAddress: row.diaChiKhamSucKhoe, sourceFileName: row.sourceFileName,
      })));
    } catch (error) {
      setMessage(error.response?.data?.message || "Không tải được danh sách ngoài địa bàn đã lưu.");
    } finally { setLoading(false); }
  };

  useEffect(() => {
    let cancelled = false;
    api.get("/OutOfArea", { params: { listType: "outOfArea" } }).then(({ data }) => {
      if (!cancelled) setRows((data || []).map((row) => ({
        id: row.id, excelLine: row.id, stt: row.stt, name: row.hoTen, gender: row.gioiTinh,
        birthDate: row.ngaySinh, citizenId: row.cccd, address: row.diaChi, note: row.ghiChu,
        healthAddress: row.diaChiKhamSucKhoe, sourceFileName: row.sourceFileName,
      })));
    }).catch((error) => {
      if (!cancelled) setMessage(error.response?.data?.message || "Không tải được danh sách ngoài địa bàn đã lưu.");
    }).finally(() => { if (!cancelled) setLoading(false); });
    return () => { cancelled = true; };
  }, []);

  const counts = useMemo(() => ({
    total: rows.length,
    matched: rows.filter((row) => row.healthAddress).length,
  }), [rows]);

  const importFile = async (event) => {
    const file = event.target.files?.[0];
    if (!file) return;
    setMessage(""); setPreviewRows([]); setFileName(file.name);
    try {
      const workbook = XLSX.read(await file.arrayBuffer(), { type: "array", cellDates: false });
      const sheet = workbook.Sheets[workbook.SheetNames[0]];
      if (!sheet) throw new Error("File Excel không có sheet dữ liệu.");
      const matrix = XLSX.utils.sheet_to_json(sheet, { header: 1, defval: "", raw: true, blankrows: true });
      const headerIndex = matrix.findIndex((line) => {
        const names = line.map(normalize);
        return names.some((name) => fieldAliases.citizenId.includes(name))
          && names.some((name) => fieldAliases.name.includes(name));
      });
      if (headerIndex < 0) throw new Error("Không tìm thấy hàng tiêu đề có Họ và tên cùng Số căn cước/CCCD.");
      const headerCells = matrix[headerIndex];
      const indexByField = Object.fromEntries(Object.entries(fieldAliases).map(([key, aliases]) => [
        key, headerCells.findIndex((cell) => aliases.includes(normalize(cell))),
      ]));
      if (indexByField.citizenId < 0 || indexByField.name < 0) throw new Error("File cần có cột Họ và tên và Số căn cước/CCCD.");
      const data = matrix.slice(headerIndex + 1).map((_, offset) => {
        const get = (key) => {
          const col = indexByField[key];
          return col < 0 ? "" : displayed(sheet[XLSX.utils.encode_cell({ r: headerIndex + offset + 1, c: col })]);
        };
        return { excelLine: headerIndex + offset + 2, stt: get("stt"), name: get("name"), gender: get("gender"), birthDate: get("birthDate"), citizenId: get("citizenId"), address: get("address"), note: get("note") };
      }).filter((row) => Object.values(row).some((value) => value && value !== row.excelLine));
      if (!data.length) throw new Error("Không tìm thấy dữ liệu bên dưới hàng tiêu đề.");
      setPreviewRows(data);
      setMessage(`Đã đọc ${data.length} dòng. Bấm “Lưu vào DB” để lưu danh sách trước khi xử lý.`);
    } catch (error) {
      setFileName("");
      setMessage(error.message || "Không đọc được file Excel.");
    }
  };

  const saveImport = async () => {
    if (!previewRows.length) return;
    setSaving(true); setMessage("");
    try {
      const payload = previewRows.map((row) => ({
        stt: row.stt, hoTen: row.name, gioiTinh: row.gender, ngaySinh: row.birthDate,
        cccd: row.citizenId, diaChi: row.address, ghiChu: row.note, sourceFileName: fileName,
      }));
      const { data } = await api.post("/OutOfArea/import", payload);
      await loadRows();
      setPreviewRows([]); setFileName("");
      if (inputRef.current) inputRef.current.value = "";
      setMessage(`${data.message} Đã lưu ${data.savedCount} dòng.`);
    } catch (error) {
      setMessage(error.response?.data?.message || "Không lưu được danh sách vào DB.");
    } finally { setSaving(false); }
  };

  const processRows = async () => {
    if (!rows.length) { setMessage("Vui lòng import file Excel trước."); setTab("import"); return; }
    setProcessing(true); setMessage("");
    try {
      const { data } = await api.post("/OutOfArea/process");
      await loadRows();
      setMessage(`${data.message} Đã xử lý ${data.total} dòng, có địa chỉ khám sức khỏe ${data.matched} dòng.`);
    } catch (error) {
      setMessage(error.response?.data?.message || "Không tải được dữ liệu khám sức khỏe để đối chiếu.");
    } finally { setProcessing(false); }
  };

  const exportExcel = () => {
    if (!rows.length) return;
    const data = [ [...headers, "Địa chỉ khám sức khỏe"], ...rows.map((row, index) => [
      row.stt || index + 1, row.name, row.gender, row.birthDate, row.citizenId, row.address, row.note, row.healthAddress,
    ]) ];
    const sheet = XLSX.utils.aoa_to_sheet(data);
    sheet["!cols"] = [ { wch: 8 }, { wch: 28 }, { wch: 14 }, { wch: 22 }, { wch: 22 }, { wch: 38 }, { wch: 28 }, { wch: 42 } ];
    sheet["!autofilter"] = { ref: `A1:H${data.length}` };
    const workbook = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(workbook, sheet, "Ngoai dia ban");
    XLSX.writeFile(workbook, `DS_ngoai_dia_ban_${new Date().toISOString().slice(0, 10)}.xlsx`);
  };

  return <div className="container-fluid px-0">
    <div className="card shadow-sm">
      {!hideTabs && <div className="card-header bg-white d-flex gap-2">
        {[ ["import", "Import"], ["process", "Xử lý"] ].map(([key, label]) => <button key={key} className={`btn ${tab === key ? "btn-primary" : "btn-outline-primary"}`} onClick={() => { setTab(key); setMessage(""); }}>{label}</button>)}
      </div>}
      <div className="card-body">
        {tab === "import" ? <>
          <h5 className="fw-bold text-primary">Import danh sách ngoài địa bàn</h5>
          <p className="text-muted">Chọn file Excel có các cột STT, Họ và tên, Giới tính, Ngày tháng năm sinh, Số căn cước, Địa chỉ, Ghi chú. Hệ thống tự dò hàng tiêu đề trong sheet đầu tiên.</p>
          <div className="d-flex align-items-center gap-2 flex-wrap">
            <input ref={inputRef} className="form-control" style={{ maxWidth: 460 }} type="file" accept=".xlsx,.xls" onChange={importFile} />
            {fileName && <span className="small text-muted">{fileName}</span>}
            <button className="btn btn-primary" onClick={saveImport} disabled={saving || !previewRows.length}>{saving ? "Đang lưu..." : "Lưu vào DB"}</button>
          </div>
        </> : <>
          <div className="d-flex justify-content-between align-items-start gap-3 flex-wrap">
            <div><h5 className="fw-bold text-primary">Đối chiếu địa chỉ khám sức khỏe</h5><p className="text-muted mb-2">Đối chiếu theo CCCD với dữ liệu Khám sức khỏe; địa chỉ được thêm vào cột mới trong file xuất.</p></div>
            <div className="d-flex gap-2"><button className="btn btn-primary" onClick={processRows} disabled={processing || !rows.length}>{processing ? "Đang xử lý..." : "Đối chiếu CCCD"}</button><button className="btn btn-success" onClick={exportExcel} disabled={!rows.length}>Xuất Excel</button></div>
          </div>
          <div className="alert alert-light border mb-0">Tổng danh sách đã lưu: <b>{counts.total}</b> dòng · Có địa chỉ KSK: <b>{counts.matched}</b> · Chưa có địa chỉ: <b>{counts.total - counts.matched}</b></div>
        </>}
        {message && <div className="alert alert-info mt-3 mb-0" style={{ whiteSpace: "pre-line" }}>{message}</div>}
      </div>
    </div>
    {previewRows.length > 0 && <div className="card shadow-sm mt-3"><div className="card-header bg-white fw-bold">Xem trước trước khi lưu ({previewRows.length} dòng)</div><div className="table-responsive"><table className="table table-bordered table-hover align-middle mb-0"><thead className="table-secondary"><tr>{headers.map((header) => <th key={header}>{header}</th>)}</tr></thead><tbody>{previewRows.slice(0, 20).map((row, index) => <tr key={`${row.excelLine}-${index}`}><td>{row.stt || index + 1}</td><td>{row.name}</td><td>{row.gender}</td><td>{row.birthDate}</td><td className="font-monospace">{row.citizenId}</td><td>{row.address}</td><td>{row.note}</td></tr>)}</tbody></table></div>{previewRows.length > 20 && <div className="card-footer small text-muted">Đang hiển thị 20 dòng đầu tiên.</div>}</div>}
    <div className="card shadow-sm mt-3"><div className="card-header bg-white fw-bold">Danh sách ngoài địa bàn đã lưu trong DB ({rows.length} dòng)</div><div className="table-responsive"><table className="table table-bordered table-hover align-middle mb-0"><thead className="table-secondary"><tr>{headers.map((header) => <th key={header}>{header}</th>)}{tab === "process" && <th>Địa chỉ khám sức khỏe</th>}</tr></thead><tbody>{rows.map((row, index) => <tr key={row.id || index}><td>{row.stt || index + 1}</td><td>{row.name}</td><td>{row.gender}</td><td>{row.birthDate}</td><td className="font-monospace">{row.citizenId}</td><td>{row.address}</td><td>{row.note}</td>{tab === "process" && <td>{row.healthAddress || <span className="text-muted">Chưa có kết quả</span>}</td>}</tr>)}{!rows.length && <tr><td colSpan={tab === "process" ? 8 : 7} className="text-center text-muted py-4">{loading ? "Đang tải danh sách..." : "Chưa có dữ liệu đã lưu trong DB."}</td></tr>}</tbody></table></div></div>
  </div>;
}

export default OutOfAreaProcessingPage;
