/** @file 專案狀態與提醒標籤的指定色碼；僅供已確認的專案頁面使用。 */

/** 膠囊標籤的底色、文字與邊框色。 */
export const PROJECT_TAG_PALETTE = {
  purple: { backgroundColor: '#F9F0FF', color: '#531DAB', borderColor: '#D3ADF7' },
  lost: { backgroundColor: '#FFFFFF', color: 'rgba(0,0,0,0.88)', borderColor: '#595959' },
  blue: { backgroundColor: '#E6F4FF', color: '#0958D9', borderColor: '#91CAFF' },
  gold: { backgroundColor: '#FFFBE6', color: '#D48806', borderColor: '#FFE58F' },
  green: { backgroundColor: '#F6FFED', color: '#389E0D', borderColor: '#B7EB8F' },
  red: { backgroundColor: '#FFF1F0', color: '#CF1322', borderColor: '#FFA39E' },
  closed: { backgroundColor: '#FAFAFA', color: '#595959', borderColor: '#D9D9D9' },
  orange: { backgroundColor: '#FFF7E6', color: '#D46B08', borderColor: '#FFD591' },
  default: { backgroundColor: '#FAFAFA', color: 'rgba(0,0,0,0.88)', borderColor: '#D9D9D9' },
} as const;

/** 專案膠囊可用的色彩名稱。 */
export type ProjectTagTone = keyof typeof PROJECT_TAG_PALETTE;

/** 七種專案狀態的膠囊配色。 */
export const PROJECT_STATUS_TONES: Record<string, ProjectTagTone> = {
  evaluating: 'purple',
  lost: 'lost',
  in_progress: 'blue',
  completed: 'gold',
  under_warranty: 'green',
  warranty_expired: 'red',
  closed: 'closed',
};
