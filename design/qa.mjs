/*
 * Сквозная проверка витрины в Chromium через Playwright Core.
 * Запуск: NODE_PATH=<путь к node_modules с playwright-core> node design/qa.mjs
 * Переменные: ANON_QA_OUT — каталог скриншотов и отчёта,
 *              ANON_QA_SHOTS=0 — отключить скриншоты.
 * Это не часть продуктового кода и не требуется для открытия HTML.
 */
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath, pathToFileURL } from 'node:url';

const require = createRequire(import.meta.url);
const { chromium } = require('playwright-core');
const __dirname = path.dirname(fileURLToPath(import.meta.url));
const rootDir = path.resolve(__dirname, '..');
const pageUrl = pathToFileURL(path.join(rootDir, 'anonymizer-concepts.html')).href;
const outDir = process.env.ANON_QA_OUT || path.join(os.tmpdir(), 'anon-design-qa', 'qa-run');
const takeShots = process.env.ANON_QA_SHOTS !== '0';
const chromePath = process.env.CHROME_PATH || 'C:/Program Files/Google/Chrome/Application/chrome.exe';

fs.mkdirSync(outDir, { recursive: true });

const EXPECTED_CONCEPTS = [
  ['strike', 'taste', 'T1', 'Вычерк'],
  ['darkroom', 'taste', 'T2', 'Тёмная комната'],
  ['transit', 'taste', 'T3', 'Транзит'],
  ['form', 'taste', 'T4', 'Бланк'],
  ['blindspot', 'taste', 'T5', 'Слепое пятно'],
  ['control', 'uupm', 'U1', 'Диспетчерская'],
  ['cleancopy', 'uupm', 'U2', 'Чистовик'],
  ['atlas', 'uupm', 'U3', 'Атлас'],
  ['clear', 'uupm', 'U4', 'Понятно'],
  ['closeup', 'uupm', 'U5', 'Крупный план'],
  ['thread', 'impeccable', 'I1', 'Нить'],
  ['glass', 'impeccable', 'I2', 'Стекло'],
  ['noise', 'impeccable', 'I3', 'Шум'],
  ['drawing', 'impeccable', 'I4', 'Чертёж'],
  ['heat', 'impeccable', 'I5', 'Тепловой след']
];
const EXPECTED_LOGOS = ['redact', 'bracket', 'slit', 'return', 'thread'];
const SCENARIOS = ['overview', 'login', 'scan', 'sessions', 'api'];

const failures = [];
const notes = [];
let checks = 0;

function check(condition, label, detail = '') {
  checks += 1;

  if (!condition) {
    failures.push(detail ? `${label}: ${detail}` : label);
  }

  return Boolean(condition);
}

function note(message) {
  notes.push(message);
  console.log(`  · ${message}`);
}

function slug(value) {
  return String(value).replace(/[^a-z0-9_-]+/gi, '-').toLowerCase();
}

async function main() {
  const fileHtml = fs.readFileSync(path.join(rootDir, 'anonymizer-concepts.html'), 'utf8');
  check(!/<script[^>]+\bsrc=/.test(fileHtml), 'Итоговый HTML не должен ссылаться на внешние скрипты');
  check(!/<link[^>]+rel=["']stylesheet["']/.test(fileHtml), 'Итоговый HTML не должен ссылаться на внешние стили');
  note(`Размер итогового HTML: ${(Buffer.byteLength(fileHtml, 'utf8') / 1024 / 1024).toFixed(2)} МБ`);

  const browser = await chromium.launch({
    executablePath: chromePath,
    headless: true,
    args: ['--allow-file-access-from-files']
  });
  const context = await browser.newContext({
    viewport: { width: 1440, height: 1000 },
    deviceScaleFactor: 1
  });
  await context.grantPermissions(['clipboard-read', 'clipboard-write']).catch(() => {});

  const page = await context.newPage();
  const consoleErrors = [];
  const pageErrors = [];
  const networkRequests = [];

  page.on('console', (message) => {
    if (message.type() === 'error') {
      consoleErrors.push(message.text());
    }
  });
  page.on('pageerror', (error) => pageErrors.push(error.message));
  page.on('request', (request) => {
    if (/^https?:/i.test(request.url())) {
      networkRequests.push(request.url());
    }
  });

  async function settle(ms = 360) {
    await page.waitForTimeout(ms);
  }

  async function readyFonts() {
    await page.evaluate(() => document.fonts.ready.then(() => true));
  }

  async function screenshot(name) {
    if (!takeShots) {
      return;
    }

    await page.screenshot({ path: path.join(outDir, name), fullPage: false });
  }

  async function frameScreenshot(name) {
    if (!takeShots) {
      return;
    }

    await page.locator('#frame').screenshot({ path: path.join(outDir, name) });
  }

  async function readErrorsSince(index) {
    return {
      console: consoleErrors.slice(index),
      page: pageErrors.slice(index)
    };
  }

  async function inspectA11y() {
    return page.evaluate(() => {
      const root = document.querySelector('#stage .concept-root');
      const stageScroll = document.querySelector('#stage-scroll');
      const nameOf = (el) => {
        const labelledBy = (el.getAttribute('aria-labelledby') || '').trim();
        const text = labelledBy
          ? labelledBy.split(/\s+/).map((id) => (document.getElementById(id) || {}).textContent || '').join(' ')
          : '';
        return ((el.getAttribute('aria-label') || '') + ' ' + text + ' ' + (el.getAttribute('title') || '') + ' ' + (el.getAttribute('alt') || '') + ' ' + (el.innerText || el.textContent || '')).trim();
      };
      const short = (el) => {
        const copy = el.outerHTML.replace(/\s+/g, ' ').slice(0, 110);
        return copy;
      };
      const interactive = Array.from(root.querySelectorAll('button, a[href], input[type="submit"], input[type="button"], input[type="reset"]'));
      const unnamedButtons = interactive.filter((el) => !nameOf(el)).map(short);
      const fields = Array.from(root.querySelectorAll('input, select, textarea')).filter((el) => !['hidden', 'submit', 'button', 'reset', 'image'].includes((el.getAttribute('type') || 'text').toLowerCase()));
      const unlabeledFields = fields.filter((el) => {
        const text = ((el.getAttribute('aria-label') || '') + ' ' + (el.getAttribute('aria-labelledby') || '')).trim();
        const labelledBy = (el.getAttribute('aria-labelledby') || '').trim();
        const external = labelledBy
          ? labelledBy.split(/\s+/).map((id) => document.getElementById(id)).some(Boolean)
          : false;
        return !text && !external && !(el.labels && el.labels.length);
      }).map(short);
      const ids = Array.from(new Set(Array.from(root.querySelectorAll('[id]')).map((el) => el.id)));
      const text = (root.innerText || '').replace(/\s+/g, ' ').trim();
      const rect = root.getBoundingClientRect();

      return {
        rootExists: Boolean(root),
        rootHeight: Math.round(rect.height),
        rootWidth: Math.round(rect.width),
        textLength: text.length,
        stageOverflow: stageScroll.scrollWidth - stageScroll.clientWidth,
        rootOverflow: root.scrollWidth - root.clientWidth,
        renderErrors: root.querySelectorAll('.render-error').length,
        unnamedButtons,
        unlabeledFields,
        ids,
        buttons: interactive.length,
        fields: fields.length,
        dataGo: root.querySelectorAll('[data-go]').length
      };
    });
  }

  await page.goto(pageUrl, { waitUntil: 'load' });
  await readyFonts();
  await settle(500);

  console.log('1. Реестр и загрузка');

  const registry = await page.evaluate(() => {
    const packs = window.AnonymizerPacks || [];

    return {
      concepts: packs.flatMap((pack) => (pack.concepts || []).map((concept) => ({
        id: concept.id,
        name: concept.name,
        number: concept.number,
        group: concept.group || pack.group,
        thesis: concept.thesis,
        palette: concept.palette,
        scenarios: [
          'overview', 'login', 'scan', 'sessions', 'api'
        ].map((scenario) => {
          try {
            const html = concept.render(scenario, window.AnonymizerKit);
            return { scenario, length: typeof html === 'string' ? html.length : -1 };
          } catch (error) {
            return { scenario, error: String(error) };
          }
        })
      }))),
      logoIds: (window.AnonymizerLogoPack && window.AnonymizerLogoPack.logos || []).map((logo) => logo.id),
      apiCount: window.AnonymizerKit.api.routes.length,
      httpCount: window.AnonymizerKit.api.httpCount,
      sampleFindings: window.AnonymizerKit.sample.findings
    };
  });

  check(registry.concepts.length === 15, 'Должно быть 15 концепций', `найдено ${registry.concepts.length}`);

  EXPECTED_CONCEPTS.forEach(([id, group, number, name], index) => {
    const found = registry.concepts.find((concept) => concept.id === id);

    if (!check(Boolean(found), `Концепция ${id} отсутствует`)) {
      return;
    }

    const foundIndex = registry.concepts.indexOf(found);
    check(found.group === group, `Группа концепции ${id}`, `ожидалась ${group}, получена ${found.group}`);
    check(found.number === number, `Номер концепции ${id}`, `ожидался ${number}, получен ${found.number}`);
    check(found.name === name, `Имя концепции ${id}`, `ожидалось «${name}», получено «${found.name}»`);
    check(foundIndex === index, `Порядок концепции ${id}`, `ожидалась позиция ${index}, получена ${foundIndex}`);
    found.scenarios.forEach((item) => {
      check(!item.error, `render(${id}, ${item.scenario})`, item.error || '');
      check(item.length > 500, `render(${id}, ${item.scenario}) слишком короткий`, `${item.length} символов`);
    });
  });

  check(registry.httpCount === 24, 'В API-карте должно быть 24 HTTP-маршрута', `найдено ${registry.httpCount}`);
  check(registry.apiCount === 25, 'В API-карте должно быть 25 записей с ScanText', `найдено ${registry.apiCount}`);
  check(registry.sampleFindings.length === 5, 'В синтетическом документе должно быть 5 находок', `найдено ${registry.sampleFindings.length}`);
  check(registry.logoIds.length === 5, 'Должно быть 5 логотипов', `найдено ${registry.logoIds.length}`);
  EXPECTED_LOGOS.forEach((id) => check(registry.logoIds.includes(id), `Логотип ${id} отсутствует`));

  const fontErrors = await page.evaluate(() => Array.from(document.fonts).filter((font) => font.status === 'error').map((font) => font.family + ' ' + font.weight));
  check(fontErrors.length === 0, 'Ошибки загрузки встроенных шрифтов', fontErrors.join(', '));
  note('Встроенные шрифты загружены');

  async function checkScenario(concept, scenario) {
    const errorStart = consoleErrors.length;
    const pageErrorStart = pageErrors.length;
    const label = `${concept.id}/${scenario}`;

    await page.locator(`.scenario-tab[data-scenario="${scenario}"]`).click();
    await settle(440);
    await readyFonts();

    const info = await page.evaluate(() => {
      const root = document.querySelector('#stage .concept-root');
      const stageScroll = document.querySelector('#stage-scroll');

      if (!root) {
        return null;
      }

      const rect = root.getBoundingClientRect();
      return {
        scenario: document.querySelector('#stage') ? (document.querySelector('.concept-root') || {}).dataset.scenario : null,
        rootHeight: Math.round(rect.height),
        rootWidth: Math.round(rect.width),
        textLength: (root.innerText || '').trim().length,
        stageOverflow: stageScroll.scrollWidth - stageScroll.clientWidth,
        rootOverflow: root.scrollWidth - root.clientWidth,
        renderErrors: root.querySelectorAll('.render-error').length
      };
    });

    if (!check(Boolean(info), `${label}: корень концепции не найден`)) {
      return;
    }

    check(info.scenario === scenario, `${label}: активный сценарий`, info.scenario || '—');
    check(info.rootHeight > 160, `${label}: слишком низкий экран`, `${info.rootHeight}px`);
    check(info.textLength > 120, `${label}: слишком мало текста`, `${info.textLength} символов`);
    check(info.stageOverflow <= 1, `${label}: горизонтальная прокрутка сцены`, `${info.stageOverflow}px`);
    check(info.rootOverflow <= 1, `${label}: горизонтальное переполнение концепции`, `${info.rootOverflow}px`);
    check(info.renderErrors === 0, `${label}: показан render-error`);

    const a11y = await inspectA11y();

    check(a11y.ids.length === 0, `${label}: в разметке есть id`, a11y.ids.slice(0, 4).join(', '));
    check(a11y.unnamedButtons.length === 0, `${label}: кнопки без доступного имени`, a11y.unnamedButtons.slice(0, 2).join(' | '));
    check(a11y.unlabeledFields.length === 0, `${label}: поля без подписи`, a11y.unlabeledFields.slice(0, 2).join(' | '));

    const errors = await readErrorsSince(errorStart);

    if (errors.console.length || errors.page.length) {
      check(false, `${label}: ошибки в консоли`, [...errors.console, ...errors.page].slice(0, 2).join(' | '));
    }

    if (scenario === 'overview') {
      check(a11y.dataGo > 0, `${label}: на первом экране нет перехода по data-go`);
    }

    if (scenario === 'login') {
      await checkLogin(label);
    }

    if (scenario === 'scan') {
      await checkScan(label);
    }

    if (scenario === 'sessions') {
      await checkSessions(label);
    }

    if (scenario === 'api') {
      await checkConceptApi(label);
    }

    const lateErrors = await readErrorsSince(errorStart);

    if (lateErrors.console.length || lateErrors.page.length) {
      check(false, `${label}: ошибки после действий`, [...lateErrors.console, ...lateErrors.page].slice(0, 2).join(' | '));
    }

    await frameScreenshot(`desktop-${slug(concept.number)}-${concept.id}-${scenario}.png`);
  }

  async function checkLogin(label) {
    const root = page.locator('#stage .concept-root');
    const form = root.locator('form[data-demo="login"]').first();

    if (!check((await form.count()) === 1, `${label}: форма входа не найдена`)) {
      return;
    }

    const email = form.locator('input[name="email"]').first();
    const password = form.locator('input[name="password"]').first();
    const submit = form.locator('[type="submit"]').first();
    const feedback = form.locator('[data-demo="login-feedback"]').first();

    if (!check((await email.count()) === 1 && (await password.count()) === 1 && (await submit.count()) === 1, `${label}: неполная форма входа`)) {
      return;
    }

    check((await feedback.count()) === 1, `${label}: нет login-feedback`);

    const passwordToggle = form.locator('[data-toggle-password], [data-action="toggle-password"]').first();

    if (await passwordToggle.count()) {
      const typeBefore = await password.getAttribute('type');
      await passwordToggle.click();
      await settle(90);
      const typeAfter = await password.getAttribute('type');
      check(typeBefore === 'password' && typeAfter === 'text', `${label}: кнопка показа пароля не переключает поле`, `${typeBefore} → ${typeAfter}`);
      await passwordToggle.click();
      await settle(90);
      const typeBack = await password.getAttribute('type');
      check(typeBack === 'password', `${label}: повторный клик не скрывает пароль`, typeBack);
    }

    await email.fill('');
    await password.fill('');
    await submit.click();
    await settle(220);

    const hasError = await form.evaluate((element) => element.classList.contains('has-error'));
    const errorText = (await feedback.count()) ? (await feedback.innerText()).trim() : '';
    check(hasError, `${label}: пустая форма не получает has-error`);
    check(errorText.length > 0, `${label}: пустая форма не показывает сообщение`);

    await email.fill('a.volkova@example.test');
    await password.fill('demo-pass-2027');
    await submit.click();
    await settle(880);

    const classes = (await form.getAttribute('class')) || '';
    const successText = (await feedback.count()) ? (await feedback.innerText()).trim() : '';
    check(/\bis-success\b/.test(classes), `${label}: успешный вход не получает is-success`, classes);
    check(!/\bis-loading\b/.test(classes), `${label}: после входа остался is-loading`);
    check(successText.length > 0, `${label}: после входа нет сообщения`);
  }

  async function checkScan(label) {
    const root = page.locator('#stage .concept-root');
    const scanRoot = root.locator('[data-scan-root]').first();

    if (!check((await scanRoot.count()) === 1, `${label}: нет data-scan-root`)) {
      return;
    }

    const scanText = (await scanRoot.innerText()).replace(/\s+/g, ' ');
    const markCount = await scanRoot.locator('mark.ent, .ent').count();

    check(markCount >= 3, `${label}: найдено меньше трёх подсвеченных сущностей`, `${markCount}`);
    check(scanText.includes('+7 916 000-00-00'), `${label}: в документе нет синтетического телефона`);
    check(scanText.includes('m.ivanova@example.test'), `${label}: в документе нет синтетической почты`);
    check(scanText.includes('0000000000'), `${label}: в документе нет синтетического ИНН`);

    const startButton = scanRoot.locator('[data-action="scan"]').first();

    if (check((await startButton.count()) === 1, `${label}: нет кнопки запуска ScanText`)) {
      await startButton.click();
      await settle(90);
      const scanning = await scanRoot.evaluate((element) => element.classList.contains('is-scanning'));
      check(scanning, `${label}: кнопка сканирования не включает is-scanning`);
      await settle(960);
      const stillScanning = await scanRoot.evaluate((element) => element.classList.contains('is-scanning'));
      check(!stillScanning, `${label}: is-scanning не снимается`);
    }

    const filters = scanRoot.locator('[data-scan-filter]');
    const filterCount = await filters.count();

    if (filterCount > 0) {
      const phone = scanRoot.locator('[data-scan-filter="phone"]').first();

      if (await phone.count()) {
        await phone.click();
        await settle(100);
        const phoneClass = await scanRoot.evaluate((element) => element.classList.contains('filter-phone'));
        check(phoneClass, `${label}: фильтр телефонов не ставит filter-phone`);
        const all = scanRoot.locator('[data-scan-filter="all"]').first();

        if (await all.count()) {
          await all.click();
          await settle(100);
          check(await scanRoot.evaluate((element) => element.classList.contains('filter-all')), `${label}: фильтр «Все» не ставит filter-all`);
        }
      }
    }
  }

  async function checkSessions(label) {
    const root = page.locator('#stage .concept-root');
    const sessionsRoot = root.locator('[data-sessions-root]').first();

    if (!check((await sessionsRoot.count()) === 1, `${label}: нет data-sessions-root`)) {
      return;
    }

    const revokeButtons = sessionsRoot.locator('[data-action="revoke-session"]');
    const initial = await revokeButtons.count();

    check(initial === 2, `${label}: ожидались две отзываемые сессии`, `найдено ${initial}`);

    if (!initial) {
      return;
    }

    await revokeButtons.first().click();
    await settle(70);
    const marked = await sessionsRoot.locator('[data-session-row].is-revoked').count();
    check(marked >= 1, `${label}: строка сессии не получает is-revoked`);
    await settle(380);
    check((await revokeButtons.count()) === initial - 1, `${label}: после отзыва не уменьшилось число сессий`);

    const others = sessionsRoot.locator('[data-action="revoke-others"]').first();

    if (check((await others.count()) === 1, `${label}: нет кнопки «Завершить остальные»`)) {
      await others.click();
      await settle(450);
      check((await revokeButtons.count()) === 0, `${label}: после «Завершить остальные» остались сессии`);
    }

    const feedback = sessionsRoot.locator('[data-demo="sessions-feedback"]').first();

    if (await feedback.count()) {
      check(((await feedback.innerText()).trim()).length > 0, `${label}: нет сообщения о завершении сессий`);
    } else {
      check(false, `${label}: нет sessions-feedback`);
    }
  }

  async function checkConceptApi(label) {
    const root = page.locator('#stage .concept-root');
    // Часть концепций прячет группы в <details>; маршруты всё равно обязаны
    // присутствовать в разметке и раскрываться штатным элементом.
    const text = (await root.textContent()).replace(/\s+/g, '');
    const paths = await page.evaluate(() => window.AnonymizerKit.api.routes.map((route) => route.path));
    const missing = paths.filter((routePath) => !text.includes(routePath.replace(/\s+/g, '')));

    check(missing.length === 0, `${label}: в API-сценарии не хватает маршрутов`, missing.slice(0, 4).join(', '));
    check(text.includes('ScanTextQuery') || text.includes('ScanText'), `${label}: в API-сценарии нет ScanText`);

    const filters = root.locator('[data-api-filter]');

    if ((await filters.count()) > 0) {
      const sessionsFilter = root.locator('[data-api-filter="sessions"]').first();
      const allFilter = root.locator('[data-api-filter="all"]').first();

      if (await sessionsFilter.count()) {
        await sessionsFilter.click();
        await settle(140);
        const filtered = await root.evaluate((element) => {
          const groups = Array.from(element.querySelectorAll('[data-api-group]'));
          return {
            visible: groups.filter((group) => !group.hidden).map((group) => group.getAttribute('data-api-group')),
            total: groups.length,
            sessionsPressed: (element.querySelector('[data-api-filter="sessions"]') || {}).getAttribute ? element.querySelector('[data-api-filter="sessions"]').getAttribute('aria-pressed') : null,
            allPressed: (element.querySelector('[data-api-filter="all"]') || {}).getAttribute ? element.querySelector('[data-api-filter="all"]').getAttribute('aria-pressed') : null,
            sessionsOpen: element.querySelector('[data-api-group="sessions"]') && element.querySelector('[data-api-group="sessions"]').tagName === 'DETAILS' ? element.querySelector('[data-api-group="sessions"]').open : true
          };
        });

        check(filtered.visible.length === 1 && filtered.visible[0] === 'sessions', `${label}: фильтр API не оставляет только группу sessions`, filtered.visible.join(', '));
        check(filtered.sessionsPressed === 'true' && filtered.allPressed === 'false', `${label}: фильтр API не обновляет aria-pressed`);
        check(filtered.sessionsOpen, `${label}: отфильтрованная группа sessions осталась свёрнутой`);

        if (await allFilter.count()) {
          await allFilter.click();
          await settle(140);
          const restored = await root.evaluate((element) => {
            const groups = Array.from(element.querySelectorAll('[data-api-group]'));
            return {
              visibleCount: groups.filter((group) => !group.hidden).length,
              total: groups.length,
              allPressed: (element.querySelector('[data-api-filter="all"]') || {}).getAttribute ? element.querySelector('[data-api-filter="all"]').getAttribute('aria-pressed') : null
            };
          });

          check(restored.total > 0 && restored.visibleCount === restored.total, `${label}: фильтр «Все» не возвращает все группы API`, `${restored.visibleCount} из ${restored.total}`);
          check(restored.allPressed === 'true', `${label}: фильтр «Все» не получает aria-pressed=true`);
        }
      }
    }
  }

  console.log('2. Концепции на десктопе: 15 × 5');

  for (const [id, group, number] of EXPECTED_CONCEPTS) {
    const concept = registry.concepts.find((item) => item.id === id);

    if (!concept) {
      continue;
    }

    console.log(`- ${number} ${concept.name}`);
    await page.locator('[data-shell-mode="concepts"]').click();
    await settle(120);
    await page.locator(`.concept-pick[data-concept="${id}"]`).click();
    await settle(420);
    await readyFonts();

    const selected = await page.locator('#stage-title').innerText();
    check(selected === concept.name, `Выбор концепции ${id}: заголовок`, selected);

    for (const scenario of SCENARIOS) {
      await checkScenario(concept, scenario);
    }
  }

  console.log('3. Сравнение');

  await page.goto(pageUrl, { waitUntil: 'load' });
  await settle(450);
  const compareIds = ['strike', 'control', 'thread'];

  for (const id of compareIds) {
    await page.locator(`.pin-btn[data-concept="${id}"]`).click();
    await settle(140);
  }

  const compareEnabled = await page.locator('[data-action="toggle-compare"]').isEnabled();
  check(compareEnabled, 'Кнопка сравнения не активна после закрепления трёх концепций');
  await page.locator('[data-action="toggle-compare"]').click();
  await settle(550);
  check((await page.locator('.compare-col').count()) === 3, 'В сравнении не три колонки');
  check((await page.locator('.compare-body .concept-root').count()) === 3, 'В сравнении не отрисованы три концепции');
  check((await page.locator('#stage .render-error').count()) === 0, 'Ошибка отрисовки в сравнении');
  await readyFonts();
  await screenshot('compare-3-overview.png');

  await page.locator('.scenario-tab[data-scenario="scan"]').click();
  await settle(460);
  check((await page.locator('.compare-body [data-scan-root]').count()) === 3, 'В сравнении ScanText отрисован не во всех колонках');
  await screenshot('compare-3-scan.png');

  await page.locator('.compare-remove').first().click();
  await settle(380);
  check((await page.locator('.compare-col').count()) === 2, 'После удаления колонки осталось не две');
  await page.locator('.compare-remove').first().click();
  await settle(380);
  check((await page.locator('.compare-col').count()) === 0, 'После удаления второй колонки сравнение не закрылось');
  check((await page.locator('[data-action="toggle-compare"]').getAttribute('aria-pressed')) === 'false', 'Сравнение осталось активным после удаления');

  console.log('4. Клавиатура и состояния оболочки');

  await page.goto(pageUrl, { waitUntil: 'load' });
  await settle(430);
  await page.evaluate(() => { if (document.activeElement) document.activeElement.blur(); });
  await page.keyboard.press('ArrowRight');
  await settle(360);
  check((await page.locator('#stage-title').innerText()) === 'Тёмная комната', 'Стрелка вправо не переключила концепцию');
  await page.keyboard.press('ArrowLeft');
  await settle(360);
  check((await page.locator('#stage-title').innerText()) === 'Вычерк', 'Стрелка влево не вернула концепцию');
  await page.evaluate(() => { if (document.activeElement) document.activeElement.blur(); });
  await page.keyboard.press('Digit3');
  await settle(420);
  check((await page.locator('#stage .concept-root').getAttribute('data-scenario')) === 'scan', 'Клавиша 3 не открыла ScanText');
  await page.evaluate(() => { if (document.activeElement) document.activeElement.blur(); });
  await page.keyboard.press('Digit1');
  await settle(380);
  await page.evaluate(() => { if (document.activeElement) document.activeElement.blur(); });
  await page.keyboard.press('KeyH');
  await settle(260);
  check(await page.locator('#info-dialog').evaluate((element) => element.open), 'Клавиша H не открыла справку');
  await page.keyboard.press('Escape');
  await settle(220);
  check(!(await page.locator('#info-dialog').evaluate((element) => element.open)), 'Escape не закрыл справку');
  await page.evaluate(() => { if (document.activeElement) document.activeElement.blur(); });
  await page.keyboard.press('KeyF');
  await settle(360);
  check(await page.locator('#app').evaluate((element) => element.classList.contains('is-cinema')), 'F не включает кинозал');
  await page.keyboard.press('Escape');
  await settle(360);
  check(!(await page.locator('#app').evaluate((element) => element.classList.contains('is-cinema'))), 'Escape не выключает кинозал');

  for (const id of compareIds.slice(0, 2)) {
    await page.locator(`.pin-btn[data-concept="${id}"]`).click();
    await settle(120);
  }

  await page.evaluate(() => { if (document.activeElement) document.activeElement.blur(); });
  await page.keyboard.press('KeyC');
  await settle(420);
  check((await page.locator('.compare-col').count()) === 2, 'C не открыла сравнение двух концепций');
  await page.keyboard.press('Escape');
  await settle(360);
  check((await page.locator('.compare-col').count()) === 0, 'Escape не закрыл сравнение');

  console.log('5. API-карта');

  await page.goto(pageUrl + '#mode=api', { waitUntil: 'load' });
  await settle(450);
  check((await page.locator('.api-card').count()) === 25, 'В API-карте не 25 карточек');
  check((await page.locator('.api-group').count()) === 6, 'В API-карте не шесть групп');
  check(((await page.locator('#api-result-count').innerText()).includes('25 из 25')), 'Неверный счётчик API-карты');
  check((await page.locator('#stage-scroll').evaluate((element) => element.scrollWidth - element.clientWidth)) <= 1, 'Горизонтальная прокрутка API-карты');
  await screenshot('api-map-desktop.png');

  await page.locator('.api-group-btn[data-group="sessions"]').click();
  await settle(250);
  check((await page.locator('.api-card').count()) === 7, 'Фильтр «Сессии» показывает не 7 карточек');
  await page.locator('#api-search').fill('delete');
  await settle(250);
  check((await page.locator('.api-card').count()) === 3, 'Поиск delete внутри сессий показывает не 3 карточки');
  await page.locator('.copy-btn').first().click();
  await settle(260);
  check(((await page.locator('#toast').innerText()).startsWith('Скопировано: /api/auth/')), 'Копирование маршрута не даёт ожидаемого уведомления');
  await page.locator('#api-search').fill('zzzz');
  await settle(250);
  check((await page.locator('.api-empty').count()) === 1, 'Пустой результат поиска не показывает empty-state');
  await page.locator('.api-empty .text-btn').click();
  await settle(280);
  check((await page.locator('.api-card').count()) === 25, 'Сброс фильтров не возвращает 25 карточек');
  await page.locator('[data-action="open-info"]').click();
  await settle(250);
  check(await page.locator('#info-dialog').evaluate((element) => element.open), 'Кнопка «Как смотреть» не открыла справку');
  await page.locator('#info-dialog [data-action="close-info"]').click();
  await settle(200);

  console.log('6. Логотипы');

  await page.goto(pageUrl, { waitUntil: 'load' });
  await settle(450);
  if (registry.logoIds.length !== 5) {
    note('Проверка логотипов пропущена: пакет ещё не полон.');
  } else {
    await page.locator('[data-shell-mode="logos"]').click();
    await settle(480);
    check((await page.locator('.logo-item').count()) === 5, 'В списке логотипов не пять вариантов');
    check((await page.locator('.logo-thumb svg').count()) === 5, 'В списке логотипов не пять SVG-знаков');

    for (const logoId of EXPECTED_LOGOS) {
      const logo = await page.evaluate((id) => {
        const found = (window.AnonymizerLogoPack.logos || []).find((item) => item.id === id);
        return found ? { name: found.name } : null;
      }, logoId);

      if (!check(Boolean(logo), `Логотип ${logoId} не зарегистрирован`)) {
        continue;
      }

      await page.locator(`.logo-item[data-logo="${logoId}"]`).click();
      await settle(350);
      check((await page.locator('#stage-title').innerText()) === logo.name, `Логотип ${logoId}: заголовок`);

      for (const theme of ['light', 'dark', 'mono']) {
        const errorStart = consoleErrors.length;
        const pageErrorStart = pageErrors.length;

        await page.locator(`.theme-tab[data-theme="${theme}"]`).click();
        await settle(380);
        const state = await page.evaluate(() => {
          const host = document.querySelector('#stage .logo-studio');
          const stageScroll = document.querySelector('#stage-scroll');

          return {
            exists: Boolean(host),
            innerLength: host ? host.innerHTML.length : 0,
            renderErrors: document.querySelectorAll('#stage .render-error').length,
            overflow: stageScroll ? stageScroll.scrollWidth - stageScroll.clientWidth : 0,
            title: (document.querySelector('#stage-title') || {}).textContent || ''
          };
        });

        check(state.exists, `Логотип ${logoId}/${theme}: .logo-studio не найден`);
        check(state.innerLength > 800, `Логотип ${logoId}/${theme}: слишком пустая отрисовка`, String(state.innerLength));
        check(state.renderErrors === 0, `Логотип ${logoId}/${theme}: render-error`);
        check(state.overflow <= 1, `Логотип ${logoId}/${theme}: горизонтальное переполнение`, `${state.overflow}px`);
        const errs = await readErrorsSince(errorStart);
        const pageErrs = pageErrors.slice(pageErrorStart);
        check(errs.console.length === 0 && pageErrs.length === 0, `Логотип ${logoId}/${theme}: ошибки консоли`, [...errs.console, ...pageErrs].slice(0, 2).join(' | '));
        await frameScreenshot(`logo-${logoId}-${theme}.png`);
      }
    }

    await page.locator('[data-shell-mode="api"]').click();
    await settle(420);
    await page.locator('[data-shell-mode="logos"]').click();
    await settle(420);
    check((await page.locator('#stage .logo-studio').count()) === 1, 'Возврат в раздел логотипов не отрисовал знак');
  }

  console.log('7. Мобильная оболочка и адаптивность');

  const mobile = await context.newPage();
  const mobileErrors = [];
  mobile.on('console', (message) => { if (message.type() === 'error') mobileErrors.push(message.text()); });
  mobile.on('pageerror', (error) => mobileErrors.push(error.message));
  await mobile.setViewportSize({ width: 390, height: 844 });
  await mobile.goto(pageUrl + '#mode=concepts&concept=strike&scenario=overview', { waitUntil: 'load' });
  await mobile.evaluate(() => document.fonts.ready.then(() => true));
  await mobile.waitForTimeout(500);
  await mobile.screenshot({ path: path.join(outDir, 'mobile-initial-overview.png') });

  async function mobileMetrics() {
    return mobile.evaluate(() => {
      const root = document.querySelector('#stage .concept-root');
      const stageScroll = document.querySelector('#stage-scroll');
      const frameBody = document.querySelector('#frame .frame-body');
      const title = document.querySelector('#stage-title');
      const menu = document.querySelector('.mobile-menu');

      return {
        docOverflow: document.documentElement.scrollWidth - window.innerWidth,
        rootExists: Boolean(root),
        rootOverflow: root ? root.scrollWidth - root.clientWidth : 0,
        rootWidth: root ? Math.round(root.getBoundingClientRect().width) : 0,
        rootHeight: root ? Math.round(root.getBoundingClientRect().height) : 0,
        renderErrors: document.querySelectorAll('#stage .render-error').length,
        frameBodyOverflow: frameBody ? frameBody.scrollWidth - frameBody.clientWidth : 0,
        stageScrollOverflow: stageScroll ? stageScroll.scrollWidth - stageScroll.clientWidth : 0,
        title: title ? title.textContent : '',
        menuVisible: menu ? getComputedStyle(menu).display !== 'none' : false
      };
    });
  }

  let metrics = await mobileMetrics();
  check(metrics.rootExists, 'Мобильный старт: нет концепции');
  check(metrics.docOverflow <= 1, 'Мобильный старт: горизонтальная прокрутка страницы', `${metrics.docOverflow}px`);
  check(metrics.rootOverflow <= 1, 'Мобильный старт: горизонтальное переполнение концепции', `${metrics.rootOverflow}px`);
  check(metrics.renderErrors === 0, 'Мобильный старт: render-error');
  check(metrics.menuVisible, 'Мобильный старт: кнопка меню не видна');

  await mobile.locator('.mobile-menu').click();
  await mobile.waitForTimeout(400);
  check(await mobile.locator('#app').evaluate((element) => element.classList.contains('sidebar-open')), 'Мобильное меню не открылось');
  await mobile.screenshot({ path: path.join(outDir, 'mobile-sidebar.png') });
  await mobile.locator('.concept-pick[data-concept="control"]').click();
  await mobile.waitForTimeout(500);
  metrics = await mobileMetrics();
  check(metrics.title === 'Диспетчерская', 'Выбор концепции в мобильном меню не сработал', metrics.title);
  check(!(await mobile.locator('#app').evaluate((element) => element.classList.contains('sidebar-open'))), 'Мобильное меню не закрылось после выбора');
  check(metrics.docOverflow <= 1, 'Мобильная концепция control: прокрутка страницы', `${metrics.docOverflow}px`);
  check(metrics.rootOverflow <= 1, 'Мобильная концепция control: переполнение', `${metrics.rootOverflow}px`);

  await mobile.locator('.scenario-tab[data-scenario="scan"]').click();
  await mobile.waitForTimeout(450);
  metrics = await mobileMetrics();
  check(metrics.rootExists, 'Мобильный ScanText не отрисован');
  check(metrics.rootOverflow <= 1, 'Мобильный ScanText control: переполнение', `${metrics.rootOverflow}px`);
  await mobile.screenshot({ path: path.join(outDir, 'mobile-control-scan.png') });

  await mobile.locator('[data-action="set-viewport"][data-viewport="mobile"]').click();
  await mobile.waitForTimeout(400);
  check(await mobile.locator('#frame').evaluate((element) => element.classList.contains('viewport-mobile')), 'Мобильный переключатель 390px не сработал');
  metrics = await mobileMetrics();
  check(metrics.docOverflow <= 1, 'Мобильный просмотр 390px: прокрутка страницы', `${metrics.docOverflow}px`);
  check(metrics.rootOverflow <= 1, 'Мобильный просмотр 390px: переполнение', `${metrics.rootOverflow}px`);

  for (const [id, group, number] of EXPECTED_CONCEPTS) {
    if (!registry.concepts.some((item) => item.id === id)) {
      continue;
    }

    await mobile.evaluate((conceptId) => {
      window.location.hash = 'mode=concepts&concept=' + conceptId + '&scenario=overview&viewport=desktop';
    }, id);
    await mobile.waitForTimeout(460);
    await mobile.evaluate(() => document.fonts.ready.then(() => true));
    metrics = await mobileMetrics();
    check(metrics.rootExists, `Мобильная концепция ${id}: нет отрисовки`);
    check(metrics.renderErrors === 0, `Мобильная концепция ${id}: render-error`);
    check(metrics.docOverflow <= 1, `Мобильная концепция ${id}: прокрутка страницы`, `${metrics.docOverflow}px`);
    check(metrics.rootOverflow <= 1, `Мобильная концепция ${id}: переполнение`, `${metrics.rootOverflow}px`);
    check(metrics.frameBodyOverflow <= 1, `Мобильная концепция ${id}: переполнение рамки`, `${metrics.frameBodyOverflow}px`);
    await mobile.screenshot({ path: path.join(outDir, `mobile-${slug(number)}-${id}-overview.png`) });

    // Каждый второй сценарий проверяем на мобильном без скриншота.
    if (id === 'strike' || id === 'control' || id === 'thread') {
      for (const scenario of SCENARIOS) {
        await mobile.locator(`.scenario-tab[data-scenario="${scenario}"]`).click();
        await mobile.waitForTimeout(360);
        metrics = await mobileMetrics();
        check(metrics.rootExists, `Мобильная концепция ${id}/${scenario}: нет отрисовки`);
        check(metrics.renderErrors === 0, `Мобильная концепция ${id}/${scenario}: render-error`);
        check(metrics.rootOverflow <= 1, `Мобильная концепция ${id}/${scenario}: переполнение`, `${metrics.rootOverflow}px`);
      }
    }
  }

  await mobile.evaluate(() => {
    window.location.hash = 'mode=concepts&concept=strike&scenario=overview&pins=strike,control,thread&compare=1&viewport=desktop';
  });
  await mobile.waitForTimeout(560);
  const mobileCompare = await mobile.evaluate(() => {
    const grid = document.querySelector('.compare-grid');
    const cols = Array.from(document.querySelectorAll('.compare-col'));

    return {
      columns: cols.length,
      roots: document.querySelectorAll('.compare-body .concept-root').length,
      flexDirection: grid ? getComputedStyle(grid).flexDirection : '',
      maxColWidth: cols.reduce((max, col) => Math.max(max, col.getBoundingClientRect().width), 0),
      docOverflow: document.documentElement.scrollWidth - window.innerWidth,
      renderErrors: document.querySelectorAll('#stage .render-error').length
    };
  });
  check(mobileCompare.columns === 3 && mobileCompare.roots === 3, 'Мобильное сравнение: не три колонки/концепции', JSON.stringify(mobileCompare));
  check(mobileCompare.flexDirection === 'column', 'Мобильное сравнение: колонки не перестроились в столбец', mobileCompare.flexDirection);
  check(mobileCompare.maxColWidth <= 520, 'Мобильное сравнение: слишком широкая колонка', `${Math.round(mobileCompare.maxColWidth)}px`);
  check(mobileCompare.docOverflow <= 1, 'Мобильное сравнение: прокрутка страницы', `${mobileCompare.docOverflow}px`);
  check(mobileCompare.renderErrors === 0, 'Мобильное сравнение: render-error');
  await mobile.screenshot({ path: path.join(outDir, 'mobile-compare.png') });

  await mobile.evaluate(() => { window.location.hash = 'mode=api'; });
  await mobile.waitForTimeout(450);
  metrics = await mobileMetrics();
  await mobile.screenshot({ path: path.join(outDir, 'mobile-api.png') });
  const apiMobileOverflow = await mobile.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
  check(apiMobileOverflow <= 1, 'Мобильная API-карта: прокрутка страницы', `${apiMobileOverflow}px`);

  if (registry.logoIds.length === 5) {
    for (const logoId of EXPECTED_LOGOS) {
      await mobile.evaluate((id) => {
        window.location.hash = 'mode=logos&logo=' + id + '&theme=light&viewport=desktop';
      }, logoId);
      await mobile.waitForTimeout(380);
      const logoState = await mobile.evaluate(() => {
        const host = document.querySelector('#stage .logo-studio');
        return {
          exists: Boolean(host),
          overflow: document.documentElement.scrollWidth - window.innerWidth,
          renderErrors: document.querySelectorAll('#stage .render-error').length
        };
      });
      check(logoState.exists, `Мобильный логотип ${logoId}: не отрисован`);
      check(logoState.renderErrors === 0, `Мобильный логотип ${logoId}: render-error`);
      check(logoState.overflow <= 1, `Мобильный логотип ${logoId}: прокрутка страницы`, `${logoState.overflow}px`);
      await mobile.screenshot({ path: path.join(outDir, `mobile-logo-${logoId}.png`) });
    }
  }

  check(mobileErrors.length === 0, 'Мобильная версия: ошибки консоли', mobileErrors.slice(0, 3).join(' | '));
  check(networkRequests.length === 0, 'Страница должна делать ноль сетевых запросов', networkRequests.slice(0, 3).join(', '));
  check(consoleErrors.length === 0, 'Ошибки консоли на десктопе', consoleErrors.slice(0, 3).join(' | '));
  check(pageErrors.length === 0, 'Необработанные ошибки страницы', pageErrors.slice(0, 3).join(' | '));

  await browser.close();

  const report = {
    checks,
    failures,
    notes,
    screenshotsDir: takeShots ? outDir : null,
    generatedAt: new Date().toISOString()
  };
  fs.writeFileSync(path.join(outDir, 'qa-report.json'), JSON.stringify(report, null, 2), 'utf8');

  console.log('');
  console.log(`Проверок: ${checks}. Провалов: ${failures.length}.`);

  if (failures.length) {
    console.log('ПРОВАЛЫ:');
    failures.forEach((failure) => console.log(`- ${failure}`));
    process.exitCode = 1;
  } else {
    console.log('Все проверки прошли.');
  }

  if (takeShots) {
    console.log(`Скриншоты и qa-report.json: ${outDir}`);
  }
}

main().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});
