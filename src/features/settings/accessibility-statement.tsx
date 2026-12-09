import { View } from 'react-native';

import { AppText } from '@/components/ui/app-text';
import { Card } from '@/components/ui/card';
import { Screen } from '@/components/ui/screen';

const IN_PLACE = [
  'Screen readers (TalkBack, VoiceOver) get a name, a role and a state for every button, field, tab, switch and menu item; headings are marked as headings.',
  'Errors are written under the field and read out; messages are announced and an error message stays until it is closed.',
  'Text follows the font size of the phone (up to 200 %), colours meet the 4.5:1 / 3:1 contrast ratios, and touch targets are at least 48 dp.',
  'The app works in portrait and landscape, and sliding animations are switched off when "Reduce motion" is on.',
];

const LIMITS = [
  'The report preview inside the app is a picture of the PDF pages and a screen reader cannot read it. Use "Save as PDF" to open the file in your PDF reader, or the card view of the report.',
  'PDF payslips and certificates are not yet tagged PDF (PDF/UA).',
  'Wide tables scroll sideways; long reports are quicker to read in the card view.',
  'The app has been checked with automatic tools and by reading the code; testing with TalkBack and VoiceOver is still to be done.',
];

/** The accessibility statement of the app (the website has the same text at /accessibility). Keep it true: change it with every audit. */
export function AccessibilityStatement() {
  return (
    <Screen>
      <AppText variant="heading">Accessibility statement</AppText>
      <AppText>
        BCSHRS aims to be usable by everyone, including people who use a screen reader, a switch or voice control, large text or high contrast. The target is WCAG 2.2, level AA.
        Status: partly conforms. Last reviewed: 22 November 2026.
      </AppText>

      <Card title="What is in place" outlined>
        <List items={IN_PLACE} />
      </Card>
      <Card title="Known limitations" outlined>
        <List items={LIMITS} />
      </Card>
      <Card title="Tell us about a problem" outlined>
        <AppText>
          If something in the app is hard or impossible for you to use, write to us through the contact details on the BCSHRS website (Contact page). Say which screen it is and
          what you use (phone and assistive technology). We will answer and, where we can, give you the information another way.
        </AppText>
      </Card>
    </Screen>
  );
}

function List({ items }: { items: string[] }) {
  return (
    <View style={{ gap: 8 }}>
      {items.map((text) => (
        <AppText key={text}>{'• '}{text}</AppText>
      ))}
    </View>
  );
}
