import { useEffect, useMemo, useRef, useState } from "react";
import * as XLSX from "xlsx";
import api from "./api";

const PAGE_SIZE = 50;
const textValue = (value) => String(value ?? "").trim();
const pad2 = (value) => String(value).padStart(2, "0");

function dateText(value, date1904 = false) {
  if (typeof value === "number" && Number.isFinite(value)) {
    const parsed = XLSX.SSF.parse_date_code(value, { date1904 });
    return parsed ? `${pad2(parsed.d)}/${pad2(parsed.m)}/${parsed.y}` : textValue(value);
  }
  const text = textValue(value);
  const match = text.match(/^(\d{1,2})[/-](\d{1,2})[/-](\d{2,4})(.*)$/);
  if (!match) return text;
  let first = Number(match[1]);
  let second = Number(match[2]);
  let day = first;
  let month = second;
  if (first <= 12 && second > 12) { month = first; day = second; }
  let year = Number(match[3]);
  if (year < 100) year += year >= 50 ? 1900 : 2000;
  const suffix = match[4].trim();
  return `${pad2(day)}/${pad2(month)}/${year}${suffix ? ` ${suffix}` : ""}`;
}
const IMPORTS = {
  workers: {
    label: "Danh sách công ty, doanh nghiệp",
    listType: "companyWorkers",
    startRow: 6,
    endRow: 73,
    headers: ["STT", "Ngày khám", "Họ và tên", "CCCD", "Giới tính", "Ngày tháng năm sinh", "Địa chỉ", "Thành tiền", "Ghi chú"],
  },
  ttkv: {
    label: "Danh sách TTYTKV Tân Châu",
    listType: "ttytKvTc",
    startRow: 2,
    headers: ["STT", "Họ và tên", "Năm sinh", "Giới tính", "CCCD", "Địa chỉ", "Ngày vào"],
  },
};

const displayCell = (cell) => cell?.v == null ? "" : String(cell.w ?? cell.v).trim();

function fromDb(record) {
  return {
    id: record.id,
    stt: record.stt,
    ngayKham: dateText(record.ngayKham),
    hoTen: record.hoTen,
    gioiTinh: record.gioiTinh,
    ngaySinh: dateText(record.ngaySinh),
    namSinh: record.namSinh,
    cccd: record.cccd,
    diaChi: record.diaChi,
    thanhTien: record.thanhTien,
    ghiChu: record.ghiChu,
    ngayVao: dateText(record.ngayVao),
  };
}

function OutOfAreaImportsPage({ embeddedType = null }) {
  const inputRef = useRef(null);
  const [activeTab, setActiveTab] = useState(embeddedType ? `${embeddedType}Import` : "workersImport");
  const [rowsByType, setRowsByType] = useState({ workers: [], ttkv: [] });
  const [previewByType, setPreviewByType] = useState({ workers: [], ttkv: [] });
  const [fileByType, setFileByType] = useState({ workers: "", ttkv: "" });
  const [pageByType, setPageByType] = useState({ workers: 1, ttkv: 1 });
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [processingCccd, setProcessingCccd] = useState(false);
  const [message, setMessage] = useState("");

  const loadList = async (type) => {
    const { data } = await api.get("/OutOfArea", { params: { listType: IMPORTS[type].listType } });
    setRowsByType((current) => ({ ...current, [type]: (data || []).map(fromDb) }));
  };

  useEffect(() => {
    let cancelled = false;
    const types = embeddedType ? [embeddedType] : ["workers", "ttkv"];
    Promise.all(types.map((type) => api.get("/OutOfArea", { params: { listType: IMPORTS[type].listType } }))).then((responses) => {
      if (cancelled) return;
      setRowsByType((current) => types.reduce((next, type, index) => ({ ...next, [type]: (responses[index].data || []).map(fromDb) }), current));
    }).catch((error) => {
      if (!cancelled) setMessage(error.response?.data?.message || "Không tải được danh sách đã lưu trong DB.");
    }).finally(() => { if (!cancelled) setLoading(false); });
    return () => { cancelled = true; };
  }, [embeddedType]);

  const activeType = embeddedType || (activeTab.startsWith("workers") ? "workers" : "ttkv");
  const isImportTab = embeddedType ? true : activeTab.endsWith("Import");
  const showSavedList = Boolean(embeddedType) || !isImportTab;
  const config = IMPORTS[activeType];
  const rows = rowsByType[activeType];
  const preview = previewByType[activeType];
  const pageCount = Math.max(1, Math.ceil(rows.length / PAGE_SIZE));
  const currentPage = Math.min(pageByType[activeType], pageCount);
  const visibleRows = useMemo(() => rows.slice((currentPage - 1) * PAGE_SIZE, currentPage * PAGE_SIZE), [rows, currentPage]);

  const readFile = async (event) => {
    const file = event.target.files?.[0];
    if (!file) return;
    setMessage("");
    setFileByType((current) => ({ ...current, [activeType]: file.name }));
    setPreviewByType((current) => ({ ...current, [activeType]: [] }));
    try {
      const workbook = XLSX.read(await file.arrayBuffer(), { type: "array", cellDates: false });
      const sheet = workbook.Sheets[workbook.SheetNames[0]];
      if (!sheet) throw new Error("File Excel không có sheet dữ liệu.");
      let imported;
      if (activeType === "workers") {
        const date1904 = workbook.Workbook?.WBProps?.date1904 === true || workbook.Workbook?.WBProps?.date1904 === 1;
        imported = Array.from({ length: config.endRow - config.startRow + 1 }, (_, offset) => {
          const rowNumber = config.startRow + offset;
          const get = (column) => displayCell(sheet[XLSX.utils.encode_cell({ r: rowNumber - 1, c: column })]);
          const getDate = (column) => dateText(sheet[XLSX.utils.encode_cell({ r: rowNumber - 1, c: column })]?.v, date1904);
          return {
            excelLine: rowNumber, stt: get(0), ngayKham: getDate(1), hoTen: get(2), gioiTinh: get(3),
            ngaySinh: getDate(4), diaChi: get(5), thanhTien: get(6), ghiChu: get(7),
          };
        }).filter((row) => [row.stt, row.ngayKham, row.hoTen, row.gioiTinh, row.ngaySinh, row.diaChi, row.thanhTien, row.ghiChu].some(Boolean));
        if (!imported.length) throw new Error("Không tìm thấy dữ liệu trong vùng A6:H73 của file.");
      } else {
        const matrix = XLSX.utils.sheet_to_json(sheet, { header: 1, defval: "", raw: false, blankrows: false });
        const headers = matrix[0]?.map((value) => textValue(value).normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLowerCase());
        if (!headers?.some((value) => value.includes("cccd")) || !headers.some((value) => value.includes("ho va ten")))
          throw new Error("File TTYTKV cần có các cột: STT, Họ và tên, Năm sinh, Giới tính, CCCD, Địa chỉ, Ngày vào.");
        imported = matrix.slice(1).map((cells, offset) => ({
          excelLine: offset + config.startRow, stt: textValue(cells[0]), hoTen: textValue(cells[1]),
          namSinh: textValue(cells[2]), gioiTinh: textValue(cells[3]), cccd: textValue(cells[4]),
          diaChi: textValue(cells[5]), ngayVao: textValue(cells[6]),
        })).filter((row) => [row.stt, row.hoTen, row.namSinh, row.gioiTinh, row.cccd, row.diaChi, row.ngayVao].some(Boolean));
        if (!imported.length) throw new Error("Không tìm thấy dữ liệu bên dưới hàng tiêu đề.");
      }
      setPreviewByType((current) => ({ ...current, [activeType]: imported }));
      setMessage(`Đã đọc ${imported.length} dòng từ ${file.name}. Bấm “Lưu vào DB” để hoàn tất import.`);
    } catch (error) {
      setFileByType((current) => ({ ...current, [activeType]: "" }));
      setMessage(error.message || "Không đọc được file Excel.");
    }
  };

  const saveImport = async () => {
    if (!preview.length) return;
    setSaving(true); setMessage("");
    const payload = preview.map((row) => ({
      listType: textValue(config.listType),
      stt: textValue(row.stt),
      ngayKham: textValue(row.ngayKham),
      hoTen: textValue(row.hoTen),
      gioiTinh: textValue(row.gioiTinh),
      ngaySinh: textValue(row.ngaySinh),
      namSinh: textValue(row.namSinh),
      cccd: textValue(row.cccd),
      diaChi: textValue(row.diaChi),
      thanhTien: textValue(row.thanhTien),
      ghiChu: textValue(row.ghiChu),
      ngayVao: textValue(row.ngayVao),
      sourceFileName: textValue(fileByType[activeType]),
    }));
    try {
      const { data } = await api.post("/OutOfArea/import", payload);
      await loadList(activeType);
      setPreviewByType((current) => ({ ...current, [activeType]: [] }));
      setFileByType((current) => ({ ...current, [activeType]: "" }));
      setPageByType((current) => ({ ...current, [activeType]: 1 }));
      if (inputRef.current) inputRef.current.value = "";
      if (!embeddedType) setActiveTab(`${activeType}List`);
      setMessage(`${data.message} Đã lưu ${data.savedCount} dòng.`);
    } catch (error) {
      setMessage(error.response?.data?.message || "Không lưu được danh sách vào DB.");
    } finally { setSaving(false); }
  };

  const processCompanyCccd = async () => {
    setProcessingCccd(true); setMessage("");
    try {
      const { data } = await api.post("/OutOfArea/process-company-cccd");
      await loadList("workers");
      setMessage(`${data.message} Tìm được CCCD: ${data.matched}/${data.total} dòng${data.ambiguous ? ` · Trùng tên/năm sinh, bỏ qua: ${data.ambiguous} dòng` : ""}.`);
    } catch (error) {
      setMessage(error.response?.data?.message || "Không đối chiếu được CCCD từ danh sách TTYTKV.");
    } finally { setProcessingCccd(false); }
  };

  const exportExcel = () => {
    if (!rows.length) return;
    const data = [config.headers, ...rows.map((row) => cellsFor(row).map(textValue))];
    const sheet = XLSX.utils.aoa_to_sheet(data);
    sheet["!cols"] = config.headers.map((header) => ({ wch: Math.max(14, Math.min(36, header.length + 8)) }));
    sheet["!autofilter"] = { ref: `A1:${XLSX.utils.encode_col(config.headers.length - 1)}${data.length}` };
    sheet["!freeze"] = { xSplit: 0, ySplit: 1, topLeftCell: "A2", activePane: "bottomLeft", state: "frozen" };
    const workbook = XLSX.utils.book_new();
    XLSX.utils.book_append_sheet(workbook, sheet, "Danh sach");
    const suffix = activeType === "workers" ? "doanh_nghiep" : "TTYTKV";
    XLSX.writeFile(workbook, `Danh_sach_${suffix}_${new Date().toISOString().slice(0, 10)}.xlsx`);
  };

  const changeTab = (tab) => { setActiveTab(tab); setMessage(""); if (inputRef.current) inputRef.current.value = ""; };
  const cellsFor = (row) => activeType === "workers"
    ? [row.stt, row.ngayKham, row.hoTen, row.cccd, row.gioiTinh, row.ngaySinh, row.diaChi, row.thanhTien, row.ghiChu]
    : [row.stt, row.hoTen, row.namSinh, row.gioiTinh, row.cccd, row.diaChi, row.ngayVao];

  const renderTable = (title, tableRows, showLimit = false) => <div className="card shadow-sm mt-3">
    <div className="card-header bg-white fw-bold">{title}</div>
    <div className="table-responsive"><table className="table table-bordered table-hover align-middle mb-0">
      <thead className="table-secondary"><tr>{config.headers.map((header) => <th key={header}>{header}</th>)}</tr></thead>
      <tbody>{tableRows.map((row, index) => <tr key={row.id || `${row.excelLine}-${index}`}>{cellsFor(row).map((cell, cellIndex) => <td key={cellIndex}>{cell}</td>)}</tr>)}
        {!tableRows.length && <tr><td colSpan={config.headers.length} className="text-center text-muted py-4">{loading ? "Đang tải danh sách..." : "Chưa có dữ liệu."}</td></tr>}
      </tbody>
    </table></div>
    {showLimit && preview.length > 20 && <div className="card-footer small text-muted">Đang hiển thị 20 dòng đầu tiên trên {preview.length} dòng.</div>}
  </div>;

  return <div className="container-fluid px-0">
    <div className="card shadow-sm">{!embeddedType && <div className="card-header bg-white d-flex gap-2 flex-wrap">
      {[
        ["workersImport", "Import doanh nghiệp"],
        ["workersList", "Danh sách doanh nghiệp"],
        ["ttkvImport", "Import TTYTKV"],
        ["ttkvList", "Danh sách TTYTKV"],
      ].map(([tab, label]) => <button key={tab} className={`btn ${activeTab === tab ? "btn-primary" : "btn-outline-primary"}`} onClick={() => changeTab(tab)}>{label}</button>)}
    </div>}<div className="card-body">
      {isImportTab ? <>
      <h5 className="fw-bold text-primary">Import {config.label}</h5>
      <p className="text-muted">{activeType === "workers"
        ? "Đọc đúng vùng A6:H73: STT, Ngày khám, Họ và tên, Giới tính, Ngày tháng năm sinh, Địa chỉ, Thành tiền, Ghi chú."
        : "Đọc sheet đầu tiên theo các cột STT, Họ và tên, Năm sinh, Giới tính, CCCD, Địa chỉ, Ngày vào."}</p>
      <div className="d-flex align-items-center gap-2 flex-wrap">
        <input ref={inputRef} className="form-control" style={{ maxWidth: 460 }} type="file" accept=".xlsx,.xls" onChange={readFile} />
        {fileByType[activeType] && <span className="small text-muted">{fileByType[activeType]}</span>}
        <button className="btn btn-primary" onClick={saveImport} disabled={saving || !preview.length}>{saving ? "Đang lưu..." : "Lưu vào DB"}</button>
        <button className="btn btn-success" onClick={exportExcel} disabled={!rows.length}>Xuất Excel</button>
        {activeType === "workers" && <button className="btn btn-outline-primary" onClick={processCompanyCccd} disabled={processingCccd || !rows.length}>{processingCccd ? "Đang đối chiếu..." : "Đối chiếu CCCD từ TTYTKV"}</button>}
      </div>
      {message && <div className="alert alert-info mt-3 mb-0">{message}</div>}
      <div className="small text-muted mt-3">Đã lưu trong DB: <strong>{rows.length.toLocaleString("vi-VN")}</strong> dòng.</div>
      </> : <>
        <h5 className="fw-bold text-primary">Danh sách {config.label} đã lưu</h5>
        {message && <div className="alert alert-info mb-3">{message}</div>}
        <div className="small text-muted">Tổng số: <strong>{rows.length.toLocaleString("vi-VN")}</strong> dòng.</div>
      </>}
    </div></div>
    {isImportTab && preview.length > 0 && renderTable(`Xem trước (${preview.length} dòng)`, preview.slice(0, 20), true)}
    {showSavedList && renderTable(`Danh sách ${config.label} (${rows.length.toLocaleString("vi-VN")} dòng)`, visibleRows)}
    {showSavedList && rows.length > PAGE_SIZE && <div className="d-flex justify-content-between align-items-center mt-2">
      <span className="small text-muted">Trang {currentPage}/{pageCount} · {rows.length.toLocaleString("vi-VN")} dòng</span>
      <div className="btn-group"><button className="btn btn-sm btn-outline-secondary" onClick={() => setPageByType((current) => ({ ...current, [activeType]: Math.max(1, currentPage - 1) }))} disabled={currentPage <= 1}>Trước</button><button className="btn btn-sm btn-outline-secondary" onClick={() => setPageByType((current) => ({ ...current, [activeType]: Math.min(pageCount, currentPage + 1) }))} disabled={currentPage >= pageCount}>Sau</button></div>
    </div>}
  </div>;
}

export default OutOfAreaImportsPage;
