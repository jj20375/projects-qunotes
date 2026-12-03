/** @file 已核准專案畫面共用的標籤色碼與提醒語意；不影響其他模組。 */

/** 膠囊標籤的底色、文字與邊框色。 */
export const APP_TAG_PALETTE = {
  purple: { backgroundColor: '#F9F0FF', color: '#531DAB', borderColor: '#D3ADF7' },
  lost: { backgroundColor: '#FFFFFF', color: 'rgba(0,0,0,0.88)', borderColor: '#595959' },
  blue: { backgroundColor: '#E6F4FF', color: '#0958D9', borderColor: '#91CAFF' },
  gold: { backgroundColor: '#FFFBE6', color: '#D48806', borderColor: '#FFE58F' },
  green: { backgroundColor: '#F6FFED', color: '#389E0D', borderColor: '#B7EB8F' },
  red: { backgroundColor: '#FFF1F0', color: '#CF1322', borderColor: '#FFA39E' },
  closed: { backgroundColor: '#FAFAFA', color: '#595959', borderColor: '#D9D9D9' },
  orange: { backgroundColor: '#FFF7E6', color: '#D46B08', borderColor: '#FFD591' },
  default: { backgroundColor: '#FAFAFA', color: '#595959', borderColor: '#D9D9D9' },
} as const;

/** 共用膠囊可用的色彩名稱。 */
export type AppTagTone = keyof typeof APP_TAG_PALETTE;

/** 提醒語意與配色；今天維持原生 Ant Design 橘色外觀。 */
export const REMINDER_TAG_TONES = {
  overdue: 'red',
  upcoming: 'orange',
  'not-due': 'blue',
  'warranty-remaining': 'green',
  neutral: 'default',
  today: 'orange',
} as const satisfies Record<string, AppTagTone>;

/** 提醒標籤的語意，不負責日期或門檻判斷。 */
export type ReminderTagVariant = keyof typeof REMINDER_TAG_TONES;
