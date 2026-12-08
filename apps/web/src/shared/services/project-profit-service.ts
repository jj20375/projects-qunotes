/**
 * @file project-profit-service.ts
 * 專案實際損益（預估毛利 vs. 實際毛利）與成本支出明細 API 服務。
 *
 * 安全原則：所有查詢與寫入皆由後端依 JWT 公司範圍、專案資料範圍與 quotes:view_cost 權限把關，
 * 含稅合計與毛利公式一律以後端回傳值為準。
 */
import { apiRequest } from '@/shared/api/http-client';

/** 專案成本支出類別代碼 */
export type ExpenseCategory = 'material' | 'subcontract' | 'travel' | 'other';

/** 支出類別繁體中文顯示標籤 */
export const EXPENSE_CATEGORY_LABELS: Record<ExpenseCategory, string> = {
  material: '材料採購',
  subcontract: '外包施工',
  travel: '差旅交通',
  other: '其他成本',
};

/** 支出類別標籤色彩 */
export const EXPENSE_CATEGORY_COLORS: Record<ExpenseCategory, string> = {
  material: 'blue',
  subcontract: 'purple',
  travel: 'cyan',
  other: 'default',
};

/** 預估基準報價摘要 */
export interface ProfitBaselineQuote {
  /** 報價單識別碼 */
  id: string;
  /** 報價單號 */
  quoteNo: string;
  /** 修訂版次 */
  revisionNo: number;
  /** 報價狀態 */
  status: string;
  /** 未稅總額 */
  netAmount: number;
  /** 預估成本合計 */
  costTotal: number;
  /** 含稅總額 */
  total: number;
}

/** 專案損益彙總指標 */
export interface ProjectProfitSummary {
  /** 預估成本基準：accepted（所有定案報價合計）／latest_quote（最新有效報價）／none（無報價） */
  basis: 'accepted' | 'latest_quote' | 'none';
  /** 基準報價的未稅金額合計（僅供參考，不參與毛利計算） */
  estimatedRevenue: number;
  /** 訂單收入：未取消訂單的未稅合計；沒有訂單時為 null */
  orderRevenue: number | null;
  /** 預估成本 */
  estimatedCost: number;
  /** 預估毛利額（訂單收入 − 預估成本）；沒有訂單時為 null */
  estimatedProfit: number | null;
  /** 預估毛利率（%） */
  estimatedMarginRate: number | null;
  /** 未取消出貨單認列之未稅收入合計 */
  shippedRevenue: number;
  /** 已開票未稅收入（供與已出貨收入核對） */
  invoicedRevenue: number;
  /** 實際未稅成本支出合計 */
  actualCost: number;
  /** 實際含稅成本支出合計 */
  actualCostTaxIncluded: number;
  /** 實際毛利額（訂單收入 − 實際成本）；沒有訂單時為 null */
  actualProfit: number | null;
  /** 實際毛利率（%） */
  actualMarginRate: number | null;
  /** 已出貨實質損益（已出貨未稅收入 − 實際成本） */
  shippedProfit: number;
  /** 成本執行率（%） */
  costUtilizationRate: number | null;
  /** 是否超過預估成本 */
  isOverBudget: boolean;
}

/** 各類別成本支出統計 */
export interface ExpenseCategoryStat {
  /** 支出類別代碼 */
  category: ExpenseCategory;
  /** 未稅金額合計 */
  amount: number;
  /** 含稅金額合計 */
  totalAmount: number;
  /** 筆數 */
  count: number;
}

/** 單筆專案成本支出明細 */
export interface ProjectExpenseRow {
  /** 支出識別碼 */
  id: string;
  /** 支出類別 */
  category: ExpenseCategory;
  /** 支出發生日期（YYYY-MM-DD） */
  expenseDate: string;
  /** 廠商或收款對象 */
  vendorName: string | null;
  /** 支出項目摘要 */
  description: string;
  /** 未稅金額 */
  amount: number;
  /** 進項稅額 */
  taxAmount: number;
  /** 含稅合計 */
  totalAmount: number;
  /** 進項發票或憑證編號 */
  invoiceNo: string | null;
  /** 備註 */
  note: string | null;
  /** 建立者顯示姓名 */
  createdByName: string;
  /** 建立時間（ISO） */
  createdAt: string;
  /** 更新時間（ISO） */
  updatedAt: string;
}

/** 專案損益與支出明細回應 */
export interface ProjectProfitResponse {
  /** 目前使用者是否可新增／編輯／刪除支出 */
  canWrite: boolean;
  /** 所屬專案狀態 */
  projectStatus: string;
  /** 預估基準報價清單：有定案時為所有已接受報價，尚未定案時最多一份最新報價，無報價時為空陣列 */
  baselineQuotes: ProfitBaselineQuote[];
  /** 預估 vs. 實際損益彙總 */
  summary: ProjectProfitSummary;
  /** 各類別支出統計 */
  byCategory: ExpenseCategoryStat[];
  /** 分頁成本支出清單 */
  expenses: {
    total: number;
    page: number;
    pageSize: number;
    items: ProjectExpenseRow[];
  };
}

/** 專案成本支出列表查詢參數 */
export interface ProjectExpenseQuery {
  /** 支出類別篩選 */
  category?: ExpenseCategory | '';
  /** 關鍵字搜尋 */
  keyword?: string;
  /** 排序欄位 */
  sort?: string | null;
  /** 是否降冪 */
  desc?: boolean;
  /** 頁碼 */
  page?: number;
  /** 每頁筆數 */
  pageSize?: number;
}

/** 新增或更新專案成本支出之輸入資料 */
export interface ProjectExpenseInput {
  /** 支出類別 */
  category: ExpenseCategory;
  /** 支出日期（YYYY-MM-DD） */
  expenseDate: string;
  /** 廠商或收款對象 */
  vendorName?: string | null;
  /** 支出項目摘要 */
  description: string;
  /** 未稅金額 */
  amount: number;
  /** 進項稅額 */
  taxAmount: number;
  /** 進項發票或憑證編號 */
  invoiceNo?: string | null;
  /** 備註 */
  note?: string | null;
}

/**
 * 查詢專案預估 vs. 實際毛利彙總與分頁成本支出明細。
 *
 * @param projectId 專案識別碼
 * @param query 類別、關鍵字、排序與分頁參數
 * @returns 專案損益與支出明細回應
 */
export function getProjectProfitApi(projectId: string, query: ProjectExpenseQuery = {}): Promise<ProjectProfitResponse> {
  return apiRequest<ProjectProfitResponse>(`/api/projects/${projectId}/profit`, {
    query: {
      category: query.category || undefined,
      keyword: query.keyword?.trim() || undefined,
      sort: query.sort || undefined,
      desc: query.desc,
      page: query.page,
      pageSize: query.pageSize,
    },
  });
}

/**
 * 於指定專案新增一筆成本支出。
 *
 * @param projectId 專案識別碼
 * @param input 支出表單內容
 * @returns 建立完成之支出 ID 與含稅合計
 */
export function createProjectExpenseApi(projectId: string, input: ProjectExpenseInput): Promise<{ id: string; totalAmount: number }> {
  return apiRequest<{ id: string; totalAmount: number }>(`/api/projects/${projectId}/expenses`, {
    method: 'POST',
    body: input,
  });
}

/**
 * 更新既有專案成本支出紀錄。
 *
 * @param projectId 專案識別碼
 * @param expenseId 支出識別碼
 * @param input 更新後的支出表單內容
 * @returns 更新完成 Promise
 */
export function updateProjectExpenseApi(projectId: string, expenseId: string, input: ProjectExpenseInput): Promise<void> {
  return apiRequest<void>(`/api/projects/${projectId}/expenses/${expenseId}`, {
    method: 'PUT',
    body: input,
  });
}

/**
 * 軟刪除指定專案成本支出紀錄。
 *
 * @param projectId 專案識別碼
 * @param expenseId 支出識別碼
 * @returns 刪除完成 Promise
 */
export function deleteProjectExpenseApi(projectId: string, expenseId: string): Promise<void> {
  return apiRequest<void>(`/api/projects/${projectId}/expenses/${expenseId}`, {
    method: 'DELETE',
  });
}
