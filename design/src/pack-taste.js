/*
 * Пакет «Вкус и арт-дирекшн»: пять отдельных направлений для «Анонимайзера».
 * T1 Вычерк · T2 Тёмная комната · T3 Транзит · T4 Бланк · T5 Слепое пятно.
 *
 * Файл — обычный браузерный скрипт. Все стили скоупятся под .c-<id>,
 * render() — чистая функция без сетевых запросов и без глобального состояния.
 * Документы, люди, сессии и адреса в разметке синтетические.
 */
(function () {
  'use strict';

  window.AnonymizerPacks = window.AnonymizerPacks || [];

  /* ============================================================
   * Общие помощники пакета (только чистые функции).
   * ============================================================ */

  function pad2(value) {
    return value < 10 ? '0' + value : String(value);
  }

  function plural(count, one, few, many) {
    var mod10 = count % 10;
    var mod100 = count % 100;

    if (mod10 === 1 && mod100 !== 11) {
      return one;
    }

    if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) {
      return few;
    }

    return many;
  }

  function routeWord(count) {
    return count + ' ' + plural(count, 'маршрут', 'маршрута', 'маршрутов');
  }

  function currentSession(sessions) {
    return sessions.filter(function (item) {
      return item.current;
    })[0];
  }

  function otherSessions(sessions) {
    return sessions.filter(function (item) {
      return !item.current;
    });
  }

  function firstFinding(ctx, category) {
    var list = ctx.sample.findings.filter(function (item) {
      return item.cat === category;
    });

    return list.length ? list[0].value : '';
  }

  function countsLine(sample) {
    var counts = sample.counts;
    var cat = sample.categories;

    return cat.phone + ' — ' + counts.phone + ' · ' + cat.email + ' — ' + counts.email + ' · ' + cat.inn + ' — ' + counts.inn;
  }

  function scanFilters(ctx, cls, labels) {
    var counts = ctx.sample.counts;
    var set = [
      ['all', labels.all, counts.total],
      ['phone', labels.phone, counts.phone],
      ['email', labels.email, counts.email],
      ['inn', labels.inn, counts.inn]
    ];

    return set.map(function (item) {
      var pressed = item[0] === 'all' ? 'true' : 'false';

      return '<button type="button" class="' + cls + '" data-scan-filter="' + item[0] + '" aria-pressed="' + pressed + '">' +
        '<span class="' + cls + '__label">' + ctx.esc(item[1]) + '</span>' +
        '<span class="' + cls + '__n">' + item[2] + '</span>' +
        '</button>';
    }).join('');
  }

  function methodRoutes(ctx, method) {
    return ctx.api.routes.filter(function (route) {
      return route.method === method;
    });
  }

  function mapLines(lines, build) {
    return lines.map(function (html, index) {
      return build(html, index);
    }).join('');
  }

  /* ============================================================
   * T1 · ВЫЧЕРК / STRIKE
   * Костяная бумага, чёрная краска, сигнальная плашка.
   * Oswald — плакат, Golos Text — речь, JetBrains Mono — разметка.
   * ============================================================ */

  var CSS_STRIKE = `
/* ---------- T1 · Вычерк: основа ---------- */
.c-strike {
  --s-paper: #efeade;
  --s-paper-2: #e5dfd0;
  --s-paper-3: #f8f4ea;
  --s-ink: #101010;
  --s-ink-soft: #0c0c0b;
  --s-signal: #ff4a1f;
  --s-mute: #545048;
  --s-line: rgba(16, 16, 16, .3);
  background: var(--s-paper);
  color: var(--s-ink);
}
.c-strike .s-root {
  position: relative;
  overflow: hidden;
  background-color: var(--s-paper);
  background-image: repeating-linear-gradient(0deg, rgba(16, 16, 16, .022) 0, rgba(16, 16, 16, .022) 1px, transparent 1px, transparent 4px);
  color: var(--s-ink);
  font-family: 'Golos Text Variable', 'Arial', sans-serif;
  font-size: 16px;
  line-height: 1.45;
  -webkit-font-smoothing: antialiased;
}
.c-strike .s-root button { font-family: inherit; cursor: pointer; -webkit-appearance: none; appearance: none; }
.c-strike .s-root :focus-visible { outline: 3px solid var(--s-ink); outline-offset: 3px; }
.c-strike .s-root ::selection { background: var(--s-signal); color: var(--s-ink-soft); }
.c-strike .s-wrap { width: 100%; padding-inline: clamp(20px, 4.4cqw, 64px); }
.c-strike .s-mono { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; }

/* ---------- Шапка ---------- */
.c-strike .s-top { padding: clamp(16px, 2.2cqw, 30px) clamp(20px, 4.4cqw, 64px) 0; }
.c-strike .s-top__row { display: flex; align-items: center; justify-content: space-between; gap: 12px 18px; padding-bottom: clamp(12px, 1.5cqw, 20px); }
.c-strike .s-brand { display: inline-flex; align-items: center; gap: .5em; margin: 0; padding: 0; border: 0; background: none; color: var(--s-ink); font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 700; font-size: clamp(19px, 2.15cqw, 28px); letter-spacing: .025em; text-transform: uppercase; line-height: 1; }
.c-strike .s-brand__mark { display: inline-grid; place-items: center; width: 1.22em; height: 1.22em; background: var(--s-signal); color: var(--s-ink-soft); font-size: .86em; transform: rotate(-3deg); }
.c-strike .s-top__edition { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .12em; text-transform: uppercase; white-space: nowrap; }
.c-strike .s-nav { display: flex; flex-wrap: wrap; gap: clamp(2px, .6cqw, 10px); padding-top: 10px; border-top: 2px solid var(--s-ink); }
.c-strike .s-nav__item { margin: 0; padding: 8px 10px; border: 0; background: none; color: var(--s-ink); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-weight: 700; font-size: clamp(12px, 1.02cqw, 14px); letter-spacing: .09em; text-transform: uppercase; line-height: 1; transition: background-color .16s ease, color .16s ease; }
.c-strike .s-nav__item:hover { background: var(--s-paper-2); }
.c-strike .s-nav__item.is-on,
.c-strike .s-nav__item[aria-current="page"] { background: var(--s-ink); color: var(--s-paper); }

.c-strike .s-kicker { margin: 0 0 12px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(12px, 1.02cqw, 14px); font-weight: 600; letter-spacing: .09em; text-transform: uppercase; line-height: 1.4; color: var(--s-mute); }
.c-strike .s-kicker::before { content: ""; display: inline-block; width: .62em; height: .62em; margin-right: .55em; background: var(--s-signal); transform: translateY(-.04em); }

/* ---------- Кнопки ---------- */
.c-strike .s-btn { display: inline-flex; align-items: center; justify-content: center; gap: 10px; margin: 0; padding: 15px 22px; min-height: 52px; border: 2px solid var(--s-ink); background: transparent; color: var(--s-ink); font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 600; font-size: clamp(16px, 1.5cqw, 20px); letter-spacing: .06em; text-transform: uppercase; line-height: 1; text-align: center; transition: transform .16s ease, box-shadow .16s ease, background-color .16s ease, color .16s ease, border-color .16s ease; }
.c-strike .s-btn--signal { background: var(--s-signal); color: var(--s-ink-soft); box-shadow: 4px 4px 0 var(--s-ink); min-height: 56px; padding-inline: clamp(20px, 2.2cqw, 30px); }
.c-strike .s-btn--signal:hover { transform: translate(-2px, -2px); box-shadow: 6px 6px 0 var(--s-ink); }
.c-strike .s-btn--signal:active { transform: translate(2px, 2px); box-shadow: 1px 1px 0 var(--s-ink); }
.c-strike .s-btn--ghost { border-color: transparent; border-bottom: 2px solid var(--s-ink); padding: 10px 2px 8px; min-height: 0; }
.c-strike .s-btn--ghost:hover { border-bottom-color: var(--s-signal); }
.c-strike .s-btn--ink { background: var(--s-ink); color: var(--s-paper); }
.c-strike .s-btn--ink:hover { background: var(--s-signal); color: var(--s-ink-soft); }
.c-strike .s-btn--paper { background: var(--s-paper); color: var(--s-ink); border-color: var(--s-paper); box-shadow: 4px 4px 0 var(--s-signal); }
.c-strike .s-btn--paper:hover { transform: translate(-2px, -2px); box-shadow: 6px 6px 0 var(--s-signal); }
.c-strike .s-btn--end { min-height: 40px; padding: 9px 13px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .05em; }
.c-strike .s-btn--end:hover { background: var(--s-ink); color: var(--s-paper); }

/* ---------- Обложка ---------- */
.c-strike .s-hero { padding-top: clamp(28px, 4.4cqw, 64px); padding-bottom: clamp(32px, 4.4cqw, 64px); }
.c-strike .s-title { margin: 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 700; font-size: clamp(44px, 13.8cqw, 198px); line-height: .82; letter-spacing: -.012em; text-transform: uppercase; }
.c-strike .s-line { display: block; }
.c-strike .s-line--redacted { display: flex; align-items: center; gap: clamp(10px, 1.5cqw, 24px); height: .84em; }
.c-strike .s-slab { position: relative; display: block; flex: 0 0 auto; width: min(58%, 660px); height: .62em; background: var(--s-signal); transform: rotate(-.7deg); box-shadow: .045em .05em 0 var(--s-ink); overflow: hidden; }
.c-strike .s-slab__ghost { position: absolute; left: clamp(8px, 1.2cqw, 18px); bottom: clamp(5px, .65cqw, 10px); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(12px, 1.15cqw, 16px); font-weight: 700; letter-spacing: .04em; color: rgba(12, 12, 11, .82); line-height: 1; white-space: nowrap; }
.c-strike .s-slab-note { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(12px, 1.2cqw, 16px); font-weight: 700; letter-spacing: .08em; text-transform: uppercase; line-height: 1; transform: translateY(.05em); white-space: nowrap; }
.c-strike .s-dot { color: var(--s-signal); }

.c-strike .s-lead { display: grid; grid-template-columns: minmax(0, 1.15fr) minmax(0, .85fr); gap: clamp(20px, 4cqw, 64px); align-items: end; margin-top: clamp(26px, 3.2cqw, 48px); padding-top: clamp(16px, 2cqw, 26px); border-top: 2px solid var(--s-ink); }
.c-strike .s-lead__say { margin: 0; max-width: 30ch; font-size: clamp(18px, 2.05cqw, 29px); font-weight: 500; line-height: 1.28; letter-spacing: -.012em; text-wrap: pretty; }
.c-strike .s-cta { display: flex; flex-direction: column; align-items: flex-start; gap: 14px; }
.c-strike .s-cta__note { margin: 2px 0 0; max-width: 36ch; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.55; letter-spacing: .02em; color: var(--s-mute); }

/* ---------- Образец в чёрной полосе ---------- */
.c-strike .s-proof { margin-top: clamp(6px, 1cqw, 14px); padding: clamp(28px, 4cqw, 58px) 0; background: var(--s-ink); color: var(--s-paper); }
.c-strike .s-proof__top { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 8px 24px; padding-bottom: 14px; border-bottom: 1px solid rgba(239, 234, 222, .32); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .08em; text-transform: uppercase; line-height: 1.4; }
.c-strike .s-proof__tag { color: var(--s-signal); }
.c-strike .s-proof__src { color: rgba(239, 234, 222, .78); }
.c-strike .s-proof__body { display: grid; grid-template-columns: minmax(0, 1.4fr) minmax(0, .6fr); gap: clamp(22px, 4cqw, 64px); align-items: end; padding-top: clamp(18px, 2.4cqw, 32px); }
.c-strike .s-proof__text { margin: 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 500; font-size: clamp(19px, 2.05cqw, 30px); line-height: 1.32; letter-spacing: .002em; }
.c-strike .s-proof__line { display: block; }
.c-strike .s-proof .ent { display: inline; padding: .02em .22em .06em; margin-inline: .06em; background: var(--s-signal); color: var(--s-ink-soft); font-weight: 600; border-radius: 1px; white-space: nowrap; -webkit-box-decoration-break: clone; box-decoration-break: clone; }
.c-strike .s-proof__side { display: flex; flex-direction: column; align-items: flex-start; gap: 14px; }
.c-strike .s-proof__count { margin: 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 700; font-size: clamp(30px, 3.8cqw, 56px); line-height: .95; text-transform: uppercase; }
.c-strike .s-proof__list { margin: 0; padding: 0; list-style: none; display: flex; flex-direction: column; gap: 3px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; line-height: 1.5; color: rgba(239, 234, 222, .84); }
.c-strike .s-proof__side .s-btn { margin-top: 6px; }
.c-strike .s-proof :focus-visible { outline-color: var(--s-signal); }

/* ---------- Путь документа ---------- */
.c-strike .s-steps { padding-top: clamp(34px, 4.6cqw, 72px); padding-bottom: clamp(8px, 1.4cqw, 20px); }
.c-strike .s-steps__head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 8px 24px; margin-bottom: clamp(16px, 2cqw, 26px); }
.c-strike .s-steps__title { margin: 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 600; font-size: clamp(26px, 3cqw, 44px); line-height: 1; text-transform: uppercase; }
.c-strike .s-steps__note { margin: 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .06em; text-transform: uppercase; color: var(--s-mute); }
.c-strike .s-steps__list { margin: 0; padding: 0; list-style: none; }
.c-strike .s-step { display: grid; grid-template-columns: clamp(44px, 5cqw, 76px) minmax(0, .62fr) minmax(0, 1.38fr); gap: clamp(12px, 2.4cqw, 36px); align-items: baseline; padding: clamp(14px, 1.8cqw, 24px) 0; border-top: 2px solid var(--s-ink); }
.c-strike .s-step:last-child { border-bottom: 2px solid var(--s-ink); }
.c-strike .s-step__no { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(12px, 1.06cqw, 14px); font-weight: 700; letter-spacing: .06em; }
.c-strike .s-step__name { margin: 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 600; font-size: clamp(26px, 3.3cqw, 50px); line-height: .95; letter-spacing: -.005em; text-transform: uppercase; }
.c-strike .s-step__text { margin: 0; max-width: 56ch; font-size: clamp(15px, 1.4cqw, 19px); line-height: 1.45; }

/* ---------- Подвал ---------- */
.c-strike .s-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 24px; margin-top: clamp(8px, 1.4cqw, 20px); padding: 20px clamp(20px, 4.4cqw, 64px) 30px; border-top: 2px solid var(--s-ink); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.5; letter-spacing: .03em; color: var(--s-mute); }

/* ---------- Проверка текста ---------- */
.c-strike .s-scan { padding-top: clamp(26px, 3.6cqw, 52px); padding-bottom: clamp(24px, 3.4cqw, 48px); }
.c-strike .s-scan__head { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 18px 32px; margin-bottom: clamp(22px, 3cqw, 42px); }
.c-strike .s-scan__title { margin: 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 700; font-size: clamp(40px, 6.6cqw, 104px); line-height: .9; letter-spacing: -.01em; text-transform: uppercase; }
.c-strike .s-scan__sub { margin: 14px 0 0; max-width: 50ch; font-size: clamp(15px, 1.35cqw, 18px); line-height: 1.45; }
.c-strike .s-score { flex: 0 0 auto; display: flex; align-items: center; gap: clamp(10px, 1.3cqw, 20px); padding: clamp(10px, 1.2cqw, 18px) clamp(16px, 1.8cqw, 26px); background: var(--s-signal); color: var(--s-ink-soft); border: 2px solid var(--s-ink); box-shadow: 5px 5px 0 var(--s-ink); transform: rotate(-1.2deg); }
.c-strike .s-score__n { font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 700; font-size: clamp(46px, 5.4cqw, 80px); line-height: .82; }
.c-strike .s-score__l { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(12px, 1.04cqw, 14px); font-weight: 700; letter-spacing: .06em; text-transform: uppercase; line-height: 1.35; }
.c-strike .s-scan__body { display: grid; grid-template-columns: minmax(0, 1.14fr) minmax(0, .86fr); gap: clamp(22px, 3.4cqw, 52px); align-items: start; }
.c-strike .s-doc { position: relative; overflow: hidden; padding: clamp(20px, 2.6cqw, 38px); background: var(--s-paper-3); border: 2px solid var(--s-ink); box-shadow: 8px 8px 0 var(--s-ink); }
.c-strike .s-doc__bar { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 16px; padding-bottom: 12px; margin-bottom: clamp(16px, 2cqw, 26px); border-bottom: 2px solid var(--s-ink); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .06em; text-transform: uppercase; line-height: 1.4; }
.c-strike .s-doc__title { margin: 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 600; font-size: clamp(28px, 3cqw, 44px); line-height: 1; }
.c-strike .s-doc__sub { margin: 8px 0 clamp(18px, 2.2cqw, 30px); font-size: 14px; line-height: 1.4; color: var(--s-mute); }
.c-strike .s-doc__row { display: grid; grid-template-columns: 2.1em minmax(0, 1fr); gap: .35em; }
.c-strike .s-doc__row + .s-doc__row { margin-top: .3em; }
.c-strike .s-doc__no { padding-top: .5em; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .02em; color: var(--s-mute); }
.c-strike .s-doc__line { margin: 0; font-size: clamp(17px, 1.6cqw, 22px); line-height: 1.62; overflow-wrap: anywhere; }
.c-strike .s-doc .ent { background: var(--s-signal); color: var(--s-ink-soft); font-weight: 600; padding: .05em .2em .1em; margin: 0 .06em; border-radius: 1px; -webkit-box-decoration-break: clone; box-decoration-break: clone; transition: opacity .2s ease; }
.c-strike .s-doc__foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 16px; margin-top: clamp(18px, 2.2cqw, 28px); padding-top: 12px; border-top: 1px solid var(--s-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .06em; text-transform: uppercase; line-height: 1.4; color: var(--s-mute); }
.c-strike .s-scanbar { position: absolute; inset: 0; overflow: hidden; pointer-events: none; z-index: 4; }
.c-strike .s-scanbar__beam { position: absolute; left: 0; right: 0; top: -16%; height: 58px; opacity: 0; background: linear-gradient(180deg, rgba(255, 74, 31, 0) 0%, rgba(255, 74, 31, .5) 55%, rgba(255, 74, 31, .92) 88%, rgba(16, 16, 16, .9) 100%); mix-blend-mode: multiply; }
.c-strike .s-scan.is-scanning .s-scanbar__beam { opacity: 1; animation: strike-beam .9s linear 1; }
.c-strike .s-scan.is-scanning [data-action="scan"] { background: var(--s-ink); color: var(--s-paper); }
@keyframes strike-beam {
  0% { top: -16%; }
  100% { top: 104%; }
}
.c-strike .s-find__head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 6px 16px; margin-bottom: 14px; }
.c-strike .s-find__title { margin: 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 600; font-size: clamp(26px, 2.8cqw, 40px); line-height: 1; text-transform: uppercase; }
.c-strike .s-find__meta { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .05em; text-transform: uppercase; color: var(--s-mute); }
.c-strike .s-filters { display: flex; flex-wrap: wrap; gap: 6px; margin-bottom: clamp(14px, 1.8cqw, 22px); }
.c-strike .s-filter { display: inline-flex; align-items: baseline; gap: .55em; margin: 0; padding: 8px 10px; border: 2px solid var(--s-ink); background: transparent; color: var(--s-ink); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .05em; text-transform: uppercase; line-height: 1; transition: background-color .15s ease, color .15s ease; }
.c-strike .s-filter:hover { background: var(--s-paper-3); }
.c-strike .s-filter[aria-pressed="true"] { background: var(--s-ink); color: var(--s-paper); }
.c-strike .s-filter__n { font-weight: 500; opacity: .72; }
.c-strike .s-find__list { margin: 0; padding: 0; list-style: none; border-top: 2px solid var(--s-ink); }
.c-strike .s-find__row { display: grid; grid-template-columns: 2.2em minmax(0, 1fr) auto; gap: .35em clamp(8px, 1cqw, 14px); align-items: start; padding: clamp(10px, 1.3cqw, 16px) 0; border-bottom: 1px solid var(--s-ink); transition: opacity .2s ease; }
.c-strike .s-find__no { padding-top: 3px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; color: var(--s-mute); }
.c-strike .s-find__main { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 10px; min-width: 0; }
.c-strike .s-find__cat { display: inline-block; padding: 4px 7px 3px; background: var(--s-signal); color: var(--s-ink-soft); font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 600; font-size: 13px; letter-spacing: .05em; line-height: 1; text-transform: uppercase; white-space: nowrap; }
.c-strike .s-find__val { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(13px, 1.14cqw, 16px); font-weight: 600; line-height: 1.35; overflow-wrap: anywhere; }
.c-strike .s-find__coord { display: flex; flex-direction: column; align-items: flex-end; gap: 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.35; color: var(--s-mute); white-space: nowrap; }
.c-strike .s-find__total { margin: 14px 0 0; font-size: 15px; font-weight: 500; line-height: 1.45; }
.c-strike .s-scan__actions { display: flex; flex-wrap: wrap; align-items: center; gap: 16px 22px; margin-top: clamp(18px, 2.2cqw, 28px); }
.c-strike .s-scan__next { flex: 1 1 210px; min-width: 0; margin: 0; font-size: 14px; line-height: 1.45; }
.c-strike .s-honest { margin: clamp(16px, 2cqw, 24px) 0 0; padding-top: 12px; border-top: 1px dashed var(--s-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.6; letter-spacing: .015em; color: var(--s-mute); }
.c-strike form .s-feedback:empty { display: none; }

/* Фильтры ScanText */
.c-strike [data-scan-root].filter-phone .ent:not(.ent-phone),
.c-strike [data-scan-root].filter-email .ent:not(.ent-email),
.c-strike [data-scan-root].filter-inn .ent:not(.ent-inn) { opacity: .16; }
.c-strike [data-scan-root].filter-phone [data-cat]:not(.ent-phone):not([data-cat="phone"]),
.c-strike [data-scan-root].filter-email [data-cat]:not(.ent-email):not([data-cat="email"]),
.c-strike [data-scan-root].filter-inn [data-cat]:not(.ent-inn):not([data-cat="inn"]) { opacity: .2; }

/* ---------- Вход ---------- */
.c-strike .s-login { display: grid; grid-template-columns: minmax(0, 1.04fr) minmax(0, .96fr); gap: clamp(26px, 5cqw, 84px); align-items: start; padding-top: clamp(30px, 4.6cqw, 68px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-strike .s-login__word { margin: 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 700; font-size: clamp(64px, 12.6cqw, 184px); line-height: .82; letter-spacing: -.015em; text-transform: uppercase; }
.c-strike .s-login__word-dot { color: var(--s-signal); }
.c-strike .s-login__say { margin: clamp(18px, 2.4cqw, 34px) 0 0; max-width: 34ch; font-size: clamp(18px, 2cqw, 28px); font-weight: 500; line-height: 1.3; letter-spacing: -.01em; text-wrap: pretty; }
.c-strike .s-login__slab { position: relative; width: min(72%, 520px); height: clamp(24px, 2.7cqw, 38px); margin-top: clamp(22px, 3cqw, 44px); background: var(--s-signal); transform: rotate(-.8deg); overflow: hidden; box-shadow: 4px 4px 0 var(--s-ink); }
.c-strike .s-login__ghost { position: absolute; left: 12px; top: 50%; transform: translateY(-50%); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .07em; color: rgba(12, 12, 11, .82); line-height: 1; white-space: nowrap; }
.c-strike .s-facts { margin: clamp(22px, 3cqw, 38px) 0 0; padding: 0; max-width: 54ch; border-top: 2px solid var(--s-ink); }
.c-strike .s-facts__i { display: grid; grid-template-columns: clamp(88px, 8.4cqw, 124px) minmax(0, 1fr); gap: 12px; padding: 9px 0; border-bottom: 1px solid var(--s-line); font-size: 13.5px; line-height: 1.45; }
.c-strike .s-facts dt { padding-top: 1px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .05em; text-transform: uppercase; color: var(--s-mute); }
.c-strike .s-facts dd { margin: 0; overflow-wrap: anywhere; }
.c-strike .s-login__card { padding: clamp(22px, 3cqw, 44px); background: var(--s-paper-3); border: 2px solid var(--s-ink); box-shadow: 10px 10px 0 var(--s-ink); }
.c-strike .s-form__title { margin: 0 0 clamp(18px, 2.2cqw, 30px); padding-bottom: 14px; border-bottom: 2px solid var(--s-ink); font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 600; font-size: clamp(24px, 2.6cqw, 38px); line-height: 1; text-transform: uppercase; }
.c-strike .s-field { display: block; margin-bottom: clamp(16px, 2cqw, 26px); }
.c-strike .s-field--pass { position: relative; }
.c-strike .s-field__cap { display: block; margin-bottom: 6px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .08em; text-transform: uppercase; color: var(--s-mute); }
.c-strike .s-field input { display: block; width: 100%; margin: 0; padding: 8px 2px 10px; border: 0; border-bottom: 2px solid var(--s-ink); border-radius: 0; background: transparent; color: var(--s-ink); font-family: 'Golos Text Variable', 'Arial', sans-serif; font-size: clamp(17px, 1.5cqw, 20px); font-weight: 500; line-height: 1.3; transition: background-color .15s ease; }
.c-strike .s-field input::placeholder { color: var(--s-mute); opacity: .8; }
.c-strike .s-field input:focus { outline: 3px solid var(--s-signal); outline-offset: 2px; background: var(--s-paper); }
.c-strike .s-field--pass input { padding-right: 104px; }
.c-strike .s-reveal { position: absolute; right: 0; bottom: 12px; margin: 0; padding: 2px 0; border: 0; border-bottom: 1px solid var(--s-ink); background: transparent; color: var(--s-ink); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .04em; text-transform: uppercase; line-height: 1.2; }
.c-strike .s-reveal:hover { border-bottom-color: var(--s-signal); }
.c-strike .s-feedback { margin: 0 0 16px; padding: 10px 12px; border: 2px solid var(--s-ink); background: var(--s-paper); color: var(--s-ink); font-size: 14px; font-weight: 500; line-height: 1.4; }
.c-strike .s-form.has-error .s-feedback,
.c-strike .s-feedback.has-error { background: var(--s-signal); color: var(--s-ink-soft); }
.c-strike .s-form.is-success .s-feedback,
.c-strike .s-feedback.is-success { background: var(--s-ink); color: var(--s-paper); }
.c-strike .s-form.has-error input { background: rgba(255, 74, 31, .14); }
.c-strike .s-form.is-loading .s-btn[type="submit"] { background: var(--s-ink); color: var(--s-paper); cursor: progress; animation: strike-wait .7s ease-in-out infinite alternate; }
@keyframes strike-wait {
  from { opacity: .7; }
  to { opacity: 1; }
}
.c-strike .s-form__submit { width: 100%; margin-top: 2px; }
.c-strike .s-form__hint { margin: 16px 0 0; font-size: 13px; line-height: 1.5; color: var(--s-mute); }

/* ---------- Сессии ---------- */
.c-strike .s-sessions { padding-top: clamp(28px, 4cqw, 60px); padding-bottom: clamp(26px, 3.6cqw, 52px); }
.c-strike .s-sess__head { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 16px 32px; margin-bottom: clamp(22px, 3cqw, 42px); }
.c-strike .s-sess__title { margin: 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 700; font-size: clamp(52px, 10.4cqw, 156px); line-height: .82; letter-spacing: -.012em; text-transform: uppercase; }
.c-strike .s-sess__sub { margin: 14px 0 0; max-width: 46ch; font-size: clamp(15px, 1.4cqw, 19px); line-height: 1.45; }
.c-strike .s-countslab { flex: 0 0 auto; display: flex; align-items: center; gap: clamp(10px, 1.3cqw, 18px); max-width: 100%; padding: clamp(10px, 1.2cqw, 16px) clamp(14px, 1.7cqw, 24px); background: var(--s-signal); color: var(--s-ink-soft); border: 2px solid var(--s-ink); box-shadow: 5px 5px 0 var(--s-ink); transform: rotate(-1deg); }
.c-strike .s-countslab__l { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .06em; text-transform: uppercase; line-height: 1.35; }
.c-strike .s-countslab__n { font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 700; font-size: clamp(42px, 4.8cqw, 72px); line-height: .8; }
.c-strike .s-sess__grid { display: grid; grid-template-columns: minmax(0, .92fr) minmax(0, 1.08fr); gap: clamp(22px, 3.4cqw, 52px); align-items: start; }
.c-strike .s-sess__intro { margin: 0 0 clamp(16px, 2cqw, 24px); max-width: 44ch; font-size: clamp(15px, 1.4cqw, 18px); line-height: 1.5; }
.c-strike .s-current { padding: clamp(20px, 2.6cqw, 36px); background: var(--s-ink); color: var(--s-paper); }
.c-strike .s-current__tag { display: inline-block; padding: 6px 9px; background: var(--s-signal); color: var(--s-ink-soft); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .07em; text-transform: uppercase; line-height: 1; }
.c-strike .s-current__device { margin: 14px 0 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 500; font-size: clamp(26px, 3cqw, 44px); line-height: 1; text-transform: uppercase; }
.c-strike .s-current__note { margin: 14px 0 0; font-size: 13px; line-height: 1.5; color: rgba(239, 234, 222, .8); }
.c-strike .s-meta { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0 clamp(12px, 2cqw, 28px); margin: clamp(14px, 1.8cqw, 22px) 0 0; padding: 0; }
.c-strike .s-meta__i { padding: 8px 0; border-top: 1px solid rgba(16, 16, 16, .22); }
.c-strike .s-meta__i:last-child:nth-child(odd) { grid-column: 1 / -1; }
.c-strike .s-meta dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .04em; text-transform: uppercase; line-height: 1.4; color: var(--s-mute); }
.c-strike .s-meta dd { margin: 4px 0 0; font-size: 15px; line-height: 1.35; overflow-wrap: anywhere; }
.c-strike .s-current .s-meta__i { border-top-color: rgba(239, 234, 222, .26); }
.c-strike .s-current .s-meta dt { color: rgba(239, 234, 222, .7); }
.c-strike .s-others__head { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px 18px; margin-bottom: 4px; }
.c-strike .s-others__title { margin: 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 600; font-size: clamp(24px, 2.6cqw, 38px); line-height: 1; text-transform: uppercase; }
.c-strike .s-others__list { display: flex; flex-direction: column; }
.c-strike .s-other { padding: clamp(16px, 2cqw, 26px) 0; border-top: 2px solid var(--s-ink); transition: opacity .25s ease; }
.c-strike .s-other:last-of-type { border-bottom: 2px solid var(--s-ink); }
.c-strike .s-other__top { display: flex; flex-wrap: wrap; align-items: flex-start; justify-content: space-between; gap: 10px 18px; }
.c-strike .s-other__index { margin: 0 0 8px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .06em; text-transform: uppercase; color: var(--s-mute); }
.c-strike .s-other__device { margin: 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 500; font-size: clamp(24px, 2.6cqw, 38px); line-height: 1.02; text-transform: uppercase; }
.c-strike .s-other.is-revoked { opacity: .26; text-decoration: line-through; }
.c-strike .s-other.is-revoked .s-btn { pointer-events: none; }
.c-strike .s-sess__feedback { margin-top: 16px; padding: 10px 12px; border: 2px solid var(--s-ink); background: var(--s-paper-3); font-size: 14px; line-height: 1.4; }
.c-strike .s-sess__feedback:empty { display: none; }
.c-strike .s-empty { display: none; margin: 16px 0 0; padding: 16px; border: 2px dashed var(--s-ink); font-size: 15px; line-height: 1.45; }
.c-strike [data-sessions-root]:not(:has([data-session-row])) .s-empty { display: block; }
.c-strike [data-sessions-root]:not(:has([data-session-row])) [data-action="revoke-others"] { display: none; }

/* ---------- API: алфавитный указатель методов ---------- */
.c-strike .s-api { padding-top: clamp(28px, 4cqw, 60px); padding-bottom: clamp(24px, 3.4cqw, 48px); }
.c-strike .s-api__head { display: grid; grid-template-columns: minmax(0, 1.2fr) minmax(0, .8fr); gap: clamp(18px, 4cqw, 60px); align-items: end; margin-bottom: clamp(24px, 3.2cqw, 46px); padding-bottom: clamp(18px, 2.2cqw, 30px); border-bottom: 2px solid var(--s-ink); }
.c-strike .s-api__title { margin: 0; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 700; font-size: clamp(52px, 9.8cqw, 148px); line-height: .82; letter-spacing: -.012em; text-transform: uppercase; }
.c-strike .s-api__sub { margin: 0; max-width: 42ch; font-size: clamp(15px, 1.45cqw, 19px); line-height: 1.5; }
.c-strike .s-method { display: grid; grid-template-columns: clamp(96px, 15cqw, 216px) minmax(0, 1fr); gap: clamp(14px, 2.6cqw, 44px); padding: clamp(18px, 2.4cqw, 34px) 0 clamp(10px, 1.4cqw, 20px); border-top: 2px solid var(--s-ink); }
.c-strike .s-method__letter { display: flex; flex-direction: column; align-items: flex-start; }
.c-strike .s-method__big { font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 700; font-size: clamp(72px, 11cqw, 168px); line-height: .78; letter-spacing: -.02em; }
.c-strike .s-method__name { margin-top: 8px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; font-weight: 700; letter-spacing: .1em; line-height: 1.3; }
.c-strike .s-method__count { margin-top: 4px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .03em; line-height: 1.4; color: var(--s-mute); }
.c-strike .s-method--pipe { padding-inline: clamp(14px, 2cqw, 28px); background: var(--s-ink); color: var(--s-paper); border-top-color: var(--s-ink); }
.c-strike .s-method--pipe .s-method__big { color: var(--s-signal); }
.c-strike .s-method--pipe .s-method__count { color: rgba(239, 234, 222, .74); }
.c-strike .s-route { padding: clamp(14px, 1.8cqw, 22px) 0; border-top: 2px solid var(--s-ink); }
.c-strike .s-route:first-child { padding-top: 0; border-top: 0; }
.c-strike .s-route__head { display: flex; flex-wrap: wrap; align-items: baseline; gap: 6px 12px; }
.c-strike .s-route__m { padding: 3px 6px; background: var(--s-ink); color: var(--s-paper); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 800; letter-spacing: .06em; line-height: 1.2; }
.c-strike .s-route__path { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(15px, 1.35cqw, 18px); font-weight: 700; line-height: 1.35; overflow-wrap: anywhere; }
.c-strike .s-route__title { margin: 8px 0 10px; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 500; font-size: clamp(21px, 2cqw, 28px); line-height: 1.06; letter-spacing: .005em; text-transform: uppercase; }
.c-strike .s-route__meta { margin: 0; display: grid; grid-template-columns: repeat(auto-fit, minmax(168px, 1fr)); gap: 8px 20px; }
.c-strike .s-route__cell { min-width: 0; }
.c-strike .s-route__meta dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .05em; line-height: 1.4; text-transform: uppercase; color: var(--s-mute); }
.c-strike .s-route__meta dd { margin: 2px 0 0; font-size: 15px; line-height: 1.4; overflow-wrap: anywhere; }
.c-strike .s-route__note { margin: 10px 0 0; max-width: 80ch; font-size: 14px; line-height: 1.5; }
.c-strike .s-route__tag { display: inline-block; margin-top: 8px; padding: 4px 7px; background: var(--s-signal); color: var(--s-ink-soft); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .04em; line-height: 1.3; text-transform: uppercase; }
.c-strike .s-method--pipe .s-route { border-top-color: rgba(239, 234, 222, .28); }
.c-strike .s-method--pipe .s-route__m { background: var(--s-signal); color: var(--s-ink-soft); }
.c-strike .s-method--pipe .s-route__meta dt { color: rgba(239, 234, 222, .72); }
.c-strike .s-method--pipe .s-route__tag { background: var(--s-paper); color: var(--s-ink); }

/* ---------- Адаптация Вычерка ---------- */
@container (max-width: 980px) {
  .c-strike .s-scan__body { grid-template-columns: 1fr; }
  .c-strike .s-sess__grid { grid-template-columns: 1fr; }
  .c-strike .s-login { grid-template-columns: 1fr; gap: 28px; }
  .c-strike .s-api__head { grid-template-columns: 1fr; }
  .c-strike .s-proof__body { grid-template-columns: 1fr; align-items: start; }
  .c-strike .s-proof__side { gap: 12px; }
}
@container (max-width: 760px) {
  .c-strike .s-lead { grid-template-columns: 1fr; align-items: start; }
  .c-strike .s-method { grid-template-columns: 1fr; gap: 12px; }
  .c-strike .s-method__letter { flex-direction: row; flex-wrap: wrap; align-items: baseline; gap: 4px 12px; }
  .c-strike .s-method__big { font-size: clamp(58px, 13cqw, 104px); }
  .c-strike .s-method__name,
  .c-strike .s-method__count { margin-top: 0; }
  .c-strike .s-step { grid-template-columns: 34px minmax(0, 1fr); gap: 5px 14px; align-items: start; }
  .c-strike .s-step__no { grid-column: 1; grid-row: 1; padding-top: .3em; }
  .c-strike .s-step__name { grid-column: 2; grid-row: 1; }
  .c-strike .s-step__text { grid-column: 2; grid-row: 2; }
  .c-strike .s-scan__head { align-items: flex-start; }
  .c-strike .s-api__sub { max-width: none; }
}
@container (max-width: 480px) {
  .c-strike .s-top__row { gap: 8px 12px; }
  .c-strike .s-top__edition { letter-spacing: .07em; }
  .c-strike .s-nav { gap: 0; }
  .c-strike .s-nav__item { padding: 8px 7px; }
  .c-strike .s-title { letter-spacing: -.01em; }
  .c-strike .s-slab { width: 56%; }
  .c-strike .s-sess__head { align-items: flex-start; }
  .c-strike .s-route__meta { grid-template-columns: repeat(auto-fit, minmax(140px, 1fr)); }
  .c-strike .s-other__top .s-btn--end { align-self: flex-end; }
  .c-strike .s-find__row { grid-template-columns: 1.9em minmax(0, 1fr); }
  .c-strike .s-find__coord { grid-column: 2; flex-direction: row; align-items: baseline; gap: 12px; justify-content: flex-start; padding-top: 2px; }
}
`;

  /* ============================================================
   * T2 · ТЁМНАЯ КОМНАТА / DARKROOM
   * Почти чёрный стол, красный свет safelight, тёплая бумага отпечатка.
   * Playfair Display — заголовки, Onest — интерфейс, JetBrains Mono — лабораторные пометки.
   * ============================================================ */

  var CSS_DARKROOM = `
/* ---------- T2 · Тёмная комната: основа ---------- */
.c-darkroom {
  --d-bg: #0c0a09;
  --d-bg-2: #15100e;
  --d-bg-3: #1c1512;
  --d-red: #e23a2e;
  --d-red-solid: #c62c21;
  --d-red-ink: #a3271c;
  --d-red-bright: #ff8b78;
  --d-paper: #f2e7d2;
  --d-paper-2: #e7d8bd;
  --d-ink: #1c120e;
  --d-ink-soft: #3a2a22;
  --d-mute: #b9a794;
  --d-line: rgba(242, 231, 210, .16);
  background: var(--d-bg);
  color: var(--d-paper);
}
.c-darkroom .d-root {
  position: relative;
  overflow: hidden;
  background: radial-gradient(110% 70% at 88% -8%, rgba(226, 58, 46, .22), transparent 58%), radial-gradient(80% 60% at -8% 12%, rgba(226, 58, 46, .09), transparent 62%), var(--d-bg);
  color: var(--d-paper);
  font-family: 'Onest Variable', 'Arial', sans-serif;
  font-size: 16px;
  line-height: 1.5;
  -webkit-font-smoothing: antialiased;
}
.c-darkroom .d-root button { font-family: inherit; cursor: pointer; -webkit-appearance: none; appearance: none; }
.c-darkroom .d-root :focus-visible { outline: 3px solid var(--d-red-bright); outline-offset: 3px; }
.c-darkroom .d-root ::selection { background: var(--d-red); color: var(--d-ink); }
.c-darkroom .d-wrap { width: 100%; padding-inline: clamp(20px, 4.4cqw, 64px); }

/* ---------- Шапка ---------- */
.c-darkroom .d-top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px 24px; padding: clamp(18px, 2.4cqw, 32px) clamp(20px, 4.4cqw, 64px) 14px; }
.c-darkroom .d-brand { display: inline-flex; align-items: center; gap: .62em; margin: 0; padding: 0; border: 0; background: none; color: var(--d-paper); font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 700; font-size: clamp(21px, 2.2cqw, 29px); letter-spacing: .005em; line-height: 1; }
.c-darkroom .d-brand__lamp { flex: 0 0 auto; width: .58em; height: .58em; border-radius: 50%; background: #ff4b3b; box-shadow: 0 0 0 .16em rgba(226, 58, 46, .18), 0 0 .9em rgba(255, 74, 59, .8); }
.c-darkroom .d-top__meta { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .14em; text-transform: uppercase; color: var(--d-mute); white-space: nowrap; }
.c-darkroom .d-nav { display: flex; flex-wrap: wrap; gap: 2px clamp(4px, .8cqw, 10px); margin: 0 clamp(20px, 4.4cqw, 64px); padding-bottom: 12px; border-bottom: 1px solid var(--d-line); }
.c-darkroom .d-nav__item { margin: 0; padding: 8px 13px; border: 0; border-radius: 9px; background: transparent; color: var(--d-mute); font-family: 'Onest Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(13px, 1.14cqw, 15px); line-height: 1.2; transition: color .16s ease, background-color .16s ease; }
.c-darkroom .d-nav__item:hover { color: var(--d-paper); }
.c-darkroom .d-nav__item.is-on,
.c-darkroom .d-nav__item[aria-current="page"] { color: var(--d-paper); background: rgba(226, 58, 46, .2); box-shadow: inset 0 0 0 1px rgba(226, 58, 46, .42); }

.c-darkroom .d-kicker { margin: 0 0 14px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .14em; text-transform: uppercase; line-height: 1.5; color: var(--d-red-bright); }
.c-darkroom .d-kicker::before { content: ""; display: inline-block; width: .52em; height: .52em; margin-right: .6em; border-radius: 50%; background: var(--d-red); box-shadow: 0 0 .7em rgba(255, 74, 59, .8); vertical-align: .02em; }
.c-darkroom .d-kicker--ink { color: var(--d-red-ink); }
.c-darkroom .d-kicker--ink::before { background: var(--d-red-ink); box-shadow: none; }
.c-darkroom .d-honest { margin: clamp(18px, 2.4cqw, 28px) 0 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.65; letter-spacing: .01em; color: var(--d-mute); }

/* ---------- Кнопки ---------- */
.c-darkroom .d-btn { display: inline-flex; align-items: center; justify-content: center; margin: 0; padding: 14px 24px; border: 1px solid transparent; border-radius: 10px; font-family: 'Onest Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(15px, 1.32cqw, 17px); line-height: 1.15; letter-spacing: .005em; text-align: center; transition: background-color .18s ease, color .18s ease, border-color .18s ease, transform .18s ease, box-shadow .18s ease; }
.c-darkroom .d-btn--red { background: var(--d-red-solid); color: var(--d-paper); box-shadow: 0 14px 34px -14px rgba(226, 58, 46, .75); }
.c-darkroom .d-btn--red:hover { background: var(--d-red); color: var(--d-ink); }
.c-darkroom .d-btn--line { background: transparent; color: var(--d-paper); border-color: rgba(242, 231, 210, .34); }
.c-darkroom .d-btn--line:hover { border-color: var(--d-paper); background: rgba(242, 231, 210, .07); }
.c-darkroom .d-btn--sm { padding: 10px 16px; font-size: 14px; border-radius: 8px; }
.c-darkroom .d-btn--ink { background: var(--d-ink); color: var(--d-paper); box-shadow: 0 12px 26px -14px rgba(28, 18, 14, .7); }
.c-darkroom .d-btn--ink:hover { background: var(--d-red-ink); }

/* ---------- Обложка ---------- */
.c-darkroom .d-hero { padding-top: clamp(24px, 3.6cqw, 54px); padding-bottom: clamp(34px, 4.6cqw, 72px); }
.c-darkroom .d-hero__title { margin: 0; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(34px, 5.3cqw, 78px); line-height: 1.04; letter-spacing: -.018em; text-wrap: balance; }
.c-darkroom .d-hero__line { display: block; }
.c-darkroom .d-hero__line--red { color: var(--d-red-bright); font-weight: 600; }
.c-darkroom .d-hero__body { display: grid; grid-template-columns: minmax(0, .84fr) minmax(0, 1.16fr); gap: clamp(24px, 4cqw, 62px); align-items: center; margin-top: clamp(24px, 3.2cqw, 44px); }
.c-darkroom .d-hero__say { margin: 0; max-width: 40ch; font-size: clamp(16px, 1.5cqw, 20px); line-height: 1.62; color: rgba(242, 231, 210, .86); }
.c-darkroom .d-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 14px; margin-top: clamp(20px, 2.4cqw, 32px); }
.c-darkroom .d-hero__micro { margin: 16px 0 0; max-width: 38ch; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.7; letter-spacing: .02em; color: var(--d-mute); }
.c-darkroom .d-stage { position: relative; padding: clamp(6px, 1.2cqw, 18px); min-width: 0; }
.c-darkroom .d-stage::before { content: ""; position: absolute; inset: 4% 2% 0 6%; background: radial-gradient(closest-side, rgba(226, 58, 46, .55), rgba(226, 58, 46, 0) 74%); filter: blur(30px); }
.c-darkroom .d-print { position: relative; z-index: 1; overflow: hidden; padding: clamp(22px, 2.6cqw, 40px); background: linear-gradient(135deg, #f6ecd9 0%, var(--d-paper) 46%, var(--d-paper-2) 100%); color: var(--d-ink); border-radius: 2px; box-shadow: 0 34px 70px -28px rgba(0, 0, 0, .82), 0 8px 20px -12px rgba(0, 0, 0, .6); transform: rotate(-1.4deg); }
.c-darkroom .d-print::after { content: ""; position: absolute; inset: 0; z-index: 0; pointer-events: none; background: radial-gradient(120% 90% at 10% 0%, rgba(255, 255, 255, .38), transparent 42%); }
.c-darkroom .d-print__band { position: absolute; top: -10%; bottom: -10%; left: 0; width: 36%; z-index: 2; pointer-events: none; background: linear-gradient(90deg, rgba(255, 90, 60, 0) 0%, rgba(255, 90, 60, .22) 38%, rgba(255, 190, 150, .38) 50%, rgba(255, 90, 60, .22) 62%, rgba(255, 90, 60, 0) 100%); transform: translateX(-140%); animation: darkroom-develop 8s ease-in-out infinite; }
@keyframes darkroom-develop {
  0% { transform: translateX(-140%); }
  58%, 100% { transform: translateX(330%); }
}
.c-darkroom .d-print__meta,
.c-darkroom .d-print__title,
.c-darkroom .d-print__sub,
.c-darkroom .d-print__text,
.c-darkroom .d-print__foot { position: relative; z-index: 1; }
.c-darkroom .d-print__meta { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 16px; padding-bottom: 12px; margin-bottom: clamp(14px, 1.8cqw, 24px); border-bottom: 1px solid rgba(28, 18, 14, .28); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .08em; text-transform: uppercase; line-height: 1.45; color: var(--d-ink-soft); }
.c-darkroom .d-print__title { margin: 0 0 6px; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 600; font-size: clamp(25px, 2.5cqw, 38px); line-height: 1.08; letter-spacing: -.01em; }
.c-darkroom .d-print__sub { margin: 0 0 clamp(14px, 1.8cqw, 22px); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.55; color: #5b4638; }
.c-darkroom .d-print__text { margin: 0; font-family: 'Onest Variable', 'Arial', sans-serif; font-size: clamp(15px, 1.45cqw, 20px); line-height: 1.7; color: #2a1b15; }
.c-darkroom .d-print__line { display: block; }
.c-darkroom .d-print__foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 16px; margin-top: clamp(16px, 2cqw, 26px); padding-top: 12px; border-top: 1px solid rgba(28, 18, 14, .22); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .05em; line-height: 1.45; text-transform: uppercase; color: #5b4638; }
.c-darkroom .d-print .ent,
.c-darkroom .d-sheet .ent { background: linear-gradient(180deg, rgba(226, 58, 46, .06) 0%, rgba(226, 58, 46, .24) 100%); color: #7c1a12; font-weight: 600; padding: .02em .18em; margin-inline: .04em; border-bottom: 1.5px solid var(--d-red-solid); border-radius: 2px 2px 0 0; -webkit-box-decoration-break: clone; box-decoration-break: clone; transition: opacity .2s ease; }

/* ---------- Три проявления ---------- */
.c-darkroom .d-acts { padding-top: clamp(26px, 3.4cqw, 52px); padding-bottom: clamp(26px, 3.4cqw, 52px); border-top: 1px solid var(--d-line); }
.c-darkroom .d-acts__head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 12px 28px; margin-bottom: clamp(20px, 2.6cqw, 36px); }
.c-darkroom .d-acts__title { margin: 0; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(28px, 3.1cqw, 46px); line-height: 1.1; letter-spacing: -.012em; }
.c-darkroom .d-acts__note { margin: 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .06em; text-transform: uppercase; color: var(--d-mute); }
.c-darkroom .d-acts__grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 0 clamp(20px, 3cqw, 48px); }
.c-darkroom .d-act { position: relative; padding-top: 22px; border-top: 1px solid var(--d-line); }
.c-darkroom .d-act::before { content: ""; position: absolute; top: -1px; left: 0; width: 34px; height: 2px; background: var(--d-red); }
.c-darkroom .d-act__no { display: block; margin-bottom: 14px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .12em; color: var(--d-red-bright); }
.c-darkroom .d-act__name { margin: 0 0 10px; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(24px, 2.5cqw, 36px); line-height: 1.1; }
.c-darkroom .d-act__text { margin: 0; max-width: 34ch; font-size: clamp(14.5px, 1.25cqw, 17px); line-height: 1.6; color: rgba(242, 231, 210, .8); }

/* ---------- Подвал ---------- */
.c-darkroom .d-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 24px; padding: 18px clamp(20px, 4.4cqw, 64px) 28px; border-top: 1px solid var(--d-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.6; letter-spacing: .03em; color: var(--d-mute); }

/* ---------- Проверка текста ---------- */
.c-darkroom .d-scan { padding-top: clamp(26px, 3.4cqw, 52px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-darkroom .d-scan__head { max-width: 62ch; margin-bottom: clamp(22px, 3cqw, 40px); }
.c-darkroom .d-scan__title { margin: 0; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(38px, 5.2cqw, 78px); line-height: 1.02; letter-spacing: -.018em; }
.c-darkroom .d-scan__sub { margin: 14px 0 0; font-size: clamp(15px, 1.4cqw, 18px); line-height: 1.62; color: rgba(242, 231, 210, .84); }
.c-darkroom .d-scan__body { display: grid; grid-template-columns: minmax(0, 1.06fr) minmax(0, .94fr); gap: clamp(24px, 4cqw, 64px); align-items: start; }
.c-darkroom .d-sheet-wrap { position: relative; min-width: 0; }
.c-darkroom .d-sheet-wrap::before { content: ""; position: absolute; inset: 6% 0 -4% 2%; background: radial-gradient(closest-side, rgba(226, 58, 46, .42), rgba(226, 58, 46, 0) 74%); filter: blur(34px); }
.c-darkroom .d-sheet { position: relative; overflow: hidden; padding: clamp(22px, 2.8cqw, 42px); background: linear-gradient(140deg, #f7eedd 0%, var(--d-paper) 52%, var(--d-paper-2) 100%); color: var(--d-ink); border-radius: 2px; box-shadow: 0 32px 64px -30px rgba(0, 0, 0, .85), 0 6px 18px -10px rgba(0, 0, 0, .6); transform: rotate(-.6deg); }
.c-darkroom .d-sheet::after { content: ""; position: absolute; inset: 0; z-index: 0; pointer-events: none; background: radial-gradient(120% 90% at 8% 0%, rgba(255, 255, 255, .36), transparent 40%); }
.c-darkroom .d-sheet__beam { position: absolute; left: -4%; right: -4%; top: -12%; height: 46px; z-index: 3; pointer-events: none; opacity: 0; background: linear-gradient(180deg, rgba(255, 90, 60, 0) 0%, rgba(255, 90, 60, .25) 55%, rgba(255, 196, 158, .78) 100%); box-shadow: 0 18px 34px -6px rgba(255, 74, 59, .6); }
.c-darkroom .d-scan.is-scanning .d-sheet__beam { opacity: 1; animation: darkroom-beam .9s ease-in-out 1; }
.c-darkroom .d-scan.is-scanning [data-action="scan"] { background: var(--d-paper); color: var(--d-ink); }
@keyframes darkroom-beam {
  0% { top: -12%; }
  100% { top: 104%; }
}
.c-darkroom .d-sheet__meta,
.c-darkroom .d-sheet__title,
.c-darkroom .d-sheet__sub,
.c-darkroom .d-sheet__text,
.c-darkroom .d-sheet__foot { position: relative; z-index: 1; }
.c-darkroom .d-sheet__meta { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 16px; padding-bottom: 12px; margin-bottom: clamp(14px, 1.8cqw, 24px); border-bottom: 1px solid rgba(28, 18, 14, .28); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .07em; text-transform: uppercase; line-height: 1.45; color: var(--d-ink-soft); }
.c-darkroom .d-sheet__title { margin: 0 0 6px; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 600; font-size: clamp(26px, 2.7cqw, 40px); line-height: 1.08; letter-spacing: -.01em; }
.c-darkroom .d-sheet__sub { margin: 0 0 clamp(16px, 2cqw, 26px); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.55; color: #5b4638; }
.c-darkroom .d-sheet__text { margin: 0; font-size: clamp(16px, 1.5cqw, 21px); line-height: 1.72; color: #2a1b15; }
.c-darkroom .d-sheet__line { display: block; }
.c-darkroom .d-sheet__line + .d-sheet__line { margin-top: .16em; }
.c-darkroom .d-sheet__foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 16px; margin-top: clamp(16px, 2cqw, 26px); padding-top: 12px; border-top: 1px solid rgba(28, 18, 14, .22); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .05em; line-height: 1.45; text-transform: uppercase; color: #5b4638; }
.c-darkroom .d-find__head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 8px 18px; margin-bottom: 14px; }
.c-darkroom .d-find__title { margin: 0; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(30px, 3.1cqw, 46px); line-height: 1.05; }
.c-darkroom .d-find__count { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .08em; text-transform: uppercase; color: var(--d-mute); }
.c-darkroom .d-chips { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: clamp(14px, 1.8cqw, 22px); }
.c-darkroom .d-chip { display: inline-flex; align-items: center; gap: .6em; margin: 0; padding: 8px 13px; border: 1px solid rgba(242, 231, 210, .26); border-radius: 999px; background: transparent; color: var(--d-paper); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .04em; line-height: 1; transition: background-color .16s ease, border-color .16s ease, color .16s ease; }
.c-darkroom .d-chip:hover { border-color: var(--d-paper); }
.c-darkroom .d-chip[aria-pressed="true"] { background: var(--d-red-solid); border-color: var(--d-red-solid); color: var(--d-paper); }
.c-darkroom .d-chip__n { font-weight: 600; opacity: .78; }
.c-darkroom .d-find__list { margin: 0; padding: 0; list-style: none; border-top: 1px solid var(--d-line); }
.c-darkroom .d-find__row { display: grid; grid-template-columns: 2em minmax(0, 1fr) auto; gap: .4em clamp(10px, 1.2cqw, 16px); align-items: start; padding: clamp(11px, 1.3cqw, 16px) 0; border-bottom: 1px solid var(--d-line); transition: opacity .2s ease; }
.c-darkroom .d-find__no { padding-top: 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: var(--d-red-bright); }
.c-darkroom .d-find__main { display: flex; flex-direction: column; align-items: flex-start; gap: 4px; min-width: 0; }
.c-darkroom .d-find__cat { font-family: 'Onest Variable', 'Arial', sans-serif; font-size: 12px; font-weight: 600; letter-spacing: .09em; text-transform: uppercase; line-height: 1.3; color: var(--d-red-bright); }
.c-darkroom .d-find__val { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(13.5px, 1.15cqw, 16px); font-weight: 500; line-height: 1.4; color: var(--d-paper); overflow-wrap: anywhere; }
.c-darkroom .d-find__coord { display: flex; flex-direction: column; align-items: flex-end; gap: 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; color: var(--d-mute); white-space: nowrap; }
.c-darkroom .d-find__total { margin: 14px 0 0; font-size: 14.5px; line-height: 1.55; color: rgba(242, 231, 210, .82); }
.c-darkroom .d-find__actions { display: flex; flex-wrap: wrap; align-items: center; gap: 14px 18px; margin-top: clamp(18px, 2.2cqw, 28px); }
.c-darkroom .d-find__next { flex: 1 1 200px; min-width: 0; margin: 0; font-size: 14px; line-height: 1.55; color: rgba(242, 231, 210, .82); }
.c-darkroom [data-scan-root].filter-phone .ent:not(.ent-phone),
.c-darkroom [data-scan-root].filter-email .ent:not(.ent-email),
.c-darkroom [data-scan-root].filter-inn .ent:not(.ent-inn) { opacity: .16; }
.c-darkroom [data-scan-root].filter-phone [data-cat]:not(.ent-phone):not([data-cat="phone"]),
.c-darkroom [data-scan-root].filter-email [data-cat]:not(.ent-email):not([data-cat="email"]),
.c-darkroom [data-scan-root].filter-inn [data-cat]:not(.ent-inn):not([data-cat="inn"]) { opacity: .24; }

/* ---------- Вход ---------- */
.c-darkroom .d-login { display: grid; grid-template-columns: minmax(0, .98fr) minmax(0, .82fr); gap: clamp(28px, 5cqw, 84px); align-items: center; padding-top: clamp(28px, 4cqw, 58px); padding-bottom: clamp(34px, 4.6cqw, 72px); }
.c-darkroom .d-login__title { margin: 0; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(36px, 5.2cqw, 76px); line-height: 1.02; letter-spacing: -.02em; }
.c-darkroom .d-login__title span { display: block; color: var(--d-red-bright); font-weight: 600; }
.c-darkroom .d-login__say { margin: clamp(16px, 2cqw, 26px) 0 0; max-width: 38ch; font-size: clamp(16px, 1.45cqw, 19px); line-height: 1.62; color: rgba(242, 231, 210, .84); }
.c-darkroom .d-login__motto { margin: clamp(20px, 2.6cqw, 34px) 0 0; font-family: 'Playfair Display Variable', Georgia, serif; font-size: clamp(20px, 2cqw, 28px); line-height: 1.3; color: var(--d-paper); }
.c-darkroom .d-login__motto::before { content: ""; display: inline-block; width: .5em; height: .5em; margin-right: .55em; border-radius: 50%; background: var(--d-red); box-shadow: 0 0 .7em rgba(255, 74, 59, .8); vertical-align: .12em; }
.c-darkroom .d-login__facts { margin: clamp(22px, 2.8cqw, 36px) 0 0; max-width: 54ch; border-top: 1px solid var(--d-line); }
.c-darkroom .d-login__fact { display: grid; grid-template-columns: clamp(80px, 7.4cqw, 108px) minmax(0, 1fr); gap: 12px; padding: 9px 0; border-bottom: 1px solid var(--d-line); font-size: 13.5px; line-height: 1.5; color: rgba(242, 231, 210, .84); }
.c-darkroom .d-login__fact dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .06em; text-transform: uppercase; color: var(--d-red-bright); }
.c-darkroom .d-login__fact dd { margin: 0; overflow-wrap: anywhere; }
.c-darkroom .d-card { position: relative; padding: clamp(22px, 3cqw, 44px); background: linear-gradient(160deg, #f7eedd 0%, var(--d-paper) 55%, var(--d-paper-2) 100%); color: var(--d-ink); border-radius: 6px; box-shadow: 0 34px 70px -28px rgba(0, 0, 0, .85), 0 0 0 1px rgba(242, 231, 210, .08); }
.c-darkroom .d-card :focus-visible,
.c-darkroom .d-current :focus-visible,
.c-darkroom .d-route--pipe :focus-visible { outline-color: var(--d-red-ink); }
.c-darkroom .d-card__title { margin: 0 0 clamp(18px, 2.2cqw, 28px); font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 600; font-size: clamp(26px, 2.8cqw, 40px); line-height: 1.1; letter-spacing: -.01em; }
.c-darkroom .d-field { display: block; margin-bottom: 18px; }
.c-darkroom .d-field--pass { position: relative; }
.c-darkroom .d-field__cap { display: block; margin-bottom: 7px; font-family: 'Onest Variable', 'Arial', sans-serif; font-size: 13.5px; font-weight: 600; letter-spacing: .01em; line-height: 1.4; color: var(--d-ink-soft); }
.c-darkroom .d-field input { display: block; width: 100%; margin: 0; padding: 13px 14px; border: 1px solid rgba(28, 18, 14, .3); border-radius: 8px; background: #fbf5e9; color: var(--d-ink); font-family: 'Onest Variable', 'Arial', sans-serif; font-size: 17px; font-weight: 500; line-height: 1.3; transition: border-color .15s ease, background-color .15s ease; }
.c-darkroom .d-field input::placeholder { color: #8a7462; opacity: 1; }
.c-darkroom .d-field input:focus { outline: 3px solid var(--d-red-solid); outline-offset: 2px; border-color: var(--d-red-ink); }
.c-darkroom .d-field--pass input { padding-right: 102px; }
.c-darkroom .d-reveal { position: absolute; right: 8px; bottom: 27px; margin: 0; padding: 8px 10px; border: 0; border-radius: 6px; background: transparent; color: var(--d-red-ink); font-family: 'Onest Variable', 'Arial', sans-serif; font-size: 13px; font-weight: 600; line-height: 1.2; }
.c-darkroom .d-reveal:hover { background: rgba(163, 39, 28, .1); }
.c-darkroom .d-feedback { margin: 0 0 16px; padding: 10px 14px; border-left: 3px solid var(--d-red-ink); border-radius: 4px; background: #f8ead9; color: var(--d-ink-soft); font-size: 14px; line-height: 1.45; }
.c-darkroom .d-feedback:empty { display: none; }
.c-darkroom .d-form.has-error .d-feedback,
.c-darkroom .d-feedback.has-error { background: #f8ded7; border-left-color: var(--d-red-ink); color: #5a140d; }
.c-darkroom .d-form.is-success .d-feedback,
.c-darkroom .d-feedback.is-success { background: var(--d-ink); border-left-color: var(--d-red); color: var(--d-paper); }
.c-darkroom .d-form.has-error input { border-color: var(--d-red-ink); background: #fdf0ec; }
.c-darkroom .d-submit { width: 100%; min-height: 52px; margin-top: 2px; border-radius: 8px; }
.c-darkroom .d-form.is-loading .d-submit { cursor: progress; animation: darkroom-wait 1.1s ease-in-out infinite alternate; }
@keyframes darkroom-wait {
  from { opacity: .72; }
  to { opacity: .94; }
}
.c-darkroom .d-card__hint { margin: 16px 0 0; padding-top: 14px; border-top: 1px solid rgba(28, 18, 14, .16); font-size: 13.5px; line-height: 1.55; color: #5b4638; }
.c-darkroom .d-card__tech { margin: 8px 0 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.65; color: #5b4638; overflow-wrap: anywhere; }

/* ---------- Сессии ---------- */
.c-darkroom .d-sessions { padding-top: clamp(26px, 3.6cqw, 54px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-darkroom .d-sess__head { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 18px 32px; margin-bottom: clamp(22px, 3cqw, 40px); }
.c-darkroom .d-sess__title { margin: 0; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(40px, 5.8cqw, 86px); line-height: 1; letter-spacing: -.018em; }
.c-darkroom .d-sess__sub { margin: 14px 0 0; max-width: 52ch; font-size: clamp(15px, 1.4cqw, 18px); line-height: 1.6; color: rgba(242, 231, 210, .82); }
.c-darkroom .d-count { flex: 0 0 auto; display: flex; align-items: baseline; gap: 10px; padding-bottom: 6px; }
.c-darkroom .d-count__n { font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 600; font-size: clamp(46px, 4.8cqw, 72px); line-height: .85; color: var(--d-red-bright); }
.c-darkroom .d-count__l { max-width: 12ch; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.45; letter-spacing: .08em; text-transform: uppercase; color: var(--d-mute); }
.c-darkroom .d-current { position: relative; overflow: hidden; padding: clamp(22px, 2.8cqw, 42px); background: linear-gradient(135deg, #f7eedd 0%, var(--d-paper) 55%, var(--d-paper-2) 100%); color: var(--d-ink); border-radius: 4px; box-shadow: 0 30px 60px -30px rgba(0, 0, 0, .8); }
.c-darkroom .d-current__top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 20px; }
.c-darkroom .d-chip-now { display: inline-flex; align-items: center; gap: .5em; padding: 6px 11px; border-radius: 999px; background: var(--d-red-ink); color: var(--d-paper); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .07em; text-transform: uppercase; line-height: 1; }
.c-darkroom .d-current__device { margin: 12px 0 0; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 600; font-size: clamp(28px, 3.2cqw, 46px); line-height: 1.08; letter-spacing: -.01em; }
.c-darkroom .d-current__note { margin: 14px 0 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.6; color: #5b4638; }
.c-darkroom .d-facts { display: grid; grid-template-columns: repeat(auto-fit, minmax(140px, 1fr)); gap: 0 clamp(14px, 2.2cqw, 30px); margin: clamp(16px, 2cqw, 24px) 0 0; padding: 0; }
.c-darkroom .d-facts__i { padding: 10px 0 2px; border-top: 1px solid rgba(28, 18, 14, .22); }
.c-darkroom .d-facts dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .05em; text-transform: uppercase; line-height: 1.45; color: #6b5346; }
.c-darkroom .d-facts dd { margin: 5px 0 0; font-family: 'Onest Variable', 'Arial', sans-serif; font-size: 15px; font-weight: 500; line-height: 1.4; color: var(--d-ink); overflow-wrap: anywhere; }
.c-darkroom .d-others__head { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px 22px; margin: clamp(26px, 3.2cqw, 46px) 0 clamp(14px, 1.8cqw, 22px); }
.c-darkroom .d-others__title { margin: 0; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(24px, 2.6cqw, 36px); line-height: 1.1; }
.c-darkroom .d-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: clamp(14px, 1.8cqw, 24px); }
.c-darkroom .d-device { display: flex; flex-direction: column; min-width: 0; padding: clamp(18px, 2.2cqw, 30px); border: 1px solid var(--d-line); border-radius: 14px; background: linear-gradient(160deg, rgba(242, 231, 210, .06), rgba(242, 231, 210, .015)); transition: opacity .25s ease, border-color .2s ease, transform .25s ease; }
.c-darkroom .d-device:hover { border-color: rgba(242, 231, 210, .3); }
.c-darkroom .d-device__top { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: flex-start; gap: 10px 16px; }
.c-darkroom .d-device__no { margin: 0 0 6px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .1em; text-transform: uppercase; line-height: 1.4; color: var(--d-red-bright); }
.c-darkroom .d-device__name { margin: 0; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(23px, 2.3cqw, 33px); line-height: 1.1; }
.c-darkroom .d-device .d-facts { flex: 1 1 auto; grid-template-columns: repeat(2, minmax(0, 1fr)); }
.c-darkroom .d-device .d-facts__i { border-top-color: var(--d-line); }
.c-darkroom .d-device .d-facts dt { color: var(--d-mute); }
.c-darkroom .d-device .d-facts dd { color: var(--d-paper); }
.c-darkroom .d-device .d-btn { align-self: flex-start; margin-top: clamp(16px, 2cqw, 24px); }
.c-darkroom .d-device.is-revoked { opacity: .3; transform: scale(.985); }
.c-darkroom .d-device.is-revoked .d-btn { pointer-events: none; }
.c-darkroom .d-sess__feedback { margin-top: 18px; padding: 12px 16px; border: 1px solid var(--d-line); border-left: 3px solid var(--d-red); border-radius: 8px; background: rgba(242, 231, 210, .05); color: var(--d-paper); font-size: 14px; line-height: 1.5; }
.c-darkroom .d-sess__feedback:empty { display: none; }
.c-darkroom .d-empty { display: none; margin: 8px 0 0; padding: 18px 20px; border: 1px dashed var(--d-line); border-radius: 12px; color: var(--d-paper); font-size: 15px; line-height: 1.5; }
.c-darkroom [data-sessions-root]:not(:has([data-session-row])) .d-empty { display: block; }
.c-darkroom [data-sessions-root]:not(:has([data-session-row])) [data-action="revoke-others"] { display: none; }

/* ---------- API: каталог лаборатории ---------- */
.c-darkroom .d-api { padding-top: clamp(26px, 3.6cqw, 54px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-darkroom .d-api__grid { display: grid; grid-template-columns: minmax(0, 250px) minmax(0, 1fr); gap: clamp(24px, 4cqw, 64px); align-items: start; }
.c-darkroom .d-api__title { margin: 0; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(40px, 4.8cqw, 68px); line-height: .98; letter-spacing: -.02em; }
.c-darkroom .d-api__intro { margin: 16px 0 0; font-size: 15px; line-height: 1.62; color: rgba(242, 231, 210, .82); }
.c-darkroom .d-toc { margin: clamp(20px, 2.6cqw, 34px) 0 0; padding: 0; list-style: none; border-top: 1px solid var(--d-line); }
.c-darkroom .d-toc__item { display: flex; align-items: baseline; gap: 10px; padding: 9px 0; border-bottom: 1px solid var(--d-line); font-size: 14px; line-height: 1.35; }
.c-darkroom .d-toc__no { min-width: 1.8em; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; color: var(--d-red-bright); }
.c-darkroom .d-toc__name { flex: 1 1 auto; min-width: 0; }
.c-darkroom .d-toc__n { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; color: var(--d-mute); }
.c-darkroom .d-api__meta { margin: 18px 0 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.7; color: var(--d-mute); }
.c-darkroom .d-group { padding-bottom: clamp(22px, 3cqw, 40px); margin-bottom: clamp(22px, 3cqw, 40px); border-bottom: 1px solid var(--d-line); }
.c-darkroom .d-group:last-child { margin-bottom: 0; padding-bottom: 0; border-bottom: 0; }
.c-darkroom .d-group__head { margin-bottom: clamp(12px, 1.6cqw, 20px); }
.c-darkroom .d-group__label { margin: 0; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(24px, 2.5cqw, 36px); line-height: 1.1; letter-spacing: -.01em; }
.c-darkroom .d-group__note { margin: 8px 0 0; max-width: 62ch; font-size: 14px; line-height: 1.55; color: var(--d-mute); }
.c-darkroom .d-route { padding: clamp(14px, 1.8cqw, 22px) 0; border-top: 1px solid var(--d-line); }
.c-darkroom .d-route:last-child { padding-bottom: 0; }
.c-darkroom .d-route__head { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 12px; }
.c-darkroom .d-m { display: inline-block; padding: 4px 8px; border: 1px solid transparent; border-radius: 4px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .07em; line-height: 1.25; text-transform: uppercase; white-space: nowrap; }
.c-darkroom .d-m--get { border-color: rgba(242, 231, 210, .38); color: var(--d-paper); }
.c-darkroom .d-m--html { border-color: rgba(242, 231, 210, .24); color: var(--d-mute); }
.c-darkroom .d-m--post { background: var(--d-red-solid); color: var(--d-paper); }
.c-darkroom .d-m--delete { border-color: rgba(255, 139, 120, .55); color: var(--d-red-bright); }
.c-darkroom .d-m--cqrs { background: var(--d-ink); color: var(--d-paper); }
.c-darkroom .d-copy { margin: 0; padding: 3px 0; border: 0; border-bottom: 1px dashed rgba(242, 231, 210, .36); background: transparent; color: var(--d-paper); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(13px, 1.15cqw, 15px); font-weight: 600; line-height: 1.45; text-align: left; overflow-wrap: anywhere; transition: color .15s ease, border-color .15s ease; }
.c-darkroom .d-copy:hover { color: var(--d-red-bright); border-bottom-color: var(--d-red-bright); }
.c-darkroom .d-route__title { margin: 10px 0; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(21px, 1.95cqw, 28px); line-height: 1.18; letter-spacing: -.005em; }
.c-darkroom .d-route__meta { margin: 0; display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: 8px 18px; }
.c-darkroom .d-route__cell { min-width: 0; }
.c-darkroom .d-route__meta dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .08em; text-transform: uppercase; line-height: 1.45; color: var(--d-mute); }
.c-darkroom .d-route__meta dd { margin: 2px 0 0; font-size: 14.5px; line-height: 1.45; color: var(--d-paper); overflow-wrap: anywhere; }
.c-darkroom .d-route__note { margin: 10px 0 0; max-width: 72ch; font-size: 14px; line-height: 1.58; color: rgba(242, 231, 210, .8); }
.c-darkroom .d-route__tag { display: inline-block; margin-top: 9px; padding: 4px 8px; border: 1px solid rgba(255, 139, 120, .42); border-radius: 4px; color: var(--d-red-bright); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .03em; line-height: 1.35; }
.c-darkroom .d-route.d-route--pipe { padding: clamp(18px, 2.2cqw, 28px); background: linear-gradient(135deg, #f7eedd 0%, var(--d-paper) 60%, var(--d-paper-2) 100%); color: var(--d-ink); border: 0; border-radius: 4px; box-shadow: 0 26px 50px -28px rgba(0, 0, 0, .85); }
.c-darkroom .d-route--pipe .d-copy { color: var(--d-ink); border-bottom-color: rgba(28, 18, 14, .36); }
.c-darkroom .d-route--pipe .d-copy:hover { color: var(--d-red-ink); border-bottom-color: var(--d-red-ink); }
.c-darkroom .d-route--pipe .d-route__title { color: var(--d-ink); }
.c-darkroom .d-route--pipe .d-route__meta dt { color: #6b5346; }
.c-darkroom .d-route--pipe .d-route__meta dd { color: var(--d-ink); }
.c-darkroom .d-route--pipe .d-route__note { color: var(--d-ink-soft); }
.c-darkroom .d-route--pipe .d-route__tag { border-color: rgba(28, 18, 14, .35); background: rgba(28, 18, 14, .06); color: var(--d-ink); }

/* ---------- Адаптация Тёмной комнаты ---------- */
@container (max-width: 980px) {
  .c-darkroom .d-hero__body { grid-template-columns: 1fr; }
  .c-darkroom .d-hero__copy { max-width: 560px; }
  .c-darkroom .d-stage { max-width: 660px; }
  .c-darkroom .d-login { grid-template-columns: 1fr; align-items: start; }
  .c-darkroom .d-scan__body { grid-template-columns: 1fr; }
  .c-darkroom .d-sheet-wrap { max-width: 680px; }
  .c-darkroom .d-api__grid { grid-template-columns: 1fr; }
  .c-darkroom .d-api__rail { max-width: 560px; }
  .c-darkroom .d-toc { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); column-gap: 24px; }
}
@container (max-width: 760px) {
  .c-darkroom .d-acts__grid { grid-template-columns: 1fr; }
  .c-darkroom .d-act { padding: 16px 0 18px; }
  .c-darkroom .d-act__no { margin-bottom: 8px; }
  .c-darkroom .d-grid { grid-template-columns: 1fr; }
  .c-darkroom .d-sess__head { align-items: flex-start; }
  .c-darkroom .d-route__meta { grid-template-columns: repeat(auto-fit, minmax(140px, 1fr)); }
  .c-darkroom .d-api__title { font-size: clamp(38px, 8.4cqw, 58px); }
}
@container (max-width: 480px) {
  .c-darkroom .d-hero__title { font-size: clamp(32px, 8.8cqw, 48px); }
  .c-darkroom .d-login__title { font-size: clamp(32px, 8.8cqw, 50px); }
  .c-darkroom .d-nav { gap: 2px; }
  .c-darkroom .d-nav__item { padding: 8px 10px; }
  .c-darkroom .d-find__row { grid-template-columns: 1.7em minmax(0, 1fr); }
  .c-darkroom .d-find__coord { grid-column: 2; flex-direction: row; align-items: baseline; justify-content: flex-start; gap: 12px; }
  .c-darkroom .d-toc { grid-template-columns: 1fr; }
  .c-darkroom .d-device .d-facts { grid-template-columns: 1fr; }
  .c-darkroom .d-others__head { align-items: flex-start; flex-direction: column; }
}
`;

  /* ============================================================
   * T3 · ТРАНЗИТ / TRANSIT
   * Глубокий Midnight, янтарь и ледяной серо-голубой.
   * Unbounded — заголовки, JetBrains Mono — табло и маршруты, Golos Text — текст.
   * ============================================================ */

  var CSS_TRANSIT = `
/* ---------- T3 · Транзит: основа ---------- */
.c-transit {
  --t-bg: #081324;
  --t-bg-2: #0d1c33;
  --t-bg-3: #12253f;
  --t-amber: #ffb020;
  --t-amber-soft: #ffd27a;
  --t-ice: #9fb8d0;
  --t-text: #eef3f8;
  --t-mute: #9fb2c6;
  --t-line: rgba(159, 184, 208, .22);
  --t-ok: #7de3b1;
  --t-err: #ff8f7a;
  background: var(--t-bg);
  color: var(--t-text);
}
.c-transit .t-root {
  position: relative;
  overflow: hidden;
  background-color: var(--t-bg);
  background-image: radial-gradient(120% 80% at 82% -12%, rgba(35, 83, 140, .5), transparent 58%), linear-gradient(180deg, rgba(8, 19, 36, 0) 0%, rgba(8, 19, 36, .5) 100%), radial-gradient(rgba(159, 184, 208, .11) 1px, transparent 1.2px);
  background-size: auto, auto, 26px 26px;
  color: var(--t-text);
  font-family: 'Golos Text Variable', 'Arial', sans-serif;
  font-size: 16px;
  line-height: 1.5;
  -webkit-font-smoothing: antialiased;
}
.c-transit .t-root button { font-family: inherit; cursor: pointer; -webkit-appearance: none; appearance: none; }
.c-transit .t-root :focus-visible { outline: 3px solid var(--t-amber); outline-offset: 3px; }
.c-transit .t-root ::selection { background: var(--t-amber); color: #081324; }
.c-transit .t-wrap { width: 100%; padding-inline: clamp(20px, 4.4cqw, 64px); }
.c-transit .t-honest { margin: clamp(16px, 2.2cqw, 26px) 0 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.65; letter-spacing: .01em; color: var(--t-mute); }

/* ---------- Шапка ---------- */
.c-transit .t-top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px 24px; padding: clamp(16px, 2.2cqw, 28px) clamp(20px, 4.4cqw, 64px) 12px; }
.c-transit .t-brand { display: inline-flex; align-items: center; gap: .6em; margin: 0; padding: 0; border: 0; background: none; color: var(--t-text); font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 700; font-size: clamp(16px, 1.75cqw, 23px); letter-spacing: .005em; line-height: 1; }
.c-transit .t-brand__mark { display: inline-grid; place-items: center; width: 1.62em; height: 1.55em; border-radius: .16em; background: var(--t-amber); color: #081324; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-weight: 800; font-size: .86em; box-shadow: inset 0 -.16em 0 rgba(8, 19, 36, .22); }
.c-transit .t-top__meta { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .14em; text-transform: uppercase; color: var(--t-ice); white-space: nowrap; }
.c-transit .t-nav { display: flex; flex-wrap: wrap; gap: 4px clamp(5px, .8cqw, 12px); margin: 0 clamp(20px, 4.4cqw, 64px); padding-bottom: 12px; border-bottom: 1px solid var(--t-line); }
.c-transit .t-nav__item { margin: 0; padding: 8px 12px; border: 1px solid transparent; border-radius: 5px; background: transparent; color: var(--t-ice); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .09em; text-transform: uppercase; line-height: 1.2; transition: color .16s ease, background-color .16s ease, border-color .16s ease; }
.c-transit .t-nav__item:hover { color: var(--t-text); border-color: var(--t-line); }
.c-transit .t-nav__item.is-on,
.c-transit .t-nav__item[aria-current="page"] { background: var(--t-amber); border-color: var(--t-amber); color: #081324; font-weight: 800; }

.c-transit .t-kicker { margin: 0 0 12px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .13em; text-transform: uppercase; line-height: 1.5; color: var(--t-amber); }
.c-transit .t-kicker::before { content: ""; display: inline-block; width: 8px; height: 8px; margin-right: 9px; background: var(--t-amber); transform: skewX(-14deg); }

/* ---------- Кнопки ---------- */
.c-transit .t-btn { display: inline-flex; align-items: center; justify-content: center; margin: 0; padding: 14px 22px; min-height: 52px; border: 1px solid transparent; border-radius: 6px; font-family: 'Golos Text Variable', 'Arial', sans-serif; font-weight: 700; font-size: clamp(15px, 1.32cqw, 17px); line-height: 1.2; letter-spacing: .01em; text-align: center; transition: background-color .17s ease, color .17s ease, border-color .17s ease, box-shadow .17s ease, transform .17s ease; }
.c-transit .t-btn--amber { background: var(--t-amber); color: #081324; box-shadow: 0 12px 30px -14px rgba(255, 176, 32, .6); }
.c-transit .t-btn--amber:hover { background: #ffc44d; transform: translateY(-1px); }
.c-transit .t-btn--line { background: rgba(13, 28, 51, .45); border-color: rgba(159, 184, 208, .42); color: var(--t-text); }
.c-transit .t-btn--line:hover { border-color: var(--t-amber); color: var(--t-amber); }
.c-transit .t-btn--sm { min-height: 40px; padding: 9px 14px; font-size: 14px; border-radius: 5px; }
.c-transit .t-btn--wide { width: 100%; }

/* ---------- Табло ---------- */
.c-transit .t-board { position: relative; padding: clamp(16px, 2cqw, 28px); background: linear-gradient(180deg, #0c1b31 0%, #071120 100%); border: 1px solid rgba(159, 184, 208, .26); border-radius: 16px; box-shadow: inset 0 1px 0 rgba(255, 255, 255, .07), 0 34px 70px -34px rgba(0, 0, 0, .85); }
.c-transit .t-board__top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px 20px; padding-bottom: clamp(10px, 1.4cqw, 16px); border-bottom: 1px solid rgba(159, 184, 208, .16); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .12em; text-transform: uppercase; line-height: 1.45; color: var(--t-ice); }
.c-transit .t-board__flight { color: var(--t-amber); }
.c-transit .t-board__route { display: flex; flex-wrap: wrap; align-items: center; gap: .3em .55em; margin: clamp(14px, 2cqw, 26px) 0 clamp(12px, 1.8cqw, 22px); font-size: clamp(22px, 4.35cqw, 58px); line-height: 1; }
.c-transit .t-word { display: inline-flex; gap: .08em; }
.c-transit .t-flap { position: relative; display: inline-grid; place-items: center; width: 1.28em; height: 1.56em; border-radius: .1em; background: linear-gradient(180deg, #1a2f4b 0%, #12233c 49.5%, #0c1a2f 50.5%, #10203a 100%); box-shadow: inset 0 0 0 1px rgba(159, 184, 208, .14), 0 .06em .12em rgba(0, 0, 0, .5); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-weight: 800; color: var(--t-amber); line-height: 1; }
.c-transit .t-flap::after { content: ""; position: absolute; left: 0; right: 0; top: 50%; height: 1px; background: rgba(4, 10, 20, .85); box-shadow: 0 1px 0 rgba(255, 255, 255, .05); }
.c-transit .t-flap__ch { position: relative; z-index: 1; display: inline-block; transform-origin: 50% 50%; backface-visibility: hidden; }
.c-transit .t-flap--flip .t-flap__ch { animation: transit-flip 8s ease-in-out infinite; }
.c-transit .t-flap--flip2 .t-flap__ch { animation: transit-flip 8s ease-in-out infinite; animation-delay: .5s; }
@keyframes transit-flip {
  0%, 84%, 100% { transform: rotateX(0deg); }
  89% { transform: rotateX(-84deg); }
  94% { transform: rotateX(0deg); }
}
.c-transit .t-arrow { display: inline-grid; place-items: center; width: 1.4em; height: 1.4em; color: var(--t-ice); }
.c-transit .t-arrow svg { display: block; width: 1.2em; height: auto; }
.c-transit .t-board__rows { display: flex; flex-direction: column; border-top: 1px solid rgba(159, 184, 208, .16); margin-top: clamp(4px, .8cqw, 10px); }
.c-transit .t-brow { display: grid; grid-template-columns: minmax(112px, .3fr) minmax(0, 1fr); gap: 6px 18px; align-items: baseline; padding: 10px 0; border-bottom: 1px solid rgba(159, 184, 208, .11); }
.c-transit .t-brow:last-child { border-bottom: 0; padding-bottom: 0; }
.c-transit .t-brow__k { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .11em; text-transform: uppercase; color: var(--t-ice); }
.c-transit .t-brow__v { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(13px, 1.25cqw, 17px); font-weight: 500; line-height: 1.5; letter-spacing: .01em; color: var(--t-text); }
.c-transit .t-brow__v--amber { color: var(--t-amber); font-weight: 600; }

/* ---------- Обложка ---------- */
.c-transit .t-hero { padding-top: clamp(24px, 3.4cqw, 52px); padding-bottom: clamp(32px, 4.4cqw, 68px); }
.c-transit .t-hero__title { margin: clamp(22px, 3cqw, 42px) 0 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(26px, 3.5cqw, 50px); line-height: 1.1; letter-spacing: -.022em; text-wrap: balance; }
.c-transit .t-hero__lead { display: grid; grid-template-columns: minmax(0, 1.05fr) minmax(0, .95fr); gap: clamp(20px, 3.4cqw, 52px); align-items: end; margin-top: clamp(14px, 1.8cqw, 24px); }
.c-transit .t-hero__say { margin: 0; max-width: 54ch; font-size: clamp(16px, 1.45cqw, 19px); line-height: 1.62; color: rgba(238, 243, 248, .86); }
.c-transit .t-cta { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 14px; }
.c-transit .t-cta__note { flex: 1 1 100%; margin: 2px 0 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.6; letter-spacing: .02em; color: var(--t-mute); }
.c-transit .t-ticket { display: grid; grid-template-columns: minmax(0, 1fr) auto; margin-top: clamp(26px, 3.4cqw, 50px); background: linear-gradient(135deg, #f5f1e6 0%, #ece5d4 100%); color: #0b1424; border-radius: 14px; overflow: hidden; box-shadow: 0 30px 60px -34px rgba(0, 0, 0, .9); }
.c-transit .t-ticket__main { padding: clamp(20px, 2.6cqw, 38px); min-width: 0; }
.c-transit .t-ticket__top { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 18px; padding-bottom: 12px; border-bottom: 1px solid rgba(11, 20, 36, .22); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .1em; text-transform: uppercase; line-height: 1.45; color: #3b4a5e; }
.c-transit .t-ticket__route { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 16px; margin: clamp(14px, 1.8cqw, 22px) 0 6px; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(18px, 2.3cqw, 32px); line-height: 1.2; letter-spacing: -.015em; }
.c-transit .t-ticket__route svg { width: clamp(26px, 2.6cqw, 38px); height: auto; color: #b06d00; flex: 0 0 auto; }
.c-transit .t-ticket__sub { margin: 0 0 clamp(14px, 1.8cqw, 22px); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.55; letter-spacing: .02em; color: #3b4a5e; }
.c-transit .t-ticket__grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); gap: 10px clamp(16px, 2.4cqw, 32px); margin: 0; }
.c-transit .t-ticket__cell { padding-top: 10px; border-top: 1px solid rgba(11, 20, 36, .2); }
.c-transit .t-ticket__cell dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .08em; text-transform: uppercase; line-height: 1.4; color: #3b4a5e; }
.c-transit .t-ticket__cell dd { margin: 4px 0 0; font-size: 15px; font-weight: 500; line-height: 1.4; color: #0b1424; }
.c-transit .t-stub { display: flex; flex-direction: column; justify-content: space-between; gap: 14px; min-width: clamp(132px, 17cqw, 196px); padding: clamp(18px, 2.2cqw, 32px); background: var(--t-amber); color: #081324; border-left: 2px dashed rgba(11, 20, 36, .38); }
.c-transit .t-stub__k { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .1em; text-transform: uppercase; line-height: 1.4; }
.c-transit .t-stub__big { font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 700; font-size: clamp(24px, 2.8cqw, 40px); line-height: 1; letter-spacing: -.02em; }
.c-transit .t-stub__small { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.45; letter-spacing: .02em; color: #3a2600; }
.c-transit .t-barcode { height: 46px; background: repeating-linear-gradient(90deg, #081324 0 2px, transparent 2px 5px, #081324 5px 6px, transparent 6px 9px, #081324 9px 13px, transparent 13px 16px, #081324 16px 17px, transparent 17px 20px); }
.c-transit .t-barcode--ice { background: repeating-linear-gradient(90deg, var(--t-ice) 0 2px, transparent 2px 5px, var(--t-ice) 5px 6px, transparent 6px 9px, var(--t-ice) 9px 13px, transparent 13px 16px, var(--t-ice) 16px 17px, transparent 17px 20px); }

/* ---------- Подвал ---------- */
.c-transit .t-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 24px; padding: 18px clamp(20px, 4.4cqw, 64px) 28px; border-top: 1px solid var(--t-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.6; letter-spacing: .03em; color: var(--t-mute); }

/* ---------- Пропускной пункт · вход ---------- */
.c-transit .t-login { display: grid; grid-template-columns: minmax(0, .94fr) minmax(0, 1.06fr); gap: clamp(28px, 5cqw, 84px); align-items: start; padding-top: clamp(28px, 4cqw, 58px); padding-bottom: clamp(34px, 4.4cqw, 68px); }
.c-transit .t-login__title { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(32px, 4.3cqw, 62px); line-height: 1.06; letter-spacing: -.025em; }
.c-transit .t-login__say { margin: clamp(16px, 2cqw, 26px) 0 0; max-width: 40ch; font-size: clamp(16px, 1.4cqw, 19px); line-height: 1.62; color: rgba(238, 243, 248, .84); }
.c-transit .t-login__facts { margin: clamp(22px, 2.8cqw, 36px) 0 0; max-width: 52ch; border-top: 1px solid var(--t-line); }
.c-transit .t-login__fact { display: grid; grid-template-columns: clamp(82px, 7.6cqw, 112px) minmax(0, 1fr); gap: 12px; padding: 9px 0; border-bottom: 1px solid var(--t-line); font-size: 13.5px; line-height: 1.5; color: rgba(238, 243, 248, .84); }
.c-transit .t-login__fact dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .07em; text-transform: uppercase; color: var(--t-amber); }
.c-transit .t-login__fact dd { margin: 0; overflow-wrap: anywhere; }
.c-transit .t-login__strip { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 16px; margin-top: clamp(20px, 2.6cqw, 32px); padding: 12px 14px; border: 1px dashed rgba(159, 184, 208, .34); border-radius: 8px; max-width: 420px; }
.c-transit .t-login__strip .t-barcode { flex: 1 1 120px; height: 30px; opacity: .85; }
.c-transit .t-login__strip span { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .08em; text-transform: uppercase; color: var(--t-ice); white-space: nowrap; }
.c-transit .t-panel { padding: clamp(22px, 2.8cqw, 42px); background: linear-gradient(180deg, rgba(18, 37, 63, .92), rgba(10, 22, 40, .94)); border: 1px solid rgba(159, 184, 208, .26); border-radius: 14px; box-shadow: 0 34px 64px -36px rgba(0, 0, 0, .85); }
.c-transit .t-panel__title { margin: 0 0 clamp(18px, 2.2cqw, 28px); font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(20px, 2.2cqw, 31px); line-height: 1.15; letter-spacing: -.015em; }
.c-transit .t-field { display: block; margin-bottom: 18px; }
.c-transit .t-field--pass { position: relative; }
.c-transit .t-field__cap { display: block; margin-bottom: 7px; font-family: 'Golos Text Variable', 'Arial', sans-serif; font-size: 14px; font-weight: 600; color: var(--t-ice); }
.c-transit .t-field input { display: block; width: 100%; margin: 0; padding: 13px 14px; border: 1px solid rgba(159, 184, 208, .32); border-radius: 8px; background: rgba(5, 13, 25, .72); color: var(--t-text); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 16px; font-weight: 500; line-height: 1.35; transition: border-color .15s ease, background-color .15s ease; }
.c-transit .t-field input::placeholder { color: rgba(159, 178, 198, .72); opacity: 1; }
.c-transit .t-field input:focus { outline: 3px solid var(--t-amber); outline-offset: 2px; border-color: var(--t-amber); background: #071120; }
.c-transit .t-field--pass input { padding-right: 104px; }
.c-transit .t-reveal { position: absolute; right: 8px; bottom: 8px; margin: 0; padding: 9px 10px; border: 0; border-radius: 5px; background: transparent; color: var(--t-amber); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .04em; text-transform: uppercase; line-height: 1.2; }
.c-transit .t-reveal:hover { background: rgba(255, 176, 32, .12); }
.c-transit .t-feedback { margin: 0 0 16px; padding: 10px 14px; border-left: 3px solid var(--t-amber); border-radius: 4px; background: rgba(255, 176, 32, .12); color: #ffe9bd; font-size: 14px; line-height: 1.45; }
.c-transit .t-feedback:empty { display: none; }
.c-transit .t-form.has-error .t-feedback,
.c-transit .t-feedback.has-error { background: rgba(255, 143, 122, .14); border-left-color: var(--t-err); color: #ffd9d2; }
.c-transit .t-form.is-success .t-feedback,
.c-transit .t-feedback.is-success { background: rgba(125, 227, 177, .12); border-left-color: var(--t-ok); color: #d5f7e6; }
.c-transit .t-form.has-error input { border-color: var(--t-err); background: rgba(60, 18, 14, .6); }
.c-transit .t-form.is-loading .t-btn[type="submit"] { cursor: progress; animation: transit-wait .7s ease-in-out infinite alternate; }
@keyframes transit-wait {
  from { opacity: .66; }
  to { opacity: 1; }
}
.c-transit .t-panel__hint { margin: 16px 0 0; padding-top: 14px; border-top: 1px solid var(--t-line); font-size: 13.5px; line-height: 1.55; color: var(--t-mute); }
.c-transit .t-panel__tech { margin: 8px 0 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.65; color: var(--t-mute); overflow-wrap: anywhere; }

/* ---------- Манифест проверки ---------- */
.c-transit .t-scan { padding-top: clamp(24px, 3.4cqw, 52px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-transit .t-scan__head { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 18px 32px; margin-bottom: clamp(22px, 3cqw, 40px); }
.c-transit .t-scan__headtext { max-width: 62ch; }
.c-transit .t-scan__title { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(27px, 4.3cqw, 62px); line-height: 1.06; letter-spacing: -.025em; }
.c-transit .t-scan__sub { margin: 14px 0 0; font-size: clamp(15px, 1.4cqw, 18px); line-height: 1.6; color: rgba(238, 243, 248, .84); }
.c-transit .t-sign { flex: 0 0 auto; display: inline-flex; flex-wrap: wrap; align-items: center; gap: 8px 12px; padding: 9px 13px; border: 1px solid rgba(159, 184, 208, .34); border-radius: 6px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .08em; text-transform: uppercase; line-height: 1.45; color: var(--t-ice); }
.c-transit .t-sign b { color: var(--t-amber); font-weight: 700; }
.c-transit .t-scan__body { display: grid; grid-template-columns: minmax(0, 1.12fr) minmax(0, .88fr); gap: clamp(22px, 3.4cqw, 52px); align-items: start; }
.c-transit .t-manifest { position: relative; overflow: hidden; background: linear-gradient(180deg, #0d1e36 0%, #081526 100%); border: 1px solid rgba(159, 184, 208, .24); border-radius: 14px; box-shadow: 0 28px 56px -34px rgba(0, 0, 0, .85); }
.c-transit .t-manifest__head { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 18px; padding: clamp(14px, 1.8cqw, 22px) clamp(18px, 2.2cqw, 30px); border-bottom: 1px solid var(--t-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .08em; text-transform: uppercase; line-height: 1.45; color: var(--t-ice); }
.c-transit .t-manifest__head b { color: var(--t-amber); font-weight: 700; }
.c-transit .t-row { display: grid; grid-template-columns: 2.2em minmax(0, 1fr); gap: 8px; padding: clamp(12px, 1.45cqw, 17px) clamp(18px, 2.2cqw, 30px); border-bottom: 1px solid rgba(159, 184, 208, .1); }
.c-transit .t-row:last-of-type { border-bottom: 0; }
.c-transit .t-row__no { padding-top: .4em; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .02em; color: var(--t-amber); }
.c-transit .t-row__text { margin: 0; font-size: clamp(16px, 1.45cqw, 20px); line-height: 1.62; color: var(--t-text); overflow-wrap: anywhere; }
.c-transit .t-manifest .ent { background: rgba(255, 176, 32, .16); color: var(--t-amber-soft); font-weight: 600; padding: .02em .16em; margin-inline: .03em; border-bottom: 2px solid var(--t-amber); border-radius: 2px 2px 0 0; -webkit-box-decoration-break: clone; box-decoration-break: clone; transition: opacity .2s ease; }
.c-transit .t-manifest__foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 18px; padding: clamp(12px, 1.5cqw, 16px) clamp(18px, 2.2cqw, 30px); border-top: 1px solid var(--t-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .06em; text-transform: uppercase; line-height: 1.45; color: var(--t-mute); }
.c-transit .t-scanner { position: absolute; left: 0; right: 0; top: -14%; height: 76px; z-index: 4; pointer-events: none; opacity: 0; background: linear-gradient(180deg, rgba(255, 176, 32, 0) 0%, rgba(255, 176, 32, .14) 55%, rgba(255, 176, 32, .55) 92%, #ffe3a6 100%); }
.c-transit .t-scan.is-scanning .t-scanner { opacity: 1; animation: transit-scan .9s linear 1; }
.c-transit .t-scan.is-scanning [data-action="scan"] { background: var(--t-text); color: #081324; }
@keyframes transit-scan {
  0% { top: -14%; }
  100% { top: 104%; }
}
.c-transit .t-checks__head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 8px 16px; margin-bottom: 14px; }
.c-transit .t-checks__title { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(19px, 2.05cqw, 29px); line-height: 1.18; letter-spacing: -.015em; }
.c-transit .t-checks__count { display: inline-block; padding: 5px 9px; border-radius: 4px; background: var(--t-amber); color: #081324; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .04em; line-height: 1.3; white-space: nowrap; }
.c-transit .t-way { display: flex; flex-wrap: wrap; gap: 7px; margin-bottom: clamp(14px, 1.8cqw, 22px); }
.c-transit .t-chip { display: inline-flex; align-items: center; gap: .55em; margin: 0; padding: 8px 11px; border: 1px solid rgba(159, 184, 208, .32); border-radius: 6px; background: transparent; color: var(--t-text); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .05em; line-height: 1; text-transform: uppercase; transition: background-color .15s ease, color .15s ease, border-color .15s ease; }
.c-transit .t-chip:hover { border-color: var(--t-amber); color: var(--t-amber); }
.c-transit .t-chip[aria-pressed="true"] { background: var(--t-amber); border-color: var(--t-amber); color: #081324; font-weight: 700; }
.c-transit .t-chip__n { font-weight: 600; opacity: .72; }
.c-transit .t-checks__list { margin: 0; padding: 0; list-style: none; border-top: 1px solid var(--t-line); }
.c-transit .t-check { display: grid; grid-template-columns: 2em minmax(0, 1fr) auto; gap: .35em clamp(10px, 1.2cqw, 16px); align-items: start; padding: clamp(11px, 1.3cqw, 16px) 0; border-bottom: 1px solid var(--t-line); transition: opacity .2s ease; }
.c-transit .t-check__no { padding-top: 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: var(--t-amber); }
.c-transit .t-check__main { display: flex; flex-direction: column; align-items: flex-start; gap: 4px; min-width: 0; }
.c-transit .t-check__cat { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .07em; text-transform: uppercase; line-height: 1.3; color: var(--t-ice); }
.c-transit .t-check__val { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(13.5px, 1.15cqw, 16px); font-weight: 500; line-height: 1.4; color: var(--t-text); overflow-wrap: anywhere; }
.c-transit .t-check__coord { display: flex; flex-direction: column; align-items: flex-end; gap: 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; color: var(--t-mute); white-space: nowrap; }
.c-transit .t-checks__total { margin: 14px 0 0; font-size: 14.5px; line-height: 1.55; color: rgba(238, 243, 248, .82); }
.c-transit .t-checks__actions { display: flex; flex-wrap: wrap; align-items: center; gap: 14px 18px; margin-top: clamp(18px, 2.2cqw, 28px); }
.c-transit .t-checks__next { flex: 1 1 200px; min-width: 0; margin: 0; font-size: 14px; line-height: 1.55; color: rgba(238, 243, 248, .82); }
.c-transit [data-scan-root].filter-phone .ent:not(.ent-phone),
.c-transit [data-scan-root].filter-email .ent:not(.ent-email),
.c-transit [data-scan-root].filter-inn .ent:not(.ent-inn) { opacity: .16; }
.c-transit [data-scan-root].filter-phone [data-cat]:not(.ent-phone):not([data-cat="phone"]),
.c-transit [data-scan-root].filter-email [data-cat]:not(.ent-email):not([data-cat="email"]),
.c-transit [data-scan-root].filter-inn [data-cat]:not(.ent-inn):not([data-cat="inn"]) { opacity: .24; }

/* ---------- Расписание устройств ---------- */
.c-transit .t-sessions { padding-top: clamp(24px, 3.4cqw, 52px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-transit .t-sess__head { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 18px 32px; margin-bottom: clamp(22px, 3cqw, 40px); }
.c-transit .t-sess__title { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(32px, 5.8cqw, 84px); line-height: 1; letter-spacing: -.028em; }
.c-transit .t-sess__sub { margin: 14px 0 0; max-width: 54ch; font-size: clamp(15px, 1.4cqw, 18px); line-height: 1.6; color: rgba(238, 243, 248, .84); }
.c-transit .t-count { flex: 0 0 auto; display: flex; align-items: center; gap: 12px; padding: 10px 14px; border: 1px solid rgba(159, 184, 208, .3); border-radius: 10px; background: rgba(13, 28, 51, .6); }
.c-transit .t-count__n { font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(34px, 3.6cqw, 54px); line-height: .9; color: var(--t-amber); }
.c-transit .t-count__l { max-width: 11ch; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.45; letter-spacing: .08em; text-transform: uppercase; color: var(--t-ice); }
.c-transit .t-current { padding: clamp(18px, 2.2cqw, 30px); border: 1px solid rgba(255, 176, 32, .48); border-radius: 14px; background: linear-gradient(135deg, rgba(255, 176, 32, .16) 0%, rgba(255, 176, 32, .04) 62%, rgba(13, 28, 51, .5) 100%); }
.c-transit .t-current__top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 18px; }
.c-transit .t-chip-now { display: inline-flex; align-items: center; gap: .5em; padding: 6px 10px; border-radius: 4px; background: var(--t-amber); color: #081324; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .05em; line-height: 1.3; text-transform: uppercase; }
.c-transit .t-current__place { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .06em; text-transform: uppercase; color: var(--t-mute); }
.c-transit .t-current__device { margin: 12px 0 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(20px, 2.35cqw, 33px); line-height: 1.15; letter-spacing: -.02em; }
.c-transit .t-current__note { margin: 12px 0 0; font-size: 13.5px; line-height: 1.55; color: var(--t-mute); }
.c-transit .t-meta { display: grid; grid-template-columns: repeat(auto-fit, minmax(136px, 1fr)); gap: 10px clamp(14px, 2cqw, 28px); margin: clamp(14px, 1.8cqw, 22px) 0 0; padding: 0; }
.c-transit .t-meta__i { padding-top: 9px; border-top: 1px solid rgba(159, 184, 208, .24); min-width: 0; }
.c-transit .t-meta dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .07em; text-transform: uppercase; line-height: 1.4; color: var(--t-ice); }
.c-transit .t-meta dd { margin: 4px 0 0; font-size: 15px; font-weight: 500; line-height: 1.4; color: var(--t-text); overflow-wrap: anywhere; }
.c-transit .t-others__head { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px 22px; margin: clamp(24px, 3cqw, 42px) 0 12px; }
.c-transit .t-others__title { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(17px, 1.75cqw, 24px); line-height: 1.2; letter-spacing: -.015em; }
.c-transit .t-table { border-top: 1px solid rgba(159, 184, 208, .34); }
.c-transit .t-table__head { display: grid; grid-template-columns: minmax(0, 1.34fr) minmax(0, 1fr) minmax(0, .95fr) minmax(0, .95fr) minmax(0, .9fr) auto; gap: 12px 18px; align-items: center; padding: 11px 0; border-bottom: 1px solid var(--t-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .09em; text-transform: uppercase; line-height: 1.4; color: var(--t-ice); }
.c-transit .t-table__head span:last-child { width: 108px; }
.c-transit .t-depart { display: grid; grid-template-columns: minmax(0, 1.34fr) minmax(0, 1fr) minmax(0, .95fr) minmax(0, .95fr) minmax(0, .9fr) auto; gap: 12px 18px; align-items: center; padding: clamp(14px, 1.7cqw, 20px) 0; border-bottom: 1px solid var(--t-line); transition: opacity .25s ease, background-color .2s ease; }
.c-transit .t-depart__no { display: block; margin-bottom: 5px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .08em; text-transform: uppercase; color: var(--t-amber); }
.c-transit .t-depart__name { margin: 0; font-size: clamp(16px, 1.4cqw, 19px); font-weight: 700; line-height: 1.3; color: var(--t-text); }
.c-transit .t-cell { min-width: 0; }
.c-transit .t-cell__k { display: none; margin-bottom: 3px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .07em; text-transform: uppercase; color: var(--t-ice); }
.c-transit .t-cell__v { display: block; font-size: 14.5px; line-height: 1.45; color: var(--t-text); overflow-wrap: anywhere; }
.c-transit .t-cell__v--mono { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; letter-spacing: .01em; }
.c-transit .t-cell__v + .t-cell__v { margin-top: 2px; color: var(--t-ice); }
.c-transit .t-depart .t-btn { justify-self: end; white-space: nowrap; }
.c-transit .t-depart.is-revoked { opacity: .28; }
.c-transit .t-depart.is-revoked .t-btn { pointer-events: none; }
.c-transit .t-sess__feedback { margin-top: 16px; padding: 12px 16px; border: 1px solid var(--t-line); border-left: 3px solid var(--t-amber); border-radius: 8px; background: rgba(13, 28, 51, .7); color: var(--t-text); font-size: 14px; line-height: 1.5; }
.c-transit .t-sess__feedback:empty { display: none; }
.c-transit .t-empty { display: none; margin: 12px 0 0; padding: 16px 18px; border: 1px dashed rgba(159, 184, 208, .36); border-radius: 10px; color: var(--t-text); font-size: 15px; line-height: 1.5; }
.c-transit [data-sessions-root]:not(:has([data-session-row])) .t-empty { display: block; }
.c-transit [data-sessions-root]:not(:has([data-session-row])) [data-action="revoke-others"] { display: none; }

/* ---------- Маршрутный указатель API ---------- */
.c-transit .t-api { padding-top: clamp(24px, 3.4cqw, 52px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-transit .t-api__head { margin-bottom: clamp(20px, 2.6cqw, 36px); }
.c-transit .t-api__title { margin: 0; max-width: 18ch; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(27px, 4.6cqw, 66px); line-height: 1.06; letter-spacing: -.026em; text-wrap: balance; }
.c-transit .t-api__sub { margin: 14px 0 0; max-width: 68ch; font-size: clamp(15px, 1.4cqw, 18px); line-height: 1.6; color: rgba(238, 243, 248, .84); }
.c-transit .t-waybar { display: flex; flex-wrap: wrap; gap: 8px; margin-top: clamp(18px, 2.2cqw, 28px); padding-top: clamp(16px, 2cqw, 24px); border-top: 1px solid var(--t-line); }
.c-transit .t-routegroup { margin-top: clamp(24px, 3cqw, 44px); }
.c-transit .t-line__head { display: grid; grid-template-columns: auto minmax(0, 1fr); gap: 4px 16px; align-items: baseline; margin-bottom: 16px; }
.c-transit .t-line__code { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .1em; text-transform: uppercase; color: var(--t-amber); white-space: nowrap; }
.c-transit .t-line__label { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(19px, 2cqw, 28px); line-height: 1.2; letter-spacing: -.015em; }
.c-transit .t-line__note { grid-column: 2; margin: 2px 0 0; max-width: 68ch; font-size: 14px; line-height: 1.55; color: var(--t-mute); }
.c-transit .t-line__routes { position: relative; margin-left: 5px; padding-left: clamp(16px, 2.2cqw, 30px); border-left: 2px solid rgba(159, 184, 208, .28); display: flex; flex-direction: column; gap: clamp(11px, 1.4cqw, 18px); }
.c-transit .t-stop { position: relative; min-width: 0; padding: clamp(14px, 1.7cqw, 20px); border: 1px solid var(--t-line); border-radius: 10px; background: rgba(13, 28, 51, .72); }
.c-transit .t-stop::before { content: ""; position: absolute; left: calc(-1 * clamp(16px, 2.2cqw, 30px) - 7px); top: 22px; width: 10px; height: 10px; border-radius: 50%; background: var(--t-amber); box-shadow: 0 0 0 4px var(--t-bg); }
.c-transit .t-stop__head { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 12px; }
.c-transit .t-m { display: inline-block; padding: 4px 8px; border: 1px solid transparent; border-radius: 4px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .07em; line-height: 1.25; text-transform: uppercase; white-space: nowrap; }
.c-transit .t-m--get { border-color: rgba(255, 176, 32, .62); color: var(--t-amber); }
.c-transit .t-m--post { background: var(--t-amber); color: #081324; }
.c-transit .t-m--delete { background: #ffb4a4; color: #2a0c08; }
.c-transit .t-m--html { border-color: rgba(159, 184, 208, .5); color: var(--t-ice); }
.c-transit .t-m--cqrs { background: var(--t-text); color: #081324; }
.c-transit .t-copy { margin: 0; padding: 3px 0; border: 0; border-bottom: 1px dashed rgba(255, 176, 32, .5); background: transparent; color: var(--t-text); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(13px, 1.2cqw, 16px); font-weight: 600; line-height: 1.45; text-align: left; overflow-wrap: anywhere; transition: color .15s ease, border-color .15s ease; }
.c-transit .t-copy:hover { color: var(--t-amber); border-bottom-color: var(--t-amber); }
.c-transit .t-stop__title { margin: 10px 0 10px; font-size: clamp(16px, 1.5cqw, 19px); font-weight: 700; line-height: 1.35; letter-spacing: .002em; }
.c-transit .t-stop__meta { margin: 0; display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: 8px 18px; }
.c-transit .t-stop__cell { min-width: 0; }
.c-transit .t-stop__meta dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .08em; text-transform: uppercase; line-height: 1.45; color: var(--t-ice); }
.c-transit .t-stop__meta dd { margin: 2px 0 0; font-size: 14.5px; line-height: 1.45; color: var(--t-text); overflow-wrap: anywhere; }
.c-transit .t-stop__note { margin: 10px 0 0; max-width: 76ch; font-size: 14px; line-height: 1.58; color: rgba(238, 243, 248, .82); }
.c-transit .t-stop__tag { display: inline-block; margin-top: 9px; padding: 4px 8px; border: 1px solid rgba(255, 176, 32, .5); border-radius: 4px; color: var(--t-amber); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .03em; line-height: 1.35; }
.c-transit .t-routegroup--pipe .t-line__code { color: var(--t-text); }
.c-transit .t-routegroup--pipe .t-stop { border-color: rgba(255, 176, 32, .52); background: linear-gradient(160deg, rgba(255, 176, 32, .1), rgba(13, 28, 51, .72) 60%); }
.c-transit .t-routegroup--pipe .t-stop::before { background: var(--t-text); }
.c-transit [data-api-group][hidden] { display: none !important; }

/* ---------- Адаптация Транзита ---------- */
@container (max-width: 1040px) {
  .c-transit .t-table__head { display: none; }
  .c-transit .t-table { border-top-color: var(--t-line); }
  .c-transit .t-depart { grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 14px 20px; align-items: start; }
  .c-transit .t-depart__device { grid-column: 1 / -1; }
  .c-transit .t-depart .t-btn { grid-column: 1 / -1; justify-self: start; }
  .c-transit .t-cell__k { display: block; }
}
@container (max-width: 980px) {
  .c-transit .t-hero__lead { grid-template-columns: 1fr; align-items: start; }
  .c-transit .t-login { grid-template-columns: 1fr; align-items: start; }
  .c-transit .t-scan__body { grid-template-columns: 1fr; }
  .c-transit .t-ticket__main { padding-bottom: 24px; }
}
@container (max-width: 760px) {
  .c-transit .t-brow { grid-template-columns: 1fr; gap: 2px; }
  .c-transit .t-ticket { grid-template-columns: 1fr; }
  .c-transit .t-stub { flex-direction: row; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 18px; border-left: 0; border-top: 2px dashed rgba(11, 20, 36, .38); }
  .c-transit .t-stub .t-barcode { flex: 1 1 100%; height: 34px; }
  .c-transit .t-stub__big { font-size: clamp(24px, 6cqw, 36px); }
  .c-transit .t-sess__head { align-items: flex-start; }
  .c-transit .t-line__head { grid-template-columns: 1fr; gap: 4px; }
  .c-transit .t-line__note { grid-column: 1; }
}
@container (max-width: 480px) {
  .c-transit .t-nav { gap: 3px; }
  .c-transit .t-nav__item { padding: 7px 9px; letter-spacing: .06em; }
  .c-transit .t-board { padding: 14px; }
  .c-transit .t-board__route { font-size: clamp(21px, 6.3cqw, 28px); gap: .28em .42em; }
  .c-transit .t-login__title { font-size: clamp(28px, 8.2cqw, 44px); }
  .c-transit .t-check { grid-template-columns: 1.8em minmax(0, 1fr); }
  .c-transit .t-check__coord { grid-column: 2; flex-direction: row; align-items: baseline; justify-content: flex-start; gap: 12px; }
  .c-transit .t-depart { grid-template-columns: 1fr; }
  .c-transit .t-meta { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .c-transit .t-scan__title { font-size: clamp(25px, 7.4cqw, 36px); }
  .c-transit .t-api__title { font-size: clamp(25px, 7.2cqw, 36px); }
  .c-transit .t-sess__title { font-size: clamp(30px, 9.2cqw, 46px); }
  .c-transit .t-stop { padding: 14px; }
  .c-transit .t-line__routes { padding-left: 15px; }
  .c-transit .t-stop::before { left: calc(-15px - 7px); }
}
`;

  /* ============================================================
   * T4 · БЛАНК / FORM
   * Светлая мятная копировальная бумага, ультрамариновые чернила,
   * ярко-розовые печати-плашки. Literata — заголовки, Golos Text — текст,
   * JetBrains Mono — графы и регистрационные номера.
   * ============================================================ */

  var CSS_FORM = `
/* ---------- T4 · Бланк: основа ---------- */
.c-form {
  --f-paper: #d9ebe1;
  --f-paper-2: #cde3d6;
  --f-sheet: #eef6f0;
  --f-sheet-2: #f7fbf8;
  --f-ink: #16213a;
  --f-ink-soft: #33455a;
  --f-ultra: #1b2ba8;
  --f-ultra-deep: #131f77;
  --f-pink: #f6418f;
  --f-pink-dark: #1a1020;
  --f-pink-soft: #ffc4dc;
  --f-line: rgba(27, 43, 168, .24);
  --f-line-ink: rgba(22, 33, 58, .22);
  background: var(--f-paper);
  color: var(--f-ink);
}
.c-form .f-root {
  position: relative;
  overflow: hidden;
  background-color: var(--f-paper);
  background-image: linear-gradient(rgba(27, 43, 168, .055) 1px, transparent 1px), linear-gradient(90deg, rgba(27, 43, 168, .05) 1px, transparent 1px);
  background-size: 100% 28px, 28px 100%;
  color: var(--f-ink);
  font-family: 'Golos Text Variable', 'Arial', sans-serif;
  font-size: 16px;
  line-height: 1.5;
  -webkit-font-smoothing: antialiased;
}
.c-form .f-root button { font-family: inherit; cursor: pointer; -webkit-appearance: none; appearance: none; }
.c-form .f-root :focus-visible { outline: 3px solid var(--f-ink); outline-offset: 3px; }
.c-form .f-root ::selection { background: var(--f-pink); color: var(--f-pink-dark); }
.c-form .f-wrap { width: 100%; padding-inline: clamp(20px, 4.4cqw, 64px); }
.c-form .f-honest { margin: clamp(16px, 2.2cqw, 26px) 0 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.65; letter-spacing: .01em; color: var(--f-ink-soft); }

/* ---------- Шапка ---------- */
.c-form .f-top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px 24px; padding: clamp(16px, 2.2cqw, 28px) clamp(20px, 4.4cqw, 64px) 12px; }
.c-form .f-brand { display: inline-flex; align-items: center; gap: .55em; margin: 0; padding: 0; border: 0; background: none; color: var(--f-ink); font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(21px, 2.15cqw, 29px); letter-spacing: -.012em; line-height: 1; }
.c-form .f-brand__mark { display: inline-grid; place-items: center; width: 1.5em; height: 1.5em; border-radius: 3px; background: var(--f-ultra); color: var(--f-sheet-2); font-size: .8em; font-weight: 800; }
.c-form .f-top__meta { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .12em; text-transform: uppercase; color: var(--f-ultra-deep); white-space: nowrap; }
.c-form .f-nav { display: flex; flex-wrap: wrap; gap: 4px 3px; margin: 0 clamp(20px, 4.4cqw, 64px); border-bottom: 2px solid var(--f-ultra); padding-top: 4px; }
.c-form .f-nav__item { margin: 0 0 -2px; padding: 8px 15px; border: 1px solid transparent; border-bottom: 0; border-radius: 6px 6px 0 0; background: transparent; color: var(--f-ultra-deep); font-family: 'Golos Text Variable', 'Arial', sans-serif; font-size: clamp(13px, 1.16cqw, 15px); font-weight: 600; line-height: 1.25; transition: background-color .15s ease, color .15s ease; }
.c-form .f-nav__item:hover { background: rgba(27, 43, 168, .09); }
.c-form .f-nav__item.is-on,
.c-form .f-nav__item[aria-current="page"] { background: var(--f-ultra); color: var(--f-sheet-2); border-color: var(--f-ultra); font-weight: 700; }

.c-form .f-kicker { margin: 0 0 12px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .11em; text-transform: uppercase; line-height: 1.5; color: var(--f-ultra-deep); }
.c-form .f-kicker::before { content: ""; display: inline-block; width: .62em; height: .62em; margin-right: .55em; background: var(--f-pink); transform: translateY(-.04em); }

/* ---------- Кнопки ---------- */
.c-form .f-btn { display: inline-flex; align-items: center; justify-content: center; gap: 8px; margin: 0; padding: 13px 22px; min-height: 50px; border: 2px solid var(--f-ultra); border-radius: 4px; background: transparent; color: var(--f-ultra-deep); font-family: 'Golos Text Variable', 'Arial', sans-serif; font-weight: 700; font-size: clamp(15px, 1.3cqw, 17px); line-height: 1.2; letter-spacing: .005em; text-align: center; transition: transform .16s ease, box-shadow .16s ease, background-color .16s ease, color .16s ease, border-color .16s ease; }
.c-form .f-btn:hover { background: rgba(27, 43, 168, .08); }
.c-form .f-btn--primary { background: var(--f-ultra); color: var(--f-sheet-2); box-shadow: 4px 4px 0 var(--f-ink); }
.c-form .f-btn--primary:hover { background: var(--f-ultra-deep); transform: translate(-2px, -2px); box-shadow: 6px 6px 0 var(--f-ink); }
.c-form .f-btn--primary:active { transform: translate(2px, 2px); box-shadow: 1px 1px 0 var(--f-ink); }
.c-form .f-btn--pink { background: var(--f-pink); border-color: var(--f-pink-dark); color: var(--f-pink-dark); box-shadow: 3px 3px 0 var(--f-ink); }
.c-form .f-btn--pink:hover { background: #ff5aa2; transform: translate(-2px, -2px); box-shadow: 5px 5px 0 var(--f-ink); }
.c-form .f-btn--pink:active { transform: translate(1px, 1px); box-shadow: 1px 1px 0 var(--f-ink); }
.c-form .f-btn--sm { min-height: 38px; padding: 8px 13px; font-size: 13.5px; border-radius: 3px; }

/* ---------- Обложка: Форма № 0 ---------- */
.c-form .f-hero { padding-top: clamp(22px, 3cqw, 44px); padding-bottom: clamp(26px, 3.6cqw, 52px); }
.c-form .f-sheet { position: relative; background: var(--f-sheet); border: 1px solid rgba(27, 43, 168, .5); border-radius: 3px; box-shadow: 9px 9px 0 rgba(27, 43, 168, .15), 18px 18px 0 rgba(27, 43, 168, .09); }
.c-form .f-sheet--hero { padding: clamp(22px, 3.2cqw, 52px); }
.c-form .f-sheet__top { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 20px; padding-bottom: 12px; margin-bottom: clamp(18px, 2.4cqw, 32px); border-bottom: 2px solid var(--f-ultra); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .08em; text-transform: uppercase; line-height: 1.45; color: var(--f-ultra-deep); }
.c-form .f-hero__head { display: flex; flex-wrap: wrap; align-items: flex-start; justify-content: space-between; gap: 22px 36px; }
.c-form .f-hero__titleblock { flex: 1 1 360px; min-width: 0; }
.c-form .f-hero__title { margin: 0; font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(44px, 7.6cqw, 112px); line-height: .98; letter-spacing: -.035em; color: var(--f-ink); }
.c-form .f-hero__num { color: var(--f-ultra); white-space: nowrap; }
.c-form .f-hero__say { margin: clamp(16px, 2cqw, 26px) 0 0; max-width: 50ch; font-size: clamp(16px, 1.5cqw, 20px); line-height: 1.58; color: var(--f-ink-soft); }
.c-form .f-stamps { flex: 0 0 auto; display: flex; flex-direction: column; align-items: flex-start; gap: clamp(16px, 2cqw, 24px); padding: clamp(6px, 1.6cqw, 22px) clamp(4px, 1.2cqw, 16px) 0 0; }
.c-form .f-stamp { display: inline-block; padding: .42em .72em .36em; border-radius: 4px; background: var(--f-pink); color: var(--f-pink-dark); font-family: 'Literata Variable', Georgia, serif; font-weight: 800; font-size: clamp(17px, 1.72cqw, 26px); letter-spacing: .07em; line-height: 1; text-transform: uppercase; box-shadow: 4px 4px 0 rgba(22, 33, 58, .88); outline: 2px solid var(--f-pink); outline-offset: 4px; white-space: nowrap; }
.c-form .f-stamp--a { transform: rotate(-4deg); }
.c-form .f-stamp--b { transform: rotate(2.5deg) translateX(clamp(0px, 1.4cqw, 18px)); }
.c-form .f-fields { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); border-top: 2px solid var(--f-ultra); margin-top: clamp(22px, 2.8cqw, 38px); }
.c-form .f-fieldcell { padding: clamp(11px, 1.3cqw, 16px) clamp(10px, 1.5cqw, 20px) clamp(11px, 1.3cqw, 16px) 0; border-bottom: 1px solid var(--f-line); }
.c-form .f-fieldcell:nth-child(even) { padding-left: clamp(12px, 1.6cqw, 22px); border-left: 1px solid var(--f-line); }
.c-form .f-fieldcell__k { display: block; margin-bottom: 5px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .07em; text-transform: uppercase; line-height: 1.4; color: var(--f-ultra-deep); }
.c-form .f-fieldcell__v { display: block; font-size: clamp(14.5px, 1.3cqw, 18px); font-weight: 500; line-height: 1.42; color: var(--f-ink); }
.c-form .f-hero__foot { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 20px 28px; margin-top: clamp(20px, 2.6cqw, 34px); padding-top: clamp(14px, 1.8cqw, 22px); border-top: 1px solid var(--f-line-ink); }
.c-form .f-sign { flex: 1 1 180px; max-width: 280px; }
.c-form .f-sign__line { display: block; height: 22px; border-bottom: 1.5px solid var(--f-ink); }
.c-form .f-sign__cap { display: block; margin-top: 6px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .05em; text-transform: uppercase; color: var(--f-ink-soft); }
.c-form .f-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 14px; }

/* ---------- Порядок оформления ---------- */
.c-form .f-order { padding-bottom: clamp(22px, 3cqw, 42px); }
.c-form .f-order__head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 8px 24px; margin-bottom: clamp(14px, 1.8cqw, 22px); }
.c-form .f-order__title { margin: 0; font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(23px, 2.5cqw, 36px); line-height: 1.15; letter-spacing: -.015em; }
.c-form .f-order__note { margin: 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .07em; text-transform: uppercase; color: var(--f-ultra-deep); }
.c-form .f-order__grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); border-top: 2px solid var(--f-ultra); border-bottom: 1px solid var(--f-ultra); }
.c-form .f-order__item { padding: clamp(14px, 1.8cqw, 24px) clamp(14px, 1.8cqw, 24px) clamp(16px, 2cqw, 26px) 0; }
.c-form .f-order__item + .f-order__item { padding-left: clamp(14px, 1.8cqw, 26px); border-left: 1px solid var(--f-line); }
.c-form .f-order__no { display: block; margin-bottom: 10px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .09em; text-transform: uppercase; color: var(--f-ultra-deep); }
.c-form .f-order__name { margin: 0 0 8px; font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(21px, 2.1cqw, 30px); line-height: 1.15; letter-spacing: -.012em; }
.c-form .f-order__text { margin: 0; max-width: 36ch; font-size: clamp(14.5px, 1.25cqw, 16.5px); line-height: 1.58; color: var(--f-ink-soft); }

/* ---------- Подвал ---------- */
.c-form .f-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 24px; padding: 16px clamp(20px, 4.4cqw, 64px) 28px; border-top: 2px solid var(--f-ultra); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.6; letter-spacing: .03em; color: var(--f-ink-soft); }

/* ---------- Вход: бланк допуска ---------- */
.c-form .f-login { display: grid; grid-template-columns: minmax(0, .92fr) minmax(0, 1.08fr); gap: clamp(26px, 4.6cqw, 76px); align-items: center; padding-top: clamp(28px, 4cqw, 58px); padding-bottom: clamp(34px, 4.4cqw, 68px); }
.c-form .f-login__title { margin: 0; font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(36px, 4.9cqw, 72px); line-height: 1.02; letter-spacing: -.03em; }
.c-form .f-login__say { margin: clamp(16px, 2cqw, 26px) 0 0; max-width: 40ch; font-size: clamp(16px, 1.42cqw, 19px); line-height: 1.62; color: var(--f-ink-soft); }
.c-form .f-note { margin-top: clamp(20px, 2.6cqw, 34px); max-width: 46ch; padding: 12px 16px; border-left: 4px solid var(--f-ultra); background: rgba(238, 246, 240, .7); font-size: 14px; line-height: 1.55; color: var(--f-ink-soft); }
.c-form .f-login__facts { margin: clamp(18px, 2.4cqw, 30px) 0 0; max-width: 52ch; border-top: 1px solid var(--f-line); }
.c-form .f-login__fact { display: grid; grid-template-columns: clamp(82px, 7.6cqw, 110px) minmax(0, 1fr); gap: 12px; padding: 8px 0; border-bottom: 1px solid var(--f-line); font-size: 13.5px; line-height: 1.5; color: var(--f-ink); }
.c-form .f-login__fact dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .06em; text-transform: uppercase; color: var(--f-ultra-deep); }
.c-form .f-login__fact dd { margin: 0; overflow-wrap: anywhere; }
.c-form .f-login__stack { position: relative; min-width: 0; }
.c-form .f-login__sheet { position: relative; z-index: 1; padding: clamp(22px, 2.9cqw, 44px); background: var(--f-sheet); border: 1px solid rgba(27, 43, 168, .5); border-radius: 3px; box-shadow: 10px 10px 0 #c3dccf, 20px 20px 0 #b3d1c0; }
.c-form .f-sheet__formtitle { margin: 0 0 clamp(18px, 2.2cqw, 28px); font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(25px, 2.8cqw, 40px); line-height: 1.12; letter-spacing: -.018em; }
.c-form .f-field { display: block; margin-bottom: 18px; }
.c-form .f-field--pass { position: relative; }
.c-form .f-field__cap { display: block; margin-bottom: 6px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .07em; text-transform: uppercase; line-height: 1.4; color: var(--f-ultra-deep); }
.c-form .f-field input { display: block; width: 100%; margin: 0; padding: 12px 14px; border: 1.5px solid rgba(27, 43, 168, .48); border-radius: 2px; background: var(--f-sheet-2); color: var(--f-ink); font-family: 'Golos Text Variable', 'Arial', sans-serif; font-size: 17px; font-weight: 500; line-height: 1.35; transition: border-color .15s ease, background-color .15s ease; }
.c-form .f-field input::placeholder { color: #5d7186; opacity: 1; }
.c-form .f-field input:focus { outline: 3px solid var(--f-ultra); outline-offset: 1px; border-color: var(--f-ultra); }
.c-form .f-field--pass input { padding-right: 104px; }
.c-form .f-reveal { position: absolute; right: 5px; bottom: 5px; margin: 0; padding: 8px 10px; border: 0; border-radius: 2px; background: transparent; color: var(--f-ultra-deep); font-family: 'Golos Text Variable', 'Arial', sans-serif; font-size: 13px; font-weight: 600; line-height: 1.3; }
.c-form .f-reveal:hover { background: rgba(27, 43, 168, .09); }
.c-form .f-feedback { margin: 0 0 16px; padding: 10px 14px; border: 1px solid var(--f-line); border-left: 4px solid var(--f-ultra); border-radius: 2px; background: var(--f-sheet-2); color: var(--f-ink); font-size: 14px; line-height: 1.45; }
.c-form .f-feedback:empty { display: none; }
.c-form .f-form.has-error .f-feedback,
.c-form .f-feedback.has-error { background: var(--f-pink); border-color: var(--f-pink-dark); border-left-color: var(--f-pink-dark); color: var(--f-pink-dark); font-weight: 600; }
.c-form .f-form.is-success .f-feedback,
.c-form .f-feedback.is-success { background: var(--f-ultra); border-color: var(--f-ultra); border-left-color: var(--f-ultra-deep); color: var(--f-sheet-2); }
.c-form .f-form.has-error input { border-color: var(--f-ultra); background: #ffe7f0; }
.c-form .f-submit { width: 100%; margin-top: 2px; min-height: 52px; }
.c-form .f-form.is-loading .f-submit { cursor: progress; animation: form-wait .7s ease-in-out infinite alternate; }
@keyframes form-wait {
  from { opacity: .68; }
  to { opacity: 1; }
}
.c-form .f-sheet__hint { margin: 16px 0 0; padding-top: 14px; border-top: 1px solid var(--f-line-ink); font-size: 13.5px; line-height: 1.55; color: var(--f-ink-soft); }
.c-form .f-sheet__tech { margin: 8px 0 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.65; color: var(--f-ink-soft); overflow-wrap: anywhere; }

/* ---------- Акт проверки ---------- */
.c-form .f-scan { padding-top: clamp(24px, 3.4cqw, 52px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-form .f-scan__head { max-width: 66ch; margin-bottom: clamp(20px, 2.8cqw, 38px); }
.c-form .f-scan__title { margin: 0; font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(34px, 4.7cqw, 68px); line-height: 1.04; letter-spacing: -.028em; }
.c-form .f-scan__sub { margin: 14px 0 0; font-size: clamp(15px, 1.4cqw, 18px); line-height: 1.62; color: var(--f-ink-soft); }
.c-form .f-scan__body { display: grid; grid-template-columns: minmax(0, 1.07fr) minmax(0, .93fr); gap: clamp(22px, 3.2cqw, 50px); align-items: start; }
.c-form .f-act { position: relative; overflow: hidden; padding: clamp(22px, 2.8cqw, 42px); background: var(--f-sheet); border: 1px solid rgba(27, 43, 168, .5); border-radius: 3px; box-shadow: 8px 8px 0 rgba(27, 43, 168, .16); }
.c-form .f-act__meta { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 18px; padding-bottom: 11px; margin-bottom: clamp(14px, 1.8cqw, 24px); border-bottom: 2px solid var(--f-ultra); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .07em; text-transform: uppercase; line-height: 1.45; color: var(--f-ultra-deep); }
.c-form .f-act__title { margin: 0 0 6px; font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(26px, 2.7cqw, 40px); line-height: 1.1; letter-spacing: -.018em; }
.c-form .f-act__sub { margin: 0 0 clamp(16px, 2cqw, 26px); font-size: 13.5px; line-height: 1.5; color: var(--f-ink-soft); }
.c-form .f-act__row { display: grid; grid-template-columns: 2.2em minmax(0, 1fr); gap: .35em; }
.c-form .f-act__row + .f-act__row { margin-top: .3em; }
.c-form .f-act__no { padding-top: .42em; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; color: var(--f-ultra); }
.c-form .f-act__line { margin: 0; font-size: clamp(16px, 1.5cqw, 21px); line-height: 1.68; color: var(--f-ink); overflow-wrap: anywhere; }
.c-form .f-act .ent { background: var(--f-pink-soft); color: #17121f; font-weight: 600; padding: .03em .18em .06em; margin-inline: .03em; border-bottom: 2px solid #cf1d6b; border-radius: 1px; -webkit-box-decoration-break: clone; box-decoration-break: clone; transition: opacity .2s ease; }
.c-form .f-act__foot { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 14px 24px; margin-top: clamp(18px, 2.2cqw, 28px); padding-top: 14px; border-top: 1px solid var(--f-line-ink); }
.c-form .f-act__sign { flex: 1 1 150px; max-width: 220px; }
.c-form .f-act__signline { display: block; height: 20px; border-bottom: 1.5px solid var(--f-ink); }
.c-form .f-act__signcap { display: block; margin-top: 5px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .04em; text-transform: uppercase; color: var(--f-ink-soft); }
.c-form .f-act__beam { position: absolute; left: 0; right: 0; top: -12%; height: 56px; z-index: 3; pointer-events: none; opacity: 0; background: linear-gradient(180deg, rgba(27, 43, 168, 0) 0%, rgba(27, 43, 168, .16) 55%, rgba(246, 65, 143, .46) 100%); }
.c-form .f-scan.is-scanning .f-act__beam { opacity: 1; animation: form-beam .9s linear 1; }
.c-form .f-scan.is-scanning [data-action="scan"] { background: var(--f-ink); color: var(--f-sheet-2); }
@keyframes form-beam {
  0% { top: -12%; }
  100% { top: 103%; }
}
.c-form .f-ledger { padding: clamp(20px, 2.4cqw, 34px); background: rgba(238, 246, 240, .78); border: 1px solid var(--f-line); border-radius: 3px; }
.c-form .f-ledger__head { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 18px; margin-bottom: 14px; }
.c-form .f-ledger__title { margin: 0; font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(23px, 2.35cqw, 34px); line-height: 1.15; letter-spacing: -.015em; }
.c-form .f-stampcount { display: inline-flex; align-items: baseline; gap: 8px; padding: 6px 11px; border-radius: 3px; background: var(--f-pink); color: var(--f-pink-dark); box-shadow: 2px 2px 0 rgba(22, 33, 58, .8); transform: rotate(-1.6deg); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .04em; text-transform: uppercase; line-height: 1.3; white-space: nowrap; }
.c-form .f-stampcount b { font-family: 'Literata Variable', Georgia, serif; font-size: 22px; font-weight: 800; line-height: 1; }
.c-form .f-tabs { display: flex; flex-wrap: wrap; gap: 6px; margin-bottom: clamp(14px, 1.8cqw, 20px); }
.c-form .f-tab { display: inline-flex; align-items: center; gap: .5em; margin: 0; padding: 8px 11px; border: 1px solid var(--f-ultra); border-radius: 2px; background: transparent; color: var(--f-ultra-deep); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .04em; text-transform: uppercase; line-height: 1; transition: background-color .15s ease, color .15s ease; }
.c-form .f-tab:hover { background: rgba(27, 43, 168, .09); }
.c-form .f-tab[aria-pressed="true"] { background: var(--f-ultra); color: var(--f-sheet-2); }
.c-form .f-tab__n { font-weight: 500; opacity: .72; }
.c-form .f-ledger__list { margin: 0; padding: 0; list-style: none; border-top: 2px solid var(--f-ultra); }
.c-form .f-ledger__row { display: grid; grid-template-columns: 2.2em minmax(0, 1fr) auto; gap: .35em clamp(10px, 1.2cqw, 16px); align-items: start; padding: clamp(10px, 1.25cqw, 15px) 0; border-bottom: 1px solid var(--f-line); transition: opacity .2s ease; }
.c-form .f-ledger__no { padding-top: 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; color: var(--f-ultra); }
.c-form .f-ledger__main { display: flex; flex-direction: column; align-items: flex-start; gap: 4px; min-width: 0; }
.c-form .f-cat { display: inline-block; padding: 3px 6px; border: 1px solid rgba(27, 43, 168, .45); border-radius: 2px; background: rgba(27, 43, 168, .06); color: var(--f-ultra-deep); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .04em; line-height: 1.3; text-transform: uppercase; white-space: nowrap; }
.c-form .f-ledger__val { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(13px, 1.12cqw, 15.5px); font-weight: 600; line-height: 1.4; color: var(--f-ink); overflow-wrap: anywhere; }
.c-form .f-ledger__coord { display: flex; flex-direction: column; align-items: flex-end; gap: 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; color: var(--f-ultra-deep); white-space: nowrap; }
.c-form .f-ledger__total { margin: 14px 0 0; padding: 11px 13px; border: 1px solid var(--f-line); background: var(--f-sheet); font-size: 14px; line-height: 1.5; color: var(--f-ink); }
.c-form .f-ledger__actions { display: flex; flex-wrap: wrap; align-items: center; gap: 14px 18px; margin-top: clamp(16px, 2cqw, 24px); }
.c-form .f-ledger__next { flex: 1 1 190px; min-width: 0; margin: 0; font-size: 14px; line-height: 1.5; color: var(--f-ink-soft); }
.c-form [data-scan-root].filter-phone .ent:not(.ent-phone),
.c-form [data-scan-root].filter-email .ent:not(.ent-email),
.c-form [data-scan-root].filter-inn .ent:not(.ent-inn) { opacity: .18; }
.c-form [data-scan-root].filter-phone [data-cat]:not(.ent-phone):not([data-cat="phone"]),
.c-form [data-scan-root].filter-email [data-cat]:not(.ent-email):not([data-cat="email"]),
.c-form [data-scan-root].filter-inn [data-cat]:not(.ent-inn):not([data-cat="inn"]) { opacity: .28; }

/* ---------- Журнал допуска ---------- */
.c-form .f-sessions { padding-top: clamp(24px, 3.4cqw, 52px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-form .f-sess__head { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 18px 32px; margin-bottom: clamp(22px, 3cqw, 40px); }
.c-form .f-sess__title { margin: 0; font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(36px, 5.4cqw, 80px); line-height: 1; letter-spacing: -.03em; }
.c-form .f-sess__sub { margin: 14px 0 0; max-width: 54ch; font-size: clamp(15px, 1.4cqw, 18px); line-height: 1.6; color: var(--f-ink-soft); }
.c-form .f-count { flex: 0 0 auto; display: flex; align-items: center; gap: 12px; padding: 10px 15px; background: var(--f-sheet); border: 1px solid rgba(27, 43, 168, .45); border-radius: 3px; box-shadow: 4px 4px 0 rgba(27, 43, 168, .15); }
.c-form .f-count__n { font-family: 'Literata Variable', Georgia, serif; font-weight: 800; font-size: clamp(38px, 4.2cqw, 62px); line-height: .85; color: var(--f-ultra); }
.c-form .f-count__l { max-width: 12ch; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; line-height: 1.45; letter-spacing: .06em; text-transform: uppercase; color: var(--f-ultra-deep); }
.c-form .f-current { padding: clamp(18px, 2.2cqw, 30px); background: var(--f-ultra); color: var(--f-sheet-2); border-radius: 3px; box-shadow: 6px 6px 0 var(--f-ink); }
.c-form .f-current__top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 18px; }
.c-form .f-chipnow { display: inline-block; padding: 6px 10px; border-radius: 3px; background: var(--f-pink); color: var(--f-pink-dark); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .05em; line-height: 1.3; text-transform: uppercase; }
.c-form .f-current__reg { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .06em; text-transform: uppercase; color: rgba(247, 251, 248, .82); }
.c-form .f-current__device { margin: 12px 0 0; font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(26px, 3cqw, 44px); line-height: 1.1; letter-spacing: -.018em; }
.c-form .f-current__note { margin: 12px 0 0; font-size: 13.5px; line-height: 1.55; color: rgba(247, 251, 248, .84); }
.c-form .f-facts { display: grid; grid-template-columns: repeat(auto-fit, minmax(128px, 1fr)); gap: 10px clamp(14px, 2cqw, 28px); margin: clamp(14px, 1.8cqw, 22px) 0 0; padding: 0; }
.c-form .f-facts__i { padding-top: 9px; border-top: 1px solid var(--f-line-ink); min-width: 0; }
.c-form .f-facts dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .06em; text-transform: uppercase; line-height: 1.4; color: var(--f-ultra-deep); }
.c-form .f-facts dd { margin: 4px 0 0; font-size: 15px; font-weight: 500; line-height: 1.4; color: var(--f-ink); overflow-wrap: anywhere; }
.c-form .f-current .f-facts__i { border-top-color: rgba(247, 251, 248, .34); }
.c-form .f-current .f-facts dt { color: rgba(247, 251, 248, .78); }
.c-form .f-current .f-facts dd { color: var(--f-sheet-2); }
.c-form .f-journal__head { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px 22px; margin: clamp(26px, 3.2cqw, 46px) 0 8px; }
.c-form .f-journal__title { margin: 0; font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(22px, 2.4cqw, 34px); line-height: 1.15; letter-spacing: -.015em; }
.c-form .f-journal__list { border-top: 2px solid var(--f-ultra); }
.c-form .f-record { padding: clamp(14px, 1.8cqw, 22px) 0; border-bottom: 1px solid var(--f-line); transition: opacity .25s ease; }
.c-form .f-record__top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 18px; }
.c-form .f-record__id { display: flex; flex-wrap: wrap; align-items: baseline; gap: 6px 12px; min-width: 0; }
.c-form .f-record__no { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; font-weight: 700; color: var(--f-ultra); }
.c-form .f-record__k { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .06em; text-transform: uppercase; color: var(--f-ink-soft); }
.c-form .f-record__name { flex: 1 1 100%; margin: 0; font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(22px, 2.25cqw, 32px); line-height: 1.15; letter-spacing: -.015em; }
.c-form .f-record.is-revoked { opacity: .32; }
.c-form .f-record.is-revoked .f-btn { pointer-events: none; }
.c-form .f-sess__feedback { margin-top: 16px; padding: 11px 14px; border: 1px solid var(--f-line); border-left: 4px solid var(--f-pink); background: var(--f-sheet); font-size: 14px; line-height: 1.45; color: var(--f-ink); }
.c-form .f-sess__feedback:empty { display: none; }
.c-form .f-empty { display: none; margin: 14px 0 0; padding: 15px 17px; border: 1px dashed var(--f-ultra); background: rgba(238, 246, 240, .6); font-size: 15px; line-height: 1.5; color: var(--f-ink); }
.c-form [data-sessions-root]:not(:has([data-session-row])) .f-empty { display: block; }
.c-form [data-sessions-root]:not(:has([data-session-row])) [data-action="revoke-others"] { display: none; }

/* ---------- Реестр API ---------- */
.c-form .f-api { padding-top: clamp(24px, 3.4cqw, 52px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-form .f-api__head { max-width: 68ch; margin-bottom: clamp(20px, 2.8cqw, 36px); }
.c-form .f-api__title { margin: 0; font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(34px, 4.9cqw, 72px); line-height: 1.02; letter-spacing: -.03em; }
.c-form .f-api__sub { margin: 14px 0 0; font-size: clamp(15px, 1.4cqw, 18px); line-height: 1.62; color: var(--f-ink-soft); }
.c-form .f-reg__group { margin-top: clamp(22px, 2.8cqw, 38px); }
.c-form .f-reg__grouphead { display: grid; grid-template-columns: auto minmax(0, 1fr) auto; gap: 4px 16px; align-items: baseline; padding: 10px 0; border-top: 2px solid var(--f-ultra); border-bottom: 2px solid var(--f-ultra); }
.c-form .f-reg__gno { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .07em; text-transform: uppercase; color: var(--f-ultra-deep); white-space: nowrap; }
.c-form .f-reg__gtitle { margin: 0; font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(22px, 2.3cqw, 32px); line-height: 1.15; letter-spacing: -.015em; }
.c-form .f-reg__gcount { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .03em; color: var(--f-ink-soft); white-space: nowrap; }
.c-form .f-reg__gnote { grid-column: 1 / -1; margin: 2px 0 0; max-width: 76ch; font-size: 14px; line-height: 1.55; color: var(--f-ink-soft); }
.c-form .f-reg__route { padding: clamp(12px, 1.55cqw, 18px) 0; border-bottom: 1px solid var(--f-line); }
.c-form .f-reg__top { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 10px; }
.c-form .f-reg__no { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; color: var(--f-ultra); }
.c-form .f-m { display: inline-block; padding: 3px 7px; border: 1px solid transparent; border-radius: 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .06em; line-height: 1.3; text-transform: uppercase; white-space: nowrap; }
.c-form .f-m--get { border-color: var(--f-ultra); color: var(--f-ultra-deep); background: rgba(27, 43, 168, .06); }
.c-form .f-m--post { background: var(--f-ultra); color: var(--f-sheet-2); }
.c-form .f-m--delete { background: var(--f-pink); color: var(--f-pink-dark); }
.c-form .f-m--html { border-color: var(--f-ink); color: var(--f-ink); }
.c-form .f-m--cqrs { background: var(--f-pink-dark); color: var(--f-sheet-2); }
.c-form .f-copy { margin: 0; padding: 2px 0; border: 0; border-bottom: 1px dashed rgba(27, 43, 168, .55); background: transparent; color: var(--f-ink); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(13px, 1.2cqw, 15.5px); font-weight: 700; line-height: 1.45; text-align: left; overflow-wrap: anywhere; transition: color .15s ease, border-color .15s ease; }
.c-form .f-copy:hover { color: var(--f-ultra); border-bottom-color: var(--f-ultra); }
.c-form .f-reg__title { margin: 5px 0 0; font-size: clamp(15.5px, 1.42cqw, 18px); font-weight: 700; line-height: 1.38; color: var(--f-ink); flex: 1 1 100%; }
.c-form .f-reg__meta { margin: 8px 0 0; display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: 7px 18px; }
.c-form .f-reg__cell { min-width: 0; }
.c-form .f-reg__meta dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .06em; text-transform: uppercase; line-height: 1.4; color: var(--f-ultra-deep); }
.c-form .f-reg__meta dd { margin: 2px 0 0; font-size: 14px; line-height: 1.45; color: var(--f-ink); overflow-wrap: anywhere; }
.c-form .f-reg__note { margin: 8px 0 0; max-width: 80ch; font-size: 13.5px; line-height: 1.55; color: var(--f-ink-soft); }
.c-form .f-reg__tag { display: inline-block; margin-top: 8px; padding: 3px 7px; border-radius: 2px; background: var(--f-pink); color: var(--f-pink-dark); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .03em; line-height: 1.35; }
.c-form .f-reg__group--pipe .f-reg__grouphead { padding-inline: 12px; background: var(--f-pink); border-color: var(--f-pink-dark); color: var(--f-pink-dark); border-radius: 3px 3px 0 0; }
.c-form .f-reg__group--pipe .f-reg__gno,
.c-form .f-reg__group--pipe .f-reg__gcount,
.c-form .f-reg__group--pipe .f-reg__gnote { color: var(--f-pink-dark); }
.c-form .f-reg__group--pipe .f-reg__route { padding-inline: 12px; background: rgba(246, 65, 143, .07); border-bottom-color: rgba(26, 16, 32, .24); }
.c-form .f-reg__group--pipe .f-reg__no,
.c-form .f-reg__group--pipe .f-copy { color: var(--f-pink-dark); }
.c-form .f-reg__group--pipe .f-copy { border-bottom-color: rgba(26, 16, 32, .5); }

/* ---------- Адаптация Бланка ---------- */
@container (max-width: 980px) {
  .c-form .f-login { grid-template-columns: 1fr; align-items: start; gap: 32px; }
  .c-form .f-login__stack { max-width: 640px; }
  .c-form .f-scan__body { grid-template-columns: 1fr; }
  .c-form .f-act { max-width: 680px; }
}
@container (max-width: 760px) {
  .c-form .f-order__grid { grid-template-columns: 1fr; }
  .c-form .f-order__item { padding: 14px 0 16px; }
  .c-form .f-order__item + .f-order__item { padding-left: 0; border-left: 0; border-top: 1px solid var(--f-line); }
  .c-form .f-stamps { flex: 1 1 100%; max-width: 100%; flex-direction: row; flex-wrap: wrap; gap: 18px 22px; padding: 6px 0 0; }
  .c-form .f-stamp--b { transform: rotate(2.5deg); }
  .c-form .f-sess__head { align-items: flex-start; }
}
@container (max-width: 480px) {
  .c-form .f-nav { gap: 3px 2px; }
  .c-form .f-nav__item { padding: 8px 10px; }
  .c-form .f-fields { grid-template-columns: 1fr; }
  .c-form .f-fieldcell:nth-child(even) { padding-left: 0; border-left: 0; }
  .c-form .f-hero__title { font-size: clamp(42px, 12.4cqw, 62px); }
  .c-form .f-stamp { font-size: clamp(15px, 4.4cqw, 20px); }
  .c-form .f-login__title { font-size: clamp(32px, 9.4cqw, 46px); }
  .c-form .f-scan__title { font-size: clamp(30px, 8.6cqw, 42px); }
  .c-form .f-api__title { font-size: clamp(30px, 8.6cqw, 44px); }
  .c-form .f-sess__title { font-size: clamp(32px, 9.4cqw, 48px); }
  .c-form .f-ledger { padding: 16px 14px; }
  .c-form .f-ledger__row { grid-template-columns: 1.9em minmax(0, 1fr); }
  .c-form .f-ledger__coord { grid-column: 2; flex-direction: row; align-items: baseline; justify-content: flex-start; gap: 12px; }
  .c-form .f-reg__grouphead { grid-template-columns: 1fr; gap: 3px; }
  .c-form .f-reg__gcount { white-space: normal; }
  .c-form .f-record__top .f-btn { align-self: flex-start; }
}
`;

  /* ============================================================
   * T5 · СЛЕПОЕ ПЯТНО / BLIND SPOT
   * Клинический белый, почти чёрный, электрический синий и капля кораллового.
   * Unbounded — оптотипы-заголовки, Onest — интерфейс, JetBrains Mono — шкалы.
   * ============================================================ */

  var CSS_BLINDSPOT = `
/* ---------- T5 · Слепое пятно: основа ---------- */
.c-blindspot {
  --b-bg: #f5f7fb;
  --b-white: #ffffff;
  --b-ink: #0a0e14;
  --b-mute: #55657a;
  --b-line: #d5deea;
  --b-blue: #1c3dff;
  --b-blue-deep: #1029c9;
  --b-blue-soft: #edf1ff;
  --b-coral: #ff5a45;
  --b-coral-soft: #ffe6e1;
  background: var(--b-bg);
  color: var(--b-ink);
}
.c-blindspot .b-root {
  position: relative;
  overflow: hidden;
  background: var(--b-bg);
  color: var(--b-ink);
  font-family: 'Onest Variable', 'Arial', sans-serif;
  font-size: 16px;
  line-height: 1.5;
  -webkit-font-smoothing: antialiased;
}
.c-blindspot .b-root button { font-family: inherit; cursor: pointer; -webkit-appearance: none; appearance: none; }
.c-blindspot .b-root :focus-visible { outline: 3px solid var(--b-blue); outline-offset: 3px; }
.c-blindspot .b-root ::selection { background: var(--b-blue); color: #fff; }
.c-blindspot .b-wrap { width: 100%; padding-inline: clamp(20px, 4.4cqw, 64px); }
.c-blindspot .b-honest { margin: clamp(16px, 2.2cqw, 26px) 0 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.65; letter-spacing: .01em; color: var(--b-mute); }

/* ---------- Шапка ---------- */
.c-blindspot .b-top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px 24px; padding: clamp(16px, 2.2cqw, 28px) clamp(20px, 4.4cqw, 64px) 12px; }
.c-blindspot .b-brand { display: inline-flex; align-items: center; gap: .55em; margin: 0; padding: 0; border: 0; background: none; color: var(--b-ink); font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(16px, 1.8cqw, 24px); letter-spacing: -.02em; line-height: 1; }
.c-blindspot .b-brand__mark { flex: 0 0 auto; width: 1.5em; height: 1.5em; border-radius: 50%; background: radial-gradient(circle, var(--b-white) 0 20%, var(--b-blue) 23% 100%); box-shadow: 0 0 0 .2em var(--b-blue-soft); }
.c-blindspot .b-top__meta { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .12em; text-transform: uppercase; color: var(--b-mute); white-space: nowrap; }
.c-blindspot .b-nav { display: flex; flex-wrap: wrap; gap: 6px; margin: 0 clamp(20px, 4.4cqw, 64px); padding-bottom: 12px; border-bottom: 1px solid var(--b-line); }
.c-blindspot .b-nav__item { margin: 0; padding: 8px 15px; border: 1px solid transparent; border-radius: 999px; background: transparent; color: var(--b-mute); font-family: 'Onest Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(13px, 1.14cqw, 15px); line-height: 1.2; transition: color .16s ease, background-color .16s ease, border-color .16s ease; }
.c-blindspot .b-nav__item:hover { color: var(--b-ink); background: #e9eef6; }
.c-blindspot .b-nav__item.is-on,
.c-blindspot .b-nav__item[aria-current="page"] { background: var(--b-ink); color: #fff; font-weight: 600; }

.c-blindspot .b-kicker { margin: 0 0 12px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .11em; text-transform: uppercase; line-height: 1.5; color: var(--b-blue-deep); }
.c-blindspot .b-kicker::before { content: ""; display: inline-block; width: .58em; height: .58em; margin-right: .55em; border-radius: 50%; background: var(--b-coral); vertical-align: .02em; }

/* ---------- Кнопки ---------- */
.c-blindspot .b-btn { display: inline-flex; align-items: center; justify-content: center; gap: 8px; margin: 0; padding: 13px 24px; min-height: 50px; border: 1px solid transparent; border-radius: 999px; font-family: 'Onest Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(15px, 1.3cqw, 17px); line-height: 1.2; text-align: center; transition: background-color .17s ease, color .17s ease, border-color .17s ease, box-shadow .17s ease, transform .17s ease; }
.c-blindspot .b-btn--blue { background: var(--b-blue); border-color: var(--b-blue); color: #fff; box-shadow: 0 16px 32px -18px rgba(28, 61, 255, .8); }
.c-blindspot .b-btn--blue:hover { background: var(--b-blue-deep); border-color: var(--b-blue-deep); transform: translateY(-1px); }
.c-blindspot .b-btn--ghost { background: transparent; border-color: #b8c4d6; color: var(--b-ink); }
.c-blindspot .b-btn--ghost:hover { background: var(--b-white); border-color: var(--b-ink); }
.c-blindspot .b-btn--dark { background: var(--b-ink); border-color: var(--b-ink); color: #fff; }
.c-blindspot .b-btn--dark:hover { background: var(--b-blue); border-color: var(--b-blue); }
.c-blindspot .b-btn--sm { min-height: 38px; padding: 8px 15px; font-size: 14px; }

/* ---------- Обложка и таблица ---------- */
.c-blindspot .b-hero { display: grid; grid-template-columns: minmax(0, .86fr) minmax(0, 1.14fr); gap: clamp(24px, 4cqw, 64px); align-items: center; padding-top: clamp(26px, 3.8cqw, 56px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-blindspot .b-hero__title { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(29px, 3.55cqw, 52px); line-height: 1.14; letter-spacing: -.03em; text-wrap: balance; }
.c-blindspot .b-hero__accent { color: var(--b-blue); }
.c-blindspot .b-hero__say { margin: clamp(16px, 2cqw, 26px) 0 0; max-width: 42ch; font-size: clamp(16px, 1.42cqw, 19px); line-height: 1.64; color: var(--b-mute); }
.c-blindspot .b-hero__say strong { color: var(--b-ink); font-weight: 600; }
.c-blindspot .b-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 12px; margin-top: clamp(20px, 2.4cqw, 32px); }
.c-blindspot .b-hero__micro { margin: 16px 0 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.65; letter-spacing: .02em; color: var(--b-mute); }
.c-blindspot .b-chart { position: relative; overflow: hidden; padding: clamp(18px, 2.6cqw, 38px); background: var(--b-white); border: 1px solid var(--b-line); border-radius: 28px; box-shadow: 0 34px 70px -48px rgba(10, 14, 20, .38); }
.c-blindspot .b-chart__top { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 16px; padding-bottom: 14px; margin-bottom: clamp(14px, 1.8cqw, 22px); border-bottom: 1px solid var(--b-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .09em; text-transform: uppercase; line-height: 1.45; color: var(--b-mute); }
.c-blindspot .b-chart__top span:first-child::before { content: ""; display: inline-block; width: .58em; height: .58em; margin-right: .55em; border-radius: 50%; background: var(--b-coral); }
.c-blindspot .b-chart__row { display: flex; align-items: baseline; justify-content: space-between; gap: 14px; }
.c-blindspot .b-chart__row + .b-chart__row { margin-top: clamp(10px, 1.5cqw, 20px); }
.c-blindspot .b-chart__opt { font-family: 'Unbounded Variable', 'Arial', sans-serif; line-height: 1.04; letter-spacing: -.02em; color: var(--b-ink); }
.c-blindspot .b-chart__opt .b-lt { display: inline-block; }
.c-blindspot .b-chart__opt .b-lt--space { width: .3em; }
.c-blindspot .b-chart__opt--1 { font-weight: 700; font-size: clamp(34px, 5.9cqw, 82px); }
.c-blindspot .b-chart__opt--1 .b-lt:nth-child(4) { opacity: .6; }
.c-blindspot .b-chart__opt--1 .b-lt:nth-child(5) { opacity: .36; }
.c-blindspot .b-chart__opt--1 .b-lt:nth-child(6) { opacity: .16; animation: blindspot-fade 7s ease-in-out infinite alternate; }
.c-blindspot .b-chart__opt--2 { font-weight: 600; font-size: clamp(22px, 3.9cqw, 52px); color: #25344b; }
.c-blindspot .b-chart__opt--2 .b-lt:nth-child(7) { opacity: .44; }
.c-blindspot .b-chart__opt--2 .b-lt:nth-child(8) { opacity: .18; animation: blindspot-fade 7s ease-in-out infinite alternate; animation-delay: 1.2s; }
.c-blindspot .b-chart__opt--3 { font-weight: 600; font-size: clamp(15px, 2.15cqw, 29px); color: var(--b-blue); }
.c-blindspot .b-chart__opt--4 { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-weight: 600; font-size: 12px; letter-spacing: .12em; color: var(--b-mute); }
@keyframes blindspot-fade {
  from { opacity: .12; }
  to { opacity: .5; }
}
.c-blindspot .b-chart__val { flex: 0 0 auto; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; line-height: 1.4; color: var(--b-mute); }
.c-blindspot .b-chart__foot { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px 16px; margin-top: clamp(16px, 2cqw, 26px); padding-top: 12px; border-top: 1px solid var(--b-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.5; letter-spacing: .02em; color: var(--b-mute); }
.c-blindspot .b-chart__legend { display: inline-flex; align-items: center; gap: 8px; }
.c-blindspot .b-chart__legend::before { content: ""; width: 9px; height: 9px; border-radius: 50%; background: var(--b-coral); }

/* ---------- Видно / не видно ---------- */
.c-blindspot .b-visible { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: clamp(14px, 2cqw, 26px); padding-bottom: clamp(32px, 4.2cqw, 64px); }
.c-blindspot .b-vis { padding: clamp(20px, 2.6cqw, 40px); border-radius: 26px; border: 1px solid var(--b-line); background: var(--b-white); }
.c-blindspot .b-vis--dark { background: var(--b-ink); border-color: var(--b-ink); color: #fff; }
.c-blindspot .b-vis__label { display: inline-flex; align-items: center; gap: 8px; margin: 0 0 14px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .11em; text-transform: uppercase; line-height: 1.4; color: var(--b-blue-deep); }
.c-blindspot .b-vis--dark .b-vis__label { color: #ff9d8f; }
.c-blindspot .b-vis__label::before { content: ""; width: 8px; height: 8px; border-radius: 50%; background: var(--b-blue); }
.c-blindspot .b-vis--dark .b-vis__label::before { background: var(--b-coral); }
.c-blindspot .b-vis__word { margin: 0 0 14px; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(28px, 3.6cqw, 52px); line-height: 1.04; letter-spacing: -.035em; color: var(--b-ink); }
.c-blindspot .b-vis--dark .b-vis__word { color: #fff; }
.c-blindspot .b-vis__list { margin: 0; padding: 0; list-style: none; border-top: 1px solid var(--b-line); }
.c-blindspot .b-vis--dark .b-vis__list { border-top-color: rgba(255, 255, 255, .2); }
.c-blindspot .b-vis__item { display: flex; justify-content: space-between; gap: 12px 18px; padding: 10px 0; border-bottom: 1px solid var(--b-line); font-size: clamp(15px, 1.32cqw, 18px); line-height: 1.45; }
.c-blindspot .b-vis--dark .b-vis__item { border-bottom-color: rgba(255, 255, 255, .14); color: rgba(255, 255, 255, .9); }
.c-blindspot .b-vis__n { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; font-weight: 600; color: var(--b-blue-deep); white-space: nowrap; }
.c-blindspot .b-vis--dark .b-vis__n { color: #ff9d8f; }
.c-blindspot .b-vis__note { margin: 12px 0 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.6; color: var(--b-mute); }
.c-blindspot .b-vis--dark .b-vis__note { color: rgba(255, 255, 255, .6); }

/* ---------- Подвал ---------- */
.c-blindspot .b-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 24px; padding: 18px clamp(20px, 4.4cqw, 64px) 28px; border-top: 1px solid var(--b-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.6; letter-spacing: .03em; color: var(--b-mute); }

/* ---------- Вход: кабинет проверки ---------- */
.c-blindspot .b-login { padding-top: clamp(24px, 3.4cqw, 52px); padding-bottom: clamp(32px, 4.2cqw, 62px); }
.c-blindspot .b-login__card { display: grid; grid-template-columns: minmax(0, .82fr) minmax(0, 1.18fr); overflow: hidden; background: var(--b-white); border: 1px solid var(--b-line); border-radius: 28px; box-shadow: 0 36px 74px -48px rgba(10, 14, 20, .4); }
.c-blindspot .b-login__visual { position: relative; display: flex; flex-direction: column; justify-content: space-between; gap: 26px; overflow: hidden; padding: clamp(22px, 2.8cqw, 44px); background: radial-gradient(120% 100% at 18% 0%, #1c2742 0%, #0a0e14 70%); color: #fff; }
.c-blindspot .b-login__glow { position: absolute; right: -70px; top: -70px; width: 240px; height: 240px; border-radius: 50%; background: radial-gradient(circle, rgba(28, 61, 255, .55), transparent 68%); pointer-events: none; }
.c-blindspot .b-login__vtop { position: relative; z-index: 1; display: flex; justify-content: space-between; gap: 12px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .11em; text-transform: uppercase; color: rgba(255, 255, 255, .62); }
.c-blindspot .b-login__vtop span::before { content: ""; display: inline-block; width: .55em; height: .55em; margin-right: .5em; border-radius: 50%; background: var(--b-coral); }
.c-blindspot .b-vchart { position: relative; z-index: 1; display: flex; flex-direction: column; gap: clamp(10px, 1.4cqw, 18px); }
.c-blindspot .b-vchart__row { font-family: 'Unbounded Variable', 'Arial', sans-serif; line-height: 1.04; letter-spacing: -.03em; }
.c-blindspot .b-vchart__row .b-lt { display: inline-block; }
.c-blindspot .b-vchart__row .b-lt--space { width: .3em; }
.c-blindspot .b-vchart__row--1 { font-weight: 700; font-size: clamp(34px, 4.6cqw, 66px); color: #fff; }
.c-blindspot .b-vchart__row--1 .b-lt:nth-child(4) { opacity: .24; animation: blindspot-fade 7s ease-in-out infinite alternate; }
.c-blindspot .b-vchart__row--2 { font-weight: 600; font-size: clamp(19px, 2.5cqw, 36px); color: #9db1ff; }
.c-blindspot .b-vchart__row--3 { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-weight: 500; font-size: 12px; letter-spacing: .13em; text-transform: uppercase; color: rgba(255, 255, 255, .6); }
.c-blindspot .b-vchart__note { position: relative; z-index: 1; margin: 0; font-family: 'Onest Variable', 'Arial', sans-serif; font-size: clamp(15px, 1.35cqw, 18px); line-height: 1.55; color: rgba(255, 255, 255, .86); }
.c-blindspot .b-login__panel { padding: clamp(24px, 3.4cqw, 54px); }
.c-blindspot .b-login__title { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(24px, 2.75cqw, 40px); line-height: 1.12; letter-spacing: -.03em; }
.c-blindspot .b-login__say { margin: 12px 0 clamp(18px, 2.2cqw, 28px); max-width: 46ch; font-size: clamp(15px, 1.32cqw, 17px); line-height: 1.6; color: var(--b-mute); }
.c-blindspot .b-field { display: block; margin-bottom: 16px; }
.c-blindspot .b-field--pass { position: relative; }
.c-blindspot .b-field__cap { display: block; margin-bottom: 6px; font-family: 'Onest Variable', 'Arial', sans-serif; font-size: 14px; font-weight: 600; line-height: 1.4; color: var(--b-ink); }
.c-blindspot .b-field input { display: block; width: 100%; margin: 0; padding: 13px 14px; border: 1.5px solid #c3cfe0; border-radius: 13px; background: #fbfcfe; color: var(--b-ink); font-family: 'Onest Variable', 'Arial', sans-serif; font-size: 17px; font-weight: 500; line-height: 1.35; transition: border-color .15s ease, background-color .15s ease; }
.c-blindspot .b-field input::placeholder { color: #7b8a9e; opacity: 1; }
.c-blindspot .b-field input:focus { outline: 3px solid var(--b-blue); outline-offset: 2px; border-color: var(--b-blue); background: var(--b-white); }
.c-blindspot .b-field--pass input { padding-right: 100px; }
.c-blindspot .b-reveal { position: absolute; right: 6px; bottom: 6px; margin: 0; padding: 8px 9px; border: 0; border-radius: 9px; background: transparent; color: var(--b-blue-deep); font-family: 'Onest Variable', 'Arial', sans-serif; font-size: 13px; font-weight: 600; line-height: 1.3; }
.c-blindspot .b-reveal:hover { background: var(--b-blue-soft); }
.c-blindspot .b-feedback { margin: 0 0 14px; padding: 10px 13px; border-left: 3px solid var(--b-blue); border-radius: 8px; background: var(--b-blue-soft); color: #14206d; font-size: 14px; line-height: 1.45; }
.c-blindspot .b-feedback:empty { display: none; }
.c-blindspot .b-form.has-error .b-feedback,
.c-blindspot .b-feedback.has-error { border-left-color: var(--b-coral); background: #fff0ed; color: #5e1a11; }
.c-blindspot .b-form.is-success .b-feedback,
.c-blindspot .b-feedback.is-success { border-left-color: var(--b-blue); background: var(--b-blue-soft); color: #14206d; }
.c-blindspot .b-form.has-error input { border-color: var(--b-coral); background: #fff7f5; }
.c-blindspot .b-submit { width: 100%; min-height: 52px; }
.c-blindspot .b-form.is-loading .b-submit { cursor: progress; animation: blindspot-wait .7s ease-in-out infinite alternate; }
@keyframes blindspot-wait {
  from { opacity: .66; }
  to { opacity: 1; }
}
.c-blindspot .b-login__hint { margin: 14px 0 0; padding-top: 13px; border-top: 1px solid var(--b-line); font-size: 13.5px; line-height: 1.55; color: var(--b-mute); }
.c-blindspot .b-login__tech { margin: 7px 0 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.65; color: var(--b-mute); overflow-wrap: anywhere; }

/* ---------- Проверочная таблица и протокол ---------- */
.c-blindspot .b-scan { padding-top: clamp(24px, 3.4cqw, 52px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-blindspot .b-scan__head { max-width: 66ch; margin-bottom: clamp(20px, 2.8cqw, 38px); }
.c-blindspot .b-scan__title { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(28px, 4.3cqw, 62px); line-height: 1.08; letter-spacing: -.032em; }
.c-blindspot .b-scan__sub { margin: 14px 0 0; font-size: clamp(15px, 1.4cqw, 18px); line-height: 1.62; color: var(--b-mute); }
.c-blindspot .b-scan__body { display: grid; grid-template-columns: minmax(0, 1.06fr) minmax(0, .94fr); gap: clamp(22px, 3.4cqw, 52px); align-items: start; }
.c-blindspot .b-sheet { position: relative; overflow: hidden; padding: clamp(20px, 2.8cqw, 42px); background: var(--b-white); border: 1px solid var(--b-line); border-radius: 24px; box-shadow: 0 32px 64px -48px rgba(10, 14, 20, .35); }
.c-blindspot .b-sheet__meta { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 18px; padding-bottom: 12px; margin-bottom: clamp(14px, 1.8cqw, 24px); border-bottom: 1px solid var(--b-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .08em; text-transform: uppercase; line-height: 1.45; color: var(--b-mute); }
.c-blindspot .b-sheet__title { margin: 0 0 6px; font-family: 'Onest Variable', 'Arial', sans-serif; font-weight: 700; font-size: clamp(24px, 2.5cqw, 36px); line-height: 1.15; letter-spacing: -.02em; }
.c-blindspot .b-sheet__sub { margin: 0 0 clamp(16px, 2cqw, 26px); font-size: 13.5px; line-height: 1.5; color: var(--b-mute); }
.c-blindspot .b-sheet__row { display: grid; grid-template-columns: 2.2em minmax(0, 1fr); gap: .35em; }
.c-blindspot .b-sheet__row + .b-sheet__row { margin-top: .3em; }
.c-blindspot .b-sheet__no { padding-top: .46em; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: var(--b-blue-deep); }
.c-blindspot .b-sheet__line { margin: 0; font-size: clamp(16px, 1.5cqw, 21px); line-height: 1.7; color: var(--b-ink); }
.c-blindspot .b-sheet .ent { display: inline-block; max-width: 100%; white-space: nowrap; padding: .01em .16em; margin-inline: .02em; border-radius: 6px; background: linear-gradient(90deg, rgba(255, 90, 69, .32) 0%, rgba(255, 90, 69, .2) 48%, rgba(255, 90, 69, .02) 100%); color: var(--b-ink); font-weight: 600; -webkit-mask-image: linear-gradient(90deg, #000 0%, #000 56%, rgba(0, 0, 0, .34) 100%); mask-image: linear-gradient(90deg, #000 0%, #000 56%, rgba(0, 0, 0, .34) 100%); transition: opacity .2s ease; }
.c-blindspot .b-sheet__foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 18px; margin-top: clamp(16px, 2cqw, 26px); padding-top: 12px; border-top: 1px solid var(--b-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.5; letter-spacing: .02em; color: var(--b-mute); }
.c-blindspot .b-beam { position: absolute; left: 0; right: 0; top: -12%; height: 58px; z-index: 3; pointer-events: none; opacity: 0; background: linear-gradient(180deg, rgba(28, 61, 255, 0) 0%, rgba(28, 61, 255, .12) 60%, rgba(28, 61, 255, .4) 100%); }
.c-blindspot .b-scan.is-scanning .b-beam { opacity: 1; animation: blindspot-beam .9s linear 1; }
.c-blindspot .b-scan.is-scanning [data-action="scan"] { background: var(--b-ink); border-color: var(--b-ink); }
@keyframes blindspot-beam {
  0% { top: -12%; }
  100% { top: 103%; }
}
.c-blindspot .b-log__head { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 10px 20px; margin-bottom: 12px; }
.c-blindspot .b-log__title { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(19px, 2.05cqw, 29px); line-height: 1.18; letter-spacing: -.02em; }
.c-blindspot .b-total { display: flex; align-items: baseline; gap: 9px; }
.c-blindspot .b-total__n { font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(40px, 4.4cqw, 64px); line-height: .82; color: var(--b-blue); letter-spacing: -.04em; }
.c-blindspot .b-total__l { max-width: 8ch; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; letter-spacing: .07em; text-transform: uppercase; color: var(--b-mute); }
.c-blindspot .b-pills { display: flex; flex-wrap: wrap; gap: 7px; margin-bottom: clamp(12px, 1.6cqw, 20px); }
.c-blindspot .b-pill { display: inline-flex; align-items: center; gap: .5em; margin: 0; padding: 8px 13px; border: 1px solid #c3cfe0; border-radius: 999px; background: transparent; color: var(--b-ink); font-family: 'Onest Variable', 'Arial', sans-serif; font-size: 13.5px; font-weight: 500; line-height: 1.15; transition: background-color .15s ease, color .15s ease, border-color .15s ease; }
.c-blindspot .b-pill:hover { border-color: var(--b-ink); background: var(--b-white); }
.c-blindspot .b-pill[aria-pressed="true"] { background: var(--b-ink); border-color: var(--b-ink); color: #fff; }
.c-blindspot .b-pill__n { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; opacity: .68; }
.c-blindspot .b-log__list { margin: 0; padding: 0; list-style: none; border-top: 1px solid var(--b-ink); }
.c-blindspot .b-find { display: grid; grid-template-columns: 2.1em minmax(0, 1fr) auto; gap: .35em clamp(10px, 1.2cqw, 16px); align-items: start; padding: clamp(11px, 1.35cqw, 16px) 0; border-bottom: 1px solid var(--b-line); transition: opacity .2s ease; }
.c-blindspot .b-find__no { padding-top: 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: var(--b-blue-deep); }
.c-blindspot .b-find__main { display: flex; flex-direction: column; align-items: flex-start; gap: 3px; min-width: 0; }
.c-blindspot .b-find__cat { display: inline-flex; align-items: center; gap: .5em; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .08em; text-transform: uppercase; line-height: 1.35; color: var(--b-mute); }
.c-blindspot .b-find__cat::before { content: ""; width: 7px; height: 7px; border-radius: 50%; background: var(--b-coral); }
.c-blindspot .b-find__val { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(13.5px, 1.14cqw, 16px); font-weight: 600; line-height: 1.4; color: var(--b-ink); overflow-wrap: anywhere; }
.c-blindspot .b-find__coord { display: flex; flex-direction: column; align-items: flex-end; gap: 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; color: var(--b-mute); white-space: nowrap; }
.c-blindspot .b-log__sum { margin: 14px 0 0; font-size: 14.5px; line-height: 1.55; color: var(--b-mute); }
.c-blindspot .b-log__actions { display: flex; flex-wrap: wrap; align-items: center; gap: 14px 18px; margin-top: clamp(18px, 2.2cqw, 28px); }
.c-blindspot .b-log__next { flex: 1 1 200px; min-width: 0; margin: 0; font-size: 14px; line-height: 1.55; color: var(--b-mute); }
.c-blindspot [data-scan-root].filter-phone .ent:not(.ent-phone),
.c-blindspot [data-scan-root].filter-email .ent:not(.ent-email),
.c-blindspot [data-scan-root].filter-inn .ent:not(.ent-inn) { opacity: .16; }
.c-blindspot [data-scan-root].filter-phone [data-cat]:not(.ent-phone):not([data-cat="phone"]),
.c-blindspot [data-scan-root].filter-email [data-cat]:not(.ent-email):not([data-cat="email"]),
.c-blindspot [data-scan-root].filter-inn [data-cat]:not(.ent-inn):not([data-cat="inn"]) { opacity: .26; }

/* ---------- Сессии: разреженная шкала ---------- */
.c-blindspot .b-sessions { padding-top: clamp(24px, 3.4cqw, 52px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-blindspot .b-sess__head { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 20px 32px; margin-bottom: clamp(24px, 3.2cqw, 46px); }
.c-blindspot .b-sess__title { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(36px, 5.8cqw, 84px); line-height: 1; letter-spacing: -.04em; }
.c-blindspot .b-sess__sub { margin: 14px 0 0; max-width: 54ch; font-size: clamp(15px, 1.4cqw, 18px); line-height: 1.62; color: var(--b-mute); }
.c-blindspot .b-count { flex: 0 0 auto; display: flex; flex-direction: column; align-items: flex-end; gap: 7px; }
.c-blindspot .b-count__n { font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(56px, 7.4cqw, 112px); line-height: .82; letter-spacing: -.05em; color: var(--b-blue); }
.c-blindspot .b-count__l { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .09em; text-transform: uppercase; line-height: 1.45; color: var(--b-mute); }
.c-blindspot .b-count__ruler { display: block; width: clamp(120px, 14cqw, 200px); height: 11px; border-bottom: 1.5px solid var(--b-ink); background: repeating-linear-gradient(90deg, var(--b-ink) 0 1.5px, transparent 1.5px 12px); }
.c-blindspot .b-current { padding: clamp(20px, 2.6cqw, 40px); background: var(--b-blue); color: #fff; border-radius: 24px; box-shadow: 0 30px 60px -34px rgba(28, 61, 255, .65); }
.c-blindspot .b-current__top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 18px; }
.c-blindspot .b-chipnow { display: inline-flex; align-items: center; gap: .5em; padding: 6px 11px; border-radius: 999px; background: var(--b-coral); color: #2a0b06; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .05em; line-height: 1.35; text-transform: uppercase; }
.c-blindspot .b-current__reg { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .08em; text-transform: uppercase; color: rgba(255, 255, 255, .78); }
.c-blindspot .b-current__device { margin: 12px 0 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(21px, 2.5cqw, 35px); line-height: 1.16; letter-spacing: -.03em; }
.c-blindspot .b-current__note { margin: 12px 0 0; font-size: 13.5px; line-height: 1.55; color: rgba(255, 255, 255, .82); }
.c-blindspot .b-facts { display: grid; grid-template-columns: repeat(auto-fit, minmax(130px, 1fr)); gap: 10px clamp(14px, 2cqw, 28px); margin: clamp(14px, 1.8cqw, 22px) 0 0; padding: 0; }
.c-blindspot .b-facts__i { padding-top: 9px; border-top: 1px solid var(--b-line); min-width: 0; }
.c-blindspot .b-facts dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .07em; text-transform: uppercase; line-height: 1.4; color: var(--b-mute); }
.c-blindspot .b-facts dd { margin: 4px 0 0; font-size: 15px; font-weight: 500; line-height: 1.4; color: var(--b-ink); overflow-wrap: anywhere; }
.c-blindspot .b-current .b-facts__i { border-top-color: rgba(255, 255, 255, .32); }
.c-blindspot .b-current .b-facts dt { color: rgba(255, 255, 255, .74); }
.c-blindspot .b-current .b-facts dd { color: #fff; }
.c-blindspot .b-others__head { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px 22px; margin: clamp(24px, 3cqw, 42px) 0 4px; }
.c-blindspot .b-others__title { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(17px, 1.8cqw, 25px); line-height: 1.2; letter-spacing: -.02em; }
.c-blindspot .b-list { margin-top: 8px; border-top: 1px solid var(--b-ink); }
.c-blindspot .b-device { display: grid; grid-template-columns: clamp(44px, 4.6cqw, 70px) minmax(0, 1fr) auto; gap: 10px clamp(14px, 2.4cqw, 34px); align-items: start; padding: clamp(16px, 2.1cqw, 28px) 0; border-bottom: 1px solid var(--b-line); transition: opacity .25s ease; }
.c-blindspot .b-device__no { font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 300; font-size: clamp(22px, 2.6cqw, 38px); line-height: 1; letter-spacing: -.04em; color: var(--b-blue); }
.c-blindspot .b-device__body { min-width: 0; }
.c-blindspot .b-device__name { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(17px, 1.75cqw, 25px); line-height: 1.22; letter-spacing: -.02em; }
.c-blindspot .b-device .b-facts { grid-template-columns: repeat(auto-fit, minmax(120px, 1fr)); margin-top: 12px; }
.c-blindspot .b-device__act { align-self: center; }
.c-blindspot .b-device.is-revoked { opacity: .28; }
.c-blindspot .b-device.is-revoked .b-btn { pointer-events: none; }
.c-blindspot .b-sess__feedback { margin-top: 16px; padding: 12px 15px; background: var(--b-white); border: 1px solid var(--b-line); border-left: 3px solid var(--b-blue); border-radius: 10px; font-size: 14px; line-height: 1.5; color: var(--b-ink); }
.c-blindspot .b-sess__feedback:empty { display: none; }
.c-blindspot .b-empty { display: none; margin: 16px 0 0; padding: 16px 18px; background: var(--b-white); border: 1px dashed #b8c4d6; border-radius: 14px; font-size: 15px; line-height: 1.5; color: var(--b-ink); }
.c-blindspot [data-sessions-root]:not(:has([data-session-row])) .b-empty { display: block; }
.c-blindspot [data-sessions-root]:not(:has([data-session-row])) [data-action="revoke-others"] { display: none; }

/* ---------- API: шкала маршрутов ---------- */
.c-blindspot .b-api { padding-top: clamp(24px, 3.4cqw, 52px); padding-bottom: clamp(30px, 4cqw, 60px); }
.c-blindspot .b-api__head { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 20px 32px; margin-bottom: clamp(18px, 2.6cqw, 36px); }
.c-blindspot .b-api__headtext { max-width: 64ch; }
.c-blindspot .b-api__title { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(32px, 4.7cqw, 70px); line-height: 1.04; letter-spacing: -.035em; }
.c-blindspot .b-api__sub { margin: 14px 0 0; font-size: clamp(15px, 1.4cqw, 18px); line-height: 1.62; color: var(--b-mute); }
.c-blindspot .b-measure { flex: 0 0 auto; display: flex; flex-direction: column; align-items: flex-end; gap: 7px; }
.c-blindspot .b-measure__n { font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 600; font-size: clamp(56px, 7.4cqw, 112px); line-height: .82; letter-spacing: -.05em; color: var(--b-blue); }
.c-blindspot .b-measure__l { max-width: 24ch; text-align: right; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.5; letter-spacing: .06em; text-transform: uppercase; color: var(--b-mute); }
.c-blindspot .b-measure__ruler { display: block; width: clamp(150px, 17cqw, 240px); height: 11px; border-bottom: 1.5px solid var(--b-ink); background: repeating-linear-gradient(90deg, var(--b-ink) 0 1.5px, transparent 1.5px 12px); }
.c-blindspot .b-group { margin-top: clamp(22px, 2.8cqw, 40px); }
.c-blindspot .b-group__head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 6px 20px; padding: 12px 0 10px; border-top: 2px solid var(--b-ink); }
.c-blindspot .b-group__label { margin: 0; font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 500; font-size: clamp(19px, 2.05cqw, 29px); line-height: 1.2; letter-spacing: -.022em; }
.c-blindspot .b-group__count { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .05em; color: var(--b-mute); white-space: nowrap; }
.c-blindspot .b-group__note { flex: 1 1 100%; margin: 0; max-width: 74ch; font-size: 14px; line-height: 1.55; color: var(--b-mute); }
.c-blindspot .b-route { display: grid; grid-template-columns: clamp(38px, 4.2cqw, 62px) minmax(0, 1fr); gap: 6px clamp(10px, 1.6cqw, 22px); padding: clamp(13px, 1.7cqw, 22px) 0; border-top: 1px solid var(--b-line); }
.c-blindspot .b-route:first-of-type { border-top-color: var(--b-line); }
.c-blindspot .b-route__no { font-family: 'Unbounded Variable', 'Arial', sans-serif; font-weight: 300; font-size: clamp(18px, 2cqw, 28px); line-height: 1.15; letter-spacing: -.04em; color: var(--b-blue); }
.c-blindspot .b-route__body { min-width: 0; }
.c-blindspot .b-route__head { display: flex; flex-wrap: wrap; align-items: center; gap: 7px 10px; }
.c-blindspot .b-m { display: inline-block; padding: 4px 9px; border: 1px solid transparent; border-radius: 999px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .06em; line-height: 1.25; text-transform: uppercase; white-space: nowrap; }
.c-blindspot .b-m--get { border-color: var(--b-ink); color: var(--b-ink); }
.c-blindspot .b-m--post { background: var(--b-ink); color: #fff; }
.c-blindspot .b-m--delete { background: var(--b-coral); color: #2a0b06; }
.c-blindspot .b-m--html { border-color: #a5b2c4; color: var(--b-mute); }
.c-blindspot .b-m--cqrs { background: var(--b-coral); color: #2a0b06; }
.c-blindspot .b-copy { margin: 0; padding: 3px 0; border: 0; border-bottom: 1px dashed #9fb0c4; background: transparent; color: var(--b-ink); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(13px, 1.2cqw, 16px); font-weight: 600; line-height: 1.45; text-align: left; overflow-wrap: anywhere; transition: color .15s ease, border-color .15s ease; }
.c-blindspot .b-copy:hover { color: var(--b-blue); border-bottom-color: var(--b-blue); }
.c-blindspot .b-route__title { margin: 9px 0 9px; font-size: clamp(16px, 1.45cqw, 19px); font-weight: 700; line-height: 1.35; }
.c-blindspot .b-route__meta { margin: 0; display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: 8px 18px; }
.c-blindspot .b-route__cell { min-width: 0; }
.c-blindspot .b-route__meta dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .07em; text-transform: uppercase; line-height: 1.45; color: var(--b-mute); }
.c-blindspot .b-route__meta dd { margin: 2px 0 0; font-size: 14.5px; line-height: 1.45; color: var(--b-ink); overflow-wrap: anywhere; }
.c-blindspot .b-route__note { margin: 9px 0 0; max-width: 76ch; font-size: 14px; line-height: 1.58; color: var(--b-mute); }
.c-blindspot .b-route__tag { display: inline-block; margin-top: 8px; padding: 4px 9px; border-radius: 999px; background: var(--b-blue-soft); color: var(--b-blue-deep); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .03em; line-height: 1.35; }
.c-blindspot .b-group--pipe { padding: clamp(20px, 2.4cqw, 34px); background: var(--b-ink); color: #fff; border-radius: 24px; }
.c-blindspot .b-group--pipe .b-group__head { border-top-color: rgba(255, 255, 255, .3); padding-top: 0; }
.c-blindspot .b-group--pipe .b-group__label { color: #fff; }
.c-blindspot .b-group--pipe .b-group__count { color: rgba(255, 255, 255, .68); }
.c-blindspot .b-group--pipe .b-group__note { color: rgba(255, 255, 255, .78); }
.c-blindspot .b-group--pipe .b-route { border-top-color: rgba(255, 255, 255, .16); }
.c-blindspot .b-group--pipe .b-route__no { color: #9db1ff; }
.c-blindspot .b-group--pipe .b-copy { color: #fff; border-bottom-color: rgba(255, 255, 255, .4); }
.c-blindspot .b-group--pipe .b-copy:hover { color: var(--b-coral); border-bottom-color: var(--b-coral); }
.c-blindspot .b-group--pipe .b-route__title { color: #fff; }
.c-blindspot .b-group--pipe .b-route__meta dt { color: rgba(255, 255, 255, .62); }
.c-blindspot .b-group--pipe .b-route__meta dd { color: #fff; }
.c-blindspot .b-group--pipe .b-route__note { color: rgba(255, 255, 255, .8); }
.c-blindspot .b-group--pipe .b-route__tag { background: rgba(255, 90, 69, .18); color: #ffb0a4; }

/* ---------- Адаптация Слепого пятна ---------- */
@container (max-width: 980px) {
  .c-blindspot .b-hero { grid-template-columns: 1fr; align-items: start; }
  .c-blindspot .b-chart { max-width: 640px; }
  .c-blindspot .b-login__card { grid-template-columns: 1fr; }
  .c-blindspot .b-login__visual { min-height: 200px; }
  .c-blindspot .b-scan__body { grid-template-columns: 1fr; }
  .c-blindspot .b-sheet { max-width: 680px; }
}
@container (max-width: 760px) {
  .c-blindspot .b-visible { grid-template-columns: 1fr; }
  .c-blindspot .b-sess__head { align-items: flex-start; }
  .c-blindspot .b-count { align-items: flex-start; }
  .c-blindspot .b-count__ruler { display: none; }
  .c-blindspot .b-device { grid-template-columns: clamp(40px, 8cqw, 60px) minmax(0, 1fr); }
  .c-blindspot .b-device__act { grid-column: 2; justify-self: start; margin-top: 4px; }
  .c-blindspot .b-others__head { align-items: flex-start; }
  .c-blindspot .b-measure__ruler { display: none; }
  .c-blindspot .b-measure { align-items: flex-start; }
  .c-blindspot .b-measure__l { text-align: left; }
}
@container (max-width: 480px) {
  .c-blindspot .b-nav { gap: 4px; }
  .c-blindspot .b-nav__item { padding: 8px 11px; }
  .c-blindspot .b-chart { padding: 16px; border-radius: 22px; }
  .c-blindspot .b-hero__title { font-size: clamp(26px, 8.4cqw, 36px); }
  .c-blindspot .b-login__panel { padding: 22px 18px 24px; }
  .c-blindspot .b-login__visual { padding: 20px; }
  .c-blindspot .b-sheet { padding: 18px 16px; border-radius: 20px; }
  .c-blindspot .b-find { grid-template-columns: 1.8em minmax(0, 1fr); }
  .c-blindspot .b-find__coord { grid-column: 2; flex-direction: row; align-items: baseline; justify-content: flex-start; gap: 12px; }
  .c-blindspot .b-route { grid-template-columns: 30px minmax(0, 1fr); }
  .c-blindspot .b-route__no { font-size: 16px; }
  .c-blindspot .b-group--pipe { padding: 18px 14px; border-radius: 20px; }
  .c-blindspot .b-scan__title { font-size: clamp(24px, 7.4cqw, 34px); }
  .c-blindspot .b-api__title { font-size: clamp(27px, 8.2cqw, 38px); }
  .c-blindspot .b-sess__title { font-size: clamp(34px, 10.2cqw, 48px); }
}
`;

  function strikeHeader(active) {
    var items = [
      ['overview', 'Обзор'],
      ['login', 'Вход'],
      ['scan', 'Проверка'],
      ['sessions', 'Сессии'],
      ['api', 'API']
    ];
    var nav = items.map(function (item) {
      var on = item[0] === active;

      return '<button type="button" class="s-nav__item' + (on ? ' is-on' : '') + '" data-go="' + item[0] + '"' + (on ? ' aria-current="page"' : '') + '>' + item[1] + '</button>';
    }).join('');

    return '<header class="s-top">' +
      '<div class="s-top__row">' +
        '<button type="button" class="s-brand" data-go="overview" aria-label="Анонимайзер — к обзору">' +
          '<span class="s-brand__mark" aria-hidden="true">А</span><span>Анонимайзер</span>' +
        '</button>' +
        '<span class="s-top__edition">T1 · Вычерк</span>' +
      '</div>' +
      '<nav class="s-nav" aria-label="Сценарии концепции «Вычерк»">' + nav + '</nav>' +
    '</header>';
  }

  function strikeFooter() {
    return '<footer class="s-foot"><span>Анонимайзер · Вычерк · T1</span><span>Дизайн-концепт · продукт в ранней разработке · данные синтетические</span></footer>';
  }

  function strikePage(active, inner) {
    return '<div class="s-root">' + strikeHeader(active) + inner + strikeFooter() + '</div>';
  }

  function strikeOverview(ctx) {
    var sample = ctx.sample;
    var counts = sample.counts;
    var cat = sample.categories;
    var phone = firstFinding(ctx, 'phone');
    var proofLines = mapLines(sample.lines, function (html) {
      return '<span class="s-proof__line">' + html + '</span>';
    });
    var steps = [
      ['Найти', 'Анонимайзер находит в тексте телефоны, адреса почты и ИНН. У каждой находки — категория и координаты.'],
      ['Проверить', 'Человек смотрит находки и решает, что действительно лишнее. Автоматика предлагает, решение остаётся за вами.'],
      ['Заменить', 'Каждая сущность получает один обратимый маркер. Формат документа сохраняется: DOCX остаётся DOCX.'],
      ['Вернуть', 'После ответа ИИ оригиналы возвращаются на место. Перед отправкой документ проходит проверку остатков.']
    ].map(function (item, index) {
      return '<li class="s-step">' +
        '<span class="s-step__no">' + pad2(index + 1) + '</span>' +
        '<h3 class="s-step__name">' + item[0] + '</h3>' +
        '<p class="s-step__text">' + item[1] + '</p>' +
      '</li>';
    }).join('');

    var hero =
      '<div class="s-wrap">' +
        '<section class="s-hero">' +
          '<h1 class="s-title" aria-label="Скройте лишнее. Смысл останется.">' +
            '<span class="s-line" aria-hidden="true">Скройте</span>' +
            '<span class="s-line s-line--redacted" aria-hidden="true">' +
              '<span class="s-slab"><span class="s-slab__ghost">' + ctx.esc(phone) + '</span></span>' +
              '<span class="s-slab-note">лишнее</span>' +
            '</span>' +
            '<span class="s-line" aria-hidden="true">Смысл</span>' +
            '<span class="s-line" aria-hidden="true">останется<span class="s-dot">.</span></span>' +
          '</h1>' +
          '<div class="s-lead">' +
            '<p class="s-lead__say">Анонимайзер находит персональные данные в документе, заменяет их обратимыми маркерами и возвращает оригиналы после ответа ИИ. Документы остаются в вашем контуре.</p>' +
            '<div class="s-cta">' +
              '<button type="button" class="s-btn s-btn--signal" data-go="scan">Проверить документ</button>' +
              '<button type="button" class="s-btn s-btn--ghost" data-go="login">Войти в систему</button>' +
              '<p class="s-cta__note">Self-hosted · человек в цикле · один маркер на сущность</p>' +
            '</div>' +
          '</div>' +
        '</section>' +
      '</div>';

    var proof =
      '<section class="s-proof" aria-label="Образец вымарки в договоре">' +
        '<div class="s-wrap">' +
          '<div class="s-proof__top">' +
            '<span class="s-proof__tag">Образец вымарки</span>' +
            '<span class="s-proof__src">' + ctx.esc(sample.title) + ' · синтетический текст</span>' +
          '</div>' +
          '<div class="s-proof__body">' +
            '<p class="s-proof__text">' + proofLines + '</p>' +
            '<div class="s-proof__side">' +
              '<p class="s-proof__count">' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + '</p>' +
              '<ul class="s-proof__list">' +
                '<li>' + ctx.esc(cat.phone) + ' — ' + counts.phone + '</li>' +
                '<li>' + ctx.esc(cat.email) + ' — ' + counts.email + '</li>' +
                '<li>' + ctx.esc(cat.inn) + ' — ' + counts.inn + '</li>' +
              '</ul>' +
              '<button type="button" class="s-btn s-btn--paper" data-go="scan">Разобрать находки</button>' +
            '</div>' +
          '</div>' +
        '</div>' +
      '</section>';

    var stepsBlock =
      '<div class="s-wrap">' +
        '<section class="s-steps" aria-label="Как устроен путь документа">' +
          '<div class="s-steps__head">' +
            '<h2 class="s-steps__title">Что делает вычерк</h2>' +
            '<p class="s-steps__note">Путь документа · замысел продукта</p>' +
          '</div>' +
          '<ol class="s-steps__list">' + steps + '</ol>' +
        '</section>' +
      '</div>';

    return strikePage('overview', '<main>' + hero + proof + stepsBlock + '</main>');
  }

  function strikeLogin(ctx) {
    var phone = firstFinding(ctx, 'phone');

    var promo =
      '<div class="s-login__promo">' +
        '<p class="s-kicker">Доступ к контуру</p>' +
        '<h1 class="s-login__word">Вход<span class="s-login__word-dot">.</span></h1>' +
        '<p class="s-login__say">Войдите, чтобы проверить документ, вычеркнуть лишнее и вернуть смысл. Документы и сессии остаются на вашем сервере.</p>' +
        '<div class="s-login__slab" aria-hidden="true"><span class="s-login__ghost">' + ctx.esc(phone) + '</span></div>' +
        '<dl class="s-facts">' +
          '<div class="s-facts__i"><dt>Запрос</dt><dd>POST /api/auth/login с CSRF-токеном</dd></div>' +
          '<div class="s-facts__i"><dt>Сессия</dt><dd>Сервер ставит cookie __Host-anonymizer.session</dd></div>' +
          '<div class="s-facts__i"><dt>Ответ</dt><dd>{ id, email, role } — только эти поля</dd></div>' +
        '</dl>' +
      '</div>';

    var card =
      '<div class="s-login__card">' +
        '<h2 class="s-form__title">Почта и пароль</h2>' +
        '<form class="s-form" data-demo="login" novalidate>' +
          '<label class="s-field">' +
            '<span class="s-field__cap">Почта</span>' +
            '<input name="email" type="email" value="' + ctx.esc(ctx.demo.email) + '" autocomplete="off" inputmode="email" spellcheck="false" placeholder="name@example.test">' +
          '</label>' +
          '<div class="s-field s-field--pass">' +
            '<label class="s-field__box">' +
              '<span class="s-field__cap">Пароль</span>' +
              '<input name="password" type="password" value="' + ctx.esc(ctx.demo.password) + '" autocomplete="off" placeholder="Пароль">' +
            '</label>' +
            '<button type="button" class="s-reveal" data-toggle-password aria-pressed="false">Показать</button>' +
          '</div>' +
          '<div class="s-feedback" data-demo="login-feedback" role="status" aria-live="polite"></div>' +
          '<button type="submit" class="s-btn s-btn--signal s-form__submit">Войти</button>' +
        '</form>' +
        '<p class="s-form__hint">Демо-режим: значения уже в полях, запрос не покидает страницу. На неверные данные сервер отвечает одинаково — без подсказок, существует ли почта.</p>' +
      '</div>';

    return strikePage('login', '<main class="s-wrap"><section class="s-login" aria-label="Вход в систему">' + promo + card + '</section></main>');
  }

  function strikeScan(ctx) {
    var sample = ctx.sample;
    var counts = sample.counts;

    var rows = mapLines(sample.lines, function (html, index) {
      return '<div class="s-doc__row">' +
        '<span class="s-doc__no" aria-hidden="true">' + pad2(index + 1) + '</span>' +
        '<p class="s-doc__line">' + html + '</p>' +
      '</div>';
    });

    var list = sample.findings.map(function (item, index) {
      return '<li class="s-find__row" data-cat="' + ctx.esc(item.cat) + '">' +
        '<span class="s-find__no" aria-hidden="true">' + pad2(index + 1) + '</span>' +
        '<span class="s-find__main">' +
          '<span class="s-find__cat">' + ctx.esc(item.label) + '</span>' +
          '<span class="s-find__val">' + ctx.esc(item.value) + '</span>' +
        '</span>' +
        '<span class="s-find__coord"><span>start ' + item.start + '</span><span>length ' + item.length + '</span></span>' +
      '</li>';
    }).join('');

    var doc =
      '<div class="s-doc">' +
        '<div class="s-scanbar" aria-hidden="true"><span class="s-scanbar__beam"></span></div>' +
        '<div class="s-doc__bar"><span>Документ · синтетический</span><span>' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + '</span></div>' +
        '<h2 class="s-doc__title">' + ctx.esc(sample.title) + '</h2>' +
        '<p class="s-doc__sub">' + ctx.esc(sample.subtitle) + '</p>' +
        '<div class="s-doc__text">' + rows + '</div>' +
        '<div class="s-doc__foot"><span>Текст договора</span><span>Координаты — UTF-16</span></div>' +
      '</div>';

    var side =
      '<aside class="s-find" aria-label="Найденные персональные данные">' +
        '<div class="s-find__head">' +
          '<h2 class="s-find__title">Находки</h2>' +
          '<span class="s-find__meta">start / length · UTF-16</span>' +
        '</div>' +
        '<div class="s-filters" role="group" aria-label="Фильтр находок по категориям">' +
          scanFilters(ctx, 's-filter', { all: 'Все', phone: 'Телефоны', email: 'Почта', inn: 'ИНН' }) +
        '</div>' +
        '<ul class="s-find__list">' + list + '</ul>' +
        '<p class="s-find__total">Итого: ' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + '. ' + countsLine(sample) + '.</p>' +
        '<div class="s-scan__actions">' +
          '<button type="button" class="s-btn s-btn--signal" data-action="scan">Проверить ещё раз</button>' +
          '<p class="s-scan__next">Дальше — ревью находок, обратимые маркеры и проверка остатков.</p>' +
        '</div>' +
        '<p class="s-honest">ScanText — сценарий CQRS-конвейера; HTTP-маршрута у него пока нет. Документ синтетический, плашка закрывает только найденные фрагменты.</p>' +
      '</aside>';

    var body =
      '<main class="s-wrap">' +
        '<section class="s-scan filter-all" data-scan-root aria-label="Рабочее место проверки текста">' +
          '<div class="s-scan__head">' +
            '<div>' +
              '<p class="s-kicker">ScanText · CQRS-конвейер</p>' +
              '<h1 class="s-scan__title">Проверка текста</h1>' +
              '<p class="s-scan__sub">Так выглядит договор до замены: сигнальные плашки стоят на месте находок. Текст синтетический — телефоны, почта и ИНН в нём вымышленные.</p>' +
            '</div>' +
            '<div class="s-score" aria-label="Найдено находок: ' + counts.total + '"><span class="s-score__n">' + counts.total + '</span><span class="s-score__l">находок<br>в тексте</span></div>' +
          '</div>' +
          '<div class="s-scan__body">' + doc + side + '</div>' +
        '</section>' +
      '</main>';

    return strikePage('scan', body);
  }

  function strikeMeta(ctx, items) {
    return '<dl class="s-meta">' + items.map(function (item) {
      return '<div class="s-meta__i"><dt>' + ctx.esc(item[0]) + '</dt><dd>' + ctx.esc(item[1]) + '</dd></div>';
    }).join('') + '</dl>';
  }

  function strikeSessions(ctx) {
    var cur = currentSession(ctx.sessions);
    var others = otherSessions(ctx.sessions);

    var currentBlock = cur
      ? '<article class="s-current">' +
          '<span class="s-current__tag">Это устройство · сейчас</span>' +
          '<h2 class="s-current__device">' + ctx.esc(cur.device) + '</h2>' +
          strikeMeta(ctx, [
            ['Место', cur.place],
            ['IP', cur.ip],
            ['Создана', cur.createdLabel],
            ['Активность', cur.activityLabel],
            ['Истекает', cur.expiresLabel]
          ]) +
          '<p class="s-current__note">Текущая сессия не завершается из этого списка: она подтверждает, что доступ есть именно у вас.</p>' +
        '</article>'
      : '';

    var list = others.map(function (item, index) {
      return '<article class="s-other" data-session-row data-session-id="' + ctx.esc(item.id) + '">' +
        '<div class="s-other__top">' +
          '<div>' +
            '<p class="s-other__index">Другое устройство · ' + pad2(index + 2) + '</p>' +
            '<h3 class="s-other__device">' + ctx.esc(item.device) + '</h3>' +
          '</div>' +
          '<button type="button" class="s-btn s-btn--end" data-action="revoke-session">Завершить</button>' +
        '</div>' +
        strikeMeta(ctx, [
          ['Место', item.place],
          ['IP', item.ip],
          ['Создана', item.createdLabel],
          ['Активность', item.activityLabel],
          ['Истекает', item.expiresLabel]
        ]) +
      '</article>';
    }).join('');

    var inner =
      '<main class="s-wrap">' +
        '<section class="s-sessions" data-sessions-root aria-label="Активные сессии">' +
          '<div class="s-sess__head">' +
            '<div>' +
              '<p class="s-kicker">Сессии · устройства с доступом</p>' +
              '<h1 class="s-sess__title">Сессии</h1>' +
              '<p class="s-sess__sub">Ваша учётная запись открыта на нескольких устройствах. Текущее отмечено отдельно, остальные можно завершить по одному или все сразу.</p>' +
            '</div>' +
            '<div class="s-countslab"><span class="s-countslab__l">других<br>устройств</span><span class="s-countslab__n" data-session-count>' + others.length + '</span></div>' +
          '</div>' +
          '<div class="s-sess__grid">' +
            '<div class="s-sess__side">' +
              '<p class="s-sess__intro">Сессия — это вход на устройстве. Если чужой браузер получил доступ, завершите его здесь: серверная сессия перестанет действовать.</p>' +
              currentBlock +
            '</div>' +
            '<div class="s-sess__others">' +
              '<div class="s-others__head">' +
                '<h2 class="s-others__title">Другие устройства</h2>' +
                '<button type="button" class="s-btn s-btn--ink s-btn--end" data-action="revoke-others">Завершить остальные</button>' +
              '</div>' +
              '<div class="s-others__list">' + list + '</div>' +
              '<p class="s-empty" role="status">Других активных сессий нет. Здесь осталось только это устройство.</p>' +
              '<div class="s-sess__feedback" data-demo="sessions-feedback" role="status" aria-live="polite"></div>' +
              '<p class="s-honest">Сессии принадлежат вашей учётной записи. Маршруты: GET /api/auth/sessions и DELETE /api/auth/sessions/{sessionId}. «Завершить остальные» сохраняет текущую сессию.</p>' +
            '</div>' +
          '</div>' +
        '</section>' +
      '</main>';

    return strikePage('sessions', inner);
  }

  function strikeRoute(ctx, route) {
    return '<article class="s-route">' +
      '<div class="s-route__head">' +
        '<span class="s-route__m">' + ctx.esc(route.method) + '</span>' +
        '<code class="s-route__path">' + ctx.esc(route.path) + '</code>' +
      '</div>' +
      '<h3 class="s-route__title">' + ctx.esc(route.title) + '</h3>' +
      '<dl class="s-route__meta">' +
        '<div class="s-route__cell"><dt>Доступ</dt><dd>' + ctx.esc(route.access) + '</dd></div>' +
        '<div class="s-route__cell"><dt>CSRF</dt><dd>' + ctx.esc(route.csrf) + '</dd></div>' +
        '<div class="s-route__cell"><dt>Ответ</dt><dd>' + ctx.esc(route.success) + '</dd></div>' +
        '<div class="s-route__cell"><dt>Ошибки</dt><dd>' + ctx.esc(route.errors) + '</dd></div>' +
      '</dl>' +
      (route.note ? '<p class="s-route__note">' + ctx.esc(route.note) + '</p>' : '') +
      (route.tag ? '<span class="s-route__tag">' + ctx.esc(route.tag) + '</span>' : '') +
    '</article>';
  }

  function strikeApi(ctx) {
    var order = ['CQRS', 'DELETE', 'GET', 'HTML', 'POST'];

    var sections = order.map(function (method) {
      var routes = methodRoutes(ctx, method);

      if (!routes.length) {
        return '';
      }

      var isPipe = method === 'CQRS';
      var letter = isPipe ? 'C' : method.charAt(0);
      var countLabel = isPipe
        ? '1 сценарий · вне HTTP'
        : routeWord(routes.length);

      return '<section class="s-method' + (isPipe ? ' s-method--pipe' : '') + '" aria-label="Метод ' + ctx.esc(method) + '">' +
        '<div class="s-method__letter">' +
          '<span class="s-method__big" aria-hidden="true">' + letter + '</span>' +
          '<span class="s-method__name">' + ctx.esc(method) + '</span>' +
          '<span class="s-method__count">' + countLabel + '</span>' +
        '</div>' +
        '<div class="s-method__routes">' + routes.map(function (route) {
          return strikeRoute(ctx, route);
        }).join('') + '</div>' +
      '</section>';
    }).join('');

    var inner =
      '<main class="s-wrap">' +
        '<section class="s-api" aria-label="Справочник API">' +
          '<div class="s-api__head">' +
            '<div>' +
              '<p class="s-kicker">API · справочник</p>' +
              '<h1 class="s-api__title">Указатель</h1>' +
            '</div>' +
            '<p class="s-api__sub">Алфавитный указатель методов. Сначала буква, затем маршруты: путь, назначение, доступ, CSRF, ответ и ошибки. Всего ' + routeWord(ctx.api.httpCount) + ' и один сценарий CQRS — ScanText, у которого HTTP-доступа пока нет.</p>' +
          '</div>' +
          sections +
        '</section>' +
      '</main>';

    return strikePage('api', inner);
  }

  function renderStrike(scenario, ctx) {
    if (scenario === 'overview') {
      return strikeOverview(ctx);
    }

    if (scenario === 'login') {
      return strikeLogin(ctx);
    }

    if (scenario === 'scan') {
      return strikeScan(ctx);
    }

    if (scenario === 'sessions') {
      return strikeSessions(ctx);
    }

    if (scenario === 'api') {
      return strikeApi(ctx);
    }

    return '';
  }

  /* ================= DARKROOM · рендер ================= */

  function darkroomHeader(active) {
    var items = [
      ['overview', 'Обзор'],
      ['login', 'Вход'],
      ['scan', 'Проверка'],
      ['sessions', 'Сессии'],
      ['api', 'API']
    ];
    var nav = items.map(function (item) {
      var on = item[0] === active;

      return '<button type="button" class="d-nav__item' + (on ? ' is-on' : '') + '" data-go="' + item[0] + '"' + (on ? ' aria-current="page"' : '') + '>' + item[1] + '</button>';
    }).join('');

    return '<header class="d-top">' +
      '<button type="button" class="d-brand" data-go="overview" aria-label="Анонимайзер — к обзору">' +
        '<span class="d-brand__lamp" aria-hidden="true"></span><span>Анонимайзер</span>' +
      '</button>' +
      '<span class="d-top__meta">T2 · Тёмная комната</span>' +
    '</header>' +
    '<nav class="d-nav" aria-label="Сценарии концепции «Тёмная комната»">' + nav + '</nav>';
  }

  function darkroomFooter() {
    return '<footer class="d-foot"><span>Анонимайзер · Тёмная комната · T2</span><span>Дизайн-концепт · продукт в ранней разработке · данные синтетические</span></footer>';
  }

  function darkroomPage(active, inner) {
    return '<div class="d-root">' + darkroomHeader(active) + inner + darkroomFooter() + '</div>';
  }

  function darkroomFacts(ctx, items, extraClass) {
    var cls = 'd-facts' + (extraClass ? ' ' + extraClass : '');

    return '<dl class="' + cls + '">' + items.map(function (item) {
      return '<div class="d-facts__i"><dt>' + ctx.esc(item[0]) + '</dt><dd>' + ctx.esc(item[1]) + '</dd></div>';
    }).join('') + '</dl>';
  }

  function darkroomOverview(ctx) {
    var sample = ctx.sample;
    var lines = mapLines(sample.lines, function (html) {
      return '<span class="d-print__line">' + html + '</span>';
    });
    var acts = [
      ['Найти', 'Телефоны, адреса почты и ИНН. Каждая находка — с категорией и координатами в тексте.'],
      ['Проверить', 'Вы видите находки прямо на документе и решаете, что убрать. Последнее слово остаётся за человеком.'],
      ['Вернуть', 'Оригиналы возвращаются после ответа ИИ: маркеры обратимы, а перед отправкой проверяются остатки.']
    ].map(function (item, index) {
      return '<article class="d-act">' +
        '<span class="d-act__no">' + pad2(index + 1) + '</span>' +
        '<h3 class="d-act__name">' + item[0] + '</h3>' +
        '<p class="d-act__text">' + item[1] + '</p>' +
      '</article>';
    }).join('');

    var hero =
      '<div class="d-wrap">' +
        '<section class="d-hero">' +
          '<h1 class="d-hero__title"><span class="d-hero__line">Проявите документ.</span><span class="d-hero__line d-hero__line--red">Не проявляйте лишнее.</span></h1>' +
          '<div class="d-hero__body">' +
            '<div class="d-hero__copy">' +
              '<p class="d-hero__say">Анонимайзер находит телефоны, почту и ИНН в документе, заменяет их обратимыми маркерами и возвращает оригиналы после ответа ИИ. Внешний ИИ читает смысл — не людей.</p>' +
              '<div class="d-actions">' +
                '<button type="button" class="d-btn d-btn--red" data-go="scan">Проявить документ</button>' +
                '<button type="button" class="d-btn d-btn--line" data-go="login">Войти</button>' +
              '</div>' +
              '<p class="d-hero__micro">Self-hosted · проверка человеком · обратимая замена</p>' +
            '</div>' +
            '<div class="d-stage">' +
              '<div class="d-print">' +
                '<div class="d-print__band" aria-hidden="true"></div>' +
                '<div class="d-print__meta"><span>Проявка · кадр 17-Б</span><span>Тёплая бумага</span></div>' +
                '<h2 class="d-print__title">' + ctx.esc(sample.title) + '</h2>' +
                '<p class="d-print__sub">' + ctx.esc(sample.subtitle) + '</p>' +
                '<p class="d-print__text">' + lines + '</p>' +
                '<div class="d-print__foot"><span>Красный свет</span><span>Смысл остаётся читаемым</span></div>' +
              '</div>' +
            '</div>' +
          '</div>' +
        '</section>' +
        '<section class="d-acts" aria-label="Что происходит с документом">' +
          '<div class="d-acts__head">' +
            '<h2 class="d-acts__title">Три проявления</h2>' +
            '<p class="d-acts__note">Путь документа · замысел продукта</p>' +
          '</div>' +
          '<div class="d-acts__grid">' + acts + '</div>' +
        '</section>' +
      '</div>';

    return darkroomPage('overview', '<main>' + hero + '</main>');
  }

  function darkroomLogin(ctx) {
    var promo =
      '<div class="d-login__promo">' +
        '<p class="d-kicker">Доступ в лабораторию</p>' +
        '<h1 class="d-login__title">Вход <span>в лабораторию.</span></h1>' +
        '<p class="d-login__say">Войдите, чтобы вернуться к проверке документов. Сессии живут на вашем сервере, как и всё остальное в лаборатории.</p>' +
        '<p class="d-login__motto">Смысл остаётся на свету. Лишнее — в тени.</p>' +
        '<dl class="d-login__facts">' +
          '<div class="d-login__fact"><dt>Запрос</dt><dd>POST /api/auth/login с CSRF-токеном</dd></div>' +
          '<div class="d-login__fact"><dt>Сессия</dt><dd>Cookie __Host-anonymizer.session ставит сервер</dd></div>' +
          '<div class="d-login__fact"><dt>Ответ</dt><dd>{ id, email, role } — только эти поля</dd></div>' +
        '</dl>' +
      '</div>';

    var card =
      '<div class="d-card">' +
        '<p class="d-kicker d-kicker--ink">Вход в систему</p>' +
        '<h2 class="d-card__title">Почта и пароль</h2>' +
        '<form class="d-form" data-demo="login" novalidate>' +
          '<label class="d-field">' +
            '<span class="d-field__cap">Почта</span>' +
            '<input name="email" type="email" value="' + ctx.esc(ctx.demo.email) + '" autocomplete="off" inputmode="email" spellcheck="false" placeholder="name@example.test">' +
          '</label>' +
          '<div class="d-field d-field--pass">' +
            '<label class="d-field__box">' +
              '<span class="d-field__cap">Пароль</span>' +
              '<input name="password" type="password" value="' + ctx.esc(ctx.demo.password) + '" autocomplete="off" placeholder="Пароль">' +
            '</label>' +
            '<button type="button" class="d-reveal" data-toggle-password aria-pressed="false">Показать</button>' +
          '</div>' +
          '<div class="d-feedback" data-demo="login-feedback" role="status" aria-live="polite"></div>' +
          '<button type="submit" class="d-btn d-btn--red d-submit">Войти</button>' +
        '</form>' +
        '<p class="d-card__hint">Демо-режим: значения уже в полях, запрос не покидает страницу. На неверные данные сервер отвечает одинаково — без подсказок, существует ли почта.</p>' +
        '<p class="d-card__tech">POST /api/auth/login · CSRF · cookie сессии · ответ { id, email, role }</p>' +
      '</div>';

    return darkroomPage('login', '<main class="d-wrap"><section class="d-login" aria-label="Вход в систему">' + promo + card + '</section></main>');
  }

  function darkroomScan(ctx) {
    var sample = ctx.sample;
    var counts = sample.counts;
    var lines = mapLines(sample.lines, function (html) {
      return '<span class="d-sheet__line">' + html + '</span>';
    });

    var list = sample.findings.map(function (item, index) {
      return '<li class="d-find__row" data-cat="' + ctx.esc(item.cat) + '">' +
        '<span class="d-find__no" aria-hidden="true">' + pad2(index + 1) + '</span>' +
        '<span class="d-find__main">' +
          '<span class="d-find__cat">' + ctx.esc(item.label) + '</span>' +
          '<span class="d-find__val">' + ctx.esc(item.value) + '</span>' +
        '</span>' +
        '<span class="d-find__coord"><span>start ' + item.start + '</span><span>length ' + item.length + '</span></span>' +
      '</li>';
    }).join('');

    var sheet =
      '<div class="d-sheet-wrap">' +
        '<div class="d-sheet">' +
          '<span class="d-sheet__beam" aria-hidden="true"></span>' +
          '<div class="d-sheet__meta"><span>Проявка · ScanText</span><span>' + sample.lines.length + ' ' + plural(sample.lines.length, 'строка', 'строки', 'строк') + '</span></div>' +
          '<h2 class="d-sheet__title">' + ctx.esc(sample.title) + '</h2>' +
          '<p class="d-sheet__sub">' + ctx.esc(sample.subtitle) + '</p>' +
          '<p class="d-sheet__text">' + lines + '</p>' +
          '<div class="d-sheet__foot"><span>Тёплая бумага</span><span>Красным — находки</span></div>' +
        '</div>' +
      '</div>';

    var aside =
      '<aside class="d-find" aria-label="Найденные персональные данные">' +
        '<div class="d-find__head">' +
          '<h2 class="d-find__title">Находки</h2>' +
          '<span class="d-find__count">' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + ' · UTF-16</span>' +
        '</div>' +
        '<div class="d-chips" role="group" aria-label="Фильтр находок по категориям">' +
          scanFilters(ctx, 'd-chip', { all: 'Все', phone: 'Телефоны', email: 'Почта', inn: 'ИНН' }) +
        '</div>' +
        '<ul class="d-find__list">' + list + '</ul>' +
        '<p class="d-find__total">Итого: ' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + '. ' + countsLine(sample) + '.</p>' +
        '<div class="d-find__actions">' +
          '<button type="button" class="d-btn d-btn--red" data-action="scan">Проверить ещё раз</button>' +
          '<p class="d-find__next">Дальше — ваше решение по каждой находке: оставить как есть или заменить обратимым маркером.</p>' +
        '</div>' +
        '<p class="d-honest">ScanText · CQRS-конвейер · HTTP-маршрута пока нет. Документ синтетический: телефоны, почта и ИНН вымышлены.</p>' +
      '</aside>';

    var inner =
      '<main class="d-wrap">' +
        '<section class="d-scan filter-all" data-scan-root aria-label="Рабочее место проверки текста">' +
          '<div class="d-scan__head">' +
            '<p class="d-kicker">Проверка текста · ScanText</p>' +
            '<h1 class="d-scan__title">Что проявилось</h1>' +
            '<p class="d-scan__sub">Красным проступили персональные данные: телефоны, почта и ИНН. Остальной текст договора остаётся читаемым — именно его увидит внешний ИИ.</p>' +
          '</div>' +
          '<div class="d-scan__body">' + sheet + aside + '</div>' +
        '</section>' +
      '</main>';

    return darkroomPage('scan', inner);
  }

  function darkroomSessions(ctx) {
    var cur = currentSession(ctx.sessions);
    var others = otherSessions(ctx.sessions);

    var currentBlock = cur
      ? '<article class="d-current">' +
          '<div class="d-current__top">' +
            '<span class="d-chip-now">Сейчас · это устройство</span>' +
            '<span class="d-kicker d-kicker--ink">Текущая сессия</span>' +
          '</div>' +
          '<h2 class="d-current__device">' + ctx.esc(cur.device) + '</h2>' +
          darkroomFacts(ctx, [
            ['Место', cur.place],
            ['IP', cur.ip],
            ['Создана', cur.createdLabel],
            ['Активность', cur.activityLabel],
            ['Истекает', cur.expiresLabel]
          ]) +
          '<p class="d-current__note">Текущая сессия — та, из которой вы смотрите этот экран. Завершить её из списка других нельзя.</p>' +
        '</article>'
      : '';

    var cards = others.map(function (item, index) {
      return '<article class="d-device" data-session-row data-session-id="' + ctx.esc(item.id) + '">' +
        '<div class="d-device__top">' +
          '<div>' +
            '<p class="d-device__no">Другое устройство · ' + pad2(index + 2) + '</p>' +
            '<h3 class="d-device__name">' + ctx.esc(item.device) + '</h3>' +
          '</div>' +
        '</div>' +
        darkroomFacts(ctx, [
          ['Место', item.place],
          ['IP', item.ip],
          ['Создана', item.createdLabel],
          ['Активность', item.activityLabel],
          ['Истекает', item.expiresLabel]
        ]) +
        '<button type="button" class="d-btn d-btn--line d-btn--sm" data-action="revoke-session">Завершить</button>' +
      '</article>';
    }).join('');

    var inner =
      '<main class="d-wrap">' +
        '<section class="d-sessions" data-sessions-root aria-label="Активные сессии">' +
          '<div class="d-sess__head">' +
            '<div>' +
              '<p class="d-kicker">Сессии · ваши устройства</p>' +
              '<h1 class="d-sess__title">Ваши сессии</h1>' +
              '<p class="d-sess__sub">Каждое устройство — отдельный отпечаток. Текущее отмечено тёплой бумагой, остальные можно завершить по одному или все сразу.</p>' +
            '</div>' +
            '<div class="d-count"><span class="d-count__n" data-session-count>' + others.length + '</span><span class="d-count__l">других<br>устройств</span></div>' +
          '</div>' +
          currentBlock +
          '<div class="d-others__head">' +
            '<h2 class="d-others__title">Другие устройства</h2>' +
            '<button type="button" class="d-btn d-btn--line d-btn--sm" data-action="revoke-others">Завершить остальные</button>' +
          '</div>' +
          '<div class="d-grid">' + cards + '</div>' +
          '<p class="d-empty" role="status">Других активных сессий нет. В лаборатории осталось только это устройство.</p>' +
          '<div class="d-sess__feedback" data-demo="sessions-feedback" role="status" aria-live="polite"></div>' +
          '<p class="d-honest">Маршруты: GET /api/auth/sessions и DELETE /api/auth/sessions/{sessionId}. «Завершить остальные» сохраняет текущую сессию, «Завершить» — отзывает выбранную.</p>' +
        '</section>' +
      '</main>';

    return darkroomPage('sessions', inner);
  }

  function darkroomApi(ctx) {
    var toc = ctx.api.groups.map(function (group, index) {
      var count = group.id === 'pipeline' ? 'CQRS' : String(group.routes.length);

      return '<li class="d-toc__item"><span class="d-toc__no">' + pad2(index + 1) + '</span><span class="d-toc__name">' + ctx.esc(group.label) + '</span><span class="d-toc__n">' + count + '</span></li>';
    }).join('');

    var groups = ctx.api.groups.map(function (group) {
      var routes = group.routes.map(function (route) {
        var key = String(route.method).toLowerCase();
        var cls = 'd-route' + (route.group === 'pipeline' ? ' d-route--pipe' : '');

        return '<article class="' + cls + '">' +
          '<div class="d-route__head">' +
            '<span class="d-m d-m--' + ctx.esc(key) + '">' + ctx.esc(route.method) + '</span>' +
            '<button type="button" class="d-copy" data-action="copy" data-copy="' + ctx.esc(route.path) + '" aria-label="Скопировать путь ' + ctx.esc(route.path) + '">' + ctx.esc(route.path) + '</button>' +
          '</div>' +
          '<h3 class="d-route__title">' + ctx.esc(route.title) + '</h3>' +
          '<dl class="d-route__meta">' +
            '<div class="d-route__cell"><dt>Доступ</dt><dd>' + ctx.esc(route.access) + '</dd></div>' +
            '<div class="d-route__cell"><dt>CSRF</dt><dd>' + ctx.esc(route.csrf) + '</dd></div>' +
            '<div class="d-route__cell"><dt>Ответ</dt><dd>' + ctx.esc(route.success) + '</dd></div>' +
            '<div class="d-route__cell"><dt>Ошибки</dt><dd>' + ctx.esc(route.errors) + '</dd></div>' +
          '</dl>' +
          (route.note ? '<p class="d-route__note">' + ctx.esc(route.note) + '</p>' : '') +
          (route.tag ? '<span class="d-route__tag">' + ctx.esc(route.tag) + '</span>' : '') +
        '</article>';
      }).join('');

      return '<section class="d-group" aria-label="' + ctx.esc(group.label) + '">' +
        '<div class="d-group__head">' +
          '<h2 class="d-group__label">' + ctx.esc(group.label) + '</h2>' +
          '<p class="d-group__note">' + ctx.esc(group.note) + '</p>' +
        '</div>' +
        routes +
      '</section>';
    }).join('');

    var rail =
      '<aside class="d-api__rail">' +
        '<p class="d-kicker">API · каталог</p>' +
        '<h1 class="d-api__title">Справочник</h1>' +
        '<p class="d-api__intro">' + ctx.api.httpCount + ' HTTP-' + plural(ctx.api.httpCount, 'маршрут', 'маршрута', 'маршрутов') + ' и один сценарий CQRS в одном каталоге. Метод, путь, доступ, CSRF, ответ и ошибки — как в контракте. Путь копируется нажатием.</p>' +
        '<ol class="d-toc">' + toc + '</ol>' +
        '<p class="d-api__meta">ScanText пока живёт только в CQRS-конвейере: HTTP-маршрута у него нет. Почтовые действия включаются вместе с доставкой писем, OpenAPI доступен только в Development.</p>' +
      '</aside>';

    var inner =
      '<main class="d-wrap">' +
        '<section class="d-api" aria-label="Справочник API">' +
          '<div class="d-api__grid">' + rail + '<div class="d-api__book">' + groups + '</div></div>' +
        '</section>' +
      '</main>';

    return darkroomPage('api', inner);
  }

  function renderDarkroom(scenario, ctx) {
    if (scenario === 'overview') {
      return darkroomOverview(ctx);
    }

    if (scenario === 'login') {
      return darkroomLogin(ctx);
    }

    if (scenario === 'scan') {
      return darkroomScan(ctx);
    }

    if (scenario === 'sessions') {
      return darkroomSessions(ctx);
    }

    if (scenario === 'api') {
      return darkroomApi(ctx);
    }

    return '';
  }

  /* ================= TRANSIT · рендер ================= */

  function transitArrowSvg() {
    return '<svg viewBox="0 0 34 24" aria-hidden="true" focusable="false"><path d="M2 12h27M20 4l9 8-9 8" fill="none" stroke="currentColor" stroke-width="2.6" stroke-linecap="square" stroke-linejoin="miter"/></svg>';
  }

  function transitFlaps(text, flipIndex, flipClass) {
    return '<span class="t-word">' + text.split('').map(function (char, index) {
      var extra = '';

      if (index === flipIndex) {
        extra = ' ' + (flipClass || 't-flap--flip');
      }

      return '<span class="t-flap' + extra + '" aria-hidden="true"><span class="t-flap__ch">' + char + '</span></span>';
    }).join('') + '</span>';
  }

  function transitHeader(active) {
    var items = [
      ['overview', 'Обзор'],
      ['login', 'Вход'],
      ['scan', 'Проверка'],
      ['sessions', 'Сессии'],
      ['api', 'API']
    ];
    var nav = items.map(function (item) {
      var on = item[0] === active;

      return '<button type="button" class="t-nav__item' + (on ? ' is-on' : '') + '" data-go="' + item[0] + '"' + (on ? ' aria-current="page"' : '') + '>' + item[1] + '</button>';
    }).join('');

    return '<header class="t-top">' +
      '<button type="button" class="t-brand" data-go="overview" aria-label="Анонимайзер — к обзору"><span class="t-brand__mark" aria-hidden="true">А</span><span>Анонимайзер</span></button>' +
      '<span class="t-top__meta">T3 · Транзит</span>' +
    '</header>' +
    '<nav class="t-nav" aria-label="Сценарии концепции «Транзит»">' + nav + '</nav>';
  }

  function transitFooter() {
    return '<footer class="t-foot"><span>Анонимайзер · Транзит · T3</span><span>Дизайн-концепт · продукт в ранней разработке · данные синтетические</span></footer>';
  }

  function transitPage(active, inner) {
    return '<div class="t-root">' + transitHeader(active) + inner + transitFooter() + '</div>';
  }

  function transitMeta(ctx, items) {
    return '<dl class="t-meta">' + items.map(function (item) {
      return '<div class="t-meta__i"><dt>' + ctx.esc(item[0]) + '</dt><dd>' + ctx.esc(item[1]) + '</dd></div>';
    }).join('') + '</dl>';
  }

  function transitOverview(ctx) {
    var sample = ctx.sample;
    var counts = sample.counts;
    var linesCount = sample.lines.length;
    var route = transitFlaps('ВЫ', -1) +
      '<span class="t-arrow" aria-hidden="true">' + transitArrowSvg() + '</span>' +
      transitFlaps('ВНЕШНИЙ', 6) +
      transitFlaps('ИИ', 1, 't-flap--flip2');

    var board =
      '<section class="t-board" aria-label="Табло отправления">' +
        '<div class="t-board__top"><span>Табло отправлений</span><span class="t-board__flight">Рейс 17-Б · внешний контур</span></div>' +
        '<div class="t-board__route" role="img" aria-label="Маршрут: вы — внешний ИИ">' + route + '</div>' +
        '<div class="t-board__rows">' +
          '<div class="t-brow"><span class="t-brow__k">На борту</span><span class="t-brow__v">' + ctx.esc(sample.title) + ' · ' + linesCount + ' ' + plural(linesCount, 'строка', 'строки', 'строк') + ' · синтетика</span></div>' +
          '<div class="t-brow"><span class="t-brow__k">На границе</span><span class="t-brow__v">' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + ': ' + ctx.esc(sample.categories.phone) + ' — ' + counts.phone + ' · ' + ctx.esc(sample.categories.email) + ' — ' + counts.email + ' · ' + ctx.esc(sample.categories.inn) + ' — ' + counts.inn + '</span></div>' +
          '<div class="t-brow"><span class="t-brow__k">Порядок</span><span class="t-brow__v">Найти · проверить · заменить маркерами · восстановить оригиналы</span></div>' +
          '<div class="t-brow"><span class="t-brow__k">Статус</span><span class="t-brow__v t-brow__v--amber">Смысл летит. Имена остаются на границе.</span></div>' +
        '</div>' +
      '</section>';

    var ticket =
      '<section class="t-ticket" aria-label="Образец посадочного талона">' +
        '<div class="t-ticket__main">' +
          '<div class="t-ticket__top"><span>Посадочный талон · образец</span><span>Рейс 17-Б</span></div>' +
          '<div class="t-ticket__route"><span>ВЫ</span>' + transitArrowSvg() + '<span>ВНЕШНИЙ ИИ</span></div>' +
          '<p class="t-ticket__sub">Что уходит наружу, а что остаётся при вас</p>' +
          '<dl class="t-ticket__grid">' +
            '<div class="t-ticket__cell"><dt>Документ</dt><dd>' + ctx.esc(sample.title) + '</dd></div>' +
            '<div class="t-ticket__cell"><dt>На борту</dt><dd>Смысл, структура и формат</dd></div>' +
            '<div class="t-ticket__cell"><dt>Остаётся на границе</dt><dd>' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + ': телефоны, почта, ИНН</dd></div>' +
            '<div class="t-ticket__cell"><dt>Возврат</dt><dd>Оригиналы — после ответа ИИ</dd></div>' +
          '</dl>' +
        '</div>' +
        '<div class="t-stub" aria-hidden="true">' +
          '<span class="t-stub__k">Образец</span>' +
          '<span class="t-stub__big">17-Б</span>' +
          '<div class="t-barcode"></div>' +
          '<span class="t-stub__small">Место: человек</span>' +
        '</div>' +
      '</section>';

    var inner =
      '<main class="t-wrap">' +
        '<section class="t-hero" aria-label="Обзор «Транзита»">' +
          '<p class="t-kicker">Табло отправлений · рейс 17-Б</p>' +
          board +
          '<h1 class="t-hero__title">Имена остаются на границе.</h1>' +
          '<div class="t-hero__lead">' +
            '<p class="t-hero__say">Анонимайзер находит персональные данные в документе и заменяет их обратимыми маркерами. Внешний ИИ получает смысл и структуру, а оригиналы возвращаются после ответа — на вашей стороне.</p>' +
            '<div class="t-cta">' +
              '<button type="button" class="t-btn t-btn--amber" data-go="scan">Проверить документ</button>' +
              '<button type="button" class="t-btn t-btn--line" data-go="login">Войти</button>' +
              '<p class="t-cta__note">Self-hosted · обратимые маркеры · один маркер на сущность</p>' +
            '</div>' +
          '</div>' +
          ticket +
        '</section>' +
      '</main>';

    return transitPage('overview', inner);
  }

  function transitLogin(ctx) {
    var promo =
      '<div class="t-login__promo">' +
        '<p class="t-kicker">Пропускной пункт · доступ</p>' +
        '<h1 class="t-login__title">Пропускной пункт</h1>' +
        '<p class="t-login__say">Предъявите почту и пароль. Проверка идёт на вашем сервере, а сессия остаётся в вашем контуре.</p>' +
        '<dl class="t-login__facts">' +
          '<div class="t-login__fact"><dt>Запрос</dt><dd>POST /api/auth/login с CSRF-токеном</dd></div>' +
          '<div class="t-login__fact"><dt>Сессия</dt><dd>Cookie __Host-anonymizer.session ставит сервер</dd></div>' +
          '<div class="t-login__fact"><dt>Ответ</dt><dd>{ id, email, role } — только эти поля</dd></div>' +
        '</dl>' +
        '<div class="t-login__strip"><div class="t-barcode t-barcode--ice" aria-hidden="true"></div><span>Демо-доступ · образец</span></div>' +
      '</div>';

    var panel =
      '<div class="t-panel">' +
        '<p class="t-kicker">Зона доступа · вход</p>' +
        '<h2 class="t-panel__title">Почта и пароль</h2>' +
        '<form class="t-form" data-demo="login" novalidate>' +
          '<label class="t-field">' +
            '<span class="t-field__cap">Почта</span>' +
            '<input name="email" type="email" value="' + ctx.esc(ctx.demo.email) + '" autocomplete="off" inputmode="email" spellcheck="false" placeholder="name@example.test">' +
          '</label>' +
          '<div class="t-field t-field--pass">' +
            '<label class="t-field__box">' +
              '<span class="t-field__cap">Пароль</span>' +
              '<input name="password" type="password" value="' + ctx.esc(ctx.demo.password) + '" autocomplete="off" placeholder="Пароль">' +
            '</label>' +
            '<button type="button" class="t-reveal" data-toggle-password aria-pressed="false">Показать</button>' +
          '</div>' +
          '<div class="t-feedback" data-demo="login-feedback" role="status" aria-live="polite"></div>' +
          '<button type="submit" class="t-btn t-btn--amber t-btn--wide">Войти</button>' +
        '</form>' +
        '<p class="t-panel__hint">Демо-режим: значения уже в полях, запрос не покидает страницу. На неверные данные сервер отвечает одинаково — без подсказок, существует ли почта.</p>' +
        '<p class="t-panel__tech">POST /api/auth/login · CSRF · cookie сессии</p>' +
      '</div>';

    return transitPage('login', '<main class="t-wrap"><section class="t-login" aria-label="Вход в систему">' + promo + panel + '</section></main>');
  }

  function transitScan(ctx) {
    var sample = ctx.sample;
    var counts = sample.counts;

    var rows = mapLines(sample.lines, function (html, index) {
      return '<div class="t-row">' +
        '<span class="t-row__no" aria-hidden="true">' + pad2(index + 1) + '</span>' +
        '<p class="t-row__text">' + html + '</p>' +
      '</div>';
    });

    var manifest =
      '<div class="t-manifest">' +
        '<span class="t-scanner" aria-hidden="true"></span>' +
        '<div class="t-manifest__head"><span>Манифест · <b>' + ctx.esc(sample.title) + '</b></span><span>' + sample.lines.length + ' ' + plural(sample.lines.length, 'строка', 'строки', 'строк') + ' · синтетика</span></div>' +
        rows +
        '<div class="t-manifest__foot"><span>ScanText · CQRS-конвейер</span><span>' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + ' отмечено</span></div>' +
      '</div>';

    var list = sample.findings.map(function (item, index) {
      return '<li class="t-check" data-cat="' + ctx.esc(item.cat) + '">' +
        '<span class="t-check__no" aria-hidden="true">' + pad2(index + 1) + '</span>' +
        '<span class="t-check__main">' +
          '<span class="t-check__cat">' + ctx.esc(item.label) + '</span>' +
          '<span class="t-check__val">' + ctx.esc(item.value) + '</span>' +
        '</span>' +
        '<span class="t-check__coord"><span>start ' + item.start + '</span><span>length ' + item.length + '</span></span>' +
      '</li>';
    }).join('');

    var checks =
      '<aside class="t-checks" aria-label="Отметки о контроле">' +
        '<div class="t-checks__head">' +
          '<h2 class="t-checks__title">Отметки о контроле</h2>' +
          '<span class="t-checks__count">' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + '</span>' +
        '</div>' +
        '<div class="t-way" role="group" aria-label="Фильтр находок по категориям">' +
          scanFilters(ctx, 't-chip', { all: 'Все', phone: 'Телефоны', email: 'Почта', inn: 'ИНН' }) +
        '</div>' +
        '<ul class="t-checks__list">' + list + '</ul>' +
        '<p class="t-checks__total">Итого: ' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + '. ' + countsLine(sample) + '.</p>' +
        '<div class="t-checks__actions">' +
          '<button type="button" class="t-btn t-btn--amber" data-action="scan">Проверить ещё раз</button>' +
          '<p class="t-checks__next">Дальше — ваше решение по каждой отметке: оставить как есть или заменить обратимым маркером.</p>' +
        '</div>' +
        '<p class="t-honest">ScanText · CQRS-конвейер · HTTP-маршрута пока нет. Документ синтетический: телефоны, почта и ИНН вымышлены, координаты даны в единицах UTF-16.</p>' +
      '</aside>';

    var inner =
      '<main class="t-wrap">' +
        '<section class="t-scan filter-all" data-scan-root aria-label="Рабочее место проверки текста">' +
          '<div class="t-scan__head">' +
            '<div class="t-scan__headtext">' +
              '<p class="t-kicker">Проверка текста · ScanText · CQRS-конвейер</p>' +
              '<h1 class="t-scan__title">Манифест проверки</h1>' +
              '<p class="t-scan__sub">Договор проходит досмотр: ' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + ' отмечены янтарём. Это ещё не замена — сначала человек решает, что именно скрыть, а что оставить в тексте.</p>' +
            '</div>' +
            '<span class="t-sign"><b>Рейс 17-Б</b><span>досмотр документа</span></span>' +
          '</div>' +
          '<div class="t-scan__body">' + manifest + checks + '</div>' +
        '</section>' +
      '</main>';

    return transitPage('scan', inner);
  }

  function transitSessions(ctx) {
    var cur = currentSession(ctx.sessions);
    var others = otherSessions(ctx.sessions);

    var currentBlock = cur
      ? '<article class="t-current">' +
          '<div class="t-current__top">' +
            '<span class="t-chip-now">Сейчас · это устройство</span>' +
            '<span class="t-current__place">Текущая сессия</span>' +
          '</div>' +
          '<h2 class="t-current__device">' + ctx.esc(cur.device) + '</h2>' +
          transitMeta(ctx, [
            ['Место', cur.place],
            ['IP', cur.ip],
            ['Создана', cur.createdLabel],
            ['Активность', cur.activityLabel],
            ['Истекает', cur.expiresLabel]
          ]) +
          '<p class="t-current__note">Текущая сессия не снимается из этого списка — она подтверждает, что доступ есть именно у вас.</p>' +
        '</article>'
      : '';

    var rows = others.map(function (item, index) {
      return '<article class="t-depart" data-session-row data-session-id="' + ctx.esc(item.id) + '">' +
        '<div class="t-depart__device">' +
          '<span class="t-depart__no">Другое устройство · ' + pad2(index + 2) + '</span>' +
          '<h3 class="t-depart__name">' + ctx.esc(item.device) + '</h3>' +
        '</div>' +
        '<div class="t-cell"><span class="t-cell__k">Откуда</span><span class="t-cell__v">' + ctx.esc(item.place) + '</span><span class="t-cell__v t-cell__v--mono">' + ctx.esc(item.ip) + '</span></div>' +
        '<div class="t-cell"><span class="t-cell__k">Создана</span><span class="t-cell__v">' + ctx.esc(item.createdLabel) + '</span></div>' +
        '<div class="t-cell"><span class="t-cell__k">Активность</span><span class="t-cell__v">' + ctx.esc(item.activityLabel) + '</span></div>' +
        '<div class="t-cell"><span class="t-cell__k">Истекает</span><span class="t-cell__v">' + ctx.esc(item.expiresLabel) + '</span></div>' +
        '<button type="button" class="t-btn t-btn--line t-btn--sm" data-action="revoke-session">Завершить</button>' +
      '</article>';
    }).join('');

    var inner =
      '<main class="t-wrap">' +
        '<section class="t-sessions" data-sessions-root aria-label="Активные сессии">' +
          '<div class="t-sess__head">' +
            '<div>' +
              '<p class="t-kicker">Сессии · устройства на линии</p>' +
              '<h1 class="t-sess__title">Расписание</h1>' +
              '<p class="t-sess__sub">Ваша учётная запись открыта на нескольких устройствах. Текущее отмечено янтарной линией, остальные можно завершить по одному или все сразу.</p>' +
            '</div>' +
            '<div class="t-count"><span class="t-count__n" data-session-count>' + others.length + '</span><span class="t-count__l">других<br>устройств</span></div>' +
          '</div>' +
          currentBlock +
          '<div class="t-others__head">' +
            '<h2 class="t-others__title">Другие устройства</h2>' +
            '<button type="button" class="t-btn t-btn--line t-btn--sm" data-action="revoke-others">Завершить остальные</button>' +
          '</div>' +
          '<div class="t-table">' +
            '<div class="t-table__head" aria-hidden="true"><span>Устройство</span><span>Откуда</span><span>Создана</span><span>Активность</span><span>Истекает</span><span></span></div>' +
            rows +
          '</div>' +
          '<p class="t-empty" role="status">Других активных сессий нет. На линии осталось только это устройство.</p>' +
          '<div class="t-sess__feedback" data-demo="sessions-feedback" role="status" aria-live="polite"></div>' +
          '<p class="t-honest">Маршруты: GET /api/auth/sessions и DELETE /api/auth/sessions/{sessionId}. «Завершить остальные» сохраняет текущую сессию; «Завершить» отзывает выбранную.</p>' +
        '</section>' +
      '</main>';

    return transitPage('sessions', inner);
  }

  function transitApi(ctx) {
    var filters = [
      ['all', 'Все'],
      ['auth', 'Вход'],
      ['users', 'Пользователи'],
      ['sessions', 'Сессии'],
      ['email', 'Почта'],
      ['health', 'Диагностика'],
      ['pipeline', 'CQRS']
    ];
    var totalEntries = ctx.api.routes.length;

    var way = filters.map(function (item) {
      var count = item[0] === 'all'
        ? totalEntries
        : ctx.api.groups.filter(function (group) {
            return group.id === item[0];
          }).reduce(function (sum, group) {
            return sum + group.routes.length;
          }, 0);
      var pressed = item[0] === 'all' ? 'true' : 'false';

      return '<button type="button" class="t-chip" data-api-filter="' + item[0] + '" aria-pressed="' + pressed + '"><span class="t-chip__label">' + item[1] + '</span><span class="t-chip__n">' + count + '</span></button>';
    }).join('');

    var groups = ctx.api.groups.map(function (group, index) {
      var isPipe = group.id === 'pipeline';
      var stops = group.routes.map(function (route) {
        var key = String(route.method).toLowerCase();

        return '<article class="t-stop">' +
          '<div class="t-stop__head">' +
            '<span class="t-m t-m--' + ctx.esc(key) + '">' + ctx.esc(route.method) + '</span>' +
            '<button type="button" class="t-copy" data-action="copy" data-copy="' + ctx.esc(route.path) + '" aria-label="Скопировать путь ' + ctx.esc(route.path) + '">' + ctx.esc(route.path) + '</button>' +
          '</div>' +
          '<h3 class="t-stop__title">' + ctx.esc(route.title) + '</h3>' +
          '<dl class="t-stop__meta">' +
            '<div class="t-stop__cell"><dt>Доступ</dt><dd>' + ctx.esc(route.access) + '</dd></div>' +
            '<div class="t-stop__cell"><dt>CSRF</dt><dd>' + ctx.esc(route.csrf) + '</dd></div>' +
            '<div class="t-stop__cell"><dt>Ответ</dt><dd>' + ctx.esc(route.success) + '</dd></div>' +
            '<div class="t-stop__cell"><dt>Ошибки</dt><dd>' + ctx.esc(route.errors) + '</dd></div>' +
          '</dl>' +
          (route.note ? '<p class="t-stop__note">' + ctx.esc(route.note) + '</p>' : '') +
          (route.tag ? '<span class="t-stop__tag">' + ctx.esc(route.tag) + '</span>' : '') +
        '</article>';
      }).join('');

      return '<section class="t-routegroup' + (isPipe ? ' t-routegroup--pipe' : '') + '" data-api-group="' + ctx.esc(group.id) + '" aria-label="' + ctx.esc(group.label) + '">' +
        '<div class="t-line__head">' +
          '<span class="t-line__code">Линия ' + pad2(index + 1) + '</span>' +
          '<h2 class="t-line__label">' + ctx.esc(group.label) + '</h2>' +
          '<p class="t-line__note">' + ctx.esc(group.note) + '</p>' +
        '</div>' +
        '<div class="t-line__routes">' + stops + '</div>' +
      '</section>';
    }).join('');

    var inner =
      '<main class="t-wrap">' +
        '<section class="t-api" aria-label="Справочник API">' +
          '<div class="t-api__head">' +
            '<p class="t-kicker">API · маршрутный указатель</p>' +
            '<h1 class="t-api__title">Маршрутный указатель</h1>' +
            '<p class="t-api__sub">' + ctx.api.httpCount + ' HTTP-' + plural(ctx.api.httpCount, 'маршрут', 'маршрута', 'маршрутов') + ' и один сценарий CQRS. Выберите линию, чтобы сузить список, или скопируйте путь кнопкой. У ScanText HTTP-маршрута пока нет — он отмечен отдельно.</p>' +
            '<div class="t-waybar" role="group" aria-label="Фильтр маршрутов по группам">' + way + '</div>' +
          '</div>' +
          groups +
        '</section>' +
      '</main>';

    return transitPage('api', inner);
  }

  function renderTransit(scenario, ctx) {
    if (scenario === 'overview') {
      return transitOverview(ctx);
    }

    if (scenario === 'login') {
      return transitLogin(ctx);
    }

    if (scenario === 'scan') {
      return transitScan(ctx);
    }

    if (scenario === 'sessions') {
      return transitSessions(ctx);
    }

    if (scenario === 'api') {
      return transitApi(ctx);
    }

    return '';
  }

  /* ================= FORM · рендер ================= */

  function formHeader(active) {
    var items = [
      ['overview', 'Обзор'],
      ['login', 'Вход'],
      ['scan', 'Проверка'],
      ['sessions', 'Сессии'],
      ['api', 'API']
    ];
    var nav = items.map(function (item) {
      var on = item[0] === active;

      return '<button type="button" class="f-nav__item' + (on ? ' is-on' : '') + '" data-go="' + item[0] + '"' + (on ? ' aria-current="page"' : '') + '>' + item[1] + '</button>';
    }).join('');

    return '<header class="f-top">' +
      '<button type="button" class="f-brand" data-go="overview" aria-label="Анонимайзер — к обзору"><span class="f-brand__mark" aria-hidden="true">А</span><span>Анонимайзер</span></button>' +
      '<span class="f-top__meta">T4 · Бланк</span>' +
    '</header>' +
    '<nav class="f-nav" aria-label="Сценарии концепции «Бланк»">' + nav + '</nav>';
  }

  function formFooter() {
    return '<footer class="f-foot"><span>Анонимайзер · Бланк · T4</span><span>Дизайн-концепт · продукт в ранней разработке · данные синтетические</span></footer>';
  }

  function formPage(active, inner) {
    return '<div class="f-root">' + formHeader(active) + inner + formFooter() + '</div>';
  }

  function formFacts(ctx, items) {
    return '<dl class="f-facts">' + items.map(function (item) {
      return '<div class="f-facts__i"><dt>' + ctx.esc(item[0]) + '</dt><dd>' + ctx.esc(item[1]) + '</dd></div>';
    }).join('') + '</dl>';
  }

  function formOverview(ctx) {
    var sample = ctx.sample;
    var counts = sample.counts;
    var cat = sample.categories;

    var fields = [
      ['Графа 01 · Документ', sample.title + ' · синтетический текст'],
      ['Графа 02 · Найдено', counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + ': телефоны, эл. почта, ИНН'],
      ['Графа 03 · Остаётся', 'Смысл, структура и формат документа'],
      ['Графа 04 · Решает', 'Человек: автоматика предлагает, вы подтверждаете']
    ].map(function (item) {
      return '<div class="f-fieldcell"><span class="f-fieldcell__k">' + ctx.esc(item[0]) + '</span><span class="f-fieldcell__v">' + ctx.esc(item[1]) + '</span></div>';
    }).join('');

    var order = [
      ['Найти', 'Анонимайзер находит в тексте телефоны, почту и ИНН. У каждой находки — категория и координаты.'],
      ['Проверить', 'Человек смотрит находки на документе и решает, что изъять. Автоматика предлагает, решение остаётся за вами.'],
      ['Вернуть', 'После ответа ИИ оригиналы возвращаются на место. Маркеры обратимы, формат документа сохраняется.']
    ].map(function (item, index) {
      return '<div class="f-order__item">' +
        '<span class="f-order__no">Графа ' + pad2(index + 1) + ' · ' + item[0] + '</span>' +
        '<h3 class="f-order__name">' + item[0] + '</h3>' +
        '<p class="f-order__text">' + item[1] + '</p>' +
      '</div>';
    }).join('');

    var inner =
      '<main class="f-wrap">' +
        '<section class="f-hero" aria-label="Форма № 0 — обзор продукта">' +
          '<div class="f-sheet f-sheet--hero">' +
            '<div class="f-sheet__top"><span>Анонимайзер · форма № 0</span><span>Рег. № 17-Б · образец</span></div>' +
            '<div class="f-hero__head">' +
              '<div class="f-hero__titleblock">' +
                '<p class="f-kicker">Обезличивание документа перед отправкой ИИ</p>' +
                '<h1 class="f-hero__title">Форма <span class="f-hero__num">№ 0</span></h1>' +
                '<p class="f-hero__say">Документ, который можно отдать ИИ, не отдавая людей. Анонимайзер изымает персональные данные, заверяет смысл и возвращает оригиналы после ответа.</p>' +
              '</div>' +
              '<div class="f-stamps" aria-hidden="true"><span class="f-stamp f-stamp--a">Личное изъято</span><span class="f-stamp f-stamp--b">Смысл заверен</span></div>' +
            '</div>' +
            '<div class="f-fields">' + fields + '</div>' +
            '<div class="f-hero__foot">' +
              '<div class="f-sign"><span class="f-sign__line"></span><span class="f-sign__cap">Проверил человек · подпись</span></div>' +
              '<div class="f-actions">' +
                '<button type="button" class="f-btn f-btn--primary" data-go="scan">Проверить документ</button>' +
                '<button type="button" class="f-btn" data-go="login">Войти</button>' +
              '</div>' +
            '</div>' +
          '</div>' +
        '</section>' +
        '<section class="f-order" aria-label="Порядок оформления документа">' +
          '<div class="f-order__head">' +
            '<h2 class="f-order__title">Порядок оформления</h2>' +
            '<p class="f-order__note">Путь документа · замысел продукта</p>' +
          '</div>' +
          '<div class="f-order__grid">' + order + '</div>' +
        '</section>' +
      '</main>';

    return formPage('overview', inner);
  }

  function formLogin(ctx) {
    var side =
      '<div class="f-login__side">' +
        '<p class="f-kicker">Бланк входа · доступ к системе</p>' +
        '<h1 class="f-login__title">Вход в систему</h1>' +
        '<p class="f-login__say">Войдите, чтобы проверить документ. Пароль проверяет ваш сервер, а сессия остаётся в вашем контуре.</p>' +
        '<p class="f-note">Демо-бланк: значения уже внесены. Отправка — демонстрация, запрос не покидает страницу.</p>' +
        '<dl class="f-login__facts">' +
          '<div class="f-login__fact"><dt>Маршрут</dt><dd>POST /api/auth/login с CSRF-токеном</dd></div>' +
          '<div class="f-login__fact"><dt>Сессия</dt><dd>Cookie __Host-anonymizer.session ставит сервер</dd></div>' +
          '<div class="f-login__fact"><dt>Ответ</dt><dd>{ id, email, role } — только эти поля</dd></div>' +
        '</dl>' +
      '</div>';

    var sheet =
      '<div class="f-login__stack">' +
        '<div class="f-login__sheet">' +
          '<div class="f-sheet__top"><span>Форма входа · лист 1</span><span>Анонимайзер</span></div>' +
          '<h2 class="f-sheet__formtitle">Почта и пароль</h2>' +
          '<form class="f-form" data-demo="login" novalidate>' +
            '<label class="f-field">' +
              '<span class="f-field__cap">Почта</span>' +
              '<input name="email" type="email" value="' + ctx.esc(ctx.demo.email) + '" autocomplete="off" inputmode="email" spellcheck="false" placeholder="name@example.test">' +
            '</label>' +
            '<div class="f-field f-field--pass">' +
              '<label class="f-field__box">' +
                '<span class="f-field__cap">Пароль</span>' +
                '<input name="password" type="password" value="' + ctx.esc(ctx.demo.password) + '" autocomplete="off" placeholder="Пароль">' +
              '</label>' +
              '<button type="button" class="f-reveal" data-toggle-password aria-pressed="false">Показать</button>' +
            '</div>' +
            '<div class="f-feedback" data-demo="login-feedback" role="status" aria-live="polite"></div>' +
            '<button type="submit" class="f-btn f-btn--primary f-submit">Войти</button>' +
          '</form>' +
          '<p class="f-sheet__hint">На неверные данные сервер отвечает одинаково — без подсказок, существует ли почта. После входа ставится cookie сессии.</p>' +
          '<p class="f-sheet__tech">POST /api/auth/login · CSRF · cookie сессии · ответ { id, email, role }</p>' +
        '</div>' +
      '</div>';

    return formPage('login', '<main class="f-wrap"><section class="f-login" aria-label="Вход в систему">' + side + sheet + '</section></main>');
  }

  function formScan(ctx) {
    var sample = ctx.sample;
    var counts = sample.counts;

    var rows = mapLines(sample.lines, function (html, index) {
      return '<div class="f-act__row">' +
        '<span class="f-act__no" aria-hidden="true">' + pad2(index + 1) + '</span>' +
        '<p class="f-act__line">' + html + '</p>' +
      '</div>';
    });

    var list = sample.findings.map(function (item, index) {
      return '<li class="f-ledger__row" data-cat="' + ctx.esc(item.cat) + '">' +
        '<span class="f-ledger__no" aria-hidden="true">' + pad2(index + 1) + '</span>' +
        '<span class="f-ledger__main">' +
          '<span class="f-cat">' + ctx.esc(item.label) + '</span>' +
          '<span class="f-ledger__val">' + ctx.esc(item.value) + '</span>' +
        '</span>' +
        '<span class="f-ledger__coord"><span>start ' + item.start + '</span><span>length ' + item.length + '</span></span>' +
      '</li>';
    }).join('');

    var act =
      '<div class="f-act">' +
        '<span class="f-act__beam" aria-hidden="true"></span>' +
        '<div class="f-act__meta"><span>Акт проверки · лист 1</span><span>Синтетический документ</span></div>' +
        '<h2 class="f-act__title">' + ctx.esc(sample.title) + '</h2>' +
        '<p class="f-act__sub">' + ctx.esc(sample.subtitle) + '</p>' +
        '<div class="f-act__text">' + rows + '</div>' +
        '<div class="f-act__foot">' +
          '<div class="f-act__sign"><span class="f-act__signline"></span><span class="f-act__signcap">Проверил человек · подпись</span></div>' +
          '<span class="f-stamp f-stamp--a" aria-hidden="true">Акт · 17-Б</span>' +
        '</div>' +
      '</div>';

    var ledger =
      '<aside class="f-ledger" aria-label="Ведомость находок">' +
        '<div class="f-ledger__head">' +
          '<h2 class="f-ledger__title">Ведомость находок</h2>' +
          '<span class="f-stampcount"><b>' + counts.total + '</b> ' + plural(counts.total, 'находка', 'находки', 'находок') + '</span>' +
        '</div>' +
        '<div class="f-tabs" role="group" aria-label="Фильтр находок по категориям">' +
          scanFilters(ctx, 'f-tab', { all: 'Все', phone: 'Телефоны', email: 'Почта', inn: 'ИНН' }) +
        '</div>' +
        '<ul class="f-ledger__list">' + list + '</ul>' +
        '<p class="f-ledger__total">Итого: ' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + '. ' + countsLine(sample) + '.</p>' +
        '<div class="f-ledger__actions">' +
          '<button type="button" class="f-btn f-btn--primary" data-action="scan">Проверить ещё раз</button>' +
          '<p class="f-ledger__next">Дальше — ваше решение по каждой находке: оставить как есть или заменить обратимым маркером.</p>' +
        '</div>' +
        '<p class="f-honest">ScanText · CQRS-конвейер · HTTP-маршрута пока нет. Документ синтетический: телефоны, почта и ИНН вымышлены, координаты даны в единицах UTF-16.</p>' +
      '</aside>';

    var inner =
      '<main class="f-wrap">' +
        '<section class="f-scan filter-all" data-scan-root aria-label="Рабочее место проверки текста">' +
          '<div class="f-scan__head">' +
            '<p class="f-kicker">ScanText · CQRS-конвейер · акт проверки</p>' +
            '<h1 class="f-scan__title">Акт проверки текста</h1>' +
            '<p class="f-scan__sub">Договор проверен: ' + counts.total + ' ' + plural(counts.total, 'фрагмент', 'фрагмента', 'фрагментов') + ' отмечены как персональные данные. Ведомость предварительная — что изъять, подтверждает человек, а замену выполняют обратимые маркеры.</p>' +
          '</div>' +
          '<div class="f-scan__body">' + act + ledger + '</div>' +
        '</section>' +
      '</main>';

    return formPage('scan', inner);
  }

  function formSessions(ctx) {
    var cur = currentSession(ctx.sessions);
    var others = otherSessions(ctx.sessions);

    var currentBlock = cur
      ? '<article class="f-current">' +
          '<div class="f-current__top">' +
            '<span class="f-chipnow">Текущее допущение · сейчас</span>' +
            '<span class="f-current__reg">Запись 01 · это устройство</span>' +
          '</div>' +
          '<h2 class="f-current__device">' + ctx.esc(cur.device) + '</h2>' +
          formFacts(ctx, [
            ['Место', cur.place],
            ['IP', cur.ip],
            ['Создана', cur.createdLabel],
            ['Активность', cur.activityLabel],
            ['Истекает', cur.expiresLabel]
          ]) +
          '<p class="f-current__note">Текущая сессия не закрывается из журнала: она подтверждает, что доступ есть именно у вас.</p>' +
        '</article>'
      : '';

    var records = others.map(function (item, index) {
      return '<article class="f-record" data-session-row data-session-id="' + ctx.esc(item.id) + '">' +
        '<div class="f-record__top">' +
          '<div class="f-record__id">' +
            '<span class="f-record__no">' + pad2(index + 2) + '</span>' +
            '<span class="f-record__k">Другое устройство</span>' +
            '<h3 class="f-record__name">' + ctx.esc(item.device) + '</h3>' +
          '</div>' +
          '<button type="button" class="f-btn f-btn--pink f-btn--sm" data-action="revoke-session">Завершить</button>' +
        '</div>' +
        formFacts(ctx, [
          ['Место', item.place],
          ['IP', item.ip],
          ['Создана', item.createdLabel],
          ['Активность', item.activityLabel],
          ['Истекает', item.expiresLabel]
        ]) +
      '</article>';
    }).join('');

    var inner =
      '<main class="f-wrap">' +
        '<section class="f-sessions" data-sessions-root aria-label="Журнал допуска">' +
          '<div class="f-sess__head">' +
            '<div>' +
              '<p class="f-kicker">Сессии · журнал допуска</p>' +
              '<h1 class="f-sess__title">Журнал допуска</h1>' +
              '<p class="f-sess__sub">Каждая запись — устройство, допущенное к вашей учётной записи. Текущее допущение выделено ультрамарином, остальные можно закрыть — по одному или все сразу.</p>' +
            '</div>' +
            '<div class="f-count"><span class="f-count__l">других<br>устройств</span><span class="f-count__n" data-session-count>' + others.length + '</span></div>' +
          '</div>' +
          currentBlock +
          '<div class="f-journal__head">' +
            '<h2 class="f-journal__title">Прочие записи</h2>' +
            '<button type="button" class="f-btn f-btn--pink f-btn--sm" data-action="revoke-others">Завершить остальные</button>' +
          '</div>' +
          '<div class="f-journal__list">' + records + '</div>' +
          '<p class="f-empty" role="status">Других активных сессий нет. В журнале осталось только текущее устройство.</p>' +
          '<div class="f-sess__feedback" data-demo="sessions-feedback" role="status" aria-live="polite"></div>' +
          '<p class="f-honest">Маршруты: GET /api/auth/sessions и DELETE /api/auth/sessions/{sessionId}. «Завершить остальные» сохраняет текущую сессию; «Завершить» закрывает выбранную запись.</p>' +
        '</section>' +
      '</main>';

    return formPage('sessions', inner);
  }

  function formApi(ctx) {
    var counter = 0;
    var groups = ctx.api.groups.map(function (group, index) {
      var isPipe = group.id === 'pipeline';
      var countLabel = isPipe ? '1 сценарий · HTTP не подключён' : routeWord(group.routes.length);

      var routes = group.routes.map(function (route) {
        var key = String(route.method).toLowerCase();
        counter += 1;

        return '<article class="f-reg__route">' +
          '<div class="f-reg__top">' +
            '<span class="f-reg__no" aria-hidden="true">' + pad2(counter) + '</span>' +
            '<span class="f-m f-m--' + ctx.esc(key) + '">' + ctx.esc(route.method) + '</span>' +
            '<button type="button" class="f-copy" data-action="copy" data-copy="' + ctx.esc(route.path) + '" aria-label="Скопировать путь ' + ctx.esc(route.path) + '">' + ctx.esc(route.path) + '</button>' +
            '<h3 class="f-reg__title">' + ctx.esc(route.title) + '</h3>' +
          '</div>' +
          '<dl class="f-reg__meta">' +
            '<div class="f-reg__cell"><dt>Доступ</dt><dd>' + ctx.esc(route.access) + '</dd></div>' +
            '<div class="f-reg__cell"><dt>CSRF</dt><dd>' + ctx.esc(route.csrf) + '</dd></div>' +
            '<div class="f-reg__cell"><dt>Ответ</dt><dd>' + ctx.esc(route.success) + '</dd></div>' +
            '<div class="f-reg__cell"><dt>Ошибки</dt><dd>' + ctx.esc(route.errors) + '</dd></div>' +
          '</dl>' +
          (route.note ? '<p class="f-reg__note">' + ctx.esc(route.note) + '</p>' : '') +
          (route.tag ? '<span class="f-reg__tag">' + ctx.esc(route.tag) + '</span>' : '') +
        '</article>';
      }).join('');

      return '<section class="f-reg__group' + (isPipe ? ' f-reg__group--pipe' : '') + '" aria-label="' + ctx.esc(group.label) + '">' +
        '<div class="f-reg__grouphead">' +
          '<span class="f-reg__gno">Раздел ' + pad2(index + 1) + '</span>' +
          '<h2 class="f-reg__gtitle">' + ctx.esc(group.label) + '</h2>' +
          '<span class="f-reg__gcount">' + countLabel + '</span>' +
          '<p class="f-reg__gnote">' + ctx.esc(group.note) + '</p>' +
        '</div>' +
        routes +
      '</section>';
    }).join('');

    var inner =
      '<main class="f-wrap">' +
        '<section class="f-api" aria-label="Справочник API">' +
          '<div class="f-api__head">' +
            '<p class="f-kicker">API · реестр маршрутов</p>' +
            '<h1 class="f-api__title">Реестр маршрутов</h1>' +
            '<p class="f-api__sub">' + ctx.api.httpCount + ' HTTP-' + plural(ctx.api.httpCount, 'маршрут', 'маршрута', 'маршрутов') + ' и один сценарий CQRS. Записи идут по разделам; метод, путь, доступ, CSRF, ответ и ошибки — в графах каждой записи. Путь копируется нажатием.</p>' +
          '</div>' +
          groups +
        '</section>' +
      '</main>';

    return formPage('api', inner);
  }

  function renderForm(scenario, ctx) {
    if (scenario === 'overview') {
      return formOverview(ctx);
    }

    if (scenario === 'login') {
      return formLogin(ctx);
    }

    if (scenario === 'scan') {
      return formScan(ctx);
    }

    if (scenario === 'sessions') {
      return formSessions(ctx);
    }

    if (scenario === 'api') {
      return formApi(ctx);
    }

    return '';
  }

  /* ================= BLIND SPOT · рендер ================= */

  function blindLetters(text) {
    return text.split('').map(function (char) {
      if (char === ' ') {
        return '<span class="b-lt b-lt--space"> </span>';
      }

      return '<span class="b-lt">' + char + '</span>';
    }).join('');
  }

  function blindHeader(active) {
    var items = [
      ['overview', 'Обзор'],
      ['login', 'Вход'],
      ['scan', 'Проверка'],
      ['sessions', 'Сессии'],
      ['api', 'API']
    ];
    var nav = items.map(function (item) {
      var on = item[0] === active;

      return '<button type="button" class="b-nav__item' + (on ? ' is-on' : '') + '" data-go="' + item[0] + '"' + (on ? ' aria-current="page"' : '') + '>' + item[1] + '</button>';
    }).join('');

    return '<header class="b-top">' +
      '<button type="button" class="b-brand" data-go="overview" aria-label="Анонимайзер — к обзору"><span class="b-brand__mark" aria-hidden="true"></span><span>Анонимайзер</span></button>' +
      '<span class="b-top__meta">T5 · Слепое пятно</span>' +
    '</header>' +
    '<nav class="b-nav" aria-label="Сценарии концепции «Слепое пятно»">' + nav + '</nav>';
  }

  function blindFooter() {
    return '<footer class="b-foot"><span>Анонимайзер · Слепое пятно · T5</span><span>Дизайн-концепт · продукт в ранней разработке · данные синтетические</span></footer>';
  }

  function blindPage(active, inner) {
    return '<div class="b-root">' + blindHeader(active) + inner + blindFooter() + '</div>';
  }

  function blindFacts(ctx, items) {
    return '<dl class="b-facts">' + items.map(function (item) {
      return '<div class="b-facts__i"><dt>' + ctx.esc(item[0]) + '</dt><dd>' + ctx.esc(item[1]) + '</dd></div>';
    }).join('') + '</dl>';
  }

  function blindOverview(ctx) {
    var sample = ctx.sample;
    var counts = sample.counts;
    var cat = sample.categories;

    var chart =
      '<div class="b-chart" aria-hidden="true">' +
        '<div class="b-chart__top"><span>Таблица проверки</span><span>0.1 — 1.0</span></div>' +
        '<div class="b-chart__row"><span class="b-chart__opt b-chart__opt--1">' + blindLetters('ЛИШНЕЕ') + '</span><span class="b-chart__val">1.0</span></div>' +
        '<div class="b-chart__row"><span class="b-chart__opt b-chart__opt--2">' + blindLetters('НЕ ВИДНО') + '</span><span class="b-chart__val">0.7</span></div>' +
        '<div class="b-chart__row"><span class="b-chart__opt b-chart__opt--3">СМЫСЛ ЧИТАЕТСЯ</span><span class="b-chart__val">0.4</span></div>' +
        '<div class="b-chart__row"><span class="b-chart__opt b-chart__opt--4">ДОГОВОР № 17-Б</span><span class="b-chart__val">0.1</span></div>' +
        '<div class="b-chart__foot"><span class="b-chart__legend">лишнее исчезает</span><span>смысл читается</span></div>' +
      '</div>';

    var visible =
      '<section class="b-visible" aria-label="Что остаётся видимым">' +
        '<article class="b-vis">' +
          '<p class="b-vis__label">Видно</p>' +
          '<h2 class="b-vis__word">Смысл</h2>' +
          '<ul class="b-vis__list">' +
            '<li class="b-vis__item"><span>Текст договора и его структура</span><span class="b-vis__n">читается</span></li>' +
            '<li class="b-vis__item"><span>Пункты, суммы, реквизиты сторон</span><span class="b-vis__n">на месте</span></li>' +
            '<li class="b-vis__item"><span>Формат документа</span><span class="b-vis__n">сохранён</span></li>' +
          '</ul>' +
          '<p class="b-vis__note">Это увидит внешний ИИ после обратимой замены.</p>' +
        '</article>' +
        '<article class="b-vis b-vis--dark">' +
          '<p class="b-vis__label">Не видно</p>' +
          '<h2 class="b-vis__word">Лишнее</h2>' +
          '<ul class="b-vis__list">' +
            '<li class="b-vis__item"><span>' + ctx.esc(cat.phone) + '</span><span class="b-vis__n">' + counts.phone + '</span></li>' +
            '<li class="b-vis__item"><span>' + ctx.esc(cat.email) + '</span><span class="b-vis__n">' + counts.email + '</span></li>' +
            '<li class="b-vis__item"><span>' + ctx.esc(cat.inn) + '</span><span class="b-vis__n">' + counts.inn + '</span></li>' +
          '</ul>' +
          '<p class="b-vis__note">На примере синтетического договора: ' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + ' заменяются маркерами.</p>' +
        '</article>' +
      '</section>';

    var inner =
      '<main class="b-wrap">' +
        '<section class="b-hero" aria-label="Обзор «Слепого пятна»">' +
          '<div class="b-hero__copy">' +
            '<p class="b-kicker">Проверка остроты документа</p>' +
            '<h1 class="b-hero__title">Проверьте, что <span class="b-hero__accent">лишнего</span> не видно.</h1>' +
            '<p class="b-hero__say">Анонимайзер находит персональные данные в документе, заменяет их обратимыми маркерами и возвращает оригиналы после ответа ИИ. <strong>Читается смысл — не лишнее.</strong></p>' +
            '<div class="b-actions">' +
              '<button type="button" class="b-btn b-btn--blue" data-go="scan">Проверить документ</button>' +
              '<button type="button" class="b-btn b-btn--ghost" data-go="login">Войти</button>' +
            '</div>' +
            '<p class="b-hero__micro">Self-hosted · документы остаются в вашем контуре</p>' +
          '</div>' +
          chart +
        '</section>' +
        visible +
      '</main>';

    return blindPage('overview', inner);
  }

  function blindLogin(ctx) {
    var visual =
      '<div class="b-login__visual">' +
        '<span class="b-login__glow" aria-hidden="true"></span>' +
        '<div class="b-login__vtop"><span>Кабинет · вход</span><span>0.1 — 1.0</span></div>' +
        '<div class="b-vchart" aria-hidden="true">' +
          '<span class="b-vchart__row b-vchart__row--1">' + blindLetters('ВХОД') + '</span>' +
          '<span class="b-vchart__row b-vchart__row--2">' + blindLetters('БЕЗ ЛИШНЕГО') + '</span>' +
          '<span class="b-vchart__row b-vchart__row--3">Почта · пароль · сессия</span>' +
        '</div>' +
        '<p class="b-vchart__note">Спокойный вход в рабочую комнату. Всё, что нужно для проверки документа, — на вашем сервере.</p>' +
      '</div>';

    var panel =
      '<div class="b-login__panel">' +
        '<p class="b-kicker">Вход в систему</p>' +
        '<h1 class="b-login__title">Проверьте доступ</h1>' +
        '<p class="b-login__say">Почта и пароль — и вы снова в работе. Сессия остаётся на вашем сервере, как и документы.</p>' +
        '<form class="b-form" data-demo="login" novalidate>' +
          '<label class="b-field">' +
            '<span class="b-field__cap">Почта</span>' +
            '<input name="email" type="email" value="' + ctx.esc(ctx.demo.email) + '" autocomplete="off" inputmode="email" spellcheck="false" placeholder="name@example.test">' +
          '</label>' +
          '<div class="b-field b-field--pass">' +
            '<label class="b-field__box">' +
              '<span class="b-field__cap">Пароль</span>' +
              '<input name="password" type="password" value="' + ctx.esc(ctx.demo.password) + '" autocomplete="off" placeholder="Пароль">' +
            '</label>' +
            '<button type="button" class="b-reveal" data-toggle-password aria-pressed="false">Показать</button>' +
          '</div>' +
          '<div class="b-feedback" data-demo="login-feedback" role="status" aria-live="polite"></div>' +
          '<button type="submit" class="b-btn b-btn--blue b-submit">Войти</button>' +
        '</form>' +
        '<p class="b-login__hint">Демо-режим: значения уже в полях, запрос не покидает страницу. На неверные данные сервер отвечает одинаково — без подсказок, существует ли почта.</p>' +
        '<p class="b-login__tech">POST /api/auth/login · CSRF · cookie сессии · ответ { id, email, role }</p>' +
      '</div>';

    var inner =
      '<main class="b-wrap">' +
        '<section class="b-login" aria-label="Вход в систему">' +
          '<div class="b-login__card">' + visual + panel + '</div>' +
        '</section>' +
      '</main>';

    return blindPage('login', inner);
  }

  function blindScan(ctx) {
    var sample = ctx.sample;
    var counts = sample.counts;

    var rows = mapLines(sample.lines, function (html, index) {
      return '<div class="b-sheet__row">' +
        '<span class="b-sheet__no" aria-hidden="true">' + pad2(index + 1) + '</span>' +
        '<p class="b-sheet__line">' + html + '</p>' +
      '</div>';
    });

    var list = sample.findings.map(function (item, index) {
      return '<li class="b-find" data-cat="' + ctx.esc(item.cat) + '">' +
        '<span class="b-find__no" aria-hidden="true">' + pad2(index + 1) + '</span>' +
        '<span class="b-find__main">' +
          '<span class="b-find__cat">' + ctx.esc(item.label) + '</span>' +
          '<span class="b-find__val">' + ctx.esc(item.value) + '</span>' +
        '</span>' +
        '<span class="b-find__coord"><span>start ' + item.start + '</span><span>length ' + item.length + '</span></span>' +
      '</li>';
    }).join('');

    var sheet =
      '<div class="b-sheet">' +
        '<span class="b-beam" aria-hidden="true"></span>' +
        '<div class="b-sheet__meta"><span>Проверочная таблица</span><span>' + sample.lines.length + ' ' + plural(sample.lines.length, 'строка', 'строки', 'строк') + ' · синтетика</span></div>' +
        '<h2 class="b-sheet__title">' + ctx.esc(sample.title) + '</h2>' +
        '<p class="b-sheet__sub">' + ctx.esc(sample.subtitle) + '</p>' +
        '<div class="b-sheet__text">' + rows + '</div>' +
        '<div class="b-sheet__foot"><span>Коралловым — находки</span><span>Они растворяются к концу строки</span></div>' +
      '</div>';

    var protocol =
      '<aside class="b-log" aria-label="Протокол проверки">' +
        '<div class="b-log__head">' +
          '<h2 class="b-log__title">Протокол проверки</h2>' +
          '<div class="b-total"><span class="b-total__n">' + counts.total + '</span><span class="b-total__l">' + plural(counts.total, 'находка', 'находки', 'находок') + '</span></div>' +
        '</div>' +
        '<div class="b-pills" role="group" aria-label="Фильтр находок по категориям">' +
          scanFilters(ctx, 'b-pill', { all: 'Все', phone: 'Телефоны', email: 'Почта', inn: 'ИНН' }) +
        '</div>' +
        '<ul class="b-log__list">' + list + '</ul>' +
        '<p class="b-log__sum">Итого: ' + counts.total + ' ' + plural(counts.total, 'находка', 'находки', 'находок') + '. ' + countsLine(sample) + '.</p>' +
        '<div class="b-log__actions">' +
          '<button type="button" class="b-btn b-btn--blue" data-action="scan">Проверить ещё раз</button>' +
          '<p class="b-log__next">Дальше — ваше решение по каждой находке: оставить как есть или заменить обратимым маркером.</p>' +
        '</div>' +
        '<p class="b-honest">ScanText · CQRS-конвейер · HTTP-маршрута пока нет. В протоколе значения видны целиком, в тексте они намеренно растворяются; документ синтетический, координаты даны в единицах UTF-16.</p>' +
      '</aside>';

    var inner =
      '<main class="b-wrap">' +
        '<section class="b-scan filter-all" data-scan-root aria-label="Рабочее место проверки текста">' +
          '<div class="b-scan__head">' +
            '<p class="b-kicker">Проверка текста · ScanText · CQRS-конвейер</p>' +
            '<h1 class="b-scan__title">Проверочная таблица</h1>' +
            '<p class="b-scan__sub">Договор перед вами. Персональные данные помечены коралловым и растворяются к концу фрагмента — так выглядит документ, из которого лишнее уже уходит. Полные значения и координаты — в протоколе справа.</p>' +
          '</div>' +
          '<div class="b-scan__body">' + sheet + protocol + '</div>' +
        '</section>' +
      '</main>';

    return blindPage('scan', inner);
  }

  function blindSessions(ctx) {
    var cur = currentSession(ctx.sessions);
    var others = otherSessions(ctx.sessions);

    var currentBlock = cur
      ? '<article class="b-current">' +
          '<div class="b-current__top">' +
            '<span class="b-chipnow">Сейчас · это устройство</span>' +
            '<span class="b-current__reg">Текущая сессия</span>' +
          '</div>' +
          '<h2 class="b-current__device">' + ctx.esc(cur.device) + '</h2>' +
          blindFacts(ctx, [
            ['Место', cur.place],
            ['IP', cur.ip],
            ['Создана', cur.createdLabel],
            ['Активность', cur.activityLabel],
            ['Истекает', cur.expiresLabel]
          ]) +
          '<p class="b-current__note">Текущая сессия не завершается из этого списка: она подтверждает, что доступ есть именно у вас.</p>' +
        '</article>'
      : '';

    var rows = others.map(function (item, index) {
      return '<article class="b-device" data-session-row data-session-id="' + ctx.esc(item.id) + '">' +
        '<span class="b-device__no" aria-hidden="true">' + pad2(index + 2) + '</span>' +
        '<div class="b-device__body">' +
          '<h3 class="b-device__name">' + ctx.esc(item.device) + '</h3>' +
          blindFacts(ctx, [
            ['Место', item.place],
            ['IP', item.ip],
            ['Создана', item.createdLabel],
            ['Активность', item.activityLabel],
            ['Истекает', item.expiresLabel]
          ]) +
        '</div>' +
        '<button type="button" class="b-btn b-btn--ghost b-btn--sm b-device__act" data-action="revoke-session">Завершить</button>' +
      '</article>';
    }).join('');

    var inner =
      '<main class="b-wrap">' +
        '<section class="b-sessions" data-sessions-root aria-label="Активные сессии">' +
          '<div class="b-sess__head">' +
            '<div>' +
              '<p class="b-kicker">Сессии · устройства с доступом</p>' +
              '<h1 class="b-sess__title">Сессии</h1>' +
              '<p class="b-sess__sub">Устройства, которые сейчас видят вашу учётную запись. Текущее отмечено электрическим синим, остальные можно завершить по одному или все сразу.</p>' +
            '</div>' +
            '<div class="b-count"><span class="b-count__n" data-session-count>' + others.length + '</span><span class="b-count__l">других устройств</span><span class="b-count__ruler" aria-hidden="true"></span></div>' +
          '</div>' +
          currentBlock +
          '<div class="b-others__head">' +
            '<h2 class="b-others__title">Другие устройства</h2>' +
            '<button type="button" class="b-btn b-btn--dark b-btn--sm" data-action="revoke-others">Завершить остальные</button>' +
          '</div>' +
          '<div class="b-list">' + rows + '</div>' +
          '<p class="b-empty" role="status">Других активных сессий нет. В списке осталось только это устройство.</p>' +
          '<div class="b-sess__feedback" data-demo="sessions-feedback" role="status" aria-live="polite"></div>' +
          '<p class="b-honest">Маршруты: GET /api/auth/sessions и DELETE /api/auth/sessions/{sessionId}. «Завершить остальные» сохраняет текущую сессию; «Завершить» отзывает выбранную.</p>' +
        '</section>' +
      '</main>';

    return blindPage('sessions', inner);
  }

  function blindApi(ctx) {
    var counter = 0;
    var groups = ctx.api.groups.map(function (group) {
      var isPipe = group.id === 'pipeline';
      var countLabel = isPipe ? '1 сценарий · HTTP не подключён' : routeWord(group.routes.length);

      var routes = group.routes.map(function (route) {
        var key = String(route.method).toLowerCase();
        counter += 1;

        return '<article class="b-route">' +
          '<span class="b-route__no" aria-hidden="true">' + pad2(counter) + '</span>' +
          '<div class="b-route__body">' +
            '<div class="b-route__head">' +
              '<span class="b-m b-m--' + ctx.esc(key) + '">' + ctx.esc(route.method) + '</span>' +
              '<button type="button" class="b-copy" data-action="copy" data-copy="' + ctx.esc(route.path) + '" aria-label="Скопировать путь ' + ctx.esc(route.path) + '">' + ctx.esc(route.path) + '</button>' +
            '</div>' +
            '<h3 class="b-route__title">' + ctx.esc(route.title) + '</h3>' +
            '<dl class="b-route__meta">' +
              '<div class="b-route__cell"><dt>Доступ</dt><dd>' + ctx.esc(route.access) + '</dd></div>' +
              '<div class="b-route__cell"><dt>CSRF</dt><dd>' + ctx.esc(route.csrf) + '</dd></div>' +
              '<div class="b-route__cell"><dt>Ответ</dt><dd>' + ctx.esc(route.success) + '</dd></div>' +
              '<div class="b-route__cell"><dt>Ошибки</dt><dd>' + ctx.esc(route.errors) + '</dd></div>' +
            '</dl>' +
            (route.note ? '<p class="b-route__note">' + ctx.esc(route.note) + '</p>' : '') +
            (route.tag ? '<span class="b-route__tag">' + ctx.esc(route.tag) + '</span>' : '') +
          '</div>' +
        '</article>';
      }).join('');

      return '<section class="b-group' + (isPipe ? ' b-group--pipe' : '') + '" aria-label="' + ctx.esc(group.label) + '">' +
        '<div class="b-group__head">' +
          '<h2 class="b-group__label">' + ctx.esc(group.label) + '</h2>' +
          '<span class="b-group__count">' + countLabel + '</span>' +
          '<p class="b-group__note">' + ctx.esc(group.note) + '</p>' +
        '</div>' +
        routes +
      '</section>';
    }).join('');

    var inner =
      '<main class="b-wrap">' +
        '<section class="b-api" aria-label="Справочник API">' +
          '<div class="b-api__head">' +
            '<div class="b-api__headtext">' +
              '<p class="b-kicker">API · шкала интерфейса</p>' +
              '<h1 class="b-api__title">Шкала API</h1>' +
              '<p class="b-api__sub">' + ctx.api.httpCount + ' HTTP-' + plural(ctx.api.httpCount, 'маршрут', 'маршрута', 'маршрутов') + ' и один сценарий CQRS. Каждая запись — деление шкалы: метод, путь, доступ, CSRF, ответ и ошибки. Путь копируется нажатием, а ScanText отмечен отдельно: HTTP-маршрута у него пока нет.</p>' +
            '</div>' +
            '<div class="b-measure"><span class="b-measure__n">' + ctx.api.httpCount + '</span><span class="b-measure__l">HTTP-маршрута<br>+ ScanText в CQRS</span><span class="b-measure__ruler" aria-hidden="true"></span></div>' +
          '</div>' +
          groups +
        '</section>' +
      '</main>';

    return blindPage('api', inner);
  }

  function renderBlindspot(scenario, ctx) {
    if (scenario === 'overview') {
      return blindOverview(ctx);
    }

    if (scenario === 'login') {
      return blindLogin(ctx);
    }

    if (scenario === 'scan') {
      return blindScan(ctx);
    }

    if (scenario === 'sessions') {
      return blindSessions(ctx);
    }

    if (scenario === 'api') {
      return blindApi(ctx);
    }

    return '';
  }

  /* ============================================================
   * Сборка пакета.
   * ============================================================ */
  var CSS = [CSS_STRIKE, CSS_DARKROOM, CSS_TRANSIT, CSS_FORM, CSS_BLINDSPOT].join('\n');

  var concepts = [
    {
      id: 'strike',
      group: 'taste',
      number: 'T1',
      name: 'Вычерк',
      latin: 'STRIKE',
      thesis: 'Костяная бумага, чёрная краска и сигнальная плашка, которая вычёркивает лишнее, но оставляет смысл читаемым.',
      approach: 'Плакатная типографика Oswald превращает персональные данные в вымарки: на обложке плашка закрывает слово «лишнее», в проверке — найденные фрагменты, а API собран как алфавитный указатель методов. Ритм задают плотные поля, жирные линейки и один сигнальный оранжевый.',
      palette: ['#EFEADE', '#101010', '#FF4A1F', '#545048'],
      fonts: 'Oswald · Golos Text · JetBrains Mono',
      render: renderStrike
    },
    {
      id: 'darkroom',
      group: 'taste',
      number: 'T2',
      name: 'Тёмная комната',
      latin: 'DARKROOM',
      thesis: 'Документ проявляется на тёплой бумаге под красным светом: лишнее проступает, смысл остаётся читаемым.',
      approach: 'Тёмный стол фотолаборатории, safelight и медленная полоса проявки ведут взгляд к тёплому отпечатку договора. Playfair Display держит драматургию заголовков, Onest — спокойные формы и списки, а красным отмечено только то, что стоит скрыть.',
      palette: ['#0C0A09', '#E23A2E', '#F2E7D2', '#B9A794'],
      fonts: 'Playfair Display · Onest · JetBrains Mono',
      render: renderDarkroom
    },
    {
      id: 'transit',
      group: 'taste',
      number: 'T3',
      name: 'Транзит',
      latin: 'TRANSIT',
      thesis: 'Документ уезжает внешнему ИИ, а имена остаются на границе — как на таможне, только без очереди.',
      approach: 'Hero — огромное split-flap табло с маршрутом «ВЫ → ВНЕШНИЙ ИИ»; Unbounded держит диспетчерские заголовки, JetBrains Mono — табло и маршруты. Вход собран как пропускной пункт, проверка — как манифест с отметками, а API — как маршрутный указатель с фильтром по линиям.',
      palette: ['#081324', '#FFB020', '#9FB8D0', '#EEF3F8'],
      fonts: 'Unbounded · JetBrains Mono · Golos Text',
      render: renderTransit
    },
    {
      id: 'form',
      group: 'taste',
      number: 'T4',
      name: 'Бланк',
      latin: 'FORM',
      thesis: 'Официальный бланк на мятной копирке: «Личное изъято · Смысл заверен» — и ни одной лишней канцелярской шутки.',
      approach: 'Обложка собрана как «Форма № 0» с графами, подписью человека и двумя розовыми печатями-плашками. Дальше один язык ведёт акт проверки, журнал допуска и реестр маршрутов: Literata задаёт документную строгость, ультрамариновые чернила — доверие, розовые плашки отмечают решения и предупреждения.',
      palette: ['#D9EBE1', '#1B2BA8', '#F6418F', '#16213A'],
      fonts: 'Literata · Golos Text · JetBrains Mono',
      render: renderForm
    },
    {
      id: 'blindspot',
      group: 'taste',
      number: 'T5',
      name: 'Слепое пятно',
      latin: 'BLIND SPOT',
      thesis: 'Оптометрическая таблица, в которой «лишнее» тает к концу строки, а смысл остаётся резким.',
      approach: 'Герой построен как проверочная таблица: огромные буквы убывают к низу, последние буквы «лишнего» и «не видно» растворяются, а «смысл читается» набран электрическим синим. Дальше приём работает как система: в проверке ПДн тают в самом тексте, сессии и API стоят на крупной шкале, вход — спокойный клинический кабинет.',
      palette: ['#F5F7FB', '#0A0E14', '#1C3DFF', '#FF5A45'],
      fonts: 'Unbounded · Onest · JetBrains Mono',
      render: renderBlindspot
    }
  ];

  window.AnonymizerPacks.push({
    group: 'taste',
    skill: 'design-taste-frontend',
    label: 'Вкус и арт-дирекшн',
    css: CSS,
    concepts: concepts
  });
})();
