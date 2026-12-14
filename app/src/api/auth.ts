import { api, http } from './client';
import { ApiError } from './errors';
import { secureStorage, type Area, type StoredUser } from '@/lib/secure-storage';
import { useSession } from '@/store/session';

/** The names the API uses for the channels — capitalised, and sent back as they are. */
export type OtpChannel = 'Email' | 'Mobile';

/** LoginResult / AdminLoginResult of the ASP.NET Core API (the status enum arrives as a number, or as its name). */
interface LoginResponse {
  status: number | string;
  message: string;
  challengeId?: string;
  channels?: { channel: OtpChannel; available: boolean; masked?: string | null }[];
  resetRequestId?: string;
  tokens?: TokenResponse;
}

/** TokenResult (member) / AdminTokenResult (admin). */
interface TokenResponse {
  accessToken: string;
  refreshToken: string;
  user: { id?: string; userName: string; fullName?: string; companyCode?: string | null; role?: string; roles?: string[] };
}

export type LoginResult =
  | { kind: 'session' }
  | { kind: 'otp'; area: Area; challengeId: string; channels: OtpChannel[] }
  /** The member's password is older than 90 days: `requestId` opens the reset-password screen. */
  | { kind: 'expired'; area: Area; requestId: string };

const base = (area: Area) => (area === 'admin' ? '/admin/auth' : '/auth');
const statusOf = (s: number | string) => (typeof s === 'number' ? ['OtpRequired', 'PasswordExpired', 'InvalidCredentials', 'NotApproved', 'Locked', 'Authenticated'][s] : s);

/** Stores the tokens (secure storage first, then the in-memory session the route guard watches). */
async function startSession(area: Area, data: TokenResponse): Promise<void> {
  const u = data.user;
  const user: StoredUser = {
    id: u.id ?? u.userName,
    username: u.userName,
    company: u.companyCode ? { code: u.companyCode } : null,
    role: u.role ?? u.roles?.[0] ?? null,
  };

  await secureStorage.saveSession({ accessToken: data.accessToken, refreshToken: data.refreshToken ?? null, area, user });
  useSession.getState().setSession({ area, accessToken: data.accessToken, refreshToken: data.refreshToken ?? null, user });
}

/** Login for a member (username + password) or an admin (company code + username + password), with or without OTP. */
export async function login(area: Area, credentials: { username: string; password: string; company_code?: string }): Promise<LoginResult> {
  const body = area === 'admin'
    ? { companyCode: credentials.company_code, userName: credentials.username, password: credentials.password }
    : { userName: credentials.username, password: credentials.password };
  const res = (await http.post<LoginResponse>(`${base(area)}/login`, body, { skipAuth: true })).data;

  switch (statusOf(res.status)) {
    case 'OtpRequired':
      return { kind: 'otp', area, challengeId: res.challengeId as string, channels: (res.channels ?? []).filter((c) => c.available).map((c) => c.channel) };
    case 'PasswordExpired':
      if (area === 'member' && res.resetRequestId) return { kind: 'expired', area, requestId: res.resetRequestId };
      // The admin has no reset link yet: the forgot-password flow gives one.
      throw new ApiError(res.message || 'Your password has expired. Use "Forgot password" to set a new one.', 401, 'PASSWORD_EXPIRED');
    case 'Authenticated':
      if (res.tokens) {
        await startSession(area, res.tokens);
        return { kind: 'session' };
      }
  }

  throw new ApiError(res.message || 'Login failed.', 401, 'LOGIN_FAILED');
}

export async function sendOtp(area: Area, challengeId: string, channel: OtpChannel): Promise<string | null> {
  await http.post(`${base(area)}/otp/send`, { challengeId, channel }, { skipAuth: true });

  return `A security code has been sent by ${channel}.`;
}

export async function verifyOtp(area: Area, challengeId: string, code: string): Promise<void> {
  const response = await http.post<TokenResponse>(`${base(area)}/otp/verify`, { challengeId, code }, { skipAuth: true });

  await startSession(area, response.data);
}

/** The identity check the app runs when it returns to the foreground (also proves the token and the company are still valid). */
export async function fetchMe(area: Area) {
  const me = await api.get<{ user: { id?: string; userName: string; companyCode?: string; role?: string } }>(`${base(area)}/me`);

  return { ...me, data: { user: { id: me.data.user.id ?? me.data.user.userName, username: me.data.user.userName }, company: me.data.user.companyCode ? { code: me.data.user.companyCode } : undefined, role: me.data.user.role ?? null } };
}

/**
 * "Log out of all devices" (2026-12-14, same as the web): ends every sign-in of this user on the server - this phone, other phones, every browser.
 * Throws when the server did not do it (no network, …), so the screen can say so and the user stays signed in.
 */
export async function logoutAllDevices(): Promise<void> {
  const { area } = useSession.getState();

  if (area) {
    await http.post(`${base(area)}/logout-all`);
  }
}

export async function logout(): Promise<void> {
  const { area, refreshToken } = useSession.getState();

  try {
    if (area && refreshToken) {
      await http.post(`${base(area)}/logout`, { refreshToken });
    }
  } catch {
    // The session ends locally either way.
  }
}
