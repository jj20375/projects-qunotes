/**
 * 第三階段 API 端對端驗證：報價計算、客戶快照、狀態流程與權限、改版、客戶接受回寫專案、
 * PDF／Excel 匯出、Excel 範本匯入與舊報價對照匯入、品項價目、客戶 Excel 匯出入、資料範圍。
 *
 * 前置：API 以 Quote__LoginCaptchaEnabled=false 啟動，且已執行 Seeder（SeedDemoData=true）。
 * 用法：node tests/quotes-smoke.mjs [baseUrl]
 */
import { readFile } from 'node:fs/promises';
import assert from 'node:assert/strict';

const baseUrl = process.argv[2] ?? 'http://127.0.0.1:5280';
const envText = await readFile(new URL('../.env.development-api.local', import.meta.url), 'utf8');
const seedPassword = envText.match(/^Quote__BootstrapAdminPassword=(.+)$/m)?.[1]?.trim();
assert.ok(seedPassword, '找不到 Quote__BootstrapAdminPassword');

const suffix = Date.now().toString(36);
let passed = 0;

async function call(method, path, { token, body, form } = {}) {
  const headers = {};
  if (token) headers.authorization = `Bearer ${token}`;
  if (body !== undefined) headers['content-type'] = 'application/json';
  const response = await fetch(`${baseUrl}${path}`, { method, headers, body: form ?? (body === undefined ? undefined : JSON.stringify(body)) });
  const type = response.headers.get('content-type') ?? '';
  if (type.includes('json')) return { status: response.status, data: await response.json() };
  const bytes = new Uint8Array(await response.arrayBuffer());
  return { status: response.status, bytes, type, disposition: response.headers.get('content-disposition') };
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

const xlsxForm = (bytes, fields = {}) => {
  const form = new FormData();
  form.append('file', new Blob([bytes]), 'quote.xlsx');
  Object.entries(fields).forEach(([key, value]) => value !== undefined && form.append(key, value));
  return form;
};

const items = [
  { lineType: 'section', name: '一、設備' },
  { itemCode: 'A1', name: '伺服器', unit: '台', quantity: 2, unitPrice: 1500, unitCost: 1000 },
  { name: '安裝工資', unit: '式', quantity: 1, unitPrice: 999.5 },
];

const admin = await login('demo-admin');
const manager = await login('demo-manager');
const otherSales = await login('demo-sales');
let sales;
let clientId;
let projectId;
let quoteId;

await step('準備：建立專用業務帳號、客戶與專案', async () => {
  const roles = (await call('GET', '/api/admin/roles', { token: admin })).data;
  const departments = (await call('GET', '/api/admin/departments', { token: admin })).data;
  const created = await call('POST', '/api/admin/users', {
    token: admin,
    body: { account: `qs-${suffix}`, displayName: `報價業務 ${suffix}`, password: seedPassword, departmentId: departments.find((d) => d.code === 'SALES-1').id, roleId: roles.find((r) => r.code === 'sales').id },
  });
  assert.equal(created.status, 201, JSON.stringify(created.data));
  sales = await login(`qs-${suffix}`);
  const client = await call('POST', '/api/clients', {
    token: sales,
    body: { name: `${suffix} 報價客戶`, invoiceTitle: `${suffix} 報價客戶股份有限公司`, taxId: '24536806', paymentTerms: '月結 45 天', contacts: [{ name: '周採購', mobile: '0912345678', email: 'chou@example.com', isPrimary: true }] },
  });
  clientId = client.data.id;
  const project = await call('POST', '/api/projects', { token: sales, body: { name: `${suffix} 報價專案`, clientId } });
  projectId = project.data.id;
});

await step('建立報價：客戶快照、預設條件、金額計算、單號格式、專案轉為報價中', async () => {
  const created = await call('POST', `/api/projects/${projectId}/quotes`, { token: sales, body: { title: '機房設備', discountType: 'percent', discountValue: 10, items } });
  assert.equal(created.status, 201, JSON.stringify(created.data));
  assert.match(created.data.quoteNo, /^Q\d{6}-\d{4}$/);
  quoteId = created.data.id;
  const quote = (await call('GET', `/api/quotes/${quoteId}`, { token: sales })).data;
  assert.equal(quote.clientName, `${suffix} 報價客戶股份有限公司`, '有發票抬頭時以發票抬頭為客戶名稱');
  assert.equal(quote.contactName, '周採購');
  assert.equal(quote.contactPhone, '0912345678');
  assert.equal(quote.paymentTerms, null, '新報價不再自動帶入客戶主檔的付款條件文字');
  assert.deepEqual(quote.paymentSchedule, []);
  assert.deepEqual([quote.subtotal, quote.discountAmount, quote.netAmount, quote.taxAmount, quote.total], [4000, 400, 3600, 180, 3780]);
  assert.equal(quote.items[2].amount, 1000);
  assert.equal(quote.canSeeCost, false);
  assert.equal(quote.items[1].unitCost, null, '沒有 view_cost 的人送出的成本不會存，也看不到');
  assert.deepEqual(quote.actions, ['save', 'submit', 'delete']);
  const project = (await call('GET', `/api/projects/${projectId}`, { token: sales })).data;
  assert.equal(project.status, 'evaluating', '建立報價不改變評估中的專案');
});

await step('驗證：負數、折扣超過 100%、有效期限早於報價日都會被拒絕', async () => {
  const bad = (patch) => call('PUT', `/api/quotes/${quoteId}`, { token: sales, body: { items, ...patch } });
  assert.equal((await bad({ items: [{ name: 'x', quantity: -1, unitPrice: 1 }] })).status, 400);
  assert.equal((await bad({ discountType: 'percent', discountValue: 120 })).status, 400);
  assert.equal((await bad({ quoteDate: '2026-10-29', validUntil: '2026-10-01' })).status, 400);
});

await step('含稅報價：總額 1,050 → 未稅 1,000、稅 50', async () => {
  const result = await call('PUT', `/api/quotes/${quoteId}`, { token: sales, body: { taxIncluded: true, discountType: 'none', items: [{ name: '維護', quantity: 1, unitPrice: 1050 }] } });
  assert.equal(result.status, 200);
  const quote = (await call('GET', `/api/quotes/${quoteId}`, { token: sales })).data;
  assert.deepEqual([quote.netAmount, quote.taxAmount, quote.total], [1000, 50, 1050]);
  await call('PUT', `/api/quotes/${quoteId}`, { token: sales, body: { taxIncluded: false, discountType: 'percent', discountValue: 10, items } });
});

await step('調整至目標總價：整單折讓、湊不到的總額、鎖定品項不動、存檔保留鎖定', async () => {
  const fit = (body) => call('POST', '/api/quotes/fit-total', { token: sales, body });
  const header = { currency: 'TWD', discountType: 'none', taxType: 'taxable', taxIncluded: false, taxRate: 5 };
  // 未稅報價 1,520,000，客戶要含稅 1,520,000。
  const discount = await fit({ quote: { ...header, items: [{ name: '整套', quantity: 1, unitPrice: 1520000 }] }, target: 1520000, basis: 'total', mode: 'discount' });
  assert.equal(discount.status, 200, JSON.stringify(discount.data));
  assert.deepEqual(
    [discount.data.exact, discount.data.discountType, discount.data.discountValue, discount.data.totals.netAmount, discount.data.totals.taxAmount, discount.data.totals.total],
    [true, 'amount', 72381, 1447619, 72381, 1520000],
  );
  // 外加 5% 時總計 10 湊不到（未稅 9 → 9、未稅 10 → 11）。
  const unreachable = (await fit({ quote: { ...header, items: [{ name: 'x', quantity: 1, unitPrice: 100 }] }, target: 10, basis: 'total', mode: 'discount' })).data;
  assert.deepEqual([unreachable.exact, unreachable.nearestBelow, unreachable.nearestAbove], [false, 9, 11]);

  const fitItems = [
    { lineType: 'section', name: '一、設備' },
    { name: '核心設備', quantity: 1, unitPrice: 500000, priceLocked: true },
    { name: '線材', quantity: 2, unitPrice: 300000 },
    { name: '施工', quantity: 1, unitPrice: 420000 },
  ];
  const allocated = (await fit({ quote: { ...header, items: fitItems }, target: 1520000, basis: 'total', mode: 'allocate' })).data;
  assert.equal(allocated.totals.total, 1520000);
  assert.deepEqual(allocated.items.map((line) => line.index), [1, 2, 3], '只回傳品項列，index 對應送出的明細');
  assert.deepEqual([allocated.items[0].unitPrice, allocated.items[0].changed], [500000, false], '鎖定的品項不動');

  // 套用後存檔：後端重算的總計就是目標，鎖定旗標也保存下來。
  const applied = fitItems.map((item, index) => ({ ...item, unitPrice: allocated.items.find((line) => line.index === index)?.unitPrice ?? item.unitPrice }));
  assert.equal((await call('PUT', `/api/quotes/${quoteId}`, { token: sales, body: { ...header, items: applied } })).status, 200);
  const saved = (await call('GET', `/api/quotes/${quoteId}`, { token: sales })).data;
  assert.equal(saved.total, 1520000);
  assert.deepEqual(saved.items.map((item) => item.priceLocked), [false, true, false, false]);

  // 鎖定品項已超過目標、整單折讓不能往上調，都會被拒絕。
  assert.equal((await fit({ quote: { ...header, items: fitItems }, target: 400000, basis: 'total', mode: 'allocate' })).status, 400);
  assert.equal((await fit({ quote: { ...header, items: fitItems }, target: 9999999, basis: 'total', mode: 'discount' })).status, 400);
  await call('PUT', `/api/quotes/${quoteId}`, { token: sales, body: { taxIncluded: false, discountType: 'percent', discountValue: 10, items } });
});

await step('送審後鎖定；業務不能核准；主管退回需原因', async () => {
  assert.equal((await call('POST', `/api/quotes/${quoteId}/submit`, { token: sales })).status, 200);
  assert.equal((await call('PUT', `/api/quotes/${quoteId}`, { token: sales, body: { items } })).status, 400);
  assert.equal((await call('POST', `/api/quotes/${quoteId}/approve`, { token: sales })).status, 403);
  assert.equal((await call('POST', `/api/quotes/${quoteId}/return`, { token: manager, body: {} })).status, 400);
  assert.equal((await call('POST', `/api/quotes/${quoteId}/return`, { token: manager, body: { reason: '單價請再確認' } })).status, 200);
  const quote = (await call('GET', `/api/quotes/${quoteId}`, { token: sales })).data;
  assert.equal(quote.status, 'draft');
  assert.equal(quote.statusReason, '單價請再確認');
});

await step('核准 → 送出 → 改版：新版為草稿、舊版不再是最新', async () => {
  await call('POST', `/api/quotes/${quoteId}/submit`, { token: sales });
  assert.equal((await call('POST', `/api/quotes/${quoteId}/approve`, { token: manager })).status, 200);
  assert.equal((await call('POST', `/api/quotes/${quoteId}/send`, { token: sales })).status, 200);
  const revised = await call('POST', `/api/quotes/${quoteId}/revise`, { token: sales });
  assert.equal(revised.status, 201);
  assert.equal(revised.data.revisionNo, 1);
  const original = (await call('GET', `/api/quotes/${quoteId}`, { token: sales })).data;
  assert.equal(original.isLatest, false);
  assert.equal(original.status, 'sent', '新版送審前舊版維持原狀態');
  assert.deepEqual(original.actions, []);
  // 刪除尚未送審的新版，舊版恢復為最新。
  assert.equal((await call('DELETE', `/api/quotes/${revised.data.id}`, { token: sales })).status, 403, '業務沒有 quotes:delete');
  assert.equal((await call('DELETE', `/api/quotes/${revised.data.id}`, { token: admin })).status, 204);
  assert.equal((await call('GET', `/api/quotes/${quoteId}`, { token: sales })).data.isLatest, true);
});

await step('複製報價單：同專案新草稿（新單號、版次 0、內容相同），來源與版本歷史不受影響；看不到的人 404', async () => {
  const source = (await call('GET', `/api/quotes/${quoteId}`, { token: sales })).data;
  assert.equal(source.canCopy, true);
  const copied = await call('POST', `/api/quotes/${quoteId}/copy`, { token: sales });
  assert.equal(copied.status, 201, JSON.stringify(copied.data));
  assert.notEqual(copied.data.quoteNo, source.quoteNo, '複製會取新單號');
  const copy = (await call('GET', `/api/quotes/${copied.data.id}`, { token: sales })).data;
  assert.equal(copy.status, 'draft');
  assert.equal(copy.revisionNo, 0);
  assert.equal(copy.isLatest, true);
  assert.equal(copy.project.id, source.project.id, '只複製到同一專案');
  assert.equal(copy.total, source.total);
  assert.equal(copy.items.length, source.items.length);
  assert.equal((copy.paymentSchedule ?? []).length, (source.paymentSchedule ?? []).length);
  assert.equal(copy.revisions.length, 1, '複製不是改版，版本歷史只有自己');
  const after = (await call('GET', `/api/quotes/${quoteId}`, { token: sales })).data;
  assert.equal(after.status, 'sent', '來源報價維持原狀態');
  assert.equal(after.isLatest, true);
  assert.equal((await call('POST', `/api/quotes/${quoteId}/copy`, { token: otherSales })).status, 404, '其他業務看不到這張報價');
  assert.equal((await call('POST', `/api/quotes/${quoteId}/copy`, {})).status, 401);
  assert.equal((await call('DELETE', `/api/quotes/${copied.data.id}`, { token: admin })).status, 204);
});

let revisionId;
await step('改版送審後舊版作廢；客戶接受回寫專案報價單金額，專案狀態維持原樣', async () => {
  revisionId = (await call('POST', `/api/quotes/${quoteId}/revise`, { token: sales })).data.id;
  await call('PUT', `/api/quotes/${revisionId}`, { token: sales, body: { discountType: 'amount', discountValue: 600, items } });
  await call('POST', `/api/quotes/${revisionId}/submit`, { token: sales });
  assert.equal((await call('GET', `/api/quotes/${quoteId}`, { token: sales })).data.status, 'superseded');
  await call('POST', `/api/quotes/${revisionId}/approve`, { token: manager });
  await call('POST', `/api/quotes/${revisionId}/send`, { token: sales });
  assert.equal((await call('POST', `/api/quotes/${revisionId}/reject`, { token: sales, body: {} })).status, 400, '拒絕需原因');
  assert.equal((await call('POST', `/api/quotes/${revisionId}/accept`, { token: sales })).status, 200);
  const project = (await call('GET', `/api/projects/${projectId}`, { token: sales })).data;
  assert.equal(project.status, 'evaluating', '客戶接受報價不改專案狀態，簽訂訂單才算執行中');
  assert.equal(project.wonAt, null, '還沒進入執行中，不記成交時間');
  assert.ok(!project.history.some((row) => /客戶接受報價/.test(row.reason ?? '')), '接受報價不寫專案狀態紀錄');
  assert.equal(project.contractAmount, 3400);
  assert.equal(project.contractTotal, 3570);
  const revisions = (await call('GET', `/api/quotes/${revisionId}`, { token: sales })).data.revisions;
  assert.deepEqual(revisions.map((r) => r.status), ['superseded', 'accepted']);
  // 搜尋可以直接輸入畫面上含版次的單號（例：Q202611-0012-R2）
  const quoteNo = (await call('GET', `/api/quotes/${revisionId}`, { token: sales })).data.quoteNo;
  const byLabel = (await call('GET', `/api/quotes?keyword=${encodeURIComponent(`${quoteNo}-R2`)}&latestOnly=false`, { token: sales })).data;
  assert.deepEqual(byLabel.items.map((row) => row.id), [revisionId]);
  assert.equal((await call('GET', `/api/quotes?keyword=${encodeURIComponent(`${quoteNo}-R9`)}&latestOnly=false`, { token: sales })).data.total, 0);
  // 一個專案可以有多份定案報價：另一份報價（不同單號）接受後，報價單金額為兩份合計。
  const sendOut = async (quoteId) => {
    await call('POST', `/api/quotes/${quoteId}/submit`, { token: sales });
    await call('POST', `/api/quotes/${quoteId}/approve`, { token: manager });
    await call('POST', `/api/quotes/${quoteId}/send`, { token: sales });
  };
  const another = (await call('POST', `/api/projects/${projectId}/quotes`, { token: sales, body: { title: '追加報價', items } })).data.id;
  const stillOpen = (await call('POST', `/api/projects/${projectId}/quotes`, { token: sales, body: { title: '評估中報價', items } })).data.id;
  await sendOut(another);
  await sendOut(stillOpen);
  const second = await call('POST', `/api/quotes/${another}/accept`, { token: sales });
  assert.equal(second.status, 200, JSON.stringify(second.data));
  const anotherQuote = (await call('GET', `/api/quotes/${another}`, { token: sales })).data;
  const combined = (await call('GET', `/api/projects/${projectId}`, { token: sales })).data;
  assert.equal(combined.contractAmount, Math.round((3400 + anotherQuote.netAmount) * 100) / 100, '報價單金額為所有已接受報價的未稅合計');
  assert.equal(combined.contractTotal, Math.round((3570 + anotherQuote.total) * 100) / 100, '含稅報價單金額為所有已接受報價的合計');
  assert.equal((await call('GET', `/api/quotes/${revisionId}`, { token: sales })).data.status, 'accepted', '先前的定案報價不受影響');
  assert.equal((await call('GET', `/api/quotes/${stillOpen}`, { token: sales })).data.status, 'sent', '其他進行中的報價不會被自動作廢');
  const profit = (await call('GET', `/api/projects/${projectId}/profit`, { token: admin })).data;
  assert.equal(profit.summary.basis, 'accepted');
  assert.deepEqual(profit.baselineQuotes.map((quote) => quote.id).sort(), [revisionId, another].sort(), '損益基準為所有定案報價');
  assert.equal(profit.summary.estimatedRevenue, combined.contractAmount, '預估收入等於定案報價合計');
  assert.equal(profit.summary.orderRevenue, null, '還沒有訂單時沒有訂單收入');
  assert.equal(profit.summary.estimatedProfit, null, '還沒有訂單時不計算毛利');
});

await step('付款條件分期：金額由後端換算、尾差補最後一期、送審前須等於總價、改版與客戶頁沿用', async () => {
  // 用獨立專案，避免影響其他步驟對報價數量的斷言。
  const pid = (await call('POST', '/api/projects', { token: sales, body: { name: `${suffix} 分期專案`, clientId } })).data.id;
  const lines = (unitPrice) => [{ name: '設備', unit: '式', quantity: 1, unitPrice }];
  const create = async (body) => {
    const created = await call('POST', `/api/projects/${pid}/quotes`, { token: sales, body });
    assert.equal(created.status, 201, JSON.stringify(created.data));
    return created.data.id;
  };
  const get = async (id) => (await call('GET', `/api/quotes/${id}`, { token: sales })).data;

  // 未稅（外加）報價：基準為未稅金額 10,000；比例列換算成 3,000、4,000。
  const a = await create({ title: '分期 A', taxIncluded: false, items: lines(10000), paymentSchedule: [
    { description: '訂金', inputMode: 'percent', percent: 30, deliveryTerms: '簽約後 7 天內出貨第一批\n含安裝' },
    { description: '到貨', inputMode: 'percent', percent: 40 },
  ] });
  let quote = await get(a);
  assert.equal(quote.paymentBase, 10000);
  assert.deepEqual(quote.paymentSchedule.map((row) => row.amount), [3000, 4000]);
  assert.deepEqual(quote.paymentSchedule.map((row) => row.deliveryTerms), ['簽約後 7 天內出貨第一批\n含安裝', null], '每一期各自帶交貨條件，沒填的為 null');

  const early = await call('POST', `/api/quotes/${a}/submit`, { token: sales });
  assert.equal(early.status, 400, '分期加總不等於總價不能送審');
  assert.match(early.data.message ?? JSON.stringify(early.data), /尚差 3,000/);

  const full = [
    { description: '訂金', inputMode: 'percent', percent: 30, deliveryTerms: '簽約後 7 天內出貨第一批\n含安裝' },
    { description: '到貨', inputMode: 'percent', percent: 40 },
    { description: '驗收', inputMode: 'amount', amount: 3000 },
  ];
  assert.equal((await call('PUT', `/api/quotes/${a}`, { token: sales, body: { items: lines(10000), paymentSchedule: full } })).status, 200);
  // 沒帶 paymentSchedule 代表不變更；明細改價後比例列金額跟著變，金額列不動。
  assert.equal((await call('PUT', `/api/quotes/${a}`, { token: sales, body: { items: lines(20000) } })).status, 200);
  quote = await get(a);
  assert.deepEqual(quote.paymentSchedule.map((row) => row.amount), [6000, 8000, 3000]);
  assert.equal((await call('POST', `/api/quotes/${a}/submit`, { token: sales })).status, 400);
  full[2].amount = 6000;
  assert.equal((await call('PUT', `/api/quotes/${a}`, { token: sales, body: { items: lines(20000), paymentSchedule: full } })).status, 200);

  // 輸入檢查：缺說明、比例超過 100、輸入方式不正確。
  const bad = (schedule) => call('PUT', `/api/quotes/${a}`, { token: sales, body: { items: lines(20000), paymentSchedule: schedule } });
  assert.equal((await bad([{ description: '', inputMode: 'percent', percent: 10 }])).status, 400);
  assert.equal((await bad([{ description: 'x', inputMode: 'percent', percent: 101 }])).status, 400);
  assert.equal((await bad([{ description: 'x', inputMode: 'other', percent: 10 }])).status, 400);
  assert.equal((await bad([{ description: 'x', inputMode: 'percent', percent: 10, deliveryTerms: 'a'.repeat(501) }])).status, 400, '單期交貨條件上限 500 字');
  assert.equal((await get(a)).paymentSchedule.length, 3, '輸入錯誤時不改動既有分期');

  assert.equal((await call('POST', `/api/quotes/${a}/submit`, { token: sales })).status, 200);
  await call('POST', `/api/quotes/${a}/approve`, { token: manager });
  await call('POST', `/api/quotes/${a}/send`, { token: sales });

  // 客戶公開頁帶出分期（金額為後端換算結果）。
  const link = await call('POST', `/api/quotes/${a}/share-links`, { token: sales, body: { expireDays: 7 } });
  assert.equal(link.status, 201, JSON.stringify(link.data));
  const view = await call('POST', '/api/public/quotes/view', { body: { token: link.data.token } });
  assert.deepEqual(view.data.quote.paymentSchedule.map((row) => row.amount), [6000, 8000, 6000]);
  assert.equal(view.data.quote.paymentSchedule[0].deliveryTerms, '簽約後 7 天內出貨第一批\n含安裝');

  // 改版沿用分期。
  const revision = await call('POST', `/api/quotes/${a}/revise`, { token: sales });
  assert.equal(revision.status, 201);
  const copied = await get(revision.data.id);
  assert.deepEqual(copied.paymentSchedule.map((row) => [row.description, row.amount]), [['訂金', 6000], ['到貨', 8000], ['驗收', 6000]]);
  assert.equal(copied.paymentSchedule[0].deliveryTerms, '簽約後 7 天內出貨第一批\n含安裝', '改版沿用每期的交貨條件');

  // 含稅報價：基準為含稅總計 100；33.33% × 2 + 33.34% 各自四捨五入只有 99，尾差補在最後一期。
  const b = await create({ title: '分期 B', taxIncluded: true, items: lines(100), paymentSchedule: [
    { description: '一', inputMode: 'percent', percent: 33.33 },
    { description: '二', inputMode: 'percent', percent: 33.33 },
    { description: '三', inputMode: 'percent', percent: 33.34 },
  ] });
  quote = await get(b);
  assert.equal(quote.paymentBase, 100);
  assert.deepEqual(quote.paymentSchedule.map((row) => row.amount), [33, 33, 34]);
  assert.equal((await call('POST', `/api/quotes/${b}/submit`, { token: sales })).status, 200, '尾差補齊後加總等於含稅總計');

  // 沒有分期的報價不受限制。
  const c = await create({ title: '無分期', items: lines(500) });
  assert.equal((await call('POST', `/api/quotes/${c}/submit`, { token: sales })).status, 200);
});

await step('匯出 PDF 與 Excel', async () => {
  const pdf = await call('GET', `/api/quotes/${revisionId}/pdf`, { token: sales });
  assert.equal(pdf.status, 200);
  assert.equal(pdf.type, 'application/pdf');
  assert.equal(String.fromCharCode(...pdf.bytes.slice(0, 4)), '%PDF');
  const excel = await call('GET', `/api/quotes/${revisionId}/excel`, { token: sales });
  assert.equal(excel.status, 200);
  assert.equal(String.fromCharCode(...excel.bytes.slice(0, 2)), 'PK');
  assert.match(decodeURIComponent(excel.disposition), /-R2/, '刪除過的 R1 不重複使用，新版為 R2');
});

await step('Excel 往返：匯出的報價再匯入，明細與金額相同', async () => {
  const excel = await call('GET', `/api/quotes/${revisionId}/excel`, { token: sales });
  const uploaded = await call('POST', '/api/quote-imports', { token: sales, form: xlsxForm(excel.bytes, { kind: 'excel_template' }) });
  assert.equal(uploaded.status, 201, JSON.stringify(uploaded.data));
  const preview = uploaded.data.preview;
  assert.equal(preview.items.length, 3);
  assert.equal(preview.header.clientName ?? preview.header.ClientName, `${suffix} 報價客戶股份有限公司`);
  assert.deepEqual(preview.warnings, []);
  const header = preview.header;
  const quote = {
    title: header.Title,
    discountType: header.DiscountType,
    discountValue: Number(header.DiscountValue),
    items: preview.items.map(({ lineType, itemCode, name, spec, unit, quantity, unitPrice, discountRate, remark }) => ({ lineType, itemCode, name, spec, unit, quantity, unitPrice, discountRate, remark })),
  };
  const confirmed = await call('POST', `/api/quote-imports/${uploaded.data.id}/confirm`, { token: sales, body: { projectId, quote } });
  assert.equal(confirmed.status, 201, JSON.stringify(confirmed.data));
  const imported = (await call('GET', `/api/quotes/${confirmed.data.id}`, { token: sales })).data;
  assert.equal(imported.source, 'excel_template');
  assert.equal(imported.total, 3570);
  assert.equal((await call('POST', `/api/quote-imports/${uploaded.data.id}/confirm`, { token: sales, body: { projectId, quote } })).status, 400, '同一份匯入只能確認一次');
});

await step('匯入範本下載；非 .xlsx 被拒', async () => {
  const template = await call('GET', '/api/quotes/import-template', { token: sales });
  assert.equal(template.status, 200);
  const form = new FormData();
  form.append('file', new Blob(['a,b']), 'old.xls');
  assert.equal((await call('POST', '/api/quote-imports', { token: sales, form })).status, 400);
});

await step('舊報價：以對照設定（欄字母／儲存格）匯入', async () => {
  const profile = await call('POST', '/api/import-mapping-profiles', {
    token: sales,
    body: { name: `對照 ${suffix}`, headerRow: 11, dataStartRow: 12, columns: { Name: 'C', Unit: 'E', Quantity: 'F', UnitPrice: 'G' }, cells: { ClientName: 'B5', Title: 'B8' } },
  });
  assert.equal(profile.status, 201, JSON.stringify(profile.data));
  assert.equal((await call('POST', '/api/import-mapping-profiles', { token: sales, body: { name: 'bad', columns: { Name: '3' } } })).status, 400);
  const excel = await call('GET', `/api/quotes/${revisionId}/excel`, { token: sales });
  const uploaded = await call('POST', '/api/quote-imports', { token: sales, form: xlsxForm(excel.bytes, { kind: 'legacy_excel', mappingProfileId: profile.data.id }) });
  assert.equal(uploaded.status, 201, JSON.stringify(uploaded.data));
  const preview = uploaded.data.preview;
  assert.deepEqual(preview.items.map((item) => item.name), ['一、設備', '伺服器', '安裝工資']);
  assert.equal(preview.items[1].quantity, 2);
  assert.equal(preview.header.ClientName, `${suffix} 報價客戶股份有限公司`);
  assert.equal(preview.header.Title, '機房設備');
});

await step('資料範圍：其他業務看不到也搜不到這些報價', async () => {
  assert.equal((await call('GET', `/api/quotes/${revisionId}`, { token: otherSales })).status, 404);
  const search = (await call('GET', `/api/quotes?keyword=${encodeURIComponent(suffix)}`, { token: otherSales })).data;
  assert.equal(search.total, 0);
  const mine = (await call('GET', `/api/quotes?keyword=${encodeURIComponent(suffix)}&status=accepted`, { token: sales })).data;
  assert.equal(mine.total, 2, '同專案兩份已接受報價');
  const all = (await call('GET', `/api/projects/${projectId}/quotes`, { token: sales })).data;
  assert.equal(all.total, 5, '專案報價清單包含舊版本、追加定案報價、評估中報價與匯入的新報價');
});

await step('品項價目：業務只能查詢，成本只給 view_cost', async () => {
  const created = await call('POST', '/api/products', { token: admin, body: { code: `P-${suffix}`, name: `${suffix} 交換器`, unit: '台', defaultPrice: 12000, defaultCost: 8000 } });
  assert.equal(created.status, 201);
  assert.equal((await call('POST', '/api/products', { token: sales, body: { code: 'x', name: 'x' } })).status, 403);
  const forSales = (await call('GET', `/api/products?keyword=${suffix}`, { token: sales })).data.items[0];
  assert.equal(forSales.defaultCost, null);
  const forAdmin = (await call('GET', `/api/products?keyword=${suffix}`, { token: admin })).data.items[0];
  assert.equal(forAdmin.defaultCost, 8000);
});

await step('客戶 Excel：匯出、dryRun 預覽、正式匯入；業務沒有匯出入權限', async () => {
  assert.equal((await call('GET', '/api/clients/export', { token: sales })).status, 403);
  const exported = await call('GET', '/api/clients/export', { token: admin });
  assert.equal(exported.status, 200);
  const dry = await call('POST', '/api/clients/import?dryRun=true', { token: admin, form: xlsxForm(exported.bytes) });
  assert.equal(dry.status, 200, JSON.stringify(dry.data));
  assert.equal(dry.data.summary.errors, 0);
  assert.equal(dry.data.summary.created, 0);
  assert.ok(dry.data.summary.updated > 0);
  const real = await call('POST', '/api/clients/import', { token: admin, form: xlsxForm(exported.bytes) });
  assert.equal(real.data.summary.updated, dry.data.summary.updated);
  const client = (await call('GET', `/api/clients/${clientId}`, { token: admin })).data;
  assert.equal(client.contacts.length, 1, '同名聯絡人不重複建立');
  assert.equal((await call('POST', '/api/clients/import?dryRun=true', { token: sales, form: xlsxForm(exported.bytes) })).status, 403);
});

await step('未成案專案重新報價：送審舊草稿或新增報價都回到評估中；報價列表可用客戶簡稱搜尋', async () => {
  const shortName = `簡${suffix}`;
  const client = await call('POST', '/api/clients', { token: sales, body: { name: `${suffix} 重報客戶`, shortName } });
  assert.equal(client.status, 201, JSON.stringify(client.data));
  const project = (await call('POST', '/api/projects', { token: sales, body: { name: `${suffix} 重新報價`, clientId: client.data.id } })).data.id;
  const status = async () => (await call('GET', `/api/projects/${project}`, { token: sales })).data;
  const markLost = async () => assert.equal((await call('POST', `/api/projects/${project}/status`, { token: sales, body: { status: 'lost', reason: '價格' } })).status, 200);

  const draft = (await call('POST', `/api/projects/${project}/quotes`, { token: sales, body: { items } })).data.id;
  assert.equal((await status()).status, 'evaluating');
  await markLost();
  assert.equal((await call('POST', `/api/quotes/${draft}/submit`, { token: sales })).status, 200);
  let detail = await status();
  assert.equal(detail.status, 'evaluating', '送審未成案前建立的草稿要回到評估中');
  assert.match(detail.history[0].reason, /重新報價/);

  await markLost();
  assert.equal((await call('POST', `/api/projects/${project}/quotes`, { token: sales, body: { items } })).status, 201);
  detail = await status();
  assert.equal(detail.status, 'evaluating', '未成案的專案新增報價要回到評估中');
  assert.match(detail.history[0].reason, /重新報價：建立報價單/);

  const found = (await call('GET', `/api/quotes?keyword=${encodeURIComponent(shortName)}`, { token: sales })).data;
  assert.equal(found.total, 2, '以客戶簡稱找到這個客戶的兩份報價');
});

await step('清理：停用這次建立的測試帳號（不讓公司通訊錄與成員下拉堆滿測試帳號）', async () => {
  for (const account of [`qs-${suffix}`]) {
    const found = (await call('GET', `/api/admin/users?keyword=${account}`, { token: admin })).data.items.find((user) => user.account === account);
    if (found) assert.equal((await call('PATCH', `/api/admin/users/${found.membershipId}`, { token: admin, body: { isActive: false } })).status, 200, account);
  }
});

console.log(`\n全部 ${passed} 項通過`);
