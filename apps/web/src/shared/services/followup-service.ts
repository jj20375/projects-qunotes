/**
 * @file followup-service.ts
 * 專案跟進紀錄 API 與顯示用工具。
 *
 * 跟進紀錄一律掛在專案下，可見範圍與專案相同。有約定日期的紀錄是待辦：待處理（pending）到完成為止都會提醒，
 * 一個專案可以同時有多筆；沒有約定日期的紀錄只是單純記錄（已完成、不提醒）。
 * 專案的「下次聯絡」是所有待處理中最早的約定日期，每次寫入後由後端重算並回傳 `project`，畫面用它更新，不自行推算。
 */
import { apiRequest } from '@/shared/api/http-client';

/** 跟進類型代碼 */
export type FollowUpType = 'call' | 'visit' | 'meeting' | 'email' | 'message' | 'other';

/** 跟進類型選項；順序即畫面上的按鈕順序 */
export const FOLLOW_UP_TYPES: { value: FollowUpType; label: string }[] = [
  { value: 'call', label: '電話' },
  { value: 'visit', label: '拜訪' },
  { value: 'meeting', label: '會議' },
  { value: 'email', label: 'Email' },
  { value: 'message', label: '訊息' },
  { value: 'other', label: '其他' },
];

/** 跟進紀錄的處理狀態：pending 待處理、done 已完成（沒有約定日期的單純記錄固定為 done） */
export type FollowUpStatus = 'pending' | 'done';

/** 處理狀態選項（篩選用） */
export const FOLLOW_UP_STATUSES: { value: FollowUpStatus; label: string }[] = [
  { value: 'pending', label: '待處理' },
  { value: 'done', label: '已完成' },
];

/** 專案列表的跟進狀態篩選值 */
export type FollowUpFilter = 'pending' | 'overdue' | 'none';

/** 專案列表的跟進狀態篩選選項 */
export const FOLLOW_UP_FILTERS: { value: FollowUpFilter; label: string }[] = [
  { value: 'pending', label: '待跟進' },
  { value: 'overdue', label: '已逾期' },
  { value: 'none', label: '沒有下次聯絡' },
];

/** 不算「待跟進」的專案狀態，與後端 FollowUpRules.InactiveProjectStatuses 相同 */
const INACTIVE_PROJECT_STATUSES = ['lost', 'closed'];

/** 人員摘要 */
export interface FollowUpUser {
  /** 使用者識別碼 */
  id: string;
  /** 顯示名稱 */
  displayName: string | null;
}

/** 一筆跟進紀錄 */
export interface FollowUp {
  /** 跟進紀錄識別碼 */
  id: string;
  /** 所屬專案識別碼 */
  projectId: string;
  /** 類型 */
  type: FollowUpType;
  /** 對象聯絡人識別碼 */
  contactId: string | null;
  /** 對象姓名 */
  contactName: string | null;
  /** 主旨 */
  summary: string;
  /** 內容 */
  content: string | null;
  /** 約定日期（YYYY-MM-DD）：與客戶約好要做主旨這件事的日期；沒有日期的紀錄只是單純記錄 */
  nextFollowUpOn: string | null;
  /** 約定時間（HH:mm:ss，台灣時間）；沒有指定時間為 null */
  nextFollowUpTime: string | null;
  /** 處理狀態：有約定日期時為待處理或已完成，單純記錄固定為已完成 */
  status: FollowUpStatus;
  /** 標示完成的時間；待處理、單純記錄或舊資料轉入時為 null */
  completedAt: string | null;
  /** 標示完成的人 */
  completedBy: FollowUpUser | null;
  /** 撰寫人 */
  createdBy: FollowUpUser;
  /** 建立時間（記錄時間，也是「最新一筆」的排序依據） */
  createdAt: string;
  /** 最後修改人；沒有修改過為 null */
  updatedBy: FollowUpUser | null;
  /** 最後更新時間 */
  updatedAt: string;
}

/** 專案目前的跟進狀態（後端重算：最新建立時間、最早的待處理約定日期） */
export interface FollowUpProjectState {
  /** 最新一筆的記錄時間 */
  lastFollowUpAt: string | null;
  /** 下次聯絡日（所有待處理中最早的約定日期，YYYY-MM-DD）；沒有待處理為 null */
  nextFollowUpOn: string | null;
  /** 要做的事：最早那筆待處理的主旨；沒有待處理時為 null */
  nextAction: string | null;
  /** 待處理的筆數 */
  pendingCount: number;
}

/** 新增或修改跟進紀錄的輸入 */
export type FollowUpInput = {
  type: FollowUpType;
  contactId: string | null;
  contactName: string | null;
  summary: string;
  content: string | null;
  /** 約定日期，選填：有日期是待辦（待處理），沒有日期只是單純記錄 */
  nextFollowUpOn: string | null;
  /** 約定時間（HH:mm），選填；沒有約定日期時後端會忽略 */
  nextFollowUpTime: string | null;
  /** 新增時順便標為已完成的同專案待處理紀錄 */
  completeIds?: string[];
};

/** 專案內列表結果 */
export interface ProjectFollowUpList {
  /** 是否可新增 */
  canCreate: boolean;
  /** 是否可修改（含標示完成、重新開啟） */
  canUpdate: boolean;
  /** 是否可刪除 */
  canDelete: boolean;
  /** 總筆數 */
  total: number;
  /** 目前頁碼 */
  page: number;
  /** 每頁筆數 */
  pageSize: number;
  /** 本頁紀錄（最新一筆在前） */
  items: FollowUp[];
  /** 這個專案全部的待處理紀錄（約定日期由近到遠），不受篩選與分頁影響 */
  pending: FollowUp[];
  /** 專案目前的跟進狀態 */
  project: FollowUpProjectState;
}

/** 跨專案總表的一列 */
export interface FollowUpRow extends FollowUp {
  /** 所屬專案摘要 */
  project: { id: string; projectNo: string; name: string; status: string; nextFollowUpOn: string | null } | null;
  /** 客戶名稱 */
  clientName: string | null;
}

/** 跨專案總表的查詢條件；全部由後端處理 */
export type FollowUpSearchQuery = {
  keyword?: string;
  type?: string;
  status?: FollowUpStatus;
  createdBy?: string;
  departmentId?: string;
  projectId?: string;
  from?: string;
  to?: string;
  page?: number;
  pageSize?: number;
  sort?: 'createdAt' | 'nextFollowUpOn';
  desc?: boolean;
};

/** 表單下拉選單用的聯絡人 */
export interface FollowUpContact {
  /** 聯絡人識別碼 */
  id: string;
  /** 姓名 */
  name: string;
  /** 職稱 */
  title: string | null;
}

/** 下次聯絡的提醒狀態 */
export interface FollowUpDue {
  /** none 沒有排定、inactive 專案已停止、overdue 逾期、today 今天、upcoming 之後 */
  state: 'none' | 'inactive' | 'overdue' | 'today' | 'upcoming';
  /** 與今天相差的天數（逾期為負數） */
  days: number;
}

/**
 * 取得跟進類型的中文名稱
 *
 * @param type 類型代碼
 * @returns 中文名稱；未知代碼原樣回傳
 */
export function followUpTypeLabel(type: string): string {
  return FOLLOW_UP_TYPES.find((option) => option.value === type)?.label ?? type;
}

/**
 * 組出約定日期的顯示文字；有約定時間時接在日期後面（只顯示到分）
 *
 * @param date 約定日期（YYYY-MM-DD）
 * @param time 約定時間（HH:mm 或 HH:mm:ss）
 * @returns 例如「2026-12-04 14:30」；沒有日期時為空字串
 */
export function followUpWhen(date: string | null | undefined, time: string | null | undefined): string {
  if (!date) return '';
  return time ? `${date} ${time.slice(0, 5)}` : date;
}

/**
 * 台灣時間的今天（與後端 BusinessTime.Today 相同的判斷基準）
 *
 * @returns YYYY-MM-DD
 */
export function taipeiToday(): string {
  return new Date(Date.now() + 8 * 3600_000).toISOString().slice(0, 10);
}

/**
 * 計算約定日期的提醒狀態（與後端專案列表的待跟進、逾期規則一致）
 *
 * @param nextFollowUpOn 約定日期或下次聯絡日（YYYY-MM-DD）
 * @param projectStatus 專案狀態
 * @returns 提醒狀態與相差天數
 */
export function followUpDue(nextFollowUpOn: string | null | undefined, projectStatus: string | null | undefined): FollowUpDue {
  if (!nextFollowUpOn) return { state: 'none', days: 0 };
  const days = Math.round((Date.parse(nextFollowUpOn) - Date.parse(taipeiToday())) / 86400_000);
  if (INACTIVE_PROJECT_STATUSES.includes(projectStatus ?? '')) return { state: 'inactive', days };
  return { state: days < 0 ? 'overdue' : days === 0 ? 'today' : 'upcoming', days };
}

/**
 * 查詢跨專案跟進紀錄總表
 *
 * @param query 篩選、排序與分頁條件
 * @returns 分頁結果
 */
export function listFollowUpsApi(query: FollowUpSearchQuery): Promise<{ total: number; page: number; pageSize: number; items: FollowUpRow[] }> {
  return apiRequest('/api/followups', { query: { ...query } });
}

/**
 * 查詢專案內的跟進紀錄
 *
 * @param projectId 專案識別碼
 * @param query 關鍵字、類型、處理狀態與分頁
 * @returns 分頁結果、寫入旗標、專案目前的跟進狀態與全部待處理紀錄
 */
export function listProjectFollowUpsApi(
  projectId: string,
  query: { keyword?: string; type?: string; status?: FollowUpStatus; page?: number; pageSize?: number } = {}
): Promise<ProjectFollowUpList> {
  return apiRequest(`/api/projects/${projectId}/followups`, { query: { ...query } });
}

/**
 * 查詢專案客戶的聯絡人（由後端依關鍵字搜尋，最多 20 筆）
 *
 * @param projectId 專案識別碼
 * @param keyword 姓名或職稱關鍵字
 * @returns 聯絡人清單
 */
export function listFollowUpContactsApi(projectId: string, keyword = ''): Promise<FollowUpContact[]> {
  return apiRequest(`/api/projects/${projectId}/followups/contacts`, { query: { keyword: keyword || undefined } });
}

/**
 * 新增跟進紀錄
 *
 * @param projectId 專案識別碼
 * @param input 紀錄內容
 * @returns 新紀錄與專案重算後的跟進狀態
 */
export function createFollowUpApi(projectId: string, input: FollowUpInput): Promise<{ item: FollowUp; project: FollowUpProjectState }> {
  return apiRequest(`/api/projects/${projectId}/followups`, { method: 'POST', body: input });
}

/**
 * 修改跟進紀錄
 *
 * @param id 跟進紀錄識別碼
 * @param input 紀錄內容
 * @returns 修改後的紀錄與專案重算後的跟進狀態
 */
export function updateFollowUpApi(id: string, input: FollowUpInput): Promise<{ item: FollowUp; project: FollowUpProjectState }> {
  return apiRequest(`/api/followups/${id}`, { method: 'PUT', body: input });
}

/**
 * 刪除跟進紀錄
 *
 * @param id 跟進紀錄識別碼
 * @returns 專案重算後的跟進狀態
 */
export function deleteFollowUpApi(id: string): Promise<{ project: FollowUpProjectState }> {
  return apiRequest(`/api/followups/${id}`, { method: 'DELETE' });
}

/**
 * 標示一筆待處理紀錄已完成（到期通知與待辦隨之消失）
 *
 * @param id 跟進紀錄識別碼
 * @returns 完成後的紀錄與專案重算後的跟進狀態
 */
export function completeFollowUpApi(id: string): Promise<{ item: FollowUp; project: FollowUpProjectState }> {
  return apiRequest(`/api/followups/${id}/complete`, { method: 'POST' });
}

/**
 * 把已完成的紀錄重新開啟為待處理（需要有約定日期）
 *
 * @param id 跟進紀錄識別碼
 * @returns 重新開啟後的紀錄與專案重算後的跟進狀態
 */
export function reopenFollowUpApi(id: string): Promise<{ item: FollowUp; project: FollowUpProjectState }> {
  return apiRequest(`/api/followups/${id}/reopen`, { method: 'POST' });
}

/** 今日待辦的區間 */
export type FollowUpTodoRange = 'overdue' | 'today' | 'upcoming';

/** 今日待辦區間選項；順序即畫面上的頁籤順序（即將到期＝明天起 7 天內） */
export const FOLLOW_UP_TODO_RANGES: { value: FollowUpTodoRange; label: string }[] = [
  { value: 'overdue', label: '已逾期' },
  { value: 'today', label: '今天' },
  { value: 'upcoming', label: '7 天內' },
];

/** 今日待辦的一列（一筆待處理的跟進紀錄；同一專案有多筆就有多列） */
export interface FollowUpTodoRow {
  /** 跟進紀錄識別碼 */
  id: string;
  /** 專案識別碼 */
  projectId: string;
  /** 專案編號 */
  projectNo: string;
  /** 專案名稱 */
  name: string;
  /** 專案狀態 */
  status: string;
  /** 客戶簡稱，沒有簡稱時為客戶名稱 */
  clientName: string;
  /** 約定日期（YYYY-MM-DD） */
  nextFollowUpOn: string;
  /** 約定時間（HH:mm:ss）；沒有指定時間為 null */
  nextFollowUpTime: string | null;
  /** 要做的事：這筆跟進紀錄的主旨 */
  nextAction: string;
  /** 跟進類型 */
  type: FollowUpType;
  /** 對象姓名 */
  contactName: string | null;
  /** 記錄時間（ISO 8601） */
  createdAt: string;
  /** 專案負責人 */
  owner: FollowUpUser;
}

/** 今日待辦結果；counts 是三個區間各自的待辦筆數，不受目前區間影響 */
export interface FollowUpTodoList {
  /** 目前區間的總筆數 */
  total: number;
  /** 頁碼 */
  page: number;
  /** 每頁筆數 */
  pageSize: number;
  /** 各區間件數 */
  counts: Record<FollowUpTodoRange, number>;
  /** 本頁的待辦 */
  items: FollowUpTodoRow[];
}

/**
 * 查詢今日待辦（區間、是否只看自己的與分頁都由後端處理）
 *
 * @param query 區間、是否只看自己的（預設是）與分頁
 * @returns 目前區間的專案與各區間件數
 */
export function listFollowUpTodoApi(query: { range: FollowUpTodoRange; mine: boolean; page: number; pageSize: number }): Promise<FollowUpTodoList> {
  return apiRequest('/api/followups/todo', { query: { ...query } });
}
