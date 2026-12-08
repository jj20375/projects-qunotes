/**
 * @file audit-log-service.ts
 * 公司稽核日誌查詢與防外洩內控 API 服務。
 *
 * 安全原則：僅具備 company.audit_logs:read 權限者可查詢，且後端強制鎖定本公司紀錄。
 */
import { apiRequest } from '@/shared/api/http-client';

/** 稽核日誌內控風險快篩代碼 */
export type AuditRiskPreset = 'all' | 'export' | 'security' | 'destructive';

/** 單筆稽核事件風險等級 */
export type AuditRiskLevel = 'high' | 'medium' | 'normal';

/** 稽核日誌查詢參數 */
export interface AuditLogQuery {
  /** 內控風險快篩 */
  riskPreset?: AuditRiskPreset;
  /** 對象類型篩選 */
  entityType?: string;
  /** 操作動作篩選 */
  action?: string;
  /** 操作人使用者識別碼 */
  actorUserId?: string;
  /** 起日（YYYY-MM-DD，台灣時間） */
  fromDate?: string;
  /** 迄日（YYYY-MM-DD，台灣時間） */
  toDate?: string;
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

/** 單筆稽核日誌資料列 */
export interface AuditLogItem {
  /** 稽核紀錄識別碼 */
  id: string;
  /** 事件發生時間（UTC ISO 字串） */
  createdAt: string;
  /** 操作人員識別碼 */
  actorUserId: string | null;
  /** 操作人員姓名 */
  actorName: string;
  /** 操作人員帳號 */
  actorAccount: string | null;
  /** 異動對象類型 */
  entityType: string;
  /** 異動對象識別碼 */
  entityId: string | null;
  /** 操作動作代碼 */
  action: string;
  /** 風險等級 */
  riskLevel: AuditRiskLevel;
  /** 來源 IP 位址 */
  ip: string | null;
  /** 異動前快照 JSON 字串 */
  beforeJson: string | null;
  /** 異動後快照 JSON 字串 */
  afterJson: string | null;
}

/** 近 7 日內控事件統計摘要 */
export interface AuditLogStats {
  /** 近 7 日資料匯出／下載次數 */
  exportCount7d: number;
  /** 近 7 日權限與安全異動次數 */
  securityCount7d: number;
  /** 近 7 日刪除／作廢／停用次數 */
  destructiveCount7d: number;
}

/** 稽核日誌分頁回應 */
export interface AuditLogListResponse {
  /** 總筆數 */
  total: number;
  /** 頁碼 */
  page: number;
  /** 每頁筆數 */
  pageSize: number;
  /** 近 7 日內控風險統計 */
  stats: AuditLogStats;
  /** 當頁稽核紀錄 */
  items: AuditLogItem[];
}

/** 常見異動對象類型的繁體中文名稱對照 */
export const AUDIT_ENTITY_LABELS: Record<string, string> = {
  client: '客戶',
  project: '專案',
  project_expense: '專案成本支出',
  project_followup: '跟進紀錄',
  quote: '報價單',
  quote_share_link: '報價客戶分享連結',
  order: '訂單',
  shipment: '出貨單',
  invoice: '發票',
  warranty: '保固書',
  product: '產品',
  file: '附件檔案',
  role: '角色權限',
  membership: '成員帳號',
  department: '部門',
  user: '使用者登入／安全',
  company: '公司主檔',
  company_setting: '公司參數',
  sales_target: '業績目標',
  import_job: '匯入工作',
};

/** 常見操作動作的繁體中文名稱對照 */
export const AUDIT_ACTION_LABELS: Record<string, string> = {
  create: '新增',
  update: '修改',
  delete: '刪除',
  void: '作廢',
  deactivate: '停用',
  export: '匯出清單',
  export_pdf: '匯出 PDF',
  export_excel: '匯出 Excel',
  public_export_pdf: '客戶公開下載 PDF',
  client_accept: '客戶線上簽回接受',
  client_reject: '客戶線上婉拒',
  revoke: '撤銷連結',
  download: '下載檔案',
  uploaded: '上傳檔案',
  import: '匯入資料',
  login: '登入',
  impersonate: '平台代為進入',
  replace_permissions: '覆寫角色權限',
  reset_password: '重設密碼',
  change_password: '修改自己的密碼',
  refresh_token_reuse_detected: '偵測 Token 重用異常',
  submit: '送審',
  approve: '核准',
  return: '退回',
  send: '寄送客戶',
  accept: '客戶接受',
  reject: '客戶拒絕',
  revise: '建立改版',
  copy: '複製報價單',
  complete: '標示完成',
  reopen: '重新開啟',
  dismiss_next: '不用跟進（舊）',
};

/**
 * 查詢本公司分頁稽核日誌清單。
 *
 * @param query 內控快篩、對象類型、操作人、日期區間、關鍵字與分頁參數
 * @returns 分頁稽核日誌與近 7 日統計摘要
 */
export function listAuditLogsApi(query: AuditLogQuery = {}): Promise<AuditLogListResponse> {
  return apiRequest<AuditLogListResponse>('/api/admin/audit-logs', {
    query: {
      riskPreset: query.riskPreset && query.riskPreset !== 'all' ? query.riskPreset : undefined,
      entityType: query.entityType || undefined,
      action: query.action || undefined,
      actorUserId: query.actorUserId || undefined,
      fromDate: query.fromDate || undefined,
      toDate: query.toDate || undefined,
      keyword: query.keyword?.trim() || undefined,
      sort: query.sort || undefined,
      desc: query.desc,
      page: query.page,
      pageSize: query.pageSize,
    },
  });
}
