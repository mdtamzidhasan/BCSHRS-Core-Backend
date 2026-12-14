// Shapes of the ASP.NET Core API (BCSHRS-ASPDOTNETCore). Property names are camelCase (System.Text.Json default).

export type Area = 'member' | 'admin'

/** LoginStatus enum of the API. It is serialised as a number (no JsonStringEnumConverter), a string is accepted too. */
export const LoginStatus = {
  OtpRequired: 0,
  PasswordExpired: 1,
  InvalidCredentials: 2,
  NotApproved: 3,
  Locked: 4,
  Authenticated: 5,
} as const
const statusNames = Object.keys(LoginStatus) as (keyof typeof LoginStatus)[]

export function statusOf(raw: number | string): keyof typeof LoginStatus {
  return typeof raw === 'number' ? statusNames[raw] : (raw as keyof typeof LoginStatus)
}

export interface ChannelInfo { channel: string; available: boolean; masked: string | null }

export interface MemberUser {
  id: string
  userName: string
  email: string | null
  companyCode: string | null
  domain: string | null
  employeeId: string | null
  roles: string[]
}

export interface AdminUser {
  userName: string
  fullName: string
  companyCode: string
  domain: string
  companyProfileId: number
  role: string
  employeeCode: string | null
  email: string | null
}

export type AuthUser = MemberUser | AdminUser

export interface RoleMenu {
  menuId: number
  active: boolean
  canCreate: boolean
  canUpdate: boolean
  canDelete: boolean
  menuName: string | null
  menuLocation: string | null
}

export interface TokenResult<U = AuthUser> {
  accessToken: string
  expiresInSeconds: number
  refreshToken: string
  refreshExpiresInSeconds: number
  user: U
}

export interface LoginResult {
  status: number | string
  message: string
  challengeId?: string | null
  channels?: ChannelInfo[] | null
  resetRequestId?: string | null
  tokens?: TokenResult<AdminUser> | null // admin only (already verified today)
}

export interface MeResponse<U = AuthUser> { user: U; menus: RoleMenu[] | null }

export interface Captcha { challengeId: string; question: string }
