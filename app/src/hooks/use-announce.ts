import { useEffect, useRef } from 'react';
import { AccessibilityInfo, Platform } from 'react-native';

/**
 * Reads a status message out when it changes (WCAG 4.1.3). iOS has no live region, so the message is announced here;
 * Android gets the `accessibilityLiveRegion="polite"` prop on the text itself. Pass null/undefined when nothing is shown.
 */
export function useAnnounce(message: string | null | undefined) {
  const previous = useRef<string | null | undefined>(undefined);

  useEffect(() => {
    if (message && message !== previous.current && Platform.OS === 'ios') {
      AccessibilityInfo.announceForAccessibility(message);
    }

    previous.current = message;
  }, [message]);
}
