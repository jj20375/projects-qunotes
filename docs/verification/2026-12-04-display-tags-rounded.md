# 純顯示標籤全圓角：實作與驗證

本批把核准範圍內的純顯示狀態、身分及提醒改為 `border-radius: 999px`，保留原有顏色與業務條件。功能分支是 `tony/display-tags-rounded`，基準為 main `db1c3e043f55f076f7ad317b9d5fd19b1e855e8b`；已於 2026-12-04 以 fast-forward 併入 main（commit `7a64ba4`），尚未推送到遠端。

## 實作範圍

- 依 2026-12-04 盤點 A 類，為 39 個元件中的 85 個原生 `a-tag` 宣告明確加入 `app-display-tag`；`color`、`:color`、`:bordered`、slot、原 class、條件與事件都保留。
- `src/shared/styles/display-tags.css` 只有一個半徑宣告，由 `src/app/vue-app.ts` 載入。選擇器是 `.app-display-tag[class]`，沒有全域 `.ant-tag` 覆寫或 `!important`，也沒有更動 AdminShell token。
- `src/app/components/AppTag.vue` 的根標籤明確加入同一形狀 class，原本 `variant === 'today'` 的 `:style="undefined"` 與 `:color="'orange'"` 分支不變。列表、明細待辦、完成日、保固、下次行程的 today 都得到全圓角；沒有改成其他 variant 或硬套自訂色盤。
- `.ws-pill`、`.type-tag`、`.plan` 分別從 6px、6px、4px 改為 999px，保留原 token、`color-mix`、`--accent`、間距與文字。
- AppTag、app-tags、project-overview 中「今天保留原外觀」的舊註解改為「保留原顏色」。沒有更改日期判斷、金額或權限邏輯。

以下 B 類與待確認項不變：計數徽章、狀態篩選、可關閉條件、分類篩選按鈕及內層標籤、編號樣板捷徑、附件類型與操作按鈕、上線燈號、圖表元素、版本導覽、報價單號／品號／token 短碼、保固圖表紅色今天、辦公室空位名牌。

## 驗證方法與證據位置

所有畫面使用既有的正常登入工作階段。修改前先在本批自己的 4342 擷取基線；補查視窗則對照未改動的 4341。候選是本分支的 4342，仍連既有 API 5280，未修改服務設定。

截圖、逐項 JSON、展示腳本與來源清單存放在本機 ignored 目錄 `backups/display-tags-rounded-20261204/`，不把已登入頁面資料納入 Git。`before-*.json` 與 `after-*.json` 保存可見標籤文字、class、computed radius、字色、底色、邊框、padding、margin；`comparison.json` 保存配對結果。`source-sites.md` 是 85 個原生宣告的逐點索引，行號以基準 main 為準。

共完成 **40 組修改前後配對**（31 組既有資料頁面／視窗／手機畫面、9 組實際元件展示）：508 次 A 標籤出現皆為 999px，155 次 B 或不變項目的半徑相同，文字、三色、border-style、display、padding、margin、字級與行高比對均無差異。這些是重複畫面中的出現次數，不是不同標籤或不同業務案例的數量；另有 today 與配色的 29 組同畫面展示對照。

390px 手機補驗專案列表與今天跟進明細，修改前後的 `innerWidth` 和整頁 `scrollWidth` 都是 390；表格保留容器內橫向捲動，沒有新增整頁溢出。證據為 `before/after-mobile-projects.*`、`before/after-mobile-followups.*` 與 `mobile-widths.json`。

來源另做還原比較：從修改後 Vue 移除新增形狀 class，將三個手寫半徑還原後，內容與 main 逐字一致；AppTag 只多形狀 class 與註解修正。這項檢查涵蓋未在畫面出現的條件分支，確認原 attrs、文字、slot、事件、條件和 B 類樣式沒有被替換。

## 既有資料的逐頁與視窗覆蓋

本次可用工作階段為展示公司「晴川系統整合」的 `sc-ceo`。下表「既有資料」指真正由現有 API 讀取的展示公司資料，沒有為驗證新增或改動紀錄，也不是正式客戶的驗收資料。

| 頁面／視窗 | 既有資料驗證項目 | 結果 |
| --- | --- | --- |
| 首頁 | 主管理員、待核准版本 v0、毛利率、未設目標；今日待辦與通知計數 | A 為 999px，原三色與間距相同；計數維持原生圓形／膠囊 |
| 專案列表 | 七種狀態中的既有案例、P2026-0013 的今天；全部與各狀態篩選 | 今天由 4px 改 999px，仍為 Ant orange；ProjectTag 原本的膠囊不變；checkable-tag 仍 4px |
| 專案明細 | P2026-0017 已全部開票、P2026-0014 待開發票、成員角色 | 文字、金額與 orange/default 分支不變，A 為 999px；沒有把已全部開票改成綠色 |
| 訂單帳務 | P2026-0016 的待補開、多開、訂單狀態、付款期別狀態、目前選中訂單 | 原生 A 與 ws-pill 均為 999px，原三色與間距相同 |
| 跟進紀錄 | 列表待處理／已完成、明細逾期與今天、跟進類型、計畫／完成文字 | type-tag、plan 為 999px，日期文字及紅／橘／主色／綠等動態來源保留 |
| 報價 | 列表狀態、編輯標題、歷史版本、報價預覽、既有分享視窗 | 純顯示狀態為 999px；可點版本導覽仍 4px；沒有建立或撤銷連結 |
| 客戶、品項、部門 | 往來中、使用中、啟用等既有狀態 | A 為 999px，原三色與間距相同 |
| 帳號與成員 | 主管理員、我、啟用；個人權限的有效權限頁籤 | A 為 999px，角色／個人加權／已禁止圖例與結果文字原色保留；沒有儲存權限 |
| 個人資訊 | 主管理員；展開我的有效權限後的動作與子功能 | A 為 999px，字色、底色、邊框與間距相同 |
| 稽核紀錄 | 近七日統計、一般／留意／高風險現有資料 | A 為 999px；外層篩選卡不變 |
| 訂單、出貨、報價預覽 | 處理中、已出貨、已簽收等現有狀態 | A 為 999px，原色相同 |
| 出貨編輯視窗 | 付款條件含稅／未稅基準、出貨狀態、本張等既有條件 | 只開啟視窗檢視，不儲存；A 為 999px |
| 可關閉條件與多選 | 出貨付款期別篩選與報價狀態草稿 chip | 維持 4px、processing 或原選取色；原關閉／移除控制保留，未改資料 |
| 保固 | 列表／時間軸狀態、圖表紅色今天、序號、日期條 | 狀態 A 為 999px；紅色今天仍 3px，圖表條與序號不變 |

可追查的代表截圖包括 `after-home.png`、`after-projects.png`、`after-billing.png`、`after-project-followups.png`、`after-today-followups.png`、`after-permissions.png`、`after-profile-grants.png`、`after-quote-revisions.png`、`after-filter.png`、`after-quote-multiple.png`、`after-warranties.png`。

通知數字的少數基線 JSON 擷取到進場動畫，opacity 暫為 0／1；這不是本批樣式變動。形狀、三色、display、間距與字級的比對分開列示，不把動畫瞬間誤判成色彩或半徑改動。

## 沒有現成案例的展示補驗

展示只掛載在瀏覽器記憶體，畫面明確標示「展示補驗」，完成後卸載。沒有新增展示路由或永久測試功能，沒有上傳檔案或寫入 API、資料庫，也沒有修改登入者、token 或授予權限。

| 展示 | 實際使用的程式 | 覆蓋與證據 |
| --- | --- | --- |
| 完成日、保固、下次行程今天 | 現有 plannedEndTag／warrantyTag／followUpTag ＋ ReminderTag | 依台灣當日產生 today，3 組從 Ant 4px 到 999px；字 #d46b08、底 #fff7e6、框 #ffd591，以及 padding／margin／display 全相同；`demo-fixtures.json/png/js` |
| 顏色與無邊框 | Ant Tag ＋ 本批 opt-in class | 13 種 color（含 undefined、default、success/error/processing）× bordered true/false，共 26 組只改半徑；同上 |
| 平台公司、系統帳號、平台模式角色 | 真正 CompaniesView、SystemUsersView、RolesView；獨立停用查詢的 QueryClient 及記憶體資料 | 8 個標籤覆蓋啟用／停用、系統、平台／公司；三色、borderless、間距相同，平台 API 請求為零；`before/after-platform-fixtures.json/png`、`platform-fixtures.js` |
| 發票預覽 | 真正 InvoicePreviewDrawer | 已作廢／開立中、目前這個專案／其他專案，保留 default／blue／green／orange；`before/after-demo-invoice-*.json/png` |
| 客戶／報價匯入 | 真正 ClientImportModal、QuoteImportModal 的展示預覽狀態 | 新增／更新／錯誤及品號 A／品名 B／數量 C；不選檔、不上傳、不正式匯入；`before/after-demo-client-import.*`、`before/after-demo-quote-import.*` |
| 議價低於成本 | 真正 QuoteFitTotalModal 的展示試算結果 | 低於成本紅色標籤；不呼叫試算 API、不按套用或儲存；`before/after-demo-fit-cost.*` |
| 辦公室 | 真正 OfficeSidePanel ＋ PresenceDot，記憶體訪客 | 訪客 A 為 999px；離線燈維持 50% 圓形，不進入辦公室或送訊息；`before/after-demo-office-visitor.*` |
| 分享狀態 | 真正 QuoteShareModal 的展示列表與一次性展示碼 | 五種分享狀態、需驗證碼、僅檢視及驗證碼文字；token prefix 仍 4px；不建立、撤銷或複製真實連結；`before/after-demo-quote-share.*` |
| 公開報價 | 真正 PublicQuotePortalView 的展示內容 | 狀態、分節 A 為 999px，品號 code-chip 仍 4px；不用真實公開 token，不簽回或下載；`before/after-demo-public-quote.*` |

這些是實際元件與展示輸入的檢查，不是對受限平台頁面的真實登入驗證。元件展示腳本保留於 `component-fixtures.js`，逐項 JSON 另記錄展示期間的 API 請求；本次上述展示沒有 API 請求。

## 檢查與限制

- Node `v24.15.0`：基線與最終 `npm run check:web` 均通過；54 個 Astro 檔案 0 errors、0 warnings、0 hints，`vue-tsc --noEmit` 通過。
- `npm run build:web` 通過，建置 19 頁；仍有既有大於 500 kB chunk 提示，未改打包設定。
- `git diff --check` 通過；未改後端、資料庫、API、權限、依賴或金額計算。
- 沒有平台管理員已登入工作階段，尚未驗證真實平台公司／系統帳號頁的認證、查詢和資料範圍。平台部分只做來源覆核與上述實際元件展示；沒有繞過登入。
- 沒有逐一建立所有停用帳號、低毛利、低成本或逾期邊界資料。既有資料未出現的條件以來源逐字比較、原配色組合及實際元件展示補驗，不能稱為所有業務分支的真實資料驗收。
- 附件類型 PDF／IMG／XLS／DOC／FILE、辦公室空位名牌等未在真實附件或完整 3D 場景逐類重現；這些元件檔案未修改，混合頁面的 B 類宣告與樣式也已逐字比對。沒有以新增附件或加入辦公室換取驗證資料。
- 本批僅驗證外形與保色，不代表對日期、帳務或權限功能重新完整驗收；沒有跑會寫資料的 smoke 或 demo reset。

## 安全回復與交付

本批已以 fast-forward 併入 main（`7a64ba4`），分支 `tony/display-tags-rounded` 仍保留在隔離工作區；併入時尚未推送到遠端。需撤回時，對本批實作 commit 使用 `git revert 7a64ba4`，可同時回復 opt-in class、共用半徑與三個手寫半徑；不要使用會清掉其他工作的 reset 或 checkout 覆蓋。

自己的 4342 由專用終端啟動，交付前停止並確認沒有 listener；既有 4341（PID 13019）與 API 5280（PID 44370）沒有重啟或停止。截圖和 JSON 留在 ignored backups 供主管覆核。

## 原生標籤宣告逐點索引

下列行號對應基準 main，這 85 個位置只增加 opt-in 形狀 class；所有舊 props、內容與事件保持原值。AppTag 根標籤另在 `apps/web/src/app/components/AppTag.vue:18`，手寫半徑在 `ProjectBillingTab.vue:758`、`ProjectFollowUpsTab.vue:399、431`。

| 檔案 | 原 main 標籤行號 | 宣告數 |
| --- | --- | --- |
| apps/web/src/app/components/InvoicePreviewDrawer.vue | 31, 32, 50, 51 | 4 |
| apps/web/src/app/components/NotificationBell.vue | 95, 100, 104 | 3 |
| apps/web/src/app/components/OrderPreviewDrawer.vue | 123, 127, 213, 231 | 4 |
| apps/web/src/app/components/ProfileModal.vue | 35, 36, 56, 59 | 4 |
| apps/web/src/app/components/QuotePreviewDrawer.vue | 71 | 1 |
| apps/web/src/app/components/ShipmentPreviewModal.vue | 49 | 1 |
| apps/web/src/pages/_components/DashboardView.vue | 34 | 1 |
| apps/web/src/pages/_components/PendingApprovalsCard.vue | 124, 142, 146 | 3 |
| apps/web/src/pages/_components/TargetPerformanceCard.vue | 147, 230 | 2 |
| apps/web/src/pages/admin/audit-logs/_components/AuditLogsView.vue | 159, 172, 185, 249 | 4 |
| apps/web/src/pages/admin/departments/_components/DepartmentsView.vue | 89 | 1 |
| apps/web/src/pages/admin/roles/_components/RolesView.vue | 143, 144 | 2 |
| apps/web/src/pages/admin/users/_components/UserPermissionsDrawer.vue | 136, 136, 136, 140 | 4 |
| apps/web/src/pages/admin/users/_components/UsersView.vue | 172, 173, 177, 184 | 4 |
| apps/web/src/pages/clients/_components/ClientImportModal.vue | 87 | 1 |
| apps/web/src/pages/clients/_components/ClientsView.vue | 101 | 1 |
| apps/web/src/pages/followups/_components/FollowUpsView.vue | 178, 179 | 2 |
| apps/web/src/pages/office/_components/OfficeSidePanel.vue | 58 | 1 |
| apps/web/src/pages/platform/companies/_components/CompaniesView.vue | 106 | 1 |
| apps/web/src/pages/platform/system-users/_components/SystemUsersView.vue | 116 | 1 |
| apps/web/src/pages/products/_components/ProductsView.vue | 95 | 1 |
| apps/web/src/pages/projects/detail/_components/OrderInvoicesSection.vue | 189, 192, 197, 221 | 4 |
| apps/web/src/pages/projects/detail/_components/OrderShipmentsSection.vue | 151, 191 | 2 |
| apps/web/src/pages/projects/detail/_components/ProjectBillingTab.vue | 269, 270, 315, 379, 447 | 5 |
| apps/web/src/pages/projects/detail/_components/ProjectDetailView.vue | 135 | 1 |
| apps/web/src/pages/projects/detail/_components/ProjectFollowUpsTab.vue | 176 | 1 |
| apps/web/src/pages/projects/detail/_components/ProjectOrdersTab.vue | 113 | 1 |
| apps/web/src/pages/projects/detail/_components/ProjectOverview.vue | 155, 169 | 2 |
| apps/web/src/pages/projects/detail/_components/ProjectProfitTab.vue | 278, 297, 385 | 3 |
| apps/web/src/pages/projects/detail/_components/ProjectQuotesTab.vue | 103, 104 | 2 |
| apps/web/src/pages/projects/detail/_components/ProjectWarrantiesTab.vue | 215 | 1 |
| apps/web/src/pages/projects/detail/_components/ShipmentFormModal.vue | 266, 333, 334 | 3 |
| apps/web/src/pages/projects/detail/_components/WarrantyTimeline.vue | 113 | 1 |
| apps/web/src/pages/q/_components/PublicQuotePortalView.vue | 235, 270 | 2 |
| apps/web/src/pages/quotes/_components/QuoteImportModal.vue | 212 | 1 |
| apps/web/src/pages/quotes/_components/QuotesView.vue | 94, 95 | 2 |
| apps/web/src/pages/quotes/edit/_components/QuoteEditorView.vue | 301, 302, 303 | 3 |
| apps/web/src/pages/quotes/edit/_components/QuoteFitTotalModal.vue | 204 | 1 |
| apps/web/src/pages/quotes/edit/_components/QuoteShareModal.vue | 153, 204, 205, 206 | 4 |
