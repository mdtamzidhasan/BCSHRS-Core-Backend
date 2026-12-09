import { Stack } from 'expo-router';

import { AccessibilityStatement } from '@/features/settings/accessibility-statement';

export default function AdminAccessibility() {
  return (
    <>
      <Stack.Screen options={{ title: 'Accessibility' }} />
      <AccessibilityStatement />
    </>
  );
}
