/**
 * 第五階段 Dashboard 驗證：在獨立的新公司建立已知資料，核對三種業績口徑、月／季／年、去年同期、
 * 案件數與成交率、業務排行、到期保固、應收帳款、資料範圍、金額權限、部門篩選與會計年度設定。
 *
 * 前置：API 以 Quote__LoginCaptchaEnabled=false 啟動。
 * 用法：node tests/dashboard-smoke.mjs [baseUrl]
 */
import { readFile } from 'node:fs/promises';
import assert from 'node:assert/strict';

const baseUrl = process.argv[2] ?? 'http://127.0.0.1:5280';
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

async function ok(promise, expected = [200, 201]) {
  const result = await promise;
  assert.ok(expected.includes(result.status), JSON.stringify(result.data));
  return result.data;
}

async function step(name, fn) {
  await fn();
  passed += 1;
  console.log(`✓ ${name}`);
}

// 台灣時間的今天、昨天、30 天後、去年同日
const taipei = (offsetDays = 0, years = 0) => {
  const date = new Date(Date.now() + 8 * 3600_000 + offsetDays * 86400_000);
  date.setUTCFullYear(date.getUTCFullYear() + years);
  return date.toISOString().slice(0, 10);
};
const today = taipei();
const summary = async (token, query = '') => ok(call('GET', `/api/dashboard/summary?metric=orders${query}`, { token }));

const platform = await login('admin');
let admin;
let salesA;
let salesB;
let viewer;
let salesDept;
let financeDept;

await step('準備：新公司、部門、兩位業務、一位唯讀成員', async () => {
  await ok(call('POST', '/api/platform/companies', { token: platform, body: { name: `Dashboard ${suffix}`, slug: `dash-${suffix}`, adminAccount: `dash-${suffix}`, adminDisplayName: '戰情管理員', adminPassword: seedPassword } }));
  admin = await login(`dash-${suffix}`);
  const root = (await ok(call('GET', '/api/admin/departments', { token: admin })))[0];
  salesDept = (await ok(call('POST', '/api/admin/departments', { token: admin, body: { parentId: root.id, name: '業務部' } }))).id;
  financeDept = (await ok(call('POST', '/api/admin/departments', { token: admin, body: { parentId: root.id, name: '財務部' } }))).id;
  const roles = await ok(call('GET', '/api/admin/roles', { token: admin }));
  const role = (code) => roles.find((value) => value.code === code).id;
  for (const [account, roleCode] of [['a', 'sales'], ['b', 'sales'], ['v', 'viewer']]) {
    await ok(call('POST', '/api/admin/users', { token: admin, body: { account: `dash-${account}-${suffix}`, displayName: `業務${account.toUpperCase()}`, password: seedPassword, departmentId: salesDept, roleId: role(roleCode) } }));
  }
  salesA = await login(`dash-a-${suffix}`);
  salesB = await login(`dash-b-${suffix}`);
  viewer = await login(`dash-v-${suffix}`);
});

let p1;
let p2;
await step('準備：定案報價、訂單（含去年同月與已取消）、發票（含已取消訂單的發票）、出貨、未得標、保固', async () => {
  // 客戶歸在業務部：兩位業務才選得到（客戶依所屬部門隔離）。
  const client = (await ok(call('POST', '/api/clients', { token: admin, body: { name: '戰情客戶', departmentId: salesDept } }))).id;
  p1 = (await ok(call('POST', '/api/projects', { token: salesA, body: { name: 'P1', clientId: client } }))).id;
  p2 = (await ok(call('POST', '/api/projects', { token: salesB, body: { name: 'P2', clientId: client } }))).id;
  const p3 = (await ok(call('POST', '/api/projects', { token: admin, body: { name: 'P3 財務部', clientId: client, departmentId: financeDept } }))).id;
  const p4 = (await ok(call('POST', '/api/projects', { token: salesB, body: { name: 'P4 未得標', clientId: client } }))).id;

  // 訂單一律由定案報價產生（金額＝報價未稅金額，一份報價一張有效訂單），所以每張訂單各接受一份報價：
  // P1 兩份（100,000 本月、50,000 去年同月）、P2 30,000、P3 7,000；報價接受口徑合計 187,000。
  const accept = async (project, token, unitPrice) => {
    const quote = await ok(call('POST', `/api/projects/${project}/quotes`, { token, body: { items: [{ name: '服務', quantity: 1, unitPrice }] } }));
    await ok(call('POST', `/api/quotes/${quote.id}/submit`, { token }));
    await ok(call('POST', `/api/quotes/${quote.id}/approve`, { token: admin }));
    await ok(call('POST', `/api/quotes/${quote.id}/send`, { token }));
    await ok(call('POST', `/api/quotes/${quote.id}/accept`, { token }));
    return quote.id;
  };
  const order = async (quoteId, date) => (await ok(call('POST', `/api/quotes/${quoteId}/order`, { token: admin, body: { orderDate: date } }))).id;
  const invoice = (project, orderId, no, amount) =>
    ok(call('POST', `/api/projects/${project}/invoices`, { token: admin, body: { orderId, invoiceNo: no, invoiceDate: today, salesAmount: amount, taxAmount: amount * 0.05 } }));
  const n = String(Date.now()).slice(-8);
  const p1Order = await order(await accept(p1, salesA, 100000), today);
  await order(await accept(p1, salesA, 50000), taipei(0, -1));
  // P2：先產生一張、開一張發票後再取消（訂單與發票都不列入接單、開票口徑），再從同一份報價重新產生有效訂單。
  const p2Quote = await accept(p2, salesB, 30000);
  const cancelled = await order(p2Quote, today);
  await invoice(p2, cancelled, `DC-${n}`, 5000);
  await ok(call('PUT', `/api/orders/${cancelled}`, { token: admin, body: { orderDate: today, status: 'cancelled' } }));
  const p2Order = await order(p2Quote, today);
  await order(await accept(p3, admin, 7000), today);
  // 客戶接受報價與簽訂訂單都不會自動改專案狀態：成交（執行中）由人工變更，成交率才會算進來。
  for (const project of [p1, p2, p3]) await ok(call('POST', `/api/projects/${project}/status`, { token: admin, body: { status: 'in_progress' } }));

  await invoice(p1, p1Order, `DA-${n}`, 80000);
  await invoice(p2, p2Order, `DB-${n}`, 20000);

  // 出貨（業績預設口徑）：P1 全額出貨 100,000（開票 80,000 → 待補開含稅 21,000），P2 出貨 10,000（開票 20,000 → 多開含稅 10,500）。
  const ship = async (project, orderId, amount, no) => {
    const term = (await ok(call('GET', `/api/orders/${orderId}`, { token: admin }))).paymentSchedule[0].id;
    await ok(call('POST', `/api/projects/${project}/shipments`, { token: admin, body: { orderId, shipmentNo: no, shipDate: today, allocations: [{ orderPaymentTermId: term, amount }] } }));
  };
  await ship(p1, p1Order, 100000, `SA-${n}`);
  await ship(p2, p2Order, 10000, `SB-${n}`);

  await ok(call('POST', `/api/projects/${p4}/status`, { token: salesB, body: { status: 'lost', reason: '價格' } }));
  await ok(call('POST', `/api/projects/${p1}/warranties`, { token: admin, body: { subject: '主機', startDate: today, endDate: taipei(30) } }));
});

await step('公司管理員：接單口徑的本月、去年同月、年度累計與成長率（排除已取消訂單）', async () => {
  const data = await summary(admin);
  const month = data.currentMonthIndex;
  assert.equal(data.trend.thisYear[month], 137000);
  assert.equal(data.trend.lastYear[month], 50000);
  assert.equal(data.kpi.yearToDate, 137000);
  assert.equal(data.kpi.lastYearToDate, 50000);
  assert.equal(data.kpi.growthRate, 174);
  assert.equal(data.kpi.currentMonth, 137000);
  assert.equal(data.quarters.thisYear[Math.floor(month / 3)], 137000);
  assert.equal(data.monthLabels.length, 12);
});

await step('四種業績口徑的年度合計（未稅）；預設口徑是出貨；開票不含已取消訂單的發票', async () => {
  const data = await summary(admin);
  assert.deepEqual(data.totals, { shipped: 110000, accepted: 187000, orders: 137000, invoiced: 100000 });
  const byDefault = await ok(call('GET', '/api/dashboard/summary', { token: admin }));
  assert.equal(byDefault.metric, 'shipped', '沒有指定口徑時以出貨計算業績');
  assert.equal(byDefault.trend.thisYear[byDefault.currentMonthIndex], 110000);
  const accepted = await ok(call('GET', '/api/dashboard/summary?metric=accepted', { token: admin }));
  assert.equal(accepted.trend.thisYear[accepted.currentMonthIndex], 187000);
  assert.equal((await call('GET', '/api/dashboard/summary?metric=profit', { token: admin })).status, 400);
});

await step('案件數與成交率：成交 3、未成案 1 → 75%；有保固書已開始的專案自動為保固中', async () => {
  const { projects } = await summary(admin);
  assert.equal(projects.won, 3);
  assert.equal(projects.lost, 1);
  assert.equal(projects.winRate, 75);
  assert.equal(projects.createdThisYear, 4);
  assert.equal(projects.statusCounts.in_progress, 2);
  assert.equal(projects.statusCounts.under_warranty, 1, 'P1 的保固今天開始');
  assert.equal(projects.statusCounts.lost, 1);
  assert.equal(projects.active, 2, '進行中案件＝評估中＋執行中');
});

await step('業務排行與到期保固（分頁與關鍵字）', async () => {
  const data = await summary(admin);
  assert.deepEqual(data.ranking.map((row) => [row.name, row.amount]), [['業務A', 100000], ['業務B', 30000], ['戰情管理員', 7000]]);
  assert.equal(data.expiringWarranties.count, 1);

  // 清單走分頁 API：total、頁碼、關鍵字都由後端處理。
  const warranties = await ok(call('GET', '/api/dashboard/expiring-warranties?page=1&pageSize=10', { token: admin }));
  assert.equal(warranties.total, 1);
  assert.equal(warranties.items[0].subject, '主機');
  assert.match(warranties.items[0].warrantyNo, /^W\d{6}-\d{4}$/, '保固書編號由系統產生');
  assert.equal((await ok(call('GET', '/api/dashboard/expiring-warranties?keyword=主機', { token: admin }))).total, 1);
  assert.equal((await ok(call('GET', '/api/dashboard/expiring-warranties?keyword=不存在的關鍵字', { token: admin }))).total, 0);
  assert.equal((await ok(call('GET', '/api/dashboard/expiring-warranties?page=2&pageSize=1', { token: admin }))).items.length, 0);
});

await step('帳務提醒：逐專案計算待補開與多開（含稅），清單依金額分頁、支援關鍵字；沒有金額權限看不到', async () => {
  const data = await summary(admin);
  assert.deepEqual(data.billingAlerts, { pendingTotal: 21000, pendingProjects: 1, overTotal: 10500, overProjects: 1 });
  const pending = await ok(call('GET', '/api/dashboard/billing-alerts?kind=pending&page=1&pageSize=10', { token: admin }));
  assert.deepEqual(pending.items.map((row) => [row.projectName, row.shipped, row.invoiced, row.amount]), [['P1', 105000, 84000, 21000]]);
  const over = await ok(call('GET', '/api/dashboard/billing-alerts?kind=over', { token: admin }));
  assert.deepEqual(over.items.map((row) => [row.projectName, row.amount]), [['P2', 10500]], '已取消訂單的發票不算多開');
  assert.equal((await ok(call('GET', '/api/dashboard/billing-alerts?kind=pending&keyword=不存在', { token: admin }))).total, 0);
  assert.equal((await call('GET', '/api/dashboard/billing-alerts?kind=wrong', { token: admin })).status, 400);
  assert.deepEqual((await summary(salesA)).billingAlerts, { pendingTotal: 21000, pendingProjects: 1, overTotal: 0, overProjects: 0 }, '只算看得到的專案');
  assert.equal((await summary(viewer)).billingAlerts, null);
  assert.equal((await call('GET', '/api/dashboard/billing-alerts', { token: viewer })).status, 403);
});

await step('部門篩選：業務部不含財務部的專案', async () => {
  const data = await summary(admin, `&departmentId=${salesDept}`);
  assert.equal(data.totals.orders, 130000);
});

await step('資料範圍：業務 A 只看到自己的業績，沒有全員排行', async () => {
  const data = await summary(salesA);
  assert.deepEqual(data.totals, { shipped: 100000, accepted: 150000, orders: 100000, invoiced: 80000 });
  assert.equal(data.ranking, null);
  const b = await summary(salesB);
  assert.equal(b.totals.orders, 30000);
  assert.equal(b.projects.lost, 1);
  assert.equal(b.projects.won, 1);
});

await step('沒有 view_amount：只有件數、金額全為 null', async () => {
  const data = await summary(viewer);
  assert.equal(data.canViewAmount, false);
  assert.equal(data.kpi.yearToDate, null);
  assert.ok(data.trend.thisYear.every((value) => value === null));
  assert.deepEqual(data.totals, { shipped: null, accepted: null, orders: null, invoiced: null });
  assert.equal(typeof data.projects.createdThisYear, 'number');
});

await step('公司參數：會計年度起始月影響月份標籤；業務不能修改', async () => {
  assert.equal((await call('PUT', '/api/admin/settings', { token: salesA, body: { fiscalYearStartMonth: 4 } })).status, 403);
  assert.equal((await call('PUT', '/api/admin/settings', { token: admin, body: { fiscalYearStartMonth: 13 } })).status, 400);
  assert.equal((await call('PUT', '/api/admin/settings', { token: admin, body: { fiscalYearStartMonth: 4, defaultTaxRate: 5, quoteValidDays: 45 } })).status, 204);
  const settings = await ok(call('GET', '/api/admin/settings', { token: admin }));
  assert.equal(settings.quoteValidDays, 45);
  const data = await summary(admin);
  assert.equal(data.fiscalYearStartMonth, 4);
  assert.match(data.monthLabels[0], /-04$/);
  assert.equal(data.kpi.yearToDate, 137000, '本月仍在同一會計年度內');
});

console.log(`\n全部 ${passed} 項通過`);
