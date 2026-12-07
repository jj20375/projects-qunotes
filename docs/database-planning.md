# 資料庫規劃

DDL 草稿見 [database-schema.sql](./database-schema.sql)；實作時以 EF Core entity + migration 為準，兩者必須同步更新。

**目前狀態**：第一階段的 12 張表（`users`、`refresh_tokens`、`companies`、`company_settings`、`departments`、`department_closure`、`company_memberships`、`roles`、`permissions`、`role_permissions`、`user_permissions`、`audit_logs`）已由 migration `InitialIdentity` 建立，entity 在 `apps/api/QuotePlatform.Api/Infrastructure/Entities.cs`。第二階段的 `clients`、`client_contacts`、`projects`、`project_members`、`project_status_histories`、`number_sequences` 由 migration `AddClientsAndProjects` 建立，entity 在 `Infrastructure/BusinessEntities.cs`。第三階段的 `quotes`、`quote_items`、`products`、`import_jobs`、`import_mapping_profiles` 由 migration `AddQuotesAndProducts` 建立，entity 在 `Infrastructure/QuoteEntities.cs`。第四階段的 `files`、`attachments`、`project_orders`、`project_warranties`、`project_invoices` 由 migration `AddProjectDocumentsAndFiles` 建立，entity 在 `Infrastructure/DocumentEntities.cs`。報價單格式所需的 `companies.EnglishName`、`company_settings.QuoteNumberPattern` 由 migration `AddQuoteBranding` 新增。出貨單 `project_shipments` 由 migration `AddProjectShipments` 建立。客戶所屬部門 `clients.DepartmentId` 與自訂角色建立者 `roles.CreatedBy` 由 migration `AddClientDepartmentAndRoleCreator` 新增。專案跟進紀錄 `project_followups` 與 `projects.LastFollowUpAt`、`projects.NextFollowUpOn` 由 migration `AddProjectFollowUps` 建立，entity 在 `Infrastructure/FollowUpEntities.cs`。站內通知 `notifications`（跟進到期提醒）由 migration `AddNotifications` 建立，entity 在 `Infrastructure/NotificationEntities.cs`。議價用的明細單價鎖定 `quote_items.PriceLocked` 由 migration `AddQuoteItemPriceLocked` 新增。報價付款與交貨條件分期 `quote_payment_terms` 由 migration `AddQuotePaymentTerms` 建立，entity 在 `Infrastructure/QuoteEntities.cs`。訂單改由定案報價產生（報價快照欄位、`order_items`、`order_payment_terms`）由 migration `ReplaceOrdersWithQuoteOrders` 建立；該 migration 會清除舊的手動訂單與出貨單（發票、保固書的訂單關聯設為 NULL）。出貨單分配付款條件金額 `shipment_payment_allocations` 由 migration `AddShipmentPaymentAllocations` 建立。跟進紀錄的發生時間 `project_followups.OccurredAt` 由 migration `RemoveFollowUpOccurredAt` 移除（既有資料先把 `CreatedAt` 換成原本的發生時間，保留時間軸順序）；下次要做的事 `project_followups.NextAction` 由 migration `RemoveFollowUpNextAction` 移除（改寫在主旨，舊資料以「約定事項：…」接到內容最後）。待辦狀態 `project_followups.Status`／`CompletedAt`／`CompletedBy` 與通知的來源紀錄 `notifications.SourceId` 由 migration `AddFollowUpStatus` 新增（取代「不用跟進」欄位 `NextDismissedAt`／`NextDismissedBy`；舊資料只有專案最新一筆有日期、未被按不用跟進的轉成待處理，其餘轉成已完成）。跟進紀錄的約定時間 `project_followups.NextFollowUpTime` 由 migration `AddFollowUpTime` 新增。草稿中的 `quote_templates` 與 `upload_sessions` 尚未建立。

第三階段與草稿的差異：`quotes` 多了 `NetAmount`（未稅金額，含稅報價時由總額反推）、`SubmittedBy／SubmittedAt`、`StatusReason`（退回或拒絕原因），沒有 `LastPdfFileId`（PDF 即時產生，不存檔）；`import_jobs` 多了 `FileName`，`FileId` 待第四階段檔案服務上線再保存原始檔；`quote_templates` 尚未建立。

第四階段與草稿的差異：
- 沒有 `upload_sessions`：改為單次上傳，上傳狀態直接記在 `files.Status`（uploading／ready／deleted）與 `CompletedAt`，有效期限由 token 控制。
- `attachments` 沒有 `SortOrder`，依建立時間排序。
- `project_invoices.Status` 只有 issued／void（折讓暫不處理），新增 `VoidReason`；收款以累計 `PaidAmount` 登記，`PaymentStatus` 由後端計算。
- 發票不做軟刪除：`(CompanyId, InvoiceNo)` 唯一索引會擋住重新登錄，因此只允許**未收款、未作廢**的發票實體刪除（快照留在 `audit_logs`），已開出的請作廢。訂單、出貨單、保固單為軟刪除；訂單底下還有開立中發票、出貨單或保固單時不可刪。
- 刪除附件只把 `files` 標為 deleted，儲存區的實體檔案保留供稽核，日後再以清理工作處理。

實作補充：

- `clients`、`projects` 實作 `ISoftDelete`；EF Core 每個 entity 只能有一個 query filter，因此軟刪除條件與公司條件合併為 `CompanyId == 目前公司 && !IsDeleted`。
- 單號由 `NumberSequenceService` 以 `INSERT … ON DUPLICATE KEY UPDATE CurrentValue = LAST_INSERT_ID(CurrentValue + 1)` 原子遞增（同一連線再 `SELECT LAST_INSERT_ID()`）；專案 `P{年}-{4 碼}` 每年重算，客戶 `C{4 碼}`。取號後寫入失敗會留下跳號，刻意接受。已驗證 8 筆併發建立不重號。
- 搜尋「建立日」以台灣時間（UTC+8，`BusinessTime`）切日換算成 UTC 區間；「下單日」取有效訂單最早的 `OrderDate`、「預計完成日」為 `projects.EndDate`，都是 `DATE` 直接比較。`projects.StartDate` 已不再由表單寫入（工期起點改由訂單決定），欄位與索引保留給舊資料。
- 專案狀態 7 種（`ProjectStatuses`）：評估中 `evaluating`、未成案 `lost`、執行中 `in_progress`、已完成 `completed`、保固中 `under_warranty`、已過保 `warranty_expired`、已結案 `closed`，可隨時手動互相切換（未成案必填原因、改為已結案需 `projects:close`）。系統自動轉換：客戶接受報價**不會**改專案狀態（簽訂訂單才算真正執行，由人工改為執行中）；未成案又建立、複製或送審報價 → 評估中；保固書依日期與本票推進保固中／已過保／已結案（見 4.5）。每次異動寫 `project_status_histories`；舊代碼 `draft`、`quoting`、`won`、`cancelled` 已由 migration `SimplifyProjectStatuses` 轉換（草稿、報價中→評估中，得標→執行中，已取消→未成案），只留在狀態紀錄裡。

## 1. 部署與隔離

- **不另建 MariaDB container**：沿用美達特的共用 MariaDB（Mac 為 `shared-mariadb`／`127.0.0.1:9529`，demo／VPS 為 `central-mariadb`），container 內以主機名稱 `mariadb` 連線，詳見 [system-architecture.md 第 9 節](./system-architecture.md#9-部署與資料庫連線沿用美達特-shared-db)。
- 在共用 MariaDB 上只建立本系統自己的資料庫 `quote_platform` 與帳號 `quote_app`（只授權 `quote_platform.*`）；**不得**連線或授權任何美達特 `metat_*` 資料庫。API 不持有 root 密碼。
- 備份只處理 `quote_` 開頭的資料庫；美達特的備份腳本只備 `metat_`，不會涵蓋本系統。
- 單一資料庫、多公司共用：所有業務表都有 `CompanyId`，由 JWT 的 `company_id` 決定範圍。
- EF Core：業務 entity 實作 `ICompanyOwned`，`QuoteDbContext` 對其設定 Global Query Filter `e.CompanyId == scope.CompanyId`；`SaveChanges` 攔截器在新增時填入 `CompanyId`、修改時拒絕變更 `CompanyId`。
- platform scope 的維運查詢要跨公司時，必須明確呼叫 `IgnoreQueryFilters()` 並寫 audit。

## 2. 命名與型別慣例（沿用美達特）

| 項目 | 慣例 |
|---|---|
| 表名 | 複數 snake_case，例如 `project_invoices` |
| 欄位 | PascalCase（對應 C# property） |
| 主鍵 | `Id CHAR(36)`（Guid） |
| 時間 | UTC，`DATETIME(6)`（C# `DateTimeOffset`） |
| 日期 | 業務日期（報價日、發票日）用 `DATE`（C# `DateOnly`） |
| 金額 | `DECIMAL(18,2)` |
| 數量、單價、匯率 | `DECIMAL(18,4)` |
| JSON | `LONGTEXT` + `JSON_VALID` 檢查 |
| 稽核 | `CreatedBy`、`CreatedAt`、`UpdatedBy`、`UpdatedAt` |
| 軟刪除 | 業務主檔 `IsDeleted`、`DeletedAt`；Global Query Filter 同時排除已刪除 |
| 索引 | 業務表的查詢索引一律以 `CompanyId` 開頭 |

## 3. ER 圖

```mermaid
erDiagram
    companies ||--|| company_settings : config
    companies ||--o{ company_memberships : has
    users ||--o{ company_memberships : joins
    users }o--o| roles : system_role
    users ||--o{ refresh_tokens : issues
    company_memberships }o--|| roles : role
    company_memberships }o--o| departments : belongs
    companies ||--o{ departments : has
    departments ||--o{ departments : parent
    departments ||--o{ department_closure : ancestor
    departments ||--o{ department_closure : descendant
    companies ||--o{ roles : custom
    roles ||--o{ role_permissions : grants
    permissions ||--o{ role_permissions : in
    permissions ||--o{ permissions : parent
    users ||--o{ user_permissions : override
    permissions ||--o{ user_permissions : in
    companies ||--o{ audit_logs : logs

    companies ||--o{ clients : owns
    clients ||--o{ clients : parent
    clients ||--o{ client_contacts : has
    companies ||--o{ products : catalog

    clients ||--o{ projects : for
    departments ||--o{ projects : owns
    projects ||--o{ project_members : has
    users ||--o{ project_members : member
    projects ||--o{ project_status_histories : history

    projects ||--o{ quotes : has
    clients ||--o{ quotes : billed_to
    quotes ||--o{ quotes : revision_of
    quotes ||--o{ quote_items : lines
    quotes ||--o{ quote_payment_terms : payment
    products ||--o{ quote_items : ref
    quote_templates ||--o{ quotes : layout
    import_jobs ||--o| quotes : creates
    import_mapping_profiles ||--o{ import_jobs : maps
    companies ||--o{ number_sequences : numbering

    projects ||--o{ project_orders : has
    quotes ||--o{ project_orders : from
    projects ||--o{ project_shipments : has
    project_orders ||--o{ project_shipments : ships
    project_orders ||--o{ order_items : lines
    project_orders ||--o{ order_payment_terms : pays
    project_shipments ||--o{ shipment_payment_allocations : allocates
    order_payment_terms ||--o{ shipment_payment_allocations : allocated_by
    projects ||--o{ project_warranties : has
    project_orders ||--o{ project_warranties : covers
    projects ||--o{ project_invoices : has
    project_orders ||--o{ project_invoices : billed_by

    files ||--o{ attachments : linked
    files ||--o| upload_sessions : uploads
```

## 4. 資料表

### 4.1 身分與權限

| 資料表 | 用途與主要約束 |
|---|---|
| `users` | 登入帳號。`Account` 唯一；`SystemRoleId` 只指向 platform role；`AuthVersion` 為 token 撤銷版本；`FailedLoginCount`、`LockedUntil` 供登入鎖定 |
| `refresh_tokens` | 只存 `TokenHash`（唯一）；`RevokedAt`、`ReplacedById` 支援輪替與重用偵測 |
| `companies` | 公司（美達特 customers）。`Slug` 唯一；`RootAdminMembershipId` 指向受保護的主管理員；`IsRoleCrudConfigurationEnabled`、`IsRoleOptionConfigurationEnabled` 同美達特；`EnglishName`、`Phone`、`Address`、`LogoFileId` 印在報價單抬頭（公司參數頁維護，Logo 檔案存在 `{companyId}/logo/{fileId}`，不建 attachment） |
| `company_settings` | 一對一：預設稅率、幣別、報價有效天數、預設條款（一條一行、不含編號）、PDF 表頭、會計年度起始月、報價單號規則 `QuoteNumberPattern`（預設 `Q{yyyy}{MM}-{seq:4}`） |
| `departments` | 部門樹（美達特 tenants），`ParentId` 自關聯 |
| `department_closure` | PK(`AncestorId`,`DescendantId`)，`Depth = 0` 為自身；索引(`AncestorId`,`Depth`)、(`DescendantId`,`Depth`) |
| `company_memberships` | 使用者在公司的身分。unique(`CompanyId`,`UserId`)；`DataScopeOverride` 可覆寫角色的資料範圍 |
| `roles` | `CompanyId` 為空表示系統內建；`Scope`、`DataScope`；unique(`CompanyId`,`Code`)。NULL 不觸發 unique，系統內建角色的 `Code` 唯一由 Seeder 與 Service 保證 |
| `permissions` | 權限目錄（同美達特 `PlatformPermission`）：`Code` 唯一、`ParentId` 樹、`RoutePath`、`IsMenu`、`SubFeaturesJson` |
| `role_permissions` | PK(`RoleId`,`PermissionId`)；`PerCreate/Read/Update/Delete`、`OptionsJson` |
| `user_permissions` | 個人權限。unique(`CompanyId`,`UserId`,`PermissionId`,`Effect`)；`Effect` = grant／deny；`ExpiresAt` 支援臨時授權 |
| `audit_logs` | `EntityType`、`EntityId`、`Action`、`BeforeJson`、`AfterJson`、`Ip`；索引(`CompanyId`,`EntityType`,`EntityId`)、(`CompanyId`,`CreatedAt`) |

### 4.2 客戶與品項

| 資料表 | 用途與主要約束 |
|---|---|
| `clients` | 客戶主檔。unique(`CompanyId`,`Code`)；索引(`CompanyId`,`TaxId`)、(`CompanyId`,`Name`)；`ParentClientId` 支援集團／分公司；`OwnerUserId` 為業務負責人；`DepartmentId` 為所屬部門（決定誰看得到，FK `departments` SET NULL，索引(`CompanyId`,`DepartmentId`)，既有資料由 migration 依負責人目前的部門回填，沒有負責人的歸公司最上層部門）；`InvoiceTitle`、`InvoiceAddress`、`PaymentTerms` 供報價與發票帶入 |
| `client_contacts` | 聯絡人，`IsPrimary` 為報價預設帶入對象 |
| `products` | 品項價目表，報價明細自動完成用；unique(`CompanyId`,`Code`) |

### 4.3 專案

| 資料表 | 用途與主要約束 |
|---|---|
| `projects` | unique(`CompanyId`,`ProjectNo`)。狀態 `evaluating`／`lost`／`in_progress`／`completed`／`under_warranty`／`warranty_expired`／`closed`（可任意手動切換，見上方）；`WonAt` 為第一次進入執行中的時間（人工變更為執行中時寫入）。`ExpectedAmount` 預估金額；`ContractAmount`／`ContractTotal` 由接受的報價回寫。搜尋索引：(`CompanyId`,`Status`,`CreatedAt`)、(`CompanyId`,`StartDate`)、(`CompanyId`,`EndDate`)、(`CompanyId`,`ContractAmount`)、(`CompanyId`,`ExpectedAmount`)、(`CompanyId`,`ClientId`)、(`CompanyId`,`DepartmentId`)、(`CompanyId`,`OwnerUserId`)。`LastFollowUpAt`（最新建立的一筆）、`NextFollowUpOn`（所有待處理跟進紀錄中最早的約定日期）是重算的快取（只由 FollowUpService 寫入），索引(`CompanyId`,`NextFollowUpOn`) 供下次聯絡排序與逾期篩選。 |
| `project_members` | PK(`ProjectId`,`UserId`)；`ProjectRole` = manager／member／viewer；索引(`CompanyId`,`UserId`) 供 `own` 資料範圍查詢 |
| `project_status_histories` | 狀態異動紀錄 |
| `project_followups` | 跟進紀錄（電話、拜訪、會議、Email、訊息、其他）；`Type` CHECK 限六種值；軟刪除。主旨 `Summary` 寫約好要做的事，使用者只填一個時間點：約定日期 `NextFollowUpOn`（選填）與約定時間 `NextFollowUpTime`（選填，時分；只在有日期時才有值，到期提醒仍以日期判斷），記錄時間就是 `CreatedAt`。有約定日期的是待辦：`Status` 為 `pending` 待處理或 `done` 已完成（CHECK 限兩種值），完成時記 `CompletedAt`／`CompletedBy`，一個專案可同時有多筆待處理；沒有日期的只是單純記錄，`Status` 固定為 `done`。索引(`CompanyId`,`ProjectId`,`IsDeleted`,`CreatedAt`) 供專案內時間軸，(`CompanyId`,`CreatedAt`) 供跨專案總表，(`CompanyId`,`Status`,`NextFollowUpOn`) 供到期通知、今日待辦找出「待處理且到期」的紀錄。`ContactId` 刪除聯絡人時設為 NULL，`ContactName` 保留姓名快照 |
| `notifications` | 站內通知（`Type` CHECK 限 `followup_due`、`quote_client_accepted`、`quote_client_rejected`）。unique(`UserId`,`Type`,`ProjectId`,`DueOn`,`SourceId`) 讓同一筆待辦的同一個到期日只通知一次、重複執行或多實例同時執行都不會重複；`SourceId` 是來源紀錄，跟進到期通知為那筆跟進紀錄（所以同一專案的多筆待處理各有一則），其他通知為空識別碼（用空識別碼而不是 NULL，因為唯一索引不會把多個 NULL 視為重複）。索引(`CompanyId`,`UserId`,`ReadAt`,`CreatedAt`) 供未讀數與列表。只存專案識別碼、到期日與來源，不存專案名稱，顯示時才依收件人目前的資料範圍組文字。列表只顯示來源待辦仍是待處理、約定日期仍等於到期日的通知，跟進紀錄刪除、改期或標為已完成時由 `FollowUpService` 同一交易刪除作廢的通知列。由背景工作 `FollowUpNotificationSweeper` 每天從台灣時間 8 點起產生，收件人為專案負責人與寫下那筆待辦的撰寫人 |

專案名稱關鍵字搜尋：資料量小時用 `LIKE`；之後可加 FULLTEXT（ngram parser 支援中文）。

### 4.4 報價

| 資料表 | 用途與主要約束 |
|---|---|
| `quotes` | unique(`CompanyId`,`QuoteNo`,`RevisionNo`)；索引(`CompanyId`,`ProjectId`)、(`CompanyId`,`Status`,`QuoteDate`)、(`CompanyId`,`AcceptedAt`)。保存客戶快照、折扣、稅別（應稅／零稅率／免稅、含稅或外加）、小計、稅額、總計、成本與毛利；`Source` 記錄來源；`IsLatest` 標示最新版 |
| `quote_items` | 明細。`LineType` = item／section／subtotal／note；`Amount` 由後端重算；`UnitCost` 只在有 `view_cost` 時回傳；`PriceLocked` 為「調整至目標總價」分攤時不變動的列，改版時沿用 |
| `quote_payment_terms` | 付款條件分期，一期一列（`Description` 款項說明、`InputMode` = percent／amount、`Percent` 比例、`Amount` 金額、`DeliveryTerms` 該期交貨條件，選填；付款與交貨一期一筆 1:1）；`Amount` 由後端依總價換算，比例列隨明細改價重算，全為比例且合計 100% 時尾差補最後一期。加總基準跟隨單價模式：`TaxIncluded` 為真對 `Total`，否則對 `NetAmount`；草稿可暫存不平衡，送審時加總必須等於基準，沒有分期列則不限制。`quotes.PaymentTerms`、`quotes.DeliveryTerms` 保留為舊文字，只供既有報價與匯入顯示。FK 到 `quotes` 級聯刪除；索引(`CompanyId`,`QuoteId`,`SortOrder`) |
| `quote_templates` | PDF／Excel 範本設定，`TemplateFileId` 指向 Excel 範本檔 |
| `import_jobs` | Excel 範本、舊報價、OCR 共用的兩階段匯入工作；`PreviewJson` 存解析結果供修正 |
| `import_mapping_profiles` | 舊報價格式對照：工作表、表頭列、資料起始列、欄位對照、表頭儲存格對照 |
| `number_sequences` | PK(`CompanyId`,`DocType`,`Period`)；交易內 `SELECT … FOR UPDATE` 遞增取號。報價的 `Period` 依單號規則最細的日期代號（`yyyyMMdd`／`yyyyMM`／`yyyy`／`all`），改規則後產生的號碼若已存在會跳號重試 |

報價規則（實作見 `Modules/Quotes/QuoteService.cs`、`Infrastructure/QuoteCalculator.cs`）：

1. `draft`、`rejected` 可修改；`pending_approval` 起鎖定。
2. 改版：複製為新草稿，版次取同單號曾用過的最大版次 + 1（已刪除的版次不重複使用，因為有唯一索引）；`RevisionOfId` 指向前版，前版 `IsLatest = 0` 但狀態不變，等新版送審時才改為 `superseded`；刪除尚未送審的新版會把前版恢復為最新。
3. 接受：同專案可有多份已接受報價，其他報價狀態不變；`projects.ContractAmount`、`ContractTotal` 回寫為所有已接受報價的 `NetAmount`／`Total` 合計（不做匯率換算），不改專案狀態，也不寫 `WonAt`。資料庫沒有限制每專案只能一份已接受報價的唯一索引，規則完全在 API。
4. 稅額計算：外加 `TaxAmount = round(未稅 × 稅率)`；含稅時 `未稅 = round(總額 ÷ (1 + 稅率))`、`稅額 = 總額 − 未稅`。新台幣算到元、其他幣別兩位小數，四捨五入採 AwayFromZero。前端編輯器以相同公式即時試算（`src/shared/utils/quote-calc.ts`），存檔以後端為準。
5. 未成案的專案又建立、複製或送審報價時，自動回到「評估中」；建立報價不會改變其他狀態。
6. 沒有 `quotes:view_cost` 的人：API 不回傳成本與毛利，送來的成本也不會寫入。

### 4.5 訂單、出貨、保固、發票

層級為「定案報價 → 訂單 → 出貨單／發票」，保固書直接掛在專案下。新增時 `QuoteId`、`OrderId` 必填由 API 檢查；`project_orders.QuoteId`、`project_invoices.OrderId` 仍為 NULL 欄位，保留規則上線前沒有對應的舊資料。

| 資料表 | 用途與主要約束 |
|---|---|
| `project_orders` | 每專案多筆，一律由定案報價產生（`POST /api/quotes/{id}/order`）：完整複製報價的客戶快照、金額（`Amount` 未稅、`TaxAmount`、`Total`）、稅別、折扣、條款與 `PaymentBase`（付款條件加總基準），建立後明細與付款條件鎖定，只能改 `OrderDate`、`CustomerPoNo`、`Status`、`Note`。`Status` 只有 `received` 已接單、`delivered` 已出貨、`cancelled` 已取消三種（舊的 `in_progress` 處理中由 migration `RemoveOrderInProgressStatus` 轉成 `received`）。`OrderNo` 由系統取號 `O{yyyyMM}-{4 碼}`；`ActiveQuoteId` 未取消時等於 `QuoteId`、取消或刪除時為 NULL，unique(`CompanyId`,`ActiveQuoteId`) 確保一份報價同時只有一張有效訂單。有未取消出貨單時不能取消；索引(`CompanyId`,`OrderDate`)、(`CompanyId`,`ProjectId`) |
| `order_items` | 訂單明細，自報價明細複製後鎖定；`UnitCost` 需 `view_cost` 才回傳；FK 到訂單級聯刪除 |
| `order_payment_terms` | 訂單付款條件分期，自報價分期複製後鎖定（說明、比例、`Amount`、`DeliveryTerms`）；報價沒有分期時補一期「全額」 |
| `project_shipments` | 每張訂單可分批出貨；`OrderId` 必填（NOT NULL，FK RESTRICT），建立後不能改；`Status` shipped／delivered／cancelled；收貨人、送貨地址、物流單號；出貨金額＝分配合計；軟刪除；索引(`CompanyId`,`ProjectId`)、(`CompanyId`,`OrderId`) |
| `shipment_payment_allocations` | 出貨單對訂單付款條件的金額分配（多對多）：一張出貨單可分配多期、一期可分給多張；每期「未取消、未刪除」出貨單的分配合計不可超過該期金額（`OrderRules.ValidateAllocations`），存檔時先更新訂單列取得列鎖再計算餘額；unique(`ShipmentId`,`OrderPaymentTermId`) |
| `project_warranties` | 保固書，每專案多張，直接掛在專案下（`OrderId` 只保留舊資料，新資料不再填）；`WarrantyNo` 新建時由系統取號 `W{yyyyMM}-{4 碼}`（`number_sequences` 的 `warranty`），舊資料保留人工號碼；`HasPromissoryNote` 是否附保固本票、`PromissoryNoteAmount`、`PromissoryNoteReturnedOn`／`PromissoryNoteReturnedBy` 取回登記（可改回 NULL）。狀態依日期即時計算（尚未開始、保固中、即將到期、已過保、已過保且本票未取回、本票已取回），剩餘天數過期後為負數。專案為執行中／已完成／保固中／已過保時，系統依保固書自動轉換：任何一張在保固期內 → `under_warranty`；有本票已到期未取回 → `warranty_expired`；全部完成（本票已取回或沒附本票且已到期）→ `closed`；失去保固依據時保固中／已過保退回 `completed`；只有把本票改回未取回時，已結案的專案才會退回。存檔／刪除時立即重算，日期跨過開始日或到期日由背景工作 `WarrantyStatusSweeper` 每小時重算（migration `AddWarrantyPromissoryNote`）；索引(`CompanyId`,`EndDate`) 供到期提醒 |
| `project_invoices` | 每專案多筆；unique(`CompanyId`,`InvoiceNo`)；`InvoiceType` 二聯／三聯／電子；`Status` issued／void／allowance；`PaymentStatus`、`PaidAmount`、`DueDate`、`PaidAt`；索引(`CompanyId`,`InvoiceDate`)、(`CompanyId`,`PaymentStatus`,`DueDate`) |

### 4.6 檔案

| 資料表 | 用途與主要約束 |
|---|---|
| `files` | 檔案 metadata，本體在 MinIO；`StorageKey` 唯一 |
| `upload_sessions` | 同美達特 `media_upload_sessions`，chunk 清單只存在 file-server 的 manifest |
| `attachments` | 多型關聯：`OwnerType` = project／quote／order／warranty／invoice／client，`OwnerId` 為對應 Id；索引(`CompanyId`,`OwnerType`,`OwnerId`)。因為多型無法建 FK，由 Service 驗證 Owner 存在且在資料範圍內 |

### 4.7 虛擬辦公室

| 資料表 | 用途與主要約束 |
|---|---|
| `office_rooms` | 部門辦公室設定（目前只有主題）；unique(`CompanyId`,`DepartmentId`)；管理員第一次設定主題時建立，沒有資料列時主題視為 `wood` |
| `office_profiles` | 成員的角色外觀、手動狀態、狀態文字與最後在線時間；unique(`MembershipId`)；`Status` CHECK 限五種值。走動、表情、聊天、上線狀態本身只存在 API 記憶體，不寫資料庫 |

### 4.8 業績目標

| 資料表 | 用途與主要約束 |
|---|---|
| `sales_targets` | 公司、部門與個人業務的年度／季度業績目標（Q1～Q4 未稅金額）；unique(`CompanyId`,`FiscalYear`,`Metric`,`ScopeType`,`TargetId`)，全公司層級 `TargetId` 固定為 `Guid.Empty`；`Metric` 限 `shipped`（出貨，業績預設口徑）／`accepted`／`orders`／`invoiced`（migration `AllowShippedSalesTargetMetric` 加入 `shipped`），`ScopeType` 限 `company`／`department`／`user` |

### 4.9 專案實際成本支出

| 資料表 | 用途與主要約束 |
|---|---|
| `project_expenses` | 專案實際支出／成本紀錄（材料採購、外包施工、差旅交通、其他成本），實作 `ICompanyOwned` 與 `ISoftDelete`；`Category` CHECK 限四種值，索引(`CompanyId`,`ProjectId`,`IsDeleted`,`ExpenseDate`) 供專案損益彙總與分頁清單使用 |

### 4.10 客戶免登入報價分享與線上簽回

| 資料表 | 用途與主要約束 |
|---|---|
| `quote_share_links` | 報價單對外分享連結與線上簽回存證；資料庫只存 `TokenHash`（SHA-256 唯一索引）與加鹽的 `PinHash`，記錄檢視次數、簽核人、來源 IP 與手寫簽名 PNG Data URL；`RespondedAction` 限 `accepted`／`rejected` |

## 5. Dashboard 查詢依據

| 指標 | 來源 | 時間欄位 |
|---|---|---|
| 報價接受金額 | `quotes` where `Status = accepted` | `AcceptedAt` |
| 接單金額 | `project_orders` where `Status <> cancelled` | `OrderDate` |
| 開票金額 | `project_invoices` where `Status <> void` | `InvoiceDate` |
| 收款金額 | `project_invoices.PaidAmount` | `PaidAt` |
| 案件數 | `projects` 依 `Status` 分組；新增數依 `CreatedAt` | `CreatedAt` |
| 成交率 | `won ÷ (won + lost)` | `WonAt`／`ClosedAt` |
| 到期保固 | `project_warranties` | `EndDate` |
| 未收款 | `project_invoices` where `PaymentStatus <> paid` | `DueDate` |

全部先 join `ProjectAccessService.VisibleProjects()` 套資料範圍。資料量變大後新增 `monthly_sales_snapshots`（`CompanyId`、`Year`、`Month`、`DepartmentId`、`OwnerUserId`、各指標金額）由排程每日重算當月。

## 6. Seeder

- `QuoteSeeder` 必須 idempotent：權限目錄、系統角色（`platform-admin`、`company-admin`、`sales-manager`、`sales`、`accountant`、`viewer`）與其 `role_permissions`。
- Development 才建立示範公司、部門、帳號與 `admin` 系統帳號。
- 新增公司（onboarding）：同一交易建立 `companies`、`company_settings`、根部門與其 closure、第一位 `company-admin` membership，並回寫 `RootAdminMembershipId`。
