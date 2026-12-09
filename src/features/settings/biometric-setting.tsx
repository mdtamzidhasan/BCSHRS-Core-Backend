import { Ionicons } from '@expo/vector-icons';
import { useEffect, useState } from 'react';
import { Pressable, StyleSheet, View } from 'react-native';

import { setPersistentSession } from '@/api/client';
import { AppText } from '@/components/ui/app-text';
import { Card } from '@/components/ui/card';
import { SwitchRow } from '@/components/ui/misc';
import { toast } from '@/components/ui/toast';
import { isDeviceLockAvailable, unlockWithDevice } from '@/lib/device-lock';
import { LOCK_TIMEOUTS_MS, secureStorage } from '@/lib/secure-storage';
import { palette, radius, spacing } from '@/theme/tokens';

const TIMEOUT_LABELS: Record<number, string> = { 0: 'Immediately', 60_000: 'After 1 minute', 1_800_000: 'After 30 minutes', 3_600_000: 'After 1 hour' };

/**
 * The app lock, as in WhatsApp: fingerprint / face — or the phone's PIN, pattern or password — to open the app, with the
 * time the app may stay away before it asks again. "Stay signed in" keeps the login on this phone (the server session is
 * long-lived), so no password or OTP is asked until the user logs out; it needs the app lock, which guards it.
 */
export function BiometricSetting() {
  const [available, setAvailable] = useState(false);
  const [lockOn, setLockOn] = useState(true);
  const [timeoutMs, setTimeoutMs] = useState(0);
  const [stayOn, setStayOn] = useState(false);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    void (async () => {
      setAvailable(await isDeviceLockAvailable());
      setLockOn(await secureStorage.getBiometricLock());
      setTimeoutMs(await secureStorage.getLockTimeoutMs());
      setStayOn(await secureStorage.getStaySignedIn());
    })();
  }, []);

  /** Switches the server session back to the short one; false when that could not be done (the long session stays). */
  const endStaySignedIn = async (): Promise<boolean> => {
    if ((await setPersistentSession(false)) === null) {
      return false;
    }

    await secureStorage.setStaySignedIn(false);
    setStayOn(false);

    return true;
  };

  const changeLock = async (value: boolean) => {
    setBusy(true);

    try {
      if (!value && stayOn && !(await endStaySignedIn())) {
        toast.error('Could not turn off Stay signed in. Check your connection and try again.');

        return;
      }

      await secureStorage.setBiometricLock(value);
      setLockOn(value);

      if (!value && stayOn) {
        toast.info('Stay signed in was turned off with the app lock.');
      }
    } finally {
      setBusy(false);
    }
  };

  const changeStay = async (value: boolean) => {
    setBusy(true);

    try {
      if (!value) {
        if (await endStaySignedIn()) {
          toast.info('You will be asked for your password again after the session ends.');
        } else {
          toast.error('Could not turn off Stay signed in. Check your connection and try again.');
        }

        return;
      }

      if (!(await unlockWithDevice('Confirm it is you')).success) {
        return;
      }

      const granted = await setPersistentSession(true);

      if (granted === null) {
        toast.error('Could not turn on Stay signed in. Check your connection and try again.');
      } else if (!granted) {
        toast.error('Stay signed in is not available right now.');
      } else {
        await secureStorage.setStaySignedIn(true);
        setStayOn(true);
        toast.success('You stay signed in on this phone. Unlock the app with your fingerprint or PIN.');
      }
    } finally {
      setBusy(false);
    }
  };

  const chooseTimeout = async (ms: number) => {
    setTimeoutMs(ms);
    await secureStorage.setLockTimeoutMs(ms);
  };

  return (
    <Card>
      <SwitchRow
        label="App lock"
        description={available ? 'Ask for fingerprint, face or your phone PIN when opening the app.' : 'Set a screen lock (PIN, pattern, fingerprint or face) on this phone to use the app lock.'}
        value={available && lockOn}
        disabled={!available || busy}
        onChange={(value) => void changeLock(value)}
      />

      {available && lockOn ? (
        <View style={styles.block}>
          <AppText variant="caption" tone="muted">
            Lock
          </AppText>
          <View style={styles.chips} accessibilityRole="radiogroup" accessibilityLabel="Lock after">
            {LOCK_TIMEOUTS_MS.map((ms) => {
              const selected = timeoutMs === ms;

              return (
                <Pressable
                  key={ms}
                  accessibilityRole="radio"
                  accessibilityLabel={TIMEOUT_LABELS[ms]}
                  accessibilityState={{ checked: selected }}
                  onPress={() => void chooseTimeout(ms)}
                  style={[styles.chip, selected && styles.chipActive]}>
                  {/* the check mark shows the chosen time without relying on colour (WCAG 1.4.1) */}
                  {selected ? <Ionicons name="checkmark" size={14} color={palette.white} accessibilityElementsHidden importantForAccessibility="no" /> : null}
                  <AppText variant="caption" weight="medium" style={selected ? styles.chipTextActive : undefined}>
                    {TIMEOUT_LABELS[ms]}
                  </AppText>
                </Pressable>
              );
            })}
          </View>
        </View>
      ) : null}

      <SwitchRow
        label="Stay signed in"
        description={
          available && lockOn
            ? 'Keep me signed in on this phone. No password or OTP until I log out (or the app is unused for 30 days).'
            : 'Turn on the app lock first. It protects your payroll data while you stay signed in.'
        }
        value={stayOn}
        disabled={!available || !lockOn || busy}
        onChange={(value) => void changeStay(value)}
      />
    </Card>
  );
}

const styles = StyleSheet.create({
  block: { gap: spacing.sm, paddingVertical: spacing.sm },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: spacing.sm },
  chip: { flexDirection: 'row', alignItems: 'center', gap: spacing.xs, minHeight: 48, justifyContent: 'center', borderWidth: 1, borderColor: palette.borderStrong, borderRadius: radius.md, paddingHorizontal: spacing.md, paddingVertical: spacing.xs },
  chipActive: { backgroundColor: palette.primary, borderColor: palette.primary },
  chipTextActive: { color: palette.white },
});
