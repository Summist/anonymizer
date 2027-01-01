/*
 * Пакет продуктовых концепций «Анонимайзера» по методологии UI/UX Pro Max.
 * U1 CONTROL · U2 CLEAN COPY · U3 ATLAS · U4 CLEAR · U5 CLOSE-UP.
 * Все данные синтетические; рендер — чистая функция от сценария и ctx.
 */
(function () {
  'use strict';

  window.AnonymizerPacks = window.AnonymizerPacks || [];

  /* ============================================================
   * Общие помощники рендера
   * ============================================================ */

  function pad2(value) {
    return value < 10 ? '0' + value : String(value);
  }

  function plural(count, one, few, many) {
    var n10 = count % 10;
    var n100 = count % 100;

    if (n10 === 1 && n100 !== 11) {
      return one;
    }

    if (n10 >= 2 && n10 <= 4 && (n100 < 12 || n100 > 14)) {
      return few;
    }

    return many;
  }

  // Строки образца с абсолютными смещениями: нужны для линеек, мини-карт и сносок.
  function lineRows(ctx) {
    var sample = ctx.sample;
    var numbered = sample.numberedLines;
    var plainLines = String(sample.text || '').split('\n');
    var count = numbered && numbered.length ? numbered.length : plainLines.length;
    var offset = 0;
    var rows = [];

    for (var i = 0; i < count; i += 1) {
      var item = numbered && numbered[i] ? numbered[i] : null;
      var plain = item && typeof item.plain === 'string' ? item.plain : (plainLines[i] || '');
      var html = item && item.html ? item.html : (sample.lines && sample.lines[i]) || ctx.esc(plain);
      var row = {
        number: item && item.number ? item.number : pad2(i + 1),
        plain: plain,
        html: html,
        start: offset,
        end: offset + plain.length
      };

      rows.push(row);
      offset = row.end + 1;
    }

    return rows;
  }

  function findingLines(ctx) {
    var rows = lineRows(ctx);

    return ctx.sample.findings.map(function (finding) {
      var lineIndex = 0;

      for (var i = 0; i < rows.length; i += 1) {
        if (finding.start >= rows[i].start && finding.start <= rows[i].end) {
          lineIndex = i;
          break;
        }
      }

      return {
        finding: finding,
        lineIndex: lineIndex,
        lineNumber: rows[lineIndex] ? rows[lineIndex].number : pad2(1),
        inLineOffset: rows[lineIndex] ? finding.start - rows[lineIndex].start : finding.start
      };
    });
  }

  function methodKey(method) {
    return String(method || '').toLowerCase();
  }

  function apiShortLabel(id) {
    var labels = {
      auth: 'Вход',
      users: 'Пользователи',
      sessions: 'Сессии',
      email: 'Почта',
      health: 'Диагностика',
      pipeline: 'ScanText'
    };

    return labels[id] || id;
  }

  function routeUnit(count) {
    return plural(count, 'маршрут', 'маршрута', 'маршрутов');
  }

  function totalTextLength(ctx) {
    return String(ctx.sample.text || '').length;
  }

  function categoryOrder() {
    return ['phone', 'email', 'inn'];
  }

  function categoryPlural(cat, count) {
    if (cat === 'phone') {
      return plural(count, 'телефон', 'телефона', 'телефонов');
    }

    if (cat === 'email') {
      return plural(count, 'адрес почты', 'адреса почты', 'адресов почты');
    }

    return plural(count, 'ИНН', 'ИНН', 'ИНН');
  }

  function demoCounts(ctx) {
    return ctx.sample.counts || { phone: 0, email: 0, inn: 0, total: ctx.sample.findings.length };
  }

  function sessionCount(ctx) {
    return ctx.sessions.filter(function (session) {
      return !session.current;
    }).length;
  }

  function currentSession(ctx) {
    return ctx.sessions.filter(function (session) {
      return session.current;
    })[0] || ctx.sessions[0];
  }

  function otherSessions(ctx) {
    return ctx.sessions.filter(function (session) {
      return !session.current;
    });
  }

  /* ============================================================
   * U1 · CONTROL · «Диспетчерская»
   * ============================================================ */

  var CSS_CONTROL = `
.c-control {
  --cf-bg: #e7eded;
  --cf-bg-2: #dde6e6;
  --cf-panel: #f7f9f9;
  --cf-white: #ffffff;
  --cf-ink: #101a1c;
  --cf-ink-2: #314447;
  --cf-muted: #4a5e62;
  --cf-line: #c1cfcf;
  --cf-line-2: #dbe4e4;
  --cf-teal: #0a5f58;
  --cf-teal-h: #084b45;
  --cf-teal-t: #d3e8e3;
  --cf-teal-ink: #063f3a;
  --cf-amber: #f0a11a;
  --cf-amber-d: #7a4c00;
  --cf-amber-t: #fbe9c4;
  --cf-amber-ink: #5c3a00;
  --cf-rail: #111b1d;
  --cf-rail-2: #1d2b2d;
  --cf-rail-line: rgba(206, 226, 224, 0.16);
  --cf-rail-text: #c5d6d5;
  --cf-rust: #8a3a12;
  --cf-mono: 'JetBrains Mono Variable', monospace;
  font-family: 'Onest Variable', sans-serif;
  font-size: 15px;
  line-height: 1.5;
  color: var(--cf-ink);
  background: var(--cf-bg);
  -webkit-font-smoothing: antialiased;
  text-rendering: optimizeLegibility;
}
.c-control .control-root {
  display: grid;
  grid-template-columns: 86px minmax(0, 1fr);
  align-items: stretch;
  min-height: 100%;
  background: var(--cf-bg);
  color: var(--cf-ink);
}
.c-control button { font-family: inherit; cursor: pointer; }
.c-control button:focus-visible,
.c-control input:focus-visible {
  outline: 3px solid var(--cf-amber-d);
  outline-offset: 2px;
}
.c-control .cf-rail :focus-visible,
.c-control .cf-dark :focus-visible {
  outline-color: var(--cf-amber);
}

/* Рельс навигации */
.c-control .cf-rail {
  display: flex;
  flex-direction: column;
  align-items: stretch;
  gap: 10px;
  padding: 14px 8px 16px;
  background: var(--cf-rail);
  color: var(--cf-rail-text);
}
.c-control .cf-brand {
  display: flex;
  justify-content: center;
  padding: 4px 0 14px;
  border-bottom: 1px solid var(--cf-rail-line);
}
.c-control .cf-brand-mark {
  display: grid;
  place-items: center;
  width: 42px;
  height: 42px;
  border-radius: 9px;
  background: var(--cf-amber);
  color: #11191a;
}
.c-control .cf-brand-mark svg { width: 26px; height: 26px; }
.c-control .cf-nav { display: flex; flex-direction: column; gap: 4px; }
.c-control .cf-navbtn {
  position: relative;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 5px;
  min-height: 62px;
  padding: 9px 2px;
  border-radius: 8px;
  color: var(--cf-rail-text);
  font-size: 12px;
  font-weight: 500;
  line-height: 1.2;
  letter-spacing: 0.01em;
  transition: background-color 0.16s ease, color 0.16s ease;
}
.c-control .cf-navbtn svg { width: 22px; height: 22px; }
.c-control .cf-navbtn:hover { background: rgba(255, 255, 255, 0.07); color: #ffffff; }
.c-control .cf-navbtn[aria-current="page"] { background: var(--cf-rail-2); color: #ffffff; }
.c-control .cf-navbtn[aria-current="page"]::before {
  content: "";
  position: absolute;
  left: -8px;
  top: 13px;
  bottom: 13px;
  width: 3px;
  border-radius: 0 3px 3px 0;
  background: var(--cf-amber);
}
.c-control .cf-rail-foot {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 7px;
  margin-top: auto;
  padding-top: 12px;
  color: #9fb4b4;
  font-family: var(--cf-mono);
  font-size: 12px;
  letter-spacing: 0.12em;
}
.c-control .cf-rail-foot .cf-led { width: 6px; height: 6px; border-radius: 50%; background: var(--cf-amber); }

/* Верхняя строка состояния */
.c-control .cf-main { display: flex; flex-direction: column; min-width: 0; }
.c-control .cf-top {
  display: flex;
  align-items: center;
  gap: 14px;
  min-height: 58px;
  padding: 8px 26px;
  background: rgba(248, 250, 250, 0.86);
  border-bottom: 1px solid var(--cf-line);
}
.c-control .cf-wordmark { display: flex; align-items: center; gap: 8px; white-space: nowrap; }
.c-control .cf-wm-mark { display: grid; place-items: center; width: 24px; height: 24px; border-radius: 5px; background: var(--cf-ink); color: var(--cf-amber); }
.c-control .cf-wm-mark svg { width: 16px; height: 16px; }
.c-control .cf-wm-name { font-size: 16px; font-weight: 700; letter-spacing: -0.01em; }
.c-control .cf-wm-sub { padding-left: 8px; border-left: 1px solid var(--cf-line); color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.08em; text-transform: uppercase; }
.c-control .cf-top-mid { display: flex; align-items: center; gap: 8px; min-width: 0; color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.02em; }
.c-control .cf-top-slash { color: var(--cf-teal); }
.c-control .cf-top-crumb { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.c-control .cf-top-right { display: flex; align-items: center; gap: 10px; margin-left: auto; }
.c-control .cf-pill {
  display: inline-flex;
  align-items: center;
  gap: 7px;
  min-height: 28px;
  padding: 0 10px;
  border: 1px solid var(--cf-line);
  border-radius: 999px;
  background: #fff;
  color: var(--cf-ink-2);
  font-family: var(--cf-mono);
  font-size: 12px;
  letter-spacing: 0.02em;
  white-space: nowrap;
}
.c-control .cf-pill i { width: 6px; height: 6px; border-radius: 50%; background: var(--cf-teal); }
.c-control .cf-pill-warn { border-color: #d8b168; background: var(--cf-amber-t); color: var(--cf-amber-ink); }
.c-control .cf-pill-warn i { background: var(--cf-amber-d); }
.c-control .cf-user {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  min-height: 44px;
  padding: 4px 8px 4px 4px;
  border-radius: 8px;
  text-align: left;
  transition: background-color 0.16s ease;
}
.c-control .cf-user:hover { background: #ffffff; }
.c-control .cf-av {
  display: grid;
  place-items: center;
  width: 34px;
  height: 34px;
  border-radius: 7px;
  background: var(--cf-teal);
  color: #ffffff;
  font-size: 12px;
  font-weight: 700;
  letter-spacing: 0.03em;
}
.c-control .cf-user-t { display: flex; flex-direction: column; line-height: 1.25; }
.c-control .cf-user-t b { font-size: 13px; font-weight: 600; }
.c-control .cf-user-t em { color: var(--cf-muted); font-style: normal; font-size: 12px; }
.c-control .cf-guest { color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; }

/* Общие элементы */
.c-control .cf-stage { flex: 1 1 auto; min-width: 0; padding: 26px 28px 38px; }
.c-control .cf-eyebrow {
  display: flex;
  align-items: center;
  gap: 9px;
  color: var(--cf-teal);
  font-family: var(--cf-mono);
  font-size: 12px;
  font-weight: 600;
  letter-spacing: 0.1em;
  text-transform: uppercase;
}
.c-control .cf-eyebrow::before { content: ""; width: 22px; height: 2px; background: var(--cf-amber); flex: 0 0 auto; }
.c-control .cf-eyebrow-light { color: #f3c875; }
.c-control .cf-mono-label { color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; font-weight: 600; letter-spacing: 0.09em; text-transform: uppercase; }
.c-control .cf-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 9px;
  min-height: 46px;
  padding: 0 18px;
  border: 1px solid transparent;
  border-radius: 6px;
  font-family: inherit;
  font-size: 15px;
  font-weight: 600;
  line-height: 1.2;
  transition: background-color 0.16s ease, color 0.16s ease, border-color 0.16s ease;
}
.c-control .cf-btn svg { width: 18px; height: 18px; flex: 0 0 auto; }
.c-control .cf-btn:active { transform: translateY(1px); }
.c-control .cf-btn-primary { background: var(--cf-teal); color: #ffffff; box-shadow: inset 0 -2px 0 rgba(0, 0, 0, 0.2); }
.c-control .cf-btn-primary:hover { background: var(--cf-teal-h); }
.c-control .cf-btn-ghost { border-color: #9fb1b2; color: var(--cf-ink); background: transparent; }
.c-control .cf-btn-ghost:hover { border-color: var(--cf-ink); background: var(--cf-ink); color: #ffffff; }
.c-control .cf-btn-amber { background: var(--cf-amber); color: #131a1b; font-weight: 700; }
.c-control .cf-btn-amber:hover { background: #ffb52e; }
.c-control .cf-btn-danger { background: var(--cf-ink); color: #ffe6bd; border-color: var(--cf-ink); }
.c-control .cf-btn-danger:hover { background: var(--cf-rust); border-color: var(--cf-rust); color: #ffffff; }
.c-control .cf-linkbtn {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-height: 44px;
  color: var(--cf-teal);
  font-family: inherit;
  font-size: 14px;
  font-weight: 600;
  text-decoration: underline;
  text-decoration-thickness: 1px;
  text-underline-offset: 4px;
  transition: color 0.16s ease;
}
.c-control .cf-linkbtn:hover { color: var(--cf-ink); }
.c-control .cf-sw { display: inline-block; width: 10px; height: 10px; border-radius: 2px; flex: 0 0 auto; }
.c-control .cf-sw-phone { background: #0c8276; }
.c-control .cf-sw-email { background: #c07a08; }
.c-control .cf-sw-inn { background: #33474a; }
.c-control .cf-feedback { font-size: 14px; line-height: 1.5; }
.c-control [data-demo="login-feedback"]:not(:empty),
.c-control [data-demo="sessions-feedback"]:not(:empty) {
  display: block;
  margin-top: 12px;
  padding: 11px 13px;
  border-left: 3px solid var(--cf-teal);
  border-radius: 4px;
  background: var(--cf-teal-t);
  color: var(--cf-teal-ink);
  font-weight: 500;
}
.c-control [data-demo="sessions-feedback"]:not(:empty) { margin-top: 0; max-width: 520px; }
.c-control .is-error [data-demo="login-feedback"]:not(:empty),
.c-control .is-error[data-demo="sessions-feedback"]:not(:empty) { border-left-color: #9a3216; background: #fbe4dc; color: #6f1c08; }
.c-control .cf-honest { color: var(--cf-muted); font-size: 13px; line-height: 1.5; }
.c-control .cf-dark .cf-honest { color: #9db4b3; }
.c-control .cf-dark .cf-mono-label { color: #9fb6b5; }

/* ===== Обзор ===== */
.c-control .cf-hub { display: flex; flex-direction: column; gap: 24px; }
.c-control .cf-hero { display: grid; grid-template-columns: minmax(0, 1.06fr) minmax(0, 0.94fr); gap: 30px; align-items: start; }
.c-control .cf-hero-copy { padding-top: 8px; min-width: 0; }
.c-control .cf-hero h1 {
  margin-top: 14px;
  font-family: 'Onest Variable', sans-serif;
  font-size: clamp(34px, 3.7cqw, 52px);
  font-weight: 650;
  line-height: 1.03;
  letter-spacing: -0.028em;
  text-wrap: balance;
}
.c-control .cf-h1-accent { color: var(--cf-teal); text-decoration: underline; text-decoration-color: var(--cf-amber); text-decoration-thickness: 0.12em; text-underline-offset: 0.12em; text-decoration-skip-ink: none; }
.c-control .cf-lead { margin-top: 16px; max-width: 50ch; color: var(--cf-ink-2); font-size: 16px; line-height: 1.58; }
.c-control .cf-hero-actions { display: flex; flex-wrap: wrap; gap: 10px; margin-top: 22px; }
.c-control .cf-kv { display: flex; flex-wrap: wrap; gap: 0; margin-top: 26px; border-top: 1px solid var(--cf-line); }
.c-control .cf-kv > div { flex: 1 1 130px; min-width: 0; padding: 11px 16px 0 0; }
.c-control .cf-kv > div + div { padding-left: 16px; border-left: 1px solid var(--cf-line-2); }
.c-control .cf-kv dt { color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; font-weight: 500; letter-spacing: 0.08em; text-transform: uppercase; }
.c-control .cf-kv dd { margin: 3px 0 0; font-size: 14px; font-weight: 600; color: var(--cf-ink); }

.c-control .cf-console { min-width: 0; border-radius: 11px; background: var(--cf-rail); color: #eaf2f1; overflow: hidden; box-shadow: 0 14px 32px rgba(16, 26, 28, 0.16); }
.c-control .cf-console-head { display: flex; align-items: center; justify-content: space-between; gap: 12px; padding: 12px 18px; border-bottom: 1px solid var(--cf-rail-line); }
.c-control .cf-console-title { color: #d7e4e3; font-family: var(--cf-mono); font-size: 12px; font-weight: 500; letter-spacing: 0.1em; text-transform: uppercase; }
.c-control .cf-live { display: inline-flex; align-items: center; gap: 7px; color: #f3c875; font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.04em; }
.c-control .cf-live i { width: 7px; height: 7px; border-radius: 50%; background: var(--cf-amber); animation: cf-blink 2.4s ease-in-out infinite; }
.c-control .cf-console-doc { display: flex; align-items: flex-end; justify-content: space-between; gap: 14px; padding: 15px 18px 14px; }
.c-control .cf-console-doc strong { display: block; margin-top: 3px; font-size: 20px; font-weight: 650; letter-spacing: -0.01em; color: #ffffff; }
.c-control .cf-console-doc .cf-mono-label { color: #9fb6b5; }
.c-control .cf-console-count { display: inline-flex; align-items: baseline; gap: 6px; color: #cfe0df; font-size: 13px; white-space: nowrap; }
.c-control .cf-console-count b { color: var(--cf-amber); font-family: var(--cf-mono); font-size: 30px; font-weight: 600; line-height: 1; }
.c-control .cf-hithead,
.c-control .cf-hit { display: grid; grid-template-columns: 28px 104px minmax(0, 1fr) auto; gap: 8px; align-items: baseline; padding: 0 18px; }
.c-control .cf-hithead { padding-top: 9px; padding-bottom: 8px; border-top: 1px solid var(--cf-rail-line); color: #8ea7a6; font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.08em; text-transform: uppercase; }
.c-control .cf-hit { padding-top: 9px; padding-bottom: 9px; border-top: 1px solid rgba(206, 226, 224, 0.09); }
.c-control .cf-hit-id { color: #8ea7a6; font-family: var(--cf-mono); font-size: 12px; }
.c-control .cf-hit-cat { display: inline-flex; align-items: center; gap: 7px; color: #c9d9d8; font-size: 13px; white-space: nowrap; }
.c-control .cf-hit-val { color: #ffffff; font-family: var(--cf-mono); font-size: 13px; font-weight: 500; overflow-wrap: anywhere; }
.c-control .cf-hit-pos { color: #9fb6b5; font-family: var(--cf-mono); font-size: 12px; white-space: nowrap; }
.c-control .cf-hits { list-style: none; margin: 0; padding: 0; }
.c-control .cf-console-foot { display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; padding: 12px 18px 13px; border-top: 1px solid var(--cf-rail-line); background: rgba(255, 255, 255, 0.035); }
.c-control .cf-console-legend { display: flex; flex-wrap: wrap; gap: 6px 14px; color: #c9d9d8; font-size: 13px; }
.c-control .cf-console-legend span { display: inline-flex; align-items: center; gap: 6px; white-space: nowrap; }
.c-control .cf-console-legend b { color: #ffffff; font-family: var(--cf-mono); font-weight: 600; }
.c-control .cf-console .cf-linkbtn { color: #f3c875; font-size: 13px; }
.c-control .cf-console .cf-linkbtn:hover { color: #ffffff; }

.c-control .cf-flow { background: var(--cf-panel); border: 1px solid var(--cf-line); border-radius: 11px; overflow: hidden; }
.c-control .cf-flow-head { display: flex; align-items: baseline; justify-content: space-between; gap: 10px 24px; flex-wrap: wrap; padding: 16px 20px 14px; border-bottom: 1px solid var(--cf-line); }
.c-control .cf-flow-head h2 { font-size: 20px; font-weight: 650; letter-spacing: -0.015em; }
.c-control .cf-flow-head p { color: var(--cf-muted); font-size: 13px; }
.c-control .cf-steps { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); list-style: none; margin: 0; padding: 0; }
.c-control .cf-step { position: relative; padding: 17px 18px 19px; min-width: 0; }
.c-control .cf-step + .cf-step { border-left: 1px solid var(--cf-line-2); }
.c-control .cf-step-n { display: inline-flex; align-items: center; gap: 8px; color: var(--cf-teal); font-family: var(--cf-mono); font-size: 12px; font-weight: 600; letter-spacing: 0.06em; }
.c-control .cf-step-n::after { content: ""; width: 20px; height: 1px; background: var(--cf-line); }
.c-control .cf-step h3 { margin-top: 9px; font-size: 17px; font-weight: 650; letter-spacing: -0.01em; }
.c-control .cf-step p { margin-top: 6px; color: var(--cf-ink-2); font-size: 13.5px; line-height: 1.5; }
.c-control .cf-step-tag { display: inline-block; margin-top: 11px; padding: 3px 7px; border: 1px solid var(--cf-line); border-radius: 4px; color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.04em; }
.c-control .cf-hub-foot { display: flex; flex-wrap: wrap; gap: 6px 18px; color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; }
.c-control .cf-hub-foot span::before { content: "// "; color: var(--cf-teal); }

/* ===== Вход ===== */
.c-control .cf-login-stage { display: flex; justify-content: center; padding-top: 34px; }
.c-control .cf-login-grid { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 420px); width: 100%; max-width: 1000px; border: 1px solid var(--cf-line); border-radius: 12px; overflow: hidden; box-shadow: 0 18px 44px rgba(16, 26, 28, 0.1); }
.c-control .cf-access { position: relative; display: flex; flex-direction: column; gap: 16px; padding: 34px 34px 30px; background: var(--cf-rail); color: #e4eeed; overflow: hidden; }
.c-control .cf-access::after { content: ""; position: absolute; inset: 0; pointer-events: none; background: linear-gradient(rgba(206, 226, 224, 0.055) 1px, transparent 1px), linear-gradient(90deg, rgba(206, 226, 224, 0.055) 1px, transparent 1px); background-size: 34px 34px; -webkit-mask-image: linear-gradient(160deg, #000 20%, transparent 78%); mask-image: linear-gradient(160deg, #000 20%, transparent 78%); }
.c-control .cf-access > * { position: relative; z-index: 1; }
.c-control .cf-access h1 { margin-top: 2px; font-size: clamp(30px, 3.2cqw, 42px); font-weight: 650; line-height: 1.05; letter-spacing: -0.025em; color: #ffffff; }
.c-control .cf-access > p { max-width: 44ch; color: #c3d5d4; font-size: 15px; line-height: 1.58; }
.c-control .cf-proto { list-style: none; margin: 6px 0 0; padding: 0; border-top: 1px solid var(--cf-rail-line); }
.c-control .cf-proto li { display: flex; align-items: baseline; justify-content: space-between; gap: 12px 18px; flex-wrap: wrap; padding: 10px 0; border-bottom: 1px solid var(--cf-rail-line); }
.c-control .cf-proto span { color: #93acab; font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.08em; text-transform: uppercase; }
.c-control .cf-proto code { color: #f6d492; font-family: var(--cf-mono); font-size: 12.5px; overflow-wrap: anywhere; }
.c-control .cf-access-note { margin-top: auto; padding-top: 4px; color: #a9bfbe; font-size: 13px; line-height: 1.5; }
.c-control .cf-auth { display: flex; flex-direction: column; gap: 16px; padding: 32px 32px 28px; background: #ffffff; }
.c-control .cf-auth h2 { margin-top: 4px; font-size: 25px; font-weight: 650; letter-spacing: -0.02em; }
.c-control .cf-form { display: flex; flex-direction: column; gap: 14px; }
.c-control .cf-field { display: flex; flex-direction: column; gap: 6px; }
.c-control .cf-label { color: var(--cf-ink-2); font-size: 13px; font-weight: 600; }
.c-control .cf-form input {
  width: 100%;
  height: 50px;
  padding: 0 14px;
  border: 1px solid #a9babb;
  border-radius: 6px;
  background: #ffffff;
  color: var(--cf-ink);
  font-family: 'Onest Variable', sans-serif;
  font-size: 16px;
  line-height: 1.2;
  transition: border-color 0.16s ease, box-shadow 0.16s ease;
}
.c-control .cf-form input::placeholder { color: #738689; }
.c-control .cf-form input:focus { outline: none; border-color: var(--cf-teal); box-shadow: 0 0 0 3px rgba(10, 95, 88, 0.22); }
.c-control .cf-input-row { display: flex; gap: 8px; align-items: stretch; }
.c-control .cf-input-row input { min-width: 0; flex: 1 1 auto; }
.c-control .cf-reveal {
  flex: 0 0 auto;
  min-width: 98px;
  min-height: 50px;
  padding: 0 12px;
  border: 1px solid #a9babb;
  border-radius: 6px;
  background: var(--cf-panel);
  color: var(--cf-ink);
  font-size: 13px;
  font-weight: 600;
  text-align: center;
  transition: background-color 0.16s ease, border-color 0.16s ease;
}
.c-control .cf-reveal:hover { background: var(--cf-bg); border-color: #87999b; }
.c-control .cf-reveal[aria-pressed="true"] { background: var(--cf-ink); border-color: var(--cf-ink); color: #ffffff; }
.c-control .cf-reveal .cf-off { display: none; }
.c-control .cf-reveal[aria-pressed="true"] .cf-on { display: none; }
.c-control .cf-reveal[aria-pressed="true"] .cf-off { display: inline; }
.c-control .cf-submit { width: 100%; min-height: 50px; margin-top: 2px; }
.c-control .cf-form.is-loading .cf-submit { opacity: 0.86; cursor: progress; }
.c-control .cf-form.is-loading .cf-submit::before { content: ""; width: 14px; height: 14px; border: 2px solid rgba(255, 255, 255, 0.35); border-top-color: #ffffff; border-radius: 50%; animation: cf-spin 0.7s linear infinite; }
.c-control .cf-form.has-error input { border-color: #a63a1c; background: #fff8f4; }
.c-control .cf-form.has-error .cf-label { color: #7c280f; }
.c-control .cf-form.is-success input { border-color: var(--cf-teal); background: #f4fbf9; }
.c-control .cf-form.is-success [data-demo="login-feedback"]:not(:empty) { border-left-color: var(--cf-teal); background: var(--cf-teal-t); color: var(--cf-teal-ink); }
.c-control .cf-demo { padding: 12px 14px; border: 1px dashed #b3c3c3; border-radius: 7px; background: var(--cf-panel); }
.c-control .cf-demo p { margin-top: 4px; color: var(--cf-ink-2); font-size: 13px; line-height: 1.5; }
.c-control .cf-back { align-self: flex-start; margin-top: -2px; }

/* ===== Проверка текста ===== */
.c-control .cf-scan-head { display: flex; align-items: flex-end; justify-content: space-between; gap: 12px 24px; flex-wrap: wrap; margin-bottom: 18px; }
.c-control .cf-scan-title h1 { margin-top: 8px; font-size: clamp(26px, 2.6cqw, 36px); font-weight: 650; line-height: 1.08; letter-spacing: -0.025em; }
.c-control .cf-scan-meta { display: flex; flex-wrap: wrap; gap: 7px; }
.c-control .cf-chip { display: inline-flex; align-items: center; gap: 7px; min-height: 28px; padding: 0 10px; border: 1px solid var(--cf-line); border-radius: 5px; background: var(--cf-panel); color: var(--cf-ink-2); font-family: var(--cf-mono); font-size: 12px; line-height: 1.2; white-space: nowrap; }
.c-control .cf-chip-warn { border-color: #d6ae62; background: var(--cf-amber-t); color: var(--cf-amber-ink); }
.c-control .cf-led-teal { width: 6px; height: 6px; border-radius: 50%; background: var(--cf-teal); }
.c-control .cf-scan-grid { display: grid; grid-template-columns: minmax(0, 1.12fr) minmax(0, 1fr) 252px; gap: 14px; align-items: start; }
.c-control .cf-panel { min-width: 0; border: 1px solid var(--cf-line); border-radius: 10px; background: #ffffff; overflow: hidden; }
.c-control .cf-panel-head { display: flex; align-items: flex-start; justify-content: space-between; gap: 12px; padding: 14px 16px 13px; border-bottom: 1px solid var(--cf-line); background: var(--cf-panel); }
.c-control .cf-panel-head-col { flex-direction: column; align-items: stretch; gap: 10px; }
.c-control .cf-ph-title { display: flex; align-items: flex-start; gap: 10px; min-width: 0; }
.c-control .cf-doc-ico { display: grid; place-items: center; flex: 0 0 auto; width: 32px; height: 32px; border-radius: 6px; background: var(--cf-teal); color: #ffffff; }
.c-control .cf-doc-ico svg { width: 18px; height: 18px; }
.c-control .cf-ph-title h2 { font-size: 17px; font-weight: 650; line-height: 1.25; letter-spacing: -0.01em; }
.c-control .cf-ph-title p { margin-top: 2px; color: var(--cf-muted); font-size: 12.5px; line-height: 1.4; }
.c-control .cf-panel-tag { flex: 0 0 auto; color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.08em; white-space: nowrap; padding-top: 3px; }
.c-control .cf-docpanel { position: relative; }
.c-control .cf-doc { padding: 6px 18px 12px; }
.c-control .cf-doc-lines { display: flex; flex-direction: column; }
.c-control .cf-doc-line { display: grid; grid-template-columns: 24px minmax(0, 1fr); gap: 9px; padding: 9px 0; border-bottom: 1px dashed var(--cf-line-2); }
.c-control .cf-doc-line:last-child { border-bottom: 0; }
.c-control .cf-ln { padding-top: 3px; color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.02em; user-select: none; }
.c-control .cf-lt { color: #172224; font-size: 15px; line-height: 1.62; overflow-wrap: break-word; }
.c-control .ent { padding: 1px 2px; margin: 0 -1px; border-radius: 3px; color: inherit; font-weight: 500; box-decoration-break: clone; -webkit-box-decoration-break: clone; transition: opacity 0.2s ease; }
.c-control .ent-phone { background: var(--cf-teal-t); box-shadow: inset 0 -2px 0 var(--cf-teal); color: var(--cf-teal-ink); }
.c-control .ent-email { background: #fdeac4; box-shadow: inset 0 -2px 0 #a56806; color: #5a3800; }
.c-control .ent-inn { background: #e3eaeb; box-shadow: inset 0 -2px 0 #33474a; color: #101a1c; }
.c-control .cf-panel-foot { display: flex; align-items: center; justify-content: space-between; gap: 6px 14px; flex-wrap: wrap; padding: 10px 16px; border-top: 1px solid var(--cf-line); background: var(--cf-panel); color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; line-height: 1.45; }
.c-control .cf-scanline { position: absolute; left: 0; right: 0; top: 0; height: 3px; background: linear-gradient(90deg, var(--cf-teal), var(--cf-amber), var(--cf-teal)); opacity: 0; pointer-events: none; z-index: 3; }
.c-control .cf-scan-progress { display: none; position: absolute; top: 72px; right: 12px; z-index: 4; align-items: center; gap: 7px; padding: 6px 10px; border-radius: 5px; background: var(--cf-ink); color: #ffe2ad; font-family: var(--cf-mono); font-size: 12px; box-shadow: 0 6px 18px rgba(16, 26, 28, 0.22); }
.c-control .cf-scan-progress i { width: 7px; height: 7px; border-radius: 50%; background: var(--cf-amber); animation: cf-blink 0.8s ease-in-out infinite; }
.c-control [data-scan-root].is-scanning .cf-scanline { opacity: 1; animation: cf-sweep 0.9s linear infinite alternate; }
.c-control [data-scan-root].is-scanning .cf-scan-progress { display: inline-flex; }
.c-control [data-scan-root].is-scanning [data-action="scan"] { cursor: progress; }
.c-control [data-scan-root].is-scanning [data-action="scan"]::before { content: ""; width: 14px; height: 14px; border: 2px solid rgba(19, 26, 27, 0.3); border-top-color: #131a1b; border-radius: 50%; animation: cf-spin 0.7s linear infinite; flex: 0 0 auto; }
.c-control [data-scan-root].is-scanning .cf-rescan-ico { display: none; }
.c-control .cf-fh-top { display: flex; align-items: center; justify-content: space-between; gap: 10px; flex-wrap: wrap; }
.c-control .cf-fh-top h2 { display: inline-flex; align-items: center; gap: 8px; font-size: 17px; font-weight: 650; letter-spacing: -0.01em; }
.c-control .cf-count { display: inline-grid; place-items: center; min-width: 25px; height: 22px; padding: 0 6px; border-radius: 4px; background: var(--cf-ink); color: #ffffff; font-family: var(--cf-mono); font-size: 12px; font-weight: 600; }
.c-control .cf-fh-note { color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; }
.c-control .cf-filters { display: flex; flex-wrap: wrap; gap: 6px; }
.c-control .cf-filters button {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-height: 44px;
  padding: 0 11px;
  border: 1px solid var(--cf-line);
  border-radius: 5px;
  background: #ffffff;
  color: var(--cf-ink-2);
  font-family: inherit;
  font-size: 13px;
  font-weight: 500;
  line-height: 1.2;
  transition: background-color 0.15s ease, color 0.15s ease, border-color 0.15s ease;
}
.c-control .cf-filters button:hover { border-color: #87999b; color: var(--cf-ink); }
.c-control .cf-filters button[aria-pressed="true"] { background: var(--cf-ink); border-color: var(--cf-ink); color: #ffffff; font-weight: 600; }
.c-control .cf-filters button span { font-family: var(--cf-mono); font-size: 12px; opacity: 0.85; }
.c-control .cf-flist { list-style: none; margin: 0; padding: 0; }
.c-control .cf-frow { display: grid; grid-template-columns: 24px minmax(0, 1fr); gap: 8px; align-items: start; padding: 10px 16px 11px; border-bottom: 1px solid var(--cf-line-2); transition: background-color 0.15s ease, opacity 0.2s ease; }
.c-control .cf-frow:last-child { border-bottom: 0; }
.c-control .cf-frow:hover { background: #f3f7f6; }
.c-control .cf-fid { padding-top: 2px; color: var(--cf-teal); font-family: var(--cf-mono); font-size: 12px; font-weight: 600; }
.c-control .cf-fbody { min-width: 0; }
.c-control .cf-fmain { display: flex; align-items: baseline; justify-content: space-between; gap: 6px 12px; flex-wrap: wrap; }
.c-control .cf-fval { color: var(--cf-ink); font-family: var(--cf-mono); font-size: 13px; font-weight: 600; overflow-wrap: anywhere; }
.c-control .cf-fcat { display: inline-flex; align-items: center; gap: 6px; color: var(--cf-ink-2); font-size: 12.5px; white-space: nowrap; }
.c-control .cf-fsub { display: flex; flex-wrap: wrap; gap: 3px 12px; margin-top: 4px; color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; line-height: 1.4; }
.c-control .cf-scope-note { color: var(--cf-muted); font-family: inherit; font-size: 12px; }
.c-control [data-scan-root].filter-all .cf-scope-note::after { content: "Показаны все категории"; }
.c-control [data-scan-root].filter-phone .cf-scope-note::after { content: "Показаны только телефоны"; }
.c-control [data-scan-root].filter-email .cf-scope-note::after { content: "Показана только эл. почта"; }
.c-control [data-scan-root].filter-inn .cf-scope-note::after { content: "Показан только ИНН"; }
.c-control [data-scan-root].filter-phone .ent:not(.ent-phone),
.c-control [data-scan-root].filter-email .ent:not(.ent-email),
.c-control [data-scan-root].filter-inn .ent:not(.ent-inn) { opacity: 0.18; box-shadow: none; background: transparent; }
.c-control [data-scan-root].filter-phone .cf-frow:not([data-cat="phone"]),
.c-control [data-scan-root].filter-email .cf-frow:not([data-cat="email"]),
.c-control [data-scan-root].filter-inn .cf-frow:not([data-cat="inn"]) { display: none; }
.c-control [data-scan-root].filter-phone .cf-brk:not([data-cat="phone"]),
.c-control [data-scan-root].filter-email .cf-brk:not([data-cat="email"]),
.c-control [data-scan-root].filter-inn .cf-brk:not([data-cat="inn"]) { opacity: 0.38; }
.c-control .cf-summary { min-width: 0; border-radius: 10px; background: var(--cf-rail); color: #e8f1f0; overflow: hidden; }
.c-control .cf-sum-head { display: flex; align-items: center; justify-content: space-between; gap: 10px; padding: 12px 16px; border-bottom: 1px solid var(--cf-rail-line); }
.c-control .cf-sum-status { display: inline-flex; align-items: center; gap: 6px; color: #f3c875; font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.04em; white-space: nowrap; }
.c-control .cf-sum-status i { width: 6px; height: 6px; border-radius: 50%; background: var(--cf-amber); }
.c-control .cf-sum-main { padding: 15px 16px 14px; }
.c-control .cf-total { display: flex; align-items: center; gap: 12px; }
.c-control .cf-total b { color: var(--cf-amber); font-family: 'Onest Variable', sans-serif; font-size: 54px; font-weight: 600; line-height: 0.95; letter-spacing: -0.03em; }
.c-control .cf-total span { color: #cfdedd; font-size: 13px; line-height: 1.35; }
.c-control .cf-break { list-style: none; margin: 15px 0 0; padding: 12px 0 0; border-top: 1px solid var(--cf-rail-line); display: flex; flex-direction: column; gap: 8px; }
.c-control .cf-brk { display: flex; align-items: center; gap: 8px; color: #d5e2e1; font-size: 13px; transition: opacity 0.2s ease; }
.c-control .cf-brk b { margin-left: auto; color: #ffffff; font-family: var(--cf-mono); font-size: 13px; font-weight: 600; }
.c-control .cf-sum-text { display: flex; flex-direction: column; gap: 13px; }
.c-control .cf-next { padding: 13px 16px 0; border-top: 1px solid var(--cf-rail-line); }
.c-control .cf-next p { margin-top: 6px; color: #c6d8d7; font-size: 13px; line-height: 1.52; }
.c-control .cf-sum-actions { padding: 0 16px; }
.c-control .cf-summary [data-action="scan"] { width: 100%; min-height: 46px; }
.c-control .cf-rescan-ico { width: 17px; height: 17px; }
.c-control .cf-summary .cf-honest { padding: 0 16px 15px; font-size: 12.5px; line-height: 1.5; }
.c-control .cf-rescan { margin-top: 2px; }

/* ===== Сессии ===== */
.c-control .cf-pagehead { display: flex; align-items: flex-end; justify-content: space-between; gap: 14px 24px; flex-wrap: wrap; margin-bottom: 18px; }
.c-control .cf-pagehead h1 { margin-top: 8px; font-size: clamp(27px, 2.7cqw, 38px); font-weight: 650; line-height: 1.06; letter-spacing: -0.025em; }
.c-control .cf-lead-sm { margin-top: 8px; max-width: 62ch; color: var(--cf-ink-2); font-size: 15px; line-height: 1.55; }
.c-control .cf-pagehead-actions { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
.c-control .cf-sess-bar { display: flex; align-items: center; flex-wrap: wrap; gap: 12px 26px; padding: 13px 18px; border: 1px solid var(--cf-line); border-radius: 10px 10px 0 0; background: var(--cf-panel); }
.c-control .cf-sess-stat { display: flex; align-items: baseline; gap: 9px; }
.c-control .cf-sess-stat b { font-family: 'Onest Variable', sans-serif; font-size: 24px; font-weight: 650; line-height: 1; color: var(--cf-ink); }
.c-control .cf-sess-stat:first-child b { color: var(--cf-teal); }
.c-control .cf-sess-feedback { flex: 1 1 200px; min-width: 0; margin: 0; font-size: 14px; line-height: 1.4; }
.c-control .cf-sess-feedback:not(:empty) { padding: 7px 11px; }
.c-control .cf-sesstable { border: 1px solid var(--cf-line); border-top: 0; border-radius: 0 0 10px 10px; background: #ffffff; overflow: hidden; }
.c-control .cf-srow { display: grid; grid-template-columns: minmax(178px, 1.25fr) minmax(128px, 1fr) minmax(160px, 1.12fr) minmax(108px, 0.82fr) 118px; gap: 10px 14px; align-items: center; padding: 14px 18px; }
.c-control .cf-srow + .cf-srow { border-top: 1px solid var(--cf-line-2); }
.c-control .cf-shead { padding-top: 9px; padding-bottom: 9px; background: var(--cf-panel); border-top: 1px solid var(--cf-line); color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.08em; text-transform: uppercase; }
.c-control .cf-srow:not(.cf-shead):not(.is-current):hover { background: #f6faf9; }
.c-control .cf-scell { min-width: 0; }
.c-control .cf-dev { display: flex; align-items: center; gap: 10px; min-width: 0; }
.c-control .cf-devic { display: grid; place-items: center; flex: 0 0 auto; width: 38px; height: 38px; border-radius: 8px; background: var(--cf-bg); color: var(--cf-teal); border: 1px solid var(--cf-line); }
.c-control .cf-devic svg { width: 21px; height: 21px; }
.c-control .cf-devname { display: flex; align-items: center; flex-wrap: wrap; gap: 4px 7px; color: var(--cf-ink); font-size: 14.5px; font-weight: 650; line-height: 1.3; letter-spacing: -0.005em; }
.c-control .cf-devsub { display: block; margin-top: 2px; color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.01em; }
.c-control .cf-badge-cur { display: inline-flex; align-items: center; gap: 5px; padding: 2px 7px; border-radius: 4px; background: var(--cf-teal); color: #ffffff; font-family: var(--cf-mono); font-size: 12px; font-weight: 500; letter-spacing: 0.04em; text-transform: uppercase; white-space: nowrap; }
.c-control .cf-place { display: block; color: var(--cf-ink); font-size: 14px; font-weight: 500; line-height: 1.35; }
.c-control .cf-ip { display: inline-block; margin-top: 3px; padding: 1px 5px; border-radius: 3px; background: var(--cf-bg); color: var(--cf-ink-2); font-family: var(--cf-mono); font-size: 12px; }
.c-control .cf-start { display: block; color: var(--cf-ink); font-size: 13.5px; font-weight: 500; line-height: 1.35; }
.c-control .cf-act { display: block; margin-top: 3px; color: var(--cf-muted); font-size: 12px; line-height: 1.4; }
.c-control .cf-exp { display: block; color: var(--cf-ink-2); font-size: 13.5px; line-height: 1.4; }
.c-control .cf-current { border-left: 3px solid var(--cf-teal); padding-left: 15px; background: linear-gradient(90deg, #e9f4f1, #ffffff 62%); }
.c-control .cf-you { display: inline-flex; align-items: center; gap: 6px; color: var(--cf-teal-ink); font-size: 12.5px; font-weight: 600; line-height: 1.3; }
.c-control .cf-you svg { width: 15px; height: 15px; flex: 0 0 auto; }
.c-control .cf-revoke { display: inline-flex; align-items: center; justify-content: center; gap: 6px; min-height: 44px; width: 100%; padding: 0 10px; border: 1px solid #b3c2c3; border-radius: 6px; background: #ffffff; color: var(--cf-ink); font-family: inherit; font-size: 13px; font-weight: 600; line-height: 1.2; transition: background-color 0.15s ease, border-color 0.15s ease, color 0.15s ease; }
.c-control .cf-revoke:hover { border-color: var(--cf-rust); background: #fff5ee; color: var(--cf-rust); }
.c-control .cf-srow.is-revoked { opacity: 0.42; background: #f8f1e4; }
.c-control .cf-srow.is-revoked .cf-devname { text-decoration: line-through; }
.c-control .cf-srow.is-revoked .cf-revoke { pointer-events: none; opacity: 0.5; }
.c-control .cf-sess-notes { display: flex; align-items: flex-start; justify-content: space-between; gap: 10px 24px; flex-wrap: wrap; margin-top: 14px; padding: 0 2px; }
.c-control .cf-sess-notes p { max-width: 70ch; color: var(--cf-ink-2); font-size: 13.5px; line-height: 1.55; }
.c-control .cf-sess-notes p b { font-weight: 650; color: var(--cf-ink); }

/* ===== API ===== */
.c-control .cf-api-stats { display: flex; border: 1px solid var(--cf-line); border-radius: 8px; background: var(--cf-panel); overflow: hidden; }
.c-control .cf-api-stats div { display: flex; align-items: baseline; gap: 7px; padding: 9px 14px; }
.c-control .cf-api-stats div + div { border-left: 1px solid var(--cf-line); }
.c-control .cf-api-stats b { font-family: var(--cf-mono); font-size: 22px; font-weight: 600; line-height: 1; color: var(--cf-ink); }
.c-control .cf-api-stats div:first-child b { color: var(--cf-teal); }
.c-control .cf-api-stats span { color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.08em; }
.c-control .cf-api-bar { display: flex; align-items: center; justify-content: space-between; gap: 10px 20px; flex-wrap: wrap; margin-bottom: 14px; }
.c-control .cf-api-bar .cf-filters button { min-height: 44px; }
.c-control .cf-api-hint { color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.02em; }
.c-control .cf-api-groups { display: flex; flex-direction: column; gap: 14px; }
.c-control .cf-agg { border: 1px solid var(--cf-line); border-radius: 10px; background: #ffffff; overflow: hidden; }
.c-control .cf-agg-head { padding: 13px 18px 12px; background: var(--cf-panel); border-bottom: 1px solid var(--cf-line); }
.c-control .cf-agg-title { display: flex; align-items: center; flex-wrap: wrap; gap: 6px 10px; }
.c-control .cf-agg-idx { color: var(--cf-teal); font-family: var(--cf-mono); font-size: 12px; font-weight: 600; letter-spacing: 0.06em; }
.c-control .cf-agg-title h2 { font-size: 19px; font-weight: 650; letter-spacing: -0.015em; line-height: 1.25; }
.c-control .cf-agg-count { margin-left: auto; color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.03em; white-space: nowrap; }
.c-control .cf-agg-head p { margin-top: 4px; color: var(--cf-ink-2); font-size: 13px; line-height: 1.5; max-width: 88ch; }
.c-control .cf-route { display: grid; grid-template-columns: minmax(0, 1.06fr) minmax(0, 1.12fr) minmax(0, 262px); gap: 10px 22px; align-items: start; padding: 14px 18px 15px; }
.c-control .cf-route + .cf-route { border-top: 1px solid var(--cf-line-2); }
.c-control .cf-route:hover { background: #fbfdfd; }
.c-control .cf-route-key { min-width: 0; }
.c-control .cf-route-keytop { display: flex; align-items: flex-start; flex-wrap: wrap; gap: 7px 8px; }
.c-control .cf-method { display: inline-flex; align-items: center; justify-content: center; flex: 0 0 auto; min-width: 54px; height: 24px; padding: 0 7px; border-radius: 4px; border: 1px solid transparent; font-family: var(--cf-mono); font-size: 12px; font-weight: 700; letter-spacing: 0.05em; line-height: 1; }
.c-control .cf-m-get { background: var(--cf-teal-t); border-color: #9fcbc4; color: var(--cf-teal-ink); }
.c-control .cf-m-post { background: var(--cf-teal); border-color: var(--cf-teal); color: #ffffff; }
.c-control .cf-m-delete { background: var(--cf-amber); border-color: #d18c12; color: #1a1508; }
.c-control .cf-m-html { background: #ffffff; border-color: #94a7a9; color: #314447; }
.c-control .cf-m-cqrs { background: var(--cf-rail); border-color: var(--cf-rail); color: #ffd58a; }
.c-control .cf-path { color: var(--cf-ink); font-family: var(--cf-mono); font-size: 13px; font-weight: 600; line-height: 24px; overflow-wrap: anywhere; }
.c-control .cf-copy { display: inline-flex; align-items: center; gap: 6px; min-height: 44px; margin-top: 7px; padding: 0 9px; border: 1px solid var(--cf-line); border-radius: 5px; background: var(--cf-panel); color: var(--cf-ink-2); font-family: inherit; font-size: 12px; font-weight: 500; line-height: 1.2; transition: border-color 0.15s ease, color 0.15s ease, background-color 0.15s ease; }
.c-control .cf-copy:hover { border-color: var(--cf-teal); color: var(--cf-teal); background: #ffffff; }
.c-control .cf-copy svg { width: 13px; height: 13px; flex: 0 0 auto; }
.c-control .cf-route-info { min-width: 0; }
.c-control .cf-route-info h3 { display: flex; flex-wrap: wrap; align-items: center; gap: 5px 8px; font-size: 15.5px; font-weight: 650; line-height: 1.35; letter-spacing: -0.005em; }
.c-control .cf-tag { display: inline-flex; align-items: center; min-height: 21px; padding: 0 7px; border: 1px solid #d8b168; border-radius: 4px; background: var(--cf-amber-t); color: var(--cf-amber-ink); font-family: var(--cf-mono); font-size: 12px; font-weight: 500; letter-spacing: 0.01em; line-height: 1.2; }
.c-control .cf-route-tag-cqrs { border-color: #9bb0b1; background: var(--cf-bg); color: var(--cf-ink-2); }
.c-control .cf-route-note { margin-top: 5px; color: var(--cf-ink-2); font-size: 13px; line-height: 1.5; }
.c-control .cf-route-meta { display: grid; grid-template-columns: 1fr; gap: 5px; margin: 0; min-width: 0; }
.c-control .cf-route-meta > div { display: grid; grid-template-columns: 62px minmax(0, 1fr); gap: 8px; align-items: baseline; }
.c-control .cf-route-meta dt { color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.06em; text-transform: uppercase; padding-top: 1px; }
.c-control .cf-route-meta dd { margin: 0; color: var(--cf-ink); font-size: 12.5px; line-height: 1.45; overflow-wrap: anywhere; }
.c-control .cf-route-meta dd.cf-mono-val { font-family: var(--cf-mono); font-size: 12px; }
.c-control .cf-agg-pipeline { border-color: #93a8a9; }
.c-control .cf-agg-pipeline .cf-agg-head { background: var(--cf-rail); border-bottom-color: var(--cf-rail); color: #eef5f4; }
.c-control .cf-agg-pipeline .cf-agg-title h2 { color: #ffffff; }
.c-control .cf-agg-pipeline .cf-agg-idx { color: var(--cf-amber); }
.c-control .cf-agg-pipeline .cf-agg-count { color: #a9bfbe; }
.c-control .cf-agg-pipeline .cf-agg-head p { color: #c4d6d5; }
.c-control .cf-agg-pipeline .cf-route:hover { background: #fffbf3; }

/* ===== Анимации и адаптивность ===== */
@keyframes cf-spin { to { transform: rotate(360deg); } }
@keyframes cf-blink { 0%, 100% { opacity: 1; } 50% { opacity: 0.32; } }
@keyframes cf-sweep { from { top: 0; } to { top: calc(100% - 3px); } }

@container (max-width: 1180px) {
  .c-control .cf-route { grid-template-columns: minmax(0, 1.05fr) minmax(0, 1.1fr); }
  .c-control .cf-route-meta { grid-column: 1 / -1; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 5px 22px; padding-top: 9px; border-top: 1px dashed var(--cf-line-2); }
}
@container (max-width: 1040px) {
  .c-control .cf-scan-grid { grid-template-columns: minmax(0, 1.08fr) minmax(0, 1fr); }
  .c-control .cf-summary { grid-column: 1 / -1; display: grid; grid-template-columns: 190px minmax(0, 1fr); gap: 10px 24px; align-items: start; }
  .c-control .cf-sum-head { grid-column: 1 / -1; }
  .c-control .cf-sum-main { padding: 4px 0 15px 16px; }
  .c-control .cf-sum-text { padding-top: 4px; }
  .c-control .cf-next { padding: 0 0 0 24px; border-top: 0; border-left: 1px solid var(--cf-rail-line); }
  .c-control .cf-sum-actions { padding: 0 0 0 24px; }
  .c-control .cf-sum-actions .cf-btn { width: auto; }
  .c-control .cf-summary .cf-honest { padding: 0 0 4px 24px; }
  .c-control .cf-summary .cf-honest { max-width: 74ch; }
}
@container (max-width: 960px) {
  .c-control .cf-hero { grid-template-columns: minmax(0, 1fr); gap: 22px; }
  .c-control .cf-steps { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .c-control .cf-step:nth-child(3) { border-left: 0; }
  .c-control .cf-step:nth-child(n + 3) { border-top: 1px solid var(--cf-line-2); }
  .c-control .cf-login-grid { grid-template-columns: minmax(0, 1fr); max-width: 560px; }
  .c-control .cf-access { gap: 12px; padding: 26px 28px 24px; }
  .c-control .cf-access-note { margin-top: 4px; }
  .c-control .cf-sesstable { overflow: hidden; }
  .c-control .cf-shead { display: none; }
  .c-control .cf-srow { grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 11px 18px; padding: 15px 16px; }
  .c-control .cf-srow + .cf-srow { border-top: 1px solid var(--cf-line); }
  .c-control .cf-srow .cf-scell::before { content: attr(data-label); display: block; margin-bottom: 3px; color: var(--cf-muted); font-family: var(--cf-mono); font-size: 12px; letter-spacing: 0.07em; text-transform: uppercase; }
  .c-control .cf-srow .cf-c-dev { grid-column: 1 / -1; }
  .c-control .cf-srow .cf-c-dev::before { display: none; }
  .c-control .cf-srow .cf-c-act { grid-column: 1 / -1; }
  .c-control .cf-srow .cf-c-act::before { display: none; }
  .c-control .cf-revoke { width: auto; min-width: 160px; min-height: 44px; padding: 0 16px; }
  .c-control .cf-current { padding-left: 13px; }
}
@container (max-width: 860px) {
  .c-control .control-root { grid-template-columns: minmax(0, 1fr); }
  .c-control .cf-rail { flex-direction: row; align-items: center; gap: 8px; padding: 8px 12px; }
  .c-control .cf-brand { padding: 0 4px 0 0; border-bottom: 0; border-right: 1px solid var(--cf-rail-line); }
  .c-control .cf-brand-mark { width: 36px; height: 36px; border-radius: 8px; }
  .c-control .cf-brand-mark svg { width: 22px; height: 22px; }
  .c-control .cf-nav { flex: 1 1 auto; flex-direction: row; gap: 4px; min-width: 0; }
  .c-control .cf-navbtn { flex: 1 1 0; min-width: 0; min-height: 50px; flex-direction: row; gap: 6px; padding: 6px 4px; font-size: 13px; }
  .c-control .cf-navbtn svg { width: 18px; height: 18px; }
  .c-control .cf-navbtn[aria-current="page"]::before { left: 12px; right: 12px; top: auto; bottom: -8px; width: auto; height: 3px; border-radius: 3px 3px 0 0; }
  .c-control .cf-rail-foot { display: none; }
  .c-control .cf-top { padding: 7px 16px; gap: 10px; min-height: 52px; }
  .c-control .cf-wm-sub { display: none; }
  .c-control .cf-top-mid { display: none; }
  .c-control .cf-stage { padding: 20px 16px 30px; }
  .c-control .cf-api-stats { align-self: flex-start; }
  .c-control .cf-route { grid-template-columns: minmax(0, 1fr); gap: 9px; }
  .c-control .cf-route-meta { border-top: 0; padding-top: 0; }
  .c-control .cf-scan-grid { grid-template-columns: minmax(0, 1fr); }
  .c-control .cf-summary { grid-column: auto; display: block; }
  .c-control .cf-sum-head { display: flex; }
  .c-control .cf-sum-main { padding: 15px 16px 14px; display: flex; align-items: center; flex-wrap: wrap; gap: 12px 28px; }
  .c-control .cf-break { flex: 1 1 180px; margin-top: 0; padding-top: 0; border-top: 0; }
  .c-control .cf-next { padding: 13px 16px 0; border-top: 1px solid var(--cf-rail-line); border-left: 0; }
  .c-control .cf-sum-actions { padding: 0 16px; }
  .c-control .cf-sum-actions .cf-btn { width: 100%; }
  .c-control .cf-summary .cf-honest { padding: 0 16px 15px; }
}
@container (max-width: 620px) {
  .c-control .cf-top-right .cf-pill { display: none; }
  .c-control .cf-user-t { display: none; }
  .c-control .cf-user { padding: 4px; min-height: 44px; min-width: 48px; justify-content: center; }
  .c-control .cf-guest { font-size: 12px; }
  .c-control .cf-hero h1 { font-size: clamp(31px, 8.8cqw, 42px); }
  .c-control .cf-lead { font-size: 15.5px; }
  .c-control .cf-hero-actions .cf-btn { flex: 1 1 100%; }
  .c-control .cf-kv > div { flex-basis: 100%; padding-top: 9px; }
  .c-control .cf-kv > div + div { padding-left: 0; border-left: 0; border-top: 1px solid var(--cf-line-2); margin-top: 8px; }
  .c-control .cf-console-head { padding: 11px 14px; }
  .c-control .cf-console-doc { padding: 13px 14px 12px; }
  .c-control .cf-hithead { display: none; }
  .c-control .cf-hit { grid-template-columns: 24px minmax(0, 1fr) auto; padding: 9px 14px; row-gap: 2px; }
  .c-control .cf-hit-id { grid-row: 1; grid-column: 1; }
  .c-control .cf-hit-val { grid-row: 1; grid-column: 2; }
  .c-control .cf-hit-pos { grid-row: 1; grid-column: 3; }
  .c-control .cf-hit-cat { grid-row: 2; grid-column: 2 / -1; font-size: 12.5px; }
  .c-control .cf-console-foot { padding: 11px 14px; }
  .c-control .cf-steps { grid-template-columns: minmax(0, 1fr); }
  .c-control .cf-step + .cf-step { border-left: 0; border-top: 1px solid var(--cf-line-2); }
  .c-control .cf-step:nth-child(3) { border-left: 0; }
  .c-control .cf-flow-head { padding: 14px 16px 12px; }
  .c-control .cf-login-stage { padding-top: 8px; }
  .c-control .cf-access { padding: 22px 20px; }
  .c-control .cf-access h1 { font-size: 29px; }
  .c-control .cf-auth { padding: 22px 20px 22px; }
  .c-control .cf-proto code { font-size: 12px; }
  .c-control .cf-stage.cf-login-stage { padding-left: 0; padding-right: 0; padding-bottom: 24px; }
  .c-control .cf-scan-title h1 { font-size: 27px; }
  .c-control .cf-panel-head { padding: 12px 14px; }
  .c-control .cf-panel-tag { display: none; }
  .c-control .cf-doc { padding: 4px 14px 10px; }
  .c-control .cf-doc-line { grid-template-columns: 22px minmax(0, 1fr); gap: 7px; }
  .c-control .cf-lt { font-size: 15px; }
  .c-control .cf-flist .cf-frow { padding-left: 14px; padding-right: 14px; }
  .c-control .cf-panel-foot { padding: 9px 14px; }
  .c-control .cf-sess-bar { padding: 12px 14px; gap: 10px 18px; border-radius: 10px 10px 0 0; }
  .c-control .cf-srow { grid-template-columns: minmax(0, 1fr); gap: 10px; }
  .c-control .cf-srow .cf-c-dev { grid-column: auto; }
  .c-control .cf-srow .cf-c-act { grid-column: auto; }
  .c-control .cf-revoke { width: 100%; }
  .c-control .cf-api-stats div { padding: 8px 11px; }
  .c-control .cf-agg-head { padding: 12px 14px; }
  .c-control .cf-route { padding: 13px 14px 14px; }
  .c-control .cf-route-meta { grid-template-columns: minmax(0, 1fr); }
  .c-control .cf-pagehead-actions { width: 100%; }
  .c-control .cf-pagehead-actions .cf-btn { width: 100%; }
}
@media (prefers-reduced-motion: reduce) {
  .c-control .cf-live i,
  .c-control .cf-scan-progress i,
  .c-control .cf-navbtn,
  .c-control .cf-btn,
  .c-control .cf-frow,
  .c-control .ent { animation: none !important; transition: none !important; }
  .c-control [data-scan-root].is-scanning .cf-scanline { animation: none !important; opacity: 0; }
}
`;

  function cfIcon(name) {
    var icons = {
      mark: '<path d="M4 9V4h5M15 4h5v5M20 15v5h-5M9 20H4v-5"/><rect x="9" y="9" width="6" height="6" fill="currentColor" stroke="none"/>',
      wm: '<path d="M5 9V5h4M15 5h4v4M19 15v4h-4M9 19H5v-4"/><circle cx="12" cy="12" r="2" fill="currentColor" stroke="none"/>',
      overview: '<rect x="3.5" y="3.5" width="7" height="7" rx="1.2"/><rect x="13.5" y="3.5" width="7" height="7" rx="1.2"/><rect x="3.5" y="13.5" width="7" height="7" rx="1.2"/><rect x="13.5" y="13.5" width="7" height="7" rx="1.2"/>',
      scan: '<path d="M4 8V4h4M16 4h4v4M20 16v4h-4M8 20H4v-4"/><path d="M8 9.5h8M8 12.5h8M8 15.5h5"/>',
      sessions: '<rect x="3" y="4.5" width="18" height="12" rx="2"/><path d="M8.5 20.5h7M12 16.5v4"/>',
      api: '<path d="M9 4.5c-2.3 0-3 1.4-3 3.3v2.3c0 1.5-1 2.2-2 2.4 1 .2 2 .9 2 2.4v2.3c0 1.9.7 3.3 3 3.3M15 4.5c2.3 0 3 1.4 3 3.3v2.3c0 1.5 1 2.2 2 2.4-1 .2-2 .9-2 2.4v2.3c0 1.9-.7 3.3-3 3.3"/>',
      arrow: '<path d="M5 12h14M13.5 6.5 19 12l-5.5 5.5"/>',
      refresh: '<path d="M20 11.5a8 8 0 1 0-2.4 6.3"/><path d="M20 5v6.5h-6.5"/>',
      copy: '<rect x="9" y="9" width="11" height="11" rx="2"/><path d="M5.5 15H5a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1h9a1 1 0 0 1 1 1v.5"/>',
      doc: '<path d="M6.5 3.5h7l4 4v13h-11z"/><path d="M13.5 3.5v4h4M9 12h6M9 15.5h6"/>',
      lock: '<rect x="5" y="10.5" width="14" height="10" rx="2"/><path d="M8 10.5V8a4 4 0 0 1 8 0v2.5"/>',
      desktop: '<rect x="3" y="4.5" width="18" height="12" rx="2"/><path d="M8.5 20.5h7M12 16.5v4"/>',
      phone: '<rect x="7.5" y="2.5" width="9" height="19" rx="2.2"/><path d="M10.5 5.5h3M11 18.5h2"/>',
      laptop: '<rect x="4.5" y="4.5" width="15" height="10.5" rx="1.8"/><path d="M2.5 19h19l-1.5-4h-16z"/>'
    };

    return '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false">' + (icons[name] || '') + '</svg>';
  }

  function cfSwatch(cat) {
    return '<i class="cf-sw cf-sw-' + cat + '" aria-hidden="true"></i>';
  }

  function cfRail(active) {
    var items = [
      ['overview', 'Обзор'],
      ['scan', 'Проверка'],
      ['sessions', 'Сессии'],
      ['api', 'API']
    ];

    return '<aside class="cf-rail" aria-label="Разделы диспетчерской">' +
      '<div class="cf-brand" aria-hidden="true"><span class="cf-brand-mark">' + cfIcon('mark') + '</span></div>' +
      '<nav class="cf-nav" aria-label="Навигация по сценариям">' +
      items.map(function (item) {
        var current = active === item[0] ? ' aria-current="page"' : '';

        return '<button type="button" class="cf-navbtn" data-go="' + item[0] + '"' + current + '>' + cfIcon(item[0]) + '<span>' + item[1] + '</span></button>';
      }).join('') +
      '</nav>' +
      '<div class="cf-rail-foot" aria-hidden="true"><span class="cf-led"></span><span>LOCAL</span></div>' +
      '</aside>';
  }

  function cfTop(ctx, scenario) {
    var crumbs = {
      overview: 'Сводка смены',
      scan: 'Проверка текста',
      sessions: 'Сессии и устройства',
      api: 'Справочник API',
      login: 'Вход в систему'
    };
    var isLogin = scenario === 'login';
    var right = '';

    if (isLogin) {
      right = '<span class="cf-pill cf-pill-warn"><i></i>Доступ не подтверждён</span><span class="cf-guest">гость · демо-вход</span>';
    } else {
      right = '<span class="cf-pill"><i></i>Контур: локальный</span>' +
        '<button type="button" class="cf-user" data-go="login" aria-label="Демо-профиль: ' + ctx.esc(ctx.user.name) + '. Открыть экран входа">' +
        '<span class="cf-av" aria-hidden="true">' + ctx.esc(ctx.user.initials) + '</span>' +
        '<span class="cf-user-t"><b>' + ctx.esc(ctx.user.name) + '</b><em>' + ctx.esc(ctx.user.roleLabel) + ' · демо</em></span>' +
        '</button>';
    }

    return '<header class="cf-top">' +
      '<div class="cf-wordmark"><span class="cf-wm-mark" aria-hidden="true">' + cfIcon('wm') + '</span><span class="cf-wm-name">Анонимайзер</span><span class="cf-wm-sub">Диспетчерская</span></div>' +
      '<div class="cf-top-mid" aria-hidden="true"><span class="cf-top-slash">/</span><span class="cf-top-crumb">' + crumbs[scenario] + '</span></div>' +
      '<div class="cf-top-right">' + right + '</div>' +
      '</header>';
  }

  function cfShell(ctx, scenario, body) {
    var active = ['overview', 'scan', 'sessions', 'api'].indexOf(scenario) >= 0 ? scenario : '';

    return '<div class="control-root">' + cfRail(active) +
      '<div class="cf-main">' + cfTop(ctx, scenario) + body + '</div>' +
      '</div>';
  }

  function renderControlOverview(ctx) {
    var s = ctx.sample;
    var c = demoCounts(ctx);
    var hits = s.findings.map(function (f) {
      return '<li class="cf-hit" data-cat="' + f.cat + '">' +
        '<span class="cf-hit-id">' + ctx.esc(f.id) + '</span>' +
        '<span class="cf-hit-cat">' + cfSwatch(f.cat) + ctx.esc(f.label) + '</span>' +
        '<span class="cf-hit-val">' + ctx.esc(f.value) + '</span>' +
        '<span class="cf-hit-pos">' + f.start + ' · ' + f.length + '</span>' +
        '</li>';
    }).join('');
    var steps = [
      ['01', 'Найти', 'ScanText находит телефоны, почту и ИНН и возвращает точные позиции start и length.', 'ScanText'],
      ['02', 'Проверить', 'Вы видите каждую находку в тексте и решаете, что действительно нужно скрыть.', 'Ревью'],
      ['03', 'Заменить', 'Каждая сущность получает один обратимый маркер: договор читается, связи сохраняются.', 'Маркеры'],
      ['04', 'Вернуть', 'Ответ ИИ приходит с маркерами, а оригиналы встают обратно на свои места.', 'Восстановление']
    ].map(function (step) {
      return '<li class="cf-step"><span class="cf-step-n">' + step[0] + '</span><h3>' + step[1] + '</h3><p>' + step[2] + '</p><span class="cf-step-tag">' + step[3] + '</span></li>';
    }).join('');

    var body = '<main class="cf-stage cf-hub">' +
      '<section class="cf-hero" aria-label="Обзор продукта">' +
      '<div class="cf-hero-copy">' +
      '<p class="cf-eyebrow">Пульт обезличивания · self-hosted</p>' +
      '<h1>Обезличьте документ. <span class="cf-h1-accent">Верните оригинал</span> после ответа ИИ.</h1>' +
      '<p class="cf-lead">Анонимайзер находит телефоны, почту и ИНН, даёт проверить каждую находку и заменяет данные обратимыми маркерами. Всё происходит на вашем сервере.</p>' +
      '<div class="cf-hero-actions">' +
      '<button type="button" class="cf-btn cf-btn-primary" data-go="scan">Проверить документ' + cfIcon('arrow') + '</button>' +
      '<button type="button" class="cf-btn cf-btn-ghost" data-go="login">Войти в систему</button>' +
      '</div>' +
      '<dl class="cf-kv">' +
      '<div><dt>Контур</dt><dd>ваш сервер</dd></div>' +
      '<div><dt>Замена</dt><dd>обратимые маркеры</dd></div>' +
      '<div><dt>Контроль</dt><dd>человек в цикле</dd></div>' +
      '</dl>' +
      '</div>' +
      '<aside class="cf-console" aria-label="Сводка проверки демонстрационного документа">' +
      '<div class="cf-console-head"><h2 class="cf-console-title">Сводка проверки</h2><span class="cf-live"><i></i>готово</span></div>' +
      '<div class="cf-console-doc"><div><span class="cf-mono-label">Документ</span><strong>' + ctx.esc(s.title) + '</strong></div><span class="cf-console-count"><b>' + c.total + '</b>находок</span></div>' +
      '<div class="cf-hithead" aria-hidden="true"><span>ID</span><span>Категория</span><span>Фрагмент</span><span>Старт · длина</span></div>' +
      '<ul class="cf-hits">' + hits + '</ul>' +
      '<div class="cf-console-foot">' +
      '<div class="cf-console-legend"><span>' + cfSwatch('phone') + 'Телефоны <b>' + c.phone + '</b></span><span>' + cfSwatch('email') + 'Почта <b>' + c.email + '</b></span><span>' + cfSwatch('inn') + 'ИНН <b>' + c.inn + '</b></span></div>' +
      '<button type="button" class="cf-linkbtn" data-go="scan">Открыть проверку →</button>' +
      '</div>' +
      '</aside>' +
      '</section>' +
      '<section class="cf-flow" aria-label="Как проходит документ">' +
      '<div class="cf-flow-head"><h2>Как проходит документ</h2><p>Автоматика предлагает — человек подтверждает. Ни шага в облако.</p></div>' +
      '<ol class="cf-steps">' + steps + '</ol>' +
      '</section>' +
      '<p class="cf-hub-foot"><span>Анонимайзер · WebUI</span><span>демо-данные синтетические</span><span>ранняя разработка · обзор интерфейса</span></p>' +
      '</main>';

    return cfShell(ctx, 'overview', body);
  }

  function cfPasswordField(ctx) {
    return '<div class="cf-field">' +
      '<span class="cf-label" aria-hidden="true">Пароль</span>' +
      '<div class="cf-input-row">' +
      '<input name="password" type="password" aria-label="Пароль" value="' + ctx.esc(ctx.demo.password) + '" autocomplete="current-password" spellcheck="false">' +
      '<button type="button" class="cf-reveal" data-action="toggle-password" data-toggle-password aria-pressed="false"><span class="cf-on">Показать</span><span class="cf-off">Скрыть</span></button>' +
      '</div>' +
      '</div>';
  }

  function cfLoginForm(ctx) {
    return '<form class="cf-form" data-demo="login" novalidate>' +
      '<label class="cf-field"><span class="cf-label">Рабочая почта</span><input name="email" type="email" value="' + ctx.esc(ctx.demo.email) + '" autocomplete="username" inputmode="email" spellcheck="false" placeholder="name@company.ru"></label>' +
      cfPasswordField(ctx) +
      '<button type="submit" class="cf-btn cf-btn-primary cf-submit">Войти в систему' + cfIcon('arrow') + '</button>' +
      '<div class="cf-feedback" data-demo="login-feedback" role="status" aria-live="polite"></div>' +
      '</form>';
  }

  function renderControlLogin(ctx) {
    var proto = [
      ['Запрос', 'POST /api/auth/login'],
      ['Защита', 'CSRF · заголовок X-CSRF-TOKEN'],
      ['Ответ', '200 · { id, email, role }'],
      ['Сессия', 'cookie __Host-anonymizer.session']
    ].map(function (row) {
      return '<li><span>' + row[0] + '</span><code>' + ctx.esc(row[1]) + '</code></li>';
    }).join('');

    var body = '<main class="cf-stage cf-login-stage">' +
      '<div class="cf-login-grid">' +
      '<section class="cf-access" aria-label="О доступе">' +
      '<p class="cf-eyebrow cf-eyebrow-light">Доступ к контуру</p>' +
      '<h1>Вход в диспетчерскую</h1>' +
      '<p>Анонимайзер развёрнут на вашем сервере. Учётные данные проверяет ваш контур — внешний сервис в цепочке не участвует.</p>' +
      '<ul class="cf-proto">' + proto + '</ul>' +
      '<p class="cf-access-note">Вход создаёт серверную сессию в защищённой cookie. Пароль хранится только в виде хеша.</p>' +
      '</section>' +
      '<section class="cf-auth" aria-label="Форма входа">' +
      '<div><span class="cf-mono-label">Терминал входа</span><h2>Подтвердите доступ</h2></div>' +
      cfLoginForm(ctx) +
      '<div class="cf-demo"><span class="cf-mono-label">Демо-доступ</span><p>Синтетическая учётная запись уже подставлена в поля. Запрос никуда не отправляется; кнопка «Показать» лишь раскрывает пароль на экране.</p></div>' +
      '<button type="button" class="cf-linkbtn cf-back" data-go="overview">← Вернуться на обзор</button>' +
      '</section>' +
      '</div>' +
      '</main>';

    return cfShell(ctx, 'login', body);
  }

  function cfFindings(ctx) {
    var findings = ctx.sample.findings;

    return findings.map(function (f) {
      return '<li class="cf-frow" data-cat="' + f.cat + '" data-finding-row>' +
        '<span class="cf-fid" aria-hidden="true">' + ctx.esc(f.id) + '</span>' +
        '<div class="cf-fbody">' +
        '<div class="cf-fmain"><code class="cf-fval">' + ctx.esc(f.value) + '</code><span class="cf-fcat">' + cfSwatch(f.cat) + ctx.esc(f.label) + '</span></div>' +
        '<div class="cf-fsub"><span>start ' + f.start + '</span><span>length ' + f.length + '</span><span>enum ' + f.enumValue + '</span></div>' +
        '</div>' +
        '</li>';
    }).join('');
  }

  function renderControlScan(ctx) {
    var s = ctx.sample;
    var c = demoCounts(ctx);
    var rows = lineRows(ctx);
    var docLines = rows.map(function (row) {
      return '<div class="cf-doc-line"><span class="cf-ln" aria-hidden="true">' + row.number + '</span><span class="cf-lt">' + row.html + '</span></div>';
    }).join('');
    var breakdown = categoryOrder().map(function (cat) {
      return '<li class="cf-brk" data-cat="' + cat + '">' + cfSwatch(cat) + '<span>' + ctx.esc(s.categories[cat]) + '</span><b>' + c[cat] + '</b></li>';
    }).join('');

    var filters = '<div class="cf-filters" role="group" aria-label="Фильтр находок по категориям">' +
      '<button type="button" data-scan-filter="all" aria-pressed="true">Все <span>' + c.total + '</span></button>' +
      '<button type="button" data-scan-filter="phone" aria-pressed="false">Телефоны <span>' + c.phone + '</span></button>' +
      '<button type="button" data-scan-filter="email" aria-pressed="false">Почта <span>' + c.email + '</span></button>' +
      '<button type="button" data-scan-filter="inn" aria-pressed="false">ИНН <span>' + c.inn + '</span></button>' +
      '</div>';

    var body = '<main class="cf-stage">' +
      '<div class="cf-scan" data-scan-root>' +
      '<div class="cf-scan-head">' +
      '<div class="cf-scan-title"><p class="cf-eyebrow">Проверка текста · ScanText</p><h1>Рабочий стол проверки</h1></div>' +
      '<div class="cf-scan-meta"><span class="cf-chip"><i class="cf-led-teal"></i>ScanText · CQRS-конвейер</span><span class="cf-chip cf-chip-warn">HTTP-маршрута пока нет</span></div>' +
      '</div>' +
      '<div class="cf-scan-grid">' +
      '<section class="cf-panel cf-docpanel" aria-label="Текст документа">' +
      '<div class="cf-panel-head">' +
      '<div class="cf-ph-title"><span class="cf-doc-ico" aria-hidden="true">' + cfIcon('doc') + '</span><div><h2>' + ctx.esc(s.title) + '</h2><p>' + ctx.esc(s.subtitle) + '</p></div></div>' +
      '<span class="cf-panel-tag">' + pad2(rows.length) + ' строки</span>' +
      '</div>' +
      '<div class="cf-scanline" aria-hidden="true"></div>' +
      '<div class="cf-scan-progress" aria-hidden="true"><i></i>Сканируем текст…</div>' +
      '<div class="cf-doc"><div class="cf-doc-lines">' + docLines + '</div></div>' +
      '<div class="cf-panel-foot"><span>смещения UTF-16 от начала текста</span><span>синтетический документ</span></div>' +
      '</section>' +
      '<section class="cf-panel cf-findings" aria-label="Находки">' +
      '<div class="cf-panel-head cf-panel-head-col">' +
      '<div class="cf-fh-top"><h2>Находки <span class="cf-count">' + c.total + '</span></h2><span class="cf-fh-note">по позиции в тексте</span></div>' +
      filters +
      '</div>' +
      '<ul class="cf-flist">' + cfFindings(ctx) + '</ul>' +
      '<div class="cf-panel-foot"><span class="cf-scope-note"></span><span>Phone 1 · Email 2 · Inn 3</span></div>' +
      '</section>' +
      '<aside class="cf-summary cf-dark" aria-label="Сводка и действия">' +
      '<div class="cf-sum-head"><span class="cf-mono-label">Сводка</span><span class="cf-sum-status"><i></i>проверено</span></div>' +
      '<div class="cf-sum-main">' +
      '<div class="cf-total"><b>' + c.total + '</b><span>находок<br>в тексте</span></div>' +
      '<ul class="cf-break">' + breakdown + '</ul>' +
      '</div>' +
      '<div class="cf-sum-text">' +
      '<div class="cf-next"><span class="cf-mono-label">Что дальше</span><p>Проверьте каждую находку и решите, что скрыть. Затем каждую сущность заменяет один обратимый маркер, а после ответа ИИ оригиналы возвращаются на место.</p></div>' +
      '<div class="cf-sum-actions"><button type="button" class="cf-btn cf-btn-amber cf-rescan" data-action="scan"><span class="cf-rescan-ico" aria-hidden="true">' + cfIcon('refresh') + '</span>Проверить ещё раз</button></div>' +
      '<p class="cf-honest">ScanText — CQRS-сценарий. HTTP-маршрута пока нет: экран показывает работу конвейера, а не обращение к API.</p>' +
      '</div>' +
      '</aside>' +
      '</div>' +
      '</div>' +
      '</main>';

    return cfShell(ctx, 'scan', body);
  }

  function cfDeviceIcon(system) {
    var key = 'desktop';

    if (/iphone|android/i.test(system)) {
      key = 'phone';
    } else if (/mac|macos|книг/i.test(system)) {
      key = 'laptop';
    }

    return cfIcon(key);
  }

  function cfSessionRow(ctx, session, index, isCurrent) {
    var safeId = ctx.esc(String(session.id).slice(0, 8));
    var tag = isCurrent ? '<span class="cf-badge-cur">' + cfIcon('lock') + 'текущая</span>' : '';
    var action = isCurrent
      ? '<span class="cf-you">' + cfIcon('lock') + 'Это вы — не отзывается</span>'
      : '<button type="button" class="cf-revoke" data-action="revoke-session" aria-label="Завершить сессию: ' + ctx.esc(session.device) + ', ' + ctx.esc(session.place) + '">Завершить</button>';
    var tagName = isCurrent ? 'div' : 'article';
    var rowAttr = isCurrent ? '' : ' data-session-row';

    return '<' + tagName + ' class="cf-srow' + (isCurrent ? ' is-current cf-current' : '') + '" role="row"' + rowAttr + '>' +
      '<div class="cf-scell cf-c-dev" role="cell"><div class="cf-dev"><span class="cf-devic" aria-hidden="true">' + cfDeviceIcon(session.system) + '</span><div><span class="cf-devname">' + ctx.esc(session.device) + tag + '</span><span class="cf-devsub">ID ' + safeId + ' · ' + pad2(index + 1) + '</span></div></div></div>' +
      '<div class="cf-scell cf-c-place" role="cell" data-label="Точка входа"><span class="cf-place">' + ctx.esc(session.place) + '</span><span class="cf-ip">' + ctx.esc(session.ip) + '</span></div>' +
      '<div class="cf-scell cf-c-time" role="cell" data-label="Начало · активность"><span class="cf-start">' + ctx.esc(session.createdLabel) + '</span><span class="cf-act">активность: ' + ctx.esc(session.activityLabel) + '</span></div>' +
      '<div class="cf-scell cf-c-exp" role="cell" data-label="Истекает"><span class="cf-exp">' + ctx.esc(session.expiresLabel) + '</span></div>' +
      '<div class="cf-scell cf-c-act" role="cell" data-label="Действие">' + action + '</div>' +
      '</' + tagName + '>';
  }

  function renderControlSessions(ctx) {
    var others = sessionCount(ctx);
    var rows = ctx.sessions.map(function (session, index) {
      return cfSessionRow(ctx, session, index, !!session.current);
    }).join('');
    var body = '<main class="cf-stage" data-sessions-root>' +
      '<header class="cf-pagehead">' +
      '<div><p class="cf-eyebrow">Доступ · сессии</p><h1>Сессии и устройства</h1><p class="cf-lead-sm">' + ctx.sessions.length + ' активные сессии. Текущая помечена — она остаётся, пока вы не выйдете. Остальные устройства можно отозвать по одному или все сразу.</p></div>' +
      '<div class="cf-pagehead-actions"><button type="button" class="cf-btn cf-btn-danger" data-action="revoke-others">Завершить остальные</button></div>' +
      '</header>' +
      '<section class="cf-sessbar-wrap" aria-label="Активные сессии">' +
      '<div class="cf-sess-bar">' +
      '<div class="cf-sess-stat"><span class="cf-mono-label">Активные сессии</span><b>' + ctx.sessions.length + '</b></div>' +
      '<div class="cf-sess-stat"><span class="cf-mono-label">Других устройств</span><b><span data-session-count>' + others + '</span></b></div>' +
      '<p class="cf-feedback cf-sess-feedback" data-demo="sessions-feedback" role="status" aria-live="polite"></p>' +
      '</div>' +
      '<div class="cf-sesstable" role="table" aria-label="Активные сессии и устройства">' +
      '<div class="cf-srow cf-shead" role="row"><span class="cf-scell" role="columnheader">Устройство</span><span class="cf-scell" role="columnheader">Точка входа</span><span class="cf-scell" role="columnheader">Начало · активность</span><span class="cf-scell" role="columnheader">Истекает</span><span class="cf-scell" role="columnheader">Действие</span></div>' +
      rows +
      '</div>' +
      '</section>' +
      '<div class="cf-sess-notes"><p><b>Если устройство вам незнакомо</b>, завершите его сессию и смените пароль: смена пароля атомарно отзывает все активные сессии.</p><button type="button" class="cf-linkbtn" data-go="api">Сессии в справочнике API →</button></div>' +
      '</main>';

    return cfShell(ctx, 'sessions', body);
  }

  function cfRoute(ctx, route) {
    var method = methodKey(route.method);
    var tag = '';

    if (route.tag) {
      tag = '<span class="cf-tag' + (route.group === 'pipeline' ? ' cf-route-tag-cqrs' : '') + '">' + ctx.esc(route.tag) + '</span>';
    }

    var successMono = route.method === 'GET' || route.group === 'health' || route.group === 'pipeline';
    var isCqrs = route.method === 'CQRS';

    return '<article class="cf-route" data-route="' + ctx.esc(route.id) + '">' +
      '<div class="cf-route-key">' +
      '<div class="cf-route-keytop">' +
      '<span class="cf-method cf-m-' + method + '">' + ctx.esc(route.method) + '</span>' +
      '<code class="cf-path">' + ctx.esc(route.path) + '</code>' +
      '</div>' +
      '<button type="button" class="cf-copy" data-action="copy" data-copy="' + ctx.esc(route.path) + '" aria-label="Копировать ' + ctx.esc(isCqrs ? 'имя сценария ' : 'путь ') + ctx.esc(route.path) + '">Копировать</button>' +
      '</div>' +
      '<div class="cf-route-info">' +
      '<h3>' + ctx.esc(route.title) + tag + '</h3>' +
      '<p class="cf-route-note">' + ctx.esc(route.note) + '</p>' +
      '</div>' +
      '<dl class="cf-route-meta">' +
      '<div><dt>Доступ</dt><dd>' + ctx.esc(route.access) + '</dd></div>' +
      '<div><dt>CSRF</dt><dd>' + ctx.esc(route.csrf) + '</dd></div>' +
      '<div><dt>Успех</dt><dd' + (successMono ? ' class="cf-mono-val"' : '') + '>' + ctx.esc(route.success) + '</dd></div>' +
      '<div><dt>Ошибки</dt><dd' + (route.errors !== '—' ? ' class="cf-mono-val"' : '') + '>' + ctx.esc(route.errors) + '</dd></div>' +
      '</dl>' +
      '</article>';
  }

  function renderControlApi(ctx) {
    var api = ctx.api;
    var httpCount = api.httpCount;
    var filterButtons = '<button type="button" data-api-filter="all" aria-pressed="true">Все</button>' +
      api.groups.map(function (group) {
        var count = group.routes.length;

        return '<button type="button" data-api-filter="' + ctx.esc(group.id) + '" aria-pressed="false">' + apiShortLabel(group.id) + ' <span>' + count + '</span></button>';
      }).join('');

    var groups = api.groups.map(function (group, index) {
      var isPipeline = group.id === 'pipeline';
      var unit = isPipeline ? plural(group.routes.length, 'сценарий', 'сценария', 'сценариев') : routeUnit(group.routes.length);

      return '<section class="cf-agg' + (isPipeline ? ' cf-agg-pipeline' : '') + '" data-api-group="' + ctx.esc(group.id) + '" aria-label="' + ctx.esc(group.label) + '">' +
        '<header class="cf-agg-head">' +
        '<div class="cf-agg-title"><span class="cf-agg-idx">' + pad2(index + 1) + '</span><h2>' + ctx.esc(group.label) + '</h2><span class="cf-agg-count">' + group.routes.length + ' ' + unit + '</span></div>' +
        '<p>' + ctx.esc(group.note) + '</p>' +
        '</header>' +
        group.routes.map(function (route) {
          return cfRoute(ctx, route);
        }).join('') +
        '</section>';
    }).join('');

    var body = '<main class="cf-stage">' +
      '<header class="cf-pagehead">' +
      '<div><p class="cf-eyebrow">Справочник · HTTP и CQRS</p><h1>API диспетчерской</h1><p class="cf-lead-sm">' + httpCount + ' HTTP-маршрута и один CQRS-сценарий ScanText. Методы, доступ, CSRF и ответы — как в текущем контуре; условные возможности отмечены прямо в строках.</p></div>' +
      '<div class="cf-api-stats" aria-label="Состав справочника"><div><b>' + httpCount + '</b><span>HTTP</span></div><div><b>' + api.groups.reduce(function (sum, group) { return sum + (group.id === 'pipeline' ? group.routes.length : 0); }, 0) + '</b><span>CQRS</span></div></div>' +
      '</header>' +
      '<div class="cf-api-bar">' +
      '<div class="cf-filters" role="group" aria-label="Фильтр групп маршрутов">' + filterButtons + '</div>' +
      '<span class="cf-api-hint">путь копируется целиком</span>' +
      '</div>' +
      '<div class="cf-api-groups">' + groups + '</div>' +
      '</main>';

    return cfShell(ctx, 'api', body);
  }

  function renderControl(scenario, ctx) {
    if (scenario === 'login') {
      return renderControlLogin(ctx);
    }

    if (scenario === 'scan') {
      return renderControlScan(ctx);
    }

    if (scenario === 'sessions') {
      return renderControlSessions(ctx);
    }

    if (scenario === 'api') {
      return renderControlApi(ctx);
    }

    return renderControlOverview(ctx);
  }

  var CONTROL_CONCEPT = {
    id: 'control',
    group: 'uupm',
    number: 'U1',
    name: 'Диспетчерская',
    latin: 'CONTROL',
    thesis: 'Плотный операторский пульт, в котором документ, находки, доступ и API подчинены одной оболочке.',
    approach: 'Узкий графитовый рельс, верхняя строка состояния и рабочие панели вместо карточек. Холодный туман и белый держат плотность, глубокий бирюзовый — основной контур, янтарный — сигнал внимания. Onest ведёт интерфейс, JetBrains Mono отвечает за координаты, статусы и маршруты.',
    palette: ['#E7EDED', '#111B1D', '#0A5F58', '#F0A11A'],
    fonts: 'Onest · JetBrains Mono',
    render: renderControl
  };

  var CSS_CLEANCOPY = `
.c-cleancopy {
  --cc-desk: #f1ecdf;
  --cc-desk-2: #ebe4d2;
  --cc-paper: #fffdf8;
  --cc-ink: #1b201b;
  --cc-ink-2: #39443a;
  --cc-muted: #5b665a;
  --cc-rule: #d3ccb9;
  --cc-rule-2: #e5dfcf;
  --cc-tea: #0f4a3b;
  --cc-tea-h: #0b3a2e;
  --cc-tea-ink: #0b3a2e;
  --cc-tea-t: #e3ede5;
  --cc-lime: #d5ee72;
  --cc-lime-soft: #edf6c8;
  --cc-sage: #e6eada;
  --cc-sage-2: #d6ddc5;
  --cc-mono: 'JetBrains Mono Variable', monospace;
  --cc-serif: 'Literata Variable', serif;
  --cc-sans: 'Onest Variable', sans-serif;
  font-family: 'Onest Variable', sans-serif;
  font-size: 16px;
  line-height: 1.55;
  color: var(--cc-ink);
  background: var(--cc-desk);
  -webkit-font-smoothing: antialiased;
  text-rendering: optimizeLegibility;
}
.c-cleancopy button { font-family: inherit; cursor: pointer; }
.c-cleancopy button:focus-visible,
.c-cleancopy input:focus-visible { outline: 2px solid var(--cc-tea); outline-offset: 3px; }
.c-cleancopy .cc-root {
  display: flex;
  flex-direction: column;
  min-height: 100%;
  background: radial-gradient(1100px 520px at 88% -6%, #faf6ec 0%, rgba(250, 246, 236, 0) 62%), var(--cc-desk);
  color: var(--cc-ink);
}
.c-cleancopy .cc-kicker {
  display: inline-flex;
  align-items: center;
  gap: 9px;
  color: var(--cc-tea);
  font-family: var(--cc-mono);
  font-size: 12px;
  font-weight: 600;
  letter-spacing: 0.1em;
  line-height: 1.4;
  text-transform: uppercase;
}
.c-cleancopy .cc-kicker::before { content: ""; flex: 0 0 auto; width: 7px; height: 7px; background: var(--cc-lime); border: 1px solid var(--cc-tea); }

/* Шапка */
.c-cleancopy .cc-mast {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 20px;
  padding: 14px clamp(18px, 3.4cqw, 44px);
  border-bottom: 1px solid var(--cc-rule);
  background: rgba(255, 253, 248, 0.55);
}
.c-cleancopy .cc-brand { display: inline-flex; align-items: center; gap: 9px; min-height: 44px; color: var(--cc-ink); text-align: left; }
.c-cleancopy .cc-brand svg { width: 28px; height: 28px; flex: 0 0 auto; color: var(--cc-tea); }
.c-cleancopy .cc-brand b { font-family: var(--cc-serif); font-size: 23px; font-weight: 650; line-height: 1; letter-spacing: -0.012em; }
.c-cleancopy .cc-brand span { padding-left: 9px; border-left: 1px solid var(--cc-rule); color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; letter-spacing: 0.12em; line-height: 1.2; text-transform: uppercase; }
.c-cleancopy .cc-nav { display: flex; align-items: center; gap: 2px; margin-left: auto; }
.c-cleancopy .cc-navbtn {
  position: relative;
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-height: 44px;
  padding: 0 12px;
  border-radius: 3px;
  color: var(--cc-ink-2);
  font-size: 14px;
  font-weight: 500;
  line-height: 1.2;
  text-align: left;
  transition: color 0.16s ease, background-color 0.16s ease;
}
.c-cleancopy .cc-navbtn i { color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; font-style: normal; letter-spacing: 0.03em; }
.c-cleancopy .cc-navbtn:hover { color: var(--cc-ink); background: rgba(15, 74, 59, 0.06); }
.c-cleancopy .cc-navbtn[aria-current="page"] { color: var(--cc-tea); font-weight: 650; }
.c-cleancopy .cc-navbtn[aria-current="page"]::after { content: ""; position: absolute; left: 12px; right: 12px; bottom: 4px; height: 2px; background: var(--cc-tea); }
.c-cleancopy .cc-user { display: inline-flex; align-items: center; gap: 9px; min-height: 44px; padding: 4px 6px 4px 4px; border-radius: 4px; text-align: left; transition: background-color 0.16s ease; }
.c-cleancopy .cc-user:hover { background: var(--cc-paper); }
.c-cleancopy .cc-avatar { display: grid; place-items: center; flex: 0 0 auto; width: 34px; height: 34px; border-radius: 50%; background: var(--cc-tea); color: var(--cc-paper); font-size: 12px; font-weight: 650; letter-spacing: 0.02em; }
.c-cleancopy .cc-user-t { display: flex; flex-direction: column; line-height: 1.2; }
.c-cleancopy .cc-user-t b { color: var(--cc-ink); font-size: 13px; font-weight: 600; }
.c-cleancopy .cc-user-t span { color: var(--cc-muted); font-size: 12px; }
.c-cleancopy .cc-guest { color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; padding: 0 4px; }
.c-cleancopy .cc-enter { display: inline-flex; align-items: center; gap: 8px; min-height: 44px; padding: 0 4px; color: var(--cc-tea); font-size: 14px; font-weight: 600; text-decoration: underline; text-decoration-thickness: 1px; text-underline-offset: 4px; }
.c-cleancopy .cc-enter:hover { color: var(--cc-ink); }
.c-cleancopy .cc-enter svg { width: 16px; height: 16px; }

/* Кнопки, ссылки, обратная связь */
.c-cleancopy .cc-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 9px;
  min-height: 48px;
  padding: 0 22px;
  border: 1px solid transparent;
  border-radius: 3px;
  font-family: var(--cc-sans);
  font-size: 15px;
  font-weight: 600;
  line-height: 1.2;
  letter-spacing: 0.003em;
  text-align: center;
  transition: background-color 0.16s ease, color 0.16s ease, border-color 0.16s ease;
}
.c-cleancopy .cc-btn svg { width: 17px; height: 17px; flex: 0 0 auto; }
.c-cleancopy .cc-btn-solid { background: var(--cc-tea); color: var(--cc-paper); }
.c-cleancopy .cc-btn-solid:hover { background: var(--cc-tea-h); }
.c-cleancopy .cc-btn-line { border-color: var(--cc-ink); color: var(--cc-ink); background: transparent; }
.c-cleancopy .cc-btn-line:hover { background: var(--cc-ink); color: var(--cc-paper); }
.c-cleancopy .cc-btn-line-danger { border-color: var(--cc-tea); color: var(--cc-tea); background: transparent; }
.c-cleancopy .cc-btn-line-danger:hover { background: var(--cc-tea); color: var(--cc-paper); }
.c-cleancopy .cc-textlink {
  display: inline-flex;
  align-items: center;
  align-self: flex-start;
  gap: 6px;
  min-height: 44px;
  color: var(--cc-tea);
  font-size: 14px;
  font-weight: 600;
  line-height: 1.3;
  text-align: left;
  text-decoration: underline;
  text-decoration-thickness: 1px;
  text-underline-offset: 4px;
  transition: color 0.16s ease;
}
.c-cleancopy .cc-textlink:hover { color: var(--cc-ink); }
.c-cleancopy .cc-feedback { font-size: 14px; line-height: 1.55; }
.c-cleancopy [data-demo="login-feedback"]:not(:empty) { display: block; margin-top: 2px; padding: 11px 13px; border-left: 2px solid var(--cc-tea); border-radius: 0 2px 2px 0; background: var(--cc-tea-t); color: var(--cc-tea-ink); font-weight: 500; }
.c-cleancopy .cc-form.has-error [data-demo="login-feedback"]:not(:empty) { border-left-color: #9a3a1a; background: #fbeae0; color: #6f2610; }
.c-cleancopy [data-demo="sessions-feedback"]:not(:empty) { display: block; margin-bottom: 14px; padding: 11px 14px; border-left: 2px solid var(--cc-tea); border-radius: 0 2px 2px 0; background: var(--cc-tea-t); color: var(--cc-tea-ink); font-weight: 500; }
.c-cleancopy .is-error[data-demo="sessions-feedback"]:not(:empty) { border-left-color: #9a3a1a; background: #fbeae0; color: #6f2610; }

/* Выделения и лист */
.c-cleancopy .ent {
  padding: 0 2px;
  margin: 0 -1px;
  background-image: linear-gradient(180deg, transparent 8%, #d7ef7c 8%, #d7ef7c 93%, transparent 93%);
  background-repeat: no-repeat;
  background-position: 0 0;
  background-size: 100% 100%;
  color: var(--cc-ink);
  font-weight: 500;
  box-decoration-break: clone;
  -webkit-box-decoration-break: clone;
  transition: opacity 0.2s ease;
}
.c-cleancopy .cc-sheet-lines { counter-reset: cc-note; }
.c-cleancopy .cc-public .ent { animation: cc-mark 0.85s cubic-bezier(0.25, 0.7, 0.3, 1) 0.18s both; }
.c-cleancopy .cc-sheet-lines .ent::after {
  content: counter(cc-note);
  counter-increment: cc-note;
  display: inline-block;
  margin-left: 2px;
  vertical-align: 0.62em;
  color: var(--cc-tea);
  font-family: var(--cc-mono);
  font-size: 0.72em;
  font-weight: 700;
  letter-spacing: 0;
  line-height: 1;
}

/* ===== Обзор ===== */
.c-cleancopy .cc-land { flex: 1 1 auto; width: 100%; max-width: 1280px; margin: 0 auto; padding: clamp(28px, 3.6cqw, 56px) clamp(18px, 3.4cqw, 44px) 0; }
.c-cleancopy .cc-hero { display: grid; grid-template-columns: minmax(0, 1.02fr) minmax(0, 0.98fr); gap: clamp(24px, 4cqw, 60px); align-items: center; padding-bottom: clamp(34px, 4.4cqw, 64px); }
.c-cleancopy .cc-hero-copy { min-width: 0; }
.c-cleancopy .cc-hero h1 {
  margin-top: 18px;
  font-family: var(--cc-serif);
  font-size: clamp(38px, 5cqw, 66px);
  font-weight: 560;
  line-height: 1.05;
  letter-spacing: -0.026em;
  text-wrap: balance;
}
.c-cleancopy .cc-hero h1 em { padding: 0 0.05em; background: linear-gradient(180deg, transparent 60%, var(--cc-lime) 60%, var(--cc-lime) 94%, transparent 94%); color: var(--cc-tea); font-style: normal; }
.c-cleancopy .cc-lead { margin-top: 18px; max-width: 52ch; color: var(--cc-ink-2); font-size: 17px; line-height: 1.62; }
.c-cleancopy .cc-hero-actions { display: flex; flex-wrap: wrap; gap: 10px 12px; margin-top: 26px; }
.c-cleancopy .cc-hero-note { margin-top: 22px; max-width: 58ch; padding-top: 14px; border-top: 1px solid var(--cc-rule); color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; line-height: 1.7; letter-spacing: 0.01em; }
.c-cleancopy .cc-sheet-wrap { position: relative; min-width: 0; margin: 0; }
.c-cleancopy .cc-sheet-wrap::before { content: ""; position: absolute; inset: 16px 10px -12px 20px; border: 1px solid #c7d0b6; border-radius: 2px; background: var(--cc-sage-2); transform: rotate(1.4deg); }
.c-cleancopy .cc-sheet {
  position: relative;
  border: 1px solid var(--cc-rule);
  border-radius: 2px;
  background: var(--cc-paper);
  box-shadow: 0 1px 0 rgba(255, 255, 255, 0.7) inset, 0 26px 42px -30px rgba(49, 48, 30, 0.42);
}
.c-cleancopy .cc-hero-sheet { padding: clamp(22px, 3cqw, 40px) clamp(20px, 3cqw, 40px) clamp(18px, 2.4cqw, 26px); transform: rotate(-0.6deg); }
.c-cleancopy .cc-sheet-top { display: flex; align-items: center; justify-content: space-between; gap: 12px; padding-bottom: 12px; border-bottom: 1px solid var(--cc-rule); color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; letter-spacing: 0.1em; line-height: 1.4; text-transform: uppercase; }
.c-cleancopy .cc-sheet-title { margin-top: 16px; font-family: var(--cc-serif); font-size: clamp(24px, 2.6cqw, 32px); font-weight: 620; line-height: 1.15; letter-spacing: -0.015em; }
.c-cleancopy .cc-hero-sheet .cc-sheet-lines { margin-top: 16px; font-family: var(--cc-serif); font-size: clamp(16px, 1.36cqw, 18px); line-height: 1.76; color: var(--cc-ink); }
.c-cleancopy .cc-sheet-line + .cc-sheet-line { margin-top: 8px; }
.c-cleancopy .cc-sheet-foot { display: flex; align-items: baseline; justify-content: space-between; flex-wrap: wrap; gap: 6px 14px; margin-top: 18px; padding-top: 12px; border-top: 1px solid var(--cc-rule); color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; line-height: 1.5; }
.c-cleancopy .cc-sheet-foot b { color: var(--cc-tea); font-weight: 600; }
.c-cleancopy .cc-hero-caption { position: relative; max-width: 48ch; margin-top: 24px; padding-left: 15px; border-left: 2px solid var(--cc-lime); color: var(--cc-muted); font-size: 13px; line-height: 1.55; }
.c-cleancopy .cc-hero-caption i { color: var(--cc-tea); font-style: normal; font-weight: 600; }
.c-cleancopy .cc-how { margin-bottom: 40px; padding-top: 24px; border-top: 1px solid var(--cc-ink); }
.c-cleancopy .cc-how-head { display: grid; grid-template-columns: minmax(0, 0.9fr) minmax(0, 1.1fr); gap: 8px 40px; align-items: end; margin-bottom: 22px; }
.c-cleancopy .cc-how-head h2 { margin-top: 8px; font-family: var(--cc-serif); font-size: clamp(26px, 2.7cqw, 36px); font-weight: 600; line-height: 1.12; letter-spacing: -0.016em; text-wrap: balance; }
.c-cleancopy .cc-how-note { color: var(--cc-ink-2); font-size: 15px; line-height: 1.6; max-width: 46ch; padding-bottom: 3px; }
.c-cleancopy .cc-how-list { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 0; list-style: none; margin: 0; padding: 0; border-top: 1px solid var(--cc-rule); }
.c-cleancopy .cc-how-list li { min-width: 0; padding: 20px 26px 8px 0; }
.c-cleancopy .cc-how-list li + li { padding-left: 26px; border-left: 1px solid var(--cc-rule-2); }
.c-cleancopy .cc-how-n { display: inline-flex; align-items: baseline; gap: 8px; color: var(--cc-tea); font-family: var(--cc-serif); font-size: 30px; font-weight: 520; line-height: 1; letter-spacing: -0.02em; }
.c-cleancopy .cc-how-n::after { content: "шаг"; color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; font-weight: 500; letter-spacing: 0.1em; text-transform: uppercase; }
.c-cleancopy .cc-how-list h3 { margin-top: 10px; font-family: var(--cc-serif); font-size: 22px; font-weight: 610; line-height: 1.2; letter-spacing: -0.01em; }
.c-cleancopy .cc-how-list p { margin-top: 8px; color: var(--cc-ink-2); font-size: 14.5px; line-height: 1.6; max-width: 40ch; }
.c-cleancopy .cc-principles { display: flex; flex-wrap: wrap; gap: 8px 0; margin-top: 22px; padding-top: 15px; border-top: 1px solid var(--cc-rule-2); color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; line-height: 1.6; }
.c-cleancopy .cc-principles span { padding: 0 18px; border-left: 1px solid var(--cc-rule); }
.c-cleancopy .cc-principles span:first-child { padding-left: 0; border-left: 0; }
.c-cleancopy .cc-colophon { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 20px; margin-top: auto; padding: 17px clamp(18px, 3.4cqw, 44px); border-top: 1px solid var(--cc-rule); color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; line-height: 1.5; letter-spacing: 0.01em; }

/* ===== Вход ===== */
.c-cleancopy .cc-auth { display: grid; grid-template-columns: minmax(0, 1fr) 292px; gap: 26px clamp(26px, 4cqw, 64px); align-items: start; flex: 1 1 auto; width: 100%; max-width: 1040px; margin: 0 auto; padding: clamp(30px, 4.4cqw, 62px) clamp(18px, 3.4cqw, 44px) 56px; }
.c-cleancopy .cc-auth-main { min-width: 0; }
.c-cleancopy .cc-auth h1 { margin-top: 14px; font-family: var(--cc-serif); font-size: clamp(34px, 4.2cqw, 54px); font-weight: 560; line-height: 1.06; letter-spacing: -0.024em; text-wrap: balance; }
.c-cleancopy .cc-auth-lead { margin-top: 14px; max-width: 46ch; color: var(--cc-ink-2); font-size: 16px; line-height: 1.6; }
.c-cleancopy .cc-auth-sheet { max-width: 520px; margin-top: 26px; padding: clamp(20px, 2.6cqw, 34px); border: 1px solid var(--cc-rule); border-radius: 2px; background: var(--cc-paper); box-shadow: 0 18px 36px -28px rgba(49, 48, 30, 0.4); }
.c-cleancopy .cc-form { display: flex; flex-direction: column; gap: 16px; }
.c-cleancopy .cc-field { display: flex; flex-direction: column; gap: 6px; min-width: 0; }
.c-cleancopy .cc-label { color: var(--cc-ink-2); font-family: var(--cc-mono); font-size: 12px; font-weight: 600; letter-spacing: 0.08em; line-height: 1.4; text-transform: uppercase; }
.c-cleancopy .cc-form input {
  width: 100%;
  height: 52px;
  padding: 0 2px;
  border: 0;
  border-bottom: 1.5px solid #98a390;
  border-radius: 0;
  background: transparent;
  color: var(--cc-ink);
  font-family: var(--cc-sans);
  font-size: 17px;
  line-height: 1.2;
  transition: border-color 0.16s ease, background-color 0.16s ease;
}
.c-cleancopy .cc-form input::placeholder { color: #778273; }
.c-cleancopy .cc-form input:focus { outline: none; border-bottom-color: var(--cc-tea); background: rgba(15, 74, 59, 0.04); }
.c-cleancopy .cc-form input:focus-visible { outline: 2px solid var(--cc-tea); outline-offset: 3px; }
.c-cleancopy .cc-passrow { display: flex; align-items: flex-end; gap: 10px; }
.c-cleancopy .cc-passrow .cc-field { flex: 1 1 auto; }
.c-cleancopy .cc-reveal { flex: 0 0 auto; min-width: 92px; min-height: 52px; padding: 0 10px; border-bottom: 1.5px solid #98a390; color: var(--cc-tea); font-size: 13px; font-weight: 600; line-height: 1.2; text-align: center; transition: color 0.16s ease, border-color 0.16s ease, background-color 0.16s ease; }
.c-cleancopy .cc-reveal:hover { color: var(--cc-ink); border-bottom-color: var(--cc-ink); background: rgba(15, 74, 59, 0.05); }
.c-cleancopy .cc-reveal[aria-pressed="true"] { color: var(--cc-paper); background: var(--cc-tea); border-bottom-color: var(--cc-tea); }
.c-cleancopy .cc-reveal .cc-off { display: none; }
.c-cleancopy .cc-reveal[aria-pressed="true"] .cc-on { display: none; }
.c-cleancopy .cc-reveal[aria-pressed="true"] .cc-off { display: inline; }
.c-cleancopy .cc-wide { width: 100%; min-height: 52px; margin-top: 4px; }
.c-cleancopy .cc-form.has-error input { border-bottom-color: #a23d1c; background: #fff8f2; }
.c-cleancopy .cc-form.has-error .cc-label { color: #7c2b12; }
.c-cleancopy .cc-form.has-error .cc-reveal { border-bottom-color: #a23d1c; }
.c-cleancopy .cc-form.is-success input { border-bottom-color: var(--cc-tea); }
.c-cleancopy .cc-form.is-loading .cc-submit { opacity: 0.86; cursor: progress; }
.c-cleancopy .cc-form.is-loading .cc-submit::before { content: ""; flex: 0 0 auto; width: 14px; height: 14px; border: 2px solid rgba(255, 253, 248, 0.4); border-top-color: var(--cc-paper); border-radius: 50%; animation: cc-spin 0.7s linear infinite; }
.c-cleancopy .cc-auth-aside { display: flex; flex-direction: column; gap: 20px; padding-top: 78px; min-width: 0; }
.c-cleancopy .cc-note { padding-top: 12px; border-top: 1px solid var(--cc-rule); }
.c-cleancopy .cc-note .cc-kicker { color: var(--cc-ink-2); font-size: 12px; }
.c-cleancopy .cc-note .cc-kicker::before { width: 6px; height: 6px; background: transparent; border-color: var(--cc-ink-2); }
.c-cleancopy .cc-note p { margin-top: 7px; color: var(--cc-ink-2); font-size: 14px; line-height: 1.6; }

/* ===== Проверка текста ===== */
.c-cleancopy .cc-work { flex: 1 1 auto; width: 100%; max-width: 1320px; margin: 0 auto; padding: clamp(22px, 3cqw, 38px) clamp(16px, 3.2cqw, 44px) 44px; }
.c-cleancopy .cc-work-head { display: flex; align-items: flex-end; justify-content: space-between; flex-wrap: wrap; gap: 12px 24px; margin-bottom: clamp(18px, 2.4cqw, 28px); }
.c-cleancopy .cc-work-head h1 { margin-top: 8px; font-family: var(--cc-serif); font-size: clamp(30px, 3.4cqw, 44px); font-weight: 580; line-height: 1.06; letter-spacing: -0.022em; }
.c-cleancopy .cc-work-honest { display: inline-flex; align-items: center; gap: 7px; max-width: 100%; min-height: 28px; padding: 3px 10px; border: 1px solid var(--cc-rule); border-radius: 2px; background: rgba(255, 253, 248, 0.55); color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; line-height: 1.4; }
.c-cleancopy .cc-work-honest::before { content: ""; flex: 0 0 auto; width: 6px; height: 6px; border-radius: 50%; background: var(--cc-tea); }
.c-cleancopy .cc-work-grid { display: grid; grid-template-columns: minmax(0, 1fr) minmax(296px, 360px); gap: clamp(22px, 3cqw, 46px); align-items: start; }
.c-cleancopy .cc-desk { min-width: 0; padding: clamp(12px, 1.8cqw, 24px); border: 1px solid var(--cc-sage-2); border-radius: 3px; background: var(--cc-sage); }
.c-cleancopy .cc-paper { position: relative; overflow: hidden; padding: clamp(22px, 3.1cqw, 44px) clamp(18px, 3.1cqw, 46px) clamp(18px, 2.4cqw, 28px); border: 1px solid var(--cc-rule-2); border-radius: 2px; background: var(--cc-paper); box-shadow: 0 22px 36px -30px rgba(46, 46, 28, 0.42); }
.c-cleancopy .cc-paper-head { display: flex; align-items: flex-start; justify-content: space-between; flex-wrap: wrap; gap: 10px 24px; padding-bottom: 14px; border-bottom: 1px solid var(--cc-rule); }
.c-cleancopy .cc-paper-head h2 { margin-top: 6px; font-family: var(--cc-serif); font-size: clamp(24px, 2.5cqw, 32px); font-weight: 620; line-height: 1.12; letter-spacing: -0.015em; }
.c-cleancopy .cc-paper-sub { margin-top: 5px; color: var(--cc-muted); font-size: 13px; line-height: 1.45; }
.c-cleancopy .cc-paper-meta { flex: 0 0 auto; color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; line-height: 1.65; text-align: right; }
.c-cleancopy .cc-scan-lines { margin-top: 8px; }
.c-cleancopy .cc-srow { display: grid; grid-template-columns: 30px minmax(0, 1fr); gap: 12px; padding: 11px 0; border-bottom: 1px dashed var(--cc-rule-2); }
.c-cleancopy .cc-srow:last-child { padding-bottom: 6px; border-bottom: 0; }
.c-cleancopy .cc-lineno { padding-top: 8px; color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; letter-spacing: 0.04em; line-height: 1.4; user-select: none; }
.c-cleancopy .cc-linetext { max-width: 68ch; color: var(--cc-ink); font-family: var(--cc-serif); font-size: clamp(17px, 1.5cqw, 19.5px); font-weight: 400; line-height: 1.76; overflow-wrap: break-word; }
.c-cleancopy .cc-paper-foot { display: flex; justify-content: space-between; flex-wrap: wrap; gap: 6px 18px; margin-top: 10px; padding-top: 12px; border-top: 1px solid var(--cc-rule); color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; line-height: 1.5; }
.c-cleancopy .cc-paper-foot b { color: var(--cc-tea); font-weight: 600; }
.c-cleancopy .cc-scanbar { position: absolute; left: 0; right: 0; top: 0; height: 3px; opacity: 0; pointer-events: none; background: linear-gradient(90deg, transparent, var(--cc-tea), var(--cc-lime), var(--cc-tea), transparent); }
.c-cleancopy .cc-scan-progress { display: none; position: absolute; top: 74px; right: 14px; z-index: 3; align-items: center; gap: 7px; padding: 6px 10px; border-radius: 2px; background: var(--cc-ink); color: var(--cc-lime); font-family: var(--cc-mono); font-size: 12px; line-height: 1.3; box-shadow: 0 6px 16px rgba(27, 32, 27, 0.2); }
.c-cleancopy .cc-scan-progress i { width: 6px; height: 6px; border-radius: 50%; background: var(--cc-lime); animation: cc-blink 0.8s ease-in-out infinite; }
.c-cleancopy .cc-work-grid.is-scanning .cc-scanbar { opacity: 1; animation: cc-sweep 0.9s linear infinite alternate; }
.c-cleancopy .cc-work-grid.is-scanning .cc-scan-progress { display: inline-flex; }
.c-cleancopy .cc-work-grid.is-scanning [data-action="scan"] { cursor: progress; }
.c-cleancopy .cc-work-grid.is-scanning [data-action="scan"]::before { content: ""; flex: 0 0 auto; width: 14px; height: 14px; border: 2px solid rgba(255, 253, 248, 0.4); border-top-color: var(--cc-paper); border-radius: 50%; animation: cc-spin 0.7s linear infinite; }
.c-cleancopy .cc-work-grid.is-scanning .cc-rescan-ico { display: none; }
.c-cleancopy .cc-side { min-width: 0; padding-top: 16px; border-top: 2px solid var(--cc-ink); }
.c-cleancopy .cc-side-head { display: flex; align-items: flex-start; justify-content: space-between; flex-wrap: wrap; gap: 8px 16px; }
.c-cleancopy .cc-side-title { min-width: 0; }
.c-cleancopy .cc-side-count { display: flex; align-items: baseline; gap: 10px; margin-top: 8px; }
.c-cleancopy .cc-side-count b { color: var(--cc-tea); font-family: var(--cc-serif); font-size: 46px; font-weight: 560; line-height: 0.9; letter-spacing: -0.03em; }
.c-cleancopy .cc-side-count span { color: var(--cc-ink-2); font-size: 13px; line-height: 1.35; }
.c-cleancopy .cc-side-total { align-self: flex-end; color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; line-height: 1.5; text-align: right; }
.c-cleancopy .cc-side-filters { display: flex; flex-wrap: wrap; gap: 0 4px; margin-top: 14px; border-bottom: 1px solid var(--cc-rule); }
.c-cleancopy .cc-side-filters button { display: inline-flex; align-items: center; gap: 6px; min-height: 44px; margin-bottom: -1px; padding: 0 10px; border-bottom: 2px solid transparent; color: var(--cc-muted); font-size: 13px; font-weight: 500; line-height: 1.2; transition: color 0.15s ease, border-color 0.15s ease; }
.c-cleancopy .cc-side-filters button:first-child { padding-left: 0; }
.c-cleancopy .cc-side-filters button:hover { color: var(--cc-ink); }
.c-cleancopy .cc-side-filters button[aria-pressed="true"] { color: var(--cc-ink); font-weight: 650; border-bottom-color: var(--cc-tea); }
.c-cleancopy .cc-side-filters button span { color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; }
.c-cleancopy .cc-scope-note { display: block; margin-top: 10px; color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; line-height: 1.5; }
.c-cleancopy .cc-scope-note::after { content: "Показаны все находки"; }
.c-cleancopy .filter-phone .cc-scope-note::after { content: "Показаны только телефоны"; }
.c-cleancopy .filter-email .cc-scope-note::after { content: "Показана только эл. почта"; }
.c-cleancopy .filter-inn .cc-scope-note::after { content: "Показан только ИНН"; }
.c-cleancopy .filter-phone .ent:not(.ent-phone),
.c-cleancopy .filter-email .ent:not(.ent-email),
.c-cleancopy .filter-inn .ent:not(.ent-inn) { opacity: 0.2; background-image: none; }
.c-cleancopy .filter-phone .cc-finding:not([data-cat="phone"]),
.c-cleancopy .filter-email .cc-finding:not([data-cat="email"]),
.c-cleancopy .filter-inn .cc-finding:not([data-cat="inn"]) { display: none; }
.c-cleancopy .cc-findings { list-style: none; margin: 8px 0 0; padding: 0; }
.c-cleancopy .cc-finding { display: grid; grid-template-columns: 32px minmax(0, 1fr); gap: 10px; padding: 13px 4px 14px 0; border-bottom: 1px solid var(--cc-rule-2); }
.c-cleancopy .cc-fnum { padding-top: 2px; color: var(--cc-tea); font-family: var(--cc-serif); font-size: 15px; font-weight: 600; line-height: 1.3; }
.c-cleancopy .cc-fbody { min-width: 0; }
.c-cleancopy .cc-ftop { display: flex; align-items: baseline; justify-content: space-between; flex-wrap: wrap; gap: 4px 12px; }
.c-cleancopy .cc-fcat { color: var(--cc-ink); font-size: 13px; font-weight: 650; letter-spacing: 0.005em; }
.c-cleancopy .cc-fcoord { color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; line-height: 1.4; }
.c-cleancopy .cc-fval { display: block; margin-top: 4px; color: var(--cc-ink); font-family: var(--cc-mono); font-size: 13.5px; font-weight: 500; line-height: 1.45; overflow-wrap: anywhere; }
.c-cleancopy .cc-fline { display: block; margin-top: 4px; color: var(--cc-muted); font-size: 12px; line-height: 1.4; }
.c-cleancopy .cc-side-next { margin-top: 20px; }
.c-cleancopy .cc-next-text { color: var(--cc-ink-2); font-size: 14px; line-height: 1.62; }
.c-cleancopy .cc-next-text b { color: var(--cc-ink); font-weight: 650; }
.c-cleancopy .cc-side-next .cc-btn { margin-top: 14px; }
.c-cleancopy .cc-honest { margin-top: 12px; color: var(--cc-muted); font-size: 12px; line-height: 1.55; }

/* ===== Сессии ===== */
.c-cleancopy .cc-journal { flex: 1 1 auto; width: 100%; max-width: 1180px; margin: 0 auto; padding: clamp(26px, 3.4cqw, 46px) clamp(18px, 3.2cqw, 44px) 48px; }
.c-cleancopy .cc-journal-head { display: flex; align-items: flex-end; justify-content: space-between; flex-wrap: wrap; gap: 18px 28px; padding-bottom: 20px; border-bottom: 1px solid var(--cc-ink); }
.c-cleancopy .cc-journal-head > div:first-child { min-width: 0; }
.c-cleancopy .cc-journal-head h1 { margin-top: 10px; font-family: var(--cc-serif); font-size: clamp(32px, 3.6cqw, 48px); font-weight: 570; line-height: 1.05; letter-spacing: -0.024em; }
.c-cleancopy .cc-journal-head .cc-lead { margin-top: 10px; max-width: 56ch; font-size: 15.5px; line-height: 1.6; }
.c-cleancopy .cc-journal-sum { display: flex; align-items: flex-end; flex-wrap: wrap; gap: 14px 22px; }
.c-cleancopy .cc-jcount { display: flex; flex-direction: column; gap: 6px; }
.c-cleancopy .cc-jcount .cc-kicker { color: var(--cc-muted); font-size: 12px; }
.c-cleancopy .cc-jcount .cc-kicker::before { display: none; }
.c-cleancopy .cc-jcount b { color: var(--cc-tea); font-family: var(--cc-serif); font-size: 46px; font-weight: 580; line-height: 0.9; letter-spacing: -0.02em; }
.c-cleancopy .cc-ledger { margin-top: 8px; }
.c-cleancopy .cc-lrow { display: grid; grid-template-columns: 38px minmax(160px, 0.92fr) minmax(0, 1.55fr) auto; gap: 8px 22px; align-items: start; padding: 20px 12px 20px 4px; border-bottom: 1px solid var(--cc-rule); }
.c-cleancopy .cc-lhead { padding-top: 11px; padding-bottom: 11px; border-bottom: 1px solid var(--cc-rule); color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; letter-spacing: 0.1em; line-height: 1.4; text-transform: uppercase; }
.c-cleancopy .cc-lhead span { grid-row: 1; }
.c-cleancopy .cc-lhead span:last-child { grid-column: 4; text-align: right; }
.c-cleancopy .cc-lrow:not(.cc-lhead):not(.is-current):hover { background: rgba(255, 253, 248, 0.55); }
.c-cleancopy .cc-lrow.is-current { background: linear-gradient(90deg, rgba(223, 236, 220, 0.9), rgba(255, 253, 248, 0.25)); box-shadow: inset 2px 0 0 var(--cc-tea); }
.c-cleancopy .cc-lnum { padding-top: 2px; color: var(--cc-tea); font-family: var(--cc-serif); font-size: 15px; font-weight: 600; line-height: 1.4; }
.c-cleancopy .cc-ldev { min-width: 0; }
.c-cleancopy .cc-ldev-name { display: flex; align-items: center; flex-wrap: wrap; gap: 6px 8px; color: var(--cc-ink); font-family: var(--cc-serif); font-size: 21px; font-weight: 600; line-height: 1.2; letter-spacing: -0.01em; }
.c-cleancopy .cc-badge-cur { display: inline-flex; align-items: center; padding: 3px 7px; border-radius: 2px; background: var(--cc-tea); color: var(--cc-paper); font-family: var(--cc-mono); font-size: 12px; font-weight: 500; letter-spacing: 0.06em; line-height: 1; text-transform: uppercase; }
.c-cleancopy .cc-ldev-sub { display: block; margin-top: 6px; color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; line-height: 1.5; overflow-wrap: anywhere; }
.c-cleancopy .cc-lmeta { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 8px 16px; margin: 0; min-width: 0; }
.c-cleancopy .cc-lmeta > div { min-width: 0; }
.c-cleancopy .cc-lmeta dt { color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; letter-spacing: 0.07em; line-height: 1.4; text-transform: uppercase; }
.c-cleancopy .cc-lmeta dd { margin: 3px 0 0; color: var(--cc-ink); font-size: 13px; line-height: 1.45; overflow-wrap: anywhere; }
.c-cleancopy .cc-lmeta dd.cc-mono-val { font-family: var(--cc-mono); font-size: 12px; }
.c-cleancopy .cc-lact { display: flex; align-items: center; justify-content: flex-end; min-height: 44px; }
.c-cleancopy .cc-revoke { display: inline-flex; align-items: center; justify-content: center; min-height: 44px; padding: 0 16px; border: 1px solid #b3bdab; border-radius: 3px; background: transparent; color: var(--cc-ink); font-family: var(--cc-sans); font-size: 13px; font-weight: 600; line-height: 1.2; transition: background-color 0.15s ease, color 0.15s ease, border-color 0.15s ease; }
.c-cleancopy .cc-revoke:hover { background: var(--cc-tea); border-color: var(--cc-tea); color: var(--cc-paper); }
.c-cleancopy .cc-you-note { max-width: 150px; color: var(--cc-tea); font-family: var(--cc-mono); font-size: 12px; letter-spacing: 0.02em; line-height: 1.45; text-align: right; }
.c-cleancopy .cc-lrow.is-revoked { opacity: 0.42; background: #f4efe1; }
.c-cleancopy .cc-lrow.is-revoked .cc-ldev-name { text-decoration: line-through; }
.c-cleancopy .cc-lrow.is-revoked .cc-revoke { pointer-events: none; }
.c-cleancopy .cc-journal-foot { display: flex; align-items: flex-start; justify-content: space-between; flex-wrap: wrap; gap: 10px 24px; margin-top: 18px; }
.c-cleancopy .cc-journal-foot p { max-width: 64ch; color: var(--cc-ink-2); font-size: 13.5px; line-height: 1.6; }
.c-cleancopy .cc-journal-foot b { color: var(--cc-ink); font-weight: 650; }

/* ===== API ===== */
.c-cleancopy .cc-ref { flex: 1 1 auto; width: 100%; max-width: 1180px; margin: 0 auto; padding: clamp(26px, 3.4cqw, 46px) clamp(18px, 3.2cqw, 44px) 48px; }
.c-cleancopy .cc-ref-head { display: flex; align-items: flex-end; justify-content: space-between; flex-wrap: wrap; gap: 18px 32px; padding-bottom: 20px; border-bottom: 1px solid var(--cc-ink); }
.c-cleancopy .cc-ref-head > div:first-child { min-width: 0; }
.c-cleancopy .cc-ref-head h1 { margin-top: 10px; font-family: var(--cc-serif); font-size: clamp(32px, 3.6cqw, 48px); font-weight: 570; line-height: 1.05; letter-spacing: -0.024em; }
.c-cleancopy .cc-ref-lead { margin-top: 10px; max-width: 58ch; color: var(--cc-ink-2); font-size: 15.5px; line-height: 1.6; }
.c-cleancopy .cc-ref-stats { display: flex; gap: 26px; }
.c-cleancopy .cc-ref-stats div { display: flex; flex-direction: column; gap: 5px; }
.c-cleancopy .cc-ref-stats span { color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; letter-spacing: 0.1em; text-transform: uppercase; }
.c-cleancopy .cc-ref-stats b { color: var(--cc-tea); font-family: var(--cc-serif); font-size: 40px; font-weight: 570; line-height: 0.9; letter-spacing: -0.02em; }
.c-cleancopy .cc-ref-filters { display: flex; flex-wrap: wrap; gap: 0 4px; margin-top: 6px; border-bottom: 1px solid var(--cc-rule); }
.c-cleancopy .cc-ref-filters button { display: inline-flex; align-items: center; justify-content: center; gap: 6px; min-height: 44px; min-width: 44px; margin-bottom: -1px; padding: 0 12px; border-bottom: 2px solid transparent; color: var(--cc-muted); font-size: 13.5px; font-weight: 500; line-height: 1.2; text-align: left; transition: color 0.15s ease, border-color 0.15s ease; }
.c-cleancopy .cc-ref-filters button:first-child { padding-left: 10px; }
.c-cleancopy .cc-ref-filters button:hover { color: var(--cc-ink); }
.c-cleancopy .cc-ref-filters button[aria-pressed="true"] { color: var(--cc-ink); font-weight: 650; border-bottom-color: var(--cc-tea); }
.c-cleancopy .cc-ref-filters button span { color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; }
.c-cleancopy .cc-ref-groups { display: flex; flex-direction: column; gap: 34px; margin-top: 26px; }
.c-cleancopy .cc-ref-group { min-width: 0; }
.c-cleancopy .cc-ref-ghead { display: flex; align-items: flex-start; flex-wrap: wrap; gap: 10px 14px; padding-bottom: 12px; border-bottom: 1px solid var(--cc-rule); }
.c-cleancopy .cc-ref-gidx { display: grid; place-items: center; flex: 0 0 auto; width: 30px; height: 30px; border: 1px solid var(--cc-ink); border-radius: 50%; color: var(--cc-ink); font-family: var(--cc-mono); font-size: 12px; font-weight: 600; line-height: 1; }
.c-cleancopy .cc-ref-gtitle { min-width: 0; flex: 1 1 220px; }
.c-cleancopy .cc-ref-ghead h2 { font-family: var(--cc-serif); font-size: clamp(23px, 2.2cqw, 28px); font-weight: 610; line-height: 1.15; letter-spacing: -0.012em; }
.c-cleancopy .cc-ref-ghead p { margin-top: 4px; max-width: 84ch; color: var(--cc-ink-2); font-size: 13.5px; line-height: 1.55; }
.c-cleancopy .cc-ref-gcount { align-self: center; color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; letter-spacing: 0.02em; line-height: 1.4; white-space: nowrap; }
.c-cleancopy .cc-rrow { display: grid; grid-template-columns: minmax(0, 0.84fr) minmax(0, 1.16fr); gap: 10px clamp(20px, 3cqw, 44px); padding: 18px 0 19px; border-bottom: 1px solid var(--cc-rule-2); }
.c-cleancopy .cc-rkey { min-width: 0; }
.c-cleancopy .cc-rkey-top { display: flex; align-items: flex-start; flex-wrap: wrap; gap: 7px 9px; }
.c-cleancopy .cc-mth { display: inline-flex; align-items: center; justify-content: center; flex: 0 0 auto; min-width: 56px; height: 22px; padding: 0 7px; border: 1px solid transparent; border-radius: 2px; font-family: var(--cc-mono); font-size: 12px; font-weight: 700; letter-spacing: 0.06em; line-height: 1; }
.c-cleancopy .cc-mth-get { border-color: #9bb9a8; background: #eef4ee; color: var(--cc-tea); }
.c-cleancopy .cc-mth-post { background: var(--cc-ink); color: var(--cc-paper); }
.c-cleancopy .cc-mth-delete { border-color: #ddc0a0; background: #f2e3cf; color: #74310f; }
.c-cleancopy .cc-mth-html { border-color: #b9b7a6; background: transparent; color: var(--cc-ink-2); }
.c-cleancopy .cc-mth-cqrs { background: var(--cc-tea); color: var(--cc-paper); }
.c-cleancopy .cc-rpath { color: var(--cc-ink); font-family: var(--cc-mono); font-size: 13px; font-weight: 600; line-height: 22px; overflow-wrap: anywhere; }
.c-cleancopy .cc-copy { display: inline-flex; align-items: center; gap: 6px; min-height: 44px; margin-top: 2px; padding: 0 2px; color: var(--cc-tea); font-family: var(--cc-sans); font-size: 12.5px; font-weight: 600; line-height: 1.2; text-align: left; text-decoration: underline; text-decoration-thickness: 1px; text-underline-offset: 4px; }
.c-cleancopy .cc-copy:hover { color: var(--cc-ink); }
.c-cleancopy .cc-copy svg { width: 13px; height: 13px; flex: 0 0 auto; }
.c-cleancopy .cc-rinfo { min-width: 0; }
.c-cleancopy .cc-rinfo h3 { display: flex; align-items: center; flex-wrap: wrap; gap: 6px 9px; color: var(--cc-ink); font-family: var(--cc-serif); font-size: clamp(19px, 1.7cqw, 22px); font-weight: 600; line-height: 1.22; letter-spacing: -0.008em; }
.c-cleancopy .cc-tag { display: inline-flex; align-items: center; min-height: 21px; padding: 0 7px; border: 1px solid var(--cc-rule); border-radius: 2px; background: var(--cc-sage); color: var(--cc-ink-2); font-family: var(--cc-mono); font-size: 12px; font-weight: 500; letter-spacing: 0.01em; line-height: 1.2; }
.c-cleancopy .cc-tag-cqrs { border-color: var(--cc-ink); background: var(--cc-ink); color: var(--cc-paper); }
.c-cleancopy .cc-rnote { margin-top: 6px; max-width: 66ch; color: var(--cc-ink-2); font-size: 13.5px; line-height: 1.55; }
.c-cleancopy .cc-rmeta { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 9px 20px; margin: 12px 0 0; padding-top: 10px; border-top: 1px dashed var(--cc-rule); }
.c-cleancopy .cc-rmeta dt { color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; letter-spacing: 0.08em; line-height: 1.4; text-transform: uppercase; }
.c-cleancopy .cc-rmeta dd { margin: 2px 0 0; color: var(--cc-ink); font-size: 12.5px; line-height: 1.5; overflow-wrap: anywhere; }
.c-cleancopy .cc-rmeta dd.cc-mono-val { font-family: var(--cc-mono); font-size: 12px; }
.c-cleancopy .cc-ref-outro { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 8px 24px; margin-top: 30px; padding-top: 16px; border-top: 1px solid var(--cc-ink); color: var(--cc-muted); font-family: var(--cc-mono); font-size: 12px; line-height: 1.6; }

@keyframes cc-spin { to { transform: rotate(360deg); } }
@keyframes cc-blink { 0%, 100% { opacity: 1; } 50% { opacity: 0.3; } }
@keyframes cc-sweep { from { top: 0; } to { top: calc(100% - 3px); } }
@keyframes cc-mark { from { background-size: 0% 100%; } to { background-size: 100% 100%; } }

@container (max-width: 1000px) {
  .c-cleancopy .cc-how-head { grid-template-columns: minmax(0, 1fr); gap: 6px; }
}
@container (max-width: 960px) {
  .c-cleancopy .cc-hero { grid-template-columns: minmax(0, 1fr); gap: 30px; }
  .c-cleancopy .cc-sheet-wrap { max-width: 640px; }
  .c-cleancopy .cc-hero-sheet { transform: none; }
  .c-cleancopy .cc-work-grid { grid-template-columns: minmax(0, 1fr); gap: 26px; }
  .c-cleancopy .cc-side { max-width: 720px; }
  .c-cleancopy .cc-auth { grid-template-columns: minmax(0, 1fr); max-width: 640px; }
  .c-cleancopy .cc-auth-aside { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px 24px; padding-top: 18px; border-top: 1px solid var(--cc-rule); }
  .c-cleancopy .cc-auth-aside .cc-textlink { grid-column: 1 / -1; }
  .c-cleancopy .cc-rrow { grid-template-columns: minmax(0, 1fr); gap: 6px; }
  .c-cleancopy .cc-copy { margin-top: 0; }
  .c-cleancopy .cc-lhead { display: none; }
  .c-cleancopy .cc-lrow { grid-template-columns: 34px minmax(0, 1fr) auto; gap: 10px 14px; padding: 18px 4px; }
  .c-cleancopy .cc-lnum { grid-column: 1; grid-row: 1; }
  .c-cleancopy .cc-ldev { grid-column: 2; grid-row: 1; }
  .c-cleancopy .cc-lact { grid-column: 3; grid-row: 1; }
  .c-cleancopy .cc-lmeta { grid-column: 2 / -1; grid-row: 2; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 9px 20px; }
}
@container (max-width: 820px) {
  .c-cleancopy .cc-how-list { grid-template-columns: minmax(0, 1fr); }
  .c-cleancopy .cc-how-list li { padding: 18px 0 16px; }
  .c-cleancopy .cc-how-list li + li { padding-left: 0; border-left: 0; border-top: 1px solid var(--cc-rule-2); }
  .c-cleancopy .cc-how-list p { max-width: 58ch; }
  .c-cleancopy .cc-principles { flex-direction: column; gap: 4px; }
  .c-cleancopy .cc-principles span { padding: 0; border-left: 0; }
  .c-cleancopy .cc-ref-gcount { margin-left: 0; }
}
@container (max-width: 760px) {
  .c-cleancopy .cc-mast { padding: 10px 16px 8px; gap: 6px 12px; }
  .c-cleancopy .cc-brand { order: 1; }
  .c-cleancopy .cc-brand b { font-size: 21px; }
  .c-cleancopy .cc-user, .c-cleancopy .cc-guest, .c-cleancopy .cc-enter { order: 2; margin-left: auto; }
  .c-cleancopy .cc-user-t { display: none; }
  .c-cleancopy .cc-user { padding: 4px; min-height: 44px; min-width: 46px; justify-content: center; }
  .c-cleancopy .cc-nav { order: 3; width: 100%; margin-left: 0; gap: 0; padding-top: 4px; border-top: 1px solid var(--cc-rule-2); }
  .c-cleancopy .cc-navbtn { flex: 1 1 0; justify-content: center; padding: 0 4px; min-height: 46px; font-size: 13.5px; }
  .c-cleancopy .cc-navbtn[aria-current="page"]::after { left: 18%; right: 18%; bottom: 4px; }
  .c-cleancopy .cc-land { padding: 26px 16px 0; }
  .c-cleancopy .cc-hero { gap: 26px; padding-bottom: 30px; }
  .c-cleancopy .cc-hero h1 { font-size: clamp(33px, 9.4cqw, 44px); }
  .c-cleancopy .cc-lead { font-size: 16px; }
  .c-cleancopy .cc-hero-actions .cc-btn { flex: 1 1 100%; }
  .c-cleancopy .cc-hero-sheet { padding: 22px 18px 18px; }
  .c-cleancopy .cc-hero-sheet .cc-sheet-lines { font-size: 16px; line-height: 1.76; }
  .c-cleancopy .cc-sheet-wrap::before { inset: 14px 6px -10px 12px; }
  .c-cleancopy .cc-hero-caption { margin-top: 22px; }
  .c-cleancopy .cc-how { margin-bottom: 28px; }
  .c-cleancopy .cc-auth { padding: 26px 16px 40px; }
  .c-cleancopy .cc-auth-aside { grid-template-columns: minmax(0, 1fr); }
  .c-cleancopy .cc-auth h1 { font-size: clamp(32px, 9.2cqw, 42px); }
  .c-cleancopy .cc-work { padding: 22px 12px 34px; }
  .c-cleancopy .cc-desk { padding: 10px; }
  .c-cleancopy .cc-paper { padding: 22px 16px 18px; }
  .c-cleancopy .cc-srow { grid-template-columns: 24px minmax(0, 1fr); gap: 7px; }
  .c-cleancopy .cc-lineno { padding-top: 7px; font-size: 12px; }
  .c-cleancopy .cc-linetext { font-size: 17px; line-height: 1.72; }
  .c-cleancopy .cc-scan-progress { top: 64px; right: 10px; font-size: 12px; }
  .c-cleancopy .cc-side-filters button { padding: 0 8px; }
  .c-cleancopy .cc-side-next .cc-btn { width: 100%; }
  .c-cleancopy .cc-journal { padding: 24px 16px 36px; }
  .c-cleancopy .cc-journal-head { padding-bottom: 16px; }
  .c-cleancopy .cc-journal-sum { width: 100%; justify-content: space-between; align-items: flex-end; }
  .c-cleancopy .cc-lrow { grid-template-columns: 28px minmax(0, 1fr); gap: 10px 12px; }
  .c-cleancopy .cc-lact { grid-column: 2; grid-row: 3; justify-content: flex-start; }
  .c-cleancopy .cc-lmeta { grid-column: 2 / -1; grid-row: 2; }
  .c-cleancopy .cc-revoke { width: 100%; }
  .c-cleancopy .cc-you-note { max-width: none; text-align: left; }
  .c-cleancopy .cc-ldev-name { font-size: 20px; }
  .c-cleancopy .cc-ref { padding: 24px 16px 36px; }
  .c-cleancopy .cc-ref-filters button { padding: 0 9px; }
  .c-cleancopy .cc-ref-groups { gap: 28px; }
  .c-cleancopy .cc-colophon { padding: 15px 16px; }
}
@container (max-width: 420px) {
  .c-cleancopy .cc-lmeta { grid-template-columns: minmax(0, 1fr); gap: 7px; }
  .c-cleancopy .cc-rmeta { grid-template-columns: minmax(0, 1fr); gap: 8px; }
  .c-cleancopy .cc-side-total { text-align: left; }
  .c-cleancopy .cc-side-count b { font-size: 42px; }
}
@media (prefers-reduced-motion: reduce) {
  .c-cleancopy .ent,
  .c-cleancopy .cc-btn,
  .c-cleancopy .cc-navbtn,
  .c-cleancopy .cc-scan-progress i { animation: none !important; transition: none !important; }
  .c-cleancopy .cc-work-grid.is-scanning .cc-scanbar { animation: none !important; opacity: 1; top: 50%; }
  .c-cleancopy .cc-public .ent { animation: none !important; background-size: 100% 100%; }
}
`;

  function ccIco(name) {
    var icons = {
      mark: '<path d="M6.5 3.5h7.2L18 7.8v12.7H6.5z"/><path d="M13.7 3.5v4.3H18"/><path d="M9.4 12.4h5.8M9.4 15.6h3.8" stroke-width="2.1"/>',
      arrow: '<path d="M5 12h14M13.5 6.5 19 12l-5.5 5.5"/>',
      refresh: '<path d="M20 11.5a8 8 0 1 0-2.4 6.3"/><path d="M20 5v6.5h-6.5"/>',
      copy: '<rect x="9" y="9" width="11" height="11" rx="1.6"/><path d="M5.5 15H5a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1h9a1 1 0 0 1 1 1v.5"/>'
    };

    return '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false">' + (icons[name] || '') + '</svg>';
  }

  function ccMast(ctx, scenario) {
    var items = [
      ['overview', 'Обзор', '01'],
      ['scan', 'Проверка', '02'],
      ['sessions', 'Сессии', '03'],
      ['api', 'API', '04']
    ];
    var active = ['overview', 'scan', 'sessions', 'api'].indexOf(scenario) >= 0 ? scenario : '';
    var nav = items.map(function (item) {
      var current = active === item[0] ? ' aria-current="page"' : '';

      return '<button type="button" class="cc-navbtn" data-go="' + item[0] + '"' + current + '><i aria-hidden="true">' + item[2] + '</i>' + item[1] + '</button>';
    }).join('');
    var right = '';

    if (scenario === 'login') {
      right = '<span class="cc-guest">гость · демо-вход</span>';
    } else if (scenario === 'overview') {
      right = '<button type="button" class="cc-enter" data-go="login">Войти' + ccIco('arrow') + '</button>';
    } else {
      right = '<button type="button" class="cc-user" data-go="login" aria-label="Демо-профиль: ' + ctx.esc(ctx.user.name) + '. Открыть экран входа"><span class="cc-avatar" aria-hidden="true">' + ctx.esc(ctx.user.initials) + '</span><span class="cc-user-t"><b>' + ctx.esc(ctx.user.name) + '</b><span>' + ctx.esc(ctx.user.roleLabel) + ' · демо</span></span></button>';
    }

    return '<header class="cc-mast">' +
      '<button type="button" class="cc-brand" data-go="overview" aria-label="Анонимайзер — обзор">' + ccIco('mark') + '<b>Анонимайзер</b><span>Чистовик</span></button>' +
      '<nav class="cc-nav" aria-label="Разделы">' + nav + '</nav>' +
      right +
      '</header>';
  }

  function ccColophon(scenario) {
    var right = 'демо-данные синтетические · ранняя разработка';

    if (scenario === 'overview') {
      right = 'WebUI · self-hosted · прототип интерфейса';
    } else if (scenario === 'api') {
      right = '24 HTTP-маршрута · 1 CQRS-сценарий ScanText';
    } else if (scenario === 'scan') {
      right = 'ScanText · CQRS-конвейер';
    }

    return '<footer class="cc-colophon"><span>Анонимайзер · Чистовик · WebUI</span><span>' + right + '</span></footer>';
  }

  function renderCleanCopyOverview(ctx) {
    var s = ctx.sample;
    var c = demoCounts(ctx);
    var rows = lineRows(ctx);
    var sheetLines = rows.map(function (row) {
      return '<p class="cc-sheet-line">' + row.html + '</p>';
    }).join('');
    var how = [
      ['01', 'Находим', 'Анонимайзер читает документ и находит телефоны, адреса почты и ИНН. Каждая находка получает точную позицию в тексте.'],
      ['02', 'Проверяем', 'Вы видите подсвеченные места и номера находок на полях. Лишнее можно снять — последнее слово остаётся за человеком.'],
      ['03', 'Заменяем и возвращаем', 'В ИИ уходит текст с обратимыми маркерами: у каждой сущности один постоянный маркер. После ответа оригиналы встают на место.']
    ].map(function (item) {
      return '<li><span class="cc-how-n">' + item[0] + '</span><h3>' + item[1] + '</h3><p>' + item[2] + '</p></li>';
    }).join('');

    return '<div class="cc-root cc-public">' +
      ccMast(ctx, 'overview') +
      '<main class="cc-land">' +
      '<section class="cc-hero" aria-label="Обзор продукта">' +
      '<div class="cc-hero-copy">' +
      '<p class="cc-kicker">Анонимайзер · self-hosted для работы с ИИ</p>' +
      '<h1>Отправьте ИИ <em>чистовик</em>. Оригинал останется у вас.</h1>' +
      '<p class="cc-lead">Анонимайзер находит в документе телефоны, почту и ИНН, даёт проверить находки и заменяет их обратимыми маркерами. После ответа ИИ исходные данные возвращаются на место — на вашем сервере.</p>' +
      '<div class="cc-hero-actions">' +
      '<button type="button" class="cc-btn cc-btn-solid" data-go="scan">Проверить документ' + ccIco('arrow') + '</button>' +
      '<button type="button" class="cc-btn cc-btn-line" data-go="login">Войти в рабочее место</button>' +
      '</div>' +
      '<p class="cc-hero-note">WebUI на вашем сервере · один маркер на сущность · формат документа сохраняется · после экспорта проверяем остатки</p>' +
      '</div>' +
      '<figure class="cc-sheet-wrap" aria-label="Образец листа договора с подсвеченными находками">' +
      '<div class="cc-sheet cc-hero-sheet">' +
      '<div class="cc-sheet-top"><span>Документ</span><span>Образец · лист 01</span></div>' +
      '<h2 class="cc-sheet-title">' + ctx.esc(s.title) + '</h2>' +
      '<div class="cc-sheet-lines">' + sheetLines + '</div>' +
      '<div class="cc-sheet-foot"><span>Синтетический образец</span><span>Найдено: <b>' + c.total + '</b> · ' + c.phone + ' телефона · ' + c.email + ' почты · ' + c.inn + ' ИНН</span></div>' +
      '</div>' +
      '<figcaption class="cc-hero-caption"><i>Лаймовый маркер</i> — персональные данные, которые заметит человек до отправки документа в ИИ.</figcaption>' +
      '</figure>' +
      '</section>' +
      '<section class="cc-how" aria-label="Как устроена работа с документом">' +
      '<div class="cc-how-head"><div><p class="cc-kicker">Порядок работы</p><h2>Три шага, и документ готов к отправке</h2></div><p class="cc-how-note">Ничего не решается за вашей спиной: автоматика предлагает находки, а человек подтверждает замену.</p></div>' +
      '<ol class="cc-how-list">' + how + '</ol>' +
      '<div class="cc-principles"><span>self-hosted: документы остаются на вашем сервере</span><span>DOCX остаётся DOCX · XLSX остаётся XLSX</span><span>оригиналы восстанавливаются по маркерам</span></div>' +
      '</section>' +
      '</main>' +
      ccColophon('overview') +
      '</div>';
  }

  function ccLoginForm(ctx) {
    return '<form class="cc-form" data-demo="login" novalidate>' +
      '<label class="cc-field"><span class="cc-label">Рабочая почта</span><input name="email" type="email" value="' + ctx.esc(ctx.demo.email) + '" autocomplete="username" inputmode="email" spellcheck="false" placeholder="name@company.ru"></label>' +
      '<div class="cc-passrow">' +
      '<label class="cc-field"><span class="cc-label">Пароль</span><input name="password" type="password" value="' + ctx.esc(ctx.demo.password) + '" autocomplete="current-password" spellcheck="false"></label>' +
      '<button type="button" class="cc-reveal" data-action="toggle-password" data-toggle-password aria-pressed="false"><span class="cc-on">Показать</span><span class="cc-off">Скрыть</span></button>' +
      '</div>' +
      '<button type="submit" class="cc-btn cc-btn-solid cc-wide cc-submit">Войти</button>' +
      '<div class="cc-feedback" data-demo="login-feedback" role="status" aria-live="polite"></div>' +
      '</form>';
  }

  function renderCleanCopyLogin(ctx) {
    return '<div class="cc-root">' +
      ccMast(ctx, 'login') +
      '<main class="cc-auth">' +
      '<div class="cc-auth-main">' +
      '<p class="cc-kicker">Вход в рабочее место</p>' +
      '<h1>С возвращением в чистовик.</h1>' +
      '<p class="cc-auth-lead">Войдите, чтобы проверить документ, посмотреть свои устройства и открыть справочник API.</p>' +
      '<div class="cc-auth-sheet">' + ccLoginForm(ctx) + '</div>' +
      '</div>' +
      '<aside class="cc-auth-aside" aria-label="Подсказки ко входу">' +
      '<div class="cc-note"><span class="cc-kicker">Демо-доступ</span><p>Поля уже заполнены синтетической учётной записью. Форма ничего не отправляет: это демонстрация входа.</p></div>' +
      '<div class="cc-note"><span class="cc-kicker">Как устроен вход</span><p>POST /api/auth/login с CSRF-токеном. Сервер отвечает профилем { id, email, role } и ставит защищённую cookie сессии.</p></div>' +
      '<div class="cc-note"><span class="cc-kicker">Пароль</span><p>Пароль проверяется на вашем сервере и хранится только в виде хеша. Кнопка «Показать» раскрывает его лишь на экране.</p></div>' +
      '<button type="button" class="cc-textlink" data-go="overview">← О продукте</button>' +
      '</aside>' +
      '</main>' +
      ccColophon('login') +
      '</div>';
  }

  function renderCleanCopyScan(ctx) {
    var s = ctx.sample;
    var c = demoCounts(ctx);
    var rows = lineRows(ctx);
    var fl = findingLines(ctx);
    var docRows = rows.map(function (row) {
      return '<div class="cc-srow"><span class="cc-lineno" aria-hidden="true">' + row.number + '</span><p class="cc-linetext">' + row.html + '</p></div>';
    }).join('');
    var findings = fl.map(function (entry, index) {
      var f = entry.finding;

      return '<li class="cc-finding" data-cat="' + f.cat + '" data-finding-row>' +
        '<span class="cc-fnum" aria-hidden="true">' + pad2(index + 1) + '</span>' +
        '<div class="cc-fbody">' +
        '<div class="cc-ftop"><span class="cc-fcat">' + ctx.esc(f.label) + '</span><span class="cc-fcoord">start ' + f.start + ' · length ' + f.length + '</span></div>' +
        '<code class="cc-fval">' + ctx.esc(f.value) + '</code>' +
        '<span class="cc-fline">строка ' + entry.lineNumber + ' · позиция ' + entry.inLineOffset + ' внутри строки · enum ' + f.enumValue + '</span>' +
        '</div>' +
        '</li>';
    }).join('');
    var filters = '<div class="cc-side-filters" role="group" aria-label="Фильтр находок по категориям">' +
      '<button type="button" data-scan-filter="all" aria-pressed="true">Все <span>' + c.total + '</span></button>' +
      '<button type="button" data-scan-filter="phone" aria-pressed="false">Телефоны <span>' + c.phone + '</span></button>' +
      '<button type="button" data-scan-filter="email" aria-pressed="false">Почта <span>' + c.email + '</span></button>' +
      '<button type="button" data-scan-filter="inn" aria-pressed="false">ИНН <span>' + c.inn + '</span></button>' +
      '</div>';

    return '<div class="cc-root">' +
      ccMast(ctx, 'scan') +
      '<main class="cc-work">' +
      '<header class="cc-work-head">' +
      '<div><p class="cc-kicker">Проверка текста · ScanText</p><h1>Рабочий стол проверки</h1></div>' +
      '<span class="cc-work-honest">ScanText · CQRS-конвейер · HTTP-маршрута пока нет</span>' +
      '</header>' +
      '<div class="cc-work-grid" data-scan-root>' +
      '<section class="cc-desk" aria-label="Текст документа">' +
      '<div class="cc-paper">' +
      '<div class="cc-scanbar" aria-hidden="true"></div>' +
      '<div class="cc-scan-progress" aria-hidden="true"><i></i>Читаем текст…</div>' +
      '<div class="cc-paper-head">' +
      '<div><p class="cc-kicker">Документ</p><h2>' + ctx.esc(s.title) + '</h2><p class="cc-paper-sub">' + ctx.esc(s.subtitle) + '</p></div>' +
      '<div class="cc-paper-meta">' + pad2(rows.length) + ' строки<br>' + totalTextLength(ctx) + ' знаков UTF-16</div>' +
      '</div>' +
      '<div class="cc-sheet-lines cc-scan-lines">' + docRows + '</div>' +
      '<div class="cc-paper-foot"><span>Маркер и номер вверху — находка, которую видно в списке справа</span><span>Найдено: <b>' + c.total + '</b></span></div>' +
      '</div>' +
      '</section>' +
      '<aside class="cc-side" aria-label="Находки и следующие действия">' +
      '<div class="cc-side-head">' +
      '<div class="cc-side-title"><p class="cc-kicker">Находки</p><div class="cc-side-count"><b>' + c.total + '</b><span>' + plural(c.total, 'фрагмент', 'фрагмента', 'фрагментов') + '<br>в договоре</span></div></div>' +
      '<span class="cc-side-total">' + c.phone + ' ' + categoryPlural('phone', c.phone) + '<br>' + c.email + ' ' + categoryPlural('email', c.email) + ' · ' + c.inn + ' ИНН</span>' +
      '</div>' +
      filters +
      '<span class="cc-scope-note"></span>' +
      '<ol class="cc-findings">' + findings + '</ol>' +
      '<div class="cc-side-next">' +
      '<p class="cc-next-text"><b>Дальше.</b> Проверьте находки и решите, что оставить. Каждая сущность получит один обратимый маркер, а оригиналы вернутся после ответа ИИ.</p>' +
      '<button type="button" class="cc-btn cc-btn-solid" data-action="scan"><span class="cc-rescan-ico" aria-hidden="true">' + ccIco('refresh') + '</span>Проверить ещё раз</button>' +
      '<p class="cc-honest">ScanText — CQRS-конвейер; HTTP-маршрута у него пока нет. Экран показывает работу сценария, а не вызов API.</p>' +
      '</div>' +
      '</aside>' +
      '</div>' +
      '</main>' +
      ccColophon('scan') +
      '</div>';
  }

  function renderCleanCopySessions(ctx) {
    var others = sessionCount(ctx);
    var rows = ctx.sessions.map(function (session, index) {
      var isCurrent = !!session.current;
      var tag = isCurrent ? ' is-current' : '';
      var rowAttr = isCurrent ? '' : ' data-session-row';
      var badge = isCurrent ? '<span class="cc-badge-cur">текущая</span>' : '';
      var action = isCurrent
        ? '<span class="cc-you-note">Это вы сейчас<br>сессия не отзывается</span>'
        : '<button type="button" class="cc-revoke" data-action="revoke-session" aria-label="Завершить сессию: ' + ctx.esc(session.device) + ', ' + ctx.esc(session.place) + '">Завершить</button>';

      return '<article class="cc-lrow' + tag + '"' + rowAttr + '>' +
        '<div class="cc-lnum" aria-hidden="true">' + pad2(index + 1) + '</div>' +
        '<div class="cc-ldev"><span class="cc-ldev-name">' + ctx.esc(session.device) + badge + '</span><span class="cc-ldev-sub">ID ' + ctx.esc(String(session.id).slice(0, 8)) + ' · ' + ctx.esc(session.browser) + ' на ' + ctx.esc(session.system) + '</span></div>' +
        '<dl class="cc-lmeta">' +
        '<div><dt>Вход</dt><dd>' + ctx.esc(session.createdLabel) + '</dd></div>' +
        '<div><dt>Активность</dt><dd>' + ctx.esc(session.activityLabel) + '</dd></div>' +
        '<div><dt>Истекает</dt><dd>' + ctx.esc(session.expiresLabel) + '</dd></div>' +
        '<div><dt>Точка входа</dt><dd>' + ctx.esc(session.place) + ' · <span class="cc-mono-val">' + ctx.esc(session.ip) + '</span></dd></div>' +
        '</dl>' +
        '<div class="cc-lact">' + action + '</div>' +
        '</article>';
    }).join('');
    var activeCount = ctx.sessions.length;

    return '<div class="cc-root">' +
      ccMast(ctx, 'sessions') +
      '<main class="cc-journal" data-sessions-root>' +
      '<header class="cc-journal-head">' +
      '<div><p class="cc-kicker">Журнал доступа</p><h1>Устройства и сессии</h1><p class="cc-lead">Каждая строка — открытая сессия. Текущая отмечена зелёным, остальные можно завершить по одной или все сразу.</p></div>' +
      '<div class="cc-journal-sum">' +
      '<div class="cc-jcount"><span class="cc-kicker">Других сессий</span><b data-session-count>' + others + '</b></div>' +
      '<button type="button" class="cc-btn cc-btn-line-danger" data-action="revoke-others">Завершить остальные</button>' +
      '</div>' +
      '</header>' +
      '<p class="cc-feedback" data-demo="sessions-feedback" role="status" aria-live="polite"></p>' +
      '<section class="cc-ledger" aria-label="Журнал устройств и сессий">' +
      '<div class="cc-lrow cc-lhead" aria-hidden="true"><span>№</span><span>Устройство</span><span>Ход сессии</span><span>Действие</span></div>' +
      rows +
      '</section>' +
      '<div class="cc-journal-foot">' +
      '<p>Всего активных сессий: ' + activeCount + '. <b>Если устройство вам незнакомо</b>, завершите его сессию и смените пароль: смена пароля отзывает все активные сессии.</p>' +
      '<button type="button" class="cc-textlink" data-go="api">Сессии в справочнике API →</button>' +
      '</div>' +
      '</main>' +
      ccColophon('sessions') +
      '</div>';
  }

  function ccRoute(ctx, route) {
    var method = methodKey(route.method);
    var tag = route.tag ? '<span class="cc-tag' + (route.group === 'pipeline' ? ' cc-tag-cqrs' : '') + '">' + ctx.esc(route.tag) + '</span>' : '';
    var isCqrs = route.method === 'CQRS';

    return '<article class="cc-rrow" data-route="' + ctx.esc(route.id) + '">' +
      '<div class="cc-rkey">' +
      '<div class="cc-rkey-top"><span class="cc-mth cc-mth-' + method + '">' + ctx.esc(route.method) + '</span><code class="cc-rpath">' + ctx.esc(route.path) + '</code></div>' +
      '<button type="button" class="cc-copy" data-action="copy" data-copy="' + ctx.esc(route.path) + '" aria-label="Копировать ' + (isCqrs ? 'имя сценария ' : 'путь ') + ctx.esc(route.path) + '">Копировать ' + (isCqrs ? 'имя' : 'путь') + '</button>' +
      '</div>' +
      '<div class="cc-rinfo">' +
      '<h3>' + ctx.esc(route.title) + tag + '</h3>' +
      '<p class="cc-rnote">' + ctx.esc(route.note) + '</p>' +
      '<dl class="cc-rmeta">' +
      '<div><dt>Доступ</dt><dd>' + ctx.esc(route.access) + '</dd></div>' +
      '<div><dt>CSRF</dt><dd>' + ctx.esc(route.csrf) + '</dd></div>' +
      '<div><dt>Успешный ответ</dt><dd class="cc-mono-val">' + ctx.esc(route.success) + '</dd></div>' +
      '<div><dt>Ошибки</dt><dd' + (route.errors !== '—' ? ' class="cc-mono-val"' : '') + '>' + ctx.esc(route.errors) + '</dd></div>' +
      '</dl>' +
      '</div>' +
      '</article>';
  }

  function renderCleanCopyApi(ctx) {
    var api = ctx.api;
    var letters = 'ABCDEFGHIJ';
    var httpGroups = api.groups.filter(function (group) {
      return group.id !== 'pipeline';
    });
    var httpCount = httpGroups.reduce(function (sum, group) {
      return sum + group.routes.length;
    }, 0);
    var filters = '<div class="cc-ref-filters" role="group" aria-label="Фильтр групп маршрутов">' +
      '<button type="button" data-api-filter="all" aria-pressed="true">Все</button>' +
      api.groups.map(function (group) {
        return '<button type="button" data-api-filter="' + ctx.esc(group.id) + '" aria-pressed="false">' + apiShortLabel(group.id) + ' <span>' + group.routes.length + '</span></button>';
      }).join('') +
      '</div>';
    var groups = api.groups.map(function (group, index) {
      var modeCount = group.routes.length;
      var isPipeline = group.id === 'pipeline';
      var unit = isPipeline ? plural(modeCount, 'сценарий', 'сценария', 'сценариев') : routeUnit(modeCount);

      return '<section class="cc-ref-group" data-api-group="' + ctx.esc(group.id) + '" aria-label="' + ctx.esc(group.label) + '">' +
        '<header class="cc-ref-ghead"><span class="cc-ref-gidx" aria-hidden="true">' + letters[index] + '</span><div class="cc-ref-gtitle"><h2>' + ctx.esc(group.label) + '</h2><p>' + ctx.esc(group.note) + '</p></div><span class="cc-ref-gcount">' + modeCount + ' ' + unit + '</span></header>' +
        '<div class="cc-ref-table">' + group.routes.map(function (route) { return ccRoute(ctx, route); }).join('') + '</div>' +
        '</section>';
    }).join('');

    return '<div class="cc-root">' +
      ccMast(ctx, 'api') +
      '<main class="cc-ref">' +
      '<header class="cc-ref-head">' +
      '<div><p class="cc-kicker">Справочник · редакция текущего контура</p><h1>Справочник API</h1><p class="cc-ref-lead">' + httpCount + ' HTTP-маршрута и один сценарий ScanText, у которого пока нет HTTP-адреса. Всё, что подключено в контуре, — на одной странице, без мелкого шрифта.</p></div>' +
      '<div class="cc-ref-stats"><div><span>HTTP-маршрутов</span><b>' + httpCount + '</b></div><div><span>CQRS-сценариев</span><b>1</b></div></div>' +
      '</header>' +
      filters +
      '<div class="cc-ref-groups">' + groups + '</div>' +
      '<div class="cc-ref-outro"><span>Тело запроса и cookie-атрибуты описаны в примечаниях к маршрутам.</span><span>Почтовые действия — при включённой доставке; OpenAPI — только в Development.</span></div>' +
      '</main>' +
      ccColophon('api') +
      '</div>';
  }

  function renderCleanCopy(scenario, ctx) {
    if (scenario === 'login') {
      return renderCleanCopyLogin(ctx);
    }

    if (scenario === 'scan') {
      return renderCleanCopyScan(ctx);
    }

    if (scenario === 'sessions') {
      return renderCleanCopySessions(ctx);
    }

    if (scenario === 'api') {
      return renderCleanCopyApi(ctx);
    }

    return renderCleanCopyOverview(ctx);
  }

  var CLEANCOPY_CONCEPT = {
    id: 'cleancopy',
    group: 'uupm',
    number: 'U2',
    name: 'Чистовик',
    latin: 'CLEAN COPY',
    thesis: 'Редакторский рабочий стол, где документ — главный объект, а находки читаются как сноски на полях.',
    approach: 'Тёплый лист на столе цвета шалфея, лаймовый маркер и глубокий чайный зелёный. Literata держит заголовки и тело документа с мерой строки 65–75 знаков, Onest ведёт интерфейс, JetBrains Mono — координаты и служебные подписи. Обзор продаёт обратимость, проверка ставит лист на первое место.',
    palette: ['#F1ECDF', '#FFFDF8', '#0F4A3B', '#D5EE72'],
    fonts: 'Literata · Onest · JetBrains Mono',
    render: renderCleanCopy
  };

  var CSS_ATLAS = `
.c-atlas {
  --at-sky: #e7f2f9;
  --at-sky-2: #d6e8f4;
  --at-paper: #f9fcff;
  --at-white: #ffffff;
  --at-navy: #0c2a46;
  --at-navy-2: #173c5c;
  --at-ink: #0d2236;
  --at-ink-2: #2c455c;
  --at-muted: #4b6278;
  --at-line: #b7d1e3;
  --at-line-2: #d8e7f2;
  --at-cobalt: #1c4fd6;
  --at-cobalt-h: #153eae;
  --at-cobalt-t: #dde8ff;
  --at-coral: #e8544a;
  --at-coral-d: #992a22;
  --at-coral-t: #fde2dd;
  --at-mono: 'JetBrains Mono Variable', monospace;
  --at-sans: 'Golos Text Variable', sans-serif;
  --at-coord: 'Unbounded Variable', sans-serif;
  font-family: 'Golos Text Variable', sans-serif;
  font-size: 16px;
  line-height: 1.5;
  color: var(--at-ink);
  background: var(--at-sky);
  -webkit-font-smoothing: antialiased;
  text-rendering: optimizeLegibility;
}
.c-atlas button { font-family: inherit; cursor: pointer; }
.c-atlas button:focus-visible,
.c-atlas input:focus-visible { outline: 3px solid var(--at-coral); outline-offset: 2px; }
.c-atlas .at-topbar :focus-visible { outline-color: #ffd2cc; }
.c-atlas .at-root {
  display: flex;
  flex-direction: column;
  min-height: 100%;
  background-color: var(--at-sky);
  background-image: linear-gradient(rgba(12, 42, 70, 0.045) 1px, transparent 1px), linear-gradient(90deg, rgba(12, 42, 70, 0.045) 1px, transparent 1px), radial-gradient(900px 480px at 84% -8%, #f6fbff 0%, rgba(246, 251, 255, 0) 68%);
  background-size: 56px 56px, 56px 56px, auto;
  background-position: -1px -1px, -1px -1px, 0 0;
  color: var(--at-ink);
}
.c-atlas .at-kicker {
  display: inline-flex;
  align-items: center;
  gap: 9px;
  color: var(--at-cobalt);
  font-family: var(--at-mono);
  font-size: 12px;
  font-weight: 600;
  letter-spacing: 0.09em;
  line-height: 1.4;
  text-transform: uppercase;
}
.c-atlas .at-kicker::before { content: ""; flex: 0 0 auto; width: 9px; height: 9px; border: 2px solid var(--at-coral); border-radius: 50%; }

/* Верхняя приборная панель */
.c-atlas .at-topbar {
  position: relative;
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 16px;
  min-height: 64px;
  padding: 8px clamp(16px, 3cqw, 38px) 11px;
  background: var(--at-navy);
  color: #edf5fb;
}
.c-atlas .at-topbar::after { content: ""; position: absolute; left: 0; right: 0; bottom: 0; height: 4px; background: repeating-linear-gradient(90deg, rgba(255, 255, 255, 0.34) 0 1px, transparent 1px 24px); pointer-events: none; }
.c-atlas .at-brand { display: inline-flex; align-items: center; gap: 10px; min-height: 44px; color: #ffffff; text-align: left; }
.c-atlas .at-brandmark { display: grid; place-items: center; flex: 0 0 auto; width: 36px; height: 36px; border-radius: 9px; background: var(--at-cobalt); color: #ffffff; }
.c-atlas .at-brandmark svg { width: 23px; height: 23px; }
.c-atlas .at-brandname { font-family: var(--at-sans); font-size: 20px; font-weight: 650; letter-spacing: -0.015em; line-height: 1; }
.c-atlas .at-brandsub { padding-left: 10px; border-left: 1px solid rgba(255, 255, 255, 0.24); color: #9dc0df; font-family: var(--at-mono); font-size: 12px; font-weight: 500; letter-spacing: 0.14em; line-height: 1.3; text-transform: uppercase; }
.c-atlas .at-nav { display: flex; align-items: center; gap: 2px; margin-left: auto; }
.c-atlas .at-navbtn { position: relative; display: inline-flex; align-items: center; gap: 7px; min-height: 44px; padding: 0 12px; border-radius: 7px; color: #c5d9ea; font-size: 14px; font-weight: 500; line-height: 1.2; text-align: left; transition: background-color 0.16s ease, color 0.16s ease; }
.c-atlas .at-navbtn i { color: #7fa4c3; font-family: var(--at-coord); font-size: 12px; font-style: normal; font-weight: 500; letter-spacing: 0.02em; }
.c-atlas .at-navbtn:hover { background: rgba(255, 255, 255, 0.08); color: #ffffff; }
.c-atlas .at-navbtn[aria-current="page"] { background: rgba(255, 255, 255, 0.1); color: #ffffff; font-weight: 600; }
.c-atlas .at-navbtn[aria-current="page"]::after { content: ""; position: absolute; left: 12px; right: 12px; bottom: 3px; height: 3px; border-radius: 2px; background: var(--at-coral); }
.c-atlas .at-topright { display: flex; align-items: center; gap: 10px; margin-left: 10px; }
.c-atlas .at-user { display: inline-flex; align-items: center; gap: 9px; min-height: 44px; padding: 4px 8px 4px 4px; border-radius: 9px; color: #ffffff; text-align: left; transition: background-color 0.16s ease; }
.c-atlas .at-user:hover { background: rgba(255, 255, 255, 0.09); }
.c-atlas .at-avatar { display: grid; place-items: center; flex: 0 0 auto; width: 34px; height: 34px; border-radius: 50%; background: var(--at-coral); color: #210b09; font-size: 12px; font-weight: 700; letter-spacing: 0.02em; }
.c-atlas .at-user-t { display: flex; flex-direction: column; line-height: 1.2; }
.c-atlas .at-user-t b { color: #ffffff; font-size: 13px; font-weight: 600; }
.c-atlas .at-user-t span { color: #a9c5dd; font-size: 12px; }
.c-atlas .at-enter { display: inline-flex; align-items: center; gap: 8px; min-height: 44px; padding: 0 8px; color: #ffffff; font-size: 14px; font-weight: 600; text-decoration: underline; text-decoration-color: var(--at-coral); text-decoration-thickness: 2px; text-underline-offset: 5px; }
.c-atlas .at-enter:hover { color: #ffd2cc; }
.c-atlas .at-enter svg { width: 16px; height: 16px; }
.c-atlas .at-guest { color: #b7d2e8; font-family: var(--at-mono); font-size: 12px; padding: 0 4px; }

/* Кнопки и ссылки */
.c-atlas .at-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 9px;
  min-height: 48px;
  padding: 0 20px;
  border: 1px solid transparent;
  border-radius: 10px;
  font-family: var(--at-sans);
  font-size: 15px;
  font-weight: 600;
  line-height: 1.2;
  letter-spacing: 0.003em;
  text-align: center;
  transition: background-color 0.16s ease, color 0.16s ease, border-color 0.16s ease;
}
.c-atlas .at-btn svg { width: 18px; height: 18px; flex: 0 0 auto; }
.c-atlas .at-btn-primary { background: var(--at-cobalt); color: #ffffff; box-shadow: 0 8px 18px -10px rgba(28, 79, 214, 0.7); }
.c-atlas .at-btn-primary:hover { background: var(--at-cobalt-h); }
.c-atlas .at-btn-ghost { border-color: #8fb2cf; color: var(--at-navy); background: rgba(255, 255, 255, 0.5); }
.c-atlas .at-btn-ghost:hover { border-color: var(--at-navy); background: var(--at-navy); color: #ffffff; }
.c-atlas .at-btn-coral { background: var(--at-coral); color: #240d0b; font-weight: 650; }
.c-atlas .at-btn-coral:hover { background: #f46a60; }
.c-atlas .at-linkbtn { display: inline-flex; align-items: center; gap: 6px; min-height: 44px; color: var(--at-cobalt); font-size: 14px; font-weight: 600; line-height: 1.3; text-align: left; text-decoration: underline; text-decoration-thickness: 1px; text-underline-offset: 4px; transition: color 0.16s ease; }
.c-atlas .at-linkbtn:hover { color: var(--at-navy); }
.c-atlas .at-feedback { font-size: 14px; line-height: 1.55; }
.c-atlas [data-demo="login-feedback"]:not(:empty) { display: block; margin-top: 2px; padding: 11px 13px; border: 1px solid #a9c2e8; border-left: 3px solid var(--at-cobalt); border-radius: 8px; background: #eaf1ff; color: #122c6b; font-weight: 500; }
.c-atlas .at-form.has-error [data-demo="login-feedback"]:not(:empty) { border-color: #e6b3ab; border-left-color: var(--at-coral-d); background: var(--at-coral-t); color: #6e1c15; }
.c-atlas [data-demo="sessions-feedback"]:not(:empty) { display: block; margin-bottom: 14px; padding: 11px 14px; border: 1px solid #a9c2e8; border-left: 3px solid var(--at-cobalt); border-radius: 8px; background: #eaf1ff; color: #122c6b; font-weight: 500; }
.c-atlas .is-error[data-demo="sessions-feedback"]:not(:empty) { border-color: #e6b3ab; border-left-color: var(--at-coral-d); background: var(--at-coral-t); color: #6e1c15; }
.c-atlas .at-tag { display: inline-flex; align-items: center; min-height: 23px; padding: 0 8px; border: 1px solid var(--at-line); border-radius: 999px; background: var(--at-paper); color: var(--at-ink-2); font-family: var(--at-mono); font-size: 12px; font-weight: 500; letter-spacing: 0.01em; line-height: 1.2; white-space: nowrap; }
.c-atlas .at-tag-navy { border-color: var(--at-navy); background: var(--at-navy); color: #ffffff; }
.c-atlas .at-tag-coral { border-color: #efb3aa; background: var(--at-coral-t); color: #7c1e17; }
.c-atlas .at-tag-cqrs { border-color: var(--at-navy); background: var(--at-navy); color: #ffd2cc; }

/* Выделения в документе */
.c-atlas .ent { padding: 1px 2px; margin: 0 -1px; border-radius: 4px; color: inherit; font-weight: 500; box-decoration-break: clone; -webkit-box-decoration-break: clone; transition: opacity 0.2s ease; }
.c-atlas .ent-phone { background: var(--at-cobalt-t); color: #0e2f81; box-shadow: inset 0 -2px 0 var(--at-cobalt); }
.c-atlas .ent-email { background: var(--at-coral-t); color: #7a1d16; box-shadow: inset 0 -2px 0 var(--at-coral); }
.c-atlas .ent-inn { background: #dde7f1; color: #0c2a46; box-shadow: inset 0 -2px 0 var(--at-navy); }
.c-atlas .at-marked { counter-reset: at-note; }
.c-atlas .at-marked .ent::after { content: counter(at-note); counter-increment: at-note; display: inline-block; margin-left: 2px; vertical-align: 0.6em; color: var(--at-navy); font-family: var(--at-mono); font-size: 0.72em; font-weight: 700; line-height: 1; }

/* Формы входа */
.c-atlas .at-form { display: flex; flex-direction: column; gap: 14px; }
.c-atlas .at-field { display: flex; flex-direction: column; gap: 6px; min-width: 0; }
.c-atlas .at-label { color: var(--at-navy); font-size: 13px; font-weight: 600; line-height: 1.35; }
.c-atlas .at-form input { width: 100%; height: 50px; padding: 0 14px; border: 1px solid #a6c2da; border-radius: 9px; background: #f3f9fe; color: var(--at-ink); font-family: var(--at-sans); font-size: 16px; line-height: 1.2; transition: border-color 0.16s ease, background-color 0.16s ease, box-shadow 0.16s ease; }
.c-atlas .at-form input::placeholder { color: #66819a; }
.c-atlas .at-form input:focus { outline: none; border-color: var(--at-cobalt); background: #ffffff; box-shadow: 0 0 0 3px rgba(28, 79, 214, 0.2); }
.c-atlas .at-passrow { display: flex; align-items: flex-end; gap: 8px; }
.c-atlas .at-passrow .at-field { flex: 1 1 auto; }
.c-atlas .at-reveal { flex: 0 0 auto; min-width: 96px; min-height: 50px; padding: 0 12px; border: 1px solid #a6c2da; border-radius: 9px; background: var(--at-paper); color: var(--at-navy); font-size: 13px; font-weight: 600; line-height: 1.2; text-align: center; transition: background-color 0.16s ease, border-color 0.16s ease, color 0.16s ease; }
.c-atlas .at-reveal:hover { border-color: var(--at-cobalt); color: var(--at-cobalt); background: #ffffff; }
.c-atlas .at-reveal[aria-pressed="true"] { background: var(--at-cobalt); border-color: var(--at-cobalt); color: #ffffff; }
.c-atlas .at-reveal .at-off { display: none; }
.c-atlas .at-reveal[aria-pressed="true"] .at-on { display: none; }
.c-atlas .at-reveal[aria-pressed="true"] .at-off { display: inline; }
.c-atlas .at-wide { width: 100%; min-height: 50px; margin-top: 2px; }
.c-atlas .at-form.has-error input { border-color: #c7503f; background: #fff7f5; }
.c-atlas .at-form.has-error .at-label { color: #8b2a20; }
.c-atlas .at-form.is-success input { border-color: var(--at-cobalt); background: #f4f8ff; }
.c-atlas .at-form.is-loading .at-submit { opacity: 0.86; cursor: progress; }
.c-atlas .at-form.is-loading .at-submit::before { content: ""; flex: 0 0 auto; width: 14px; height: 14px; border: 2px solid rgba(255, 255, 255, 0.4); border-top-color: #ffffff; border-radius: 50%; animation: at-spin 0.7s linear infinite; }

/* ===== Обзор ===== */
.c-atlas .at-land { flex: 1 1 auto; width: 100%; max-width: 1280px; margin: 0 auto; padding: clamp(28px, 3.6cqw, 54px) clamp(18px, 3.2cqw, 44px) 8px; }
.c-atlas .at-hero { display: grid; grid-template-columns: minmax(0, 1.02fr) minmax(0, 0.98fr); gap: clamp(24px, 4cqw, 56px); align-items: center; padding-bottom: clamp(32px, 4cqw, 56px); }
.c-atlas .at-hero-copy { min-width: 0; }
.c-atlas .at-hero h1 { margin-top: 16px; font-family: var(--at-sans); font-size: clamp(36px, 4.7cqw, 60px); font-weight: 660; line-height: 1.04; letter-spacing: -0.03em; text-wrap: balance; }
.c-atlas .at-hl { color: var(--at-cobalt); white-space: nowrap; }
.c-atlas .at-lead { margin-top: 18px; max-width: 50ch; color: var(--at-ink-2); font-size: 17px; line-height: 1.62; }
.c-atlas .at-hero-actions { display: flex; flex-wrap: wrap; gap: 10px 12px; margin-top: 24px; }
.c-atlas .at-facts { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 12px 18px; margin-top: 26px; padding-top: 16px; border-top: 1px solid var(--at-line); }
.c-atlas .at-facts > div { padding-left: 11px; border-left: 2px solid var(--at-coral); min-width: 0; }
.c-atlas .at-facts b { display: block; color: var(--at-navy); font-family: var(--at-mono); font-size: 12px; font-weight: 600; letter-spacing: 0.02em; line-height: 1.5; }
.c-atlas .at-facts span { display: block; margin-top: 3px; color: var(--at-muted); font-size: 12.5px; line-height: 1.45; }
.c-atlas .at-mapcard { min-width: 0; border: 1px solid var(--at-line); border-radius: 16px; background: var(--at-paper); box-shadow: 0 26px 46px -32px rgba(12, 42, 70, 0.45); overflow: hidden; }
.c-atlas .at-mapcard-head { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 6px 16px; padding: 14px 18px; background: var(--at-navy); color: #ffffff; }
.c-atlas .at-mapcard-title { font-size: 15px; font-weight: 600; letter-spacing: 0.005em; line-height: 1.3; }
.c-atlas .at-mapcard-scale { color: #b6d1e8; font-family: var(--at-mono); font-size: 12px; line-height: 1.4; letter-spacing: 0.01em; }
.c-atlas .at-mapcard-body { padding: 18px 18px 14px; }
.c-atlas .at-mapcard-foot { display: flex; justify-content: space-between; flex-wrap: wrap; gap: 6px 16px; padding: 11px 18px 12px; border-top: 1px solid var(--at-line-2); background: #f2f8fd; color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; line-height: 1.5; }
.c-atlas .at-maplegend { display: flex; flex-wrap: wrap; gap: 8px 18px; margin-top: 14px; padding-top: 12px; border-top: 1px dashed var(--at-line); }
.c-atlas .at-maplegend span { display: inline-flex; align-items: center; gap: 7px; color: var(--at-ink-2); font-size: 13px; line-height: 1.4; }
.c-atlas .at-maplegend b { color: var(--at-navy); font-family: var(--at-coord); font-size: 12px; font-weight: 600; }
.c-atlas .at-shape { display: inline-block; flex: 0 0 auto; width: 11px; height: 11px; }
.c-atlas .at-shape-phone { border-radius: 50%; background: var(--at-cobalt); }
.c-atlas .at-shape-email { border-radius: 3px; background: var(--at-coral); }
.c-atlas .at-shape-inn { border-radius: 1px; background: var(--at-navy); }
.c-atlas .at-steps { padding: 24px 0 34px; border-top: 1px solid var(--at-navy); }
.c-atlas .at-steps-head { display: flex; flex-direction: column; align-items: flex-start; gap: 8px; }
.c-atlas .at-steps-head h2 { font-size: clamp(24px, 2.5cqw, 34px); font-weight: 650; line-height: 1.12; letter-spacing: -0.022em; }
.c-atlas .at-waypoints { position: relative; display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 14px clamp(14px, 2.2cqw, 30px); list-style: none; margin: 24px 0 0; padding: 0; }
.c-atlas .at-waypoints::before { content: ""; position: absolute; left: 12px; right: 12px; top: 12px; height: 2px; background: linear-gradient(90deg, var(--at-cobalt), var(--at-blue, #4f7be0) 45%, var(--at-coral) 78%, var(--at-navy)); opacity: 0.55; }
.c-atlas .at-wp { position: relative; min-width: 0; padding-top: 32px; }
.c-atlas .at-wp-dot { position: absolute; left: 0; top: 0; display: grid; place-items: center; width: 26px; height: 26px; border-radius: 50%; border: 3px solid var(--at-sky); background: var(--at-cobalt); color: #ffffff; font-family: var(--at-mono); font-size: 12px; font-weight: 700; line-height: 1; }
.c-atlas .at-wp:nth-child(2) .at-wp-dot { background: var(--at-cobalt-h); }
.c-atlas .at-wp:nth-child(3) .at-wp-dot { background: var(--at-coral); color: #240d0b; }
.c-atlas .at-wp:nth-child(4) .at-wp-dot { background: var(--at-navy); }
.c-atlas .at-wp h3 { font-size: 18px; font-weight: 650; line-height: 1.25; letter-spacing: -0.01em; }
.c-atlas .at-wp p { margin-top: 6px; max-width: 36ch; color: var(--at-ink-2); font-size: 14px; line-height: 1.55; }
.c-atlas .at-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 20px; margin-top: auto; padding: 15px clamp(18px, 3.2cqw, 44px); border-top: 1px solid var(--at-line); color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; line-height: 1.5; }

/* Мини-карта */
.c-atlas .at-minimap { position: relative; display: flex; flex-direction: column; gap: 11px; padding: 14px 16px 14px 14px; border: 1px solid var(--at-line-2); border-radius: 12px; background-color: #f4faff; background-image: radial-gradient(rgba(12, 42, 70, 0.1) 1px, transparent 1px); background-size: 12px 12px; overflow: hidden; }
.c-atlas .at-mrow { display: flex; align-items: center; gap: 10px; min-width: 0; }
.c-atlas .at-mrow-n { flex: 0 0 auto; width: 18px; color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; line-height: 1.4; }
.c-atlas .at-mtrack { position: relative; flex: 0 1 auto; height: 24px; }
.c-atlas .at-mline { position: absolute; left: 0; right: 0; top: 50%; height: 6px; border-radius: 3px; background: #cfe1ee; transform: translateY(-50%); }
.c-atlas .at-pin { position: absolute; top: 50%; z-index: 1; display: grid; place-items: center; width: 22px; height: 22px; border: 2px solid #f4faff; transform: translate(-50%, -50%); font-family: var(--at-mono); font-size: 12px; font-weight: 700; line-height: 1; animation: at-pin-in 0.55s cubic-bezier(0.2, 0.8, 0.3, 1) both; }
.c-atlas .at-pin-phone { border-radius: 50%; background: var(--at-cobalt); color: #ffffff; }
.c-atlas .at-pin-email { border-radius: 5px; background: var(--at-coral); color: #240d0b; }
.c-atlas .at-pin-inn { border-radius: 2px; background: var(--at-navy); color: #ffffff; }

/* ===== Вход ===== */
.c-atlas .at-login { flex: 1 1 auto; width: 100%; max-width: 1060px; margin: 0 auto; padding: clamp(28px, 4cqw, 56px) clamp(18px, 3.2cqw, 44px) 56px; display: grid; grid-template-columns: minmax(0, 0.92fr) minmax(0, 1fr); gap: clamp(24px, 4cqw, 58px); align-items: center; }
.c-atlas .at-login-copy { min-width: 0; }
.c-atlas .at-login h1 { margin-top: 14px; font-size: clamp(34px, 4.4cqw, 54px); font-weight: 660; line-height: 1.04; letter-spacing: -0.03em; text-wrap: balance; }
.c-atlas .at-login-copy > p { margin-top: 14px; max-width: 42ch; color: var(--at-ink-2); font-size: 16px; line-height: 1.6; }
.c-atlas .at-proto { list-style: none; margin: 22px 0 0; padding: 0; border-top: 1px solid var(--at-line); }
.c-atlas .at-proto li { display: flex; align-items: baseline; flex-wrap: wrap; gap: 4px 14px; padding: 10px 0; border-bottom: 1px solid var(--at-line-2); }
.c-atlas .at-proto-key { flex: 0 0 auto; min-width: 26px; color: var(--at-coral-d); font-family: var(--at-coord); font-size: 12px; font-weight: 600; letter-spacing: 0.02em; }
.c-atlas .at-proto-name { flex: 0 0 auto; min-width: 96px; color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; letter-spacing: 0.08em; text-transform: uppercase; }
.c-atlas .at-proto code { color: var(--at-navy); font-family: var(--at-mono); font-size: 12.5px; font-weight: 500; overflow-wrap: anywhere; }
.c-atlas .at-login-card { min-width: 0; padding: clamp(22px, 3cqw, 34px); border: 1px solid var(--at-line); border-radius: 16px; background: var(--at-paper); box-shadow: 0 26px 46px -32px rgba(12, 42, 70, 0.45); }
.c-atlas .at-login-card-head { display: flex; align-items: center; justify-content: space-between; gap: 10px; margin-bottom: 16px; padding-bottom: 13px; border-bottom: 1px solid var(--at-line-2); }
.c-atlas .at-login-card-head h2 { font-size: 21px; font-weight: 650; line-height: 1.2; letter-spacing: -0.015em; }
.c-atlas .at-coords-badge { color: var(--at-cobalt); font-family: var(--at-coord); font-size: 12px; font-weight: 600; letter-spacing: 0.04em; white-space: nowrap; }
.c-atlas .at-demo-note { margin-top: 14px; padding: 11px 13px; border: 1px dashed #a9c2da; border-radius: 9px; background: #f4f9fd; color: var(--at-ink-2); font-size: 13px; line-height: 1.55; }
.c-atlas .at-demo-note b { color: var(--at-navy); font-weight: 600; }
.c-atlas .at-login-card .at-linkbtn { margin-top: 8px; }

/* ===== Проверка текста ===== */
.c-atlas .at-work { flex: 1 1 auto; width: 100%; max-width: 1280px; margin: 0 auto; padding: clamp(22px, 3cqw, 36px) clamp(16px, 3cqw, 42px) 42px; }
.c-atlas .at-work-head { display: flex; align-items: flex-end; justify-content: space-between; flex-wrap: wrap; gap: 12px 24px; margin-bottom: 18px; }
.c-atlas .at-work-head h1 { margin-top: 8px; font-size: clamp(30px, 3.3cqw, 42px); font-weight: 660; line-height: 1.05; letter-spacing: -0.028em; }
.c-atlas .at-work-tags { display: flex; flex-wrap: wrap; gap: 7px; }
.c-atlas .at-work-grid { display: grid; grid-template-columns: minmax(0, 1fr) 264px 300px; gap: clamp(14px, 1.8cqw, 22px); align-items: start; }
.c-atlas .at-work-grid > .at-map-panel { grid-column: 1; grid-row: 1; }
.c-atlas .at-work-grid > .at-side > .at-minicard { grid-column: 2; grid-row: 1; }
.c-atlas .at-work-grid > .at-side > .at-side-actions { grid-column: 2; grid-row: 2; }
.c-atlas .at-work-grid > .at-side > .at-coordcard { grid-column: 3; grid-row: 1 / span 2; }
.c-atlas .at-map-panel { position: relative; min-width: 0; border: 1px solid var(--at-line); border-radius: 16px; background: var(--at-paper); box-shadow: 0 24px 44px -34px rgba(12, 42, 70, 0.42); overflow: hidden; }
.c-atlas .at-map-panel-head { display: flex; align-items: flex-start; justify-content: space-between; flex-wrap: wrap; gap: 10px 24px; padding: 18px clamp(16px, 2.4cqw, 28px) 15px; border-bottom: 1px solid var(--at-line); background: linear-gradient(180deg, #f8fcff, #eef7fd); }
.c-atlas .at-map-panel-head h2 { margin-top: 5px; font-size: clamp(22px, 2.3cqw, 29px); font-weight: 660; line-height: 1.12; letter-spacing: -0.02em; }
.c-atlas .at-paper-sub { margin-top: 4px; color: var(--at-muted); font-size: 13px; line-height: 1.45; }
.c-atlas .at-paper-meta { display: flex; flex-direction: column; gap: 3px; flex: 0 0 auto; color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; line-height: 1.45; text-align: right; }
.c-atlas .at-doc { padding: 12px clamp(16px, 2.4cqw, 28px) 16px; }
.c-atlas .at-docrow { display: grid; grid-template-columns: 44px minmax(0, 1fr); gap: 12px; align-items: start; }
.c-atlas .at-ruler-row { align-items: center; min-height: 30px; margin-bottom: 2px; border-bottom: 1px solid var(--at-line); }
.c-atlas .at-ruler { position: relative; height: 28px; margin-right: 6px; }
.c-atlas .at-tick { position: absolute; top: 0; transform: translateX(-50%); color: var(--at-muted); font-family: var(--at-coord); font-size: 12px; font-weight: 500; line-height: 1; white-space: nowrap; }
.c-atlas .at-tick::after { content: ""; position: absolute; left: 50%; top: 14px; width: 1px; height: 8px; background: #86a6c0; }
.c-atlas .at-tick:first-child { transform: none; }
.c-atlas .at-tick:first-child::after { left: 0; }
.c-atlas .at-tick:last-child { transform: translateX(-100%); }
.c-atlas .at-tick:last-child::after { left: auto; right: 0; }
.c-atlas .at-line { padding: 11px 0; border-bottom: 1px dashed var(--at-line-2); }
.c-atlas .at-line:last-child { border-bottom: 0; padding-bottom: 4px; }
.c-atlas .at-gutter { display: flex; flex-direction: column; gap: 2px; padding-top: 4px; font-family: var(--at-mono); font-size: 12px; line-height: 1.35; user-select: none; }
.c-atlas .at-gnum { color: var(--at-cobalt); font-weight: 600; }
.c-atlas .at-goff { color: #7b94a9; }
.c-atlas .at-linetext { color: var(--at-ink); font-size: clamp(16.5px, 1.42cqw, 18px); line-height: 1.72; overflow-wrap: break-word; }
.c-atlas .at-docfoot { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 6px 16px; padding: 11px clamp(16px, 2.4cqw, 28px) 12px; border-top: 1px solid var(--at-line); background: #f1f8fd; color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; line-height: 1.5; }
.c-atlas .at-docfoot b { color: var(--at-navy); font-weight: 600; }
.c-atlas .at-scanbar { position: absolute; left: 0; right: 0; top: 0; height: 3px; z-index: 3; opacity: 0; pointer-events: none; background: linear-gradient(90deg, transparent, var(--at-cobalt), var(--at-coral), var(--at-cobalt), transparent); }
.c-atlas .at-scan-progress { display: none; position: absolute; top: 70px; right: 14px; z-index: 4; align-items: center; gap: 7px; padding: 6px 11px; border-radius: 999px; background: var(--at-navy); color: #ffffff; font-family: var(--at-mono); font-size: 12px; line-height: 1.3; box-shadow: 0 8px 18px -8px rgba(12, 42, 70, 0.5); }
.c-atlas .at-scan-progress i { width: 6px; height: 6px; border-radius: 50%; background: var(--at-coral); animation: at-blink 0.8s ease-in-out infinite; }
.c-atlas .at-work-grid.is-scanning .at-scanbar { opacity: 1; animation: at-sweep 0.9s linear infinite alternate; }
.c-atlas .at-work-grid.is-scanning .at-scan-progress { display: inline-flex; }
.c-atlas .at-work-grid.is-scanning [data-action="scan"] { cursor: progress; }
.c-atlas .at-work-grid.is-scanning [data-action="scan"]::before { content: ""; flex: 0 0 auto; width: 14px; height: 14px; border: 2px solid rgba(255, 255, 255, 0.4); border-top-color: #ffffff; border-radius: 50%; animation: at-spin 0.7s linear infinite; }
.c-atlas .at-work-grid.is-scanning .at-rescan-ico { display: none; }
.c-atlas .at-side { display: contents; }
.c-atlas .at-card { min-width: 0; border: 1px solid var(--at-line); border-radius: 14px; background: var(--at-paper); overflow: hidden; }
.c-atlas .at-card-head { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 4px 12px; padding: 12px 15px 11px; border-bottom: 1px solid var(--at-line-2); }
.c-atlas .at-card-head h2 { font-size: 15px; font-weight: 650; line-height: 1.3; letter-spacing: -0.005em; }
.c-atlas .at-card-meta { color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; line-height: 1.4; white-space: nowrap; }
.c-atlas .at-minicard .at-minimap { margin: 12px 12px 4px; padding: 12px 14px 12px 12px; }
.c-atlas .at-layers { display: flex; flex-direction: column; padding: 4px 8px 8px; }
.c-atlas .at-layer { display: flex; align-items: center; gap: 9px; min-height: 44px; padding: 0 8px; border-radius: 8px; color: var(--at-ink-2); font-size: 13.5px; font-weight: 500; line-height: 1.2; text-align: left; transition: background-color 0.15s ease, color 0.15s ease; }
.c-atlas .at-layer:hover { background: #edf5fb; color: var(--at-navy); }
.c-atlas .at-layer[aria-pressed="true"] { background: var(--at-cobalt-t); color: var(--at-navy); font-weight: 650; box-shadow: inset 3px 0 0 var(--at-cobalt); }
.c-atlas .at-layer-name { flex: 1 1 auto; min-width: 0; }
.c-atlas .at-layer-count { color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; }
.c-atlas .at-layer[aria-pressed="true"] .at-layer-count { color: var(--at-cobalt); font-weight: 600; }
.c-atlas .at-scope-note { display: block; padding: 0 16px 12px; color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; line-height: 1.5; }
.c-atlas .at-scope-note::after { content: "Слой: все категории"; }
.c-atlas .filter-phone .at-scope-note::after { content: "Слой: только телефоны"; }
.c-atlas .filter-email .at-scope-note::after { content: "Слой: только эл. почта"; }
.c-atlas .filter-inn .at-scope-note::after { content: "Слой: только ИНН"; }
.c-atlas .filter-phone .ent:not(.ent-phone),
.c-atlas .filter-email .ent:not(.ent-email),
.c-atlas .filter-inn .ent:not(.ent-inn) { opacity: 0.16; background: transparent; box-shadow: none; }
.c-atlas .filter-phone .at-coord:not([data-cat="phone"]),
.c-atlas .filter-email .at-coord:not([data-cat="email"]),
.c-atlas .filter-inn .at-coord:not([data-cat="inn"]) { display: none; }
.c-atlas .filter-phone .at-pin:not([data-cat="phone"]),
.c-atlas .filter-email .at-pin:not([data-cat="email"]),
.c-atlas .filter-inn .at-pin:not([data-cat="inn"]) { opacity: 0.18; }
.c-atlas .at-coordlist { list-style: none; margin: 0; padding: 0 12px 4px; }
.c-atlas .at-coord { display: grid; grid-template-columns: 28px minmax(0, 1fr); gap: 10px; padding: 12px 3px 13px; border-bottom: 1px solid var(--at-line-2); }
.c-atlas .at-coord:last-child { border-bottom: 0; }
.c-atlas .at-cpin { display: grid; place-items: center; width: 24px; height: 24px; margin-top: 1px; font-family: var(--at-mono); font-size: 12px; font-weight: 700; line-height: 1; }
.c-atlas .at-cpin-phone { border-radius: 50%; background: var(--at-cobalt); color: #ffffff; }
.c-atlas .at-cpin-email { border-radius: 5px; background: var(--at-coral); color: #240d0b; }
.c-atlas .at-cpin-inn { border-radius: 2px; background: var(--at-navy); color: #ffffff; }
.c-atlas .at-cbody { min-width: 0; }
.c-atlas .at-ctop { display: flex; align-items: baseline; justify-content: space-between; flex-wrap: wrap; gap: 2px 10px; }
.c-atlas .at-ccat { color: var(--at-ink); font-size: 13px; font-weight: 650; }
.c-atlas .at-cline { color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; }
.c-atlas .at-cval { display: block; margin-top: 3px; color: var(--at-navy); font-family: var(--at-mono); font-size: 13px; font-weight: 600; line-height: 1.45; overflow-wrap: anywhere; }
.c-atlas .at-cmeta { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 6px; margin: 8px 0 0; }
.c-atlas .at-cmeta > div { display: flex; flex-direction: column; gap: 2px; padding: 5px 8px; border-radius: 7px; background: #eef6fc; }
.c-atlas .at-cmeta dt { color: var(--at-muted); font-family: var(--at-coord); font-size: 12px; font-weight: 500; letter-spacing: 0.03em; line-height: 1.4; text-transform: uppercase; }
.c-atlas .at-cmeta dd { margin: 0; color: var(--at-navy); font-family: var(--at-mono); font-size: 12.5px; font-weight: 600; line-height: 1.3; }
.c-atlas .at-side-actions { display: flex; flex-direction: column; gap: 10px; padding: 2px 2px 0; }
.c-atlas .at-side-actions .at-btn { width: 100%; }
.c-atlas .at-honest { color: var(--at-muted); font-size: 12px; line-height: 1.55; }

/* ===== Сессии ===== */
.c-atlas .at-registry-wrap { flex: 1 1 auto; width: 100%; max-width: 1200px; margin: 0 auto; padding: clamp(24px, 3.4cqw, 44px) clamp(16px, 3.2cqw, 44px) 46px; }
.c-atlas .at-pagehead { display: flex; align-items: flex-end; justify-content: space-between; flex-wrap: wrap; gap: 18px 28px; margin-bottom: 18px; }
.c-atlas .at-pagehead > div:first-child { min-width: 0; flex: 1 1 420px; }
.c-atlas .at-pagehead h1 { margin-top: 8px; font-size: clamp(30px, 3.5cqw, 46px); font-weight: 660; line-height: 1.05; letter-spacing: -0.028em; }
.c-atlas .at-lead { margin-top: 9px; max-width: 58ch; color: var(--at-ink-2); font-size: 15.5px; line-height: 1.58; }
.c-atlas .at-pagehead-side { display: flex; align-items: flex-end; flex-wrap: wrap; gap: 14px 22px; }
.c-atlas .at-count { display: flex; flex-direction: column; gap: 5px; }
.c-atlas .at-count .at-kicker { color: var(--at-muted); font-size: 12px; }
.c-atlas .at-count .at-kicker::before { display: none; }
.c-atlas .at-count b { color: var(--at-cobalt); font-family: var(--at-coord); font-size: 38px; font-weight: 600; line-height: 0.9; letter-spacing: -0.03em; }
.c-atlas .at-registry { border: 1px solid var(--at-line); border-radius: 16px; background: var(--at-paper); overflow: hidden; box-shadow: 0 24px 44px -36px rgba(12, 42, 70, 0.42); }
.c-atlas .at-reg-head,
.c-atlas .at-reg-row { display: grid; grid-template-columns: 38px minmax(164px, 1.05fr) minmax(136px, 0.82fr) minmax(0, 1.22fr) auto; gap: 10px 20px; align-items: center; padding: 14px 20px; }
.c-atlas .at-reg-head { background: var(--at-navy); color: #c7dbeb; font-family: var(--at-mono); font-size: 12px; font-weight: 500; letter-spacing: 0.08em; line-height: 1.4; text-transform: uppercase; }
.c-atlas .at-reg-head span:last-child { text-align: right; }
.c-atlas .at-reg-row + .at-reg-row { border-top: 1px solid var(--at-line-2); }
.c-atlas .at-reg-row:not(.is-current):hover { background: #f3f9fd; }
.c-atlas .at-reg-row.is-current { background: linear-gradient(90deg, #e4eeff, #f6fbff 70%); box-shadow: inset 3px 0 0 var(--at-cobalt); }
.c-atlas .at-reg-num { color: var(--at-cobalt); font-family: var(--at-coord); font-size: 12px; font-weight: 600; line-height: 1.4; }
.c-atlas .at-reg-dev { min-width: 0; }
.c-atlas .at-reg-name { display: flex; align-items: center; flex-wrap: wrap; gap: 5px 8px; color: var(--at-ink); font-size: 17px; font-weight: 650; line-height: 1.25; letter-spacing: -0.01em; }
.c-atlas .at-badge-cur { display: inline-flex; align-items: center; padding: 3px 8px; border-radius: 999px; background: var(--at-cobalt); color: #ffffff; font-family: var(--at-mono); font-size: 12px; font-weight: 600; letter-spacing: 0.05em; line-height: 1.1; text-transform: uppercase; white-space: nowrap; }
.c-atlas .at-reg-sub { display: block; margin-top: 5px; color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; line-height: 1.5; overflow-wrap: anywhere; }
.c-atlas .at-reg-place { display: flex; flex-direction: column; align-items: flex-start; gap: 4px; min-width: 0; }
.c-atlas .at-reg-k { display: none; color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; letter-spacing: 0.07em; line-height: 1.4; text-transform: uppercase; }
.c-atlas .at-place-name { color: var(--at-ink); font-size: 14px; font-weight: 500; line-height: 1.35; }
.c-atlas .at-ip { display: inline-block; padding: 2px 6px; border-radius: 5px; background: #e8f2fa; color: var(--at-navy); font-family: var(--at-mono); font-size: 12px; line-height: 1.4; }
.c-atlas .at-times { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 6px 14px; margin: 0; min-width: 0; }
.c-atlas .at-times > div { min-width: 0; }
.c-atlas .at-times dt { color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; letter-spacing: 0.06em; line-height: 1.4; text-transform: uppercase; }
.c-atlas .at-times dd { margin: 2px 0 0; color: var(--at-ink); font-size: 12.5px; line-height: 1.42; overflow-wrap: anywhere; }
.c-atlas .at-reg-act { display: flex; justify-content: flex-end; align-items: center; min-height: 44px; }
.c-atlas .at-revoke { display: inline-flex; align-items: center; justify-content: center; min-height: 44px; padding: 0 16px; border: 1px solid #9cb9d2; border-radius: 9px; background: #ffffff; color: var(--at-navy); font-size: 13px; font-weight: 600; line-height: 1.2; white-space: nowrap; transition: background-color 0.15s ease, border-color 0.15s ease, color 0.15s ease; }
.c-atlas .at-revoke:hover { background: var(--at-coral); border-color: var(--at-coral); color: #240d0b; }
.c-atlas .at-you { display: inline-flex; align-items: center; gap: 6px; color: var(--at-cobalt); font-family: var(--at-mono); font-size: 12px; font-weight: 600; line-height: 1.4; white-space: nowrap; }
.c-atlas .at-you svg { width: 14px; height: 14px; flex: 0 0 auto; }
.c-atlas .at-reg-row.is-revoked { opacity: 0.4; background: #f0f5f8; }
.c-atlas .at-reg-row.is-revoked .at-reg-name { text-decoration: line-through; }
.c-atlas .at-reg-row.is-revoked .at-revoke { pointer-events: none; }
.c-atlas .at-footnote { display: flex; align-items: flex-start; justify-content: space-between; flex-wrap: wrap; gap: 10px 24px; margin-top: 16px; }
.c-atlas .at-footnote p { max-width: 66ch; color: var(--at-ink-2); font-size: 13.5px; line-height: 1.58; }
.c-atlas .at-footnote b { color: var(--at-navy); font-weight: 650; }

/* ===== API ===== */
.c-atlas .at-api { flex: 1 1 auto; width: 100%; max-width: 1220px; margin: 0 auto; padding: clamp(24px, 3.4cqw, 44px) clamp(16px, 3.2cqw, 44px) 46px; }
.c-atlas .at-api-head { display: flex; align-items: flex-end; justify-content: space-between; flex-wrap: wrap; gap: 18px 32px; padding-bottom: 18px; border-bottom: 1px solid var(--at-navy); }
.c-atlas .at-api-head > div:first-child { min-width: 0; flex: 1 1 460px; }
.c-atlas .at-api-head h1 { margin-top: 8px; font-size: clamp(30px, 3.5cqw, 46px); font-weight: 660; line-height: 1.05; letter-spacing: -0.028em; }
.c-atlas .at-api-lead { margin-top: 9px; max-width: 62ch; color: var(--at-ink-2); font-size: 15.5px; line-height: 1.58; }
.c-atlas .at-api-stats { display: flex; gap: 22px; }
.c-atlas .at-api-stats div { display: flex; flex-direction: column; gap: 5px; }
.c-atlas .at-api-stats span { color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; letter-spacing: 0.09em; text-transform: uppercase; }
.c-atlas .at-api-stats b { color: var(--at-cobalt); font-family: var(--at-coord); font-size: 34px; font-weight: 600; line-height: 0.9; letter-spacing: -0.03em; }
.c-atlas .at-api-stats div + div b { color: var(--at-coral-d); }
.c-atlas .at-filters { display: flex; flex-wrap: wrap; gap: 7px; margin-top: 16px; }
.c-atlas .at-filters button { display: inline-flex; align-items: center; gap: 6px; min-height: 44px; padding: 0 14px; border: 1px solid #a9c4da; border-radius: 999px; background: rgba(255, 255, 255, 0.72); color: var(--at-ink-2); font-size: 13px; font-weight: 500; line-height: 1.2; text-align: left; transition: background-color 0.15s ease, color 0.15s ease, border-color 0.15s ease; }
.c-atlas .at-filters button:hover { border-color: var(--at-cobalt); color: var(--at-navy); }
.c-atlas .at-filters button[aria-pressed="true"] { background: var(--at-navy); border-color: var(--at-navy); color: #ffffff; font-weight: 600; }
.c-atlas .at-filters button span { color: inherit; opacity: 0.65; font-family: var(--at-mono); font-size: 12px; }
.c-atlas .at-route-groups { display: flex; flex-direction: column; gap: 18px; margin-top: 20px; }
.c-atlas .at-route-group { min-width: 0; border: 1px solid var(--at-line); border-radius: 16px; background: var(--at-paper); overflow: hidden; box-shadow: 0 24px 44px -38px rgba(12, 42, 70, 0.42); }
.c-atlas .at-group-head { display: flex; align-items: flex-start; gap: 10px 14px; flex-wrap: wrap; padding: 15px 20px 14px; background: linear-gradient(180deg, #f6fbff, #ebf5fc); border-bottom: 1px solid var(--at-line); }
.c-atlas .at-group-letter { display: grid; place-items: center; flex: 0 0 auto; width: 34px; height: 34px; border-radius: 10px; background: var(--at-navy); color: #ffffff; font-family: var(--at-coord); font-size: 12px; font-weight: 600; line-height: 1; }
.c-atlas .at-group-title { min-width: 0; flex: 1 1 240px; }
.c-atlas .at-group-head h2 { font-size: clamp(21px, 2.1cqw, 26px); font-weight: 660; line-height: 1.15; letter-spacing: -0.018em; }
.c-atlas .at-group-head p { margin-top: 4px; max-width: 86ch; color: var(--at-ink-2); font-size: 13px; line-height: 1.52; }
.c-atlas .at-group-count { align-self: center; color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; letter-spacing: 0.02em; line-height: 1.4; white-space: nowrap; }
.c-atlas .at-route { display: grid; grid-template-columns: minmax(0, 0.9fr) minmax(0, 1.1fr); gap: 10px clamp(20px, 3cqw, 42px); padding: 17px 20px 18px; }
.c-atlas .at-route + .at-route { border-top: 1px solid var(--at-line-2); }
.c-atlas .at-route:hover { background: #fbfdff; }
.c-atlas .at-route-key { min-width: 0; }
.c-atlas .at-route-line { display: flex; align-items: flex-start; flex-wrap: wrap; gap: 7px 8px; }
.c-atlas .at-route-code { padding-top: 5px; color: var(--at-coral-d); font-family: var(--at-coord); font-size: 12px; font-weight: 600; letter-spacing: 0.03em; line-height: 1.3; }
.c-atlas .at-mth { display: inline-flex; align-items: center; justify-content: center; flex: 0 0 auto; min-width: 56px; height: 24px; padding: 0 8px; border: 1px solid transparent; border-radius: 6px; font-family: var(--at-mono); font-size: 12px; font-weight: 700; letter-spacing: 0.05em; line-height: 1; }
.c-atlas .at-mth-get { border-color: #a9bff0; background: var(--at-cobalt-t); color: #12368f; }
.c-atlas .at-mth-post { background: var(--at-navy); color: #ffffff; }
.c-atlas .at-mth-delete { background: var(--at-coral); color: #240d0b; }
.c-atlas .at-mth-html { border-color: #9bb7cc; background: #ffffff; color: var(--at-ink-2); }
.c-atlas .at-mth-cqrs { background: var(--at-navy); color: #ffd2cc; border-color: var(--at-navy); }
.c-atlas .at-path { color: var(--at-navy); font-family: var(--at-mono); font-size: 13px; font-weight: 600; line-height: 24px; overflow-wrap: anywhere; }
.c-atlas .at-copy { display: inline-flex; align-items: center; gap: 6px; min-height: 44px; margin-top: 2px; padding: 0 2px; color: var(--at-cobalt); font-size: 12.5px; font-weight: 600; line-height: 1.2; text-align: left; text-decoration: underline; text-decoration-thickness: 1px; text-underline-offset: 4px; }
.c-atlas .at-copy:hover { color: var(--at-navy); }
.c-atlas .at-copy svg { width: 13px; height: 13px; flex: 0 0 auto; }
.c-atlas .at-route-info { min-width: 0; }
.c-atlas .at-route-info h3 { display: flex; align-items: center; flex-wrap: wrap; gap: 6px 8px; color: var(--at-ink); font-size: 16.5px; font-weight: 650; line-height: 1.3; letter-spacing: -0.008em; }
.c-atlas .at-route-note { margin-top: 5px; color: var(--at-ink-2); font-size: 13px; line-height: 1.52; }
.c-atlas .at-rmeta { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 8px 18px; margin: 11px 0 0; padding-top: 10px; border-top: 1px dashed var(--at-line); }
.c-atlas .at-rmeta > div { min-width: 0; }
.c-atlas .at-rmeta dt { color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; letter-spacing: 0.08em; line-height: 1.4; text-transform: uppercase; }
.c-atlas .at-rmeta dd { margin: 2px 0 0; color: var(--at-navy); font-size: 12.5px; line-height: 1.48; overflow-wrap: anywhere; }
.c-atlas .at-rmeta dd.at-numval { font-family: var(--at-mono); font-size: 12px; }
.c-atlas .at-api-note { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 24px; margin-top: 20px; padding-top: 14px; border-top: 1px solid var(--at-line); color: var(--at-muted); font-family: var(--at-mono); font-size: 12px; line-height: 1.6; }

@keyframes at-spin { to { transform: rotate(360deg); } }
@keyframes at-blink { 0%, 100% { opacity: 1; } 50% { opacity: 0.3; } }
@keyframes at-sweep { from { top: 0; } to { top: calc(100% - 3px); } }
@keyframes at-pin-in { from { opacity: 0; transform: translate(-50%, -130%); } to { opacity: 1; transform: translate(-50%, -50%); } }

@container (max-width: 1200px) {
  .c-atlas .at-work-grid { grid-template-columns: minmax(0, 1fr) minmax(290px, 370px); }
  .c-atlas .at-work-grid > .at-map-panel,
  .c-atlas .at-work-grid > .at-side > .at-minicard,
  .c-atlas .at-work-grid > .at-side > .at-side-actions,
  .c-atlas .at-work-grid > .at-side > .at-coordcard { grid-column: auto; grid-row: auto; }
  .c-atlas .at-side { display: flex; flex-direction: column; gap: 14px; min-width: 0; }
}
@container (max-width: 1040px) {
  .c-atlas .at-hero { grid-template-columns: minmax(0, 1fr); gap: 28px; }
  .c-atlas .at-mapcard { max-width: 660px; }
  .c-atlas .at-work-grid { grid-template-columns: minmax(0, 1fr); }
  .c-atlas .at-side { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); align-items: start; }
  .c-atlas .at-side-actions { grid-column: 1 / -1; flex-direction: row; flex-wrap: wrap; align-items: center; gap: 10px 20px; }
  .c-atlas .at-side-actions .at-btn { width: auto; }
  .c-atlas .at-honest { flex: 1 1 280px; }
  .c-atlas .at-reg-head { display: none; }
  .c-atlas .at-reg-row { grid-template-columns: 32px minmax(0, 1fr) auto; gap: 11px 14px; padding: 16px 16px; }
  .c-atlas .at-reg-num { grid-column: 1; grid-row: 1; align-self: start; padding-top: 3px; }
  .c-atlas .at-reg-dev { grid-column: 2; grid-row: 1; }
  .c-atlas .at-reg-act { grid-column: 3; grid-row: 1; }
  .c-atlas .at-reg-place { grid-column: 2 / -1; grid-row: 2; flex-direction: row; flex-wrap: wrap; align-items: center; gap: 6px 10px; }
  .c-atlas .at-reg-k { display: inline; }
  .c-atlas .at-times { grid-column: 2 / -1; grid-row: 3; }
}
@container (max-width: 900px) {
  .c-atlas .at-login { grid-template-columns: minmax(0, 1fr); max-width: 620px; gap: 24px; }
  .c-atlas .at-login-copy > p { max-width: 52ch; }
  .c-atlas .at-facts { grid-template-columns: minmax(0, 1fr); gap: 9px; }
  .c-atlas .at-waypoints { grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 20px 24px; }
  .c-atlas .at-waypoints::before { display: none; }
  .c-atlas .at-wp { padding-top: 32px; }
}
@container (max-width: 820px) {
  .c-atlas .at-topbar { padding: 8px 14px 11px; gap: 6px 10px; min-height: 0; }
  .c-atlas .at-brand { order: 1; }
  .c-atlas .at-brandname { font-size: 18px; }
  .c-atlas .at-brandsub { font-size: 12px; }
  .c-atlas .at-topright { order: 2; margin-left: auto; }
  .c-atlas .at-user-t { display: none; }
  .c-atlas .at-user { padding: 4px; min-height: 44px; min-width: 46px; justify-content: center; }
  .c-atlas .at-nav { order: 3; width: 100%; margin-left: 0; gap: 0; padding-top: 4px; border-top: 1px solid rgba(255, 255, 255, 0.16); }
  .c-atlas .at-navbtn { flex: 1 1 0; justify-content: center; min-height: 46px; padding: 0 4px; font-size: 13px; gap: 5px; }
  .c-atlas .at-navbtn i { display: none; }
  .c-atlas .at-navbtn[aria-current="page"]::after { left: 18%; right: 18%; bottom: 4px; }
  .c-atlas .at-registry-wrap, .c-atlas .at-api, .c-atlas .at-work { padding-left: 14px; padding-right: 14px; }
  .c-atlas .at-route { grid-template-columns: minmax(0, 1fr); gap: 6px; padding: 15px 16px 16px; }
  .c-atlas .at-copy { margin-top: 0; }
  .c-atlas .at-group-head { padding: 13px 16px 12px; }
  .c-atlas .at-group-count { margin-left: 0; }
}
@container (max-width: 620px) {
  .c-atlas .at-land { padding: 24px 14px 4px; }
  .c-atlas .at-hero { gap: 24px; padding-bottom: 28px; }
  .c-atlas .at-hero h1 { font-size: clamp(31px, 9.1cqw, 42px); }
  .c-atlas .at-hl { white-space: normal; }
  .c-atlas .at-lead { font-size: 15.5px; }
  .c-atlas .at-hero-actions .at-btn { flex: 1 1 100%; }
  .c-atlas .at-mapcard-body { padding: 14px 14px 12px; }
  .c-atlas .at-mapcard-head { padding: 12px 14px; }
  .c-atlas .at-mapcard-foot { padding: 10px 14px 11px; }
  .c-atlas .at-steps { padding: 22px 0 26px; }
  .c-atlas .at-waypoints { grid-template-columns: minmax(0, 1fr); gap: 16px; margin-top: 18px; }
  .c-atlas .at-wp { padding-top: 0; padding-left: 38px; }
  .c-atlas .at-wp-dot { left: 0; top: 0; }
  .c-atlas .at-foot { padding: 13px 14px; }
  .c-atlas .at-login { padding: 24px 14px 36px; }
  .c-atlas .at-login h1 { font-size: clamp(31px, 9.1cqw, 42px); }
  .c-atlas .at-login-card { padding: 20px 16px; }
  .c-atlas .at-login-card-head { align-items: flex-start; flex-direction: column; gap: 4px; }
  .c-atlas .at-work { padding-top: 20px; padding-bottom: 30px; }
  .c-atlas .at-work-head h1 { font-size: 28px; }
  .c-atlas .at-map-panel-head { padding: 14px 14px 12px; }
  .c-atlas .at-paper-meta { flex-direction: row; flex-wrap: wrap; gap: 4px 12px; text-align: left; }
  .c-atlas .at-doc { padding: 8px 14px 12px; }
  .c-atlas .at-docrow { grid-template-columns: 28px minmax(0, 1fr); gap: 8px; }
  .c-atlas .at-goff { display: none; }
  .c-atlas .at-linetext { font-size: 16.5px; line-height: 1.68; }
  .c-atlas .at-ruler { margin-right: 12px; }
  .c-atlas .at-tick { font-size: 12px; }
  .c-atlas .at-docfoot { padding: 10px 14px 11px; }
  .c-atlas .at-scan-progress { top: 62px; right: 10px; font-size: 12px; }
  .c-atlas .at-side { display: flex; flex-direction: column; gap: 12px; }
  .c-atlas .at-side-actions { flex-direction: column; align-items: stretch; gap: 10px; }
  .c-atlas .at-side-actions .at-btn { width: 100%; }
  .c-atlas .at-minicard .at-minimap { margin: 10px 10px 4px; padding: 12px 12px 12px 10px; }
  .c-atlas .at-registry-wrap { padding-top: 22px; padding-bottom: 34px; }
  .c-atlas .at-pagehead-side { width: 100%; justify-content: space-between; align-items: flex-end; }
  .c-atlas .at-reg-row { grid-template-columns: 26px minmax(0, 1fr); gap: 10px 10px; padding: 14px 13px; }
  .c-atlas .at-reg-num { padding-top: 2px; }
  .c-atlas .at-reg-dev { grid-column: 2; }
  .c-atlas .at-reg-act { grid-column: 2 / -1; grid-row: 4; justify-content: flex-start; }
  .c-atlas .at-reg-place { grid-column: 2 / -1; grid-row: 2; }
  .c-atlas .at-times { grid-column: 2 / -1; grid-row: 3; grid-template-columns: minmax(0, 1fr); gap: 5px; }
  .c-atlas .at-revoke { width: 100%; }
  .c-atlas .at-reg-name { font-size: 16.5px; }
  .c-atlas .at-api { padding-top: 22px; padding-bottom: 34px; }
  .c-atlas .at-api-head h1 { font-size: 29px; }
  .c-atlas .at-route-groups { gap: 14px; }
  .c-atlas .at-rmeta { grid-template-columns: minmax(0, 1fr); gap: 7px; }
  .c-atlas .at-group-letter { width: 30px; height: 30px; border-radius: 8px; font-size: 12px; }
  .c-atlas .at-pagehead-side .at-btn { flex: 1 1 100%; }
  .c-atlas .at-count b { font-size: 34px; }
}
@media (prefers-reduced-motion: reduce) {
  .c-atlas .at-pin,
  .c-atlas .at-scan-progress i,
  .c-atlas .at-navbtn,
  .c-atlas .at-btn,
  .c-atlas .ent { animation: none !important; transition: none !important; }
  .c-atlas .at-work-grid.is-scanning .at-scanbar { animation: none !important; opacity: 1; top: 50%; }
}
`;

  function atIco(name) {
    var icons = {
      mark: '<circle cx="12" cy="12" r="7.5"/><path d="M12 2.5v5M12 16.5v5M2.5 12h5M16.5 12h5"/><circle cx="12" cy="12" r="1.5" fill="currentColor" stroke="none"/>',
      arrow: '<path d="M5 12h14M13.5 6.5 19 12l-5.5 5.5"/>',
      refresh: '<path d="M20 11.5a8 8 0 1 0-2.4 6.3"/><path d="M20 5v6.5h-6.5"/>',
      copy: '<rect x="9" y="9" width="11" height="11" rx="2"/><path d="M5.5 15H5a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1h9a1 1 0 0 1 1 1v.5"/>',
      lock: '<rect x="5" y="10.5" width="14" height="10" rx="2"/><path d="M8 10.5V8a4 4 0 0 1 8 0v2.5"/>'
    };

    return '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false">' + (icons[name] || '') + '</svg>';
  }

  function pad3(value) {
    if (value < 10) {
      return '00' + value;
    }

    if (value < 100) {
      return '0' + value;
    }

    return String(value);
  }

  function atHeader(ctx, scenario) {
    var items = [
      ['overview', 'Обзор', '01'],
      ['scan', 'Проверка', '02'],
      ['sessions', 'Сессии', '03'],
      ['api', 'API', '04']
    ];
    var active = ['overview', 'scan', 'sessions', 'api'].indexOf(scenario) >= 0 ? scenario : '';
    var nav = items.map(function (item) {
      var current = active === item[0] ? ' aria-current="page"' : '';

      return '<button type="button" class="at-navbtn" data-go="' + item[0] + '"' + current + '><i aria-hidden="true">' + item[2] + '</i>' + item[1] + '</button>';
    }).join('');
    var right = '';

    if (scenario === 'login') {
      right = '<span class="at-guest">гость · демо-вход</span>';
    } else if (scenario === 'overview') {
      right = '<button type="button" class="at-enter" data-go="login">Войти' + atIco('arrow') + '</button>';
    } else {
      right = '<button type="button" class="at-user" data-go="login" aria-label="Демо-профиль: ' + ctx.esc(ctx.user.name) + '. Открыть экран входа"><span class="at-avatar" aria-hidden="true">' + ctx.esc(ctx.user.initials) + '</span><span class="at-user-t"><b>' + ctx.esc(ctx.user.name) + '</b><span>' + ctx.esc(ctx.user.roleLabel) + ' · демо</span></span></button>';
    }

    return '<header class="at-topbar">' +
      '<button type="button" class="at-brand" data-go="overview" aria-label="Анонимайзер — обзор"><span class="at-brandmark" aria-hidden="true">' + atIco('mark') + '</span><span class="at-brandname">Анонимайзер</span><span class="at-brandsub">Атлас</span></button>' +
      '<nav class="at-nav" aria-label="Разделы">' + nav + '</nav>' +
      '<div class="at-topright">' + right + '</div>' +
      '</header>';
  }

  function atFoot(text) {
    return '<footer class="at-foot"><span>Анонимайзер · Атлас · WebUI</span><span>' + text + '</span></footer>';
  }

  function atMinimap(ctx) {
    var rows = lineRows(ctx);
    var fl = findingLines(ctx);
    var maxLen = 1;

    rows.forEach(function (row) {
      if (row.plain.length > maxLen) {
        maxLen = row.plain.length;
      }
    });

    return rows.map(function (row, rowIndex) {
      var width = Math.max(16, Math.round(row.plain.length / maxLen * 100));
      var pins = fl.filter(function (entry) {
        return entry.lineIndex === rowIndex;
      }).map(function (entry, pinIndex) {
        var f = entry.finding;
        var center = entry.inLineOffset + f.length / 2;
        var left = row.plain.length ? Math.max(4, Math.min(96, center / row.plain.length * 100)) : 0;
        var order = ctx.sample.findings.indexOf(f);

        return '<span class="at-pin at-pin-' + f.cat + '" data-cat="' + f.cat + '" style="left:' + left.toFixed(1) + '%" aria-hidden="true">' + pad2(order + 1) + '</span>';
      }).join('');

      return '<div class="at-mrow"><span class="at-mrow-n" aria-hidden="true">' + row.number + '</span><div class="at-mtrack" style="width:' + width + '%"><span class="at-mline" aria-hidden="true"></span>' + pins + '</div></div>';
    }).join('');
  }

  function atLegend(ctx) {
    var c = demoCounts(ctx);

    return '<div class="at-maplegend">' +
      '<span><i class="at-shape at-shape-phone" aria-hidden="true"></i>Телефон <b>' + pad2(c.phone) + '</b></span>' +
      '<span><i class="at-shape at-shape-email" aria-hidden="true"></i>Эл. почта <b>' + pad2(c.email) + '</b></span>' +
      '<span><i class="at-shape at-shape-inn" aria-hidden="true"></i>ИНН <b>' + pad2(c.inn) + '</b></span>' +
      '</div>';
  }

  function renderAtlasOverview(ctx) {
    var s = ctx.sample;
    var c = demoCounts(ctx);
    var len = totalTextLength(ctx);
    var waypoints = [
      ['01', 'Найти', 'ScanText читает текст и возвращает находки: категорию, start и length.'],
      ['02', 'Проверить', 'Каждая метка видна на карте документа; человек решает, что оставить.'],
      ['03', 'Заменить', 'Одна сущность получает один обратимый маркер — связи не рвутся.'],
      ['04', 'Вернуть', 'Ответ ИИ приходит с маркерами; оригиналы возвращаются на свои места.']
    ].map(function (item) {
      return '<li class="at-wp"><span class="at-wp-dot" aria-hidden="true">' + item[0] + '</span><h3>' + item[1] + '</h3><p>' + item[2] + '</p></li>';
    }).join('');

    return '<div class="at-root at-public">' +
      atHeader(ctx, 'overview') +
      '<main class="at-land">' +
      '<section class="at-hero" aria-label="Обзор продукта">' +
      '<div class="at-hero-copy">' +
      '<p class="at-kicker">Атлас персональных данных · self-hosted</p>' +
      '<h1>Найдите персональные данные <span class="at-hl">до отправки в ИИ</span>.</h1>' +
      '<p class="at-lead">Анонимайзер показывает каждую находку на карте документа — с точными координатами start и length, — заменяет её обратимым маркером и возвращает оригиналы после ответа ИИ. Всё на вашем сервере.</p>' +
      '<div class="at-hero-actions">' +
      '<button type="button" class="at-btn at-btn-primary" data-go="scan">Проверить документ' + atIco('arrow') + '</button>' +
      '<button type="button" class="at-btn at-btn-ghost" data-go="login">Войти в систему</button>' +
      '</div>' +
      '<div class="at-facts">' +
      '<div><b>start · length</b><span>точные координаты каждой находки</span></div>' +
      '<div><b>1 сущность → 1 маркер</b><span>обратимая замена без разрыва связей</span></div>' +
      '<div><b>self-hosted</b><span>документы не покидают ваш контур</span></div>' +
      '</div>' +
      '</div>' +
      '<aside class="at-mapcard" aria-label="Карта находок демонстрационного договора">' +
      '<div class="at-mapcard-head"><span class="at-mapcard-title">Карта находок</span><span class="at-mapcard-scale">' + ctx.esc(s.title) + ' · ' + len + ' знаков</span></div>' +
      '<div class="at-mapcard-body">' +
      '<div class="at-minimap" role="img" aria-label="Схема из четырёх строк документа с пятью пронумерованными метками находок">' + atMinimap(ctx) + '</div>' +
      atLegend(ctx) +
      '</div>' +
      '<div class="at-mapcard-foot"><span>метки 01–05 · ' + c.total + ' ' + plural(c.total, 'находка', 'находки', 'находок') + '</span><span>позиции в UTF-16</span></div>' +
      '</aside>' +
      '</section>' +
      '<section class="at-steps" aria-label="Маршрут работы с документом">' +
      '<div class="at-steps-head"><p class="at-kicker">Маршрут</p><h2>От находки до восстановления — четыре точки</h2></div>' +
      '<ol class="at-waypoints">' + waypoints + '</ol>' +
      '</section>' +
      '</main>' +
      atFoot('self-hosted · демо-данные синтетические · прототип интерфейса') +
      '</div>';
  }

  function atLoginForm(ctx) {
    return '<form class="at-form" data-demo="login" novalidate>' +
      '<label class="at-field"><span class="at-label">Рабочая почта</span><input name="email" type="email" value="' + ctx.esc(ctx.demo.email) + '" autocomplete="username" inputmode="email" spellcheck="false" placeholder="name@company.ru"></label>' +
      '<div class="at-passrow">' +
      '<label class="at-field"><span class="at-label">Пароль</span><input name="password" type="password" value="' + ctx.esc(ctx.demo.password) + '" autocomplete="current-password" spellcheck="false"></label>' +
      '<button type="button" class="at-reveal" data-action="toggle-password" data-toggle-password aria-pressed="false"><span class="at-on">Показать</span><span class="at-off">Скрыть</span></button>' +
      '</div>' +
      '<button type="submit" class="at-btn at-btn-primary at-wide at-submit">Войти</button>' +
      '<div class="at-feedback" data-demo="login-feedback" role="status" aria-live="polite"></div>' +
      '</form>';
  }

  function renderAtlasLogin(ctx) {
    var proto = [
      ['A', 'Запрос', 'POST /api/auth/login'],
      ['B', 'Защита', 'CSRF · заголовок X-CSRF-TOKEN'],
      ['C', 'Ответ', '200 · { id, email, role }'],
      ['D', 'Сессия', 'cookie __Host-anonymizer.session']
    ].map(function (row) {
      return '<li><span class="at-proto-key" aria-hidden="true">' + row[0] + '</span><span class="at-proto-name">' + row[1] + '</span><code>' + ctx.esc(row[2]) + '</code></li>';
    }).join('');

    return '<div class="at-root">' +
      atHeader(ctx, 'login') +
      '<main class="at-login">' +
      '<div class="at-login-copy">' +
      '<p class="at-kicker">Точка входа · доступ к контуру</p>' +
      '<h1>Точка входа в Атлас</h1>' +
      '<p>Войдите, чтобы проверить документ, увидеть карту находок и управлять своими устройствами. Учётные данные проверяет ваш сервер.</p>' +
      '<ul class="at-proto">' + proto + '</ul>' +
      '</div>' +
      '<section class="at-login-card" aria-label="Лист входа">' +
      '<div class="at-login-card-head"><h2>Лист входа</h2><span class="at-coords-badge">ШИРОТА ДОСТУПА · 01</span></div>' +
      atLoginForm(ctx) +
      '<p class="at-demo-note"><b>Демо-доступ.</b> Синтетическая учётная запись уже в полях. Запрос никуда не отправляется; «Показать» лишь раскрывает пароль на экране.</p>' +
      '<button type="button" class="at-linkbtn" data-go="overview">← На общую карту</button>' +
      '</section>' +
      '</main>' +
      atFoot('демо-данные синтетические · ранняя разработка') +
      '</div>';
  }

  function renderAtlasScan(ctx) {
    var s = ctx.sample;
    var c = demoCounts(ctx);
    var len = totalTextLength(ctx);
    var rows = lineRows(ctx);
    var fl = findingLines(ctx);
    var tickCount = 6;
    var ticks = '';

    for (var t = 0; t <= tickCount; t += 1) {
      var fraction = t / tickCount;
      var label = Math.round(len * fraction);

      ticks += '<span class="at-tick" style="left:' + (fraction * 100).toFixed(2) + '%">' + label + '</span>';
    }

    var docRows = rows.map(function (row) {
      return '<div class="at-docrow at-line"><span class="at-gutter" aria-hidden="true"><span class="at-gnum">' + row.number + '</span><span class="at-goff">+' + pad3(row.start) + '</span></span><p class="at-linetext">' + row.html + '</p></div>';
    }).join('');
    var layers = '<button type="button" class="at-layer" data-scan-filter="all" aria-pressed="true"><span class="at-layer-name">Все слои</span><span class="at-layer-count">' + pad2(c.total) + '</span></button>' +
      ['phone', 'email', 'inn'].map(function (cat) {
        var names = { phone: 'Телефон', email: 'Эл. почта', inn: 'ИНН' };

        return '<button type="button" class="at-layer" data-scan-filter="' + cat + '" aria-pressed="false"><i class="at-shape at-shape-' + cat + '" aria-hidden="true"></i><span class="at-layer-name">' + names[cat] + '</span><span class="at-layer-count">' + pad2(c[cat]) + '</span></button>';
      }).join('');
    var coords = fl.map(function (entry, index) {
      var f = entry.finding;

      return '<li class="at-coord" data-cat="' + f.cat + '" data-finding-row>' +
        '<span class="at-cpin at-cpin-' + f.cat + '" aria-hidden="true">' + pad2(index + 1) + '</span>' +
        '<div class="at-cbody">' +
        '<div class="at-ctop"><span class="at-ccat">' + ctx.esc(f.label) + '</span><span class="at-cline">строка ' + entry.lineNumber + ' · +' + pad3(entry.inLineOffset) + '</span></div>' +
        '<code class="at-cval">' + ctx.esc(f.value) + '</code>' +
        '<dl class="at-cmeta"><div><dt>start</dt><dd>' + f.start + '</dd></div><div><dt>length</dt><dd>' + f.length + '</dd></div><div><dt>enum</dt><dd>' + f.enumValue + '</dd></div></dl>' +
        '</div>' +
        '</li>';
    }).join('');

    return '<div class="at-root">' +
      atHeader(ctx, 'scan') +
      '<main class="at-work">' +
      '<header class="at-work-head">' +
      '<div><p class="at-kicker">Рабочий стол · ScanText</p><h1>Проверка текста</h1></div>' +
      '<div class="at-work-tags"><span class="at-tag at-tag-navy">ScanText · CQRS-конвейер</span><span class="at-tag at-tag-coral">HTTP-маршрута пока нет</span></div>' +
      '</header>' +
      '<div class="at-work-grid" data-scan-root>' +
      '<section class="at-map-panel" aria-label="Документ на карте">' +
      '<div class="at-scanbar" aria-hidden="true"></div>' +
      '<div class="at-scan-progress" aria-hidden="true"><i></i>Сканируем текст…</div>' +
      '<div class="at-map-panel-head">' +
      '<div><p class="at-kicker">Документ · лист 01</p><h2>' + ctx.esc(s.title) + '</h2><p class="at-paper-sub">' + ctx.esc(s.subtitle) + '</p></div>' +
      '<div class="at-paper-meta"><span>' + pad2(rows.length) + ' строки</span><span>' + len + ' знаков UTF-16</span></div>' +
      '</div>' +
      '<div class="at-doc at-marked">' +
      '<div class="at-docrow at-ruler-row"><span class="at-gutter" aria-hidden="true"></span><div class="at-ruler" aria-hidden="true">' + ticks + '</div></div>' +
      docRows +
      '</div>' +
      '<div class="at-docfoot"><span>слева — номер строки и её смещение от начала текста</span><span>Найдено: <b>' + c.total + '</b></span></div>' +
      '</section>' +
      '<aside class="at-side" aria-label="Мини-карта, слои и координаты находок">' +
      '<section class="at-card at-minicard" aria-label="Мини-карта документа">' +
      '<div class="at-card-head"><h2>Мини-карта</h2><span class="at-card-meta">' + rows.length + ' строки · ' + len + ' знаков</span></div>' +
      '<div class="at-minimap" role="img" aria-label="Схема строк документа с пятью пронумерованными метками находок">' + atMinimap(ctx) + '</div>' +
      '<div class="at-layers" role="group" aria-label="Слои категорий и фильтр находок">' + layers + '</div>' +
      '<span class="at-scope-note"></span>' +
      '</section>' +
      '<section class="at-card at-coordcard" aria-label="Координаты находок">' +
      '<div class="at-card-head"><h2>Координаты находок</h2><span class="at-card-meta">start · length · enum</span></div>' +
      '<ol class="at-coordlist">' + coords + '</ol>' +
      '</section>' +
      '<div class="at-side-actions">' +
      '<button type="button" class="at-btn at-btn-primary" data-action="scan"><span class="at-rescan-ico" aria-hidden="true">' + atIco('refresh') + '</span>Проверить ещё раз</button>' +
      '<p class="at-honest">ScanText — CQRS-конвейер. HTTP-маршрута пока нет: экран показывает работу сценария, а не обращение к API.</p>' +
      '</div>' +
      '</aside>' +
      '</div>' +
      '</main>' +
      atFoot('ScanText · CQRS-конвейер · координаты в UTF-16') +
      '</div>';
  }

  function renderAtlasSessions(ctx) {
    var others = sessionCount(ctx);
    var rows = ctx.sessions.map(function (session, index) {
      var isCurrent = !!session.current;
      var rowAttr = isCurrent ? '' : ' data-session-row';
      var badge = isCurrent ? '<span class="at-badge-cur">текущая</span>' : '';
      var action = isCurrent
        ? '<span class="at-you">' + atIco('lock') + 'Это вы</span>'
        : '<button type="button" class="at-revoke" data-action="revoke-session" aria-label="Завершить сессию: ' + ctx.esc(session.device) + ', ' + ctx.esc(session.place) + '">Завершить</button>';

      return '<article class="at-reg-row' + (isCurrent ? ' is-current' : '') + '"' + rowAttr + '>' +
        '<div class="at-reg-num" aria-hidden="true">' + pad2(index + 1) + '</div>' +
        '<div class="at-reg-dev"><div class="at-reg-name">' + ctx.esc(session.device) + badge + '</div><span class="at-reg-sub">ID ' + ctx.esc(String(session.id).slice(0, 8)) + ' · ' + ctx.esc(session.browser) + ' · ' + ctx.esc(session.system) + '</span></div>' +
        '<div class="at-reg-place"><span class="at-reg-k">Точка входа</span><span class="at-place-name">' + ctx.esc(session.place) + '</span><span class="at-ip">' + ctx.esc(session.ip) + '</span></div>' +
        '<dl class="at-times"><div><dt>Вход</dt><dd>' + ctx.esc(session.createdLabel) + '</dd></div><div><dt>Активность</dt><dd>' + ctx.esc(session.activityLabel) + '</dd></div><div><dt>Истекает</dt><dd>' + ctx.esc(session.expiresLabel) + '</dd></div></dl>' +
        '<div class="at-reg-act">' + action + '</div>' +
        '</article>';
    }).join('');

    return '<div class="at-root">' +
      atHeader(ctx, 'sessions') +
      '<main class="at-registry-wrap" data-sessions-root>' +
      '<header class="at-pagehead">' +
      '<div><p class="at-kicker">Реестр · точки входа</p><h1>Сессии и устройства</h1><p class="at-lead">' + ctx.sessions.length + ' активные сессии. Текущая отмечена кобальтом и остаётся до выхода; остальные точки входа можно отозвать по одной или все сразу.</p></div>' +
      '<div class="at-pagehead-side"><div class="at-count"><span class="at-kicker">Других сессий</span><b data-session-count>' + others + '</b></div><button type="button" class="at-btn at-btn-coral" data-action="revoke-others">Завершить остальные</button></div>' +
      '</header>' +
      '<p class="at-feedback" data-demo="sessions-feedback" role="status" aria-live="polite"></p>' +
      '<section class="at-registry" aria-label="Активные сессии и устройства">' +
      '<div class="at-reg-head" aria-hidden="true"><span>№</span><span>A · Устройство</span><span>B · Точка входа</span><span>C · Хронология</span><span>D · Действие</span></div>' +
      rows +
      '</section>' +
      '<div class="at-footnote">' +
      '<p><b>Если устройство вам незнакомо</b>, завершите его сессию и смените пароль: смена пароля отзывает все активные сессии. Текущая сессия при этом остаётся до выхода.</p>' +
      '<button type="button" class="at-linkbtn" data-go="api">Сессии в атласе API →</button>' +
      '</div>' +
      '</main>' +
      atFoot('сессии · синтетические данные · демо') +
      '</div>';
  }

  function atRoute(ctx, route, letter, index) {
    var method = methodKey(route.method);
    var tag = route.tag ? '<span class="at-tag' + (route.group === 'pipeline' ? ' at-tag-cqrs' : (route.group === 'email' || route.tag.indexOf('Development') >= 0 ? ' at-tag-coral' : '')) + '">' + ctx.esc(route.tag) + '</span>' : '';
    var isCqrs = route.method === 'CQRS';

    return '<article class="at-route" data-route="' + ctx.esc(route.id) + '">' +
      '<div class="at-route-key">' +
      '<div class="at-route-line"><span class="at-route-code" aria-hidden="true">' + letter + (index + 1) + '</span><span class="at-mth at-mth-' + method + '">' + ctx.esc(route.method) + '</span><code class="at-path">' + ctx.esc(route.path) + '</code></div>' +
      '<button type="button" class="at-copy" data-action="copy" data-copy="' + ctx.esc(route.path) + '" aria-label="Копировать ' + (isCqrs ? 'имя сценария ' : 'путь ') + ctx.esc(route.path) + '">Копировать ' + (isCqrs ? 'имя' : 'путь') + '</button>' +
      '</div>' +
      '<div class="at-route-info">' +
      '<h3>' + ctx.esc(route.title) + tag + '</h3>' +
      '<p class="at-route-note">' + ctx.esc(route.note) + '</p>' +
      '<dl class="at-rmeta">' +
      '<div><dt>Доступ</dt><dd>' + ctx.esc(route.access) + '</dd></div>' +
      '<div><dt>CSRF</dt><dd>' + ctx.esc(route.csrf) + '</dd></div>' +
      '<div><dt>Успех</dt><dd class="at-numval">' + ctx.esc(route.success) + '</dd></div>' +
      '<div><dt>Ошибки</dt><dd' + (route.errors !== '—' ? ' class="at-numval"' : '') + '>' + ctx.esc(route.errors) + '</dd></div>' +
      '</dl>' +
      '</div>' +
      '</article>';
  }

  function renderAtlasApi(ctx) {
    var api = ctx.api;
    var letters = 'ABCDEFGHIJ';
    var httpCount = api.groups.reduce(function (sum, group) {
      return sum + (group.id === 'pipeline' ? 0 : group.routes.length);
    }, 0);
    var filters = '<div class="at-filters" role="group" aria-label="Фильтр групп маршрутов">' +
      '<button type="button" data-api-filter="all" aria-pressed="true">Все</button>' +
      api.groups.map(function (group) {
        return '<button type="button" data-api-filter="' + ctx.esc(group.id) + '" aria-pressed="false">' + apiShortLabel(group.id) + ' <span>' + group.routes.length + '</span></button>';
      }).join('') +
      '</div>';
    var groups = api.groups.map(function (group, groupIndex) {
      var letter = letters[groupIndex];
      var count = group.routes.length;
      var isPipeline = group.id === 'pipeline';
      var unit = isPipeline ? plural(count, 'сценарий', 'сценария', 'сценариев') : routeUnit(count);

      return '<section class="at-route-group" data-api-group="' + ctx.esc(group.id) + '" aria-label="' + ctx.esc(group.label) + '">' +
        '<header class="at-group-head"><span class="at-group-letter" aria-hidden="true">' + letter + '</span><div class="at-group-title"><h2>' + ctx.esc(group.label) + '</h2><p>' + ctx.esc(group.note) + '</p></div><span class="at-group-count">' + count + ' ' + unit + '</span></header>' +
        group.routes.map(function (route, routeIndex) {
          return atRoute(ctx, route, letter, routeIndex);
        }).join('') +
        '</section>';
    }).join('');

    return '<div class="at-root">' +
      atHeader(ctx, 'api') +
      '<main class="at-api">' +
      '<header class="at-api-head">' +
      '<div><p class="at-kicker">Легенда · HTTP и CQRS</p><h1>Атлас маршрутов API</h1><p class="at-api-lead">' + httpCount + ' HTTP-маршрута и один CQRS-сценарий ScanText. Каждая группа — раздел легенды: метод, путь, доступ, CSRF и ответы собраны в одной координате строки.</p></div>' +
      '<div class="at-api-stats"><div><span>HTTP-маршрутов</span><b>' + httpCount + '</b></div><div><span>CQRS-сценариев</span><b>1</b></div></div>' +
      '</header>' +
      filters +
      '<div class="at-route-groups">' + groups + '</div>' +
      '<div class="at-api-note"><span>Почтовые действия доступны при включённой доставке; OpenAPI — только в Development.</span><span>ScanText — CQRS-конвейер, HTTP-маршрута пока нет.</span></div>' +
      '</main>' +
      atFoot('справочник API · текущий контур · демо') +
      '</div>';
  }

  function renderAtlas(scenario, ctx) {
    if (scenario === 'login') {
      return renderAtlasLogin(ctx);
    }

    if (scenario === 'scan') {
      return renderAtlasScan(ctx);
    }

    if (scenario === 'sessions') {
      return renderAtlasSessions(ctx);
    }

    if (scenario === 'api') {
      return renderAtlasApi(ctx);
    }

    return renderAtlasOverview(ctx);
  }

  var ATLAS_CONCEPT = {
    id: 'atlas',
    group: 'uupm',
    number: 'U3',
    name: 'Атлас',
    latin: 'ATLAS',
    thesis: 'Картографический рабочий стол: документ — карта, находки — метки с координатами, сессии — реестр точек входа.',
    approach: 'Светло-голубое небо и тёмный навигационный синий, кобальт для действий и коралл для меток. Golos Text ведёт интерфейс, JetBrains Mono отвечает за пути и код, Unbounded — за координаты и счётчики. Мини-карта, линейка смещений и слои категорий превращают проверку в точный инструмент аналитика.',
    palette: ['#E7F2F9', '#0C2A46', '#1C4FD6', '#E8544A'],
    fonts: 'Golos Text · JetBrains Mono · Unbounded',
    render: renderAtlas
  };

  var CSS_CLEAR = `
.c-clear {
  --cl-bg: #fbf1d9;
  --cl-bg-2: #f7e9c8;
  --cl-milk: #fffbf2;
  --cl-white: #ffffff;
  --cl-ink: #14264b;
  --cl-ink-2: #2f4166;
  --cl-muted: #4d5e7c;
  --cl-blue: #cfe4f8;
  --cl-blue-2: #b9d7f3;
  --cl-blue-deep: #1c56a6;
  --cl-tomato: #e2593f;
  --cl-tomato-d: #9c3322;
  --cl-tomato-t: #fbdcd3;
  --cl-butter: #ffe7a4;
  --cl-line: rgba(20, 38, 75, 0.14);
  --cl-line-2: rgba(20, 38, 75, 0.09);
  --cl-rubik: 'Rubik Variable', sans-serif;
  --cl-onest: 'Onest Variable', sans-serif;
  font-family: 'Onest Variable', sans-serif;
  font-size: 16px;
  line-height: 1.55;
  color: var(--cl-ink);
  background: var(--cl-bg);
  -webkit-font-smoothing: antialiased;
  text-rendering: optimizeLegibility;
}
.c-clear button { font-family: inherit; cursor: pointer; }
.c-clear button:focus-visible,
.c-clear input:focus-visible,
.c-clear summary:focus-visible { outline: 3px solid var(--cl-ink); outline-offset: 3px; }
.c-clear .cl-root {
  display: flex;
  flex-direction: column;
  min-height: 100%;
  background: radial-gradient(900px 460px at 88% -8%, #fff8e6 0%, rgba(255, 248, 230, 0) 66%), var(--cl-bg);
  color: var(--cl-ink);
}
.c-clear .cl-eyebrow {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  color: var(--cl-tomato-d);
  font-family: var(--cl-rubik);
  font-size: 13px;
  font-weight: 550;
  letter-spacing: 0.01em;
  line-height: 1.4;
}
.c-clear .cl-eyebrow::before { content: ""; flex: 0 0 auto; width: 9px; height: 9px; border-radius: 50%; background: var(--cl-tomato); }

/* Шапка */
.c-clear .cl-top { display: flex; align-items: center; flex-wrap: wrap; gap: 8px 16px; padding: 14px clamp(16px, 3.2cqw, 38px); }
.c-clear .cl-brand { display: inline-flex; align-items: center; gap: 10px; min-height: 46px; color: var(--cl-ink); text-align: left; }
.c-clear .cl-brandmark { display: grid; place-items: center; flex: 0 0 auto; width: 40px; height: 40px; border-radius: 13px; background: var(--cl-ink); color: var(--cl-blue); }
.c-clear .cl-brandmark svg { width: 23px; height: 23px; }
.c-clear .cl-brandname { font-family: var(--cl-rubik); font-size: 21px; font-weight: 600; letter-spacing: -0.015em; line-height: 1; }
.c-clear .cl-brandsub { display: inline-flex; align-items: center; min-height: 24px; padding: 0 9px; border-radius: 999px; background: var(--cl-blue); color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 12px; font-weight: 500; line-height: 1; }
.c-clear .cl-nav { display: flex; align-items: center; gap: 4px; margin-left: auto; }
.c-clear .cl-navbtn { display: inline-flex; align-items: center; gap: 7px; min-height: 46px; padding: 0 14px; border-radius: 999px; color: var(--cl-ink-2); font-family: var(--cl-rubik); font-size: 14.5px; font-weight: 450; line-height: 1.2; text-align: left; transition: background-color 0.16s ease, color 0.16s ease; }
.c-clear .cl-navbtn svg { width: 18px; height: 18px; flex: 0 0 auto; }
.c-clear .cl-navbtn:hover { background: rgba(255, 255, 255, 0.72); color: var(--cl-ink); }
.c-clear .cl-navbtn[aria-current="page"] { background: var(--cl-ink); color: var(--cl-milk); font-weight: 550; }
.c-clear .cl-topright { display: flex; align-items: center; gap: 8px; margin-left: 6px; }
.c-clear .cl-user { display: inline-flex; align-items: center; gap: 9px; min-height: 46px; padding: 4px 10px 4px 4px; border-radius: 999px; background: rgba(255, 255, 255, 0.6); color: var(--cl-ink); text-align: left; transition: background-color 0.16s ease; }
.c-clear .cl-user:hover { background: var(--cl-white); }
.c-clear .cl-avatar { display: grid; place-items: center; flex: 0 0 auto; width: 36px; height: 36px; border-radius: 50%; background: var(--cl-blue); color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 13px; font-weight: 600; letter-spacing: 0.01em; }
.c-clear .cl-user-t { display: flex; flex-direction: column; line-height: 1.25; }
.c-clear .cl-user-t b { font-family: var(--cl-rubik); font-size: 13.5px; font-weight: 500; color: var(--cl-ink); }
.c-clear .cl-user-t span { color: var(--cl-muted); font-size: 12px; }
.c-clear .cl-enter { display: inline-flex; align-items: center; gap: 8px; min-height: 46px; padding: 0 18px; border-radius: 999px; border: 2px solid var(--cl-ink); color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 14.5px; font-weight: 500; line-height: 1.2; transition: background-color 0.16s ease, color 0.16s ease; }
.c-clear .cl-enter:hover { background: var(--cl-ink); color: var(--cl-milk); }
.c-clear .cl-enter svg { width: 17px; height: 17px; }
.c-clear .cl-guest { display: inline-flex; align-items: center; min-height: 32px; padding: 0 12px; border-radius: 999px; background: var(--cl-blue); color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 13px; font-weight: 500; white-space: nowrap; }

/* Кнопки, формы, обратная связь */
.c-clear .cl-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 9px;
  min-height: 52px;
  padding: 0 24px;
  border: 2px solid transparent;
  border-radius: 15px;
  font-family: var(--cl-rubik);
  font-size: 16px;
  font-weight: 550;
  line-height: 1.2;
  letter-spacing: 0.002em;
  text-align: center;
  transition: background-color 0.16s ease, color 0.16s ease, border-color 0.16s ease, box-shadow 0.16s ease;
}
.c-clear .cl-btn svg { width: 20px; height: 20px; flex: 0 0 auto; }
.c-clear .cl-btn-primary { background: var(--cl-ink); color: var(--cl-milk); box-shadow: 0 12px 22px -14px rgba(20, 38, 75, 0.6); }
.c-clear .cl-btn-primary:hover { background: #1e3768; }
.c-clear .cl-btn-soft { background: var(--cl-blue); color: var(--cl-ink); }
.c-clear .cl-btn-soft:hover { background: var(--cl-blue-2); }
.c-clear .cl-btn-tomato { background: var(--cl-tomato); color: #260d08; font-weight: 600; }
.c-clear .cl-btn-tomato:hover { background: #ee6b52; }
.c-clear .cl-btn-line { border-color: var(--cl-ink); color: var(--cl-ink); background: transparent; }
.c-clear .cl-btn-line:hover { background: var(--cl-ink); color: var(--cl-milk); }
.c-clear .cl-linkbtn { display: inline-flex; align-items: center; gap: 6px; min-height: 44px; color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 14px; font-weight: 500; line-height: 1.3; text-align: left; text-decoration: underline; text-decoration-color: var(--cl-tomato); text-decoration-thickness: 2px; text-underline-offset: 5px; transition: color 0.16s ease; }
.c-clear .cl-linkbtn:hover { color: var(--cl-tomato-d); }
.c-clear .cl-feedback { font-size: 14.5px; line-height: 1.55; }
.c-clear [data-demo="login-feedback"]:not(:empty) { display: block; margin-top: 2px; padding: 12px 14px; border-radius: 14px; border-left: 4px solid var(--cl-blue-deep); background: var(--cl-blue); color: var(--cl-ink); font-weight: 500; }
.c-clear .cl-form.has-error [data-demo="login-feedback"]:not(:empty) { border-left-color: var(--cl-tomato-d); background: var(--cl-tomato-t); color: #6e2114; }
.c-clear [data-demo="sessions-feedback"]:not(:empty) { display: block; margin: 0 0 14px; padding: 12px 16px; border-radius: 16px; border-left: 4px solid var(--cl-blue-deep); background: var(--cl-blue); color: var(--cl-ink); font-weight: 500; }
.c-clear .is-error[data-demo="sessions-feedback"]:not(:empty), .c-clear .is-error[data-demo="sessions-feedback"]:not(:empty) { border-left-color: var(--cl-tomato-d); background: var(--cl-tomato-t); color: #6e2114; }
.c-clear .cl-form { display: flex; flex-direction: column; gap: 15px; }
.c-clear .cl-field { display: flex; flex-direction: column; gap: 6px; min-width: 0; }
.c-clear .cl-label { color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 14px; font-weight: 500; line-height: 1.35; }
.c-clear .cl-form input { width: 100%; height: 56px; padding: 0 16px; border: 2px solid rgba(20, 38, 75, 0.2); border-radius: 14px; background: var(--cl-white); color: var(--cl-ink); font-family: var(--cl-onest); font-size: 17px; font-weight: 450; line-height: 1.2; transition: border-color 0.16s ease, box-shadow 0.16s ease, background-color 0.16s ease; }
.c-clear .cl-form input::placeholder { color: #6f7c93; }
.c-clear .cl-form input:focus { outline: none; border-color: var(--cl-ink); box-shadow: 0 0 0 4px rgba(185, 215, 243, 0.75); }
.c-clear .cl-passrow { display: flex; align-items: flex-end; gap: 8px; }
.c-clear .cl-passrow .cl-field { flex: 1 1 auto; }
.c-clear .cl-reveal { flex: 0 0 auto; min-width: 98px; min-height: 56px; padding: 0 12px; border-radius: 14px; background: var(--cl-blue); color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 14px; font-weight: 500; line-height: 1.2; text-align: center; transition: background-color 0.16s ease, color 0.16s ease; }
.c-clear .cl-reveal:hover { background: var(--cl-blue-2); }
.c-clear .cl-reveal[aria-pressed="true"] { background: var(--cl-ink); color: var(--cl-milk); }
.c-clear .cl-reveal .cl-off { display: none; }
.c-clear .cl-reveal[aria-pressed="true"] .cl-on { display: none; }
.c-clear .cl-reveal[aria-pressed="true"] .cl-off { display: inline; }
.c-clear .cl-wide { width: 100%; min-height: 56px; margin-top: 2px; font-size: 17px; }
.c-clear .cl-form.has-error input { border-color: var(--cl-tomato-d); background: #fff8f4; }
.c-clear .cl-form.has-error .cl-label { color: var(--cl-tomato-d); }
.c-clear .cl-form.is-success input { border-color: var(--cl-blue-deep); background: #f6fbff; }
.c-clear .cl-form.is-loading .cl-submit { opacity: 0.86; cursor: progress; }
.c-clear .cl-form.is-loading .cl-submit::before { content: ""; flex: 0 0 auto; width: 15px; height: 15px; border: 2px solid rgba(255, 251, 242, 0.4); border-top-color: var(--cl-milk); border-radius: 50%; animation: cl-spin 0.7s linear infinite; }
.c-clear .cl-pill-note { display: inline-flex; align-items: center; min-height: 26px; padding: 0 10px; border-radius: 999px; background: var(--cl-blue); color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 12px; font-weight: 500; line-height: 1.2; white-space: nowrap; }

/* Подсветка находок */
.c-clear .ent { padding: 2px 4px; margin: 0 -1px; border-radius: 6px; color: inherit; font-weight: 550; box-decoration-break: clone; -webkit-box-decoration-break: clone; transition: opacity 0.2s ease; }
.c-clear .ent-phone { background: var(--cl-blue); box-shadow: inset 0 -2px 0 #2b67b5; color: #102a55; }
.c-clear .ent-email { background: var(--cl-tomato-t); box-shadow: inset 0 -2px 0 #c24a32; color: #6c2114; }
.c-clear .ent-inn { background: var(--cl-butter); box-shadow: inset 0 -2px 0 #b58a25; color: #43320a; }

/* ===== Обзор ===== */
.c-clear .cl-land { flex: 1 1 auto; width: 100%; max-width: 1240px; margin: 0 auto; padding: clamp(24px, 3.4cqw, 48px) clamp(16px, 3.2cqw, 40px) 8px; }
.c-clear .cl-hero { display: grid; grid-template-columns: minmax(0, 1.02fr) minmax(0, 0.98fr); gap: clamp(24px, 4cqw, 56px); align-items: center; padding-bottom: clamp(30px, 4cqw, 54px); }
.c-clear .cl-hero-copy { min-width: 0; }
.c-clear .cl-hero h1 { margin-top: 14px; font-family: var(--cl-rubik); font-size: clamp(38px, 5.1cqw, 66px); font-weight: 600; line-height: 1.04; letter-spacing: -0.028em; text-wrap: balance; }
.c-clear .cl-soft { display: inline-block; padding: 0 0.12em; border-radius: 0.18em; background: var(--cl-blue); color: var(--cl-ink); }
.c-clear .cl-lead { margin-top: 18px; max-width: 52ch; color: var(--cl-ink-2); font-size: 17px; line-height: 1.64; }
.c-clear .cl-hero-actions { display: flex; flex-wrap: wrap; gap: 10px 12px; margin-top: 24px; }
.c-clear .cl-trust { display: flex; flex-direction: column; gap: 8px; list-style: none; margin: 24px 0 0; padding: 0; }
.c-clear .cl-trust li { display: flex; align-items: flex-start; gap: 9px; color: var(--cl-ink-2); font-size: 14.5px; line-height: 1.5; }
.c-clear .cl-trust li svg { flex: 0 0 auto; width: 19px; height: 19px; margin-top: 1px; color: var(--cl-tomato-d); }
.c-clear .cl-hero-art { position: relative; min-width: 0; padding: 0 0 6px 18px; }
.c-clear .cl-doc-preview { position: relative; padding: clamp(20px, 2.6cqw, 30px) clamp(18px, 2.6cqw, 32px) clamp(18px, 2.4cqw, 26px); border-radius: 26px; background: var(--cl-milk); border: 1px solid var(--cl-line); box-shadow: 0 28px 50px -34px rgba(20, 38, 75, 0.42); }
.c-clear .cl-doc-preview-head { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 8px 12px; padding-bottom: 14px; border-bottom: 1px solid var(--cl-line); }
.c-clear .cl-doc-preview-title { font-family: var(--cl-rubik); font-size: 19px; font-weight: 600; line-height: 1.25; letter-spacing: -0.01em; }
.c-clear .cl-doc-preview-note { color: var(--cl-muted); font-size: 12.5px; line-height: 1.4; }
.c-clear .cl-doc-preview-text { margin-top: 14px; color: var(--cl-ink); font-size: clamp(15.5px, 1.35cqw, 17.5px); line-height: 1.78; }
.c-clear .cl-doc-preview-text p + p { margin-top: 5px; }
.c-clear .cl-doc-preview-foot { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 8px 16px; margin-top: 16px; padding-top: 13px; border-top: 1px solid var(--cl-line); color: var(--cl-muted); font-size: 13px; line-height: 1.45; }
.c-clear .cl-doc-preview-foot b { color: var(--cl-ink); font-family: var(--cl-rubik); font-weight: 600; }
.c-clear .cl-bubble { position: relative; display: flex; align-items: flex-start; gap: 10px; max-width: 330px; margin: 14px 0 0 -10px; padding: 12px 15px 12px 12px; border-radius: 18px; background: var(--cl-white); border: 1px solid var(--cl-line); box-shadow: 0 16px 30px -20px rgba(20, 38, 75, 0.5); }
.c-clear .cl-bubble-ic { display: grid; place-items: center; flex: 0 0 auto; width: 34px; height: 34px; border-radius: 50%; background: var(--cl-tomato); color: #260d08; }
.c-clear .cl-bubble-ic svg { width: 18px; height: 18px; }
.c-clear .cl-bubble p { color: var(--cl-ink); font-size: 13.5px; font-weight: 550; line-height: 1.45; }
.c-clear .cl-steps { padding-bottom: 38px; }
.c-clear .cl-steps-head { display: flex; align-items: flex-end; justify-content: space-between; flex-wrap: wrap; gap: 8px 28px; margin-bottom: 18px; }
.c-clear .cl-steps-head h2 { font-family: var(--cl-rubik); font-size: clamp(26px, 2.9cqw, 38px); font-weight: 600; line-height: 1.1; letter-spacing: -0.02em; }
.c-clear .cl-steps-head p { max-width: 40ch; color: var(--cl-ink-2); font-size: 15px; line-height: 1.55; padding-bottom: 4px; }
.c-clear .cl-step-list { list-style: none; margin: 0; padding: 6px clamp(18px, 2.6cqw, 32px); border-radius: 26px; background: var(--cl-blue); }
.c-clear .cl-step { display: grid; grid-template-columns: 48px minmax(0, 1fr); gap: 16px; padding: 20px 0; }
.c-clear .cl-step + .cl-step { border-top: 1px solid rgba(20, 38, 75, 0.14); }
.c-clear .cl-step-n { display: grid; place-items: center; width: 44px; height: 44px; border-radius: 50%; background: var(--cl-ink); color: var(--cl-milk); font-family: var(--cl-rubik); font-size: 18px; font-weight: 500; line-height: 1; }
.c-clear .cl-step h3 { font-family: var(--cl-rubik); font-size: 20px; font-weight: 550; line-height: 1.25; letter-spacing: -0.01em; }
.c-clear .cl-step p { margin-top: 5px; max-width: 68ch; color: var(--cl-ink-2); font-size: 15px; line-height: 1.6; }
.c-clear .cl-cta-row { display: flex; align-items: center; flex-wrap: wrap; gap: 12px 18px; margin-top: 20px; }
.c-clear .cl-cta-row span { color: var(--cl-muted); font-size: 14px; line-height: 1.5; }
.c-clear .cl-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 20px; margin-top: auto; padding: 16px clamp(16px, 3.2cqw, 38px); border-top: 1px solid var(--cl-line); color: var(--cl-muted); font-size: 13px; line-height: 1.5; }

/* ===== Вход ===== */
.c-clear .cl-auth { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 440px); gap: clamp(24px, 4cqw, 58px); align-items: start; flex: 1 1 auto; width: 100%; max-width: 1100px; margin: 0 auto; padding: clamp(28px, 4cqw, 56px) clamp(16px, 3.2cqw, 40px) 56px; }
.c-clear .cl-auth-welcome { min-width: 0; }
.c-clear .cl-auth h1 { margin-top: 14px; font-family: var(--cl-rubik); font-size: clamp(34px, 4.4cqw, 56px); font-weight: 600; line-height: 1.05; letter-spacing: -0.028em; text-wrap: balance; }
.c-clear .cl-auth-lead { margin-top: 16px; max-width: 46ch; color: var(--cl-ink-2); font-size: 17px; line-height: 1.62; }
.c-clear .cl-help { display: flex; flex-direction: column; gap: 14px; margin-top: 26px; }
.c-clear .cl-help li { display: flex; align-items: flex-start; gap: 13px; }
.c-clear .cl-help-ic { display: grid; place-items: center; flex: 0 0 auto; width: 42px; height: 42px; border-radius: 14px; background: var(--cl-blue); color: var(--cl-ink); }
.c-clear .cl-help-ic svg { width: 22px; height: 22px; }
.c-clear .cl-help-ic.is-tomato { background: var(--cl-tomato-t); color: var(--cl-tomato-d); }
.c-clear .cl-help b { display: block; font-family: var(--cl-rubik); font-size: 15.5px; font-weight: 550; line-height: 1.35; color: var(--cl-ink); }
.c-clear .cl-help span { display: block; margin-top: 3px; color: var(--cl-ink-2); font-size: 14.5px; line-height: 1.55; max-width: 48ch; }
.c-clear .cl-auth-card { min-width: 0; padding: clamp(22px, 2.8cqw, 34px); border-radius: 26px; background: var(--cl-milk); border: 1px solid var(--cl-line); box-shadow: 0 28px 50px -36px rgba(20, 38, 75, 0.42); }
.c-clear .cl-auth-card-head { display: flex; align-items: center; justify-content: space-between; gap: 10px; margin-bottom: 18px; }
.c-clear .cl-auth-card-head h2 { font-family: var(--cl-rubik); font-size: 26px; font-weight: 600; line-height: 1.15; letter-spacing: -0.018em; }
.c-clear .cl-auth-note { margin-top: 14px; color: var(--cl-muted); font-size: 13px; line-height: 1.55; }
.c-clear .cl-auth-card .cl-linkbtn { margin-top: 10px; }

/* ===== Проверка текста ===== */
.c-clear .cl-work { flex: 1 1 auto; width: 100%; max-width: 1280px; margin: 0 auto; padding: clamp(22px, 3cqw, 38px) clamp(16px, 3.2cqw, 40px) 44px; }
.c-clear .cl-work-head { display: flex; align-items: flex-end; justify-content: space-between; flex-wrap: wrap; gap: 12px 24px; margin-bottom: 18px; }
.c-clear .cl-work-head h1 { margin-top: 8px; font-family: var(--cl-rubik); font-size: clamp(30px, 3.4cqw, 44px); font-weight: 600; line-height: 1.05; letter-spacing: -0.026em; }
.c-clear .cl-work-lead { margin-top: 8px; max-width: 60ch; color: var(--cl-ink-2); font-size: 15.5px; line-height: 1.58; }
.c-clear .cl-work-grid { display: grid; grid-template-columns: minmax(0, 1.06fr) minmax(0, 0.94fr); gap: clamp(18px, 2.6cqw, 34px); align-items: start; }
.c-clear .cl-doc-card { position: relative; min-width: 0; border-radius: 26px; background: var(--cl-milk); border: 1px solid var(--cl-line); box-shadow: 0 26px 48px -38px rgba(20, 38, 75, 0.42); overflow: hidden; }
.c-clear .cl-doc-card-head { display: flex; align-items: flex-start; justify-content: space-between; flex-wrap: wrap; gap: 10px 20px; padding: 18px clamp(16px, 2.4cqw, 28px) 15px; border-bottom: 1px solid var(--cl-line); }
.c-clear .cl-doc-title { display: flex; align-items: flex-start; gap: 11px; min-width: 0; }
.c-clear .cl-doc-ic { display: grid; place-items: center; flex: 0 0 auto; width: 40px; height: 40px; border-radius: 13px; background: var(--cl-blue); color: var(--cl-ink); }
.c-clear .cl-doc-ic svg { width: 22px; height: 22px; }
.c-clear .cl-doc-title h2 { font-family: var(--cl-rubik); font-size: clamp(21px, 2.2cqw, 27px); font-weight: 600; line-height: 1.15; letter-spacing: -0.018em; }
.c-clear .cl-doc-title p { margin-top: 4px; color: var(--cl-muted); font-size: 13px; line-height: 1.45; }
.c-clear .cl-scan-note { display: inline-flex; align-items: center; gap: 7px; align-self: flex-start; min-height: 28px; padding: 4px 10px; border-radius: 10px; background: var(--cl-blue); color: var(--cl-ink); font-size: 12px; font-weight: 500; line-height: 1.4; }
.c-clear .cl-scan-note svg { width: 15px; height: 15px; flex: 0 0 auto; }
.c-clear .cl-doc-text { padding: 8px clamp(16px, 2.4cqw, 28px) 14px; }
.c-clear .cl-doc-line { display: grid; grid-template-columns: 28px minmax(0, 1fr); gap: 10px; padding: 10px 0; border-bottom: 1px dashed rgba(20, 38, 75, 0.12); }
.c-clear .cl-doc-line:last-child { border-bottom: 0; padding-bottom: 4px; }
.c-clear .cl-lineno { padding-top: 6px; color: var(--cl-muted); font-family: var(--cl-rubik); font-size: 12px; font-weight: 450; font-variant-numeric: tabular-nums; line-height: 1.4; user-select: none; }
.c-clear .cl-linetext { max-width: 64ch; color: var(--cl-ink); font-family: var(--cl-onest); font-size: clamp(17px, 1.45cqw, 18.5px); font-weight: 420; line-height: 1.82; overflow-wrap: break-word; }
.c-clear .cl-doc-foot { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 6px 16px; padding: 12px clamp(16px, 2.4cqw, 28px) 13px; border-top: 1px solid var(--cl-line); background: rgba(207, 228, 248, 0.34); color: var(--cl-muted); font-size: 12.5px; line-height: 1.5; }
.c-clear .cl-doc-foot b { color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 14px; font-weight: 600; }
.c-clear .cl-scanbar { position: absolute; left: 0; right: 0; top: 0; height: 4px; z-index: 3; opacity: 0; pointer-events: none; background: linear-gradient(90deg, transparent, var(--cl-tomato), var(--cl-blue-deep), var(--cl-tomato), transparent); }
.c-clear .cl-scan-progress { display: none; position: absolute; top: 70px; right: 14px; z-index: 4; align-items: center; gap: 7px; padding: 7px 12px; border-radius: 999px; background: var(--cl-ink); color: var(--cl-milk); font-family: var(--cl-rubik); font-size: 12px; font-weight: 500; line-height: 1.3; }
.c-clear .cl-scan-progress i { width: 7px; height: 7px; border-radius: 50%; background: var(--cl-tomato); animation: cl-blink 0.8s ease-in-out infinite; }
.c-clear .cl-work-grid.is-scanning .cl-scanbar { opacity: 1; animation: cl-sweep 0.9s linear infinite alternate; }
.c-clear .cl-work-grid.is-scanning .cl-scan-progress { display: inline-flex; }
.c-clear .cl-work-grid.is-scanning [data-action="scan"] { cursor: progress; }
.c-clear .cl-work-grid.is-scanning [data-action="scan"]::before { content: ""; flex: 0 0 auto; width: 15px; height: 15px; border: 2px solid rgba(255, 251, 242, 0.4); border-top-color: var(--cl-milk); border-radius: 50%; animation: cl-spin 0.7s linear infinite; }
.c-clear .cl-work-grid.is-scanning .cl-rescan-ico { display: none; }
.c-clear .cl-explain { min-width: 0; }
.c-clear .cl-explain-head h2 { margin-top: 8px; font-family: var(--cl-rubik); font-size: clamp(23px, 2.4cqw, 31px); font-weight: 600; line-height: 1.13; letter-spacing: -0.02em; }
.c-clear .cl-explain-num { display: inline-grid; place-items: center; min-width: 42px; height: 42px; padding: 0 10px; margin-right: 4px; border-radius: 14px; background: var(--cl-ink); color: var(--cl-milk); font-family: var(--cl-rubik); font-size: 24px; font-weight: 550; line-height: 1; vertical-align: 2px; }
.c-clear .cl-explain-lead { margin-top: 10px; max-width: 60ch; color: var(--cl-ink-2); font-size: 15px; line-height: 1.6; }
.c-clear .cl-filters { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 14px; }
.c-clear .cl-filters button { display: inline-flex; align-items: center; gap: 7px; min-height: 44px; padding: 0 14px; border: 2px solid rgba(20, 38, 75, 0.16); border-radius: 999px; background: rgba(255, 251, 242, 0.72); color: var(--cl-ink-2); font-family: var(--cl-rubik); font-size: 14px; font-weight: 450; line-height: 1.2; text-align: left; transition: background-color 0.15s ease, color 0.15s ease, border-color 0.15s ease; }
.c-clear .cl-filters button:hover { border-color: var(--cl-ink); color: var(--cl-ink); }
.c-clear .cl-filters button[aria-pressed="true"] { background: var(--cl-ink); border-color: var(--cl-ink); color: var(--cl-milk); font-weight: 500; }
.c-clear .cl-filters button span { font-family: var(--cl-rubik); font-size: 12px; opacity: 0.78; }
.c-clear .cl-scope-note { display: block; margin-top: 10px; color: var(--cl-muted); font-size: 13px; line-height: 1.5; }
.c-clear .cl-scope-note::after { content: "Показываем все находки"; }
.c-clear .filter-phone .cl-scope-note::after { content: "Показываем только телефоны"; }
.c-clear .filter-email .cl-scope-note::after { content: "Показываем только адреса почты"; }
.c-clear .filter-inn .cl-scope-note::after { content: "Показываем только ИНН"; }
.c-clear .filter-phone .ent:not(.ent-phone),
.c-clear .filter-email .ent:not(.ent-email),
.c-clear .filter-inn .ent:not(.ent-inn) { opacity: 0.2; background: transparent; box-shadow: none; }
.c-clear .filter-phone .cl-find:not([data-cat="phone"]),
.c-clear .filter-email .cl-find:not([data-cat="email"]),
.c-clear .filter-inn .cl-find:not([data-cat="inn"]) { display: none; }
.c-clear .cl-find-list { list-style: none; margin: 6px 0 0; padding: 0; }
.c-clear .cl-find { display: grid; grid-template-columns: 40px minmax(0, 1fr); gap: 12px; padding: 15px 0 16px; border-bottom: 1px solid var(--cl-line); }
.c-clear .cl-find-n { display: grid; place-items: center; width: 36px; height: 36px; border-radius: 50%; font-family: var(--cl-rubik); font-size: 15px; font-weight: 600; line-height: 1; }
.c-clear .cl-find-n-phone { background: var(--cl-blue); color: var(--cl-ink); }
.c-clear .cl-find-n-email { background: var(--cl-tomato); color: #260d08; }
.c-clear .cl-find-n-inn { background: var(--cl-butter); color: #43320a; }
.c-clear .cl-find-body { min-width: 0; }
.c-clear .cl-find-top { display: flex; align-items: baseline; justify-content: space-between; flex-wrap: wrap; gap: 2px 12px; }
.c-clear .cl-find-cat { color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 15px; font-weight: 550; line-height: 1.3; }
.c-clear .cl-find-line { color: var(--cl-muted); font-size: 12.5px; line-height: 1.4; }
.c-clear .cl-find-value { display: inline-block; max-width: 100%; margin-top: 6px; padding: 5px 11px; border-radius: 10px; border: 1px solid var(--cl-line); background: var(--cl-white); color: var(--cl-ink); font-family: var(--cl-onest); font-size: 15px; font-weight: 600; line-height: 1.4; overflow-wrap: anywhere; }
.c-clear .cl-find-why { margin-top: 8px; color: var(--cl-ink-2); font-size: 15px; line-height: 1.58; }
.c-clear .cl-find-tech { margin-top: 6px; color: var(--cl-muted); font-size: 12.5px; line-height: 1.5; overflow-wrap: anywhere; }
.c-clear .cl-next { display: flex; align-items: flex-start; gap: 12px; margin-top: 18px; padding: 16px 18px; border-radius: 20px; background: var(--cl-blue); }
.c-clear .cl-next-ic { display: grid; place-items: center; flex: 0 0 auto; width: 36px; height: 36px; border-radius: 12px; background: var(--cl-ink); color: var(--cl-milk); }
.c-clear .cl-next-ic svg { width: 19px; height: 19px; }
.c-clear .cl-next h3 { font-family: var(--cl-rubik); font-size: 17px; font-weight: 550; line-height: 1.3; color: var(--cl-ink); }
.c-clear .cl-next p { margin-top: 4px; color: var(--cl-ink-2); font-size: 14.5px; line-height: 1.58; }
.c-clear .cl-rescan { width: 100%; margin-top: 16px; }
.c-clear .cl-honest { margin-top: 11px; color: var(--cl-muted); font-size: 12.5px; line-height: 1.56; }

/* ===== Сессии ===== */
.c-clear .cl-devices { flex: 1 1 auto; width: 100%; max-width: 1160px; margin: 0 auto; padding: clamp(24px, 3.4cqw, 44px) clamp(16px, 3.2cqw, 40px) 46px; }
.c-clear .cl-dev-head { max-width: 66ch; margin-bottom: 18px; }
.c-clear .cl-dev-head h1 { margin-top: 8px; font-family: var(--cl-rubik); font-size: clamp(30px, 3.6cqw, 46px); font-weight: 600; line-height: 1.05; letter-spacing: -0.026em; }
.c-clear .cl-dev-head .cl-lead { margin-top: 10px; font-size: 16px; line-height: 1.6; }
.c-clear .cl-dev-bar { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 12px 20px; margin-bottom: 14px; }
.c-clear .cl-dev-count { display: inline-flex; align-items: baseline; gap: 8px; color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 17px; font-weight: 450; line-height: 1.3; }
.c-clear .cl-dev-count b { color: var(--cl-tomato-d); font-family: var(--cl-rubik); font-size: 34px; font-weight: 600; line-height: 0.9; }
.c-clear .cl-dev-grid { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 16px; align-items: stretch; }
.c-clear .cl-dev-card { display: flex; flex-direction: column; gap: 12px; min-width: 0; padding: clamp(18px, 2.2cqw, 24px); border-radius: 24px; background: var(--cl-milk); border: 1px solid var(--cl-line); box-shadow: 0 22px 42px -36px rgba(20, 38, 75, 0.42); }
.c-clear .cl-dev-card.is-current { background: var(--cl-blue); border-color: transparent; box-shadow: none; }
.c-clear .cl-dev-top { display: flex; align-items: flex-start; gap: 11px; min-width: 0; }
.c-clear .cl-dev-ic { display: grid; place-items: center; flex: 0 0 auto; width: 44px; height: 44px; border-radius: 15px; background: var(--cl-blue); color: var(--cl-ink); }
.c-clear .cl-dev-card.is-current .cl-dev-ic { background: rgba(255, 255, 255, 0.62); }
.c-clear .cl-dev-ic svg { width: 24px; height: 24px; }
.c-clear .cl-dev-t { min-width: 0; }
.c-clear .cl-dev-name { display: flex; align-items: center; flex-wrap: wrap; gap: 5px 8px; color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 19px; font-weight: 600; line-height: 1.22; letter-spacing: -0.012em; }
.c-clear .cl-pill-current { display: inline-flex; align-items: center; min-height: 24px; padding: 0 9px; border-radius: 999px; background: var(--cl-ink); color: var(--cl-milk); font-family: var(--cl-rubik); font-size: 12px; font-weight: 500; line-height: 1.2; white-space: nowrap; }
.c-clear .cl-dev-id { display: block; margin-top: 4px; color: var(--cl-muted); font-size: 12px; line-height: 1.4; overflow-wrap: anywhere; }
.c-clear .cl-dev-card.is-current .cl-dev-id { color: var(--cl-ink-2); }
.c-clear .cl-dev-place { display: flex; align-items: center; flex-wrap: wrap; gap: 5px 8px; color: var(--cl-ink); font-size: 14.5px; font-weight: 500; line-height: 1.4; }
.c-clear .cl-dev-place svg { width: 17px; height: 17px; flex: 0 0 auto; color: var(--cl-tomato-d); }
.c-clear .cl-dev-ip { display: inline-block; padding: 2px 8px; border-radius: 8px; background: rgba(255, 255, 255, 0.66); color: var(--cl-ink-2); font-size: 12.5px; font-weight: 500; line-height: 1.4; white-space: nowrap; }
.c-clear .cl-dev-meta { margin: 0; }
.c-clear .cl-dev-meta > div { display: flex; align-items: baseline; justify-content: space-between; gap: 14px; padding: 8px 0; border-top: 1px solid var(--cl-line-2); }
.c-clear .cl-dev-card.is-current .cl-dev-meta > div { border-top-color: rgba(20, 38, 75, 0.14); }
.c-clear .cl-dev-meta dt { flex: 0 0 auto; color: var(--cl-muted); font-size: 13px; line-height: 1.45; }
.c-clear .cl-dev-card.is-current .cl-dev-meta dt { color: var(--cl-ink-2); }
.c-clear .cl-dev-meta dd { margin: 0; color: var(--cl-ink); font-size: 13.5px; font-weight: 550; line-height: 1.45; text-align: right; overflow-wrap: anywhere; }
.c-clear .cl-revoke { width: 100%; margin-top: auto; min-height: 48px; font-size: 15px; }
.c-clear .cl-dev-note { margin-top: auto; padding-top: 12px; border-top: 1px solid rgba(20, 38, 75, 0.14); color: var(--cl-ink-2); font-size: 13.5px; line-height: 1.55; }
.c-clear .cl-dev-card.is-revoked { opacity: 0.42; background: var(--cl-bg-2); border-color: transparent; box-shadow: none; }
.c-clear .cl-dev-card.is-revoked .cl-dev-name { text-decoration: line-through; }
.c-clear .cl-dev-card.is-revoked .cl-revoke { pointer-events: none; }
.c-clear .cl-dev-note-bottom { display: flex; align-items: flex-start; gap: 10px; margin-top: 18px; padding: 14px 16px; border-radius: 18px; background: rgba(255, 251, 242, 0.7); border: 1px solid var(--cl-line); color: var(--cl-ink-2); font-size: 14px; line-height: 1.55; }
.c-clear .cl-dev-note-bottom svg { flex: 0 0 auto; width: 19px; height: 19px; margin-top: 2px; color: var(--cl-tomato-d); }
.c-clear .cl-dev-note-bottom b { color: var(--cl-ink); font-weight: 600; }

/* ===== API ===== */
.c-clear .cl-api { flex: 1 1 auto; width: 100%; max-width: 1160px; margin: 0 auto; padding: clamp(24px, 3.4cqw, 44px) clamp(16px, 3.2cqw, 40px) 46px; }
.c-clear .cl-api-head { display: flex; align-items: flex-end; justify-content: space-between; flex-wrap: wrap; gap: 18px 32px; margin-bottom: 16px; }
.c-clear .cl-api-head > div:first-child { min-width: 0; flex: 1 1 460px; }
.c-clear .cl-api-head h1 { margin-top: 8px; font-family: var(--cl-rubik); font-size: clamp(30px, 3.6cqw, 46px); font-weight: 600; line-height: 1.05; letter-spacing: -0.026em; }
.c-clear .cl-api-head .cl-lead { margin-top: 10px; max-width: 62ch; font-size: 16px; line-height: 1.6; }
.c-clear .cl-api-stats { display: flex; gap: 14px; }
.c-clear .cl-api-stats > div { display: flex; flex-direction: column; gap: 4px; min-width: 104px; padding: 12px 16px; border-radius: 18px; background: var(--cl-blue); }
.c-clear .cl-api-stats > div + div { background: var(--cl-tomato-t); }
.c-clear .cl-api-stats b { color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 30px; font-weight: 600; line-height: 0.95; letter-spacing: -0.02em; }
.c-clear .cl-api-stats span { color: var(--cl-ink-2); font-size: 12.5px; font-weight: 500; line-height: 1.35; }
.c-clear .cl-api-filters { margin-top: 0; margin-bottom: 16px; }
.c-clear .cl-api-groups { display: flex; flex-direction: column; gap: 14px; }
.c-clear .cl-api-group { min-width: 0; border: 1px solid var(--cl-line); border-radius: 22px; background: var(--cl-milk); overflow: hidden; }
.c-clear .cl-api-group > summary { display: flex; align-items: center; gap: 12px; min-height: 66px; padding: 12px 18px; background: var(--cl-blue); color: var(--cl-ink); cursor: pointer; list-style: none; transition: background-color 0.16s ease; }
.c-clear .cl-api-group > summary::-webkit-details-marker { display: none; }
.c-clear .cl-api-group > summary:hover { background: var(--cl-blue-2); }
.c-clear .cl-api-letter { display: grid; place-items: center; flex: 0 0 auto; width: 40px; height: 40px; border-radius: 13px; background: var(--cl-ink); color: var(--cl-milk); font-family: var(--cl-rubik); font-size: 16px; font-weight: 550; line-height: 1; }
.c-clear .cl-api-summary-text { display: flex; align-items: baseline; flex-wrap: wrap; gap: 4px 12px; flex: 1 1 auto; min-width: 0; }
.c-clear .cl-api-gtitle { font-family: var(--cl-rubik); font-size: clamp(18px, 1.9cqw, 22px); font-weight: 600; line-height: 1.25; letter-spacing: -0.012em; }
.c-clear .cl-api-count { color: var(--cl-ink-2); font-size: 13px; font-weight: 500; line-height: 1.4; white-space: nowrap; }
.c-clear .cl-api-chevron { display: grid; place-items: center; flex: 0 0 auto; width: 38px; height: 38px; border-radius: 50%; background: rgba(255, 255, 255, 0.62); color: var(--cl-ink); transition: transform 0.2s ease; }
.c-clear .cl-api-chevron svg { width: 20px; height: 20px; }
.c-clear .cl-api-group[open] .cl-api-chevron { transform: rotate(180deg); }
.c-clear .cl-api-body { padding: 4px 18px 14px; }
.c-clear .cl-api-note { padding: 11px 0 3px; color: var(--cl-muted); font-size: 13.5px; line-height: 1.55; max-width: 82ch; }
.c-clear .cl-aroute { padding: 15px 0 16px; }
.c-clear .cl-aroute + .cl-aroute { border-top: 1px solid var(--cl-line); }
.c-clear .cl-mth { display: inline-flex; align-items: center; justify-content: center; flex: 0 0 auto; min-width: 62px; height: 28px; padding: 0 9px; border-radius: 10px; border: 2px solid transparent; font-family: var(--cl-rubik); font-size: 12px; font-weight: 650; letter-spacing: 0.04em; line-height: 1; }
.c-clear .cl-mth-get { background: var(--cl-blue); color: #12316b; }
.c-clear .cl-mth-post { background: var(--cl-ink); color: var(--cl-milk); }
.c-clear .cl-mth-delete { background: var(--cl-tomato); color: #260d08; }
.c-clear .cl-mth-html { border-color: rgba(20, 38, 75, 0.3); background: transparent; color: var(--cl-ink-2); }
.c-clear .cl-mth-cqrs { background: var(--cl-ink); color: var(--cl-blue); }
.c-clear .cl-aroute-top { display: flex; align-items: center; flex-wrap: wrap; gap: 7px 10px; }
.c-clear .cl-aroute-title { display: inline-flex; align-items: center; flex-wrap: wrap; gap: 5px 8px; color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 17px; font-weight: 550; line-height: 1.32; letter-spacing: -0.005em; }
.c-clear .cl-tag { display: inline-flex; align-items: center; min-height: 25px; padding: 0 9px; border-radius: 999px; background: var(--cl-butter); color: #43320a; font-family: var(--cl-onest); font-size: 12px; font-weight: 600; line-height: 1.25; letter-spacing: 0; }
.c-clear .cl-tag-cqrs { background: var(--cl-tomato-t); color: #6e2114; }
.c-clear .cl-aroute-pathrow { display: flex; align-items: center; flex-wrap: wrap; gap: 8px 10px; margin-top: 9px; }
.c-clear .cl-aroute-path { display: inline-block; max-width: 100%; padding: 6px 11px; border-radius: 10px; border: 1px solid var(--cl-line); background: var(--cl-white); color: var(--cl-ink); font-family: var(--cl-onest); font-size: 14.5px; font-weight: 600; letter-spacing: 0.005em; line-height: 1.4; overflow-wrap: anywhere; word-break: break-word; }
.c-clear .cl-copy { display: inline-flex; align-items: center; gap: 7px; min-height: 44px; padding: 0 13px; border-radius: 12px; background: var(--cl-blue); color: var(--cl-ink); font-family: var(--cl-rubik); font-size: 13px; font-weight: 500; line-height: 1.2; text-align: left; transition: background-color 0.15s ease; }
.c-clear .cl-copy:hover { background: var(--cl-blue-2); }
.c-clear .cl-copy svg { width: 16px; height: 16px; flex: 0 0 auto; }
.c-clear .cl-aroute-desc { margin-top: 9px; max-width: 76ch; color: var(--cl-ink-2); font-size: 14.5px; line-height: 1.58; }
.c-clear .cl-aroute-facts { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px 22px; margin: 12px 0 0; padding: 12px 14px; border-radius: 16px; border: 1px solid var(--cl-line); background: rgba(255, 255, 255, 0.62); }
.c-clear .cl-aroute-facts > div { min-width: 0; }
.c-clear .cl-aroute-facts dt { color: var(--cl-muted); font-size: 12.5px; font-weight: 500; line-height: 1.4; }
.c-clear .cl-aroute-facts dd { margin: 3px 0 0; color: var(--cl-ink); font-size: 14px; font-weight: 500; line-height: 1.48; overflow-wrap: anywhere; }
.c-clear .cl-aroute-facts dd.cl-numval { font-family: var(--cl-onest); font-size: 13.5px; font-weight: 600; }
.c-clear .cl-api-foot { margin-top: 18px; padding: 14px 16px; border-radius: 18px; background: rgba(255, 251, 242, 0.72); border: 1px solid var(--cl-line); color: var(--cl-ink-2); font-size: 13.5px; line-height: 1.58; }

@keyframes cl-spin { to { transform: rotate(360deg); } }
@keyframes cl-blink { 0%, 100% { opacity: 1; } 50% { opacity: 0.3; } }
@keyframes cl-sweep { from { top: 0; } to { top: calc(100% - 4px); } }

@container (max-width: 1000px) {
  .c-clear .cl-hero { grid-template-columns: minmax(0, 1fr); gap: 30px; }
  .c-clear .cl-hero-art { max-width: 680px; padding-left: 10px; }
  .c-clear .cl-bubble { margin-left: 0; }
  .c-clear .cl-work-grid { grid-template-columns: minmax(0, 1fr); gap: 24px; }
  .c-clear .cl-explain { max-width: 760px; }
  .c-clear .cl-auth { grid-template-columns: minmax(0, 1fr); max-width: 640px; }
  .c-clear .cl-help { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px 22px; }
  .c-clear .cl-dev-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .c-clear .cl-api-stats { align-self: flex-start; }
}
@container (max-width: 760px) {
  .c-clear .cl-top { padding: 10px 16px 8px; gap: 6px 10px; }
  .c-clear .cl-brand { order: 1; }
  .c-clear .cl-brandname { font-size: 19px; }
  .c-clear .cl-brandmark { width: 36px; height: 36px; border-radius: 12px; }
  .c-clear .cl-topright { order: 2; margin-left: auto; }
  .c-clear .cl-user-t { display: none; }
  .c-clear .cl-user { padding: 4px; min-height: 46px; }
  .c-clear .cl-nav { order: 3; width: 100%; margin-left: 0; gap: 2px; padding-top: 4px; border-top: 1px solid var(--cl-line-2); }
  .c-clear .cl-navbtn { flex: 1 1 0; justify-content: center; min-height: 46px; padding: 0 4px; font-size: 13px; gap: 5px; }
  .c-clear .cl-navbtn svg { width: 16px; height: 16px; }
  .c-clear .cl-land { padding: 24px 16px 4px; }
  .c-clear .cl-hero { gap: 26px; padding-bottom: 28px; }
  .c-clear .cl-hero h1 { font-size: clamp(34px, 9.6cqw, 46px); }
  .c-clear .cl-lead { font-size: 16px; }
  .c-clear .cl-hero-actions .cl-btn { flex: 1 1 100%; }
  .c-clear .cl-hero-art { padding: 0 0 16px; }
  .c-clear .cl-doc-preview { padding: 18px 16px 18px; border-radius: 22px; }
  .c-clear .cl-doc-preview-text { font-size: 16px; }
  .c-clear .cl-bubble { max-width: none; margin: 12px 0 0; }
  .c-clear .cl-steps-head { align-items: flex-start; flex-direction: column; gap: 6px; }
  .c-clear .cl-step-list { padding: 4px 16px; border-radius: 22px; }
  .c-clear .cl-step { grid-template-columns: 40px minmax(0, 1fr); gap: 12px; padding: 17px 0; }
  .c-clear .cl-step-n { width: 38px; height: 38px; font-size: 16px; }
  .c-clear .cl-step h3 { font-size: 18.5px; }
  .c-clear .cl-cta-row .cl-btn { width: 100%; }
  .c-clear .cl-auth { padding: 24px 16px 38px; gap: 24px; }
  .c-clear .cl-auth h1 { font-size: clamp(32px, 9.4cqw, 44px); }
  .c-clear .cl-help { grid-template-columns: minmax(0, 1fr); gap: 14px; }
  .c-clear .cl-auth-card { padding: 20px 16px; border-radius: 22px; }
  .c-clear .cl-work { padding: 22px 12px 34px; }
  .c-clear .cl-work-head h1 { font-size: 28px; }
  .c-clear .cl-doc-card { border-radius: 22px; }
  .c-clear .cl-doc-card-head { padding: 15px 14px 12px; }
  .c-clear .cl-doc-text { padding: 4px 14px 10px; }
  .c-clear .cl-doc-line { grid-template-columns: 22px minmax(0, 1fr); gap: 7px; }
  .c-clear .cl-linetext { font-size: 17px; line-height: 1.76; }
  .c-clear .cl-scan-note { font-size: 12px; }
  .c-clear .cl-scan-progress { top: 58px; right: 10px; }
  .c-clear .cl-doc-foot { padding: 10px 14px 11px; }
  .c-clear .cl-devices { padding: 22px 14px 36px; }
  .c-clear .cl-dev-grid { grid-template-columns: minmax(0, 1fr); gap: 14px; }
  .c-clear .cl-dev-bar { align-items: flex-start; flex-direction: column; }
  .c-clear .cl-dev-bar .cl-btn { width: 100%; }
  .c-clear .cl-dev-card { padding: 18px 16px; border-radius: 22px; }
  .c-clear .cl-api { padding: 22px 14px 36px; }
  .c-clear .cl-api-stats { width: 100%; }
  .c-clear .cl-api-stats > div { flex: 1 1 0; min-width: 0; }
  .c-clear .cl-api-group { border-radius: 20px; }
  .c-clear .cl-api-group > summary { padding: 11px 13px; gap: 10px; min-height: 62px; }
  .c-clear .cl-api-letter { width: 36px; height: 36px; border-radius: 12px; font-size: 15px; }
  .c-clear .cl-api-body { padding: 2px 13px 12px; }
  .c-clear .cl-aroute-facts { grid-template-columns: minmax(0, 1fr); gap: 9px; padding: 12px 13px; }
  .c-clear .cl-foot { padding: 14px 16px; }
}
@container (max-width: 680px) {
  .c-clear .cl-dev-grid { grid-template-columns: minmax(0, 1fr); }
}
@media (prefers-reduced-motion: reduce) {
  .c-clear .cl-btn,
  .c-clear .cl-navbtn,
  .c-clear .cl-scan-progress i,
  .c-clear .ent { animation: none !important; transition: none !important; }
  .c-clear .cl-work-grid.is-scanning .cl-scanbar { animation: none !important; opacity: 1; top: 50%; }
}
`;

  function clIco(name) {
    var icons = {
      mark: '<path d="M5.5 12.5l4.4 4.4L18.6 7.3"/>',
      home: '<path d="M4 10.6 12 4l8 6.6V20h-5.3v-5.6H9.3V20H4z"/>',
      scan: '<rect x="4" y="3.5" width="16" height="17" rx="3"/><path d="M8.5 12.2l2.4 2.4 4.6-4.8"/>',
      sessions: '<rect x="3" y="5" width="13" height="10" rx="2"/><rect x="14.5" y="9" width="6.5" height="11" rx="1.8" fill="none"/><path d="M6.5 18.5h6"/>',
      api: '<path d="M4.5 5.5A2.5 2.5 0 0 1 7 3h12.5v15.5H7A2.5 2.5 0 0 0 4.5 21z"/><path d="M4.5 18.5A2.5 2.5 0 0 1 7 16h12.5M8.5 8h7M8.5 11.5h5"/>',
      arrow: '<path d="M5 12h14M13.5 6.5 19 12l-5.5 5.5"/>',
      check: '<path d="M5 12.6l4.4 4.4L19 7"/>',
      shield: '<path d="M12 3.2 19 6v5.6c0 4.2-2.7 7.4-7 9.2-4.3-1.8-7-5-7-9.2V6z"/><path d="M8.6 12.1l2.4 2.4 4.4-4.6"/>',
      info: '<circle cx="12" cy="12" r="8.5"/><path d="M12 11v5M12 7.8v.4"/>',
      mail: '<rect x="3.5" y="5.5" width="17" height="13" rx="3"/><path d="M4.5 8l7.5 5.2L19.5 8"/>',
      pin: '<path d="M12 21s6.5-6 6.5-11a6.5 6.5 0 1 0-13 0c0 5 6.5 11 6.5 11z"/><circle cx="12" cy="10" r="2.2"/>',
      copy: '<rect x="9" y="9" width="11" height="11" rx="3"/><path d="M5.5 15H5a1.5 1.5 0 0 1-1.5-1.5V6A1.5 1.5 0 0 1 5 4.5h7.5A1.5 1.5 0 0 1 14 6v.5"/>',
      refresh: '<path d="M20 11.5a8 8 0 1 0-2.4 6.3"/><path d="M20 5v6.5h-6.5"/>',
      chevron: '<path d="M6 9.5l6 6 6-6"/>',
      doc: '<path d="M6.5 3.5h7l4 4v13h-11z"/><path d="M13.5 3.5v4h4M9 12h6M9 15.5h4"/>',
      desktop: '<rect x="3" y="4.5" width="18" height="12" rx="2.5"/><path d="M8.5 20.5h7M12 16.5v4"/>',
      phone: '<rect x="7.5" y="2.5" width="9" height="19" rx="2.6"/><path d="M10.8 5.5h2.4M11.2 18.5h1.6"/>',
      laptop: '<rect x="4.5" y="4.5" width="15" height="10.5" rx="2.2"/><path d="M2.5 19h19l-1.5-4h-16z"/>',
      spark: '<path d="M12 3.5l1.9 5.1 5.1 1.9-5.1 1.9L12 17.5l-1.9-5.1L5 10.5l5.1-1.9z"/>'
    };

    return '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false">' + (icons[name] || '') + '</svg>';
  }

  function clHeader(ctx, scenario) {
    var items = [
      ['overview', 'Обзор', 'home'],
      ['scan', 'Проверка', 'scan'],
      ['sessions', 'Сессии', 'sessions'],
      ['api', 'API', 'api']
    ];
    var active = ['overview', 'scan', 'sessions', 'api'].indexOf(scenario) >= 0 ? scenario : '';
    var nav = items.map(function (item) {
      var current = active === item[0] ? ' aria-current="page"' : '';

      return '<button type="button" class="cl-navbtn" data-go="' + item[0] + '"' + current + '>' + clIco(item[2]) + item[1] + '</button>';
    }).join('');
    var right = '';

    if (scenario === 'login') {
      right = '<span class="cl-guest">Демо-вход</span>';
    } else if (scenario === 'overview') {
      right = '<button type="button" class="cl-enter" data-go="login">Войти' + clIco('arrow') + '</button>';
    } else {
      right = '<button type="button" class="cl-user" data-go="login" aria-label="Демо-профиль: ' + ctx.esc(ctx.user.name) + '. Открыть экран входа"><span class="cl-avatar" aria-hidden="true">' + ctx.esc(ctx.user.initials) + '</span><span class="cl-user-t"><b>' + ctx.esc(ctx.user.name) + '</b><span>' + ctx.esc(ctx.user.roleLabel) + ' · демо</span></span></button>';
    }

    return '<header class="cl-top">' +
      '<button type="button" class="cl-brand" data-go="overview" aria-label="Анонимайзер — на главную"><span class="cl-brandmark" aria-hidden="true">' + clIco('mark') + '</span><span class="cl-brandname">Анонимайзер</span><span class="cl-brandsub">Понятно</span></button>' +
      '<nav class="cl-nav" aria-label="Разделы">' + nav + '</nav>' +
      '<div class="cl-topright">' + right + '</div>' +
      '</header>';
  }

  function clFoot(text) {
    return '<footer class="cl-foot"><span>Анонимайзер · Понятно · WebUI</span><span>' + text + '</span></footer>';
  }

  function renderClearOverview(ctx) {
    var s = ctx.sample;
    var c = demoCounts(ctx);
    var rows = lineRows(ctx);
    var preview = rows.map(function (row) {
      return '<p>' + row.html + '</p>';
    }).join('');
    var steps = [
      ['1', 'Находим', 'Анонимайзер читает текст и помечает телефоны, почту и ИНН. Каждую находку видно прямо в документе — ничего не спрятано.'],
      ['2', 'Проверяем', 'Вы смотрите на находки и решаете, что с ними делать. Автоматика только подсказывает: последнее слово остаётся за человеком.'],
      ['3', 'Заменяем и возвращаем', 'В ИИ уходит текст с обратимыми маркерами. Когда ответ готов, оригиналы возвращаются на свои места.']
    ].map(function (item) {
      return '<li class="cl-step"><span class="cl-step-n" aria-hidden="true">' + item[0] + '</span><div><h3>' + item[1] + '</h3><p>' + item[2] + '</p></div></li>';
    }).join('');
    var trust = ['Работает на вашем сервере', 'Оригинал возвращается после ответа ИИ', 'Последнее слово — за человеком'].map(function (text) {
      return '<li>' + clIco('check') + '<span>' + text + '</span></li>';
    }).join('');

    return '<div class="cl-root cl-public">' +
      clHeader(ctx, 'overview') +
      '<main class="cl-land">' +
      '<section class="cl-hero" aria-label="Обзор продукта">' +
      '<div class="cl-hero-copy">' +
      '<p class="cl-eyebrow">Анонимайзер · спокойная проверка документов</p>' +
      '<h1>Проверить документ — <span class="cl-soft">не страшно.</span></h1>' +
      '<p class="cl-lead">Анонимайзер сам найдёт телефоны, почту и ИНН, покажет каждое место в тексте и объяснит, что дальше. Документ остаётся на вашем сервере: в ИИ уходит только обезличенный текст.</p>' +
      '<div class="cl-hero-actions">' +
      '<button type="button" class="cl-btn cl-btn-primary" data-go="scan">Проверить документ' + clIco('arrow') + '</button>' +
      '<button type="button" class="cl-btn cl-btn-soft" data-go="login">Войти в рабочее место</button>' +
      '</div>' +
      '<ul class="cl-trust">' + trust + '</ul>' +
      '</div>' +
      '<div class="cl-hero-art">' +
      '<div class="cl-doc-preview" aria-label="Пример документа с подсвеченными находками">' +
      '<div class="cl-doc-preview-head"><span class="cl-pill-note">Образец договора</span><span class="cl-doc-preview-note">синтетические данные</span></div>' +
      '<h2 class="cl-doc-preview-title" style="margin-top:14px">' + ctx.esc(s.title) + '</h2>' +
      '<div class="cl-doc-preview-text">' + preview + '</div>' +
      '<div class="cl-doc-preview-foot"><span>Подсвечено цветом — находки, которые проверит человек</span><span><b>' + c.total + '</b> ' + plural(c.total, 'находка', 'находки', 'находок') + '</span></div>' +
      '</div>' +
      '<div class="cl-bubble"><span class="cl-bubble-ic" aria-hidden="true">' + clIco('check') + '</span><p>Пять находок — и ни одной страшной. Покажем каждую простыми словами.</p></div>' +
      '</div>' +
      '</section>' +
      '<section class="cl-steps" aria-label="Что произойдёт с документом">' +
      '<div class="cl-steps-head"><h2>Что произойдёт с документом</h2><p>Три простых шага — без технических настроек и мелкого шрифта.</p></div>' +
      '<ol class="cl-step-list">' + steps + '</ol>' +
      '<div class="cl-cta-row"><button type="button" class="cl-btn cl-btn-primary" data-go="scan">Начать с проверки текста</button><span>Документ уже открыт в демо — можно посмотреть, как это работает.</span></div>' +
      '</section>' +
      '</main>' +
      clFoot('демо-данные синтетические · ранняя разработка · прототип интерфейса') +
      '</div>';
  }

  function clLoginForm(ctx) {
    return '<form class="cl-form" data-demo="login" novalidate>' +
      '<label class="cl-field"><span class="cl-label">Рабочая почта</span><input name="email" type="email" value="' + ctx.esc(ctx.demo.email) + '" autocomplete="username" inputmode="email" spellcheck="false" placeholder="name@company.ru"></label>' +
      '<div class="cl-passrow">' +
      '<label class="cl-field"><span class="cl-label">Пароль</span><input name="password" type="password" value="' + ctx.esc(ctx.demo.password) + '" autocomplete="current-password" spellcheck="false"></label>' +
      '<button type="button" class="cl-reveal" data-action="toggle-password" data-toggle-password aria-pressed="false"><span class="cl-on">Показать</span><span class="cl-off">Скрыть</span></button>' +
      '</div>' +
      '<button type="submit" class="cl-btn cl-btn-primary cl-wide cl-submit">Войти</button>' +
      '<div class="cl-feedback" data-demo="login-feedback" role="status" aria-live="polite"></div>' +
      '</form>';
  }

  function renderClearLogin(ctx) {
    return '<div class="cl-root">' +
      clHeader(ctx, 'login') +
      '<main class="cl-auth">' +
      '<section class="cl-auth-welcome" aria-label="Помощь перед входом">' +
      '<p class="cl-eyebrow">Вход в рабочее место</p>' +
      '<h1>С возвращением! <span class="cl-soft">Всё на месте.</span></h1>' +
      '<p class="cl-auth-lead">Войдите, чтобы проверить документ, посмотреть свои устройства и открыть справочник API. Если что-то пойдёт не так — подсказки рядом.</p>' +
      '<ul class="cl-help" role="list">' +
      '<li><span class="cl-help-ic" aria-hidden="true">' + clIco('shield') + '</span><div><b>Вход на вашем сервере</b><span>Пароль проверяет ваш контур и хранит только его хеш. Внешние сервисы в цепочке не участвуют.</span></div></li>' +
      '<li><span class="cl-help-ic is-tomato" aria-hidden="true">' + clIco('spark') + '</span><div><b>Демо-доступ уже подставлен</b><span>Почта и пароль в полях — синтетические. Форма ничего не отправляет: это демонстрация входа.</span></div></li>' +
      '<li><span class="cl-help-ic" aria-hidden="true">' + clIco('mail') + '</span><div><b>Забыли пароль?</b><span>Восстановление по почте работает, если в вашем контуре включена доставка писем. Иначе пароль сменит администратор.</span></div></li>' +
      '</ul>' +
      '</section>' +
      '<section class="cl-auth-card" aria-label="Форма входа">' +
      '<div class="cl-auth-card-head"><h2>Вход</h2><span class="cl-pill-note">Демо</span></div>' +
      clLoginForm(ctx) +
      '<p class="cl-auth-note">После входа сервер поставит защищённую cookie сессии, а CSRF-токен защитит форму. Кнопка «Показать» лишь раскрывает пароль на экране.</p>' +
      '<button type="button" class="cl-linkbtn" data-go="overview">← Вернуться на главную</button>' +
      '</section>' +
      '</main>' +
      clFoot('демо-данные синтетические · ранняя разработка') +
      '</div>';
  }

  function renderClearScan(ctx) {
    var s = ctx.sample;
    var c = demoCounts(ctx);
    var rows = lineRows(ctx);
    var fl = findingLines(ctx);
    var why = {
      phone: 'Похоже на номер телефона. Это личный контакт — перед отправкой в ИИ его лучше обезличить.',
      email: 'Похоже на адрес электронной почты. По нему можно связаться с человеком, поэтому это тоже личные данные.',
      inn: 'Похоже на ИНН: десять цифр подряд. Это идентификатор организации или предпринимателя.'
    };
    var docLines = rows.map(function (row) {
      return '<div class="cl-doc-line"><span class="cl-lineno" aria-hidden="true">' + row.number + '</span><p class="cl-linetext">' + row.html + '</p></div>';
    }).join('');
    var finds = fl.map(function (entry, index) {
      var f = entry.finding;
      var end = f.start + f.length - 1;

      return '<li class="cl-find" data-cat="' + f.cat + '" data-finding-row>' +
        '<span class="cl-find-n cl-find-n-' + f.cat + '" aria-hidden="true">' + (index + 1) + '</span>' +
        '<div class="cl-find-body">' +
        '<div class="cl-find-top"><span class="cl-find-cat">' + ctx.esc(f.label) + '</span><span class="cl-find-line">строка ' + entry.lineNumber + ' договора</span></div>' +
        '<code class="cl-find-value">' + ctx.esc(f.value) + '</code>' +
        '<p class="cl-find-why">' + why[f.cat] + '</p>' +
        '<p class="cl-find-tech">Позиция в тексте: символы ' + f.start + '–' + end + ' · start ' + f.start + ', length ' + f.length + ' · категория ' + f.enumValue + '</p>' +
        '</div>' +
        '</li>';
    }).join('');
    var filters = '<div class="cl-filters" role="group" aria-label="Фильтр находок по категориям">' +
      '<button type="button" data-scan-filter="all" aria-pressed="true">Все <span>' + c.total + '</span></button>' +
      '<button type="button" data-scan-filter="phone" aria-pressed="false">Телефоны <span>' + c.phone + '</span></button>' +
      '<button type="button" data-scan-filter="email" aria-pressed="false">Почта <span>' + c.email + '</span></button>' +
      '<button type="button" data-scan-filter="inn" aria-pressed="false">ИНН <span>' + c.inn + '</span></button>' +
      '</div>';

    return '<div class="cl-root">' +
      clHeader(ctx, 'scan') +
      '<main class="cl-work">' +
      '<header class="cl-work-head">' +
      '<div><p class="cl-eyebrow">Проверка текста · ScanText</p><h1>Проверим документ вместе</h1><p class="cl-work-lead">Слева — ваш текст, справа — что мы нашли и что с этим можно сделать. Ничего не меняется без вашего решения.</p></div>' +
      '</header>' +
      '<div class="cl-work-grid" data-scan-root>' +
      '<section class="cl-doc-card" aria-label="Текст документа">' +
      '<div class="cl-scanbar" aria-hidden="true"></div>' +
      '<div class="cl-scan-progress" aria-hidden="true"><i></i>Читаем текст…</div>' +
      '<div class="cl-doc-card-head">' +
      '<div class="cl-doc-title"><span class="cl-doc-ic" aria-hidden="true">' + clIco('doc') + '</span><div><h2>' + ctx.esc(s.title) + '</h2><p>' + ctx.esc(s.subtitle) + '</p></div></div>' +
      '<span class="cl-scan-note">' + clIco('info') + 'ScanText — внутренний сценарий, HTTP-адреса пока нет</span>' +
      '</div>' +
      '<div class="cl-doc-text">' + docLines + '</div>' +
      '<div class="cl-doc-foot"><span>Подсвечено цветом — то, на что стоит посмотреть</span><span>Найдено: <b>' + c.total + '</b></span></div>' +
      '</section>' +
      '<aside class="cl-explain" aria-label="Находки простыми словами">' +
      '<div class="cl-explain-head"><p class="cl-eyebrow">Что мы нашли</p><h2><span class="cl-explain-num">' + c.total + '</span> мест, на которые стоит посмотреть</h2></div>' +
      '<p class="cl-explain-lead">Автоматика только предлагает находки. Сначала посмотрите, что это, — решение остаётся за вами.</p>' +
      filters +
      '<span class="cl-scope-note"></span>' +
      '<ol class="cl-find-list">' + finds + '</ol>' +
      '<div class="cl-next"><span class="cl-next-ic" aria-hidden="true">' + clIco('spark') + '</span><div><h3>Что будет дальше</h3><p>Проверьте находки и решите, что оставить. Затем нужные места заменяются обратимыми маркерами — по одному на сущность. После ответа ИИ оригиналы вернутся на место.</p></div></div>' +
      '<button type="button" class="cl-btn cl-btn-primary cl-rescan" data-action="scan"><span class="cl-rescan-ico" aria-hidden="true">' + clIco('refresh') + '</span>Проверить ещё раз</button>' +
      '<p class="cl-honest">ScanText — это CQRS-сценарий внутри контура, отдельного HTTP-адреса у него пока нет. Проверка на этом экране показывает работу сценария, а не запрос к API.</p>' +
      '</aside>' +
      '</div>' +
      '</main>' +
      clFoot('ScanText · CQRS-конвейер · демо-данные синтетические') +
      '</div>';
  }

  function renderClearSessions(ctx) {
    var others = sessionCount(ctx);
    var rows = ctx.sessions.map(function (session, index) {
      var isCurrent = !!session.current;
      var icon = 'desktop';

      if (/iphone|android/i.test(session.system)) {
        icon = 'phone';
      } else if (/mac|macos/i.test(session.system)) {
        icon = 'laptop';
      }

      var rowAttr = isCurrent ? '' : ' data-session-row';
      var badge = isCurrent ? '<span class="cl-pill-current">Это вы сейчас</span>' : '';
      var footer = isCurrent
        ? '<p class="cl-dev-note">С этого устройства вы работаете прямо сейчас. Текущая сессия закроется, когда вы выйдете из аккаунта.</p>'
        : '<button type="button" class="cl-btn cl-btn-soft cl-revoke" data-action="revoke-session" aria-label="Завершить эту сессию: ' + ctx.esc(session.device) + ', ' + ctx.esc(session.place) + '">Завершить эту сессию</button>';

      return '<article class="cl-dev-card' + (isCurrent ? ' is-current' : '') + '"' + rowAttr + '>' +
        '<div class="cl-dev-top"><span class="cl-dev-ic" aria-hidden="true">' + clIco(icon) + '</span><div class="cl-dev-t"><div class="cl-dev-name">' + ctx.esc(session.device) + badge + '</div><span class="cl-dev-id">ID сессии ' + ctx.esc(String(session.id).slice(0, 8)) + ' · ' + pad2(index + 1) + '</span></div></div>' +
        '<div class="cl-dev-place">' + clIco('pin') + '<span>' + ctx.esc(session.place) + '</span><span class="cl-dev-ip">IP ' + ctx.esc(session.ip) + '</span></div>' +
        '<dl class="cl-dev-meta">' +
        '<div><dt>Вход</dt><dd>' + ctx.esc(session.createdLabel) + '</dd></div>' +
        '<div><dt>Последняя активность</dt><dd>' + ctx.esc(session.activityLabel) + '</dd></div>' +
        '<div><dt>Сессия истекает</dt><dd>' + ctx.esc(session.expiresLabel) + '</dd></div>' +
        '</dl>' +
        footer +
        '</article>';
    }).join('');

    return '<div class="cl-root">' +
      clHeader(ctx, 'sessions') +
      '<main class="cl-devices" data-sessions-root>' +
      '<header class="cl-dev-head"><p class="cl-eyebrow">Ваши устройства</p><h1>Где открыт ваш аккаунт</h1><p class="cl-lead">Здесь видно все активные сессии. Если какое-то устройство вам незнакомо — завершите его сессию, и доступ с него пропадёт.</p></header>' +
      '<div class="cl-dev-bar">' +
      '<p class="cl-dev-count">Других активных сессий: <b data-session-count>' + others + '</b></p>' +
      '<button type="button" class="cl-btn cl-btn-tomato" data-action="revoke-others">Завершить все остальные</button>' +
      '</div>' +
      '<p class="cl-feedback" data-demo="sessions-feedback" role="status" aria-live="polite"></p>' +
      '<div class="cl-dev-grid">' + rows + '</div>' +
      '<p class="cl-dev-note-bottom">' + clIco('info') + '<span><b>Если устройство вам незнакомо</b>, после завершения сессии стоит сменить пароль: смена пароля отзывает все активные сессии. Всего сейчас открыто ' + ctx.sessions.length + ' ' + plural(ctx.sessions.length, 'сессия', 'сессии', 'сессий') + '.</span></p>' +
      '</main>' +
      clFoot('сессии · синтетические данные · демо') +
      '</div>';
  }

  function clRoute(ctx, route) {
    var method = methodKey(route.method);
    var isCqrs = route.method === 'CQRS';
    var tag = route.tag ? '<span class="cl-tag' + (isCqrs || route.group === 'email' ? ' cl-tag-cqrs' : '') + '">' + ctx.esc(route.tag) + '</span>' : '';

    return '<article class="cl-aroute" data-route="' + ctx.esc(route.id) + '">' +
      '<div class="cl-aroute-top"><span class="cl-mth cl-mth-' + method + '">' + ctx.esc(route.method) + '</span><span class="cl-aroute-title">' + ctx.esc(route.title) + tag + '</span></div>' +
      '<div class="cl-aroute-pathrow"><code class="cl-aroute-path">' + ctx.esc(route.path) + '</code><button type="button" class="cl-copy" data-action="copy" data-copy="' + ctx.esc(route.path) + '" aria-label="Копировать ' + (isCqrs ? 'имя сценария ' : 'адрес ') + ctx.esc(route.path) + '">Скопировать ' + (isCqrs ? 'имя' : 'адрес') + '</button></div>' +
      '<p class="cl-aroute-desc">' + ctx.esc(route.note) + '</p>' +
      '<dl class="cl-aroute-facts">' +
      '<div><dt>Кто может</dt><dd>' + ctx.esc(route.access) + '</dd></div>' +
      '<div><dt>Защита CSRF</dt><dd' + (route.csrf === '—' ? '' : ' class="cl-numval"') + '>' + ctx.esc(route.csrf) + '</dd></div>' +
      '<div><dt>Что вернётся при успехе</dt><dd class="cl-numval">' + ctx.esc(route.success) + '</dd></div>' +
      '<div><dt>Возможные ошибки</dt><dd' + (route.errors !== '—' ? ' class="cl-numval"' : '') + '>' + ctx.esc(route.errors) + '</dd></div>' +
      '</dl>' +
      '</article>';
  }

  function renderClearApi(ctx) {
    var api = ctx.api;
    var letters = 'ABCDEFGHIJ';
    var httpCount = api.groups.reduce(function (sum, group) {
      return sum + (group.id === 'pipeline' ? 0 : group.routes.length);
    }, 0);
    var filters = '<div class="cl-filters cl-api-filters" role="group" aria-label="Фильтр групп маршрутов">' +
      '<button type="button" data-api-filter="all" aria-pressed="true">Все</button>' +
      api.groups.map(function (group) {
        return '<button type="button" data-api-filter="' + ctx.esc(group.id) + '" aria-pressed="false">' + apiShortLabel(group.id) + ' <span>' + group.routes.length + '</span></button>';
      }).join('') +
      '</div>';
    var groups = api.groups.map(function (group, index) {
      var count = group.routes.length;
      var isPipeline = group.id === 'pipeline';
      var unit = isPipeline ? plural(count, 'сценарий', 'сценария', 'сценариев') : routeUnit(count);

      return '<details class="cl-api-group" data-api-group="' + ctx.esc(group.id) + '"' + (index === 0 ? ' open' : '') + '>' +
        '<summary><span class="cl-api-letter" aria-hidden="true">' + letters[index] + '</span><span class="cl-api-summary-text"><span class="cl-api-gtitle">' + ctx.esc(group.label) + '</span><span class="cl-api-count">' + count + ' ' + unit + '</span></span><span class="cl-api-chevron" aria-hidden="true">' + clIco('chevron') + '</span></summary>' +
        '<div class="cl-api-body"><p class="cl-api-note">' + ctx.esc(group.note) + '</p>' +
        group.routes.map(function (route) { return clRoute(ctx, route); }).join('') +
        '</div>' +
        '</details>';
    }).join('');

    return '<div class="cl-root">' +
      clHeader(ctx, 'api') +
      '<main class="cl-api">' +
      '<header class="cl-api-head">' +
      '<div><p class="cl-eyebrow">Справочник API</p><h1>Что умеет API — простыми словами</h1><p class="cl-lead">Здесь ' + httpCount + ' HTTP-маршрута и один сценарий ScanText, у которого пока нет HTTP-адреса. Группы раскрываются нажатием: откройте ту, что нужна.</p></div>' +
      '<div class="cl-api-stats"><div><b>' + httpCount + '</b><span>HTTP-маршрута</span></div><div><b>1</b><span>CQRS-сценарий</span></div></div>' +
      '</header>' +
      filters +
      '<div class="cl-api-groups">' + groups + '</div>' +
      '<p class="cl-api-foot">Почтовые действия работают, только если в контуре включена доставка почты и задан публичный HTTPS-адрес. OpenAPI доступен только в Development. ScanText — сценарий CQRS, HTTP-маршрута у него пока нет.</p>' +
      '</main>' +
      clFoot('справочник API · текущий контур · демо') +
      '</div>';
  }

  function renderClear(scenario, ctx) {
    if (scenario === 'login') {
      return renderClearLogin(ctx);
    }

    if (scenario === 'scan') {
      return renderClearScan(ctx);
    }

    if (scenario === 'sessions') {
      return renderClearSessions(ctx);
    }

    if (scenario === 'api') {
      return renderClearApi(ctx);
    }

    return renderClearOverview(ctx);
  }

  var CLEAR_CONCEPT = {
    id: 'clear',
    group: 'uupm',
    number: 'U4',
    name: 'Понятно',
    latin: 'CLEAR',
    thesis: 'Спокойный проводник для юриста и HR: находки объяснены простыми словами, решения остаются за человеком.',
    approach: 'Сливочное масло и тёплое молоко как основа, тёмно-синий как опора, мягкий голубой и томатный как акценты. Rubik ведёт заголовки и кнопки, Onest — основной текст; крупные поля и подсказки рядом со входом, карточки устройств с ясными действиями и раскрывающиеся группы API без технического жаргона.',
    palette: ['#FBF1D9', '#14264B', '#CFE4F8', '#E2593F'],
    fonts: 'Rubik · Onest',
    render: renderClear
  };

  var CSS_CLOSEUP = `
.c-closeup {
  --cu-bg: #ffffff;
  --cu-ink: #0b0b0b;
  --cu-ink-2: #1c1c1c;
  --cu-muted: #333333;
  --cu-orange: #ff5a00;
  --cu-orange-h: #ff7a2e;
  --cu-blue: #1543c7;
  --cu-blue-h: #1036a6;
  --cu-orange-soft: #ffe3d1;
  --cu-blue-soft: #dbe5ff;
  --cu-mono: 'JetBrains Mono Variable', monospace;
  --cu-sans: 'Golos Text Variable', sans-serif;
  font-family: 'Golos Text Variable', sans-serif;
  font-size: 20px;
  line-height: 1.5;
  color: var(--cu-ink);
  background: var(--cu-bg);
  -webkit-font-smoothing: antialiased;
  text-rendering: optimizeLegibility;
}
.c-closeup button { font-family: inherit; cursor: pointer; }
.c-closeup button:focus-visible,
.c-closeup input:focus-visible,
.c-closeup summary:focus-visible { outline: 4px solid var(--cu-blue); outline-offset: 3px; }
.c-closeup .cu-top :focus-visible { outline-color: #ffb07a; }
.c-closeup .cu-login-panel :focus-visible { outline-color: #ffffff; }
.c-closeup .cu-root { display: flex; flex-direction: column; min-height: 100%; background-color: var(--cu-bg); color: var(--cu-ink); }
.c-closeup .cu-kicker {
  display: inline-flex;
  align-items: center;
  gap: 10px;
  padding: 7px 14px;
  background: var(--cu-ink);
  color: #ffffff;
  font-family: var(--cu-mono);
  font-size: 18px;
  font-weight: 600;
  letter-spacing: 0.01em;
  line-height: 1.35;
  text-transform: uppercase;
}
.c-closeup .cu-kicker.is-orange { background: var(--cu-orange); color: var(--cu-ink); }
.c-closeup .cu-lead { max-width: 34ch; margin-top: 16px; color: var(--cu-ink); font-size: 22px; font-weight: 500; line-height: 1.48; }
.c-closeup .cu-honest { color: var(--cu-ink-2); font-size: 18px; font-weight: 500; line-height: 1.5; }

/* Шапка: чёрная плашка */
.c-closeup .cu-top { display: flex; align-items: center; flex-wrap: wrap; gap: 10px 18px; min-height: 80px; padding: 10px clamp(14px, 3cqw, 36px); background: var(--cu-ink); color: #ffffff; }
.c-closeup .cu-brand { display: inline-flex; align-items: center; gap: 12px; min-height: 60px; color: #ffffff; text-align: left; }
.c-closeup .cu-brandmark { display: grid; place-items: center; flex: 0 0 auto; width: 48px; height: 48px; border-radius: 0; background: var(--cu-orange); color: var(--cu-ink); }
.c-closeup .cu-brandmark svg { width: 30px; height: 30px; }
.c-closeup .cu-brandname { font-family: var(--cu-sans); font-size: 25px; font-weight: 800; letter-spacing: -0.02em; line-height: 1; }
.c-closeup .cu-brandsub { padding-left: 12px; border-left: 3px solid rgba(255, 255, 255, 0.34); color: #ffc49a; font-family: var(--cu-sans); font-size: 18px; font-weight: 600; line-height: 1.25; }
.c-closeup .cu-nav { display: flex; align-items: center; gap: 4px; margin-left: auto; }
.c-closeup .cu-navbtn { display: inline-flex; align-items: center; justify-content: center; min-height: 58px; padding: 8px 17px; border-radius: 0; color: #ffffff; font-family: var(--cu-sans); font-size: 20px; font-weight: 600; line-height: 1.2; text-align: center; transition: background-color 0.14s ease, color 0.14s ease; }
.c-closeup .cu-navbtn:hover { background: #2b2b2b; }
.c-closeup .cu-navbtn[aria-current="page"] { background: var(--cu-orange); color: var(--cu-ink); font-weight: 800; }
.c-closeup .cu-topright { display: flex; align-items: center; gap: 10px; margin-left: 8px; }
.c-closeup .cu-user { display: inline-flex; align-items: center; gap: 10px; min-height: 60px; padding: 5px 14px 5px 6px; border: 3px solid #ffffff; border-radius: 0; background: #ffffff; color: var(--cu-ink); text-align: left; transition: background-color 0.14s ease; }
.c-closeup .cu-user:hover { background: var(--cu-orange); }
.c-closeup .cu-avatar { display: grid; place-items: center; flex: 0 0 auto; width: 42px; height: 42px; border-radius: 0; background: var(--cu-blue); color: #ffffff; font-family: var(--cu-sans); font-size: 18px; font-weight: 800; letter-spacing: 0.01em; line-height: 1; }
.c-closeup .cu-user-t { display: flex; flex-direction: column; line-height: 1.25; }
.c-closeup .cu-user-t b { font-size: 19px; font-weight: 800; }
.c-closeup .cu-user-t span { font-size: 17px; font-weight: 500; color: var(--cu-ink-2); }
.c-closeup .cu-enter { display: inline-flex; align-items: center; gap: 10px; min-height: 58px; padding: 8px 20px; border: 0; border-radius: 0; background: var(--cu-orange); color: var(--cu-ink); font-family: var(--cu-sans); font-size: 21px; font-weight: 800; line-height: 1.2; transition: background-color 0.14s ease; }
.c-closeup .cu-enter:hover { background: var(--cu-orange-h); }
.c-closeup .cu-enter svg { width: 24px; height: 24px; }
.c-closeup .cu-guest { display: inline-flex; align-items: center; min-height: 44px; padding: 4px 12px; border: 2px solid #ffc49a; color: #ffd9c0; font-size: 18px; font-weight: 600; line-height: 1.3; white-space: nowrap; }

/* Кнопки */
.c-closeup .cu-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 12px;
  min-height: 60px;
  padding: 12px 26px;
  border: 3px solid var(--cu-ink);
  border-radius: 0;
  font-family: var(--cu-sans);
  font-size: 21px;
  font-weight: 800;
  line-height: 1.2;
  letter-spacing: -0.005em;
  text-align: center;
  transition: background-color 0.14s ease, color 0.14s ease, border-color 0.14s ease;
}
.c-closeup .cu-btn svg { width: 25px; height: 25px; flex: 0 0 auto; }
.c-closeup .cu-btn-orange { background: var(--cu-orange); color: var(--cu-ink); }
.c-closeup .cu-btn-orange:hover { background: var(--cu-orange-h); }
.c-closeup .cu-btn-blue { background: var(--cu-blue); border-color: var(--cu-blue); color: #ffffff; }
.c-closeup .cu-btn-blue:hover { background: var(--cu-blue-h); border-color: var(--cu-blue-h); }
.c-closeup .cu-btn-ghost { background: #ffffff; color: var(--cu-ink); }
.c-closeup .cu-btn-ghost:hover { background: var(--cu-ink); color: #ffffff; }
.c-closeup .cu-link { display: inline-flex; align-items: center; gap: 8px; min-height: 52px; color: var(--cu-ink); font-size: 20px; font-weight: 700; line-height: 1.3; text-align: left; text-decoration: underline; text-decoration-thickness: 3px; text-underline-offset: 6px; transition: color 0.14s ease; }
.c-closeup .cu-link:hover { color: var(--cu-blue); }
.c-closeup .cu-feedback { font-size: 19px; font-weight: 500; line-height: 1.5; }
.c-closeup [data-demo="login-feedback"]:not(:empty) { display: block; margin-top: 2px; padding: 14px 16px; border: 3px solid var(--cu-ink); border-left-width: 12px; background: #ffffff; color: var(--cu-ink); font-size: 19px; font-weight: 700; line-height: 1.45; }
.c-closeup .cu-login-panel [data-demo="login-feedback"]:not(:empty) { border-color: var(--cu-ink); }
.c-closeup .cu-form.has-error [data-demo="login-feedback"]:not(:empty) { border-left-color: var(--cu-orange); background: #fff3ea; }
.c-closeup [data-demo="sessions-feedback"]:not(:empty) { display: block; margin: 0 0 18px; padding: 16px 18px; border: 3px solid var(--cu-ink); border-left-width: 12px; background: var(--cu-blue-soft); color: var(--cu-ink); font-size: 20px; font-weight: 700; line-height: 1.45; }
.c-closeup .is-error[data-demo="sessions-feedback"]:not(:empty) { border-left-color: var(--cu-orange); background: #fff3ea; }

/* Формы */
.c-closeup .cu-form { display: flex; flex-direction: column; gap: 18px; }
.c-closeup .cu-field { display: flex; flex-direction: column; gap: 8px; min-width: 0; }
.c-closeup .cu-label { color: var(--cu-ink); font-family: var(--cu-sans); font-size: 20px; font-weight: 700; line-height: 1.35; }
.c-closeup .cu-form input { width: 100%; height: 66px; padding: 0 16px; border: 3px solid var(--cu-ink); border-radius: 0; background: #ffffff; color: var(--cu-ink); font-family: var(--cu-sans); font-size: 23px; font-weight: 500; line-height: 1.2; transition: background-color 0.14s ease, border-color 0.14s ease; }
.c-closeup .cu-form input::placeholder { color: #4a4a4a; }
.c-closeup .cu-form input:focus { outline: 4px solid var(--cu-blue); outline-offset: 2px; }
.c-closeup .cu-passrow { display: flex; align-items: flex-end; gap: 10px; }
.c-closeup .cu-passrow .cu-field { flex: 1 1 auto; }
.c-closeup .cu-reveal { flex: 0 0 auto; min-width: 124px; min-height: 66px; padding: 0 16px; border: 3px solid var(--cu-ink); border-radius: 0; background: #ffffff; color: var(--cu-ink); font-family: var(--cu-sans); font-size: 19px; font-weight: 700; line-height: 1.2; text-align: center; transition: background-color 0.14s ease, color 0.14s ease; }
.c-closeup .cu-reveal:hover { background: var(--cu-blue-soft); }
.c-closeup .cu-reveal[aria-pressed="true"] { background: var(--cu-ink); color: #ffffff; }
.c-closeup .cu-reveal .cu-off { display: none; }
.c-closeup .cu-reveal[aria-pressed="true"] .cu-on { display: none; }
.c-closeup .cu-reveal[aria-pressed="true"] .cu-off { display: inline; }
.c-closeup .cu-wide { width: 100%; min-height: 68px; font-size: 23px; }
.c-closeup .cu-form.has-error input { border-color: var(--cu-orange); background: #fff3ea; }
.c-closeup .cu-form.has-error .cu-label { text-decoration: underline; text-decoration-color: var(--cu-orange); text-decoration-thickness: 3px; text-underline-offset: 4px; }
.c-closeup .cu-form.is-success input { background: #eef3ff; }
.c-closeup .cu-form.is-loading .cu-submit { cursor: progress; opacity: 0.9; }
.c-closeup .cu-form.is-loading .cu-submit::before { content: ""; flex: 0 0 auto; width: 18px; height: 18px; border: 3px solid rgba(11, 11, 11, 0.3); border-top-color: var(--cu-ink); border-radius: 50%; animation: cu-spin 0.7s linear infinite; }

/* Выделения: три контрастных плашки */
.c-closeup .ent { padding: 2px 6px; margin: 0 -1px; border-radius: 2px; font-weight: 700; box-decoration-break: clone; -webkit-box-decoration-break: clone; transition: opacity 0.2s ease; }
.c-closeup .ent-phone { background: var(--cu-blue); color: #ffffff; }
.c-closeup .ent-email { background: var(--cu-orange); color: var(--cu-ink); }
.c-closeup .ent-inn { background: var(--cu-ink); color: #ffffff; }
.c-closeup .ent-phone, .c-closeup .ent-inn { white-space: nowrap; }

/* ===== Обзор ===== */
.c-closeup .cu-land { flex: 1 1 auto; width: 100%; max-width: 1360px; margin: 0 auto; padding: clamp(26px, 3.6cqw, 52px) clamp(16px, 3.2cqw, 44px) 12px; }
.c-closeup .cu-hero { display: grid; grid-template-columns: minmax(0, 1.12fr) minmax(0, 0.88fr); gap: clamp(26px, 4cqw, 58px); align-items: start; padding-bottom: clamp(30px, 4cqw, 54px); }
.c-closeup .cu-hero-copy { min-width: 0; padding-top: 6px; }
.c-closeup .cu-hero h1 { margin-top: 18px; font-family: var(--cu-sans); font-size: clamp(44px, 5.6cqw, 80px); font-weight: 800; line-height: 0.99; letter-spacing: -0.035em; text-wrap: balance; }
.c-closeup .cu-hl { display: inline; background: var(--cu-orange); color: var(--cu-ink); padding: 0 0.08em; box-decoration-break: clone; -webkit-box-decoration-break: clone; }
.c-closeup .cu-hero .cu-lead { max-width: 36ch; margin-top: 22px; font-size: clamp(20px, 1.75cqw, 24px); line-height: 1.48; }
.c-closeup .cu-hero-actions { display: flex; flex-wrap: wrap; gap: 12px 14px; margin-top: 26px; }
.c-closeup .cu-hero-actions .cu-btn { min-height: 68px; padding: 14px 30px; font-size: 24px; }
.c-closeup .cu-hero-note { max-width: 46ch; margin-top: 20px; color: var(--cu-ink-2); font-size: 18px; font-weight: 500; line-height: 1.5; }
.c-closeup .cu-login-panel { min-width: 0; padding: clamp(22px, 2.8cqw, 38px); background: var(--cu-blue); color: #ffffff; border: 4px solid var(--cu-ink); box-shadow: 10px 10px 0 var(--cu-ink); }
.c-closeup .cu-login-panel h2 { font-family: var(--cu-sans); font-size: clamp(30px, 3.1cqw, 42px); font-weight: 800; line-height: 1.05; letter-spacing: -0.025em; color: #ffffff; }
.c-closeup .cu-login-panel .cu-panel-sub { margin-top: 8px; margin-bottom: 18px; color: #ffffff; font-size: 19px; font-weight: 500; line-height: 1.45; }
.c-closeup .cu-login-panel .cu-label { color: #ffffff; }
.c-closeup .cu-login-panel .cu-form { gap: 16px; }
.c-closeup .cu-login-panel .cu-form input { height: 62px; font-size: 21px; }
.c-closeup .cu-login-panel .cu-reveal { min-height: 62px; min-width: 112px; font-size: 18px; padding: 0 12px; }
.c-closeup .cu-login-panel .cu-wide { min-height: 66px; font-size: 22px; margin-top: 4px; }
.c-closeup .cu-panel-note { margin-top: 14px; color: #ffffff; font-size: 17px; font-weight: 500; line-height: 1.5; }
.c-closeup .cu-points { padding-bottom: 36px; }
.c-closeup .cu-points h2 { margin-bottom: 16px; font-family: var(--cu-sans); font-size: clamp(30px, 3.2cqw, 44px); font-weight: 800; line-height: 1.06; letter-spacing: -0.028em; }
.c-closeup .cu-point-list { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 0 clamp(22px, 3.4cqw, 52px); list-style: none; margin: 0; padding: 0; }
.c-closeup .cu-point { display: grid; grid-template-columns: 74px minmax(0, 1fr); gap: 16px; padding: 20px 0 22px; border-top: 4px solid var(--cu-ink); }
.c-closeup .cu-point-n { display: grid; place-items: center; width: 64px; height: 64px; background: var(--cu-orange); color: var(--cu-ink); font-family: var(--cu-mono); font-size: 25px; font-weight: 800; line-height: 1; }
.c-closeup .cu-point:nth-child(2) .cu-point-n { background: var(--cu-blue); color: #ffffff; }
.c-closeup .cu-point:nth-child(3) .cu-point-n { background: var(--cu-ink); color: #ffffff; }
.c-closeup .cu-point h3 { font-family: var(--cu-sans); font-size: clamp(24px, 2.3cqw, 32px); font-weight: 800; line-height: 1.15; letter-spacing: -0.02em; }
.c-closeup .cu-point p { max-width: 40ch; margin-top: 8px; color: var(--cu-ink-2); font-size: 20px; line-height: 1.5; }
.c-closeup .cu-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 8px 24px; margin-top: auto; padding: 16px clamp(16px, 3.2cqw, 44px); border-top: 4px solid var(--cu-ink); background: #ffffff; color: var(--cu-ink); font-size: 18px; font-weight: 500; line-height: 1.5; }

/* ===== Вход ===== */
.c-closeup .cu-login { flex: 1 1 auto; width: 100%; max-width: 760px; margin: 0 auto; padding: clamp(28px, 4cqw, 56px) 16px 54px; }
.c-closeup .cu-login h1 { margin-top: 16px; font-family: var(--cu-sans); font-size: clamp(42px, 5.4cqw, 68px); font-weight: 800; line-height: 1.0; letter-spacing: -0.035em; text-wrap: balance; }
.c-closeup .cu-login .cu-lead { max-width: 36ch; }
.c-closeup .cu-login-card { margin-top: 26px; padding: clamp(20px, 2.8cqw, 36px); border: 4px solid var(--cu-ink); background: #ffffff; box-shadow: 10px 10px 0 var(--cu-ink); }
.c-closeup .cu-login-card .cu-wide { margin-top: 4px; }
.c-closeup .cu-bluefield { margin-top: 24px; padding: 18px 20px; background: var(--cu-blue); color: #ffffff; border: 4px solid var(--cu-ink); }
.c-closeup .cu-bluefield b { display: block; font-size: 21px; font-weight: 800; line-height: 1.3; }
.c-closeup .cu-bluefield p { margin-top: 5px; color: #ffffff; font-size: 19px; font-weight: 500; line-height: 1.5; }
.c-closeup .cu-login-back { margin-top: 20px; }

/* ===== Проверка текста ===== */
.c-closeup .cu-work { flex: 1 1 auto; width: 100%; max-width: 1360px; margin: 0 auto; padding: clamp(22px, 3cqw, 38px) clamp(14px, 3cqw, 40px) 44px; }
.c-closeup .cu-work-head { display: flex; align-items: flex-end; justify-content: space-between; flex-wrap: wrap; gap: 12px 26px; margin-bottom: 20px; }
.c-closeup .cu-work-head h1 { margin-top: 12px; font-family: var(--cu-sans); font-size: clamp(38px, 4.4cqw, 60px); font-weight: 800; line-height: 1.0; letter-spacing: -0.032em; }
.c-closeup .cu-callout { display: inline-flex; align-items: center; min-height: 48px; padding: 8px 16px; border: 3px solid var(--cu-ink); background: var(--cu-orange); color: var(--cu-ink); font-family: var(--cu-sans); font-size: 19px; font-weight: 700; line-height: 1.3; }
.c-closeup .cu-work-grid { display: grid; grid-template-columns: minmax(0, 1.12fr) minmax(0, 0.88fr); gap: clamp(18px, 2.4cqw, 32px); align-items: start; }
.c-closeup .cu-doc { position: relative; min-width: 0; border: 4px solid var(--cu-ink); background: #ffffff; overflow: hidden; }
.c-closeup .cu-doc-head { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 10px 20px; padding: 20px clamp(16px, 2.4cqw, 30px) 14px; }
.c-closeup .cu-doc-head h2 { font-family: var(--cu-sans); font-size: clamp(28px, 2.8cqw, 38px); font-weight: 800; line-height: 1.08; letter-spacing: -0.026em; }
.c-closeup .cu-count-plate { display: inline-flex; align-items: baseline; gap: 8px; min-height: 48px; padding: 6px 14px; background: var(--cu-orange); color: var(--cu-ink); font-family: var(--cu-sans); font-size: 19px; font-weight: 700; line-height: 1.25; white-space: nowrap; }
.c-closeup .cu-count-plate b { font-family: var(--cu-mono); font-size: 26px; font-weight: 800; line-height: 1; }
.c-closeup .cu-doc-sub { margin: 0 clamp(16px, 2.4cqw, 30px); padding-bottom: 16px; border-bottom: 3px solid var(--cu-ink); color: var(--cu-ink-2); font-size: 19px; font-weight: 500; line-height: 1.45; }
.c-closeup .cu-doc-text { padding: 6px clamp(16px, 2.4cqw, 30px) 14px; }
.c-closeup .cu-doc-line { display: grid; grid-template-columns: 44px minmax(0, 1fr); gap: 10px; padding: 14px 0; border-bottom: 2px solid #b8b8b8; }
.c-closeup .cu-doc-line:last-child { border-bottom: 0; padding-bottom: 6px; }
.c-closeup .cu-lineno { padding-top: 8px; color: var(--cu-ink); font-family: var(--cu-mono); font-size: 19px; font-weight: 700; line-height: 1.3; letter-spacing: 0.02em; user-select: none; }
.c-closeup .cu-linetext { color: var(--cu-ink); font-family: var(--cu-sans); font-size: clamp(21px, 1.85cqw, 25px); font-weight: 500; line-height: 1.64; overflow-wrap: break-word; }
.c-closeup .cu-doc-foot { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 8px 20px; padding: 14px clamp(16px, 2.4cqw, 30px) 15px; border-top: 3px solid var(--cu-ink); background: var(--cu-ink); color: #ffffff; font-size: 18px; font-weight: 500; line-height: 1.45; }
.c-closeup .cu-scanbar { position: absolute; left: 0; right: 0; top: 0; height: 6px; z-index: 3; opacity: 0; pointer-events: none; background: var(--cu-orange); }
.c-closeup .cu-scan-progress { display: none; position: absolute; top: 76px; right: 12px; z-index: 4; align-items: center; gap: 9px; padding: 9px 14px; background: var(--cu-ink); color: #ffffff; font-size: 18px; font-weight: 700; line-height: 1.3; }
.c-closeup .cu-scan-progress i { width: 10px; height: 10px; border-radius: 50%; background: var(--cu-orange); animation: cu-blink 0.8s ease-in-out infinite; }
.c-closeup .cu-work-grid.is-scanning .cu-scanbar { opacity: 1; animation: cu-sweep 0.9s linear infinite alternate; }
.c-closeup .cu-work-grid.is-scanning .cu-scan-progress { display: inline-flex; }
.c-closeup .cu-work-grid.is-scanning [data-action="scan"] { cursor: progress; }
.c-closeup .cu-work-grid.is-scanning [data-action="scan"]::before { content: ""; flex: 0 0 auto; width: 20px; height: 20px; border: 3px solid rgba(11, 11, 11, 0.3); border-top-color: var(--cu-ink); border-radius: 50%; animation: cu-spin 0.7s linear infinite; }
.c-closeup .cu-work-grid.is-scanning .cu-rescan-ico { display: none; }
.c-closeup .cu-findings { min-width: 0; }
.c-closeup .cu-findings-title { display: flex; align-items: center; gap: 12px; font-family: var(--cu-sans); font-size: clamp(32px, 3.2cqw, 44px); font-weight: 800; line-height: 1.05; letter-spacing: -0.028em; }
.c-closeup .cu-findings-title .cu-count-plate { font-family: var(--cu-mono); font-size: 26px; font-weight: 800; }
.c-closeup .cu-filters { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 16px; }
.c-closeup .cu-filters button { display: inline-flex; align-items: center; gap: 8px; min-height: 54px; padding: 8px 16px; border: 3px solid var(--cu-ink); border-radius: 0; background: #ffffff; color: var(--cu-ink); font-family: var(--cu-sans); font-size: 19px; font-weight: 700; line-height: 1.2; text-align: left; transition: background-color 0.14s ease, color 0.14s ease; }
.c-closeup .cu-filters button:hover { background: var(--cu-blue-soft); }
.c-closeup .cu-filters button[aria-pressed="true"] { background: var(--cu-ink); color: #ffffff; }
.c-closeup .cu-filters button span { font-family: var(--cu-mono); font-size: 18px; font-weight: 600; }
.c-closeup .cu-sw { display: inline-block; flex: 0 0 auto; width: 15px; height: 15px; }
.c-closeup .cu-sw-phone { background: var(--cu-blue); }
.c-closeup .cu-sw-email { background: var(--cu-orange); }
.c-closeup .cu-sw-inn { background: var(--cu-ink); outline: 2px solid var(--cu-ink); outline-offset: 1px; }
.c-closeup .cu-filters button[aria-pressed="true"] .cu-sw-phone { outline: 2px solid #ffffff; outline-offset: 1px; }
.c-closeup .cu-filters button[aria-pressed="true"] .cu-sw-email { outline: 2px solid #ffffff; outline-offset: 1px; }
.c-closeup .cu-filters button[aria-pressed="true"] .cu-sw-inn { background: #ffffff; outline-color: #ffffff; }
.c-closeup .cu-scope-note { display: block; margin-top: 10px; color: var(--cu-ink-2); font-size: 18px; font-weight: 600; line-height: 1.45; }
.c-closeup .cu-scope-note::after { content: "Показаны все категории"; }
.c-closeup .filter-phone .cu-scope-note::after { content: "Показаны только телефоны"; }
.c-closeup .filter-email .cu-scope-note::after { content: "Показана только эл. почта"; }
.c-closeup .filter-inn .cu-scope-note::after { content: "Показан только ИНН"; }
.c-closeup .filter-phone .ent:not(.ent-phone),
.c-closeup .filter-email .ent:not(.ent-email),
.c-closeup .filter-inn .ent:not(.ent-inn) { opacity: 0.25; background: #ececec; color: var(--cu-ink); }
.c-closeup .filter-phone .cu-find:not([data-cat="phone"]),
.c-closeup .filter-email .cu-find:not([data-cat="email"]),
.c-closeup .filter-inn .cu-find:not([data-cat="inn"]) { display: none; }
.c-closeup .cu-find-list { list-style: none; margin: 10px 0 0; padding: 0; }
.c-closeup .cu-find { display: grid; grid-template-columns: 58px minmax(0, 1fr); gap: 14px; align-items: start; padding: 16px 0 17px; border-top: 3px solid var(--cu-ink); }
.c-closeup .cu-find-n { display: grid; place-items: center; width: 54px; height: 54px; font-family: var(--cu-mono); font-size: 20px; font-weight: 800; line-height: 1; }
.c-closeup .cu-find-n-phone { background: var(--cu-blue); color: #ffffff; }
.c-closeup .cu-find-n-email { background: var(--cu-orange); color: var(--cu-ink); }
.c-closeup .cu-find-n-inn { background: var(--cu-ink); color: #ffffff; }
.c-closeup .cu-find-body { min-width: 0; }
.c-closeup .cu-find-cat { display: block; color: var(--cu-ink); font-family: var(--cu-sans); font-size: 20px; font-weight: 800; line-height: 1.3; }
.c-closeup .cu-find-val { display: block; margin-top: 4px; color: var(--cu-ink); font-family: var(--cu-mono); font-size: clamp(19px, 1.6cqw, 22px); font-weight: 700; line-height: 1.4; overflow-wrap: anywhere; }
.c-closeup .cu-find-coords { display: block; margin-top: 5px; color: var(--cu-ink-2); font-family: var(--cu-mono); font-size: 18px; font-weight: 500; line-height: 1.45; overflow-wrap: anywhere; }
.c-closeup .cu-next { margin-top: 6px; padding: 18px 20px; border: 3px solid var(--cu-ink); background: var(--cu-blue-soft); }
.c-closeup .cu-next h3 { font-family: var(--cu-sans); font-size: 23px; font-weight: 800; line-height: 1.25; letter-spacing: -0.01em; }
.c-closeup .cu-next p { margin-top: 6px; color: var(--cu-ink); font-size: 19px; line-height: 1.5; }
.c-closeup .cu-rescan { width: 100%; min-height: 66px; margin-top: 16px; font-size: 23px; }
.c-closeup .cu-findings .cu-honest { margin-top: 12px; }

/* ===== Сессии ===== */
.c-closeup .cu-sessions { flex: 1 1 auto; width: 100%; max-width: 1360px; margin: 0 auto; padding: clamp(24px, 3.2cqw, 42px) clamp(14px, 3cqw, 40px) 46px; }
.c-closeup .cu-sec-head { display: flex; align-items: flex-end; justify-content: space-between; flex-wrap: wrap; gap: 16px 28px; }
.c-closeup .cu-sec-head > div:first-child { min-width: 0; flex: 1 1 480px; }
.c-closeup .cu-sec-head h1 { margin-top: 14px; font-family: var(--cu-sans); font-size: clamp(38px, 4.4cqw, 60px); font-weight: 800; line-height: 1.0; letter-spacing: -0.032em; }
.c-closeup .cu-sec-head .cu-lead { max-width: 44ch; margin-top: 14px; font-size: 21px; }
.c-closeup .cu-sess-toolbar { display: flex; align-items: center; flex-wrap: wrap; gap: 16px 24px; margin: 22px 0 16px; }
.c-closeup .cu-sess-count { display: inline-flex; align-items: center; gap: 12px; color: var(--cu-ink); font-family: var(--cu-sans); font-size: 21px; font-weight: 700; line-height: 1.3; }
.c-closeup .cu-sess-count b { display: inline-grid; place-items: center; min-width: 78px; height: 78px; padding: 0 12px; background: var(--cu-orange); color: var(--cu-ink); font-family: var(--cu-mono); font-size: 42px; font-weight: 800; line-height: 1; border: 4px solid var(--cu-ink); }
.c-closeup .cu-sess-toolbar .cu-btn { min-height: 66px; font-size: 22px; }
.c-closeup .cu-sess-list { display: flex; flex-direction: column; gap: 16px; }
.c-closeup .cu-srow { display: grid; grid-template-columns: minmax(0, 1.02fr) minmax(0, 1.24fr) auto; gap: 16px 24px; align-items: center; padding: clamp(18px, 2.2cqw, 26px); border: 4px solid var(--cu-ink); background: #ffffff; box-shadow: 8px 8px 0 var(--cu-ink); }
.c-closeup .cu-srow.is-current { background: var(--cu-blue); border-color: var(--cu-blue); color: #ffffff; box-shadow: 8px 8px 0 var(--cu-ink); }
.c-closeup .cu-srow-main { display: flex; align-items: flex-start; gap: 14px; min-width: 0; }
.c-closeup .cu-srow-num { display: grid; place-items: center; flex: 0 0 auto; width: 54px; height: 54px; background: var(--cu-ink); color: #ffffff; font-family: var(--cu-mono); font-size: 21px; font-weight: 800; line-height: 1; }
.c-closeup .cu-srow.is-current .cu-srow-num { background: #ffffff; color: var(--cu-blue); }
.c-closeup .cu-srow-name { display: flex; align-items: center; flex-wrap: wrap; gap: 8px 12px; font-family: var(--cu-sans); font-size: clamp(24px, 2.2cqw, 31px); font-weight: 800; line-height: 1.12; letter-spacing: -0.022em; }
.c-closeup .cu-badge { display: inline-flex; align-items: center; min-height: 36px; padding: 4px 11px; background: var(--cu-orange); color: var(--cu-ink); font-family: var(--cu-sans); font-size: 17px; font-weight: 800; line-height: 1.2; letter-spacing: 0.02em; white-space: nowrap; text-transform: uppercase; }
.c-closeup .cu-srow-sub { display: block; margin-top: 8px; color: var(--cu-ink-2); font-family: var(--cu-mono); font-size: 18px; font-weight: 500; line-height: 1.45; overflow-wrap: anywhere; }
.c-closeup .cu-srow.is-current .cu-srow-sub { color: #ffffff; }
.c-closeup .cu-srow-meta { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px 24px; margin: 0; min-width: 0; }
.c-closeup .cu-srow-meta > div { min-width: 0; }
.c-closeup .cu-srow-meta dt { color: var(--cu-muted); font-family: var(--cu-sans); font-size: 17px; font-weight: 700; line-height: 1.35; }
.c-closeup .cu-srow.is-current .cu-srow-meta dt { color: #ffffff; }
.c-closeup .cu-srow-meta dd { margin: 3px 0 0; color: var(--cu-ink); font-family: var(--cu-sans); font-size: 20px; font-weight: 700; line-height: 1.38; overflow-wrap: anywhere; }
.c-closeup .cu-srow.is-current .cu-srow-meta dd { color: #ffffff; }
.c-closeup .cu-srow-meta dd .cu-ip { display: inline-block; margin-top: 4px; padding: 2px 8px; background: var(--cu-ink); color: #ffffff; font-family: var(--cu-mono); font-size: 18px; font-weight: 600; line-height: 1.4; }
.c-closeup .cu-srow.is-current .cu-srow-meta dd .cu-ip { background: #ffffff; color: var(--cu-ink); }
.c-closeup .cu-srow-act { display: flex; flex-direction: column; align-items: stretch; gap: 10px; min-width: 0; }
.c-closeup .cu-revoke { width: 100%; min-height: 62px; padding: 10px 20px; font-size: 20px; }
.c-closeup .cu-srow.is-current .cu-srow-act { justify-content: center; }
.c-closeup .cu-srow-you { max-width: 21ch; color: #ffffff; font-size: 19px; font-weight: 700; line-height: 1.4; }
.c-closeup .cu-srow.is-revoked { opacity: 0.38; box-shadow: none; }
.c-closeup .cu-srow.is-revoked .cu-srow-name { text-decoration: line-through; text-decoration-thickness: 3px; }
.c-closeup .cu-srow.is-revoked .cu-revoke { pointer-events: none; }
.c-closeup .cu-sess-note { display: flex; align-items: flex-start; gap: 12px; margin-top: 24px; padding: 18px 20px; border: 4px solid var(--cu-ink); background: var(--cu-orange-soft); color: var(--cu-ink); font-size: 20px; font-weight: 500; line-height: 1.5; }
.c-closeup .cu-sess-note b { font-weight: 800; }

/* ===== API ===== */
.c-closeup .cu-api { flex: 1 1 auto; width: 100%; max-width: 1280px; margin: 0 auto; padding: clamp(24px, 3.2cqw, 42px) clamp(14px, 3cqw, 40px) 46px; }
.c-closeup .cu-api-head { margin-bottom: 18px; }
.c-closeup .cu-api-head h1 { margin-top: 14px; font-family: var(--cu-sans); font-size: clamp(38px, 4.4cqw, 60px); font-weight: 800; line-height: 1.0; letter-spacing: -0.032em; }
.c-closeup .cu-api-head .cu-lead { max-width: 46ch; margin-top: 14px; font-size: 21px; }
.c-closeup .cu-api .cu-filters { margin-top: 0; margin-bottom: 20px; }
.c-closeup .cu-api .cu-filters button { min-height: 58px; padding: 8px 18px; font-size: 20px; }
.c-closeup .cu-api-groups { display: flex; flex-direction: column; gap: 18px; }
.c-closeup .cu-group { border: 4px solid var(--cu-ink); background: #ffffff; }
.c-closeup .cu-group > summary { display: flex; align-items: center; gap: 14px; min-height: 86px; padding: 12px 16px; background: var(--cu-ink); color: #ffffff; cursor: pointer; list-style: none; transition: background-color 0.14s ease; }
.c-closeup .cu-group > summary::-webkit-details-marker { display: none; }
.c-closeup .cu-group > summary:hover { background: #262626; }
.c-closeup .cu-group[open] > summary { background: var(--cu-blue); color: #ffffff; }
.c-closeup .cu-group-letter { display: grid; place-items: center; flex: 0 0 auto; width: 56px; height: 56px; background: var(--cu-orange); color: var(--cu-ink); font-family: var(--cu-mono); font-size: 25px; font-weight: 800; line-height: 1; }
.c-closeup .cu-group-name { flex: 1 1 auto; min-width: 0; font-family: var(--cu-sans); font-size: clamp(24px, 2.5cqw, 34px); font-weight: 800; line-height: 1.12; letter-spacing: -0.02em; }
.c-closeup .cu-group-count { flex: 0 0 auto; font-family: var(--cu-sans); font-size: 19px; font-weight: 600; line-height: 1.3; color: inherit; white-space: nowrap; }
.c-closeup .cu-group-chev { display: grid; place-items: center; flex: 0 0 auto; width: 48px; height: 48px; border: 3px solid currentColor; color: inherit; transition: transform 0.2s ease; }
.c-closeup .cu-group-chev svg { width: 26px; height: 26px; }
.c-closeup .cu-group[open] .cu-group-chev { transform: rotate(180deg); }
.c-closeup .cu-group-body { padding: 2px clamp(14px, 2.4cqw, 28px) 18px; }
.c-closeup .cu-group-note { padding: 16px 0 4px; color: var(--cu-ink-2); font-size: 20px; font-weight: 500; line-height: 1.5; max-width: 84ch; }
.c-closeup .cu-route { padding: 20px 0 22px; border-top: 3px solid var(--cu-ink); margin-top: 12px; }
.c-closeup .cu-route-top { display: flex; align-items: center; flex-wrap: wrap; gap: 10px 12px; }
.c-closeup .cu-mth { display: inline-flex; align-items: center; justify-content: center; flex: 0 0 auto; min-width: 104px; height: 48px; padding: 0 12px; border: 3px solid var(--cu-ink); border-radius: 0; font-family: var(--cu-mono); font-size: 19px; font-weight: 800; letter-spacing: 0.04em; line-height: 1; }
.c-closeup .cu-mth-get { background: var(--cu-blue); border-color: var(--cu-blue); color: #ffffff; }
.c-closeup .cu-mth-post { background: var(--cu-ink); border-color: var(--cu-ink); color: #ffffff; }
.c-closeup .cu-mth-delete { background: var(--cu-orange); border-color: var(--cu-ink); color: var(--cu-ink); }
.c-closeup .cu-mth-html { background: #ffffff; color: var(--cu-ink); }
.c-closeup .cu-mth-cqrs { background: var(--cu-ink); border-color: var(--cu-ink); color: var(--cu-orange); }
.c-closeup .cu-path { color: var(--cu-ink); font-family: var(--cu-mono); font-size: clamp(19px, 1.75cqw, 24px); font-weight: 700; line-height: 1.4; overflow-wrap: anywhere; word-break: break-word; }
.c-closeup .cu-copy { display: inline-flex; align-items: center; gap: 9px; min-height: 54px; padding: 8px 15px; border: 3px solid var(--cu-ink); border-radius: 0; background: #ffffff; color: var(--cu-ink); font-family: var(--cu-sans); font-size: 19px; font-weight: 700; line-height: 1.2; text-align: left; transition: background-color 0.14s ease, color 0.14s ease; }
.c-closeup .cu-copy:hover { background: var(--cu-ink); color: #ffffff; }
.c-closeup .cu-copy svg { width: 21px; height: 21px; flex: 0 0 auto; }
.c-closeup .cu-route-title { display: flex; align-items: center; flex-wrap: wrap; gap: 8px 12px; margin-top: 14px; color: var(--cu-ink); font-family: var(--cu-sans); font-size: clamp(24px, 2.2cqw, 31px); font-weight: 800; line-height: 1.18; letter-spacing: -0.018em; }
.c-closeup .cu-tag { display: inline-flex; align-items: center; min-height: 38px; padding: 4px 11px; border: 2px solid var(--cu-ink); background: var(--cu-orange); color: var(--cu-ink); font-family: var(--cu-sans); font-size: 17px; font-weight: 700; line-height: 1.3; letter-spacing: 0; }
.c-closeup .cu-tag-cqrs { background: var(--cu-ink); color: #ffffff; }
.c-closeup .cu-route-note { margin-top: 8px; max-width: 84ch; color: var(--cu-ink-2); font-size: 20px; line-height: 1.52; }
.c-closeup .cu-route-facts { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); margin: 14px 0 0; border: 3px solid var(--cu-ink); }
.c-closeup .cu-route-facts > div { min-width: 0; padding: 12px 15px; border-left: 3px solid var(--cu-ink); border-top: 3px solid var(--cu-ink); }
.c-closeup .cu-route-facts > div:nth-child(odd) { border-left: 0; }
.c-closeup .cu-route-facts > div:nth-child(1), .c-closeup .cu-route-facts > div:nth-child(2) { border-top: 0; }
.c-closeup .cu-route-facts dt { color: var(--cu-ink-2); font-family: var(--cu-sans); font-size: 17px; font-weight: 700; line-height: 1.35; }
.c-closeup .cu-route-facts dd { margin: 4px 0 0; color: var(--cu-ink); font-family: var(--cu-sans); font-size: 20px; font-weight: 600; line-height: 1.45; overflow-wrap: anywhere; }
.c-closeup .cu-route-facts dd.cu-codeval { font-family: var(--cu-mono); font-size: 18px; font-weight: 600; }
.c-closeup .cu-api-foot { margin-top: 22px; padding: 18px 20px; border: 4px solid var(--cu-ink); background: var(--cu-blue-soft); color: var(--cu-ink); font-size: 20px; font-weight: 500; line-height: 1.5; }

@keyframes cu-spin { to { transform: rotate(360deg); } }
@keyframes cu-blink { 0%, 100% { opacity: 1; } 50% { opacity: 0.3; } }
@keyframes cu-sweep { from { top: 0; } to { top: calc(100% - 6px); } }

@container (max-width: 1060px) {
  .c-closeup .cu-hero { grid-template-columns: minmax(0, 1fr); gap: 30px; }
  .c-closeup .cu-hero .cu-lead { max-width: 46ch; }
  .c-closeup .cu-login-panel { max-width: 680px; }
  .c-closeup .cu-work-grid { grid-template-columns: minmax(0, 1fr); }
  .c-closeup .cu-findings { max-width: 860px; }
  .c-closeup .cu-srow { grid-template-columns: minmax(0, 1fr); gap: 16px; align-items: start; }
  .c-closeup .cu-srow-act { flex-direction: row; flex-wrap: wrap; align-items: center; }
  .c-closeup .cu-revoke { width: auto; min-width: 260px; }
  .c-closeup .cu-srow-you { max-width: none; }
  .c-closeup .cu-group-count { display: none; }
}
@container (max-width: 860px) {
  .c-closeup .cu-top { padding: 10px 14px; gap: 8px 10px; min-height: 0; }
  .c-closeup .cu-brand { order: 1; }
  .c-closeup .cu-brandsub { display: none; }
  .c-closeup .cu-topright { order: 2; margin-left: auto; }
  .c-closeup .cu-user-t { display: none; }
  .c-closeup .cu-user { padding: 5px; min-height: 60px; }
  .c-closeup .cu-nav { order: 3; width: 100%; margin-left: 0; gap: 3px; display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); }
  .c-closeup .cu-navbtn { min-height: 56px; padding: 6px 2px; font-size: 18px; }
  .c-closeup .cu-point-list { grid-template-columns: minmax(0, 1fr); gap: 0; }
  .c-closeup .cu-point { padding: 18px 0 20px; }
}
@container (max-width: 620px) {
  .c-closeup .cu-brandmark { width: 44px; height: 44px; }
  .c-closeup .cu-brandmark svg { width: 27px; height: 27px; }
  .c-closeup .cu-brandname { font-size: 22px; }
  .c-closeup .cu-navbtn { font-size: 17px; min-height: 56px; }
  .c-closeup .cu-land { padding: 24px 14px 8px; }
  .c-closeup .cu-hero { gap: 26px; padding-bottom: 30px; }
  .c-closeup .cu-hero h1 { font-size: clamp(40px, 11.4cqw, 52px); }
  .c-closeup .cu-hero-actions .cu-btn { flex: 1 1 100%; min-height: 66px; font-size: 22px; padding: 12px 18px; }
  .c-closeup .cu-login-panel { padding: 20px 16px; box-shadow: 6px 6px 0 var(--cu-ink); border-width: 4px; }
  .c-closeup .cu-login-panel .cu-reveal { min-width: 100px; font-size: 17px; padding: 0 10px; }
  .c-closeup .cu-points h2 { font-size: 31px; }
  .c-closeup .cu-point { grid-template-columns: 62px minmax(0, 1fr); gap: 12px; }
  .c-closeup .cu-point-n { width: 56px; height: 56px; font-size: 22px; }
  .c-closeup .cu-point p { font-size: 19px; }
  .c-closeup .cu-foot { padding: 14px; font-size: 17px; }
  .c-closeup .cu-login { padding: 24px 14px 38px; }
  .c-closeup .cu-login h1 { font-size: clamp(40px, 11.2cqw, 52px); }
  .c-closeup .cu-login-card { padding: 18px 14px; box-shadow: 6px 6px 0 var(--cu-ink); }
  .c-closeup .cu-form input { height: 62px; font-size: 21px; padding: 0 12px; }
  .c-closeup .cu-reveal { min-height: 62px; min-width: 102px; padding: 0 10px; font-size: 18px; }
  .c-closeup .cu-wide { min-height: 66px; font-size: 22px; }
  .c-closeup .cu-bluefield { padding: 15px 14px; }
  .c-closeup .cu-work { padding: 22px 12px 32px; }
  .c-closeup .cu-work-head h1 { font-size: 38px; }
  .c-closeup .cu-callout { font-size: 18px; padding: 8px 12px; }
  .c-closeup .cu-doc-head { padding: 16px 12px 12px; }
  .c-closeup .cu-doc-sub { margin: 0 12px; font-size: 18px; padding-bottom: 12px; }
  .c-closeup .cu-doc-text { padding: 4px 12px 12px; }
  .c-closeup .cu-doc-line { grid-template-columns: 34px minmax(0, 1fr); gap: 7px; padding: 12px 0; }
  .c-closeup .cu-lineno { font-size: 18px; padding-top: 7px; }
  .c-closeup .cu-linetext { font-size: 21px; line-height: 1.62; }
  .c-closeup .cu-doc-foot { padding: 12px 12px 13px; font-size: 17px; }
  .c-closeup .cu-scan-progress { top: 62px; right: 8px; font-size: 17px; }
  .c-closeup .cu-findings-title { font-size: 34px; }
  .c-closeup .cu-filters button { min-height: 54px; padding: 8px 13px; font-size: 18px; }
  .c-closeup .cu-find { grid-template-columns: 54px minmax(0, 1fr); gap: 12px; }
  .c-closeup .cu-find-coords { font-size: 17px; }
  .c-closeup .cu-next { padding: 16px 14px; }
  .c-closeup .cu-sessions { padding: 22px 12px 34px; }
  .c-closeup .cu-sec-head h1 { font-size: 38px; }
  .c-closeup .cu-sec-head .cu-lead { font-size: 20px; }
  .c-closeup .cu-sess-toolbar { align-items: flex-start; flex-direction: column; }
  .c-closeup .cu-sess-toolbar .cu-btn { width: 100%; font-size: 21px; }
  .c-closeup .cu-srow { padding: 16px 14px; gap: 16px; box-shadow: 6px 6px 0 var(--cu-ink); }
  .c-closeup .cu-srow-main { gap: 12px; }
  .c-closeup .cu-srow-num { width: 46px; height: 46px; font-size: 19px; }
  .c-closeup .cu-srow-meta { grid-template-columns: minmax(0, 1fr); gap: 12px; }
  .c-closeup .cu-revoke { width: 100%; min-width: 0; min-height: 62px; }
  .c-closeup .cu-sess-note { padding: 15px 14px; font-size: 19px; }
  .c-closeup .cu-api { padding: 22px 12px 34px; }
  .c-closeup .cu-api-head h1 { font-size: 38px; }
  .c-closeup .cu-api .cu-filters button { min-height: 54px; padding: 8px 13px; font-size: 18px; }
  .c-closeup .cu-group > summary { padding: 10px 10px; gap: 10px; min-height: 78px; }
  .c-closeup .cu-group-letter { width: 46px; height: 46px; font-size: 21px; }
  .c-closeup .cu-group-name { font-size: 23px; }
  .c-closeup .cu-group-chev { width: 42px; height: 42px; }
  .c-closeup .cu-group-body { padding: 2px 12px 14px; }
  .c-closeup .cu-group-note { font-size: 19px; padding-top: 14px; }
  .c-closeup .cu-route { padding: 18px 0 20px; }
  .c-closeup .cu-mth { min-width: 94px; height: 46px; font-size: 18px; }
  .c-closeup .cu-path { font-size: 19px; }
  .c-closeup .cu-copy { min-height: 54px; padding: 8px 12px; font-size: 18px; }
  .c-closeup .cu-route-title { font-size: 24px; }
  .c-closeup .cu-route-note { font-size: 19px; }
  .c-closeup .cu-route-facts { grid-template-columns: minmax(0, 1fr); }
  .c-closeup .cu-route-facts > div { border-left: 0; border-top: 3px solid var(--cu-ink); padding: 11px 12px; }
  .c-closeup .cu-route-facts > div:nth-child(1), .c-closeup .cu-route-facts > div:nth-child(2) { border-top: 3px solid var(--cu-ink); }
  .c-closeup .cu-route-facts > div:nth-child(1) { border-top: 0; }
  .c-closeup .cu-route-facts dd { font-size: 19px; }
  .c-closeup .cu-route-facts dd.cu-codeval { font-size: 17px; }
  .c-closeup .cu-api-foot { padding: 15px 14px; font-size: 19px; }
}
@media (prefers-reduced-motion: reduce) {
  .c-closeup .cu-btn,
  .c-closeup .cu-navbtn,
  .c-closeup .cu-group-chev,
  .c-closeup .cu-scan-progress i,
  .c-closeup .ent { animation: none !important; transition: none !important; }
  .c-closeup .cu-work-grid.is-scanning .cu-scanbar { animation: none !important; opacity: 1; top: 50%; }
}
`;

  function cuIco(name) {
    var icons = {
      mark: '<path d="M4 10V4h6M14 4h6v6M20 14v6h-6M10 20H4v-6"/><rect x="9.5" y="9.5" width="5" height="5" fill="currentColor" stroke="none"/>',
      arrow: '<path d="M4 12h15M13 5.5 19.5 12 13 18.5"/>',
      refresh: '<path d="M20 11.5a8 8 0 1 0-2.4 6.3"/><path d="M20 5v6.5h-6.5"/>',
      copy: '<rect x="9" y="9" width="11" height="11" rx="0"/><path d="M5.5 15H5a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1h9a1 1 0 0 1 1 1v.5"/>',
      chevron: '<path d="M5.5 9l6.5 6.5L18.5 9"/>'
    };

    return '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="square" stroke-linejoin="miter" aria-hidden="true" focusable="false">' + (icons[name] || '') + '</svg>';
  }

  function cuHeader(ctx, scenario) {
    var items = [
      ['overview', 'Обзор'],
      ['scan', 'Проверка'],
      ['sessions', 'Сессии'],
      ['api', 'API']
    ];
    var active = ['overview', 'scan', 'sessions', 'api'].indexOf(scenario) >= 0 ? scenario : '';
    var nav = items.map(function (item) {
      var current = active === item[0] ? ' aria-current="page"' : '';

      return '<button type="button" class="cu-navbtn" data-go="' + item[0] + '"' + current + '>' + item[1] + '</button>';
    }).join('');
    var right = '';

    if (scenario === 'login') {
      right = '<span class="cu-guest">гость · демо-вход</span>';
    } else if (scenario === 'overview') {
      right = '<button type="button" class="cu-enter" data-go="login">Войти' + cuIco('arrow') + '</button>';
    } else {
      right = '<button type="button" class="cu-user" data-go="login" aria-label="Демо-профиль: ' + ctx.esc(ctx.user.name) + '. Открыть экран входа"><span class="cu-avatar" aria-hidden="true">' + ctx.esc(ctx.user.initials) + '</span><span class="cu-user-t"><b>' + ctx.esc(ctx.user.name) + '</b><span>' + ctx.esc(ctx.user.roleLabel) + ' · демо</span></span></button>';
    }

    return '<header class="cu-top">' +
      '<button type="button" class="cu-brand" data-go="overview" aria-label="Анонимайзер — обзор"><span class="cu-brandmark" aria-hidden="true">' + cuIco('mark') + '</span><span class="cu-brandname">Анонимайзер</span><span class="cu-brandsub">Крупный план</span></button>' +
      '<nav class="cu-nav" aria-label="Разделы">' + nav + '</nav>' +
      '<div class="cu-topright">' + right + '</div>' +
      '</header>';
  }

  function cuFoot(text) {
    return '<footer class="cu-foot"><span>Анонимайзер · Крупный план · WebUI</span><span>' + text + '</span></footer>';
  }

  function cuLoginFormFinal(ctx) {
    return '<form class="cu-form" data-demo="login" novalidate>' +
      '<label class="cu-field"><span class="cu-label">Рабочая почта</span><input name="email" type="email" value="' + ctx.esc(ctx.demo.email) + '" autocomplete="username" inputmode="email" spellcheck="false" placeholder="name@company.ru"></label>' +
      '<div class="cu-passrow">' +
      '<label class="cu-field"><span class="cu-label">Пароль</span><input name="password" type="password" value="' + ctx.esc(ctx.demo.password) + '" autocomplete="current-password" spellcheck="false"></label>' +
      '<button type="button" class="cu-reveal" data-action="toggle-password" data-toggle-password aria-pressed="false"><span class="cu-on">Показать</span><span class="cu-off">Скрыть</span></button>' +
      '</div>' +
      '<button type="submit" class="cu-btn cu-btn-orange cu-wide cu-submit">Войти</button>' +
      '<div class="cu-feedback" data-demo="login-feedback" role="status" aria-live="polite"></div>' +
      '</form>';
  }

  function renderCloseupOverview(ctx) {
    var points = [
      ['01', 'Находит', 'Анонимайзер читает документ и находит телефоны, почту и ИНН. Каждая находка получает точную позицию в тексте.'],
      ['02', 'Проверяет человек', 'Вы видите находки в документе и решаете, что скрыть. Автоматика не принимает решение вместо вас.'],
      ['03', 'Заменяет обратимо', 'Каждая сущность получает один постоянный маркер. После ответа ИИ оригиналы возвращаются на место.'],
      ['04', 'Остаётся у вас', 'Документы обрабатываются на вашем сервере. Никаких внешних отправок по умолчанию.']
    ].map(function (item) {
      return '<li class="cu-point"><span class="cu-point-n" aria-hidden="true">' + item[0] + '</span><div><h3>' + item[1] + '</h3><p>' + item[2] + '</p></div></li>';
    }).join('');

    return '<div class="cu-root cu-public">' +
      cuHeader(ctx, 'overview') +
      '<main class="cu-land">' +
      '<section class="cu-hero" aria-label="Обзор продукта и вход">' +
      '<div class="cu-hero-copy">' +
      '<p class="cu-kicker is-orange">Анонимайзер · self-hosted</p>' +
      '<h1>Отдайте ИИ документ — <span class="cu-hl">без личных данных.</span></h1>' +
      '<p class="cu-lead">Находит телефоны, почту и ИНН, заменяет их обратимыми маркерами и возвращает оригиналы после ответа ИИ. Всё — на вашем сервере.</p>' +
      '<div class="cu-hero-actions">' +
      '<button type="button" class="cu-btn cu-btn-orange" data-go="scan">Проверить документ' + cuIco('arrow') + '</button>' +
      '</div>' +
      '<p class="cu-hero-note">Вход — в синей панели справа. Демо-доступ уже в полях: запрос никуда не отправляется.</p>' +
      '</div>' +
      '<section class="cu-login-panel" aria-label="Вход в систему">' +
      '<h2>Вход в систему</h2>' +
      '<p class="cu-panel-sub">Демо-доступ уже подставлен. Нажмите «Войти», чтобы увидеть состояние формы.</p>' +
      cuLoginFormFinal(ctx) +
      '<p class="cu-panel-note">Поля содержат синтетическую почту и пароль. После входа сервер поставил бы защищённую cookie сессии.</p>' +
      '</section>' +
      '</section>' +
      '<section class="cu-points" aria-label="Что происходит с документом">' +
      '<h2>Что происходит с документом</h2>' +
      '<ol class="cu-point-list">' + points + '</ol>' +
      '</section>' +
      '</main>' +
      cuFoot('демо-данные синтетические · ранняя разработка · прототип интерфейса') +
      '</div>';
  }

  function renderCloseupLogin(ctx) {
    return '<div class="cu-root">' +
      cuHeader(ctx, 'login') +
      '<main class="cu-login">' +
      '<p class="cu-kicker">Вход · рабочее место</p>' +
      '<h1>Вход в систему</h1>' +
      '<p class="cu-lead">Войдите, чтобы проверить документ, посмотреть свои сессии и открыть справочник API.</p>' +
      '<div class="cu-login-card">' + cuLoginFormFinal(ctx) + '</div>' +
      '<div class="cu-bluefield"><b>Демо-доступ уже в полях</b><p>Почта и пароль синтетические. Форма ничего не отправляет; кнопка «Показать» лишь раскрывает пароль на экране.</p></div>' +
      '<button type="button" class="cu-btn cu-btn-ghost cu-login-back" data-go="overview">← На главную</button>' +
      '</main>' +
      cuFoot('демо-данные синтетические · ранняя разработка') +
      '</div>';
  }

  function renderCloseupScan(ctx) {
    var s = ctx.sample;
    var c = demoCounts(ctx);
    var rows = lineRows(ctx);
    var fl = findingLines(ctx);
    var docLines = rows.map(function (row) {
      return '<div class="cu-doc-line"><span class="cu-lineno" aria-hidden="true">' + row.number + '</span><p class="cu-linetext">' + row.html + '</p></div>';
    }).join('');
    var items = fl.map(function (entry, index) {
      var f = entry.finding;

      return '<li class="cu-find" data-cat="' + f.cat + '" data-finding-row>' +
        '<span class="cu-find-n cu-find-n-' + f.cat + '" aria-hidden="true">' + pad2(index + 1) + '</span>' +
        '<div class="cu-find-body">' +
        '<span class="cu-find-cat">' + ctx.esc(f.label) + '</span>' +
        '<code class="cu-find-val">' + ctx.esc(f.value) + '</code>' +
        '<span class="cu-find-coords">start ' + f.start + ' · length ' + f.length + ' · enum ' + f.enumValue + ' · строка ' + entry.lineNumber + '</span>' +
        '</div>' +
        '</li>';
    }).join('');
    var filters = '<div class="cu-filters" role="group" aria-label="Фильтр находок по категориям">' +
      '<button type="button" data-scan-filter="all" aria-pressed="true">Все <span>' + c.total + '</span></button>' +
      '<button type="button" data-scan-filter="phone" aria-pressed="false"><i class="cu-sw cu-sw-phone" aria-hidden="true"></i>Телефоны <span>' + c.phone + '</span></button>' +
      '<button type="button" data-scan-filter="email" aria-pressed="false"><i class="cu-sw cu-sw-email" aria-hidden="true"></i>Почта <span>' + c.email + '</span></button>' +
      '<button type="button" data-scan-filter="inn" aria-pressed="false"><i class="cu-sw cu-sw-inn" aria-hidden="true"></i>ИНН <span>' + c.inn + '</span></button>' +
      '</div>';

    return '<div class="cu-root">' +
      cuHeader(ctx, 'scan') +
      '<main class="cu-work">' +
      '<header class="cu-work-head">' +
      '<div><p class="cu-kicker">Проверка текста · ScanText</p><h1>Проверка текста</h1></div>' +
      '<p class="cu-callout">ScanText · CQRS-конвейер · HTTP-маршрута пока нет</p>' +
      '</header>' +
      '<div class="cu-work-grid" data-scan-root>' +
      '<section class="cu-doc" aria-label="Текст документа">' +
      '<div class="cu-scanbar" aria-hidden="true"></div>' +
      '<div class="cu-scan-progress" aria-hidden="true"><i></i>Проверяем текст…</div>' +
      '<div class="cu-doc-head"><h2>' + ctx.esc(s.title) + '</h2><span class="cu-count-plate"><b>' + c.total + '</b> находок</span></div>' +
      '<p class="cu-doc-sub">' + ctx.esc(s.subtitle) + '</p>' +
      '<div class="cu-doc-text">' + docLines + '</div>' +
      '<div class="cu-doc-foot"><span>start · length — смещения в UTF-16</span><span>Синтетический документ</span></div>' +
      '</section>' +
      '<aside class="cu-findings" aria-label="Находки и действия">' +
      '<h2 class="cu-findings-title">Находки <span class="cu-count-plate">' + pad2(c.total) + '</span></h2>' +
      filters +
      '<span class="cu-scope-note"></span>' +
      '<ol class="cu-find-list">' + items + '</ol>' +
      '<div class="cu-next"><h3>Что дальше</h3><p>Проверьте находки и решите, что скрыть. Затем каждая сущность получает один обратимый маркер, а после ответа ИИ оригиналы возвращаются на место.</p></div>' +
      '<button type="button" class="cu-btn cu-btn-orange cu-rescan" data-action="scan"><span class="cu-rescan-ico" aria-hidden="true">' + cuIco('refresh') + '</span>Проверить ещё раз</button>' +
      '<p class="cu-honest">ScanText — CQRS-сценарий: HTTP-маршрута пока нет, экран показывает работу конвейера, а не вызов API.</p>' +
      '</aside>' +
      '</div>' +
      '</main>' +
      cuFoot('ScanText · CQRS-конвейер · демо-данные синтетические') +
      '</div>';
  }

  function renderCloseupSessions(ctx) {
    var others = sessionCount(ctx);
    var rows = ctx.sessions.map(function (session, index) {
      var isCurrent = !!session.current;
      var rowAttr = isCurrent ? '' : ' data-session-row';
      var badge = isCurrent ? '<span class="cu-badge">это вы сейчас</span>' : '';
      var action = isCurrent
        ? '<p class="cu-srow-you">Текущая сессия. Закроется, когда вы выйдете из аккаунта.</p>'
        : '<button type="button" class="cu-btn cu-btn-ghost cu-revoke" data-action="revoke-session" aria-label="Завершить сессию: ' + ctx.esc(session.device) + ', ' + ctx.esc(session.place) + '">Завершить сессию</button>';

      return '<article class="cu-srow' + (isCurrent ? ' is-current' : '') + '"' + rowAttr + '>' +
        '<div class="cu-srow-main"><span class="cu-srow-num" aria-hidden="true">' + pad2(index + 1) + '</span><div><div class="cu-srow-name">' + ctx.esc(session.device) + badge + '</div><span class="cu-srow-sub">ID ' + ctx.esc(String(session.id).slice(0, 8)) + ' · ' + ctx.esc(session.browser) + ' · ' + ctx.esc(session.system) + '</span></div></div>' +
        '<dl class="cu-srow-meta">' +
        '<div><dt>Точка входа</dt><dd>' + ctx.esc(session.place) + '<br><span class="cu-ip">' + ctx.esc(session.ip) + '</span></dd></div>' +
        '<div><dt>Вход</dt><dd>' + ctx.esc(session.createdLabel) + '</dd></div>' +
        '<div><dt>Активность</dt><dd>' + ctx.esc(session.activityLabel) + '</dd></div>' +
        '<div><dt>Истекает</dt><dd>' + ctx.esc(session.expiresLabel) + '</dd></div>' +
        '</dl>' +
        '<div class="cu-srow-act">' + action + '</div>' +
        '</article>';
    }).join('');

    return '<div class="cu-root">' +
      cuHeader(ctx, 'sessions') +
      '<main class="cu-sessions" data-sessions-root>' +
      '<header class="cu-sec-head"><div><p class="cu-kicker">Сессии · устройства</p><h1>Где открыт аккаунт</h1><p class="cu-lead">Текущая сессия отмечена синим. Остальные можно завершить — по одной или все сразу.</p></div></header>' +
      '<div class="cu-sess-toolbar"><span class="cu-sess-count">Других активных сессий: <b data-session-count>' + others + '</b></span><button type="button" class="cu-btn cu-btn-orange" data-action="revoke-others">Завершить остальные</button></div>' +
      '<p class="cu-feedback" data-demo="sessions-feedback" role="status" aria-live="polite"></p>' +
      '<section class="cu-sess-list" aria-label="Активные сессии и устройства">' + rows + '</section>' +
      '<p class="cu-sess-note"><span><b>Если устройство вам незнакомо</b>, завершите его сессию и смените пароль: смена пароля отзывает все активные сессии. Сейчас открыто ' + ctx.sessions.length + ' ' + plural(ctx.sessions.length, 'сессия', 'сессии', 'сессий') + '.</span></p>' +
      '</main>' +
      cuFoot('сессии · синтетические данные · демо') +
      '</div>';
  }

  function cuRoute(ctx, route) {
    var method = methodKey(route.method);
    var isCqrs = route.method === 'CQRS';
    var tag = route.tag ? '<span class="cu-tag' + (isCqrs || route.group === 'pipeline' ? ' cu-tag-cqrs' : '') + '">' + ctx.esc(route.tag) + '</span>' : '';

    return '<article class="cu-route" data-route="' + ctx.esc(route.id) + '">' +
      '<div class="cu-route-top">' +
      '<span class="cu-mth cu-mth-' + method + '">' + ctx.esc(route.method) + '</span>' +
      '<code class="cu-path">' + ctx.esc(route.path) + '</code>' +
      '<button type="button" class="cu-copy" data-action="copy" data-copy="' + ctx.esc(route.path) + '" aria-label="Копировать ' + (isCqrs ? 'имя сценария ' : 'путь ') + ctx.esc(route.path) + '">Копировать</button>' +
      '</div>' +
      '<h3 class="cu-route-title">' + ctx.esc(route.title) + tag + '</h3>' +
      '<p class="cu-route-note">' + ctx.esc(route.note) + '</p>' +
      '<dl class="cu-route-facts">' +
      '<div><dt>Доступ</dt><dd>' + ctx.esc(route.access) + '</dd></div>' +
      '<div><dt>CSRF</dt><dd>' + ctx.esc(route.csrf) + '</dd></div>' +
      '<div><dt>Успешный ответ</dt><dd class="cu-codeval">' + ctx.esc(route.success) + '</dd></div>' +
      '<div><dt>Ошибки</dt><dd' + (route.errors !== '—' ? ' class="cu-codeval"' : '') + '>' + ctx.esc(route.errors) + '</dd></div>' +
      '</dl>' +
      '</article>';
  }

  function renderCloseupApi(ctx) {
    var api = ctx.api;
    var letters = 'ABCDEFGHIJ';
    var httpCount = api.groups.reduce(function (sum, group) {
      return sum + (group.id === 'pipeline' ? 0 : group.routes.length);
    }, 0);
    var filters = '<div class="cu-filters" role="group" aria-label="Фильтр групп маршрутов">' +
      '<button type="button" data-api-filter="all" aria-pressed="true">Все</button>' +
      api.groups.map(function (group) {
        return '<button type="button" data-api-filter="' + ctx.esc(group.id) + '" aria-pressed="false">' + apiShortLabel(group.id) + ' <span>' + group.routes.length + '</span></button>';
      }).join('') +
      '</div>';
    var groups = api.groups.map(function (group, index) {
      var count = group.routes.length;
      var isPipeline = group.id === 'pipeline';
      var unit = isPipeline ? plural(count, 'сценарий', 'сценария', 'сценариев') : routeUnit(count);

      return '<details class="cu-group" data-api-group="' + ctx.esc(group.id) + '"' + (index === 0 ? ' open' : '') + '>' +
        '<summary><span class="cu-group-letter" aria-hidden="true">' + letters[index] + '</span><span class="cu-group-name">' + ctx.esc(group.label) + '</span><span class="cu-group-count">' + count + ' ' + unit + '</span><span class="cu-group-chev" aria-hidden="true">' + cuIco('chevron') + '</span></summary>' +
        '<div class="cu-group-body"><p class="cu-group-note">' + ctx.esc(group.note) + '</p>' +
        group.routes.map(function (route) { return cuRoute(ctx, route); }).join('') +
        '</div>' +
        '</details>';
    }).join('');

    return '<div class="cu-root">' +
      cuHeader(ctx, 'api') +
      '<main class="cu-api">' +
      '<header class="cu-api-head"><p class="cu-kicker">API · HTTP и CQRS</p><h1>Справочник API</h1><p class="cu-lead">' + httpCount + ' HTTP-маршрута и один сценарий ScanText. Группы крупные и раскрываются нажатием на строку.</p></header>' +
      filters +
      '<div class="cu-api-groups">' + groups + '</div>' +
      '<p class="cu-api-foot">Почтовые действия доступны при включённой доставке почты и публичном HTTPS-адресе. OpenAPI — только в Development. ScanText — CQRS-сценарий, HTTP-маршрута пока нет.</p>' +
      '</main>' +
      cuFoot('справочник API · текущий контур · демо') +
      '</div>';
  }

  function renderCloseup(scenario, ctx) {
    if (scenario === 'login') {
      return renderCloseupLogin(ctx);
    }

    if (scenario === 'scan') {
      return renderCloseupScan(ctx);
    }

    if (scenario === 'sessions') {
      return renderCloseupSessions(ctx);
    }

    if (scenario === 'api') {
      return renderCloseupApi(ctx);
    }

    return renderCloseupOverview(ctx);
  }

  var CLOSEUP_CONCEPT = {
    id: 'closeup',
    group: 'uupm',
    number: 'U5',
    name: 'Крупный план',
    latin: 'CLOSE-UP',
    thesis: 'Интерфейс-лупа: гипертрофированная типографика, огромные области нажатия и контрастные плашки вместо мелких подписей.',
    approach: 'Белый и почти чёрный, сигнальный оранжевый и кобальтовый синий. Golos Text набран крупно и жирно, JetBrains Mono — для путей, координат и кодов; минимум декора, фокус виден всегда. Вход вынесен прямо на обзор, документ и находки читаются с расстояния, API раскрывается большими полосами.',
    palette: ['#FFFFFF', '#0B0B0B', '#FF5A00', '#1543C7'],
    fonts: 'Golos Text · JetBrains Mono',
    render: renderCloseup
  };

  window.AnonymizerPacks.push({
    group: 'uupm',
    skill: 'ui-ux-pro-max',
    label: 'Продуктовые системы · UI/UX Pro Max',
    css: [
      CSS_CONTROL,
      CSS_CLEANCOPY,
      CSS_ATLAS,
      CSS_CLEAR,
      CSS_CLOSEUP,
      ''
    ].join('\n'),
    concepts: [
      CONTROL_CONCEPT,
      CLEANCOPY_CONCEPT,
      ATLAS_CONCEPT,
      CLEAR_CONCEPT,
      CLOSEUP_CONCEPT
    ]
  });
})();
