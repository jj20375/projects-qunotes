/**
 * @file business-service.ts
 * 客戶管理、專案主檔與組織內部通訊錄 API。
 *
 * 安全原則：所有公司範圍與資料範圍（own / department / department_tree / company）均由後端依已驗證之 JWT 決定。
 */
import { apiRequest } from '@/shared/api/http-client';
import type { FollowUpFilter } from '@/shared/services/followup-service';

// ---------- 通訊錄 ----------

/**
 * 簡易通訊錄使用者資訊
 */
export interface DirectoryUser {
  /** 使用者 ID */
  userId: string;
  /** 顯示姓名 */
  displayName: string;
  /** 所屬部門 ID */
  departmentId: string | null;
  /** 所屬部門名稱 */
  departmentName: string | null;
}

/**
 * 通訊錄部門結構
 */
export interface DirectoryDepartment {
  /** 部門 ID */
  id: string;
  /** 上層部門 ID */
  parentId: string | null;
  /** 部門名稱 */
  name: string;
}

/**
 * 人員遠端搜尋（下拉選單用）
 *
 * @param query 查詢條件（關鍵字比對姓名與部門、包含/排除特定 ID、數量上限）
 * @returns 傳回符合條件之使用者清單
 */
export function searchDirectoryUsersApi(query: { keyword?: string; ids?: string[]; excludeIds?: string[]; limit?: number }): Promise<DirectoryUser[]> {
  return apiRequest<DirectoryUser[]>('/api/directory/users', { query });
}

/**
 * 取得通訊錄部門清單（供下拉選單或樹狀結構使用）
 *
 * @returns 傳回部門陣列
 */
export function listDirectoryDepartmentsApi(): Promise<DirectoryDepartment[]> {
  return apiRequest<DirectoryDepartment[]>('/api/directory/departments');
}

/** 選專案成員的名單（表格）：姓名、部門、角色；篩選與分頁都由後端處理。 */
export interface DirectoryMember extends DirectoryUser {
  roleId: string;
  roleName: string;
}

/** 通訊錄成員查詢參數 */
export type DirectoryMemberQuery = {
  keyword?: string;
  departmentId?: string;
  includeSubDepartments?: boolean;
  roleId?: string;
  excludeIds?: string[];
  page?: number;
  pageSize?: number;
};

/**
 * 分頁查詢公司通訊錄成員名單（成員選擇彈窗表格用）
 *
 * @param query 查詢與分頁條件
 * @returns 傳回分頁成員清單
 */
export function listDirectoryMembersApi(query: DirectoryMemberQuery): Promise<{ total: number; page: number; pageSize: number; items: DirectoryMember[] }> {
  return apiRequest('/api/directory/members', { query });
}

/**
 * 取得公司內部角色清單（下拉選單用）
 *
 * @returns 傳回角色 ID 與名稱陣列
 */
export function listDirectoryRolesApi(): Promise<{ id: string; name: string }[]> {
  return apiRequest<{ id: string; name: string }[]>('/api/directory/roles');
}

// ---------- 客戶 ----------

/**
 * 客戶列表列項目
 */
export interface ClientRow {
  /** 客戶 ID */
  id: string;
  /** 客戶代碼 */
  code: string;
  /** 客戶名稱 */
  name: string;
  /** 客戶簡稱 */
  shortName: string | null;
  /** 統一編號 */
  taxId: string | null;
  /** 聯絡電話 */
  phone: string | null;
  /** 客戶狀態：active 或 inactive */
  status: 'active' | 'inactive';
  /** 負責業務 ID */
  ownerUserId: string | null;
  /** 負責業務姓名 */
  ownerName: string | null;
  /** 客戶歸屬部門 ID */
  departmentId: string | null;
  /** 客戶歸屬部門名稱 */
  departmentName: string | null;
  /** 主要聯絡人姓名 */
  primaryContact: string | null;
  /** 關聯專案總數 */
  projectCount: number;
  /** 當前操作者是否具備修改權限 */
  canEdit: boolean;
}

/**
 * 客戶聯絡人明細
 */
export interface ClientContact {
  /** 聯絡人 ID */
  id?: string;
  /** 姓名 */
  name: string;
  /** 職稱 */
  title?: string | null;
  /** 公司電話 */
  phone?: string | null;
  /** 行動電話 */
  mobile?: string | null;
  /** 電子郵件信箱 */
  email?: string | null;
  /** 是否為主要聯絡人 */
  isPrimary: boolean;
  /** 備註說明 */
  note?: string | null;
}

/**
 * 客戶主檔完整詳細資料
 */
export interface ClientDetail {
  id: string;
  code: string;
  name: string;
  shortName: string | null;
  taxId: string | null;
  parentClientId: string | null;
  parentName: string | null;
  industry: string | null;
  phone: string | null;
  fax: string | null;
  email: string | null;
  address: string | null;
  invoiceTitle: string | null;
  invoiceAddress: string | null;
  paymentTerms: string | null;
  ownerUserId: string | null;
  ownerName: string | null;
  departmentId: string | null;
  departmentName: string | null;
  /** 只有具備全公司範圍權限之管理者可變更客戶所屬部門 */
  canChangeDepartment: boolean;
  status: 'active' | 'inactive';
  note: string | null;
  canEdit: boolean;
  canDelete: boolean;
  contacts: ClientContact[];
}

/** 客戶新增或修改輸入資料型別 */
export type ClientInput = Omit<ClientDetail, 'id' | 'parentName' | 'ownerName' | 'departmentName' | 'canChangeDepartment' | 'canEdit' | 'canDelete'>;

/** 通用分頁容器介面 */
export interface Paged<T> {
  total: number;
  page: number;
  pageSize: number;
  items: T[];
}

/**
 * 查詢客戶列表
 *
 * @param query 查詢條件（關鍵字、狀態、業務負責人、分頁）
 * @returns 傳回分頁客戶清單
 */
export function searchClientsApi(query: { keyword?: string; status?: string; ownerUserId?: string; page?: number; pageSize?: number }): Promise<Paged<ClientRow>> {
  return apiRequest<Paged<ClientRow>>('/api/clients', { query });
}

/**
 * 取得指定客戶完整明細主檔（含聯絡人清單）
 *
 * @param id 客戶唯一識別碼
 * @returns 傳回客戶詳細資訊
 */
export function getClientApi(id: string): Promise<ClientDetail> {
  return apiRequest<ClientDetail>(`/api/clients/${id}`);
}

/**
 * 新增客戶主檔
 *
 * @param body 客戶輸入資料
 * @returns 傳回新建立客戶 ID 與代碼
 */
export function createClientApi(body: Partial<ClientInput>): Promise<{ id: string; code: string }> {
  return apiRequest<{ id: string; code: string }>('/api/clients', { method: 'POST', body });
}

/**
 * 修改客戶主檔
 *
 * @param id 客戶識別碼
 * @param body 欲更新之客戶資料
 * @returns Promise<void>
 */
export function updateClientApi(id: string, body: Partial<ClientInput>): Promise<void> {
  return apiRequest(`/api/clients/${id}`, { method: 'PUT', body });
}

/**
 * 刪除客戶（若已有關聯專案或報價，後端將阻擋刪除）
 *
 * @param id 客戶識別碼
 * @returns Promise<void>
 */
export function deleteClientApi(id: string): Promise<void> {
  return apiRequest(`/api/clients/${id}`, { method: 'DELETE' });
}

// ---------- 專案 ----------

/** 專案搜尋條件 */
export interface ProjectSearchQuery {
  keyword?: string;
  status?: string[];
  dateField?: 'created' | 'start' | 'end';
  from?: string;
  to?: string;
  /** 金額區間比對的欄位：expected 預估、contract 成交（已接受報價合計）、order 訂單合計（沒有 orders:read 時後端忽略） */
  amountField?: 'expected' | 'contract' | 'order';
  amountMin?: number | null;
  amountMax?: number | null;
  clientId?: string;
  ownerUserId?: string;
  departmentId?: string;
  mine?: boolean;
  page?: number;
  pageSize?: number;
  sort?: string;
  desc?: boolean;
  followUp?: FollowUpFilter;
}

/** 專案列表列項目 */
export interface ProjectRow {
  id: string;
  projectNo: string;
  name: string;
  status: string;
  client: { id: string; code: string; name: string };
  departmentId: string | null;
  departmentName: string | null;
  owner: { id: string; displayName: string };
  /** 預計完成日（工期結束日）；工期起點一律是 orderDate */
  endDate: string | null;
  /** 下單日（YYYY-MM-DD）：有效訂單中最早的下單日期，與專案明細 overview.schedule.orderDate 同口徑；沒有有效訂單或沒有 orders:read 時為 null */
  orderDate: string | null;
  /** 實際完成日（YYYY-MM-DD，台灣日期）：目前處於已完成之後的階段時，最後一次從未完成改成已完成／保固中／已過保／已結案的日期，與 overview.schedule.completedOn 同口徑；沒有則為 null */
  completedOn: string | null;
  expectedAmount: number | null;
  contractAmount: number | null;
  contractTotal: number | null;
  /** 訂單合計（未稅）：未取消訂單的金額加總，與 overview.amounts.orderAmount 同口徑；不是報價單金額。沒有有效訂單或沒有 orders:read 時為 null */
  orderAmount: number | null;
  /** 訂單合計（含稅）；沒有有效訂單或沒有 orders:read 時為 null */
  orderTotal: number | null;
  currency: string;
  createdAt: string;
  memberCount: number;
  /** 最新一筆跟進紀錄的記錄時間；沒有 followups:read 時為 null */
  lastFollowUpAt: string | null;
  /** 下次聯絡日（YYYY-MM-DD）；沒有排定或沒有 followups:read 時為 null */
  nextFollowUpOn: string | null;
}

/** 專案查詢結果（含統計合計） */
export interface ProjectSearchResult extends Paged<ProjectRow> {
  statusCounts: Record<string, number>;
  sumExpectedAmount: number;
  sumContractAmount: number;
  /** 符合條件專案的訂單合計（未稅）；沒有 orders:read 時為 null */
  sumOrderAmount: number | null;
}

/** 專案參與成員 */
export interface ProjectMember {
  userId: string;
  displayName?: string;
  departmentName?: string | null;
  projectRole: 'manager' | 'member' | 'viewer';
}

/** 專案完整詳細主檔 */
export interface ProjectDetail {
  id: string;
  projectNo: string;
  name: string;
  status: string;
  client: { id: string; code: string; name: string; isDeleted: boolean };
  departmentId: string | null;
  departmentName: string | null;
  owner: { id: string; displayName: string };
  /** 預計完成日（工期結束日）；工期起點是 overview.schedule.orderDate */
  endDate: string | null;
  expectedAmount: number | null;
  contractAmount: number | null;
  contractTotal: number | null;
  currency: string;
  description: string | null;
  wonAt: string | null;
  closedAt: string | null;
  /** 最新一筆跟進紀錄的記錄時間；沒有 followups:read 時為 null */
  lastFollowUpAt: string | null;
  /** 下次聯絡日：所有待處理跟進紀錄中最早的約定日期（YYYY-MM-DD）；沒有待處理或沒有 followups:read 時為 null */
  nextFollowUpOn: string | null;
  /** 要做的事：最早那筆待處理跟進紀錄的主旨；沒有待處理時為 null */
  nextAction: string | null;
  /** 待處理的跟進紀錄筆數；沒有 followups:read 時為 null */
  pendingFollowUps: number | null;
  createdAt: string;
  updatedAt: string;
  myRole: string | null;
  canWrite: boolean;
  canManageMembers: boolean;
  canDelete: boolean;
  nextStatuses: string[];
  members: (ProjectMember & { displayName: string; addedAt: string })[];
  history: { fromStatus: string | null; toStatus: string; reason: string | null; changedAt: string; changedBy: string | null }[];
  summary: { orderTotal: number | null; invoicedTotal: number | null; activeWarranties: number | null };
  /** 上方資訊卡的整理資料（時程、保固、金額、待開發票、報價進度、未成案原因） */
  overview: ProjectOverview;
}

/** 保固彙總狀態：none 沒有保固書、done 全部完成，其餘同保固書狀態（多張取最需要處理的） */
export type ProjectWarrantyState = 'none' | 'done' | 'not_started' | 'active' | 'expiring' | 'note_outstanding';

/**
 * 專案明細上方資訊卡資料；後端只給原始數字與日期，tag 文字由 `shared/utils/project-overview.ts` 組。
 * 每一塊依對應資源的讀取權限決定，沒有權限時為 null。
 */
export interface ProjectOverview {
  /** 時程：下單日期（最早有效訂單；沒有 orders:read 為 null）、預計完成日（工期結束日）、實際完成日（最後一次從未完成改成已完成／保固中／已過保／已結案，只在完成之後的階段有值） */
  schedule: { orderDate: string | null; plannedEndDate: string | null; completedOn: string | null };
  /** 保固彙總：張數、最早開始日、最晚到期日、狀態、天數（剩餘、已過期或距開始）、是否有本票已取回；沒有 warranties:read 為 null */
  warranty: {
    count: number;
    startDate: string | null;
    endDate: string | null;
    state: ProjectWarrantyState;
    days: number | null;
    noteReturned: boolean;
  } | null;
  /** 金額：預估含稅（公司預設稅率換算，顯示用）、有效訂單未稅與含稅合計（沒有 orders:read 為 null） */
  amounts: { expectedTotal: number | null; orderAmount: number | null; orderTotal: number | null };
  /** 請款核對（含稅）：已出貨、已開票、待開發票、多開發票（開票超過出貨）；需同時有 orders:read 與 invoices:read */
  billing: { shipped: number; invoiced: number; pending: number; overInvoiced: number } | null;
  /** 評估中專案的最新報價；沒有報價、不是評估中或沒有 quotes:read 時為 null */
  quoteProgress: { quoteNo: string; revisionNo: number; status: string; sentAt: string | null } | null;
  /** 未成案專案最近一次改為未成案的原因與時間；其他狀態為 null */
  lostReason: { reason: string | null; changedAt: string } | null;
}

/** 專案表單輸入結構 */
export interface ProjectInput {
  name: string;
  clientId: string;
  departmentId?: string | null;
  ownerUserId?: string | null;
  /** 預計完成日；工期起點由最早的有效訂單決定，不由表單填寫 */
  endDate?: string | null;
  expectedAmount?: number | null;
  contractAmount?: number | null;
  contractTotal?: number | null;
  description?: string | null;
  members?: ProjectMember[];
}

/**
 * 條件搜尋與分頁查詢專案列表
 *
 * @param query 查詢條件物件
 * @returns 傳回分頁列表與狀態統計
 */
export function searchProjectsApi(query: ProjectSearchQuery): Promise<ProjectSearchResult> {
  const params = new URLSearchParams();
  Object.entries(query).forEach(([key, value]) => {
    if (value === undefined || value === null || value === '') return;
    if (Array.isArray(value)) value.forEach((item) => params.append(key, item));
    else params.set(key, String(value));
  });
  return apiRequest(`/api/projects?${params}`);
}

/**
 * 取得指定專案完整詳細資料（包含階段統計與成員清單）
 *
 * @param id 專案識別碼
 * @returns 傳回專案詳細資訊
 */
export function getProjectApi(id: string): Promise<ProjectDetail> {
  return apiRequest<ProjectDetail>(`/api/projects/${id}`);
}

/**
 * 建立新專案
 *
 * @param body 專案輸入資料
 * @returns 傳回新建立專案 ID 與單號
 */
export function createProjectApi(body: ProjectInput): Promise<{ id: string; projectNo: string }> {
  return apiRequest<{ id: string; projectNo: string }>('/api/projects', { method: 'POST', body });
}

/**
 * 更新專案基本資料
 *
 * @param id 專案識別碼
 * @param body 欲更新之欄位資料
 * @returns Promise<void>
 */
export function updateProjectApi(id: string, body: ProjectInput): Promise<void> {
  return apiRequest(`/api/projects/${id}`, { method: 'PUT', body });
}

/**
 * 手動變更專案狀態（7 種狀態之間可任意切換；改為已結案需結案權限）
 *
 * @param id 專案識別碼
 * @param status 目標狀態代碼
 * @param reason 變更原因（改為未成案時必填）
 * @returns Promise<void>
 */
export function changeProjectStatusApi(id: string, status: string, reason?: string): Promise<void> {
  return apiRequest(`/api/projects/${id}/status`, { method: 'POST', body: { status, reason } });
}

/**
 * 刪除專案（若有報價或下游單據則不允許刪除）
 *
 * @param id 專案識別碼
 * @returns Promise<void>
 */
export function deleteProjectApi(id: string): Promise<void> {
  return apiRequest(`/api/projects/${id}`, { method: 'DELETE' });
}

/**
 * 整批更新專案參與成員清單與指派角色
 *
 * @param id 專案識別碼
 * @param members 成員清單與角色
 * @returns Promise<void>
 */
export function replaceProjectMembersApi(id: string, members: ProjectMember[]): Promise<void> {
  return apiRequest(`/api/projects/${id}/members`, { method: 'PUT', body: members.map(({ userId, projectRole }) => ({ userId, projectRole })) });
}
