/** @file 專案狀態與提醒標籤的指定色碼；僅供已確認的專案頁面使用。 */

import type { AppTagTone } from './app-tags';

/** 七種專案狀態的膠囊配色。 */
export const PROJECT_STATUS_TONES: Readonly<Partial<Record<string, AppTagTone>>> = {
  evaluating: 'purple',
  lost: 'lost',
  in_progress: 'blue',
  completed: 'gold',
  under_warranty: 'green',
  warranty_expired: 'red',
  closed: 'closed',
};
