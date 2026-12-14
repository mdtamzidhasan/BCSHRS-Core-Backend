import { useRouter } from 'expo-router';
import { StyleSheet, View } from 'react-native';

import { AppText } from '@/components/ui/app-text';
import { useAnnounce } from '@/hooks/use-announce';
import { Button } from '@/components/ui/button';
import { SwitchRow } from '@/components/ui/misc';
import { FormError } from '@/components/ui/state-views';
import { TextField } from '@/components/ui/text-field';
import { FlowShell } from '@/features/auth-flows/components/flow-shell';
import { useRegister } from '@/features/auth-flows/use-register';
import { spacing } from '@/theme/tokens';

/** Member registration with the math captcha. */
export default function RegisterScreen() {
  const router = useRouter();
  const r = useRegister(() => router.replace('/login'));
  const question = r.captcha.isFetching ? 'loading…' : (r.captcha.data ?? 'unavailable');
  // a refreshed question is read out (WCAG 4.1.3); iOS gets it from the hook, Android from the live region
  useAnnounce(!r.captcha.isFetching && r.captcha.data ? `Captcha question: ${r.captcha.data}` : null);
  // the terms error is not a TextField error, so it is read out here (WCAG 4.1.3)
  useAnnounce(r.errors.field('terms'));

  return (
    <FlowShell title="Register">
      <TextField label="User name" value={r.form.username} onChangeText={r.set('username')} error={r.errors.field('username')} autoCorrect={false} autoComplete="username" textContentType="username" />
      <TextField label="Employee ID" value={r.form.employee_id} onChangeText={r.set('employee_id')} error={r.errors.field('employee_id')} autoCorrect={false} />
      <TextField label="Company code" value={r.form.company_code} onChangeText={r.set('company_code')} error={r.errors.field('company_code')} autoCapitalize="characters" />
      <TextField label="Email" value={r.form.email} onChangeText={r.set('email')} error={r.errors.field('email')} keyboardType="email-address" autoComplete="email" textContentType="emailAddress" />
      <TextField label="Password" value={r.form.password} onChangeText={r.set('password')} error={r.errors.field('password')} hint="8-15 characters: upper, lower, digit and one of @#$%^+=" password />
      <TextField label="Confirm password" value={r.form.password_confirmation} onChangeText={r.set('password_confirmation')} password />

      <AppText variant="label" accessibilityLiveRegion="polite" style={styles.question}>
        Captcha: {question}
      </AppText>
      {/* the question is in the answer's accessible name, so a screen reader reads it with the field */}
      <TextField
        label="Captcha answer"
        accessibilityLabel={`Captcha answer. Question: ${question}`}
        value={r.form.captcha}
        onChangeText={r.set('captcha')}
        error={r.errors.field('captcha')}
        keyboardType="number-pad"
        placeholder="Your answer"
      />
      <View style={styles.refresh}>
        <Button title="New question" icon="refresh" variant="secondary" size="sm" block={false} loading={r.captcha.isFetching} onPress={() => void r.captcha.refetch()} />
      </View>

      <SwitchRow label="I accept the terms and conditions" value={r.terms} onChange={r.setTerms} />
      {r.errors.field('terms') ? (
        <AppText variant="caption" tone="danger" accessibilityRole="alert" accessibilityLiveRegion="polite">
          {r.errors.field('terms')}
        </AppText>
      ) : null}

      {r.errors.general ? <FormError error={new Error(r.errors.general)} /> : null}
      <Button title="Create account" loading={r.pending} onPress={r.submit} />
    </FlowShell>
  );
}

const styles = StyleSheet.create({
  question: { marginBottom: spacing.xs },
  refresh: { alignItems: 'flex-start', marginBottom: spacing.md },
});
