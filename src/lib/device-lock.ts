import * as LocalAuthentication from 'expo-local-authentication';

/**
 * The phone's own screen lock, as WhatsApp's app lock uses it: fingerprint / face first, and the phone's PIN, pattern or
 * password when the biometric fails or is not set up (the fallback is on).
 */

/** The phone has some screen lock (a biometric, or a PIN / pattern / password) the app can ask for. */
export async function isDeviceLockAvailable(): Promise<boolean> {
  try {
    return (await LocalAuthentication.getEnrolledLevelAsync()) !== LocalAuthentication.SecurityLevel.NONE;
  } catch {
    return false;
  }
}

export type UnlockResult = { success: true } | { success: false; cancelled: boolean };

/** Asks for fingerprint / face, falling back to the phone's PIN. A cancel is not a failed attempt. */
export async function unlockWithDevice(promptMessage = 'Unlock BCSHRS'): Promise<UnlockResult> {
  try {
    const result = await LocalAuthentication.authenticateAsync({ promptMessage, disableDeviceFallback: false });

    if (result.success) {
      return { success: true };
    }

    return { success: false, cancelled: ['user_cancel', 'app_cancel', 'system_cancel'].includes(result.error) };
  } catch {
    return { success: false, cancelled: false };
  }
}
