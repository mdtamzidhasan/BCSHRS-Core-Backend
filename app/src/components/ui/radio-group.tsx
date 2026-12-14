import { Pressable, StyleSheet, View } from 'react-native';

import { palette, spacing } from '@/theme/tokens';

import { AppText } from './app-text';
import type { Option } from './select-field';

interface Props<T extends string | number> {
  label?: string;
  /** Screen-reader name of the group when no visible `label` is shown (WCAG 1.3.1 / 4.1.2). */
  accessibilityLabel?: string;
  value: T | null | undefined;
  options: Option<T>[];
  onChange: (value: T) => void;
  error?: string;
}

/** Radio buttons that wrap onto as many rows as needed (Single Employee / All Employee / Department …). */
export function RadioGroup<T extends string | number>({ label, accessibilityLabel, value, options, onChange, error }: Props<T>) {
  return (
    <View style={styles.wrap} accessibilityRole="radiogroup" accessibilityLabel={label ?? accessibilityLabel}>
      {label ? (
        <AppText variant="label" style={styles.label} accessibilityElementsHidden importantForAccessibility="no">
          {label}
        </AppText>
      ) : null}
      <View style={styles.row}>
        {options.map((option) => {
          const selected = option.value === value;

          return (
            <Pressable
              key={String(option.value)}
              accessibilityRole="radio"
              accessibilityLabel={option.label}
              accessibilityState={{ selected }}
              onPress={() => onChange(option.value)}
              style={styles.option}>
              <View style={[styles.circle, selected && styles.circleSelected]}>{selected ? <View style={styles.dot} /> : null}</View>
              <AppText style={styles.text}>{option.label}</AppText>
            </Pressable>
          );
        })}
      </View>
      {error ? (
        <AppText variant="caption" tone="danger" accessibilityRole="alert" accessibilityLiveRegion="polite">
          {error}
        </AppText>
      ) : null}
    </View>
  );
}

const styles = StyleSheet.create({
  wrap: { marginBottom: spacing.md },
  label: { marginBottom: spacing.xs },
  row: { flexDirection: 'row', flexWrap: 'wrap', columnGap: spacing.lg, rowGap: spacing.sm },
  option: { flexDirection: 'row', alignItems: 'center', gap: spacing.sm, minHeight: 48 },
  circle: { width: 20, height: 20, borderRadius: 10, borderWidth: 2, borderColor: palette.textMuted, alignItems: 'center', justifyContent: 'center' },
  circleSelected: { borderColor: palette.accent },
  dot: { width: 10, height: 10, borderRadius: 5, backgroundColor: palette.accent },
  text: { fontSize: 14 },
});
