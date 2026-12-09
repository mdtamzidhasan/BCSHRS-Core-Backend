import { Ionicons } from '@expo/vector-icons';
import { useState } from 'react';
import { FlatList, Modal, Pressable, StyleSheet, View } from 'react-native';

import { useReduceMotion } from '@/hooks/use-reduce-motion';
import { palette, radius, spacing } from '@/theme/tokens';

import { AppText } from './app-text';
import { Button } from './button';

export interface Option<T extends string | number = string> {
  label: string;
  value: T;
}

interface Props<T extends string | number> {
  label?: string;
  value: T | null | undefined;
  options: Option<T>[];
  onChange: (value: T) => void;
  placeholder?: string;
  error?: string;
  disabled?: boolean;
  /** The name of the field when the visible label is not enough (a table cell: "Group for <component>"). */
  accessibilityLabel?: string;
}

/** A drop-down: the field shows the chosen label; tapping opens a bottom sheet list. */
export function SelectField<T extends string | number>({ label, value, options, onChange, placeholder = 'Select', error, disabled, accessibilityLabel }: Props<T>) {
  const [open, setOpen] = useState(false);
  const reduceMotion = useReduceMotion();
  const selected = options.find((option) => option.value === value);
  // a blank visual label (" ", kept only to line a field up with its neighbour) is not a name
  const visibleLabel = label?.trim() || undefined;
  const sheetTitle = visibleLabel ?? accessibilityLabel ?? placeholder;

  return (
    <View style={styles.wrap}>
      {label ? (
        <AppText variant="label" style={styles.label} accessibilityElementsHidden importantForAccessibility="no">
          {label}
        </AppText>
      ) : null}
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={`${accessibilityLabel ?? visibleLabel ?? placeholder}:${selected?.label ?? 'none selected'}${error ? `, error: ${error}` : ''}`}
        accessibilityHint="Opens a list of choices"
        accessibilityState={{ disabled: !!disabled }}
        disabled={disabled}
        onPress={() => setOpen(true)}
        style={[styles.box, !!error && styles.errored, disabled && styles.disabled]}>
        {/* no numberOfLines: a long choice wraps instead of being cut off at large text sizes (WCAG 1.4.4) */}
        <AppText tone={selected ? 'default' : 'muted'} style={styles.value}>
          {selected?.label ?? placeholder}
        </AppText>
        <Ionicons name="chevron-down" size={18} color={palette.textMuted} />
      </Pressable>
      {error ? (
        <AppText variant="caption" tone="danger" style={styles.message} accessibilityRole="alert" accessibilityLiveRegion="polite">
          {error}
        </AppText>
      ) : null}

      <Modal visible={open} transparent animationType={reduceMotion ? 'none' : 'slide'} onRequestClose={() => setOpen(false)}>
        <Pressable style={styles.backdrop} onPress={() => setOpen(false)} accessibilityRole="button" accessibilityLabel="Close list" />
        <View style={styles.sheet} accessibilityViewIsModal>
          {/* the backdrop is hidden from VoiceOver by accessibilityViewIsModal, so the sheet has its own Close button */}
          <View style={styles.sheetTop}>
            <AppText variant="subheading" style={styles.sheetTitle}>
              {sheetTitle}
            </AppText>
            <Button title="Close" variant="ghost" size="sm" block={false} onPress={() => setOpen(false)} />
          </View>
          <FlatList
            data={options}
            keyExtractor={(option) => String(option.value)}
            ListEmptyComponent={<AppText tone="muted">No options available.</AppText>}
            renderItem={({ item }) => (
              <Pressable
                accessibilityRole="radio"
                accessibilityLabel={item.label}
                accessibilityState={{ selected: item.value === value }}
                onPress={() => {
                  onChange(item.value);
                  setOpen(false);
                }}
                style={styles.option}>
                <AppText weight={item.value === value ? 'bold' : 'regular'} tone={item.value === value ? 'primary' : 'default'} style={styles.value}>
                  {item.label}
                </AppText>
                {item.value === value ? <Ionicons name="checkmark" size={18} color={palette.primary} /> : null}
              </Pressable>
            )}
          />
        </View>
      </Modal>
    </View>
  );
}

const styles = StyleSheet.create({
  wrap: { marginBottom: spacing.md },
  label: { marginBottom: spacing.xs },
  box: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    minHeight: 48,
    backgroundColor: palette.surface,
    borderWidth: 1,
    borderColor: palette.borderStrong,
    borderRadius: radius.md,
    paddingHorizontal: spacing.md,
    gap: spacing.sm,
  },
  errored: { borderColor: palette.danger },
  disabled: { opacity: 0.55 },
  value: { flex: 1 },
  message: { marginTop: spacing.xs },
  backdrop: { flex: 1, backgroundColor: palette.overlay },
  sheet: {
    maxHeight: '60%',
    backgroundColor: palette.surface,
    borderTopLeftRadius: radius.lg,
    borderTopRightRadius: radius.lg,
    padding: spacing.lg,
  },
  sheetTop: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: spacing.sm, marginBottom: spacing.sm },
  sheetTitle: { flex: 1 },
  option: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    minHeight: 48,
    paddingVertical: spacing.md,
    borderBottomWidth: StyleSheet.hairlineWidth,
    borderBottomColor: palette.border,
  },
});
