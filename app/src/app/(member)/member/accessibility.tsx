import { Stack } from 'expo-router';

import { AccessibilityStatement } from '@/features/settings/accessibility-statement';

export default function MemberAccessibility() {
  return (
    <>
      <Stack.Screen options={{ title: 'Accessibility' }} />
      <AccessibilityStatement />
    </>
  );
}
