# 老闆戰情與核決升級包（階段一）設計規格

- 日期：2026-11-24
- 狀態：已確認
- 範圍：應收帳款帳齡分析（AR Aging）、年度／季度業績目標達成率（Target vs. Actual）、老闆首頁「待核准報價」快捷工作台（沿用既有 `quotes:approve`，不新增分級簽核層級）。

## 1. 權限與資料範圍

本階段不新增權限目錄項目，全部沿用既有權限與 `ProjectAccessService.VisibleProjects(scope)`：

| 功能 | 權限需求 | 資料範圍 |
|---|---|---|
| 應收帳款帳齡分析與高風險客戶 | `dashboard:read` + `invoices:read`；金額另需 `dashboard:view_amount` | `VisibleProjects` + 部門／負責人篩選 |
| 業績目標設定（公司／部門／業務） | `company.settings:read` / `company.settings:update` | JWT `company_id` 隔離 |
| 業績目標達成率（Dashboard） | `dashboard:read`；金額另需 `dashboard:view_amount` | 依目前篩選與登入者資料範圍自動對應 |
| 待核准報價工作台 | `dashboard:read` + `quotes:update` + `quotes:approve`；毛利與低於成本標示另需 `quotes:view_cost` | `VisibleProjects` + 部門／負責人篩選 |

## 2. 應收帳款「帳齡分析（AR Aging）」與收款風險

### 2.1 分桶規則
以台灣時間今日（`BusinessTime.Today`）與 `project_invoices.DueDate` 計算逾期天數 `overdueDays = DueDate is null ? 0 : Math.Max(0, today.DayNumber - DueDate.Value.DayNumber)`，只計入 `Status = "issued"` 且 `PaymentStatus != "paid"` 的發票：

| 代碼 | 顯示名稱 | 條件 |
|---|---|---|
| `current` | 未到期 | `DueDate == null` 或 `DueDate >= today` |
| `d1_30` | 逾期 1–30 天 | `1 <= overdueDays <= 30` |
| `d31_60` | 逾期 31–60 天 | `31 <= overdueDays <= 60` |
| `d61_90` | 逾期 61–90 天 | `61 <= overdueDays <= 90` |
| `d90_plus` | 逾期 90 天以上 | `overdueDays >= 91` |

### 2.2 API 契約
- `GET /api/dashboard/summary` 的 `receivables` 擴充：
  - `aging`: 5 個區間陣列 `{ key, label, count, amount }`（無 `view_amount` 時 `amount = null`）
  - `topOverdueClients`: 最多 5 筆 `{ clientId, clientName, overdueCount, overdueAmount, maxOverdueDays }`，依 `overdueAmount` 降冪、再依 `maxOverdueDays` 降冪排序（無 `view_amount` 時依 `overdueCount`、`maxOverdueDays` 排序，`overdueAmount = null`）
- `GET /api/dashboard/receivables`：
  - 新增可選 query `agingBucket`（`current`／`d1_30`／`d31_60`／`d61_90`／`d90_plus`／`overdue`）
  - 每列補上 `overdueDays` 與 `agingBucket`

## 3. 年度／季度業績目標達成率（Target vs. Actual）

### 3.1 資料表 `sales_targets`
實作 `ICompanyOwned`（Global Query Filter 隔離 `CompanyId`）：

| 欄位 | 型別 | 說明 |
|---|---|---|
| `Id` | `CHAR(36)` PK | 主鍵 |
| `CompanyId` | `CHAR(36)` FK | 所屬公司 |
| `FiscalYear` | `INT` | 會計年度（例如 2026） |
| `Metric` | `VARCHAR(20)` | 衡量口徑（`accepted`／`orders`／`invoiced`） |
| `ScopeType` | `VARCHAR(20)` | 目標層級（`company`／`department`／`user`） |
| `TargetId` | `CHAR(36)` | 全公司固定為 `00000000-0000-0000-0000-000000000000`；部門為 `DepartmentId`；個人為 `UserId` |
| `Q1`～`Q4` | `DECIMAL(18,2)` | 第 1～4 季目標金額（皆 `>= 0`） |
| `UpdatedBy` | `CHAR(36)` NULL | 最後修改者 UserId |
| `UpdatedAt` | `DATETIME(6)` | 最後更新時間（UTC） |

唯一索引：`UNIQUE (CompanyId, FiscalYear, Metric, ScopeType, TargetId)`。

### 3.2 管理 API
- `GET /api/admin/sales-targets?year={fiscalYear}&metric={metric}`（`company.settings:read`）
  - 回傳該年度／口徑的全公司目標、所有啟用部門目標（含部門名稱與層級）、所有啟用公司成員目標（含姓名與部門）。
- `PUT /api/admin/sales-targets`（`company.settings:update`）
  - 批次 upsert 指定年度與口徑的 `company`／`department`／`user` 目標（四個季度皆為 0 時刪除該列以保持資料精簡），驗證 `DepartmentId` 與 `UserId` 屬於本公司，並寫入 `audit_logs`。

### 3.3 Dashboard 對應與計算規則
`GET /api/dashboard/summary` 依查詢條件自動匹配唯一目標：
1. 若指定 `OwnerUserId` → `ScopeType = "user", TargetId = OwnerUserId`
2. 否則若指定 `DepartmentId` → `ScopeType = "department", TargetId = DepartmentId`
3. 否則依登入者資料範圍：
   - `company` → `ScopeType = "company", TargetId = Guid.Empty`
   - `department`／`department_tree` → 若有 `scope.DepartmentId`，取 `ScopeType = "department", TargetId = scope.DepartmentId`
   - `own` → `ScopeType = "user", TargetId = scope.UserId`

回傳 `target`（若該層級未設定或年度總目標為 0 則為 `null`）：
- `scopeType`、`scopeLabel`
- `annualTarget`（`Q1+Q2+Q3+Q4`，無 `view_amount` 時為 `null`）
- `annualRate`（`yearTotal / annualTarget * 100`，小數 1 位）
- `annualGap`（`Math.Max(0, annualTarget - yearTotal)`，無 `view_amount` 時為 `null`）
- `quarterTargets`（4 季目標陣列，無 `view_amount` 時為 `null`）
- `currentQuarterTarget`、`currentQuarterRate`（僅當年度有效）
- `projectedRate`（僅當年度有效：依今年已過天數推算全年達成率）

## 4. 老闆首頁「待核准報價」快捷工作台

- `GET /api/dashboard/pending-approvals`：
  - 權限：`dashboard:read` + `quotes:update` + `quotes:approve`（缺少任一項回 403）。
  - 查詢條件：`IsLatest == true && Status == "pending_approval"`，join `FilteredProjectsAsync(scope, filter)`，支援 `ListQuery` 關鍵字（報價單號、專案名稱、客戶名稱）與分頁，依送審時間由舊到新（最久未簽核的排最前）。
  - 回傳欄位：`id`、`quoteNo`、`revisionNo`、`projectId`、`projectNo`、`projectName`、`clientName`、`submittedByName`、`submittedAt`、`totalAmount`、`netAmount`、`discountAmount`、以及（具 `quotes:view_cost` 時）`grossMargin`、`grossMarginRate`、`hasBelowCostItem`。
- 核准／退回操作：直接複用現有 `POST /api/quotes/{id}/transition`（`action: "approve"` / `"return"`）。
- `GET /api/dashboard/summary` 補回傳 `pendingApprovalsCount`（當具核准權限時），讓前端即使沒有展開也能即時顯示徽章數。

## 5. 前端頁面調整

- **公司參數頁（[`CompanySettingsView.vue`](file:///Users/emmt-1246/Documents/projects/專案報價管理系統/apps/web/src/pages/admin/settings/_components/CompanySettingsView.vue)）**：以頁籤切分為「基本參數與抬頭」與「業績目標」，業績目標分頁支援切換年度／口徑，以 `DataTable` 或表單列批次輸入全公司／部門／業務的 Q1～Q4 目標並一鍵儲存。
- **戰情頁（[`CompanyDashboard.vue`](file:///Users/emmt-1246/Documents/projects/專案報價管理系統/apps/web/src/pages/_components/CompanyDashboard.vue)）**：
  1. 最上方加入「待核准報價」快捷工作台（`DataTable`，顯示金額、折讓、毛利率、低於成本警示標籤、檢視／一鍵核准／退回 Modal）。
  2. KPI 區新增「年度／本季目標達成率」進度條卡片；季度長條圖疊加目標虛線（`markLine`／`line` series）。
  3. 應收帳款卡片上方嵌入「帳齡分析 5 區間橫條圖（點擊可切換篩選下方明細）」＋「逾期高風險客戶 Top 5」，下方明細表補上「逾期天數」欄。
