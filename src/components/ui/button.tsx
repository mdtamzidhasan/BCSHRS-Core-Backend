import { Ionicons } from '@expo/vector-icons';
import { ActivityIndicator, Pressable, StyleSheet, View, type StyleProp, type ViewStyle } from 'react-native';

import { palette, radius, spacing } from '@/theme/tokens';

import { AppText } from './app-text';

type Variant = 'primary' | 'info' | 'secondary' | 'danger' | 'ghost';
type Size = 'sm' | 'md';

interface Props {
  title: string;
  onPress?: () => void;
  variant?: Variant;
  size?: Size;
  icon?: keyof typeof Ionicons.glyphMap;
  loading?: boolean;
  disabled?: boolean;
  /** Stretch to the container width (default). Turn off for inline buttons. */
  block?: boolean;
  style?: StyleProp<ViewStyle>;
  /** The name read out for the button; defaults to the title. Set it when several buttons share one title (a "Details" per row). */
  accessibilityLabel?: string;
}

/** The one button of the app: teal primary, blue info (card "Details"), outline, danger and text-only. */
export function Button({ title, onPress, variant = 'primary', size = 'md', icon, loading, disabled, block = true, style, accessibilityLabel }: Props) {
  const inactive = disabled || loading;
  const colors = palettes[variant];

  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={accessibilityLabel ?? title}
      accessibilityState={{ disabled: !!inactive, busy: !!loading }}
      disabled={inactive}
      onPress={onPress}
      style={({ pressed }) => [
        styles.base,
        size === 'sm' ? styles.sm : styles.md,
        block ? styles.block : styles.inline,
        { backgroundColor: colors.background, borderColor: colors.border },
        pressed && styles.pressed,
        inactive && styles.disabled,
        style,
      ]}>
      {/* the label stays while busy (a spinner-only button has no name); the spinner is decorative and hidden from screen readers */}
      <View style={styles.content}>
        {loading ? (
          <ActivityIndicator color={colors.text} size="small" accessible={false} importantForAccessibility="no" accessibilityElementsHidden />
        ) : icon ? (
          <Ionicons name={icon} size={size === 'sm' ? 15 : 18} color={colors.text} accessibilityElementsHidden importantForAccessibility="no" />
        ) : null}
        <AppText weight="medium" style={{ color: colors.text, fontSize: size === 'sm' ? 13 : 15 }}>
          {title}
        </AppText>
      </View>
    </Pressable>
  );
}

const palettes: Record<Variant, { background: string; border: string; text: string }> = {
  primary: { background: palette.primary, border: palette.primary, text: palette.white },
  info: { background: palette.info, border: palette.info, text: palette.white },
  secondary: { background: palette.surface, border: palette.primary, text: palette.primary },
  danger: { background: palette.danger, border: palette.danger, text: palette.white },
  ghost: { background: 'transparent', border: 'transparent', text: palette.primary },
};

const styles = StyleSheet.create({
  base: { borderRadius: radius.md, borderWidth: 1, alignItems: 'center', justifyContent: 'center' },
  /** Both sizes are at least 48 dp high: the Android touch-target minimum (iOS asks for 44 pt). `sm` only has less padding / a smaller font. */
  md: { minHeight: 48, paddingHorizontal: spacing.lg },
  sm: { minHeight: 48, paddingHorizontal: spacing.md, borderRadius: radius.sm },
  block: { alignSelf: 'stretch' },
  inline: { alignSelf: 'flex-start' },
  content: { flexDirection: 'row', alignItems: 'center', gap: spacing.sm },
  pressed: { opacity: 0.85 },
  disabled: { opacity: 0.5 },
});
