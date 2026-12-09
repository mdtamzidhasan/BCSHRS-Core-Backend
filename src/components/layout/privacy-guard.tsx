import { BlurView } from 'expo-blur';
import { useCallback, useEffect, useRef, useState } from 'react';
import { AccessibilityInfo, AppState, StyleSheet, View } from 'react-native';

import { fetchMe, logout as logoutRequest } from '@/api/auth';
import { endSession } from '@/api/client';
import { Button } from '@/components/ui/button';
import { AppText } from '@/components/ui/app-text';
import { isDeviceLockAvailable, unlockWithDevice } from '@/lib/device-lock';
import { useAnnounce } from '@/hooks/use-announce';
import { secureStorage } from '@/lib/secure-storage';
import { useSession } from '@/store/session';
import { spacing } from '@/theme/tokens';

import { BrandMark } from './brand-mark';

/** This many failed unlocks in a row and the session ends: the account password (and OTP) is needed again. */
const MAX_FAILED_UNLOCKS = 5;

/**
 * Foreground privacy and session watch, mounted once over the whole app (the app lock of WhatsApp):
 *  - going to the background / app switcher covers the screen with a blur + wordmark so payroll figures are not visible;
 *  - coming back after the time the user chose (Immediately / 1 minute / 30 minutes / 1 hour), and opening the app from
 *    scratch, asks for fingerprint / face — or the phone's PIN, pattern or password when the biometric fails;
 *  - coming back also pings /auth/me, which proves the token and the company database are still valid (a 401 triggers the
 *    silent token refresh in the HTTP client; an unavailable tenant ends the session).
 */
export function PrivacyGuard() {
  const status = useSession((state) => state.status);
  const locked = useSession((state) => state.locked);
  const [covered, setCovered] = useState(false);
  const [authenticating, setAuthenticating] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const leftAt = useRef<number | null>(null);
  const authenticatingRef = useRef(false);
  const failedUnlocks = useRef(0);
  const prompted = useRef(false);
  const lockRef = useRef<View>(null);
  const showLock = status === 'authenticated' && locked && !covered;

  // the lock is a modal: when it appears, the screen reader moves to its message (WCAG 2.4.3 / 3.2.2), which reads it out
  // once (no extra announcement, so iOS does not read it twice)
  useEffect(() => {
    if (showLock && lockRef.current) {
      AccessibilityInfo.sendAccessibilityEvent(lockRef.current, 'focus');
    }
  }, [showLock]);
  useAnnounce(showLock ? error : null);

  /** Ends the session for good: the server forgets the refresh token too, so a stay-signed-in session cannot be reused. */
  const signOut = useCallback(async (reason: string | null) => {
    await logoutRequest();
    await endSession(reason);
  }, []);

  const unlock = useCallback(async () => {
    if (authenticatingRef.current) {
      return;
    }

    authenticatingRef.current = true;
    setAuthenticating(true);
    setError(null);

    try {
      const result = await unlockWithDevice();

      if (result.success) {
        failedUnlocks.current = 0;
        useSession.getState().setLocked(false);

        return;
      }

      if (!result.cancelled) {
        failedUnlocks.current += 1;

        if (failedUnlocks.current >= MAX_FAILED_UNLOCKS) {
          await signOut('Too many failed unlock attempts. Please log in again.');

          return;
        }

        setError('Could not verify it is you. Try again.');
      }
    } finally {
      authenticatingRef.current = false;
      setAuthenticating(false);
    }
  }, [signOut]);

  // The prompt opens once by itself each time the lock engages (app opened, or back after the chosen time); after a cancel the
  // Unlock button asks again.
  useEffect(() => {
    if (status === 'authenticated' && locked && !covered) {
      if (!prompted.current) {
        prompted.current = true;
        void unlock();
      }
    } else if (!locked) {
      prompted.current = false;
    }
  }, [status, locked, covered, unlock]);

  useEffect(() => {
    if (status !== 'authenticated') {
      return;
    }

    const subscription = AppState.addEventListener('change', async (next) => {
      // The system fingerprint / PIN dialog itself moves the app to "inactive" on some phones: that is not leaving the app.
      if (authenticatingRef.current) {
        return;
      }

      if (next !== 'active') {
        leftAt.current ??= Date.now();
        setCovered(true);

        return;
      }

      setCovered(false);

      const left = leftAt.current !== null;
      const awayMs = leftAt.current ? Date.now() - leftAt.current : 0;
      leftAt.current = null;

      const { area } = useSession.getState();

      if (area) {
        fetchMe(area).catch(() => undefined); // 401 → silent refresh or sign-out happens in the HTTP client
      }

      if (!left || useSession.getState().locked || !(await secureStorage.getBiometricLock())) {
        return;
      }

      if (awayMs < (await secureStorage.getLockTimeoutMs())) {
        return;
      }

      if (await isDeviceLockAvailable()) {
        useSession.getState().setLocked(true);
      } else if (await secureStorage.getStaySignedIn()) {
        // The phone's screen lock was removed: a long session is not safe without it.
        await signOut('Your phone has no screen lock any more. Please log in again.');
      }
    });

    return () => {
      subscription.remove();
      setCovered(false); // a finished session must not leave the cover on for the next login
    };
  }, [status, signOut]);

  if (status !== 'authenticated' || (!covered && !locked)) {
    return null;
  }

  return (
    <View style={StyleSheet.absoluteFill} pointerEvents="auto" accessibilityViewIsModal>
      <BlurView intensity={95} tint="light" style={StyleSheet.absoluteFill} />
      <View style={styles.center}>
        <BrandMark size={34} />
        {locked && !covered ? (
          <View style={styles.actions}>
            <View ref={lockRef} accessible accessibilityRole="header">
              <AppText tone="muted">BCSHRS is locked</AppText>
            </View>
            {error ? (
              <AppText variant="caption" tone="danger" accessibilityRole="alert" accessibilityLiveRegion="polite">
                {error}
              </AppText>
            ) : null}
            <Button title="Unlock" icon="finger-print" loading={authenticating} block={false} onPress={unlock} />
            <Button title="Log out" variant="ghost" block={false} onPress={() => void signOut('You logged out.')} />
          </View>
        ) : null}
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  center: { flex: 1, alignItems: 'center', justifyContent: 'center', gap: spacing.xl, backgroundColor: 'rgba(245,245,250,0.6)' },
  actions: { alignItems: 'center', gap: spacing.md },
});

