# 客戶免登入「線上報價檢視／簽回」連結（階段三）設計規格

- 日期：2026-11-24
- 狀態：已確認
- 範圍：對外客戶報價檢視與線上簽回門戶（`quote_share_links`、報價編輯器連結管理視窗、免登入 `/q` 頁面、手寫簽名存證、自動回寫報價與專案得標狀態及站內通知）。

## 1. 安全設計（零成本外洩、防枚舉與防重放）

1. **高強度 Token 與單向雜湊**：
   - 產生 32 bytes 密碼學亂數並做 Base64Url 編碼（約 43 字元）；資料庫僅儲存 `TokenHash`（SHA-256 hex，64 字元）與 `TokenPrefix`（前 8 碼供內部人員辨識），原始明文連結只在建立當下回傳一次。
   - 公開 API 一律使用 `POST` 並將 `token` 與選填 `pin` 放在 Request Body，避免敏感 Token 寫入 Nginx／ASP.NET 存取日誌。
2. **選填存取驗證碼（PIN）**：
   - 建立連結時可選填 4–12 字元驗證碼，後端以獨立隨機鹽值（16 bytes）＋ PBKDF2-SHA256 雜湊存於 `PinHash`（`salt:hash`），比對採用固定時間比較（`CryptographicOperations.FixedTimeEquals`）。
   - 未通過驗證碼前僅回傳 `{ requiresPin: true, companyName, quoteNo }`，不揭露任何客戶個資或報價明細。
3. **防暴力猜測限流**：
   - 公開端點以 `RateGate` 依客戶端 IP 限制每分鐘查詢與驗證次數，避免暴力嘗試 Token 或 PIN。
4. **絕對零內部成本外洩**：
   - 公開報價 DTO 獨立組裝，**完全排除** `UnitCost`、`CostTotal`、`GrossMargin`、`GrossMarginRate`、內部人員備註及專案內部資訊。
5. **公司隔離**：
   - 未登入公開請求先以 `IgnoreQueryFilters()` 憑 `TokenHash` 查出連結，驗證有效後立即呼叫 `CompanyContext.UseCompany(link.CompanyId)`，後續所有查詢與狀態寫入嚴格受 Global Query Filter 鎖定在該公司。

## 2. 資料表 `quote_share_links`

實作 `ICompanyOwned`（migration `AddQuoteShareLinks`），同步更新 `notifications` 的 `CK_notifications_Type` 加入 `quote_client_accepted` 與 `quote_client_rejected`。

| 欄位 | 型別 | 說明 |
|---|---|---|
| `Id` | `CHAR(36)` PK | 分享連結唯一識別碼 |
| `CompanyId` | `CHAR(36)` FK | 所屬公司識別碼 |
| `QuoteId` | `CHAR(36)` FK | 對應報價單識別碼（`RESTRICT`） |
| `TokenHash` | `CHAR(64)` UNIQUE | 分享權杖 SHA-256 雜湊值 |
| `TokenPrefix` | `VARCHAR(12)` | 權杖前 8 碼（供內部管理識別） |
| `PinHash` | `VARCHAR(160)` NULL | 選填驗證碼之加鹽雜湊（`salt:hash`） |
| `AllowRespond` | `TINYINT(1)` | 是否允許客戶線上簽回或婉拒（預設 `true`） |
| `ExpiresAt` | `DATETIME(6)` | 連結到期時間（預設建立起 14 天，可選 1–90 天） |
| `RevokedAt` | `DATETIME(6)` NULL | 手動撤銷時間（非 NULL 即失效） |
| `ViewCount` | `INT` | 客戶開啟檢視次數 |
| `FirstViewedAt` / `LastViewedAt` | `DATETIME(6)` NULL | 首次與最後檢視時間 |
| `LastViewedIp` | `VARCHAR(64)` NULL | 最後檢視來源 IP |
| `RespondedAction` | `VARCHAR(20)` NULL | 客戶回覆結果：`accepted`／`rejected` |
| `RespondedAt` | `DATETIME(6)` NULL | 客戶回覆時間（UTC） |
| `ResponderName` | `VARCHAR(100)` NULL | 簽核人姓名 |
| `ResponderTitle` | `VARCHAR(100)` NULL | 簽核人職稱／單位 |
| `ResponderNote` | `TEXT` NULL | 客戶簽回備註或婉拒意見 |
| `ResponderIp` | `VARCHAR(64)` NULL | 簽核來源 IP |
| `SignatureDataUrl` | `MEDIUMTEXT` NULL | 手寫簽名板 PNG Data URL（驗簽格式與大小上限 150KB） |
| `CreatedBy` / `CreatedAt` | 稽核欄位 | 建立連結人員與時間 |

## 3. API 契約

### 3.1 內部管理端點（需登入，繼承報價／專案資料範圍）
- `GET /api/quotes/{quoteId}/share-links`（`quotes:read`）：列出該報價單的分享連結紀錄（含開啟次數、最後檢視時間、簽核狀態與簽名圖）。
- `POST /api/quotes/{quoteId}/share-links`（`quotes:update` + `context.CanWrite`，且報價為最新版本、狀態為 `approved` 或 `sent`；若狀態原為 `approved` 且勾選自動標為已送出，可一併將報價轉為 `sent`）：產生新連結並一次性回傳明文 `token` 與相對路徑 `/q?t=...`。
- `POST /api/quotes/{quoteId}/share-links/{linkId}/revoke`（`quotes:update` + `context.CanWrite`）：立即撤銷指定連結。

### 3.2 客戶公開門戶端點（`[AllowAnonymous]`）
- `POST /api/public/quotes/view`（body: `{ token, pin? }`）：驗證連結與選填驗證碼，更新 `ViewCount`／`LastViewedAt`，回傳不含任何成本欄位的報價明細、公司基本資料、是否可回覆與既有簽回紀錄。
- `POST /api/public/quotes/pdf`（body: `{ token, pin? }`）：以既有的 `QuotePdf.Render` 產生官方報價單 PDF 供客戶下載（寫入稽核日誌 `public_export_pdf`）。
- `POST /api/public/quotes/respond`（body: `{ token, pin?, action: "accept"|"reject", responderName, responderTitle?, note?, signatureDataUrl? }`）：
  - 僅在 `AllowRespond == true`、未撤銷、未逾期、尚未回覆、報價仍為最新且狀態為 `sent`（或 `approved` 亦可允許轉為 `accepted`/`rejected`）時允許操作；若專案已有其他 `accepted` 報價則阻擋並回 400。
  - 同一資料庫交易內：寫入簽核資訊與簽名、將報價轉為 `accepted`（同步更新專案 `ContractAmount`／`ContractTotal` 並轉為 `won`、同專案其他進行中報價標為 `superseded`）或 `rejected`、寫入 `audit_logs`、並寫入站內通知（`quote_client_accepted`／`quote_client_rejected`）給專案負責人與連結建立者。

## 4. 前端介面
- **報價編輯器（`QuoteEditorView.vue` + `QuoteShareModal.vue`）**：新增「客戶簽回連結」按鈕，可建立連結（自訂效期天數、選填驗證碼、是否允許線上簽回）、一鍵複製完整連結、查看客戶已開啟次數與最後開啟時間、檢視客戶手寫簽名存證、或一鍵撤銷連結。
- **客戶免登入報價門戶（`/q` → `apps/web/src/pages/q/index.astro` + `PublicQuotePortalView.vue`）**：
  - 獨立清爽商務報價單版面（不套 `AdminShell`），顯示公司抬頭／統編、報價單號、客戶資訊、品項明細表、折扣／稅額／總計與交易條款。
  - 若連結設驗證碼則先顯示驗證碼輸入卡片。
  - 支援下載正式 PDF、手寫簽名板（支援滑鼠與觸控，附清除重簽）、「確認簽回接受」與「婉拒／提出意見」互動流程，完成後即時顯示已簽回存證憑證。
- **站內通知（`NotificationBell.vue`）**：支援顯示 `quote_client_accepted`（綠標）與 `quote_client_rejected`（紅標）通知，點擊直達該專案的報價單分頁。
