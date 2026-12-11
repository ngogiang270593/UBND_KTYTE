namespace backend.Models
{
    public class OutOfAreaRecord
    {
        public int Id { get; set; }
        public string ListType { get; set; } = "outOfArea";
        public string Stt { get; set; } = "";
        public string NgayKham { get; set; } = "";
        public string HoTen { get; set; } = "";
        public string GioiTinh { get; set; } = "";
        public string NgaySinh { get; set; } = "";
        public string NamSinh { get; set; } = "";
        public string Cccd { get; set; } = "";
        public string DiaChi { get; set; } = "";
        public string ThanhTien { get; set; } = "";
        public string GhiChu { get; set; } = "";
        public string NgayVao { get; set; } = "";
        public string DiaChiKhamSucKhoe { get; set; } = "";
        public string SourceFileName { get; set; } = "";
        public DateTime ImportedAt { get; set; } = DateTime.UtcNow;
    }
}
