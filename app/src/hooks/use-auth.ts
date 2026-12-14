import { useRouter } from 'expo-router';

import { logout as logoutRequest, logoutAllDevices } from '@/api/auth';
import { endSession } from '@/api/client';
import { queryClient } from '@/api/query-client';
import { useSession } from '@/store/session';

/** The auth context for screens: who is logged in, in which area, and the logout action. */
export function useAuth() {
  const status = useSession((state) => state.status);
  const area = useSession((state) => state.area);
  const user = useSession((state) => state.user);
  const router = useRouter();

  const logout = async () => {
    await logoutRequest();
    queryClient.clear();
    await endSession(null);
    router.replace('/login');
  };

  /** Ends every sign-in of the user (all phones and browsers); throws when the server could not do it. */
  const logoutAll = async () => {
    await logoutAllDevices();
    queryClient.clear();
    await endSession('You logged out of all devices.');
    router.replace('/login');
  };

  return { status, area, user, isAuthenticated: status === 'authenticated', logout, logoutAll };
}
