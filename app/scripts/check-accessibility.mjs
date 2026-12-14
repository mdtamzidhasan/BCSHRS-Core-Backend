// Accessibility guard of the app (no extra package): `npm run a11y`. Fails (exit 1) when
//  - a colour pair of theme/tokens.ts is below WCAG 2.2 AA (4.5:1 text, 3:1 input border / focus),
//  - app.json locks the orientation,
//  - a component switches font scaling off,
//  - a touch target (minHeight / height of a Pressable style in components/ui) is below 48 dp,
//  - a Pressable in components/ is without an accessibilityRole.
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';

const root = new URL('..', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1');
let failed = 0;
const fail = (message) => { failed += 1; console.log('FAIL  ' + message); };
const ok = (message) => console.log('ok    ' + message);

// ---- colours ------------------------------------------------------------------------------------------------------------------
const tokens = readFileSync(join(root, 'src/theme/tokens.ts'), 'utf8');
const color = (name) => tokens.match(new RegExp(`\\b${name}: '(#[0-9A-Fa-f]{6})'`))?.[1];
const luminance = (hex) => {
  const [r, g, b] = [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255).map((v) => (v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};
const ratio = (a, b) => { const [x, y] = [luminance(a), luminance(b)].sort((p, q) => q - p); return (x + 0.05) / (y + 0.05); };

const text = [
  ['white', 'primary'], ['white', 'info'], ['white', 'danger'], ['white', 'success'], ['white', 'accent'], ['white', 'tableHeader'], ['white', 'primaryDark'],
  ['primary', 'surface'], ['primary', 'background'], ['primary', 'primarySoft'], ['danger', 'surface'], ['danger', 'dangerSoft'], ['success', 'surface'], ['warning', 'surface'],
  ['accent', 'surface'], ['accent', 'accentSoft'], ['text', 'surface'], ['text', 'background'], ['textMuted', 'surface'], ['textMuted', 'background'], ['textMuted', 'primarySoft'], ['textMuted', 'accentSoft'],
];
for (const [fg, bg] of text) {
  const [a, b] = [color(fg), color(bg)];
  if (!a || !b) { fail(`token ${fg} or ${bg} not found`); continue; }
  const r = ratio(a, b);
  r >= 4.5 ? ok(`${fg} on ${bg} ${r.toFixed(2)}:1`) : fail(`${fg} on ${bg} is ${r.toFixed(2)}:1 (needs 4.5:1)`);
}
// borderStrong also outlines fields that sit straight on the grey screen background (list search, mapping Group select)
for (const [fg, bg] of [['borderStrong', 'surface'], ['borderStrong', 'background'], ['primary', 'surface']]) {
  const r = ratio(color(fg), color(bg));
  r >= 3 ? ok(`${fg} vs ${bg} ${r.toFixed(2)}:1 (non-text 3:1)`) : fail(`${fg} vs ${bg} is ${r.toFixed(2)}:1 (needs 3:1)`);
}

// ---- config -------------------------------------------------------------------------------------------------------------------
const app = JSON.parse(readFileSync(join(root, 'app.json'), 'utf8'));
['portrait', 'landscape'].includes(app.expo.orientation) ? fail(`app.json orientation is locked to ${app.expo.orientation}`) : ok('orientation is not locked');

// ---- sources ------------------------------------------------------------------------------------------------------------------
const files = (dir) => readdirSync(dir).flatMap((f) => { const p = join(dir, f); return statSync(p).isDirectory() ? files(p) : /\.tsx?$/.test(f) ? [p] : []; });
const sources = files(join(root, 'src')).map((p) => [p.slice(root.length), readFileSync(p, 'utf8')]);

for (const [path, code] of sources) if (/allowFontScaling=\{false\}/.test(code)) fail(`${path}: allowFontScaling={false}`);
ok('no component switches font scaling off');

for (const [path, code] of sources.filter(([p]) => /components[\\/]ui[\\/]/.test(p))) {
  for (const m of code.matchAll(/\b(?:minHeight|height): *(\d+)\b/g)) {
    const line = code.slice(0, m.index).split('\n').length;
    const around = code.split('\n').slice(Math.max(0, line - 3), line + 1).join(' ');
    if (Number(m[1]) < 48 && /option|toggle|row|item|hit|button|btn|pill/i.test(around) && !/icon|avatar|circle|dot|logo/i.test(around)) fail(`${path}:${line}: touch target ${m[1]} dp is below 48`);
  }
}
ok('touch targets of components/ui checked');

for (const [path, code] of sources.filter(([p]) => /components[\\/]/.test(p))) {
  // the tag's props may hold arrow functions (`=>`), so a bare ">" does not end the tag
  for (const m of code.matchAll(/<Pressable\b((?:=>|[^>])*)>/g)) {
    if (!/accessibilityRole|accessible={false}/.test(m[1])) fail(`${path}:${code.slice(0, m.index).split('\n').length}: <Pressable> without accessibilityRole`);
  }
}

console.log(failed ? `\n${failed} problem(s)` : '\nall accessibility checks passed');
process.exit(failed ? 1 : 0);
