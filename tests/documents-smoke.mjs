/**
 * 第四階段端對端驗證：訂單／保固書／發票（每專案多筆）、發票收款與作廢、專案金額摘要、
 * 保固書本票與專案自動過保／結案（含背景掃描與改回未取回）、
 * 附件上傳與下載（API 簽 token → file-server 存檔 → 回呼 API）、檔頭與大小檢查、權限與資料範圍。
 *
 * 前置：API 以 Quote__LoginCaptchaEnabled=false Quote__WarrantySweepSeconds=5 啟動（保固到期背景掃描每 5 秒一次）、
 * file-server 已啟動，且已執行 Seeder（SeedDemoData=true）。
 * 用法：node tests/documents-smoke.mjs [apiUrl] [fileServerUrl]
 */
import { readFile } from 'node:fs/promises';
import assert from 'node:assert/strict';
import { setTimeout as sleep } from 'node:timers/promises';

const baseUrl = process.argv[2] ?? 'http://127.0.0.1:5280';
const fileUrl = process.argv[3] ?? 'http://127.0.0.1:5190';
const envText = await readFile(new URL('../.env.development-api.local', import.meta.url), 'utf8');
const seedPassword = envText.match(/^Quote__BootstrapAdminPassword=(.+)$/m)?.[1]?.trim();
assert.ok(seedPassword, '找不到 Quote__BootstrapAdminPassword');

const suffix = Date.now().toString(36);
let passed = 0;

async function call(method, path, { token, body } = {}) {
  const headers = {};
  if (token) headers.authorization = `Bearer ${token}`;
  if (body !== undefined) headers['content-type'] = 'application/json';
  const response = await fetch(`${baseUrl}${path}`, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
  const text = await response.text();
  return { status: response.status, data: text ? JSON.parse(text) : null };
}

async function login(account) {
  const result = await call('POST', '/api/auth/login', { body: { account, password: seedPassword } });
  assert.equal(result.status, 200, `${account} 登入失敗：${JSON.stringify(result.data)}`);
  return result.data.accessToken;
}

async function step(name, fn) {
  await fn();
  passed += 1;
  console.log(`✓ ${name}`);
}

/** 申請上傳 → PUT 到 file-server；回傳 file-server 的回應狀態。 */
async function upload(token, ownerType, ownerId, fileName, bytes, declaredSize = bytes.length) {
  const session = await call('POST', '/api/files/upload-sessions', { token, body: { ownerType, ownerId, fileName, size: declaredSize, category: '掃描檔' } });
  if (session.status !== 201) return { sessionStatus: session.status, session };
  const response = await fetch(`${fileUrl}${session.data.uploadUrl}`, { method: 'PUT', headers: { authorization: `Bearer ${session.data.token}` }, body: bytes });
  return { sessionStatus: 201, session: session.data, status: response.status, data: await response.json() };
}

const taipeiDate = (offsetDays = 0) => new Date(Date.now() + 8 * 3600_000 + offsetDays * 86400_000).toISOString().slice(0, 10);

async function waitFor(description, probe, timeoutMs = 30_000) {
  const deadline = Date.now() + timeoutMs;
  let last;
  while (Date.now() < deadline) {
    last = await probe();
    if (last.done) return last.value;
    await sleep(1000);
  }
  assert.fail(`等不到：${description}（最後一次：${JSON.stringify(last?.value)}）`);
}

const pdf = Buffer.concat([Buffer.from('%PDF-1.7\n%測試訂單掃描檔\n'), Buffer.alloc(2048, 0x20), Buffer.from('\n%%EOF\n')]);

const admin = await login('demo-admin');
const otherSales = await login('demo-sales');
let sales;
let accountant;
let projectId;
let orderId;
let orderNo;
let cancelledOrderId;
let secondQuoteId;
let pagingQuoteId;
let terms;
let invoiceId;
let acceptedQuoteId;
let draftQuoteId;

await step('準備：業務、會計帳號，客戶與業務負責的專案', async () => {
  const roles = (await call('GET', '/api/admin/roles', { token: admin })).data;
  const departments = (await call('GET', '/api/admin/departments', { token: admin })).data;
  const create = (account, role, dept) =>
    call('POST', '/api/admin/users', {
      token: admin,
      body: { account, displayName: account, password: seedPassword, departmentId: departments.find((d) => d.code === dept).id, roleId: roles.find((r) => r.code === role).id },
    });
  assert.equal((await create(`ds-${suffix}`, 'sales', 'SALES-1')).status, 201);
  assert.equal((await create(`da-${suffix}`, 'accountant', 'FIN')).status, 201);
  sales = await login(`ds-${suffix}`);
  accountant = await login(`da-${suffix}`);
  const client = await call('POST', '/api/clients', { token: sales, body: { name: `${suffix} 文件客戶`, invoiceTitle: `${suffix} 文件客戶股份有限公司`, taxId: '24536806' } });
  projectId = (await call('POST', '/api/projects', { token: sales, body: { name: `${suffix} 文件專案`, clientId: client.data.id } })).data.id;
  // 訂單由定案（客戶已接受）報價產生：準備三份已接受（含付款條件分期）、一份草稿。
  const quoteBody = {
    title: '文件測試報價',
    items: [{ name: '伺服器', unit: '台', quantity: 1, unitPrice: 100000 }],
    paymentSchedule: [
      { description: '訂金', inputMode: 'percent', percent: 30, deliveryTerms: '簽約後 7 天內出貨第一批' },
      { description: '到貨', inputMode: 'percent', percent: 40 },
      { description: '驗收', inputMode: 'percent', percent: 30 },
    ],
  };
  const accepted = async () => {
    const id = (await call('POST', `/api/projects/${projectId}/quotes`, { token: sales, body: quoteBody })).data.id;
    for (const [action, token] of [['submit', sales], ['approve', admin], ['send', sales], ['accept', sales]]) {
      const result = await call('POST', `/api/quotes/${id}/${action}`, { token });
      assert.equal(result.status, 200, `${action}：${JSON.stringify(result.data)}`);
    }
    return id;
  };
  acceptedQuoteId = await accepted();
  secondQuoteId = await accepted();
  pagingQuoteId = await accepted();
  draftQuoteId = (await call('POST', `/api/projects/${projectId}/quotes`, { token: sales, body: quoteBody })).data.id;
});

await step('層級規則：訂單只能從定案報價產生（手動新增已移除）', async () => {
  const fromQuote = (quoteId, body) => call('POST', `/api/quotes/${quoteId}/order`, { token: sales, body });
  assert.equal((await fromQuote(draftQuoteId, { orderDate: '2026-10-29' })).status, 400, '草稿報價不能產生訂單');
  assert.equal((await fromQuote('00000000-0000-0000-0000-000000000001', { orderDate: '2026-10-29' })).status, 404, '不存在的報價');
  assert.equal((await fromQuote(acceptedQuoteId, {})).status, 400, '訂單日期必填');
  assert.equal((await call('POST', `/api/projects/${projectId}/orders`, { token: sales, body: { quoteId: acceptedQuoteId, orderDate: '2026-10-29' } })).status, 405, '手動新增訂單的端點已移除');
});

await step('訂單：從定案報價產生並完整複製（明細、金額、付款條件）；一份報價一張有效訂單；業務沒有刪除權', async () => {
  const created = await call('POST', `/api/quotes/${acceptedQuoteId}/order`, { token: sales, body: { orderDate: '2026-10-29', customerPoNo: `PO-${suffix}` } });
  assert.equal(created.status, 201, JSON.stringify(created.data));
  orderId = created.data.id;
  orderNo = created.data.orderNo;
  assert.equal((await call('PUT', `/api/orders/${orderId}`, { token: sales, body: { orderDate: '2026-10-29', status: 'in_progress' } })).status, 400, '訂單沒有「處理中」狀態，只有已接單、已出貨、已取消');
  assert.match(orderNo, /^O\d{6}-\d{4}$/, '訂單編號由系統產生');
  assert.equal((await call('POST', `/api/quotes/${acceptedQuoteId}/order`, { token: sales, body: { orderDate: '2026-10-30' } })).status, 409, '同一份報價不能有兩張有效訂單');

  const detail = (await call('GET', `/api/orders/${orderId}`, { token: sales })).data;
  assert.equal(detail.customerPoNo, `PO-${suffix}`);
  const byOrderNo = (await call('GET', `/api/projects?keyword=${encodeURIComponent(`PO-${suffix}`)}&pageSize=50`, { token: sales })).data;
  assert.deepEqual(byOrderNo.items.map((item) => item.id), [projectId], '專案列表的關鍵字可用訂單自訂單號找到專案');
  assert.equal(byOrderNo.total, 1);
  assert.equal((await call('GET', `/api/projects?keyword=${encodeURIComponent(`PO-不存在-${suffix}`)}`, { token: sales })).data.total, 0, '查無自訂單號時不會多回專案');
  assert.equal(detail.clientName, `${suffix} 文件客戶股份有限公司`, '客戶資料自報價快照複製');
  assert.deepEqual(detail.items.map((item) => [item.name, item.amount]), [['伺服器', 100000]]);
  assert.deepEqual([detail.amount, detail.taxAmount, detail.total, detail.paymentBase], [100000, 5000, 105000, 100000]);
  assert.deepEqual(detail.paymentSchedule.map((term) => [term.description, term.amount, term.remaining]), [['訂金', 30000, 30000], ['到貨', 40000, 40000], ['驗收', 30000, 30000]]);
  assert.equal(detail.paymentSchedule[0].deliveryTerms, '簽約後 7 天內出貨第一批', '每期交貨條件一併複製');
  terms = detail.paymentSchedule.map((term) => term.id);

  const quote = (await call('GET', `/api/quotes/${acceptedQuoteId}`, { token: sales })).data;
  assert.deepEqual(quote.order, { id: orderId, orderNo }, '報價詳情帶出它的有效訂單');
  const orderable = (await call('GET', `/api/quotes?projectId=${projectId}&status=accepted&latestOnly=false&withoutOrder=true`, { token: sales })).data;
  assert.equal(orderable.items.some((row) => row.id === acceptedQuoteId), false, '已產生訂單的報價不再出現在可產生清單');
  assert.equal(orderable.items.some((row) => row.id === secondQuoteId), true);

  // 只能改表頭；明細與付款條件鎖定。
  assert.equal((await call('PUT', `/api/orders/${orderId}`, { token: sales, body: { orderDate: '2026-10-29', customerPoNo: `PO-${suffix}`, status: 'received', note: '客戶已回簽' } })).status, 200);
  assert.equal((await call('PUT', `/api/orders/${orderId}`, { token: sales, body: { orderDate: '2026-10-29', status: 'lost' } })).status, 400, '狀態不正確');

  const list = (await call('GET', `/api/projects/${projectId}/orders`, { token: sales })).data;
  assert.equal(list.activeTotal, 105000);
  assert.equal(list.total, 1, 'total 是筆數（分頁用），合計金額在 activeTotal');
  assert.equal(list.items[0].shippedAmount, 0);
  assert.equal(list.canDelete, false);
  assert.equal((await call('DELETE', `/api/orders/${orderId}`, { token: sales })).status, 403);
});

await step('會計：專案唯讀，但可從報價產生訂單；取消後可重新產生，已有新訂單時不能恢復舊的', async () => {
  const project = (await call('GET', `/api/projects/${projectId}`, { token: accountant })).data;
  assert.equal(project.canWrite, false);
  const created = await call('POST', `/api/quotes/${secondQuoteId}/order`, { token: accountant, body: { orderDate: '2026-10-30', customerPoNo: `PO2-${suffix}` } });
  assert.equal(created.status, 201, JSON.stringify(created.data));
  cancelledOrderId = created.data.id;
  assert.equal((await call('PUT', `/api/orders/${cancelledOrderId}`, { token: accountant, body: { orderDate: '2026-10-30', status: 'cancelled' } })).status, 200);
  const orders = (await call('GET', `/api/projects/${projectId}/orders`, { token: sales })).data;
  assert.equal(orders.activeTotal, 105000, '已取消的訂單不計入合計');
  assert.equal(orders.total, 2);
  // 取消後同一份報價可以重新產生；此時舊訂單不能再恢復成有效。
  const again = await call('POST', `/api/quotes/${secondQuoteId}/order`, { token: accountant, body: { orderDate: '2026-10-31' } });
  assert.equal(again.status, 201, JSON.stringify(again.data));
  assert.equal((await call('PUT', `/api/orders/${cancelledOrderId}`, { token: accountant, body: { orderDate: '2026-10-30', status: 'received' } })).status, 400, '已有新的有效訂單');
  assert.equal((await call('DELETE', `/api/orders/${again.data.id}`, { token: accountant })).status, 204, '刪除後這份報價可再產生');
});

await step('保固書：不需訂單、系統自動編號、起訖日與本票欄位檢查、狀態與剩餘天數', async () => {
  const post = (body) => call('POST', `/api/projects/${projectId}/warranties`, { token: sales, body });
  assert.equal((await post({ subject: '主機', startDate: '2026-10-29', endDate: '2026-10-01' })).status, 400, '結束日早於開始日');
  assert.equal((await post({ startDate: '2026-10-01', endDate: '2026-10-29' })).status, 400, '保固書名稱必填');
  assert.equal((await post({ subject: '主機', startDate: '2026-10-01', endDate: '2026-10-29', promissoryNoteReturnedOn: '2026-10-29' })).status, 400, '沒附本票不能填取回日');
  assert.equal((await post({ subject: '主機', startDate: '2026-10-01', endDate: '2026-10-29', hasPromissoryNote: true, promissoryNoteReturnedOn: taipeiDate(1) })).status, 400, '取回日不可晚於今天');
  assert.equal((await post({ subject: '主機', startDate: '2026-10-01', endDate: '2026-10-29', hasPromissoryNote: true, promissoryNoteAmount: -1 })).status, 400, '本票金額不可為負');
  assert.equal((await call('GET', `/api/projects/${projectId}`, { token: sales })).data.status, 'evaluating', '客戶接受報價、簽訂訂單都不會自動改專案狀態');
  assert.equal((await call('POST', `/api/projects/${projectId}/status`, { token: sales, body: { status: 'in_progress' } })).status, 200);
  const created = await post({ subject: '伺服器保固', startDate: '2025-11-01', endDate: taipeiDate(30), hasPromissoryNote: true, promissoryNoteAmount: 50000 });
  assert.equal(created.status, 201, JSON.stringify(created.data));
  assert.match(created.data.warrantyNo, /^W\d{6}-\d{4}$/, '編號由系統產生');
  assert.equal(created.data.projectStatus, 'under_warranty', '執行中的專案有已開始的保固書，自動改為保固中');
  const row = (await call('GET', `/api/projects/${projectId}/warranties`, { token: sales })).data.items[0];
  assert.equal(row.state, 'expiring');
  assert.equal(row.remainingDays, 30);
  assert.equal(row.hasPromissoryNote, true);
  assert.equal(row.promissoryNoteAmount, 50000);
  assert.equal(row.promissoryNoteReturnedOn, null);
  assert.equal('orderId' in row, false, '保固書不再對應訂單');
});

await step('保固書帶動專案狀態：尚未開始不動 → 開始後保固中 → 刪光退回已完成 → 背景掃描改為已過保 → 本票取回回到保固中 → 全部完成自動結案 → 改回未取回退回已過保（業務沒有結案權限也可以）', async () => {
  const clientId = (await call('GET', `/api/projects/${projectId}`, { token: sales })).data.client.id;
  const pid = (await call('POST', '/api/projects', { token: sales, body: { name: `${suffix} 保固專案`, clientId } })).data.id;
  const project = async () => (await call('GET', `/api/projects/${pid}`, { token: sales })).data;
  const status = async (target) => assert.equal((await call('POST', `/api/projects/${pid}/status`, { token: sales, body: { status: target } })).status, 200, target);
  const put = (id, body) => call('PUT', `/api/warranties/${id}`, { token: sales, body });
  assert.equal((await project()).status, 'evaluating', '新專案預設為評估中');
  await status('in_progress');

  // 保固開始日還沒到：保固書為尚未開始，執行中維持原狀。
  const future = { subject: '延長保固', startDate: taipeiDate(10), endDate: taipeiDate(400) };
  const f = await call('POST', `/api/projects/${pid}/warranties`, { token: sales, body: future });
  assert.equal(f.status, 201, JSON.stringify(f.data));
  assert.equal(f.data.projectStatus, null);
  assert.equal((await project()).status, 'in_progress');
  assert.equal((await call('GET', `/api/projects/${pid}/warranties`, { token: sales })).data.items[0].state, 'not_started');
  // 開始日改成今天：已開始 → 保固中。
  const started = await put(f.data.id, { ...future, startDate: taipeiDate(0) });
  assert.equal(started.data.projectStatus, 'under_warranty');
  assert.match((await project()).history[0].reason, /^系統：已到保固開始日/);
  // 保固書刪光：失去保固依據 → 退回已完成。
  const gone = await call('DELETE', `/api/warranties/${f.data.id}`, { token: admin });
  assert.equal(gone.data.projectStatus, 'completed');

  // 評估中不受保固書影響。
  await status('evaluating');
  const noted = { subject: '主機保固', startDate: '2025-01-01', endDate: taipeiDate(-1), hasPromissoryNote: true, promissoryNoteAmount: 30000 };
  const a = await call('POST', `/api/projects/${pid}/warranties`, { token: sales, body: noted });
  assert.equal(a.status, 201, JSON.stringify(a.data));
  assert.equal(a.data.projectStatus, null);
  assert.equal((await project()).status, 'evaluating');
  const rowA = (await call('GET', `/api/projects/${pid}/warranties`, { token: sales })).data.items[0];
  assert.equal(rowA.state, 'note_outstanding');
  assert.equal(rowA.remainingDays, -1, '過期後剩餘天數為負數');

  // 人工改為已完成本身不重算；背景掃描發現保固已到期、本票未取回，改為已過保。
  await status('completed');
  const expired = await waitFor('背景掃描把專案改為已過保', async () => {
    const value = await project();
    return { done: value.status === 'warranty_expired', value };
  });
  assert.match(expired.history[0].reason, /^系統：保固已到期，本票尚未取回/);

  // 再加一張沒附本票、仍在保固的保固書：仍有本票未取回，維持已過保。
  const b = await call('POST', `/api/projects/${pid}/warranties`, { token: sales, body: { subject: '軟體保固', startDate: taipeiDate(-10), endDate: taipeiDate(200) } });
  assert.equal(b.data.projectStatus, null);

  // 登記 A 的本票取回：A 完成、B 仍在保固 → 保固中。
  const returned = await put(a.data.id, { ...noted, promissoryNoteReturnedOn: taipeiDate(0) });
  assert.equal(returned.status, 200, JSON.stringify(returned.data));
  assert.equal(returned.data.projectStatus, 'under_warranty');

  // B 改成已到期（沒附本票）→ 全部完成 → 自動結案；業務角色沒有 projects:close 也可以。
  const closed = await put(b.data.id, { subject: '軟體保固', startDate: taipeiDate(-10), endDate: taipeiDate(-1) });
  assert.equal(closed.data.projectStatus, 'closed');
  const closedProject = await project();
  assert.ok(closedProject.closedAt, '結案時間有寫入');
  assert.match(closedProject.history[0].reason, /^系統：保固書皆已完成/);
  assert.equal((await call('POST', `/api/projects/${pid}/status`, { token: sales, body: { status: 'closed' } })).status, 400, '已經是已結案');

  // 回溯：A 改回未取回 → 退回已過保，結案時間清除。
  const reverted = await put(a.data.id, { ...noted, promissoryNoteReturnedOn: null });
  assert.equal(reverted.data.projectStatus, 'warranty_expired');
  const reopened = await project();
  assert.equal(reopened.closedAt, null);
  assert.match(reopened.history[0].reason, /取消結案/);
  const rows = (await call('GET', `/api/projects/${pid}/warranties`, { token: sales })).data.items;
  assert.equal(rows.find((row) => row.id === a.data.id).promissoryNoteReturnedBy, null, '改回未取回時清除登記者');

  // 刪除未取回本票的保固書：只剩已到期且沒附本票的 B → 全部完成 → 結案。
  const removed = await call('DELETE', `/api/warranties/${a.data.id}`, { token: admin });
  assert.equal(removed.status, 200, JSON.stringify(removed.data));
  assert.equal(removed.data.projectStatus, 'closed');

  // 專案列表的實際完成日：已結案仍帶出最後一次進入已完成的台灣日期，與明細 overview 一致；沒有訂單所以下單日為 null。
  const listRow = async () => (await call('GET', `/api/projects?keyword=${encodeURIComponent(`${suffix} 保固專案`)}`, { token: sales })).data.items.find((item) => item.id === pid);
  const closedRow = await listRow();
  assert.equal(closedRow.completedOn, taipeiDate(0), '列表實際完成日＝最後一次進入已完成的台灣日期');
  assert.equal(closedRow.completedOn, (await project()).overview.schedule.completedOn, '列表與明細同口徑');
  assert.equal(closedRow.orderDate, null, '沒有有效訂單時下單日為 null');
  assert.equal(closedRow.orderAmount, null, '沒有有效訂單時訂單金額為 null（畫面顯示「—」，不是 0）');
  assert.equal(closedRow.orderTotal, null);
  // 重開回執行中：不沿用舊的完成日。
  await status('in_progress');
  assert.equal((await listRow()).completedOn, null, '重開回執行中後列表實際完成日為 null');
  // 從執行中直接改成已過保（跳過已完成）也算完成，實際完成日＝這次改狀態的台灣日期。
  await status('warranty_expired');
  assert.equal((await listRow()).completedOn, taipeiDate(0), '直接改成已過保也帶出實際完成日');
  assert.equal((await project()).overview.schedule.completedOn, taipeiDate(0));
});

await step('發票：業務只能看；會計開立（號碼正規化、買受人帶客戶抬頭）；號碼不可重複', async () => {
  const body = { orderId, invoiceNo: 'ab12345678', invoiceDate: '2026-10-29', salesAmount: 100000, taxAmount: 5000 };
  assert.equal((await call('POST', `/api/projects/${projectId}/invoices`, { token: sales, body })).status, 403);
  const number = `${String.fromCharCode(65 + (Date.now() % 26))}${String.fromCharCode(65 + (Math.floor(Date.now() / 32) % 26))}${String(Date.now()).slice(-8)}`;
  const created = await call('POST', `/api/projects/${projectId}/invoices`, { token: accountant, body: { ...body, invoiceNo: number.toLowerCase() } });
  assert.equal(created.status, 201, JSON.stringify(created.data));
  assert.equal(created.data.invoiceNo, `${number.slice(0, 2)}-${number.slice(2)}`);
  invoiceId = created.data.id;
  assert.equal((await call('POST', `/api/projects/${projectId}/invoices`, { token: accountant, body: { ...body, invoiceNo: number } })).status, 409);
  assert.equal((await call('POST', `/api/projects/${projectId}/invoices`, { token: accountant, body: { ...body, invoiceNo: 'A1234' } })).status, 400);
  assert.equal((await call('POST', `/api/projects/${projectId}/invoices`, { token: accountant, body: { ...body, orderId: undefined, invoiceNo: `QQ${String(Date.now()).slice(-8)}` } })).status, 400, '發票必須對應訂單');
  const invoice = (await call('GET', `/api/projects/${projectId}/invoices`, { token: sales })).data.items.find((i) => i.id === invoiceId);
  assert.equal(invoice.buyerName, `${suffix} 文件客戶股份有限公司`);
  assert.equal(invoice.buyerTaxId, '24536806');
  assert.equal(invoice.totalAmount, 105000);
});

await step('發票編輯與作廢：無收款狀態鎖定；會計可編輯、直接作廢（需原因），作廢後不可刪除且不計入開立總額', async () => {
  const currentNo = (await call('GET', `/api/projects/${projectId}/invoices`, { token: sales })).data.items.find((i) => i.id === invoiceId).invoiceNo;
  assert.equal((await call('PUT', `/api/invoices/${invoiceId}`, { token: sales, body: { orderId, invoiceNo: currentNo, invoiceDate: '2026-10-29', salesAmount: 90000, taxAmount: 4500 } })).status, 403);
  assert.equal((await call('POST', `/api/invoices/${invoiceId}/void`, { token: sales, body: { reason: '業務無權限' } })).status, 403);
  assert.equal((await call('PUT', `/api/invoices/${invoiceId}`, { token: accountant, body: { orderId, invoiceNo: currentNo, invoiceDate: '2026-10-30', salesAmount: 90000, taxAmount: 4500 } })).status, 200);
  assert.equal((await call('PUT', `/api/invoices/${invoiceId}`, { token: accountant, body: { orderId, invoiceNo: currentNo, invoiceDate: '2026-10-29', salesAmount: 100000, taxAmount: 5000 } })).status, 200);
  const summary = (await call('GET', `/api/projects/${projectId}`, { token: accountant })).data.summary;
  assert.deepEqual(summary, { orderTotal: 105000, invoicedTotal: 105000, activeWarranties: 1 });
  assert.equal((await call('POST', `/api/invoices/${invoiceId}/void`, { token: accountant, body: {} })).status, 400);
  assert.equal((await call('POST', `/api/invoices/${invoiceId}/void`, { token: accountant, body: { reason: '金額開錯' } })).status, 200);
  assert.equal((await call('DELETE', `/api/invoices/${invoiceId}`, { token: accountant })).status, 400, '已作廢發票必須保留紀錄不可刪除');
  assert.equal((await call('GET', `/api/projects/${projectId}`, { token: accountant })).data.summary.invoicedTotal, 0, '作廢的發票不計入');
});

await step('刪除正常開立發票後，號碼可以重新登錄', async () => {
  const body = { orderId, invoiceNo: `ZZ-${String(Date.now()).slice(-8)}`, invoiceDate: '2026-10-29', salesAmount: 1000, taxAmount: 50 };
  const first = await call('POST', `/api/projects/${projectId}/invoices`, { token: accountant, body });
  assert.equal((await call('DELETE', `/api/invoices/${first.data.id}`, { token: accountant })).status, 204);
  assert.equal((await call('POST', `/api/projects/${projectId}/invoices`, { token: accountant, body })).status, 201);
});

await step('發票號碼即時防呆：重複時帶出那張發票、訂單與專案；看不到的專案不透露內容；編輯自己不算重複', async () => {
  const mine = (await call('GET', `/api/projects/${projectId}/invoices`, { token: sales })).data.items.find((item) => item.id === invoiceId);
  const lookup = (token, number, excludeId) => call('GET', `/api/invoices/lookup?invoiceNo=${encodeURIComponent(number)}${excludeId ? `&excludeId=${excludeId}` : ''}`, { token });

  // 重複（格式可以不含連字號、小寫）：帶出發票、對應訂單與所屬專案
  const found = await lookup(sales, mine.invoiceNo.replace('-', '').toLowerCase());
  assert.equal(found.status, 200, JSON.stringify(found.data));
  assert.equal(found.data.exists, true);
  assert.equal(found.data.visible, true);
  assert.equal(found.data.invoice.id, invoiceId);
  assert.equal(found.data.invoice.totalAmount, 105000);
  assert.equal(found.data.order.orderNo, orderNo);
  assert.equal(found.data.order.quoteNo.startsWith('Q'), true, '訂單的來源報價也帶出來');
  assert.equal(found.data.project.id, projectId);
  // 編輯這張發票自己時不算重複
  assert.equal((await lookup(sales, mine.invoiceNo, invoiceId)).data.exists, false);
  // 沒用過的號碼
  assert.equal((await lookup(sales, `ZY-${String(Date.now()).slice(-8)}`)).data.exists, false);
  // 格式不對
  assert.equal((await lookup(sales, 'A1234')).status, 400);
  // 看不到那個專案的人：只知道號碼已被使用，拿不到任何內容
  const hidden = await lookup(otherSales, mine.invoiceNo);
  assert.equal(hidden.status, 200);
  assert.equal(hidden.data.exists, true);
  assert.equal(hidden.data.visible, false);
  assert.equal(hidden.data.invoice, undefined);
  assert.equal(hidden.data.order, undefined);
  assert.equal(hidden.data.project, undefined);
  // 沒有發票讀取權的人不能查
  assert.equal((await call('GET', `/api/invoices/lookup?invoiceNo=${mine.invoiceNo}`, {})).status, 401);
  // 已作廢的號碼一樣算重複：存檔也被擋
  const voidedNo = `ZX-${String(Date.now()).slice(-8)}`;
  const voided = await call('POST', `/api/projects/${projectId}/invoices`, { token: accountant, body: { orderId, invoiceNo: voidedNo, invoiceDate: '2026-10-29', salesAmount: 100, taxAmount: 5 } });
  assert.equal(voided.status, 201, JSON.stringify(voided.data));
  assert.equal((await call('POST', `/api/invoices/${voided.data.id}/void`, { token: accountant, body: { reason: '測試作廢' } })).status, 200);
  const voidedLookup = (await lookup(sales, voidedNo)).data;
  assert.equal(voidedLookup.exists, true);
  assert.equal(voidedLookup.invoice.status, 'void');
  assert.equal(voidedLookup.invoice.voidReason, '測試作廢');
  assert.equal((await call('POST', `/api/projects/${projectId}/invoices`, { token: accountant, body: { orderId, invoiceNo: voidedNo, invoiceDate: '2026-10-29', salesAmount: 100, taxAmount: 5 } })).status, 409);
});

await step('訂單內容預覽：帶出來源報價、所屬專案與底下發票統計；看不到的專案回 404', async () => {
  const detail = await call('GET', `/api/orders/${orderId}`, { token: sales });
  assert.equal(detail.status, 200, JSON.stringify(detail.data));
  assert.equal(detail.data.orderNo, orderNo);
  assert.equal(detail.data.customerPoNo, `PO-${suffix}`);
  assert.equal(detail.data.total, 105000);
  assert.equal(detail.data.quoteId, acceptedQuoteId);
  assert.equal(detail.data.quoteNo.startsWith('Q'), true);
  assert.equal(detail.data.project.id, projectId);
  // 發票筆數與金額只算開立中的（作廢的不算），與發票列表一致
  const issued = (await call('GET', `/api/projects/${projectId}/invoices?pageSize=100`, { token: sales })).data.items.filter((item) => item.orderId === orderId && item.status === 'issued');
  assert.equal(detail.data.invoiceCount, issued.length);
  assert.equal(detail.data.invoicedAmount, issued.reduce((sum, item) => sum + item.totalAmount, 0));
  assert.equal(detail.data.shipmentCount, 0);
  assert.equal('warrantyCount' in detail.data, false, '保固書不再對應訂單');
  assert.equal((await call('GET', `/api/orders/${orderId}`, { token: otherSales })).status, 404, '其他業務看不到這個專案的訂單');
  assert.equal((await call('GET', `/api/orders/00000000-0000-0000-0000-000000000001`, { token: sales })).status, 404);
  assert.equal((await call('GET', `/api/orders/${orderId}`, {})).status, 401);
});

let shipmentId;
await step('出貨單：依訂單付款條件分配金額（一張對應多期、一期分給多張、不可超過餘額、取消釋放、恢復重新檢查）；訂單有出貨單不能取消或刪除', async () => {
  const [deposit, arrival, acceptance] = terms;
  const base = { orderId, shipDate: '2026-11-01', receiverName: '王小明', deliveryAddress: '台北市信義區', trackingNo: `TRK-${suffix}` };
  const post = (body) => call('POST', `/api/projects/${projectId}/shipments`, { token: sales, body });
  const body = { ...base, shipmentNo: `SH-${suffix}-1`, allocations: [{ orderPaymentTermId: deposit, amount: 30000 }, { orderPaymentTermId: arrival, amount: 10000 }] };
  assert.equal((await post({ ...body, orderId: undefined })).status, 400, '出貨單必須對應訂單');
  assert.equal((await post({ ...body, orderId: cancelledOrderId })).status, 400, '不能選已取消的訂單');
  assert.equal((await post({ ...body, status: 'lost' })).status, 400, '狀態不正確');
  assert.equal((await post({ ...body, allocations: [] })).status, 400, '至少分配一期');
  assert.equal((await post({ ...body, allocations: [{ orderPaymentTermId: '00000000-0000-0000-0000-000000000001', amount: 1 }] })).status, 400, '付款條件必須屬於這張訂單');
  const over = await post({ ...body, allocations: [{ orderPaymentTermId: deposit, amount: 30001 }] });
  assert.equal(over.status, 400, '超過該期金額');
  assert.match(over.data.message, /第 1 期「訂金」餘額只剩 30,000/);

  // 一張出貨單對應兩期。
  const created = await post(body);
  assert.equal(created.status, 201, JSON.stringify(created.data));
  shipmentId = created.data.id;
  // 第 2 期分給另一張出貨單（一期分給多張）。
  const second = await post({ ...base, shipmentNo: `SH-${suffix}-2`, shipDate: '2026-11-05', allocations: [{ orderPaymentTermId: arrival, amount: 30000 }, { orderPaymentTermId: acceptance, amount: 1000 }] });
  assert.equal(second.status, 201, JSON.stringify(second.data));
  const full = await post({ ...base, shipmentNo: `SH-${suffix}-x`, allocations: [{ orderPaymentTermId: arrival, amount: 1 }] });
  assert.equal(full.status, 400, '第 2 期已分配完');
  assert.match(full.data.message, /餘額只剩 0/);
  let remaining = (await call('GET', `/api/orders/${orderId}`, { token: sales })).data.paymentSchedule.map((term) => term.remaining);
  assert.deepEqual(remaining, [0, 0, 29000]);
  // 訂單內容要看得到每期分給了哪幾張出貨單：訂金 1 張、到貨 2 張（一期分給多張）、驗收 1 張。
  let schedule = (await call('GET', `/api/orders/${orderId}`, { token: sales })).data.paymentSchedule;
  assert.deepEqual(schedule.map((term) => term.shipmentCount), [1, 2, 1]);
  assert.deepEqual(schedule[1].shipments.map((line) => line.amount).sort((x, y) => x - y), [10000, 30000]);
  assert.ok(schedule[1].shipments.every((line) => line.counted && line.shipmentNo && line.shipDate));
  // 點開單張出貨單：表頭與各期分配（含期別序號與該期金額），其他業務看不到、未登入被擋。
  const shipmentDetail = await call('GET', `/api/shipments/${shipmentId}`, { token: sales });
  assert.equal(shipmentDetail.status, 200, JSON.stringify(shipmentDetail.data));
  assert.equal(shipmentDetail.data.shipmentNo, `SH-${suffix}-1`);
  assert.equal(shipmentDetail.data.orderNo, orderNo);
  assert.equal(shipmentDetail.data.amount, 40000);
  assert.equal(shipmentDetail.data.project.id, projectId);
  assert.deepEqual(shipmentDetail.data.allocations.map((line) => [line.number, line.description, line.termAmount, line.amount]), [[1, '訂金', 30000, 30000], [2, '到貨', 40000, 10000]]);
  assert.equal((await call('GET', `/api/shipments/${shipmentId}`, { token: otherSales })).status, 404, '其他業務看不到這個專案的出貨單');
  assert.equal((await call('GET', `/api/shipments/00000000-0000-0000-0000-000000000001`, { token: sales })).status, 404);
  assert.equal((await call('GET', `/api/shipments/${shipmentId}`, {})).status, 401);

  // 編輯時排除自己：原分配不變可以存檔。
  assert.equal((await call('PUT', `/api/shipments/${shipmentId}`, { token: sales, body: { ...body, status: 'delivered' } })).status, 200);
  // 取消第二張釋放額度，第 2 期可再分配；恢復時重新檢查餘額。
  const secondBody = { ...base, shipmentNo: `SH-${suffix}-2`, shipDate: '2026-11-05', allocations: [{ orderPaymentTermId: arrival, amount: 30000 }, { orderPaymentTermId: acceptance, amount: 1000 }] };
  assert.equal((await call('PUT', `/api/shipments/${second.data.id}`, { token: sales, body: { ...secondBody, status: 'cancelled' } })).status, 200);
  remaining = (await call('GET', `/api/orders/${orderId}`, { token: sales })).data.paymentSchedule.map((term) => term.remaining);
  assert.deepEqual(remaining, [0, 30000, 30000], '已取消的出貨單不佔用額度');
  schedule = (await call('GET', `/api/orders/${orderId}`, { token: sales })).data.paymentSchedule;
  assert.deepEqual(schedule.map((term) => term.shipmentCount), [1, 1, 0], '張數不含已取消的出貨單');
  const cancelledLine = schedule[1].shipments.find((line) => line.status === 'cancelled');
  assert.ok(cancelledLine && cancelledLine.amount === 30000 && cancelledLine.counted === false, '已取消的出貨單仍列出但不佔額度');
  assert.equal((await post({ ...base, shipmentNo: `SH-${suffix}-3`, allocations: [{ orderPaymentTermId: arrival, amount: 20000 }] })).status, 201);
  assert.equal((await call('PUT', `/api/shipments/${second.data.id}`, { token: sales, body: { ...secondBody, status: 'shipped' } })).status, 400, '恢復時第 2 期只剩 10,000');

  const list = (await call('GET', `/api/projects/${projectId}/shipments`, { token: sales })).data;
  assert.equal(list.total, 3);
  assert.equal(list.canDelete, false, '業務沒有 orders:delete');
  const row = list.items.find((item) => item.id === shipmentId);
  assert.equal(row.orderNo, orderNo);
  assert.equal(row.status, 'delivered');
  assert.equal(row.amount, 40000);
  assert.deepEqual(row.allocations.map((allocation) => [allocation.description, allocation.amount]), [['訂金', 30000], ['到貨', 10000]]);
  assert.equal((await call('GET', `/api/projects/${projectId}/orders`, { token: sales })).data.items.find((item) => item.id === orderId).shippedAmount, 60000, '已出貨金額不含已取消的出貨單');
  assert.equal((await call('PUT', `/api/orders/${orderId}`, { token: sales, body: { orderDate: '2026-10-29', status: 'cancelled' } })).status, 400, '還有未取消的出貨單不能取消訂單');
  // 出貨單附件：讀寫跟著 orders 權限
  const uploaded = await upload(sales, 'shipment', shipmentId, '簽收單.pdf', pdf);
  assert.equal(uploaded.status, 200, JSON.stringify(uploaded.data ?? uploaded.session));
  assert.equal((await call('GET', `/api/projects/${projectId}/shipments`, { token: sales })).data.items.find((item) => item.id === shipmentId).attachmentCount, 1);
  const attachment = (await call('GET', `/api/attachments?ownerType=shipment&ownerId=${shipmentId}`, { token: sales })).data.items[0];
  const link = await call('GET', `/api/attachments/${attachment.id}/download`, { token: sales });
  assert.equal(link.status, 200);
  assert.equal(Buffer.compare(Buffer.from(await (await fetch(`${fileUrl}${link.data.url}`)).arrayBuffer()), pdf), 0);
  // 只有出貨單的新訂單：有出貨單時不能刪，出貨單刪掉後可以刪
  const order = (await call('POST', `/api/quotes/${secondQuoteId}/order`, { token: accountant, body: { orderDate: '2026-10-31' } })).data.id;
  const orderTerm = (await call('GET', `/api/orders/${order}`, { token: accountant })).data.paymentSchedule[0].id;
  const onlyShipment = (await call('POST', `/api/projects/${projectId}/shipments`, { token: accountant, body: { ...base, orderId: order, shipmentNo: `SH-${suffix}-4`, allocations: [{ orderPaymentTermId: orderTerm, amount: 100 }] } })).data.id;
  const blocked = await call('DELETE', `/api/orders/${order}`, { token: accountant });
  assert.equal(blocked.status, 400);
  assert.match(blocked.data.message ?? JSON.stringify(blocked.data), /出貨單/);
  assert.equal((await call('DELETE', `/api/shipments/${onlyShipment}`, { token: sales })).status, 403, '業務不能刪出貨單');
  assert.equal((await call('DELETE', `/api/shipments/${onlyShipment}`, { token: accountant })).status, 204);
  assert.equal((await call('DELETE', `/api/orders/${order}`, { token: accountant })).status, 204);
  // 其他業務看不到這個專案的出貨單
  assert.equal((await call('GET', `/api/projects/${projectId}/shipments`, { token: otherSales })).status, 404);
});

let attachmentId;
await step('專案上方資訊卡：下單日期、訂單金額、已出貨／已開票／待開發票與保固彙總，和各分頁資料一致', async () => {
  const detailed = (await call('GET', `/api/projects/${projectId}`, { token: accountant })).data;
  const overview = detailed.overview;
  const orders = (await call('GET', `/api/projects/${projectId}/orders?pageSize=100`, { token: accountant })).data.items.filter((order) => order.status !== 'cancelled');
  assert.equal(overview.schedule.orderDate, orders.map((order) => order.orderDate).sort()[0], '下單日期＝最早一張有效訂單');
  assert.equal(overview.amounts.orderTotal, orders.reduce((sum, order) => sum + order.total, 0));
  // 已出貨＝各訂單付款條件已分配（不含已取消出貨單）的合計，未稅基準的訂單換算成含稅。
  let shipped = 0;
  for (const order of orders) {
    const detail = (await call('GET', `/api/orders/${order.id}`, { token: accountant })).data;
    const allocated = detail.paymentSchedule.reduce((sum, term) => sum + term.allocated, 0);
    shipped += detail.taxIncluded || detail.amount === 0 ? allocated : Math.round((allocated * detail.total) / detail.amount);
  }
  const invoiced = (await call('GET', `/api/projects/${projectId}/invoices?pageSize=100`, { token: accountant })).data.items
    .filter((invoice) => invoice.status === 'issued')
    .reduce((sum, invoice) => sum + invoice.totalAmount, 0);
  assert.ok(shipped > 0, '這個專案已有出貨單');
  assert.deepEqual(overview.billing, { shipped, invoiced, pending: Math.max(shipped - invoiced, 0), overInvoiced: Math.max(invoiced - shipped, 0) });
  assert.equal(overview.warranty.count, 1);
  assert.equal(overview.warranty.state, 'expiring', '保固期內且 90 天內到期');
  assert.equal(overview.warranty.days, 30);
  // 保固書生效後系統把專案從執行中轉成保固中，進入完成之後的階段，所以有實際完成日。
  assert.equal(detailed.status, 'under_warranty');
  assert.equal(overview.schedule.completedOn, taipeiDate(0), '執行中直接轉保固中也算完成');
  const listed = (await call('GET', `/api/projects?keyword=${encodeURIComponent(`${suffix} 文件專案`)}`, { token: accountant })).data.items.find((item) => item.id === projectId);
  assert.equal(listed.orderDate, overview.schedule.orderDate, '列表下單日與明細 overview 同口徑');
  assert.equal(listed.completedOn, overview.schedule.completedOn, '列表實際完成日與明細同口徑');
  // 列表的訂單金額＝未取消訂單合計，與明細 overview 同口徑；這個專案有一張已取消的訂單，不能算進去。
  const allOrders = (await call('GET', `/api/projects/${projectId}/orders?pageSize=100`, { token: accountant })).data.items;
  assert.ok(allOrders.some((order) => order.status === 'cancelled' && order.amount > 0), '這個專案有已取消的訂單');
  assert.equal(listed.orderAmount, overview.amounts.orderAmount, '列表訂單金額（未稅）與明細同口徑');
  assert.equal(listed.orderTotal, overview.amounts.orderTotal, '列表訂單金額（含稅）與明細同口徑');
  assert.equal(listed.orderAmount, orders.reduce((sum, order) => sum + order.amount, 0), '只加總未取消的訂單');
  const listBy = async (params) => (await call('GET', `/api/projects?keyword=${encodeURIComponent(`${suffix} 文件專案`)}&${params}`, { token: accountant })).data;
  assert.equal((await listBy(`amountField=order&amountMin=${listed.orderAmount}&amountMax=${listed.orderAmount}`)).total, 1, '訂單金額區間篩選命中');
  assert.equal((await listBy(`amountField=order&amountMin=${listed.orderAmount + 1}`)).total, 0, '訂單金額區間篩選排除');
  assert.equal((await listBy('')).sumOrderAmount, listed.orderAmount, '列表上方的訂單合計');
  // 工期起點＝下單日：dateField=start 依最早有效訂單的下單日篩選。
  assert.equal((await listBy(`dateField=start&from=${listed.orderDate}&to=${listed.orderDate}`)).total, 1, '下單日篩選命中');
  const nextDay = new Date(Date.parse(listed.orderDate) + 86400_000).toISOString().slice(0, 10);
  assert.equal((await listBy(`dateField=start&from=${nextDay}`)).total, 0, '下單日篩選排除');
  const byOrderDate = await call('GET', `/api/projects?sort=orderDate&desc=false&pageSize=200`, { token: accountant });
  assert.equal(byOrderDate.status, 200, JSON.stringify(byOrderDate.data));
  const dates = byOrderDate.data.items.map((item) => item.orderDate);
  const firstNoOrder = dates.indexOf(null);
  assert.ok(firstNoOrder === -1 || dates.slice(firstNoOrder).every((value) => value === null), '下單日排序：沒有有效訂單的專案排在最後');
  const withDates = dates.filter((value) => value !== null);
  assert.deepEqual(withDates, [...withDates].sort(), '依下單日由早到晚');
  const sorted = await call('GET', `/api/projects?sort=orderAmount&desc=true&pageSize=200`, { token: accountant });
  assert.equal(sorted.status, 200, JSON.stringify(sorted.data));
  const amounts = sorted.data.items.map((item) => item.orderAmount);
  const firstNull = amounts.indexOf(null);
  assert.ok(firstNull === -1 || amounts.slice(firstNull).every((value) => value === null), '沒有有效訂單的專案排在最後');
  const withOrders = amounts.filter((value) => value !== null);
  assert.deepEqual(withOrders, [...withOrders].sort((a, b) => b - a), '依訂單金額由大到小');
  assert.equal(overview.quoteProgress, null, '不是評估中');
  assert.equal(overview.lostReason, null);

  // 新專案：評估中、沒有訂單與保固書；改為未成案後帶出原因。
  const clientId = (await call('GET', `/api/projects/${projectId}`, { token: sales })).data.client.id;
  const fresh = (await call('POST', '/api/projects', { token: sales, body: { name: `${suffix} 資訊卡`, clientId, expectedAmount: 100000 } })).data.id;
  let card = (await call('GET', `/api/projects/${fresh}`, { token: sales })).data.overview;
  assert.equal(card.schedule.orderDate, null);
  assert.equal(card.warranty.state, 'none');
  assert.equal(card.amounts.expectedTotal, 105000, '預估含稅以公司預設稅率 5% 換算');
  assert.equal(card.quoteProgress, null, '尚未報價');
  assert.deepEqual(card.billing, { shipped: 0, invoiced: 0, pending: 0, overInvoiced: 0 });
  assert.equal((await call('POST', `/api/projects/${fresh}/status`, { token: sales, body: { status: 'lost', reason: '客戶延後採購' } })).status, 200);
  card = (await call('GET', `/api/projects/${fresh}`, { token: sales })).data.overview;
  assert.equal(card.lostReason.reason, '客戶延後採購');
});

await step('附件上傳：API 簽 token → file-server 存檔並回呼 → 列表出現', async () => {
  const result = await upload(sales, 'order', orderId, '客戶訂單.pdf', pdf);
  assert.equal(result.status, 200, JSON.stringify(result.data));
  assert.equal(result.data.size, pdf.length);
  const list = (await call('GET', `/api/attachments?ownerType=order&ownerId=${orderId}`, { token: sales })).data;
  assert.equal(list.items.length, 1);
  assert.equal(list.items[0].fileName, '客戶訂單.pdf');
  assert.equal(list.canDownload, true);
  attachmentId = list.items[0].id;
  assert.equal((await call('GET', `/api/projects/${projectId}/orders`, { token: sales })).data.items.find((o) => o.id === orderId).attachmentCount, 1);
});

await step('附件下載：短效連結取回相同內容與中文檔名', async () => {
  const link = await call('GET', `/api/attachments/${attachmentId}/download`, { token: sales });
  assert.equal(link.status, 200);
  const response = await fetch(`${fileUrl}${link.data.url}`);
  assert.equal(response.status, 200);
  assert.deepEqual(Buffer.from(await response.arrayBuffer()), pdf);
  assert.match(response.headers.get('content-disposition'), /filename\*=UTF-8''%E5%AE%A2%E6%88%B6/);
  const ranged = await fetch(`${fileUrl}${link.data.url}`, { headers: { range: 'bytes=0-3' } });
  assert.equal(ranged.status, 206);
  assert.equal(await ranged.text(), '%PDF');
  assert.equal((await fetch(`${fileUrl}${link.data.url.replace(/token=[^&]+/, 'token=forged.abc')}`)).status, 401);
});

await step('檔案檢查：副檔名不在清單、超過 20MB、檔頭不符、大小不符、token 對不上檔案', async () => {
  assert.equal((await upload(sales, 'order', orderId, 'virus.exe', pdf)).sessionStatus, 400);
  assert.equal((await upload(sales, 'order', orderId, 'big.pdf', pdf, 21 * 1024 * 1024)).sessionStatus, 400);
  const fake = await upload(sales, 'order', orderId, '假的.pdf', Buffer.concat([Buffer.from('MZ'), Buffer.alloc(100)]));
  assert.equal(fake.status, 415);
  const short = await upload(sales, 'order', orderId, '短少.pdf', pdf, pdf.length + 10);
  assert.equal(short.status, 400);
  const session = await call('POST', '/api/files/upload-sessions', { token: sales, body: { ownerType: 'order', ownerId: orderId, fileName: 'a.pdf', size: pdf.length } });
  const other = await call('POST', '/api/files/upload-sessions', { token: sales, body: { ownerType: 'order', ownerId: orderId, fileName: 'b.pdf', size: pdf.length } });
  const swapped = await fetch(`${fileUrl}${other.data.uploadUrl}`, { method: 'PUT', headers: { authorization: `Bearer ${session.data.token}` }, body: pdf });
  assert.equal(swapped.status, 401, '不能拿 A 檔的 token 上傳到 B 檔');
  // 重放同一個有效上傳 token：不得覆寫或誤刪已生效的正式檔案。
  const firstUpload = await fetch(`${fileUrl}${session.data.uploadUrl}`, { method: 'PUT', headers: { authorization: `Bearer ${session.data.token}` }, body: pdf });
  assert.equal(firstUpload.status, 200);
  const tamperedPdf = Buffer.concat([Buffer.from('%PDF-1.7\n%竄改重送內容\n'), Buffer.alloc(pdf.length - Buffer.byteLength('%PDF-1.7\n%竄改重送內容\n') - 7, 0x41), Buffer.from('\n%%EOF\n')]);
  assert.equal(tamperedPdf.length, pdf.length);
  const replayed = await fetch(`${fileUrl}${session.data.uploadUrl}`, { method: 'PUT', headers: { authorization: `Bearer ${session.data.token}` }, body: tamperedPdf });
  assert.equal(replayed.status, 409, '已完成上傳的檔案不可被重送 token 覆寫');
  const attachmentsAfterReplay = (await call('GET', `/api/attachments?ownerType=order&ownerId=${orderId}`, { token: sales })).data.items;
  const uploadedA = attachmentsAfterReplay.find((item) => item.fileName === 'a.pdf');
  assert.ok(uploadedA, 'a.pdf 應完成登記');
  const downloadA = await call('GET', `/api/attachments/${uploadedA.id}/download`, { token: sales });
  assert.equal(downloadA.status, 200);
  assert.deepEqual(Buffer.from(await (await fetch(`${fileUrl}${downloadA.data.url}`)).arrayBuffer()), pdf, '重送失敗後原檔案內容仍完整保留');
  assert.equal((await call('DELETE', `/api/attachments/${uploadedA.id}`, { token: sales })).status, 204);
  const list = (await call('GET', `/api/attachments?ownerType=order&ownerId=${orderId}`, { token: sales })).data;
  assert.equal(list.items.length, 1, '失敗或未完成的上傳不會出現在列表');
});

await step('資料範圍：其他業務看不到也下載不到；回呼端點需要共享密鑰', async () => {
  assert.equal((await call('GET', `/api/attachments?ownerType=order&ownerId=${orderId}`, { token: otherSales })).status, 404);
  assert.equal((await call('GET', `/api/attachments/${attachmentId}/download`, { token: otherSales })).status, 404);
  assert.equal((await call('POST', '/api/files/upload-sessions', { token: otherSales, body: { ownerType: 'order', ownerId: orderId, fileName: 'x.pdf', size: 10 } })).status, 404);
  const callback = await fetch(`${baseUrl}/api/internal/files/${attachmentId}/completed`, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ size: 1, sha256: 'a'.repeat(64) }) });
  assert.equal(callback.status, 401);
});

await step('發票附件：會計上傳、業務可下載（有 invoices:download）；業務不能刪', async () => {
  assert.equal((await upload(accountant, 'invoice', invoiceId, '發票.png', Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), Buffer.alloc(64)]))).status, 200);
  const list = (await call('GET', `/api/attachments?ownerType=invoice&ownerId=${invoiceId}`, { token: sales })).data;
  assert.equal(list.items.length, 1);
  assert.equal(list.canDelete, false);
  assert.equal((await call('GET', `/api/attachments/${list.items[0].id}/download?inline=true`, { token: sales })).status, 200);
  assert.equal((await call('DELETE', `/api/attachments/${list.items[0].id}`, { token: sales })).status, 403);
});

await step('刪除附件後不再列出、連結失效', async () => {
  assert.equal((await call('DELETE', `/api/attachments/${attachmentId}`, { token: sales })).status, 204);
  assert.equal((await call('GET', `/api/attachments?ownerType=order&ownerId=${orderId}`, { token: sales })).data.items.length, 0);
  assert.equal((await call('GET', `/api/attachments/${attachmentId}/download`, { token: sales })).status, 404);
});

await step('專案子資料的搜尋與分頁由後端處理：訂單、出貨、保固、發票、報價，合計不受分頁影響', async () => {
  // 發票號碼在公司內不可重複，每次執行用不同的起始號碼。
  const invoiceBase = Number(String(Date.now()).slice(-7)) * 10;
  // 補到 23 筆訂單（日期比前面的早，不影響其他步驟）、22 筆保固、22 筆發票。
  for (let i = 0; i < 22; i += 1) {
    const no = String(i).padStart(2, '0');
    // 一份報價同時只能有一張有效訂單：產生後隨即取消，下一輪才能再從同一份報價產生。
    const paged = await call('POST', `/api/quotes/${pagingQuoteId}/order`, { token: accountant, body: { orderDate: '2026-01-15', customerPoNo: `PG-${suffix}-${no}` } });
    assert.equal(paged.status, 201, JSON.stringify(paged.data));
    assert.equal((await call('PUT', `/api/orders/${paged.data.id}`, { token: accountant, body: { orderDate: '2026-01-15', customerPoNo: `PG-${suffix}-${no}`, status: 'cancelled' } })).status, 200);
    assert.equal((await call('POST', `/api/projects/${projectId}/shipments`, { token: sales, body: { orderId, shipmentNo: `SG-${suffix}-${no}`, shipDate: '2026-01-20', receiverName: `收貨人 ${no}`, allocations: [{ orderPaymentTermId: terms[2], amount: 1 }] } })).status, 201);
    assert.equal((await call('POST', `/api/projects/${projectId}/warranties`, { token: sales, body: { subject: `分頁保固 ${no}`, startDate: '2026-01-01', endDate: '2027-01-01' } })).status, 201);
    assert.equal((await call('POST', `/api/projects/${projectId}/invoices`, { token: accountant, body: { orderId, invoiceNo: `PG${String(invoiceBase + i).padStart(8, '0')}`, invoiceDate: '2026-02-01', salesAmount: 1000, taxAmount: 50 } })).status, 201);
  }
  const get = async (resource, query) => (await call('GET', `/api/projects/${projectId}/${resource}?${query}`, { token: accountant })).data;
  for (const resource of ['orders', 'shipments', 'warranties', 'invoices']) {
    const first = await get(resource, 'page=1&pageSize=10');
    const second = await get(resource, 'page=2&pageSize=10');
    assert.equal(first.items.length, 10, `${resource} 第一頁 10 筆`);
    assert.equal(first.page, 1);
    assert.equal(second.page, 2);
    assert.ok(first.total >= 22, `${resource} total 是整個專案的筆數：${first.total}`);
    assert.equal(new Set([...first.items, ...second.items].map((row) => row.id)).size, 20, `${resource} 兩頁不重複`);
    const last = await get(resource, `page=${Math.ceil(first.total / 10)}&pageSize=10`);
    assert.ok(last.items.length >= 1 && last.items.length <= 10);
    assert.equal((await get(resource, 'page=1&pageSize=0')).items.length, 1, '每頁筆數下限 1');
  }
  // 預設一頁 20 筆
  assert.equal((await get('orders', '')).items.length, 20);
  // 關鍵字由後端過濾，total 是符合條件的筆數
  const found = await get('orders', `keyword=PG-${suffix}-03`);
  assert.equal(found.total, 1);
  assert.equal(found.items[0].customerPoNo, `PG-${suffix}-03`, '關鍵字可搜尋自訂單號');
  assert.equal((await get('warranties', `keyword=${encodeURIComponent('分頁保固 07')}`)).total, 1);
  assert.equal((await get('shipments', `keyword=${encodeURIComponent('收貨人 09')}`)).total, 1);
  assert.equal((await get('shipments', `keyword=SG-${suffix}-1`)).total, 10, '出貨單號關鍵字（SG-…-10 ~ 19）');
  assert.equal((await get('invoices', `keyword=${String(invoiceBase + 5).padStart(8, '0')}`)).total, 1, '發票號碼存成 AB-12345678 格式，用數字部分搜尋');
  // 合計是整個專案的，不因分頁或關鍵字改變
  const full = await get('orders', 'page=1&pageSize=5');
  assert.equal(full.activeTotal, 105000, '分頁用的 22 張訂單產生後都已取消，不列入合計');
  assert.equal((await get('orders', `keyword=PG-${suffix}-03&pageSize=5`)).activeTotal, full.activeTotal);
  const invoices = await get('invoices', 'page=1&pageSize=5');
  const invoicesPage2 = await get('invoices', 'page=2&pageSize=5');
  assert.equal(invoices.totalAmount, invoicesPage2.totalAmount, '發票合計不受分頁影響');
  assert.ok(invoices.totalAmount >= 22 * 1050);
  assert.equal(invoices.activeCount + invoices.voidedCount, invoices.total, '有效與作廢張數相加等於全部張數，且不受分頁影響');
  assert.equal(invoices.activeCount, invoicesPage2.activeCount);
  // activeOnly 與分頁、關鍵字可以一起用（開發票選訂單用）
  const active = await get('orders', 'activeOnly=true&pageSize=100');
  assert.ok(active.items.every((row) => row.status !== 'cancelled'));
  assert.equal(active.total, 1, '只有第一份報價產生的訂單有效，其餘都已取消');
  const all = await get('orders', 'pageSize=100');
  assert.ok(all.total >= 1 + 22, '不帶 activeOnly 時已取消的也列出');
  // 專案底下的報價也是後端分頁
  const quoted = (await call('GET', `/api/projects/${projectId}/quotes?page=1&pageSize=5`, { token: sales })).data;
  assert.equal(quoted.pageSize, 5);
  assert.equal(typeof quoted.total, 'number');
});

await step('出貨／發票請款整合：期別與訂單過濾、1對多附件摘要、多訂單預開發票不互抵、已取消訂單禁止恢復出貨單', async () => {
  // 1. 同一張出貨單上傳第 2 個檔案（PNG），驗證列表一次帶出 1 對多附件摘要與換算未稅／含稅金額
  const png = Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), Buffer.alloc(64)]);
  assert.equal((await upload(sales, 'shipment', shipmentId, '現場照片.png', png)).status, 200);
  const byTerm1 = (await call('GET', `/api/projects/${projectId}/shipments?orderId=${orderId}&orderPaymentTermId=${terms[0]}`, { token: sales })).data;
  assert.equal(byTerm1.total, 1, '第 1 期訂金只有一張出貨單分配到');
  assert.equal(byTerm1.canDownloadAttachment, true);
  assert.equal(byTerm1.items[0].id, shipmentId);
  assert.equal(byTerm1.items[0].netAmount, 40000);
  assert.equal(byTerm1.items[0].totalAmount, 42000, '外加 5% 稅換算含稅');
  assert.deepEqual(byTerm1.items[0].allocations.map((a) => a.number), [1, 2], '帶出 1-based 期別序號');
  assert.equal(byTerm1.items[0].attachmentCount, 2);
  assert.deepEqual(byTerm1.items[0].attachments.map((a) => a.fileName), ['簽收單.pdf', '現場照片.png']);

  // 2. 第二張有效訂單預先開立訂金發票（0 出貨），不得沖銷第一張訂單的待補開發票；已取消訂單亦禁止恢復底下的出貨單
  const order2 = (await call('POST', `/api/quotes/${secondQuoteId}/order`, { token: accountant, body: { orderDate: '2026-11-10', customerPoNo: `PO-MULTI-${suffix}` } })).data;
  const order2Terms = (await call('GET', `/api/orders/${order2.id}`, { token: accountant })).data.paymentSchedule;
  const preInvNo = `PR${String(Date.now()).slice(-8)}`;
  const preInv = await call('POST', `/api/projects/${projectId}/invoices`, {
    token: accountant,
    body: { orderId: order2.id, invoiceNo: preInvNo, invoiceDate: '2026-11-11', salesAmount: 30000, taxAmount: 1500 },
  });
  assert.equal(preInv.status, 201, JSON.stringify(preInv.data));

  const order1Invoices = (await call('GET', `/api/projects/${projectId}/invoices?orderId=${orderId}`, { token: accountant })).data;
  const order2Invoices = (await call('GET', `/api/projects/${projectId}/invoices?orderId=${order2.id}`, { token: accountant })).data;
  assert.equal(order2Invoices.total, 1, '依 orderId 只回傳第二張訂單的發票');
  assert.equal(order2Invoices.totalAmount, 31500);

  const ordersRes = (await call('GET', `/api/projects/${projectId}/orders?activeOnly=true`, { token: accountant })).data;
  const row1 = ordersRes.items.find((item) => item.id === orderId);
  const row2 = ordersRes.items.find((item) => item.id === order2.id);
  assert.equal(row1.invoicedAmount, order1Invoices.totalAmount);
  assert.equal(row2.shippedTotal, 0);
  assert.equal(row2.invoicedAmount, 31500);
  assert.equal(row2.pendingInvoiceAmount, 0, '預先開票高於已出貨時該單待補開為 0');
  assert.equal(row2.overInvoicedAmount, 31500, '開票超過已出貨的部分列為多開');
  assert.equal(row1.overInvoicedAmount, Math.max(row1.invoicedAmount - row1.shippedTotal, 0));
  assert.equal(ordersRes.billingSummary.pendingInvoiceTotal, row1.pendingInvoiceAmount, '第二張訂單的預開發票不會跨單沖銷第一張訂單的待補開金額');
  assert.equal(ordersRes.billingSummary.overInvoicedTotal, row1.overInvoicedAmount + 31500, '多開與待補開各自計算，可同時存在');
  // 未稅金額只供對照：開票未稅＝有效發票銷售額合計，出貨未稅不會大於含稅。
  const issuedNet = (await call('GET', `/api/projects/${projectId}/invoices?pageSize=100`, { token: accountant })).data.items.filter((invoice) => invoice.status === 'issued').reduce((sum, invoice) => sum + invoice.salesAmount, 0);
  assert.equal(ordersRes.billingSummary.invoicedNet, issuedNet, '已開票未稅＝有效發票銷售額合計');
  assert.equal(row2.invoicedNet, 30000, '預開發票的未稅銷售額');
  assert.ok(ordersRes.billingSummary.shippedNet > 0 && ordersRes.billingSummary.shippedNet <= ordersRes.billingSummary.shippedTotal, '已出貨未稅不大於含稅');
  assert.equal(ordersRes.billingSummary.shippedNet, row1.shippedNet + row2.shippedNet);
  const overview = (await call('GET', `/api/projects/${projectId}`, { token: accountant })).data.overview;
  assert.equal(overview.billing.pending, ordersRes.billingSummary.pendingInvoiceTotal, '上方總覽卡與請款頁籤待補開金額一致');
  assert.equal(overview.billing.overInvoiced, ordersRes.billingSummary.overInvoicedTotal, '上方總覽卡與請款頁籤多開金額一致');
  const profit = (await call('GET', `/api/projects/${projectId}/profit`, { token: admin })).data;
  assert.equal(profit.summary.shippedRevenue, row1.shippedAmount + row2.shippedAmount, '專案損益的已出貨入帳收入依未取消出貨單計算');
  assert.equal(profit.summary.shippedProfit, profit.summary.shippedRevenue - profit.summary.actualCost);
  const orderAmount = (await call('GET', `/api/projects/${projectId}`, { token: admin })).data.overview.amounts.orderAmount;
  assert.equal(profit.summary.orderRevenue, orderAmount, '損益的訂單收入＝未取消訂單的未稅合計，與專案總覽一致');
  assert.equal(profit.summary.actualProfit, Math.round((orderAmount - profit.summary.actualCost) * 100) / 100, '實際毛利以訂單收入計算');
  assert.equal(profit.summary.estimatedProfit, Math.round((orderAmount - profit.summary.estimatedCost) * 100) / 100, '預估毛利以訂單收入計算');

  // 3. 訂單取消後，禁止把底下原本已取消的出貨單改回 shipped
  const tempShip = (await call('POST', `/api/projects/${projectId}/shipments`, {
    token: sales,
    body: { orderId: order2.id, shipmentNo: `SH-CANCEL-${suffix}`, shipDate: '2026-11-12', allocations: [{ orderPaymentTermId: order2Terms[0].id, amount: 10000 }] },
  })).data;
  assert.equal((await call('PUT', `/api/shipments/${tempShip.id}`, {
    token: sales,
    body: { orderId: order2.id, shipmentNo: `SH-CANCEL-${suffix}`, shipDate: '2026-11-12', status: 'cancelled', allocations: [{ orderPaymentTermId: order2Terms[0].id, amount: 10000 }] },
  })).status, 200);
  assert.equal((await call('PUT', `/api/orders/${order2.id}`, {
    token: accountant,
    body: { orderDate: '2026-11-10', status: 'cancelled' },
  })).status, 200);
  const reactivate = await call('PUT', `/api/shipments/${tempShip.id}`, {
    token: sales,
    body: { orderId: order2.id, shipmentNo: `SH-CANCEL-${suffix}`, shipDate: '2026-11-12', status: 'shipped', allocations: [{ orderPaymentTermId: order2Terms[0].id, amount: 10000 }] },
  });
  assert.equal(reactivate.status, 400, '所屬訂單已取消，出貨單不能恢復為有效狀態');
  const cancelledRow = (await call('GET', `/api/projects/${projectId}/orders?pageSize=100`, { token: accountant })).data.items.find((item) => item.id === order2.id);
  assert.equal(cancelledRow.activeInvoiceCount, 1, '已取消訂單仍帶出底下尚未作廢的有效發票張數供提醒');

  // 4. 已取消訂單的發票不計入「已開票」，和已出貨、待補開同一口徑
  assert.equal(ordersRes.billingSummary.invoicedTotal, row1.invoicedAmount + 31500, '取消前第二張訂單的預開發票計入已開票');
  const afterCancel = (await call('GET', `/api/projects/${projectId}/orders?pageSize=100`, { token: accountant })).data.billingSummary;
  assert.equal(afterCancel.invoicedTotal, row1.invoicedAmount, '已取消訂單的發票不計入已開票');
  assert.equal(afterCancel.unlinkedInvoiceCount, 0);
  const detail = (await call('GET', `/api/projects/${projectId}`, { token: accountant })).data;
  assert.equal(detail.overview.billing.invoiced, afterCancel.invoicedTotal, '上方總覽卡與請款頁籤已開票一致');
  assert.equal(detail.summary.invoicedTotal, afterCancel.invoicedTotal, '專案摘要與請款頁籤已開票一致');
});

await step('清理：停用這次建立的測試帳號（不讓公司通訊錄與成員下拉堆滿測試帳號）', async () => {
  for (const account of [`ds-${suffix}`, `da-${suffix}`]) {
    const found = (await call('GET', `/api/admin/users?keyword=${account}`, { token: admin })).data.items.find((user) => user.account === account);
    if (found) assert.equal((await call('PATCH', `/api/admin/users/${found.membershipId}`, { token: admin, body: { isActive: false } })).status, 200, account);
  }
});

console.log(`\n全部 ${passed} 項通過`);
