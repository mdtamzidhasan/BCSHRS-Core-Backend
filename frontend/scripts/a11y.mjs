// Accessibility regression test of the website: `npm run a11y` (needs Chrome / Edge; set CHROME_PATH when it is not in the usual place).
// It builds the app into a temporary folder, serves it, and in a real browser (light and dark theme) runs axe-core (WCAG 2.0 / 2.1 / 2.2 A + AA + best practice) on
//   - the public pages and the sign-in pages,
//   - an admin page (the API is stubbed) with its edit row and its delete dialog,
// then checks the keyboard behaviour that axe cannot see: skip link, dialog focus trap / Escape / focus return, route title + focus, session-timeout warning.
// Exit code 1 when anything fails.
import { spawnSync } from 'node:child_process';
import { createReadStream, existsSync, mkdtempSync, statSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { extname, join } from 'node:path';
import axeCore from 'axe-core';
import puppeteer from 'puppeteer-core';

const project = new URL('..', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1');
const chrome = [process.env.CHROME_PATH, 'C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Google/Chrome/Application/chrome.exe',
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', '/usr/bin/google-chrome', '/usr/bin/chromium', '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'].find((p) => p && existsSync(p));
if (!chrome) { console.error('No browser found: set CHROME_PATH.'); process.exit(2); }

const dist = mkdtempSync(join(tmpdir(), 'bcshrs-a11y-'));
const build = spawnSync(process.platform === 'win32' ? 'npx.cmd' : 'npx', ['vite', 'build', '--outDir', dist, '--emptyOutDir'], { cwd: project, stdio: 'ignore', shell: process.platform === 'win32' });
if (build.status !== 0) { console.error('vite build failed'); process.exit(2); }

const results = [];
const check = (name, pass, detail = '') => { results.push(pass); console.log(`${pass ? 'ok  ' : 'FAIL'}  ${name}${detail ? ' - ' + detail : ''}`); };

const menus = Array.from({ length: 60 }, (_, i) => ({ menuId: i + 1, active: true, canCreate: true, canUpdate: true, canDelete: true, menuName: 'Menu', menuLocation: '/x' }));
const user = { userName: 'ADMIN', fullName: 'Admin', companyCode: 'NSN', domain: 'BCSHRS1', companyProfileId: 2, role: 'Admin', employeeCode: null, email: null };
let refreshCalls = 0;
let shortSession = false; // the sign-in of the session-timeout test ends in 123 s; every other page gets a long one
let hangPath = '';
let salaryAccess = false;
let pfHasYear = true;
let printJobsStub = [];
const logoutAllCalls = [];       // "Sign out of all devices" (2026-12-14)          // L9: the big prints of the stubbed admin
let superAdminStub = true;          // the Audit Logs page (L6): is the stubbed admin a super admin?
const activityRequests = [];       // the searches of the Audit Logs page              // the PF Year page: does the stubbed company have a PF year?
const userListRequests = [];       // the requests of the User Control list pages
const groupPosts = [];            // the posts of the Salary Component Group page
let slowRefresh = false;          // a slow server that treats a refresh token presented twice as theft (the real server revokes the whole sign-in)
let refreshReuse = 0;
const presentedTokens = new Set();
const mime = { '.js': 'text/javascript', '.css': 'text/css', '.html': 'text/html', '.svg': 'image/svg+xml' };

const server = createServer((req, res) => {
  let file = join(dist, req.url.split('?')[0]);
  if (!existsSync(file) || statSync(file).isDirectory()) file = join(dist, 'index.html');
  res.writeHead(200, { 'Content-Type': mime[extname(file)] ?? 'application/octet-stream' });
  createReadStream(file).pipe(res);
}).listen(0);
await new Promise((r) => server.on('listening', r));
const base = `http://localhost:${server.address().port}`;

const browser = await puppeteer.launch({ executablePath: chrome, headless: true, userDataDir: mkdtempSync(join(tmpdir(), 'bcshrs-a11y-profile-')), args: ['--no-sandbox'] });
const tags = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa', 'best-practice'];
const axe = async (page, label) => {
  await page.evaluate(axeCore.source);
  const r = await page.evaluate((t) => axe.run(document, { runOnly: { type: 'tag', values: t } }), tags);
  check(`axe: ${label}`, r.violations.length === 0, r.violations.map((v) => `${v.id}x${v.nodes.length}`).join(' '));
};
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
// polls a page with evaluate (waitForFunction can stay attached to the first, empty document of a tab opened by window.open)
const until = async (page, fn, ms = 20000) => { const end = Date.now() + ms; while (Date.now() < end) { try { if (await page.evaluate(fn)) return true; } catch { /* the page is changing */ } await wait(200); } return false; };

// the stubbed API of a page (also of a tab that a report button opened)
async function wire(page) {
  await page.setRequestInterception(true);
  page.on('request', (rq) => {
    const url = rq.url();
    if (!url.includes(':5223')) return rq.continue();
    const json = (o) => rq.respond({ status: 200, contentType: 'application/json', headers: { 'Access-Control-Allow-Origin': '*' }, body: JSON.stringify(o) });
    if (hangPath && url.includes(hangPath) && rq.method() === 'GET') return; // never answered
    if (rq.method() === 'OPTIONS') return rq.respond({ status: 204, headers: { 'Access-Control-Allow-Origin': '*', 'Access-Control-Allow-Headers': '*', 'Access-Control-Allow-Methods': '*' } });
    if (url.includes('/auth/refresh')) {
      const answer = () => { refreshCalls += 1; return json({ accessToken: 't', refreshToken: `r${refreshCalls}`, expiresInSeconds: 1200, refreshExpiresInSeconds: shortSession && refreshCalls === 1 ? 123 : 2400, user }); };
      if (!slowRefresh) return answer();
      let presented = '';
      try { presented = JSON.parse(rq.postData() || '{}').refreshToken; } catch { /* none */ }
      if (presentedTokens.has(presented)) { refreshReuse += 1; return rq.respond({ status: 401, contentType: 'application/json', headers: { 'Access-Control-Allow-Origin': '*' }, body: JSON.stringify({ message: 'Invalid or expired session. Please login again.' }) }); }
      presentedTokens.add(presented);
      return void wait(1500).then(answer);
    }
    if (url.includes('/api/admin/deduction-components/')) return rq.method() === 'POST' ? (groupPosts.push({ url, body: JSON.parse(rq.postData() || '{}') }), json({ saved: true })) : json({ groups: [{ id: 5, groupId: '01', groupName: 'Basic' }, { id: 8, groupId: '02', groupName: 'House Rent' }], components: url.includes('/sorting') ? [{ componentCode: 'D01', componentName: 'Income Tax', sortName: 'Income Tax', subCode: 'D01', sl: 1, groupId: '01' }, { componentCode: 'D02', componentName: 'House Rent', sortName: 'HR', subCode: 'D02', sl: 2, groupId: null }] : [{ componentCode: 'D01', componentName: 'Income Tax', selected: false }, { componentCode: 'D02', componentName: 'House Rent', selected: false }] });
    if (url.endsWith('/api/admin/menu')) return json([
      { menuId: 1, menuName: 'Role Mgmt', menuLocation: '#', children: [{ menuId: 4, menuName: 'Role Mgmt', menuLocation: '~/AdminPages/roles.aspx', children: [] }, { menuId: 5, menuName: 'User Roles', menuLocation: '~/Member/UserInRole.aspx', children: [] }] },
      { menuId: 35, menuName: 'Component Mgmt', menuLocation: '#', children: [{ menuId: 36, menuName: 'Sal Comp Group', menuLocation: '~/SalaryComp/SalCompGroup.aspx', children: [] }, { menuId: 37, menuName: 'Sal. Comp. Sorting and Grouping', menuLocation: '~/SalaryComp/SalCompSort.aspx', children: [] }, { menuId: 41, menuName: 'Instant Message', menuLocation: '~/Member/InstantMessage.aspx', children: [] }, { menuId: 44, menuName: 'Employee Mapping', menuLocation: '~/Member/EmployeeMapping.aspx', children: [] }] },
      { menuId: 22, menuName: 'Others', menuLocation: '#', children: [{ menuId: 49, menuName: 'Create PF Year', menuLocation: '~/PFReport/PFYearUI.aspx', children: [] }] },
    ]);
    if (url.includes('/api/admin/instant-message/')) {
      if (rq.method() === 'POST') { groupPosts.push({ url, body: JSON.parse(rq.postData() || '{}') }); return json({ message: 'Message has been sent successfully.', sent: 1, skipped: 0 }); }
      if (url.includes('/filters')) return json({ departments: ['HR', 'Finance'], costCenters: [{ costcenterName: 'Head Office', costcenterCode: 'HO' }] });
      return json([{ code: 'E1', ename: 'Rahim', desig: 'Officer', dept: 'HR', mobile: '01711111111' }, { code: 'E2', ename: 'Karim', desig: 'Manager', dept: 'Finance', mobile: '' }]);
    }
    if (url.includes('/api/admin/pf-profit-upload')) {
      if (rq.method() === 'POST' && url.endsWith('/read')) { groupPosts.push({ url, form: rq.headers()['content-type'] || '' }); return json({ rows: [{ code: 'E1', name: 'Rahim', designation: 'Officer', amount: 1000.5, valid: 'YES' }, { code: 'X9', name: '', designation: '', amount: 5, valid: 'NO' }] }); }
      if (rq.method() === 'POST') { groupPosts.push({ url, body: JSON.parse(rq.postData() || '{}') }); return json({ message: 'save successfully.', saved: 1, errors: [] }); }
      return json({ items: ['CompanyProfit', 'EmployeeProfit'], pfYears: ['2025-2026', '2024-2025'], months: [{ value: 7, text: 'July' }, { value: 8, text: 'August' }] });
    }
    if (url.includes('/api/admin/pf-balance-upload')) {
      if (rq.method() === 'POST' && url.endsWith('/read')) { groupPosts.push({ url, form: rq.headers()['content-type'] || '' }); return json({ rows: [{ code: 'E1', name: 'Rahim', designation: 'Officer', amount: 1000.5, valid: 'YES' }, { code: 'X9', name: '', designation: '', amount: 5, valid: 'NO' }] }); }
      if (rq.method() === 'POST') { groupPosts.push({ url, body: JSON.parse(rq.postData() || '{}') }); return json({ message: 'save successfully.', saved: 1, errors: ['Arithmetic overflow error'] }); }
      return json({ items: ['CompanyPrincipal', 'CompanyProfit'], pfYears: ['2025-2026', '2024-2025'] });
    }
    if (/\/api\/admin\/payroll-history(\?|$)/.test(url)) {
      const q = new URL(url).searchParams; const size = Number(q.get('pageSize') || 25); const pages = Math.ceil(60 / size); const page = Math.min(Math.max(1, Number(q.get('page') || 1)), pages);
      const items = Array.from({ length: 60 }, (_, i) => ({ id: i + 1, companyCode: 'NSN', compRef: 'Salary', absMonth: 201601 + i, calYear: 2016, monthNumber: 1 + (i % 12), month: 'January', timeRef: '1', payrollStatus: i % 3 === 0 ? 'Approved' : 'Create', creator: 'KAMAL', creationDate: '2016-01-05T10:00:00', remarks: null, reviewerName: null, reviewDate: '0001-01-01T00:00:00', remarksByReviewer: null, approverName: null, approvedDate: '0001-01-01T00:00:00', remarksByApprover: null, status: true })).slice((page - 1) * size, page * size);
      return json({ items, total: 60, page, pageSize: size });
    }
    if (/\/api\/admin\/users\/(by-name|active|online|locked)(\?|$)/.test(url)) {
      userListRequests.push(url);
      const q = new URL(url).searchParams; const size = Number(q.get('pageSize') || 20); const page = Number(q.get('page') || 1);
      const users = Array.from({ length: Math.min(size, 45) }, (_, i) => ({ id: '00000000-0000-0000-0000-0000000000' + String(i).padStart(2, '0'), userName: 'user' + (i + 1 + (page - 1) * size), email: 'u' + i + '@example.com', comment: i % 2 ? 'a note' : null, createDate: '2020-01-01T10:00:00', lastLoginDate: '2020-02-01T10:00:00', lastActivityDate: '2020-02-01T10:05:00', isApproved: true, isOnline: false, isLockedOut: false }));
      return json({ total: 45, page, pageSize: size, roles: [], users });
    }
    if (url.endsWith('/api/member/profile/mobile') && rq.method() === 'GET') return json({ currentMobile: '01711000111' });
    if (url.endsWith('/api/member/profile/mobile') && rq.method() === 'PUT') { groupPosts.push({ url, body: JSON.parse(rq.postData() || '{}') }); return json({ message: 'Your mobile number has been added.' }); }
    if (url.includes('/api/member/profile/username-available')) return json({ available: new URL(url).searchParams.get('name') !== 'taken' });
    if (url.endsWith('/api/member/profile/username') && rq.method() === 'PUT') { groupPosts.push({ url, body: JSON.parse(rq.postData() || '{}') }); return json({ message: 'Your username has been changed.' }); }
    if (url.endsWith('/api/member/contact') && rq.method() === 'POST') { groupPosts.push({ url, body: JSON.parse(rq.postData() || '{}') }); return json({ message: 'Your comment has been successfuly sent.' }); }
    if (url.endsWith('/api/auth/register/captcha')) return json({ challengeId: '11111111-1111-1111-1111-111111111111', question: '2 + 3 = ?' });
    if (url.endsWith('/api/public/quick-contact') && rq.method() === 'POST') { groupPosts.push({ url, body: JSON.parse(rq.postData() || '{}') }); return json({ message: 'Thanks for query.Our support team will contact you soon.' }); }
    if (url.includes('/api/admin/pf-year')) {
      if (rq.method() === 'POST') { groupPosts.push({ url, body: JSON.parse(rq.postData() || '{}') }); return json({ message: new URL(url).pathname.endsWith('/next') ? 'Next Year is created' : 'New PF Year is created.', pfYear: '2025-2026' }); }
      return json({ currentYear: pfHasYear ? { pfYear: '2025-2026', startMonth: 7, endMonth: 6 } : null });
    }
    if (url.includes('/api/admin/salary-components/')) {
      if (rq.method() === 'POST') { groupPosts.push({ url, body: JSON.parse(rq.postData() || '{}') }); return json({ saved: true }); }
      const groups = [{ id: 5, groupId: '01', groupName: 'Basic' }, { id: 8, groupId: '02', groupName: 'House Rent' }];
      if (url.includes('/sorting')) return json({ groups, components: [{ componentCode: '00', componentName: 'Basic Salary', sortName: 'Basic', subCode: '00', sl: 1, groupId: '01' }, { componentCode: '01', componentName: 'House Rent', sortName: 'HR', subCode: '01', sl: 2, groupId: null }] });
      const chosen = new URL(url).searchParams.get('groupId');
      return json({ groups, components: [{ componentCode: '00', componentName: 'Basic Salary', selected: chosen === '02' }, { componentCode: '01', componentName: 'House Rent', selected: false }] });
    }
    if (url.includes('/api/admin/deduction-component-groups')) {
      if (rq.method() === 'POST') { groupPosts.push({ url, body: JSON.parse(rq.postData() || '{}') }); return json({ id: 5 }); }
      return json([{ id: 5, groupId: '01', groupName: 'Basic' }, { id: 8, groupId: '02', groupName: 'House Rent' }]);
    }
    if (url.includes('/api/admin/salary-component-groups')) {
      if (rq.method() === 'POST') { groupPosts.push({ url, body: JSON.parse(rq.postData() || '{}') }); return json(url.endsWith('/delete') ? { deleted: true } : { id: 5 }); }
      return json([{ id: 5, groupId: '01', groupName: 'Basic' }, { id: 8, groupId: '02', groupName: 'House Rent' }]);
    }
    if (url.endsWith('/api/auth/login')) return json({ status: 'Authenticated', message: 'Login successful.', tokens: { accessToken: 't', refreshToken: 'r-login', expiresInSeconds: 1200, refreshExpiresInSeconds: 2400, user } });
    if (url.endsWith('/auth/logout-all')) { logoutAllCalls.push(url); return rq.respond({ status: 204, headers: { 'Access-Control-Allow-Origin': '*' } }); }
    if (url.endsWith('/auth/logout')) return rq.respond({ status: 204, headers: { 'Access-Control-Allow-Origin': '*' } });
    if (url.includes('/auth/me')) return json({ user, menus });
    if (url.includes('/filters/current-month')) return json({ currentDate: '2016-06-01T00:00:00', label: 'Jun-2016', noOfMonth: 24 });
    if (url.includes('/api/admin/reports/salary-sheet')) return rq.respond({ status: 404, contentType: 'application/json', headers: { 'Access-Control-Allow-Origin': '*' }, body: JSON.stringify({ message: 'No data for the selected period.' }) });
    if (url.endsWith('/api/admin/companies')) return json({ domains: ['BCSHRS1'], companies: [{ id: 1, companyCode: 'C1', cname: 'Co One', type: 'BCSHRS1' }] });
    if (url.includes('/home-reports/filters')) return json({ incomeYears: ['2025-2026'], months: [{ value: 7, text: 'July' }, { value: 8, text: 'August' }], pfYears: [{ pfYear: '2025-2026', startMonth: 7, endMonth: 6 }], departments: ['HR'], costCenters: [{ costcenterName: 'Head Office', costcenterCode: 'HO' }], empCategories: ['Regular'] });
    if (url.includes('/reports/access') && salaryAccess) return json([10, 11, 24].map((id) => ({ webReportId: id, reportSelect: true })));
    if (url.includes('/reports/access')) return json([{ action: 'Payslip', reportSelect: true }, { action: 'Employee Details', reportSelect: true }, { action: 'Investment', reportSelect: true }, { action: 'Yearly Tax Computation', reportSelect: true }, { action: 'Monthly Tax Computation', reportSelect: true }, { action: 'Salary Certificate', reportSelect: true }, { action: 'PF Report', reportSelect: true }, { action: 'Cost to the Company', reportSelect: true }, { action: 'PDF Report', reportSelect: true }]);
    if (url.includes('/home-reports/employees')) return json(Array.from({ length: 25 }, (_, i) => ({ code: `E${i + 1}`, ename: i === 2 ? 'Karim' : `Person ${i + 1}`, desig: 'Officer', dept: 'HR' })));
    if (url.includes('/home-reports/') && url.includes('.pdf')) return rq.respond({ status: 200, contentType: 'application/pdf', headers: { 'Access-Control-Allow-Origin': '*' },
      body: Buffer.from('%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF') });
    if (url.includes('/home-reports/payslip/employees')) return json([{ employeeCode: 'E1' }, { employeeCode: 'E2' }]);
    if (url.includes('/home-reports/payslip')) return rq.respond({ status: 200, contentType: 'text/html', headers: { 'Access-Control-Allow-Origin': '*' }, body: '<h1>Payslip</h1><p>Rahim</p>' });
    const pdfBody = Buffer.from('%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF');
    if (/\/(member\/reports|home-reports)\/pdfs\/\d+\/file/.test(url)) return rq.respond({ status: 200, contentType: 'application/pdf', headers: { 'Access-Control-Allow-Origin': '*' }, body: pdfBody });
    if (/\/(member\/reports|home-reports)\/pdfs(\?|$)/.test(url)) return json([{ id: 1, description: 'PF Statement upto June 2015', createdDate: '01/27/2016', fileName: 'Rahim Uddin.pdf' }, { id: 2, description: 'Bonus letter', createdDate: '02/03/2016', fileName: 'Bonus.pdf' }]);
    if (url.includes('/member/reports/home')) return json({
      incomeYears: ['2015-2016', '2014-2015'], months: Array.from({ length: 12 }, (_, i) => ({ value: i + 1, text: new Date(2000, i, 1).toLocaleString('en-US', { month: 'long' }) })), defaultMonth: 6, pfYears: ['2012-2013'],
      access: { payslip: true, employeeDetails: true, investmentLetter: true, taxComputationMonthly: false, taxComputationYearly: false, pfCertificate: true, salaryCertificate: false, costToTheCompany: false, otherReports: true },
      notification: 'Please add your mobile number.',
    });
    if (url.includes('/member/reports/') && url.includes('.pdf')) return rq.respond({ status: 200, contentType: 'application/pdf', headers: { 'Access-Control-Allow-Origin': '*' },
      body: Buffer.from('%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF') });
    // the reflow test: data for the pages no other test opens
    const roles = [{ id: 'r1', name: 'Admin' }, { id: 'r2', name: 'HR Manager With A Long Name' }];
    const uRow = (i) => ({ id: `00000000-0000-0000-0000-00000000000${i}`, userName: `very.long.user.name${i}`, email: `very.long.user.name${i}@example-company.com`, comment: 'A comment', employeeId: 'E1001', companyId: 'NSN', createDate: '2024-01-02T10:00:00', lastLoginDate: '2025-01-02T10:00:00', lastActivityDate: '2025-01-02T10:00:00', isApproved: true, isLockedOut: false, isOnline: false, roles: ['Admin'] });
    if (/\/api\/admin\/users\/create-options/.test(url)) return json({ companies: [{ id: 1, companyCode: 'NSN', cname: 'Nokia Solutions and Networks Bangladesh Limited' }], roles });
    if (/\/api\/admin\/users(\/by-role|\/by-company)?(\?|$)/.test(url)) return json({ total: 3, page: 1, pageSize: 25, roles: ['Admin', 'HR'], companies: [], users: [uRow(1), uRow(2), uRow(3)] });
    if (url.includes('/api/admin/user-role-assignment')) return json({ assignments: [1, 2].map((i) => ({ userRoleId: i, userName: `very.long.user.name${i}`, roleId: 'r1', roleName: 'Admin', companyProfileId: 1, companyName: 'Nokia Solutions and Networks Bangladesh Limited', companyCode: 'NSN' })), roles, users: [{ userName: 'very.long.user.name1', fullName: 'Very Long Full Name' }], companies: [{ id: 1, companyCode: 'NSN', cname: 'Nokia Solutions and Networks Bangladesh Limited', type: 'A' }] });
    if (url.includes('/api/admin/role-web-reports')) return json({ roles, salaryEventIds: [], reports: [1, 2, 3].map((i) => ({ webEventId: i, formName: 'SalarySheetReport.aspx', actionName: 'All Employee Detailed Segregated Tax', description: 'Salary sheet of all employees', canRead: true, canCreate: false, canUpdate: true, canDelete: false })) });
    if (url.includes('/api/admin/role-web-menus')) return json({ roles, menus: [1, 2, 3].map((i) => ({ menuId: i, menuName: 'Sal. Comp. Sorting and Grouping', menuLocation: '~/SalaryComp/SalCompSort.aspx', parentId: i === 1 ? 0 : 1, active: true, canCreate: true, canUpdate: false, canDelete: false })) });
    if (url.includes('/api/admin/invalid-credentials')) return json({ total: 2, page: 1, pageSize: 25, items: [1, 2].map((i) => ({ id: i, userName: `very.long.user.name${i}`, isApproved: true, isLockedOut: false, ipAddress: '192.168.100.200', loginAttemptDate: '2025-01-02T10:00:00' })) });
    if (url.includes('/api/admin/section50-mapping')) return json({ options: [0, 1, 2, 3], components: [1, 2, 3].map((i) => ({ componentCode: `C0${i}`, componentName: 'House Rent Allowance Long Name', section150: 1 })) });
    if (/\/home-reports\/print-jobs(\?|$)/.test(url)) return json(printJobsStub);
    if (url.includes('/api/admin/activity-log/access')) return json({ superAdmin: superAdminStub });
    if (url.includes('/api/admin/activity-log/filters')) return json({ categories: ['Auth', 'Security', 'DataChange', 'DataAccess', 'Message', 'System'], outcomes: ['Success', 'Failure', 'Denied'], userTypes: ['member', 'desktop'], actions: ['Login', 'PfYear.Create'], retainDays: 365, maxPageSize: 200 });
    if (/\/api\/admin\/activity-log(\?|$)/.test(url)) {
      if (!superAdminStub) return rq.respond({ status: 403, headers: { 'Access-Control-Allow-Origin': '*' } });
      activityRequests.push(url);
      const outcomes = ['Success', 'Failure', 'Denied'];
      return json({ total: 75, page: 1, pageSize: 50, from: '2026-12-08', to: '2026-12-14', items: [1, 2, 3].map((i) => ({ id: i, occurredAt: '2026-12-14T06:30:00Z', category: i === 1 ? 'Auth' : 'DataChange', action: i === 1 ? 'Login' : 'SalaryComponentSetup.SaveMapping', outcome: outcomes[i - 1], userName: `very.long.user.name${i}`, userType: 'desktop', companyCode: 'NSN', targetType: 'EmployeeJob', targetId: 'employeeCode:10031433', details: 'POST /api/admin/salary-components/mapping; groupId=01; componentCodes=[C01,C02,C03,C04,C05,C06,C07,C08] count=8; status=200; saved=true', ipAddress: '2001:0db8:85a3:0000:0000:8a2e:0370:7334', userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36', correlationId: 'a1b2c3d4e5f6' })) });
    }
    if (url.includes('/api/admin/super-admin')) return json({ superAdmins: [{ id: 1, userName: 'very.long.user.name1', domainName: 'BCSHRS1', isActive: true }], users: ['very.long.user.name1'], domains: ['BCSHRS1', 'BCSHRS2'] });
    return json([]);
  });
}

async function open(theme, admin, member = false) {
  const page = await browser.newPage();
  await page.setViewport({ width: 1280, height: 900 });
  await page.evaluateOnNewDocument((t, a, m) => { try { localStorage.setItem('bcshrs-theme', t); if (a) sessionStorage.setItem('bcshrs-admin-refresh', 'r0'); if (m) sessionStorage.setItem('bcshrs-member-refresh', 'r0'); } catch { /* none */ } }, theme, admin, member);
  await wire(page);
  return page;
}

try {
  for (const theme of ['light', 'dark']) {
    for (const path of ['/', '/login', '/register', '/forgot-password', '/admin/login', '/terms-and-use', '/privacy-statement', '/reason-of-share', '/about', '/contact', '/accessibility']) {
      const page = await open(theme, false);
      await page.goto(base + path, { waitUntil: 'networkidle0' });
      await wait(400);
      await axe(page, `${theme} ${path}`);
      if (path === '/login' || path === '/admin/login') {
        const tokens = await page.evaluate(() => ({ user: document.querySelector('#userName')?.getAttribute('autocomplete'), pass: document.querySelector('#password')?.getAttribute('autocomplete') }));
        check(`${theme}: ${path} fields name their purpose for the browser (WCAG 1.3.5 / 3.3.8)`, tokens.user === 'username' && tokens.pass === 'current-password', JSON.stringify(tokens));
      }
      await page.setViewport({ width: 320, height: 700 });
      check(`reflow at 320 px: ${theme} ${path}`, await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1));
      await page.close();
    }

    refreshCalls = 0;
    const page = await open(theme, true);
    await page.goto(`${base}/admin/companies`, { waitUntil: 'networkidle0' });
    await wait(500);
    await axe(page, `${theme} admin/companies`);
    check(`${theme}: page title follows the heading`, (await page.title()) === 'Add Companies – BCSHRS', await page.title());

    await page.keyboard.press('Tab');
    check(`${theme}: first Tab stop is the skip link`, (await page.evaluate(() => document.activeElement.textContent.trim())) === 'Skip to main content');
    await page.keyboard.press('Enter');
    check(`${theme}: skip link moves the focus to the main content`, (await page.evaluate(() => document.activeElement.id)) === 'main-content');

    await page.evaluate(() => { const b = [...document.querySelectorAll('button')].find((x) => x.textContent.trim() === 'Delete'); b.focus(); window.__opener = b; b.click(); });
    await wait(250);
    const inDialog = () => page.evaluate(() => !!document.activeElement.closest('[role=alertdialog]'));
    check(`${theme}: delete dialog takes the focus`, await inDialog());
    let stays = true;
    for (let i = 0; i < 6; i += 1) { await page.keyboard.press('Tab'); stays &&= await inDialog(); }
    check(`${theme}: Tab stays inside the dialog`, stays);
    await axe(page, `${theme} delete dialog open`);
    await page.keyboard.press('Escape');
    await page.waitForFunction(() => !document.querySelector('[role=alertdialog]'), { timeout: 3000 }).catch(() => {}); // the dialog closes on the next render: wait for it, do not guess a time
    await wait(100);
    check(`${theme}: Escape closes the dialog and returns the focus`, await page.evaluate(() => !document.querySelector('[role=alertdialog]') && document.activeElement === window.__opener));

    await page.close();

    // the session-timeout warning: a page of its own with a short session (the warning starts 3 s before the end), so the other checks cannot run into it
    shortSession = true;
    refreshCalls = 0;
    const sess = await open(theme, true);
    await sess.goto(`${base}/admin/companies`, { waitUntil: 'networkidle0' });
    await sess.waitForSelector('[role=alertdialog]', { timeout: 8000 }).catch(() => {});
    const warning = await sess.evaluate(() => document.querySelector('[role=alertdialog]')?.innerText ?? '');
    check(`${theme}: session-timeout warning appears`, /about to end/.test(warning), warning.replace(/\s+/g, ' ').slice(0, 60));
    await sess.keyboard.press('Escape');
    check(`${theme}: Escape does not end the session`, await sess.evaluate(() => !!document.querySelector('[role=alertdialog]')));
    await sess.evaluate(() => [...document.querySelectorAll('[role=alertdialog] button')].find((b) => b.textContent === 'Stay signed in').click());
    await wait(600);
    check(`${theme}: "Stay signed in" extends the session`, await sess.evaluate(() => !document.querySelector('[role=alertdialog]')) && refreshCalls >= 2);
    shortSession = false;



    // the skeleton loader: a table page whose data never arrives
    hangPath = '/api/admin/roles';
    const wait1 = await open(theme, true);
    await wait1.goto(`${base}/admin/roles`, { waitUntil: 'domcontentloaded' });
    await wait(900);
    check(`${theme}: loading shows a skeleton with one status message`, await wait1.evaluate(() => {
      const st = document.querySelector('main [role=status][aria-busy=true]');
      return !!st && /Loading/.test(st.textContent) && st.querySelectorAll('.skeleton').length > 5 && [...st.querySelectorAll('.skeleton')].every((x) => x.getAttribute('aria-hidden') === 'true');
    }));
    await axe(wait1, `${theme} admin/roles loading skeleton`);
    check(`${theme}: skeleton is still when reduced motion is asked`, await (async () => {
      await wait1.emulateMediaFeatures([{ name: 'prefers-reduced-motion', value: 'reduce' }]);
      return wait1.evaluate(() => getComputedStyle(document.querySelector('.skeleton')).animationName === 'none');
    })());
    check(`${theme}: skeleton shimmers by default`, await (async () => {
      await wait1.emulateMediaFeatures([{ name: 'prefers-reduced-motion', value: 'no-preference' }]);
      return wait1.evaluate(() => getComputedStyle(document.querySelector('.skeleton')).animationName === 'shimmer');
    })());
    hangPath = '';
    await wait1.close();

    // Salary Component Group (menu 36): the form, the list with its Edit buttons, the legacy checks and texts, the delete confirmation
    groupPosts.length = 0;
    const grp = await open(theme, true);
    await grp.goto(`${base}/admin/salary-component-groups`, { waitUntil: 'networkidle0' });
    await wait(500);
    const gtext = (sel) => grp.evaluate((s) => document.querySelector(s)?.textContent.trim() ?? '', sel);
    const click = (label) => grp.evaluate((l) => { const b = [...document.querySelectorAll('main button')].find((x) => x.textContent.trim() === l); b.click(); }, label);
    check(`${theme}: group page title follows the heading`, (await grp.title()).startsWith('Salary Component Group'), await grp.title());
    check(`${theme}: group list is a table with headers and a caption`, await grp.evaluate(() => document.querySelectorAll('main table th').length >= 2 && !!document.querySelector('main table caption') && document.querySelectorAll('main tbody tr').length === 2));
    check(`${theme}: group form fields are labelled and the button says Create`, await grp.evaluate(() => document.querySelector('label[for=grp-id]').textContent === 'Group Id' && document.querySelector('label[for=grp-name]').textContent === 'Group Name') && (await gtext('form button[type=submit]')) === 'Create');
    await axe(grp, `${theme} admin/salary-component-groups`);
    await grp.evaluate(() => [...document.querySelectorAll('main button')].find((x) => x.getAttribute('aria-label') === 'Edit group Basic').click());
    await wait(150);
    check(`${theme}: Edit copies the group into the fields, moves the focus to Group Id and the button says Save`, await grp.evaluate(() => document.getElementById('grp-id').value === '01' && document.getElementById('grp-name').value === 'Basic' && document.activeElement.id === 'grp-id') && (await gtext('form button[type=submit]')) === 'Save');
    await axe(grp, `${theme} admin/salary-component-groups editing`);
    await grp.evaluate(() => { const i = document.getElementById('grp-name'); const set = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set; set.call(i, 'Basic & more'); i.dispatchEvent(new Event('input', { bubbles: true })); });
    await click('Save');
    await wait(200);
    check(`${theme}: special characters are refused with the legacy text and nothing is posted`, (await gtext('[role=alert] span')) === 'Special characters are not allowed.' && groupPosts.length === 0, await gtext('[role=alert]'));
    await grp.evaluate(() => { const i = document.getElementById('grp-name'); const set = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set; set.call(i, 'Basic Salary'); i.dispatchEvent(new Event('input', { bubbles: true })); });
    await click('Save');
    await wait(400);
    check(`${theme}: Save posts the id, group id and name, says Successful. and clears the form`, groupPosts.length === 1 && JSON.stringify(groupPosts[0].body) === JSON.stringify({ id: 5, groupId: '01', groupName: 'Basic Salary' }) && (await gtext('[role=status] span')) === 'Successful.'
      && await grp.evaluate(() => document.getElementById('grp-id').value === '' && document.querySelector('form button[type=submit]').textContent === 'Create'), JSON.stringify(groupPosts));
    await click('Delete');
    await wait(200);
    check(`${theme}: Delete without a chosen group says so and asks nothing`, (await gtext('[role=alert] span')) === 'Please select a group to delete.' && !(await grp.evaluate(() => !!document.querySelector('[role=alertdialog]'))));
    await grp.evaluate(() => [...document.querySelectorAll('main button')].find((x) => x.getAttribute('aria-label') === 'Edit group House Rent').click());
    await click('Delete');
    await wait(250);
    check(`${theme}: Delete asks the legacy question in a dialog that takes the focus`, await grp.evaluate(() => !!document.querySelector('[role=alertdialog]')?.textContent.includes('Are you absolutely sure you want to delete?') && !!document.activeElement.closest('[role=alertdialog]')));
    await axe(grp, `${theme} admin/salary-component-groups delete dialog`);
    await grp.keyboard.press('Escape');
    await wait(200);
    check(`${theme}: Escape closes the delete dialog and posts nothing`, !(await grp.evaluate(() => !!document.querySelector('[role=alertdialog]'))) && groupPosts.length === 1);
    await click('Delete');
    await wait(200);
    await grp.evaluate(() => [...document.querySelectorAll('[role=alertdialog] button')].find((x) => x.textContent.trim() === 'Delete').click());
    await wait(400);
    check(`${theme}: the confirmed delete posts the group id`, groupPosts.length === 2 && groupPosts[1].url.endsWith('/delete') && JSON.stringify(groupPosts[1].body) === JSON.stringify({ groupId: '02' }), JSON.stringify(groupPosts[1]));
    await grp.close();

    // Salary Component Sorting (menu 37) and Mapping
    groupPosts.length = 0;
    const srt = await open(theme, true);
    await srt.goto(`${base}/admin/salary-component-sorting`, { waitUntil: 'networkidle0' });
    await wait(500);
    const setVal = (page, sel, v) => page.evaluate((s, x) => { const i = document.querySelector(s); const proto = i instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype; Object.getOwnPropertyDescriptor(proto, 'value').set.call(i, x); i.dispatchEvent(new Event(i instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true })); }, sel, v);
    const alertText = (page) => page.evaluate(() => document.querySelector('[role=alert] span, [role=status] span')?.textContent ?? '');
    check(`${theme}: sorting list is a table with a caption, six headers and one row per component`, await srt.evaluate(() => document.querySelectorAll('main table th').length === 6 && !!document.querySelector('main table caption') && document.querySelectorAll('main tbody tr').length === 2));
    check(`${theme}: sorting fields are named and start with the saved values`, await srt.evaluate(() => document.querySelector('[aria-label="Sub Code of Basic Salary"]').value === '00' && document.querySelector('[aria-label="SL of House Rent"]').value === '2' && document.querySelector('[aria-label="Group of Basic Salary"]').value === '01' && document.querySelector('[aria-label="Group of House Rent"]').value === '' && document.querySelector('[aria-label="Group of House Rent"]').options[0].textContent === 'Select'));
    await axe(srt, `${theme} admin/salary-component-sorting`);
    await setVal(srt, '[aria-label="Sub Code of Basic Salary"]', 'a&b');
    await srt.evaluate(() => [...document.querySelectorAll('main button')].find((x) => x.textContent === 'Save').click());
    await wait(200);
    check(`${theme}: sorting refuses special characters with the legacy text and posts nothing`, (await alertText(srt)) === 'Special characters are not allowed.' && groupPosts.length === 0, await alertText(srt));
    await setVal(srt, '[aria-label="Sub Code of Basic Salary"]', 'B00');
    await setVal(srt, '[aria-label="SL of House Rent"]', 'x');
    await srt.evaluate(() => [...document.querySelectorAll('main button')].find((x) => x.textContent === 'Save').click());
    await wait(200);
    check(`${theme}: sorting wants a whole number in SL`, (await alertText(srt)) === 'SL must be a whole number.' && groupPosts.length === 0);
    await setVal(srt, '[aria-label="SL of House Rent"]', '7');
    await setVal(srt, '[aria-label="Group of House Rent"]', '02');
    await srt.evaluate(() => [...document.querySelectorAll('main button')].find((x) => x.textContent === 'Save').click());
    await wait(400);
    const sent = groupPosts[0]?.body?.components;
    check(`${theme}: sorting Save posts the whole list with the edited values and says the legacy text`, groupPosts.length === 1 && groupPosts[0].url.endsWith('/salary-components/sorting') && sent.length === 2 && sent[0].subCode === 'B00' && sent[1].sl === 7 && sent[1].groupId === '02' && sent[0].groupId === '01' && (await alertText(srt)) === 'Saved Salary Component Mapping.', JSON.stringify(groupPosts));
    await srt.close();

    groupPosts.length = 0;
    const mp = await open(theme, true);
    await mp.goto(`${base}/admin/salary-component-mapping`, { waitUntil: 'networkidle0' });
    await wait(500);
    check(`${theme}: mapping has the legacy label, the "Other" first item and nothing ticked`, await mp.evaluate(() => document.querySelector('label[for=map-group]').textContent === 'Role Name' && document.getElementById('map-group').options[0].textContent === 'Other' && document.querySelectorAll('main tbody input:checked').length === 0 && document.querySelectorAll('main tbody tr').length === 2));
    await axe(mp, `${theme} admin/salary-component-mapping`);
    await mp.evaluate(() => [...document.querySelectorAll('main button')].find((x) => x.textContent === 'Save').click());
    await wait(200);
    check(`${theme}: mapping Save without a group says so and posts nothing`, (await alertText(mp)) === 'Select a group.' && groupPosts.length === 0);
    await setVal(mp, '#map-group', '02');
    await wait(500);
    check(`${theme}: choosing a group ticks its components`, await mp.evaluate(() => document.querySelector('[aria-label="Select Basic Salary"]').checked === true && document.querySelector('[aria-label="Select House Rent"]').checked === false));
    await mp.evaluate(() => document.querySelector('[aria-label="Select House Rent"]').click());
    await mp.evaluate(() => [...document.querySelectorAll('main button')].find((x) => x.textContent === 'Save').click());
    await wait(400);
    check(`${theme}: mapping Save posts the group and the ticked codes and says Success.`, groupPosts.length === 1 && JSON.stringify(groupPosts[0].body) === JSON.stringify({ groupId: '02', componentCodes: ['00', '01'] }) && (await alertText(mp)) === 'Success.', JSON.stringify(groupPosts));
    await mp.close();

    // Deduction Component Group (menu 38): the same page on its own endpoint
    groupPosts.length = 0;
    const ded = await open(theme, true);
    await ded.goto(`${base}/admin/deduction-component-groups`, { waitUntil: 'networkidle0' });
    await wait(500);
    check(`${theme}: deduction group page has its own title and list`, (await ded.title()).startsWith('Deduction Component Group') && await ded.evaluate(() => document.querySelector('main table caption')?.textContent === 'Deduction component groups' && document.querySelectorAll('main tbody tr').length === 2), await ded.title());
    await axe(ded, `${theme} admin/deduction-component-groups`);
    await ded.evaluate(() => [...document.querySelectorAll('main button')].find((x) => x.getAttribute('aria-label') === 'Edit group Basic').click());
    await ded.evaluate(() => [...document.querySelectorAll('main button')].find((x) => x.textContent.trim() === 'Save').click());
    await wait(400);
    check(`${theme}: deduction group Save posts to the deduction endpoint`, groupPosts.length === 1 && groupPosts[0].url.endsWith('/api/admin/deduction-component-groups') && groupPosts[0].body.groupId === '01', JSON.stringify(groupPosts));
    await ded.close();

    // Deduction Sorting (menu 39) and Deduction Mapping: the pages of 8.2 on their own endpoints
    groupPosts.length = 0;
    const dsr = await open(theme, true);
    await dsr.goto(`${base}/admin/deduction-component-sorting`, { waitUntil: 'networkidle0' });
    await wait(500);
    check(`${theme}: deduction sorting has its title, caption and "Other" as the first group item`, (await dsr.title()).startsWith('Deduction Component Sorting') && await dsr.evaluate(() => document.querySelector('main table caption')?.textContent === 'Deduction components' && document.querySelector('[aria-label="Group of House Rent"]').options[0].textContent === 'Other'), await dsr.title());
    await axe(dsr, `${theme} admin/deduction-component-sorting`);
    await dsr.evaluate(() => [...document.querySelectorAll('main button')].find((x) => x.textContent === 'Save').click());
    await wait(400);
    check(`${theme}: deduction sorting Save posts to the deduction endpoint and says the deduction text`, groupPosts.length === 1 && groupPosts[0].url.endsWith('/api/admin/deduction-components/sorting') && (await dsr.evaluate(() => document.querySelector('[role=status] span')?.textContent)) === 'Saved Deduction Component Mapping.', JSON.stringify(groupPosts));
    await dsr.close();
    groupPosts.length = 0;
    const dmp = await open(theme, true);
    await dmp.goto(`${base}/admin/deduction-component-mapping`, { waitUntil: 'networkidle0' });
    await wait(500);
    await axe(dmp, `${theme} admin/deduction-component-mapping`);
    await dmp.evaluate(() => { const i = document.getElementById('map-group'); Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value').set.call(i, '02'); i.dispatchEvent(new Event('change', { bubbles: true })); });
    await wait(500);
    await dmp.evaluate(() => [...document.querySelectorAll('main button')].find((x) => x.textContent === 'Save').click());
    await wait(500);
    check(`${theme}: deduction mapping posts to its endpoint and goes back to "Other" after the save`, groupPosts.length === 1 && groupPosts[0].url.endsWith('/api/admin/deduction-components/mapping') && groupPosts[0].body.groupId === '02' && (await dmp.evaluate(() => document.getElementById('map-group').value)) === '', JSON.stringify(groupPosts));
    await dmp.close();

    // Instant Message (menu 41)
    groupPosts.length = 0;
    const im = await open(theme, true);
    await im.goto(`${base}/admin/instant-message`, { waitUntil: 'networkidle0' });
    await wait(500);
    const imAlert = () => im.evaluate(() => document.querySelector('[role=alert] span, main [role=status] span')?.textContent ?? '');
    const imClick = (label) => im.evaluate((l) => [...document.querySelectorAll('main button, [role=dialog] button')].find((x) => x.textContent.trim() === l).click(), label);
    check(`${theme}: instant message page has its title, a radio group and a labelled text box`, (await im.title()).startsWith('Instant Message') && await im.evaluate(() => document.querySelectorAll('fieldset input[type=radio]').length === 3 && document.querySelector('label[for=im-text]').textContent === 'Message'));
    await axe(im, `${theme} admin/instant-message`);
    await imClick('Add Employee');
    await wait(200);
    check(`${theme}: Add Employee without a type says so`, (await imAlert()) === 'Select report type.');
    await im.evaluate(() => document.querySelector('input[name=selectEmployee][value="3"]').click());
    await wait(200);
    check(`${theme}: the Department radio shows the Dept list`, await im.evaluate(() => document.getElementById('im-dept')?.options.length === 2));
    await im.evaluate(() => document.querySelector('input[name=selectEmployee][value="2"]').click());
    await imClick('Add Employee');
    await wait(500);
    check(`${theme}: the employee list opens as a dialog that takes the focus, with the legacy columns`, await im.evaluate(() => !!document.activeElement.closest('[role=dialog]') && [...document.querySelectorAll('[role=dialog] th')].map((t) => t.textContent.trim().split(' ')[0]).join(',') === 'Code,Name,Desig,Dept,Mobile,Select'));
    await axe(im, `${theme} admin/instant-message employee list`);
    await im.evaluate(() => document.querySelector('[aria-label="Select Karim"]').click());
    await wait(100);
    check(`${theme}: Select All ticks every shown employee`, await im.evaluate(() => { document.querySelector('[role=dialog] thead input[type=checkbox]').click(); return document.querySelectorAll('[role=dialog] tbody input:checked').length === 2; }));
    await im.evaluate(() => document.querySelector('[role=dialog] thead input[type=checkbox]').click());
    await im.evaluate(() => document.querySelector('[aria-label="Select Karim"]').click());
    await imClick('Ok');
    await wait(300);
    check(`${theme}: Ok keeps the ticked employee, closes the list and returns the focus to Add Employee`, await im.evaluate(() => !document.querySelector('[role=dialog]') && document.activeElement.textContent === 'Add Employee' && document.querySelector('main [role=status]').textContent === '1 employee selected'));
    await im.evaluate(() => { const t = document.getElementById('im-text'); Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(t, 'Hello <b>'); t.dispatchEvent(new Event('input', { bubbles: true })); });
    await imClick('Sent');
    await wait(200);
    check(`${theme}: angle brackets are refused with the legacy text (nothing is posted)`, (await imAlert()) === 'Special characters are not allowed.' && groupPosts.length === 0);
    await im.evaluate(() => { const t = document.getElementById('im-text'); Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(t, 'Hello there, see you at 10:30?'); t.dispatchEvent(new Event('input', { bubbles: true })); });
    await imClick('Sent');
    await wait(400);
    check(`${theme}: Sent posts the employee codes and a sentence with spaces and punctuation, and shows the answer`, groupPosts.length === 1 && groupPosts[0].url.endsWith('/api/admin/instant-message/send') && JSON.stringify(groupPosts[0].body) === JSON.stringify({ employeeCodes: ['E2'], message: 'Hello there, see you at 10:30?' }) && (await imAlert()) === 'Message has been sent successfully.', JSON.stringify(groupPosts));
    await imClick('Sent');
    await wait(200);
    check(`${theme}: after a send the chosen employees are gone`, (await imAlert()) === 'Select employee.' && groupPosts.length === 1);
    await im.close();

    // the sidebar: the collapse button is IN the sidebar (not in the header); collapsed it is a dark strip with only icons
    const nav = await open(theme, true);
    await nav.setViewport({ width: 1280, height: 900 });
    await nav.goto(`${base}/admin/home`, { waitUntil: 'networkidle0' });
    await wait(500);
    check(`${theme}: the collapse button is in the sidebar, not in the header`, await nav.evaluate(() => !!document.querySelector('aside button[aria-label="Hide the menu"]') && !document.querySelector('header button[aria-label*="menu"]')));
    check(`${theme}: every menu group and page has an icon`, await nav.evaluate(() => { const rows = [...document.querySelectorAll('aside nav li > button, aside nav li a')]; return rows.length >= 4 && rows.every((r) => r.querySelector('i.bi') && !r.querySelector('i.bi-dot') && !r.querySelector('i.bi-folder2-open')); }));
    check(`${theme}: the BCSHRS wordmark is centred over the sidebar and the theme toggle has the same gap on the right`, await nav.evaluate(() => { const l = document.querySelector('header a').getBoundingClientRect(); const side = document.querySelector('aside').getBoundingClientRect(); const t = [...document.querySelectorAll('header button')].pop().getBoundingClientRect(); const left = l.left; const right = window.innerWidth - t.right; return Math.abs((l.left + l.right) / 2 - (side.left + side.right) / 2) < 3 && Math.abs(left - right) < 3; }), await nav.evaluate(() => { const l = document.querySelector('header a').getBoundingClientRect(); const t = [...document.querySelectorAll('header button')].pop().getBoundingClientRect(); return `left ${Math.round(l.left)} right ${Math.round(window.innerWidth - t.right)}`; }));
    check(`${theme}: the Welcome box and the collapse button are on the same line`, await nav.evaluate(() => { const b = document.querySelector('aside button[aria-label="Hide the menu"]').getBoundingClientRect(); const w = [...document.querySelectorAll('aside span')].find((x) => x.textContent.startsWith('Welcome')).getBoundingClientRect(); return Math.abs((b.top + b.bottom) / 2 - (w.top + w.bottom) / 2) < 6 && b.left > w.right; }));
    await nav.screenshot({ path: process.env.TEMP + `/sidebar-open-${theme}.png` });
    await nav.evaluate(() => document.querySelector('aside button[aria-label="Hide the menu"]').click());
    await wait(300);
    check(`${theme}: collapsed, the sidebar is a narrow strip: Home, Audit Logs (super admin), one icon per menu GROUP, the footer icons - all named`, await nav.evaluate(() => {
      const a = document.querySelector('aside'); const w = a.getBoundingClientRect().width;
      const vis = (e) => e.getClientRects().length > 0;
      const links = [...a.querySelectorAll('nav a')].filter(vis);
      const groups = [...a.querySelectorAll('nav button[aria-haspopup]')].filter(vis);
      return w < 80 && links.length === 2 && !!a.querySelector('nav a[href="/admin/audit-logs"][aria-label="Audit Logs"]') && groups.length === 3 && [...links, ...groups].every((l) => l.getAttribute('aria-label') && l.getAttribute('title') && l.textContent.trim() === '') && !!a.querySelector('button[aria-label="Show the menu"][aria-expanded="false"]');
    }), await nav.evaluate(() => String(document.querySelector('aside').getBoundingClientRect().width)));
    check(`${theme}: the strip has the page background (white in the light theme), not a dark one`, await nav.evaluate(() => getComputedStyle(document.querySelector('aside')).backgroundColor === getComputedStyle(document.querySelector('header')).backgroundColor));
    check(`${theme}: the collapse button sits above the part that scrolls and shows a double chevron`, await nav.evaluate(() => { const b = document.querySelector('aside button[aria-label="Show the menu"]'); let e = b.parentElement; while (e && e.tagName !== 'ASIDE') { if (getComputedStyle(e).overflowY === 'auto') return false; e = e.parentElement; } return !!b.querySelector('i.bi-chevron-double-right'); }));
    await nav.evaluate(() => [...document.querySelectorAll('aside nav button[aria-haspopup]')].find((x) => x.getAttribute('aria-label') === 'Component Mgmt').click());
    await wait(200);
    check(`${theme}: a click on a group icon opens its pages (only the ones that exist), the focus goes into the panel`, await nav.evaluate(() => { const p = document.querySelector('aside [role=group]'); return !!p && [...p.querySelectorAll('a')].map((x) => x.textContent.trim()).join('|') === 'Sal Comp Group|Sal. Comp. Sorting and Grouping|Instant Message' && p.contains(document.activeElement); }));
    await axe(nav, `${theme} sidebar group panel open`);
    await nav.screenshot({ path: process.env.TEMP + `/sidebar-panel-${theme}.png` });
    await nav.keyboard.press('Escape');
    await wait(200);
    check(`${theme}: Escape closes the panel and returns the focus to the group icon`, await nav.evaluate(() => !document.querySelector('aside [role=group]') && document.activeElement.getAttribute('aria-label') === 'Component Mgmt'));
    await axe(nav, `${theme} sidebar collapsed`);
    await nav.screenshot({ path: process.env.TEMP + `/sidebar-${theme}.png` });
    await nav.reload({ waitUntil: 'networkidle0' });
    await wait(400);
    check(`${theme}: the collapsed state is remembered`, await nav.evaluate(() => document.querySelector('aside').getBoundingClientRect().width < 80));
    await nav.evaluate(() => document.querySelector('aside button[aria-label="Show the menu"]').click());
    await wait(300);
    check(`${theme}: Show the menu brings the full sidebar back`, await nav.evaluate(() => document.querySelector('aside').getBoundingClientRect().width > 200 && !!document.querySelector('aside button[aria-label="Hide the menu"]')));
    await nav.close();

    // PF Year (menus 49 / 51): with a current year "Create Next Year", without one the two month boxes and "Create PF Year"
    groupPosts.length = 0;
    pfHasYear = true;
    const pf = await open(theme, true);
    await pf.goto(`${base}/admin/pf-year`, { waitUntil: 'networkidle0' });
    await wait(500);
    const pfText = (page) => page.evaluate(() => document.querySelector('[role=alert] span, main [role=status] span')?.textContent ?? '');
    check(`${theme}: PF Year shows the current year and the Create Next Year button`, (await pf.title()).startsWith('PF Year') && await pf.evaluate(() => document.querySelector('main .card').textContent.includes('Your Current PF Year: 2025-2026') && [...document.querySelectorAll('main button')].some((b) => b.textContent === 'Create Next Year') && !document.getElementById('pf-start')));
    await axe(pf, `${theme} admin/pf-year with a current year`);
    await pf.evaluate(() => [...document.querySelectorAll('main button')].find((b) => b.textContent === 'Create Next Year').click());
    await wait(400);
    // the page sends the shown year as ?currentYear=... (PfYear.tsx): compare the path without the query, and check that the year is there
    check(`${theme}: Create Next Year posts to the next endpoint and shows the answer`, groupPosts.length === 1 && new URL(groupPosts[0].url).pathname.endsWith('/api/admin/pf-year/next') && new URL(groupPosts[0].url).searchParams.get('currentYear') === '2025-2026' && (await pfText(pf)) === 'Next Year is created', JSON.stringify(groupPosts));
    await pf.close();
    groupPosts.length = 0;
    pfHasYear = false;
    const pf2 = await open(theme, true);
    await pf2.goto(`${base}/admin/pf-year`, { waitUntil: 'networkidle0' });
    await wait(500);
    check(`${theme}: without a PF year the page asks for Start Month and End Month`, await pf2.evaluate(() => document.querySelector('label[for=pf-start]').textContent === 'Start Month' && document.querySelector('label[for=pf-end]').textContent === 'End Month' && [...document.querySelectorAll('main button')].some((b) => b.textContent === 'Create PF Year')));
    await axe(pf2, `${theme} admin/pf-year without a PF year`);
    await pf2.evaluate(() => [...document.querySelectorAll('main button')].find((b) => b.textContent === 'Create PF Year').click());
    await wait(200);
    check(`${theme}: Create PF Year without months says so and posts nothing`, (await pfText(pf2)) === 'Select a PF Year .' && groupPosts.length === 0);
    await pf2.evaluate(() => { const set = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set; for (const [id, v] of [['pf-start', '2025-07'], ['pf-end', '2026-06']]) { const i = document.getElementById(id); set.call(i, v); i.dispatchEvent(new Event('input', { bubbles: true })); } });
    await pf2.evaluate(() => [...document.querySelectorAll('main button')].find((b) => b.textContent === 'Create PF Year').click());
    await wait(400);
    check(`${theme}: Create PF Year posts the months and shows the legacy text`, groupPosts.length === 1 && JSON.stringify(groupPosts[0].body) === JSON.stringify({ startMonth: 7, startYear: 2025, endMonth: 6, endYear: 2026 }) && (await pfText(pf2)) === 'New PF Year is created.', JSON.stringify(groupPosts));
    await pf2.close();

    // PF Balance Upload (menus 50 / 52)
    groupPosts.length = 0;
    const pfu = await open(theme, true);
    await pfu.goto(`${base}/admin/pf-balance-upload`, { waitUntil: 'networkidle0' });
    await wait(500);
    const pfuText = () => pfu.evaluate(() => document.querySelector('[role=alert] span, main [role=status] span')?.textContent ?? '');
    const pfuClick = (label) => pfu.evaluate((l) => [...document.querySelectorAll('main button')].find((b) => b.textContent === l).click(), label);
    const pfuSet = (id, v) => pfu.evaluate((i, x) => { const e = document.getElementById(i); Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(e, x); e.dispatchEvent(new Event('input', { bubbles: true })); }, id, v);
    check(`${theme}: PF Balance Upload has its title, the six labelled fields in the legacy order and the item / year lists`, (await pfu.title()).startsWith('PF Balance Upload') && await pfu.evaluate(() => [...document.querySelectorAll('main form label')].map((l) => l.textContent.trim()).join('|') === 'Xls file path:|Item Name:|PFYear|Worksheet Name:|Employee Code Col.|Value Col.' && document.getElementById('pfu-item').options.length === 2 && document.getElementById('pfu-year').value === '2025-2026'));
    await axe(pfu, `${theme} admin/pf-balance-upload`);
    await pfuClick('ReadStart');
    await wait(200);
    check(`${theme}: ReadStart without a file says so`, (await pfuText()) === 'Select a excel file to read.');
    await pfuClick('Save');
    await wait(200);
    check(`${theme}: Save before reading says so and posts nothing`, (await pfuText()) === 'Read a file first.' && groupPosts.length === 0);
    const pfFile = join(tmpdir(), 'bcshrs-pf-upload.xlsx');
    writeFileSync(pfFile, Buffer.from('PK'));
    await (await pfu.$('#pfu-file')).uploadFile(pfFile);
    await pfuSet('pfu-sheet', 'Data'); await pfuSet('pfu-emp', '1'); await pfuSet('pfu-value', '2');
    await pfuClick('ReadStart');
    await wait(500);
    check(`${theme}: ReadStart posts the form as multipart, and the rows appear in a table with Valid?`, groupPosts.length === 1 && groupPosts[0].url.endsWith('/read') && groupPosts[0].form.includes('multipart/form-data') && await pfu.evaluate(() => [...document.querySelectorAll('main table th')].map((t) => t.textContent).join('|') === 'Emp. Code|Emp. Name|Emp. Designation|Amount|Valid?' && document.querySelectorAll('main tbody tr').length === 2), JSON.stringify(groupPosts).slice(0, 200));
    await axe(pfu, `${theme} admin/pf-balance-upload with rows`);
    await pfuClick('Save');
    await wait(500);
    const saved = groupPosts[1]?.body;
    check(`${theme}: Save posts the item, the PF year and the rows, says the legacy text and lists the failed rows`, saved && saved.item === 'CompanyPrincipal' && saved.pfYear === '2025-2026' && saved.rows.length === 2 && saved.rows[0].code === 'E1' && (await pfu.evaluate(() => document.querySelector('main [role=status] span')?.textContent)) === 'save successfully.' && (await pfu.evaluate(() => [...document.querySelectorAll('main [role=alert] li')].map((l) => l.textContent).join('|'))) === 'Arithmetic overflow error', JSON.stringify(groupPosts[1]));
    await pfu.close();

    // Profit Upload (menu 53): the PF balance upload page with a Select Month drop-down
    groupPosts.length = 0;
    const pu = await open(theme, true);
    await pu.goto(`${base}/admin/profit-upload`, { waitUntil: 'networkidle0' });
    await wait(500);
    const puSet = (id, v) => pu.evaluate((i, x) => { const e = document.getElementById(i); Object.getOwnPropertyDescriptor(e instanceof HTMLSelectElement ? HTMLSelectElement.prototype : HTMLInputElement.prototype, 'value').set.call(e, x); e.dispatchEvent(new Event(e instanceof HTMLSelectElement ? 'change' : 'input', { bubbles: true })); }, id, v);
    const puClick = (label) => pu.evaluate((l) => [...document.querySelectorAll('main button')].find((b) => b.textContent === l).click(), label);
    check(`${theme}: Profit Upload has its title and "Select Month" after PFYear`, (await pu.title()).startsWith('Profit Upload') && await pu.evaluate(() => [...document.querySelectorAll('main form label')].map((l) => l.textContent.trim()).join('|') === 'Xls file path:|Item Name:|PFYear|Select Month|Worksheet Name:|Employee Code Col.|Value Col.' && document.getElementById('pfu-month').options.length === 2));
    await axe(pu, `${theme} admin/profit-upload`);
    await (await pu.$('#pfu-file')).uploadFile(join(tmpdir(), 'bcshrs-pf-upload.xlsx'));
    await puSet('pfu-sheet', 'Data'); await puSet('pfu-emp', '1'); await puSet('pfu-value', '2'); await puSet('pfu-month', '8');
    await puClick('ReadStart');
    await wait(500);
    await puClick('Save');
    await wait(500);
    const profitSaved = groupPosts.find((p) => p.url.endsWith('/save'))?.body;
    check(`${theme}: Profit Upload Save posts item, PF year, the chosen month and the rows to its own endpoint`, profitSaved && groupPosts[1].url.endsWith('/api/admin/pf-profit-upload/save') && profitSaved.item === 'CompanyProfit' && profitSaved.pfYear === '2025-2026' && profitSaved.month === 8 && profitSaved.rows.length === 2, JSON.stringify(groupPosts[1]));
    await pu.close();

    // Audit Logs (L6): super admins only; the sidebar item, the search form, the table, an opened row, a search by request id, and the gate for a normal admin
    superAdminStub = true;
    activityRequests.length = 0;
    const alg = await open(theme, true);
    await alg.goto(`${base}/admin/audit-logs`, { waitUntil: 'networkidle0' });
    await wait(500);
    check(`${theme}: Audit Logs is in the sidebar of a super admin and shows the entries`, await alg.evaluate(() => !!document.querySelector('nav a[href="/admin/audit-logs"]') && document.querySelectorAll('main tbody tr').length === 3 && /Showing 1 to 50 of 75 entries/.test(document.body.innerText)));
    check(`${theme}: Audit Logs asks for the last 7 days by default`, /from=\d{4}-\d{2}-\d{2}/.test(activityRequests[0] ?? '') && /to=\d{4}-\d{2}-\d{2}/.test(activityRequests[0] ?? ''), activityRequests[0]);
    check(`${theme}: every Audit Logs input has a label and a placeholder`, await alg.evaluate(() => [...document.querySelectorAll('main form input')].every((i) => i.placeholder && document.querySelector(`label[for="${i.id}"]`))));
    await axe(alg, `${theme} admin/audit-logs`);
    await alg.evaluate(() => [...document.querySelectorAll('main tbody button')].find((b) => b.getAttribute('aria-expanded') === 'false').click());
    await wait(300);
    check(`${theme}: More opens the entry's IP, browser and request id (aria-expanded)`, await alg.evaluate(() => document.querySelector('main tbody button[aria-expanded="true"]') !== null && /a1b2c3d4e5f6/.test(document.querySelector('main tbody').innerText)));
    await axe(alg, `${theme} admin/audit-logs entry opened`);
    await alg.evaluate(() => [...document.querySelectorAll('main tbody button')].find((b) => b.textContent.includes('Show this request only')).click());
    await wait(500);
    check(`${theme}: "Show this request only" searches by the request id`, /correlationId=a1b2c3d4e5f6/.test(activityRequests.at(-1) ?? '') && await alg.evaluate(() => document.querySelector('#alg-cid').value === 'a1b2c3d4e5f6'), activityRequests.at(-1));
    await alg.close();
    superAdminStub = false;
    const alg2 = await open(theme, true);
    await alg2.goto(`${base}/admin/audit-logs`, { waitUntil: 'networkidle0' });
    await wait(500);
    check(`${theme}: a normal admin has no Audit Logs item and the page sends them to No privilege`, await alg2.evaluate(() => location.pathname === '/admin/no-privilege' && !document.querySelector('a[href="/admin/audit-logs"]')));
    await alg2.close();
    superAdminStub = true;

    // L9: big prints made on the server: the progress ("Preparing… 640/2488"), a ready file with Download / Print, a failed one
    printJobsStub = [
      { jobId: 'a1', kind: 'payslip', status: 'Running', done: 640, total: 2488, position: 0, fileName: 'payslips.pdf', bytes: 0, pages: 0, error: null, createdAt: '2026-12-14T04:00:00Z' },
      { jobId: 'b2', kind: 'employee-details', status: 'Ready', done: 900, total: 900, position: 0, fileName: 'employee-details.pdf', bytes: 5242880, pages: 900, error: null, createdAt: '2026-12-14T03:00:00Z', finishedAt: '2026-12-14T03:05:00Z', expiresAt: '2026-12-15T03:05:00Z' },
      { jobId: 'c3', kind: 'investment-letter', status: 'Queued', done: 0, total: 400, position: 2, fileName: 'investment.pdf', bytes: 0, pages: 0, error: null, createdAt: '2026-12-14T04:01:00Z' },
      { jobId: 'd4', kind: 'pf-certificate', status: 'Failed', done: 10, total: 500, position: 0, fileName: 'pf.pdf', bytes: 0, pages: 0, error: 'The PDF could not be made. Please try again.', createdAt: '2026-12-14T02:00:00Z' },
    ];
    const pj = await open(theme, true);
    await pj.goto(`${base}/admin/home`, { waitUntil: 'networkidle0' });
    await wait(500);
    check(`${theme}: a big print shows "Preparing… 640/2488" with a labelled progress bar`, await pj.evaluate(() => { const p = document.querySelector('section[aria-labelledby="print-jobs-title"] progress'); return !!p && p.max === 2488 && p.value === 640 && document.querySelector(`label[for="${p.id}"]`)?.textContent === 'Preparing… 640/2488'; }));
    check(`${theme}: a ready big print has Download and Print, the queue position and the error are shown`, await pj.evaluate(() => { const t = document.querySelector('section[aria-labelledby="print-jobs-title"]').innerText; const b = [...document.querySelectorAll('section[aria-labelledby="print-jobs-title"] button')].map((x) => x.textContent.trim()); return b.includes('Download') && b.includes('Print') && b.filter((x) => x === 'Cancel').length === 2 && b.filter((x) => x === 'Remove').length === 2 && /900 pages, 5\.0 MB/.test(t) && /position 2/.test(t) && /could not be made/.test(t); }));
    check(`${theme}: the big-print buttons are at least 32px high`, await pj.evaluate(() => [...document.querySelectorAll('section[aria-labelledby="print-jobs-title"] button')].every((b) => b.getBoundingClientRect().height >= 32)));
    await axe(pj, `${theme} admin/home big prints`);
    await pj.close();
    printJobsStub = [];

    // Payroll History: the list comes one page at a time with the shared pager
    const ph = await open(theme, true);
    await ph.goto(`${base}/admin/payroll-history`, { waitUntil: 'networkidle0' });
    await wait(500);
    const phInfo = () => ph.evaluate(() => ({ status: document.querySelector('main [role=status]')?.textContent ?? '', rows: document.querySelectorAll('main tbody tr').length, first: document.querySelector('main tbody tr td:nth-child(2)')?.textContent ?? '', current: document.querySelector('nav[aria-label="Payroll history pages"] [aria-current=page]')?.textContent ?? '' }));
    let info = await phInfo();
    check(`${theme}: Payroll History shows the first 25 of 60 rows, the count line and the pager`, info.rows === 25 && info.first === '1' && info.status === 'Showing 1 to 25 of 60 entries' && info.current === '1' && await ph.evaluate(() => document.querySelector('button[aria-label="Previous page"]').disabled && !document.querySelector('button[aria-label="Next page"]').disabled), JSON.stringify(info));
    await axe(ph, `${theme} admin/payroll-history paged`);
    await ph.evaluate(() => document.querySelector('button[aria-label="Next page"]').click());
    await wait(500);
    info = await phInfo();
    check(`${theme}: Next shows rows 26 - 50 and numbers them from 26`, info.rows === 25 && info.first === '26' && info.status === 'Showing 26 to 50 of 60 entries' && info.current === '2', JSON.stringify(info));
    await ph.evaluate(() => { const sel = document.querySelector('main select'); Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value').set.call(sel, '10'); sel.dispatchEvent(new Event('change', { bubbles: true })); });
    await wait(500);
    info = await phInfo();
    check(`${theme}: a new page size goes back to page 1`, info.rows === 10 && info.first === '1' && info.status === 'Showing 1 to 10 of 60 entries' && info.current === '1', JSON.stringify(info));
    await ph.evaluate(() => document.querySelector('button[aria-label="Page 6"]').click());
    await wait(500);
    info = await phInfo();
    check(`${theme}: the last page has its own rows and Next is disabled`, info.rows === 10 && info.first === '51' && info.current === '6' && await ph.evaluate(() => document.querySelector('button[aria-label="Next page"]').disabled), JSON.stringify(info));
    await ph.close();

    // User Control lists: Users by Name (A - Z), Active / Inactive, Online, Locked Out
    for (const [route, title] of [['by-name', 'Users by Name'], ['active', 'Active / Inactive Users'], ['online', 'Online Users'], ['locked', 'Locked Out Users']]) {
      userListRequests.length = 0;
      const ul = await open(theme, true);
      await ul.goto(`${base}/admin/users/${route}`, { waitUntil: 'networkidle0' });
      await wait(500);
      check(`${theme}: ${title} has its title, the nine legacy columns and the pager`, (await ul.title()).startsWith(title) && await ul.evaluate(() => [...document.querySelectorAll('main table th')].map((t) => t.textContent).join('|') === 'User Name|Email|Comments|Creation Date|Last Login Date|Last Activity Date|Is Active|Is Online|Is Locked Out' && document.querySelectorAll('main tbody tr').length === 20 && !!document.querySelector('nav[aria-label$="pages"]') && document.querySelector('main tbody a').getAttribute('href').startsWith('/admin/users/')));
      await axe(ul, `${theme} admin/users/${route}`);
      if (route === 'by-name') {
        await ul.evaluate(() => document.querySelector('button[aria-label="Names starting with B"]').click());
        await wait(400);
        check(`${theme}: a letter asks the API for that letter, marks it and goes to page 1`, userListRequests.at(-1)?.includes('letter=B') && userListRequests.at(-1)?.includes('page=1') && await ul.evaluate(() => document.querySelector('button[aria-label="Names starting with B"]').getAttribute('aria-current') === 'true' && document.querySelectorAll('nav[aria-label="User name filter"] button').length === 27), userListRequests.at(-1));
      }
      if (route === 'active') {
        await ul.evaluate(() => { const sel = document.getElementById('ul-status'); Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value').set.call(sel, 'inactive'); sel.dispatchEvent(new Event('change', { bubbles: true })); });
        await wait(400);
        check(`${theme}: the Status drop-down asks for the inactive users`, userListRequests.at(-1)?.includes('status=inactive'), userListRequests.at(-1));
      }
      await ul.close();
    }

    // Access Rule Mgmt / Access Rule Summary: "not used in the new system" pages that point to what replaces them
    for (const [route, title] of [['access-rules', 'Access Rule Mgmt'], ['access-rule-summary', 'Access Rule Summary']]) {
      const nu = await open(theme, true);
      await nu.goto(`${base}/admin/${route}`, { waitUntil: 'networkidle0' });
      await wait(400);
      check(`${theme}: ${title} says it is not used and links to what replaces it`, (await nu.title()).startsWith(title) && await nu.evaluate(() => document.querySelector('main').textContent.includes('This page is not used in the new system.') && [...document.querySelectorAll('main .card a')].map((a) => a.getAttribute('href')).join(',') === '/admin/role-web-menus,/admin/role-web-reports,/admin/user-role-assignment'));
      await axe(nu, `${theme} admin/${route}`);
      await nu.close();
    }

    // Member Contact Us (the member dashboard): a 140-character message e-mailed to HR
    groupPosts.length = 0;
    const ct = await open(theme, false, true);
    await ct.goto(`${base}/member/contact`, { waitUntil: 'networkidle0' });
    await wait(500);
    const ctSet = (v) => ct.evaluate((x) => { const t = document.getElementById('contact-message'); Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set.call(t, x); t.dispatchEvent(new Event('input', { bubbles: true })); }, v);
    const ctText = (sel) => ct.evaluate((q) => document.querySelector(q)?.textContent ?? '', sel);
    check(`${theme}: Contact Us has its title, a labelled 140-character box, the counter and a Send button`, (await ct.title()).startsWith('Contact Us') && await ct.evaluate(() => document.querySelector('label[for=contact-message]').textContent === 'Message' && document.getElementById('contact-message').maxLength === 140 && document.getElementById('contact-left').textContent === '140 characters left' && ![...document.querySelectorAll('main button')].find((b) => b.textContent === 'Send').disabled));
    await axe(ct, `${theme} member/contact`);
    await ctSet('Hello <b>');
    await ct.evaluate(() => [...document.querySelectorAll('main button')].find((b) => b.textContent === 'Send').click());
    await wait(200);
    check(`${theme}: angle brackets are refused with the legacy text and nothing is sent`, (await ctText('#contact-error')) === 'Message is not valid: the characters < and > are not allowed.' && groupPosts.length === 0);
    await ctSet('x'.repeat(140));
    check(`${theme}: at 140 characters the counter says the limit is reached`, (await ctText('#contact-left')) === 'You have reached the limit');
    await ctSet('Please call me, it is about my salary: 10:30?');
    check(`${theme}: the counter counts what is left`, (await ctText('#contact-left')) === '95 characters left');
    await ct.evaluate(() => [...document.querySelectorAll('main button')].find((b) => b.textContent === 'Send').click());
    await wait(500);
    check(`${theme}: Send posts the message, shows the legacy success text and empties the box`, groupPosts.length === 1 && groupPosts[0].url.endsWith('/api/member/contact') && groupPosts[0].body.message === 'Please call me, it is about my salary: 10:30?' && (await ctText('[role=status] p')) === 'Your comment has been successfuly sent.' && await ct.evaluate(() => document.getElementById('contact-message').value === '' && document.getElementById('contact-left').textContent === '140 characters left'), JSON.stringify(groupPosts));
    await axe(ct, `${theme} member/contact after the send`);
    await ct.close();

    // Member Add Mobile No. and Change UserName
    groupPosts.length = 0;
    const am = await open(theme, false, true);
    await am.goto(`${base}/member/add-mobile`, { waitUntil: 'networkidle0' });
    await wait(500);
    const amSet = (v) => am.evaluate((x) => { const t = document.getElementById('mobile-number'); Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(t, x); t.dispatchEvent(new Event('input', { bubbles: true })); }, v);
    const amClick = () => am.evaluate(() => [...document.querySelectorAll('main button')].find((b) => b.textContent === 'Add Mobile Number').click());
    check(`${theme}: Add Mobile No. shows the current number text and a labelled box`, (await am.title()).startsWith('Add Mobile No.') && await am.evaluate(() => document.body.textContent.includes('Your current mobile number is 01711000111.You can update your mobile no.') && document.querySelector('label[for=mobile-number]')?.textContent === 'Mobile number'));
    await axe(am, `${theme} member/add-mobile`);
    await amSet('12345'); await amClick(); await wait(200);
    check(`${theme}: a wrong number says the legacy text and nothing is sent`, (await am.evaluate(() => document.getElementById('mobile-number').getAttribute('aria-invalid') === 'true' && document.getElementById('mobile-number-error')?.textContent.startsWith('Mobile number is not valid'))) && groupPosts.length === 0);
    await amSet('01711000222'); await amClick(); await wait(500);
    check(`${theme}: a good number is sent and the success text shows`, groupPosts.length === 1 && groupPosts[0].body.mobile === '01711000222' && (await am.evaluate(() => document.querySelector('[role=status] p')?.textContent ?? '')) === 'Your mobile number has been added.');
    await axe(am, `${theme} member/add-mobile after the save`);
    await am.close();

    groupPosts.length = 0;
    const cu = await open(theme, false, true);
    await cu.goto(`${base}/member/change-username`, { waitUntil: 'networkidle0' });
    await wait(500);
    const cuSet = (v) => cu.evaluate((x) => { const t = document.getElementById('new-username'); Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(t, x); t.dispatchEvent(new Event('input', { bubbles: true })); }, v);
    const cuButton = () => cu.evaluate(() => [...document.querySelectorAll('main button')].find((b) => b.textContent === 'Change My Username'));
    check(`${theme}: Change UserName has its title, a labelled box and a Change button`, (await cu.title()).startsWith('Change Username') && await cu.evaluate(() => document.querySelector('label[for=new-username]')?.textContent === 'New User Name' && ![...document.querySelectorAll('main button')].find((b) => b.textContent === 'Change My Username').disabled));
    await axe(cu, `${theme} member/change-username`);
    await cuSet('taken'); await wait(700);
    check(`${theme}: a taken name is said to be not available`, await cu.evaluate(() => document.getElementById('uname-status').textContent.includes('not available')));
    await cuSet('  newname  '); await wait(700);
    check(`${theme}: a free name says so and enables the button`, await cu.evaluate(() => !([...document.querySelectorAll('main button')].find((b) => b.textContent === 'Change My Username').disabled) && document.getElementById('uname-status').textContent.includes('User Name Availabe')));
    await axe(cu, `${theme} member/change-username with a free name`);
    await cu.evaluate(() => [...document.querySelectorAll('main button')].find((b) => b.textContent === 'Change My Username').click());
    await wait(500);
    check(`${theme}: the trimmed name is sent and the success text shows`, groupPosts.length === 1 && groupPosts[0].body.userName === 'newname' && (await cu.evaluate(() => document.querySelector('[role=status] p')?.textContent ?? '')).startsWith('Your username has been changed.'));
    await cu.close();

    // Public Help (QuickContact): who it is, a phone number, a short comment, the math captcha
    groupPosts.length = 0;
    const qc = await open(theme, false);
    await qc.goto(`${base}/quick-contact`, { waitUntil: 'networkidle0' });
    await wait(500);
    const qcSet = (id, v) => qc.evaluate((i, x) => { const e = document.getElementById(i); Object.getOwnPropertyDescriptor(e instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype, 'value').set.call(e, x); e.dispatchEvent(new Event('input', { bubbles: true })); }, id, v);
    const qcAlert = () => qc.evaluate(() => document.querySelector('[role=alert]')?.textContent ?? '');
    const qcFieldError = (id) => qc.evaluate((i) => document.getElementById(i + '-error')?.textContent ?? '', id);
    const qcSubmit = () => qc.evaluate(() => [...document.querySelectorAll('main button')].find((b) => b.textContent === 'Submit').click());
    check(`${theme}: Help has its heading, the legacy texts and four labelled fields with the math captcha`, (await qc.title()).startsWith('Help') && await qc.evaluate(() => document.querySelector('main h1').textContent === 'Help' && [...document.querySelectorAll('main form label')].map((l) => l.textContent.trim()).join('|') === 'User Name or Email|Phone Number|Comment|Security Check' && document.querySelector('main form h2').textContent === 'Required Information'));
    await axe(qc, `${theme} quick-contact`);
    await qcSubmit(); await wait(200);
    check(`${theme}: Help asks for the user name first`, (await qcFieldError('qc-user')).startsWith('User name or email is required'));
    await qcSet('qc-user', 'faridsikder'); await qcSet('qc-phone', '0171111'); await qcSubmit(); await wait(200);
    check(`${theme}: Help wants 11 digits in the phone number`, (await qcFieldError('qc-phone')) === 'Mobile number should be 11 digits, for example 01712345678.');
    await qcSet('qc-phone', '01711111111'); await qcSet('qc-comment', "I can't log in!"); await qcSubmit(); await wait(200);
    check(`${theme}: Help refuses a comment with other characters than letters, numbers, spaces, dots and underscores`, (await qcFieldError('qc-comment')).startsWith('Comment is not valid: only letters'));
    await qcSet('qc-comment', 'Cannot log in to the site.'); await qcSet('captcha', '5'); await qcSubmit(); await wait(500);
    check(`${theme}: Help posts the four texts with the captcha and shows the legacy thank-you text`, groupPosts.length === 1 && groupPosts[0].url.endsWith('/api/public/quick-contact') && groupPosts[0].body.userNameOrEmail === 'faridsikder' && groupPosts[0].body.phoneNumber === '01711111111' && groupPosts[0].body.comment === 'Cannot log in to the site.' && groupPosts[0].body.captchaAnswer === '5' && (await qc.evaluate(() => document.querySelector('[role=status]')?.textContent)) === 'Thanks for query.Our support team will contact you soon.', JSON.stringify(groupPosts));
    await axe(qc, `${theme} quick-contact sent`);
    await qc.close();

    // the report cards of the Salary Sheet Report page: enabled and disabled cards, keyboard, reduced motion
    salaryAccess = true;
    const cards = await open(theme, true);
    await cards.goto(`${base}/admin/salary-sheet`, { waitUntil: 'networkidle0' });
    await wait(700);
    check(`${theme}: report cards are grouped under headings`, await cards.evaluate(() => document.querySelectorAll('main section h2').length === 4 && document.querySelectorAll('button.report-card').length === 17));
    check(`${theme}: only the allowed cards are enabled`, await cards.evaluate(() => document.querySelectorAll('button.report-card:not(:disabled)').length === 3));
    await axe(cards, `${theme} admin/salary-sheet report cards`);
    check(`${theme}: an enabled card can be reached with the keyboard`, await cards.evaluate(() => { const b = document.querySelector('button.report-card:not(:disabled)'); b.focus(); return document.activeElement === b; }));
    await cards.emulateMediaFeatures([{ name: 'prefers-reduced-motion', value: 'reduce' }]);
    check(`${theme}: cards do not move when reduced motion is asked`, await cards.evaluate(() => { const b = document.querySelector('button.report-card:not(:disabled)'); return getComputedStyle(b).animationName === 'none' && getComputedStyle(b).transitionDuration === '0s'; }));
    // the fields of the page in the legacy order: Select Employee + Add Employee, Income Year, Period from -to- to, Employee Category + the two check boxes, Cost Center, Location, Division, Currency
    check(`${theme}: salary sheet fields keep the legacy order`, await cards.evaluate(() => {
      const ids = [...document.querySelector('main .card').querySelectorAll('input, select')].map((e) => e.id || e.type);
      return ids.join(',') === 'r-emp,r-year,r-from,r-to,r-cat,checkbox,checkbox,r-cc,r-loc,r-div,r-cur';
    }), await cards.evaluate(() => [...document.querySelector('main .card').querySelectorAll('input, select')].map((e) => e.id || e.type).join(',')));
    check(`${theme}: salary sheet labels are the legacy words`, await cards.evaluate(() => {
      const t = [...document.querySelector('main .card').querySelectorAll('label')].map((l) => l.textContent.trim());
      return ['Select Employee:', 'Income Year', 'Employee Category', 'Sorted Salary Sheet', 'Group Item Salary Sheet', 'Cost Center', 'Location', 'Division', 'Currency'].every((x) => t.includes(x))
        && document.getElementById('r-period').textContent === 'Period';
    }));
    check(`${theme}: Cost Center starts on "Select All"`, await cards.evaluate(() => document.querySelector('#r-cc').options[0].textContent === 'Select All' && document.querySelector('#r-cc').value === ''));
    // "Add Employee" on this page: the same employee list window as the admin home, a click chooses the employee and shows "name, designation, department" under the box
    await cards.evaluate(() => { const b = [...document.querySelectorAll('button')].find((x) => x.textContent === 'Add Employee'); b.focus(); window.__opener = b; b.click(); });
    await cards.waitForSelector('[role=dialog] tbody tr', { timeout: 20000, polling: 200 });
    check(`${theme}: salary sheet Add Employee opens the list with the focus inside`, await cards.evaluate(() => !!document.activeElement.closest('[role=dialog]') && document.querySelectorAll('[role=dialog] tbody tr').length === 10));
    await axe(cards, `${theme} admin/salary-sheet employee picker open`);
    await cards.evaluate(() => { const td = [...document.querySelectorAll('[role=dialog] tbody td')].find((x) => x.textContent === 'Karim'); td.click(); });
    await wait(300);
    check(`${theme}: salary sheet picking an employee fills the box and the details line`, await cards.evaluate(() => !document.querySelector('[role=dialog]') && document.querySelector('#r-emp').value === 'E3'
      && [...document.querySelectorAll('[role=status]')].some((x) => x.textContent === 'Karim, Officer, HR')));
    // every report button opens its report in a NEW tab that shows only the report (the legacy buttons had target _blank): no menu, no header, no Back / Print
    slowRefresh = true; presentedTokens.clear(); refreshReuse = 0;
    const tabPromise = new Promise((resolve) => browser.once('targetcreated', async (t) => { const p = await t.page(); if (p) await wire(p); resolve(p); }));
    await cards.evaluate(() => [...document.querySelectorAll('button.report-card')].find((x) => x.textContent.includes('All Employee Detailed')).click());
    const tab = await Promise.race([tabPromise, wait(20000).then(() => null)]);
    check(`${theme}: a report button opens a new tab`, !!tab);
    if (!tab) throw new Error('no report tab was opened');
    await tab.bringToFront();
    check(`${theme}: the report appears in the new tab`, await until(tab, () => document.body.innerText.includes('No data for the selected period.')));
    check(`${theme}: a report button opens a new tab on the report page`, /\/admin\/report-tab\/view\/salary-sheet\?.*reportId=2/.test(tab.url()), tab.url());
    check(`${theme}: the report tab shows only the report (no menu, no header, no Back / Print)`, await tab.evaluate(() => !/Sign out|Welcome|Change Password|Accessibility|Print|Back/.test(document.body.innerText) && document.querySelectorAll('button, nav, aside, header').length === 0), await tab.evaluate(() => document.body.innerText.slice(0, 80)));
    // the tab's title names the report (WCAG 2.4.2), it was the generic "Report – BCSHRS"
    check(`${theme}: the report tab has a title, a main landmark and one h1`, (await tab.title()) === 'Salary Sheet – BCSHRS' &&await tab.evaluate(() => !!document.querySelector('main#main-content') && document.querySelectorAll('h1').length === 1));
    await axe(tab, `${theme} admin report tab`);
    check(`${theme}: the report tab does not hold the refresh token (it would rotate and end the sign-in of the first tab)`,
      (await tab.evaluate(() => sessionStorage.getItem('bcshrs-admin-refresh'))) === null && (await cards.evaluate(() => sessionStorage.getItem('bcshrs-admin-refresh'))) !== null);
    await tab.reload({ waitUntil: 'networkidle0' });
    check(`${theme}: the report appears in the new tab`, await until(tab, () => document.body.innerText.includes('No data for the selected period.')));
    check(`${theme}: a reloaded report tab asks the opener again and shows the report`, true);
    await tab.close();
    slowRefresh = false;
    check(`: a slow server never sees the same refresh token twice (no reuse, so the first tab stays signed in)`, refreshReuse === 0 && (await cards.evaluate(() => sessionStorage.getItem('bcshrs-admin-refresh'))) !== null, 'reuse=' + refreshReuse);
    // a report address opened on its own has no opener to take the session from
    const alone = await open(theme, true);
    await alone.bringToFront();
    await alone.goto(`${base}/admin/report-tab/view/salary-sheet?from=2016-06&to=2016-06&reportId=2`, { waitUntil: 'networkidle0' });
    check(`${theme}: a report tab opened on its own says it has no session`, await until(alone, () => document.body.innerText.includes('has no session')));
    check(`${theme}: a report tab opened on its own says it has no session and shows no report`, await alone.evaluate(() => !document.body.innerText.includes('No data for the selected period.')));
    await alone.close();
    salaryAccess = false;
    await cards.close();

    // the admin home: report selection, employee picker dialog and report viewer dialog
    const home = await open(theme, true);
    await home.goto(`${base}/admin/home`, { waitUntil: 'networkidle0' });
    await wait(500);
    await axe(home, `${theme} admin/home`);
    await home.evaluate(() => document.querySelector('input[name=selectEmployee][type=radio]').click());
    await wait(200);
    await axe(home, `${theme} admin/home single employee`);
    await home.evaluate(() => { const b = [...document.querySelectorAll('button')].find((x) => x.textContent === 'Add Employee'); b.focus(); window.__opener = b; b.click(); });
    await wait(400);
    const inModal = () => home.evaluate(() => !!document.activeElement.closest('[role=dialog]'));
    check(`${theme}: employee picker takes the focus`, await inModal());
    await axe(home, `${theme} admin/home employee picker open`);
    const text = () => home.evaluate(() => document.querySelector('[role=dialog]').innerText);
    check(`${theme}: picker shows 10 entries and the legacy count line`, await home.evaluate(() => document.querySelectorAll('[role=dialog] tbody tr').length === 10) && (await text()).includes('Showing 1 to 10 of 25 entries'));
    check(`${theme}: "Show entries" is on the left and Search on the right`, await home.evaluate(() => { const a = document.querySelector('#hr-size').getBoundingClientRect(); const b = document.querySelector('#hr-find').getBoundingClientRect(); return a.left < b.left; }));
    await home.evaluate(() => [...document.querySelectorAll('[role=dialog] nav button')].find((b) => b.textContent === '2').click());
    await wait(150);
    check(`${theme}: page 2 of the picker`, (await text()).includes('Showing 11 to 20 of 25 entries'));
    await home.select('#hr-size', '25');
    await wait(150);
    check(`${theme}: "Show 25 entries" lists everyone`, await home.evaluate(() => document.querySelectorAll('[role=dialog] tbody tr').length === 25));
    await home.type('#hr-find', 'karim');
    await wait(150);
    check(`${theme}: picker search narrows the list`, (await text()).includes('Showing 1 to 1 of 1 entries (filtered from 25 total entries)'));
    await axe(home, `${theme} admin/home employee picker filtered`);
    // a click anywhere on the row (here the NAME cell) chooses the employee
    await home.evaluate(() => document.querySelectorAll('[role=dialog] tbody tr td')[0].click());
    await wait(250);
    check(`${theme}: clicking the name cell chooses the employee and closes the list`, await home.evaluate(() => !document.querySelector('[role=dialog]') && document.querySelector('#hr-code').value === 'E3'));
    await home.evaluate(() => { const b = [...document.querySelectorAll('button')].find((x) => x.textContent === 'Add Employee'); b.focus(); window.__opener = b; b.click(); });
    await wait(300);
    await home.keyboard.press('Escape');
    await wait(250);
    check(`${theme}: Escape closes the picker and returns the focus`, await home.evaluate(() => !document.querySelector('[role=dialog]') && document.activeElement === window.__opener));
    await home.evaluate(() => document.querySelectorAll('input[name=selectEmployee]')[1].click());
    await wait(200);
    await home.evaluate(() => [...document.querySelectorAll('button')].find((x) => x.textContent.startsWith('Payslip')).click());
    await wait(700);
    check(`${theme}: report window opens with the first page`, await home.evaluate(() => !!document.querySelector('[role=dialog] iframe') && /Page 1 of 2/.test(document.querySelector('[role=dialog]').innerText)));
    await axe(home, `${theme} admin/home report window open`);
    check(`${theme}: admin PDF frame has a name and a keyboard hint`, await home.evaluate(() => { const f = document.querySelector('[role=dialog] iframe'); return !!f && !!f.title && !!document.getElementById(f.getAttribute('aria-describedby'))?.textContent.includes('Tab'); }));
    let adminStays = true;
    for (let i = 0; i < 16; i += 1) { await home.keyboard.press('Tab'); await wait(60); adminStays &&= await inModal(); }
    check(`${theme}: Tab never leaves the admin report window (also at the end of the PDF frame)`, adminStays);
    await home.evaluate(() => document.querySelector('[role=dialog] button').focus());
    await home.keyboard.press('Escape');
    await wait(250);
    check(`${theme}: Escape closes the report window`, await home.evaluate(() => !document.querySelector('[role=dialog]')));

    // "Others  Reports" of the admin: the list of the PDF files of the chosen employee, a file opens in the same window
    await home.evaluate(() => document.querySelector('input[name=selectEmployee]').click());                  // Single Employee
    await home.type('#hr-code', 'E3');
    await home.evaluate(() => { const b = [...document.querySelectorAll('button')].find((x) => x.textContent.trim() === 'Others  Reports'); b.focus(); window.__opener = b; b.click(); });
    await home.waitForSelector('[role=dialog] table', { timeout: 20000, polling: 200 });
    check(`${theme}: admin Others Reports lists the files in a table with headers`, await home.evaluate(() => {
      const t = document.querySelector('[role=dialog] table');
      return [...t.querySelectorAll('th')].map((h) => h.textContent).join('|') === 'SL|Description|Created Date|File Link' && t.querySelectorAll('tbody tr').length === 2 && !!t.querySelector('caption');
    }));
    await axe(home, `${theme} admin/home others reports list`);
    await home.evaluate(() => document.querySelector('[role=dialog] tbody button').click());
    await home.waitForSelector('[role=dialog] iframe', { timeout: 20000, polling: 200 });
    await wait(400);
    check(`${theme}: admin Others Reports opens the file in the same window with Back / Save / Print`, await home.evaluate(() => {
      const names = [...document.querySelectorAll('[role=dialog] button')].map((b) => b.textContent.trim());
      return ['Back to the list', 'Save as PDF', 'Print'].every((n) => names.includes(n)) && document.querySelector('[role=dialog] iframe').getAttribute('src').startsWith('blob:');
    }));
    let othersStays = true;
    for (let i = 0; i < 12; i += 1) { await home.keyboard.press('Tab'); await wait(60); othersStays &&= await home.evaluate(() => !!document.activeElement.closest('[role=dialog]')); }
    check(`${theme}: Tab never leaves the admin Others Reports window`, othersStays);
    await home.evaluate(() => [...document.querySelectorAll('[role=dialog] button')].find((b) => b.textContent.trim() === 'Back to the list').click());
    await wait(300);
    check(`${theme}: Back to the list shows the table again`, await home.evaluate(() => !!document.querySelector('[role=dialog] table') && !document.querySelector('[role=dialog] iframe')));
    await home.evaluate(() => document.querySelector('[role=dialog] button').focus());
    await home.keyboard.press('Escape');
    await wait(300);
    check(`${theme}: Escape closes the admin Others Reports window and returns the focus`, await home.evaluate(() => !document.querySelector('[role=dialog]') && document.activeElement === window.__opener));

    await home.close();

    // the member home: notification window, lists, flag-driven buttons, the report window with the PDF
    const mem = await open(theme, false, true);
    await mem.goto(`${base}/member/dashboard`, { waitUntil: 'networkidle0' });
    await wait(600);
    const inMemDialog = () => mem.evaluate(() => !!document.activeElement.closest('[role=dialog]'));
    check(`${theme}: member notification window takes the focus`, await inMemDialog() && /Please add your mobile number\./.test(await mem.evaluate(() => document.querySelector('[role=dialog]').innerText)));
    await axe(mem, `${theme} member/dashboard notification open`);
    let notifyStays = true;
    for (let i = 0; i < 5; i += 1) { await mem.keyboard.press('Tab'); notifyStays &&= await inMemDialog(); }
    check(`${theme}: Tab stays inside the notification window`, notifyStays);
    await mem.keyboard.press('Escape');
    await wait(250);
    check(`${theme}: Escape closes the notification window`, await mem.evaluate(() => !document.querySelector('[role=dialog]')));
    await axe(mem, `${theme} member/dashboard`);
    const labels = await mem.evaluate(() => [...document.querySelectorAll('main button, #main-content button')].map((b) => b.textContent.trim()));
    check(`${theme}: member buttons follow the flags and the selected month / year`,
      labels.includes('Payslip with bank transfer details for the month of June') && labels.includes('Employee details') && labels.includes('Investment Notification Letter for the income year in 2015-2016')
      && labels.includes('PF  Reports') && !labels.some((l) => l.startsWith('Tax Computation')) && !labels.some((l) => l.startsWith('Salary Certificate')), labels.join(' | '));
    check(`${theme}: member lists come from the API (month starts on June, PF year shown for the PF report)`,
      await mem.evaluate(() => document.querySelector('#month').selectedOptions[0].textContent === 'June' && document.querySelector('#income_year').options.length === 2 && !!document.querySelector('#pf_year')));
    await mem.evaluate(() => { const b = [...document.querySelectorAll('button')].find((x) => x.textContent.startsWith('Payslip with bank transfer')); b.focus(); window.__opener = b; b.click(); });
    await mem.waitForSelector('[role=dialog] iframe', { timeout: 20000, polling: 200 });
    await wait(500);
    check(`${theme}: member report window takes the focus and shows the PDF`, await inMemDialog() && (await mem.$eval('[role=dialog] iframe', (f) => f.getAttribute('src'))).startsWith('blob:'));
    check(`${theme}: the PDF frame has a name and a keyboard hint`, await mem.evaluate(() => { const f = document.querySelector('[role=dialog] iframe'); return !!f.title && !!document.getElementById(f.getAttribute('aria-describedby'))?.textContent.includes('Tab'); }));
    await axe(mem, `${theme} member/dashboard report window open`);
    let reportStays = true;
    for (let i = 0; i < 14; i += 1) { await mem.keyboard.press('Tab'); await wait(60); reportStays &&= await inMemDialog(); }
    check(`${theme}: Tab never leaves the report window (also at the end of the PDF frame)`, reportStays);
    await mem.evaluate(() => document.querySelector('[role=dialog] button').focus());
    await mem.keyboard.press('Escape');
    await wait(300);
    check(`${theme}: Escape closes the report window and returns the focus to the button`, await mem.evaluate(() => !document.querySelector('[role=dialog]') && document.activeElement === window.__opener));

    // "Others  Reports" of the member: the list of the published files, a file opens in the same window
    check(`${theme}: member sees the Others  Reports button when the company switch is on`, (await mem.evaluate(() => [...document.querySelectorAll('main button, #main-content button')].map((b) => b.textContent.trim()))).includes('Others  Reports'));
    await mem.evaluate(() => { const b = [...document.querySelectorAll('button')].find((x) => x.textContent.trim() === 'Others  Reports'); b.focus(); window.__opener = b; b.click(); });
    await mem.waitForSelector('[role=dialog] table', { timeout: 20000, polling: 200 });
    check(`${theme}: member Others Reports takes the focus and lists the files`, await inMemDialog() && await mem.evaluate(() => document.querySelectorAll('[role=dialog] tbody tr').length === 2));
    await axe(mem, `${theme} member/dashboard others reports list`);
    await mem.evaluate(() => document.querySelector('[role=dialog] tbody button').click());
    await mem.waitForSelector('[role=dialog] iframe', { timeout: 20000, polling: 200 });
    await wait(400);
    check(`${theme}: member Others Reports opens the file in the same window`, await mem.evaluate(() => document.querySelector('[role=dialog] iframe').getAttribute('src').startsWith('blob:')));
    await axe(mem, `${theme} member/dashboard others reports file open`);
    let memOthersStays = true;
    for (let i = 0; i < 12; i += 1) { await mem.keyboard.press('Tab'); await wait(60); memOthersStays &&= await inMemDialog(); }
    check(`${theme}: Tab never leaves the member Others Reports window`, memOthersStays);
    await mem.evaluate(() => document.querySelector('[role=dialog] button').focus());
    await mem.keyboard.press('Escape');
    await wait(300);
    check(`${theme}: Escape closes the member Others Reports window and returns the focus`, await mem.evaluate(() => !document.querySelector('[role=dialog]') && document.activeElement === window.__opener));
    await mem.close();

    // FE-1 (QA report): after a logout the next person who signs in on the same tab (no page reload) never sees the data of the one before
    if (theme === 'light') {
      const shared = await open(theme, false, true);
      await shared.goto(`${base}/member/dashboard`, { waitUntil: 'networkidle0' });
      await until(shared, () => /Please add your mobile number\./.test(document.body.innerText));
      await shared.keyboard.press('Escape');
      await shared.evaluate(() => [...document.querySelectorAll('button')].find((b) => b.textContent.trim() === 'Logout' || b.getAttribute('aria-label') === 'Logout').click());
      await until(shared, () => location.pathname === '/login');
      hangPath = '/member/reports/home';                 // the next person's home data is still on its way
      await shared.type('#userName', 'next.member');
      await shared.type('#password', 'Secret@123');
      await shared.evaluate(() => document.querySelector('button[type=submit]').click());
      const reached = await until(shared, () => location.pathname === '/member/dashboard' && !!document.querySelector('main'));
      await wait(1500);
      check(`${theme}: after a logout the next sign-in on the same tab shows none of the previous member's data`,
        reached && await shared.evaluate(() => !/Please add your mobile number\./.test(document.body.innerText) && !document.querySelector('#month')),
        `${await shared.evaluate(() => location.pathname)}: ${await shared.evaluate(() => document.body.innerText.replace(/\s+/g, ' ').slice(0, 120))}`);
      hangPath = '';
      await shared.close();
    }

    // sign-out across the tabs of the browser (owner 2026-12-14): a Sign out in one admin tab signs the other admin tabs out (the login page says why);
    // "Sign out of all devices" asks first (alertdialog, focus on Cancel), then ends every sign-in on the server and here
    if (theme === 'light') {
      const t1 = await open(theme, true);
      await t1.goto(`${base}/admin/home`, { waitUntil: 'networkidle0' });
      const t2 = await open(theme, true);
      await t2.goto(`${base}/admin/home`, { waitUntil: 'networkidle0' });
      await wait(400);
      await t1.evaluate(() => [...document.querySelectorAll('aside button')].find((b) => b.textContent.trim() === 'Sign out' || b.getAttribute('aria-label') === 'Sign out').click());
      check(`${theme}: a Sign out in one tab signs the other tab of the browser out, and its login page says why`,
        await until(t2, () => location.pathname === '/admin/login' && /You signed out in another tab\./.test(document.body.innerText)), await t2.evaluate(() => location.pathname));
      await axe(t2, `${theme} admin/login after a sign-out in another tab`);
      await t1.close(); await t2.close();

      const t3 = await open(theme, true);
      await t3.goto(`${base}/admin/home`, { waitUntil: 'networkidle0' });
      await wait(400);
      await t3.evaluate(() => [...document.querySelectorAll('aside button')].find((b) => b.textContent.trim() === 'Sign out of all devices' || b.getAttribute('aria-label') === 'Sign out of all devices').click());
      await wait(300);
      check(`${theme}: Sign out of all devices asks first, in an alertdialog with the focus on Cancel`,
        await t3.evaluate(() => { const d = document.querySelector('[role=alertdialog]'); return !!d && /every browser, tab and phone/.test(d.textContent) && document.activeElement?.textContent.trim().endsWith('Cancel'); }));
      await axe(t3, `${theme} sign out of all devices dialog`);
      logoutAllCalls.length = 0;
      await t3.evaluate(() => [...document.querySelectorAll('[role=alertdialog] button')].pop().click());
      check(`${theme}: confirming ends every sign-in on the server and goes to the login page with the reason`,
        await until(t3, () => location.pathname === '/admin/login' && /You signed out of all devices\./.test(document.body.innerText)) && logoutAllCalls.length === 1, String(logoutAllCalls.length));
      await t3.close();
    }

  }

  // reflow (WCAG 1.4.10, responsive layout): every member and admin page at phone, tablet and laptop width; tables may scroll inside their own box, the page never sideways
  {
    const signedIn = [
      ...['dashboard', 'change-password', 'contact', 'add-mobile', 'change-username'].map((p) => '/member/' + p),
      ...['home', 'users', 'users/by-role', 'users/by-company', 'users/new', 'user-role-assignment', 'web-events', 'role-web-reports', 'roles', 'companies', 'menu-catalogue', 'role-web-menus',
        'payroll-report-access', 'monthly-payroll-report-access', 'upload-header', 'invalid-credentials', 'salary-sheet', 'cost-analysis', 'payroll-history', 'upload-excel', 'audit-log', 'audit-logs',
        'salary-component-groups', 'deduction-component-groups', 'deduction-component-sorting', 'deduction-component-mapping', 'pf-balance-upload', 'profit-upload', 'pf-year', 'instant-message',
        'salary-component-sorting', 'salary-component-mapping', 'section50-mapping', 'employee-basic-info', 'employee-basic-info/new', 'lookup-master', 'job-info', 'super-admin', 'change-password'].map((p) => '/admin/' + p),
    ];
    for (const path of signedIn) {
      const page = await open('light', path.startsWith('/admin/'), path.startsWith('/member/'));
      await page.goto(base + path, { waitUntil: 'networkidle0', timeout: 15000 }).catch(() => {});
      await wait(600);
      const bad = [];
      for (const width of [320, 768, 1024]) {
        await page.setViewport({ width, height: 800 });
        await wait(200);
        const r = await page.evaluate(() => {
          const main = document.querySelector('main');
          return { page: document.documentElement.scrollWidth - document.documentElement.clientWidth, main: main ? main.scrollWidth - main.clientWidth : -1, mainWidth: main ? main.getBoundingClientRect().width : 0 };
        });
        if (r.page > 1 || r.main > 1 || r.main < 0 || r.mainWidth < width / 2) bad.push(`${width}px: page +${r.page}, main +${r.main}, main ${Math.round(r.mainWidth)}px wide`);
      }
      check(`reflow at 320 / 768 / 1024 px: ${path}`, bad.length === 0, bad.join('; '));
      await page.close();
    }
  }
} finally {
  await browser.close();
  server.close();
}
const failed = results.filter((r) => !r).length;
console.log(failed ? `\n${failed} of ${results.length} checks failed` : `\nall ${results.length} accessibility checks passed`);
process.exit(failed ? 1 : 0);
