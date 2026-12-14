import { QueryClientProvider } from '@tanstack/react-query';
import { Stack } from 'expo-router';
import * as SplashScreen from 'expo-splash-screen';
import { StatusBar } from 'expo-status-bar';
import { useEffect } from 'react';
import { StyleSheet, View } from 'react-native';
import { SafeAreaProvider } from 'react-native-safe-area-context';

import { endSession } from '@/api/client';
import { queryClient } from '@/api/query-client';
import { PrivacyGuard } from '@/components/layout/privacy-guard';
import { SideMenu } from '@/components/layout/side-menu';
import { ToastHost } from '@/components/ui/toast';
import { isDeviceLockAvailable } from '@/lib/device-lock';
import { secureStorage } from '@/lib/secure-storage';
import { useSession } from '@/store/session';

SplashScreen.preventAutoHideAsync();

/**
 * Reads the stored session once at start; until it is known the splash screen stays up. Opening the app from scratch
 * starts locked (fingerprint / face / phone PIN) when the app lock is on — like WhatsApp, the stored login is not enough.
 */
async function restoreSession() {
  const stored = await secureStorage.loadSession();

  if (!stored) {
    useSession.getState().markUnauthenticated();

    return;
  }

  useSession.getState().setSession({ area: stored.area, accessToken: stored.accessToken, refreshToken: stored.refreshToken, user: stored.user });

  if (!(await secureStorage.getBiometricLock())) {
    return;
  }

  if (await isDeviceLockAvailable()) {
    useSession.getState().setLocked(true);
  } else if (await secureStorage.getStaySignedIn()) {
    // The phone's screen lock was removed since: a long session is not safe without it.
    await endSession('Your phone has no screen lock any more. Please log in again.');
  }
}

export default function RootLayout() {
  const status = useSession((state) => state.status);
  const area = useSession((state) => state.area);
  const locked = useSession((state) => state.locked);
  // While the app lock (PrivacyGuard) is up, the screens behind it are hidden from TalkBack / VoiceOver (WCAG 4.1.2):
  // accessibilityViewIsModal on the lock is iOS-only. Read-only use of the session state; the lock logic is unchanged.
  const hideBehindLock = status === 'authenticated' && locked;

  useEffect(() => {
    void restoreSession().finally(() => SplashScreen.hideAsync());
  }, []);

  // A finished session must not leave the previous user's cached data behind.
  useEffect(() => {
    if (status === 'unauthenticated') {
      queryClient.clear();
    }
  }, [status]);

  if (status === 'booting') {
    return null;
  }

  return (
    <QueryClientProvider client={queryClient}>
      <SafeAreaProvider>
        <StatusBar style="dark" />
        <View
          style={styles.fill}
          importantForAccessibility={hideBehindLock ? 'no-hide-descendants' : 'auto'}
          accessibilityElementsHidden={hideBehindLock}>
          <Stack screenOptions={{ headerShown: false }}>
            <Stack.Protected guard={status === 'unauthenticated'}>
              <Stack.Screen name="(auth)" />
            </Stack.Protected>
            <Stack.Protected guard={status === 'authenticated' && area === 'admin'}>
              <Stack.Screen name="(admin)" />
            </Stack.Protected>
            <Stack.Protected guard={status === 'authenticated' && area === 'member'}>
              <Stack.Screen name="(member)" />
            </Stack.Protected>
          </Stack>
        </View>
        <SideMenu />
        <ToastHost />
        <PrivacyGuard />
      </SafeAreaProvider>
    </QueryClientProvider>
  );
}

const styles = StyleSheet.create({
  fill: { flex: 1 },
});
