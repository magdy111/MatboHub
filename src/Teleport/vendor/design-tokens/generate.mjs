#!/usr/bin/env node
// Emits the shared tokens for every consumer from design/tokens.json.
//   node design/generate.mjs [--out DIR] [--css-only]
// Writes tokens.css, Tokens.xaml and Tokens.cs. Generated files are never edited by hand.
import { readFileSync, writeFileSync, mkdirSync, existsSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const args = process.argv.slice(2);
const outArg = args.indexOf('--out');
const OUT = resolve(outArg >= 0 ? args[outArg + 1] : join(here, 'dist'));
const cssOnly = args.includes('--css-only');
const tokArg = args.indexOf('--tokens');
const here2 = [join(here, 'tokens.json'), join(here, '..', '..', 'assets', 'design', 'tokens.json')];
const tokPath = tokArg >= 0 ? resolve(args[tokArg + 1]) : here2.find(p => existsSync(p));
const T = JSON.parse(readFileSync(tokPath, 'utf8'));
const wname = w => w >= 700 ? 'Bold' : w >= 600 ? 'SemiBold' : 'Normal';
const cap = s => s[0].toUpperCase() + s.slice(1);
const pascal = s => s.replace(/(^|[-_ ])([a-zA-Z])/g, (_, __, c) => c.toUpperCase());
mkdirSync(OUT, { recursive: true });

// 1. CSS custom properties
const css = [];
css.push('/* generated from tokens.json v' + T.version + ' - do not edit */');
css.push(':root{');
css.push('  --gutter:' + T.gutter + 'px;');
for (const [k, v] of Object.entries(T.space)) css.push('  --space-' + k + ':' + v + 'px;');
for (const [k, v] of Object.entries(T.type)) {
  css.push('  --fs-' + k + ':' + v.size + 'px;');
  css.push('  --lh-' + k + ':' + v.line + 'px;');
  css.push('  --fw-' + k + ':' + v.weight + ';');
}
for (const [k, v] of Object.entries(T.weights)) css.push('  --weight-' + k + ':' + v + ';');
for (const [k, v] of Object.entries(T.radii)) css.push('  --radius-' + k + ':' + v + 'px;');
for (const [k, v] of Object.entries(T.heights)) css.push('  --height-' + k + ':' + v + 'px;');
for (const [k, v] of Object.entries(T.colors)) css.push('  --color-' + k + ':' + v + ';');
css.push('}');
css.push('.t-display{font-size:var(--fs-display);line-height:var(--lh-display);font-weight:var(--fw-display);font-variant-numeric:tabular-nums}');
css.push('.t-headline{font-size:var(--fs-headline);line-height:var(--lh-headline);font-weight:var(--fw-headline)}');
css.push('.t-title{font-size:var(--fs-title);line-height:var(--lh-title);font-weight:var(--fw-title)}');
css.push('.t-body{font-size:var(--fs-body);line-height:var(--lh-body);font-weight:var(--fw-body)}');
css.push('.t-caption{font-size:var(--fs-caption);line-height:var(--lh-caption);font-weight:var(--fw-caption);font-variant-numeric:tabular-nums}');
writeFileSync(join(OUT, 'tokens.css'), css.join('\n') + '\n');
console.log('tokens.css');

if (cssOnly) process.exit(0);

// 2. XAML ResourceDictionary of named doubles and thicknesses
const x = [];
x.push('<!-- generated from tokens.json v' + T.version + ' - do not edit -->');
x.push('<ResourceDictionary');
x.push('    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"');
x.push('    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"');
x.push('    xmlns:sys="using:System">');
const dbl = (k, v) => x.push('    <sys:Double x:Key="' + k + '">' + v + '</sys:Double>');
for (const [k, v] of Object.entries(T.type)) {
  dbl('Type' + cap(k) + 'Size', v.size);
  dbl('Type' + cap(k) + 'LineHeight', v.line);
  dbl('Type' + cap(k) + 'Weight', v.weight);
}
for (const [k, v] of Object.entries(T.space)) dbl('Space' + pascal(k), v);
dbl('Gutter', T.gutter);
for (const [k, v] of Object.entries(T.radii)) { dbl('Radius' + pascal(k), v); x.push('    <CornerRadius x:Key="CornerRadius' + pascal(k) + '">' + v + '</CornerRadius>'); }
for (const [k, v] of Object.entries(T.icons || {})) dbl('Icon' + pascal(k), v);
for (const [k, v] of Object.entries(T.shell || {})) dbl('Shell' + pascal(k), v);
for (const [k, v] of Object.entries(T.type)) x.push('    <FontWeight x:Key="Type' + cap(k) + 'FontWeight">' + wname(v.weight) + '</FontWeight>');
for (const [k, v] of Object.entries(T.heights)) dbl('Height' + pascal(k), v);
x.push('    <Thickness x:Key="GutterInset">' + T.gutter + ',' + T.gutter + ',' + T.gutter + ',' + T.gutter + '</Thickness>');
x.push('    <Thickness x:Key="GutterStartInset">' + T.rtl.insetStart + ',0,' + T.rtl.insetEnd + ',0</Thickness>');
x.push('    <Thickness x:Key="SectionGap">0,' + T.space.m + ',0,' + T.space.m + '</Thickness>');
x.push('    <Thickness x:Key="CardPadding">' + T.space.l + '</Thickness>');
for (const [k, v] of Object.entries(T.space)) {
  x.push('    <Thickness x:Key="Inset' + pascal(k) + '">' + v + '</Thickness>');
  x.push('    <Thickness x:Key="MarginTop' + pascal(k) + '">0,' + v + ',0,0</Thickness>');
}
for (const [k, v] of Object.entries(T.insets || {})) x.push('    <Thickness x:Key="' + pascal(k) + '">' + v.join(',') + '</Thickness>');
for (const [k, v] of Object.entries(T.colors)) {
  const hex = v.replace('#', '');
  x.push('    <Color x:Key="Color' + pascal(k) + '">#' + hex.toUpperCase() + '</Color>');
}
for (const [k, v] of Object.entries(T.type)) {
  x.push('    <Style x:Key="Text' + cap(k) + 'Style" TargetType="TextBlock">');
  x.push('        <Setter Property="FontSize" Value="' + v.size + '" />');
  x.push('        <Setter Property="FontWeight" Value="' + wname(v.weight) + '" />');
  x.push('    </Style>');
}
x.push('</ResourceDictionary>');
writeFileSync(join(OUT, 'Tokens.xaml'), x.join('\n') + '\n');
console.log('Tokens.xaml');

// 3. Static C# class with the same names
const cs = [];
cs.push('// generated from tokens.json v' + T.version + ' - do not edit');
cs.push('using Windows.UI;');
cs.push('using Microsoft.UI.Xaml;');
cs.push('using Windows.UI.Text;');
cs.push('');
cs.push('namespace Matbo.Design');
cs.push('{');
cs.push('    public static class Tokens');
cs.push('    {');
for (const [k, v] of Object.entries(T.type)) {
  cs.push('        public const double Type' + cap(k) + 'Size = ' + v.size + ';');
  cs.push('        public const double Type' + cap(k) + 'LineHeight = ' + v.line + ';');
  cs.push('        public const double Type' + cap(k) + 'Weight = ' + v.weight + ';');
}
cs.push('');
for (const [k, v] of Object.entries(T.space)) cs.push('        public const double Space' + pascal(k) + ' = ' + v + ';');
cs.push('        public const double Gutter = ' + T.gutter + ';');
for (const [k, v] of Object.entries(T.radii)) cs.push('        public const double Radius' + pascal(k) + ' = ' + v + ';');
for (const [k, v] of Object.entries(T.icons || {})) cs.push('        public const double Icon' + pascal(k) + ' = ' + v + ';');
for (const [k, v] of Object.entries(T.shell || {})) cs.push('        public const double Shell' + pascal(k) + ' = ' + v + ';');
for (const [k, v] of Object.entries(T.type)) cs.push('        public static readonly FontWeight Type' + cap(k) + 'FontWeight = new FontWeight { Weight = ' + v.weight + ' };');
for (const [k, v] of Object.entries(T.heights)) cs.push('        public const double Height' + pascal(k) + ' = ' + v + ';');
cs.push('');
cs.push('        public static readonly Thickness GutterInset = new Thickness(' + T.gutter + ');');
cs.push('        public static readonly Thickness GutterStartInset = new Thickness(' + T.rtl.insetStart + ', 0, ' + T.rtl.insetEnd + ', 0);');
cs.push('        public static readonly Thickness SectionGap = new Thickness(0, ' + T.space.m + ', 0, ' + T.space.m + ');');
cs.push('        public static readonly Thickness CardPadding = new Thickness(' + T.space.l + ');');
for (const [k, v] of Object.entries(T.space)) {
  cs.push('        public static readonly Thickness Inset' + pascal(k) + ' = new Thickness(' + v + ');');
  cs.push('        public static readonly Thickness MarginTop' + pascal(k) + ' = new Thickness(0, ' + v + ', 0, 0);');
}
for (const [k, v] of Object.entries(T.insets || {})) cs.push('        public static readonly Thickness ' + pascal(k) + ' = new Thickness(' + v.join(', ') + ');');
cs.push('');
for (const [k, v] of Object.entries(T.colors)) {
  const h = v.replace('#', '');
  cs.push('        public static readonly Color Color' + pascal(k) + ' = Color.FromArgb(255, 0x' + h.slice(0, 2) + ', 0x' + h.slice(2, 4) + ', 0x' + h.slice(4, 6) + ');');
}
cs.push('    }');
cs.push('}');
writeFileSync(join(OUT, 'Tokens.cs'), cs.join('\n') + '\n');
console.log('Tokens.cs');
