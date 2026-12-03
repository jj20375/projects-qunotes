# 專案標籤衝突整合審閱紀錄

此整合原本在隔離分支 `tony/project-tags-merge-review` 審閱，已於 2026-12-03 以 merge commit `8fc6960`（`feat: 合併專案狀態與提醒標籤`）合併至 main；合併後的複查見文末「合併後複查」。

## 整合基準與 commit 格式

- main 基準：`b1bdcddc360a114b74125afb6120874744902943`，工作區乾淨；前次未提交工作已由 `336308417c7e42801549c474fab0f45d503ff60d` 與 `b1bdcdd` 保全。
- 功能分支：`tony/quote-items-11-12`，提交 `c4ea8a53775b3827880c3221fbf21d1fdcc65933`。
- 共用祖先：`32c58822f69563e187ad7e1ba132faa8debd9116`。
- `AGENTS.md` 第 11 點要求 Conventional Commits、繁體中文 subject、單一目的。待合併的 `fix: 統一專案狀態膠囊與提醒配色並移除建立日欄` 與 `refactor: 整併專案狀態與提醒標籤元件` 符合現行格式，沒有改寫既有 commit。
- 近期 merge `b8c141c` 使用 `feat: 合併專案跟進紀錄`，`b572dbb` 使用 `feat: 合併部門虛擬辦公室`；本次合併沿用同樣格式 `feat: 合併專案狀態與提醒標籤`。

## 三個衝突的處理

| 檔案 | main 內容 | 本批內容 | 整合方式 |
| --- | --- | --- | --- |
| `TodayTodoCard.vue` | 新增 `followUpWhen` 匯入及約定時間顯示 | 匯入 `ProjectTag`，替換專案狀態標籤 | 同時保留兩個匯入；`followUpWhen(record.nextFollowUpOn, record.nextFollowUpTime)` 與 main 欄位順序均保留，僅替換狀態標籤 |
| `ProjectFollowUpsTab.vue` | 待辦日期使用 `followUpWhen(row.nextFollowUpOn, row.nextFollowUpTime)` | 逾期與今天換成 `ReminderTag` | 保留 main 的日期時間函式；只替換兩個提醒標籤，時間軸原本的日期時間顯示也保留 |
| `ProjectOverview.vue` | 保固超過一張時顯示張數與重疊期間提示；帳務顯示多開發票 | 保固提醒換成 `ReminderTag` | 保留保固張數整行提示，再接新的提醒元件；main 帳務顯示區塊逐字保留，包括 `overInvoiced` 提示 |

其他自動整合內容已檢查：建立日日期篩選、今天文字與原生樣式、下次聯絡名稱均保留；列表移除建立日顯示欄及專案編號降冪屬於已核准的原功能分支內容。

## 驗證

- 原功能分支與整合候選均使用 Node `v24.15.0` 重新執行 `npm run check:web`、`npm run build:web`，全部成功；型別檢查 54 個 Astro 檔案，0 errors、0 warnings、0 hints，`vue-tsc --noEmit` 成功，建置 19 頁。
- 建置仍有大於 500 kB chunk 提示，未調整打包策略。
- `git diff --cached --check` 通過，索引沒有未解衝突。
- 五項保留檢查全數通過：首頁約定時間、待辦與時間軸約定時間、main 帳務顯示區塊逐字一致、多張保固提示、後端／服務與首頁帳務檔案均未改變。
- 用候選 4342 與既有已登入 Orca 工作階段只讀驗證：首頁 P2026-0016 顯示 `2026-12-03 15:00` 及執行中膠囊；明細待辦與時間軸也顯示 `15:00`。
- 真實 P2026-0016 保留「多開發票 167,160（開票超過出貨，請追蹤）」與待開發票 82,950；沒有改動其計算邏輯或資料。
- 真實 P2026-0014 保留「共 2 張保固，期間可能重疊，見『保固書』頁籤」，與綠色剩餘天數提醒共存。
- 候選的上述帳務／約定時間與保固提示在 390px 手機寬度顯示正常，整頁寬度仍為 390px，沒有水平溢出。

檢查輸出、保留檢查 JSON 與四張候選畫面截圖位於原 lamprey 工作區的 `backups/project-tags-merge-20261203/`，可作為追蹤附件；登入後的畫面未納入 Git。

## 限制與安全範圍

- 本批原分支已有 390px 首頁、列表、明細、狀態歷程與 360px 狀態歷程的只讀補驗；此候選補驗衝突相關的手機畫面，沒有對全部頁面重新完整回歸。
- 其他角色仍無已登入且已授權的工作階段，未驗證 `own`／`department`／`department_tree` 資料範圍；沒有繞過登入或驗證碼。
- 沒有修改 main 工作區、資料庫、migration、帳務計算、API、權限或資料；沒有執行 smoke、demo reset 或資料清理。
- 初次共用依賴 symlink 的開發伺服器受到 Vite allow list 限制，已改為複製本機既有依賴到隔離工作區後完成只讀驗證；未修改專案設定。
- 自行啟動的 4342 已關閉，既有 4341／5280 未停止或重啟；沒有建立 PR 或推送遠端。
- 審閱期間 main 停在 `b1bdcdd`，合併時 main 沒有移動、工作區乾淨；合併保留兩個父提交（`b1bdcdd`、`c4ea8a5`），沒有改寫歷史。

## 合併後複查

- 逐檔比對 `b1bdcdd..8fc6960`：合併相對於 main 的差異只有本批的標籤元件替換（`ProjectTag`／`ReminderTag`）、列表移除建立日欄與改用專案編號排序，以及本批新增的元件、工具函式與文件；main 原有的約定時間、今日待辦欄位順序、自訂單號搜尋提示、多開發票提示與多張保固提示都沒有被刪改。
- 合併只動到 `apps/web` 與 `docs`，後端 API、migration、帳務計算與權限都沒有變動；列表預設排序鍵 `projectNo` 已在後端 `ProjectService` 的 `SortFields` 中。
- 合併後在 main 重新執行 `npm run check:web`：54 個 Astro 檔案 0 errors、0 warnings、0 hints，`vue-tsc` 通過；未重跑 `build:web`，也未再做畫面驗證。
