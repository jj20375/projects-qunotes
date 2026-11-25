# 專案實際損益與稽核日誌內控介面（階段二）設計規格

- 日期：2026-11-24
- 狀態：已確認
- 範圍：專案實際損益（`project_expenses` 成本支出與預估／實際毛利對比）、稽核日誌查詢介面（`/admin/audit-logs` 與防外洩匯出稽核補強）。

## 1. 權限與資料範圍

- **專案實際損益**：沿用既有專案資料範圍（`ProjectAccessService`），並以 `quotes:view_cost` 作為成本與毛利邊界：
  - 查詢損益與支出明細：`projects:read` + `quotes:view_cost`
  - 新增／修改／刪除支出：`projects:update` + `quotes:view_cost` + 專案可寫入（`context.CanWrite`）且專案未結案（`Status != closed`）
- **稽核日誌查詢**：新增權限碼 `company.audit_logs`（scope `company`、上層 `company.manager`、路由 `/admin/audit-logs`、無子功能），預設只授予系統角色 `company-admin`（同步更新 `PermissionCatalog.cs`、`permissions.ts`、`route-manifest.ts`、`docs/permissions-and-data-scope.md`）。查詢時強制鎖定 `CompanyId == scope.CompanyId`，不可跨公司。

## 2. 專案實際損益（預估毛利 vs. 實際毛利）

### 2.1 資料表 `project_expenses`
實作 `ICompanyOwned` + `ISoftDelete`（migration `AddProjectExpenses`）：

| 欄位 | 型別 | 說明 |
|---|---|---|
| `Id` | `CHAR(36)` PK | 支出紀錄唯一識別碼 |
| `CompanyId` | `CHAR(36)` FK | 所屬公司識別碼 |
| `ProjectId` | `CHAR(36)` FK | 所屬專案識別碼（`RESTRICT`） |
| `Category` | `VARCHAR(20)` | 支出類別：`material`（材料採購）／`subcontract`（外包施工）／`travel`（差旅交通）／`other`（其他成本） |
| `ExpenseDate` | `DATE` | 支出發生日期 |
| `VendorName` | `VARCHAR(200)` NULL | 廠商或收款對象名稱 |
| `Description` | `VARCHAR(300)` | 支出項目摘要 |
| `Amount` | `DECIMAL(18,2)` | 未稅金額（`>= 0`） |
| `TaxAmount` | `DECIMAL(18,2)` | 稅額（`>= 0`） |
| `TotalAmount` | `DECIMAL(18,2)` | 含稅合計（後端重算 `Amount + TaxAmount`） |
| `InvoiceNo` | `VARCHAR(50)` NULL | 進項發票或憑證編號 |
| `Note` | `TEXT` NULL | 備註 |
| `IsDeleted` / `DeletedAt` | `TINYINT(1)` / `DATETIME(6)` | 軟刪除欄位 |
| `CreatedBy` / `CreatedAt` / `UpdatedBy` / `UpdatedAt` | 稽核欄位 | 建立與最後更新資訊 |

索引：`(CompanyId, ProjectId, IsDeleted, ExpenseDate)`、`(CompanyId, ExpenseDate)`。

### 2.2 損益公式（`ProjectProfitRules`）
- **預估基準**：優先取專案 `Status == accepted` 的定案報價（`basis = "accepted"`）；若尚未定案則取最新未作廢／未取代報價（`basis = "latest_quote"`）；若無任何報價則預估為 0（`basis = "none"`）。
  - `estimatedRevenue` = 報價 `NetAmount`
  - `estimatedCost` = 報價 `CostTotal ?? 0`
  - `estimatedProfit` = `estimatedRevenue - estimatedCost`
  - `estimatedMarginRate` = `estimatedRevenue > 0 ? round(estimatedProfit / estimatedRevenue * 100, 1) : null`
- **實際基準**：
  - `invoicedRevenue` = 專案未作廢發票 `SalesAmount` 合計；`collectedAmount` = 未作廢發票 `PaidAmount` 合計
  - `actualCost` = 專案未刪除 `project_expenses.Amount` 合計
  - `contractRevenue` = 定案報價未稅額（無定案時以 `invoicedRevenue` 代替）
  - `actualProfit` = `contractRevenue - actualCost`
  - `actualMarginRate` = `contractRevenue > 0 ? round(actualProfit / contractRevenue * 100, 1) : null`
  - `costUtilizationRate` = `estimatedCost > 0 ? round(actualCost / estimatedCost * 100, 1) : null`（`> 100%` 為超支警示 `isOverBudget = true`）
  - `invoicedProfit` = `invoicedRevenue - actualCost`

### 2.3 API 契約
- `GET /api/projects/{projectId}/profit?category=&keyword=&page=&pageSize=`
- `POST /api/projects/{projectId}/expenses`
- `PUT /api/projects/{projectId}/expenses/{expenseId}`
- `DELETE /api/projects/{projectId}/expenses/{expenseId}`

## 3. 稽核日誌查詢與防外洩內控介面

### 3.1 防外洩稽核補強
- 客戶清單匯出（`ClientTransferService.ExportAsync`）：寫入 `entityType = "client"`, `action = "export"`, `after = { count }`。
- 報價單 PDF／Excel 匯出（`QuotesController.ExportPdf` / `ExportExcel`）：寫入 `entityType = "quote"`, `action = "export_pdf"` / `"export_excel"`, `after = { quoteNo, revisionNo }`。

### 3.2 查詢 API
- `GET /api/admin/audit-logs`（`company.audit_logs:read`）：
  - 查詢條件：`riskPreset`（`all`／`export`／`security`／`destructive`）、`entityType`、`action`、`actorUserId`、`fromDate`、`toDate`（台灣時間切日）、`keyword`（IP、動作、JSON 內容）與 `ListQuery` 分頁。
  - 內控快篩定義：
    - `export`：`action` 為 `export`、`export_pdf`、`export_excel`、`download`
    - `security`：`entityType` 為 `role`、`membership`、`user`、`company_setting`，或 `action` 為 `replace_permissions`、`reset_password`、`refresh_token_reuse_detected`、`impersonate`
    - `destructive`：`action` 為 `delete`、`void`、`deactivate`
  - 回傳 `{ total, page, pageSize, items }`，每列含 `id`、`createdAt`、`actorName`、`actorAccount`、`entityType`、`entityId`、`action`、`riskLevel`（`high` / `medium` / `normal`）、`ip`、`beforeJson`、`afterJson`。

### 3.3 前端介面
- 新增頁面 `/admin/audit-logs`（`AuditLogsView.vue`）：頂部內控風險快篩 + 操作人／對象類型／日期區間／關鍵字篩選 + `DataTable`（含 `#expanded` 展開檢視 `BeforeJson`／`AfterJson` 格式化對比）。
