/*
 * Impeccable · пять материально разных концептов для витрины «Анонимайзер».
 * Обычный браузерный скрипт: регистрирует пакет в window.AnonymizerPacks.
 * Вся графика — авторский HTML/CSS/inline SVG. Внешних ресурсов нет.
 * Демо-данные берутся из ctx (kit.js) и являются синтетическими.
 */
(function () {
  'use strict';

  window.AnonymizerPacks = window.AnonymizerPacks || [];

  var SCENARIOS = [
    { id: 'overview', label: 'Обзор' },
    { id: 'login', label: 'Вход' },
    { id: 'scan', label: 'Проверка' },
    { id: 'sessions', label: 'Сессии' },
    { id: 'api', label: 'API' }
  ];

  var GROUP_SHORT = {
    all: 'Все',
    auth: 'Вход',
    users: 'Люди',
    sessions: 'Сессии',
    email: 'Почта',
    health: 'Диагностика',
    pipeline: 'ScanText'
  };

  function pad2(value) {
    return (value < 10 ? '0' : '') + value;
  }

  function esc(ctx, value) {
    return ctx.esc(String(value == null ? '' : value));
  }

  // Заменяет каждую отметку <mark> в готовом HTML документа, сохраняя её обёртку.
  function mapMarks(html, fn) {
    return html.replace(/<mark class="ent ent-([a-z]+)" data-cat="([a-z]+)" data-finding="(f\d+)">([\s\S]*?)<\/mark>/g, function (all, cat, cat2, fid, inner) {
      return fn(cat, fid, inner);
    });
  }

  // Детерминированный генератор для пиксельных полей: одинаковый рисунок при каждом рендере.
  function rng(seed) {
    var state = seed >>> 0;

    return function () {
      state = (state + 0x6D2B79F5) >>> 0;
      var t = state;
      t = Math.imul(t ^ (t >>> 15), t | 1);
      t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }

  function seedOf(text) {
    var hash = 2166136261;

    for (var i = 0; i < text.length; i += 1) {
      hash ^= text.charCodeAt(i);
      hash = Math.imul(hash, 16777619);
    }

    return hash >>> 0;
  }

  // Условные показания «прибора» тепловой концепции: демо-значения, не характеристика продукта.
  function heatOf(cat) {
    if (cat === 'inn') {
      return 94;
    }

    if (cat === 'phone') {
      return 81;
    }

    return 68;
  }

  function navTabs(active, cls) {
    return SCENARIOS.map(function (item) {
      var on = item.id === active;
      return '<button type="button" class="' + cls + (on ? ' is-active' : '') + '" data-go="' + item.id + '"' + (on ? ' aria-current="page"' : '') + '>' + item.label + '</button>';
    }).join('');
  }

  /* ====================================================================== */
  /*  I1 · НИТЬ / THREAD                                                    */
  /* ====================================================================== */

  var CSS_THREAD = `
    .c-thread {
      --th-linen: #EEE6D6;
      --th-paper: #FAF5EA;
      --th-ink: #1E1C19;
      --th-soft: #57503F;
      --th-red: #B3261E;
      --th-red-deep: #8C1A14;
      --th-indigo: #203B63;
      --th-hair: rgba(30, 28, 25, .16);
      position: relative;
      overflow: hidden;
      background-color: var(--th-linen);
      background-image:
        radial-gradient(110% 70% at 10% 0%, rgba(255, 251, 240, .9), rgba(255, 251, 240, 0) 60%),
        radial-gradient(90% 60% at 100% 20%, rgba(214, 198, 168, .35), rgba(214, 198, 168, 0) 65%),
        repeating-linear-gradient(90deg, rgba(72, 58, 34, .045) 0 1px, transparent 1px 4px),
        repeating-linear-gradient(0deg, rgba(72, 58, 34, .05) 0 1px, transparent 1px 3px);
      color: var(--th-ink);
      font-family: 'Onest Variable', system-ui, -apple-system, 'Segoe UI', sans-serif;
      font-size: 16px;
      line-height: 1.55;
      text-align: left;
      -webkit-font-smoothing: antialiased;
    }
    .c-thread button { font: inherit; color: inherit; background: none; border: 0; border-radius: 0; margin: 0; padding: 0; cursor: pointer; text-align: inherit; letter-spacing: inherit; }
    .c-thread input { font: inherit; color: inherit; }
    .c-thread h1, .c-thread h2, .c-thread h3, .c-thread p, .c-thread ol, .c-thread ul, .c-thread dl, .c-thread dd, .c-thread dt, .c-thread figure { margin: 0; padding: 0; }
    .c-thread ol, .c-thread ul { list-style: none; }
    .c-thread code { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; }
    .c-thread .th-mono { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: -.01em; }
    .c-thread button:focus-visible, .c-thread input:focus-visible, .c-thread summary:focus-visible { outline: 2px solid var(--th-indigo); outline-offset: 3px; border-radius: 2px; }
    .c-thread [hidden] { display: none !important; }
    .c-thread .th-wrap { position: relative; padding-left: clamp(20px, 4.2cqw, 60px); padding-right: clamp(20px, 4.2cqw, 60px); }

    @keyframes th-draw { from { stroke-dashoffset: 1; } to { stroke-dashoffset: 0; } }
    @keyframes th-sweep { 0% { top: -8%; opacity: 0; } 14% { opacity: 1; } 86% { opacity: 1; } 100% { top: 102%; opacity: 0; } }
    @keyframes th-spin { to { transform: rotate(360deg); } }
    @keyframes th-glow { 0% { opacity: .35; } 100% { opacity: 1; } }

    /* --- Шапка и стежки навигации --- */
    .c-thread .th-top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px 28px; padding-top: 22px; padding-bottom: 14px; border-bottom: 1px solid var(--th-hair); }
    .c-thread .th-brand { display: inline-flex; align-items: center; gap: 10px; font-family: 'Literata Variable', Georgia, 'Times New Roman', serif; font-weight: 800; font-size: 21px; letter-spacing: -.015em; line-height: 1; }
    .c-thread .th-brandmark { width: 30px; height: 30px; flex: none; color: var(--th-red); }
    .c-thread .th-nav { display: flex; flex-wrap: wrap; align-items: center; gap: 2px clamp(12px, 1.9cqw, 26px); }
    .c-thread .th-tab { position: relative; padding: 8px 1px 9px; font-size: 14.5px; font-weight: 500; color: var(--th-soft); }
    .c-thread .th-tab::after { content: ""; position: absolute; left: 0; right: 0; bottom: 0; height: 3px; background-image: repeating-linear-gradient(90deg, var(--th-red) 0 6px, transparent 6px 10px); opacity: 0; transform: scaleX(.35); transform-origin: left center; transition: opacity .25s ease, transform .25s ease; }
    .c-thread .th-tab:hover { color: var(--th-ink); }
    .c-thread .th-tab:hover::after, .c-thread .th-tab.is-active::after { opacity: 1; transform: none; }
    .c-thread .th-tab.is-active { color: var(--th-ink); font-weight: 600; }

    /* --- Кнопки --- */
    .c-thread .th-btn { display: inline-flex; align-items: center; justify-content: center; gap: 10px; font-size: 15px; font-weight: 600; line-height: 1.2; letter-spacing: .005em; transition: background-color .2s ease, color .2s ease, border-color .2s ease, transform .2s ease, box-shadow .2s ease; }
    .c-thread .th-btn-primary { padding: 15px 24px; background: var(--th-red); color: #FFF9EF; border: 1px solid var(--th-red); border-radius: 3px; box-shadow: 0 14px 22px -16px rgba(110, 18, 12, .85); }
    .c-thread .th-btn-primary:hover { background: var(--th-red-deep); border-color: var(--th-red-deep); transform: translateY(-1px); }
    .c-thread .th-btn-primary:active { transform: translateY(0); }
    .c-thread .th-btn-primary span[aria-hidden="true"] { display: inline-block; transition: transform .2s ease; }
    .c-thread .th-btn-primary:hover span[aria-hidden="true"] { transform: translateX(3px); }
    .c-thread .th-btn-ghost { padding: 12px 2px; color: var(--th-ink); border-bottom: 1.5px solid var(--th-ink); border-radius: 0; }
    .c-thread .th-btn-ghost:hover { color: var(--th-red); border-color: var(--th-red); }
    .c-thread .th-btn-line { padding: 10px 16px; border: 1px solid rgba(30, 28, 25, .45); border-radius: 3px; color: var(--th-ink); font-size: 14px; background: transparent; }
    .c-thread .th-btn-line:hover { border-color: var(--th-red); color: var(--th-red); background: rgba(250, 245, 234, .6); }

    /* --- Обзор: первый экран --- */
    .c-thread .th-hero { display: grid; grid-template-columns: minmax(0, 1.12fr) minmax(0, .88fr); gap: clamp(28px, 4.6cqw, 72px); align-items: center; padding-top: clamp(34px, 4.6cqw, 66px); padding-bottom: clamp(38px, 4.6cqw, 64px); }
    .c-thread .th-h1 { font-family: 'Literata Variable', Georgia, 'Times New Roman', serif; font-weight: 800; font-size: clamp(44px, 7.5cqw, 110px); line-height: .93; letter-spacing: -.035em; color: var(--th-ink); }
    .c-thread .th-h1-line { display: block; white-space: nowrap; }
    .c-thread .th-h1-red { display: flex; align-items: center; gap: .1em; color: var(--th-red); }
    .c-thread .th-needle { width: .92em; height: auto; flex: none; margin-left: .04em; }
    .c-thread .th-subline { display: flex; align-items: center; gap: 12px; margin-top: clamp(14px, 1.6cqw, 22px); font-family: 'Literata Variable', Georgia, serif; font-weight: 500; font-size: clamp(19px, 2.05cqw, 28px); line-height: 1.25; letter-spacing: -.01em; color: var(--th-ink); }
    .c-thread .th-subline::before { content: ""; width: 34px; height: 3px; flex: none; background-image: repeating-linear-gradient(90deg, var(--th-red) 0 6px, transparent 6px 10px); }
    .c-thread .th-deck { margin-top: clamp(16px, 1.8cqw, 24px); max-width: 47ch; font-size: clamp(16px, 1.35cqw, 18.5px); line-height: 1.62; color: var(--th-soft); }
    .c-thread .th-cta { display: flex; flex-wrap: wrap; align-items: center; gap: 14px 24px; margin-top: clamp(22px, 2.4cqw, 32px); }
    .c-thread .th-cta-tight { margin-top: 0; }
    .c-thread .th-stitchnote { margin-top: 18px; font-size: 13px; line-height: 1.5; color: var(--th-soft); }

    /* --- Пластина с документом и нить-позвоночник --- */
    .c-thread .th-plate { position: relative; padding-left: clamp(26px, 2.8cqw, 42px); min-width: 0; }
    .c-thread .th-spine { position: absolute; left: 0; top: -22px; width: clamp(26px, 2.8cqw, 42px); height: calc(100% + 44px); overflow: visible; pointer-events: none; color: var(--th-red); }
    .c-thread .th-spine path { fill: none; stroke: currentColor; stroke-width: 2.2; stroke-linecap: round; vector-effect: non-scaling-stroke; stroke-dasharray: 1; stroke-dashoffset: 0; animation: th-draw 1.5s cubic-bezier(.3, .7, .2, 1) both; }
    .c-thread .th-sheet { position: relative; background: var(--th-paper); border: 1px solid rgba(30, 28, 25, .12); border-radius: 2px; padding: clamp(20px, 2.3cqw, 30px); box-shadow: 0 22px 38px -26px rgba(46, 32, 12, .5); }
    .c-thread .th-sheet-head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 6px 12px; padding-bottom: 12px; margin-bottom: 14px; border-bottom: 1px solid rgba(30, 28, 25, .14); position: relative; z-index: 1; }
    .c-thread .th-sheet-kind { font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(17px, 1.5cqw, 20px); letter-spacing: -.01em; line-height: 1.2; }
    .c-thread .th-sheet-no { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .03em; color: var(--th-soft); }
    .c-thread .th-doc-text { position: relative; z-index: 1; font-family: 'Literata Variable', Georgia, 'Times New Roman', serif; font-size: clamp(16px, 1.32cqw, 18.5px); line-height: 1.74; color: var(--th-ink); overflow-wrap: anywhere; }
    .c-thread .th-doc-text .ent { position: relative; padding: 0 1px 3px; font-weight: 600; border-radius: 1px; background-repeat: repeat-x; background-position: left bottom; background-size: 100% 3px; transition: opacity .25s ease; }
    .c-thread .th-doc-text .ent-phone { color: var(--th-red); background-color: rgba(179, 38, 30, .055); background-image: repeating-linear-gradient(90deg, var(--th-red) 0 5px, transparent 5px 8px); }
    .c-thread .th-doc-text .ent-email { color: var(--th-indigo); background-color: rgba(32, 59, 99, .055); background-image: repeating-linear-gradient(90deg, var(--th-indigo) 0 5px, transparent 5px 8px); }
    .c-thread .th-doc-text .ent-inn { color: var(--th-ink); background-color: rgba(30, 28, 25, .05); background-image: repeating-linear-gradient(90deg, var(--th-ink) 0 2px, transparent 2px 5px); }
    .c-thread .th-tag { display: inline-block; position: relative; top: -.32em; margin-left: 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; line-height: 1; vertical-align: baseline; letter-spacing: -.03em; }
    .c-thread .th-sheet-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 10px; margin-top: 16px; padding-top: 12px; border-top: 1px dashed rgba(30, 28, 25, .22); font-size: 12.5px; color: var(--th-soft); position: relative; z-index: 1; }
    .c-thread .th-reg { position: relative; margin-top: 24px; }
    .c-thread .th-reghead { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 4px 12px; margin-bottom: 8px; }
    .c-thread .th-reghead h2 { font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: 18px; letter-spacing: -.01em; line-height: 1.2; }
    .c-thread .th-reghead > span { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; color: var(--th-soft); letter-spacing: .02em; }
    .c-thread .th-regrow { display: grid; grid-template-columns: 30px minmax(0, 1fr); column-gap: 10px; align-items: start; padding: 9px 0; border-bottom: 1px dashed rgba(30, 28, 25, .2); }
    .c-thread .th-regrow:first-child { border-top: 1px solid rgba(30, 28, 25, .22); }
    .c-thread .th-regno { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; color: var(--th-red); padding-top: 2px; }
    .c-thread .th-regval { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; font-weight: 500; color: var(--th-ink); overflow-wrap: anywhere; line-height: 1.45; }
    .c-thread .th-regmeta { font-size: 12.5px; color: var(--th-soft); line-height: 1.45; margin-top: 2px; }
    .c-thread .th-regmeta b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-weight: 600; color: var(--th-ink); }

    /* --- Три стежка продукта --- */
    .c-thread .th-principles { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); border-top: 1px solid rgba(30, 28, 25, .28); border-bottom: 1px solid rgba(30, 28, 25, .28); }
    .c-thread .th-pr { padding: clamp(22px, 2.4cqw, 34px) clamp(18px, 2.6cqw, 38px) clamp(24px, 2.6cqw, 36px); border-left: 1px dashed rgba(30, 28, 25, .24); }
    .c-thread .th-pr:first-child { border-left: 0; padding-left: 0; }
    .c-thread .th-pr:last-child { padding-right: 0; }
    .c-thread .th-prhead { display: flex; align-items: baseline; gap: 12px; margin-bottom: 12px; }
    .c-thread .th-prnum { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; color: var(--th-red); letter-spacing: .04em; }
    .c-thread .th-prtitle { font-family: 'Literata Variable', Georgia, serif; font-size: clamp(22px, 2.1cqw, 29px); font-weight: 700; letter-spacing: -.02em; line-height: 1.1; }
    .c-thread .th-prtext { font-size: 15px; line-height: 1.62; color: var(--th-soft); max-width: 34ch; }

    /* --- Финальная строка обзора --- */
    .c-thread .th-close { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 20px 40px; padding-top: clamp(30px, 3.8cqw, 52px); padding-bottom: clamp(34px, 4cqw, 56px); }
    .c-thread .th-closeh { font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(32px, 4.2cqw, 58px); line-height: 1.02; letter-spacing: -.03em; max-width: 15ch; }
    .c-thread .th-closeh em { font-style: normal; color: var(--th-red); }
    .c-thread .th-closeside { max-width: 38ch; }
    .c-thread .th-closetext { font-size: 15.5px; line-height: 1.6; color: var(--th-soft); margin-bottom: 16px; }
    .c-thread .th-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 8px 24px; padding-top: 20px; padding-bottom: 26px; border-top: 1px solid rgba(30, 28, 25, .2); font-size: 12.5px; color: var(--th-soft); }

    /* --- Общие заголовки внутренних экранов --- */
    .c-thread .th-h2 { font-family: 'Literata Variable', Georgia, serif; font-weight: 800; font-size: clamp(38px, 5.6cqw, 84px); line-height: .95; letter-spacing: -.035em; color: var(--th-ink); }
    .c-thread .th-h2 em { font-style: normal; color: var(--th-red); }
    .c-thread .th-lead { margin-top: 16px; font-size: clamp(16px, 1.35cqw, 18px); line-height: 1.62; color: var(--th-soft); max-width: 50ch; }

    /* --- Вход --- */
    .c-thread .th-login { display: grid; grid-template-columns: minmax(0, 1.05fr) minmax(0, .82fr); gap: clamp(28px, 4.4cqw, 72px); align-items: start; padding-top: clamp(34px, 4.4cqw, 60px); padding-bottom: clamp(40px, 4.6cqw, 64px); }
    .c-thread .th-login .th-h2 { font-size: clamp(42px, 6.2cqw, 92px); }
    .c-thread .th-contour { margin-top: clamp(22px, 2.6cqw, 36px); max-width: 460px; }
    .c-thread .th-contour svg { display: block; width: 100%; height: auto; overflow: visible; }
    .c-thread .th-coutline { fill: none; stroke: var(--th-ink); stroke-width: 2; stroke-linecap: round; stroke-dasharray: 9 7; opacity: .55; }
    .c-thread .th-cthread { fill: none; stroke: var(--th-red); stroke-width: 2.6; stroke-linecap: round; stroke-dasharray: 1; stroke-dashoffset: 0; animation: th-draw 1.5s .15s cubic-bezier(.3, .7, .2, 1) both; }
    .c-thread .th-cneedle { stroke: var(--th-red); stroke-width: 3; stroke-linecap: round; }
    .c-thread .th-contour figcaption { margin-top: 10px; font-size: 13px; color: var(--th-soft); line-height: 1.5; }
    .c-thread .th-trust { margin-top: 22px; display: grid; gap: 9px; max-width: 50ch; }
    .c-thread .th-trust li { position: relative; padding-left: 24px; font-size: 15px; line-height: 1.55; color: var(--th-ink); }
    .c-thread .th-trust li::before { content: ""; position: absolute; left: 0; top: .68em; width: 14px; height: 3px; background-image: repeating-linear-gradient(90deg, var(--th-red) 0 4px, transparent 4px 7px); }
    .c-thread .th-pass { position: relative; background: var(--th-paper); border: 1px solid rgba(30, 28, 25, .14); border-radius: 2px; padding: clamp(22px, 2.6cqw, 34px); box-shadow: 0 28px 44px -30px rgba(46, 32, 12, .55); }
    .c-thread .th-pass-head { display: flex; align-items: flex-start; justify-content: space-between; gap: 14px; padding-bottom: 16px; margin-bottom: 20px; border-bottom: 1px solid rgba(30, 28, 25, .14); }
    .c-thread .th-pass-title { font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: 24px; letter-spacing: -.015em; line-height: 1.15; }
    .c-thread .th-pass-sub { margin-top: 5px; font-size: 13.5px; color: var(--th-soft); line-height: 1.45; }
    .c-thread .th-stamp { flex: none; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .1em; color: var(--th-red); border: 1.5px solid var(--th-red); border-radius: 2px; padding: 5px 8px; transform: rotate(3.5deg); opacity: .85; white-space: nowrap; }
    .c-thread .th-field { display: block; margin-bottom: 18px; }
    .c-thread .th-flabel { display: block; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .08em; text-transform: uppercase; color: var(--th-soft); margin-bottom: 4px; }
    .c-thread .th-input { display: block; width: 100%; background: transparent; border: 0; border-bottom: 1.5px solid rgba(30, 28, 25, .35); border-radius: 0; padding: 10px 2px 11px; font-family: 'Onest Variable', system-ui, sans-serif; font-size: 17px; font-weight: 500; color: var(--th-ink); transition: border-color .2s ease, background-color .2s ease; }
    .c-thread .th-input:hover { border-color: rgba(30, 28, 25, .6); }
    .c-thread .th-input:focus { border-color: var(--th-red); background: rgba(179, 38, 30, .04); }
    .c-thread .th-pass-submit { width: 100%; margin-top: 4px; }
    .c-thread .th-passform.is-loading .th-pass-submit { opacity: .8; pointer-events: none; }
    .c-thread .th-passform.is-loading .th-pass-submit::after { content: ""; width: 13px; height: 13px; border-radius: 50%; border: 2px solid currentColor; border-right-color: transparent; animation: th-spin .7s linear infinite; }
    .c-thread .th-passform.has-error .th-input { border-bottom-color: var(--th-red); }
    .c-thread .th-feedback { min-height: 22px; margin-top: 12px; font-size: 13.5px; line-height: 1.5; color: var(--th-soft); }
    .c-thread .th-feedback:empty::before { content: "Отзыв срабатывает на сервере сразу."; opacity: .85; }
    .c-thread .th-passform .th-feedback:empty::before { content: "Оба поля обязательны. Демо-запрос не покидает страницу."; }
    .c-thread .th-passform.has-error .th-feedback { color: var(--th-red-deep); font-weight: 600; }
    .c-thread .th-passform.is-success .th-feedback { color: #1F5136; font-weight: 600; }
    .c-thread .th-passform.is-success .th-pass-submit { background: #1F5136; border-color: #1F5136; }
    .c-thread .th-perf { margin: 20px 0 14px; border-top: 1.5px dashed rgba(30, 28, 25, .28); }
    .c-thread .th-demo { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12.5px; line-height: 1.62; color: var(--th-soft); overflow-wrap: anywhere; }
    .c-thread .th-demo b { color: var(--th-ink); font-weight: 600; }

    /* --- Проверка текста --- */
    .c-thread .th-scan { padding-top: clamp(30px, 3.6cqw, 52px); padding-bottom: clamp(42px, 4.6cqw, 68px); }
    .c-thread .th-scanhead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 14px 32px; margin-bottom: clamp(22px, 2.6cqw, 36px); }
    .c-thread .th-scanhead .th-h2 { font-size: clamp(36px, 4.8cqw, 72px); }
    .c-thread .th-scanmeta { display: grid; gap: 3px; font-size: 13px; color: var(--th-soft); text-align: right; line-height: 1.5; }
    .c-thread .th-scanmeta b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12.5px; font-weight: 600; color: var(--th-ink); letter-spacing: .01em; }
    .c-thread .th-scanlay { display: grid; grid-template-columns: minmax(0, 1.18fr) minmax(0, .82fr); gap: clamp(24px, 3.2cqw, 48px); align-items: start; }
    .c-thread .th-docbar { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 18px; margin-bottom: 14px; }
    .c-thread .th-filters { display: flex; flex-wrap: wrap; gap: 8px; }
    .c-thread .th-chip { font-size: 13px; font-weight: 500; line-height: 1.2; padding: 8px 13px; border: 1px solid rgba(30, 28, 25, .32); border-radius: 999px; color: var(--th-soft); background: transparent; transition: background-color .2s ease, color .2s ease, border-color .2s ease; }
    .c-thread .th-chip:hover { border-color: var(--th-ink); color: var(--th-ink); }
    .c-thread .th-chip[aria-pressed="true"] { background: var(--th-ink); border-color: var(--th-ink); color: #F7F1E4; font-weight: 600; }
    .c-thread .th-chip b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-weight: 600; font-size: 12px; margin-left: 4px; opacity: .8; }
    .c-thread .th-sheet-scan { overflow: hidden; }
    .c-thread .th-sheet-scan .th-doc-text { font-size: clamp(16px, 1.35cqw, 19px); line-height: 1.95; }
    .c-thread .th-scanline { position: absolute; left: 0; right: 0; top: -12%; height: 70px; pointer-events: none; opacity: 0; z-index: 3; background: linear-gradient(180deg, rgba(179, 38, 30, 0) 0%, rgba(179, 38, 30, .08) 55%, rgba(179, 38, 30, .2) 92%, rgba(179, 38, 30, .85) 100%); }
    .c-thread .th-scan.is-scanning .th-scanline { animation: th-sweep .9s cubic-bezier(.35, .5, .35, 1) both; }
    .c-thread .th-scan.is-scanning .th-doc-text .ent { animation: th-glow .45s ease 2 alternate; }
    .c-thread .th-scan.is-scanning [data-action="scan"]::after { content: ""; width: 13px; height: 13px; border-radius: 50%; border: 2px solid currentColor; border-right-color: transparent; animation: th-spin .7s linear infinite; }
    .c-thread .th-honest { margin-top: 14px; font-size: 13px; line-height: 1.55; color: var(--th-soft); max-width: 62ch; }
    .c-thread .th-register-panel { position: relative; background: rgba(250, 245, 234, .74); border: 1px solid rgba(30, 28, 25, .16); border-radius: 2px; padding: clamp(18px, 2cqw, 26px); box-shadow: 0 18px 30px -26px rgba(46, 32, 12, .45); }
    .c-thread .th-register-panel::before { content: ""; position: absolute; left: 14px; right: 14px; top: -1px; height: 4px; background-image: repeating-linear-gradient(90deg, var(--th-red) 0 9px, transparent 9px 14px); }
    .c-thread .th-register-panel .th-reghead h2 { font-size: 21px; }
    .c-thread .th-frow { display: grid; grid-template-columns: 30px minmax(0, 1fr); column-gap: 10px; padding: 12px 0; border-bottom: 1px dashed rgba(30, 28, 25, .2); transition: opacity .25s ease; }
    .c-thread .th-frow:first-child { border-top: 1px solid rgba(30, 28, 25, .22); }
    .c-thread .th-fno { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; color: var(--th-red); padding-top: 3px; }
    .c-thread .th-fcat { font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: 16px; letter-spacing: -.005em; line-height: 1.25; }
    .c-thread .th-fval { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13.5px; font-weight: 500; line-height: 1.5; margin-top: 3px; overflow-wrap: anywhere; }
    .c-thread .th-fmeta { display: flex; flex-wrap: wrap; gap: 3px 14px; margin-top: 5px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; color: var(--th-soft); }
    .c-thread .th-fmeta b { font-weight: 700; color: var(--th-ink); }
    .c-thread .th-scan.filter-phone .th-doc-text .ent:not(.ent-phone),
    .c-thread .th-scan.filter-email .th-doc-text .ent:not(.ent-email),
    .c-thread .th-scan.filter-inn .th-doc-text .ent:not(.ent-inn) { opacity: .14; }
    .c-thread .th-scan.filter-phone .th-frow:not([data-cat="phone"]),
    .c-thread .th-scan.filter-email .th-frow:not([data-cat="email"]),
    .c-thread .th-scan.filter-inn .th-frow:not([data-cat="inn"]) { opacity: .3; }
    .c-thread .th-summary { margin-top: 18px; }
    .c-thread .th-summary-line { font-family: 'Literata Variable', Georgia, serif; font-size: 18px; font-weight: 600; line-height: 1.35; letter-spacing: -.01em; }
    .c-thread .th-summary-line b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 19px; color: var(--th-red); }
    .c-thread .th-summeta { margin-top: 5px; font-size: 13px; color: var(--th-soft); line-height: 1.5; }
    .c-thread .th-next { margin-top: 12px; font-size: 14px; line-height: 1.55; color: var(--th-soft); }
    .c-thread .th-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 18px; margin-top: 16px; }
    .c-thread .th-note { margin-top: 16px; padding-top: 12px; border-top: 1px dashed rgba(30, 28, 25, .22); font-size: 12.5px; line-height: 1.55; color: var(--th-soft); }
    .c-thread .th-note b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: var(--th-ink); }

    /* --- Сессии --- */
    .c-thread .th-sesspage { padding-top: clamp(30px, 3.6cqw, 52px); padding-bottom: clamp(42px, 4.6cqw, 68px); }
    .c-thread .th-pagehead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 18px 36px; margin-bottom: 8px; }
    .c-thread .th-pagehead .th-h2 { font-size: clamp(36px, 4.8cqw, 72px); }
    .c-thread .th-sesscta { display: flex; flex-direction: column; align-items: flex-end; gap: 10px; }
    .c-thread .th-remaining { font-size: 14px; color: var(--th-soft); }
    .c-thread .th-remaining strong { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 15px; color: var(--th-ink); font-weight: 700; }
    .c-thread .th-sessfb { margin: 12px 0 4px; min-height: 21px; font-size: 13.5px; }
    .c-thread .th-nodes { position: relative; margin-top: 18px; }
    .c-thread .th-nodes::before { content: ""; position: absolute; left: 12px; top: 16px; bottom: 26px; width: 3px; background-image: repeating-linear-gradient(180deg, var(--th-red) 0 8px, transparent 8px 14px); opacity: .85; }
    .c-thread .th-node { position: relative; padding: 22px 0 24px 52px; transition: opacity .28s ease, transform .28s ease; }
    .c-thread .th-node:first-of-type { padding-top: 6px; }
    .c-thread .th-node + .th-node { border-top: 1px dashed rgba(30, 28, 25, .2); }
    .c-thread .th-node.is-revoked { opacity: 0; transform: translateX(18px); }
    .c-thread .th-knot { position: absolute; left: 0; top: 22px; width: 28px; height: 28px; border-radius: 50%; background: var(--th-linen); border: 2px solid var(--th-ink); z-index: 1; }
    .c-thread .th-node:first-of-type .th-knot { top: 6px; }
    .c-thread .th-knot::before, .c-thread .th-knot::after { content: ""; position: absolute; left: 50%; top: 50%; width: 11px; height: 2px; background: rgba(30, 28, 25, .62); }
    .c-thread .th-knot::before { transform: translate(-50%, -50%) rotate(45deg); }
    .c-thread .th-knot::after { transform: translate(-50%, -50%) rotate(-45deg); }
    .c-thread .th-node.is-current .th-knot { border-color: var(--th-red); background: var(--th-red); box-shadow: 0 0 0 4px var(--th-linen), 0 0 0 5px rgba(179, 38, 30, .4); }
    .c-thread .th-node.is-current .th-knot::before { width: 8px; height: 8px; border-radius: 50%; background: #FFF7EA; transform: translate(-50%, -50%) rotate(0deg); }
    .c-thread .th-node.is-current .th-knot::after { display: none; }
    .c-thread .th-nodehead { display: flex; flex-wrap: wrap; align-items: flex-start; justify-content: space-between; gap: 8px 18px; }
    .c-thread .th-devicename { font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(21px, 2cqw, 27px); letter-spacing: -.015em; line-height: 1.15; }
    .c-thread .th-nodeplace { margin-top: 5px; font-size: 14px; color: var(--th-soft); line-height: 1.5; }
    .c-thread .th-nodeplace .th-mono { font-size: 13px; color: var(--th-ink); }
    .c-thread .th-badge { display: inline-block; font-size: 12.5px; font-weight: 600; line-height: 1.25; padding: 5px 10px; border-radius: 999px; white-space: nowrap; }
    .c-thread .th-badge-current { background: var(--th-red); color: #FFF7EA; }
    .c-thread .th-nodefacts { display: flex; flex-wrap: wrap; gap: 10px clamp(18px, 3cqw, 44px); margin-top: 14px; }
    .c-thread .th-fact { min-width: 0; }
    .c-thread .th-fact dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .05em; text-transform: uppercase; color: var(--th-soft); margin-bottom: 2px; }
    .c-thread .th-fact dd { font-size: 14.5px; font-weight: 500; color: var(--th-ink); line-height: 1.45; }
    .c-thread .th-nodebottom { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 14px 24px; }
    .c-thread .th-nodebottom .th-nodefacts { flex: 1 1 320px; }
    .c-thread .th-sessnote { margin-top: 8px; padding-top: 18px; border-top: 1px solid rgba(30, 28, 25, .22); font-size: 14px; line-height: 1.6; color: var(--th-soft); max-width: 78ch; }
    .c-thread .th-sessnote b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; font-weight: 600; color: var(--th-ink); }

    /* --- API: вышитая схема --- */
    .c-thread .th-apipage { padding-top: clamp(30px, 3.6cqw, 52px); padding-bottom: clamp(42px, 4.6cqw, 68px); }
    .c-thread .th-apihead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 20px 40px; }
    .c-thread .th-apihead .th-h2 { font-size: clamp(36px, 4.8cqw, 72px); }
    .c-thread .th-legend { display: flex; flex-wrap: wrap; gap: 9px 18px; padding: 12px 16px; border: 1px dashed rgba(30, 28, 25, .35); border-radius: 2px; background: rgba(250, 245, 234, .5); }
    .c-thread .th-legitem { display: inline-flex; align-items: center; gap: 7px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .03em; color: var(--st, var(--th-ink)); }
    .c-thread .th-legitem small { font-family: 'Onest Variable', system-ui, sans-serif; font-size: 12px; font-weight: 500; color: var(--th-soft); letter-spacing: 0; }
    .c-thread .th-m-get { --st: var(--th-indigo); }
    .c-thread .th-m-post { --st: var(--th-red); }
    .c-thread .th-m-delete { --st: var(--th-ink); }
    .c-thread .th-m-html { --st: #74551A; }
    .c-thread .th-m-cqrs { --st: var(--th-red); }
    .c-thread .th-stitch { position: relative; display: inline-block; width: 20px; height: 14px; flex: none; color: var(--st, var(--th-ink)); vertical-align: middle; }
    .c-thread .th-stitch::before, .c-thread .th-stitch::after { content: ""; position: absolute; left: 1px; right: 1px; top: 6px; height: 2px; background: currentColor; border-radius: 2px; }
    .c-thread .th-stitch-get::before { background-color: transparent; background-image: repeating-linear-gradient(90deg, currentColor 0 5px, transparent 5px 8px); }
    .c-thread .th-stitch-get::after { display: none; }
    .c-thread .th-stitch-post::before { transform: rotate(34deg); }
    .c-thread .th-stitch-post::after { transform: rotate(-34deg); }
    .c-thread .th-stitch-delete::before { left: 4px; right: 4px; top: 0; height: 14px; border: 2px solid currentColor; border-radius: 50%; background: transparent; }
    .c-thread .th-stitch-delete::after { left: 8px; right: 8px; top: 5px; height: 4px; border-radius: 50%; background: currentColor; }
    .c-thread .th-stitch-html::before { left: 1px; right: 1px; top: 2px; height: 10px; border-radius: 0; background-image: repeating-linear-gradient(90deg, currentColor 0 3px, transparent 3px 4.5px); background-color: transparent; }
    .c-thread .th-stitch-html::after { display: none; }
    .c-thread .th-stitch-cqrs::before { left: 0; right: 0; top: 3px; height: 8px; border-radius: 0; background-color: transparent; background-image: radial-gradient(circle at 4px 50%, currentColor 0 2.4px, transparent 2.8px); background-size: 9px 100%; background-repeat: repeat-x; }
    .c-thread .th-stitch-cqrs::after { display: none; }
    .c-thread .th-apifilters { margin-top: clamp(20px, 2.4cqw, 32px); margin-bottom: 4px; }
    .c-thread .th-apilist { position: relative; padding-left: clamp(26px, 2.8cqw, 42px); }
    .c-thread .th-apilist .th-spine { top: 6px; height: calc(100% - 14px); }
    .c-thread .th-group { padding-top: clamp(24px, 2.8cqw, 38px); }
    .c-thread .th-grouphead { display: flex; flex-wrap: wrap; align-items: baseline; gap: 6px 16px; padding-bottom: 12px; }
    .c-thread .th-grouptitle { font-family: 'Literata Variable', Georgia, serif; font-weight: 700; font-size: clamp(24px, 2.4cqw, 32px); letter-spacing: -.02em; line-height: 1.1; }
    .c-thread .th-groupcount { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: var(--th-red); letter-spacing: .03em; white-space: nowrap; }
    .c-thread .th-groupnote { flex-basis: 100%; font-size: 14px; line-height: 1.55; color: var(--th-soft); max-width: 84ch; }
    .c-thread .th-routes { border-top: 1.5px solid rgba(30, 28, 25, .55); }
    .c-thread .th-route { display: grid; grid-template-columns: minmax(0, 1fr) auto; column-gap: 14px; align-items: start; border-bottom: 1px dashed rgba(30, 28, 25, .26); }
    .c-thread .th-route details { min-width: 0; }
    .c-thread .th-route.th-m-cqrs { background: rgba(32, 59, 99, .055); }
    .c-thread .th-rsum { display: grid; grid-template-columns: 20px 54px minmax(0, 1fr) 16px; align-items: baseline; column-gap: 10px; padding: 13px 0; cursor: pointer; list-style: none; }
    .c-thread .th-rsum::-webkit-details-marker { display: none; }
    .c-thread .th-method { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .04em; color: var(--st, var(--th-ink)); }
    .c-thread .th-sumtext { display: grid; grid-template-columns: minmax(0, 1.05fr) minmax(0, 1fr); column-gap: 16px; row-gap: 4px; align-items: baseline; min-width: 0; }
    .c-thread .th-path { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; font-weight: 600; color: var(--th-ink); overflow-wrap: anywhere; line-height: 1.5; }
    .c-thread .th-rtitle { font-size: 15px; line-height: 1.5; font-weight: 500; color: var(--th-ink); }
    .c-thread .th-rtag { grid-column: 1 / -1; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: var(--th-soft); }
    .c-thread .th-route.th-m-cqrs .th-rtag { color: var(--th-red); font-weight: 700; }
    .c-thread .th-caret { width: 8px; height: 8px; border-right: 2px solid var(--th-soft); border-bottom: 2px solid var(--th-soft); transform: rotate(45deg); transition: transform .2s ease; align-self: center; justify-self: end; margin-top: -3px; }
    .c-thread .th-route details[open] .th-caret { transform: rotate(-135deg); margin-top: 3px; }
    .c-thread .th-copy { margin-top: 11px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; color: var(--th-soft); border-bottom: 1px dashed rgba(30, 28, 25, .45); padding: 2px 0; white-space: nowrap; transition: color .2s ease, border-color .2s ease; }
    .c-thread .th-copy:hover { color: var(--th-red); border-color: var(--th-red); }
    .c-thread .th-rbody { padding: 2px 0 16px 84px; }
    .c-thread .th-rbody dl { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px 24px; }
    .c-thread .th-rbody dl > div { min-width: 0; }
    .c-thread .th-rbody .th-wide { grid-column: 1 / -1; }
    .c-thread .th-rbody dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .05em; text-transform: uppercase; color: var(--th-soft); margin-bottom: 3px; }
    .c-thread .th-rbody dd { font-size: 14px; line-height: 1.5; color: var(--th-ink); overflow-wrap: anywhere; }
    .c-thread .th-rbody dd.th-mono { font-size: 12.5px; }
    .c-thread .th-api-note { margin-top: 26px; padding-top: 16px; border-top: 1px solid rgba(30, 28, 25, .22); font-size: 13.5px; line-height: 1.6; color: var(--th-soft); max-width: 88ch; }

    @container (max-width: 980px) {
      .c-thread .th-scanlay { grid-template-columns: minmax(0, 1fr); }
      .c-thread .th-login { grid-template-columns: minmax(0, 1fr); }
      .c-thread .th-pass { max-width: 560px; }
      .c-thread .th-rbody { padding-left: 0; }
    }
    @container (max-width: 860px) {
      .c-thread .th-hero { grid-template-columns: minmax(0, 1fr); gap: 34px; align-items: start; }
      .c-thread .th-plate { max-width: 580px; }
      .c-thread .th-principles { grid-template-columns: minmax(0, 1fr); }
      .c-thread .th-pr { border-left: 0; padding-left: 0; padding-right: 0; border-top: 1px dashed rgba(30, 28, 25, .24); }
      .c-thread .th-pr:first-child { border-top: 0; }
      .c-thread .th-sesscta { align-items: flex-start; }
      .c-thread .th-sumtext { grid-template-columns: minmax(0, 1fr); }
      .c-thread .th-scanmeta { text-align: left; }
      .c-thread .th-close { align-items: flex-start; flex-direction: column; }
    }
    @container (max-width: 520px) {
      .c-thread .th-h1 { font-size: clamp(40px, 11.4cqw, 60px); }
      .c-thread .th-h2, .c-thread .th-scanhead .th-h2, .c-thread .th-pagehead .th-h2, .c-thread .th-apihead .th-h2 { font-size: clamp(32px, 10.2cqw, 44px); }
      .c-thread .th-login .th-h2 { font-size: clamp(40px, 12.4cqw, 54px); }
      .c-thread .th-rsum { column-gap: 8px; }
      .c-thread .th-rbody dl { grid-template-columns: minmax(0, 1fr); }
      .c-thread .th-route { column-gap: 10px; }
      .c-thread .th-node { padding-left: 42px; }
      .c-thread .th-knot { width: 26px; height: 26px; }
      .c-thread .th-sheet { padding: 18px 16px; }
      .c-thread .th-register-panel { padding: 18px 16px; }
      .c-thread .th-sesscta { align-items: stretch; width: 100%; }
      .c-thread .th-sesscta .th-btn-primary { width: 100%; }
      .c-thread .th-subline { align-items: flex-start; }
      .c-thread .th-subline::before { margin-top: .55em; }
    }
  `;

  /* ====================================================================== */
  /*  I2 · СТЕКЛО / GLASS                                                   */
  /* ====================================================================== */

  var CSS_GLASS = `
    .c-glass {
      --gl-ink: #082B31;
      --gl-soft: #3B6067;
      --gl-deep: #06262C;
      --gl-mint: #9FE3CF;
      --gl-mint-deep: #0B5D4F;
      --gl-amber: #F2A93B;
      position: relative;
      overflow: hidden;
      color: var(--gl-ink);
      font-family: 'Onest Variable', system-ui, -apple-system, 'Segoe UI', sans-serif;
      font-size: 16px;
      line-height: 1.55;
      text-align: left;
      background-color: #DCEBED;
      background-image:
        radial-gradient(62% 46% at 80% 2%, rgba(255, 255, 255, .96), rgba(255, 255, 255, 0) 62%),
        radial-gradient(50% 42% at 6% 16%, rgba(159, 227, 207, .5), rgba(159, 227, 207, 0) 70%),
        radial-gradient(42% 36% at 94% 82%, rgba(242, 169, 59, .24), rgba(242, 169, 59, 0) 72%),
        linear-gradient(160deg, #E9F3F4 0%, #D6E7EA 50%, #C8DDE2 100%);
      -webkit-font-smoothing: antialiased;
    }
    .c-glass button { font: inherit; color: inherit; background: none; border: 0; margin: 0; padding: 0; cursor: pointer; text-align: inherit; letter-spacing: inherit; }
    .c-glass input { font: inherit; color: inherit; }
    .c-glass h1, .c-glass h2, .c-glass h3, .c-glass p, .c-glass ol, .c-glass ul, .c-glass dl, .c-glass dd, .c-glass dt, .c-glass figure { margin: 0; padding: 0; }
    .c-glass ol, .c-glass ul { list-style: none; }
    .c-glass [hidden] { display: none !important; }
    .c-glass .gl-pad { padding-left: clamp(18px, 4.2cqw, 64px); padding-right: clamp(18px, 4.2cqw, 64px); }
    .c-glass .gl-mono { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: -.01em; }
    .c-glass button:focus-visible, .c-glass input:focus-visible, .c-glass summary:focus-visible { outline: 2px solid #0E6A60; outline-offset: 3px; border-radius: 8px; }
    .c-glass .gl-dark button:focus-visible, .c-glass .gl-dark input:focus-visible, .c-glass .gl-dark summary:focus-visible { outline-color: #C8F6E8; }

    @keyframes gl-sheen { 0% { left: -42%; opacity: 0; } 12% { opacity: 1; } 80% { opacity: 1; } 100% { left: 122%; opacity: 0; } }
    @keyframes gl-sweep { 0% { top: -14%; opacity: 0; } 14% { opacity: 1; } 86% { opacity: 1; } 100% { top: 104%; opacity: 0; } }
    @keyframes gl-spin { to { transform: rotate(360deg); } }
    @keyframes gl-frostpulse { from { filter: brightness(1); } to { filter: brightness(1.16); } }

    /* --- Сцена и шапка --- */
    .c-glass .gl-scene { position: relative; }
    .c-glass .gl-dark {
      position: relative;
      overflow: hidden;
      color: #E9F5F3;
      background-color: #06262C;
      background-image:
        radial-gradient(56% 60% at 76% 16%, rgba(218, 247, 240, .3), rgba(218, 247, 240, 0) 62%),
        radial-gradient(38% 42% at 90% 82%, rgba(242, 169, 59, .2), rgba(242, 169, 59, 0) 70%),
        radial-gradient(70% 60% at 8% 0%, rgba(72, 150, 156, .34), rgba(72, 150, 156, 0) 64%),
        linear-gradient(155deg, #073038 0%, #06242A 56%, #051C21 100%);
    }
    .c-glass .gl-top { position: relative; z-index: 6; display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 24px; padding-top: 18px; padding-bottom: 16px; }
    .c-glass .gl-brand { display: inline-flex; align-items: center; gap: 9px; font-weight: 750; font-size: 19px; letter-spacing: -.025em; line-height: 1; }
    .c-glass .gl-brandmark { width: 28px; height: 28px; flex: none; }
    .c-glass .gl-nav { display: flex; flex-wrap: wrap; gap: 2px; padding: 4px; border-radius: 999px; background: rgba(255, 255, 255, .45); border: 1px solid rgba(255, 255, 255, .78); box-shadow: 0 12px 26px -20px rgba(6, 42, 48, .55), inset 0 1px 0 rgba(255, 255, 255, .8); backdrop-filter: blur(14px) saturate(1.2); -webkit-backdrop-filter: blur(14px) saturate(1.2); }
    .c-glass .gl-tab { padding: 7px 13px; border-radius: 999px; font-size: 13.5px; font-weight: 500; color: #2F555B; line-height: 1.3; transition: background-color .2s ease, color .2s ease; }
    .c-glass .gl-tab:hover { color: var(--gl-ink); background: rgba(255, 255, 255, .5); }
    .c-glass .gl-tab.is-active { background: #0A3138; color: #F1FAF8; font-weight: 600; box-shadow: 0 8px 16px -10px rgba(6, 42, 48, .8); }
    .c-glass .gl-dark .gl-nav { background: rgba(229, 247, 244, .08); border-color: rgba(255, 255, 255, .18); box-shadow: inset 0 1px 0 rgba(255, 255, 255, .14); }
    .c-glass .gl-dark .gl-tab { color: #B7D2D0; }
    .c-glass .gl-dark .gl-tab:hover { color: #FFFFFF; background: rgba(255, 255, 255, .1); }
    .c-glass .gl-dark .gl-tab.is-active { background: #EAF8F4; color: #062A30; }

    /* --- Кнопки --- */
    .c-glass .gl-btn { display: inline-flex; align-items: center; justify-content: center; gap: 9px; font-size: 15px; font-weight: 600; line-height: 1.2; transition: background-color .22s ease, color .22s ease, transform .22s ease, box-shadow .22s ease, border-color .22s ease; }
    .c-glass .gl-btn-primary { padding: 15px 26px; border-radius: 999px; background: #0A3138; color: #F2FAF8; border: 1px solid #0A3138; box-shadow: 0 18px 26px -18px rgba(6, 42, 48, .85), inset 0 1px 0 rgba(255, 255, 255, .18); }
    .c-glass .gl-btn-primary:hover { background: #0E4A4F; border-color: #0E4A4F; transform: translateY(-1px); }
    .c-glass .gl-btn-primary span[aria-hidden="true"] { display: inline-block; transition: transform .22s ease; }
    .c-glass .gl-btn-primary:hover span[aria-hidden="true"] { transform: translateX(3px); }
    .c-glass .gl-btn-ghost { padding: 13px 21px; border-radius: 999px; background: rgba(255, 255, 255, .5); border: 1px solid rgba(255, 255, 255, .88); color: #0A3138; box-shadow: 0 12px 24px -20px rgba(6, 42, 48, .55), inset 0 1px 0 rgba(255, 255, 255, .85); backdrop-filter: blur(10px); -webkit-backdrop-filter: blur(10px); }
    .c-glass .gl-btn-ghost:hover { background: rgba(255, 255, 255, .8); transform: translateY(-1px); }
    .c-glass .gl-btn-light { padding: 14px 24px; border-radius: 999px; background: #EAF8F4; color: #062A30; border: 1px solid #EAF8F4; box-shadow: 0 18px 28px -18px rgba(0, 0, 0, .65); }
    .c-glass .gl-btn-light:hover { background: #FFFFFF; transform: translateY(-1px); }
    .c-glass .gl-btn-line { padding: 10px 18px; border-radius: 999px; background: rgba(255, 255, 255, .58); border: 1px solid rgba(8, 43, 49, .16); color: #082B31; font-size: 13.5px; box-shadow: 0 10px 16px -14px rgba(6, 42, 48, .6), inset 0 1px 0 rgba(255, 255, 255, .9); backdrop-filter: blur(8px); -webkit-backdrop-filter: blur(8px); }
    .c-glass .gl-btn-line:hover { background: #0A3138; border-color: #0A3138; color: #F2FAF8; }

    /* --- Типографика экранов --- */
    .c-glass .gl-h1 { font-weight: 780; font-size: clamp(40px, 5.4cqw, 86px); line-height: .98; letter-spacing: -.038em; color: var(--gl-ink); }
    .c-glass .gl-h1-mark { display: inline-block; color: #0B4F4A; background: linear-gradient(180deg, rgba(159, 227, 207, 0) 58%, rgba(159, 227, 207, .62) 58%, rgba(159, 227, 207, .62) 94%, rgba(159, 227, 207, 0) 94%); padding: 0 .06em; border-radius: .18em; }
    .c-glass .gl-h1-chip { display: inline-block; padding: 0 .14em .02em; border-radius: .2em; background: linear-gradient(140deg, rgba(255, 255, 255, .72), rgba(222, 240, 240, .38)); border: 1px solid rgba(255, 255, 255, .85); box-shadow: 0 18px 30px -22px rgba(6, 42, 48, .6), inset 0 1px 0 rgba(255, 255, 255, .85); backdrop-filter: blur(10px) saturate(1.2); -webkit-backdrop-filter: blur(10px) saturate(1.2); color: #163F45; }
    .c-glass .gl-deck { margin-top: clamp(18px, 2cqw, 26px); max-width: 45ch; font-size: clamp(16px, 1.35cqw, 19px); line-height: 1.62; color: #2F545A; }
    .c-glass .gl-cta { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 14px; margin-top: clamp(22px, 2.6cqw, 32px); }
    .c-glass .gl-proof { display: flex; flex-wrap: wrap; gap: 8px 22px; margin-top: 24px; font-size: 13.5px; color: #2D5258; }
    .c-glass .gl-proof li { display: inline-flex; align-items: center; gap: 8px; }
    .c-glass .gl-proof li::before { content: ""; width: 8px; height: 8px; flex: none; border-radius: 50%; background: radial-gradient(circle at 34% 30%, #FFFFFF, #6FD3BC 42%, #2C9C87 100%); box-shadow: 0 0 0 1px rgba(8, 60, 64, .2), 0 5px 9px -3px rgba(11, 93, 79, .45); }
    .c-glass .gl-h2 { font-weight: 760; font-size: clamp(34px, 4.4cqw, 66px); line-height: 1; letter-spacing: -.036em; color: var(--gl-ink); }
    .c-glass .gl-lead { margin-top: 14px; font-size: clamp(15.5px, 1.3cqw, 18px); line-height: 1.6; color: #33585E; max-width: 56ch; }
    .c-glass .gl-h1s { font-weight: 780; font-size: clamp(36px, 5cqw, 76px); line-height: 1; letter-spacing: -.038em; color: #F1FAF8; }
    .c-glass .gl-dark .gl-lead { color: #B5D0CF; }
    .c-glass .gl-dark .gl-h2 { color: #F1FAF8; }

    /* --- Обзор --- */
    .c-glass .gl-hero { display: grid; grid-template-columns: minmax(0, .96fr) minmax(0, 1.04fr); gap: clamp(26px, 3.8cqw, 62px); align-items: center; padding-top: clamp(24px, 3.2cqw, 48px); padding-bottom: clamp(30px, 3.8cqw, 54px); }
    .c-glass .gl-stage { position: relative; min-width: 0; }
    .c-glass .gl-lens { position: absolute; border-radius: 50%; pointer-events: none; z-index: 0; }
    .c-glass .gl-lens-a { width: 210px; height: 210px; right: -6px; top: -56px; background: radial-gradient(circle at 36% 32%, rgba(255, 255, 255, .95), rgba(159, 227, 207, .4) 44%, rgba(159, 227, 207, 0) 72%); }
    .c-glass .gl-lens-b { width: 170px; height: 170px; left: -14px; bottom: 16px; background: radial-gradient(circle at 40% 35%, rgba(255, 255, 255, .85), rgba(242, 169, 59, .3) 48%, rgba(242, 169, 59, 0) 74%); }
    .c-glass .gl-doc { position: relative; z-index: 1; overflow: hidden; border-radius: 24px; padding: clamp(20px, 2.4cqw, 34px); background: linear-gradient(150deg, rgba(253, 255, 255, .88), rgba(233, 247, 246, .62)); border: 1px solid rgba(255, 255, 255, .92); box-shadow: 0 38px 62px -36px rgba(6, 42, 48, .55), inset 0 1px 0 rgba(255, 255, 255, .9); backdrop-filter: blur(14px) saturate(1.15); -webkit-backdrop-filter: blur(14px) saturate(1.15); }
    .c-glass .gl-sheen { position: absolute; inset: 0; overflow: hidden; pointer-events: none; border-radius: inherit; z-index: 3; }
    .c-glass .gl-sheen::after { content: ""; position: absolute; top: -30%; bottom: -30%; left: -42%; width: 26%; background: linear-gradient(100deg, rgba(255, 255, 255, 0), rgba(255, 255, 255, .46), rgba(255, 255, 255, 0)); transform: skewX(-16deg); animation: gl-sheen 2.8s .35s cubic-bezier(.3, .6, .2, 1) both; }
    .c-glass .gl-dochead { display: flex; flex-wrap: wrap; align-items: flex-start; justify-content: space-between; gap: 8px 12px; padding-bottom: 12px; margin-bottom: 14px; border-bottom: 1px solid rgba(8, 43, 49, .11); position: relative; z-index: 1; }
    .c-glass .gl-doctitle { font-size: clamp(18px, 1.5cqw, 21px); font-weight: 680; letter-spacing: -.025em; line-height: 1.2; }
    .c-glass .gl-docsub { margin-top: 3px; font-size: 12.5px; color: #497078; line-height: 1.4; }
    .c-glass .gl-chip { display: inline-block; padding: 6px 12px; border-radius: 999px; background: rgba(255, 255, 255, .62); border: 1px solid rgba(255, 255, 255, .9); box-shadow: inset 0 1px 0 rgba(255, 255, 255, .8), 0 8px 14px -12px rgba(6, 42, 48, .5); font-size: 12.5px; font-weight: 600; color: #0A3138; white-space: nowrap; line-height: 1.3; }
    .c-glass .gl-doc-text { position: relative; z-index: 1; font-size: clamp(15.5px, 1.28cqw, 17.5px); line-height: 1.95; color: var(--gl-ink); overflow-wrap: anywhere; }
    .c-glass .gl-docfoot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 12px; margin-top: 16px; padding-top: 12px; border-top: 1px dashed rgba(8, 43, 49, .18); font-size: 12.5px; color: #3B6067; position: relative; z-index: 1; }

    /* --- Матовые плашки поверх персональных данных --- */
    .c-glass .gl-pii { position: relative; display: inline-block; padding: 0 3px; white-space: nowrap; vertical-align: baseline; background-color: transparent; color: inherit; transition: opacity .25s ease; }
    .c-glass .gl-secret { color: var(--gl-ink); }
    .c-glass .gl-frost { position: absolute; inset: -2px -3px; border-radius: 7px; overflow: hidden; background: linear-gradient(135deg, rgba(238, 252, 252, .87), rgba(170, 220, 222, .77)); border: 1px solid rgba(255, 255, 255, .88); box-shadow: 0 9px 16px -11px rgba(6, 42, 48, .5), inset 0 1px 0 rgba(255, 255, 255, .85); backdrop-filter: blur(6px) saturate(1.12); -webkit-backdrop-filter: blur(6px) saturate(1.12); }
    .c-glass .gl-frost::before { content: ""; position: absolute; left: 6px; right: 6px; top: 2px; height: 1px; background: rgba(255, 255, 255, .9); }
    .c-glass .gl-pii.ent-phone .gl-frost { background: linear-gradient(135deg, rgba(220, 250, 245, .88), rgba(124, 216, 205, .79)); }
    .c-glass .gl-pii.ent-email .gl-frost { background: linear-gradient(135deg, rgba(255, 244, 226, .88), rgba(245, 180, 104, .79)); }
    .c-glass .gl-pii.ent-inn .gl-frost { background: linear-gradient(135deg, rgba(236, 247, 253, .88), rgba(140, 190, 228, .79)); }
    .c-glass .gl-frost-tag { position: absolute; left: 0; right: 0; top: 50%; transform: translateY(-50%); text-align: center; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .01em; color: #082B31; white-space: nowrap; }
    @supports not ((backdrop-filter: blur(2px)) or (-webkit-backdrop-filter: blur(2px))) {
      .c-glass .gl-frost { background: linear-gradient(135deg, rgba(236, 249, 247, .98), rgba(208, 233, 231, .98)); }
      .c-glass .gl-pii.ent-phone .gl-frost { background: linear-gradient(135deg, rgba(220, 247, 240, .98), rgba(176, 228, 213, .98)); }
      .c-glass .gl-pii.ent-email .gl-frost { background: linear-gradient(135deg, rgba(255, 245, 224, .98), rgba(246, 214, 160, .98)); }
      .c-glass .gl-pii.ent-inn .gl-frost { background: linear-gradient(135deg, rgba(234, 246, 252, .98), rgba(190, 220, 236, .98)); }
    }
    .c-glass .gl-floats { position: relative; z-index: 2; display: flex; flex-wrap: wrap; justify-content: flex-end; gap: 10px; margin-top: -20px; padding: 0 8px 0 18px; }
    .c-glass .gl-floatgl { display: inline-flex; align-items: center; gap: 10px; padding: 10px 15px 10px 11px; border-radius: 16px; background: linear-gradient(150deg, rgba(255, 255, 255, .8), rgba(232, 247, 245, .58)); border: 1px solid rgba(255, 255, 255, .92); box-shadow: 0 22px 34px -24px rgba(6, 42, 48, .65), inset 0 1px 0 rgba(255, 255, 255, .9); backdrop-filter: blur(16px) saturate(1.2); -webkit-backdrop-filter: blur(16px) saturate(1.2); }
    .c-glass .gl-floatgl b { display: block; font-size: 13px; font-weight: 650; line-height: 1.25; color: #082B31; }
    .c-glass .gl-floatgl small { display: block; font-size: 12px; line-height: 1.3; color: #3B6067; }
    .c-glass .gl-dot { width: 22px; height: 22px; flex: none; border-radius: 50%; background: radial-gradient(circle at 34% 28%, #FFFFFF 0%, #A9EBDD 36%, #3FB39D 100%); box-shadow: 0 5px 10px -4px rgba(11, 93, 79, .55), inset 0 0 0 1px rgba(255, 255, 255, .55); }
    .c-glass .gl-dot-amber { background: radial-gradient(circle at 34% 28%, #FFFFFF 0%, #FFD79A 36%, #E39A2B 100%); box-shadow: 0 5px 10px -4px rgba(180, 110, 20, .5), inset 0 0 0 1px rgba(255, 255, 255, .55); }

    /* --- Один лист стекла на три шага --- */
    .c-glass .gl-steps { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); border-radius: 26px; padding: clamp(20px, 2.6cqw, 34px); background: linear-gradient(150deg, rgba(255, 255, 255, .62), rgba(255, 255, 255, .24)); border: 1px solid rgba(255, 255, 255, .8); box-shadow: 0 28px 44px -34px rgba(6, 42, 48, .55), inset 0 1px 0 rgba(255, 255, 255, .85); backdrop-filter: blur(18px) saturate(1.1); -webkit-backdrop-filter: blur(18px) saturate(1.1); margin-bottom: clamp(26px, 3.4cqw, 46px); }
    .c-glass .gl-step + .gl-step { border-left: 1px solid rgba(8, 43, 49, .12); padding-left: clamp(16px, 2.4cqw, 32px); }
    .c-glass .gl-step { padding-right: clamp(14px, 2.2cqw, 28px); min-width: 0; }
    .c-glass .gl-stephead { display: flex; flex-wrap: wrap; align-items: baseline; gap: 6px 10px; margin-bottom: 8px; }
    .c-glass .gl-stepno { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: #0B5D4F; letter-spacing: .04em; }
    .c-glass .gl-steptitle { font-size: clamp(18px, 1.7cqw, 22px); font-weight: 660; letter-spacing: -.02em; }
    .c-glass .gl-steptext { font-size: 14.5px; line-height: 1.6; color: #33585E; max-width: 34ch; }

    /* --- Тёмная полоса-закрытие --- */
    .c-glass .gl-close { position: relative; overflow: hidden; border-radius: 28px; padding: clamp(26px, 3.6cqw, 54px); background: radial-gradient(120% 160% at 86% 8%, rgba(159, 227, 207, .42), rgba(159, 227, 207, 0) 56%), linear-gradient(140deg, #0A3138 0%, #0C454C 58%, #0A3036 100%); color: #EFF8F6; display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 20px 36px; box-shadow: 0 36px 54px -38px rgba(4, 28, 32, .95), inset 0 1px 0 rgba(255, 255, 255, .18); margin-bottom: clamp(26px, 3.4cqw, 46px); }
    .c-glass .gl-close::before { content: ""; position: absolute; left: -20%; top: -60%; width: 54%; height: 220%; background: linear-gradient(100deg, rgba(255, 255, 255, 0), rgba(255, 255, 255, .1), rgba(255, 255, 255, 0)); transform: rotate(16deg); pointer-events: none; }
    .c-glass .gl-closeh { position: relative; font-size: clamp(28px, 3.4cqw, 48px); font-weight: 720; letter-spacing: -.032em; line-height: 1.04; max-width: 17ch; color: #F4FBF9; }
    .c-glass .gl-closeh span { color: #A9E7D8; }
    .c-glass .gl-closeside { position: relative; max-width: 40ch; }
    .c-glass .gl-closetext { font-size: 15.5px; line-height: 1.62; color: #B9D6D5; margin-bottom: 18px; }
    .c-glass .gl-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 8px 24px; padding-top: 18px; padding-bottom: 26px; border-top: 1px solid rgba(8, 43, 49, .14); font-size: 12.5px; color: #3B6067; }
    .c-glass .gl-footmono { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: -.01em; }
    .c-glass .gl-dark .gl-foot { color: #9FBEBE; border-top-color: rgba(255, 255, 255, .12); }

    /* --- Вход: стеклянная карточка в свете --- */
    .c-glass .gl-login { position: relative; z-index: 1; display: grid; grid-template-columns: minmax(0, 1.04fr) minmax(0, 440px); gap: clamp(28px, 5cqw, 86px); align-items: center; padding-top: clamp(28px, 4.6cqw, 68px); padding-bottom: clamp(34px, 4.6cqw, 64px); }
    .c-glass .gl-login::before { content: ""; position: absolute; right: 4%; top: -34%; width: 48%; height: 140%; background: linear-gradient(100deg, rgba(226, 249, 242, 0), rgba(226, 249, 242, .17), rgba(226, 249, 242, 0)); transform: rotate(15deg); filter: blur(16px); pointer-events: none; z-index: -1; }
    .c-glass .gl-on-dark { color: #F2FAF8; }
    .c-glass .gl-on-mint { color: #A9E7D8; }
    .c-glass .gl-login-deck { margin-top: 20px; max-width: 45ch; font-size: clamp(16px, 1.35cqw, 18.5px); line-height: 1.64; color: #B7D3D2; }
    .c-glass .gl-trust { display: grid; gap: 10px; margin-top: 26px; max-width: 48ch; }
    .c-glass .gl-trust li { position: relative; padding-left: 22px; font-size: 15px; line-height: 1.55; color: #D9E9E8; }
    .c-glass .gl-trust li::before { content: ""; position: absolute; left: 0; top: .5em; width: 9px; height: 9px; border-radius: 50%; background: radial-gradient(circle at 34% 30%, #FFFFFF, #8FE7D4 42%, #2C9C87 100%); box-shadow: 0 0 0 1px rgba(200, 246, 232, .25), 0 5px 10px -3px rgba(0, 0, 0, .55); }
    .c-glass .gl-card { position: relative; overflow: hidden; border-radius: 26px; padding: clamp(22px, 2.8cqw, 36px); color: #082B31; background: linear-gradient(150deg, rgba(252, 255, 255, .88) 0%, rgba(226, 246, 242, .7) 55%, rgba(206, 236, 233, .6) 100%); border: 1px solid rgba(255, 255, 255, .8); box-shadow: 0 44px 74px -38px rgba(0, 12, 15, .9), inset 0 1px 0 rgba(255, 255, 255, .92), inset 0 -1px 0 rgba(255, 255, 255, .25); backdrop-filter: blur(26px) saturate(1.25); -webkit-backdrop-filter: blur(26px) saturate(1.25); }
    .c-glass .gl-card::before { content: ""; position: absolute; left: 0; right: 0; top: 0; height: 110px; background: linear-gradient(180deg, rgba(255, 255, 255, .5), rgba(255, 255, 255, 0)); pointer-events: none; }
    .c-glass .gl-card > * { position: relative; z-index: 1; }
    .c-glass .gl-cardhead { display: flex; align-items: flex-start; justify-content: space-between; gap: 12px; margin-bottom: 20px; }
    .c-glass .gl-cardtitle { font-size: 23px; font-weight: 680; letter-spacing: -.025em; line-height: 1.2; }
    .c-glass .gl-cardsub { margin-top: 4px; font-size: 13px; color: #3B6067; line-height: 1.45; }
    .c-glass .gl-field { display: block; margin-bottom: 15px; }
    .c-glass .gl-flabel { display: block; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .07em; text-transform: uppercase; color: #2F555B; margin-bottom: 6px; }
    .c-glass .gl-input { display: block; width: 100%; padding: 13px 15px; border-radius: 13px; background: rgba(255, 255, 255, .62); border: 1px solid rgba(8, 43, 49, .16); box-shadow: inset 0 1px 2px rgba(8, 43, 49, .07), 0 1px 0 rgba(255, 255, 255, .7); font-size: 16px; font-weight: 500; color: #082B31; transition: border-color .2s ease, background-color .2s ease, box-shadow .2s ease; }
    .c-glass .gl-input:hover { border-color: rgba(8, 43, 49, .3); }
    .c-glass .gl-input:focus { background: #FFFFFF; border-color: #0D6B62; box-shadow: 0 0 0 3px rgba(13, 107, 98, .16); }
    .c-glass .gl-submit { width: 100%; margin-top: 4px; }
    .c-glass .gl-form.is-loading .gl-submit { opacity: .82; pointer-events: none; }
    .c-glass .gl-form.is-loading .gl-submit::after { content: ""; width: 13px; height: 13px; border-radius: 50%; border: 2px solid currentColor; border-right-color: transparent; animation: gl-spin .7s linear infinite; }
    .c-glass .gl-form.has-error .gl-input { border-color: #B4361E; background: rgba(255, 244, 239, .8); }
    .c-glass .gl-feedback { min-height: 21px; margin-top: 12px; font-size: 13.5px; line-height: 1.5; color: #3B6067; }
    .c-glass .gl-form .gl-feedback:empty::before { content: "Демо-форма: запрос не покидает страницу."; opacity: .85; }
    .c-glass .gl-form.has-error .gl-feedback { color: #8F2A14; font-weight: 600; }
    .c-glass .gl-form.is-success .gl-feedback { color: #0B5D4F; font-weight: 600; }
    .c-glass .gl-form.is-success .gl-submit { background: #0E6B5A; border-color: #0E6B5A; }
    .c-glass .gl-cardfoot { margin-top: 18px; padding-top: 13px; border-top: 1px dashed rgba(8, 43, 49, .2); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.65; color: #355B61; overflow-wrap: anywhere; }
    .c-glass .gl-cardfoot b { color: #082B31; font-weight: 600; }

    /* --- Проверка текста --- */
    .c-glass .gl-work { padding-top: clamp(26px, 3.4cqw, 48px); padding-bottom: clamp(36px, 4.4cqw, 62px); }
    .c-glass .gl-workhead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 16px 32px; margin-bottom: clamp(20px, 2.4cqw, 32px); }
    .c-glass .gl-workhead .gl-h2 { font-size: clamp(34px, 4.4cqw, 64px); }
    .c-glass .gl-stat { display: inline-flex; align-items: center; gap: 14px; padding: 10px 18px 10px 14px; border-radius: 20px; background: linear-gradient(150deg, rgba(255, 255, 255, .7), rgba(255, 255, 255, .36)); border: 1px solid rgba(255, 255, 255, .86); box-shadow: 0 18px 30px -24px rgba(6, 42, 48, .55), inset 0 1px 0 rgba(255, 255, 255, .85); backdrop-filter: blur(14px); -webkit-backdrop-filter: blur(14px); }
    .c-glass .gl-statnum { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 32px; font-weight: 700; line-height: 1; letter-spacing: -.04em; color: #0A3138; }
    .c-glass .gl-stat b { display: block; font-size: 13.5px; font-weight: 650; line-height: 1.3; }
    .c-glass .gl-stat small { display: block; font-size: 12px; color: #3B6067; line-height: 1.35; }
    .c-glass .gl-worklay { display: grid; grid-template-columns: minmax(0, 1.16fr) minmax(0, .84fr); gap: clamp(22px, 3cqw, 44px); align-items: start; }
    .c-glass .gl-seg { display: inline-flex; flex-wrap: wrap; gap: 3px; padding: 4px; border-radius: 999px; background: rgba(255, 255, 255, .46); border: 1px solid rgba(255, 255, 255, .82); box-shadow: 0 12px 24px -20px rgba(6, 42, 48, .5), inset 0 1px 0 rgba(255, 255, 255, .8); backdrop-filter: blur(14px) saturate(1.15); -webkit-backdrop-filter: blur(14px) saturate(1.15); }
    .c-glass .gl-segbtn { padding: 8px 13px; border-radius: 999px; font-size: 13px; font-weight: 500; color: #33575D; line-height: 1.25; transition: background-color .2s ease, color .2s ease; }
    .c-glass .gl-segbtn:hover { color: #082B31; }
    .c-glass .gl-segbtn[aria-pressed="true"] { background: #0A3138; color: #F1FAF8; font-weight: 600; box-shadow: 0 8px 14px -10px rgba(6, 42, 48, .8); }
    .c-glass .gl-segbtn b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; margin-left: 4px; opacity: .75; }
    .c-glass .gl-toolbar { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 14px; margin-bottom: 14px; }
    .c-glass .gl-sheet { position: relative; overflow: hidden; border-radius: 24px; padding: clamp(20px, 2.4cqw, 32px); background: linear-gradient(165deg, #FFFFFF 0%, #F2F9F8 100%); border: 1px solid rgba(255, 255, 255, .95); box-shadow: 0 32px 52px -34px rgba(6, 42, 48, .5), inset 0 1px 0 rgba(255, 255, 255, .9); }
    .c-glass .gl-sheet-badge { display: inline-flex; align-items: center; gap: 7px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: #0B5D4F; letter-spacing: .01em; padding: 5px 10px; border-radius: 999px; background: rgba(159, 227, 207, .32); border: 1px solid rgba(91, 190, 168, .35); white-space: nowrap; }
    .c-glass .gl-sheet-badge::before { content: ""; width: 7px; height: 7px; border-radius: 50%; background: #3FB39D; box-shadow: 0 0 0 3px rgba(63, 179, 157, .18); }
    .c-glass .gl-work .gl-doc-text { font-size: clamp(15.5px, 1.32cqw, 18px); line-height: 2.1; }
    .c-glass .gl-sweep { position: absolute; left: 0; right: 0; top: -14%; height: 88px; opacity: 0; pointer-events: none; z-index: 4; background: linear-gradient(180deg, rgba(159, 227, 207, 0) 0%, rgba(202, 246, 235, .42) 62%, rgba(255, 255, 255, .95) 100%); }
    .c-glass .gl-work.is-scanning .gl-sweep { animation: gl-sweep .9s cubic-bezier(.35, .5, .35, 1) both; }
    .c-glass .gl-work.is-scanning .gl-pii .gl-frost { animation: gl-frostpulse .45s ease 2 alternate; }
    .c-glass .gl-work.is-scanning [data-action="scan"]::after { content: ""; width: 13px; height: 13px; border-radius: 50%; border: 2px solid currentColor; border-right-color: transparent; animation: gl-spin .7s linear infinite; }
    .c-glass .gl-work.filter-phone .gl-pii:not(.ent-phone),
    .c-glass .gl-work.filter-email .gl-pii:not(.ent-email),
    .c-glass .gl-work.filter-inn .gl-pii:not(.ent-inn) { opacity: .16; }
    .c-glass .gl-work.filter-phone .gl-frow:not([data-cat="phone"]),
    .c-glass .gl-work.filter-email .gl-frow:not([data-cat="email"]),
    .c-glass .gl-work.filter-inn .gl-frow:not([data-cat="inn"]) { opacity: .32; }
    .c-glass .gl-honest { margin-top: 14px; font-size: 13px; line-height: 1.55; color: #3B6067; max-width: 64ch; }
    .c-glass .gl-panel { position: relative; border-radius: 24px; padding: clamp(18px, 2.2cqw, 28px); background: linear-gradient(150deg, rgba(253, 255, 255, .8), rgba(230, 246, 244, .52)); border: 1px solid rgba(255, 255, 255, .88); box-shadow: 0 32px 52px -36px rgba(6, 42, 48, .55), inset 0 1px 0 rgba(255, 255, 255, .9); backdrop-filter: blur(20px) saturate(1.12); -webkit-backdrop-filter: blur(20px) saturate(1.12); }
    .c-glass .gl-panelhead { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 4px 12px; margin-bottom: 6px; }
    .c-glass .gl-panelhead h2 { font-size: 21px; font-weight: 680; letter-spacing: -.025em; line-height: 1.2; }
    .c-glass .gl-panelhead span { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; color: #3B6067; }
    .c-glass .gl-frow { display: grid; grid-template-columns: 32px minmax(0, 1fr); column-gap: 12px; padding: 12px 0; border-bottom: 1px solid rgba(8, 43, 49, .1); transition: opacity .25s ease; }
    .c-glass .gl-frow:first-child { border-top: 1px solid rgba(8, 43, 49, .12); margin-top: 8px; }
    .c-glass .gl-fno { display: grid; place-items: center; width: 30px; height: 30px; border-radius: 50%; background: rgba(255, 255, 255, .64); border: 1px solid rgba(255, 255, 255, .92); box-shadow: inset 0 1px 0 rgba(255, 255, 255, .9), 0 8px 12px -10px rgba(6, 42, 48, .5); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: #0A3138; align-self: start; margin-top: 1px; }
    .c-glass .gl-ftop { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 8px; }
    .c-glass .gl-fcat { font-size: 14px; font-weight: 650; letter-spacing: -.01em; color: #082B31; line-height: 1.35; }
    .c-glass .gl-fdot { width: 8px; height: 8px; border-radius: 50%; flex: none; }
    .c-glass .gl-fdot-phone { background: radial-gradient(circle at 34% 30%, #FFFFFF, #5FCBB4 48%, #2C9C87); }
    .c-glass .gl-fdot-email { background: radial-gradient(circle at 34% 30%, #FFFFFF, #FFD08A 48%, #DF9527); }
    .c-glass .gl-fdot-inn { background: radial-gradient(circle at 34% 30%, #FFFFFF, #9ECDE8 48%, #4A8EB8); }
    .c-glass .gl-fval { margin-top: 3px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13.5px; font-weight: 500; line-height: 1.5; color: #082B31; overflow-wrap: anywhere; }
    .c-glass .gl-fmeta { display: flex; flex-wrap: wrap; gap: 3px 14px; margin-top: 5px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; color: #3B6067; }
    .c-glass .gl-fmeta b { font-weight: 700; color: #082B31; }
    .c-glass .gl-summary { margin-top: 16px; }
    .c-glass .gl-sumline { font-size: 17px; font-weight: 660; letter-spacing: -.015em; line-height: 1.35; color: #082B31; }
    .c-glass .gl-sumline b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; color: #0B5D4F; }
    .c-glass .gl-summeta { margin-top: 5px; font-size: 13px; line-height: 1.5; color: #3B6067; }
    .c-glass .gl-next { margin-top: 11px; font-size: 14px; line-height: 1.55; color: #33585E; }
    .c-glass .gl-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 12px; margin-top: 16px; }
    .c-glass .gl-note { margin-top: 15px; padding-top: 12px; border-top: 1px dashed rgba(8, 43, 49, .18); font-size: 12.5px; line-height: 1.55; color: #3B6067; }
    .c-glass .gl-note b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: #082B31; }

    /* --- Сессии --- */
    .c-glass .gl-sess { padding-top: clamp(26px, 3.4cqw, 48px); padding-bottom: clamp(36px, 4.4cqw, 62px); }
    .c-glass .gl-sesshead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 18px 36px; margin-bottom: 10px; }
    .c-glass .gl-sesshead .gl-h2 { font-size: clamp(34px, 4.4cqw, 64px); }
    .c-glass .gl-sessctl { display: flex; flex-direction: column; align-items: flex-end; gap: 10px; }
    .c-glass .gl-remain { font-size: 14px; color: #33585E; }
    .c-glass .gl-remain strong { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 15px; font-weight: 700; color: #082B31; }
    .c-glass .gl-sessfb { margin: 10px 0 6px; min-height: 21px; font-size: 13.5px; color: #33585E; }
    .c-glass .gl-rows { display: grid; gap: clamp(12px, 1.5cqw, 18px); margin-top: 16px; }
    .c-glass .gl-row { position: relative; overflow: hidden; border-radius: 22px; padding: clamp(16px, 1.9cqw, 24px) clamp(18px, 2.2cqw, 28px); background: linear-gradient(150deg, rgba(247, 253, 252, .9), rgba(214, 236, 233, .68)); border: 1px solid rgba(255, 255, 255, .9); box-shadow: 0 26px 42px -32px rgba(6, 42, 48, .55), inset 0 1px 0 rgba(255, 255, 255, .92); backdrop-filter: blur(18px) saturate(1.12); -webkit-backdrop-filter: blur(18px) saturate(1.12); transition: opacity .3s ease, transform .3s ease; }
    .c-glass .gl-row::before { content: ""; position: absolute; left: 10%; right: 10%; top: 0; height: 1px; background: linear-gradient(90deg, rgba(255, 255, 255, 0), rgba(255, 255, 255, .95), rgba(255, 255, 255, 0)); pointer-events: none; }
    .c-glass .gl-row.is-current { background: linear-gradient(150deg, rgba(255, 255, 255, .64), rgba(244, 252, 251, .3)); border-color: rgba(255, 255, 255, .95); }
    .c-glass .gl-row.is-revoked { opacity: 0; transform: translateY(10px) scale(.985); }
    .c-glass .gl-rowmain { display: flex; flex-wrap: wrap; align-items: center; gap: 12px 14px; }
    .c-glass .gl-deviceicon { display: grid; place-items: center; width: 42px; height: 42px; flex: none; border-radius: 14px; background: rgba(255, 255, 255, .58); border: 1px solid rgba(255, 255, 255, .92); box-shadow: inset 0 1px 0 rgba(255, 255, 255, .85), 0 10px 16px -14px rgba(6, 42, 48, .5); color: #0A3138; }
    .c-glass .gl-deviceicon svg { width: 24px; height: 24px; }
    .c-glass .gl-rowwho { min-width: 0; flex: 1 1 200px; }
    .c-glass .gl-rowname { font-size: clamp(19px, 1.9cqw, 24px); font-weight: 670; letter-spacing: -.024em; line-height: 1.2; color: #082B31; }
    .c-glass .gl-rowplace { margin-top: 3px; font-size: 13.5px; color: #3B6067; line-height: 1.45; }
    .c-glass .gl-rowplace .gl-mono { font-size: 13px; color: #082B31; }
    .c-glass .gl-pill { margin-left: auto; padding: 6px 12px; border-radius: 999px; font-size: 12.5px; font-weight: 650; line-height: 1.3; white-space: nowrap; background: linear-gradient(135deg, rgba(190, 240, 226, .9), rgba(255, 255, 255, .72)); color: #08433D; border: 1px solid rgba(255, 255, 255, .92); box-shadow: inset 0 1px 0 rgba(255, 255, 255, .8), 0 10px 16px -14px rgba(11, 93, 79, .6); }
    .c-glass .gl-rowbottom { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 14px 20px; margin-top: 14px; padding-left: 56px; }
    .c-glass .gl-rowfacts { display: flex; flex-wrap: wrap; gap: 10px clamp(18px, 2.8cqw, 40px); flex: 1 1 320px; }
    .c-glass .gl-fact { min-width: 0; }
    .c-glass .gl-fact dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .05em; text-transform: uppercase; color: #477077; margin-bottom: 2px; }
    .c-glass .gl-fact dd { font-size: 14px; font-weight: 500; color: #082B31; line-height: 1.45; }
    .c-glass .gl-rowbottom .gl-btn-line { flex: none; }
    .c-glass .gl-sessnote { margin-top: 22px; font-size: 14px; line-height: 1.6; color: #33585E; max-width: 78ch; }
    .c-glass .gl-sessnote b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; font-weight: 600; color: #082B31; }

    /* --- API: слоистые панели --- */
    .c-glass .gl-api { position: relative; z-index: 1; padding-top: clamp(26px, 3.6cqw, 52px); padding-bottom: clamp(36px, 4.4cqw, 62px); }
    .c-glass .gl-apihead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 18px 36px; }
    .c-glass .gl-metrics { display: flex; flex-wrap: wrap; gap: 8px; }
    .c-glass .gl-metric { display: inline-flex; align-items: baseline; gap: 8px; padding: 10px 16px; border-radius: 999px; background: rgba(233, 247, 245, .08); border: 1px solid rgba(255, 255, 255, .15); box-shadow: inset 0 1px 0 rgba(255, 255, 255, .12); backdrop-filter: blur(12px); -webkit-backdrop-filter: blur(12px); }
    .c-glass .gl-metric b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 18px; font-weight: 700; color: #EAF8F4; line-height: 1.2; }
    .c-glass .gl-metric span { font-size: 12.5px; color: #A9C7C6; }
    .c-glass .gl-seg-dark { margin-top: clamp(20px, 2.4cqw, 30px); background: rgba(233, 247, 245, .07); border-color: rgba(255, 255, 255, .15); box-shadow: inset 0 1px 0 rgba(255, 255, 255, .1); }
    .c-glass .gl-seg-dark .gl-segbtn { color: #B5D1D0; }
    .c-glass .gl-seg-dark .gl-segbtn:hover { color: #FFFFFF; }
    .c-glass .gl-seg-dark .gl-segbtn[aria-pressed="true"] { background: #EAF8F4; color: #062A30; box-shadow: 0 8px 16px -10px rgba(0, 0, 0, .6); }
    .c-glass .gl-groups { margin-top: clamp(8px, 1.2cqw, 16px); display: grid; gap: clamp(14px, 1.8cqw, 22px); }
    .c-glass .gl-group { border-radius: 24px; padding: clamp(16px, 2.2cqw, 28px); background: linear-gradient(155deg, rgba(230, 248, 245, .115), rgba(230, 248, 245, .045)); border: 1px solid rgba(226, 248, 244, .16); box-shadow: 0 32px 52px -38px rgba(0, 0, 0, .75), inset 0 1px 0 rgba(255, 255, 255, .14); backdrop-filter: blur(18px) saturate(1.1); -webkit-backdrop-filter: blur(18px) saturate(1.1); }
    .c-glass .gl-group[data-api-group="pipeline"] { border-color: rgba(242, 169, 59, .42); background: linear-gradient(155deg, rgba(242, 169, 59, .15), rgba(230, 248, 245, .045)); }
    .c-glass .gl-grouphead { display: flex; flex-wrap: wrap; align-items: baseline; gap: 6px 12px; margin-bottom: 10px; }
    .c-glass .gl-grouptitle { font-size: clamp(20px, 1.9cqw, 26px); font-weight: 680; letter-spacing: -.025em; line-height: 1.2; color: #F1FAF8; }
    .c-glass .gl-groupcount { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: #B7E9DC; padding: 4px 9px; border-radius: 999px; background: rgba(159, 227, 207, .12); border: 1px solid rgba(159, 227, 207, .24); white-space: nowrap; }
    .c-glass .gl-group[data-api-group="pipeline"] .gl-groupcount { color: #FFD79A; background: rgba(242, 169, 59, .14); border-color: rgba(242, 169, 59, .34); }
    .c-glass .gl-groupnote { flex-basis: 100%; font-size: 13.5px; line-height: 1.55; color: #A9C7C6; max-width: 86ch; }
    .c-glass .gl-routes { margin-top: 6px; }
    .c-glass .gl-route { display: grid; grid-template-columns: minmax(0, 1fr) auto; column-gap: 12px; align-items: start; border-top: 1px solid rgba(255, 255, 255, .09); }
    .c-glass .gl-route details { min-width: 0; }
    .c-glass .gl-rsum { display: grid; grid-template-columns: 64px minmax(0, 1fr) 18px; align-items: baseline; column-gap: 12px; padding: 12px 0; cursor: pointer; list-style: none; }
    .c-glass .gl-rsum::-webkit-details-marker { display: none; }
    .c-glass .gl-method { display: inline-flex; align-items: center; justify-content: center; justify-self: start; min-width: 58px; padding: 5px 8px; border-radius: 8px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .03em; line-height: 1.25; border: 1px solid transparent; }
    .c-glass .gl-m-get { background: rgba(159, 227, 207, .16); color: #C8F6E8; border-color: rgba(159, 227, 207, .36); }
    .c-glass .gl-m-post { background: rgba(242, 169, 59, .18); color: #FFD79A; border-color: rgba(242, 169, 59, .4); }
    .c-glass .gl-m-delete { background: rgba(244, 178, 166, .16); color: #FFC6BA; border-color: rgba(244, 178, 166, .36); }
    .c-glass .gl-m-html { background: rgba(233, 247, 245, .07); color: #D6E8E7; border-color: rgba(255, 255, 255, .2); }
    .c-glass .gl-m-cqrs { background: rgba(242, 169, 59, .18); color: #FFD79A; border-color: rgba(242, 169, 59, .4); border-style: dashed; }
    .c-glass .gl-sumtext { display: grid; grid-template-columns: minmax(0, 1.06fr) minmax(0, 1fr); column-gap: 16px; row-gap: 4px; align-items: baseline; min-width: 0; }
    .c-glass .gl-path { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; font-weight: 600; color: #F4FBF9; overflow-wrap: anywhere; line-height: 1.5; }
    .c-glass .gl-rtitle { font-size: 14.5px; line-height: 1.5; color: #E6F2F1; }
    .c-glass .gl-rtag { grid-column: 1 / -1; font-size: 12px; font-weight: 600; color: #FFD79A; line-height: 1.4; }
    .c-glass .gl-caret { width: 8px; height: 8px; border-right: 2px solid #9BBDBD; border-bottom: 2px solid #9BBDBD; transform: rotate(45deg); transition: transform .2s ease; align-self: center; justify-self: end; margin-top: -3px; }
    .c-glass .gl-route details[open] .gl-caret { transform: rotate(-135deg); margin-top: 3px; }
    .c-glass .gl-copy { margin-top: 10px; font-family: 'Onest Variable', system-ui, sans-serif; font-size: 12.5px; font-weight: 550; color: #CFE8E5; padding: 7px 12px; border-radius: 999px; border: 1px solid rgba(255, 255, 255, .16); background: rgba(255, 255, 255, .06); white-space: nowrap; line-height: 1.25; transition: background-color .2s ease, color .2s ease; }
    .c-glass .gl-copy:hover { background: rgba(255, 255, 255, .14); color: #FFFFFF; }
    .c-glass .gl-rbody { padding: 2px 0 16px 76px; }
    .c-glass .gl-rbody dl { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px 24px; }
    .c-glass .gl-rbody dl > div { min-width: 0; }
    .c-glass .gl-rbody .gl-wide { grid-column: 1 / -1; }
    .c-glass .gl-rbody dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .05em; text-transform: uppercase; color: #9BBDBD; margin-bottom: 3px; }
    .c-glass .gl-rbody dd { font-size: 14px; line-height: 1.55; color: #E6F2F1; overflow-wrap: anywhere; }
    .c-glass .gl-rbody dd.gl-mono { font-size: 12.5px; }
    .c-glass .gl-api-note { margin-top: 22px; padding: 14px 18px; border-radius: 16px; background: rgba(233, 247, 245, .06); border: 1px solid rgba(255, 255, 255, .12); font-size: 13px; line-height: 1.6; color: #A9C7C6; max-width: 90ch; }

    @container (max-width: 1000px) {
      .c-glass .gl-worklay { grid-template-columns: minmax(0, 1fr); }
      .c-glass .gl-login { grid-template-columns: minmax(0, 1fr); }
      .c-glass .gl-card { max-width: 520px; }
      .c-glass .gl-rbody { padding-left: 0; }
      .c-glass .gl-login::before { display: none; }
    }
    @container (max-width: 860px) {
      .c-glass .gl-hero { grid-template-columns: minmax(0, 1fr); gap: 34px; align-items: start; }
      .c-glass .gl-steps { grid-template-columns: minmax(0, 1fr); }
      .c-glass .gl-step + .gl-step { border-left: 0; border-top: 1px solid rgba(8, 43, 49, .12); padding-left: 0; padding-top: 16px; margin-top: 16px; }
      .c-glass .gl-step { padding-right: 0; }
      .c-glass .gl-sessctl { align-items: flex-start; }
      .c-glass .gl-sumtext { grid-template-columns: minmax(0, 1fr); }
      .c-glass .gl-close { align-items: flex-start; }
      .c-glass .gl-rowbottom { padding-left: 0; }
      .c-glass .gl-close { flex-direction: column; }
    }
    @container (max-width: 560px) {
      .c-glass .gl-top { gap: 8px 12px; }
      .c-glass .gl-brand { font-size: 18px; }
      .c-glass .gl-nav { flex-wrap: nowrap; gap: 0; padding: 3px; }
      .c-glass .gl-tab { padding: 7px 9px; font-size: 13px; white-space: nowrap; }
      .c-glass .gl-h1 { font-size: clamp(38px, 11.2cqw, 54px); }
      .c-glass .gl-h2, .c-glass .gl-workhead .gl-h2, .c-glass .gl-sesshead .gl-h2 { font-size: clamp(32px, 10cqw, 44px); }
      .c-glass .gl-h1s { font-size: clamp(34px, 10.4cqw, 46px); }
      .c-glass .gl-floats { justify-content: flex-start; margin-top: 12px; padding: 0; }
      .c-glass .gl-rowbottom { flex-direction: column; align-items: flex-start; }
      .c-glass .gl-pill { margin-left: 0; }
      .c-glass .gl-rowmain { align-items: flex-start; }
      .c-glass .gl-rowwho { flex-basis: calc(100% - 60px); }
      .c-glass .gl-sessctl { align-items: stretch; width: 100%; }
      .c-glass .gl-sessctl .gl-btn-primary { width: 100%; }
      .c-glass .gl-rbody dl { grid-template-columns: minmax(0, 1fr); }
      .c-glass .gl-route { column-gap: 8px; }
      .c-glass .gl-rsum { grid-template-columns: 60px minmax(0, 1fr) 14px; column-gap: 8px; }
      .c-glass .gl-doc, .c-glass .gl-sheet, .c-glass .gl-panel, .c-glass .gl-group, .c-glass .gl-card { padding: 18px 16px; }
      .c-glass .gl-rbody { padding-bottom: 12px; }
    }
  `;

  /* ====================================================================== */
  /*  I3 · ШУМ / NOISE                                                      */
  /* ====================================================================== */

  var CSS_NOISE = `
    .c-noise {
      --ns-paper: #F1EFE8;
      --ns-black: #0B0B0D;
      --ns-blue: #2B4BFF;
      --ns-blue-soft: #96A8FF;
      --ns-orange: #FF5A1F;
      --ns-orange-deep: #B83A0E;
      position: relative;
      overflow: hidden;
      color: var(--ns-black);
      font-family: 'JetBrains Mono Variable', ui-monospace, 'Courier New', monospace;
      font-size: 15px;
      line-height: 1.65;
      text-align: left;
      background-color: var(--ns-paper);
      background-image: radial-gradient(rgba(11, 11, 13, .09) .6px, transparent .9px);
      background-size: 5px 5px;
      -webkit-font-smoothing: antialiased;
    }
    .c-noise button { font: inherit; color: inherit; background: none; border: 0; border-radius: 0; margin: 0; padding: 0; cursor: pointer; text-align: inherit; letter-spacing: inherit; }
    .c-noise input { font: inherit; color: inherit; }
    .c-noise h1, .c-noise h2, .c-noise h3, .c-noise p, .c-noise ol, .c-noise ul, .c-noise dl, .c-noise dd, .c-noise dt, .c-noise figure { margin: 0; padding: 0; }
    .c-noise ol, .c-noise ul { list-style: none; }
    .c-noise [hidden] { display: none !important; }
    .c-noise .ns-pad { padding-left: clamp(18px, 4.2cqw, 60px); padding-right: clamp(18px, 4.2cqw, 60px); }
    .c-noise button:focus-visible, .c-noise input:focus-visible, .c-noise summary:focus-visible { outline: 2px solid var(--ns-blue); outline-offset: 3px; }
    .c-noise .ns-dark { background-color: var(--ns-black); background-image: none; color: var(--ns-paper); }
    .c-noise .ns-dark button:focus-visible, .c-noise .ns-dark input:focus-visible, .c-noise .ns-dark summary:focus-visible { outline-color: var(--ns-blue-soft); }

    @keyframes ns-sweep { 0% { top: -10%; opacity: 0; } 14% { opacity: 1; } 86% { opacity: 1; } 100% { top: 102%; opacity: 0; } }
    @keyframes ns-blink { 50% { opacity: .15; } }
    @keyframes ns-jitter { 0% { transform: translateY(-50%) translateX(0); } 100% { transform: translateY(-50%) translateX(1px); } }
    @keyframes ns-settle { from { opacity: .25; } to { opacity: 1; } }

    /* --- Шапка --- */
    .c-noise .ns-top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 24px; padding-top: 16px; padding-bottom: 13px; border-bottom: 1.5px solid var(--ns-black); }
    .c-noise .ns-dark .ns-top { border-bottom-color: rgba(241, 239, 232, .25); }
    .c-noise .ns-brand { display: inline-flex; align-items: center; gap: 9px; font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 700; font-size: 16px; letter-spacing: -.02em; line-height: 1; }
    .c-noise .ns-brandmark { width: 24px; height: 24px; flex: none; }
    .c-noise .ns-nav { display: flex; flex-wrap: wrap; align-items: center; gap: 2px 4px; }
    .c-noise .ns-tab { padding: 6px 9px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12.5px; font-weight: 600; letter-spacing: .05em; text-transform: uppercase; line-height: 1.3; color: inherit; }
    .c-noise .ns-tab:hover { background: var(--ns-blue); color: var(--ns-paper); }
    .c-noise .ns-tab.is-active { background: var(--ns-black); color: var(--ns-paper); }
    .c-noise .ns-dark .ns-tab.is-active { background: var(--ns-paper); color: var(--ns-black); }
    .c-noise .ns-dark .ns-tab:hover { background: var(--ns-blue); color: var(--ns-paper); }

    /* --- Кнопки --- */
    .c-noise .ns-btn { display: inline-flex; align-items: center; justify-content: center; gap: 10px; padding: 15px 22px; font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 600; font-size: 12px; letter-spacing: .035em; line-height: 1.25; text-transform: uppercase; transition: background-color .18s ease, color .18s ease, border-color .18s ease; }
    .c-noise .ns-btn-ink { background: var(--ns-black); color: var(--ns-paper); border: 1.5px solid var(--ns-black); }
    .c-noise .ns-btn-ink:hover { background: var(--ns-blue); border-color: var(--ns-blue); color: var(--ns-paper); }
    .c-noise .ns-btn-paper { background: var(--ns-paper); color: var(--ns-black); border: 1.5px solid var(--ns-paper); }
    .c-noise .ns-btn-paper:hover { background: var(--ns-blue); border-color: var(--ns-blue); color: var(--ns-paper); }
    .c-noise .ns-btn-line { background: transparent; color: var(--ns-black); border: 1.5px solid var(--ns-black); }
    .c-noise .ns-btn-line:hover { background: var(--ns-blue); border-color: var(--ns-blue); color: var(--ns-paper); }
    .c-noise .ns-btn-line-light { background: transparent; color: var(--ns-paper); border: 1.5px solid rgba(241, 239, 232, .6); }
    .c-noise .ns-btn-line-light:hover { background: var(--ns-paper); border-color: var(--ns-paper); color: var(--ns-black); }
    .c-noise .ns-btn-orange { background: var(--ns-orange); color: var(--ns-black); border: 1.5px solid var(--ns-orange); }
    .c-noise .ns-btn-orange:hover { background: var(--ns-paper); border-color: var(--ns-paper); color: var(--ns-black); }
    .c-noise .ns-btn-sm { padding: 11px 15px; font-size: 12px; }
    .c-noise .ns-btn > span[aria-hidden="true"] { transition: transform .18s ease; }
    .c-noise .ns-btn:hover > span[aria-hidden="true"] { transform: translateX(3px); }

    /* --- Типографика --- */
    .c-noise .ns-h1 { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 800; letter-spacing: -.04em; color: var(--ns-black); }
    .c-noise .ns-h1-a, .c-noise .ns-h1-c { display: flex; align-items: center; gap: .12em; font-size: clamp(42px, 6.5cqw, 96px); line-height: .98; white-space: nowrap; }
    .c-noise .ns-h1-b { display: block; font-size: clamp(27px, 4.05cqw, 60px); line-height: 1.12; font-weight: 700; white-space: nowrap; }
    .c-noise .ns-h1-c { color: var(--ns-blue); }
    .c-noise .ns-crumble { height: .56em; width: auto; flex: none; shape-rendering: crispEdges; margin-left: -0.03em; animation: ns-settle .9s steps(4, end) both; }
    .c-noise .ns-deck { margin-top: clamp(18px, 2cqw, 26px); max-width: 46ch; font-size: clamp(14.5px, 1.15cqw, 16px); line-height: 1.72; color: #2C2C33; }
    .c-noise .ns-cta { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 12px; margin-top: clamp(22px, 2.6cqw, 32px); }
    .c-noise .ns-key { display: flex; flex-wrap: wrap; gap: 8px 22px; margin-top: 24px; font-size: 12.5px; line-height: 1.5; color: #3A3A42; }
    .c-noise .ns-key li { display: inline-flex; align-items: center; gap: 8px; }
    .c-noise .ns-swatch { width: 14px; height: 14px; flex: none; display: inline-block; }
    .c-noise .ns-sw-signal { background: var(--ns-black); }
    .c-noise .ns-sw-noise { background: linear-gradient(90deg, var(--ns-blue) 50%, var(--ns-black) 50%) 0 0 / 7px 7px, linear-gradient(90deg, var(--ns-black) 50%, var(--ns-blue) 50%) 0 0 / 14px 14px; }
    .c-noise .ns-sw-marker { border: 1.5px solid var(--ns-black); background: linear-gradient(135deg, transparent 46%, var(--ns-blue) 46% 54%, transparent 54%); }
    .c-noise .ns-h2 { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 750; font-size: clamp(30px, 4.3cqw, 62px); line-height: 1.04; letter-spacing: -.038em; color: var(--ns-black); }
    .c-noise .ns-dark .ns-h2 { color: var(--ns-paper); }
    .c-noise .ns-lead { margin-top: 14px; max-width: 58ch; font-size: clamp(14px, 1.12cqw, 15.5px); line-height: 1.7; color: #34343B; }
    .c-noise .ns-dark .ns-lead { color: #B7B9C7; }

    /* --- Обзор --- */
    .c-noise .ns-hero { display: grid; grid-template-columns: minmax(0, 1.06fr) minmax(0, .94fr); gap: clamp(26px, 3.8cqw, 58px); align-items: center; padding-top: clamp(28px, 3.8cqw, 56px); padding-bottom: clamp(30px, 4cqw, 56px); }
    .c-noise .ns-plate { min-width: 0; background: var(--ns-blue); color: var(--ns-paper); }
    .c-noise .ns-plate-head { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 14px; padding: 11px 18px; background: var(--ns-black); color: var(--ns-paper); font-size: 12px; font-weight: 600; letter-spacing: .08em; text-transform: uppercase; line-height: 1.4; }
    .c-noise .ns-plate-head span:last-child { color: var(--ns-blue-soft); }
    .c-noise .ns-plate-doc { padding: clamp(20px, 2.4cqw, 34px) clamp(18px, 2.2cqw, 30px); }
    .c-noise .ns-plate-title { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 650; font-size: clamp(17px, 1.5cqw, 21px); letter-spacing: -.02em; line-height: 1.25; margin-bottom: 12px; }
    .c-noise .ns-plate-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 14px; padding: 10px 18px; border-top: 1px solid rgba(241, 239, 232, .35); font-size: 12px; line-height: 1.45; letter-spacing: .02em; }
    .c-noise .ns-doc-text { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(14px, 1.2cqw, 16px); line-height: 2.15; overflow-wrap: anywhere; }
    .c-noise .ns-doc-blue { color: var(--ns-paper); }
    .c-noise .ns-doc-paper { color: var(--ns-black); font-size: clamp(14px, 1.22cqw, 16px); }
    .c-noise .ns-pii { position: relative; display: inline-block; padding: 0 1px; color: transparent; background-color: transparent; line-height: inherit; vertical-align: baseline; transition: opacity .2s ease; }
    .c-noise .ns-pii .ns-ghost { color: transparent; }
    .c-noise .ns-mosaic { position: absolute; left: -2px; right: -2px; top: 50%; width: calc(100% + 4px); height: 1.42em; transform: translateY(-50%); display: block; shape-rendering: crispEdges; pointer-events: none; }
    .c-noise .ns-plate-note { margin-top: 12px; font-size: 12.5px; line-height: 1.55; color: #3A3A42; }
    .c-noise .ns-strip { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px 22px; padding: 11px clamp(18px, 4.2cqw, 60px); background: var(--ns-black); color: var(--ns-paper); font-size: 12px; font-weight: 600; letter-spacing: .1em; text-transform: uppercase; line-height: 1.4; }
    .c-noise .ns-strip i { display: inline-block; width: 7px; height: 7px; background: var(--ns-blue); flex: none; }
    .c-noise .ns-strip i:nth-of-type(2n) { background: var(--ns-orange); }
    .c-noise .ns-steps { padding-top: clamp(12px, 1.8cqw, 22px); padding-bottom: clamp(30px, 3.6cqw, 50px); }
    .c-noise .ns-step { display: grid; grid-template-columns: 86px minmax(150px, .44fr) minmax(0, 1fr); gap: 8px 24px; align-items: baseline; padding: clamp(18px, 2.2cqw, 26px) 0; border-top: 1.5px solid var(--ns-black); }
    .c-noise .ns-step:last-child { border-bottom: 1.5px solid var(--ns-black); }
    .c-noise .ns-stepno { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 500; font-size: clamp(28px, 3.2cqw, 44px); line-height: 1; color: var(--ns-blue); letter-spacing: -.03em; }
    .c-noise .ns-steptitle { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 650; font-size: clamp(17px, 1.7cqw, 22px); line-height: 1.2; letter-spacing: -.025em; }
    .c-noise .ns-steptext { font-size: clamp(13.5px, 1.08cqw, 15px); line-height: 1.68; color: #2F2F36; max-width: 64ch; }
    .c-noise .ns-close { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 22px 40px; padding: clamp(28px, 3.8cqw, 54px) clamp(18px, 4.2cqw, 60px); background: var(--ns-black); color: var(--ns-paper); }
    .c-noise .ns-closeh { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 750; font-size: clamp(24px, 3.1cqw, 46px); line-height: 1.08; letter-spacing: -.035em; max-width: 19ch; }
    .c-noise .ns-closeh span { color: var(--ns-blue-soft); }
    .c-noise .ns-closeside { max-width: 40ch; }
    .c-noise .ns-closetext { font-size: 14px; line-height: 1.68; color: #B7B9C7; margin-bottom: 16px; }
    .c-noise .ns-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 8px 24px; padding-top: 16px; padding-bottom: 24px; border-top: 1.5px solid var(--ns-black); font-size: 12px; letter-spacing: .03em; line-height: 1.5; text-transform: uppercase; }
    .c-noise .ns-dark .ns-foot { border-top-color: rgba(241, 239, 232, .25); color: #B7B9C7; }

    /* --- Вход --- */
    .c-noise .ns-login { display: grid; grid-template-columns: minmax(0, 1.04fr) minmax(0, .96fr); min-height: 540px; }
    .c-noise .ns-login-art { display: flex; flex-direction: column; justify-content: space-between; gap: 30px; background: var(--ns-blue); color: var(--ns-paper); padding: clamp(26px, 4.2cqw, 60px) clamp(20px, 4cqw, 58px); overflow: hidden; }
    .c-noise .ns-login-art .ns-h2 { color: var(--ns-paper); }
    .c-noise .ns-login-deck { margin-top: 18px; max-width: 42ch; font-size: clamp(14px, 1.14cqw, 15.5px); line-height: 1.7; color: #E4E7FF; }
    .c-noise .ns-pixelfield { display: block; width: 100%; height: clamp(44px, 4.6cqw, 72px); shape-rendering: crispEdges; }
    .c-noise .ns-login-side { padding: clamp(26px, 4.2cqw, 60px) clamp(20px, 4cqw, 58px); display: flex; flex-direction: column; justify-content: center; }
    .c-noise .ns-formkick { font-size: 12px; font-weight: 600; letter-spacing: .1em; text-transform: uppercase; color: #4A4A52; line-height: 1.4; }
    .c-noise .ns-formtitle { margin-top: 8px; font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 700; font-size: clamp(22px, 2.3cqw, 30px); line-height: 1.14; letter-spacing: -.03em; }
    .c-noise .ns-form { margin-top: 26px; }
    .c-noise .ns-field { display: block; margin-bottom: 16px; }
    .c-noise .ns-flabel { display: block; font-size: 12px; font-weight: 600; letter-spacing: .08em; text-transform: uppercase; color: #3A3A42; margin-bottom: 6px; line-height: 1.4; }
    .c-noise .ns-input { display: block; width: 100%; padding: 13px 14px; background: transparent; border: 1.5px solid var(--ns-black); border-radius: 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 15px; font-weight: 500; color: var(--ns-black); transition: border-color .18s ease, box-shadow .18s ease, background-color .18s ease; }
    .c-noise .ns-input:hover { background: rgba(255, 255, 255, .5); }
    .c-noise .ns-input:focus { outline: none; border-color: var(--ns-blue); box-shadow: 0 0 0 1px var(--ns-blue); background: #FFFFFF; }
    .c-noise .ns-input:focus-visible { outline: 2px solid var(--ns-blue); outline-offset: 2px; }
    .c-noise .ns-submit { width: 100%; margin-top: 4px; }
    .c-noise .ns-form.is-loading .ns-submit { background: var(--ns-blue); border-color: var(--ns-blue); color: var(--ns-paper); pointer-events: none; }
    .c-noise .ns-form.is-loading .ns-submit::after { content: ""; width: 10px; height: 10px; background: currentColor; animation: ns-blink .55s steps(2) infinite; }
    .c-noise .ns-form.has-error .ns-input { border-color: var(--ns-orange-deep); box-shadow: 0 0 0 1px var(--ns-orange-deep); }
    .c-noise .ns-feedback { min-height: 21px; margin-top: 12px; font-size: 13px; line-height: 1.5; color: #3A3A42; }
    .c-noise .ns-form .ns-feedback:empty::before { content: "Демо-вход: запрос никуда не отправляется."; opacity: .82; }
    .c-noise .ns-form.has-error .ns-feedback { color: var(--ns-orange-deep); font-weight: 600; }
    .c-noise .ns-form.is-success .ns-feedback { color: #1646B8; font-weight: 600; }
    .c-noise .ns-form.is-success .ns-submit { background: var(--ns-blue); border-color: var(--ns-blue); color: var(--ns-paper); }
    .c-noise .ns-demo { margin-top: 20px; padding-top: 14px; border-top: 1.5px solid var(--ns-black); font-size: 12.5px; line-height: 1.68; color: #3A3A42; overflow-wrap: anywhere; }
    .c-noise .ns-demo b { color: var(--ns-black); font-weight: 700; text-transform: uppercase; letter-spacing: .06em; font-size: 12px; }

    /* --- Проверка текста (тёмная сцена) --- */
    .c-noise .ns-work { padding-top: clamp(26px, 3.4cqw, 48px); padding-bottom: clamp(36px, 4.2cqw, 60px); }
    .c-noise .ns-workhead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 16px 32px; margin-bottom: clamp(20px, 2.4cqw, 32px); }
    .c-noise .ns-total { display: flex; align-items: center; gap: 12px; padding: 8px 14px; border: 1.5px solid rgba(241, 239, 232, .4); }
    .c-noise .ns-total b { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 700; font-size: 34px; line-height: 1; letter-spacing: -.04em; color: var(--ns-blue-soft); }
    .c-noise .ns-total span { font-size: 12px; line-height: 1.45; text-transform: uppercase; letter-spacing: .06em; color: #C9CBD8; }
    .c-noise .ns-worklay { display: grid; grid-template-columns: minmax(0, 1.12fr) minmax(0, .88fr); gap: clamp(22px, 3cqw, 44px); align-items: start; }
    .c-noise .ns-toolbar { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 18px; margin-bottom: 14px; }
    .c-noise .ns-tabs { display: flex; flex-wrap: wrap; gap: 0; }
    .c-noise .ns-tabchip { padding: 8px 12px; border: 1.5px solid rgba(241, 239, 232, .45); margin-left: -1.5px; font-size: 12px; font-weight: 600; letter-spacing: .04em; text-transform: uppercase; line-height: 1.3; color: var(--ns-paper); transition: background-color .18s ease, color .18s ease, border-color .18s ease; }
    .c-noise .ns-tabchip:first-child { margin-left: 0; }
    .c-noise .ns-tabchip:hover { border-color: var(--ns-paper); }
    .c-noise .ns-tabchip[aria-pressed="true"] { position: relative; z-index: 1; background: var(--ns-blue); border-color: var(--ns-blue); color: var(--ns-paper); }
    .c-noise .ns-toolbar-note { font-size: 12px; letter-spacing: .08em; text-transform: uppercase; color: #9B9EAF; }
    .c-noise .ns-sheet { position: relative; overflow: hidden; background: var(--ns-paper); color: var(--ns-black); padding: clamp(18px, 2.4cqw, 32px); }
    .c-noise .ns-sheet-head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 4px 14px; padding-bottom: 12px; margin-bottom: 14px; border-bottom: 1.5px solid var(--ns-black); }
    .c-noise .ns-sheet-title { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 650; font-size: clamp(17px, 1.55cqw, 21px); letter-spacing: -.02em; line-height: 1.25; }
    .c-noise .ns-sheet-meta { font-size: 12px; letter-spacing: .04em; color: #4A4A52; text-transform: uppercase; line-height: 1.5; }
    .c-noise .ns-sheet-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 14px; margin-top: 16px; padding-top: 11px; border-top: 1px solid rgba(11, 11, 13, .25); font-size: 12px; line-height: 1.5; color: #3A3A42; }
    .c-noise .ns-scanbar { position: absolute; left: 0; right: 0; top: -10%; height: 34px; opacity: 0; pointer-events: none; z-index: 3; background: linear-gradient(180deg, rgba(43, 75, 255, 0) 0%, rgba(43, 75, 255, .28) 62%, #2B4BFF 100%); }
    .c-noise .ns-work.is-scanning .ns-scanbar { animation: ns-sweep .9s cubic-bezier(.35, .5, .35, 1) both; }
    .c-noise .ns-work.is-scanning .ns-mosaic { animation: ns-jitter .15s steps(2) 5 alternate; }
    .c-noise .ns-work.is-scanning [data-action="scan"]::after { content: ""; width: 10px; height: 10px; background: currentColor; animation: ns-blink .5s steps(2) infinite; }
    .c-noise .ns-work.filter-phone .ns-pii:not(.ent-phone),
    .c-noise .ns-work.filter-email .ns-pii:not(.ent-email),
    .c-noise .ns-work.filter-inn .ns-pii:not(.ent-inn) { opacity: .16; }
    .c-noise .ns-work.filter-phone .ns-frow:not([data-cat="phone"]),
    .c-noise .ns-work.filter-email .ns-frow:not([data-cat="email"]),
    .c-noise .ns-work.filter-inn .ns-frow:not([data-cat="inn"]) { opacity: .3; }
    .c-noise .ns-honest { margin-top: 14px; font-size: 12.5px; line-height: 1.6; color: #A9ACBD; max-width: 66ch; }
    .c-noise .ns-honest strong { color: var(--ns-paper); font-weight: 600; }
    .c-noise .ns-demo { overflow-wrap: anywhere; }
    .c-noise .ns-register { min-width: 0; border: 1.5px solid rgba(241, 239, 232, .32); padding: clamp(18px, 2.2cqw, 28px); }
    .c-noise .ns-reghead { display: flex; flex-wrap: wrap; align-items: baseline; gap: 6px 12px; padding-bottom: 12px; border-bottom: 1.5px solid var(--ns-paper); }
    .c-noise .ns-regkick { font-size: 12px; font-weight: 700; letter-spacing: .1em; text-transform: uppercase; color: var(--ns-blue-soft); }
    .c-noise .ns-reghead h2 { flex-basis: 100%; font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 650; font-size: clamp(20px, 2cqw, 26px); letter-spacing: -.028em; line-height: 1.18; color: var(--ns-paper); }
    .c-noise .ns-frow { display: grid; grid-template-columns: 32px minmax(0, 1fr); column-gap: 12px; padding: 12px 0; border-bottom: 1px solid rgba(241, 239, 232, .2); transition: opacity .25s ease; }
    .c-noise .ns-fno { font-size: 13px; font-weight: 700; color: var(--ns-blue-soft); line-height: 1.5; padding-top: 2px; }
    .c-noise .ns-fcat { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 600; font-size: 13.5px; letter-spacing: -.005em; line-height: 1.4; }
    .c-noise .ns-frow[data-cat="phone"] .ns-fcat { color: var(--ns-blue-soft); }
    .c-noise .ns-frow[data-cat="email"] .ns-fcat { color: var(--ns-paper); }
    .c-noise .ns-frow[data-cat="inn"] .ns-fcat { color: var(--ns-orange); }
    .c-noise .ns-fval { margin-top: 4px; font-size: 14px; font-weight: 500; line-height: 1.5; color: var(--ns-paper); overflow-wrap: anywhere; }
    .c-noise .ns-fmeta { display: flex; flex-wrap: wrap; gap: 2px 14px; margin-top: 5px; font-size: 12px; line-height: 1.5; color: #A9ACBD; }
    .c-noise .ns-fmeta b { color: var(--ns-paper); font-weight: 600; }
    .c-noise .ns-summary { margin-top: 18px; }
    .c-noise .ns-sumline { display: flex; align-items: baseline; gap: 10px; font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 700; font-size: clamp(30px, 3.2cqw, 44px); line-height: 1; letter-spacing: -.04em; color: var(--ns-paper); }
    .c-noise .ns-sumline span { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-weight: 500; font-size: 13px; letter-spacing: .6px; text-transform: uppercase; color: #A9ACBD; }
    .c-noise .ns-sumline b { color: var(--ns-blue-soft); font-weight: 700; }
    .c-noise .ns-summeta { margin-top: 8px; font-size: 12.5px; line-height: 1.6; color: #C9CBD8; }
    .c-noise .ns-next { margin-top: 10px; font-size: 13px; line-height: 1.62; color: #B7B9C7; }
    .c-noise .ns-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 12px; margin-top: 16px; }
    .c-noise .ns-regnote { margin-top: 15px; padding-top: 12px; border-top: 1px solid rgba(241, 239, 232, .22); font-size: 12px; line-height: 1.58; color: #A9ACBD; }
    .c-noise .ns-regnote b { color: var(--ns-paper); font-weight: 600; }

    /* --- Сессии (тёмная сцена) --- */
    .c-noise .ns-sess { padding-top: clamp(26px, 3.4cqw, 48px); padding-bottom: clamp(36px, 4.2cqw, 60px); }
    .c-noise .ns-sesshead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 18px 36px; margin-bottom: 8px; }
    .c-noise .ns-sessctl { display: flex; flex-direction: column; align-items: flex-end; gap: 10px; }
    .c-noise .ns-countline { font-size: 12.5px; font-weight: 600; letter-spacing: .06em; text-transform: uppercase; color: #C9CBD8; line-height: 1.5; }
    .c-noise .ns-countline b { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 600; font-size: 15px; letter-spacing: 0; color: var(--ns-paper); }
    .c-noise .ns-countline b[data-session-count] { color: var(--ns-orange); }
    .c-noise .ns-sessfb { margin: 12px 0 6px; min-height: 21px; font-size: 13px; line-height: 1.5; color: #C9CBD8; }
    .c-noise .ns-channels { margin-top: 16px; border-top: 1.5px solid var(--ns-paper); }
    .c-noise .ns-channel { display: grid; grid-template-columns: 132px minmax(0, .82fr) minmax(0, 1.06fr) auto; gap: 14px 22px; align-items: center; padding: 22px 0; border-bottom: 1px solid rgba(241, 239, 232, .25); transition: opacity .28s ease, transform .28s ease; }
    .c-noise .ns-channel.is-current { background: var(--ns-blue); color: var(--ns-paper); padding-left: 18px; padding-right: 18px; margin-left: -18px; margin-right: -18px; border-bottom-color: var(--ns-blue); }
    .c-noise .ns-channel.is-revoked { opacity: 0; transform: translateX(16px); }
    .c-noise .ns-chno { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 600; font-size: 13px; letter-spacing: .06em; line-height: 1.3; }
    .c-noise .ns-chtag { display: block; margin-top: 6px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .06em; color: #DDE2FF; }
    .c-noise .ns-chname { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 600; font-size: clamp(18px, 1.8cqw, 23px); letter-spacing: -.025em; line-height: 1.2; }
    .c-noise .ns-chplace { margin-top: 5px; font-size: 12.5px; line-height: 1.5; color: inherit; }
    .c-noise .ns-channel:not(.is-current) .ns-chplace { color: #B7B9C7; }
    .c-noise .ns-chfacts { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 9px 20px; }
    .c-noise .ns-chfact { min-width: 0; }
    .c-noise .ns-chfact dt { font-size: 12px; font-weight: 500; letter-spacing: .06em; text-transform: uppercase; line-height: 1.4; color: inherit; }
    .c-noise .ns-channel:not(.is-current) .ns-chfact dt { color: #A9ACBD; }
    .c-noise .ns-chfact dd { margin-top: 1px; font-size: 13px; font-weight: 500; line-height: 1.5; color: inherit; }
    .c-noise .ns-channel .ns-btn { justify-self: end; }
    .c-noise .ns-sessnote { margin-top: 20px; font-size: 13px; line-height: 1.65; color: #B7B9C7; max-width: 82ch; }
    .c-noise .ns-sessnote b { color: var(--ns-paper); font-weight: 600; }

    /* --- API: таблица сигналов --- */
    .c-noise .ns-api { padding-top: clamp(26px, 3.4cqw, 48px); padding-bottom: clamp(36px, 4.2cqw, 60px); }
    .c-noise .ns-apihead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 18px 36px; }
    .c-noise .ns-apimeta { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 18px; font-size: 12px; font-weight: 600; letter-spacing: .06em; text-transform: uppercase; color: #3A3A42; line-height: 1.5; }
    .c-noise .ns-apimeta b { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-size: 15px; font-weight: 600; letter-spacing: 0; color: var(--ns-black); }
    .c-noise .ns-apifilters { margin-top: clamp(20px, 2.4cqw, 30px); display: flex; flex-wrap: wrap; }
    .c-noise .ns-api .ns-tabchip { border-color: var(--ns-black); color: var(--ns-black); }
    .c-noise .ns-api .ns-tabchip:hover { background: var(--ns-black); color: var(--ns-paper); }
    .c-noise .ns-api .ns-tabchip[aria-pressed="true"] { background: var(--ns-black); border-color: var(--ns-black); color: var(--ns-paper); }
    .c-noise .ns-group { margin-top: clamp(24px, 2.8cqw, 38px); }
    .c-noise .ns-grouphead { display: grid; grid-template-columns: auto minmax(0, 1fr) auto; align-items: baseline; gap: 6px 14px; padding-bottom: 10px; }
    .c-noise .ns-groupno { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 500; font-size: 13px; letter-spacing: .03em; color: var(--ns-blue); line-height: 1.3; }
    .c-noise .ns-grouptitle { font-family: 'Unbounded Variable', 'Arial Black', sans-serif; font-weight: 650; font-size: clamp(19px, 2cqw, 27px); letter-spacing: -.028em; line-height: 1.15; }
    .c-noise .ns-groupcount { font-size: 12px; font-weight: 600; letter-spacing: .05em; text-transform: uppercase; padding: 3px 7px; border: 1.5px solid var(--ns-black); white-space: nowrap; line-height: 1.4; }
    .c-noise .ns-groupnote { grid-column: 2 / -1; font-size: 13px; line-height: 1.58; color: #3A3A42; max-width: 86ch; }
    .c-noise .ns-rows { border-top: 1.5px solid var(--ns-black); }
    .c-noise .ns-route { display: grid; grid-template-columns: minmax(0, 1fr) auto; column-gap: 14px; align-items: start; border-bottom: 1px solid rgba(11, 11, 13, .2); }
    .c-noise .ns-route details { min-width: 0; }
    .c-noise .ns-rsum { display: grid; grid-template-columns: 76px minmax(0, 1fr) 16px; align-items: start; column-gap: 14px; padding: 12px 0; cursor: pointer; list-style: none; }
    .c-noise .ns-rsum::-webkit-details-marker { display: none; }
    .c-noise .ns-method { display: block; width: 100%; padding: 5px 4px; text-align: center; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .04em; line-height: 1.35; }
    .c-noise .ns-m-get { background: var(--ns-blue); color: var(--ns-paper); }
    .c-noise .ns-m-post { background: var(--ns-black); color: var(--ns-paper); }
    .c-noise .ns-m-delete { background: var(--ns-orange); color: var(--ns-black); }
    .c-noise .ns-m-html { background: transparent; color: var(--ns-black); box-shadow: inset 0 0 0 1.5px var(--ns-black); }
    .c-noise .ns-m-cqrs { background: transparent; color: var(--ns-blue); box-shadow: inset 0 0 0 1.5px var(--ns-blue); }
    .c-noise .ns-rtext { display: block; min-width: 0; }
    .c-noise .ns-path { display: block; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13.5px; font-weight: 700; line-height: 1.45; color: var(--ns-black); overflow-wrap: anywhere; }
    .c-noise .ns-rtitle { display: block; margin-top: 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; font-weight: 400; line-height: 1.5; color: #303038; }
    .c-noise .ns-rtag { display: inline-block; margin-top: 4px; font-size: 12px; font-weight: 700; letter-spacing: .02em; line-height: 1.4; color: var(--ns-blue); }
    .c-noise .ns-route.ns-route-cqrs .ns-rtag { color: var(--ns-orange-deep); }
    .c-noise .ns-caret { width: 8px; height: 8px; border-right: 2px solid var(--ns-black); border-bottom: 2px solid var(--ns-black); transform: rotate(45deg); transition: transform .18s ease; align-self: center; justify-self: end; margin-top: -3px; }
    .c-noise .ns-route details[open] .ns-caret { transform: rotate(-135deg); margin-top: 3px; }
    .c-noise .ns-copy { margin-top: 12px; padding: 6px 10px; border: 1.5px solid var(--ns-black); background: transparent; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; line-height: 1.3; color: var(--ns-black); white-space: nowrap; transition: background-color .18s ease, color .18s ease; }
    .c-noise .ns-copy:hover { background: var(--ns-black); color: var(--ns-paper); }
    .c-noise .ns-rbody { padding: 2px 0 14px 0; }
    .c-noise .ns-rbody dl { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 9px 24px; }
    .c-noise .ns-rbody dl > div { min-width: 0; }
    .c-noise .ns-rbody .ns-wide { grid-column: 1 / -1; }
    .c-noise .ns-rbody dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .06em; text-transform: uppercase; color: #55555E; margin-bottom: 2px; line-height: 1.45; }
    .c-noise .ns-rbody dd { font-size: 13px; line-height: 1.58; color: #17171B; overflow-wrap: anywhere; }
    .c-noise .ns-group[data-api-group="pipeline"] .ns-rows { border-top-color: var(--ns-blue); }
    .c-noise .ns-group[data-api-group="pipeline"] .ns-grouptitle { color: var(--ns-blue); }
    .c-noise .ns-group[data-api-group="pipeline"] .ns-groupcount { border-color: var(--ns-blue); color: var(--ns-blue); }
    .c-noise .ns-group[data-api-group="pipeline"] .ns-route { border-bottom-color: rgba(43, 75, 255, .35); }
    .c-noise .ns-api-note { margin-top: 24px; padding-top: 14px; border-top: 1.5px solid var(--ns-black); font-size: 12.5px; line-height: 1.65; color: #3A3A42; max-width: 92ch; }

    @container (max-width: 1000px) {
      .c-noise .ns-worklay { grid-template-columns: minmax(0, 1fr); }
      .c-noise .ns-channel { grid-template-columns: 118px minmax(0, 1fr) auto; }
      .c-noise .ns-chfacts { grid-column: 2 / -1; grid-row: 2; }
      .c-noise .ns-channel .ns-btn { grid-column: 3; grid-row: 1; }
    }
    @container (max-width: 860px) {
      .c-noise .ns-hero { grid-template-columns: minmax(0, 1fr); gap: 30px; }
      .c-noise .ns-login { grid-template-columns: minmax(0, 1fr); min-height: 0; }
      .c-noise .ns-login-art { gap: 22px; }
      .c-noise .ns-step { grid-template-columns: 62px minmax(0, 1fr); }
      .c-noise .ns-steptext { grid-column: 2; }
      .c-noise .ns-sessctl { align-items: flex-start; }
      .c-noise .ns-close { align-items: flex-start; }
    }
    @container (max-width: 620px) {
      .c-noise .ns-channel { grid-template-columns: 1fr auto; gap: 12px 14px; padding: 18px 0; }
      .c-noise .ns-channel.is-current { margin-left: -14px; margin-right: -14px; padding: 18px 14px; }
      .c-noise .ns-chno { grid-column: 1; grid-row: 1; }
      .c-noise .ns-channel .ns-btn { grid-column: 2; grid-row: 1; justify-self: end; }
      .c-noise .ns-chmain { grid-column: 1 / -1; grid-row: 2; }
      .c-noise .ns-chfacts { grid-column: 1 / -1; grid-row: 3; }
      .c-noise .ns-sessctl { align-items: stretch; width: 100%; }
      .c-noise .ns-sessctl .ns-btn { width: 100%; }
      .c-noise .ns-rsum { grid-template-columns: 68px minmax(0, 1fr) 14px; column-gap: 10px; }
      .c-noise .ns-rbody dl { grid-template-columns: minmax(0, 1fr); }
      .c-noise .ns-grouphead { grid-template-columns: auto minmax(0, 1fr); }
      .c-noise .ns-groupcount { grid-column: 1 / -1; justify-self: start; }
      .c-noise .ns-groupnote { grid-column: 1 / -1; }
      .c-noise .ns-route { column-gap: 8px; }
      .c-noise .ns-copy { padding: 5px 7px; }
      .c-noise .ns-step { grid-template-columns: 52px minmax(0, 1fr); gap: 6px 14px; }
      .c-noise .ns-h1-a, .c-noise .ns-h1-c { font-size: clamp(40px, 12.2cqw, 66px); }
      .c-noise .ns-h1-b { font-size: clamp(25px, 7.6cqw, 40px); }
      .c-noise .ns-total b { font-size: 28px; }
      .c-noise .ns-sheet, .c-noise .ns-register { padding: 18px 16px; }
      .c-noise .ns-plate-doc { padding: 18px 16px; }
    }
  `;

  /* ---------------------------- Разметка «Шума» ---------------------------- */

  function nsBrandMark() {
    return '<svg class="ns-brandmark" viewBox="0 0 24 24" aria-hidden="true" focusable="false"><rect x="2" y="2" width="6" height="6" fill="currentColor"/><rect x="9" y="2" width="6" height="6" fill="#4E68FF"/><rect x="16" y="2" width="6" height="6" fill="currentColor"/><rect x="2" y="9" width="6" height="6" fill="currentColor"/><rect x="16" y="9" width="6" height="6" fill="currentColor"/><rect x="9" y="16" width="6" height="6" fill="#FF5A1F"/><rect x="16" y="16" width="6" height="6" fill="currentColor"/><rect x="2" y="16" width="6" height="6" fill="#4E68FF"/></svg>';
  }

  function nsTop(active) {
    return '<header class="ns-top ns-pad"><button type="button" class="ns-brand" data-go="overview" aria-label="Анонимайзер — обзор">' + nsBrandMark() + '<span>Анонимайзер</span></button><nav class="ns-nav" aria-label="Сценарии">' + navTabs(active, 'ns-tab') + '</nav></header>';
  }

  function nsFoot() {
    return '<footer class="ns-foot ns-pad"><span>Анонимайзер · концепт «Шум» · демо-данные синтетические</span><span>Человек в цикле · обратимое обезличивание</span></footer>';
  }

  function nsCrumble() {
    var rand = rng(seedOf('noise-crumble-v1'));
    var palette = ['#2B4BFF', '#2B4BFF', '#2B4BFF', '#0B0B0D', '#0B0B0D', '#FF5A1F'];
    var rects = '';

    for (var x = 0; x < 22; x += 1) {
      for (var y = 0; y < 10; y += 1) {
        // Плотность распада падает вправо: пиксели «улетают» от слова.
        var keep = rand() < (1 - x / 26) * 0.94;
        if (!keep) {
          continue;
        }
        var fill = palette[Math.floor(rand() * palette.length)];
        rects += '<rect x="' + x + '" y="' + y + '" width="1.04" height="1.04" fill="' + fill + '"/>';
      }
    }

    return '<svg class="ns-crumble" viewBox="0 0 22 10" aria-hidden="true" focusable="false">' + rects + '</svg>';
  }

  function nsPixelField(seed, cols, rows) {
    var rand = rng(seedOf(seed));
    var palette = ['#F1EFE8', '#F1EFE8', '#F1EFE8', '#0B0B0D', '#0B0B0D', '#FF5A1F', '#96A8FF', '#2B4BFF'];
    var rects = '';

    for (var y = 0; y < rows; y += 1) {
      for (var x = 0; x < cols; x += 1) {
        if (rand() > 0.56) {
          continue;
        }
        var fill = palette[Math.floor(rand() * palette.length)];
        rects += '<rect x="' + x + '" y="' + y + '" width="1.04" height="1.04" fill="' + fill + '"/>';
      }
    }

    return '<svg class="ns-pixelfield" viewBox="0 0 ' + cols + ' ' + rows + '" preserveAspectRatio="none" aria-hidden="true" focusable="false">' + rects + '</svg>';
  }

  function nsMosaic(fid, length, mode) {
    var cols = Math.max(6, Math.min(26, Math.round(length)));
    var rows = 3;
    var palettes = {
      blue: ['#F1EFE8', '#F1EFE8', '#F1EFE8', '#0B0B0D', '#0B0B0D', '#FF5A1F', '#96A8FF', '#2B4BFF'],
      paper: ['#0B0B0D', '#0B0B0D', '#0B0B0D', '#2B4BFF', '#2B4BFF', '#2B4BFF', '#FF5A1F', '#F1EFE8']
    };
    var palette = palettes[mode] || palettes.paper;
    var rand = rng(seedOf(fid + ':' + mode + ':v1'));
    var rects = '';

    for (var y = 0; y < rows; y += 1) {
      for (var x = 0; x < cols; x += 1) {
        var fill = palette[Math.floor(rand() * palette.length)];
        rects += '<rect x="' + x + '" y="' + y + '" width="1.04" height="1.04" fill="' + fill + '"/>';
      }
    }

    return '<svg class="ns-mosaic" viewBox="0 0 ' + cols + ' ' + rows + '" preserveAspectRatio="none" aria-hidden="true" focusable="false">' + rects + '</svg>';
  }

  function nsDocText(ctx, mode) {
    var byId = {};

    ctx.sample.findings.forEach(function (f) {
      byId[f.id] = f;
    });

    return mapMarks(ctx.sample.html, function (cat, fid, inner) {
      var f = byId[fid] || { length: 8 };
      return '<mark class="ent ent-' + cat + ' ns-pii" data-cat="' + cat + '" data-finding="' + fid + '"><span class="ns-ghost">' + inner + '</span>' + nsMosaic(fid, f.length, mode) + '</mark>';
    });
  }

  function nsOverview(ctx) {
    var s = ctx.sample;

    return '<div class="ns-scene">' + nsTop('overview') +
      '<main>' +
      '<section class="ns-hero ns-pad">' +
        '<div class="ns-hero-copy">' +
          '<h1 class="ns-h1"><span class="ns-h1-a">Лишнее</span><span class="ns-h1-b">становится</span><span class="ns-h1-c"><span>шумом.</span>' + nsCrumble() + '</span></h1>' +
          '<p class="ns-deck">Анонимайзер находит персональные данные в документе и заменяет их обратимыми маркерами. В ИИ уходит чистый сигнал — смысл без имён. Оригинал остаётся у вас.</p>' +
          '<div class="ns-cta"><button type="button" class="ns-btn ns-btn-ink" data-go="scan">Проверить текст <span aria-hidden="true">→</span></button><button type="button" class="ns-btn ns-btn-line" data-go="login">Войти</button></div>' +
          '<ul class="ns-key"><li><span class="ns-swatch ns-sw-signal" aria-hidden="true"></span>Сигнал — текст документа</li><li><span class="ns-swatch ns-sw-noise" aria-hidden="true"></span>Шум — персональные данные</li><li><span class="ns-swatch ns-sw-marker" aria-hidden="true"></span>Маркер — обратимая замена</li></ul>' +
        '</div>' +
        '<div>' +
          '<div class="ns-plate">' +
            '<div class="ns-plate-head"><span>' + esc(ctx, s.title) + '</span><span>демо · 5 → шум</span></div>' +
            '<div class="ns-plate-doc"><p class="ns-plate-title">Письмо, которое можно отправить</p><p class="ns-doc-text ns-doc-blue">' + nsDocText(ctx, 'blue') + '</p></div>' +
            '<div class="ns-plate-foot"><span>Синтетический документ · ' + s.text.length + ' UTF-16</span><span>текст виден · значения — нет</span></div>' +
          '</div>' +
          '<p class="ns-plate-note">Так выглядит текст для ИИ: слова и структура на месте, персональные данные рассыпались в шум. Значения видит только тот, кто проверяет документ.</p>' +
        '</div>' +
      '</section>' +
      '<div class="ns-strip"><span>Человек в цикле</span><i aria-hidden="true"></i><span>Одна сущность — один маркер</span><i aria-hidden="true"></i><span>Проверка остатков</span><i aria-hidden="true"></i><span>Восстановление после ИИ</span></div>' +
      '<section class="ns-steps ns-pad" aria-label="Как работает Анонимайзер">' +
        '<div class="ns-step"><span class="ns-stepno">01</span><h2 class="ns-steptitle">Найти</h2><p class="ns-steptext">Сканер помечает телефоны, почту и ИНН. У каждой находки — категория и координаты start и length в исходном тексте.</p></div>' +
        '<div class="ns-step"><span class="ns-stepno">02</span><h2 class="ns-steptitle">Решить</h2><p class="ns-steptext">Человек подтверждает или снимает находки. Автоматика предлагает — решение остаётся за вами, а не за чёрным ящиком.</p></div>' +
        '<div class="ns-step"><span class="ns-stepno">03</span><h2 class="ns-steptitle">Заменить и вернуть</h2><p class="ns-steptext">Одна сущность получает один обратимый маркер. После ответа ИИ оригиналы возвращаются на место, а формат документа сохраняется.</p></div>' +
      '</section>' +
      '<section class="ns-close">' +
        '<h2 class="ns-closeh">Чистый сигнал — наружу. <span>Оригинал — у вас.</span></h2>' +
        '<div class="ns-closeside"><p class="ns-closetext">Анонимайзер разворачивается на вашем сервере. Наружу уходит только обезличенный текст, а обратная замена происходит в вашем контуре.</p><button type="button" class="ns-btn ns-btn-paper" data-go="scan">Проверить текст <span aria-hidden="true">→</span></button></div>' +
      '</section>' +
      '</main>' + nsFoot() + '</div>';
  }

  function nsLogin(ctx) {
    return '<div class="ns-scene">' + nsTop('login') +
      '<main class="ns-login">' +
        '<section class="ns-login-art">' +
          '<div><h1 class="ns-h2">Чистый сигнал начинается со входа.</h1><p class="ns-login-deck">Вход открывает рабочее место в этом браузере. Дальше — только вы, документ и его разметка. Документы не покидают ваш контур.</p></div>' +
          '<div>' + nsPixelField('login-noise-art', 44, 7) + '</div>' +
        '</section>' +
        '<section class="ns-login-side">' +
          '<p class="ns-formkick">Вход в Анонимайзер · демо</p>' +
          '<h2 class="ns-formtitle">Почта и пароль</h2>' +
          '<form class="ns-form" data-demo="login" novalidate>' +
            '<label class="ns-field"><span class="ns-flabel">Почта</span><input class="ns-input" name="email" type="email" value="' + esc(ctx, ctx.demo.email) + '" autocomplete="off" spellcheck="false" inputmode="email"></label>' +
            '<label class="ns-field"><span class="ns-flabel">Пароль</span><input class="ns-input" name="password" type="password" value="' + esc(ctx, ctx.demo.password) + '" autocomplete="off"></label>' +
            '<button type="submit" class="ns-btn ns-btn-ink ns-submit">Войти <span aria-hidden="true">→</span></button>' +
            '<p class="ns-feedback" data-demo="login-feedback" role="status" aria-live="polite"></p>' +
          '</form>' +
          '<p class="ns-demo"><b>Демо-данные.</b> ' + esc(ctx, ctx.demo.email) + ' · ' + esc(ctx, ctx.demo.password) + '. Форма ничего не отправляет.<br><b>Контракт.</b> POST /api/auth/login · CSRF · cookie сессии · 200 { id, email, role }.<br><b>Отказ.</b> Любая ошибка входа — 401 identity.invalid_credentials; существование почты не раскрывается.</p>' +
        '</section>' +
      '</main>' + nsFoot() + '</div>';
  }

  function nsScan(ctx) {
    var s = ctx.sample;
    var c = s.counts;
    var rows = s.findings.map(function (f, i) {
      return '<li class="ns-frow" data-cat="' + f.cat + '"><span class="ns-fno">' + pad2(i + 1) + '</span><div><div class="ns-fcat">' + esc(ctx, f.label) + '</div><div class="ns-fval">' + esc(ctx, f.value) + '</div><div class="ns-fmeta"><span>start <b>' + f.start + '</b></span><span>length <b>' + f.length + '</b></span><span>enum <b>' + f.enumValue + '</b></span></div></div></li>';
    }).join('');

    return '<div class="ns-scene ns-dark">' + nsTop('scan') +
      '<main class="ns-work ns-pad" data-scan-root>' +
        '<header class="ns-workhead">' +
          '<div><h1 class="ns-h2">Что останется в тексте</h1><p class="ns-lead">Шум скрывает лишнее. Сигнал сохраняет смысл. Вы видите, что именно помечено и где — в исходном тексте и в реестре.</p></div>' +
          '<div class="ns-total"><b>' + pad2(c.total) + '</b><span>находок<br>3 категории</span></div>' +
        '</header>' +
        '<div class="ns-worklay">' +
          '<section class="ns-doccol">' +
            '<div class="ns-toolbar"><div class="ns-tabs" role="group" aria-label="Фильтр находок по категории">' +
              '<button type="button" class="ns-tabchip" data-scan-filter="all" aria-pressed="true">Все ' + pad2(c.total) + '</button>' +
              '<button type="button" class="ns-tabchip" data-scan-filter="phone" aria-pressed="false">Телефон ' + pad2(c.phone) + '</button>' +
              '<button type="button" class="ns-tabchip" data-scan-filter="email" aria-pressed="false">Почта ' + pad2(c.email) + '</button>' +
              '<button type="button" class="ns-tabchip" data-scan-filter="inn" aria-pressed="false">ИНН ' + pad2(c.inn) + '</button>' +
            '</div><span class="ns-toolbar-note">лист · сигнал + шум</span></div>' +
            '<article class="ns-sheet" aria-label="Синтетический документ, персональные данные заменены пиксельным шумом">' +
              '<div class="ns-sheet-head"><span class="ns-sheet-title">' + esc(ctx, s.title) + '</span><span class="ns-sheet-meta">синтетика · ' + s.text.length + ' UTF-16</span></div>' +
              '<p class="ns-doc-text ns-doc-paper">' + nsDocText(ctx, 'paper') + '</p>' +
              '<span class="ns-scanbar" aria-hidden="true"></span>' +
              '<div class="ns-sheet-foot"><span>Чёрные и синие клетки — персональные данные, рассыпанные в шум.</span><span>start / length — в реестре</span></div>' +
            '</article>' +
            '<p class="ns-honest">Документ и находки синтетические. <strong>ScanText</strong> — CQRS-конвейер, HTTP-маршрута пока нет. Замена маркерами и проверка остатков — следующие шаги продукта.</p>' +
          '</section>' +
          '<aside class="ns-register" aria-label="Реестр находок">' +
            '<div class="ns-reghead"><span class="ns-regkick">Реестр сигнала</span><h2>Что скрыто шумом</h2></div>' +
            '<ol>' + rows + '</ol>' +
            '<div class="ns-summary">' +
              '<p class="ns-sumline"><b>' + pad2(c.total) + '</b><span>находок в трёх категориях</span></p>' +
              '<p class="ns-summeta">Телефон — ' + c.phone + ' · эл. почта — ' + c.email + ' · ИНН — ' + c.inn + '. Пересечений нет; координаты start и length отсчитаны в единицах UTF-16.</p>' +
              '<p class="ns-next">Дальше по продукту: подтвердить находки и заменить их маркерами. Одна сущность — один обратимый маркер; после ответа ИИ оригиналы возвращаются на место.</p>' +
              '<div class="ns-actions"><button type="button" class="ns-btn ns-btn-paper" data-action="scan">Проверить ещё раз</button><button type="button" class="ns-btn ns-btn-line-light" data-go="api">API и ScanText</button></div>' +
            '</div>' +
            '<p class="ns-regnote"><b>ScanText · CQRS-конвейер.</b> HTTP-маршрута пока нет: в справочнике API сценарий показан отдельно от ' + ctx.api.httpCount + ' HTTP-маршрутов.</p>' +
          '</aside>' +
        '</div>' +
      '</main>' + nsFoot() + '</div>';
  }

  function nsChFacts(ctx, s) {
    var facts = [
      ['Создан', s.createdLabel],
      ['Активность', s.activityLabel],
      ['Истекает', s.expiresLabel],
      ['sessionId', '…' + s.id.slice(-6)]
    ];

    return '<dl class="ns-chfacts">' + facts.map(function (item) {
      return '<div class="ns-chfact"><dt>' + item[0] + '</dt><dd>' + esc(ctx, item[1]) + '</dd></div>';
    }).join('') + '</dl>';
  }

  function nsSessions(ctx) {
    var total = ctx.sessions.length;
    var others = ctx.sessions.filter(function (s) { return !s.current; }).length;
    var channels = ctx.sessions.map(function (s, i) {
      var main = '<div><h2 class="ns-chname">' + esc(ctx, s.device) + '</h2><p class="ns-chplace">' + esc(ctx, s.place) + ' · <span class="ns-mono">' + esc(ctx, s.ip) + '</span></p></div>';

      if (s.current) {
        return '<article class="ns-channel is-current"><div class="ns-chno">CH-' + pad2(i + 1) + '<span class="ns-chtag">Текущий · этот браузер</span></div>' + main + nsChFacts(ctx, s) + '</article>';
      }

      return '<article class="ns-channel" data-session-row><div class="ns-chno">CH-' + pad2(i + 1) + '</div>' + main + nsChFacts(ctx, s) + '<button type="button" class="ns-btn ns-btn-orange ns-btn-sm" data-action="revoke-session">Завершить</button></article>';
    }).join('');

    return '<div class="ns-scene ns-dark">' + nsTop('sessions') +
      '<main class="ns-sess ns-pad" data-sessions-root>' +
        '<header class="ns-sesshead">' +
          '<div><h1 class="ns-h2">Открытые каналы</h1><p class="ns-lead">Каждый вход — отдельный канал. Текущий держит этот браузер. Остальные закрываются одним сигналом — и сервер перестаёт их принимать.</p></div>' +
          '<div class="ns-sessctl"><p class="ns-countline">Открыто <b>' + pad2(total) + '</b> · закрыть <b data-session-count>' + others + '</b></p><button type="button" class="ns-btn ns-btn-orange" data-action="revoke-others">Закрыть остальные</button></div>' +
        '</header>' +
        '<p class="ns-feedback ns-sessfb" data-demo="sessions-feedback" role="status" aria-live="polite"></p>' +
        '<div class="ns-channels">' + channels + '</div>' +
        '<p class="ns-sessnote">Закрытие остальных каналов не трогает текущий: его cookie остаётся в этом браузере. Текущий канал закрывают выходом из аккаунта или сменой пароля. Все значения сессий в демо синтетические.</p>' +
      '</main>' + nsFoot() + '</div>';
  }

  function nsApi(ctx) {
    var api = ctx.api;
    var filters = [{ id: 'all', label: 'Все', count: api.routes.length }].concat(api.groups.map(function (g) {
      return { id: g.id, label: GROUP_SHORT[g.id] || g.label, count: g.routes.length };
    }));

    var groups = api.groups.map(function (g, gi) {
      var routes = g.routes.map(function (r) {
        var method = r.method.toLowerCase();
        return '<div class="ns-route' + (method === 'cqrs' ? ' ns-route-cqrs' : '') + '"><details><summary class="ns-rsum">' +
            '<span class="ns-method ns-m-' + method + '">' + esc(ctx, r.method) + '</span>' +
            '<span class="ns-rtext"><code class="ns-path">' + esc(ctx, r.path) + '</code><span class="ns-rtitle">' + esc(ctx, r.title) + '</span>' + (r.tag ? '<span class="ns-rtag">' + esc(ctx, r.tag) + '</span>' : '') + '</span>' +
            '<span class="ns-caret" aria-hidden="true"></span>' +
          '</summary>' +
          '<div class="ns-rbody"><dl>' +
            '<div><dt>Доступ</dt><dd>' + esc(ctx, r.access) + '</dd></div>' +
            '<div><dt>CSRF</dt><dd>' + esc(ctx, r.csrf) + '</dd></div>' +
            '<div><dt>Успех</dt><dd>' + esc(ctx, r.success) + '</dd></div>' +
            '<div><dt>Ошибки</dt><dd>' + esc(ctx, r.errors) + '</dd></div>' +
            '<div class="ns-wide"><dt>Примечание</dt><dd>' + esc(ctx, r.note || '—') + '</dd></div>' +
          '</dl></div></details>' +
          '<button type="button" class="ns-copy" data-action="copy" data-copy="' + esc(ctx, r.path) + '" aria-label="Скопировать ' + esc(ctx, r.path) + '">Копировать</button>' +
        '</div>';
      }).join('');

      return '<section class="ns-group" data-api-group="' + esc(ctx, g.id) + '">' +
        '<header class="ns-grouphead"><span class="ns-groupno">' + pad2(gi + 1) + '</span><h2 class="ns-grouptitle">' + esc(ctx, g.label) + '</h2><span class="ns-groupcount">' + (g.id === 'pipeline' ? 'CQRS · HTTP пока нет' : g.routes.length + ' HTTP') + '</span><p class="ns-groupnote">' + esc(ctx, g.note) + '</p></header>' +
        '<div class="ns-rows">' + routes + '</div>' +
      '</section>';
    }).join('');

    return '<div class="ns-scene">' + nsTop('api') +
      '<main class="ns-api ns-pad">' +
        '<header class="ns-apihead">' +
          '<div><h1 class="ns-h2">Таблица сигналов</h1><p class="ns-lead">API Анонимайзера без декораций: метод, путь, доступ, CSRF, ответ. Только подключённые маршруты — и отдельно честный ScanText.</p></div>' +
          '<div class="ns-apimeta"><span><b>' + api.httpCount + '</b> HTTP</span><span><b>1</b> CQRS</span><span><b>0</b> выдуманных</span></div>' +
        '</header>' +
        '<div class="ns-apifilters" role="group" aria-label="Фильтр разделов API">' + filters.map(function (f) {
          return '<button type="button" class="ns-tabchip" data-api-filter="' + esc(ctx, f.id) + '" aria-pressed="' + (f.id === 'all' ? 'true' : 'false') + '">' + esc(ctx, f.label) + ' ' + pad2(f.count) + '</button>';
        }).join('') + '</div>' +
        '<div class="ns-groups">' + groups + '</div>' +
        '<p class="ns-api-note">Показаны только подключённые маршруты. Почтовые действия доступны при включённой доставке и публичном HTTPS-адресе, OpenAPI — только в окружении Development. <b>ScanText</b> — отдельный CQRS-сценарий: HTTP-входа у него пока нет, и он не входит в счёт ' + api.httpCount + ' HTTP-маршрутов.</p>' +
      '</main>' + nsFoot() + '</div>';
  }

  var noise = {
    id: 'noise',
    group: 'impeccable',
    number: 'I3',
    name: 'Шум',
    latin: 'NOISE',
    thesis: 'Лишнее становится шумом.',
    approach: 'Цифровая печать и растр: широкий Unbounded рассыпается в пиксельную мозаику, персональные данные в документе заменены детерминированными шумовыми блоками, а реестр сигнала остаётся резким и читаемым.',
    palette: ['#F1EFE8', '#0B0B0D', '#2B4BFF', '#FF5A1F'],
    fonts: 'Unbounded · JetBrains Mono',
    render: function (scenario, ctx) {
      if (scenario === 'login') {
        return nsLogin(ctx);
      }

      if (scenario === 'scan') {
        return nsScan(ctx);
      }

      if (scenario === 'sessions') {
        return nsSessions(ctx);
      }

      if (scenario === 'api') {
        return nsApi(ctx);
      }

      return nsOverview(ctx);
    }
  };

  /* ====================================================================== */
  /*  I4 · ЧЕРТЁЖ / DRAWING                                                 */
  /* ====================================================================== */

  var CSS_DRAWING = `
    .c-drawing {
      --dr-bg: #0B2B5A;
      --dr-deep: #071D44;
      --dr-ice: #E8F1FC;
      --dr-soft: #A9C5E8;
      --dr-draft: #7FB6F0;
      --dr-yellow: #FFD43B;
      --dr-red: #FF5D4F;
      --dr-cyan: #8FE3F2;
      position: relative;
      overflow: hidden;
      color: var(--dr-ice);
      font-family: 'Golos Text Variable', system-ui, -apple-system, 'Segoe UI', sans-serif;
      font-size: 16px;
      line-height: 1.55;
      text-align: left;
      background-color: var(--dr-bg);
      background-image:
        radial-gradient(120% 80% at 50% 0%, rgba(46, 104, 182, .6), rgba(8, 32, 74, 0) 68%),
        linear-gradient(120% 100% at 100% 100%, rgba(4, 18, 46, .65), rgba(4, 18, 46, 0) 55%),
        linear-gradient(rgba(146, 192, 242, .085) 1px, transparent 1px),
        linear-gradient(90deg, rgba(146, 192, 242, .085) 1px, transparent 1px),
        linear-gradient(rgba(146, 192, 242, .16) 1px, transparent 1px),
        linear-gradient(90deg, rgba(146, 192, 242, .16) 1px, transparent 1px);
      background-size: auto, auto, 8px 8px, 8px 8px, 40px 40px, 40px 40px;
      box-shadow: inset 0 0 120px rgba(3, 16, 40, .5);
      -webkit-font-smoothing: antialiased;
    }
    .c-drawing button { font: inherit; color: inherit; background: none; border: 0; border-radius: 0; margin: 0; padding: 0; cursor: pointer; text-align: inherit; letter-spacing: inherit; }
    .c-drawing input { font: inherit; color: inherit; }
    .c-drawing h1, .c-drawing h2, .c-drawing h3, .c-drawing p, .c-drawing ol, .c-drawing ul, .c-drawing dl, .c-drawing dd, .c-drawing dt, .c-drawing figure { margin: 0; padding: 0; }
    .c-drawing ol, .c-drawing ul { list-style: none; }
    .c-drawing table { border-collapse: collapse; }
    .c-drawing [hidden] { display: none !important; }
    .c-drawing .dr-pad { padding-left: clamp(16px, 4.2cqw, 58px); padding-right: clamp(16px, 4.2cqw, 58px); }
    .c-drawing .dr-mono { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; }
    .c-drawing button:focus-visible, .c-drawing input:focus-visible, .c-drawing summary:focus-visible { outline: 2px solid var(--dr-yellow); outline-offset: 3px; }

    @keyframes dr-sweep { 0% { top: -8%; opacity: 0; } 14% { opacity: 1; } 86% { opacity: 1; } 100% { top: 102%; opacity: 0; } }
    @keyframes dr-grow { from { transform: scaleX(0); } to { transform: scaleX(1); } }
    @keyframes dr-spin { to { transform: rotate(360deg); } }

    /* --- Шапка --- */
    .c-drawing .dr-top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 24px; padding-top: 18px; padding-bottom: 14px; border-bottom: 1px solid rgba(232, 241, 252, .28); }
    .c-drawing .dr-brand { display: inline-flex; align-items: center; gap: 10px; font-weight: 700; font-size: 19px; letter-spacing: -.015em; line-height: 1; }
    .c-drawing .dr-brandmark { width: 26px; height: 26px; flex: none; color: var(--dr-yellow); }
    .c-drawing .dr-nav { display: flex; flex-wrap: wrap; align-items: center; gap: 2px 3px; }
    .c-drawing .dr-tab { padding: 7px 10px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .08em; text-transform: uppercase; line-height: 1.3; color: var(--dr-soft); border: 1px solid transparent; transition: color .18s ease, border-color .18s ease, background-color .18s ease; }
    .c-drawing .dr-tab:hover { color: var(--dr-ice); border-color: rgba(232, 241, 252, .35); }
    .c-drawing .dr-tab.is-active { background: var(--dr-yellow); border-color: var(--dr-yellow); color: #0B2B5A; font-weight: 700; }

    /* --- Кнопки --- */
    .c-drawing .dr-btn { display: inline-flex; align-items: center; justify-content: center; gap: 10px; padding: 14px 22px; font-family: 'Golos Text Variable', system-ui, sans-serif; font-weight: 700; font-size: 14.5px; line-height: 1.2; letter-spacing: .005em; transition: background-color .18s ease, color .18s ease, border-color .18s ease, transform .18s ease; }
    .c-drawing .dr-btn-yellow { background: var(--dr-yellow); color: #0B2B5A; border: 1.5px solid var(--dr-yellow); }
    .c-drawing .dr-btn-yellow:hover { background: #FFE37A; border-color: #FFE37A; transform: translateY(-1px); }
    .c-drawing .dr-btn-yellow > span[aria-hidden="true"] { display: inline-block; transition: transform .18s ease; }
    .c-drawing .dr-btn-yellow:hover > span[aria-hidden="true"] { transform: translateX(3px); }
    .c-drawing .dr-btn-ghost { background: transparent; color: var(--dr-ice); border: 1.5px solid rgba(232, 241, 252, .5); }
    .c-drawing .dr-btn-ghost:hover { border-color: var(--dr-ice); background: rgba(232, 241, 252, .08); }
    .c-drawing .dr-btn-red { background: var(--dr-red); color: #0B1B33; border: 1.5px solid var(--dr-red); font-weight: 700; }
    .c-drawing .dr-btn-red:hover { background: #FF8377; border-color: #FF8377; }
    .c-drawing .dr-btn-redline { background: transparent; color: var(--dr-ice); border: 1.5px solid var(--dr-red); font-size: 13.5px; padding: 10px 16px; }
    .c-drawing .dr-btn-redline:hover { background: var(--dr-red); color: #0B1B33; }

    /* --- Типографика --- */
    .c-drawing .dr-h1 { font-weight: 800; font-size: clamp(44px, 6.5cqw, 92px); line-height: .94; letter-spacing: -.032em; color: var(--dr-ice); }
    .c-drawing .dr-h1 span { display: block; white-space: nowrap; }
    .c-drawing .dr-h1 em { font-style: normal; color: var(--dr-yellow); }
    .c-drawing .dr-deck { margin-top: clamp(18px, 2cqw, 26px); max-width: 47ch; font-size: clamp(16px, 1.32cqw, 18.5px); line-height: 1.62; color: #C6D9F2; }
    .c-drawing .dr-cta { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 12px; margin-top: clamp(22px, 2.4cqw, 32px); }
    .c-drawing .dr-spec-inline { margin-top: 20px; display: inline-flex; flex-wrap: wrap; align-items: center; gap: 6px 10px; padding: 8px 12px; border: 1px solid rgba(232, 241, 252, .28); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .02em; color: var(--dr-soft); line-height: 1.5; }
    .c-drawing .dr-spec-inline b { color: var(--dr-yellow); font-weight: 600; }
    .c-drawing .dr-h2 { font-weight: 800; font-size: clamp(32px, 4.6cqw, 64px); line-height: .98; letter-spacing: -.03em; color: var(--dr-ice); }
    .c-drawing .dr-lead { margin-top: 14px; max-width: 58ch; font-size: clamp(15.5px, 1.25cqw, 17.5px); line-height: 1.6; color: #BFD4F0; }

    /* --- Обзор --- */
    .c-drawing .dr-hero { display: grid; grid-template-columns: minmax(0, .96fr) minmax(0, 1.04fr); gap: clamp(26px, 3.4cqw, 52px); align-items: center; padding-top: clamp(30px, 4cqw, 58px); padding-bottom: clamp(32px, 4cqw, 56px); }
    .c-drawing .dr-plate { position: relative; min-width: 0; border: 1.5px solid rgba(232, 241, 252, .55); background: rgba(7, 28, 64, .56); }
    .c-drawing .dr-plate::before, .c-drawing .dr-plate::after { content: ""; position: absolute; width: 14px; height: 14px; border: 2px solid var(--dr-yellow); pointer-events: none; }
    .c-drawing .dr-plate::before { left: -6px; top: -6px; border-right: 0; border-bottom: 0; }
    .c-drawing .dr-plate::after { right: -6px; bottom: -6px; border-left: 0; border-top: 0; }
    .c-drawing .dr-plate-head { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 14px; padding: 10px 16px; border-bottom: 1px solid rgba(232, 241, 252, .3); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .07em; text-transform: uppercase; color: var(--dr-soft); line-height: 1.45; }
    .c-drawing .dr-plate-head b { color: var(--dr-yellow); font-weight: 600; }
    .c-drawing .dr-plate-body { padding: clamp(16px, 1.9cqw, 24px); }
    .c-drawing .dr-plate-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 14px; padding: 9px 16px; border-top: 1px solid rgba(232, 241, 252, .3); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .04em; color: var(--dr-soft); line-height: 1.45; }
    .c-drawing .dr-doc { position: relative; border: 1px solid rgba(146, 192, 242, .32); background: rgba(5, 22, 52, .6); padding: clamp(14px, 1.6cqw, 20px); }
    .c-drawing .dr-doc-head { display: flex; flex-wrap: wrap; align-items: baseline; justify-content: space-between; gap: 4px 12px; padding-bottom: 10px; margin-bottom: 12px; border-bottom: 1px solid rgba(146, 192, 242, .24); }
    .c-drawing .dr-doc-name { font-weight: 700; font-size: clamp(16px, 1.4cqw, 19px); letter-spacing: -.01em; line-height: 1.3; }
    .c-drawing .dr-doc-meta { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .04em; color: var(--dr-soft); line-height: 1.4; }
    .c-drawing .dr-doc-text { position: relative; z-index: 1; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: clamp(13.5px, 1.06cqw, 15.5px); line-height: 2.05; color: var(--dr-ice); overflow-wrap: anywhere; }
    .c-drawing .dr-mark { position: relative; display: inline-block; padding: 1px 3px 1px; margin: 0 1px; color: var(--dr-ice); background: rgba(255, 93, 79, .14); box-shadow: inset 0 0 0 1.5px var(--dr-red); line-height: 1.55; transition: opacity .25s ease; }
    .c-drawing .dr-mark.ent-email { background: rgba(255, 212, 59, .13); box-shadow: inset 0 0 0 1.5px var(--dr-yellow); }
    .c-drawing .dr-mark.ent-inn { background: rgba(143, 227, 242, .12); box-shadow: inset 0 0 0 1.5px var(--dr-cyan); }
    .c-drawing .dr-mark .dr-tag { display: inline-block; position: relative; top: -.42em; margin-left: 3px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; line-height: 1; letter-spacing: -.02em; vertical-align: baseline; color: var(--dr-yellow); }
    .c-drawing .dr-mark.ent-phone .dr-tag { color: #FFB4A8; }
    .c-drawing .dr-mark.ent-inn .dr-tag { color: var(--dr-cyan); }
    .c-drawing .dr-ruler { margin-top: 16px; }
    .c-drawing .dr-ruler svg { display: block; width: 100%; height: 30px; }
    .c-drawing .dr-ruler-base { stroke: rgba(232, 241, 252, .5); stroke-width: 1; }
    .c-drawing .dr-ruler-tick { stroke: rgba(232, 241, 252, .45); stroke-width: 1; }
    .c-drawing .dr-seg { transform-box: fill-box; transform-origin: left center; animation: dr-grow .9s cubic-bezier(.2, .7, .2, 1) both; }
    .c-drawing .dr-seg-phone { fill: var(--dr-red); }
    .c-drawing .dr-seg-email { fill: var(--dr-yellow); }
    .c-drawing .dr-seg-inn { fill: var(--dr-cyan); }
    .c-drawing .dr-ruler-scale { display: flex; justify-content: space-between; margin-top: 4px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; color: var(--dr-soft); }
    .c-drawing .dr-keys { display: flex; flex-wrap: wrap; gap: 8px 20px; margin-top: 14px; }
    .c-drawing .dr-key { display: inline-flex; align-items: center; gap: 8px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.45; color: var(--dr-soft); }
    .c-drawing .dr-key b { color: var(--dr-ice); font-weight: 600; }
    .c-drawing .dr-swatch { display: inline-block; width: 20px; height: 5px; flex: none; }
    .c-drawing .dr-sw-phone { background: var(--dr-red); }
    .c-drawing .dr-sw-email { background: var(--dr-yellow); }
    .c-drawing .dr-sw-inn { background: var(--dr-cyan); }

    /* --- Разделы-шаги --- */
    .c-drawing .dr-steps { padding-bottom: clamp(26px, 3cqw, 42px); }
    .c-drawing .dr-step { display: grid; grid-template-columns: 54px minmax(150px, .44fr) minmax(0, 1fr) minmax(0, .46fr); gap: 8px 22px; align-items: baseline; padding: clamp(16px, 2cqw, 24px) 0; border-top: 1px solid rgba(232, 241, 252, .26); }
    .c-drawing .dr-sr-only { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0); white-space: nowrap; }
    .c-drawing .dr-doc-tail { margin: 14px 0 0; padding: 10px 0 0; border-bottom: 0; border-top: 1px solid rgba(146, 192, 242, .24); }
    .c-drawing .dr-sw-contour { background: #A9C5E8; }
    .c-drawing .dr-step:last-child { border-bottom: 1px solid rgba(232, 241, 252, .26); }
    .c-drawing .dr-stepno { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; font-weight: 600; color: var(--dr-yellow); letter-spacing: .04em; }
    .c-drawing .dr-steptitle { font-weight: 700; font-size: clamp(19px, 1.9cqw, 25px); letter-spacing: -.02em; line-height: 1.15; }
    .c-drawing .dr-steptext { font-size: clamp(14px, 1.1cqw, 15.5px); line-height: 1.62; color: #BFD4F0; max-width: 62ch; }
    .c-drawing .dr-stepmeta { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.55; color: var(--dr-soft); overflow-wrap: anywhere; }
    .c-drawing .dr-stepmeta b { color: var(--dr-ice); font-weight: 600; }
    .c-drawing .dr-close { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 20px 36px; padding-top: clamp(8px, 1.2cqw, 16px); padding-bottom: clamp(30px, 3.4cqw, 46px); }
    .c-drawing .dr-closeh { font-weight: 800; font-size: clamp(26px, 3.2cqw, 46px); line-height: 1.06; letter-spacing: -.03em; max-width: 18ch; }
    .c-drawing .dr-closeh em { font-style: normal; color: var(--dr-yellow); }
    .c-drawing .dr-closeside { max-width: 38ch; }
    .c-drawing .dr-closetext { font-size: 15px; line-height: 1.6; color: #BFD4F0; margin-bottom: 14px; }
    .c-drawing .dr-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 8px 24px; padding-top: 16px; padding-bottom: 24px; border-top: 1px solid rgba(232, 241, 252, .24); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .03em; line-height: 1.5; color: var(--dr-soft); }

    /* --- Вход --- */
    .c-drawing .dr-login { display: grid; grid-template-columns: minmax(0, 1.02fr) minmax(0, 440px); gap: clamp(26px, 4cqw, 64px); align-items: start; padding-top: clamp(28px, 3.8cqw, 54px); padding-bottom: clamp(34px, 4cqw, 58px); }
    .c-drawing .dr-login .dr-h2 { font-size: clamp(38px, 5.4cqw, 80px); }
    .c-drawing .dr-login .dr-h2 em { font-style: normal; color: var(--dr-yellow); }
    .c-drawing .dr-contour { margin-top: clamp(20px, 2.4cqw, 32px); max-width: 470px; }
    .c-drawing .dr-contour svg { display: block; width: 100%; height: auto; }
    .c-drawing .dr-contour figcaption { margin-top: 8px; font-size: 13px; line-height: 1.55; color: var(--dr-soft); }
    .c-drawing .dr-scheme-key { display: flex; flex-wrap: wrap; gap: 6px 18px; margin-top: 10px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; color: var(--dr-soft); line-height: 1.5; }
    .c-drawing .dr-notes { display: grid; gap: 10px; margin-top: 22px; max-width: 52ch; }
    .c-drawing .dr-notes li { display: grid; grid-template-columns: 30px minmax(0, 1fr); gap: 8px; font-size: 15px; line-height: 1.55; color: #D3E1F5; }
    .c-drawing .dr-notes li b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: var(--dr-yellow); letter-spacing: .03em; padding-top: 3px; }
    .c-drawing .dr-notes li .dr-mono { font-size: 13px; color: var(--dr-ice); }
    .c-drawing .dr-formcard { position: relative; border: 1.5px solid rgba(232, 241, 252, .55); background: rgba(7, 28, 64, .64); }
    .c-drawing .dr-formhead { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 6px 12px; padding: 11px 16px; border-bottom: 1px solid rgba(232, 241, 252, .3); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .06em; color: var(--dr-soft); line-height: 1.45; }
    .c-drawing .dr-formbadge { padding: 3px 7px; background: var(--dr-yellow); color: #0B2B5A; font-weight: 700; letter-spacing: .08em; }
    .c-drawing .dr-formbody { padding: clamp(18px, 2.2cqw, 28px); }
    .c-drawing .dr-formtitle { font-weight: 700; font-size: 23px; letter-spacing: -.02em; line-height: 1.2; }
    .c-drawing .dr-formsub { margin-top: 4px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; color: var(--dr-soft); line-height: 1.5; }
    .c-drawing .dr-field { display: block; margin-top: 16px; }
    .c-drawing .dr-flabel { display: block; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .08em; text-transform: uppercase; color: var(--dr-soft); margin-bottom: 6px; line-height: 1.4; }
    .c-drawing .dr-input { display: block; width: 100%; padding: 12px 13px; background: rgba(4, 20, 48, .62); border: 1px solid rgba(232, 241, 252, .36); border-radius: 0; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 14.5px; font-weight: 500; color: var(--dr-ice); transition: border-color .18s ease, background-color .18s ease, box-shadow .18s ease; }
    .c-drawing .dr-input:hover { border-color: rgba(232, 241, 252, .65); }
    .c-drawing .dr-input:focus { outline: none; border-color: var(--dr-yellow); box-shadow: 0 0 0 1px var(--dr-yellow); background: rgba(4, 20, 48, .85); }
    .c-drawing .dr-input:focus-visible { outline: 2px solid var(--dr-yellow); outline-offset: 2px; }
    .c-drawing .dr-submit { width: 100%; margin-top: 20px; }
    .c-drawing .dr-form.is-loading .dr-submit { opacity: .8; pointer-events: none; }
    .c-drawing .dr-form.is-loading .dr-submit::after { content: ""; width: 12px; height: 12px; border-radius: 50%; border: 2px solid currentColor; border-right-color: transparent; animation: dr-spin .7s linear infinite; }
    .c-drawing .dr-form.has-error .dr-input { border-color: var(--dr-red); box-shadow: 0 0 0 1px var(--dr-red); }
    .c-drawing .dr-feedback { min-height: 21px; margin-top: 12px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12.5px; line-height: 1.55; color: var(--dr-soft); }
    .c-drawing .dr-form .dr-feedback:empty::before { content: "Оба поля обязательны. Демо-запрос не покидает страницу."; }
    .c-drawing .dr-form.has-error .dr-feedback { color: #FFB7AD; font-weight: 600; }
    .c-drawing .dr-form.is-success .dr-feedback { color: #A9F0C8; font-weight: 600; }
    .c-drawing .dr-form.is-success .dr-submit { background: #A9F0C8; border-color: #A9F0C8; color: #0B2B5A; }
    .c-drawing .dr-formdemo { margin-top: 18px; padding-top: 14px; border-top: 1px dashed rgba(232, 241, 252, .3); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.65; color: var(--dr-soft); overflow-wrap: anywhere; }
    .c-drawing .dr-formdemo b { color: var(--dr-ice); font-weight: 600; }
    .c-drawing .dr-formfoot { display: grid; grid-template-columns: minmax(0, .72fr) minmax(0, .78fr) minmax(0, 1.5fr); border-top: 1px solid rgba(232, 241, 252, .3); }
    .c-drawing .dr-formfoot div { padding: 9px 12px; border-left: 1px solid rgba(232, 241, 252, .3); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.45; color: var(--dr-soft); }
    .c-drawing .dr-formfoot div:first-child { border-left: 0; }
    .c-drawing .dr-formfoot b { display: block; color: var(--dr-ice); font-weight: 600; font-size: 12px; letter-spacing: .02em; }

    /* --- Проверка текста --- */
    .c-drawing .dr-work { padding-top: clamp(26px, 3.4cqw, 48px); padding-bottom: clamp(34px, 4cqw, 58px); }
    .c-drawing .dr-workhead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 14px 32px; margin-bottom: clamp(20px, 2.4cqw, 30px); }
    .c-drawing .dr-meta { display: grid; gap: 3px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.5; color: var(--dr-soft); text-align: right; }
    .c-drawing .dr-meta b { color: var(--dr-yellow); font-weight: 600; letter-spacing: .02em; }
    .c-drawing .dr-worklay { display: grid; grid-template-columns: minmax(0, 1.12fr) minmax(0, .88fr); gap: clamp(22px, 3cqw, 44px); align-items: start; }
    .c-drawing .dr-toolbar { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 18px; margin-bottom: 12px; }
    .c-drawing .dr-filters { display: flex; flex-wrap: wrap; gap: 6px; }
    .c-drawing .dr-chip { padding: 8px 12px; border: 1px solid rgba(232, 241, 252, .4); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .04em; text-transform: uppercase; line-height: 1.3; color: var(--dr-soft); transition: background-color .18s ease, color .18s ease, border-color .18s ease; }
    .c-drawing .dr-chip:hover { border-color: var(--dr-ice); color: var(--dr-ice); }
    .c-drawing .dr-chip[aria-pressed="true"] { background: var(--dr-yellow); border-color: var(--dr-yellow); color: #0B2B5A; font-weight: 700; }
    .c-drawing .dr-toolbar-note { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .06em; text-transform: uppercase; color: var(--dr-soft); }
    .c-drawing .dr-doc-big { overflow: hidden; }
    .c-drawing .dr-doc-big .dr-doc-text { font-size: clamp(14px, 1.16cqw, 16.5px); line-height: 2.15; }
    .c-drawing .dr-scanline { position: absolute; left: 0; right: 0; top: -8%; height: 30px; opacity: 0; pointer-events: none; z-index: 3; background: linear-gradient(180deg, rgba(255, 212, 59, 0) 0%, rgba(255, 212, 59, .24) 66%, var(--dr-yellow) 100%); }
    .c-drawing .dr-work.is-scanning .dr-scanline { animation: dr-sweep .9s cubic-bezier(.35, .5, .35, 1) both; }
    .c-drawing .dr-work.is-scanning .dr-mark { animation: dr-spin 0s; }
    .c-drawing .dr-work.is-scanning [data-action="scan"]::after { content: ""; width: 12px; height: 12px; border-radius: 50%; border: 2px solid currentColor; border-right-color: transparent; animation: dr-spin .7s linear infinite; }
    .c-drawing .dr-work.filter-phone .dr-doc-text .dr-mark:not(.ent-phone),
    .c-drawing .dr-work.filter-email .dr-doc-text .dr-mark:not(.ent-email),
    .c-drawing .dr-work.filter-inn .dr-doc-text .dr-mark:not(.ent-inn) { opacity: .16; }
    .c-drawing .dr-work.filter-phone .dr-table tr:not([data-cat="phone"]),
    .c-drawing .dr-work.filter-email .dr-table tr:not([data-cat="email"]),
    .c-drawing .dr-work.filter-inn .dr-table tr:not([data-cat="inn"]) { opacity: .34; }
    .c-drawing .dr-honest { margin-top: 14px; font-size: 13px; line-height: 1.58; color: var(--dr-soft); max-width: 64ch; }
    .c-drawing .dr-spec { min-width: 0; border: 1.5px solid rgba(232, 241, 252, .45); background: rgba(7, 28, 64, .5); padding: clamp(16px, 2cqw, 24px); }
    .c-drawing .dr-speccode { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .1em; text-transform: uppercase; color: var(--dr-yellow); line-height: 1.4; }
    .c-drawing .dr-spec h2 { margin-top: 6px; font-weight: 700; font-size: clamp(20px, 2cqw, 25px); letter-spacing: -.02em; line-height: 1.16; }
    .c-drawing .dr-table { width: 100%; margin-top: 14px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; line-height: 1.45; }
    .c-drawing .dr-table th { padding: 8px 8px 8px 0; text-align: left; font-size: 12px; font-weight: 500; letter-spacing: .05em; text-transform: uppercase; color: var(--dr-soft); border-bottom: 1px solid rgba(232, 241, 252, .5); white-space: nowrap; }
    .c-drawing .dr-table td { padding: 10px 8px 10px 0; vertical-align: top; border-bottom: 1px dashed rgba(232, 241, 252, .2); color: var(--dr-ice); transition: opacity .25s ease; }
    .c-drawing .dr-table tr:last-child td { border-bottom: 1px solid rgba(232, 241, 252, .4); }
    .c-drawing .dr-c-no { color: var(--dr-soft); }
    .c-drawing .dr-c-cat { font-family: 'Golos Text Variable', system-ui, sans-serif; font-weight: 600; white-space: nowrap; }
    .c-drawing .dr-table tr[data-cat="phone"] .dr-c-cat { color: #FFC0B6; }
    .c-drawing .dr-table tr[data-cat="email"] .dr-c-cat { color: #FFE27A; }
    .c-drawing .dr-table tr[data-cat="inn"] .dr-c-cat { color: var(--dr-cyan); }
    .c-drawing .dr-c-val { font-size: 12.5px; overflow-wrap: anywhere; min-width: 120px; }
    .c-drawing .dr-c-num { color: var(--dr-yellow); font-weight: 600; }
    .c-drawing .dr-summary { margin-top: 16px; }
    .c-drawing .dr-sumline { font-weight: 700; font-size: 18px; letter-spacing: -.015em; line-height: 1.35; }
    .c-drawing .dr-sumline b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; color: var(--dr-yellow); font-size: 19px; }
    .c-drawing .dr-summeta { margin-top: 5px; font-size: 13.5px; line-height: 1.55; color: #BFD4F0; }
    .c-drawing .dr-next { margin-top: 10px; font-size: 14px; line-height: 1.58; color: #BFD4F0; }
    .c-drawing .dr-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 12px; margin-top: 16px; }
    .c-drawing .dr-note { margin-top: 15px; padding-top: 12px; border-top: 1px dashed rgba(232, 241, 252, .28); font-size: 12.5px; line-height: 1.58; color: var(--dr-soft); }
    .c-drawing .dr-note b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; color: var(--dr-yellow); font-weight: 600; }

    /* --- Сессии --- */
    .c-drawing .dr-sess { padding-top: clamp(26px, 3.4cqw, 48px); padding-bottom: clamp(34px, 4cqw, 58px); }
    .c-drawing .dr-sesshead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 16px 36px; margin-bottom: 8px; }
    .c-drawing .dr-sessctl { display: flex; flex-direction: column; align-items: flex-end; gap: 10px; }
    .c-drawing .dr-remain { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .06em; text-transform: uppercase; line-height: 1.5; color: var(--dr-soft); }
    .c-drawing .dr-remain b { color: var(--dr-yellow); font-weight: 700; font-size: 14px; }
    .c-drawing .dr-sessfb { margin: 12px 0 4px; min-height: 21px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12.5px; line-height: 1.55; }
    .c-drawing .dr-scheme { position: relative; margin-top: 18px; }
    .c-drawing .dr-scheme::before { content: ""; position: absolute; left: 12px; top: 14px; bottom: 34px; width: 2px; background-image: repeating-linear-gradient(180deg, rgba(232, 241, 252, .6) 0 7px, transparent 7px 12px); }
    .c-drawing .dr-node { position: relative; padding: 0 0 24px 54px; transition: opacity .28s ease, transform .28s ease; }
    .c-drawing .dr-node.is-revoked { opacity: 0; transform: translateX(18px); }
    .c-drawing .dr-node::before { content: ""; position: absolute; left: 3px; top: 14px; width: 20px; height: 20px; border-radius: 50%; background: var(--dr-bg); border: 2px solid var(--dr-ice); z-index: 1; }
    .c-drawing .dr-node.is-current::before { background: var(--dr-yellow); border-color: var(--dr-yellow); box-shadow: 0 0 0 4px rgba(255, 212, 59, .2); }
    .c-drawing .dr-node::after { content: ""; position: absolute; left: 24px; top: 24px; width: 22px; height: 1.5px; background: rgba(232, 241, 252, .45); }
    .c-drawing .dr-node.is-current::after { background: var(--dr-yellow); }
    .c-drawing .dr-nodebody { border: 1px solid rgba(232, 241, 252, .32); background: rgba(7, 28, 64, .46); padding: clamp(15px, 1.7cqw, 22px); }
    .c-drawing .dr-node.is-current .dr-nodebody { border-color: rgba(255, 212, 59, .66); background: rgba(10, 36, 80, .64); }
    .c-drawing .dr-nodehead { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 8px 16px; }
    .c-drawing .dr-nodeid { display: inline-flex; flex-wrap: wrap; align-items: center; gap: 6px 10px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .06em; text-transform: uppercase; color: var(--dr-soft); line-height: 1.45; }
    .c-drawing .dr-nodestate { padding: 3px 8px; background: var(--dr-yellow); color: #0B2B5A; font-weight: 700; letter-spacing: .06em; }
    .c-drawing .dr-devicename { margin-top: 8px; font-weight: 700; font-size: clamp(20px, 2cqw, 25px); letter-spacing: -.02em; line-height: 1.15; }
    .c-drawing .dr-nodeplace { margin-top: 4px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12.5px; line-height: 1.5; color: var(--dr-soft); }
    .c-drawing .dr-nodebottom { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 12px 20px; }
    .c-drawing .dr-nodefacts { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 10px 22px; flex: 1 1 360px; margin-top: 14px; }
    .c-drawing .dr-fact { min-width: 0; }
    .c-drawing .dr-fact dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .05em; text-transform: uppercase; color: var(--dr-soft); line-height: 1.4; margin-bottom: 2px; }
    .c-drawing .dr-fact dd { font-size: 14px; font-weight: 500; color: var(--dr-ice); line-height: 1.45; }
    .c-drawing .dr-sessnote { margin-top: 8px; font-size: 14px; line-height: 1.62; color: #BFD4F0; max-width: 82ch; }
    .c-drawing .dr-sessnote b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; color: var(--dr-ice); font-weight: 600; }

    /* --- API: спецификация --- */
    .c-drawing .dr-api { padding-top: clamp(26px, 3.4cqw, 48px); padding-bottom: clamp(34px, 4cqw, 58px); }
    .c-drawing .dr-apihead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 18px 36px; }
    .c-drawing .dr-legend { display: flex; flex-wrap: wrap; align-items: center; gap: 6px 8px; }
    .c-drawing .dr-method { display: inline-block; padding: 4px 9px; border: 1px solid currentColor; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 600; font-size: 13px; letter-spacing: .07em; line-height: 1.3; text-transform: uppercase; white-space: nowrap; }
    .c-drawing .dr-m-get { color: var(--dr-cyan); background: rgba(143, 227, 242, .1); }
    .c-drawing .dr-m-post { color: var(--dr-yellow); background: rgba(255, 212, 59, .1); }
    .c-drawing .dr-m-delete { color: #FF9B90; background: rgba(255, 93, 79, .12); }
    .c-drawing .dr-m-html { color: var(--dr-ice); background: transparent; border-style: dashed; }
    .c-drawing .dr-m-cqrs { color: var(--dr-yellow); background: rgba(255, 212, 59, .12); border-style: dashed; }
    .c-drawing .dr-apifilters { margin-top: clamp(20px, 2.4cqw, 30px); margin-bottom: 4px; }
    .c-drawing .dr-group { margin-top: clamp(24px, 2.8cqw, 38px); }
    .c-drawing .dr-grouphead { display: flex; flex-wrap: wrap; align-items: baseline; gap: 6px 14px; padding-bottom: 8px; }
    .c-drawing .dr-groupno { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .08em; color: var(--dr-yellow); text-transform: uppercase; }
    .c-drawing .dr-grouptitle { font-weight: 700; font-size: clamp(20px, 2cqw, 26px); letter-spacing: -.02em; line-height: 1.15; }
    .c-drawing .dr-groupcount { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; color: var(--dr-soft); border: 1px solid rgba(232, 241, 252, .32); padding: 2px 7px; line-height: 1.45; white-space: nowrap; }
    .c-drawing .dr-groupnote { flex-basis: 100%; font-size: 14px; line-height: 1.55; color: #BFD4F0; max-width: 86ch; }
    .c-drawing .dr-routes { border-top: 1px solid rgba(232, 241, 252, .45); }
    .c-drawing .dr-route { display: grid; grid-template-columns: minmax(0, 1fr) auto; column-gap: 14px; align-items: start; border-bottom: 1px dashed rgba(232, 241, 252, .22); }
    .c-drawing .dr-route details { min-width: 0; }
    .c-drawing .dr-rsum { display: grid; grid-template-columns: 80px minmax(0, 1fr) 16px; align-items: baseline; column-gap: 12px; padding: 11px 0; cursor: pointer; list-style: none; }
    .c-drawing .dr-rsum::-webkit-details-marker { display: none; }
    .c-drawing .dr-rsum .dr-method { text-align: center; font-size: 12.5px; padding: 4px 6px; }
    .c-drawing .dr-sumtext { display: grid; grid-template-columns: minmax(0, 1.05fr) minmax(0, 1fr); column-gap: 16px; row-gap: 3px; align-items: baseline; min-width: 0; }
    .c-drawing .dr-path { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13.5px; font-weight: 600; color: var(--dr-ice); overflow-wrap: anywhere; line-height: 1.5; }
    .c-drawing .dr-rtitle { font-size: 15px; line-height: 1.5; color: #DCE8F8; }
    .c-drawing .dr-rtag { grid-column: 1 / -1; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.45; color: var(--dr-yellow); }
    .c-drawing .dr-caret { width: 8px; height: 8px; border-right: 2px solid var(--dr-soft); border-bottom: 2px solid var(--dr-soft); transform: rotate(45deg); transition: transform .18s ease; align-self: center; justify-self: end; margin-top: -3px; }
    .c-drawing .dr-route details[open] .dr-caret { transform: rotate(-135deg); margin-top: 3px; }
    .c-drawing .dr-copy { margin-top: 10px; padding: 6px 10px; border: 1px solid rgba(232, 241, 252, .36); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; line-height: 1.3; color: var(--dr-ice); white-space: nowrap; transition: border-color .18s ease, color .18s ease, background-color .18s ease; }
    .c-drawing .dr-copy:hover { border-color: var(--dr-yellow); color: var(--dr-yellow); }
    .c-drawing .dr-rbody { padding: 2px 0 14px 0; }
    .c-drawing .dr-rbody dl { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 9px 24px; }
    .c-drawing .dr-rbody dl > div { min-width: 0; }
    .c-drawing .dr-rbody .dr-wide { grid-column: 1 / -1; }
    .c-drawing .dr-rbody dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .06em; text-transform: uppercase; color: var(--dr-soft); margin-bottom: 2px; line-height: 1.45; }
    .c-drawing .dr-rbody dd { font-size: 14px; line-height: 1.55; color: var(--dr-ice); overflow-wrap: anywhere; }
    .c-drawing .dr-rbody dd.dr-mono { font-size: 12.5px; }
    .c-drawing .dr-group[data-api-group="pipeline"] .dr-routes { border-top-color: var(--dr-yellow); }
    .c-drawing .dr-group[data-api-group="pipeline"] .dr-grouptitle { color: var(--dr-yellow); }
    .c-drawing .dr-group[data-api-group="pipeline"] .dr-groupcount { border-color: var(--dr-yellow); color: var(--dr-yellow); }
    .c-drawing .dr-api-note { margin-top: 24px; padding-top: 14px; border-top: 1px solid rgba(232, 241, 252, .3); font-size: 13.5px; line-height: 1.62; color: #BFD4F0; max-width: 92ch; }
    .c-drawing .dr-api-note b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; color: var(--dr-yellow); font-weight: 600; font-size: 13px; }

    @container (max-width: 1000px) {
      .c-drawing .dr-worklay { grid-template-columns: minmax(0, 1fr); }
      .c-drawing .dr-login { grid-template-columns: minmax(0, 1fr); }
      .c-drawing .dr-formcard { max-width: 520px; }
      .c-drawing .dr-rbody { padding-left: 0; }
    }
    @container (max-width: 880px) {
      .c-drawing .dr-hero { grid-template-columns: minmax(0, 1fr); gap: 30px; }
      .c-drawing .dr-plate { max-width: 620px; }
      .c-drawing .dr-step { grid-template-columns: 44px minmax(0, 1fr); }
      .c-drawing .dr-steptext, .c-drawing .dr-stepmeta { grid-column: 2; }
      .c-drawing .dr-sessctl { align-items: flex-start; }
      .c-drawing .dr-sumtext { grid-template-columns: minmax(0, 1fr); }
      .c-drawing .dr-meta { text-align: left; }
      .c-drawing .dr-nodefacts { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .c-drawing .dr-close { align-items: flex-start; }
    }
    @container (max-width: 640px) {
      .c-drawing .dr-table thead { display: none; }
      .c-drawing .dr-table, .c-drawing .dr-table tbody { display: block; }
      .c-drawing .dr-table tr { display: grid; grid-template-columns: 40px minmax(0, 1fr) minmax(0, 1fr); gap: 7px 10px; padding: 12px 0; border-bottom: 1px dashed rgba(232, 241, 252, .28); }
      .c-drawing .dr-table tr:last-child { border-bottom: 1px solid rgba(232, 241, 252, .4); }
      .c-drawing .dr-table td { display: block; padding: 0; border: 0; min-width: 0; }
      .c-drawing .dr-table td::before { content: attr(data-label); display: block; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .05em; text-transform: uppercase; color: var(--dr-soft); margin-bottom: 1px; line-height: 1.4; }
      .c-drawing .dr-c-no { grid-column: 1; grid-row: 1; }
      .c-drawing .dr-c-cat { grid-column: 2 / 4; grid-row: 1; white-space: normal; }
      .c-drawing .dr-c-val { grid-column: 1 / 4; grid-row: 2; font-size: 13px; }
      .c-drawing .dr-c-start { grid-column: 1; grid-row: 3; }
      .c-drawing .dr-c-length { grid-column: 2; grid-row: 3; }
      .c-drawing .dr-c-enum { grid-column: 3; grid-row: 3; }
      .c-drawing .dr-rsum { grid-template-columns: 72px minmax(0, 1fr) 14px; column-gap: 9px; }
      .c-drawing .dr-route { column-gap: 9px; }
      .c-drawing .dr-rbody dl { grid-template-columns: minmax(0, 1fr); }
      .c-drawing .dr-h1 { font-size: clamp(42px, 12.2cqw, 62px); }
      .c-drawing .dr-h2, .c-drawing .dr-login .dr-h2 { font-size: clamp(30px, 9.4cqw, 44px); }
      .c-drawing .dr-node { padding-left: 44px; }
      .c-drawing .dr-node::after { width: 14px; }
      .c-drawing .dr-sessctl { align-items: stretch; width: 100%; }
      .c-drawing .dr-sessctl .dr-btn-red { width: 100%; }
      .c-drawing .dr-formfoot { grid-template-columns: minmax(0, 1fr); }
      .c-drawing .dr-formfoot div { border-left: 0; border-top: 1px solid rgba(232, 241, 252, .3); }
      .c-drawing .dr-formfoot div:first-child { border-top: 0; }
      .c-drawing .dr-doc, .c-drawing .dr-spec, .c-drawing .dr-formbody, .c-drawing .dr-nodebody { padding: 14px; }
      .c-drawing .dr-nodefacts { grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 9px 14px; }
      .c-drawing .dr-toolbar-note { display: none; }
    }
  `;

  /* ---------------------------- Разметка «Чертежа» ---------------------------- */

  function drMark() {
    return '<svg class="dr-brandmark" viewBox="0 0 28 28" aria-hidden="true" focusable="false"><circle cx="14" cy="14" r="8" fill="none" stroke="currentColor" stroke-width="1.6"/><circle cx="14" cy="14" r="2" fill="currentColor"/><path d="M14 2 V8 M14 20 V26 M2 14 H8 M20 14 H26" stroke="currentColor" stroke-width="1.6" fill="none"/></svg>';
  }

  function drTop(active) {
    return '<header class="dr-top dr-pad"><button type="button" class="dr-brand" data-go="overview" aria-label="Анонимайзер — обзор">' + drMark() + '<span>Анонимайзер</span></button><nav class="dr-nav" aria-label="Сценарии">' + navTabs(active, 'dr-tab') + '</nav></header>';
  }

  function drFoot() {
    return '<footer class="dr-foot dr-pad"><span>Анонимайзер · концепт «Чертёж» · демо-данные синтетические</span><span>Лист I4 · масштаб 1:1 · допуск: человек в цикле</span></footer>';
  }

  function drText(ctx, numbered) {
    var count = 0;

    return mapMarks(ctx.sample.html, function (cat, fid, inner) {
      count += 1;
      var tag = numbered ? '<span class="dr-tag">' + fid + '</span>' : '';
      return '<mark class="ent ent-' + cat + ' dr-mark" data-cat="' + cat + '" data-finding="' + fid + '">' + inner + tag + '</mark>';
    });
  }

  function drRuler(ctx) {
    var total = ctx.sample.text.length;
    var width = 1000;
    var base = '';

    for (var unit = 0; unit <= total; unit += 5) {
      var x = (unit / total) * width;
      var major = unit % 25 === 0;
      base += '<line class="dr-ruler-tick" x1="' + x.toFixed(1) + '" y1="' + (major ? 6 : 12) + '" x2="' + x.toFixed(1) + '" y2="20"/>';
    }

    var segments = ctx.sample.findings.map(function (f, i) {
      var sx = (f.start / total) * width;
      var sw = Math.max(2, (f.length / total) * width);
      return '<rect class="dr-seg dr-seg-' + f.cat + '" x="' + sx.toFixed(1) + '" y="22" width="' + sw.toFixed(1) + '" height="5" style="animation-delay:' + (0.12 + i * 0.09).toFixed(2) + 's"/>';
    }).join('');

    var labels = '';

    for (var mark = 0; mark < total; mark += 25) {
      labels += '<span>' + mark + '</span>';
    }

    labels += '<span>' + total + '</span>';

    return '<figure class="dr-ruler" aria-label="Линейка координат текста: длина ' + total + ' единиц UTF-16, отмечены пять находок">' +
      '<svg viewBox="0 0 1000 30" preserveAspectRatio="none" aria-hidden="true" focusable="false">' +
        '<line class="dr-ruler-base" x1="0" y1="20" x2="1000" y2="20"/>' + base + segments +
      '</svg>' +
      '<div class="dr-ruler-scale" aria-hidden="true">' + labels + '</div>' +
      '<figcaption class="dr-sr-only">Линейка координат: длина ' + total + ' единиц UTF-16; цветные участки — пять находок.</figcaption>' +
    '</figure>';
  }

  function drKeys(ctx) {
    var c = ctx.sample.counts;

    return '<div class="dr-keys"><span class="dr-key"><span class="dr-swatch dr-sw-phone" aria-hidden="true"></span>Телефон <b>' + pad2(c.phone) + '</b></span><span class="dr-key"><span class="dr-swatch dr-sw-email" aria-hidden="true"></span>Эл. почта <b>' + pad2(c.email) + '</b></span><span class="dr-key"><span class="dr-swatch dr-sw-inn" aria-hidden="true"></span>ИНН <b>' + pad2(c.inn) + '</b></span><span class="dr-key">Всего <b>' + pad2(c.total) + '</b></span></div>';
  }

  function drOverview(ctx) {
    var s = ctx.sample;

    return drTop('overview') +
      '<main>' +
      '<section class="dr-hero dr-pad">' +
        '<div class="dr-herocopy">' +
          '<h1 class="dr-h1"><span>Точность</span><span>до</span><span><em>координаты.</em></span></h1>' +
          '<p class="dr-deck">Анонимайзер читает документ, находит персональные данные и показывает каждую находку на линейке координат: где начинается, сколько занимает и что именно скрыть.</p>' +
          '<div class="dr-cta"><button type="button" class="dr-btn dr-btn-yellow" data-go="scan">Разметить текст <span aria-hidden="true">→</span></button><button type="button" class="dr-btn dr-btn-ghost" data-go="login">Вход в контур</button></div>' +
          '<p class="dr-spec-inline"><b>ScanText</b> · UTF-16 · start + length · 3 категории</p>' +
        '</div>' +
        '<div class="dr-plate">' +
          '<div class="dr-plate-head"><span>Лист 01 · спецификация документа</span><span>L = <b>' + s.text.length + '</b> UTF-16</span></div>' +
          '<div class="dr-plate-body">' +
            '<div class="dr-doc">' +
              '<div class="dr-doc-head"><span class="dr-doc-name">' + esc(ctx, s.title) + '</span><span class="dr-doc-meta">синтетика · демо</span></div>' +
              '<p class="dr-doc-text">' + drText(ctx, true) + '</p>' +
            '</div>' +
            drRuler(ctx) +
            drKeys(ctx) +
          '</div>' +
          '<div class="dr-plate-foot"><span>Находок: ' + s.counts.total + '</span><span>Категорий: 3</span><span>Демо-данные</span></div>' +
        '</div>' +
      '</section>' +
      '<section class="dr-steps dr-pad" aria-label="Как работает Анонимайзер">' +
        '<div class="dr-step"><span class="dr-stepno">01</span><h2 class="dr-steptitle">Найти</h2><p class="dr-steptext">Сканер помечает телефоны, почту и ИНН. Каждая находка — это категория и точные координаты в исходном тексте.</p><span class="dr-stepmeta"><b>findings[]</b> = { start, length, category }</span></div>' +
        '<div class="dr-step"><span class="dr-stepno">02</span><h2 class="dr-steptitle">Сверить</h2><p class="dr-steptext">Человек подтверждает или снимает находку. Автоматика предлагает, вы решаете — последнее слово остаётся за человеком в цикле.</p><span class="dr-stepmeta"><b>ревью</b> → подтверждено / снято</span></div>' +
        '<div class="dr-step"><span class="dr-stepno">03</span><h2 class="dr-steptitle">Заменить и вернуть</h2><p class="dr-steptext">Одна сущность получает один обратимый маркер. После ответа ИИ оригиналы возвращаются на свои места, формат документа сохраняется.</p><span class="dr-stepmeta"><b>маркер</b> ↔ оригинал · проверка остатков</span></div>' +
      '</section>' +
      '<section class="dr-close dr-pad">' +
        '<h2 class="dr-closeh">Координаты известны. <em>Решение — за вами.</em></h2>' +
        '<div class="dr-closeside"><p class="dr-closetext">Анонимайзер разворачивается на вашем сервере. Наружу уходит только обезличенный текст; оригиналы остаются в вашем контуре и возвращаются после ответа ИИ.</p><div class="dr-cta"><button type="button" class="dr-btn dr-btn-yellow" data-go="scan">Разметить текст <span aria-hidden="true">→</span></button><button type="button" class="dr-btn dr-btn-ghost" data-go="api">Спецификация API</button></div></div>' +
      '</section>' +
      '</main>' + drFoot();
  }

  function drLogin(ctx) {
    return drTop('login') +
      '<main class="dr-login dr-pad">' +
        '<div>' +
          '<h1 class="dr-h2">Допуск<br><em>в контур.</em></h1>' +
          '<p class="dr-lead">Контур — это ваш сервер с Анонимайзером. Сессия открывает один вход в этот браузер; документы, находки и сессии остаются внутри.</p>' +
          '<figure class="dr-contour">' +
            '<svg viewBox="0 0 520 230" aria-hidden="true" focusable="false">' +
              '<rect x="24" y="22" width="472" height="186" fill="none" stroke="#A9C5E8" stroke-opacity=".6" stroke-width="1.5"/>' +
              '<rect x="36" y="34" width="448" height="162" fill="none" stroke="#A9C5E8" stroke-opacity=".32" stroke-width="1" stroke-dasharray="5 6"/>' +
              '<path d="M496 98 H512 M496 132 H512" stroke="#FFD43B" stroke-width="3"/>' +
              '<path d="M508 115 H380" stroke="#FF5D4F" stroke-width="2" stroke-dasharray="9 6"/>' +
              '<circle cx="380" cy="115" r="8" fill="none" stroke="#FF5D4F" stroke-width="2"/>' +
              '<circle cx="380" cy="115" r="3" fill="#FF5D4F"/>' +
              '<path d="M80 70 H160 M80 90 H128 M80 150 H180" stroke="#A9C5E8" stroke-opacity=".38" stroke-width="2"/>' +
              '<path d="M60 44 V176 M60 44 H82 M60 176 H82" stroke="#7FB6F0" stroke-opacity=".6" stroke-width="1"/>' +
              '<path d="M24 215 H100 M24 219 V211 M100 219 V211" stroke="#7FB6F0" stroke-opacity=".65" stroke-width="1"/>' +
            '</svg>' +
            '<div class="dr-scheme-key"><span><span class="dr-swatch dr-sw-email" aria-hidden="true"></span> вход</span><span><span class="dr-swatch dr-sw-phone" aria-hidden="true"></span> сессия</span><span><span class="dr-swatch dr-sw-contour" aria-hidden="true"></span> контур сервера</span></div>' +
            '<figcaption>Схема допуска: сессия — единственный стежок, который соединяет браузер с контуром. Остальные сессии видны и отзываются в разделе «Сессии».</figcaption>' +
          '</figure>' +
          '<ul class="dr-notes">' +
            '<li><b>01</b><span>Пароль проверяет ваш экземпляр Анонимайзера — не внешний сервис.</span></li>' +
            '<li><b>02</b><span>Форма защищена CSRF-токеном; браузер получает cookie сессии, а не токен в адресной строке.</span></li>' +
            '<li><b>03</b><span>Любой отказ входа одинаков: <span class="dr-mono">401 identity.invalid_credentials</span>. Существование почты не раскрывается.</span></li>' +
          '</ul>' +
        '</div>' +
        '<form class="dr-formcard dr-form" data-demo="login" novalidate>' +
          '<div class="dr-formhead"><span>Форма допуска · POST /api/auth/login</span><span class="dr-formbadge">Демо</span></div>' +
          '<div class="dr-formbody">' +
            '<h2 class="dr-formtitle">Войти в Анонимайзер</h2><p class="dr-formsub">Демо-доступ по почте и паролю</p>' +
            '<label class="dr-field"><span class="dr-flabel">Почта</span><input class="dr-input" name="email" type="email" value="' + esc(ctx, ctx.demo.email) + '" autocomplete="off" spellcheck="false" inputmode="email"></label>' +
            '<label class="dr-field"><span class="dr-flabel">Пароль</span><input class="dr-input" name="password" type="password" value="' + esc(ctx, ctx.demo.password) + '" autocomplete="off"></label>' +
            '<button type="submit" class="dr-btn dr-btn-yellow dr-submit">Войти в контур <span aria-hidden="true">→</span></button>' +
            '<p class="dr-feedback" data-demo="login-feedback" role="status" aria-live="polite"></p>' +
            '<p class="dr-formdemo"><b>Демо-доступ.</b> ' + esc(ctx, ctx.demo.email) + ' · ' + esc(ctx, ctx.demo.password) + '. Запрос никуда не отправляется.</p>' +
          '</div>' +
          '<div class="dr-formfoot"><div><b>CSRF</b>Да</div><div><b>Сессия</b>cookie</div><div><b>Ответ 200</b>{ id, email, role }</div></div>' +
        '</form>' +
      '</main>' + drFoot();
  }

  function drScan(ctx) {
    var s = ctx.sample;
    var c = s.counts;
    var rows = s.findings.map(function (f, i) {
      return '<tr data-cat="' + f.cat + '">' +
        '<td class="dr-c-no" data-label="Поз.">' + pad2(i + 1) + '</td>' +
        '<td class="dr-c-cat" data-label="Категория">' + esc(ctx, f.label) + '</td>' +
        '<td class="dr-c-val" data-label="Значение">' + esc(ctx, f.value) + '</td>' +
        '<td class="dr-c-start" data-label="start"><span class="dr-c-num">' + f.start + '</span></td>' +
        '<td class="dr-c-length" data-label="length"><span class="dr-c-num">' + f.length + '</span></td>' +
        '<td class="dr-c-enum" data-label="enum">' + f.enumValue + '</td>' +
      '</tr>';
    }).join('');

    return drTop('scan') +
      '<main class="dr-work dr-pad" data-scan-root>' +
        '<header class="dr-workhead">' +
          '<div><h1 class="dr-h2">Разметка документа</h1><p class="dr-lead">Каждая находка обведена линией правки и привязана к координатам. Сверьте допуск и решите, что уходит в работу.</p></div>' +
          '<div class="dr-meta"><b>ScanText · CQRS-конвейер</b><span>HTTP-маршрута пока нет · демо-текст</span></div>' +
        '</header>' +
        '<div class="dr-worklay">' +
          '<section>' +
            '<div class="dr-toolbar"><div class="dr-filters" role="group" aria-label="Фильтр находок по категории">' +
              '<button type="button" class="dr-chip" data-scan-filter="all" aria-pressed="true">Все ' + pad2(c.total) + '</button>' +
              '<button type="button" class="dr-chip" data-scan-filter="phone" aria-pressed="false">Телефон ' + pad2(c.phone) + '</button>' +
              '<button type="button" class="dr-chip" data-scan-filter="email" aria-pressed="false">Почта ' + pad2(c.email) + '</button>' +
              '<button type="button" class="dr-chip" data-scan-filter="inn" aria-pressed="false">ИНН ' + pad2(c.inn) + '</button>' +
            '</div><span class="dr-toolbar-note">start / length / enum</span></div>' +
            '<article class="dr-doc dr-doc-big" aria-label="Синтетический документ с размеченными находками">' +
              '<div class="dr-doc-head"><span class="dr-doc-name">' + esc(ctx, s.title) + '</span><span class="dr-doc-meta">L = ' + s.text.length + ' UTF-16 · демо</span></div>' +
              '<p class="dr-doc-text">' + drText(ctx, true) + '</p>' +
              '<span class="dr-scanline" aria-hidden="true"></span>' +
              drRuler(ctx) +
              drKeys(ctx) +
              '<div class="dr-doc-head dr-doc-tail"><span class="dr-doc-meta">Метки f1…f5 совпадают со строками спецификации</span><span class="dr-doc-meta">синтетика</span></div>' +
            '</article>' +
            '<p class="dr-honest">Документ и находки демонстрационные. <span class="dr-mono">ScanText</span> живёт в CQRS-конвейере; HTTP-маршрута пока нет. Подтверждение находок, замена маркерами и проверка остатков — следующие шаги продукта.</p>' +
          '</section>' +
          '<aside class="dr-spec" aria-label="Спецификация находок">' +
            '<span class="dr-speccode">Спецификация · лист 02</span>' +
            '<h2>Находки и координаты</h2>' +
            '<table class="dr-table"><thead><tr><th scope="col">Поз.</th><th scope="col">Категория</th><th scope="col">Значение</th><th scope="col">start</th><th scope="col">length</th><th scope="col">enum</th></tr></thead><tbody>' + rows + '</tbody></table>' +
            '<div class="dr-summary">' +
              '<p class="dr-sumline">Итого: <b>' + pad2(c.total) + '</b> находок в трёх категориях.</p>' +
              '<p class="dr-summeta">Телефон — ' + c.phone + ' · эл. почта — ' + c.email + ' · ИНН — ' + c.inn + '. Пересечений нет; start — смещение от начала текста, length — длина в единицах UTF-16.</p>' +
              '<p class="dr-next">Дальше по продукту: подтвердить находки и заменить их обратимыми маркерами — одна сущность, один маркер. После ответа ИИ оригиналы возвращаются на место.</p>' +
              '<div class="dr-actions"><button type="button" class="dr-btn dr-btn-yellow" data-action="scan">Проверить ещё раз</button><button type="button" class="dr-btn dr-btn-ghost" data-go="api">Контракт ScanText</button></div>' +
            '</div>' +
            '<p class="dr-note"><b>ScanText · CQRS-конвейер.</b> HTTP-маршрута пока нет: в спецификации API сценарий показан отдельно от ' + ctx.api.httpCount + ' HTTP-маршрутов.</p>' +
          '</aside>' +
        '</div>' +
      '</main>' + drFoot();
  }

  function drFacts(ctx, s) {
    var facts = [
      ['Создана', s.createdLabel],
      ['Активность', s.activityLabel],
      ['Истекает', s.expiresLabel],
      ['sessionId', '…' + s.id.slice(-6)]
    ];

    return '<dl class="dr-nodefacts">' + facts.map(function (item) {
      return '<div class="dr-fact"><dt>' + item[0] + '</dt><dd>' + (item[0] === 'sessionId' ? '<span class="dr-mono">' + esc(ctx, item[1]) + '</span>' : esc(ctx, item[1])) + '</dd></div>';
    }).join('') + '</dl>';
  }

  function drSessions(ctx) {
    var total = ctx.sessions.length;
    var others = ctx.sessions.filter(function (s) { return !s.current; }).length;
    var nodes = ctx.sessions.map(function (s, i) {
      var nodeId = '<div class="dr-nodehead"><span class="dr-nodeid">Узел ' + pad2(i + 1) + (s.current ? '<span class="dr-nodestate">Текущий · этот браузер</span>' : '') + '</span></div>';
      var head = nodeId + '<h2 class="dr-devicename">' + esc(ctx, s.device) + '</h2><p class="dr-nodeplace">' + esc(ctx, s.place) + ' · ' + esc(ctx, s.ip) + '</p>';

      if (s.current) {
        return '<article class="dr-node is-current"><div class="dr-nodebody">' + head + drFacts(ctx, s) + '</div></article>';
      }

      return '<article class="dr-node" data-session-row><div class="dr-nodebody">' + head + '<div class="dr-nodebottom">' + drFacts(ctx, s) + '<button type="button" class="dr-btn dr-btn-redline" data-action="revoke-session">Завершить</button></div></div></article>';
    }).join('');

    return drTop('sessions') +
      '<main class="dr-sess dr-pad" data-sessions-root>' +
        '<header class="dr-sesshead">' +
          '<div><h1 class="dr-h2">Схема узлов</h1><p class="dr-lead">Каждый вход — узел на шине сессий. Текущий узел отмечен жёлтым и держит этот браузер; остальные снимаются с линии по одному.</p></div>' +
          '<div class="dr-sessctl"><p class="dr-remain">Снять с линии: <b data-session-count>' + others + '</b> из ' + pad2(total) + '</p><button type="button" class="dr-btn dr-btn-red" data-action="revoke-others">Завершить остальные</button></div>' +
        '</header>' +
        '<p class="dr-feedback dr-sessfb" data-demo="sessions-feedback" role="status" aria-live="polite"></p>' +
        '<div class="dr-scheme">' + nodes + '</div>' +
        '<p class="dr-sessnote">Завершение других сессий сохраняет текущую: её cookie остаётся в этом браузере. Сервер сразу перестаёт принимать отозванные сессии. Текущий узел отключают выходом из аккаунта или сменой пароля.</p>' +
      '</main>' + drFoot();
  }

  function drApi(ctx) {
    var api = ctx.api;
    var filters = [{ id: 'all', label: 'Все', count: api.routes.length }].concat(api.groups.map(function (g) {
      return { id: g.id, label: GROUP_SHORT[g.id] || g.label, count: g.routes.length };
    }));

    var legend = ['get', 'post', 'delete', 'html', 'cqrs'].map(function (key) {
      var names = { get: 'GET', post: 'POST', delete: 'DELETE', html: 'HTML', cqrs: 'CQRS' };
      return '<span class="dr-method dr-m-' + key + '">' + names[key] + '</span>';
    }).join('');

    var groups = api.groups.map(function (g, gi) {
      var routes = g.routes.map(function (r) {
        var method = r.method.toLowerCase();
        return '<div class="dr-route"><details><summary class="dr-rsum">' +
            '<span class="dr-method dr-m-' + method + '">' + esc(ctx, r.method) + '</span>' +
            '<span class="dr-sumtext"><code class="dr-path">' + esc(ctx, r.path) + '</code><span class="dr-rtitle">' + esc(ctx, r.title) + '</span>' + (r.tag ? '<span class="dr-rtag">' + esc(ctx, r.tag) + '</span>' : '') + '</span>' +
            '<span class="dr-caret" aria-hidden="true"></span>' +
          '</summary>' +
          '<div class="dr-rbody"><dl>' +
            '<div><dt>Доступ</dt><dd>' + esc(ctx, r.access) + '</dd></div>' +
            '<div><dt>CSRF</dt><dd>' + esc(ctx, r.csrf) + '</dd></div>' +
            '<div><dt>Успех</dt><dd class="dr-mono">' + esc(ctx, r.success) + '</dd></div>' +
            '<div><dt>Ошибки</dt><dd class="dr-mono">' + esc(ctx, r.errors) + '</dd></div>' +
            '<div class="dr-wide"><dt>Примечание</dt><dd>' + esc(ctx, r.note || '—') + '</dd></div>' +
          '</dl></div></details>' +
          '<button type="button" class="dr-copy" data-action="copy" data-copy="' + esc(ctx, r.path) + '" aria-label="Скопировать ' + esc(ctx, r.path) + '">Копировать</button>' +
        '</div>';
      }).join('');

      return '<section class="dr-group" data-api-group="' + esc(ctx, g.id) + '">' +
        '<header class="dr-grouphead"><span class="dr-groupno">Разд. ' + pad2(gi + 1) + '</span><h2 class="dr-grouptitle">' + esc(ctx, g.label) + '</h2><span class="dr-groupcount">' + (g.id === 'pipeline' ? 'CQRS · HTTP пока нет' : pad2(g.routes.length) + ' HTTP') + '</span><p class="dr-groupnote">' + esc(ctx, g.note) + '</p></header>' +
        '<div class="dr-routes">' + routes + '</div>' +
      '</section>';
    }).join('');

    return drTop('api') +
      '<main class="dr-api dr-pad">' +
        '<header class="dr-apihead">' +
          '<div><h1 class="dr-h2">Спецификация API</h1><p class="dr-lead">' + api.httpCount + ' HTTP-маршрута и один CQRS-сценарий ScanText. Метод, путь, доступ, CSRF и ответ — как в коде, без допущений.</p></div>' +
          '<div class="dr-legend" aria-label="Обозначения методов">' + legend + '</div>' +
        '</header>' +
        '<div class="dr-filters dr-apifilters" role="group" aria-label="Фильтр разделов API">' + filters.map(function (f) {
          return '<button type="button" class="dr-chip" data-api-filter="' + esc(ctx, f.id) + '" aria-pressed="' + (f.id === 'all' ? 'true' : 'false') + '">' + esc(ctx, f.label) + ' ' + pad2(f.count) + '</button>';
        }).join('') + '</div>' +
        '<div class="dr-apilist">' + groups + '</div>' +
        '<p class="dr-api-note">Показаны только подключённые маршруты. Почтовые действия доступны при включённой доставке и публичном HTTPS-адресе, OpenAPI — только в окружении Development. <b>ScanText</b> — отдельный CQRS-сценарий: HTTP-входа у него пока нет, и он не входит в счёт ' + api.httpCount + ' HTTP-маршрутов.</p>' +
      '</main>' + drFoot();
  }

  var drawing = {
    id: 'drawing',
    group: 'impeccable',
    number: 'I4',
    name: 'Чертёж',
    latin: 'DRAWING',
    thesis: 'Точность до координаты.',
    approach: 'Инженерная спецификация на реальных данных ScanText: документ размечен красной линией правки, находки привязаны к start и length, а линейка координат строится по фактическим 175 единицам UTF-16.',
    palette: ['#0B2B5A', '#E8F1FC', '#FFD43B', '#FF5D4F'],
    fonts: 'Golos Text · JetBrains Mono · Oswald',
    render: function (scenario, ctx) {
      if (scenario === 'login') {
        return drLogin(ctx);
      }

      if (scenario === 'scan') {
        return drScan(ctx);
      }

      if (scenario === 'sessions') {
        return drSessions(ctx);
      }

      if (scenario === 'api') {
        return drApi(ctx);
      }

      return drOverview(ctx);
    }
  };

  /* ====================================================================== */
  /*  I5 · ТЕПЛОВОЙ СЛЕД / HEAT                                             */
  /* ====================================================================== */

  var CSS_HEAT = `
    .c-heat {
      --ht-bg: #070A1C;
      --ht-cream: #FFF3DF;
      --ht-soft: #A8B6D8;
      --ht-cyan: #7FE9F5;
      --ht-warm: #FF8A4C;
      --ht-warm-hi: #FFB05C;
      --ht-magenta: #FF4D7E;
      --ht-hot-text: #1B0B2A;
      position: relative;
      overflow: hidden;
      color: var(--ht-cream);
      font-family: 'Onest Variable', system-ui, -apple-system, 'Segoe UI', sans-serif;
      font-size: 16px;
      line-height: 1.55;
      text-align: left;
      background-color: var(--ht-bg);
      background-image:
        radial-gradient(70% 55% at 14% 0%, rgba(44, 78, 150, .38), rgba(7, 10, 28, 0) 62%),
        radial-gradient(52% 42% at 92% 8%, rgba(255, 138, 76, .1), rgba(7, 10, 28, 0) 68%),
        linear-gradient(180deg, #070A1C 0%, #090D24 52%, #070A1C 100%);
      -webkit-font-smoothing: antialiased;
    }
    .c-heat button { font: inherit; color: inherit; background: none; border: 0; border-radius: 0; margin: 0; padding: 0; cursor: pointer; text-align: inherit; letter-spacing: inherit; }
    .c-heat input { font: inherit; color: inherit; }
    .c-heat h1, .c-heat h2, .c-heat h3, .c-heat p, .c-heat ol, .c-heat ul, .c-heat dl, .c-heat dd, .c-heat dt, .c-heat figure { margin: 0; padding: 0; }
    .c-heat ol, .c-heat ul { list-style: none; }
    .c-heat [hidden] { display: none !important; }
    .c-heat .ht-pad { padding-left: clamp(18px, 4.2cqw, 60px); padding-right: clamp(18px, 4.2cqw, 60px); }
    .c-heat .ht-mono { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: -.01em; }
    .c-heat button:focus-visible, .c-heat input:focus-visible, .c-heat summary:focus-visible { outline: 2px solid var(--ht-cyan); outline-offset: 3px; border-radius: 8px; }

    @keyframes ht-beam { 0% { top: 4%; opacity: 0; } 12% { opacity: .9; } 86% { opacity: .9; } 100% { top: 102%; opacity: 0; } }
    @keyframes ht-warm { from { filter: brightness(.62) saturate(.45); } to { filter: brightness(1) saturate(1); } }
    @keyframes ht-spin { to { transform: rotate(360deg); } }

    /* --- Шапка --- */
    .c-heat .ht-top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 24px; padding-top: 18px; padding-bottom: 14px; border-bottom: 1px solid rgba(127, 233, 245, .14); }
    .c-heat .ht-brand { display: inline-flex; align-items: center; gap: 10px; font-weight: 700; font-size: 19px; letter-spacing: -.02em; line-height: 1; color: var(--ht-cream); }
    .c-heat .ht-brandmark { width: 28px; height: 28px; flex: none; }
    .c-heat .ht-nav { display: flex; flex-wrap: wrap; align-items: center; gap: 4px clamp(4px, 1.2cqw, 14px); }
    .c-heat .ht-tab { position: relative; padding: 8px 8px 9px; font-size: 14px; font-weight: 500; color: #9FB0D2; line-height: 1.3; transition: color .2s ease; }
    .c-heat .ht-tab:hover { color: var(--ht-cream); }
    .c-heat .ht-tab.is-active { color: var(--ht-cream); font-weight: 600; }
    .c-heat .ht-tab.is-active::after { content: ""; position: absolute; left: 8px; right: 8px; bottom: 0; height: 2.5px; border-radius: 2px; background: linear-gradient(90deg, var(--ht-warm-hi), var(--ht-warm)); box-shadow: 0 0 12px rgba(255, 138, 76, .55); }

    /* --- Кнопки --- */
    .c-heat .ht-btn { display: inline-flex; align-items: center; justify-content: center; gap: 9px; padding: 14px 24px; border-radius: 999px; font-size: 14.5px; font-weight: 650; line-height: 1.2; transition: background-color .2s ease, border-color .2s ease, color .2s ease, transform .2s ease, box-shadow .2s ease; }
    .c-heat .ht-btn-warm { background: var(--ht-warm); border: 1px solid var(--ht-warm); color: #190C14; box-shadow: 0 16px 30px -18px rgba(255, 122, 60, .7); }
    .c-heat .ht-btn-warm:hover { background: var(--ht-warm-hi); border-color: var(--ht-warm-hi); transform: translateY(-1px); }
    .c-heat .ht-btn-warm span[aria-hidden="true"] { display: inline-block; transition: transform .2s ease; }
    .c-heat .ht-btn-warm:hover span[aria-hidden="true"] { transform: translateX(3px); }
    .c-heat .ht-btn-ghost { background: rgba(127, 233, 245, .04); border: 1px solid rgba(127, 233, 245, .34); color: #DCEBFA; }
    .c-heat .ht-btn-ghost:hover { border-color: var(--ht-cyan); background: rgba(127, 233, 245, .1); }
    .c-heat .ht-btn-warmline { background: rgba(255, 138, 76, .06); border: 1px solid rgba(255, 138, 76, .55); color: #FFC08A; font-size: 13.5px; padding: 10px 17px; }
    .c-heat .ht-btn-warmline:hover { background: var(--ht-warm); border-color: var(--ht-warm); color: #190C14; }

    /* --- Типографика --- */
    .c-heat .ht-h1 { font-weight: 800; font-size: clamp(42px, 6.1cqw, 90px); line-height: .98; letter-spacing: -.036em; color: var(--ht-cream); }
    .c-heat .ht-h1 span { display: block; }
    .c-heat .ht-subline { margin-top: clamp(8px, 1cqw, 14px); font-weight: 650; font-size: clamp(21px, 2.5cqw, 35px); line-height: 1.16; letter-spacing: -.022em; color: var(--ht-cyan); }
    .c-heat .ht-deck { margin-top: clamp(16px, 1.8cqw, 24px); max-width: 45ch; font-size: clamp(15.5px, 1.28cqw, 18px); line-height: 1.64; color: #B8C4DE; }
    .c-heat .ht-cta { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 12px; margin-top: clamp(22px, 2.4cqw, 32px); }
    .c-heat .ht-proof { display: flex; flex-wrap: wrap; gap: 8px 22px; margin-top: 24px; font-size: 13.5px; line-height: 1.5; color: #9FB0D2; }
    .c-heat .ht-proof li { display: inline-flex; align-items: center; gap: 8px; }
    .c-heat .ht-proof li::before { content: ""; width: 7px; height: 7px; flex: none; border-radius: 50%; background: var(--ht-cyan); box-shadow: 0 0 10px rgba(127, 233, 245, .7); }
    .c-heat .ht-h2 { font-weight: 760; font-size: clamp(32px, 4.3cqw, 62px); line-height: 1.02; letter-spacing: -.034em; color: var(--ht-cream); }
    .c-heat .ht-lead { margin-top: 14px; max-width: 58ch; font-size: clamp(15px, 1.24cqw, 17.5px); line-height: 1.62; color: #B8C4DE; }
    .c-heat .ht-kicker { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .1em; text-transform: uppercase; line-height: 1.45; color: var(--ht-cyan); }

    /* --- Прибор: экран, шкала, луч --- */
    .c-heat .ht-instrument { position: relative; border-radius: 22px; border: 1px solid rgba(127, 233, 245, .2); background: linear-gradient(160deg, rgba(19, 26, 56, .9), rgba(9, 13, 32, .93)); padding: clamp(12px, 1.6cqw, 18px); box-shadow: 0 36px 62px -38px rgba(0, 0, 0, .9), inset 0 1px 0 rgba(255, 255, 255, .06); }
    .c-heat .ht-insthead { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 14px; padding: 2px 4px 10px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .07em; text-transform: uppercase; line-height: 1.45; color: #8FA6CC; }
    .c-heat .ht-live { display: inline-flex; align-items: center; gap: 8px; color: var(--ht-warm-hi); font-weight: 600; }
    .c-heat .ht-live i { width: 8px; height: 8px; border-radius: 50%; background: var(--ht-warm); box-shadow: 0 0 10px rgba(255, 138, 76, .85); flex: none; }
    .c-heat .ht-screen { display: grid; grid-template-columns: minmax(0, 1fr) 54px; gap: 12px; }
    .c-heat .ht-thermo { position: relative; overflow: hidden; border-radius: 13px; border: 1px solid rgba(127, 233, 245, .15); background: radial-gradient(90% 80% at 12% 0%, rgba(32, 52, 104, .55), rgba(9, 14, 34, 0) 62%), linear-gradient(160deg, #0B122C 0%, #0A1026 100%); padding: clamp(18px, 2cqw, 28px); }
    .c-heat .ht-thermo-title { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 12px; padding-bottom: 11px; margin-bottom: 12px; border-bottom: 1px solid rgba(127, 233, 245, .14); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .05em; text-transform: uppercase; color: #9FB0D2; line-height: 1.5; }
    .c-heat .ht-doc-text { position: relative; z-index: 1; font-family: 'Onest Variable', system-ui, sans-serif; font-size: clamp(15px, 1.28cqw, 17.5px); line-height: 2.25; color: #B9C8E2; overflow-wrap: anywhere; }
    .c-heat .ht-doc-text .ent { display: inline-block; padding: 2px 7px; margin: 0 1px; border-radius: 7px; color: var(--ht-hot-text); font-weight: 680; line-height: 1.5; vertical-align: baseline; box-shadow: 0 0 22px rgba(255, 122, 70, .34), 0 0 2px rgba(255, 190, 120, .85); transition: opacity .25s ease; }
    .c-heat .ht-doc-text .ent-phone { background-image: linear-gradient(100deg, #FFD27A 0%, #FF8A4C 55%, #FF5B6E 100%); }
    .c-heat .ht-doc-text .ent-email { background-image: linear-gradient(100deg, #FFE3B0 0%, #FFB05C 55%, #FF8A4C 100%); }
    .c-heat .ht-doc-text .ent-inn { background-image: linear-gradient(100deg, #FFF3DF 0%, #FFD27A 50%, #FF9B57 100%); }
    .c-heat .ht-screen .ent { animation: ht-warm 1.6s ease-out both; }
    .c-heat .ht-ref { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; margin-left: 4px; vertical-align: super; line-height: 1; opacity: .7; }
    .c-heat .ht-beam { position: absolute; left: 0; right: 0; top: 6%; height: 2px; z-index: 2; opacity: .28; pointer-events: none; background: linear-gradient(90deg, rgba(127, 233, 245, 0), rgba(127, 233, 245, .95) 22%, rgba(127, 233, 245, .95) 78%, rgba(127, 233, 245, 0)); box-shadow: 0 0 20px rgba(127, 233, 245, .65); }
    .c-heat .ht-beam-live { animation: ht-beam 2.8s .4s cubic-bezier(.4, .1, .4, .9) both; }
    .c-heat .ht-work.is-scanning .ht-beam { animation: ht-beam .9s cubic-bezier(.35, .5, .35, 1) both; }
    .c-heat .ht-work.is-scanning [data-action="scan"]::after { content: ""; width: 13px; height: 13px; border-radius: 50%; border: 2px solid currentColor; border-right-color: transparent; animation: ht-spin .7s linear infinite; }
    .c-heat .ht-scale { display: grid; grid-template-columns: 14px minmax(0, 1fr); gap: 7px; align-items: stretch; padding: 4px 0; }
    .c-heat .ht-scale-bar { border-radius: 999px; background: linear-gradient(180deg, #FF4D7E 0%, #FF8A4C 28%, #FFD27A 52%, #8FD9F0 76%, #2B3D86 100%); box-shadow: 0 0 18px rgba(255, 122, 70, .22); }
    .c-heat .ht-scale-ticks { display: flex; flex-direction: column; justify-content: space-between; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; line-height: 1.2; color: #9FB0D2; }
    .c-heat .ht-instfoot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 14px; padding: 10px 4px 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .02em; line-height: 1.5; color: #8FA6CC; }
    .c-heat .ht-instfoot b { color: var(--ht-warm-hi); font-weight: 600; }

    /* --- Обзор --- */
    .c-heat .ht-hero { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1.04fr); gap: clamp(26px, 3.8cqw, 60px); align-items: center; padding-top: clamp(28px, 3.8cqw, 56px); padding-bottom: clamp(32px, 4cqw, 56px); }
    .c-heat .ht-heroscreen { min-width: 0; }
    .c-heat .ht-panel { border-radius: 22px; border: 1px solid rgba(127, 233, 245, .16); background: linear-gradient(160deg, rgba(17, 24, 52, .72), rgba(9, 13, 32, .78)); box-shadow: 0 30px 50px -38px rgba(0, 0, 0, .8), inset 0 1px 0 rgba(255, 255, 255, .05); overflow: hidden; margin-bottom: clamp(26px, 3.2cqw, 44px); }
    .c-heat .ht-panelhead { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 4px 14px; padding: 11px clamp(16px, 2cqw, 26px); border-bottom: 1px solid rgba(127, 233, 245, .14); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .08em; text-transform: uppercase; color: #8FA6CC; line-height: 1.45; }
    .c-heat .ht-panelhead b { color: var(--ht-cyan); font-weight: 600; }
    .c-heat .ht-readouts { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); }
    .c-heat .ht-readout { padding: clamp(18px, 2.2cqw, 28px) clamp(16px, 2cqw, 26px); min-width: 0; }
    .c-heat .ht-readout + .ht-readout { border-left: 1px solid rgba(127, 233, 245, .14); }
    .c-heat .ht-readouthead { display: flex; align-items: baseline; gap: 10px; margin-bottom: 8px; }
    .c-heat .ht-rnum { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .04em; color: var(--ht-warm-hi); }
    .c-heat .ht-rtitle { font-weight: 650; font-size: clamp(18px, 1.7cqw, 22px); letter-spacing: -.02em; line-height: 1.2; color: var(--ht-cream); }
    .c-heat .ht-rtext { font-size: 14.5px; line-height: 1.62; color: #B8C4DE; max-width: 36ch; }
    .c-heat .ht-close { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 20px 40px; padding-bottom: clamp(32px, 3.8cqw, 52px); }
    .c-heat .ht-closeh { font-weight: 760; font-size: clamp(28px, 3.5cqw, 50px); line-height: 1.06; letter-spacing: -.032em; max-width: 17ch; }
    .c-heat .ht-closeh span { color: var(--ht-warm-hi); }
    .c-heat .ht-closeside { max-width: 40ch; }
    .c-heat .ht-closetext { font-size: 15px; line-height: 1.64; color: #B8C4DE; margin-bottom: 16px; }
    .c-heat .ht-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 8px 24px; padding-top: 16px; padding-bottom: 24px; border-top: 1px solid rgba(127, 233, 245, .14); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .02em; line-height: 1.5; color: #7E8FB4; }

    /* --- Вход --- */
    .c-heat .ht-login { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 440px); gap: clamp(28px, 4.6cqw, 82px); align-items: center; padding-top: clamp(30px, 4.6cqw, 68px); padding-bottom: clamp(36px, 4.8cqw, 66px); }
    .c-heat .ht-login .ht-h1 { font-size: clamp(38px, 5.4cqw, 82px); }
    .c-heat .ht-h1-warm { display: inline !important; color: var(--ht-warm-hi); }
    .c-heat .ht-login-deck { margin-top: 20px; max-width: 46ch; font-size: clamp(15.5px, 1.3cqw, 18px); line-height: 1.64; color: #B8C4DE; }
    .c-heat .ht-trust { display: grid; gap: 10px; margin-top: 24px; max-width: 50ch; }
    .c-heat .ht-trust li { position: relative; padding-left: 24px; font-size: 15px; line-height: 1.56; color: #D6E1F3; }
    .c-heat .ht-trust li::before { content: ""; position: absolute; left: 0; top: .62em; width: 10px; height: 3px; border-radius: 2px; background: var(--ht-cyan); box-shadow: 0 0 9px rgba(127, 233, 245, .6); }
    .c-heat .ht-trust li .ht-mono { font-size: 13px; color: var(--ht-cyan); }
    .c-heat .ht-console { position: relative; border-radius: 22px; padding: clamp(20px, 2.6cqw, 34px); border: 1px solid rgba(127, 233, 245, .22); background: linear-gradient(160deg, rgba(21, 29, 62, .9), rgba(10, 15, 36, .93)); box-shadow: 0 40px 70px -38px rgba(0, 0, 0, .92), inset 0 1px 0 rgba(255, 255, 255, .07); }
    .c-heat .ht-consolehead { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 6px 12px; padding-bottom: 14px; margin-bottom: 18px; border-bottom: 1px solid rgba(127, 233, 245, .14); }
    .c-heat .ht-consolehead > span:first-child { display: inline-flex; align-items: center; gap: 8px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .09em; text-transform: uppercase; color: #9FB0D2; line-height: 1.45; }
    .c-heat .ht-consolehead i { width: 8px; height: 8px; border-radius: 50%; background: var(--ht-cyan); box-shadow: 0 0 10px rgba(127, 233, 245, .8); flex: none; }
    .c-heat .ht-demo-tag { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .08em; text-transform: uppercase; color: var(--ht-warm-hi); border: 1px solid rgba(255, 138, 76, .45); border-radius: 999px; padding: 3px 9px; line-height: 1.4; }
    .c-heat .ht-console-title { font-weight: 700; font-size: 23px; letter-spacing: -.024em; line-height: 1.2; color: var(--ht-cream); }
    .c-heat .ht-console-sub { margin-top: 4px; font-size: 13.5px; line-height: 1.45; color: #9FB0D2; }
    .c-heat .ht-field { display: block; margin-top: 16px; }
    .c-heat .ht-flabel { display: block; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .08em; text-transform: uppercase; color: #93A7CC; margin-bottom: 6px; line-height: 1.4; }
    .c-heat .ht-input { display: block; width: 100%; padding: 13px 14px; border-radius: 11px; background: rgba(6, 10, 26, .72); border: 1px solid rgba(127, 233, 245, .24); font-family: 'Onest Variable', system-ui, sans-serif; font-size: 15.5px; font-weight: 500; color: var(--ht-cream); transition: border-color .2s ease, box-shadow .2s ease, background-color .2s ease; }
    .c-heat .ht-input:hover { border-color: rgba(127, 233, 245, .5); }
    .c-heat .ht-input:focus { outline: none; border-color: var(--ht-warm-hi); box-shadow: 0 0 0 3px rgba(255, 138, 76, .16); background: rgba(6, 10, 26, .92); }
    .c-heat .ht-input:focus-visible { outline: 2px solid var(--ht-warm-hi); outline-offset: 2px; }
    .c-heat .ht-submit { width: 100%; margin-top: 20px; }
    .c-heat .ht-form.is-loading .ht-submit { opacity: .82; pointer-events: none; }
    .c-heat .ht-form.is-loading .ht-submit::after { content: ""; width: 13px; height: 13px; border-radius: 50%; border: 2px solid currentColor; border-right-color: transparent; animation: ht-spin .7s linear infinite; }
    .c-heat .ht-form.has-error .ht-input { border-color: #FF6B6B; box-shadow: 0 0 0 3px rgba(255, 107, 107, .14); }
    .c-heat .ht-feedback { min-height: 21px; margin-top: 12px; font-size: 13.5px; line-height: 1.5; color: #8FA0C4; }
    .c-heat .ht-form .ht-feedback:empty::before { content: "Демо-панель: запрос не покидает страницу."; }
    .c-heat .ht-form.has-error .ht-feedback { color: #FFA79C; font-weight: 600; }
    .c-heat .ht-form.is-success .ht-feedback { color: #8CEBD9; font-weight: 600; }
    .c-heat .ht-form.is-success .ht-submit { background: #8CEBD9; border-color: #8CEBD9; color: #0A1E22; }
    .c-heat .ht-demo { margin-top: 18px; padding-top: 13px; border-top: 1px dashed rgba(127, 233, 245, .2); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.65; color: #8FA0C4; overflow-wrap: anywhere; }
    .c-heat .ht-demo b { color: var(--ht-cream); font-weight: 600; }

    /* --- Проверка текста: термограмма --- */
    .c-heat .ht-work { padding-top: clamp(26px, 3.4cqw, 48px); padding-bottom: clamp(34px, 4.2cqw, 60px); }
    .c-heat .ht-workhead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 16px 32px; margin-bottom: clamp(20px, 2.4cqw, 30px); }
    .c-heat .ht-readoutbox { display: flex; border: 1px solid rgba(127, 233, 245, .2); border-radius: 14px; background: rgba(13, 18, 44, .62); overflow: hidden; }
    .c-heat .ht-readoutbox > div { display: flex; align-items: baseline; gap: 8px; padding: 10px 16px; border-left: 1px solid rgba(127, 233, 245, .14); }
    .c-heat .ht-readoutbox > div:first-child { border-left: 0; }
    .c-heat .ht-readoutbox b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 24px; font-weight: 700; line-height: 1; letter-spacing: -.03em; color: var(--ht-warm-hi); }
    .c-heat .ht-readoutbox span { font-size: 12px; line-height: 1.4; color: #9FB0D2; }
    .c-heat .ht-worklay { display: grid; grid-template-columns: minmax(0, 1.14fr) minmax(0, .86fr); gap: clamp(22px, 3cqw, 44px); align-items: start; }
    .c-heat .ht-toolbar { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px 18px; margin-bottom: 12px; }
    .c-heat .ht-keys { display: flex; flex-wrap: wrap; gap: 6px; }
    .c-heat .ht-key { padding: 8px 13px; border-radius: 999px; border: 1px solid rgba(127, 233, 245, .24); background: rgba(13, 18, 44, .6); color: #B8C7E4; font-size: 12.5px; font-weight: 500; line-height: 1.25; transition: background-color .2s ease, border-color .2s ease, color .2s ease; }
    .c-heat .ht-key:hover { border-color: rgba(127, 233, 245, .6); color: #EAF4FF; }
    .c-heat .ht-key[aria-pressed="true"] { background: var(--ht-warm); border-color: var(--ht-warm); color: #1B0C12; font-weight: 650; }
    .c-heat .ht-key b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; margin-left: 4px; opacity: .72; }
    .c-heat .ht-toolbar-note { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; letter-spacing: .04em; color: #8FA6CC; }
    .c-heat .ht-work.filter-phone .ht-doc-text .ent:not(.ent-phone),
    .c-heat .ht-work.filter-email .ht-doc-text .ent:not(.ent-email),
    .c-heat .ht-work.filter-inn .ht-doc-text .ent:not(.ent-inn) { opacity: .13; box-shadow: none; }
    .c-heat .ht-work.filter-phone .ht-frow:not([data-cat="phone"]),
    .c-heat .ht-work.filter-email .ht-frow:not([data-cat="email"]),
    .c-heat .ht-work.filter-inn .ht-frow:not([data-cat="inn"]) { opacity: .3; }
    .c-heat .ht-honest { margin-top: 14px; font-size: 13px; line-height: 1.58; color: #8FA6CC; max-width: 64ch; }
    .c-heat .ht-ov-note { margin-top: 12px; }
    .c-heat .ht-panel-wrap { margin-left: clamp(18px, 4.2cqw, 60px); margin-right: clamp(18px, 4.2cqw, 60px); }
    .c-heat .ht-log { min-width: 0; border-radius: 22px; border: 1px solid rgba(127, 233, 245, .18); background: linear-gradient(160deg, rgba(18, 25, 54, .84), rgba(9, 14, 34, .88)); padding: clamp(18px, 2.2cqw, 28px); box-shadow: 0 32px 52px -38px rgba(0, 0, 0, .85), inset 0 1px 0 rgba(255, 255, 255, .05); }
    .c-heat .ht-logkick { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .1em; text-transform: uppercase; color: var(--ht-cyan); line-height: 1.45; }
    .c-heat .ht-log h2 { margin-top: 5px; font-weight: 680; font-size: clamp(20px, 2cqw, 25px); letter-spacing: -.024em; line-height: 1.2; color: var(--ht-cream); }
    .c-heat .ht-frow { display: grid; grid-template-columns: 30px minmax(0, 1fr); column-gap: 10px; padding: 12px 0; border-bottom: 1px solid rgba(127, 233, 245, .12); transition: opacity .25s ease; }
    .c-heat .ht-frow:first-child { margin-top: 10px; border-top: 1px solid rgba(127, 233, 245, .16); }
    .c-heat .ht-fno { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; color: var(--ht-cyan); padding-top: 3px; line-height: 1.5; }
    .c-heat .ht-ftop { display: flex; align-items: baseline; justify-content: space-between; gap: 8px; }
    .c-heat .ht-fcat { display: inline-flex; align-items: center; gap: 7px; font-weight: 650; font-size: 14px; line-height: 1.4; color: #EAF2FF; }
    .c-heat .ht-fcat::before { content: ""; width: 7px; height: 7px; border-radius: 50%; flex: none; }
    .c-heat .ht-frow[data-cat="phone"] .ht-fcat::before { background: #FF8A4C; box-shadow: 0 0 8px rgba(255, 138, 76, .7); }
    .c-heat .ht-frow[data-cat="email"] .ht-fcat::before { background: #FFB05C; box-shadow: 0 0 8px rgba(255, 176, 92, .65); }
    .c-heat .ht-frow[data-cat="inn"] .ht-fcat::before { background: #FFE3B0; box-shadow: 0 0 8px rgba(255, 227, 176, .65); }
    .c-heat .ht-temp { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; color: var(--ht-warm-hi); white-space: nowrap; }
    .c-heat .ht-fval { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13.5px; font-weight: 500; line-height: 1.5; color: var(--ht-cream); margin-top: 3px; overflow-wrap: anywhere; }
    .c-heat .ht-fmeta { display: flex; flex-wrap: wrap; gap: 2px 14px; margin-top: 4px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.5; color: #8FA2C6; }
    .c-heat .ht-fmeta b { color: #DCE8F8; font-weight: 600; }
    .c-heat .ht-summary { margin-top: 18px; }
    .c-heat .ht-sumline { font-weight: 680; font-size: 18px; letter-spacing: -.015em; line-height: 1.35; color: var(--ht-cream); }
    .c-heat .ht-sumline b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 20px; color: var(--ht-warm-hi); font-weight: 700; }
    .c-heat .ht-summeta { margin-top: 6px; font-size: 13px; line-height: 1.55; color: #A8B6D8; }
    .c-heat .ht-next { margin-top: 10px; font-size: 14px; line-height: 1.58; color: #B8C4DE; }
    .c-heat .ht-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 10px 12px; margin-top: 16px; }
    .c-heat .ht-note { margin-top: 15px; padding-top: 12px; border-top: 1px dashed rgba(127, 233, 245, .18); font-size: 12.5px; line-height: 1.58; color: #8FA6CC; }
    .c-heat .ht-note b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; color: var(--ht-cyan); font-weight: 600; }

    /* --- Сессии: датчики --- */
    .c-heat .ht-sess { padding-top: clamp(26px, 3.4cqw, 48px); padding-bottom: clamp(34px, 4.2cqw, 60px); }
    .c-heat .ht-sesshead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 18px 36px; margin-bottom: 8px; }
    .c-heat .ht-sessctl { display: flex; flex-direction: column; align-items: flex-end; gap: 10px; }
    .c-heat .ht-countline { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .06em; text-transform: uppercase; line-height: 1.5; color: #9FB0D2; }
    .c-heat .ht-countline b { color: var(--ht-cream); font-weight: 600; font-size: 13px; }
    .c-heat .ht-countline b[data-session-count] { color: var(--ht-warm-hi); }
    .c-heat .ht-sessfb { margin: 12px 0 4px; min-height: 21px; font-size: 13.5px; line-height: 1.5; }
    .c-heat .ht-channels { display: grid; gap: 12px; margin-top: 16px; }
    .c-heat .ht-channel { display: grid; grid-template-columns: minmax(0, .92fr) minmax(0, 1.2fr) auto; gap: 14px 24px; align-items: center; padding: clamp(16px, 1.9cqw, 22px) clamp(16px, 2cqw, 24px); border-radius: 18px; border: 1px solid rgba(127, 233, 245, .16); background: linear-gradient(160deg, rgba(17, 24, 52, .78), rgba(9, 14, 34, .84)); transition: opacity .28s ease, transform .28s ease; }
    .c-heat .ht-channel.is-current { border-color: rgba(255, 138, 76, .46); background: linear-gradient(160deg, rgba(30, 26, 52, .9), rgba(13, 16, 38, .88)); box-shadow: 0 0 0 1px rgba(255, 138, 76, .1), 0 24px 40px -30px rgba(255, 122, 60, .32); }
    .c-heat .ht-channel.is-revoked { opacity: 0; transform: translateX(16px); }
    .c-heat .ht-chid { display: inline-flex; align-items: center; gap: 8px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .07em; text-transform: uppercase; line-height: 1.45; color: #9FB0D2; }
    .c-heat .ht-chid i { width: 8px; height: 8px; border-radius: 50%; background: var(--ht-cyan); box-shadow: 0 0 10px rgba(127, 233, 245, .7); flex: none; }
    .c-heat .ht-channel.is-current .ht-chid { color: var(--ht-warm-hi); font-weight: 600; }
    .c-heat .ht-channel.is-current .ht-chid i { background: var(--ht-warm); box-shadow: 0 0 10px rgba(255, 138, 76, .85); }
    .c-heat .ht-chtag { color: var(--ht-warm-hi); font-weight: 600; }
    .c-heat .ht-chname { margin-top: 6px; font-weight: 680; font-size: clamp(19px, 1.9cqw, 24px); letter-spacing: -.024em; line-height: 1.2; color: var(--ht-cream); }
    .c-heat .ht-chplace { margin-top: 4px; font-size: 13.5px; line-height: 1.45; color: #9FB0D2; }
    .c-heat .ht-chplace .ht-mono { font-size: 13px; color: #D6E1F3; }
    .c-heat .ht-chfacts { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 9px 22px; }
    .c-heat .ht-chfact { min-width: 0; }
    .c-heat .ht-chfact dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .05em; text-transform: uppercase; line-height: 1.4; color: #8FA2C6; margin-bottom: 1px; }
    .c-heat .ht-chfact dd { font-size: 13.5px; font-weight: 500; line-height: 1.45; color: #E8F0FB; }
    .c-heat .ht-channel .ht-btn { justify-self: end; }
    .c-heat .ht-sessnote { margin-top: 20px; font-size: 14px; line-height: 1.62; color: #A8B6D8; max-width: 82ch; }
    .c-heat .ht-sessnote b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; color: var(--ht-cream); font-weight: 600; }

    /* --- API: пульт измерений --- */
    .c-heat .ht-api { padding-top: clamp(26px, 3.4cqw, 48px); padding-bottom: clamp(34px, 4.2cqw, 60px); }
    .c-heat .ht-apihead { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 18px 36px; }
    .c-heat .ht-apifilters { margin-top: clamp(20px, 2.4cqw, 30px); margin-bottom: 4px; }
    .c-heat .ht-group { margin-top: clamp(14px, 1.8cqw, 22px); border-radius: 20px; border: 1px solid rgba(127, 233, 245, .16); background: linear-gradient(160deg, rgba(17, 24, 52, .78), rgba(9, 14, 34, .86)); padding: clamp(16px, 2.2cqw, 26px); box-shadow: inset 0 1px 0 rgba(255, 255, 255, .05); }
    .c-heat .ht-group[data-api-group="pipeline"] { border-color: rgba(255, 138, 76, .42); background: linear-gradient(160deg, rgba(34, 27, 50, .82), rgba(13, 14, 34, .88)); }
    .c-heat .ht-grouphead { display: flex; flex-wrap: wrap; align-items: baseline; gap: 5px 12px; padding-bottom: 10px; }
    .c-heat .ht-groupno { flex-basis: 100%; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 600; letter-spacing: .09em; text-transform: uppercase; color: var(--ht-cyan); line-height: 1.45; }
    .c-heat .ht-group[data-api-group="pipeline"] .ht-groupno { color: var(--ht-warm-hi); }
    .c-heat .ht-grouptitle { font-weight: 680; font-size: clamp(20px, 2cqw, 25px); letter-spacing: -.024em; line-height: 1.18; color: var(--ht-cream); }
    .c-heat .ht-groupcount { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; color: #B8E9F2; border: 1px solid rgba(127, 233, 245, .3); border-radius: 999px; padding: 2px 9px; line-height: 1.5; white-space: nowrap; }
    .c-heat .ht-group[data-api-group="pipeline"] .ht-groupcount { color: var(--ht-warm-hi); border-color: rgba(255, 138, 76, .5); }
    .c-heat .ht-groupnote { flex-basis: 100%; font-size: 13.5px; line-height: 1.56; color: #A8B6D8; max-width: 86ch; }
    .c-heat .ht-routes { margin-top: 4px; border-top: 1px solid rgba(127, 233, 245, .24); }
    .c-heat .ht-group[data-api-group="pipeline"] .ht-routes { border-top-color: rgba(255, 138, 76, .5); }
    .c-heat .ht-route { display: grid; grid-template-columns: minmax(0, 1fr) auto; column-gap: 12px; align-items: start; border-bottom: 1px solid rgba(127, 233, 245, .1); }
    .c-heat .ht-route details { min-width: 0; }
    .c-heat .ht-rsum { display: grid; grid-template-columns: 68px minmax(0, 1fr) 16px; align-items: baseline; column-gap: 12px; padding: 11px 0; cursor: pointer; list-style: none; }
    .c-heat .ht-rsum::-webkit-details-marker { display: none; }
    .c-heat .ht-method { display: block; width: 100%; padding: 4px 4px; text-align: center; border: 1px solid transparent; border-radius: 8px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 700; letter-spacing: .03em; line-height: 1.35; }
    .c-heat .ht-m-get { background: rgba(127, 233, 245, .13); color: #A9F1FA; border-color: rgba(127, 233, 245, .36); }
    .c-heat .ht-m-post { background: rgba(255, 176, 92, .15); color: #FFD08A; border-color: rgba(255, 176, 92, .38); }
    .c-heat .ht-m-delete { background: rgba(255, 77, 126, .15); color: #FFA9BE; border-color: rgba(255, 77, 126, .4); }
    .c-heat .ht-m-html { background: rgba(230, 238, 255, .06); color: #CBD6EC; border-color: rgba(230, 238, 255, .22); }
    .c-heat .ht-m-cqrs { background: rgba(255, 176, 92, .14); color: #FFD08A; border-color: rgba(255, 176, 92, .42); border-style: dashed; }
    .c-heat .ht-sumtext { display: grid; grid-template-columns: minmax(0, 1.05fr) minmax(0, 1fr); column-gap: 16px; row-gap: 3px; align-items: baseline; min-width: 0; }
    .c-heat .ht-path { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; font-weight: 600; color: var(--ht-cream); overflow-wrap: anywhere; line-height: 1.5; }
    .c-heat .ht-rtitle { font-size: 14.5px; line-height: 1.5; color: #DCE6F8; }
    .c-heat .ht-rtag { grid-column: 1 / -1; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; line-height: 1.45; color: var(--ht-warm-hi); }
    .c-heat .ht-caret { width: 8px; height: 8px; border-right: 2px solid #8FA6CC; border-bottom: 2px solid #8FA6CC; transform: rotate(45deg); transition: transform .18s ease; align-self: center; justify-self: end; margin-top: -3px; }
    .c-heat .ht-route details[open] .ht-caret { transform: rotate(-135deg); margin-top: 3px; }
    .c-heat .ht-copy { margin-top: 10px; padding: 6px 11px; border-radius: 999px; border: 1px solid rgba(127, 233, 245, .24); background: rgba(127, 233, 245, .05); font-size: 12.5px; font-weight: 550; line-height: 1.3; color: #CFE4F5; white-space: nowrap; transition: background-color .2s ease, color .2s ease, border-color .2s ease; }
    .c-heat .ht-copy:hover { background: rgba(127, 233, 245, .14); border-color: rgba(127, 233, 245, .5); color: #FFFFFF; }
    .c-heat .ht-rbody { padding: 2px 0 14px 0; }
    .c-heat .ht-rbody dl { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 9px 24px; }
    .c-heat .ht-rbody dl > div { min-width: 0; }
    .c-heat .ht-rbody .ht-wide { grid-column: 1 / -1; }
    .c-heat .ht-rbody dt { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; font-weight: 500; letter-spacing: .06em; text-transform: uppercase; color: #8FA2C6; line-height: 1.45; margin-bottom: 2px; }
    .c-heat .ht-rbody dd { font-size: 14px; line-height: 1.55; color: #E6EEFA; overflow-wrap: anywhere; }
    .c-heat .ht-rbody dd.ht-mono { font-size: 12.5px; }
    .c-heat .ht-api-note { margin-top: 22px; padding: 14px 18px; border-radius: 16px; border: 1px solid rgba(127, 233, 245, .14); background: rgba(13, 18, 44, .54); font-size: 13px; line-height: 1.62; color: #A8B6D8; max-width: 92ch; }
    .c-heat .ht-api-note b { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12.5px; color: var(--ht-cyan); font-weight: 600; }

    @container (max-width: 1000px) {
      .c-heat .ht-worklay { grid-template-columns: minmax(0, 1fr); }
      .c-heat .ht-login { grid-template-columns: minmax(0, 1fr); }
      .c-heat .ht-console { max-width: 520px; }
      .c-heat .ht-rbody { padding-left: 0; }
    }
    @container (max-width: 880px) {
      .c-heat .ht-hero { grid-template-columns: minmax(0, 1fr); gap: 32px; align-items: start; }
      .c-heat .ht-readouts { grid-template-columns: minmax(0, 1fr); }
      .c-heat .ht-readout + .ht-readout { border-left: 0; border-top: 1px solid rgba(127, 233, 245, .14); }
      .c-heat .ht-sessctl { align-items: flex-start; }
      .c-heat .ht-sumtext { grid-template-columns: minmax(0, 1fr); }
      .c-heat .ht-close { align-items: flex-start; flex-direction: column; }
      .c-heat .ht-channel { grid-template-columns: minmax(0, 1fr) auto; }
      .c-heat .ht-chfacts { grid-column: 1 / -1; grid-row: 2; }
      .c-heat .ht-channel .ht-btn { grid-column: 2; grid-row: 1; }
    }
    @container (max-width: 600px) {
      .c-heat .ht-h1 { font-size: clamp(38px, 11.4cqw, 54px); }
      .c-heat .ht-login .ht-h1 { font-size: clamp(36px, 10.8cqw, 48px); }
      .c-heat .ht-h2 { font-size: clamp(29px, 8.8cqw, 42px); }
      .c-heat .ht-screen { grid-template-columns: minmax(0, 1fr) 46px; gap: 8px; }
      .c-heat .ht-thermo { padding: 16px 14px; }
      .c-heat .ht-instrument { padding: 10px; border-radius: 18px; }
      .c-heat .ht-channel { grid-template-columns: minmax(0, 1fr) auto; gap: 12px 12px; }
      .c-heat .ht-chfacts { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .c-heat .ht-sessctl { align-items: stretch; width: 100%; }
      .c-heat .ht-sessctl .ht-btn-warm { width: 100%; }
      .c-heat .ht-rsum { grid-template-columns: 62px minmax(0, 1fr) 14px; column-gap: 9px; }
      .c-heat .ht-route { column-gap: 8px; }
      .c-heat .ht-rbody dl { grid-template-columns: minmax(0, 1fr); }
      .c-heat .ht-readoutbox b { font-size: 21px; }
      .c-heat .ht-readoutbox > div { padding: 9px 12px; }
      .c-heat .ht-log, .c-heat .ht-group, .c-heat .ht-console { padding: 16px; }
      .c-heat .ht-login .ht-cta { margin-top: 20px; }
      .c-heat .ht-toolbar-note { display: none; }
    }
  `;

  /* ---------------------------- Разметка «Теплового следа» ---------------------------- */

  function htMark() {
    return '<svg class="ht-brandmark" viewBox="0 0 28 28" aria-hidden="true" focusable="false"><circle cx="14" cy="14" r="11" fill="none" stroke="currentColor" stroke-opacity=".28" stroke-width="1.4"/><circle cx="14" cy="14" r="6.4" fill="none" stroke="#7FE9F5" stroke-opacity=".55" stroke-width="1.4"/><circle cx="14" cy="14" r="3.4" fill="#FF8A4C"/></svg>';
  }

  function htTop(active) {
    return '<header class="ht-top ht-pad"><button type="button" class="ht-brand" data-go="overview" aria-label="Анонимайзер — обзор">' + htMark() + '<span>Анонимайзер</span></button><nav class="ht-nav" aria-label="Сценарии">' + navTabs(active, 'ht-tab') + '</nav></header>';
  }

  function htFoot() {
    return '<footer class="ht-foot ht-pad"><span>Анонимайзер · концепт «Тепловой след» · демо-данные синтетические</span><span>Приборные показания условны · self-hosted</span></footer>';
  }

  function htDocText(ctx, numbered) {
    var index = 0;

    return mapMarks(ctx.sample.html, function (cat, fid, inner) {
      index += 1;
      return '<mark class="ent ent-' + cat + ' ht-hot" data-cat="' + cat + '" data-finding="' + fid + '">' + inner + (numbered ? '<span class="ht-ref">' + pad2(index) + '</span>' : '') + '</mark>';
    });
  }

  function htScale() {
    return '<div class="ht-scale" aria-hidden="true"><div class="ht-scale-bar"></div><div class="ht-scale-ticks"><span>100°</span><span>75°</span><span>50°</span><span>25°</span><span>0°</span></div></div>';
  }

  function htOverview(ctx) {
    var s = ctx.sample;

    return htTop('overview') +
      '<main>' +
      '<section class="ht-hero ht-pad">' +
        '<div class="ht-herocopy">' +
          '<h1 class="ht-h1"><span>Личное</span><span>светится.</span></h1>' +
          '<p class="ht-subline">Пока его не остудить.</p>' +
          '<p class="ht-deck">Анонимайзер находит персональные данные в документе и заменяет их обратимыми маркерами. Вы видите тёплые зоны, а в ИИ уходит холодный текст — смысл без имён.</p>' +
          '<div class="ht-cta"><button type="button" class="ht-btn ht-btn-warm" data-go="scan">Проверить документ <span aria-hidden="true">→</span></button><button type="button" class="ht-btn ht-btn-ghost" data-go="login">Войти</button></div>' +
          '<ul class="ht-proof"><li>Документы остаются на вашем сервере</li><li>Решение за человеком</li><li>Маркеры обратимы</li></ul>' +
        '</div>' +
        '<div class="ht-heroscreen">' +
          '<div class="ht-instrument">' +
            '<div class="ht-insthead"><span class="ht-live"><i aria-hidden="true"></i> Термограмма · демо-съёмка</span><span>' + esc(ctx, s.title) + '</span></div>' +
            '<div class="ht-screen">' +
              '<div class="ht-thermo">' +
                '<div class="ht-thermo-title"><span>Синтетический документ · ' + s.text.length + ' UTF-16</span><span>' + s.counts.total + ' тёплых зон</span></div>' +
                '<p class="ht-doc-text">' + htDocText(ctx, false) + '</p>' +
                '<span class="ht-beam ht-beam-live" aria-hidden="true"></span>' +
              '</div>' + htScale() +
            '</div>' +
            '<div class="ht-instfoot"><span>Шкала <b>условная</b> · показания демонстрационные</span><span>холодный фон · тёплые зоны</span></div>' +
          '</div>' +
          '<p class="ht-honest ht-ov-note">Термограмма — образ прибора: так выглядит документ, в котором персональные данные «светятся» на холодном тексте. Значения и координаты — в журнале измерений.</p>' +
        '</div>' +
      '</section>' +
      '<section class="ht-panel ht-panel-wrap" aria-label="Как работает Анонимайзер">' +
        '<div class="ht-panelhead"><b>Принцип прибора</b><span>Три отсчёта одного цикла</span></div>' +
        '<div class="ht-readouts">' +
          '<div class="ht-readout"><div class="ht-readouthead"><span class="ht-rnum">01</span><h2 class="ht-rtitle">Найти</h2></div><p class="ht-rtext">Сканер помечает телефоны, почту и ИНН. Тёплая зона — это находка с категорией, началом и длиной в тексте.</p></div>' +
          '<div class="ht-readout"><div class="ht-readouthead"><span class="ht-rnum">02</span><h2 class="ht-rtitle">Остудить</h2></div><p class="ht-rtext">Вы подтверждаете находки, и Анонимайзер заменяет их обратимыми маркерами. В ИИ уходит охлаждённый текст без имён и реквизитов.</p></div>' +
          '<div class="ht-readout"><div class="ht-readouthead"><span class="ht-rnum">03</span><h2 class="ht-rtitle">Вернуть тепло</h2></div><p class="ht-rtext">Одна сущность — один маркер. После ответа ИИ оригиналы возвращаются на свои места; формат документа сохраняется.</p></div>' +
        '</div>' +
      '</section>' +
      '<section class="ht-close ht-pad">' +
        '<h2 class="ht-closeh">Тёплое <span>остаётся у вас.</span></h2>' +
        '<div class="ht-closeside"><p class="ht-closetext">Анонимайзер разворачивается на вашем сервере. В ИИ уходит охлаждённый текст с маркерами, а оригиналы ждут возвращения в вашем контуре.</p><button type="button" class="ht-btn ht-btn-warm" data-go="scan">Проверить документ <span aria-hidden="true">→</span></button></div>' +
      '</section>' +
      '</main>' + htFoot();
  }

  function htLogin(ctx) {
    return htTop('login') +
      '<main class="ht-login ht-pad">' +
        '<div>' +
          '<h1 class="ht-h1"><span>Войти —</span><span>и увидеть,</span><span class="ht-h1-warm">где тепло.</span></h1>' +
          '<p class="ht-login-deck">Анонимайзер работает на вашем сервере. Вход открывает прибор: документы, находки и сессии остаются в вашем контуре.</p>' +
          '<ul class="ht-trust">' +
            '<li>Пароль проверяет ваш экземпляр Анонимайзера — не внешний сервис.</li>' +
            '<li>После входа браузер получает cookie сессии; токен не попадает в адресную строку.</li>' +
            '<li>Любой отказ входа одинаков: <span class="ht-mono">401 identity.invalid_credentials</span>. Существование почты не раскрывается.</li>' +
          '</ul>' +
        '</div>' +
        '<form class="ht-console ht-form" data-demo="login" novalidate>' +
          '<div class="ht-consolehead"><span><i aria-hidden="true"></i> Панель доступа · холодный вход</span><span class="ht-demo-tag">Демо</span></div>' +
          '<h2 class="ht-console-title">Включить прибор</h2><p class="ht-console-sub">Демо-вход по почте и паролю. Тёплым здесь остаётся только действие.</p>' +
          '<label class="ht-field"><span class="ht-flabel">Почта</span><input class="ht-input" name="email" type="email" value="' + esc(ctx, ctx.demo.email) + '" autocomplete="off" spellcheck="false" inputmode="email"></label>' +
          '<label class="ht-field"><span class="ht-flabel">Пароль</span><input class="ht-input" name="password" type="password" value="' + esc(ctx, ctx.demo.password) + '" autocomplete="off"></label>' +
          '<button type="submit" class="ht-btn ht-btn-warm ht-submit">Войти <span aria-hidden="true">→</span></button>' +
          '<p class="ht-feedback" data-demo="login-feedback" role="status" aria-live="polite"></p>' +
          '<p class="ht-demo"><b>Демо-доступ.</b> ' + esc(ctx, ctx.demo.email) + ' · ' + esc(ctx, ctx.demo.password) + '. Запрос никуда не отправляется.<br><b>Контракт.</b> POST /api/auth/login · CSRF · cookie сессии · 200 { id, email, role }.</p>' +
        '</form>' +
      '</main>' + htFoot();
  }

  function htScan(ctx) {
    var s = ctx.sample;
    var c = s.counts;
    var rows = s.findings.map(function (f, i) {
      return '<li class="ht-frow" data-cat="' + f.cat + '"><span class="ht-fno">' + pad2(i + 1) + '</span><div><div class="ht-ftop"><span class="ht-fcat">' + esc(ctx, f.label) + '</span><span class="ht-temp">+ ' + heatOf(f.cat) + '°</span></div><div class="ht-fval">' + esc(ctx, f.value) + '</div><div class="ht-fmeta"><span>start <b>' + f.start + '</b></span><span>length <b>' + f.length + '</b></span><span>enum <b>' + f.enumValue + '</b></span></div></div></li>';
    }).join('');

    return htTop('scan') +
      '<main class="ht-work ht-pad" data-scan-root>' +
        '<header class="ht-workhead">' +
          '<div><h1 class="ht-h2">Термограмма документа</h1><p class="ht-lead">Личное светится на холодном тексте. Проверьте тёплые зоны, сверьте координаты — и решите, что остудить.</p></div>' +
          '<div class="ht-readoutbox" aria-label="Показания прибора"><div><b>' + pad2(c.total) + '</b><span>тёплых зон</span></div><div><b>03</b><span>категории</span></div></div>' +
        '</header>' +
        '<div class="ht-worklay">' +
          '<section>' +
            '<div class="ht-toolbar"><div class="ht-keys" role="group" aria-label="Фильтр тёплых зон">' +
              '<button type="button" class="ht-key" data-scan-filter="all" aria-pressed="true">Все <b>' + c.total + '</b></button>' +
              '<button type="button" class="ht-key" data-scan-filter="phone" aria-pressed="false">Телефон <b>' + c.phone + '</b></button>' +
              '<button type="button" class="ht-key" data-scan-filter="email" aria-pressed="false">Почта <b>' + c.email + '</b></button>' +
              '<button type="button" class="ht-key" data-scan-filter="inn" aria-pressed="false">ИНН <b>' + c.inn + '</b></button>' +
            '</div><span class="ht-toolbar-note">T — условные показания · демо</span></div>' +
            '<div class="ht-instrument" aria-label="Термограмма синтетического документа">' +
              '<div class="ht-insthead"><span class="ht-live"><i aria-hidden="true"></i> Термограмма · живое поле</span><span>' + esc(ctx, s.title) + ' · ' + s.text.length + ' UTF-16</span></div>' +
              '<div class="ht-screen">' +
                '<div class="ht-thermo">' +
                  '<div class="ht-thermo-title"><span>Тёплые зоны отмечены градиентом</span><span>Холодный текст читается</span></div>' +
                  '<p class="ht-doc-text">' + htDocText(ctx, true) + '</p>' +
                  '<span class="ht-beam" aria-hidden="true"></span>' +
                '</div>' + htScale() +
              '</div>' +
              '<div class="ht-instfoot"><span>Шкала <b>условная</b> · показания демонстрационные</span><span>холодный фон · тёплые зоны</span></div>' +
            '</div>' +
            '<p class="ht-honest">Документ и показания синтетические; градусы — условная шкала концепта, а не оценка уверенности. <span class="ht-mono">ScanText</span> — CQRS-конвейер, HTTP-маршрута пока нет. Подтверждение находок и замена маркерами — следующие шаги продукта.</p>' +
          '</section>' +
          '<aside class="ht-log" aria-label="Журнал измерений">' +
            '<span class="ht-logkick">Журнал измерений</span><h2>Тёплые зоны</h2>' +
            '<ol>' + rows + '</ol>' +
            '<div class="ht-summary">' +
              '<p class="ht-sumline">Итого <b>' + pad2(c.total) + '</b> тёплых зон в трёх категориях.</p>' +
              '<p class="ht-summeta">Телефон — ' + c.phone + ' · эл. почта — ' + c.email + ' · ИНН — ' + c.inn + '. Пересечений нет; координаты start и length отсчитаны в единицах UTF-16.</p>' +
              '<p class="ht-next">Дальше по продукту: подтвердить находки и заменить их маркерами — одна сущность, один обратимый маркер. После ответа ИИ оригиналы возвращаются на место.</p>' +
              '<div class="ht-actions"><button type="button" class="ht-btn ht-btn-warm" data-action="scan">Проверить ещё раз</button><button type="button" class="ht-btn ht-btn-ghost" data-go="api">Контракт ScanText</button></div>' +
            '</div>' +
            '<p class="ht-note"><b>ScanText · CQRS-конвейер.</b> HTTP-маршрута пока нет: в пульте API сценарий показан отдельно от ' + ctx.api.httpCount + ' HTTP-маршрутов.</p>' +
          '</aside>' +
        '</div>' +
      '</main>' + htFoot();
  }

  function htFacts(ctx, s) {
    var facts = [
      ['Создана', s.createdLabel],
      ['Активность', s.activityLabel],
      ['Истекает', s.expiresLabel],
      ['sessionId', '…' + s.id.slice(-6)]
    ];

    return '<dl class="ht-chfacts">' + facts.map(function (item) {
      return '<div class="ht-chfact"><dt>' + item[0] + '</dt><dd>' + (item[0] === 'sessionId' ? '<span class="ht-mono">' + esc(ctx, item[1]) + '</span>' : esc(ctx, item[1])) + '</dd></div>';
    }).join('') + '</dl>';
  }

  function htSessions(ctx) {
    var total = ctx.sessions.length;
    var others = ctx.sessions.filter(function (s) { return !s.current; }).length;
    var rows = ctx.sessions.map(function (s, i) {
      var who = '<div><div class="ht-chid"><i aria-hidden="true"></i> Канал ' + pad2(i + 1) + (s.current ? ' <span class="ht-chtag">· текущий</span>' : '') + '</div><h2 class="ht-chname">' + esc(ctx, s.device) + '</h2><p class="ht-chplace">' + esc(ctx, s.place) + ' · <span class="ht-mono">' + esc(ctx, s.ip) + '</span></p></div>';

      if (s.current) {
        return '<article class="ht-channel is-current">' + who + htFacts(ctx, s) + '</article>';
      }

      return '<article class="ht-channel" data-session-row>' + who + htFacts(ctx, s) + '<button type="button" class="ht-btn ht-btn-warmline" data-action="revoke-session">Завершить</button></article>';
    }).join('');

    return htTop('sessions') +
      '<main class="ht-sess ht-pad" data-sessions-root>' +
        '<header class="ht-sesshead">' +
          '<div><h1 class="ht-h2">Датчики входа</h1><p class="ht-lead">Каждый вход — отдельный датчик. Текущий канал отмечен тёплым и держит этот браузер; остальные можно отключить, не выходя из аккаунта.</p></div>' +
          '<div class="ht-sessctl"><p class="ht-countline">В сети <b>' + pad2(total) + '</b> · к отключению <b data-session-count>' + others + '</b></p><button type="button" class="ht-btn ht-btn-warm" data-action="revoke-others">Завершить остальные</button></div>' +
        '</header>' +
        '<p class="ht-feedback ht-sessfb" data-demo="sessions-feedback" role="status" aria-live="polite"></p>' +
        '<div class="ht-channels">' + rows + '</div>' +
        '<p class="ht-sessnote">Завершение других сессий сохраняет текущую: её cookie остаётся в этом браузере. Сервер сразу перестаёт принимать отозванные сессии. Текущий канал отключают выходом из аккаунта или сменой пароля.</p>' +
      '</main>' + htFoot();
  }

  function htApi(ctx) {
    var api = ctx.api;
    var filters = [{ id: 'all', label: 'Все', count: api.routes.length }].concat(api.groups.map(function (g) {
      return { id: g.id, label: GROUP_SHORT[g.id] || g.label, count: g.routes.length };
    }));

    var groups = api.groups.map(function (g, gi) {
      var routes = g.routes.map(function (r) {
        var method = r.method.toLowerCase();
        return '<div class="ht-route"><details><summary class="ht-rsum">' +
            '<span class="ht-method ht-m-' + method + '">' + esc(ctx, r.method) + '</span>' +
            '<span class="ht-sumtext"><code class="ht-path">' + esc(ctx, r.path) + '</code><span class="ht-rtitle">' + esc(ctx, r.title) + '</span>' + (r.tag ? '<span class="ht-rtag">' + esc(ctx, r.tag) + '</span>' : '') + '</span>' +
            '<span class="ht-caret" aria-hidden="true"></span>' +
          '</summary>' +
          '<div class="ht-rbody"><dl>' +
            '<div><dt>Доступ</dt><dd>' + esc(ctx, r.access) + '</dd></div>' +
            '<div><dt>CSRF</dt><dd>' + esc(ctx, r.csrf) + '</dd></div>' +
            '<div><dt>Успех</dt><dd class="ht-mono">' + esc(ctx, r.success) + '</dd></div>' +
            '<div><dt>Ошибки</dt><dd class="ht-mono">' + esc(ctx, r.errors) + '</dd></div>' +
            '<div class="ht-wide"><dt>Примечание</dt><dd>' + esc(ctx, r.note || '—') + '</dd></div>' +
          '</dl></div></details>' +
          '<button type="button" class="ht-copy" data-action="copy" data-copy="' + esc(ctx, r.path) + '" aria-label="Скопировать ' + esc(ctx, r.path) + '">Копировать</button>' +
        '</div>';
      }).join('');

      return '<section class="ht-group" data-api-group="' + esc(ctx, g.id) + '">' +
        '<header class="ht-grouphead"><span class="ht-groupno">Модуль ' + pad2(gi + 1) + '</span><h2 class="ht-grouptitle">' + esc(ctx, g.label) + '</h2><span class="ht-groupcount">' + (g.id === 'pipeline' ? 'CQRS · HTTP пока нет' : g.routes.length + ' HTTP') + '</span><p class="ht-groupnote">' + esc(ctx, g.note) + '</p></header>' +
        '<div class="ht-routes">' + routes + '</div>' +
      '</section>';
    }).join('');

    return htTop('api') +
      '<main class="ht-api ht-pad">' +
        '<header class="ht-apihead">' +
          '<div><h1 class="ht-h2">Пульт измерений API</h1><p class="ht-lead">' + api.httpCount + ' HTTP-маршрута и один CQRS-сценарий ScanText. Показания — как есть: без придуманных каналов и лишних шкал.</p></div>' +
          '<div class="ht-readoutbox" aria-label="Состав API"><div><b>' + api.httpCount + '</b><span>HTTP-маршрутов</span></div><div><b>1</b><span>CQRS · ScanText</span></div></div>' +
        '</header>' +
        '<div class="ht-keys ht-apifilters" role="group" aria-label="Фильтр разделов API">' + filters.map(function (f) {
          return '<button type="button" class="ht-key" data-api-filter="' + esc(ctx, f.id) + '" aria-pressed="' + (f.id === 'all' ? 'true' : 'false') + '">' + esc(ctx, f.label) + ' <b>' + f.count + '</b></button>';
        }).join('') + '</div>' +
        '<div class="ht-groups">' + groups + '</div>' +
        '<p class="ht-api-note">Показаны только подключённые маршруты. Почтовые действия доступны при включённой доставке и публичном HTTPS-адресе, OpenAPI — только в окружении Development. <b>ScanText</b> — отдельный CQRS-сценарий: HTTP-входа у него пока нет, и он не входит в счёт ' + api.httpCount + ' HTTP-маршрутов.</p>' +
      '</main>' + htFoot();
  }

  var heat = {
    id: 'heat',
    group: 'impeccable',
    number: 'I5',
    name: 'Тепловой след',
    latin: 'HEAT',
    thesis: 'Личное светится. Пока его не остудить.',
    approach: 'Документ как термограмма: холодный читаемый текст и тёплые светящиеся зоны персональных данных. Приборная эстетика без неона — условная шкала температур, сканирующий луч и журнал измерений.',
    palette: ['#070A1C', '#FFF3DF', '#7FE9F5', '#FF8A4C'],
    fonts: 'Onest · JetBrains Mono',
    render: function (scenario, ctx) {
      if (scenario === 'login') {
        return htLogin(ctx);
      }

      if (scenario === 'scan') {
        return htScan(ctx);
      }

      if (scenario === 'sessions') {
        return htSessions(ctx);
      }

      if (scenario === 'api') {
        return htApi(ctx);
      }

      return htOverview(ctx);
    }
  };

  /* ---------------------------- Разметка «Стекла» ---------------------------- */

  function glBrandMark() {
    return '<svg class="gl-brandmark" viewBox="0 0 32 32" aria-hidden="true" focusable="false"><rect x="3" y="3" width="26" height="26" rx="9" fill="rgba(159,227,207,.5)" stroke="currentColor" stroke-opacity=".4"/><path d="M9.5 20 C 11.5 12.5, 17.5 9, 24 9.5" fill="none" stroke="#FFFFFF" stroke-width="2" stroke-linecap="round" opacity=".85"/><circle cx="20" cy="19" r="3.2" fill="currentColor"/></svg>';
  }

  function glTop(active) {
    return '<header class="gl-top gl-pad"><button type="button" class="gl-brand" data-go="overview" aria-label="Анонимайзер — обзор">' + glBrandMark() + '<span>Анонимайзер</span></button><nav class="gl-nav" aria-label="Сценарии">' + navTabs(active, 'gl-tab') + '</nav></header>';
  }

  function glFoot() {
    return '<footer class="gl-foot gl-pad"><span>Анонимайзер · концепт «Стекло» · демо-данные синтетические</span><span class="gl-footmono">self-hosted · обратимые маркеры</span></footer>';
  }

  function glDocText(ctx, withTags) {
    var byId = {};

    ctx.sample.findings.forEach(function (f) {
      byId[f.id] = f;
    });

    return mapMarks(ctx.sample.html, function (cat, fid, inner) {
      var f = byId[fid] || { label: cat, length: 0 };
      var tag = withTags ? '<span class="gl-frost-tag">' + esc(ctx, f.label) + ' · ' + f.length + '</span>' : '';
      return '<mark class="ent ent-' + cat + ' gl-pii" data-cat="' + cat + '" data-finding="' + fid + '"><span class="gl-secret">' + inner + '</span><span class="gl-frost" aria-hidden="true">' + tag + '</span></mark>';
    });
  }

  function glDeviceIcon(system) {
    if (system === 'iPhone') {
      return '<svg viewBox="0 0 24 24" aria-hidden="true" focusable="false"><rect x="7" y="3" width="10" height="18" rx="2.6" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M10.5 18 H13.5" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/></svg>';
    }

    if (system === 'macOS') {
      return '<svg viewBox="0 0 24 24" aria-hidden="true" focusable="false"><rect x="5" y="5" width="14" height="10" rx="1.6" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M3 18 H21 L19 15.5 H5 Z" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"/></svg>';
    }

    return '<svg viewBox="0 0 24 24" aria-hidden="true" focusable="false"><rect x="3.5" y="4.5" width="17" height="11.5" rx="1.8" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M9 19.5 H15 M12 16 V19.5" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/></svg>';
  }

  function glOverview(ctx) {
    var s = ctx.sample;

    return '<div class="gl-scene">' + glTop('overview') +
      '<main>' +
      '<section class="gl-hero gl-pad">' +
        '<div class="gl-hero-copy">' +
          '<h1 class="gl-h1">Прозрачно<br><span class="gl-h1-mark">для вас.</span><br>Непрозрачно<br><span class="gl-h1-chip">для лишних.</span></h1>' +
          '<p class="gl-deck">Анонимайзер находит персональные данные в документе. Вам показывает каждую находку, а в письмо к ИИ отправляет только обратимые маркеры: смысл остаётся, имена исчезают.</p>' +
          '<div class="gl-cta"><button type="button" class="gl-btn gl-btn-primary" data-go="scan">Проверить документ <span aria-hidden="true">→</span></button><button type="button" class="gl-btn gl-btn-ghost" data-go="login">Войти</button></div>' +
          '<ul class="gl-proof"><li>Документы остаются на вашем сервере</li><li>Решение принимает человек</li><li>Маркеры обратимы</li></ul>' +
        '</div>' +
        '<div class="gl-stage">' +
          '<span class="gl-lens gl-lens-a" aria-hidden="true"></span><span class="gl-lens gl-lens-b" aria-hidden="true"></span>' +
          '<article class="gl-doc">' +
            '<span class="gl-sheen" aria-hidden="true"></span>' +
            '<div class="gl-dochead"><div><h2 class="gl-doctitle">' + esc(ctx, s.title) + '</h2><p class="gl-docsub">синтетический документ · ' + s.text.length + ' UTF-16</p></div><span class="gl-chip">' + s.counts.total + ' находок</span></div>' +
            '<p class="gl-doc-text">' + glDocText(ctx, false) + '</p>' +
            '<div class="gl-docfoot"><span>Под матовым стеклом — персональные данные</span><span class="gl-mono">start + length</span></div>' +
          '</article>' +
          '<div class="gl-floats"><div class="gl-floatgl"><span class="gl-dot" aria-hidden="true"></span><span><b>Вам — видно</b><small>значения и координаты в реестре</small></span></div><div class="gl-floatgl"><span class="gl-dot gl-dot-amber" aria-hidden="true"></span><span><b>Наружу — матово</b><small>вместо имени уходит маркер</small></span></div></div>' +
        '</div>' +
      '</section>' +
      '<section class="gl-steps gl-pad" aria-label="Как работает Анонимайзер">' +
        '<div class="gl-step"><div class="gl-stephead"><span class="gl-stepno">01</span><h2 class="gl-steptitle">Находит</h2></div><p class="gl-steptext">Сканер помечает телефоны, почту и ИНН. У каждой находки — категория, начало и длина в тексте.</p></div>' +
        '<div class="gl-step"><div class="gl-stephead"><span class="gl-stepno">02</span><h2 class="gl-steptitle">Показывает вам</h2></div><p class="gl-steptext">Вы видите значение и контекст, подтверждаете или снимаете находку. Человек остаётся в цикле.</p></div>' +
        '<div class="gl-step"><div class="gl-stephead"><span class="gl-stepno">03</span><h2 class="gl-steptitle">Скрывает от лишних</h2></div><p class="gl-steptext">Вместо персональных данных в текст уходят обратимые маркеры. После ответа ИИ оригиналы возвращаются на место.</p></div>' +
      '</section>' +
      '<section class="gl-close gl-pad" aria-label="Главная мысль">' +
        '<h2 class="gl-closeh">Смотрите сквозь. <span>Лишнее — под стеклом.</span></h2>' +
        '<div class="gl-closeside"><p class="gl-closetext">Анонимайзер разворачивается в вашем контуре и не отправляет документы во внешние сервисы. Вы решаете, что показать ИИ, — остальное остаётся у вас.</p><button type="button" class="gl-btn gl-btn-light" data-go="scan">Проверить документ <span aria-hidden="true">→</span></button></div>' +
      '</section>' +
      '</main>' + glFoot() + '</div>';
  }

  function glLogin(ctx) {
    return '<div class="gl-scene gl-dark">' + glTop('login') +
      '<main class="gl-login gl-pad">' +
        '<div class="gl-login-copy">' +
          '<h1 class="gl-h1 gl-on-dark">Войдите<br>в <span class="gl-on-mint">свой контур.</span></h1>' +
          '<p class="gl-login-deck">Один аккаунт для вашего экземпляра Анонимайзера. Документы, находки и сессии остаются на вашем сервере, а этот браузер получает только сессионную cookie.</p>' +
          '<ul class="gl-trust">' +
            '<li>Пароль проверяет ваш сервер — не внешний сервис.</li>' +
            '<li>Форма защищена CSRF-токеном, сессия живёт в cookie.</li>' +
            '<li>Любой отказ входа выглядит одинаково: <span class="gl-mono">401 identity.invalid_credentials</span>. Существование почты не раскрывается.</li>' +
          '</ul>' +
        '</div>' +
        '<form class="gl-card gl-form" data-demo="login" novalidate>' +
          '<div class="gl-cardhead"><div><h2 class="gl-cardtitle">Вход в Анонимайзер</h2><p class="gl-cardsub">Демо-доступ по почте и паролю</p></div><span class="gl-chip">демо</span></div>' +
          '<label class="gl-field"><span class="gl-flabel">Почта</span><input class="gl-input" name="email" type="email" value="' + esc(ctx, ctx.demo.email) + '" autocomplete="off" spellcheck="false" inputmode="email"></label>' +
          '<label class="gl-field"><span class="gl-flabel">Пароль</span><input class="gl-input" name="password" type="password" value="' + esc(ctx, ctx.demo.password) + '" autocomplete="off"></label>' +
          '<button type="submit" class="gl-btn gl-btn-primary gl-submit">Войти <span aria-hidden="true">→</span></button>' +
          '<p class="gl-feedback" data-demo="login-feedback" role="status" aria-live="polite"></p>' +
          '<p class="gl-cardfoot"><b>Демо-доступ.</b> ' + esc(ctx, ctx.demo.email) + ' · ' + esc(ctx, ctx.demo.password) + '. Запрос никуда не отправляется.<br><b>Контракт.</b> POST /api/auth/login · CSRF · cookie сессии · ответ { id, email, role }.</p>' +
        '</form>' +
      '</main>' + glFoot() + '</div>';
  }

  function glScan(ctx) {
    var s = ctx.sample;
    var c = s.counts;
    var dots = { phone: 'gl-fdot-phone', email: 'gl-fdot-email', inn: 'gl-fdot-inn' };
    var rows = s.findings.map(function (f, i) {
      return '<li class="gl-frow" data-cat="' + f.cat + '"><span class="gl-fno">' + pad2(i + 1) + '</span><div><div class="gl-ftop"><span class="gl-fdot ' + dots[f.cat] + '" aria-hidden="true"></span><span class="gl-fcat">' + esc(ctx, f.label) + '</span></div><div class="gl-fval">' + esc(ctx, f.value) + '</div><div class="gl-fmeta"><span>start <b>' + f.start + '</b></span><span>length <b>' + f.length + '</b></span><span>enum <b>' + f.enumValue + '</b></span></div></div></li>';
    }).join('');

    return '<div class="gl-scene">' + glTop('scan') +
      '<main class="gl-work gl-pad" data-scan-root>' +
        '<header class="gl-workhead">' +
          '<div><h1 class="gl-h2">Лист под стеклом</h1><p class="gl-lead">Документ читается сквозь чистое стекло, а персональные данные закрыты матовыми плашками. Значения и координаты видны вам — в реестре справа.</p></div>' +
          '<div class="gl-stat" aria-label="Итог разбора"><span class="gl-statnum">' + pad2(c.total) + '</span><div><b>находок</b><small>3 категории · ' + s.text.length + ' UTF-16</small></div></div>' +
        '</header>' +
        '<div class="gl-worklay">' +
          '<section class="gl-desk">' +
            '<div class="gl-toolbar"><div class="gl-seg" role="group" aria-label="Фильтр находок по категории">' +
              '<button type="button" class="gl-segbtn" data-scan-filter="all" aria-pressed="true">Все <b>' + c.total + '</b></button>' +
              '<button type="button" class="gl-segbtn" data-scan-filter="phone" aria-pressed="false">Телефон <b>' + c.phone + '</b></button>' +
              '<button type="button" class="gl-segbtn" data-scan-filter="email" aria-pressed="false">Почта <b>' + c.email + '</b></button>' +
              '<button type="button" class="gl-segbtn" data-scan-filter="inn" aria-pressed="false">ИНН <b>' + c.inn + '</b></button>' +
            '</div></div>' +
            '<article class="gl-sheet" aria-label="Синтетический документ под матовыми плашками">' +
              '<div class="gl-dochead"><div><h2 class="gl-doctitle">' + esc(ctx, s.title) + '</h2><p class="gl-docsub">' + esc(ctx, s.subtitle) + '</p></div><span class="gl-sheet-badge">матовые плашки · ' + c.total + '</span></div>' +
              '<p class="gl-doc-text">' + glDocText(ctx, true) + '</p>' +
              '<span class="gl-sweep" aria-hidden="true"></span>' +
              '<div class="gl-docfoot"><span>На плашке — категория и длина. Значение скрыто под матовым стеклом.</span><span class="gl-mono">фильтр приглушает лишнее</span></div>' +
            '</article>' +
            '<p class="gl-honest">Документ синтетический. <span class="gl-mono">ScanText</span> — CQRS-сценарий: HTTP-маршрута пока нет, а замена маркерами и проверка остатков — следующие шаги продукта.</p>' +
          '</section>' +
          '<aside class="gl-panel" aria-label="Реестр находок">' +
            '<div class="gl-panelhead"><h2>Что видите вы</h2><span>' + c.total + ' находок · ' + s.text.length + ' UTF-16</span></div>' +
            '<ol>' + rows + '</ol>' +
            '<div class="gl-summary">' +
              '<p class="gl-sumline">Итого <b>' + c.total + '</b> находок в трёх категориях.</p>' +
              '<p class="gl-summeta">Телефон — ' + c.phone + ' · эл. почта — ' + c.email + ' · ИНН — ' + c.inn + '. Координаты start и length отсчитаны в единицах UTF-16.</p>' +
              '<p class="gl-next">Дальше по продукту: подтвердить находки и заменить их обратимыми маркерами — по одному на сущность. После ответа ИИ оригиналы возвращаются на место.</p>' +
              '<div class="gl-actions"><button type="button" class="gl-btn gl-btn-primary" data-action="scan">Проверить ещё раз</button><button type="button" class="gl-btn gl-btn-ghost" data-go="api">ScanText в API</button></div>' +
            '</div>' +
            '<p class="gl-note"><b>ScanText · CQRS-конвейер.</b> HTTP-маршрута пока нет: в справочнике API сценарий показан отдельно от ' + ctx.api.httpCount + ' HTTP-маршрутов.</p>' +
          '</aside>' +
        '</div>' +
      '</main>' + glFoot() + '</div>';
  }

  function glFacts(ctx, s) {
    var facts = [
      ['Создана', s.createdLabel],
      ['Активность', s.activityLabel],
      ['Истекает', s.expiresLabel],
      ['sessionId', '…' + s.id.slice(-6)]
    ];

    return '<dl class="gl-rowfacts">' + facts.map(function (item) {
      return '<div class="gl-fact"><dt>' + item[0] + '</dt><dd>' + (item[0] === 'sessionId' ? '<span class="gl-mono">' + esc(ctx, item[1]) + '</span>' : esc(ctx, item[1])) + '</dd></div>';
    }).join('') + '</dl>';
  }

  function glSessions(ctx) {
    var others = ctx.sessions.filter(function (s) { return !s.current; }).length;
    var rows = ctx.sessions.map(function (s) {
      var head = '<div class="gl-rowmain"><span class="gl-deviceicon" aria-hidden="true">' + glDeviceIcon(s.system) + '</span><div class="gl-rowwho"><h2 class="gl-rowname">' + esc(ctx, s.device) + '</h2><p class="gl-rowplace">' + esc(ctx, s.place) + ' · <span class="gl-mono">' + esc(ctx, s.ip) + '</span></p></div>' + (s.current ? '<span class="gl-pill">Текущая · этот браузер</span>' : '') + '</div>';

      if (s.current) {
        return '<article class="gl-row is-current">' + head + '<div class="gl-rowbottom">' + glFacts(ctx, s) + '</div></article>';
      }

      return '<article class="gl-row" data-session-row>' + head + '<div class="gl-rowbottom">' + glFacts(ctx, s) + '<button type="button" class="gl-btn gl-btn-line" data-action="revoke-session">Завершить</button></div></article>';
    }).join('');

    return '<div class="gl-scene">' + glTop('sessions') +
      '<main class="gl-sess gl-pad" data-sessions-root>' +
        '<header class="gl-sesshead">' +
          '<div><h1 class="gl-h2">Ваши входы</h1><p class="gl-lead">Каждое устройство — отдельная стеклянная строка. Текущая прозрачна для вас; остальные можно затемнить навсегда одним действием.</p></div>' +
          '<div class="gl-sessctl"><p class="gl-remain">Остальные сессии · <strong data-session-count>' + others + '</strong></p><button type="button" class="gl-btn gl-btn-primary" data-action="revoke-others">Завершить остальные</button></div>' +
        '</header>' +
        '<p class="gl-feedback gl-sessfb" data-demo="sessions-feedback" role="status" aria-live="polite"></p>' +
        '<div class="gl-rows">' + rows + '</div>' +
        '<p class="gl-sessnote">Завершение других сессий сохраняет текущую: её cookie остаётся в этом браузере. Сервер сразу перестаёт принимать отозванные сессии. Текущую сессию завершают выходом из аккаунта.</p>' +
      '</main>' + glFoot() + '</div>';
  }

  function glApi(ctx) {
    var api = ctx.api;
    var filters = [{ id: 'all', label: 'Все', count: api.routes.length }].concat(api.groups.map(function (g) {
      return { id: g.id, label: GROUP_SHORT[g.id] || g.label, count: g.routes.length };
    }));

    var groups = api.groups.map(function (g) {
      var routes = g.routes.map(function (r) {
        var method = r.method.toLowerCase();
        return '<div class="gl-route"><details><summary class="gl-rsum">' +
            '<span class="gl-method gl-m-' + method + '">' + esc(ctx, r.method) + '</span>' +
            '<span class="gl-sumtext"><code class="gl-path">' + esc(ctx, r.path) + '</code><span class="gl-rtitle">' + esc(ctx, r.title) + '</span>' + (r.tag ? '<span class="gl-rtag">' + esc(ctx, r.tag) + '</span>' : '') + '</span>' +
            '<span class="gl-caret" aria-hidden="true"></span>' +
          '</summary>' +
          '<div class="gl-rbody"><dl>' +
            '<div><dt>Доступ</dt><dd>' + esc(ctx, r.access) + '</dd></div>' +
            '<div><dt>CSRF</dt><dd>' + esc(ctx, r.csrf) + '</dd></div>' +
            '<div><dt>Успех</dt><dd class="gl-mono">' + esc(ctx, r.success) + '</dd></div>' +
            '<div><dt>Ошибки</dt><dd class="gl-mono">' + esc(ctx, r.errors) + '</dd></div>' +
            '<div class="gl-wide"><dt>Примечание</dt><dd>' + esc(ctx, r.note || '—') + '</dd></div>' +
          '</dl></div></details>' +
          '<button type="button" class="gl-copy" data-action="copy" data-copy="' + esc(ctx, r.path) + '" aria-label="Скопировать ' + esc(ctx, r.path) + '">Копировать</button>' +
        '</div>';
      }).join('');

      return '<section class="gl-group" data-api-group="' + esc(ctx, g.id) + '">' +
        '<header class="gl-grouphead"><h2 class="gl-grouptitle">' + esc(ctx, g.label) + '</h2><span class="gl-groupcount">' + (g.id === 'pipeline' ? 'CQRS · HTTP пока нет' : g.routes.length + ' HTTP') + '</span><p class="gl-groupnote">' + esc(ctx, g.note) + '</p></header>' +
        '<div class="gl-routes">' + routes + '</div>' +
      '</section>';
    }).join('');

    return '<div class="gl-scene gl-dark">' + glTop('api') +
      '<main class="gl-api gl-pad">' +
        '<header class="gl-apihead">' +
          '<div><h1 class="gl-h1s">API без тумана</h1><p class="gl-lead">' + api.httpCount + ' HTTP-маршрута и один CQRS-сценарий ScanText. Только то, что подключено: почтовые действия — при включённой доставке, OpenAPI — в Development.</p></div>' +
          '<div class="gl-metrics"><div class="gl-metric"><b>' + api.httpCount + '</b><span>HTTP-маршрутов</span></div><div class="gl-metric"><b>1</b><span>CQRS · ScanText</span></div></div>' +
        '</header>' +
        '<div class="gl-seg gl-seg-dark" role="group" aria-label="Фильтр разделов API">' + filters.map(function (f) {
          return '<button type="button" class="gl-segbtn" data-api-filter="' + esc(ctx, f.id) + '" aria-pressed="' + (f.id === 'all' ? 'true' : 'false') + '">' + esc(ctx, f.label) + ' <b>' + f.count + '</b></button>';
        }).join('') + '</div>' +
        '<div class="gl-groups">' + groups + '</div>' +
        '<p class="gl-api-note">Показаны только подключённые маршруты. Почтовые действия доступны при включённой доставке и публичном HTTPS-адресе, OpenAPI — только в окружении Development. <span class="gl-mono">ScanText</span> — отдельный CQRS-сценарий: HTTP-входа у него пока нет, и он не входит в счёт ' + api.httpCount + ' HTTP-маршрутов.</p>' +
      '</main>' + glFoot() + '</div>';
  }

  var glass = {
    id: 'glass',
    group: 'impeccable',
    number: 'I2',
    name: 'Стекло',
    latin: 'GLASS',
    thesis: 'Прозрачно для вас. Непрозрачно для лишних.',
    approach: 'Избирательная прозрачность как рабочий инструмент: документ читается, а персональные данные накрывает настоящее матовое стекло с blur. Свет, преломление и слои отделяют «видно вам» от «видно наружу».',
    palette: ['#DCEBED', '#06262C', '#9FE3CF', '#F2A93B'],
    fonts: 'Onest · JetBrains Mono',
    render: function (scenario, ctx) {
      if (scenario === 'login') {
        return glLogin(ctx);
      }

      if (scenario === 'scan') {
        return glScan(ctx);
      }

      if (scenario === 'sessions') {
        return glSessions(ctx);
      }

      if (scenario === 'api') {
        return glApi(ctx);
      }

      return glOverview(ctx);
    }
  };

  /* ---------------------------- Разметка «Нити» ---------------------------- */

  function thMark() {
    return '<svg class="th-brandmark" viewBox="0 0 32 32" aria-hidden="true" focusable="false"><path d="M5 26 C 11 25 14 19 12 13 C 10 8 15 4 21 5" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"/><path d="M14 27 L25 7" fill="none" stroke="#1E1C19" stroke-width="2.4" stroke-linecap="round"/><ellipse cx="23.4" cy="9.6" rx="1.2" ry="2.1" transform="rotate(32 23.4 9.6)" fill="#EEE6D6" stroke="#1E1C19" stroke-width="1"/></svg>';
  }

  function thSpine() {
    return '<svg class="th-spine" viewBox="0 0 44 600" preserveAspectRatio="none" aria-hidden="true" focusable="false"><path d="M22 -8 C 6 40, 38 86, 22 138 C 6 190, 40 236, 22 292 C 6 348, 38 392, 22 446 C 10 492, 34 540, 22 612" pathLength="1"/></svg>';
  }

  function thTop(active) {
    return '<header class="th-top th-wrap">' +
      '<button type="button" class="th-brand" data-go="overview" aria-label="Анонимайзер — обзор">' + thMark() + '<span>Анонимайзер</span></button>' +
      '<nav class="th-nav" aria-label="Сценарии">' + navTabs(active, 'th-tab') + '</nav>' +
      '</header>';
  }

  function thFoot() {
    return '<footer class="th-foot th-wrap"><span>Анонимайзер · концепт «Нить» · демо-данные синтетические</span><span class="th-mono">self-hosted · человек в цикле · обратимые маркеры</span></footer>';
  }

  function thDocText(ctx, numbered) {
    if (!numbered) {
      return ctx.sample.html;
    }

    var index = 0;

    return mapMarks(ctx.sample.html, function (cat, fid, inner) {
      index += 1;
      return '<mark class="ent ent-' + cat + '" data-cat="' + cat + '" data-finding="' + fid + '">' + inner + '<span class="th-tag">' + pad2(index) + '</span></mark>';
    });
  }

  function thOverview(ctx) {
    var s = ctx.sample;
    var rows = s.findings.map(function (f, i) {
      return '<li class="th-regrow" data-cat="' + f.cat + '"><span class="th-regno">' + pad2(i + 1) + '</span><div><div class="th-regval">' + esc(ctx, f.value) + '</div><div class="th-regmeta">' + esc(ctx, f.label) + ' · start <b>' + f.start + '</b> · length <b>' + f.length + '</b></div></div></li>';
    }).join('');

    return thTop('overview') +
      '<main>' +
      '<section class="th-hero th-wrap">' +
        '<div class="th-hero-copy">' +
          '<h1 class="th-h1"><span class="th-h1-line">Одна</span><span class="th-h1-line">сущность.</span><span class="th-h1-line th-h1-red"><span>Одна нить.</span><svg class="th-needle" viewBox="0 0 64 24" aria-hidden="true" focusable="false"><path d="M2 15 C 14 5 22 22 34 13 C 40 9 44 10 48 12" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"/><path d="M36 20 L60 5" fill="none" stroke="currentColor" stroke-width="2.6" stroke-linecap="round"/></svg></span></h1>' +
          '<p class="th-subline">Ни одного лишнего имени.</p>' +
          '<p class="th-deck">Анонимайзер находит персональные данные в документе, даёт проверить каждую находку и заменяет их обратимыми маркерами. В ИИ уходит текст без имён — оригинал остаётся в вашем контуре.</p>' +
          '<div class="th-cta"><button type="button" class="th-btn th-btn-primary" data-go="scan">Проверить текст <span aria-hidden="true">→</span></button><button type="button" class="th-btn th-btn-ghost" data-go="login">Войти в контур</button></div>' +
          '<p class="th-stitchnote">Демо-документ синтетический. <span class="th-mono">ScanText</span> уже работает в CQRS-конвейере; HTTP-маршрута у него пока нет.</p>' +
        '</div>' +
        '<div class="th-plate">' + thSpine() +
          '<article class="th-sheet">' +
            '<div class="th-sheet-head"><span class="th-sheet-kind">' + esc(ctx, s.title) + '</span><span class="th-sheet-no">демо · синтетика</span></div>' +
            '<p class="th-doc-text">' + thDocText(ctx, false) + '</p>' +
            '<div class="th-sheet-foot"><span>Синтетический документ · ' + s.text.length + ' UTF-16</span><span>' + s.counts.total + ' находок</span></div>' +
          '</article>' +
          '<div class="th-reg"><div class="th-reghead"><h2>Реестр стежков</h2><span>' + s.counts.total + ' находок · 3 категории</span></div><ol>' + rows + '</ol></div>' +
        '</div>' +
      '</section>' +
      '<section class="th-principles th-wrap" aria-label="Как работает Анонимайзер">' +
        '<div class="th-pr"><div class="th-prhead"><span class="th-prnum">01</span><h2 class="th-prtitle">Найти</h2></div><p class="th-prtext">Сканер помечает телефоны, почту и ИНН. У каждой находки — категория и точные координаты в тексте.</p></div>' +
        '<div class="th-pr"><div class="th-prhead"><span class="th-prnum">02</span><h2 class="th-prtitle">Сверить</h2></div><p class="th-prtext">Последнее слово за человеком: находку можно подтвердить или снять. Автоматика предлагает — вы решаете.</p></div>' +
        '<div class="th-pr"><div class="th-prhead"><span class="th-prnum">03</span><h2 class="th-prtitle">Заменить и вернуть</h2></div><p class="th-prtext">Одна сущность получает один обратимый маркер. После ответа ИИ оригиналы возвращаются на свои места.</p></div>' +
      '</section>' +
      '<section class="th-close th-wrap">' +
        '<h2 class="th-closeh">Документ остаётся <em>у вас.</em></h2>' +
        '<div class="th-closeside"><p class="th-closetext">Анонимайзер разворачивается на вашем сервере. Наружу уходит только обезличенный текст — с маркерами вместо имён, телефонов и реквизитов.</p><div class="th-cta th-cta-tight"><button type="button" class="th-btn th-btn-primary" data-go="scan">Проверить текст <span aria-hidden="true">→</span></button><button type="button" class="th-btn th-btn-ghost" data-go="api">Схема API</button></div></div>' +
      '</section>' +
      '</main>' + thFoot();
  }

  function thLogin(ctx) {
    return thTop('login') +
      '<main class="th-login th-wrap">' +
        '<div class="th-login-copy">' +
          '<h1 class="th-h2">Вход<br><em>в контур.</em></h1>' +
          '<p class="th-lead">Контур — это ваш сервер. Вход открывает рабочее место в этом браузере: документы, находки и сессии остаются внутри, а наружу уходит только то, что вы решите отправить.</p>' +
          '<figure class="th-contour">' +
            '<svg viewBox="0 0 460 230" aria-hidden="true" focusable="false"><path class="th-coutline" d="M60 30 H400 V176 H270"/><path class="th-coutline" d="M190 176 H60 V30"/><path class="th-cthread" d="M372 226 C 336 204, 300 206, 276 186 C 254 168, 228 174, 226 158 C 224 144, 246 140, 252 154 C 256 164, 246 172, 236 168" pathLength="1"/><path class="th-cneedle" d="M372 226 L398 240"/></svg>' +
            '<figcaption>Сессия — стежок между вашим браузером и сервером. Остальные стежки видны и отзываются в разделе «Сессии».</figcaption>' +
          '</figure>' +
          '<ul class="th-trust">' +
            '<li>Пароль проверяет ваш экземпляр Анонимайзера — не внешний сервис.</li>' +
            '<li>После входа браузер получает cookie сессии; токен не попадает в адресную строку.</li>' +
            '<li>При отказе вход отвечает одинаково: <span class="th-mono">401 identity.invalid_credentials</span>. Существует ли почта, не раскрывается.</li>' +
          '</ul>' +
        '</div>' +
        '<form class="th-pass th-passform" data-demo="login" novalidate>' +
          '<div class="th-pass-head"><div><h2 class="th-pass-title">Пропуск в контур</h2><p class="th-pass-sub">Демо-вход по почте и паролю</p></div><span class="th-stamp" aria-hidden="true">ДЕМО</span></div>' +
          '<label class="th-field"><span class="th-flabel">Почта</span><input class="th-input" name="email" type="email" value="' + esc(ctx, ctx.demo.email) + '" autocomplete="off" spellcheck="false" inputmode="email"></label>' +
          '<label class="th-field"><span class="th-flabel">Пароль</span><input class="th-input" name="password" type="password" value="' + esc(ctx, ctx.demo.password) + '" autocomplete="off"></label>' +
          '<button type="submit" class="th-btn th-btn-primary th-pass-submit">Войти в контур <span aria-hidden="true">→</span></button>' +
          '<p class="th-feedback" data-demo="login-feedback" role="status" aria-live="polite"></p>' +
          '<div class="th-perf" aria-hidden="true"></div>' +
          '<p class="th-demo"><b>Демо-доступ.</b> Поля уже заполнены: ' + esc(ctx, ctx.demo.email) + ' · ' + esc(ctx, ctx.demo.password) + '. Запрос никуда не отправляется.<br><b>Контракт.</b> POST /api/auth/login · CSRF · cookie сессии · ответ { id, email, role }.</p>' +
        '</form>' +
      '</main>' + thFoot();
  }

  function thScan(ctx) {
    var s = ctx.sample;
    var c = s.counts;
    var rows = s.findings.map(function (f, i) {
      return '<li class="th-frow" data-cat="' + f.cat + '"><span class="th-fno">' + pad2(i + 1) + '</span><div><div class="th-fcat">' + esc(ctx, f.label) + '</div><div class="th-fval">' + esc(ctx, f.value) + '</div><div class="th-fmeta"><span>start <b>' + f.start + '</b></span><span>length <b>' + f.length + '</b></span><span>enum <b>' + f.enumValue + '</b></span></div></div></li>';
    }).join('');

    return thTop('scan') +
      '<main class="th-scan th-wrap" data-scan-root>' +
        '<header class="th-scanhead">' +
          '<div><h1 class="th-h2">Проверка текста</h1><p class="th-lead">Каждая находка — стежок с координатами. Сверьте реестр и решите, что уходит дальше.</p></div>' +
          '<div class="th-scanmeta"><b>ScanText · CQRS-конвейер</b><span>HTTP-маршрута пока нет · демо-текст синтетический</span></div>' +
        '</header>' +
        '<div class="th-scanlay">' +
          '<div class="th-docplate th-plate">' + thSpine() +
            '<div class="th-docbar"><div class="th-filters" role="group" aria-label="Фильтр находок по категории">' +
              '<button type="button" class="th-chip" data-scan-filter="all" aria-pressed="true">Все <b>' + c.total + '</b></button>' +
              '<button type="button" class="th-chip" data-scan-filter="phone" aria-pressed="false">Телефон <b>' + c.phone + '</b></button>' +
              '<button type="button" class="th-chip" data-scan-filter="email" aria-pressed="false">Почта <b>' + c.email + '</b></button>' +
              '<button type="button" class="th-chip" data-scan-filter="inn" aria-pressed="false">ИНН <b>' + c.inn + '</b></button>' +
            '</div></div>' +
            '<article class="th-sheet th-sheet-scan" aria-label="Синтетический документ с разметкой">' +
              '<div class="th-sheet-head"><span class="th-sheet-kind">' + esc(ctx, s.title) + '</span><span class="th-sheet-no">демо · синтетика</span></div>' +
              '<p class="th-doc-text">' + thDocText(ctx, true) + '</p>' +
              '<span class="th-scanline" aria-hidden="true"></span>' +
              '<div class="th-sheet-foot"><span>Синтетический документ · ' + s.text.length + ' UTF-16</span><span>start — смещение от начала текста</span></div>' +
            '</article>' +
            '<p class="th-honest">Документ и находки — демонстрационные. Сейчас у <span class="th-mono">ScanText</span> есть только CQRS-конвейер; HTTP-маршрут появится позже и не выдан за готовый.</p>' +
          '</div>' +
          '<aside class="th-register-panel" aria-label="Реестр находок">' +
            '<div class="th-reghead"><h2>Реестр стежков</h2><span>' + c.total + ' находок · ' + s.text.length + ' UTF-16</span></div>' +
            '<ol class="th-reglist">' + rows + '</ol>' +
            '<div class="th-summary">' +
              '<p class="th-summary-line">Итого: <b>' + c.total + '</b> находок в трёх категориях.</p>' +
              '<p class="th-summeta">Телефон — ' + c.phone + ' · эл. почта — ' + c.email + ' · ИНН — ' + c.inn + '. Пересечений нет, координаты отсчитаны в единицах UTF-16.</p>' +
              '<p class="th-next">Дальше по продукту: подтвердить находки и заменить их маркерами. Одна сущность получает один маркер — и возвращается на место после ответа ИИ.</p>' +
              '<div class="th-actions"><button type="button" class="th-btn th-btn-primary" data-action="scan">Проверить ещё раз</button><button type="button" class="th-btn th-btn-ghost" data-go="api">Контракт ScanText</button></div>' +
            '</div>' +
            '<p class="th-note"><b>ScanText · CQRS-конвейер.</b> HTTP-маршрута пока нет: в справочнике API сценарий показан отдельно от 24 HTTP-маршрутов.</p>' +
          '</aside>' +
        '</div>' +
      '</main>' + thFoot();
  }

  function thFacts(ctx, s) {
    var facts = [
      ['Создана', s.createdLabel],
      ['Активность', s.activityLabel],
      ['Истекает', s.expiresLabel],
      ['sessionId', '…' + s.id.slice(-6)]
    ];

    return '<dl class="th-nodefacts">' + facts.map(function (item) {
      return '<div class="th-fact"><dt>' + item[0] + '</dt><dd>' + (item[0] === 'sessionId' ? '<span class="th-mono">' + esc(ctx, item[1]) + '</span>' : esc(ctx, item[1])) + '</dd></div>';
    }).join('') + '</dl>';
  }

  function thSessions(ctx) {
    var others = ctx.sessions.filter(function (s) { return !s.current; }).length;
    var nodes = ctx.sessions.map(function (s, i) {
      var head = '<div class="th-nodehead"><div><h2 class="th-devicename">' + esc(ctx, s.device) + '</h2><p class="th-nodeplace">' + esc(ctx, s.place) + ' · <span class="th-mono">' + esc(ctx, s.ip) + '</span></p></div>' + (s.current ? '<span class="th-badge th-badge-current">Текущая сессия · этот браузер</span>' : '') + '</div>';

      if (s.current) {
        return '<article class="th-node is-current">' + '<span class="th-knot" aria-hidden="true"></span>' + head + thFacts(ctx, s) + '</article>';
      }

      return '<article class="th-node" data-session-row><span class="th-knot" aria-hidden="true"></span>' + head + '<div class="th-nodebottom">' + thFacts(ctx, s) + '<button type="button" class="th-btn th-btn-line" data-action="revoke-session">Завершить</button></div></article>';
    }).join('');

    return thTop('sessions') +
      '<main class="th-sesspage th-wrap" data-sessions-root>' +
        '<header class="th-pagehead">' +
          '<div><h1 class="th-h2">Узлы на нити</h1><p class="th-lead">Каждый вход — узел. Текущий держит этот браузер; остальные можно оборвать, не выходя из аккаунта.</p></div>' +
          '<div class="th-sesscta"><p class="th-remaining">Осталось оборвать: <strong data-session-count>' + others + '</strong></p><button type="button" class="th-btn th-btn-primary" data-action="revoke-others">Завершить остальные</button></div>' +
        '</header>' +
        '<p class="th-feedback th-sessfb" data-demo="sessions-feedback" role="status" aria-live="polite"></p>' +
        '<div class="th-nodes">' + nodes + '</div>' +
        '<p class="th-sessnote">Завершение других сессий сохраняет текущую: её cookie остаётся в этом браузере. Сервер сразу перестаёт принимать отозванные сессии. Текущую сессию завершают выходом из аккаунта.</p>' +
      '</main>' + thFoot();
  }

  function thApi(ctx) {
    var api = ctx.api;
    var filters = [{ id: 'all', label: GROUP_SHORT.all, count: api.routes.length }].concat(api.groups.map(function (g) {
      return { id: g.id, label: GROUP_SHORT[g.id] || g.label, count: g.routes.length };
    }));

    var legend = [
      ['get', 'GET', 'чтение'],
      ['post', 'POST', 'действие'],
      ['delete', 'DELETE', 'отзыв'],
      ['html', 'HTML', 'страница'],
      ['cqrs', 'CQRS', 'конвейер']
    ].map(function (item) {
      return '<span class="th-legitem th-m-' + item[0] + '"><span class="th-stitch th-stitch-' + item[0] + '" aria-hidden="true"></span>' + item[1] + ' <small>' + item[2] + '</small></span>';
    }).join('');

    var groups = api.groups.map(function (g) {
      var routes = g.routes.map(function (r) {
        var method = r.method.toLowerCase();
        return '<div class="th-route th-m-' + method + '">' +
          '<details><summary class="th-rsum">' +
            '<span class="th-stitch th-stitch-' + method + '" aria-hidden="true"></span>' +
            '<span class="th-method">' + esc(ctx, r.method) + '</span>' +
            '<span class="th-sumtext"><code class="th-path">' + esc(ctx, r.path) + '</code><span class="th-rtitle">' + esc(ctx, r.title) + '</span>' + (r.tag ? '<span class="th-rtag">' + esc(ctx, r.tag) + '</span>' : '') + '</span>' +
            '<span class="th-caret" aria-hidden="true"></span>' +
          '</summary>' +
          '<div class="th-rbody"><dl>' +
            '<div><dt>Доступ</dt><dd>' + esc(ctx, r.access) + '</dd></div>' +
            '<div><dt>CSRF</dt><dd>' + esc(ctx, r.csrf) + '</dd></div>' +
            '<div><dt>Успех</dt><dd class="th-mono">' + esc(ctx, r.success) + '</dd></div>' +
            '<div><dt>Ошибки</dt><dd class="th-mono">' + esc(ctx, r.errors) + '</dd></div>' +
            '<div class="th-wide"><dt>Примечание</dt><dd>' + esc(ctx, r.note || '—') + '</dd></div>' +
          '</dl></div></details>' +
          '<button type="button" class="th-copy" data-action="copy" data-copy="' + esc(ctx, r.path) + '" aria-label="Скопировать ' + esc(ctx, r.path) + '">Копировать</button>' +
        '</div>';
      }).join('');

      return '<section class="th-group" data-api-group="' + esc(ctx, g.id) + '">' +
        '<header class="th-grouphead"><h2 class="th-grouptitle">' + esc(ctx, g.label) + '</h2><span class="th-groupcount">' + (g.id === 'pipeline' ? 'CQRS · HTTP пока нет' : g.routes.length + ' HTTP') + '</span><p class="th-groupnote">' + esc(ctx, g.note) + '</p></header>' +
        '<div class="th-routes">' + routes + '</div>' +
      '</section>';
    }).join('');

    return thTop('api') +
      '<main class="th-apipage th-wrap">' +
        '<header class="th-apihead">' +
          '<div><h1 class="th-h2">Схема стежков</h1><p class="th-lead">API Анонимайзера в вышитой схеме: метод — стежок, путь — нить. ' + api.httpCount + ' HTTP-маршрута и один сценарий ScanText, у которого пока нет HTTP-входа.</p></div>' +
          '<div class="th-legend" aria-label="Условные обозначения методов">' + legend + '</div>' +
        '</header>' +
        '<div class="th-filters th-apifilters" role="group" aria-label="Фильтр разделов API">' + filters.map(function (f) {
          return '<button type="button" class="th-chip" data-api-filter="' + esc(ctx, f.id) + '" aria-pressed="' + (f.id === 'all' ? 'true' : 'false') + '">' + esc(ctx, f.label) + ' <b>' + f.count + '</b></button>';
        }).join('') + '</div>' +
        '<div class="th-apilist">' + thSpine() + groups + '</div>' +
        '<p class="th-api-note">Показаны только подключённые маршруты. Почтовые действия доступны при включённой доставке и публичном HTTPS-адресе, OpenAPI — только в окружении Development. <span class="th-mono">ScanText</span> — отдельный CQRS-сценарий: HTTP-входа у него пока нет, и он не входит в счёт ' + api.httpCount + ' HTTP-маршрутов.</p>' +
      '</main>' + thFoot();
  }

  var thread = {
    id: 'thread',
    group: 'impeccable',
    number: 'I1',
    name: 'Нить',
    latin: 'THREAD',
    thesis: 'Одна сущность. Одна нить. Ни одного лишнего имени.',
    approach: 'Редакционная работа с льном и стежком: Literata набирает крупную мысль, красная нить проходит через документ и связывает находки с реестром, а интерфейс остаётся точным и спокойным.',
    palette: ['#EEE6D6', '#1E1C19', '#B3261E', '#203B63'],
    fonts: 'Literata · Onest · JetBrains Mono',
    render: function (scenario, ctx) {
      if (scenario === 'login') {
        return thLogin(ctx);
      }

      if (scenario === 'scan') {
        return thScan(ctx);
      }

      if (scenario === 'sessions') {
        return thSessions(ctx);
      }

      if (scenario === 'api') {
        return thApi(ctx);
      }

      return thOverview(ctx);
    }
  };

  var concepts = [thread, glass, noise, drawing, heat];

  window.AnonymizerPacks.push({
    group: 'impeccable',
    skill: 'impeccable',
    label: 'Impeccable · характер и ремесло',
    css: [CSS_THREAD, CSS_GLASS, CSS_NOISE, CSS_DRAWING, CSS_HEAT].join('\n'),
    concepts: concepts
  });
})();
