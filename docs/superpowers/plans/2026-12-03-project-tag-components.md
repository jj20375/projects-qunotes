# 專案標籤元件整併計畫

**目標：** 依已核准設計完成第一批專案狀態與提醒標籤整併。

**架構：** `AppTag` 統一膠囊樣式與今天原生外觀，`StatusTag` 顯示圓點，`ReminderTag` 依提醒語意選色且不顯示圓點，`ProjectTag` 僅轉換專案狀態文字與色彩。

**技術：** Astro、Vue 3、TypeScript、Ant Design Vue、Node 24.15.0。

## 限制

- 延續 `tony/quote-items-11-12`，保留既存未追蹤 `package-lock.json`。
- 只改首頁待辦的專案狀態、專案列表、明細摘要、狀態歷程與跟進待辦提醒；不改跟進狀態與其他模組。
- 提醒門檻、日期計算、金額、權限、API 與資料均維持現況。
- 未知與歷史狀態保留文字並採灰色；依據既有 `2026-12-03-project-tags.md`。
- 今天統一 `today` variant，保留 Ant Design 橘色外觀；不全域覆寫 `.ant-tag`。
- 瀏覽器使用 4342 與既有登入工作階段，只讀真實資料；固定展示資料只在瀏覽器記憶體補驗。

## 執行步驟

- [x] 新增 `app-tags.ts`、`AppTag.vue`、`StatusTag.vue`、`ReminderTag.vue`；`ProjectTag.vue` 改薄 wrapper，未知狀態使用灰色。
- [x] `project-overview.ts` 的時程、保固與下次行程輸出語意 variant，三處明細改用 `ReminderTag`，保留報價進度輸出。
- [x] 首頁專案狀態改用 `ProjectTag`；列表今天與跟進待辦提醒改用 `ReminderTag`。
- [x] Node 24 執行 `npm run check:web`、`npm run build:web`。
- [x] 4342 只讀驗證首頁、列表、明細、狀態歷程，固定展示資料補驗已過保、灰色 fallback 與提醒各分支，存檔截圖與報告。
- [x] 停止自行啟動的 4342，確認 4341、5280 未受影響；檢查範圍後完整提交，不開 PR、不合併。

驗證結果與未驗證項目見 [驗證紀錄](../../verification/2026-12-03-project-tags.md)。
