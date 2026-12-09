import { StyleSheet, View } from 'react-native';

import { useAnnounce } from '@/hooks/use-announce';
import { spacing } from '@/theme/tokens';

import { AppText } from './app-text';
import { TextField } from './text-field';
import { ViewToggle, type ViewMode } from './view-toggle';

interface Props {
  search: string;
  onSearch: (text: string) => void;
  label?: string;
  placeholder?: string;
  mode: ViewMode;
  onMode: (mode: ViewMode) => void;
  /** Rows left after the search; while a search is typed it is shown and read out (WCAG 4.1.3). */
  resultCount?: number;
}

/** The bar above a list that can be searched and shown either as cards or as a table: search box + Card | Table switch. */
export function ListToolbar({ search, onSearch, label = 'Search', placeholder, mode, onMode, resultCount }: Props) {
  const countText = search.trim() && resultCount !== undefined ? `${resultCount} result(s)` : null;
  useAnnounce(countText);

  return (
    <View style={styles.wrap}>
      <TextField label={label} value={search} onChangeText={onSearch} placeholder={placeholder} autoCorrect={false} returnKeyType="search" />
      {countText ? (
        <AppText variant="caption" tone="muted" accessibilityLiveRegion="polite">
          {countText}
        </AppText>
      ) : null}
      <ViewToggle value={mode} onChange={onMode} />
    </View>
  );
}

const styles = StyleSheet.create({
  wrap: { gap: spacing.xs, marginBottom: spacing.md },
});
