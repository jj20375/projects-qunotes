/**
 * 今日待辦與站內通知驗證：待辦（一筆待處理紀錄一列）的區間、「只看我的」與資料範圍；背景工作產生到期通知（收件人、不重複、
 * 專案停止進行或看不到時不通知、同一專案多筆待處理各自通知）、已讀、完成／改期／刪除後舊通知與待辦立刻消失、
 * 重新開啟會重新通知、專案換負責人後的可見性，以及公司隔離。
 *
 * 前置：API 以 Quote__LoginCaptchaEnabled=false Quote__FollowUpNotificationSweepSeconds=5 Quote__FollowUpNotificationStartHour=0
 * 啟動（每 5 秒掃描一次、不受測試執行時間影響），並已執行 Seeder。
 * 用法：node tests/notifications-smoke.mjs [baseUrl]
 */
import { readFile } from 'node:fs/promises';
import assert from 'node:assert/strict';
import { setTimeout as sleep } from 'node:timers/promises';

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

async function ok(promise, expected = [200, 201, 204]) {
  const result = await promise;
  assert.ok(expected.includes(result.status), `${result.status} ${JSON.stringify(result.data)}`);
  return result.data;
}

async function step(name, fn) {
  await fn();
  passed += 1;
  console.log(`✓ ${name}`);
}

/** 背景工作每 5 秒掃一次，最多等 40 秒直到條件成立。 */
async function waitFor(description, probe, timeoutMs = 40_000) {
  const deadline = Date.now() + timeoutMs;
  let last;
  while (Date.now() < deadline) {
    last = await probe();
    if (last.done) return last.value;
    await sleep(1000);
  }
  assert.fail(`等不到：${description}（最後一次：${JSON.stringify(last?.value)}）`);
}

const taipeiDate = (offsetDays = 0) => new Date(Date.now() + 8 * 3600_000 + offsetDays * 86400_000).toISOString().slice(0, 10);
const write = (token, project, body) => call('POST', `/api/projects/${project}/followups`, { token, body });
const todo = (token, query = '') => call('GET', `/api/followups/todo${query}`, { token });
const notices = (token, query = '') => call('GET', `/api/notifications${query}`, { token });
const dueDates = (result) => result.data.items.map((value) => value.dueOn).sort();

const platform = await login('admin');
let admin;
let manager;
let salesA;
let salesB;
let accountant;
let userIds = {};
let teamDept;
let projects = {};
let noticeIds = [];

await step('準備：新公司、業務部與一課、財務部、主管、兩位業務、會計', async () => {
  await ok(call('POST', '/api/platform/companies', { token: platform, body: { name: `Notice ${suffix}`, slug: `nt-${suffix}`, adminAccount: `nt-${suffix}`, adminDisplayName: '通知管理員', adminPassword: seedPassword } }));
  admin = await login(`nt-${suffix}`);
  const root = (await ok(call('GET', '/api/admin/departments', { token: admin })))[0];
  const salesDept = (await ok(call('POST', '/api/admin/departments', { token: admin, body: { parentId: root.id, name: '業務部' } }))).id;
  teamDept = (await ok(call('POST', '/api/admin/departments', { token: admin, body: { parentId: salesDept, name: '業務一課' } }))).id;
  const financeDept = (await ok(call('POST', '/api/admin/departments', { token: admin, body: { parentId: root.id, name: '財務部' } }))).id;
  const roles = await ok(call('GET', '/api/admin/roles', { token: admin }));
  const role = (code) => roles.find((value) => value.code === code).id;
  for (const [account, roleCode, departmentId, displayName] of [
    ['m', 'sales-manager', salesDept, '主管'],
    ['a', 'sales', teamDept, '業務A'],
    ['b', 'sales', teamDept, '業務B'],
    ['c', 'accountant', financeDept, '會計'],
  ]) {
    await ok(call('POST', '/api/admin/users', { token: admin, body: { account: `nt-${account}-${suffix}`, displayName, password: seedPassword, departmentId, roleId: role(roleCode) } }));
  }
  manager = await login(`nt-m-${suffix}`);
  salesA = await login(`nt-a-${suffix}`);
  salesB = await login(`nt-b-${suffix}`);
  accountant = await login(`nt-c-${suffix}`);
  const members = (await ok(call('GET', '/api/admin/users?pageSize=50', { token: admin }))).items;
  userIds = Object.fromEntries(['a', 'b'].map((key) => [key, members.find((value) => value.account === `nt-${key}-${suffix}`).userId]));
});

await step('準備：業務 A 五個專案（逾期、今天、七天內、二十天後、未得標）、業務 B 一個逾期專案', async () => {
  const client = (await ok(call('POST', '/api/clients', { token: admin, body: { name: '通知客戶', shortName: `通知${suffix}`, departmentId: teamDept } }))).id;
  const create = async (token, name) => (await ok(call('POST', '/api/projects', { token, body: { name: `${name} ${suffix}`, clientId: client } }))).id;
  projects = {
    over: await create(salesA, 'NT-逾期'),
    today: await create(salesA, 'NT-今天'),
    soon: await create(salesA, 'NT-七天內'),
    far: await create(salesA, 'NT-二十天後'),
    lost: await create(salesA, 'NT-未得標'),
    b: await create(salesB, 'NT-B逾期'),
  };
  // 先把專案改成未得標再寫跟進：背景工作每 5 秒掃描，先寫會有機會在改狀態前就被通知。
  await ok(call('POST', `/api/projects/${projects.lost}/status`, { token: salesA, body: { status: 'quoting' } }));
  await ok(call('POST', `/api/projects/${projects.lost}/status`, { token: salesA, body: { status: 'lost', reason: '價格' } }));
  const record = (token, project, next, summary) => ok(write(token, project, { type: 'call', summary, nextFollowUpOn: next }), [201]);
  await record(salesA, projects.over, taipeiDate(-3), '寄修正版報價');
  await record(salesA, projects.today, taipeiDate(0), '確認交期');
  await record(salesA, projects.soon, taipeiDate(3), '約現場會勘');
  await record(salesA, projects.far, taipeiDate(20), '季度回訪');
  await record(salesA, projects.lost, taipeiDate(-2), '重新報價');
  await record(salesB, projects.b, taipeiDate(-1), '追款');
  // 主管在「今天」這個專案也寫一筆待辦：同一專案有兩筆待處理，各自提醒。
  await record(manager, projects.today, taipeiDate(0), '主管追蹤');
});

await step('今日待辦：業務 A 只看自己的，三個區間的件數（一筆待辦一列）與排序正確，未得標與太遠的不算', async () => {
  const counts = (await ok(todo(salesA))).counts;
  assert.deepEqual(counts, { overdue: 1, today: 2, upcoming: 1 }, '「今天」專案有兩筆待處理，各算一列');
  const overdue = await ok(todo(salesA, '?range=overdue'));
  assert.equal(overdue.total, 1);
  assert.equal(overdue.items[0].projectId, projects.over);
  assert.notEqual(overdue.items[0].id, projects.over, 'id 是跟進紀錄，不是專案');
  assert.equal(overdue.items[0].nextAction, '寄修正版報價');
  assert.equal(overdue.items[0].owner.displayName, '業務A');
  assert.equal(overdue.items[0].nextFollowUpOn, taipeiDate(-3));
  const today = await ok(todo(salesA, '?range=today'));
  assert.deepEqual(today.items.map((value) => value.nextAction).sort(), ['主管追蹤', '確認交期'].sort());
  assert.ok(today.items.every((value) => value.projectId === projects.today));
  assert.equal((await ok(todo(salesA, '?range=upcoming'))).items[0].projectId, projects.soon);
  assert.equal((await ok(todo(salesB))).counts.overdue, 1, '業務 B 只看得到自己的逾期專案');
});

await step('今日待辦：主管「只看我的」是自己寫的待辦，關掉後看到部門樹內全部；分頁由後端處理；輸入檢查與權限', async () => {
  assert.deepEqual((await ok(todo(manager))).counts, { overdue: 0, today: 1, upcoming: 0 });
  const all = await ok(todo(manager, '?mine=false&range=overdue&pageSize=1&page=1'));
  assert.equal(all.total, 2);
  assert.equal(all.items.length, 1);
  assert.equal(all.items[0].projectId, projects.over, '逾期最久的排第一');
  assert.deepEqual((await ok(todo(manager, '?mine=false'))).counts, { overdue: 2, today: 2, upcoming: 1 });
  const second = await ok(todo(manager, '?mine=false&range=overdue&pageSize=1&page=2'));
  assert.equal(second.items[0].projectId, projects.b);
  assert.equal((await todo(salesA, '?range=nonsense')).status, 400);
  assert.equal((await todo(accountant)).status, 403, '沒有跟進紀錄權限就不能看待辦');
});

await step('通知：背景工作通知負責人與寫下待辦的人（每筆各一則）；未得標、七天內、二十天後與看不到的人都沒有', async () => {
  const forA = await waitFor('業務 A 收到 3 則通知', async () => {
    const result = await notices(salesA);
    return { done: result.data.total >= 3, value: result };
  });
  assert.equal(forA.data.total, 3, '逾期一則，「今天」專案的兩筆待處理各一則');
  assert.equal(forA.data.unreadCount, 3);
  assert.deepEqual(dueDates(forA), [taipeiDate(-3), taipeiDate(0), taipeiDate(0)].sort());
  noticeIds = forA.data.items.map((value) => value.id);
  const item = forA.data.items.find((value) => value.projectId === projects.over);
  assert.match(item.project.name, /NT-逾期/);
  assert.equal(item.project.clientName, `通知${suffix}`, '客戶顯示簡稱');
  assert.equal(item.followUpSubject, '寄修正版報價', '通知帶出要做的事（那一筆待辦的主旨）');
  assert.ok(item.followUpId, '通知帶來源待辦的 id，鈴鐺可以直接標完成');
  const todaySubjects = forA.data.items.filter((value) => value.projectId === projects.today).map((value) => value.followUpSubject).sort();
  assert.deepEqual(todaySubjects, ['主管追蹤', '確認交期'].sort(), '同一專案的多筆待處理各自顯示主旨');

  const forManager = await waitFor('主管收到自己那一筆的通知', async () => {
    const result = await notices(manager);
    return { done: result.data.total >= 1, value: result };
  });
  assert.equal(forManager.data.total, 1, '主管只因為是這筆待辦的撰寫人而收到，不會收到業務 A 的那一筆');
  assert.equal(forManager.data.items[0].projectId, projects.today);
  assert.equal(forManager.data.items[0].followUpSubject, '主管追蹤');

  const forB = await waitFor('業務 B 收到 1 則通知', async () => {
    const result = await notices(salesB);
    return { done: result.data.total >= 1, value: result };
  });
  assert.equal(forB.data.items[0].projectId, projects.b);
  assert.equal((await notices(admin)).data.total, 0, '管理員不是負責人也不是撰寫人，不收通知');
  assert.equal((await notices(accountant)).status, 403);
});

await step('通知：同一筆待辦的同一個到期日只通知一次（再等兩輪掃描，數量不變）', async () => {
  await sleep(12_000);
  assert.equal((await notices(salesA)).data.total, 3);
  assert.equal((await notices(manager)).data.total, 1);
  assert.equal((await notices(salesB)).data.total, 1);
});

await step('已讀：單則、只看未讀、全部已讀；不能動別人的通知', async () => {
  assert.equal((await call('POST', `/api/notifications/${noticeIds[0]}/read`, { token: salesB })).status, 404, '別人的通知回 404');
  await ok(call('POST', `/api/notifications/${noticeIds[0]}/read`, { token: salesA }));
  const afterOne = await ok(notices(salesA));
  assert.equal(afterOne.unreadCount, 2);
  assert.equal(afterOne.items[0].readAt, null, '未讀排在前面');
  assert.notEqual(afterOne.items[2].readAt, null);
  const unreadOnly = await ok(notices(salesA, '?unread=true'));
  assert.equal(unreadOnly.total, 2);
  assert.equal(unreadOnly.items.length, 2);
  assert.equal((await ok(notices(salesA, '?pageSize=1&page=2'))).items.length, 1, '分頁由後端處理');
  await ok(call('POST', '/api/notifications/read-all', { token: salesA }));
  assert.equal((await ok(notices(salesA))).unreadCount, 0);
  assert.equal((await ok(notices(salesB))).unreadCount, 1, '全部已讀只影響自己');
});

await step('改期、完成、重新開啟：同一專案多筆待處理各自通知；完成或改期的舊通知立刻消失，重新開啟會再通知', async () => {
  assert.equal((await ok(notices(salesA))).unreadCount, 0);
  const own = (await ok(call('GET', `/api/projects/${projects.over}/followups`, { token: salesA }))).pending[0];
  assert.equal(own.nextFollowUpOn, taipeiDate(-3));

  // 改期：舊到期日的通知在改期當下就消失，不必等背景工作；新的到期日再產生新通知。
  await ok(call('PUT', `/api/followups/${own.id}`, { token: salesA, body: { type: own.type, summary: own.summary, nextFollowUpOn: taipeiDate(-1) } }));
  assert.ok(!(await ok(notices(salesA))).items.some((value) => value.dueOn === taipeiDate(-3)), '舊到期日的通知在改期當下就消失');
  await waitFor('改期後產生新的通知', async () => {
    const value = await notices(salesA);
    return { done: value.data.items.some((item) => item.projectId === projects.over && item.dueOn === taipeiDate(-1)), value };
  });

  // 同一專案再加一筆待處理：兩筆各自一則通知、各自一列待辦。
  const second = (await ok(write(salesA, projects.over, { type: 'visit', summary: '再追一件事', nextFollowUpOn: taipeiDate(-2) }), [201])).item;
  const both = await waitFor('第二筆待辦也產生通知', async () => {
    const value = await notices(salesA);
    return { done: value.data.items.filter((item) => item.projectId === projects.over).length === 2, value };
  });
  assert.deepEqual(both.data.items.filter((item) => item.projectId === projects.over).map((item) => item.followUpSubject).sort(), ['再追一件事', own.summary].sort());
  assert.equal((await ok(todo(salesA))).counts.overdue, 2, '待辦也是兩列');

  // 完成其中一筆：只有它的通知與待辦消失。
  await ok(call('POST', `/api/followups/${own.id}/complete`, { token: salesA }));
  const afterOne = await ok(notices(salesA));
  assert.deepEqual(afterOne.items.filter((item) => item.projectId === projects.over).map((item) => item.followUpSubject), ['再追一件事']);
  assert.equal((await ok(todo(salesA))).counts.overdue, 1);

  // 全部完成：這個專案不再出現在通知與待辦；未讀數不算消失的通知。
  await ok(call('POST', `/api/followups/${second.id}/complete`, { token: salesA }));
  const none = await ok(notices(salesA));
  assert.ok(!none.items.some((item) => item.projectId === projects.over), '完成後通知消失');
  assert.equal((await ok(todo(salesA))).counts.overdue, 0, '待辦也跟著消失');
  await sleep(12_000);
  assert.ok(!(await ok(notices(salesA))).items.some((item) => item.projectId === projects.over), '背景工作不會為已完成的待辦重新通知');

  // 重新開啟：待辦回來，並重新通知（這是新的待處理，不沿用先前可能已讀的通知）。
  await ok(call('POST', `/api/followups/${second.id}/reopen`, { token: salesA }));
  await waitFor('重新開啟後再次通知', async () => {
    const value = await notices(salesA);
    return { done: value.data.items.some((item) => item.projectId === projects.over && item.followUpSubject === '再追一件事' && item.readAt === null), value };
  });
  assert.equal((await ok(todo(salesA))).counts.overdue, 1);
});

await step('刪除跟進紀錄：它排定的待辦與通知一起消失，未讀數同步減少', async () => {
  const clientId = (await ok(call('GET', `/api/projects/${projects.over}`, { token: salesA }))).client.id;
  const doomed = (await ok(call('POST', '/api/projects', { token: salesA, body: { name: `NT-刪除 ${suffix}`, clientId } }))).id;
  const record = (await ok(write(salesA, doomed, { type: 'call', summary: '不會發生', nextFollowUpOn: taipeiDate(0) }), [201])).item.id;
  await waitFor('刪除前先收到通知', async () => {
    const value = await notices(salesA);
    return { done: value.data.items.some((item) => item.projectId === doomed), value };
  });
  const before = await ok(notices(salesA));
  const todayBefore = (await ok(todo(salesA))).counts.today;
  await ok(call('DELETE', `/api/followups/${record}`, { token: salesA }));
  const after = await ok(notices(salesA));
  assert.ok(!after.items.some((item) => item.projectId === doomed), '刪除後通知立刻消失');
  assert.equal(after.unreadCount, before.unreadCount - 1, '未讀數同步減少');
  assert.equal((await ok(todo(salesA))).counts.today, todayBefore - 1, '待辦也一起消失');
  // 再等兩輪掃描：專案已沒有下次聯絡日，背景工作不會重新產生。
  await sleep(12_000);
  assert.ok(!(await ok(notices(salesA))).items.some((item) => item.projectId === doomed), '背景工作不會把它再生出來');
});

await step('同一專案兩筆待處理：刪掉其中一筆只影響它自己，另一筆的通知與待辦不動', async () => {
  const clientId = (await ok(call('GET', `/api/projects/${projects.over}`, { token: salesA }))).client.id;
  const twice = (await ok(call('POST', '/api/projects', { token: salesA, body: { name: `NT-兩筆 ${suffix}`, clientId } }))).id;
  await ok(write(salesA, twice, { type: 'call', summary: '第一筆的待辦', nextFollowUpOn: taipeiDate(-2) }), [201]);
  const newer = (await ok(write(salesA, twice, { type: 'visit', summary: '第二筆的待辦', nextFollowUpOn: taipeiDate(0) }), [201])).item.id;
  await waitFor('兩筆待辦都有通知', async () => {
    const value = await notices(salesA);
    return { done: value.data.items.filter((item) => item.projectId === twice).length === 2, value };
  });
  const removed = await ok(call('DELETE', `/api/followups/${newer}`, { token: salesA }));
  assert.equal(removed.project.nextFollowUpOn, taipeiDate(-2), '剩下那一筆的日期成為下次聯絡');
  assert.equal(removed.project.pendingCount, 1);
  const left = (await ok(notices(salesA))).items.filter((item) => item.projectId === twice);
  assert.deepEqual(left.map((item) => item.followUpSubject), ['第一筆的待辦'], '只有被刪除那筆的通知消失');
  await sleep(12_000);
  assert.deepEqual((await ok(notices(salesA))).items.filter((item) => item.projectId === twice).map((item) => item.followUpSubject), ['第一筆的待辦'], '背景工作不會重複通知，也不會把刪掉的生回來');
});

await step('專案換負責人：原收件人看不到專案就不再看到通知，新負責人收到通知', async () => {
  const clientId = (await ok(call('GET', `/api/projects/${projects.over}`, { token: salesA }))).client.id;
  const moved = (await ok(call('POST', '/api/projects', { token: salesA, body: { name: `NT-移交 ${suffix}`, clientId } }))).id;
  await ok(write(salesA, moved, { type: 'call', summary: '回電', nextFollowUpOn: taipeiDate(-4) }), [201]);
  await waitFor('業務 A 收到移交專案的通知', async () => {
    const value = await notices(salesA);
    return { done: value.data.items.some((item) => item.projectId === moved), value };
  });
  const detail = await ok(call('GET', `/api/projects/${moved}`, { token: admin }));
  await ok(call('PUT', `/api/projects/${moved}`, { token: admin, body: { name: detail.name, clientId, departmentId: detail.departmentId, ownerUserId: userIds.b } }));
  const afterMove = await ok(notices(salesA));
  assert.ok(!afterMove.items.some((item) => item.projectId === moved), '看不到專案就不顯示通知，也不洩漏專案名稱');
  const forB = await waitFor('新負責人業務 B 收到通知', async () => {
    const value = await notices(salesB);
    return { done: value.data.items.some((item) => item.projectId === moved), value };
  });
  assert.equal(forB.data.items.find((item) => item.projectId === moved).dueOn, taipeiDate(-4));
  assert.ok((await ok(todo(salesB, '?range=overdue&pageSize=20'))).items.some((item) => item.projectId === moved), '新負責人的待辦也有');
});

await step('公司隔離：另一家公司的人看不到這家的通知，也不能標已讀', async () => {
  await ok(call('POST', '/api/platform/companies', { token: platform, body: { name: `Notice2 ${suffix}`, slug: `nt2-${suffix}`, adminAccount: `nt2-${suffix}`, adminDisplayName: '另一家管理員', adminPassword: seedPassword } }));
  const other = await login(`nt2-${suffix}`);
  assert.equal((await ok(notices(other))).total, 0);
  assert.equal((await ok(todo(other, '?mine=false'))).counts.overdue, 0);
  assert.equal((await call('POST', `/api/notifications/${noticeIds[1]}/read`, { token: other })).status, 404);
});

await step('清理：停用這次建立的測試帳號', async () => {
  for (const account of ['m', 'a', 'b', 'c'].map((key) => `nt-${key}-${suffix}`)) {
    const found = (await ok(call('GET', `/api/admin/users?keyword=${account}`, { token: admin }))).items.find((user) => user.account === account);
    if (found) assert.equal((await call('PATCH', `/api/admin/users/${found.membershipId}`, { token: admin, body: { isActive: false } })).status, 200, account);
  }
});

console.log(`\n全部 ${passed} 項通過`);
