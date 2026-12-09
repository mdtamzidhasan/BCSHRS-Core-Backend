import { Ionicons } from '@expo/vector-icons';
import { useEffect, useState, type Ref } from 'react';
import { AccessibilityInfo, Platform, Pressable, StyleSheet, TextInput, View, type TextInputProps } from 'react-native';

import { palette, radius, spacing } from '@/theme/tokens';

import { AppText, MAX_FONT_SCALE } from './app-text';

interface Props extends Omit<TextInputProps, 'style'> {
  label?: string;
  /** The message the server gave for this field (422 `errors.<field>`). */
  error?: string;
  hint?: string;
  /** Adds the show / hide toggle of a password input. */
  password?: boolean;
  /** The inner TextInput (React 19 ref-as-prop), e.g. to move the screen reader to it. */
  ref?: Ref<TextInput>;
}

export function TextField({ label, error, hint, password, multiline, ref, ...input }: Props) {
  const [hidden, setHidden] = useState(!!password);
  const [focused, setFocused] = useState(false);

  // A new error message is read out at once (iOS has no live region; Android also gets accessibilityLiveRegion below).
  useEffect(() => {
    if (error && Platform.OS === 'ios') {
      AccessibilityInfo.announceForAccessibility(error);
    }
  }, [error]);

  return (
    <View style={styles.wrap}>
      {label ? (
        // the label is the input's accessibilityLabel (below): hide the visible copy so it is not read twice
        <AppText variant="label" style={styles.label} accessibilityElementsHidden importantForAccessibility="no">
          {label}
        </AppText>
      ) : null}
      <View style={[styles.box, focused && styles.focused, !!error && styles.errored]}>
        <TextInput
          {...input}
          ref={ref}
          accessibilityLabel={input.accessibilityLabel ?? (label ? (error ? `${label}, error: ${error}` : label) : undefined)}
          accessibilityHint={input.accessibilityHint ?? hint}
          multiline={multiline}
          secureTextEntry={hidden}
          maxFontSizeMultiplier={MAX_FONT_SCALE}
          autoCapitalize={input.autoCapitalize ?? 'none'}
          placeholderTextColor={palette.textMuted}
          onFocus={(event) => {
            setFocused(true);
            input.onFocus?.(event);
          }}
          onBlur={(event) => {
            setFocused(false);
            input.onBlur?.(event);
          }}
          style={[styles.input, multiline && styles.multiline]}
        />
        {password ? (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={hidden ? 'Show password' : 'Hide password'}
            onPress={() => setHidden((value) => !value)}
            hitSlop={8}
            style={styles.toggle}>
            <Ionicons name={hidden ? 'eye-outline' : 'eye-off-outline'} size={20} color={palette.textMuted} />
          </Pressable>
        ) : null}
      </View>
      {error ? (
        <AppText variant="caption" tone="danger" style={styles.message} accessibilityRole="alert" accessibilityLiveRegion="polite">
          {error}
        </AppText>
      ) : hint ? (
        <AppText variant="caption" tone="muted" style={styles.message}>
          {hint}
        </AppText>
      ) : null}
    </View>
  );
}

const styles = StyleSheet.create({
  wrap: { marginBottom: spacing.md },
  label: { marginBottom: spacing.xs },
  box: {
    flexDirection: 'row',
    alignItems: 'center',
    backgroundColor: palette.surface,
    borderWidth: 1,
    borderColor: palette.borderStrong,
    borderRadius: radius.md,
    paddingHorizontal: spacing.md,
  },
  focused: { borderColor: palette.primary },
  errored: { borderColor: palette.danger },
  input: { flex: 1, minHeight: 46, color: palette.text, fontSize: 15 },
  multiline: { minHeight: 96, textAlignVertical: 'top', paddingTop: spacing.md },
  message: { marginTop: spacing.xs },
  /** 48 x 48 dp touch area around the 20 dp eye icon. */
  toggle: { minWidth: 48, minHeight: 48, alignItems: 'center', justifyContent: 'center', marginRight: -spacing.md },
});
