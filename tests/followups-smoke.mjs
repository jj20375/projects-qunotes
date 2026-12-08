/**
 * 專案跟進紀錄驗證：資料範圍與權限、待辦狀態（有約定日期＝待處理，沒有日期＝單純記錄）、同一專案多筆待處理、完成與重新開啟、
 * 新增時順便完成、改期與清掉日期、輸入檢查、已結案唯讀、專案內列表與跨專案總表的篩選分頁，
 * 以及專案列表的跟進狀態篩選與排序、稽核日誌。
 *
 * 前置：API 以 Quote__LoginCaptchaEnabled=false 啟動，並已執行 Seeder（followups 權限已建立）。
 * 用法：node tests/followups-smoke.mjs [baseUrl]
 */
import { readFile } from 'node:fs/promises';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';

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
  assert.ok(expected.includes(result.status), `${result.status} ${JSON.stringify(result.data)}`);
  return result.data;
}

async function step(name, fn) {
  await fn();
  passed += 1;
  console.log(`✓ ${name}`);
}

// 台灣日期（offsetDays 天後）
const taipeiDate = (offsetDays = 0) => new Date(Date.now() + 8 * 3600_000 + offsetDays * 86400_000).toISOString().slice(0, 10);
const sameInstant = (a, b) => Math.abs(Date.parse(a) - Date.parse(b)) < 1000;
const complete = (token, id) => call('POST', `/api/followups/${id}/complete`, { token });
const reopen = (token, id) => call('POST', `/api/followups/${id}/reopen`, { token });

const write = (token, project, body) => call('POST', `/api/projects/${project}/followups`, { token, body });
// 預設帶一個未來的約定日期（待辦）；要測單純記錄時明確傳 null。
const base = (extra = {}) => ({ type: 'call', summary: '確認規格', nextFollowUpOn: taipeiDate(7), ...extra });

const platform = await login('admin');
let admin;
let manager;
let salesA;
let salesB;
let accountant;
let salesDept;
let teamDept;
let financeDept;
let otherClientContact;
let contactId;
let pA;
let pB;
let pF;
let r0;
let r1;
let r2;
let rLog;
let rB;
let rBAuthor;
let rF;

await step('準備：新公司、業務部與下層一課、財務部、主管、兩位業務、會計', async () => {
  await ok(call('POST', '/api/platform/companies', { token: platform, body: { name: `Followups ${suffix}`, slug: `fu-${suffix}`, adminAccount: `fu-${suffix}`, adminDisplayName: '跟進管理員', adminPassword: seedPassword } }));
  admin = await login(`fu-${suffix}`);
  const root = (await ok(call('GET', '/api/admin/departments', { token: admin })))[0];
  salesDept = (await ok(call('POST', '/api/admin/departments', { token: admin, body: { parentId: root.id, name: '業務部' } }))).id;
  teamDept = (await ok(call('POST', '/api/admin/departments', { token: admin, body: { parentId: salesDept, name: '業務一課' } }))).id;
  financeDept = (await ok(call('POST', '/api/admin/departments', { token: admin, body: { parentId: root.id, name: '財務部' } }))).id;
  const roles = await ok(call('GET', '/api/admin/roles', { token: admin }));
  const role = (code) => roles.find((value) => value.code === code).id;
  for (const [account, roleCode, departmentId, displayName] of [
    ['m', 'sales-manager', salesDept, '主管'],
    ['a', 'sales', teamDept, '業務A'],
    ['b', 'sales', teamDept, '業務B'],
    ['c', 'accountant', financeDept, '會計'],
  ]) {
    await ok(call('POST', '/api/admin/users', { token: admin, body: { account: `fu-${account}-${suffix}`, displayName, password: seedPassword, departmentId, roleId: role(roleCode) } }));
  }
  manager = await login(`fu-m-${suffix}`);
  salesA = await login(`fu-a-${suffix}`);
  salesB = await login(`fu-b-${suffix}`);
  accountant = await login(`fu-c-${suffix}`);
});

await step('準備：客戶（兩位聯絡人）、另一個客戶、三個專案（業務 A、業務 B、財務部）', async () => {
  // 客戶歸在業務一課：本人範圍的業務才選得到（客戶依所屬部門隔離）。
  const client = (await ok(call('POST', '/api/clients', { token: admin, body: { name: '跟進客戶', shortName: `簡稱${suffix}`, departmentId: teamDept, contacts: [{ name: '陳經理', title: '採購', isPrimary: true }, { name: '李工程師', isPrimary: false }] } }))).id;
  const other = (await ok(call('POST', '/api/clients', { token: admin, body: { name: '其他客戶', departmentId: teamDept, contacts: [{ name: '王小姐', isPrimary: true }] } }))).id;
  otherClientContact = (await ok(call('GET', `/api/clients/${other}`, { token: admin }))).contacts[0].id;
  pA = (await ok(call('POST', '/api/projects', { token: salesA, body: { name: `FU-A ${suffix}`, clientId: client } }))).id;
  pB = (await ok(call('POST', '/api/projects', { token: salesB, body: { name: `FU-B ${suffix}`, clientId: client } }))).id;
  pF = (await ok(call('POST', '/api/projects', { token: admin, body: { name: `FU-F ${suffix}`, clientId: client, departmentId: financeDept } }))).id;
});

await step('新增：有約定日期是待處理，專案的下次聯絡取最早的待處理日期；沒有日期只是單純記錄', async () => {
  const first = await ok(write(salesA, pA, base({ type: 'visit', summary: `先前的拜訪 ${suffix}`, nextFollowUpOn: taipeiDate(10) })), [201]);
  r0 = first.item.id;
  assert.equal(first.item.status, 'pending');
  assert.equal(first.item.occurredAt, undefined, '已移除發生時間');
  assert.equal(first.item.nextAction, undefined, '已移除約定事項');
  assert.equal(first.project.nextFollowUpOn, taipeiDate(10));
  assert.equal(first.project.pendingCount, 1);
  const contacts = await ok(call('GET', `/api/projects/${pA}/followups/contacts?keyword=${encodeURIComponent('陳')}`, { token: salesA }));
  assert.deepEqual(contacts.map((value) => value.name), ['陳經理']);
  contactId = contacts[0].id;
  const second = await ok(write(salesA, pA, base({ contactId, contactName: '亂打的名字', summary: '寄修正版報價', nextFollowUpOn: taipeiDate(3) })), [201]);
  r1 = second.item.id;
  assert.equal(second.item.contactName, '陳經理');
  assert.equal(second.item.createdBy.displayName, '業務A');
  assert.equal(second.item.updatedBy, null);
  assert.equal(second.project.nextFollowUpOn, taipeiDate(3), '下次聯絡是最早的待處理日期，不是最新一筆的');
  assert.equal(second.project.nextAction, '寄修正版報價', '要做的事是最早那筆待處理的主旨');
  assert.equal(second.project.pendingCount, 2);
  assert.ok(sameInstant(second.project.lastFollowUpAt, second.item.createdAt));

  // 沒有約定日期：單純記錄，不影響專案的待辦，也不會被取代。
  const log = await ok(write(salesA, pA, base({ type: 'meeting', summary: '閒聊了解客戶近況', nextFollowUpOn: null })), [201]);
  rLog = log.item.id;
  assert.equal(log.item.status, 'done');
  assert.equal(log.item.nextFollowUpOn, null);
  assert.equal(log.project.nextFollowUpOn, taipeiDate(3), '單純記錄不會取消先前的約定');
  assert.equal(log.project.pendingCount, 2);
});

await step('權限：會計沒有 followups（403）；看不到專案的業務 B 讀寫、完成、重新開啟皆 404', async () => {
  assert.equal((await call('GET', `/api/projects/${pA}/followups`, { token: accountant })).status, 403);
  assert.equal((await complete(accountant, r1)).status, 403);
  for (const result of [
    await call('GET', `/api/projects/${pA}/followups`, { token: salesB }),
    await call('GET', `/api/projects/${pA}/followups/contacts`, { token: salesB }),
    await write(salesB, pA, base()),
    await call('PUT', `/api/followups/${r1}`, { token: salesB, body: base() }),
    await call('DELETE', `/api/followups/${r1}`, { token: salesB }),
    await complete(salesB, r1),
    await reopen(salesB, r1),
  ]) {
    assert.equal(result.status, 404, JSON.stringify(result.data));
  }
});

await step('多筆待處理：一件一件完成，下次聯絡跟著換；全部完成後沒有下次聯絡；可重新開啟', async () => {
  const done = await ok(complete(salesA, r1));
  assert.equal(done.item.status, 'done');
  assert.equal(done.item.completedBy.displayName, '業務A');
  assert.notEqual(done.item.completedAt, null);
  assert.equal(done.project.nextFollowUpOn, taipeiDate(10), '完成最早的，下次聯絡換成下一筆待處理');
  assert.equal(done.project.nextAction, `先前的拜訪 ${suffix}`);
  assert.equal(done.project.pendingCount, 1);
  const twice = await complete(salesA, r1);
  assert.equal(twice.status, 400);
  assert.equal(twice.data.message, '這筆待辦已經完成。');

  const all = await ok(complete(salesA, r0));
  assert.equal(all.project.nextFollowUpOn, null, '全部完成後沒有下次聯絡');
  assert.equal(all.project.nextAction, null);
  assert.equal(all.project.pendingCount, 0);

  const back = await ok(reopen(salesA, r1));
  assert.equal(back.item.status, 'pending');
  assert.equal(back.item.completedAt, null);
  assert.equal(back.project.nextFollowUpOn, taipeiDate(3));
  await ok(reopen(salesA, r0));
  const notDone = await reopen(salesA, r1);
  assert.equal(notDone.status, 400);
  assert.equal(notDone.data.message, '這筆待辦還沒有完成。');
  // 單純記錄沒有約定日期，不能當待辦。
  const log = await reopen(salesA, rLog);
  assert.equal(log.status, 400);
  assert.match(log.data.message, /沒有行程日期/);
  assert.equal((await complete(salesA, rLog)).status, 400, '單純記錄本來就不是待處理');
});

await step('新增時順便完成：同一個交易標完其他待處理；不存在或已完成的 id 整筆拒絕', async () => {
  const created = await ok(write(salesA, pA, base({ type: 'meeting', summary: '確認驗收時程', nextFollowUpOn: taipeiDate(20), completeIds: [r0] })), [201]);
  r2 = created.item.id;
  const list = await ok(call('GET', `/api/projects/${pA}/followups`, { token: salesA }));
  assert.equal(list.items.find((value) => value.id === r0).status, 'done', '勾選的待處理已完成');
  assert.equal(list.items.find((value) => value.id === r1).status, 'pending', '沒勾的不受影響');
  assert.equal(created.project.pendingCount, 2);
  assert.equal(created.project.nextFollowUpOn, taipeiDate(3));

  const before = (await ok(call('GET', `/api/projects/${pA}/followups`, { token: salesA }))).total;
  for (const completeIds of [[r0], [randomUUID()]]) {
    const bad = await write(salesA, pA, base({ summary: '不該存進去', completeIds }));
    assert.equal(bad.status, 400, JSON.stringify(bad.data));
    assert.equal(bad.data.message, '要標為已完成的待處理紀錄不存在，或已經完成。');
  }
  assert.equal((await ok(call('GET', `/api/projects/${pA}/followups`, { token: salesA }))).total, before, '失敗時新紀錄也沒有寫入');
  await ok(reopen(salesA, r0));
  assert.equal((await ok(call('GET', `/api/projects/${pA}/followups`, { token: salesA }))).project.pendingCount, 3);
});

await step('修改：改約定日期回到待處理、只改其他欄位不會把已完成改回去、清掉日期變單純記錄；主管也能改', async () => {
  const rescheduled = await ok(call('PUT', `/api/followups/${r1}`, { token: manager, body: base({ contactId, summary: '寄修正版報價（主管補充）', nextFollowUpOn: taipeiDate(4) }) }));
  assert.equal(rescheduled.item.status, 'pending');
  assert.equal(rescheduled.project.nextFollowUpOn, taipeiDate(4));
  const updated = await ok(call('PUT', `/api/followups/${r1}`, { token: manager, body: base({ contactId, summary: '寄修正版報價（主管補充）', nextFollowUpOn: taipeiDate(5) }) }));
  assert.equal(updated.project.nextFollowUpOn, taipeiDate(5));
  assert.equal(updated.item.updatedBy.displayName, '主管');
  assert.equal(updated.item.createdBy.displayName, '業務A', '主管不是撰寫人也能改：能寫專案的人都能改紀錄');

  await ok(complete(salesA, r0));
  const sameDate = await ok(call('PUT', `/api/followups/${r0}`, { token: manager, body: base({ type: 'visit', summary: `先前的拜訪 ${suffix}（補充）`, nextFollowUpOn: taipeiDate(10) }) }));
  assert.equal(sameDate.item.status, 'done', '日期沒變，只改主旨不會讓已完成的回到待處理');
  const moved = await ok(call('PUT', `/api/followups/${r0}`, { token: manager, body: base({ type: 'visit', summary: `先前的拜訪 ${suffix}`, nextFollowUpOn: taipeiDate(11) }) }));
  assert.equal(moved.item.status, 'pending', '改了日期代表重新排定');
  assert.equal(moved.item.completedAt, null);

  const cleared = await ok(call('PUT', `/api/followups/${r2}`, { token: salesA, body: base({ type: 'meeting', summary: '確認驗收時程', nextFollowUpOn: null }) }));
  assert.equal(cleared.item.status, 'done', '清掉日期就只是單純記錄');
  assert.equal(cleared.project.pendingCount, 2);
  const again = await ok(call('PUT', `/api/followups/${r2}`, { token: salesA, body: base({ type: 'meeting', summary: '確認驗收時程', nextFollowUpOn: taipeiDate(20) }) }));
  assert.equal(again.item.status, 'pending');
  assert.equal(again.project.pendingCount, 3);
  assert.equal(again.project.nextFollowUpOn, taipeiDate(5));
});

await step('約定時間：選填、只存到分；沒有約定日期時忽略；專案內列表帶出時間', async () => {
  const body = (extra) => base({ contactId, summary: '寄修正版報價（主管補充）', nextFollowUpOn: taipeiDate(5), ...extra });
  const timed = await ok(call('PUT', `/api/followups/${r1}`, { token: manager, body: body({ nextFollowUpTime: '14:30' }) }));
  assert.equal(timed.item.nextFollowUpTime, '14:30:00');
  assert.equal(timed.item.status, 'pending');
  assert.equal(timed.project.nextFollowUpOn, taipeiDate(5), '下次聯絡日仍以日期為準');
  const trimmed = await ok(call('PUT', `/api/followups/${r1}`, { token: manager, body: body({ nextFollowUpTime: '09:05:59' }) }));
  assert.equal(trimmed.item.nextFollowUpTime, '09:05:00', '秒數捨去');
  const listed = await ok(call('GET', `/api/projects/${pA}/followups?pageSize=50`, { token: salesA }));
  assert.equal(listed.items.find((value) => value.id === r1).nextFollowUpTime, '09:05:00');
  assert.equal(listed.pending.find((value) => value.id === r1).nextFollowUpTime, '09:05:00');

  const noDate = await ok(call('PUT', `/api/followups/${r2}`, { token: salesA, body: base({ type: 'meeting', summary: '確認驗收時程', nextFollowUpOn: null, nextFollowUpTime: '10:00' }) }));
  assert.equal(noDate.item.nextFollowUpTime, null, '沒有約定日期時不存時間');
  const restored = await ok(call('PUT', `/api/followups/${r2}`, { token: salesA, body: base({ type: 'meeting', summary: '確認驗收時程', nextFollowUpOn: taipeiDate(20) }) }));
  assert.equal(restored.item.status, 'pending');
  assert.equal(restored.item.nextFollowUpTime, null);
});

await step('刪除：刪掉最早的待處理，下次聯絡回到下一筆；通知與待辦跟著它消失', async () => {
  const soon = await ok(write(salesA, pA, base({ summary: '臨時要追的事', nextFollowUpOn: taipeiDate(1) })), [201]);
  assert.equal(soon.project.nextFollowUpOn, taipeiDate(1));
  assert.equal(soon.project.nextAction, '臨時要追的事');
  const removed = await ok(call('DELETE', `/api/followups/${soon.item.id}`, { token: salesA }));
  assert.equal(removed.project.nextFollowUpOn, taipeiDate(5), '回到剩下待處理裡最早的');
  assert.equal(removed.project.nextAction, '寄修正版報價（主管補充）');
  assert.equal(removed.project.pendingCount, 3);
});

await step('輸入檢查：約定日期選填；別的客戶的聯絡人、空主旨、主旨過長、錯誤類型皆 400', async () => {
  const bad = async (body, text) => {
    const result = await write(salesA, pA, body);
    assert.equal(result.status, 400, JSON.stringify(result.data));
    assert.equal(result.data.message, text);
  };
  await bad(base({ summary: '字'.repeat(201) }), '主旨不可超過 200 字。');
  await bad(base({ contactId: otherClientContact }), '聯絡人不屬於此專案的客戶。');
  await bad(base({ summary: '  ' }), '請輸入主旨。');
  await bad(base({ type: 'fax' }), '請選擇跟進類型。');
});

await step('專案內列表：約定日期越晚越前面、待處理清單、狀態與關鍵字、類型、分頁與 total', async () => {
  const all = await ok(call('GET', `/api/projects/${pA}/followups`, { token: salesA }));
  assert.equal(all.total, 4);
  assert.deepEqual(all.items.map((value) => value.id), [r2, r0, r1, rLog], '依約定日期由晚到早，沒有日期的排最後');
  assert.deepEqual(all.pending.map((value) => value.id), [r1, r0, r2], '待處理依約定日期由近到遠');
  assert.equal(all.canCreate, true);
  assert.equal(all.project.nextFollowUpOn, taipeiDate(5));
  const pending = await ok(call('GET', `/api/projects/${pA}/followups?status=pending`, { token: salesA }));
  assert.equal(pending.total, 3);
  const doneOnly = await ok(call('GET', `/api/projects/${pA}/followups?status=done`, { token: salesA }));
  assert.deepEqual(doneOnly.items.map((value) => value.id), [rLog]);
  assert.equal(doneOnly.pending.length, 3, '待處理清單不受狀態篩選影響');
  const byKeyword = await ok(call('GET', `/api/projects/${pA}/followups?keyword=${encodeURIComponent(`先前的拜訪 ${suffix}`)}`, { token: salesA }));
  assert.deepEqual(byKeyword.items.map((value) => value.id), [r0]);
  const byType = await ok(call('GET', `/api/projects/${pA}/followups?type=visit`, { token: salesA }));
  assert.equal(byType.total, 1);
  const paged = await ok(call('GET', `/api/projects/${pA}/followups?page=2&pageSize=1`, { token: salesA }));
  assert.equal(paged.total, 4);
  assert.deepEqual(paged.items.map((value) => value.id), [r0]);
  assert.equal((await call('GET', `/api/projects/${pA}/followups?type=fax`, { token: salesA })).status, 400);
  assert.equal((await call('GET', `/api/projects/${pA}/followups?status=bogus`, { token: salesA })).status, 400);
});

await step('準備：業務 B 的逾期待辦、財務部專案的單純記錄', async () => {
  // 約定日期不限制早晚：補記已經過去的約定會直接逾期。
  const created = await ok(write(salesB, pB, base({ summary: '催回覆', nextFollowUpOn: taipeiDate(-2) })), [201]);
  rB = created.item.id;
  rBAuthor = created.item.createdBy.id;
  rF = (await ok(write(admin, pF, base({ summary: `財務部的紀錄 ${suffix}`, nextFollowUpOn: null })), [201])).item.id;
});

await step('總表：主管看得到部屬（部門樹）的紀錄、看不到財務部；業務只看到自己的；管理員看全部', async () => {
  const managerAll = await ok(call('GET', '/api/followups', { token: manager }));
  assert.equal(managerAll.total, 5);
  assert.ok(managerAll.items.every((value) => value.project.id !== pF));
  assert.equal((await ok(call('GET', '/api/followups', { token: salesA }))).total, 4);
  const adminAll = await ok(call('GET', '/api/followups', { token: admin }));
  assert.equal(adminAll.total, 6);
  assert.equal(adminAll.items[0].clientName, '跟進客戶');
  assert.equal(adminAll.items.find((value) => value.id === r1).project.nextFollowUpOn, taipeiDate(5));
  assert.equal(adminAll.items.find((value) => value.id === r1).status, 'pending');
  assert.equal((await call('GET', '/api/followups', { token: accountant })).status, 403);
});

await step('總表：部門（含下層）、撰寫人、關鍵字、狀態、日期區間、分頁與排序', async () => {
  const ids = async (query) => (await ok(call('GET', `/api/followups?${query}`, { token: admin }))).items.map((value) => value.id);
  assert.deepEqual(await ids(`departmentId=${financeDept}`), [rF]);
  assert.equal((await ok(call('GET', `/api/followups?departmentId=${salesDept}`, { token: admin }))).total, 5, '部門篩選含下層部門');
  assert.deepEqual(await ids(`createdBy=${rBAuthor}`), [rB]);
  assert.deepEqual(await ids(`keyword=${encodeURIComponent(`FU-B ${suffix}`)}`), [rB], '關鍵字比對專案名稱');
  assert.deepEqual(await ids(`projectId=${pA}`), [r2, rLog, r1, r0]);
  assert.deepEqual(await ids('status=pending'), [rB, r2, r1, r0]);
  assert.deepEqual(await ids('status=done'), [rF, rLog]);
  assert.equal((await call('GET', '/api/followups?status=bogus', { token: admin })).status, 400);
  assert.deepEqual(await ids(`projectId=${pA}&from=${taipeiDate()}&to=${taipeiDate()}`), [r2, rLog, r1, r0], '日期區間依記錄時間');
  assert.deepEqual(await ids(`from=${taipeiDate(1)}`), []);
  const paged = await ok(call('GET', '/api/followups?page=2&pageSize=4', { token: admin }));
  assert.equal(paged.total, 6);
  assert.deepEqual(paged.items.map((value) => value.id), [r1, r0], '依記錄時間新到舊，最早記的在最後一頁');
  assert.equal((await ids('sort=createdAt&desc=false'))[0], r0);
  assert.deepEqual(await ids('sort=nextFollowUpOn&desc=false'), [rB, r1, r0, r2, rF, rLog], '約定日期由近到遠，沒有日期的排最後');
  assert.deepEqual(await ids('sort=nextFollowUpOn&desc=true'), [r2, r0, r1, rB, rF, rLog]);
  assert.equal((await call('GET', `/api/followups?from=${taipeiDate()}&to=${taipeiDate(-1)}`, { token: admin })).status, 400);
});

await step('專案明細與列表：沒有 followups:read 的會計看到的跟進欄位為 null', async () => {
  const detail = await ok(call('GET', `/api/projects/${pA}`, { token: accountant }));
  assert.equal(detail.nextFollowUpOn, null);
  assert.equal(detail.nextAction, null);
  assert.equal(detail.pendingFollowUps, null);
  const list = await ok(call('GET', `/api/projects?keyword=${encodeURIComponent(`FU-A ${suffix}`)}`, { token: accountant }));
  assert.equal(list.items[0].nextFollowUpOn, null);
  assert.equal(list.items[0].lastFollowUpAt, null);
  const mine = await ok(call('GET', `/api/projects/${pA}`, { token: salesA }));
  assert.equal(mine.nextFollowUpOn, taipeiDate(5));
  assert.equal(mine.nextAction, '寄修正版報價（主管補充）');
  assert.equal(mine.pendingFollowUps, 3);
});

const projectIds = async (query, token = admin) => (await ok(call('GET', `/api/projects?keyword=${encodeURIComponent(suffix)}&${query}`, { token }))).items.map((value) => value.id);

await step('專案列表：已逾期、待跟進、沒有下次聯絡的篩選，與下次聯絡排序（未排定排最後）', async () => {
  assert.deepEqual(await projectIds('followUp=overdue'), [pB]);
  assert.deepEqual((await projectIds('followUp=pending')).sort(), [pA, pB].sort());
  assert.deepEqual(await projectIds('followUp=none'), [pF]);
  assert.deepEqual(await projectIds('sort=nextFollowUpOn&desc=false'), [pB, pA, pF]);
  assert.deepEqual(await projectIds('sort=nextFollowUpOn&desc=true'), [pA, pB, pF]);
  assert.equal((await call('GET', '/api/projects?followUp=bogus', { token: admin })).status, 400);
  assert.equal((await projectIds('followUp=overdue', accountant)).length, 3, '沒有 followups:read 時忽略跟進篩選');
  assert.deepEqual(
    await projectIds('sort=nextFollowUpOn&desc=false', accountant),
    await projectIds('sort=createdAt&desc=false', accountant),
    '沒有 followups:read 時忽略下次聯絡排序'
  );
});

await step('提醒範圍：未得標後不算待跟進但待辦保留；已結案的專案只能讀、也不能完成', async () => {
  await ok(call('POST', `/api/projects/${pB}/status`, { token: salesB, body: { status: 'lost', reason: '價格' } }));
  assert.deepEqual(await projectIds('followUp=overdue'), []);
  assert.deepEqual(await projectIds('followUp=pending'), [pA]);
  assert.equal((await ok(call('GET', `/api/projects/${pB}`, { token: salesB }))).nextFollowUpOn, taipeiDate(-2));
  await ok(call('POST', `/api/projects/${pB}/status`, { token: admin, body: { status: 'closed' } }));
  const closed = await write(admin, pB, base());
  assert.equal(closed.status, 400);
  assert.equal(closed.data.message, '已結案的專案不可修改。');
  assert.equal((await call('PUT', `/api/followups/${rB}`, { token: admin, body: base() })).status, 400);
  const lockedDone = await complete(admin, rB);
  assert.equal(lockedDone.status, 400);
  assert.equal(lockedDone.data.message, '已結案的專案不可修改。');
  const list = await ok(call('GET', `/api/projects/${pB}/followups`, { token: admin }));
  assert.equal(list.canCreate, false);
  assert.equal(list.canUpdate, false);
  assert.equal(list.total, 1);
});

await step('關鍵字可比對客戶簡稱：專案列表與跟進總表', async () => {
  const shortName = encodeURIComponent(`簡稱${suffix}`);
  assert.equal((await ok(call('GET', `/api/projects?keyword=${shortName}`, { token: admin }))).total, 3);
  assert.equal((await ok(call('GET', `/api/followups?keyword=${shortName}`, { token: admin }))).total, 6);
});

await step('左側選單：專案、跟進紀錄、報價單收在「專案管理」，「業務管理」只留客戶與品項價目', async () => {
  const menu = (await ok(call('GET', '/api/auth/menu', { token: admin })));
  const group = (code) => menu.find((node) => node.code === code);
  assert.equal(group('project_management').name, '專案管理');
  assert.deepEqual(group('project_management').children.map((node) => node.code), ['projects', 'followups', 'quotes']);
  assert.deepEqual(group('business').children.map((node) => node.code), ['clients', 'products']);
  const order = menu.map((node) => node.code);
  assert.ok(order.indexOf('business') < order.indexOf('project_management') && order.indexOf('project_management') < order.indexOf('company.manager'), '群組順序：業務管理、專案管理、公司設定');
  // 業務三項都有權限，各自分組後仍在專案管理底下。
  const sales = await ok(call('GET', '/api/auth/menu', { token: salesA }));
  assert.deepEqual(sales.find((node) => node.code === 'project_management').children.map((node) => node.code), ['projects', 'followups', 'quotes']);
  // 會計沒有跟進紀錄權限：專案管理底下不會出現它。
  const accountantMenu = await ok(call('GET', '/api/auth/menu', { token: accountant }));
  assert.ok(!accountantMenu.find((node) => node.code === 'project_management')?.children.some((node) => node.code === 'followups'));
});

await step('稽核日誌：新增、修改、刪除、完成、重新開啟都查得到；風險快篩與近 7 日統計可用', async () => {
  const logs = await ok(call('GET', '/api/admin/audit-logs?entityType=project_followup&pageSize=100', { token: admin }));
  assert.ok(logs.items.length > 0 && logs.items.every((value) => value.entityType === 'project_followup'));
  const actions = new Set(logs.items.map((value) => value.action));
  for (const action of ['create', 'update', 'delete', 'complete', 'reopen']) assert.ok(actions.has(action), `稽核日誌缺少 ${action}`);
  // 快篩與統計各自用一份動作清單查詢；清單型別選錯時整個列表會 500，這裡一次走過。
  const destructive = await ok(call('GET', '/api/admin/audit-logs?riskPreset=destructive&entityType=project_followup', { token: admin }));
  assert.ok(destructive.total >= 1 && destructive.items.every((value) => value.action === 'delete'));
  assert.ok(destructive.stats.destructiveCount7d >= 1);
  for (const preset of ['export', 'security']) {
    const result = await ok(call('GET', `/api/admin/audit-logs?riskPreset=${preset}&entityType=project_followup`, { token: admin }));
    assert.equal(result.total, 0, `${preset} 快篩不應包含跟進紀錄`);
  }
});

console.log(`\n${passed} 項跟進紀錄驗證通過`);
