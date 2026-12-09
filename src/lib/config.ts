import Constants from 'expo-constants';

/**
 * The ASP.NET Core API root (…/api, e.g. http://192.168.1.10:5223/api). Set EXPO_PUBLIC_API_URL (e.g. in .env) to point the app at
 * another server; on a real phone this must be the computer's LAN address (or a tunnel URL), never localhost.
 */
export const API_BASE_URL: string =
  process.env.EXPO_PUBLIC_API_URL ??
  (Constants.expoConfig?.extra?.apiUrl as string | undefined) ??
  'http://192.168.25.49:5223/api';

export const REQUEST_TIMEOUT_MS = 30_000;

/** Reports and lists stay fresh for this long before a silent background refetch. */
export const QUERY_STALE_MS = 5 * 60_000;
