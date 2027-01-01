/*
 * Оболочка витрины: навигация, сравнение, локальные демо-действия и API-карта.
 * Никакие данные никуда не отправляются; все обработчики работают в браузере.
 */
(function () {
  'use strict';

  var Kit = window.AnonymizerKit;

  if (!Kit) {
    throw new Error('Не загружен AnonymizerKit');
  }

  var GROUP_INFO = {
    taste: { label: 'Вкус и арт-дирекшн', short: 'Taste', skill: 'design-taste-frontend' },
    uupm: { label: 'Продукт и юзабилити', short: 'Pro Max', skill: 'ui-ux-pro-max' },
    impeccable: { label: 'Эксперимент и ремесло', short: 'Impeccable', skill: 'impeccable' }
  };
  var GROUP_ORDER = ['taste', 'uupm', 'impeccable'];
  var SCENARIOS = [
    { id: 'overview', label: 'Обзор', key: '1' },
    { id: 'login', label: 'Вход', key: '2' },
    { id: 'scan', label: 'ScanText', key: '3' },
    { id: 'sessions', label: 'Сессии', key: '4' },
    { id: 'api', label: 'API', key: '5' }
  ];
  var LOGO_THEMES = [
    { id: 'light', label: 'Светлый' },
    { id: 'dark', label: 'Тёмный' },
    { id: 'mono', label: 'Моно' }
  ];
  var SCENARIO_IDS = SCENARIOS.map(function (item) { return item.id; });
  var THEME_IDS = LOGO_THEMES.map(function (item) { return item.id; });
  var API_GROUP_IDS = Kit.api.groups.map(function (item) { return item.id; });

  var packs = Array.isArray(window.AnonymizerPacks) ? window.AnonymizerPacks.slice() : [];
  var packCss = [];
  var concepts = [];
  var sequence = 0;

  packs.forEach(function (pack) {
    if (!pack) {
      return;
    }

    if (pack.css) {
      packCss.push(pack.css);
    }

    var conceptList = Array.isArray(pack.concepts) ? pack.concepts : [];

    conceptList.forEach(function (concept) {
      if (!concept || !concept.id || typeof concept.render !== 'function') {
        return;
      }

      sequence += 1;
      concepts.push(Object.assign({}, concept, {
        group: concept.group || pack.group || 'taste',
        skill: concept.skill || pack.skill || (GROUP_INFO[concept.group || pack.group] || GROUP_INFO.taste).skill,
        _order: sequence
      }));
    });
  });

  concepts.sort(function (left, right) {
    var leftGroup = GROUP_ORDER.indexOf(left.group);
    var rightGroup = GROUP_ORDER.indexOf(right.group);

    if (leftGroup !== rightGroup) {
      return leftGroup - rightGroup;
    }

    return left._order - right._order;
  });

  var conceptById = new Map();

  concepts.forEach(function (concept) {
    conceptById.set(concept.id, concept);
  });

  var logoPack = window.AnonymizerLogoPack || null;
  var logos = logoPack && Array.isArray(logoPack.logos) ? logoPack.logos.slice() : [];

  if (logoPack && logoPack.css) {
    packCss.push(logoPack.css);
  }

  var logoById = new Map();

  logos.forEach(function (logo) {
    logoById.set(logo.id, logo);
  });

  var state = {
    mode: concepts.length ? 'concepts' : (logos.length ? 'logos' : 'api'),
    conceptId: concepts.length ? concepts[0].id : '',
    scenario: 'overview',
    pins: [],
    compare: false,
    viewport: 'desktop',
    logoId: logos.length ? logos[0].id : '',
    logoTheme: 'light',
    apiGroup: 'all',
    apiQuery: '',
    cinema: false,
    sidebarOpen: false
  };

  var dom = {};
  var toastTimer = null;
  var apiResultCount = 0;

  init();

  function init() {
    injectPackCss();
    cacheDom();
    buildToolbarControls();
    parseHash();
    bindEvents();
    updateAll();
  }

  function injectPackCss() {
    var style = document.createElement('style');
    style.id = 'pack-styles';
    style.textContent = packCss.join('\n\n');
    document.head.appendChild(style);
  }

  function cacheDom() {
    dom = {
      app: document.getElementById('app'),
      sidebar: document.getElementById('sidebar'),
      sidebarContent: document.getElementById('sidebar-content'),
      scenarioSwitch: document.getElementById('scenario-switch'),
      themeSwitch: document.getElementById('theme-switch'),
      stageTools: document.getElementById('stage-tools'),
      stageKicker: document.getElementById('stage-kicker'),
      stageTitle: document.getElementById('stage-title'),
      frame: document.getElementById('frame'),
      frameBody: document.querySelector('#frame .frame-body'),
      frameUrl: document.getElementById('frame-url'),
      frameTag: document.getElementById('frame-tag'),
      stageScroll: document.getElementById('stage-scroll'),
      stage: document.getElementById('stage'),
      statusNote: document.getElementById('status-note'),
      statusShortcuts: document.getElementById('status-shortcuts'),
      compareToggle: document.querySelector('[data-action="toggle-compare"]'),
      compareLabel: document.querySelector('[data-action="toggle-compare"] .compare-label'),
      compareCount: document.querySelector('[data-compare-count]'),
      cinemaBtn: document.getElementById('cinema-btn'),
      mobileMenu: document.querySelector('.mobile-menu'),
      frameDots: document.querySelector('.frame-dots'),
      infoDialog: document.getElementById('info-dialog'),
      toast: document.getElementById('toast'),
      viewButtons: Array.prototype.slice.call(document.querySelectorAll('[data-action="set-viewport"]')),
      modeTabs: Array.prototype.slice.call(document.querySelectorAll('[data-shell-mode]')),
      themeTabs: [],
      scenarioTabs: []
    };
  }

  function buildToolbarControls() {
    dom.scenarioSwitch.innerHTML = SCENARIOS.map(function (scenario) {
      return '<button type="button" class="scenario-tab" data-action="set-scenario" data-scenario="' + scenario.id + '" aria-pressed="false" title="' + escapeAttr(scenario.label + ' · клавиша ' + scenario.key) + '">' +
        '<span class="scenario-num" aria-hidden="true">' + scenario.key + '</span>' +
        escapeHtml(scenario.label) +
        '</button>';
    }).join('');

    dom.themeSwitch.innerHTML = LOGO_THEMES.map(function (theme) {
      return '<button type="button" class="theme-tab" data-action="set-logo-theme" data-theme="' + theme.id + '" aria-pressed="false">' +
        escapeHtml(theme.label) +
        '</button>';
    }).join('');

    dom.scenarioTabs = Array.prototype.slice.call(dom.scenarioSwitch.querySelectorAll('.scenario-tab'));
    dom.themeTabs = Array.prototype.slice.call(dom.themeSwitch.querySelectorAll('.theme-tab'));

    var counts = {
      concepts: document.querySelector('[data-count-concepts]'),
      logos: document.querySelector('[data-count-logos]'),
      api: document.querySelector('[data-count-api]')
    };

    if (counts.concepts) {
      counts.concepts.textContent = String(concepts.length);
    }

    if (counts.logos) {
      counts.logos.textContent = String(logos.length);
    }

    if (counts.api) {
      counts.api.textContent = Kit.api.httpCount + '+1';
    }

    if (dom.frameDots) {
      dom.frameDots.hidden = false;
    }
  }

  function parseHash() {
    var raw = window.location.hash.replace(/^#/, '');

    if (!raw) {
      return;
    }

    var params = new URLSearchParams(raw);
    var mode = params.get('mode');

    if ((mode === 'concepts' && concepts.length) || (mode === 'logos' && logos.length) || mode === 'api') {
      state.mode = mode;
    }

    var concept = params.get('concept');

    if (concept && conceptById.has(concept)) {
      state.conceptId = concept;
    }

    var scenario = params.get('scenario');

    if (scenario && SCENARIO_IDS.indexOf(scenario) !== -1) {
      state.scenario = scenario;
    }

    var pinsRaw = params.get('pins');

    if (pinsRaw) {
      var parsedPins = [];

      pinsRaw.split(',').forEach(function (id) {
        if (conceptById.has(id) && parsedPins.indexOf(id) === -1 && parsedPins.length < 3) {
          parsedPins.push(id);
        }
      });

      state.pins = parsedPins;
    }

    state.compare = state.mode === 'concepts' && params.get('compare') === '1' && state.pins.length >= 2;
    state.viewport = params.get('viewport') === 'mobile' ? 'mobile' : 'desktop';

    var logo = params.get('logo');

    if (logo && logoById.has(logo)) {
      state.logoId = logo;
    }

    var theme = params.get('theme');

    if (theme && THEME_IDS.indexOf(theme) !== -1) {
      state.logoTheme = theme;
    }

    var group = params.get('group');

    if (group && (group === 'all' || API_GROUP_IDS.indexOf(group) !== -1)) {
      state.apiGroup = group;
    }

    state.cinema = params.get('cinema') === '1' && state.mode !== 'api';
  }

  function syncHash() {
    var params = new URLSearchParams();

    params.set('mode', state.mode);

    if (state.mode === 'concepts') {
      params.set('concept', state.conceptId);
      params.set('scenario', state.scenario);
      params.set('viewport', state.viewport);

      if (state.pins.length) {
        params.set('pins', state.pins.join(','));
      }

      if (state.compare) {
        params.set('compare', '1');
      }
    } else if (state.mode === 'logos') {
      params.set('logo', state.logoId);
      params.set('theme', state.logoTheme);
      params.set('viewport', state.viewport);

      if (state.pins.length) {
        params.set('pins', state.pins.join(','));
      }
    } else if (state.mode === 'api') {
      if (state.apiGroup !== 'all') {
        params.set('group', state.apiGroup);
      }

      if (state.pins.length) {
        params.set('pins', state.pins.join(','));
      }
    }

    if (state.cinema) {
      params.set('cinema', '1');
    }

    var next = '#' + params.toString();

    if (window.location.hash !== next) {
      window.history.replaceState(null, '', next);
    }
  }

  function updateAll() {
    if (state.mode !== 'concepts' || state.pins.length < 2) {
      state.compare = false;
    }

    if (state.mode === 'api') {
      state.cinema = false;
    }

    dom.app.dataset.mode = state.mode;
    dom.app.classList.toggle('sidebar-open', Boolean(state.sidebarOpen));
    dom.app.classList.toggle('is-cinema', Boolean(state.cinema));

    dom.modeTabs.forEach(function (tab) {
      var active = tab.getAttribute('data-shell-mode') === state.mode;
      tab.setAttribute('aria-pressed', active ? 'true' : 'false');
    });

    dom.compareToggle.hidden = state.mode !== 'concepts';
    syncCompareButton();
    dom.scenarioSwitch.hidden = state.mode !== 'concepts';
    dom.themeSwitch.hidden = state.mode !== 'logos' || !logoPack;
    dom.stageTools.hidden = state.mode === 'api';
    dom.mobileMenu.setAttribute('aria-expanded', state.sidebarOpen ? 'true' : 'false');

    var listLabel = state.mode === 'logos' ? 'Открыть список логотипов' : (state.mode === 'api' ? 'Открыть список групп API' : 'Открыть список концепций');
    dom.mobileMenu.setAttribute('aria-label', listLabel);
    dom.mobileMenu.setAttribute('title', listLabel);
    dom.sidebar.setAttribute('aria-label', state.mode === 'logos' ? 'Выбор логотипа' : (state.mode === 'api' ? 'Группы API' : 'Выбор концепции'));

    dom.scenarioTabs.forEach(function (tab) {
      tab.setAttribute('aria-pressed', tab.getAttribute('data-scenario') === state.scenario ? 'true' : 'false');
    });

    dom.themeTabs.forEach(function (tab) {
      tab.setAttribute('aria-pressed', tab.getAttribute('data-theme') === state.logoTheme ? 'true' : 'false');
    });

    dom.viewButtons.forEach(function (button) {
      button.setAttribute('aria-pressed', button.getAttribute('data-viewport') === state.viewport ? 'true' : 'false');
    });

    var cinemaAvailable = state.mode !== 'api';

    dom.cinemaBtn.setAttribute('aria-pressed', state.cinema && cinemaAvailable ? 'true' : 'false');
    dom.cinemaBtn.setAttribute('aria-label', state.cinema ? 'Выйти из полноэкранного режима' : 'Во весь экран');
    dom.cinemaBtn.setAttribute('title', state.cinema ? 'Выйти из полноэкранного режима (F)' : 'Во весь экран (F)');
    dom.cinemaBtn.disabled = !cinemaAvailable;

    var isMobile = state.mode !== 'api' && state.viewport === 'mobile';

    dom.frame.classList.toggle('viewport-mobile', isMobile);
    dom.frame.dataset.viewport = isMobile ? 'mobile' : 'desktop';

    updateMeta();
    renderSidebar();
    renderStage();
    syncHash();
  }

  function syncCompareButton() {
    var count = state.pins.length;
    var active = Boolean(state.compare && count >= 2);

    dom.compareToggle.disabled = count < 2;
    dom.compareToggle.setAttribute('aria-pressed', active ? 'true' : 'false');
    dom.compareLabel.textContent = active ? 'Выйти' : 'Сравнить';
    dom.compareCount.textContent = String(count);

    if (count < 2) {
      dom.compareToggle.title = 'Закрепите две концепции, чтобы сравнить их рядом';
    } else if (active) {
      dom.compareToggle.title = 'Выйти из сравнения (C)';
    } else {
      dom.compareToggle.title = 'Сравнить закреплённые концепции (C)';
    }
  }

  function updateMeta() {
    if (state.mode === 'concepts') {
      var between = state.compare && state.pins.length >= 2;
      var active = conceptById.get(state.conceptId);

      if (between) {
        dom.stageKicker.textContent = 'Сравнение направлений · ' + state.pins.length + ' из 3';
        dom.stageTitle.textContent = 'Рядом';
        dom.frameUrl.textContent = 'сравнение / ' + scenarioLabel(state.scenario) + ' / ' + state.pins.length + ' направления';
        dom.frameTag.textContent = 'сравнение';
        dom.statusNote.textContent = 'Демо-режим: запросы не отправляются, данные синтетические.';
        dom.statusShortcuts.textContent = 'C выйти из сравнения · 1–5 сценарий · F без панелей · H справка';
      } else if (active) {
        var group = GROUP_INFO[active.group] || GROUP_INFO.taste;
        var widthSuffix = state.viewport === 'mobile' ? ' · 390 px' : '';
        dom.stageKicker.textContent = (active.number || '') + ' · ' + (active.skill || group.skill);
        dom.stageTitle.textContent = active.name || active.latin || active.id;
        dom.frameUrl.textContent = 'предпросмотр / ' + (active.number || '') + ' ' + (active.name || active.id) + ' / ' + scenarioLabel(state.scenario) + widthSuffix;
        dom.frameTag.textContent = 'прототип · данные синтетические';
        dom.statusNote.textContent = 'Демо-режим: запросы не отправляются, данные синтетические.';
        dom.statusShortcuts.textContent = '← → направление · 1–5 сценарий · C сравнить · F без панелей · H справка';
      } else {
        dom.stageKicker.textContent = 'Концепции ещё не загружены';
        dom.stageTitle.textContent = 'Витрина';
        dom.frameUrl.textContent = 'предпросмотр';
        dom.frameTag.textContent = 'ожидание пакетов';
        dom.statusNote.textContent = 'Демо-режим: запросы не отправляются, данные синтетические.';
        dom.statusShortcuts.textContent = 'H справка';
      }
    } else if (state.mode === 'logos') {
      var logo = logoById.get(state.logoId);
      var themeInfo = LOGO_THEMES.filter(function (item) { return item.id === state.logoTheme; })[0] || LOGO_THEMES[0];
      var widthNote = state.viewport === 'mobile' ? ' · 390 px' : '';

      dom.stageKicker.textContent = logo ? 'Айдентика · ' + (logo.latin || '') : 'Айдентика';
      dom.stageTitle.textContent = logo ? logo.name : 'Логотипы';
      dom.frameUrl.textContent = 'айдентика / ' + (logo ? logo.latin : '—') + ' / ' + themeInfo.label.toLowerCase() + widthNote;
      dom.frameTag.textContent = 'вектор · ' + themeInfo.label.toLowerCase();
      dom.statusNote.textContent = 'Пять самостоятельных знаков. Тема меняет только подложку показа.';
      dom.statusShortcuts.textContent = '← → логотип · F без панелей · H справка';
    } else {
      var groupLabel = apiGroupLabel(state.apiGroup);

      dom.stageKicker.textContent = 'Identity · Anonymization · Health';
      dom.stageTitle.textContent = 'Карта API';
      dom.frameUrl.textContent = 'справочник / ' + groupLabel;
      dom.frameTag.textContent = 'сверено с кодом';
      dom.statusNote.textContent = 'HTTP-контракты сверены с репозиторием · 1 января 2027.';
      dom.statusShortcuts.textContent = '';
    }
  }

  function renderSidebar() {
    var active = document.activeElement;
    var focusHost = active && active.closest ? active.closest('[data-focus-key]') : null;
    var focusKey = focusHost ? focusHost.getAttribute('data-focus-key') : null;
    var html = '';

    if (state.mode === 'concepts') {
      html += '<div class="sidebar-note">' +
        '<svg width="15" height="15" viewBox="0 0 18 18" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linejoin="round" aria-hidden="true"><path d="M4.5 2.8h9a1 1 0 0 1 1 1v11.4l-5.5-3.3-5.5 3.3V3.8a1 1 0 0 1 1-1Z"/></svg>' +
        '<span>Закрепите 2–3 концепции закладкой, чтобы открыть их рядом и сравнить.</span>' +
        '</div>';

      GROUP_ORDER.forEach(function (groupId) {
        var groupConcepts = concepts.filter(function (concept) { return concept.group === groupId; });

        if (!groupConcepts.length) {
          return;
        }

        var info = GROUP_INFO[groupId] || { label: groupId };

        html += '<section class="concept-group" aria-label="' + escapeAttr(info.label) + '">' +
          '<div class="group-head"><span class="group-name">' + escapeHtml(info.label) + '</span><span class="group-count">' + groupConcepts.length + '</span></div>' +
          groupConcepts.map(conceptItemHtml).join('') +
          '</section>';
      });

      if (!concepts.length) {
        html += '<div class="sidebar-note"><span>Пакеты концепций ещё не загружены.</span></div>';
      }

      html += '<div class="sidebar-foot">15 концепций × 5 сценариев. Один локальный HTML, без сетевых запросов.</div>';
    } else if (state.mode === 'logos') {
      html += '<div class="sidebar-note">' +
        '<svg width="15" height="15" viewBox="0 0 18 18" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linejoin="round" aria-hidden="true"><path d="M9 2.5l5.8 3.2v6.6L9 15.5l-5.8-3.2V5.7L9 2.5Z"/><path d="M9 6.2v5.6M6.6 7.5l4.8 2.9M11.4 7.5l-4.8 2.9"/></svg>' +
        '<span>Пять самостоятельных знаков. Переключайте светлую, тёмную или монохромную тему в верхней панели.</span>' +
        '</div>';

      if (!logos.length) {
        html += '<div class="sidebar-note"><span>Пакет логотипов ещё не загружен.</span></div>';
      }

      logos.forEach(function (logo, index) {
        var activeLogo = logo.id === state.logoId;
        var mark = logo.markSvg || '<span>' + escapeHtml((logo.latin || 'A').slice(0, 1)) + '</span>';

        html += '<button type="button" class="logo-item' + (activeLogo ? ' is-active' : '') + '" data-action="select-logo" data-logo="' + escapeAttr(logo.id) + '" data-focus-key="logo:' + escapeAttr(logo.id) + '" aria-current="' + (activeLogo ? 'true' : 'false') + '" aria-label="' + escapeAttr('Открыть логотип «' + logo.name + '»') + '">' +
          '<span class="logo-thumb" aria-hidden="true">' + mark + '</span>' +
          '<span class="logo-item-copy"><span class="concept-name">' + escapeHtml(logo.name) + '</span><span class="concept-latin">' + escapeHtml(logo.latin || '') + '</span>' +
          (activeLogo ? '<span class="logo-item-idea">' + escapeHtml(logo.idea || '') + '</span>' : '') +
          '</span></button>';
      });

      html += '<div class="sidebar-foot">Варианты ' + (logos.length || 5) + ' · векторные знаки и вордмарки. Шрифты встроены в страницу.</div>';
    } else {
      html += '<div class="sidebar-note">' +
        '<svg width="15" height="15" viewBox="0 0 18 18" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M4 4.5h4.5v9H4zM9.5 4.5H14v9H9.5z"/></svg>' +
        '<span>Реальные маршруты из кода. Выберите группу или ищите по пути, методу и названию.</span>' +
        '</div>';

      html += '<button type="button" class="api-group-btn' + (state.apiGroup === 'all' ? ' is-active' : '') + '" data-action="set-api-group" data-group="all" data-focus-key="api-group:all" aria-current="' + (state.apiGroup === 'all' ? 'true' : 'false') + '">' +
        '<span>Все маршруты</span><span class="group-count">' + Kit.api.routes.length + '</span></button>';

      Kit.api.groups.forEach(function (group) {
        var isActive = group.id === state.apiGroup;

        html += '<button type="button" class="api-group-btn' + (isActive ? ' is-active' : '') + '" data-action="set-api-group" data-group="' + escapeAttr(group.id) + '" data-focus-key="api-group:' + escapeAttr(group.id) + '" aria-current="' + (isActive ? 'true' : 'false') + '">' +
          '<span>' + escapeHtml(group.label) + '</span><span class="group-count">' + group.routes.length + '</span></button>';
      });

      html += '<div class="sidebar-foot">' + Kit.api.httpCount + ' HTTP-маршрута и один CQRS-конвейер. Сверено с кодом на 1 января 2027. Почтовые действия и OpenAPI зависят от настроек.</div>';
    }

    dom.sidebarContent.innerHTML = html;

    if (focusKey) {
      var escapedKey = focusKey.replace(/["\\]/g, '\\$&');
      var nextFocus = dom.sidebarContent.querySelector('[data-focus-key="' + escapedKey + '"]');

      if (nextFocus) {
        nextFocus.focus({ preventScroll: true });
      }
    }
  }

  function conceptItemHtml(concept) {
    var isActive = concept.id === state.conceptId;
    var pinned = state.pins.indexOf(concept.id) !== -1;
    var swatches = (Array.isArray(concept.palette) ? concept.palette : []).slice(0, 5).map(function (color) {
      return '<span class="palette-dot" style="background:' + escapeAttr(String(color)) + '" title="' + escapeAttr(String(color)) + '"></span>';
    }).join('');

    return '<div class="concept-item' + (isActive ? ' is-active' : '') + '" data-concept-item="' + escapeAttr(concept.id) + '">' +
      '<button type="button" class="concept-pick" data-action="select-concept" data-concept="' + escapeAttr(concept.id) + '" data-focus-key="concept:' + escapeAttr(concept.id) + '" aria-current="' + (isActive ? 'true' : 'false') + '" aria-label="' + escapeAttr('Открыть концепцию ' + (concept.number || '') + ' «' + concept.name + '»') + '">' +
      '<span class="concept-index">' + escapeHtml(concept.number || '') + '</span>' +
      '<span class="concept-copy"><span class="concept-name">' + escapeHtml(concept.name || concept.id) + '</span><span class="concept-latin">' + escapeHtml(concept.latin || '') + '</span></span>' +
      '</button>' +
      '<button type="button" class="pin-btn" data-action="toggle-pin" data-concept="' + escapeAttr(concept.id) + '" data-focus-key="pin:' + escapeAttr(concept.id) + '" aria-pressed="' + (pinned ? 'true' : 'false') + '" aria-label="' + escapeAttr(pinned ? 'Убрать «' + concept.name + '» из сравнения' : 'Добавить «' + concept.name + '» к сравнению') + '" title="' + escapeAttr(pinned ? 'Убрать из сравнения' : 'Закрепить для сравнения') + '">' +
      '<svg width="16" height="16" viewBox="0 0 18 18" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linejoin="round" aria-hidden="true"><path d="M4.6 2.7h8.8a1 1 0 0 1 1 1v11.6L9 12.1l-5.4 3.2V3.7a1 1 0 0 1 1-1Z"/></svg>' +
      '</button>' +
      (isActive ? '<div class="concept-extra"><p class="concept-thesis">' + escapeHtml(concept.thesis || '') + '</p><div class="palette-row">' + swatches + '</div></div>' : '') +
      '</div>';
  }

  function renderStage() {
    if (state.mode === 'concepts') {
      var comparing = state.compare && state.pins.length >= 2;
      var mobileCompare = comparing && state.viewport === 'mobile';

      dom.stage.className = 'stage' + (comparing ? ' is-compare' : '') + (mobileCompare ? ' is-mobile-compare' : '');
      dom.stageScroll.className = 'stage-scroll' + (comparing ? ' is-compare' : '') + (mobileCompare ? ' is-mobile-compare' : '');

      if (comparing) {
        dom.stage.setAttribute('aria-label', 'Сравнение выбранных концепций');
        dom.stage.innerHTML = '<div class="compare-grid' + (mobileCompare ? ' is-mobile' : '') + '" style="--compare-count:' + state.pins.length + '">' +
          state.pins.map(compareColumnHtml).join('') +
          '</div>';
      } else {
        var active = conceptById.get(state.conceptId);

        if (!active) {
          dom.stage.setAttribute('aria-label', 'Концепции не загружены');
          dom.stage.innerHTML = '<div class="render-error"><div><strong>Пакеты концепций ещё не подключены</strong><span>Оболочка готова, но файлы направлений не найдены.</span></div></div>';
        } else {
          dom.stage.setAttribute('aria-label', 'Концепция «' + (active.name || active.id) + '», сценарий «' + scenarioLabel(state.scenario) + '»');
          dom.stage.innerHTML = renderConceptRoot(active);
        }
      }

      afterStageRender();
    } else if (state.mode === 'logos') {
      dom.stage.className = 'stage is-logo';
      dom.stageScroll.className = 'stage-scroll';
      dom.stage.setAttribute('aria-label', 'Просмотр логотипа');

      if (!logoPack || typeof logoPack.render !== 'function' || !logoById.has(state.logoId)) {
        dom.stage.innerHTML = '<div class="render-error"><div><strong>Пакет логотипов ещё не подключён</strong><span>Знаки появятся здесь после загрузки файла логотипов.</span></div></div>';
      } else {
        try {
          dom.stage.innerHTML = '<div class="logo-studio" data-logo-root="' + escapeAttr(state.logoId) + '" data-logo-theme="' + escapeAttr(state.logoTheme) + '">' +
            logoPack.render(state.logoId, state.logoTheme) +
            '</div>';
        } catch (error) {
          console.error('Ошибка отрисовки логотипа', error);
          dom.stage.innerHTML = '<div class="render-error"><div><strong>Не удалось отрисовать логотип</strong><span>Проверьте консоль браузера.</span></div></div>';
        }
      }
    } else {
      dom.stage.className = 'stage is-api';
      dom.stageScroll.className = 'stage-scroll';
      dom.stage.setAttribute('aria-label', 'Карта API');
      dom.stage.innerHTML = apiViewHtml();
      renderApiResults();
    }
  }

  function renderConceptRoot(concept) {
    var markup = '';

    try {
      markup = concept.render(state.scenario, Kit);
    } catch (error) {
      console.error('Ошибка отрисовки концепции «' + concept.name + '»', error);
      markup = '<div class="render-error"><div><strong>Не удалось отрисовать сценарий</strong><span>Проверьте консоль браузера: ' + escapeHtml(concept.id + ' / ' + state.scenario) + '</span></div></div>';
    }

    return '<div class="concept-root c-' + escapeAttr(concept.id) + '" data-concept-root="' + escapeAttr(concept.id) + '" data-scenario="' + escapeAttr(state.scenario) + '">' + markup + '</div>';
  }

  function compareColumnHtml(conceptId) {
    var concept = conceptById.get(conceptId);

    if (!concept) {
      return '';
    }

    var group = GROUP_INFO[concept.group] || { short: '' };

    return '<article class="compare-col" aria-label="' + escapeAttr('Концепция «' + concept.name + '» в сравнении') + '">' +
      '<header class="compare-col-head">' +
      '<span class="compare-col-id">' + escapeHtml(concept.number || '') + '</span>' +
      '<h2 class="compare-col-name">' + escapeHtml(concept.name || concept.id) + '</h2>' +
      '<span class="compare-col-skill">' + escapeHtml(group.short || '') + '</span>' +
      '<button type="button" class="compare-remove" data-action="unpin-from-compare" data-concept="' + escapeAttr(concept.id) + '" aria-label="' + escapeAttr('Убрать «' + concept.name + '» из сравнения') + '" title="Убрать из сравнения">' +
      '<svg width="14" height="14" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" aria-hidden="true"><path d="M3.5 3.5l9 9M12.5 3.5l-9 9"/></svg>' +
      '</button>' +
      '</header>' +
      '<div class="compare-body">' + renderConceptRoot(concept) + '</div>' +
      '</article>';
  }

  function afterStageRender() {
    dom.stage.querySelectorAll('[data-scan-root]').forEach(function (root) {
      if (!/(?:^|\s)filter-(?:all|phone|email|inn)(?:\s|$)/.test(root.className)) {
        root.classList.add('filter-all');
      }

      var filters = root.querySelectorAll('[data-scan-filter]');
      var hasPressed = Array.prototype.some.call(filters, function (button) {
        return button.getAttribute('aria-pressed') === 'true';
      });

      if (filters.length && !hasPressed) {
        var all = root.querySelector('[data-scan-filter="all"]');

        if (all) {
          all.setAttribute('aria-pressed', 'true');
        }
      }
    });

    syncSessionCounts();
  }

  function syncSessionCounts() {
    dom.stage.querySelectorAll('[data-sessions-root]').forEach(function (root) {
      var count = root.querySelectorAll('[data-session-row]:not(.is-revoked)').length;

      root.querySelectorAll('[data-session-count]').forEach(function (counter) {
        counter.textContent = String(count);
      });
    });
  }

  function apiGroupLabel(groupId) {
    if (groupId === 'all') {
      return 'Все маршруты';
    }

    var group = Kit.api.groups.filter(function (item) { return item.id === groupId; })[0];
    return group ? group.label : 'Все маршруты';
  }

  function apiViewHtml() {
    var queryValue = state.apiQuery || '';

    return '<div class="api-view">' +
      '<header class="api-hero">' +
      '<p class="api-overline">Сверено с репозиторием · 1 января 2027</p>' +
      '<h2>Карта API</h2>' +
      '<p class="api-hero-text">' + Kit.api.httpCount + ' HTTP-маршрута и один CQRS-сценарий. Ниже — не выдуманные эндпоинты для красоты макета, а фактический набор из кода: Identity, почтовые страницы, health и документ OpenAPI.</p>' +
      '<p class="api-hero-text">Общие правила: изменяющие запросы требуют HTTPS и CSRF-токен; сессия живёт в cookie <code>__Host-anonymizer.session</code>, а почтовые действия и OpenAPI включаются настройками.</p>' +
      '<div class="api-facts">' +
      '<span class="api-fact"><strong>' + Kit.api.httpCount + '</strong> HTTP-маршрута</span>' +
      '<span class="api-fact"><strong>1</strong> CQRS-конвейер без HTTP</span>' +
      '<span class="api-fact"><strong>2</strong> HTML-страницы почтовых действий</span>' +
      '<span class="api-fact"><strong>1</strong> OpenAPI только в Development</span>' +
      '</div>' +
      '</header>' +
      '<div class="api-callout">' +
      '<svg width="17" height="17" viewBox="0 0 18 18" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M9 2.5a6.5 6.5 0 1 0 0 13 6.5 6.5 0 0 0 0-13Z"/><path d="M9 8.2v4.1"/><circle cx="9" cy="5.7" r=".75" fill="currentColor" stroke="none"/></svg>' +
      '<div><strong>ScanText пока не имеет HTTP-маршрута.</strong> Это работающий CQRS-сценарий <code>IPipeline&lt;ScanTextQuery, Result&lt;ScannedTextDto, PipelineError&gt;&gt;</code> с проверкой личности, валидацией до 1 000 000 единиц UTF-16 и выдачей координат находок. Экраны ScanText в концепциях — визуальная гипотеза будущего интерфейса.</div>' +
      '</div>' +
      '<div class="api-controls">' +
      '<label class="api-search" for="api-search">' +
      '<span class="api-search-label">Найти маршрут</span>' +
      '<span class="api-search-box">' +
      '<svg width="16" height="16" viewBox="0 0 18 18" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" aria-hidden="true"><circle cx="8" cy="8" r="4.8"/><path d="M11.6 11.6l3.3 3.3"/></svg>' +
      '<input id="api-search" type="search" autocomplete="off" spellcheck="false" placeholder="Например, login, session или health" value="' + escapeAttr(queryValue) + '">' +
      '<button class="api-search-clear" type="button" data-action="clear-api-search" aria-label="Очистить поиск" title="Очистить поиск"' + (queryValue ? '' : ' hidden') + '>' +
      '<svg width="14" height="14" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" aria-hidden="true"><path d="M3.5 3.5l9 9M12.5 3.5l-9 9"/></svg>' +
      '</button>' +
      '</span>' +
      '</label>' +
      '<span class="api-result-count" id="api-result-count" role="status" aria-live="polite"></span>' +
      '</div>' +
      '<div class="api-results" id="api-results"></div>' +
      '</div>';
  }

  function normalizeSearch(value) {
    return String(value || '').toLowerCase().replace(/ё/g, 'е');
  }

  function routeMatches(route, group, tokens) {
    if (!tokens.length) {
      return true;
    }

    var haystack = normalizeSearch([
      route.method,
      route.path,
      route.title,
      route.access,
      route.success,
      route.errors,
      route.note,
      route.tag,
      group.label
    ].join(' '));

    return tokens.every(function (token) {
      return haystack.indexOf(token) !== -1;
    });
  }

  function renderApiResults() {
    var results = document.getElementById('api-results');
    var countLabel = document.getElementById('api-result-count');

    if (!results) {
      return;
    }

    var tokens = normalizeSearch(state.apiQuery).trim().split(/\s+/).filter(Boolean);
    var sections = [];
    var totalMatched = 0;
    var selectedGroup = state.apiGroup || 'all';

    Kit.api.groups.forEach(function (group) {
      if (selectedGroup !== 'all' && group.id !== selectedGroup) {
        return;
      }

      var matched = group.routes.filter(function (route) {
        return routeMatches(route, group, tokens);
      });

      if (!matched.length) {
        return;
      }

      totalMatched += matched.length;
      sections.push(
        '<section class="api-group" data-api-group="' + escapeAttr(group.id) + '" aria-label="' + escapeAttr(group.label) + '">' +
        '<header class="api-group-head"><h3>' + escapeHtml(group.label) + '</h3><span class="api-group-count">' + matched.length + ' из ' + group.routes.length + '</span><p class="api-group-note">' + escapeHtml(group.note || '') + '</p></header>' +
        '<div class="api-grid">' + matched.map(apiCardHtml).join('') + '</div>' +
        '</section>'
      );
    });

    apiResultCount = totalMatched;

    if (countLabel) {
      countLabel.textContent = 'Показано ' + totalMatched + ' из ' + Kit.api.routes.length;
    }

    if (!sections.length) {
      var queryText = state.apiQuery.trim();
      var what = queryText ? 'по запросу «' + escapeHtml(queryText) + '»' : 'в выбранной группе';

      results.innerHTML = '<div class="api-empty">' +
        '<h3>Ничего не нашлось ' + what + '</h3>' +
        '<p>Попробуйте другой путь или метод: например, <code>login</code>, <code>session</code>, <code>health</code> или <code>POST</code>. Можно сбросить фильтры и посмотреть все маршруты.</p>' +
        '<button type="button" class="text-btn" data-action="reset-api-filters">Сбросить фильтры</button>' +
        '</div>';

      return;
    }

    results.innerHTML = sections.join('');
  }

  function apiCardHtml(route) {
    var methodClass = String(route.method || 'GET').toLowerCase();
    var title = escapeHtml(route.title || '');
    var tag = route.tag ? '<span class="api-tag">' + escapeHtml(route.tag) + '</span>' : '';
    var note = route.note ? '<p class="api-note">' + escapeHtml(route.note) + '</p>' : '';

    return '<article class="api-card' + (route.group === 'pipeline' ? ' is-pipeline' : '') + '">' +
      '<div class="api-card-top">' +
      '<span class="method method-' + escapeAttr(methodClass) + '">' + escapeHtml(route.method) + '</span>' +
      '<code class="api-path">' + escapeHtml(route.path) + '</code>' +
      '<button type="button" class="copy-btn" data-action="copy" data-copy="' + escapeAttr(route.path) + '" aria-label="' + escapeAttr('Скопировать путь ' + route.path) + '" title="Скопировать путь">' +
      '<svg width="14" height="14" viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="5.3" y="5.3" width="8" height="8" rx="1.4"/><path d="M10.7 5.3V3.9a1.4 1.4 0 0 0-1.4-1.4H3.9a1.4 1.4 0 0 0-1.4 1.4v5.4a1.4 1.4 0 0 0 1.4 1.4h1.4"/></svg>' +
      '</button>' +
      '</div>' +
      '<h4>' + title + '</h4>' +
      '<dl class="api-facts-grid">' +
      '<dt>Доступ</dt><dd>' + escapeHtml(route.access) + '</dd>' +
      '<dt>CSRF</dt><dd>' + escapeHtml(route.csrf) + '</dd>' +
      '<dt>Успех</dt><dd>' + escapeHtml(route.success) + '</dd>' +
      '<dt>Ошибки</dt><dd>' + escapeHtml(route.errors) + '</dd>' +
      '</dl>' +
      tag +
      note +
      '</article>';
  }

  function scenarioLabel(id) {
    var item = SCENARIOS.filter(function (entry) { return entry.id === id; })[0];
    return item ? item.label : 'Обзор';
  }

  function resetPreviewScroll() {
    dom.stageScroll.scrollTop = 0;
    dom.frameBody.scrollTop = 0;
  }

  function setMode(mode) {
    if (mode === 'logos' && !logos.length) {
      return;
    }

    if (mode === 'concepts' && !concepts.length) {
      return;
    }

    if (['concepts', 'logos', 'api'].indexOf(mode) === -1 || state.mode === mode) {
      state.sidebarOpen = false;
      updateAll();
      return;
    }

    state.mode = mode;
    state.compare = false;
    state.sidebarOpen = false;

    if (mode === 'api') {
      state.cinema = false;
    }

    resetPreviewScroll();
    updateAll();
  }

  function setConcept(id) {
    if (!conceptById.has(id)) {
      return;
    }

    state.mode = 'concepts';
    state.conceptId = id;
    state.compare = false;
    state.sidebarOpen = false;
    resetPreviewScroll();
    updateAll();
  }

  function goToScenario(id, focusTab) {
    if (SCENARIO_IDS.indexOf(id) === -1) {
      return;
    }

    var modeChanged = state.mode !== 'concepts';

    state.mode = 'concepts';
    state.scenario = id;
    state.sidebarOpen = false;

    if (modeChanged) {
      state.compare = false;
    }

    resetPreviewScroll();
    updateAll();

    if (focusTab) {
      var tab = dom.scenarioSwitch.querySelector('[data-scenario="' + id + '"]');

      if (tab) {
        tab.focus({ preventScroll: true });
      }
    }
  }

  function selectAdjacent(direction) {
    if (state.mode === 'concepts') {
      if (!concepts.length || state.compare) {
        return;
      }

      var index = concepts.findIndex(function (concept) { return concept.id === state.conceptId; });
      var next = concepts[(index + direction + concepts.length) % concepts.length];

      if (next) {
        setConcept(next.id);
      }
    } else if (state.mode === 'logos' && logos.length) {
      var logoIndex = logos.findIndex(function (logo) { return logo.id === state.logoId; });
      var nextLogo = logos[(logoIndex + direction + logos.length) % logos.length];

      if (nextLogo) {
        state.logoId = nextLogo.id;
        resetPreviewScroll();
        updateAll();
      }
    }
  }

  function togglePin(conceptId) {
    var concept = conceptById.get(conceptId);

    if (!concept) {
      return;
    }

    var index = state.pins.indexOf(conceptId);

    if (index !== -1) {
      state.pins.splice(index, 1);

      if (state.pins.length < 2) {
        state.compare = false;
      }

      updateAll();
      return;
    }

    if (state.pins.length >= 3) {
      showToast('Для сравнения рядом помещаются три концепции. Сначала уберите одну из закреплённых.');
      return;
    }

    state.pins.push(conceptId);
    updateAll();
  }

  function unpinFromCompare(conceptId) {
    var index = state.pins.indexOf(conceptId);

    if (index === -1) {
      return;
    }

    state.pins.splice(index, 1);

    if (state.pins.length < 2) {
      state.compare = false;
    }

    updateAll();

    if (state.compare) {
      dom.compareToggle.focus({ preventScroll: true });
    } else {
      var activePick = dom.sidebarContent.querySelector('.concept-item.is-active .concept-pick');

      if (activePick) {
        activePick.focus({ preventScroll: true });
      }
    }
  }

  function toggleCompare() {
    if (state.mode !== 'concepts') {
      return;
    }

    if (state.pins.length < 2) {
      showToast('Закрепите минимум две концепции: значок закладки находится справа от названия в списке.');
      return;
    }

    state.compare = !state.compare;
    state.sidebarOpen = false;
    resetPreviewScroll();
    updateAll();
  }

  function setViewport(viewport) {
    if (viewport !== 'desktop' && viewport !== 'mobile') {
      return;
    }

    if (state.mode === 'api' || state.viewport === viewport) {
      return;
    }

    state.viewport = viewport;
    resetPreviewScroll();
    updateAll();
  }

  function toggleCinema() {
    if (state.mode === 'api') {
      return;
    }

    state.cinema = !state.cinema;
    state.sidebarOpen = false;
    updateAll();
  }

  function selectLogo(logoId) {
    if (!logoById.has(logoId)) {
      return;
    }

    state.mode = 'logos';
    state.logoId = logoId;
    state.compare = false;
    state.sidebarOpen = false;
    resetPreviewScroll();
    updateAll();
  }

  function setLogoTheme(theme) {
    if (THEME_IDS.indexOf(theme) === -1) {
      return;
    }

    state.logoTheme = theme;
    resetPreviewScroll();
    updateAll();
  }

  function setApiGroup(groupId) {
    if (groupId !== 'all' && API_GROUP_IDS.indexOf(groupId) === -1) {
      return;
    }

    state.apiGroup = groupId;
    resetPreviewScroll();
    updateAll();
  }

  function resetApiFilters() {
    state.apiQuery = '';
    state.apiGroup = 'all';
    resetPreviewScroll();
    updateAll();

    var input = document.getElementById('api-search');

    if (input) {
      input.focus({ preventScroll: true });
    }
  }

  function clearApiSearch() {
    state.apiQuery = '';

    var input = document.getElementById('api-search');

    if (input) {
      input.value = '';
      syncApiSearchUi();
      renderApiResults();
      input.focus({ preventScroll: true });
    }
  }

  function syncApiSearchUi() {
    var input = document.getElementById('api-search');
    var clearButton = document.querySelector('[data-action="clear-api-search"]');

    if (clearButton && input) {
      clearButton.hidden = !input.value;
    }
  }

  function setSidebarOpen(open, returnFocus) {
    state.sidebarOpen = Boolean(open);
    dom.app.classList.toggle('sidebar-open', state.sidebarOpen);
    dom.mobileMenu.setAttribute('aria-expanded', state.sidebarOpen ? 'true' : 'false');

    if (state.sidebarOpen) {
      window.setTimeout(function () {
        var preferred = dom.sidebarContent.querySelector('.concept-item.is-active .concept-pick, .logo-item.is-active, .api-group-btn.is-active');

        if (preferred) {
          preferred.focus({ preventScroll: true });
        }
      }, 80);
    } else if (returnFocus) {
      dom.mobileMenu.focus({ preventScroll: true });
    }
  }

  function closeSidebar(returnFocus) {
    if (!state.sidebarOpen) {
      return;
    }

    setSidebarOpen(false, returnFocus);
  }

  function showToast(message) {
    window.clearTimeout(toastTimer);
    dom.toast.textContent = message;
    dom.toast.classList.add('is-visible');
    toastTimer = window.setTimeout(function () {
      dom.toast.classList.remove('is-visible');
    }, 2600);
  }

  function copyText(text, button) {
    var done = function () {
      showToast('Скопировано: ' + text);

      if (button) {
        button.classList.add('is-copied');
        var original = button.getAttribute('data-original-html');

        if (!button.children.length) {
          if (original === null) {
            button.setAttribute('data-original-html', button.innerHTML);
          }

          button.textContent = 'Скопировано';

          window.setTimeout(function () {
            if (button.hasAttribute('data-original-html')) {
              button.innerHTML = button.getAttribute('data-original-html');
            }

            button.classList.remove('is-copied');
          }, 1500);
        } else {
          window.setTimeout(function () {
            button.classList.remove('is-copied');
          }, 1500);
        }
      }
    };

    var fallback = function () {
      var area = document.createElement('textarea');
      area.value = text;
      area.setAttribute('readonly', '');
      area.style.position = 'fixed';
      area.style.top = '-1000px';
      area.style.opacity = '0';
      document.body.appendChild(area);
      area.select();

      var ok = false;

      try {
        ok = document.execCommand('copy');
      } catch (error) {
        ok = false;
      }

      area.remove();

      if (ok) {
        done();
      } else {
        showToast('Не удалось скопировать автоматически. Выделите путь вручную: ' + text);
      }
    };

    if (navigator.clipboard && typeof navigator.clipboard.writeText === 'function') {
      navigator.clipboard.writeText(text).then(done, fallback);
    } else {
      fallback();
    }
  }

  function handleLogin(form) {
    var feedback = form.querySelector('[data-demo="login-feedback"]');
    var emailInput = form.querySelector('input[name="email"]');
    var passwordInput = form.querySelector('input[name="password"]');
    var submit = form.querySelector('[type="submit"]');
    var email = emailInput ? emailInput.value.trim() : '';
    var password = passwordInput ? passwordInput.value : '';
    var emailOk = /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email);
    var passwordOk = password.length > 0;

    window.clearTimeout(form._demoTimer);
    form.classList.remove('has-error', 'is-success', 'is-loading');

    if (emailInput) {
      emailInput.setAttribute('aria-invalid', emailOk ? 'false' : 'true');
    }

    if (passwordInput) {
      passwordInput.setAttribute('aria-invalid', passwordOk ? 'false' : 'true');
    }

    if (!emailOk || !passwordOk) {
      form.classList.add('has-error');

      if (feedback) {
        feedback.textContent = !emailOk ? 'Проверьте адрес электронной почты: он должен быть полным.' : 'Введите пароль, чтобы продолжить.';
      }

      if (emailInput && !emailOk) {
        emailInput.focus({ preventScroll: true });
      } else if (passwordInput) {
        passwordInput.focus({ preventScroll: true });
      }

      return;
    }

    form.classList.add('is-loading');
    form.setAttribute('aria-busy', 'true');

    if (feedback) {
      feedback.textContent = 'Проверяем данные входа…';
    }

    if (submit) {
      submit.disabled = true;
    }

    form._demoTimer = window.setTimeout(function () {
      form.classList.remove('is-loading');
      form.classList.add('is-success');
      form.setAttribute('aria-busy', 'false');

      if (feedback) {
        feedback.textContent = 'Вход выполнен. Это демонстрация интерфейса: данные не отправлялись.';
      }

      if (submit) {
        submit.disabled = false;
      }
    }, 650);
  }

  function handleScanStart(button) {
    var root = button.closest('[data-scan-root]');

    if (!root || root.classList.contains('is-scanning')) {
      return;
    }

    root.classList.add('is-scanning');
    button.setAttribute('aria-busy', 'true');
    button.disabled = true;

    window.setTimeout(function () {
      root.classList.remove('is-scanning');
      button.setAttribute('aria-busy', 'false');
      button.disabled = false;
    }, 900);
  }

  function handleScanFilter(button) {
    var root = button.closest('[data-scan-root]');
    var filter = button.getAttribute('data-scan-filter');

    if (!root || ['all', 'phone', 'email', 'inn'].indexOf(filter) === -1) {
      return;
    }

    root.classList.remove('filter-all', 'filter-phone', 'filter-email', 'filter-inn');
    root.classList.add('filter-' + filter);

    root.querySelectorAll('[data-scan-filter]').forEach(function (item) {
      item.setAttribute('aria-pressed', item === button ? 'true' : 'false');
    });
  }

  function applyConceptApiFilter(button) {
    var root = button.closest('.concept-root');
    var filter = button.getAttribute('data-api-filter');

    if (!root || !filter) {
      return;
    }

    root.querySelectorAll('[data-api-filter]').forEach(function (chip) {
      chip.setAttribute('aria-pressed', chip === button ? 'true' : 'false');
    });

    root.querySelectorAll('[data-api-group]').forEach(function (group) {
      var matches = filter === 'all' || group.getAttribute('data-api-group') === filter;

      if (matches) {
        group.removeAttribute('hidden');
      } else {
        group.setAttribute('hidden', '');
      }

      if (matches && filter !== 'all' && group.tagName === 'DETAILS') {
        group.open = true;
      }
    });
  }

  function revokeSession(button) {
    var row = button.closest('[data-session-row]');
    var root = button.closest('[data-sessions-root]');

    if (!row || !root || row.classList.contains('is-revoked')) {
      return;
    }

    row.classList.add('is-revoked');
    setSessionsFeedback(root, 'Сессия завершена. Это демонстрация: запрос к API не отправлялся.');

    window.setTimeout(function () {
      row.remove();
      syncSessionCounts();
    }, 280);
  }

  function revokeOtherSessions(button) {
    var root = button.closest('[data-sessions-root]');

    if (!root) {
      return;
    }

    var rows = Array.prototype.slice.call(root.querySelectorAll('[data-session-row]:not(.is-revoked)'));

    if (!rows.length) {
      setSessionsFeedback(root, 'Других активных сессий уже нет.');
      return;
    }

    rows.forEach(function (row) {
      row.classList.add('is-revoked');
    });

    setSessionsFeedback(root, 'Остальные сессии завершены. Это демонстрация: запрос к API не отправлялся.');

    window.setTimeout(function () {
      rows.forEach(function (row) {
        row.remove();
      });

      syncSessionCounts();
    }, 320);
  }

  function setSessionsFeedback(root, message) {
    var feedback = root.querySelector('[data-demo="sessions-feedback"]');

    if (feedback) {
      feedback.textContent = message;
    }
  }

  function togglePassword(button) {
    var form = button.closest('form');
    var input = form ? form.querySelector('input[type="password"], input[type="text"][data-password-visible="true"]') : null;

    if (!input) {
      return;
    }

    if (input.type === 'password') {
      input.type = 'text';
      input.setAttribute('data-password-visible', 'true');
      button.setAttribute('aria-pressed', 'true');
    } else {
      input.type = 'password';
      input.removeAttribute('data-password-visible');
      button.setAttribute('aria-pressed', 'false');
    }
  }

  function showInfo() {
    if (dom.infoDialog && typeof dom.infoDialog.showModal === 'function' && !dom.infoDialog.open) {
      dom.infoDialog.showModal();
    }
  }

  function closeInfo() {
    if (dom.infoDialog && dom.infoDialog.open) {
      dom.infoDialog.close();
    }
  }

  function isTyping(target) {
    if (!target || !target.tagName) {
      return false;
    }

    var tag = target.tagName.toLowerCase();
    return tag === 'input' || tag === 'textarea' || tag === 'select' || target.isContentEditable;
  }

  function bindEvents() {
    document.addEventListener('click', function (event) {
      var target = event.target instanceof Element ? event.target : null;

      if (!target) {
        return;
      }

      var modeButton = target.closest('[data-shell-mode]');

      if (modeButton) {
        event.preventDefault();
        setMode(modeButton.getAttribute('data-shell-mode'));
        return;
      }

      var apiFilterButton = target.closest('[data-api-filter]');

      if (apiFilterButton && apiFilterButton.closest('.concept-root')) {
        event.preventDefault();
        applyConceptApiFilter(apiFilterButton);
        return;
      }

      var passwordToggle = target.closest('[data-toggle-password]');

      if (passwordToggle) {
        event.preventDefault();
        togglePassword(passwordToggle);
        return;
      }

      var go = target.closest('[data-go]');

      if (go) {
        event.preventDefault();
        goToScenario(go.getAttribute('data-go'), true);
        return;
      }

      var actionTarget = target.closest('[data-action]');

      if (!actionTarget) {
        return;
      }

      var action = actionTarget.getAttribute('data-action');

      if (action === 'copy') {
        event.preventDefault();
        copyText(actionTarget.getAttribute('data-copy') || '', actionTarget);
        return;
      }

      if (action === 'scan') {
        event.preventDefault();
        handleScanStart(actionTarget);
        return;
      }

      if (action === 'revoke-session') {
        event.preventDefault();
        revokeSession(actionTarget);
        return;
      }

      if (action === 'revoke-others') {
        event.preventDefault();
        revokeOtherSessions(actionTarget);
        return;
      }

      if (action === 'toggle-password') {
        event.preventDefault();
        togglePassword(actionTarget);
        return;
      }

      var handled = true;

      switch (action) {
        case 'select-concept':
          setConcept(actionTarget.getAttribute('data-concept'));
          break;
        case 'toggle-pin':
          togglePin(actionTarget.getAttribute('data-concept'));
          break;
        case 'unpin-from-compare':
          unpinFromCompare(actionTarget.getAttribute('data-concept'));
          break;
        case 'set-scenario':
          goToScenario(actionTarget.getAttribute('data-scenario'), false);
          break;
        case 'toggle-compare':
          toggleCompare();
          break;
        case 'set-viewport':
          setViewport(actionTarget.getAttribute('data-viewport'));
          break;
        case 'toggle-cinema':
          toggleCinema();
          break;
        case 'open-info':
          showInfo();
          break;
        case 'close-info':
          closeInfo();
          break;
        case 'toggle-sidebar':
          setSidebarOpen(!state.sidebarOpen, false);
          break;
        case 'close-sidebar':
          closeSidebar(true);
          break;
        case 'select-logo':
          selectLogo(actionTarget.getAttribute('data-logo'));
          break;
        case 'set-logo-theme':
          setLogoTheme(actionTarget.getAttribute('data-theme'));
          break;
        case 'set-api-group':
          setApiGroup(actionTarget.getAttribute('data-group'));
          break;
        case 'clear-api-search':
          clearApiSearch();
          break;
        case 'reset-api-filters':
          resetApiFilters();
          break;
        case 'close-scrim':
          closeSidebar(true);
          break;
        default:
          handled = false;
      }

      if (handled) {
        event.preventDefault();
      }
    }, false);

    document.addEventListener('submit', function (event) {
      var form = event.target instanceof Element ? event.target.closest('form[data-demo="login"]') : null;

      if (!form) {
        return;
      }

      event.preventDefault();
      handleLogin(form);
    });

    document.addEventListener('input', function (event) {
      var target = event.target;

      if (!target || target.id !== 'api-search') {
        return;
      }

      state.apiQuery = target.value;
      syncApiSearchUi();
      renderApiResults();
    });

    document.addEventListener('click', function (event) {
      var target = event.target instanceof Element ? event.target : null;

      if (target && target.closest('[data-scan-filter]')) {
        handleScanFilter(target.closest('[data-scan-filter]'));
      }
    });

    document.addEventListener('keydown', function (event) {
      if (dom.infoDialog && dom.infoDialog.open) {
        return;
      }

      if (event.defaultPrevented) {
        return;
      }

      if (event.key === 'Escape' || event.code === 'Escape') {
        if (state.sidebarOpen) {
          event.preventDefault();
          closeSidebar(true);
        } else if (state.cinema) {
          event.preventDefault();
          toggleCinema();
        } else if (state.compare) {
          event.preventDefault();
          toggleCompare();
        }

        return;
      }

      if (event.ctrlKey || event.metaKey || event.altKey) {
        return;
      }

      if (isTyping(event.target)) {
        return;
      }

      if (event.code === 'ArrowLeft') {
        if (!event.shiftKey) {
          event.preventDefault();
          selectAdjacent(-1);
        }

        return;
      }

      if (event.code === 'ArrowRight') {
        if (!event.shiftKey) {
          event.preventDefault();
          selectAdjacent(1);
        }

        return;
      }

      if (event.code === 'KeyF') {
        event.preventDefault();
        toggleCinema();
        return;
      }

      if (event.code === 'KeyC') {
        event.preventDefault();
        toggleCompare();
        return;
      }

      if (event.code === 'KeyH' || event.key === '?') {
        event.preventDefault();
        showInfo();
        return;
      }

      var digitKey = '';

      if (/^Digit[1-5]$/.test(event.code)) {
        digitKey = event.code.slice(-1);
      } else if (/^Numpad[1-5]$/.test(event.code)) {
        digitKey = event.code.slice(-1);
      }

      if (digitKey && state.mode === 'concepts') {
        var scenario = SCENARIOS[Number(digitKey) - 1];

        if (scenario) {
          event.preventDefault();
          goToScenario(scenario.id, false);
        }
      }
    });

    if (dom.infoDialog) {
      dom.infoDialog.addEventListener('click', function (event) {
        if (event.target === dom.infoDialog) {
          closeInfo();
        }
      });
    }

    window.addEventListener('hashchange', function () {
      var previous = {
        mode: state.mode,
        conceptId: state.conceptId,
        scenario: state.scenario,
        logoId: state.logoId,
        logoTheme: state.logoTheme,
        viewport: state.viewport,
        compare: state.compare,
        cinema: state.cinema
      };

      state.sidebarOpen = false;
      parseHash();

      if (state.mode === 'api') {
        state.cinema = false;
      }

      if (previous.mode !== state.mode || previous.conceptId !== state.conceptId || previous.logoId !== state.logoId) {
        resetPreviewScroll();
      }

      updateAll();
    });
  }

  function escapeHtml(value) {
    return Kit.escapeHtml(value === null || value === undefined ? '' : value);
  }

  function escapeAttr(value) {
    return escapeHtml(value).replace(/\n/g, ' ');
  }
})();
