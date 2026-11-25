/**
 * @file dashboard-service.ts
 * 營運戰情 Dashboard 與公司系統參數 API。
 *
 * 金額指標具有權限保護：若無 dashboard:view_amount 權限，後端將回傳 null。
 */
import { apiRequest } from '@/shared/api/http-client';
import { putToFileServer, type UploadSession } from '@/shared/services/document-service';

/** 營運指標衡量口徑：accepted（報價成交）、orders（訂單）、invoiced（已開發票） */
export type DashboardMetric = 'accepted' | 'orders' | 'invoiced';
type Money = number | null;

/** 應收帳款帳齡區間代碼（5 區間加總逾期篩選）。 */
export type AgingBucketKey = 'current' | 'd1_30' | 'd31_60' | 'd61_90' | 'd90_plus';
/** 應收帳款帳齡篩選條件。 */
export type AgingFilterKey = AgingBucketKey | 'overdue';

/** 單一帳齡區間統計。 */
export interface DashboardAgingBucket {
  key: AgingBucketKey;
  label: string;
  count: number;
  amount: Money;
}

/** 逾期應收高風險客戶摘要。 */
export interface DashboardOverdueClient {
  clientId: string;
  clientName: string;
  overdueCount: number;
  overdueAmount: Money;
  maxOverdueDays: number;
}

/** 業績目標達成進度摘要。 */
export interface DashboardTargetSummary {
  scopeType: 'company' | 'department' | 'user';
  scopeLabel: string;
  annualTarget: Money;
  annualRate: number;
  annualGap: Money;
  quarterTargets: Money[];
  currentQuarterTarget: Money;
  currentQuarterRate: number | null;
  projectedRate: number | null;
}

/**
 * 戰情儀表板彙整數據
 */
export interface DashboardSummary {
  /** 統計會計年度 */
  fiscalYear: number;
  /** 會計年度起始月份（1~12） */
  fiscalYearStartMonth: number;
  /** 是否為當前即時年度 */
  isCurrentYear: boolean;
  /** 當前選取的統計口徑 */
  metric: DashboardMetric;
  /** 當前操作者是否具備檢視金額權限 */
  canViewAmount: boolean;
  /** 各月份標籤陣列 */
  monthLabels: string[];
  /** 當前月份索引 */
  currentMonthIndex: number | null;
  /** 12 個月趨勢圖數據（今年與去年同期） */
  trend: { thisYear: Money[]; lastYear: Money[] };
  /** 季度比較數據（今年與去年） */
  quarters: { thisYear: Money[]; lastYear: Money[] };
  /** KPI 指標彙總 */
  kpi: { yearTotal: Money; yearToDate: Money; lastYearToDate: Money; growthRate: number | null; currentQuarter: Money; currentQuarterNo: number | null; currentMonth: Money };
  /** 業績目標達成率（未設定目標時為 null） */
  target: DashboardTargetSummary | null;
  /** 待核准報價件數（不具核准權限時為 null） */
  pendingApprovalsCount: number | null;
  /** 各衡量口徑之全年度總計 */
  totals: Record<DashboardMetric, Money>;
  /** 專案漏斗分析與贏率統計 */
  projects: { statusCounts: Record<string, number>; active: number; createdThisYear: number; createdMonthly: number[]; won: number; lost: number; winRate: number | null };
  /** 業務人員業績排行（無權限時為 null） */
  ranking: { ownerUserId: string; name: string; amount: Money; count: number }[] | null;
  /** 即將到期保固提醒 */
  expiringWarranties: { count: number } | null;
  /** 應收未收、帳齡分布與逾期高風險客戶 */
  receivables: {
    count: number;
    overdueCount: number;
    outstanding: Money;
    overdue: Money;
    aging: DashboardAgingBucket[];
    topOverdueClients: DashboardOverdueClient[];
  } | null;
}

/**
 * 取得營運戰情 Dashboard 彙整數據
 *
 * @param query 查詢條件（年度、口徑、部門與負責業務篩選）
 * @returns 傳回儀表板彙整資訊
 */
export function getDashboardApi(query: { year?: number; metric: DashboardMetric; departmentId?: string; ownerUserId?: string }): Promise<DashboardSummary> {
  return apiRequest<DashboardSummary>('/api/dashboard/summary', { query });
}

/** 應收帳款清單的一列 */
export interface DashboardReceivable {
  id: string;
  invoiceNo: string;
  dueDate: string | null;
  outstanding: Money;
  isOverdue: boolean;
  overdueDays: number;
  agingBucket: AgingBucketKey;
  projectId: string;
  projectNo: string;
  projectName: string;
  clientName: string;
}

/** 待核准報價清單的一列 */
export interface DashboardPendingApproval {
  id: string;
  quoteNo: string;
  revisionNo: number;
  title: string | null;
  clientName: string;
  currency: string;
  netAmount: number;
  discountAmount: number;
  total: number;
  grossMargin: Money;
  grossMarginRate: number | null;
  hasBelowCostItem: boolean;
  submittedByName: string | null;
  submittedAt: string | null;
  projectId: string;
  projectNo: string;
  projectName: string;
}

/** 即將到期保固清單的一列 */
export interface DashboardWarranty {
  id: string;
  warrantyNo: string;
  subject: string;
  endDate: string;
  projectId: string;
  projectNo: string;
  projectName: string;
  clientName: string;
}

/** Dashboard 清單的查詢條件：與 Summary 相同的部門、負責業務篩選，加上分頁。 */
export type DashboardListQuery = {
  departmentId?: string;
  ownerUserId?: string;
  keyword?: string;
  page: number;
  pageSize: number;
};

interface DashboardPage<T> {
  total: number;
  page: number;
  pageSize: number;
  items: T[];
}

/** 待核准報價分頁回應（含操作者是否具成本檢視權）。 */
export interface DashboardPendingApprovalsPage extends DashboardPage<DashboardPendingApproval> {
  canViewCost: boolean;
}

/**
 * 取得應收帳款（已開立且未收齊的發票）分頁清單
 *
 * @param query 部門、負責業務篩選、帳齡區間與分頁
 * @returns 傳回 { total, page, pageSize, items }
 */
export function listDashboardReceivablesApi(query: DashboardListQuery & { agingBucket?: AgingFilterKey }): Promise<DashboardPage<DashboardReceivable>> {
  return apiRequest<DashboardPage<DashboardReceivable>>('/api/dashboard/receivables', { query });
}

/**
 * 取得待核准報價單分頁清單（老闆首頁快捷工作台）
 *
 * @param query 部門、負責業務篩選與分頁
 * @returns 傳回待核准報價分頁物件
 */
export function listDashboardPendingApprovalsApi(query: DashboardListQuery): Promise<DashboardPendingApprovalsPage> {
  return apiRequest<DashboardPendingApprovalsPage>('/api/dashboard/pending-approvals', { query });
}

/**
 * 取得 90 天內到期保固的分頁清單
 *
 * @param query 部門、負責業務篩選與分頁
 * @returns 傳回 { total, page, pageSize, items }
 */
export function listDashboardExpiringWarrantiesApi(query: DashboardListQuery): Promise<DashboardPage<DashboardWarranty>> {
  return apiRequest<DashboardPage<DashboardWarranty>>('/api/dashboard/expiring-warranties', { query });
}

/** 單一業績目標季度金額 */
export interface SalesTargetQuarters {
  q1: number;
  q2: number;
  q3: number;
  q4: number;
  annual: number;
}

/** 部門業績目標列 */
export interface DepartmentSalesTargetRow extends SalesTargetQuarters {
  targetId: string;
  parentId: string | null;
  name: string;
}

/** 個人業務業績目標列 */
export interface UserSalesTargetRow extends SalesTargetQuarters {
  targetId: string;
  name: string;
  account: string;
  departmentName: string | null;
}

/** 年度業績目標查詢結果 */
export interface SalesTargetsResponse {
  fiscalYear: number;
  fiscalYearStartMonth: number;
  metric: DashboardMetric;
  company: SalesTargetQuarters;
  departments: DepartmentSalesTargetRow[];
  users: UserSalesTargetRow[];
}

/** 儲存單筆業績目標輸入 */
export interface SalesTargetRowInput {
  scopeType: 'company' | 'department' | 'user';
  targetId?: string | null;
  q1: number;
  q2: number;
  q3: number;
  q4: number;
}

/**
 * 取得指定年度與衡量口徑的全公司、部門與業務業績目標設定。
 *
 * @param query 年度與衡量口徑
 * @returns 業績目標完整設定資料
 */
export function getSalesTargetsApi(query: { year?: number; metric: DashboardMetric }): Promise<SalesTargetsResponse> {
  return apiRequest<SalesTargetsResponse>('/api/admin/sales-targets', { query });
}

/**
 * 批次儲存指定年度與衡量口徑的業績目標設定。
 *
 * @param body 年度、口徑與各層級四季目標清單
 * @returns Promise<void>
 */
export function saveSalesTargetsApi(body: { fiscalYear: number; metric: DashboardMetric; items: SalesTargetRowInput[] }): Promise<void> {
  return apiRequest('/api/admin/sales-targets', { method: 'PUT', body });
}

/** 部門／個人業績目標達成總覽檢視維度 */
export type TargetPerformanceDimension = 'department' | 'user';

/** 單筆部門或個人業績目標達成列 */
export interface TargetPerformanceRow {
  /** 部門 ID 或使用者 ID */
  targetId: string;
  /** 部門名稱或業務顯示姓名 */
  name: string;
  /** 個人帳號（依部門時為 null） */
  account: string | null;
  /** 所屬部門名稱（依部門時為 null） */
  departmentName: string | null;
  /** 年度目標（無檢視金額權限或未設目標時為 null） */
  annualTarget: number | null;
  /** 年度實績（無檢視金額權限時為 null） */
  annualActual: number | null;
  /** 年度達成率（%）；未設目標為 null */
  annualRate: number | null;
  /** 尚差金額；未設目標或無金額權限為 null */
  annualGap: number | null;
  /** 本季目標 */
  currentQuarterTarget: number | null;
  /** 本季實績 */
  currentQuarterActual: number | null;
  /** 本季達成率（%） */
  currentQuarterRate: number | null;
  /** 預估年底達成率（%） */
  projectedRate: number | null;
  /** 符合口徑之成交／接單／開票筆數 */
  count: number;
}

/** 部門或個人業績目標達成總覽分頁回應 */
export interface TargetPerformanceResponse {
  dimension: TargetPerformanceDimension;
  fiscalYear: number;
  metric: DashboardMetric;
  isCurrentYear: boolean;
  currentQuarterNo: number | null;
  canViewAmount: boolean;
  total: number;
  withTargetCount: number;
  achievedCount: number;
  page: number;
  pageSize: number;
  items: TargetPerformanceRow[];
}

/**
 * 查詢部門或個人業務之年度／本季業績目標達成總覽（支援後端搜尋、排序與分頁）。
 *
 * @param query 年度、口徑、維度、部門／業務篩選、關鍵字、排序與分頁條件
 * @returns 目標達成總覽分頁回應
 */
export function listDashboardTargetPerformanceApi(query: {
  year?: number;
  metric?: DashboardMetric;
  departmentId?: string;
  ownerUserId?: string;
  dimension: TargetPerformanceDimension;
  keyword?: string;
  sort?: string | null;
  desc?: boolean;
  page?: number;
  pageSize?: number;
}): Promise<TargetPerformanceResponse> {
  return apiRequest<TargetPerformanceResponse>('/api/dashboard/target-performance', {
    query: {
      year: query.year,
      metric: query.metric,
      departmentId: query.departmentId,
      ownerUserId: query.ownerUserId,
      dimension: query.dimension,
      keyword: query.keyword?.trim() || undefined,
      sort: query.sort || undefined,
      desc: query.desc,
      page: query.page,
      pageSize: query.pageSize,
    },
  });
}

/**
 * 獨立取得案件狀態統計（供首頁「案件狀態」卡片局部篩選部門／業務）。
 *
 * @param query 年度、部門與負責業務篩選
 * @returns 案件各狀態件數與成交統計
 */
export function getDashboardProjectStatusApi(query: {
  year?: number;
  departmentId?: string;
  ownerUserId?: string;
}): Promise<DashboardSummary['projects']> {
  return apiRequest<DashboardSummary['projects']>('/api/dashboard/project-status', { query });
}

/**
 * 獨立取得業務業績排行（供首頁「業務排行」卡片局部篩選部門／業務）。
 *
 * @param query 年度、衡量口徑、部門與負責業務篩選
 * @returns 業務排行清單
 */
export function getDashboardRankingApi(query: {
  year?: number;
  metric?: DashboardMetric;
  departmentId?: string;
  ownerUserId?: string;
}): Promise<{ items: NonNullable<DashboardSummary['ranking']> }> {
  return apiRequest<{ items: NonNullable<DashboardSummary['ranking']> }>('/api/dashboard/ranking', { query });
}

/**
 * 公司系統參數與格式配置
 */
export interface CompanySettings {
  /** 公司基本資料 */
  company: { name: string; taxId: string | null; phone: string | null; address: string | null; englishName: string | null; logoFileId: string | null; logoUrl: string | null };
  /** 預設營業稅率 */
  defaultTaxRate: number;
  /** 預設報價幣別 */
  defaultCurrency: string;
  /** 報價單有效天數 */
  quoteValidDays: number;
  /** 預設報價條款 */
  defaultTerms: string | null;
  /** 會計年度起始月份 */
  fiscalYearStartMonth: number;
  /** 報價單號命名模式規則 */
  quoteNumberPattern: string;
  /** 報價單號規則即時預覽字串 */
  quoteNumberPreview: string;
}

/**
 * 公司參數儲存輸入結構
 */
export interface CompanySettingsInput {
  defaultTaxRate: number;
  defaultCurrency: string;
  quoteValidDays: number;
  defaultTerms: string | null;
  fiscalYearStartMonth: number;
  quoteNumberPattern: string;
  englishName: string;
  phone: string;
  address: string;
  logoFileId?: string;
  removeLogo?: boolean;
}

/**
 * 取得當前公司系統參數設定
 *
 * @returns 傳回公司設定物件
 */
export function getCompanySettingsApi(): Promise<CompanySettings> {
  return apiRequest<CompanySettings>('/api/admin/settings');
}

/**
 * 更新當前公司系統參數設定
 *
 * @param body 公司設定輸入資料
 * @returns Promise<void>
 */
export function updateCompanySettingsApi(body: CompanySettingsInput): Promise<void> {
  return apiRequest('/api/admin/settings', { method: 'PUT', body });
}

/**
 * 上傳公司 Logo 檔案
 *
 * 流程：向 API 申請上傳工作階段 → 直接 PUT 檔案至 file-server → 回傳 fileId 供公司設定關聯。
 *
 * @param file 圖片檔案物件
 * @returns 傳回新建立之檔案識別碼 fileId
 */
export async function uploadCompanyLogoApi(file: File): Promise<string> {
  const session = await apiRequest<UploadSession>('/api/admin/settings/logo-upload', { method: 'POST', body: { fileName: file.name, size: file.size } });
  await putToFileServer(session, file);
  return session.fileId;
}

/**
 * 即時預覽單號命名規則產生之編號樣式
 *
 * @param pattern 單號範本字串（例如 'Q{yyyy}{MM}-{seq:4}'）
 * @param date 參考基準日期，預設為當前時間
 * @param sequence 序號，預設為 1
 * @returns 預覽產出之單號字串
 */
export function previewNumberPattern(pattern: string, date = new Date(), sequence = 1): string {
  const pad = (value: number, size: number) => String(value).padStart(size, '0');
  return pattern.replace(/\{(yyyy|yy|MM|dd|seq(?::([1-6]))?)\}/g, (_, token: string, digits?: string) => {
    if (token === 'yyyy') return String(date.getFullYear());
    if (token === 'yy') return pad(date.getFullYear() % 100, 2);
    if (token === 'MM') return pad(date.getMonth() + 1, 2);
    if (token === 'dd') return pad(date.getDate(), 2);
    return pad(sequence, digits ? Number(digits) : 1);
  });
}
