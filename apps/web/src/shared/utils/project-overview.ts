/**
 * @file project-overview.ts
 * 專案明細上方資訊卡的 tag 與提示詞組字：依專案狀態與後端回傳的日期、天數決定文字與顏色。
 * 提醒輸出共用語意；今天的標籤保留既有 Ant Design 顏色。
 */
import { followUpDue, taipeiToday } from '@/shared/services/followup-service';
import type { ProjectOverview } from '@/shared/services/business-service';
import { quoteStatusLabel } from '@/shared/types/business';
import type { AppTagTone, ReminderTagVariant } from '@/shared/utils/app-tags';

/** 資訊卡報價進度的標籤，保留該區既有 Ant Design 配色。 */
export interface OverviewTag {
  /** 顯示文字 */
  text: string;
  /** 報價進度色彩名稱。 */
  color: AppTagTone;
}

/** 明細提醒的文字與語意；日期及門檻仍由既有函式決定。 */
export interface OverviewReminder {
  /** 顯示文字。 */
  text: string;
  /** 提醒語意，今天統一由 today 保留原本的 Ant Design 顏色。 */
  variant: ReminderTagVariant;
}

/** 專案進入這些狀態就算完工，會帶出「實際完成日」；在它們之間切換不改變日期，改回其他狀態則清空。與後端 ProjectScheduleRules 一致。 */
export const COMPLETION_STATUSES: readonly string[] = ['completed', 'under_warranty', 'warranty_expired', 'closed'];

/**
 * 距今天（台灣日期）幾天；過去的日期為負數。
 *
 * @param date 日期（YYYY-MM-DD）
 * @returns 相差天數
 */
export function daysFromToday(date: string): number {
  return Math.round((Date.parse(date) - Date.parse(taipeiToday())) / 86400_000);
}

/**
 * 完工期限天數：預計完成日 − 下單日期。
 *
 * @param orderDate 下單日期
 * @param plannedEndDate 預計完成日
 * @returns 天數；任一日期缺少時為 null
 */
export function durationDays(orderDate: string | null, plannedEndDate: string | null): number | null {
  if (!orderDate || !plannedEndDate) return null;
  return Math.round((Date.parse(plannedEndDate) - Date.parse(orderDate)) / 86400_000);
}

/**
 * 預計完成日的 tag：只在執行中且尚未完成時提醒剩餘或逾期天數。
 *
 * @param schedule 時程資料
 * @param status 專案狀態
 * @returns tag；不需要提醒時為 null
 */
export function plannedEndTag(schedule: ProjectOverview['schedule'], status: string): OverviewReminder | null {
  if (status !== 'in_progress' || !schedule.plannedEndDate || schedule.completedOn) return null;
  const days = daysFromToday(schedule.plannedEndDate);
  if (days < 0) return { text: `逾期 ${-days} 天`, variant: 'overdue' };
  if (days === 0) return { text: '今天到期', variant: 'today' };
  return { text: `還有 ${days} 天`, variant: days <= 14 ? 'upcoming' : 'not-due' };
}

/**
 * 保固期間的 tag（多張保固書時後端已取最需要處理的狀態）。
 *
 * @param warranty 保固彙總
 * @param status 專案狀態
 * @returns tag；評估中、未成案沒有保固書時不顯示
 */
export function warrantyTag(warranty: ProjectOverview['warranty'], status: string): OverviewReminder | null {
  if (!warranty) return null;
  const days = warranty.days ?? 0;
  switch (warranty.state) {
    case 'none':
      return status === 'in_progress' || status === 'completed' ? { text: '尚未上傳保固書', variant: 'neutral' } : null;
    case 'note_outstanding':
      return { text: `已過保 ${days} 天・本票未取回`, variant: 'overdue' };
    case 'expiring':
      return { text: days === 0 ? '今天到期' : `剩 ${days} 天到期`, variant: days === 0 ? 'today' : 'upcoming' };
    case 'active':
      return { text: `剩 ${days} 天到期`, variant: 'warranty-remaining' };
    case 'not_started':
      return { text: `${days} 天後開始`, variant: 'not-due' };
    default:
      return { text: warranty.noteReturned ? '保證本票已取回' : '保固已結束', variant: 'neutral' };
  }
}

/**
 * 下次行程的 tag：未排定、逾期、今天或剩餘天數；專案已停止（未成案、已結案）時不再提醒。
 *
 * @param nextFollowUpOn 下次聯絡日
 * @param status 專案狀態
 * @returns tag
 */
export function followUpTag(nextFollowUpOn: string | null, status: string): OverviewReminder {
  const due = followUpDue(nextFollowUpOn, status);
  switch (due.state) {
    case 'none':
      return { text: '未排定', variant: 'neutral' };
    case 'inactive':
      return { text: '已停止提醒', variant: 'neutral' };
    case 'overdue':
      return { text: `逾期 ${-due.days} 天`, variant: 'overdue' };
    case 'today':
      return { text: '今天', variant: 'today' };
    default:
      return { text: `還有 ${due.days} 天`, variant: 'not-due' };
  }
}

/**
 * 評估中專案的報價進度提示。
 *
 * @param progress 最新報價（沒有報價為 null）
 * @returns 標題（報價單號）與狀態 tag
 */
export function quoteProgressTag(progress: ProjectOverview['quoteProgress']): { title: string; tag: OverviewTag } {
  if (!progress) return { title: '—', tag: { text: '尚未報價', color: 'default' } };
  const title = progress.revisionNo > 0 ? `${progress.quoteNo}-R${progress.revisionNo}` : progress.quoteNo;
  if (progress.status === 'sent' && progress.sentAt) {
    // sentAt 是 UTC 時間，先換成台灣日期再算天數，避免半夜送出的報價差一天。
    const sentOn = new Date(Date.parse(progress.sentAt) + 8 * 3600_000).toISOString().slice(0, 10);
    const days = -daysFromToday(sentOn);
    return { title, tag: { text: days > 0 ? `已送出 ${days} 天` : '今天送出', color: days >= 7 ? 'orange' : 'blue' } };
  }
  const color = progress.status === 'pending_approval' ? 'orange' : progress.status === 'approved' ? 'blue' : 'default';
  return { title, tag: { text: quoteStatusLabel(progress.status), color } };
}

/**
 * 待開發票區塊的狀態 tag。
 *
 * 「已全部開票」必須建立在「有出貨」之上：沒有出貨也沒有開票時 pending 也是 0，
 * 若只看 pending 會誤報已全部開票；開票超過出貨時另有「多開發票」提示，不再貼已全部開票。
 *
 * @param billing 出貨與開票彙總
 * @returns 要顯示的 tag；沒有出貨（或開票異常）時為 null，表示不顯示 tag
 */
export function billingTag(billing: NonNullable<ProjectOverview['billing']>): OverviewTag | null {
  if (billing.pending > 0) return { text: '待開發票', color: 'orange' };
  if (billing.shipped > 0 && billing.overInvoiced === 0) return { text: '已全部開票', color: 'default' };
  return null;
}
