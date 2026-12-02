/**
 * @file document-service.ts
 * 專案的訂單、出貨單、保固書、發票與附件 API。
 *
 * 業務層級：定案報價 →（產生）訂單 → 出貨單／發票；保固書直接掛在專案下（編號由系統產生）。
 * 訂單一律由定案報價產生並複製報價內容，明細與付款條件鎖定；出貨單依訂單付款條件分配金額，各期分配合計不可超過該期金額。
 *
 * 附件上傳流程：向 API 申請上傳（API 檢查權限、簽發短效 token）→ 直接 PUT 到 file-server →
 * file-server 驗證並存檔後回呼 API；完成前附件不會出現在列表。
 */
import { apiRequest } from '@/shared/api/http-client';
import { withBasePath } from '@/shared/utils/base-path';

/** 訂單狀態：received（已接單）、in_progress（處理中）、delivered（已交貨）、cancelled（已取消） */
export type OrderStatus = 'received' | 'in_progress' | 'delivered' | 'cancelled';

/**
 * 訂單列表資料（由定案報價產生）
 */
export interface Order {
  /** 訂單識別碼 */
  id: string;
  /** 來源報價單 ID */
  quoteId: string | null;
  /** 來源報價單號（含版次） */
  quoteNo: string | null;
  /** 訂單編號（系統產生） */
  orderNo: string;
  /** 客戶 PO 號 */
  customerPoNo: string | null;
  /** 訂單日期（YYYY-MM-DD） */
  orderDate: string;
  /** 案名 */
  title: string | null;
  /** 幣別 */
  currency: string;
  /** 未稅金額 */
  amount: number;
  /** 稅額 */
  taxAmount: number;
  /** 總計金額（含稅） */
  total: number;
  /** 單價是否含稅（決定付款條件金額基準） */
  taxIncluded: boolean;
  /** 付款條件各期金額加總的基準 */
  paymentBase: number;
  /** 已分配給未取消出貨單的金額合計（基準與 paymentBase 相同） */
  shippedAmount: number;
  /** 已分配給未取消出貨單並換算為含稅的金額合計 */
  shippedTotal: number;
  /** 該訂單底下正常開立發票的含稅合計；無 invoices:read 權限時為 null */
  invoicedAmount: number | null;
  /** 該訂單底下正常開立發票的累計已收款金額；無 invoices:read 權限時為 null */
  paidAmount: number | null;
  /** 該訂單待補開發票含稅金額（預先開票高於已出貨時為 0）；無 invoices:read 權限時為 null */
  pendingInvoiceAmount: number | null;
  /** 該訂單底下正常開立（未作廢）的發票張數；無 invoices:read 權限時為 null */
  activeInvoiceCount: number | null;
  /** 訂單狀態 */
  status: OrderStatus;
  /** 備註說明 */
  note: string | null;
  /** 關聯附件數量 */
  attachmentCount: number;
}

/** 專案級請款進度彙總（涵蓋全專案未取消訂單，不受列表分頁影響） */
export interface ProjectBillingSummary {
  /** 有效訂單未稅總額 */
  orderAmount: number;
  /** 有效訂單含稅總額 */
  orderTotal: number;
  /** 未取消出貨單換算含稅總額 */
  shippedTotal: number;
  /** 正常開立發票含稅總額；無 invoices:read 時為 null */
  invoicedTotal: number | null;
  /** 正常開立發票累計已收款總額；無 invoices:read 時為 null */
  paidTotal: number | null;
  /** 待補開發票含稅總額（逐有效訂單計算後加總）；無 invoices:read 時為 null */
  pendingInvoiceTotal: number | null;
  /** 未綁定訂單（OrderId 為空）的舊發票張數 */
  unlinkedInvoiceCount: number;
}

/** 訂單付款條件的一期，含出貨分配狀況 */
export interface OrderPaymentTerm {
  /** 訂單付款條件識別碼 */
  id: string;
  /** 期別序號（從 1 起算） */
  number: number;
  /** 款項說明 */
  description: string;
  /** 輸入方式 */
  inputMode: 'percent' | 'amount';
  /** 比例（百分比） */
  percent: number | null;
  /** 該期金額 */
  amount: number;
  /** 該期交貨條件 */
  deliveryTerms: string | null;
  /** 已分配給未取消出貨單的金額 */
  allocated: number;
  /** 尚可分配的餘額 */
  remaining: number;
  /** 分配到這一期的有效出貨單張數（不含已取消） */
  shipmentCount: number;
  /** 分配到這一期的出貨單明細；已取消的也會列出但不佔額度（counted 為 false） */
  shipments: { shipmentId: string; shipmentNo: string; shipDate: string; status: 'shipped' | 'delivered' | 'cancelled'; amount: number; counted: boolean }[];
}

/** 訂單明細（自報價複製，鎖定） */
export interface OrderItem {
  id: string;
  lineType: 'item' | 'section' | 'note';
  itemCode: string | null;
  name: string;
  spec: string | null;
  unit: string | null;
  quantity: number;
  unitPrice: number;
  discountRate: number;
  amount: number;
  /** 單位成本；沒有 view_cost 時為 null */
  unitCost: number | null;
  remark: string | null;
}

/**
 * 出貨單明細資料結構
 */
export interface Shipment {
  /** 出貨單識別碼 */
  id: string;
  /** 關聯訂單 ID */
  orderId: string;
  /** 關聯訂單編號 */
  orderNo: string | null;
  /** 出貨單號 */
  shipmentNo: string;
  /** 出貨日期（YYYY-MM-DD） */
  shipDate: string;
  /** 出貨狀態：shipped（已出貨）、delivered（已送達）、cancelled（已取消） */
  status: 'shipped' | 'delivered' | 'cancelled';
  /** 收件人姓名 */
  receiverName: string | null;
  /** 送貨地址 */
  deliveryAddress: string | null;
  /** 物流追蹤碼 / 託運單號 */
  trackingNo: string | null;
  /** 備註說明 */
  note: string | null;
  /** 出貨金額（分配金額合計，基準與訂單付款條件相同） */
  amount: number;
  /** 換算後未稅金額 */
  netAmount: number;
  /** 換算後含稅金額 */
  totalAmount: number;
  /** 對訂單付款條件的分配 */
  allocations: { orderPaymentTermId: string; number: number; description: string | null; amount: number }[];
  /** 關聯附件數量 */
  attachmentCount: number;
  /** 關聯就緒附件摘要（支援 1 對多浮層顯示） */
  attachments: AttachmentRow[];
}

/** 單張出貨單的完整內容（點開查看用）：表頭、所屬訂單與專案、對訂單各期付款條件的分配 */
export interface ShipmentDetail extends Omit<Shipment, 'allocations' | 'attachmentCount' | 'attachments' | 'netAmount' | 'totalAmount'> {
  /** 目前使用者能否修改出貨單 */
  canUpdate: boolean;
  /** 對訂單各期付款條件的分配（依期別排序） */
  allocations: { orderPaymentTermId: string; number: number; description: string; termAmount: number; deliveryTerms: string | null; amount: number }[];
  /** 所屬專案 */
  project: { id: string; projectNo: string; name: string };
}

/** 出貨單存檔輸入；allocations 至少一期 */
export interface ShipmentInput {
  id?: string;
  orderId?: string;
  shipmentNo?: string;
  shipDate?: string;
  status?: Shipment['status'];
  receiverName?: string | null;
  deliveryAddress?: string | null;
  trackingNo?: string | null;
  note?: string | null;
  /** 對訂單付款條件的分配金額 */
  allocations: { orderPaymentTermId: string; amount: number }[];
}

/**
 * 保固書狀態（依日期即時計算）：
 * not_started 尚未開始（早於保固開始日）、active 保固中、expiring 90 天內到期、expired 已過保（沒附本票）、note_outstanding 已過保且本票未取回、note_returned 本票已取回
 */
export type WarrantyState = 'not_started' | 'active' | 'expiring' | 'expired' | 'note_outstanding' | 'note_returned';

/**
 * 保固書明細資料結構；直接掛在專案下，編號由系統產生
 */
export interface Warranty {
  /** 保固書識別碼 */
  id: string;
  /** 保固書編號（系統產生，唯讀） */
  warrantyNo: string;
  /** 保固書名稱 */
  subject: string;
  /** 保固起始日（YYYY-MM-DD） */
  startDate: string;
  /** 保固到期日（YYYY-MM-DD） */
  endDate: string;
  /** 保固條款內容 */
  terms: string | null;
  /** 備註說明 */
  note: string | null;
  /** 是否附銀行本票 */
  hasPromissoryNote: boolean;
  /** 本票金額（選填） */
  promissoryNoteAmount: number | null;
  /** 本票取回日期（YYYY-MM-DD）；null 表示尚未取回 */
  promissoryNoteReturnedOn: string | null;
  /** 登記取回者顯示名稱 */
  promissoryNoteReturnedBy: string | null;
  /** 保固書狀態 */
  state: WarrantyState;
  /** 保固剩餘天數；到期後為負數 */
  remainingDays: number;
  /** 關聯附件數量 */
  attachmentCount: number;
}

/** 保固書存檔或刪除後的結果；projectStatus 為專案被系統自動變更後的狀態（沒有變更時為 null） */
export interface WarrantySaveResult {
  id?: string;
  warrantyNo?: string;
  projectStatus: string | null;
}

/**
 * 發票明細資料結構
 */
export interface Invoice {
  /** 發票識別碼 */
  id: string;
  /** 關聯訂單 ID */
  orderId: string | null;
  /** 關聯訂單編號 */
  orderNo: string | null;
  /** 發票號碼（如 AB-12345678） */
  invoiceNo: string;
  /** 開立日期（YYYY-MM-DD） */
  invoiceDate: string;
  /** 發票聯式：duplicate（二聯式）、triplicate（三聯式）、e_invoice（電子發票） */
  invoiceType: 'duplicate' | 'triplicate' | 'e_invoice';
  /** 買受人抬頭 */
  buyerName: string | null;
  /** 買受人統一編號 */
  buyerTaxId: string | null;
  /** 銷售金額（未稅） */
  salesAmount: number;
  /** 營業稅額 */
  taxAmount: number;
  /** 發票總額（含稅） */
  totalAmount: number;
  /** 發票開立狀態：issued（正常開立）、void（已作廢） */
  status: 'issued' | 'void';
  /** 款項收訖狀態：unpaid（未收款）、partial（部分收款）、paid（已結清） */
  paymentStatus: 'unpaid' | 'partial' | 'paid';
  /** 已收累計金額 */
  paidAmount: number;
  /** 預計應收日期（YYYY-MM-DD） */
  dueDate: string | null;
  /** 結清收款日期 */
  paidAt: string | null;
  /** 作廢原因說明 */
  voidReason: string | null;
  /** 備註說明 */
  note: string | null;
  /** 是否已超過應收日期（逾期帳款） */
  isOverdue: boolean;
  /** 關聯附件數量 */
  attachmentCount: number;
  /** 關聯就緒附件摘要（支援 1 對多浮層顯示） */
  attachments: AttachmentRow[];
}

/**
 * 列表權限資訊
 */
interface Permissions {
  canCreate: boolean;
  canUpdate: boolean;
  canDelete: boolean;
}

/** 專案子資料列表的查詢條件；搜尋與分頁都由後端處理。 */
export type ListParams = {
  keyword?: string;
  page?: number;
  pageSize?: number;
};

/** 分頁資訊 */
interface PagedResult {
  total: number;
  page: number;
  pageSize: number;
}

/**
 * 查詢指定專案之訂單列表
 *
 * @param projectId 專案唯一識別碼
 * @param query 查詢條件（關鍵字、分頁、activeOnly 排除取消訂單）
 * @returns 傳回分頁訂單列表與權限資訊
 */
export function listOrdersApi(
  projectId: string,
  query: ListParams & { activeOnly?: boolean } = {}
): Promise<Permissions & PagedResult & { activeTotal: number; billingSummary: ProjectBillingSummary; items: Order[] }> {
  return apiRequest(`/api/projects/${projectId}/orders`, { query });
}

/** 單筆訂單完整內容：報價快照、明細、付款條件（含已分配與餘額）、所屬專案與底下單據統計 */
export interface OrderDetail extends Omit<Order, 'attachmentCount' | 'shippedAmount' | 'shippedTotal' | 'invoicedAmount' | 'paidAmount' | 'pendingInvoiceAmount' | 'activeInvoiceCount'> {
  clientName: string;
  clientTaxId: string | null;
  clientAddress: string | null;
  contactName: string | null;
  contactPhone: string | null;
  contactEmail: string | null;
  taxType: 'taxable' | 'zero' | 'exempt';
  taxRate: number;
  subtotal: number;
  discountType: 'none' | 'percent' | 'amount';
  discountValue: number;
  discountAmount: number;
  terms: string | null;
  /** 目前使用者可否修改訂單表頭 */
  canUpdate: boolean;
  canSeeCost: boolean;
  items: OrderItem[];
  paymentSchedule: OrderPaymentTerm[];
  project: { id: string; projectNo: string; name: string };
  shipmentCount: number;
  invoiceCount: number;
  invoicedAmount: number;
}

/**
 * 取得單筆訂單完整內容
 *
 * @param id 訂單識別碼
 * @returns 訂單快照、明細、付款條件與單據統計
 */
export function getOrderApi(id: string): Promise<OrderDetail> {
  return apiRequest<OrderDetail>(`/api/orders/${id}`);
}

/**
 * 從定案報價產生訂單；客戶資料、明細、金額、付款條件一律由報價複製
 *
 * @param quoteId 來源報價識別碼（須為客戶已接受）
 * @param input 訂單日期、客戶 PO 號與備註
 * @returns 新訂單的識別碼與系統編號
 */
export function createOrderFromQuoteApi(
  quoteId: string,
  input: { orderDate: string; customerPoNo?: string | null; note?: string | null },
): Promise<{ id: string; orderNo: string }> {
  return apiRequest(`/api/quotes/${quoteId}/order`, { method: 'POST', body: input });
}

/**
 * 修改訂單表頭；明細與付款條件鎖定，不能修改
 *
 * @param id 訂單識別碼
 * @param input 訂單日期、客戶 PO 號、狀態、備註
 * @returns 訂單識別碼
 */
export function updateOrderApi(
  id: string,
  input: { orderDate: string; customerPoNo?: string | null; status: OrderStatus; note?: string | null },
): Promise<{ id: string }> {
  return apiRequest(`/api/orders/${id}`, { method: 'PUT', body: input });
}

/**
 * 刪除指定訂單（底下還有出貨單或開立中的發票時後端會拒絕）
 *
 * @param id 訂單識別碼
 * @returns Promise<void>
 */
export function deleteOrderApi(id: string): Promise<void> {
  return apiRequest(`/api/orders/${id}`, { method: 'DELETE' });
}

/**
 * 取得單張出貨單的完整內容
 *
 * @param shipmentId 出貨單識別碼
 * @returns 傳回出貨單詳細內容；看不到所屬專案時由後端回 404
 */
export function getShipmentApi(shipmentId: string): Promise<ShipmentDetail> {
  return apiRequest(`/api/shipments/${shipmentId}`);
}

/**
 * 查詢指定專案之出貨單列表（可依對應訂單或付款條件期別後端過濾）
 *
 * @param projectId 專案識別碼
 * @param query 查詢分頁與過濾條件
 * @returns 傳回出貨單列表與權限資訊
 */
export function listShipmentsApi(
  projectId: string,
  query: ListParams & { orderId?: string; orderPaymentTermId?: string } = {}
): Promise<Permissions & PagedResult & { canDownloadAttachment: boolean; items: Shipment[] }> {
  return apiRequest(`/api/projects/${projectId}/shipments`, { query });
}

/**
 * 新增或修改專案出貨單
 *
 * @param projectId 專案識別碼
 * @param shipment 出貨單資料
 * @returns Promise<any>
 */
export function saveShipmentApi(projectId: string, shipment: ShipmentInput): Promise<{ id: string }> {
  const { id, ...body } = shipment;
  return id
    ? apiRequest(`/api/shipments/${id}`, { method: 'PUT', body })
    : apiRequest(`/api/projects/${projectId}/shipments`, { method: 'POST', body });
}

/**
 * 刪除指定出貨單
 *
 * @param id 出貨單識別碼
 * @returns Promise<void>
 */
export function deleteShipmentApi(id: string): Promise<void> {
  return apiRequest(`/api/shipments/${id}`, { method: 'DELETE' });
}

/**
 * 查詢指定專案之保固書列表（含本票狀態與保固剩餘天數）
 *
 * @param projectId 專案識別碼
 * @param query 查詢分頁條件
 * @returns 傳回保固書清單
 */
export function listWarrantiesApi(
  projectId: string,
  query: ListParams = {}
): Promise<Permissions & PagedResult & { items: Warranty[] }> {
  return apiRequest(`/api/projects/${projectId}/warranties`, { query });
}

/** 保固書存檔輸入；編號由系統產生，不需輸入 */
export interface WarrantyInput {
  /** 編輯時的保固書識別碼；新增時省略 */
  id?: string;
  /** 保固書名稱 */
  subject?: string;
  /** 保固起始日（YYYY-MM-DD） */
  startDate?: string;
  /** 保固到期日（YYYY-MM-DD） */
  endDate?: string;
  /** 保固條款 */
  terms?: string | null;
  /** 備註 */
  note?: string | null;
  /** 是否附銀行本票 */
  hasPromissoryNote?: boolean;
  /** 本票金額（須附本票） */
  promissoryNoteAmount?: number | null;
  /** 本票取回日期（YYYY-MM-DD）；null 表示未取回，可由有值改回 null */
  promissoryNoteReturnedOn?: string | null;
}

/**
 * 新增或修改專案保固書；存檔後後端會依保固書重算專案狀態
 *
 * @param projectId 專案識別碼
 * @param warranty 保固書資料
 * @returns 存檔結果，含專案被自動變更後的狀態
 */
export function saveWarrantyApi(projectId: string, warranty: WarrantyInput): Promise<WarrantySaveResult> {
  const { id, ...body } = warranty;
  return id
    ? apiRequest(`/api/warranties/${id}`, { method: 'PUT', body })
    : apiRequest(`/api/projects/${projectId}/warranties`, { method: 'POST', body });
}

/**
 * 刪除指定保固書；刪除後後端會依剩餘保固書重算專案狀態
 *
 * @param id 保固書識別碼
 * @returns 刪除結果，含專案被自動變更後的狀態
 */
export function deleteWarrantyApi(id: string): Promise<WarrantySaveResult> {
  return apiRequest(`/api/warranties/${id}`, { method: 'DELETE' });
}

/**
 * 查詢指定專案之發票列表（可依對應訂單或未綁定訂單過濾）
 *
 * @param projectId 專案識別碼
 * @param query 查詢分頁與過濾條件
 * @returns 傳回發票列表及開立/收款統計金額
 */
export function listInvoicesApi(
  projectId: string,
  query: ListParams & { orderId?: string; unlinkedOnly?: boolean } = {}
): Promise<Permissions & PagedResult & { canMarkPaid: boolean; canVoid: boolean; canDownloadAttachment: boolean; totalAmount: number; paidAmount: number; items: Invoice[] }> {
  return apiRequest(`/api/projects/${projectId}/invoices`, { query });
}

/**
 * 新增或修改專案發票
 *
 * @param projectId 專案識別碼
 * @param invoice 發票資料
 * @returns 儲存後的發票識別碼與正規化發票號碼
 */
export function saveInvoiceApi(projectId: string, invoice: Partial<Invoice>): Promise<{ id: string; invoiceNo: string }> {
  return invoice.id
    ? apiRequest(`/api/invoices/${invoice.id}`, { method: 'PUT', body: invoice })
    : apiRequest(`/api/projects/${projectId}/invoices`, { method: 'POST', body: invoice });
}

/** 發票號碼即時查詢結果 */
export interface InvoiceLookup {
  exists: boolean;
  visible?: boolean;
  invoiceNo: string;
  invoice?: Omit<Invoice, 'orderId' | 'orderNo' | 'isOverdue' | 'attachmentCount' | 'attachments'> & { id: string };
  order?: { id: string; orderNo: string; orderDate: string; amount: number; taxAmount: number; total: number; status: Order['status']; quoteId: string | null; quoteNo: string | null } | null;
  project?: { id: string; projectNo: string; name: string };
}

/**
 * 即時檢查發票號碼是否重複
 *
 * @param invoiceNo 發票號碼
 * @param excludeId 排除檢查之發票 ID（修改時傳入本筆 ID）
 * @returns 傳回發票查詢查重結果
 */
export function lookupInvoiceNoApi(invoiceNo: string, excludeId?: string): Promise<InvoiceLookup> {
  return apiRequest<InvoiceLookup>('/api/invoices/lookup', { query: { invoiceNo, excludeId } });
}

/**
 * 登記發票收款紀錄
 *
 * @param id 發票識別碼
 * @param paidAmount 本次實收金額
 * @param paidAt 收款入帳日期時間（選填）
 * @returns Promise<void>
 */
export function recordPaymentApi(id: string, paidAmount: number, paidAt?: string): Promise<void> {
  return apiRequest(`/api/invoices/${id}/payment`, { method: 'POST', body: { paidAmount, paidAt } });
}

/**
 * 將發票標記為作廢
 *
 * @param id 發票識別碼
 * @param reason 作廢原因說明
 * @returns Promise<void>
 */
export function voidInvoiceApi(id: string, reason: string): Promise<void> {
  return apiRequest(`/api/invoices/${id}/void`, { method: 'POST', body: { reason } });
}

/**
 * 刪除指定發票
 *
 * @param id 發票識別碼
 * @returns Promise<void>
 */
export function deleteInvoiceApi(id: string): Promise<void> {
  return apiRequest(`/api/invoices/${id}`, { method: 'DELETE' });
}

// ---------- 附件 ----------

/** 附件關聯擁有者業務實體類型 */
export type AttachmentOwner = 'project' | 'quote' | 'order' | 'shipment' | 'warranty' | 'invoice';

/**
 * 附件列表列項目
 */
export interface AttachmentRow {
  /** 附件識別碼 */
  id: string;
  /** 檔案自訂分類標籤 */
  category: string | null;
  /** 備註說明 */
  note: string | null;
  /** 上傳時間 */
  createdAt: string;
  /** 上傳人員名稱 */
  createdBy: string | null;
  /** 檔案名稱 */
  fileName: string;
  /** MIME 內容類型 */
  contentType: string;
  /** 檔案大小（位元組） */
  size: number;
}

/** 系統允許上傳之檔案副檔名清單 */
export const ACCEPTED_FILE_TYPES = '.pdf,.png,.jpg,.jpeg,.webp,.heic,.xlsx,.docx';
/** 單一檔案上傳大小上限（20 MB） */
export const MAX_FILE_BYTES = 20 * 1024 * 1024;

/**
 * 查詢指定業務單據所屬之全部附件清單
 *
 * @param ownerType 擁有者實體類型（如 'project', 'quote'）
 * @param ownerId 擁有者實體 ID
 * @returns 傳回附件清單與操作權限
 */
export function listAttachmentsApi(
  ownerType: AttachmentOwner,
  ownerId: string
): Promise<{ canUpload: boolean; canDownload: boolean; canDelete: boolean; items: AttachmentRow[] }> {
  return apiRequest('/api/attachments', { query: { ownerType, ownerId } });
}

/**
 * 向後端取得附件下載或在線預覽的授權短效 URL
 *
 * @param id 附件識別碼
 * @param inline 是否於瀏覽器分頁直接預覽開檔（true）或強制下載（false）
 * @returns 傳回帶簽名權杖之下載網址
 */
export function getDownloadUrlApi(id: string, inline: boolean): Promise<{ url: string }> {
  return apiRequest<{ url: string }>(`/api/attachments/${id}/download`, { query: { inline } });
}

/**
 * 刪除指定附件（標記軟刪除並保留供稽核）
 *
 * @param id 附件識別碼
 * @returns Promise<void>
 */
export function deleteAttachmentApi(id: string): Promise<void> {
  return apiRequest(`/api/attachments/${id}`, { method: 'DELETE' });
}

/**
 * 申請上傳工作階段並直接將檔案 PUT 至 file-server
 *
 * @param ownerType 擁有者實體類型
 * @param ownerId 擁有者識別碼
 * @param file 欲上傳之檔案物件
 * @param category 自訂檔案分類標籤
 * @param onProgress 上傳進度回報回呼函式（0~100）
 * @returns Promise<void>
 */
export async function uploadAttachment(
  ownerType: AttachmentOwner,
  ownerId: string,
  file: File,
  category: string | undefined,
  onProgress: (percent: number) => void
): Promise<void> {
  const session = await apiRequest<UploadSession>('/api/files/upload-sessions', {
    method: 'POST',
    body: { ownerType, ownerId, fileName: file.name, size: file.size, category },
  });
  await putToFileServer(session, file, onProgress);
}

/** 上傳工作階段設定資訊 */
export interface UploadSession {
  fileId: string;
  uploadUrl: string;
  token: string;
}

/**
 * 依 API 簽發之上傳 Session 與短效 Token 把檔案 PUT 到 file-server
 *
 * @param session 上傳工作階段資訊
 * @param file 檔案物件
 * @param onProgress 上傳進度回呼
 * @returns Promise<void>
 */
export function putToFileServer(session: UploadSession, file: File, onProgress: (percent: number) => void = () => {}): Promise<void> {
  return new Promise<void>((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    // uploadUrl 由 API 產生，是不含部署前綴的 /files/uploads/...（API 不知道外層掛在哪個路徑）。
    xhr.open('PUT', withBasePath(session.uploadUrl));
    xhr.setRequestHeader('authorization', `Bearer ${session.token}`);
    xhr.upload.onprogress = (event) => event.lengthComputable && onProgress(Math.round((event.loaded / event.total) * 100));
    xhr.onload = () => {
      if (xhr.status >= 200 && xhr.status < 300) return resolve();
      let message = `上傳失敗（${xhr.status}）`;
      try {
        message = (JSON.parse(xhr.responseText) as { message?: string }).message ?? message;
      } catch {
        // 非 JSON 回應時沿用預設訊息。
      }
      reject(new Error(message));
    };
    xhr.onerror = () => reject(new Error('網路中斷，上傳失敗。'));
    xhr.send(file);
  });
}

/**
 * 將檔案位元組大小格式化為易讀之單位（B / KB / MB）
 *
 * @param bytes 位元組整數數值
 * @returns 格式化字串
 */
export function formatFileSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
}

/** 檔案類型視覺標籤分類 */
export type FileBadgeKind = 'pdf' | 'img' | 'xls' | 'doc' | 'file';

/**
 * 依據 MIME Content-Type 或副檔名判斷檔案顯示標籤與色系分類
 *
 * @param contentType MIME 內容型態
 * @param fileName 原始檔案名稱
 * @returns 標籤文字與色系分類
 */
export function fileTypeBadge(contentType: string, fileName: string): { label: string; kind: FileBadgeKind } {
  const ext = fileName.split('.').pop()?.toLowerCase() ?? '';
  if (contentType === 'application/pdf' || ext === 'pdf') return { label: 'PDF', kind: 'pdf' };
  if (contentType.startsWith('image/') || ['png', 'jpg', 'jpeg', 'webp', 'heic'].includes(ext)) return { label: 'IMG', kind: 'img' };
  if (contentType.includes('spreadsheet') || ext === 'xlsx') return { label: 'XLS', kind: 'xls' };
  if (contentType.includes('wordprocessing') || ext === 'docx') return { label: 'DOC', kind: 'doc' };
  return { label: 'FILE', kind: 'file' };
}

/**
 * 判斷附件是否支援瀏覽器新分頁直接預覽（PDF 與常見點陣圖片）
 *
 * @param contentType MIME 內容型態
 * @returns 是否支援線上預覽
 */
export function isPreviewableContent(contentType: string): boolean {
  return contentType === 'application/pdf' || ['image/png', 'image/jpeg', 'image/webp'].includes(contentType);
}
