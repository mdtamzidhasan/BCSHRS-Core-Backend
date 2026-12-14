/* eslint-disable @typescript-eslint/no-explicit-any */
import type { AxiosInstance } from 'axios';

import { ApiError } from './errors';

/**
 * Adapter between the screens (written for the Laravel API: /api/v1, {success, message, data}, snake_case / PascalCase fields)
 * and the ASP.NET Core API (plain camelCase JSON). `adapt` maps one screen request to the matching .NET endpoint(s) and returns
 * the data in the shape the screen already expects, so the screens and their hooks stay as they are.
 *
 * A request without a route here is a feature the .NET API does not have yet: `adapt` answers undefined and the client sends
 * it unchanged (it ends in a 404 -> "not available on the server yet").
 */
export interface AdaptRequest {
  method: 'GET' | 'POST' | 'PUT' | 'DELETE';
  path: string;
  params?: Record<string, unknown>;
  body?: any;
  file?: { uri: string; name: string; type: string };
  fields?: Record<string, string | number | boolean | undefined>;
  fileField?: string;
}
export interface Adapted {
  data: unknown;
  message?: string | null;
}

type Handler = (m: RegExpMatchArray, r: AdaptRequest, http: AxiosInstance) => Promise<Adapted>;
const routes: { method: string; re: RegExp; run: Handler }[] = [];
const on = (method: AdaptRequest['method'], re: RegExp, run: Handler) => routes.push({ method, re, run });

export async function adapt(http: AxiosInstance, r: AdaptRequest): Promise<Adapted | undefined> {
  for (const route of routes) {
    if (route.method !== r.method) continue;
    const m = r.path.match(route.re);
    if (m) return route.run(m, r, http);
  }
  return undefined;
}

// ------------------------------------------------------------------ helpers
const PUBLIC = { skipAuth: true } as const;
const get = async <T = any>(http: AxiosInstance, url: string, params?: Record<string, unknown>, pub = false): Promise<T> =>
  (await http.get<T>(url, { params, ...(pub ? PUBLIC : {}) })).data;
const post = async <T = any>(http: AxiosInstance, url: string, body?: unknown, pub = false): Promise<T> =>
  (await http.post<T>(url, body, pub ? PUBLIC : undefined)).data;
const msg = (data: any, fallback: string | null = null) => (typeof data?.message === 'string' ? data.message : fallback);
const list = <T = any>(v: unknown): T[] => (Array.isArray(v) ? (v as T[]) : []);
const text = (v: unknown) => (v === null || v === undefined ? '' : String(v));
const fail = (message: string, field?: string) => new ApiError(message, 422, 'VALIDATION', field ? { [field]: message } : {});

/** The Laravel paginator the screens read: {items, meta}. */
function paginated<T>(items: T[], page: number, perPage: number, total = items.length, alreadyPaged = false) {
  return {
    items: alreadyPaged ? items : items.slice((page - 1) * perPage, page * perPage),
    meta: { current_page: page, per_page: perPage, total, last_page: Math.max(1, Math.ceil(total / perPage)) },
  };
}

/** n/j/Y g:i:s A — the way the legacy pages print a date. */
function legacyDate(value: unknown): string {
  if (!value) return '';
  const d = new Date(String(value));
  if (Number.isNaN(d.getTime())) return String(value);
  const h = d.getHours();
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getMonth() + 1}/${d.getDate()}/${d.getFullYear()} ${h % 12 === 0 ? 12 : h % 12}:${p(d.getMinutes())}:${p(d.getSeconds())} ${h < 12 ? 'AM' : 'PM'}`;
}

const role = (id: unknown, name: unknown) => ({ RoleId: text(id), RoleName: text(name) });
const roleOfName = (name: unknown) => ({ RoleId: text(name), RoleName: text(name) });
const company = (c: any) => ({ id: c.id, company_code: c.companyCode, cname: c.cname, type: c.type });

// ------------------------------------------------------------------ forgot password wizard (member / admin) and reset
const wizard: Record<'member' | 'admin', { challengeId?: string }> = { member: {}, admin: {} };

on('POST', /^\/(admin\/)?forgot-password\/(user|send|verify|restart)$/, async (m, r, http) => {
  const area = m[1] ? 'admin' : 'member';
  const base = area === 'admin' ? '/admin/auth' : '/auth';

  switch (m[2]) {
    case 'user': {
      const name = text(r.body?.user_name).trim();
      const res = await post(http, `${base}/forgot/start`, area === 'admin' ? { userName: name } : { userNameOrEmail: name }, true);
      wizard[area].challengeId = res.challengeId;
      return { data: { next: 'choose', info: null } };
    }
    case 'send': {
      await post(http, `${base}/forgot/send`, { challengeId: wizard[area].challengeId, channel: r.body?.channel }, true);
      return { data: { next: 'code', info: `A security code has been sent by ${r.body?.channel}.` } };
    }
    case 'verify': {
      const res = await post(http, `${base}/forgot/verify`, { challengeId: wizard[area].challengeId, code: text(r.body?.verification_code).trim() }, true);
      return { data: { next: 'reset', info: null, requestId: res.resetRequestId } };
    }
    default:
      wizard[area] = {};
      return { data: { next: 'user', info: null } };
  }
});

on('GET', /^\/(account|admin)\/reset-password$/, async (_m, r) => ({ data: { requestId: text(r.params?.ID), tokenError: null } }));
on('POST', /^\/(account|admin)\/reset-password$/, async (m, r, http) => {
  const base = m[1] === 'admin' ? '/admin/auth' : '/auth';
  await post(http, `${base}/reset-password`, { resetRequestId: r.body?.ID, newPassword: r.body?.new_password, confirmPassword: r.body?.new_password_confirmation }, true);
  return { data: { next: 'done', info: null } };
});

// ------------------------------------------------------------------ register
let captchaId = '';
on('GET', /^\/captcha\/refresh$/, async (_m, _r, http) => {
  const c = await get(http, '/auth/register/captcha', undefined, true);
  captchaId = c.challengeId;
  return { data: { question: c.question } };
});
on('POST', /^\/register$/, async (_m, r, http) => {
  const b = r.body ?? {};
  const res = await post(http, '/auth/register', {
    userName: b.username, employeeId: b.employee_id, companyCode: b.company_code, email: b.email, password: b.password, confirmPassword: b.password_confirmation,
    captchaChallengeId: captchaId, captchaAnswer: b.captcha, acceptTerms: !!b.terms,
  }, true);
  return { data: { next: 'verify' }, message: msg(res) };
});

// ------------------------------------------------------------------ change password
on('POST', /^\/member\/change-password$/, async (_m, r, http) => {
  const b = r.body ?? {};
  const res = await post(http, '/auth/change-password', { currentPassword: b.old_password, newPassword: b.new_password, confirmPassword: b.new_password_confirmation });
  return { data: null, message: msg(res, 'Your password has been changed. Please login again.') };
});
on('POST', /^\/admin\/change-password$/, async (_m, r, http) => {
  const b = r.body ?? {};
  await post(http, '/admin/auth/change-password', { currentPassword: b.current_password, newPassword: b.new_password, confirmPassword: b.new_password_confirmation });
  return { data: null, message: 'Your password has been changed. Please login again.' };
});

// ------------------------------------------------------------------ member self-service: add mobile number, change user name, contact us
on('GET', /^\/member\/add-mobile$/, async (_m, _r, http) => ({ data: { currentMobile: (await get(http, '/member/profile/mobile')).currentMobile ?? null } }));
on('POST', /^\/member\/add-mobile$/, async (_m, r, http) => {
  const res = (await http.put('/member/profile/mobile', { mobile: r.body?.mobile })).data;
  return { data: null, message: msg(res, 'Your mobile number has been added.') };
});
on('POST', /^\/member\/change-username$/, async (_m, r, http) => {
  const res = (await http.put('/member/profile/username', { userName: r.body?.new_username })).data;
  return { data: null, message: msg(res, 'Your username has been changed.') };
});
on('POST', /^\/member\/contact$/, async (_m, r, http) => ({ data: null, message: msg(await post(http, '/member/contact', { message: r.body?.message }), 'Your comment has been successfuly sent.') }));

// ------------------------------------------------------------------ admin sidebar menu
/**
 * tbl_WebMenu MenuId -> the app's screen key(s) (only the pages the .NET API serves). Same menu ids as the web (BCSHRS-REACT
 * src/lib/menus.ts + App.tsx): one menu can open two screens (37 / 39: sorting and mapping), and two menus can open one (PF).
 */
const MENU_FEATURE: Record<number, string | string[]> = {
  4: 'roles', 5: 'user-role-assignment', 6: 'web-events', 7: 'role-web-reports', 8: 'web-menus', 9: 'role-web-menus',
  11: 'payroll-report-access', 12: 'monthly-payroll-report-access', 14: 'users-by-role', 15: 'users', 17: 'users-by-role', 21: 'users-by-company',
  23: 'companies', 24: 'upload-header', 25: 'invalid-credentials', 26: 'super-admin', 28: 'employee-basic-info', 29: 'job-info',
  30: 'audit-log', 31: 'upload-excel', 33: 'salary-reports', 34: 'cost-analysis-report',
  36: 'salary-components.groups', 37: ['salary-components.sorting', 'salary-components.mapping'],
  38: 'deduction-components.groups', 39: ['deduction-components.sorting', 'deduction-components.mapping'],
  40: 'section-50-mapping', 41: 'instant-message', 48: 'payroll-history',
  49: 'pf-year', 51: 'pf-year', 50: 'pf-balance-upload', 52: 'pf-balance-upload', 53: 'pf-profit-allocation',
};
const featuresOf = (menuId: number): (string | null)[] => {
  const f = MENU_FEATURE[menuId];
  return f == null ? [null] : Array.isArray(f) ? f : [f];
};
on('GET', /^\/admin\/menu$/, async (_m, _r, http) => {
  const tree = list(await get(http, '/admin/menu'));
  return {
    data: {
      menu: tree.map((g) => ({
        id: g.menuId, name: g.menuName, feature: featuresOf(g.menuId)[0],
        children: list(g.children).flatMap((c) => featuresOf(c.menuId).map((feature) => ({ id: c.menuId, name: c.menuName, feature }))),
      })),
    },
  };
});

// ------------------------------------------------------------------ roles
on('GET', /^\/admin\/roles$/, async (_m, _r, http) => ({
  data: { roles: list(await get(http, '/admin/roles')).map((x) => ({ RoleId: x.id, RoleName: x.name, Description: x.description, user_roles_count: x.userCount })) },
}));
on('POST', /^\/admin\/roles$/, async (_m, r, http) => ({ data: null, message: msg(await post(http, '/admin/roles', { roleName: r.body?.role_name })) }));
on('DELETE', /^\/admin\/roles$/, async (_m, r, http) => ({ data: null, message: msg((await http.delete('/admin/roles', { params: { roleName: r.body?.role_name } })).data) }));

// ------------------------------------------------------------------ companies
const companyBody = (b: any) => ({ companyCode: b?.txtCompanyCode, companyName: b?.txtCompanyName, domain: b?.ddlDomain });
on('GET', /^\/admin\/companies$/, async (_m, _r, http) => {
  const d = await get(http, '/admin/companies');
  return { data: { domains: d.domains, companies: list(d.companies).map(company) } };
});
on('POST', /^\/admin\/companies$/, async (_m, r, http) => ({ data: null, message: msg(await post(http, '/admin/companies', companyBody(r.body))) }));
on('PUT', /^\/admin\/companies\/(\d+)$/, async (m, r, http) => ({ data: null, message: msg((await http.put(`/admin/companies/${m[1]}`, companyBody(r.body))).data) }));
on('DELETE', /^\/admin\/companies\/(\d+)$/, async (m, _r, http) => ({ data: null, message: msg((await http.delete(`/admin/companies/${m[1]}`)).data) }));

// ------------------------------------------------------------------ users
const userShape = (u: any) => ({
  UserId: u.id, UserName: u.userName, IsOnline: !!u.isOnline,
  membership: { Email: u.email, Comment: u.comment, IsApproved: u.isApproved, IsLockedOut: u.isLockedOut },
  detail: u.employeeId ? { EmployeeId: u.employeeId } : null,
  legacy: {
    CreationDate: legacyDate(u.createDate), LastLoginDate: legacyDate(u.lastLoginDate), LastActivityDate: legacyDate(u.lastActivityDate ?? u.lastLoginDate),
    LastLockoutDate: '', LastPasswordChangedDate: legacyDate(u.lastPasswordChangedDate),
  },
});
const listedUser = (u: any) => ({
  UserId: u.id, UserName: u.userName, Email: text(u.email), CreationDate: legacyDate(u.createDate), LastLoginDate: legacyDate(u.lastLoginDate),
  LastActivityDate: legacyDate(u.lastActivityDate ?? u.lastLoginDate), IsApproved: !!u.isApproved, IsOnline: !!u.isOnline, IsLockedOut: !!u.isLockedOut,
});

on('GET', /^\/admin\/users$/, async (_m, r, http) => {
  const d = await get(http, '/admin/users', { ...r.params });
  return { data: { users: paginated(list(d.users).map(userShape), d.page, d.pageSize, d.total, true), roles: list<string>(d.roles).map(roleOfName) } };
});
on('GET', /^\/admin\/users-by-role$/, async (_m, r, http) => {
  const role = text(r.params?.role);
  const d = await get(http, '/admin/users/by-role', { role: role || undefined, page: r.params?.page ?? 1, pageSize: 100 });
  return { data: { roles: d.roles, selectedRole: role, users: paginated(list(d.users).map(listedUser), d.page, d.pageSize, d.total, true) } };
});
on('GET', /^\/admin\/users-by-company$/, async (_m, _r, http) => {
  const all: any[] = [];
  for (let page = 1; page <= 50; page += 1) {
    const d = await get(http, '/admin/users/by-company', { page, pageSize: 200 });
    all.push(...list(d.users));
    if (all.length >= d.total) break;
  }
  return { data: { users: all.map(listedUser) } };
});
on('GET', /^\/admin\/users\/create$/, async (_m, _r, http) => {
  const d = await get(http, '/admin/users/create-options');
  return { data: { companies: list(d.companies).map(company), roles: list(d.roles).map((x) => role(x.id, x.name)) } };
});
on('POST', /^\/admin\/users$/, async (_m, r, http) => {
  const b = r.body ?? {};
  const res = await post(http, '/admin/users', {
    userName: b.username, email: b.email, password: b.password, confirmPassword: b.password_confirmation, companyId: Number(b.company_id), roleId: b.role_id,
    employeeId: b.employee_id, isApproved: !!b.is_approved,
  });
  return { data: null, message: msg(res) };
});
on('GET', /^\/admin\/users\/([0-9a-f-]{36})$/i, async (m, _r, http) => {
  const u = await get(http, `/admin/users/${m[1]}`);
  return { data: { user: userShape(u), roles: list<string>(u.roles).map(roleOfName) } };
});
on('PUT', /^\/admin\/users\/([0-9a-f-]{36})$/i, async (m, r, http) => {
  const b = r.body ?? {};
  return { data: null, message: msg((await http.put(`/admin/users/${m[1]}`, { email: b.email, comment: b.comment, isApproved: !!b.is_approved })).data) };
});
on('POST', /^\/admin\/users\/([0-9a-f-]{36})\/unlock$/i, async (m, _r, http) => {
  const res = await post(http, `/admin/users/${m[1]}/unlock`);
  return { data: { user: userShape(await get(http, `/admin/users/${m[1]}`)) }, message: msg(res, 'User unlocked.') };
});
on('DELETE', /^\/admin\/users\/([0-9a-f-]{36})$/i, async (m, _r, http) => ({ data: null, message: msg((await http.delete(`/admin/users/${m[1]}`)).data) }));

// ------------------------------------------------------------------ user role assignment
on('GET', /^\/admin\/user-role-assignment$/, async (_m, _r, http) => {
  const d = await get(http, '/admin/user-role-assignment');
  return {
    data: {
      assignments: list(d.assignments).map((a) => ({
        UserRoleId: a.userRoleId, UserName: a.userName, RoleId: a.roleId, CompanyProfileId: a.companyProfileId,
        role: role(a.roleId, a.roleName), company_profile: { id: a.companyProfileId, cname: a.companyName, company_code: a.companyCode },
      })),
      roles: list(d.roles).map((x) => role(x.id, x.name)),
      users: list(d.users).map((u) => ({ usr: u.userName })),
      companies: list(d.companies).map(company),
    },
  };
});
on('POST', /^\/admin\/user-role-assignment$/, async (_m, r, http) => {
  const b = r.body ?? {};
  return { data: null, message: msg(await post(http, '/admin/user-role-assignment', { id: b.id ?? null, userName: b.user_name, roleId: b.role_id, companyId: Number(b.company_id) })) };
});
on('DELETE', /^\/admin\/user-role-assignment$/, async (_m, r, http) => ({ data: null, message: msg((await http.delete(`/admin/user-role-assignment/${r.body?.id}`)).data) }));

// ------------------------------------------------------------------ web events ("Web Report") and the web menu catalogue
const PAGE = 20;
const webEvent = (e: any) => ({ WebEventId: e.webEventId, FormName: e.formName, ActionName: e.actionName, Description: e.description });
on('GET', /^\/admin\/web-menu$/, async (_m, r, http) => ({ data: { webEvents: paginated(list(await get(http, '/admin/web-events')).map(webEvent), Number(r.params?.page ?? 1), PAGE) } }));
on('GET', /^\/admin\/web-menu\/(\d+)\/edit$/, async (m, _r, http) => {
  const found = list(await get(http, '/admin/web-events')).find((e) => String(e.webEventId) === m[1]);
  if (!found) throw new ApiError('Web event not found.', 404, 'NOT_FOUND');
  return { data: { webEvent: webEvent(found) } };
});
const webEventBody = (b: any, id: number | null) => ({ id, formName: b?.FormName, actionName: b?.ActionName, description: b?.Description });
on('POST', /^\/admin\/web-menu$/, async (_m, r, http) => ({ data: null, message: msg(await post(http, '/admin/web-events', webEventBody(r.body, null))) }));
on('PUT', /^\/admin\/web-menu\/(\d+)$/, async (m, r, http) => ({ data: null, message: msg(await post(http, '/admin/web-events', webEventBody(r.body, Number(m[1])))) }));
on('DELETE', /^\/admin\/web-menu\/(\d+)$/, async (m, _r, http) => ({ data: null, message: msg((await http.delete(`/admin/web-events/${m[1]}`)).data) }));

on('GET', /^\/admin\/menu-catalogue$/, async (_m, _r, http) => ({
  data: { menus: list(await get(http, '/admin/menu-catalogue')).map((x) => ({ Id: x.menuId, MenuName: x.menuName, MenuLocation: text(x.menuLocation), ParentId: x.parentId })) },
}));
on('POST', /^\/admin\/menu-catalogue$/, async (_m, r, http) => {
  const b = r.body ?? {};
  return { data: null, message: msg(await post(http, '/admin/menu-catalogue', { id: b.webMenuId ?? null, menuName: b.menuName, menuLocation: b.menuLocation, parentId: Number(b.parentId) || 0 })) };
});
on('DELETE', /^\/admin\/menu-catalogue$/, async (_m, r, http) => ({ data: null, message: msg((await http.delete(`/admin/menu-catalogue/${r.body?.webMenuId}`)).data) }));

// ------------------------------------------------------------------ permission matrices
on('GET', /^\/admin\/role-web-menus$/, async (_m, r, http) => {
  const roleId = text(r.params?.role);
  const d = await get(http, '/admin/role-web-menus', roleId ? { roleId } : undefined);
  return {
    data: {
      roles: list(d.roles).map((x) => role(x.id, x.name)), roleId: roleId || null,
      menus: list(d.menus).map((x) => ({
        WebMenuId: x.menuId, MenuName: x.menuName, MenuLocation: text(x.menuLocation),
        MenuSelect: x.active, CreateSelect: x.canCreate, UpdateSelect: x.canUpdate, DeleteSelect: x.canDelete,
      })),
    },
  };
});
on('POST', /^\/admin\/role-web-menus$/, async (_m, r, http) => {
  const menus = Object.entries<any>(r.body?.menus ?? {}).map(([id, f]) => ({ menuId: Number(id), active: !!f.Active, canCreate: !!f.CanCreate, canUpdate: !!f.CanUpdate, canDelete: !!f.CanDelete }));
  return { data: null, message: msg(await post(http, '/admin/role-web-menus', { roleId: r.body?.role, menus })) };
});

on('GET', /^\/admin\/role-web-reports$/, async (_m, r, http) => {
  const roleId = text(r.params?.role);
  const d = await get(http, '/admin/role-web-reports', roleId ? { roleId } : undefined);
  return {
    data: {
      roles: list(d.roles).map((x) => role(x.id, x.name)), roleId: roleId || null,
      reports: list(d.reports).map((x) => ({
        WebReportId: x.webEventId, ReportName: x.actionName ? `${x.formName} - ${x.actionName}` : text(x.formName),
        ReportSelect: x.canRead, CreateSelect: x.canCreate, UpdateSelect: x.canUpdate, DeleteSelect: x.canDelete,
      })),
    },
  };
});
on('POST', /^\/admin\/role-web-reports$/, async (_m, r, http) => {
  const reports = Object.entries<any>(r.body?.reports ?? {}).map(([id, f]) => ({ webEventId: Number(id), canRead: !!f.ReportSelect, canCreate: !!f.CreateSelect, canUpdate: !!f.UpdateSelect, canDelete: !!f.DeleteSelect }));
  return { data: null, message: msg(await post(http, '/admin/role-web-reports', { roleId: r.body?.role, reports })) };
});
on('DELETE', /^\/admin\/role-web-reports$/, async (_m, r, http) => ({ data: null, message: msg((await http.delete(`/admin/role-web-reports/${r.body?.role}`)).data) }));

// ------------------------------------------------------------------ super admin
on('GET', /^\/admin\/super-admin$/, async (_m, _r, http) => {
  const d = await get(http, '/admin/super-admin');
  return {
    data: {
      superAdmins: list(d.superAdmins).map((s) => ({ Id: s.id, UserName: s.userName, DomainName: s.domainName, IsActive: s.isActive })),
      users: list<string>(d.users).map((u) => ({ UserName: u })),
    },
  };
});
on('POST', /^\/admin\/super-admin$/, async (_m, r, http) => {
  const b = r.body ?? {};
  return { data: null, message: msg(await post(http, '/admin/super-admin', { id: b.id ?? null, userName: b.user_name, domain: b.domain, isActive: !!b.is_active })) };
});
on('DELETE', /^\/admin\/super-admin$/, async (_m, r, http) => ({ data: null, message: msg((await http.delete(`/admin/super-admin/${r.body?.id}`)).data) }));

// ------------------------------------------------------------------ report access (checkbox id <-> .NET property)
const ACCESS_FLAGS: [string, string][] = [
  ['chkPayslip', 'payslip'], ['chkEmpDetails', 'employeeDetails'], ['chkInvestmentLetter', 'investmentLetter'], ['chkTaxMonthly', 'taxComputationMonthly'],
  ['chkTaxYearly', 'taxComputationYearly'], ['chkPFCertificate', 'pfCertificate'], ['chkSalaryCertificate', 'salaryCertificate'],
  ['chkCostToTheCompanyReport', 'costToTheCompany'], ['chkPDFReport', 'pdf'], ['chkExcludingPF', 'recognizedPf'],
];
on('GET', /^\/admin\/payroll-report-access$/, async (_m, _r, http) => {
  const d = await get(http, '/admin/payroll-report-access');
  return { data: { checked: Object.fromEntries(ACCESS_FLAGS.map(([id, key]) => [id, !!d[key]])) } };
});
on('POST', /^\/admin\/payroll-report-access$/, async (_m, r, http) =>
  ({ data: null, message: msg(await post(http, '/admin/payroll-report-access', Object.fromEntries(ACCESS_FLAGS.map(([id, key]) => [key, !!r.body?.[id]])))) }));
on('GET', /^\/admin\/monthly-payroll-report-access$/, async (_m, _r, http) => ({ data: await get(http, '/admin/monthly-payroll-report-access') }));
on('POST', /^\/admin\/monthly-payroll-report-access$/, async (_m, r, http) => {
  const b = r.body ?? {};
  return { data: null, message: msg(await post(http, '/admin/monthly-payroll-report-access', { monthlyAccess: b.MonthlyAccess, month: b.month, monthNo: Number(b.MonthNo) || 0 })) };
});

// ------------------------------------------------------------------ upload header
on('POST', /^\/admin\/upload-header$/, async (_m, r, http) => {
  const form = new FormData();
  form.append('imageType', String(r.fields?.ImageType ?? 'Header'));
  if (r.file) form.append('file', { uri: r.file.uri, name: r.file.name, type: r.file.type } as unknown as Blob);
  const res = (await http.post('/admin/upload-header', form, { headers: { 'Content-Type': 'multipart/form-data' } })).data;
  return { data: { imageType: res.imageType, preview: res.preview }, message: msg(res) };
});

// ------------------------------------------------------------------ invalid credentials report
const isoOfDmy = (s: unknown) => {
  const m = text(s).match(/^(\d{2})\/(\d{2})\/(\d{4})$/);
  return m ? `${m[3]}-${m[2]}-${m[1]}` : undefined;
};
on('GET', /^\/admin\/invalid-credentials$/, async (_m, r, http) => {
  const page = Number(r.params?.page ?? 1);
  const searching = r.params?.action === 'search';
  try {
    const d = await get(http, '/admin/invalid-credentials', {
      page, user: searching ? text(r.params?.user) || undefined : undefined,
      dateFrom: searching ? isoOfDmy(r.params?.date_from) : undefined, dateTo: searching ? isoOfDmy(r.params?.date_to) : undefined,
    });
    return {
      data: {
        rows: list(d.items).map((x) => ({ user: x.userName, is_approved: !!x.isApproved, is_locked_out: !!x.isLockedOut, ip: text(x.ipAddress), date: legacyDate(x.loginAttemptDate) })),
        total: d.total, page: d.page, pageCount: Math.max(1, Math.ceil(d.total / d.pageSize)), searchErrors: [],
      },
    };
  } catch (e) {
    if (e instanceof ApiError && e.status === 400) return { data: { rows: [], total: 0, page, pageCount: 0, searchErrors: [e.message] } };
    throw e;
  }
});

// ------------------------------------------------------------------ employee basic info
const EB = '/admin/employee-basic-info';
const SLOT_FIELDS: [string, string][] = [
  ['employeeBank', 'bank_name'], ['employeeBranch', 'bank_branch'], ['employeeBankAccount', 'bank_acc'], ['employeePercentOfTotal', 'pct'],
  ['employeeCompanyBranch', 'company_br'], ['employeeCompanyAccount', 'company_acc'],
];
/** [.NET property, form / column name]. The bank rows 2 and 3 add the suffix to both. */
const EMPLOYEE_FIELDS: [string, string][] = [
  ['employeeCode', 'code'], ['employeeName', 'ename'], ['employeeGender', 'gender'], ['employeeDOB', 'birth_date'], ['employeeMaritalStatus', 'marital_status'],
  ['employeeFatherName', 'father'], ['employeeMotherName', 'mother'], ['employeeSpouseName', 'spouse'], ['employeeSpouseOcupation', 'spouse_occup'],
  ['employeePresentAddress', 'addr'], ['employeePermanentAddress', 'addr_perm'], ['employeeNomineeName', 'nominee_name'], ['employeeNomineeRelation', 'nominee_relation'],
  ['employeeRelegion', 'religion'], ['employeeNationality', 'nationality'], ['isBangladeshi', 'bangladeshi'], ['employeeLocation', 'location'],
  ['employeePlaceType', 'ws_type'], ['employeePlaceTypeCode', 'ws_code'], ['employeeJobPlacement', 'job_placement'], ['employeeDepartment', 'dept'],
  ['employeeDesignation', 'desig'], ['employeeJobCode', 'job_code'], ['employeeCostCenterCode', 'costcenter_code'], ['employeeCostCenterName', 'costcenter'],
  ['employeeCategory', 'emp_cat'], ['employeeGradeCategory', 'grade_cat'], ['employeeGrade', 'grade'], ['employeeGradeStep', 'grade_step'],
  ['employeeJoinDate', 'join_date'], ['employeeConfirmationDate', 'confirm_date'], ['employeePFMembershipDate', 'pf_date'], ['employeeJobStatus', 'job_status'],
  ['employeeCurrency', 'currency'], ['employeeContinueSalaryProcess', 'process_salary'], ['employeeFinallySettled', 'finally_settled'],
  ['employeeSeparationDate', 'separation_date'], ['employeeSalarayCircle', 'circle'], ['employeeTaxZone', 'zone_city'], ['employeeTin', 'tin'],
  ['employeeStatus', 'status'], ['employeeResidentialStatus', 'res_status'], ['employeeEmployer', 'employer'], ['employeeMobile', 'mobile'],
  ['employeeTelOffice', 'tel_off'], ['employeeTelResident', 'tel_res'], ['employeeEmail', 'email'], ['employeeWebAddress', 'web'],
  ['employeeInsurence', 'insurance_policy'], ['employeePlanClass', 'plan_class'], ['employeePlaceOfBirth', 'place_birth'], ['employeeHeight', 'height'],
  ['employeeWeight', 'weight'], ['employeeBloodGroup', 'blood_gr'], ['employeePassportNo', 'passport'], ['employeeNationalId', 'national_id'],
  ['employeeHighestDegree', 'highest_degree'], ['employeeChildren', 'cnt_children'], ['employeeRemarks', 'rmk'],
  ...['', '2', '3'].flatMap((s) => SLOT_FIELDS.map(([n, c]): [string, string] => [`${n}${s}`, `${c}${s}`])),
];
const NULLABLE_DATES = ['employeeConfirmationDate', 'employeePFMembershipDate', 'employeeSeparationDate'];
const yesNo = (v: unknown) => (v === true ? 'YES' : v === false ? 'NO' : '');

/** A .NET employee row -> the record the form reads (column names, YES/NO text for the two flags). */
function toRecord(e: any) {
  const rec: Record<string, unknown> = {};
  for (const [name, col] of EMPLOYEE_FIELDS) rec[col] = e[name];
  rec.sal_brkdn_compliant = yesNo(e.salaryBreakdown);
  rec.clearance_taken = yesNo(e.clearanceTaken);
  rec.cheque_pay = !!e.paymentThroughBank;
  rec.web_access = !!e.allowWebAccess;
  return rec;
}

on('GET', new RegExp(`^${EB}$`), async (_m, r, http) => {
  const term = text(r.params?.search).trim().toLowerCase();
  const rows = list(await get(http, `${EB}/employees`))
    .map(toRecord)
    .filter((e) => !term || `${e.code} ${e.ename}`.toLowerCase().includes(term))
    .sort((a, b) => text(a.ename).localeCompare(text(b.ename)));
  return { data: { employees: paginated(rows, Number(r.params?.page ?? 1), PAGE) } };
});
on('GET', new RegExp(`^${EB}/(?!lookups)([^/]+)$`), async (m, _r, http) => {
  const code = decodeURIComponent(m[1]);
  const found = list(await get(http, `${EB}/employees`)).find((e) => e.employeeCode === code);
  if (!found) throw new ApiError('Employee not found.', 404, 'NOT_FOUND');
  return { data: { employee: toRecord(found) } };
});
on('POST', new RegExp(`^${EB}$`), async (_m, r, http) => {
  const b = r.body ?? {};
  const existing = list(await get(http, `${EB}/employees`)).find((e) => e.employeeCode === b.code);
  const model: Record<string, unknown> = { ...(existing ?? {}) };

  for (const [name, col] of EMPLOYEE_FIELDS) {
    if (!(col in b)) continue;
    model[name] = b[col];
  }
  for (const [name] of EMPLOYEE_FIELDS) {
    if (NULLABLE_DATES.includes(name)) model[name] = model[name] ? text(model[name]).slice(0, 10) : null;
    else if (name.startsWith('employeePercentOfTotal') || name === 'employeeChildren') model[name] = Number(model[name]) || 0;
    else if (name === 'employeeDOB' || name === 'employeeJoinDate') model[name] = model[name] ? text(model[name]).slice(0, 10) : null;
    else model[name] = text(model[name]);
  }
  if (!model.employeeDOB) throw fail('Date of birth is required.', 'birth_date');
  if (!model.employeeJoinDate) throw fail('Join date is required.', 'join_date');
  model.employeeJobLocation = model.employeeLocation;
  model.salaryBreakdown = b.sal_brkdn_compliant ? b.sal_brkdn_compliant === 'YES' : !!existing?.salaryBreakdown;
  model.clearanceTaken = b.clearance_taken ? b.clearance_taken === 'YES' : !!existing?.clearanceTaken;
  model.paymentThroughBank = !!b.cheque_pay;

  await post(http, `${EB}/employees`, model);
  return { data: null, message: existing ? 'Employee updated successfully.' : 'Employee saved successfully.' };
});

// the drop-downs of the form
const LOOKUP = new RegExp(`^${EB}/lookups/(job-spaces|designations|emp-categories|grade-categories|salary-circles|tax-zones|company-banks|employee-bank-branches|company-bank-branches|company-bank-accounts)$`);
on('GET', LOOKUP, async (m, r, http) => {
  const p = r.params ?? {};
  const query: Record<string, unknown> = {
    'job-spaces': { spaceType: p.space_type }, designations: { spaceType: p.space_type, jobSpace: p.job_space },
    'employee-bank-branches': { bank: p.bank }, 'company-bank-branches': { bank: p.bank }, 'company-bank-accounts': { bank: p.bank, bankBranch: p.branch },
  }[m[1]] as Record<string, unknown>;
  return { data: list(await get(http, `${EB}/${m[1]}`, query)) };
});
on('GET', new RegExp(`^${EB}/lookups/location$`), async (_m, r, http) => ({ data: text((await get(http, `${EB}/location`, { designation: r.params?.designation })).location) }));
on('GET', new RegExp(`^${EB}/lookups/cost-center$`), async (_m, r, http) => {
  const [code, ...name] = text((await get(http, `${EB}/cost-center`, { designation: r.params?.designation })).costCenter).split(' - ');
  return { data: { code: code.trim(), name: name.join(' - ').trim() } };
});

// ------------------------------------------------------------------ lookup master (salary circle, tax zone, bank, branch)
on('GET', /^\/admin\/lookup-master$/, async (_m, r, http) => {
  const bank = text(r.params?.bank);
  const [salaryCircles, taxZones, banks, branches] = await Promise.all([
    get(http, `${EB}/salary-circles`), get(http, `${EB}/tax-zones`), get(http, `${EB}/banks`),
    bank ? get(http, `${EB}/bank-branches`, { bank }) : Promise.resolve([]),
  ]);
  return {
    data: {
      salaryCircles: list(salaryCircles), taxZones: list(taxZones), bank,
      banks: list(banks).map((x) => ({ BankName: x.bankName, Description: x.description })),
      branches: list(branches).map((x) => ({ BankName: x.bankName, BranchName: x.branchName, Description: x.description })),
    },
  };
});
on('POST', /^\/admin\/lookup-master\/(salary-circles|tax-zones|banks|branches)$/, async (m, r, http) => {
  const b = r.body ?? {};
  switch (m[1]) {
    case 'salary-circles':
      await post(http, `${EB}/salary-circles`, { salaryCircle: b.salary_circle, salaryCircleOld: b.salary_circle_old });
      break;
    case 'tax-zones':
      await post(http, `${EB}/tax-zones`, { taxZone: b.tax_zone, taxZoneOld: b.tax_zone_old });
      break;
    case 'banks':
      if (!(await post(http, `${EB}/banks`, { bankName: b.bank_name, description: b.description, bankNameOld: b.bank_name_old })).saved) throw fail('Nothing was saved.');
      break;
    default:
      if (!(await post(http, `${EB}/bank-branches`, { bankName: b.bank_name, branchName: b.branch_name, description: b.description, branchNameOld: b.branch_name_old })).saved) throw fail('Nothing was saved.');
  }
  return { data: null, message: 'Saved' };
});
on('DELETE', /^\/admin\/lookup-master\/(salary-circles|tax-zones|banks|branches)$/, async (m, r, http) => {
  const b = r.body ?? {};
  const params = { 'salary-circles': { salaryCircle: b.salary_circle }, 'tax-zones': { taxZone: b.tax_zone }, banks: { bankName: b.bank_name }, branches: { bankName: b.bank_name, branchName: b.branch_name } }[m[1]];
  const path = m[1] === 'branches' ? 'bank-branches' : m[1];
  const res = (await http.delete(`${EB}/${path}`, { params })).data;
  if (res && res.deleted === false) throw fail('Nothing was deleted.');
  return { data: null, message: 'Deleted' };
});

// ------------------------------------------------------------------ employee job info
const EJ = '/admin/employee-job-info';
const pascal = (key: string) => (key.startsWith('ded_') ? key : key.charAt(0).toUpperCase() + key.slice(1));
on('GET', /^\/admin\/job-info$/, async (_m, _r, http) => {
  const a = await get(http, `${EJ}/access-info`);
  return { data: { hasCreateAccess: !!a.createSelect, hasUpdateAccess: !!a.updateSelect } };
});
on('GET', /^\/admin\/job-info\/employees$/, async (_m, _r, http) => ({
  data: list(await get(http, `${EJ}/employees`)).map((e) => ({
    EmployeeCode: e.employeeCode, EmployeeName: e.employeeName, EmployeeDesignation: e.employeeDesignation, Dept: e.dept, WsType: text(e.wsTYpe), WsName: e.wsName,
    GradeCategory: e.gradeCategory, Grade: e.grade, GradeStep: e.gradeStep, GrossSalary: text(e.grossSalary), CalculatedSalary: text(e.calculatedSalary),
  })),
}));
on('GET', /^\/admin\/job-info\/grade-categories$/, async (_m, _r, http) => ({ data: list(await get(http, `${EJ}/grade-categories`)) }));
on('GET', /^\/admin\/job-info\/job-spaces$/, async (_m, r, http) => ({ data: list(await get(http, `${EJ}/job-spaces`, { spaceType: r.params?.space_type })) }));
on('GET', /^\/admin\/job-info\/designations$/, async (_m, r, http) => ({ data: list(await get(http, `${EJ}/designations`, { spaceType: r.params?.space_type, jobSpace: r.params?.job_space })) }));
on('GET', /^\/admin\/job-info\/earnings$/, async (_m, r, http) => ({
  data: list(await get(http, `${EJ}/earnings`, { code: r.params?.code })).map((e) => ({
    CompCode: e.compCode, CompName: e.compName, CashAmount: text(e.cashAmount), NonCash: text(e.nonCash), NonCashAmount: text(e.nonCashAmount),
    Remarks: text(e.remarks), Monthly: !!e.monthly, CompanyCode: e.companyCode, EmpCode: e.empCode,
  })),
}));
on('GET', /^\/admin\/job-info\/deduction$/, async (_m, r, http) => {
  const d = await get(http, `${EJ}/deduction`, { code: r.params?.code });
  return { data: Object.fromEntries(Object.entries(d).map(([k, v]) => [pascal(k), typeof v === 'number' ? String(v) : v])) };
});
on('POST', /^\/admin\/job-info$/, async (_m, r, http) => {
  const b = r.body ?? {};
  // a Transfer the page does not add has empty dates, which the API cannot read as dates: it is left out
  await post(http, `${EJ}/job-info`, { ...b, Transfer: b.AddTransfer ? b.Transfer : null });
  return { data: { message: '1' }, message: 'Saved Employee Information.' };
});

// ------------------------------------------------------------------ reports: salary sheet, cost analysis, change report, Section 50 mapping
// The .NET API answers every report already pivoted (one row per employee, one value per column); the screens were written for the
// Laravel answer (employees + components + "k:" total maps), so the pivoted rows are turned back into that shape.
const RP = '/admin/reports';
const ALR = '/admin/audit-log-report';
const LONG_MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const CAT_SALARY = '1. Salary';
const CAT_DEDUCTION = '2. Deduction';

const amount = (v: unknown) => (Number.isFinite(Number(v)) ? Number(v) : 0);
const soft = async <T>(run: Promise<T>, fallback: T): Promise<T> => {
  try {
    return await run;
  } catch {
    return fallback;
  }
};
const isStatus = (e: unknown, status: number) => e instanceof ApiError && e.status === status;
const NOT_YET = 'This feature is not available on the server yet.';

/** "June, 2016" -> "2016-06-01" (the form the screens read). */
function periodDate(label: unknown): string {
  const m = /^([A-Za-z]+),?\s+(\d{4})$/.exec(text(label).trim());
  const i = m ? LONG_MONTHS.findIndex((n) => n.toLowerCase() === m[1].toLowerCase()) : -1;
  return m && i >= 0 ? `${m[2]}-${String(i + 1).padStart(2, '0')}-01` : '';
}

const components = (names: unknown, category: string) => list<string>(names).map((name, sl) => ({ name, sl, category }));
const banner = (d: any) => ({ companyName: d.companyName, reportHeader: d.reportHeader, dateFrom: periodDate(d.periodFrom), dateTo: periodDate(d.periodTo), hasRecords: !d.noRecord });

/** Fills target["k:<prefix>-<category>-<name>"] with the cells of one pivoted row. */
function putCells(target: Record<string, number>, prefix: string, sal: { name: string; category: string }[], ded: { name: string; category: string }[], row: any) {
  sal.forEach((c, i) => (target[`k:${prefix}-${c.category}-${c.name}`] = amount(row.salary?.[i])));
  ded.forEach((c, i) => (target[`k:${prefix}-${c.category}-${c.name}`] = amount(row.deductions?.[i])));
}
function grandTotals(sal: { name: string }[], ded: { name: string }[], total: any) {
  const out: Record<string, number> = {};
  sal.forEach((c, i) => (out[`k:${c.name}`] = amount(total?.salary?.[i])));
  ded.forEach((c, i) => (out[`k:${c.name}`] = amount(total?.deductions?.[i])));
  return out;
}

/** SalarySheetResult -> SheetResponse (reports 1-9, 11). */
function sheetShape(d: any) {
  const rows = list(d.rows);
  const monthly = rows.length > 0 && rows[0].month !== undefined;
  const sal = components(d.salaryColumns, CAT_SALARY);
  const ded = components(d.deductionColumns, CAT_DEDUCTION);
  const employeeComponentTotals: Record<string, number> = {};
  const employees: { code: string; ename: string; desig: string }[] = [];
  const months: number[] = [];

  for (const row of rows) {
    const key = monthly ? String(row.month) : text(row.code);
    if (monthly) months.push(Number(row.month));
    else employees.push({ code: key, ename: text(row.name), desig: text(row.designation) });
    putCells(employeeComponentTotals, key, sal, ded, row);
  }

  return {
    ...banner(d),
    groupByMonth: monthly,
    isCostCenterSummary: d.reportId === 4,
    employees,
    months,
    salaryComponents: sal,
    deductionComponents: ded,
    employeeComponentTotals,
    itemTotals: grandTotals(sal, ded, d.total),
  };
}

/** HierarchyReport -> CostCenterEmployeesResponse (every cost centre with its employees) or LocationCostCenterResponse. */
function hierarchyShape(d: any, kind: 'cost-center' | 'location') {
  const sal = components(d.salaryColumns, CAT_SALARY);
  const ded = components(d.deductionColumns, CAT_DEDUCTION);
  const groups: any[] = list(d.groups);
  const groupTotals: Record<string, number> = {};
  const childTotals: Record<string, number> = {};
  const itemTotals = grandTotals(sal, ded, d.total);
  const head = banner(d);

  if (kind === 'cost-center') {
    const costcenters: { code: string; name: string }[] = [];
    const employees: { code: string; ename: string; costcenterCode: string }[] = [];
    for (const g of groups) {
      const gc = text(g.code ?? g.name);
      costcenters.push({ code: gc, name: text(g.name) });
      putCells(groupTotals, gc, sal, ded, g);
      for (const c of list(g.children)) {
        const ec = text(c.code ?? c.name);
        employees.push({ code: ec, ename: text(c.name), costcenterCode: gc });
        putCells(childTotals, `${gc}-${ec}`, sal, ded, c);
      }
    }
    return { ...head, costcenters, employees, salaryComponents: sal, deductionComponents: ded, costcenterComponentTotals: groupTotals, costcenterEmployeeComponentTotals: childTotals, itemTotals };
  }

  const branches: { code: string; name: string }[] = [];
  const costcenters: { branchCode: string; name: string }[] = [];
  for (const g of groups) {
    const gc = text(g.code ?? g.name);
    branches.push({ code: gc, name: text(g.name) });
    putCells(groupTotals, gc, sal, ded, g);
    for (const c of list(g.children)) {
      costcenters.push({ branchCode: gc, name: text(c.name) });
      putCells(childTotals, `${gc}-${text(c.name)}`, sal, ded, c);
    }
  }
  return { ...head, branches, costcenters, salaryComponents: sal, deductionComponents: ded, branchComponentTotals: groupTotals, branchCostcenterComponentTotals: childTotals, itemTotals };
}

/** Section50Report -> Section50Response: the pivoted columns go back to the "employee-section" total map. */
function section50Shape(d: any) {
  const rows = list(d.rows);
  const employeeColumnTotals: Record<string, number> = {};
  const employees = rows.map((r) => {
    const code = text(r.code);
    list(r.amounts).forEach((v, i) => (employeeColumnTotals[`k:${code}-${i + 5}`] = amount(v)));
    employeeColumnTotals[`k:${code}-17`] = amount(r.taxDeducted);
    return { code, ename: text(r.name), desig: text(r.designation), tin: text(r.tin), taxDeduction: amount(r.cumulativeDeduction) };
  });
  // the API already carried the previous challan forward, so every employee gets a row of its own
  const taxChallans = rows.map((r) => ({ emp_code: text(r.code), challan_no: text(r.challanNo), challan_date: text(r.challanDate), bank: text(r.bankName), total_amt: amount(r.challanAmount) }));

  return { companyName: d.companyName, reportHeader: d.reportHeader, dateFrom: periodDate(d.monthLabel), dateTo: periodDate(d.monthLabel), hasRecords: !d.noRecord, employees, employeeColumnTotals, taxChallans };
}

/** VerticalReport -> VerticalResponse. */
function verticalShape(d: any, byCostCenter: boolean) {
  return {
    companyName: d.companyName,
    period: [d.monthOrPeriod, d.period].filter(Boolean).join(' '),
    rows: list(d.rows).map((r) =>
      byCostCenter
        ? { costcenter_code: r.costCenterCode, costcenter: r.costCenter, cat: r.category, item: r.item, s_code: r.subCode, sub_code: r.costCenterSubCode, amt: amount(r.amount) }
        : { emp_code: r.employeeCode, ename: r.employeeName, desig: r.designation, cat: r.category, item: r.item, amt: amount(r.amount) },
    ),
  };
}

/** What a report with no data (a 404 of the API) looks like to the screens. */
function emptyReport(slug: string, withCostCenter: boolean) {
  const none = { salaryComponents: [], deductionComponents: [], itemTotals: {}, hasRecords: false };
  if (slug.startsWith('vertical')) return { companyName: '', period: '', rows: [] };
  if (slug === 'section-50') return { employees: [], employeeColumnTotals: {}, taxChallans: [], hasRecords: false };
  if (slug === 'location-cost-center-summary') return { ...none, branches: [], costcenters: [], branchComponentTotals: {}, branchCostcenterComponentTotals: {} };
  if (slug === 'cost-center-detailed' && !withCostCenter) return { ...none, costcenters: [], employees: [], costcenterComponentTotals: {}, costcenterEmployeeComponentTotals: {} };
  return { ...none, employees: [], employeeComponentTotals: {} };
}

// ---- the entry screen
const REPORT_EVENTS: Record<string, number> = {
  salary_sheet_one_employee: 10, salary_sheet_all_employee_detailed: 11, salary_sheet_cost_center_detailed: 12, salary_sheet_cost_center_summary: 13,
  salary_sheet_location_detailed: 14, salary_sheet_location_summary: 15, salary_sheet_division_detailed: 16, salary_sheet_local_staff_detailed: 17,
  salary_sheet_expatriate_staff_detailed: 18, salary_sheet_section_50: 19, salary_sheet_vertical_cost_center_summary: 20, salary_sheet_vertical_employee_report: 21,
  salary_sheet_location_cost_center_summary: 22, salary_sheet_all_employee_segregated_tax: 23,
};

on('GET', /^\/admin\/salary-reports$/, async (_m, _r, http) => {
  const [years, divisions, locations, costCenters, cats, currencies, month, access] = await Promise.all([
    soft(get(http, `${RP}/filters/income-years`), []),
    soft(get(http, `${RP}/filters/divisions`), []),
    soft(get(http, `${RP}/filters/locations`), []),
    soft(get(http, `${RP}/filters/cost-centers`), []),
    soft(get(http, `${RP}/filters/emp-categories`), []),
    soft(get(http, `${RP}/filters/currencies`), []),
    soft<any>(get(http, `${RP}/filters/current-month`), null),
    soft(get(http, `${RP}/access`), []),
  ]);
  const allowed = list(access);

  return {
    data: {
      divisions: list(divisions).map((d) => ({ div_name: d.divisionName, div_code: d.divisionCode })),
      locations: list(locations).map((l) => ({ branch_name: l.branchName, branch_code: l.branchCode })),
      costCenters: list(costCenters).map((c) => ({ name: c.costcenterName, code: c.costcenterCode })),
      incomeYears: list(years),
      employeeCategories: list(cats),
      currencies: list(currencies),
      defaultPeriod: month?.currentDate ? text(month.currentDate).slice(0, 7) : null,
      reportAccess: Object.fromEntries(Object.entries(REPORT_EVENTS).map(([key, event]) => [key, allowed.some((a) => a.webReportId === event && a.reportSelect)])),
    },
  };
});

// ---- employee search / picker (the employee lists of the employee screens; the job-info list when the role has no basic-info menu)
async function reportEmployees(http: AxiosInstance) {
  try {
    return list(await get(http, `${EB}/employees`)).map((e) => ({ code: text(e.employeeCode), ename: text(e.employeeName), desig: text(e.employeeDesignation), dept: text(e.employeeDepartment) || null }));
  } catch {
    return list(await get(http, `${EJ}/employees`)).map((e) => ({ code: text(e.employeeCode), ename: text(e.employeeName), desig: text(e.employeeDesignation), dept: text(e.dept) || null }));
  }
}

on('GET', /^\/admin\/salary-reports\/employees\/search$/, async (_m, r, http) => {
  const code = text(r.params?.code).trim().toLowerCase();
  const found = (await reportEmployees(http)).find((e) => e.code.toLowerCase() === code);
  return { data: { employee: found ? { code: found.code, ename: found.ename, desig: found.desig } : null } };
});

on('GET', /^\/admin\/salary-reports\/employees$/, async (_m, r, http) => {
  const term = text(r.params?.search).trim().toLowerCase();
  const pageSize = Number(r.params?.pageSize ?? 25);
  const page = Number(r.params?.page ?? 1);
  const rows = (await reportEmployees(http)).filter((e) => !term || `${e.code} ${e.ename}`.toLowerCase().includes(term)).sort((a, b) => a.ename.localeCompare(b.ename));
  return { data: { employees: rows.slice((page - 1) * pageSize, page * pageSize), total: rows.length, page, pageSize, lastPage: Math.max(1, Math.ceil(rows.length / pageSize)) } };
});

// ---- the 14 reports
on('GET', /^\/admin\/salary-reports\/([a-z0-9-]+)$/, async (m, r, http) => {
  const slug = m[1];
  const p = r.params ?? {};
  const period = { from: text(p.date_from), to: text(p.date_to) };
  const options = { sortOrder: p.sort_order === '1', groupItem: p.group_item === '1' };
  const sheet = async (reportId: number, extra: Record<string, unknown> = {}) => sheetShape(await get(http, `${RP}/salary-sheet`, { ...period, ...options, reportId, ...extra }));
  const nameOf = async (path: string, codeKey: string, nameKey: string, code: unknown) => text(list(await soft(get(http, `${RP}/filters/${path}`), [])).find((x) => x[codeKey] === code)?.[nameKey]);

  try {
    switch (slug) {
      case 'one-employee':
        return { data: await sheet(1, { empCode: text(p.employee_code).trim() }) };
      case 'all-employee-detailed':
        return { data: await sheet(2, { currency: p.currency }) };
      case 'all-employee-segregated-tax':
        return { data: await sheet(11, { empCat: p.emp_cat }) };
      case 'cost-center-detailed':
        if (p.cost_center) {
          return { data: await sheet(3, { costCenterCode: p.cost_center, costCenterName: await nameOf('cost-centers', 'costcenterCode', 'costcenterName', p.cost_center), currency: p.currency }) };
        }
        return { data: hierarchyShape(await get(http, `${RP}/cost-center-detailed`, { ...period, ...options, currency: p.currency }), 'cost-center') };
      case 'cost-center-summary':
        return { data: await sheet(4, { currency: p.currency }) };
      case 'location-detailed':
        return { data: await sheet(5, { locationCode: p.location, locationName: await nameOf('locations', 'branchCode', 'branchName', p.location), empCat: p.emp_cat }) };
      case 'location-summary':
        return { data: await sheet(6, { empCat: p.emp_cat }) };
      case 'division-detailed':
        return { data: await sheet(7, { divisionCode: p.division, divisionName: await nameOf('divisions', 'divisionCode', 'divisionName', p.division), empCat: p.emp_cat }) };
      case 'local-staff-detailed':
        return { data: await sheet(8, { empCat: p.emp_cat }) };
      case 'expatriate-staff-detailed':
        return { data: await sheet(9, { empCat: p.emp_cat }) };
      case 'location-cost-center-summary':
        return { data: hierarchyShape(await get(http, `${RP}/location-costcenter-summary`, { ...period, ...options, empCat: p.emp_cat }), 'location') };
      case 'section-50':
        return { data: section50Shape(await get(http, `${RP}/section-50`, { ...period, incomeYear: p.income_year })) };
      case 'vertical-cost-center-summary':
        return { data: verticalShape(await get(http, `${RP}/vertical-cost-center-summary`, period), true) };
      case 'vertical-employee-report':
        return { data: verticalShape(await get(http, `${RP}/vertical-employee`, period), false) };
      default:
        throw new ApiError(NOT_YET, 404, 'NOT_FOUND');
    }
  } catch (e) {
    // "No salary has been processed yet" / "No data for the selected period" are an empty report, not a failure
    if (isStatus(e, 404) && (e as ApiError).message !== NOT_YET) return { data: emptyReport(slug, !!p.cost_center) };
    if (isStatus(e, 403)) throw new ApiError('Your role is not allowed to open this report.', 403, 'FORBIDDEN');
    throw e;
  }
});

// ---- cost analysis (variance report)
on('GET', /^\/admin\/cost-analysis-report$/, async (_m, _r, http) => {
  try {
    const d = await get(http, `${RP}/cost-analysis/defaults`);
    return { data: { dateFrom: text(d.from), dateTo: text(d.to) } };
  } catch (e) {
    if (isStatus(e, 404)) return { data: { dateFrom: '', dateTo: '' } };
    throw e;
  }
});

on('GET', /^\/admin\/cost-analysis-report\/report$/, async (_m, r, http) => {
  try {
    const d = await get(http, `${RP}/cost-analysis`, { from: r.params?.DateFrom, to: r.params?.DateTo });

    return {
      data: {
        companyName: d.companyName ?? null,
        startPeriod: periodDate(d.periodFrom),
        endPeriod: periodDate(d.periodTo),
        salaryComponents: components(d.salaryColumns, CAT_SALARY),
        deductionComponents: components(d.deductionColumns, CAT_DEDUCTION),
        rows: list(d.rows).map((x) => ({
          code: text(x.code), ename: text(x.name), desig: text(x.designation),
          salary: list(x.salary).map(amount), salaryTotal: amount(x.salarySubTotal),
          deductions: list(x.deductions).map(amount), deductionTotal: amount(x.deductionSubTotal), net: amount(x.netPayable),
        })),
      },
    };
  } catch (e) {
    if (isStatus(e, 403)) throw new ApiError('Your role is not allowed to open this report.', 403, 'FORBIDDEN');
    throw e;
  }
});

// ---- change report (audit log)
/** AuditLogReport -> the screen's AuditReport: status NotApprove (awaiting approval) / True (approved) / False (not yet approved) / NoRecord. */
function auditShape(d: any, type: string) {
  if (d.status === 'awaitingApproval') return { status: 'NotApprove', message: d.message, type, rows: [] };
  if (d.status === 'noRecord') return { status: 'NoRecord', message: d.message, type, rows: [] };
  const status = d.approved ? 'True' : 'False';

  if (type === 'M') {
    const columns = list<string>(d.changeColumns);
    return {
      status, type, columns,
      rows: list(d.changeRows).map((row) => ({
        emp_code: text(row.code), emp_name: text(row.name),
        changes: Object.fromEntries(columns.map((c, i) => [c, row.cells?.[i] ? { original: row.cells[i].original, new: row.cells[i].new } : null])),
      })),
    };
  }

  // new employees: the API gives four tables (one row per employee in each); the screen shows one field list per employee
  const tabs = list(d.tabs);
  const first = tabs[0];
  const firstCols = list<string>(first?.columns);
  const rows = list(first?.rows).map((_row, i) => {
    const fields: Record<string, unknown> = {};
    for (const tab of tabs) {
      list<string>(tab.columns).forEach((c, j) => {
        const name = c.trim();
        if (!['Select all', 'SN', 'Code', 'Name'].includes(name) && !(name in fields)) fields[name] = tab.rows?.[i]?.[j];
      });
    }
    return { emp_code: text(first.rows[i][firstCols.indexOf('Code')]), emp_name: text(first.rows[i][firstCols.indexOf('Name')]), fields };
  });
  return { status, type, rows };
}

on('GET', /^\/admin\/audit-log$/, async (_m, r, http) => {
  const months = Object.fromEntries(list<string>(await get(http, `${ALR}/months`)).map((name, i) => [String(i + 1), name]));
  const q = r.params ?? {};
  if (!q.event_type) return { data: { months, report: null, comments: [], reportType: '' } };

  const params = { eventType: q.event_type, incomeYear: q.income_year, month: q.month };
  const [report, comments] = await Promise.all([get(http, `${ALR}/report`, params), soft(get(http, `${ALR}/comments`, params), [])]);

  return {
    data: {
      months,
      report: auditShape(report, text(q.event_type)),
      comments: list(comments).map((c) => ({ Comments: text(c.comment), UserName: text(c.userName), DateTime: legacyDate(c.commentsTime), is_mine: !!c.status })),
      reportType: text(q.event_type),
    },
  };
});

on('POST', /^\/admin\/audit-log\/archive$/, async (_m, r, http) => {
  await post(http, `${ALR}/approve`, { eventType: r.body?.event_type, incomeYear: r.body?.income_year, month: r.body?.month });
  return { data: null, message: 'Report Approved' };
});

on('POST', /^\/admin\/audit-log\/comments$/, async (_m, r, http) => {
  await post(http, `${ALR}/comments`, { eventType: r.body?.report_type, incomeYear: r.body?.income_year, month: r.body?.month, comment: r.body?.comment });
  return { data: null, message: 'Comment added successfully.' };
});

// ---- Section 50 mapping
on('GET', /^\/admin\/section-50-mapping$/, async (_m, _r, http) => ({
  data: { components: list((await get(http, '/admin/section50-mapping')).components).map((c) => ({ code: text(c.componentCode), name: text(c.componentName), section150: Number(c.section150) || 0 })) },
}));

on('POST', /^\/admin\/section-50-mapping$/, async (_m, r, http) => {
  await post(http, '/admin/section50-mapping', list(r.body).map((c) => ({ componentCode: c.ComponentCode, section150: Number(c.Section150) || 0 })));
  return { data: null, message: 'Section 50 mapping saved.' };
});

// ------------------------------------------------------------------ member home and reports (api/member/reports)
// The reports themselves are PDFs: the screens download `<report>.pdf` (see pdf-routes.ts). The call below is only the check the
// screens make first; the server's own message (not allowed / no data / awaiting approval) is shown by the PDF view.
on('GET', /^\/member\/dashboard$/, async (_m, _r, http) => {
  const d = await get(http, '/member/reports/home');
  const months = list(d.months).map((x: any) => ({ value: Number(x.value), text: text(x.text) }));
  const index = months.findIndex((x) => x.value === Number(d.defaultMonth));
  const a = d.access ?? {};
  return {
    data: {
      incomeYears: list(d.incomeYears).map(text),
      months,
      selectedMonthIndex: index >= 0 ? index : null,
      pfYears: list(d.pfYears).map((x: any) => (typeof x === 'object' ? text(x.pfYear ?? x.PFYear ?? x.text) : text(x))),
      flags: {
        payslip: !!a.payslip,
        details: !!a.employeeDetails,
        investment: !!a.investmentLetter,
        tax_montly: !!a.taxComputationMonthly,
        tax_yearly: !!a.taxComputationYearly,
        salary_certificate: !!a.salaryCertificate,
        pdf: !!a.otherReports,
        pfcertificate: !!a.pfCertificate,
        costtothecompany: !!a.costToTheCompany,
      },
      notification: d.notification ?? null,
    },
  };
});

/** The published PDFs of the employee; the file is fetched with the session (openPublishedPdf), so `pdf_url` is the API path. */
const publishedPdfs = async (http: AxiosInstance, base: string, params?: Record<string, unknown>) => {
  try {
    const rows = list(await get(http, `${base}/pdfs`, params));
    return rows.map((p: any) => ({ description: text(p.description), pdf_url: `${base}/pdfs/${p.id}/file`, edited_date: p.createdDate ?? null }));
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return null;
    throw e;
  }
};
on('GET', /^\/member\/pdfs$/, async (_m, _r, http) => ({ data: { pdfs: await publishedPdfs(http, '/member/reports') } }));

on('GET', /^\/member\/reports\/(payslip|employee-details|salary-certificate|pf-certificate|investment-letter|tax-computation\/monthly|tax-computation\/yearly|cost-to-the-company)$/, async () => ({ data: { available: true } }));

// ------------------------------------------------------------------ admin home (api/admin/home-reports)
const HOME = '/admin/home-reports';
/** Report key of the app -> report name inside api/admin/home-reports. */
const HOME_REPORT: Record<string, string> = {
  payslip: 'payslip',
  details: 'employee-details',
  investment: 'investment',
  tax_yearly: 'tax-yearly',
  tax_montly: 'tax-monthly',
  salary_certificate: 'salary-certificate',
  pfcertificate: 'pf-certificate',
  costtothecompany: 'cost-to-the-company',
};

on('GET', /^\/admin\/home$/, async (_m, _r, http) => {
  const [f, access] = await Promise.all([get(http, `${HOME}/filters`), get(http, '/admin/reports/access').catch(() => [])]);
  const visible = list(access).filter((a: any) => a.reportSelect).map((a: any) => text(a.action));
  return {
    data: {
      months: list(f.months).map((x: any) => ({ value: Number(x.value), text: text(x.text) })),
      incomeYears: list(f.incomeYears).map(text),
      pfYears: list(f.pfYears).map((x: any) => (typeof x === 'object' ? text(x.pfYear ?? x.PFYear ?? x.text) : text(x))),
      departments: list(f.departments).map(text),
      costCenters: list(f.costCenters).map((c: any) => ({ value: text(c.costcenterCode), text: text(c.costcenterName) })),
      employeeCategories: list(f.empCategories).map(text),
      visibleActions: visible,
      allowedActions: visible,
    },
  };
});

/** The employee picker: the first 1000 employees of the company (the API has no search), filtered here. */
let employeeCache: { at: number; rows: any[] } | null = null;
on('GET', /^\/admin\/employees\/search$/, async (_m, r, http) => {
  if (!employeeCache || Date.now() - employeeCache.at > 60_000) employeeCache = { at: Date.now(), rows: list(await get(http, `${HOME}/employees`, { type: 1 })) };
  const term = text(r.params?.term).trim().toLowerCase();
  const hits = employeeCache.rows.filter((e: any) => `${e.code} ${e.ename} ${e.desig} ${e.dept}`.toLowerCase().includes(term)).slice(0, 50);
  return { data: hits.map((e: any) => ({ code: text(e.code), name: text(e.ename), designation: e.desig ?? null, department: e.dept ?? null })) };
});

on('GET', /^\/admin\/home\/employee$/, async (_m, r, http) => {
  try {
    const e = await get(http, `${HOME}/employee/${encodeURIComponent(text(r.params?.empcode))}`);
    return { data: { code: text(e.employeeCode), name: text(e.employeeName), designation: text(e.employeeDesignation) } };
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return { data: null };
    throw e;
  }
});

on('GET', /^\/admin\/home\/pdfs$/, async (_m, r, http) => ({ data: { pdfs: await publishedPdfs(http, HOME, { empCode: r.params?.empcode }) } }));

/** The checks a report screen makes first: the single report is only "available" (its message, if any, is the PDF's); a scope gets the employees. */
on('GET', /^\/admin\/reports\/(payslip|employee-details|investment-letter|tax-computation\/yearly|tax-computation\/monthly|salary-certificate|pf-certificate|cost-to-the-company)$/, async () => ({ data: { available: true } }));

on('GET', /^\/admin\/home\/list\/([a-z_]+)$/, async (m, r, http) => {
  const report = HOME_REPORT[m[1]];
  if (!report) throw fail('Unknown report.');
  const p = r.params ?? {};
  const scope = { type: p.type, value: p.value };
  try {
    const rows =
      report === 'employee-details'
        ? list(await get(http, `${HOME}/employees`, scope)).map((x: any) => x.code)
        : list(await get(http, `${HOME}/${report}/employees`, { incomeYear: p.income_year, pfYear: p.pf_year, month: p.month, ...scope })).map((x: any) => x.employeeCode ?? x.code);
    return { data: { codes: rows.map(text) } };
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return { data: { codes: null } };
    throw e;
  }
});

// ------------------------------------------------------------------ payroll history
/** A null date arrives as 0001-01-01 (DateTime.MinValue): show nothing for it. */
const dateOrBlank = (v: unknown) => (!v || text(v).startsWith('0001') ? '' : legacyDate(v));
const payrollHistory = (h: any) => ({
  Id: h.id,
  CalYear: text(h.calYear),
  Month: text(h.month),
  CompRef: text(h.compRef),
  TimeRef: text(h.timeRef),
  Status: h.status ? 'Active' : 'Inactive',
  PayrollStatus: text(h.payrollStatus),
  Creator: text(h.creator),
  CreationDate: dateOrBlank(h.creationDate),
  Remarks: text(h.remarks),
  ReviewerName: text(h.reviewerName),
  ReviewDate: dateOrBlank(h.reviewDate),
  RemarksByReviewer: text(h.remarksByReviewer),
  ApproverName: text(h.approverName),
  ApprovedDate: dateOrBlank(h.approvedDate),
  RemarksByApprover: text(h.remarksByApprover),
});
on('GET', /^\/admin\/payroll-history$/, async (_m, _r, http) => ({ data: { rows: list(await get(http, '/admin/payroll-history')).map(payrollHistory) } }));
on('GET', /^\/admin\/payroll-history\/(\d+)$/, async (m, _r, http) => ({ data: { history: payrollHistory(await get(http, `/admin/payroll-history/${m[1]}`)) } }));

// ------------------------------------------------------------------ salary approval (creator / reviewer / approver = api/admin/salary-workflow)
type ApprovalPage = 'creator' | 'reviewer' | 'approver';
const STAGE: Record<ApprovalPage, { api: string; title: string }> = {
  creator: { api: 'creation', title: 'Salary Sheet Summary For Request' },
  reviewer: { api: 'review', title: 'Salary Sheet Summary For Review' },
  approver: { api: 'approval', title: 'Salary Sheet Summary For Approval' },
};
/** The period of the page last opened: the buttons post only the remarks, the API wants the period again. */
const approvalPeriod: Partial<Record<ApprovalPage, { from: string; to: string }>> = {};
const money = (v: unknown) => Number(v ?? 0).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

on('GET', /^\/admin\/salary-approval\/(creator|reviewer|approver)$/, async (m, r, http) => {
  const page = m[1] as ApprovalPage;
  const from = text(r.params?.date_from);
  const to = text(r.params?.date_to);
  const base = { page, heading: STAGE[page].title, title: STAGE[page].title, companyName: null as string | null, startPeriod: from, endPeriod: to, data: [] as any[], table: '' };
  if (!from || !to) return { data: { ...base, table: 'Select the period.' } };
  approvalPeriod[page] = { from, to };
  try {
    const d = await get(http, `/admin/salary-workflow/${STAGE[page].api}`, { from, to });
    const rows = list(d.rows).map((x: any) => ({ Currency: text(x.currency), TotalEmpCount: Number(x.employeeCount ?? 0), TotalSalary: money(x.amount), Amount: money(x.amount) }));
    const currency = text(r.params?.currency);
    const shown = currency ? rows.filter((x) => x.Currency === currency) : rows;
    return {
      data: { ...base, companyName: d.companyName ?? null, startPeriod: text(d.periodFrom) || from, endPeriod: text(d.periodTo) || to, data: shown, table: shown.length === 0 ? text(d.message) || 'No Data found.' : '' },
    };
  } catch (e) {
    // 403 (no permission / no data) and 404 (no salary yet) carry the page's message
    if (e instanceof ApiError && (e.status === 403 || e.status === 404)) return { data: { ...base, table: e.message } };
    throw e;
  }
});

const approvalBody = (page: ApprovalPage, remarks: unknown) => {
  const period = approvalPeriod[page];
  if (!period) throw fail('Open the page and choose the period first.');
  return { from: period.from, to: period.to, remarks: text(remarks) };
};
on('POST', /^\/admin\/salary-approval\/creator\/request$/, async (_m, r, http) => {
  const res = await post(http, '/admin/salary-workflow/creation/request', approvalBody('creator', r.body?.Remarks));
  return { data: null, message: msg(res, 'Payroll Request submitted successfully to Review/Approve') };
});
on('POST', /^\/admin\/salary-approval\/(reviewer|approver)\/approval$/, async (m, r, http) => {
  const page = m[1] as ApprovalPage;
  const reject = !!r.body?.Reprocess;
  const remarks = text(r.body?.Remarks).trim();
  if (reject && !remarks) throw fail('Reason of reprocess.', 'Remarks');
  const path = `/admin/salary-workflow/${STAGE[page].api}/${reject ? 'reject' : 'approve'}`;
  const res = await post(http, path, approvalBody(page, r.body?.Remarks));
  return { data: null, message: msg(res, 'Done.') };
});

// ------------------------------------------------------------------ PF year
const MONTH_NAMES = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
/** "July, 2024" (the picker text of the screens) -> { month: 7, year: 2024 }. */
const monthYear = (v: unknown) => {
  const m = text(v).match(/^([A-Za-z]+),\s*(\d{4})$/);
  const month = m ? MONTH_NAMES.findIndex((n) => n.toLowerCase() === m[1].toLowerCase()) + 1 : 0;
  return m && month > 0 ? { month, year: Number(m[2]) } : null;
};
on('GET', /^\/admin\/pf-year$/, async (_m, _r, http) => {
  const d = await get(http, '/admin/pf-year');
  return { data: { currentYear: d.currentYear ? text(d.currentYear.pfYear) : null } };
});
on('POST', /^\/admin\/pf-year$/, async (_m, r, http) => {
  const from = monthYear(r.body?.DateFrom);
  const to = monthYear(r.body?.DateTo);
  if (!from || !to) throw fail('Select a PF Year .');
  const res = await post(http, '/admin/pf-year', { startMonth: from.month, startYear: from.year, endMonth: to.month, endYear: to.year });
  return { data: null, message: msg(res) };
});
on('POST', /^\/admin\/pf-year\/advance$/, async (_m, _r, http) => ({ data: null, message: msg(await post(http, '/admin/pf-year/next')) }));

// ------------------------------------------------------------------ PF balance upload / profit allocation
const PF_API: Record<string, string> = { 'pf-balance-upload': '/admin/pf-balance-upload', 'pf-profit-allocation': '/admin/pf-profit-upload' };
/** What the preview read, kept until it is saved: the API saves the rows it is given, the screens only hold a token. */
const pfStash = new Map<string, { rows: { code: string; amount: number }[] }>();
let pfCounter = 0;

on('GET', /^\/admin\/(pf-balance-upload|pf-profit-allocation)$/, async (m, _r, http) => {
  const d = await get(http, PF_API[m[1]]);
  const items = list(d.items).map(text);
  return {
    data: {
      pfYears: list(d.pfYears).map((y: any) => ({ PFYear: typeof y === 'object' ? text(y.pfYear ?? y.PFYear ?? y.text) : text(y) })),
      fields: Object.fromEntries(items.map((i) => [i, i])),
      ...(m[1] === 'pf-profit-allocation' ? { months: Object.fromEntries(list(d.months).map((x: any) => [text(x.value), text(x.text)])) } : {}),
    },
  };
});
on('POST', /^\/admin\/(pf-balance-upload|pf-profit-allocation)\/preview$/, async (m, r, http) => {
  const form = new FormData();
  if (r.file) form.append('file', { uri: r.file.uri, name: r.file.name, type: r.file.type } as unknown as Blob);
  form.append('worksheet', text(r.fields?.work_sheet));
  form.append('empCol', text(r.fields?.emp_col));
  form.append('valueCol', text(r.fields?.value_col));
  const d = (await http.post(`${PF_API[m[1]]}/read`, form, { headers: { 'Content-Type': 'multipart/form-data' } })).data;
  const rows = list(d.rows);
  pfCounter += 1;
  const token = `pf-${Date.now()}-${pfCounter}`;
  pfStash.set(token, { rows: rows.filter((x: any) => x.valid).map((x: any) => ({ code: text(x.code), amount: Number(x.amount) })) });
  return {
    data: {
      token,
      rows: rows.map((x: any) => ({ employee_code: text(x.code), name: x.name ?? null, designation: x.designation ?? null, value: Number(x.amount), valid: !!x.valid })),
    },
  };
});
on('POST', /^\/admin\/(pf-balance-upload|pf-profit-allocation)$/, async (m, r, http) => {
  const stash = pfStash.get(text(r.body?.token));
  if (!stash || stash.rows.length === 0) throw fail('Read a file first.');
  const res = await post(http, `${PF_API[m[1]]}/save`, {
    item: text(r.body?.field),
    pfYear: text(r.body?.pf_year),
    ...(m[1] === 'pf-profit-allocation' ? { month: Number(r.body?.month) } : {}),
    rows: stash.rows,
  });
  pfStash.delete(text(r.body?.token));
  const errors = list(res.errors).map(text);
  return { data: null, message: errors.length ? `${msg(res, 'Saved.')} ${errors.length} row(s) failed: ${errors.slice(0, 5).join('; ')}` : msg(res, 'Saved.') };
});

// ------------------------------------------------------------------ salary / deduction components (groups, mapping, sorting)
const COMP_GROUPS: Record<string, string> = { salary: '/admin/salary-component-groups', deduction: '/admin/deduction-component-groups' };
const COMP_SETUP: Record<string, string> = { salary: '/admin/salary-components', deduction: '/admin/deduction-components' };
const group = (g: any) => ({ id: g.id, group_id: text(g.groupId), group_name: text(g.groupName) });

on('GET', /^\/admin\/(salary|deduction)-components\/groups$/, async (m, _r, http) => ({ data: { groups: list(await get(http, COMP_GROUPS[m[1]])).map(group) } }));
on('POST', /^\/admin\/(salary|deduction)-components\/groups$/, async (m, r, http) => {
  const res = await post(http, COMP_GROUPS[m[1]], { id: Number(r.body?.id ?? 0), groupId: text(r.body?.group_id), groupName: text(r.body?.group_name) });
  return { data: null, message: msg(res, 'Saved.') };
});
on('DELETE', /^\/admin\/(salary|deduction)-components\/groups$/, async (m, r, http) => {
  const res = await post(http, `${COMP_GROUPS[m[1]]}/delete`, { groupId: text(r.body?.group_id) });
  return { data: null, message: msg(res, 'Deleted.') };
});
on('GET', /^\/admin\/(salary|deduction)-components\/mapping$/, async (m, r, http) => {
  const d = await get(http, `${COMP_SETUP[m[1]]}/mapping`, { groupId: r.params?.group_id });
  return {
    data: {
      groups: list(d.groups).map(group),
      components: list(d.components).map((c: any) => ({ comp_code: text(c.componentCode), comp_name: text(c.componentName), selected: !!c.selected })),
    },
  };
});
on('POST', /^\/admin\/(salary|deduction)-components\/mapping$/, async (m, r, http) => {
  const res = await post(http, `${COMP_SETUP[m[1]]}/mapping`, { groupId: text(r.body?.group_id), componentCodes: list(r.body?.component_codes).map(text) });
  return { data: { group_id: text(r.body?.group_id) }, message: msg(res, 'Saved.') };
});
on('GET', /^\/admin\/(salary|deduction)-components\/sorting$/, async (m, _r, http) => {
  const d = await get(http, `${COMP_SETUP[m[1]]}/sorting`);
  return {
    data: {
      groups: list(d.groups).map(group),
      components: list(d.components).map((c: any) => ({
        comp_code: text(c.componentCode),
        comp_name: text(c.componentName),
        s_code: text(c.subCode),
        sname: text(c.sortName),
        comp_sl: Number(c.sl ?? 0),
        group_id: c.groupId ?? null,
      })),
    },
  };
});
on('POST', /^\/admin\/(salary|deduction)-components\/sorting$/, async (m, r, http) => {
  const components = list(r.body?.rows).map((x: any) => ({ componentCode: text(x.component_code), componentName: '', sortName: '', subCode: text(x.sub_code), sl: Number(x.sl), groupId: x.group_id ? text(x.group_id) : null }));
  const res = await post(http, `${COMP_SETUP[m[1]]}/sorting`, { components });
  return { data: null, message: msg(res, 'Saved.') };
});

// ------------------------------------------------------------------ instant message (api/admin/instant-message)
on('GET', /^\/admin\/instant-message$/, async (_m, _r, http) => {
  const d = await get(http, '/admin/instant-message/filters');
  return { data: { departments: list(d.departments).map(text), costCenters: list(d.costCenters).map((c: any) => ({ value: text(c.costcenterCode), text: text(c.costcenterName) })) } };
});
on('GET', /^\/admin\/instant-message\/employees$/, async (_m, r, http) => {
  try {
    const rows = list(await get(http, '/admin/instant-message/employees', { type: r.params?.type, value: r.params?.value }));
    return { data: rows.map((e: any) => ({ code: text(e.code), ename: text(e.ename), desig: text(e.desig), dept: text(e.dept), mobile: text(e.mobile) })) };
  } catch (e) {
    if (e instanceof ApiError && e.status === 404) return { data: [] };
    throw e;
  }
});
/** The API names the receivers by employee code (it takes the name and the number from the database), so the screen sends the code with them. */
on('POST', /^\/admin\/instant-message\/send$/, async (_m, r, http) => {
  const rows = list(r.body?.employees);
  const res = await post(http, '/admin/instant-message/send', { employeeCodes: rows.map((e: any) => text(e.code)), message: text(rows[0]?.description) });
  return { data: { message: msg(res, 'Message sent.') } };
});

// ------------------------------------------------------------------ upload excel (api/admin/upload-excel)
const UX = '/admin/upload-excel';
const UX_MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
/** The workbook the API keeps for each upload: what the screens ask again (sheet names, file name, the lists of the page). */
const workbooks = new Map<string, { fileName: string; sheets: string[]; page?: any }>();

async function uploadWorkbook(http: AxiosInstance, r: AdaptRequest) {
  const form = new FormData();
  if (r.file) form.append('file', { uri: r.file.uri, name: r.file.name, type: r.file.type } as unknown as Blob);
  const d = (await http.post(`${UX}/upload`, form, { headers: { 'Content-Type': 'multipart/form-data' } })).data;
  const book = { fileName: text(d.fileName), sheets: list(d.sheets).map(text) };
  workbooks.set(text(d.uploadId), book);
  return { token: text(d.uploadId), ...book };
}

/** The lists of the "update by column" page: information types, the field names of each, the income years, the month names. */
async function uploadLists(http: AxiosInstance) {
  const infoTypes = list(await get(http, `${UX}/info-types`)).map(text);
  const fieldNames: Record<string, string[]> = {};
  for (const t of infoTypes) fieldNames[t] = list(await get(http, `${UX}/fields`, { infoType: t }).catch(() => [])).map(text);
  const incomeYears = list(await get(http, `${UX}/income-years`).catch(() => [])).map(text);
  return { infoTypes, monthNames: UX_MONTHS, incomeYears, fieldNames };
}

on('POST', /^\/admin\/upload-excel\/data\/upload$/, async (_m, r, http) => {
  const book = await uploadWorkbook(http, r);
  const page = await uploadLists(http);
  workbooks.get(book.token)!.page = page;
  return { data: { ...book, form: [], rows: null, ...page } };
});

on('POST', /^\/admin\/upload-excel\/data\/read$/, async (_m, r, http) => {
  const b = r.body ?? {};
  const token = text(b.token);
  const rows = list(
    await post(http, `${UX}/read`, {
      uploadId: token,
      workSheetName: text(b.work_sheet),
      infoType: text(b.info_type),
      fieldName: b.field_name ? text(b.field_name) : null,
      employeeCodeCol: Number(b.code_col),
      valueCol: Number(b.value_col),
      incomeYear: b.income_year ? text(b.income_year) : null,
      processedMonth: b.processed_month ? text(b.processed_month) : null,
    }),
  );
  const book = workbooks.get(token) ?? { fileName: '', sheets: [text(b.work_sheet)] };
  const page = book.page ?? (await uploadLists(http));
  return {
    data: {
      token,
      fileName: book.fileName,
      sheets: book.sheets,
      form: { work_sheet: b.work_sheet, info_type: b.info_type, field_name: b.field_name, code_col: b.code_col, value_col: b.value_col, income_year: b.income_year, processed_month: b.processed_month },
      rows: rows.map((x: any) => ({ Id: x.id, EmployeeCode: text(x.employeeCode), EmployeeName: text(x.employeeName), EmployeeDesignation: text(x.employeeDesignation), FieldValue: text(x.fieldValue), Status: !!x.status })),
      ...page,
    },
  };
});

on('POST', /^\/admin\/upload-excel\/data\/save$/, async (_m, r, http) => {
  const res = await post(http, `${UX}/save`, { uploadId: text(r.body?.token) });
  return { data: null, message: Number(res?.count) > 0 ? `Saved Employee Information. (${res.count} record(s))` : 'Saved Employee Information.' };
});

// new employees: the API reads the fixed template into four tables; the screen shows one line per employee
on('POST', /^\/admin\/upload-excel\/sheets$/, async (_m, r, http) => ({ data: await uploadWorkbook(http, r) }));
on('POST', /^\/admin\/upload-excel\/preview$/, async (_m, r, http) => {
  const token = text(r.body?.token);
  const book = workbooks.get(token);
  const sheetName = book?.sheets[Number(r.body?.sheet ?? 0)] ?? '';
  const d = await post(http, `${UX}/read-new-employee`, { uploadId: token, workSheetName: sheetName });
  const first = list(d.tabs)[0] ?? { columns: [], rows: [] };
  const codeAt = Math.max(0, list(first.columns).findIndex((c: any) => /^code$/i.test(text(c).trim())));
  const rows = list(first.rows).map((row: any, i: number) => ({
    row_number: i + 1,
    employee_code: text(row?.[codeAt]),
    cells: list(row).map((v: any) => ({ value: v ?? null, expected_type: '', is_valid: true })),
  }));
  return { data: { token, rows, invalidCount: 0, columnCount: list(first.columns).length, sheetName } };
});
on('POST', /^\/admin\/upload-excel\/confirm$/, async (_m, r, http) => {
  const res = await post(http, `${UX}/save-new-employee`, { uploadId: text(r.body?.token) });
  return { data: { count: Number(res?.count ?? 0) }, message: `Imported ${Number(res?.count ?? 0)} employee(s).` };
});
