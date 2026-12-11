import { useState } from "react";
import OutOfAreaImportsPage from "./OutOfAreaImportsPage";
import OutOfAreaProcessingPage from "./OutOfAreaProcessingPage";

const tabs = [
  ["import", "Import"],
  ["process", "Xử lý"],
  ["workers", "Import doanh nghiệp"],
  ["ttkv", "Import TTYTKV"],
];

function OutOfAreaMenuPage() {
  const [activeTab, setActiveTab] = useState("import");

  return <div className="container-fluid px-0">
    <div className="card shadow-sm mb-3">
      <div className="card-header bg-white d-flex gap-2 flex-wrap">
        {tabs.map(([key, label]) => <button key={key}
          className={`btn ${activeTab === key ? "btn-primary" : "btn-outline-primary"}`}
          onClick={() => setActiveTab(key)}>{label}</button>)}
      </div>
    </div>
    {activeTab === "import" && <OutOfAreaProcessingPage key="old-import" initialTab="import" hideTabs />}
    {activeTab === "process" && <OutOfAreaProcessingPage key="old-process" initialTab="process" hideTabs />}
    {activeTab === "workers" && <OutOfAreaImportsPage key="workers" embeddedType="workers" />}
    {activeTab === "ttkv" && <OutOfAreaImportsPage key="ttkv" embeddedType="ttkv" />}
  </div>;
}

export default OutOfAreaMenuPage;
