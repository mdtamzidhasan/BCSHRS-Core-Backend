import { Modal, Pressable, StyleSheet, View } from 'react-native';

import { useReduceMotion } from '@/hooks/use-reduce-motion';
import { palette, radius, spacing } from '@/theme/tokens';

import { AppText } from './app-text';
import { Button } from './button';

interface Props {
  visible: boolean;
  title: string;
  message?: string;
  confirmLabel?: string;
  destructive?: boolean;
  loading?: boolean;
  onConfirm: () => void;
  onCancel: () => void;
}

/** Asks before a delete or any action that cannot be undone. */
export function ConfirmDialog({ visible, title, message, confirmLabel = 'Confirm', destructive, loading, onConfirm, onCancel }: Props) {
  const reduceMotion = useReduceMotion();

  return (
    <Modal visible={visible} transparent animationType={reduceMotion ? 'none' : 'fade'} onRequestClose={onCancel}>
      <View style={styles.backdrop}>
        {/* the dismiss area behind the dialog: a tap outside closes it; hidden from screen readers so the buttons stay reachable */}
        <Pressable style={StyleSheet.absoluteFill} onPress={onCancel} accessible={false} importantForAccessibility="no" />
        <View style={styles.dialog} accessibilityViewIsModal>
          <AppText variant="subheading">{title}</AppText>
          {message ? (
            <AppText tone="muted" style={styles.message}>
              {message}
            </AppText>
          ) : null}
          <View style={styles.actions}>
            <Button title="Cancel" variant="secondary" block={false} onPress={onCancel} style={styles.action} />
            <Button title={confirmLabel} variant={destructive ? 'danger' : 'primary'} block={false} loading={loading} onPress={onConfirm} style={styles.action} />
          </View>
        </View>
      </View>
    </Modal>
  );
}

const styles = StyleSheet.create({
  backdrop: { flex: 1, backgroundColor: palette.overlay, alignItems: 'center', justifyContent: 'center', padding: spacing.xl },
  dialog: { width: '100%', maxWidth: 420, backgroundColor: palette.surface, borderRadius: radius.lg, padding: spacing.xl },
  message: { marginTop: spacing.sm },
  actions: { flexDirection: 'row', justifyContent: 'flex-end', gap: spacing.sm, marginTop: spacing.xl },
  action: { minWidth: 96 },
});
