/*
 * Собирает автономную витрину в один HTML-файл в корне репозитория.
 * Запуск: node design/build.mjs [--strict]
 */
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const root = path.resolve(__dirname, '..');
const srcDir = path.join(__dirname, 'src');
const fontsDir = path.join(__dirname, 'fonts');
const outputFile = path.join(root, 'anonymizer-concepts.html');
const strict = process.argv.includes('--strict');

const read = (filePath) => fs.readFileSync(filePath, 'utf8');
const readBinary = (filePath) => fs.readFileSync(filePath).toString('base64');

function escapeHtml(value) {
  return String(value)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;');
}

function inlineFonts(css) {
  let inlined = 0;

  const result = css.replace(/url\('\.\.\/fonts\/([^']+)'\)/g, (match, fileName) => {
    const fontPath = path.join(fontsDir, fileName);

    if (!fs.existsSync(fontPath)) {
      throw new Error(`Не найден файл шрифта: ${fontPath}`);
    }

    inlined += 1;
    return `url(data:font/woff2;base64,${readBinary(fontPath)})`;
  });

  return { css: result, count: inlined };
}

function guardStyle(css) {
  if (/<\/style/i.test(css)) {
    return css.replace(/<\/style/gi, '<\\/style');
  }

  return css;
}

function guardScript(js) {
  if (/<\/script/i.test(js)) {
    return js.replace(/<\/script/gi, '<\\/script');
  }

  return js;
}

let html = read(path.join(srcDir, 'index.html'));

const fonts = inlineFonts(read(path.join(srcDir, 'fonts.css')));
const shellCss = read(path.join(srcDir, 'shell.css'));

html = html.replace(
  '<link rel="stylesheet" href="fonts.css">',
  () => `<style id="font-faces">\n${guardStyle(fonts.css)}\n</style>`
);
html = html.replace(
  '<link rel="stylesheet" href="shell.css">',
  () => `<style id="shell-css">\n${guardStyle(shellCss)}\n</style>`
);

const licensePath = path.join(fontsDir, 'FONT-LICENSES.txt');
const licenseBlock = fs.existsSync(licensePath)
  ? `<pre class="info-license-pre">${escapeHtml(read(licensePath))}</pre>`
  : '';
html = html.replace('<!-- FONT_LICENSES -->', () => licenseBlock);

const scriptFiles = [
  'kit.js',
  'pack-taste.js',
  'pack-uupm.js',
  'pack-impeccable.js',
  'logo-studio.js',
  'main.js'
];

let missingPackages = [];

for (const fileName of scriptFiles) {
  const tag = `  <script src="${fileName}"></script>\n`;
  const filePath = path.join(srcDir, fileName);
  const isRequired = fileName === 'kit.js' || fileName === 'main.js';

  if (!fs.existsSync(filePath)) {
    if (isRequired || strict) {
      throw new Error(`Не найден обязательный скрипт: ${filePath}`);
    }

    missingPackages.push(fileName);
    html = html.replace(tag, () => `  <!-- ${fileName} ещё не готов -->\n`);
    continue;
  }

  const code = guardScript(read(filePath));
  html = html.replace(tag, () => `<script data-source="${fileName}">\n${code}\n</script>\n`);
}

html = html.replace(
  '</head>',
  `  <meta name="generator" content="design/build.mjs">\n</head>`
);

fs.writeFileSync(outputFile, html, 'utf8');

const sizeMb = (Buffer.byteLength(html, 'utf8') / 1024 / 1024).toFixed(2);
console.log(`Собрано: ${outputFile}`);
console.log(`Размер: ${sizeMb} МБ; шрифтов встроено: ${fonts.count}.`);

if (missingPackages.length) {
  console.log(`Пока отсутствуют: ${missingPackages.join(', ')}. Это нормально только для промежуточной сборки.`);
}

if (strict && missingPackages.length) {
  process.exitCode = 1;
}
