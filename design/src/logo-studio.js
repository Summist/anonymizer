/*
 * «Анонимайзер» — студия из пяти знаков: Вымарка, Скобки, Просвет, Возврат, Нить.
 * Пакет самодостаточен: только инлайновый SVG и CSS под .logo-studio,
 * без внешних ресурсов, id и глобального состояния.
 */
(function () {
  'use strict';

  /* ------------------------------------------------------------------ */
  /*  Геометрия знаков                                                    */
  /* ------------------------------------------------------------------ */

  var TIGHT = {
    redact: '1.4 5 45.2 37',
    bracket: '9.6 6.2 28.8 35.6',
    slit: '0 0 48 48',
    ret: '1.6 3.1 40.9 39.4',
    thread: '7.6 9.6 39 33.4'
  };

  function attr(name, value) {
    if (!value) {
      return '';
    }

    return ' ' + name + '="' + value + '"';
  }

  function svgWrap(opts, inner) {
    var attrs = ' viewBox="' + (opts.viewBox || '0 0 48 48') + '"';

    if (opts.cls) {
      attrs += attr('class', opts.cls);
    }

    if (opts.size) {
      attrs += ' width="' + opts.size + '" height="' + opts.size + '"';
    }

    if (opts.label) {
      attrs += ' role="img" aria-label="' + opts.label + '"';
    } else {
      attrs += ' aria-hidden="true" focusable="false"';
    }

    return '<svg' + attrs + '>' + inner + '</svg>';
  }

  /* Вымарка: буква «А» с перекладиной-плашкой. */
  function redactArt(barCls) {
    return '<g fill="currentColor">' +
      '<path fill-rule="evenodd" d="M24 5 35.25 27.5H12.75Z M24 17.5 28.9 27.5H19.1Z"/>' +
      '<rect' + attr('class', barCls) + ' x="1.4" y="27.5" width="45.2" height="8.4" rx="0.9"/>' +
      '<path d="M8.55 35.9h6.44L12 42H5.5Z M39.45 35.9h-6.44L36 42h6.5Z"/>' +
      '</g>';
  }

  /* Скобки: два квадратных контейнера и точка-маркер. */
  function bracketArt(brCls) {
    return '<g fill="currentColor">' +
      '<path' + attr('class', brCls) + ' d="M18.8 6.2H9.6V41.8h9.2v-5.4h-3.8V11.6h3.8Z"/>' +
      '<path' + attr('class', brCls) + ' d="M29.2 6.2h9.2v35.6h-9.2v-5.4h3.8V11.6h-3.8Z"/>' +
      '<circle cx="24" cy="24" r="5.2"/>' +
      '</g>';
  }

  /* Просвет: круг, рассечённый линзой чуть ниже центра. */
  function slitArt() {
    return '<path fill="currentColor" d="M2.594 26A21.5 21.5 0 1 1 45.406 26Q24 17.6 2.594 26Z M2.594 26A21.5 21.5 0 0 0 45.406 26Q24 34.4 2.594 26Z"/>';
  }

  /* Возврат: «А», у которой перекладина становится стрелой влево. */
  function returnArt(colored) {
    var strokeCls = colored ? ' class="rt-arrow-stroke"' : '';
    var headCls = colored ? ' class="rt-arrow-head"' : '';

    return '<g fill="none" stroke="currentColor" stroke-width="5.8" stroke-linejoin="miter" stroke-linecap="butt">' +
      '<path d="M8.75 42 24 11.5 34 31.5"/>' +
      '</g>' +
      '<g' + strokeCls + ' fill="none" stroke="currentColor" stroke-width="5.8" stroke-linejoin="miter" stroke-linecap="butt">' +
      '<path d="M39.25 42 34 31.5H13"/>' +
      '</g>' +
      '<path' + headCls + ' fill="currentColor" d="M1.6 31.5 12 25.3v12.4Z"/>';
  }

  /* Нить: непрерывная петля, выходящая к бусине-маркеру. */
  function threadArt(beadCls) {
    return '<g fill="none" stroke="currentColor" stroke-width="4.6" stroke-linecap="round" stroke-linejoin="round">' +
      '<path d="M8 37.5C15 39.5 24 37 30 29C35 22 36 12 29 10C21 8 13 16 13.5 25C14 33 23 39 32 37.5C37 36.5 40 33.5 41 29"/>' +
      '</g>' +
      '<circle' + attr('class', beadCls) + ' cx="41.6" cy="25.6" r="4.6" fill="currentColor"/>';
  }

  var ART = {
    redact: function () { return redactArt(''); },
    bracket: function () { return bracketArt(''); },
    slit: function () { return slitArt(); },
    'return': function () { return returnArt(false); },
    thread: function () { return threadArt(''); }
  };

  function mark(id, size, extraCls) {
    var cls = 'ls-mark ls-mark-' + id + (extraCls ? ' ' + extraCls : '');

    return svgWrap({ cls: cls, size: size || 24 }, ART[id]());
  }

  var MARK_SVG = {
    redact: svgWrap({ size: 24 }, redactArt('')),
    bracket: svgWrap({ size: 24 }, bracketArt('')),
    slit: svgWrap({ size: 24 }, slitArt()),
    return: svgWrap({ size: 24 }, returnArt(false)),
    thread: svgWrap({ size: 24 }, threadArt(''))
  };

  /* ------------------------------------------------------------------ */
  /*  Описания направлений                                                */
  /* ------------------------------------------------------------------ */

  var META = {
    redact: {
      no: '01',
      paletteNames: ['Чернила', 'Бумага', 'Маркер', 'Пепел'],
      context: 'Юридические и бухгалтерские документы, кадровые бумаги, печатные формы и строгие интерфейсы, где нужна спокойная определённость.',
      fontsGuide: [
        ['Вордмарк', 'Oswald Variable, 600–700. Прописные с плотным трекингом; латинская версия — с разрядкой.'],
        ['Текст', 'Golos Text Variable, 400–500. Служебные подписи — JetBrains Mono Variable.'],
        ['Где уместен', '']
      ]
    },
    bracket: {
      no: '02',
      paletteNames: ['Чернила', 'Бумага', 'Кобальт', 'Дымка'],
      context: 'Корпоративные кабинеты, панели администратора, документация API и self-hosted установка: технологично, но не безлико.',
      fontsGuide: [
        ['Вордмарк', 'Unbounded Variable, 500. Геометрия скобок повторяет ширину штриха букв.'],
        ['Текст', 'Onest Variable, 400–500. Служебные подписи — JetBrains Mono Variable.'],
        ['Где уместен', '']
      ]
    },
    slit: {
      no: '03',
      paletteNames: ['Тушь', 'Слоновая кость', 'Свет', 'Умбра'],
      context: 'Редакции и издательства, юридический и консалтинговый премиум-сегмент, обложки документов и спокойные продуктовые обложки.',
      fontsGuide: [
        ['Вордмарк', 'Playfair Display Variable, 600. Знак занимает место строчной «о» и наследует её оптику.'],
        ['Текст', 'Onest Variable, 400–500. Служебные подписи — JetBrains Mono Variable.'],
        ['Где уместен', '']
      ]
    },
    'return': {
      no: '04',
      paletteNames: ['Хвоя', 'Туман', 'Возврат', 'Полынь'],
      context: 'Техническая документация, панели управления, API-справочники и продуктовые команды, которым важны ясность и предсказуемость.',
      fontsGuide: [
        ['Вордмарк', 'Golos Text Variable, 700. Строчные после знака сохраняют спокойный ритм имени.'],
        ['Текст', 'Onest Variable, 400–500; таблицы, подписи и схемы — JetBrains Mono Variable.'],
        ['Где уместен', '']
      ]
    },
    thread: {
      no: '05',
      paletteNames: ['Кофе', 'Сливки', 'Терракота', 'Охра'],
      context: 'Кадровые документы, резюме, договоры с людьми и внутренние сервисы, где важно подчеркнуть уважение к личному.',
      fontsGuide: [
        ['Вордмарк', 'Literata Variable, 600. Антиква с мягкими засечками держит тёплый тон в серьёзном регистре.'],
        ['Текст', 'Onest Variable, 400–500. Служебные подписи — JetBrains Mono Variable, 500.'],
        ['Где уместен', '']
      ]
    }
  };

  var LOGOS = [
    {
      id: 'redact',
      name: 'Вымарка',
      latin: 'REDACT',
      idea: 'Перекладина буквы «А» вырастает в плотную цензурную плашку: один знак читается и как имя, и как след вымарки.',
      story: 'Вымарка — самый прямой знак сокрытия: она не изображает защиту, а показывает, что здесь что-то убрано. В букве «А» перекладина расширяется далеко за пределы силуэта и становится полосой маркера, но сама буква и её треугольный просвет остаются целы. В вордмарке знак занимает место первой буквы: имя по-прежнему читается, а полоса напоминает о документе, из которого вынули лишнее. Направление уместно там, где ценят спокойную определённость: юридические и бухгалтерские документы, кадровые бумаги, печатные формы и строгие интерфейсы.',
      palette: ['#14120F', '#F2EEE3', '#E8452A', '#B7AE9D'],
      fonts: 'Oswald Variable · Golos Text Variable · JetBrains Mono Variable',
      markSvg: MARK_SVG.redact
    },
    {
      id: 'bracket',
      name: 'Скобки',
      latin: 'BRACKET',
      idea: 'Скобки очерчивают личное, а единственная точка внутри — один маркер на одну сущность.',
      story: 'Квадратные скобки — древнейший знак границы: всё, что внутри, принадлежит только этому месту. Точка между ними напоминает маркер, который продукт оставляет вместо имени, телефона или ИНН: один человек — одна точка. В вордмарке скобки смыкаются вокруг первой буквы имени, поэтому знак и слово читаются как одна конструкция, а не как иконка рядом с надписью. Направление рассчитано на корпоративные кабинеты, панели администратора, документацию и self-hosted установку: оно технологичное, но не холодное.',
      palette: ['#0C1B2A', '#EDF1EE', '#2447E8', '#A9B8C4'],
      fonts: 'Unbounded Variable · Onest Variable · JetBrains Mono Variable',
      markSvg: MARK_SVG.bracket
    },
    {
      id: 'slit',
      name: 'Просвет',
      latin: 'SLIT',
      idea: 'Круг документа приоткрывается узкой щелью: видно ровно то, что пропускает свет, остальное остаётся в тени.',
      story: 'Просвет — это не дыра и не запрет, а оптическая пауза: два берега одного круга расходятся на несколько единиц, и сквозь них проходит тонкая полоса света. В имени знак встаёт на место буквы «о» и становится частью слова, а не эмблемой рядом с ним. Даже на 24 пикселях остаются два плотных берега и светящаяся щель; в фавиконе знак не превращается в кляксу. Направление подойдёт редакциям, издательствам, юридическим и консалтинговым командам, которые хотят премиальный, сдержанный тон без корпоративной брони.',
      palette: ['#17130E', '#F3ECDD', '#D7A441', '#8A7659'],
      fonts: 'Playfair Display Variable · Onest Variable · JetBrains Mono Variable',
      markSvg: MARK_SVG.slit
    },
    {
      id: 'return',
      name: 'Возврат',
      latin: 'RETURN',
      idea: 'Буква «А» поднимается по левой ноге, разворачивается на перекладине и возвращается влево стрелой — путь замкнут на себя.',
      story: 'Обратимость — главное обещание продукта: маркер не уничтожает данные, а сохраняет путь назад. В знаке это показано одной линией: она идёт вверх, служит перекладиной буквы «А» и возвращается стрелой, выходя за левую ногу. Это не круговая стрелка обновления, а разворот внутри самой буквы; в вордмарке знак занимает место заглавной «А», поэтому имя и обратимость неразделимы. Направление уместно для технической документации, панелей управления, API-справочников и продуктовых команд, которым важны ясность и предсказуемость.',
      palette: ['#10201B', '#EEF2ED', '#0E8F6C', '#9DB8AD'],
      fonts: 'Golos Text Variable · Onest Variable · JetBrains Mono Variable',
      markSvg: MARK_SVG.return
    },
    {
      id: 'thread',
      name: 'Нить',
      latin: 'THREAD',
      idea: 'Одна непрерывная нить заходит в петлю и выходит к бусине — один маркер на одну живую связь.',
      story: 'Нить не перечёркивает документ, а аккуратно обводит место, которое нужно сохранить. Свободный конец заходит в петлю, возвращается и заканчивается бусиной — тем самым стабильным маркером, который получает человек, организация или адрес. Петля напоминает и о письме от руки, и об узле связи; тёплая терракота на сливочной бумаге делает направление человечнее остальных, но антиква Literata и сдержанная вёрстка не дают ему стать инфантильным. Уместно в кадровых документах, резюме, договорах с людьми и сервисах, где важно подчеркнуть уважение к личному.',
      palette: ['#241A15', '#F5EEE2', '#B94A32', '#D6A05C'],
      fonts: 'Literata Variable · Onest Variable · JetBrains Mono Variable',
      markSvg: MARK_SVG.thread
    }
  ];

  /* ------------------------------------------------------------------ */
  /*  Темы                                                                */
  /* ------------------------------------------------------------------ */

  var MONO = {
    bg: '#FFFFFF',
    ink: '#0B0B0B',
    muted: '#404040',
    accent: '#0B0B0B',
    accentInk: '#FFFFFF',
    surface: '#FFFFFF',
    deep: '#0B0B0B',
    paper: '#FFFFFF',
    deepMuted: '#CFCFCF',
    deepAccent: '#FFFFFF',
    line: 'rgba(11,11,11,0.22)',
    deepLine: 'rgba(255,255,255,0.32)'
  };

  var THEMES = {
    redact: {
      light: {
        bg: '#F2EEE3', ink: '#14120F', muted: '#5F584D', accent: '#E8452A', accentInk: '#FFF6EC',
        surface: '#E9E2D3', deep: '#14120F', paper: '#F2EEE3', deepMuted: '#C9C0B1', deepAccent: '#FF6A4D',
        line: 'rgba(20,18,15,0.17)', deepLine: 'rgba(242,238,227,0.22)'
      },
      dark: {
        bg: '#14120F', ink: '#F2EEE3', muted: '#A79C8A', accent: '#FF5D3F', accentInk: '#14120F',
        surface: '#201C17', deep: '#0A0908', paper: '#F2EEE3', deepMuted: '#BDB3A2', deepAccent: '#FF6A4D',
        line: 'rgba(242,238,227,0.18)', deepLine: 'rgba(242,238,227,0.22)'
      },
      mono: MONO
    },
    bracket: {
      light: {
        bg: '#EDF1EE', ink: '#0C1B2A', muted: '#52677A', accent: '#2447E8', accentInk: '#F6F8FF',
        surface: '#E2E9E6', deep: '#0C1B2A', paper: '#EDF1EE', deepMuted: '#A9BED0', deepAccent: '#8FA6FF',
        line: 'rgba(12,27,42,0.16)', deepLine: 'rgba(237,241,238,0.2)'
      },
      dark: {
        bg: '#08141F', ink: '#E9F0EE', muted: '#90A7B8', accent: '#7E97FF', accentInk: '#07111D',
        surface: '#102334', deep: '#050E17', paper: '#E9F0EE', deepMuted: '#9AB1C4', deepAccent: '#8FA6FF',
        line: 'rgba(233,240,238,0.17)', deepLine: 'rgba(233,240,238,0.18)'
      },
      mono: MONO
    },
    slit: {
      light: {
        bg: '#F3ECDD', ink: '#17130E', muted: '#6B5D49', accent: '#D7A441', accentInk: '#1A140B',
        surface: '#EAE1CE', deep: '#100C08', paper: '#F3ECDD', deepMuted: '#C8B9A2', deepAccent: '#E6B45B',
        line: 'rgba(23,19,14,0.18)', deepLine: 'rgba(243,236,221,0.2)'
      },
      dark: {
        bg: '#16120D', ink: '#F2E9D6', muted: '#B2A187', accent: '#E6B45B', accentInk: '#1A130A',
        surface: '#221C15', deep: '#0B0806', paper: '#F2E9D6', deepMuted: '#C7B79E', deepAccent: '#E6B45B',
        line: 'rgba(242,233,214,0.17)', deepLine: 'rgba(242,233,214,0.2)'
      },
      mono: MONO
    },
    'return': {
      light: {
        bg: '#EEF2ED', ink: '#10201B', muted: '#51685F', accent: '#0A7A5D', accentInk: '#F3FBF8',
        surface: '#E2EAE4', deep: '#0D1D18', paper: '#EEF2ED', deepMuted: '#AEC4B9', deepAccent: '#2FCB9B',
        line: 'rgba(16,32,27,0.16)', deepLine: 'rgba(238,242,237,0.2)'
      },
      dark: {
        bg: '#0B1A15', ink: '#E9F2EC', muted: '#90AA9D', accent: '#2FCB9B', accentInk: '#06231A',
        surface: '#132A22', deep: '#06110E', paper: '#E9F2EC', deepMuted: '#A0B9AD', deepAccent: '#2FCB9B',
        line: 'rgba(233,242,236,0.17)', deepLine: 'rgba(233,242,236,0.18)'
      },
      mono: MONO
    },
    thread: {
      light: {
        bg: '#F5EEE2', ink: '#241A15', muted: '#6D5B4D', accent: '#B94A32', accentInk: '#FFF7EE',
        surface: '#EDE3D3', deep: '#241A15', paper: '#F5EEE2', deepMuted: '#D0BFB0', deepAccent: '#E27C60',
        line: 'rgba(36,26,21,0.16)', deepLine: 'rgba(245,238,226,0.2)'
      },
      dark: {
        bg: '#1D1612', ink: '#F3E8D7', muted: '#B5A392', accent: '#E27C60', accentInk: '#22120D',
        surface: '#2A211B', deep: '#110C09', paper: '#F3E8D7', deepMuted: '#CDBCAD', deepAccent: '#E27C60',
        line: 'rgba(243,232,215,0.17)', deepLine: 'rgba(243,232,215,0.2)'
      },
      mono: MONO
    }
  };

  /* ------------------------------------------------------------------ */
  /*  Общие фрагменты разметки                                            */
  /* ------------------------------------------------------------------ */

  function swatches(logo) {
    var names = META[logo.id].paletteNames;

    return '<div class="ls-swatches">' + logo.palette.map(function (hex, index) {
      return '<div class="ls-swatch">' +
        '<span class="ls-chip" style="background:' + hex + '"></span>' +
        '<span class="ls-sname">' + names[index] + '</span>' +
        '<span class="ls-shex">' + hex + '</span>' +
        '</div>';
    }).join('') + '</div>';
  }

  function versionTiles(items) {
    return '<div class="ls-vgrid">' + items.map(function (item) {
      return '<div class="ls-vitem">' +
        '<div class="ls-vtile" data-tone="' + item.tone + '" style="background:' + item.bg + ';color:' + item.ink + ';--ls-accent:' + item.accent + '">' +
        svgWrap({}, item.art) +
        '</div>' +
        '<p class="ls-vcap">' + item.caption + '</p>' +
        '</div>';
    }).join('') + '</div>';
  }

  function guideList(id) {
    var meta = META[id];

    return '<dl class="ls-guide-list">' + meta.fontsGuide.map(function (row) {
      var text = row[1] || meta.context;

      return '<div><dt>' + row[0] + '</dt><dd>' + text + '</dd></div>';
    }).join('') + '</dl>';
  }

  /* ------------------------------------------------------------------ */
  /*  REDACT · Вымарка                                                    */
  /* ------------------------------------------------------------------ */

  function renderRedact(logo) {
    var tiles = versionTiles([
      { tone: 'light', bg: '#F2EEE3', ink: '#14120F', accent: '#E8452A', caption: 'Светлая · бумага и чернила', art: redactArt('ls-accent-fill') },
      { tone: 'dark', bg: '#14120F', ink: '#F2EEE3', accent: '#FF5D3F', caption: 'Тёмная · инверсия', art: redactArt('ls-accent-fill') },
      { tone: 'mono', bg: '#FFFFFF', ink: '#0B0B0B', accent: '#0B0B0B', caption: 'Монохром · один цвет', art: redactArt('ls-accent-fill') }
    ]);

    return '' +
      '<article class="ls-page ls-rd">' +
        '<header class="rd-mast">' +
          '<span class="rd-mast-brand">Анонимайзер</span>' +
          '<span class="rd-mast-mid">Знак 01 · Вымарка</span>' +
          '<span>Redact</span>' +
        '</header>' +

        '<section class="rd-hero" aria-label="Основной логотип «Вымарка»">' +
          '<p class="rd-kicker">Обратимое обезличивание документов</p>' +
          '<h2 class="rd-word" aria-label="Анонимайзер">' +
            svgWrap({ cls: 'rd-init', viewBox: TIGHT.redact }, redactArt('rd-bar')) +
            '<span aria-hidden="true">НОНИМАЙЗЕР</span>' +
          '</h2>' +
          '<div class="rd-latin" aria-label="Anonymizer">' +
            svgWrap({ cls: 'rd-init', viewBox: TIGHT.redact }, redactArt('rd-bar')) +
            '<span aria-hidden="true">NONYMIZER</span>' +
          '</div>' +
          '<div class="rd-hero-foot">' +
            '<p class="rd-lead">Перекладина буквы «А» вырастает в цензурную плашку: знак читается и как буква, и как вымарка — без метафор и щитов.</p>' +
            '<dl class="rd-facts">' +
              '<div><dt>Основа</dt><dd>Буква «А» и полоса</dd></div>' +
              '<div><dt>Принцип</dt><dd>Скрытое обозначено, а не замазано</dd></div>' +
              '<div><dt>Цвет</dt><dd>Один акцент — маркер</dd></div>' +
            '</dl>' +
          '</div>' +
        '</section>' +

        '<section class="rd-print" aria-label="Знак отдельно">' +
          '<div class="rd-print-mark">' +
            svgWrap({ cls: 'rd-print-svg', viewBox: TIGHT.redact }, redactArt('rd-bar')) +
          '</div>' +
          '<div class="rd-print-copy">' +
            '<p class="ls-micro">Знак отдельно</p>' +
            '<h3>Один знак, две роли</h3>' +
            '<p>Буква «А» держит форму и треугольный просвет, а полоса маркера выходит за её пределы. Силуэт читается с 24 пикселей, а в одном цвете знак работает как печатный оттиск: просвет — это бумага, а не белая краска.</p>' +
            '<dl class="rd-specs">' +
              '<div><dt>На 24 px</dt><dd>Буква и плашка различимы</dd></div>' +
              '<div><dt>Плашка</dt><dd>8,4 из 48 единиц сетки</dd></div>' +
              '<div><dt>Один цвет</dt><dd>Форма держится без акцента</dd></div>' +
            '</dl>' +
          '</div>' +
        '</section>' +

        '<section class="rd-versions" aria-label="Версии знака">' +
          '<p class="rd-micro ls-micro">Версии</p>' +
          tiles +
        '</section>' +

        '<section class="rd-apps" aria-label="Малый размер">' +
          '<div class="rd-apps-copy">' +
            '<p class="rd-micro ls-micro">Малый размер</p>' +
            '<h3>С 24 пикселей — всё ещё буква</h3>' +
            '<p>Плотная плашка не сливается с ногами «А» и не требует второго цвета: в фавиконе, на вкладке и в аватаре знак остаётся собой.</p>' +
          '</div>' +
          '<div class="rd-apps-board">' +
            '<div class="rd-tab">' +
              '<span class="rd-tab-mark">' + mark('redact', 18) + '</span>' +
              '<span>Анонимайзер</span>' +
            '</div>' +
            '<div class="rd-appicon" role="img" aria-label="Иконка приложения: 48 пикселей">' + mark('redact', 30) + '</div>' +
            '<div class="rd-sizes" aria-label="Знак в размерах 24, 32 и 48 пикселей">' +
              '<div class="rd-size"><span class="rd-size-mark">' + mark('redact', 24) + '</span><span>24 px</span></div>' +
              '<div class="rd-size"><span class="rd-size-mark">' + mark('redact', 32) + '</span><span>32 px</span></div>' +
              '<div class="rd-size"><span class="rd-size-mark">' + mark('redact', 48) + '</span><span>48 px</span></div>' +
            '</div>' +
          '</div>' +
        '</section>' +

        '<section class="rd-story" aria-label="Идея и история">' +
          '<div>' +
            '<p class="rd-micro ls-micro">Идея</p>' +
            '<p class="rd-idea">' + logo.idea + '</p>' +
          '</div>' +
          '<div class="rd-story-body">' +
            '<p>' + logo.story + '</p>' +
          '</div>' +
        '</section>' +

        '<section class="rd-spec" aria-label="Палитра, шрифты и контекст">' +
          '<div>' +
            '<p class="rd-micro ls-micro">Палитра<span class="ls-mono-note"> · одноцветные пробы</span></p>' +
            swatches(logo) +
          '</div>' +
          '<div>' +
            '<p class="rd-micro ls-micro">Шрифты и контекст</p>' +
            guideList('redact') +
          '</div>' +
        '</section>' +

        '<footer class="ls-foot">' +
          '<span>Анонимайзер · студия знака</span>' +
          '<span>01 / 05 · Вымарка — REDACT</span>' +
        '</footer>' +
      '</article>';
  }

  /* ------------------------------------------------------------------ */
  /*  Общие фрагменты: малый размер, подписи, история, спецификация        */
  /* ------------------------------------------------------------------ */

  function tabMock(id, size) {
    return '<div class="ls-tab"><span class="ls-tab-mark">' + mark(id, size || 18) + '</span><span>Анонимайзер</span></div>';
  }

  function sizesRow(id) {
    return '<div class="ls-sizes" aria-label="Знак в размерах 24, 32 и 48 пикселей">' +
      [24, 32, 48].map(function (n) {
        return '<div class="ls-size"><span class="ls-size-mark">' + mark(id, n) + '</span><span>' + n + ' px</span></div>';
      }).join('') +
      '</div>';
  }

  function appIcon(id, size) {
    return '<div class="ls-appicon" role="img" aria-label="Иконка приложения: 48 пикселей">' + mark(id, size) + '</div>';
  }

  function foot(no, name, latin) {
    return '<footer class="ls-foot"><span>Анонимайзер · студия знака</span><span>' + no + ' / 05 · ' + name + ' — ' + latin + '</span></footer>';
  }

  function storySection(logo, pre) {
    return '<section class="' + pre + '-story" aria-label="Идея и история">' +
      '<div class="' + pre + '-story-lead"><p class="ls-micro">Идея</p><p class="' + pre + '-idea">' + logo.idea + '</p></div>' +
      '<div class="' + pre + '-story-body"><p>' + logo.story + '</p></div>' +
      '</section>';
  }

  function specSection(id, logo, pre) {
    return '<section class="' + pre + '-spec" aria-label="Палитра, шрифты и контекст">' +
      '<div><p class="ls-micro">Палитра<span class="ls-mono-note"> · одноцветные пробы</span></p>' + swatches(logo) + '</div>' +
      '<div><p class="ls-micro">Шрифты и контекст</p>' + guideList(id) + '</div>' +
      '</section>';
  }

  /* ------------------------------------------------------------------ */
  /*  BRACKET · Скобки                                                    */
  /* ------------------------------------------------------------------ */

  function bracketGlyph(side) {
    var d = side === 'open'
      ? 'M9.2 0H0v35.6h9.2v-5.4H5.4V5.4h3.8Z'
      : 'M0 0h9.2v35.6H0v-5.4h3.8V5.4H0Z';

    return '<svg class="br-brk" viewBox="0 0 9.2 35.6" aria-hidden="true" focusable="false"><path fill="currentColor" d="' + d + '"/></svg>';
  }

  function renderBracket(logo) {
    var tiles = versionTiles([
      { tone: 'light', bg: '#EDF1EE', ink: '#0C1B2A', accent: '#2447E8', caption: 'Светлая · бумага', art: bracketArt('ls-accent-fill') },
      { tone: 'dark', bg: '#0A1826', ink: '#E9F0EE', accent: '#7E97FF', caption: 'Тёмная · ночь', art: bracketArt('ls-accent-fill') },
      { tone: 'mono', bg: '#FFFFFF', ink: '#0B0B0B', accent: '#0B0B0B', caption: 'Монохром · один цвет', art: bracketArt('ls-accent-fill') }
    ]);

    return '' +
      '<article class="ls-page ls-br">' +
        '<header class="br-mast">' +
          '<span class="br-mast-brand">Анонимайзер</span>' +
          '<span class="br-mast-mid">Знак 02 · Скобки</span>' +
          '<span>Bracket</span>' +
        '</header>' +
        '<section class="br-hero" aria-label="Основной логотип «Скобки»">' +
          '<p class="br-note">Личное — внутри скобок</p>' +
          '<h2 class="br-lockup" aria-label="Анонимайзер">' +
            '<span class="br-lock-line" aria-hidden="true">' + bracketGlyph('open') + '<span class="br-first">А</span>' + bracketGlyph('close') + '<span>нонимайзер</span></span>' +
          '</h2>' +
          '<div class="br-latin" aria-label="Anonymizer">' +
            '<span class="br-lock-line" aria-hidden="true">' + bracketGlyph('open') + '<span class="br-first">A</span>' + bracketGlyph('close') + '<span>nonymizer</span></span>' +
          '</div>' +
          '<p class="br-creed"><span>Один маркер</span><i aria-hidden="true"></i><span>Две скобки</span><i aria-hidden="true"></i><span>Ноль лишнего</span></p>' +
        '</section>' +

        '<section class="br-sign" aria-label="Знак отдельно">' +
          '<div class="br-plate-col">' +
            '<div class="br-plate">' +
              '<div class="br-plate-mark" role="img" aria-label="Знак «Скобки»: квадратные скобки удерживают точку-маркер">' + svgWrap({ cls: 'br-mark' }, bracketArt('br-acc')) + '</div>' +
            '</div>' +
            '<p class="br-plate-cap">48 × 48 · штрих 5,4 · точка Ø 10,4</p>' +
          '</div>' +
          '<div class="br-sign-copy">' +
            '<p class="ls-micro br-label">Знак</p>' +
            '<h3>Скобки держат, точка обозначает.</h3>' +
            '<p>Внутри скобок нет ни лица, ни подписи — только одна плотная точка. Этого достаточно, чтобы знак читался в 24 пикселя и оставался честным: личное очерчено, а не спрятано за декорацией.</p>' +
            '<ul class="br-points">' +
              '<li><span>01</span><p>Скобки — граница: всё, что внутри, принадлежит только этому месту.</p></li>' +
              '<li><span>02</span><p>Точка — маркер: один человек, организация или адрес получают один знак.</p></li>' +
              '<li><span>03</span><p>В имени скобки смыкаются вокруг первой буквы — знак и слово становятся одной формулой.</p></li>' +
            '</ul>' +
          '</div>' +
        '</section>' +

        '<section class="br-band" aria-label="Версии и малый размер">' +
          '<div class="br-band-left">' +
            '<p class="ls-micro">Версии</p>' +
            '<h3>Один контейнер, три оттиска</h3>' +
            tiles +
          '</div>' +
          '<div class="br-band-right">' +
            '<p class="ls-micro">Малый размер</p>' +
            tabMock('bracket', 18) +
            '<div class="br-band-row">' +
              appIcon('bracket', 29) +
              sizesRow('bracket') +
            '</div>' +
            '<p class="br-band-note">На тёмном фоне скобки светлеют до ультрамарина, точка остаётся бумажной. В одном цвете знак держится на одних пропорциях.</p>' +
          '</div>' +
        '</section>' +

        storySection(logo, 'br') +
        specSection('bracket', logo, 'br') +
        foot('02', 'Скобки', 'BRACKET') +
      '</article>';
  }

  /* ------------------------------------------------------------------ */
  /*  SLIT · Просвет                                                      */
  /* ------------------------------------------------------------------ */

  function slitO() {
    return svgWrap({ cls: 'sl-o' }, slitArt());
  }

  function renderSlit(logo) {
    var tiles = versionTiles([
      { tone: 'light', bg: '#F3ECDD', ink: '#17130E', accent: '#D7A441', caption: 'Светлая · слоновая кость', art: slitArt() },
      { tone: 'dark', bg: '#0D0A07', ink: '#F2E9D6', accent: '#E6B45B', caption: 'Тёмная · ночной просвет', art: slitArt() },
      { tone: 'mono', bg: '#FFFFFF', ink: '#0B0B0B', accent: '#0B0B0B', caption: 'Монохром · один цвет', art: slitArt() }
    ]);

    return '' +
      '<article class="ls-page ls-sl">' +
        '<header class="sl-mast">' +
          '<span class="sl-mast-brand">Анонимайзер</span>' +
          '<span class="sl-mast-mid">Знак 03 · Просвет</span>' +
          '<span>Slit</span>' +
        '</header>' +
        '<section class="sl-hero" aria-label="Основной логотип «Просвет»">' +
          '<h2 class="sl-word" aria-label="Анонимайзер"><span class="sl-line" aria-hidden="true"><span>Ан</span>' + slitO() + '<span>нимайзер</span></span></h2>' +
          '<div class="sl-sub">' +
            '<p class="sl-epigraph">Видно ровно то, что нужно<span class="sl-dot" aria-hidden="true">.</span></p>' +
            '<div class="sl-latin" aria-label="Anonymizer"><span class="sl-line" aria-hidden="true"><span>An</span>' + slitO() + '<span>nymizer</span></span></div>' +
          '</div>' +
        '</section>' +

        '<section class="sl-editorial" aria-label="Идея и знак">' +
          '<div class="sl-story-col">' +
            '<p class="ls-micro">01 · Идея</p>' +
            '<p class="sl-idea">' + logo.idea + '</p>' +
            '<p class="sl-story">' + logo.story + '</p>' +
          '</div>' +
          '<figure class="sl-figure">' +
            '<div class="sl-beamwrap">' +
              '<span class="sl-beam" aria-hidden="true"></span>' +
              svgWrap({ cls: 'sl-figure-mark' }, slitArt()) +
            '</div>' +
            '<figcaption class="sl-figcap"><span>Просвет 8,4 / 48</span><span>На 24 px — 4,2 px</span></figcaption>' +
          '</figure>' +
        '</section>' +

        '<section class="sl-night" aria-label="Версии и малый размер">' +
          '<div class="sl-night-copy">' +
            '<p class="ls-micro">02 · Тень</p>' +
            '<h3>Тот же знак в темноте</h3>' +
            '<p>В инверсии круг становится светом, а щель — тенью. Знак не теряет ни одного края, а свет по-прежнему проходит сквозь него.</p>' +
          '</div>' +
          '<div class="sl-night-board">' +
            tiles +
            '<div class="sl-night-apps">' +
              tabMock('slit', 18) +
              appIcon('slit', 29) +
              sizesRow('slit') +
            '</div>' +
          '</div>' +
        '</section>' +

        specSection('slit', logo, 'sl') +
        foot('03', 'Просвет', 'SLIT') +
      '</article>';
  }

  /* ------------------------------------------------------------------ */
  /*  RETURN · Возврат                                                    */
  /* ------------------------------------------------------------------ */

  function returnInitial(cls) {
    return svgWrap({ cls: cls, viewBox: TIGHT.ret }, returnArt(true));
  }

  function renderReturn(logo) {
    var tiles = versionTiles([
      { tone: 'light', bg: '#EEF2ED', ink: '#10201B', accent: '#0A7A5D', caption: 'Светлая · туман и хвоя', art: returnArt(true) },
      { tone: 'dark', bg: '#0B1B16', ink: '#E9F2EC', accent: '#2FCB9B', caption: 'Тёмная · ночная смена', art: returnArt(true) },
      { tone: 'mono', bg: '#FFFFFF', ink: '#0B0B0B', accent: '#0B0B0B', caption: 'Монохром · один цвет', art: returnArt(true) }
    ]);

    return '' +
      '<article class="ls-page ls-rt">' +
        '<header class="rt-mast">' +
          '<div class="rt-stamp"><span class="rt-stamp-no">04</span><span class="rt-stamp-text"><b>Возврат</b><i>Return</i></span></div>' +
          '<span class="rt-mast-note">Анонимайзер · знак обратимости</span>' +
        '</header>' +
        '<section class="rt-hero" aria-label="Основной логотип «Возврат»">' +
          '<h2 class="rt-word" aria-label="Анонимайзер">' + returnInitial('rt-init') + '<span aria-hidden="true">нонимайзер</span></h2>' +
          '<div class="rt-latin" aria-label="Anonymizer">' + returnInitial('rt-init') + '<span aria-hidden="true">nonymizer</span></div>' +
          '<div class="rt-steps">' +
            '<div class="rt-step"><span class="rt-step-no">01</span><h3>Скрыть</h3><p>Находка превращается в маркер, а документ сохраняет свой формат.</p></div>' +
            '<div class="rt-step"><span class="rt-step-no">02</span><h3>Сохранить</h3><p>Одна сущность получает один стабильный маркер и связь с оригиналом.</p></div>' +
            '<div class="rt-step"><span class="rt-step-no">03</span><h3>Вернуть</h3><p>После ответа ИИ маркеры снова становятся именами, телефонами и ИНН.</p></div>' +
          '</div>' +
        '</section>' +

        '<section class="rt-pass" aria-label="Знак отдельно">' +
          '<div class="rt-pass-mark">' + svgWrap({ cls: 'rt-bigmark', viewBox: TIGHT.ret }, returnArt(true)) + '</div>' +
          '<div class="rt-pass-copy">' +
            '<p class="ls-micro">Знак</p>' +
            '<h3>Разворот на перекладине</h3>' +
            '<p>Верх и левая нога — буква «А». Правая нога поднимается к перекладине, перекладина становится стрелой и уходит влево. Одна линия, один разворот, ни одной лишней детали.</p>' +
            '<ul class="rt-legend">' +
              '<li><span class="rt-key">Буква</span><p>Силуэт «А» узнаётся с 24 пикселей.</p></li>' +
              '<li><span class="rt-key">Стрела</span><p>Возврат встроен в перекладину, а не добавлен рядом.</p></li>' +
              '<li><span class="rt-key">Цвет</span><p>Изумрудный путь — возврат; всё остальное — хвоя и туман.</p></li>' +
            '</ul>' +
          '</div>' +
        '</section>' +

        '<section class="rt-board" aria-label="Версии и малый размер">' +
          '<div class="rt-board-left">' +
            '<p class="ls-micro">Версии</p>' +
            tiles +
          '</div>' +
          '<div class="rt-board-right">' +
            '<p class="ls-micro">Малый размер</p>' +
            '<div class="rt-apps">' + tabMock('return', 18) + appIcon('return', 29) + sizesRow('return') + '</div>' +
            '<p class="rt-board-note">На 24 пикселях стрела читается как срез перекладины, а силуэт «А» остаётся без изменений.</p>' +
          '</div>' +
        '</section>' +

        storySection(logo, 'rt') +
        specSection('return', logo, 'rt') +
        foot('04', 'Возврат', 'RETURN') +
      '</article>';
  }

  /* ------------------------------------------------------------------ */
  /*  THREAD · Нить                                                       */
  /* ------------------------------------------------------------------ */

  function threadLoop(cls) {
    return svgWrap({ cls: cls || 'th-loop' }, threadArt('th-bead ls-accent-fill'));
  }

  function renderThread(logo) {
    var tiles = versionTiles([
      { tone: 'light', bg: '#F5EEE2', ink: '#241A15', accent: '#B94A32', caption: 'Светлая · сливки и кофе', art: threadArt('ls-accent-fill') },
      { tone: 'dark', bg: '#1D1612', ink: '#F3E8D7', accent: '#E27C60', caption: 'Тёмная · тёплый вечер', art: threadArt('ls-accent-fill') },
      { tone: 'mono', bg: '#FFFFFF', ink: '#0B0B0B', accent: '#0B0B0B', caption: 'Монохром · один цвет', art: threadArt('ls-accent-fill') }
    ]);

    return '' +
      '<article class="ls-page ls-th">' +
        '<header class="th-mast"><span class="th-mast-brand">Анонимайзер</span><span class="th-mast-mid">Знак 05 · Нить</span><span>Thread</span></header>' +
        '<div class="th-rail">' +
          '<section class="th-hero" aria-label="Основной логотип «Нить»">' +
            '<h2 class="th-lockup" aria-label="Анонимайзер">' + threadLoop('th-loop') + '<span aria-hidden="true">Анонимайзер</span></h2>' +
            '<div class="th-latin" aria-label="Anonymizer">' + threadLoop('th-loop th-loop-sm') + '<span aria-hidden="true">Anonymizer</span></div>' +
            '<div class="th-hero-foot">' +
              '<p class="th-lead">Ничего не вычёркивать наглухо: одна нить обводит личное, а бусина становится его стабильным маркером.</p>' +
              '<p class="th-epigraph">Человек остаётся в уравнении.</p>' +
            '</div>' +
          '</section>' +

          '<section class="th-sec th-story" aria-label="Идея и история">' +
            '<p class="ls-micro">Идея</p>' +
            '<p class="th-idea">' + logo.idea + '</p>' +
            '<p class="th-story-text">' + logo.story + '</p>' +
          '</section>' +

          '<section class="th-sec th-mark" aria-label="Знак отдельно">' +
            '<p class="ls-micro">Знак</p>' +
            '<div class="th-panel">' +
              '<div class="th-panel-mark" role="img" aria-label="Знак «Нить»: петля, переходящая в бусину">' + svgWrap({ cls: 'th-panel-svg' }, threadArt('ls-accent-fill')) + '</div>' +
              '<div class="th-panel-copy">' +
                '<h3>Петля, бусина, продолжение</h3>' +
                '<p>Свободный конец заходит в петлю и выходит к бусине — знаку одной сущности. Бусина может быть единственным цветовым акцентом: нить остаётся серьёзной, а маркер — заметным.</p>' +
                '<p class="th-spec-line">Штрих 4,6 · бусина Ø 9,2 · поле 8</p>' +
              '</div>' +
            '</div>' +
          '</section>' +

          '<section class="th-sec th-versions" aria-label="Версии знака">' +
            '<p class="ls-micro">Версии</p>' +
            tiles +
          '</section>' +

          '<section class="th-sec th-apps" aria-label="Малый размер">' +
            '<p class="ls-micro">Малый размер</p>' +
            '<div class="th-apps-grid">' +
              '<div>' +
                '<h3>Петля не сливается в точку</h3>' +
                '<p>Даже на 24 пикселях видны и петля, и бусина: знак можно оставить в одном цвете или подчеркнуть маркер терракотой.</p>' +
              '</div>' +
              '<div class="th-apps-row">' + tabMock('thread', 18) + appIcon('thread', 29) + sizesRow('thread') + '</div>' +
            '</div>' +
          '</section>' +

          '<section class="th-sec th-spec" aria-label="Палитра, шрифты и контекст">' +
            '<div><p class="ls-micro">Палитра<span class="ls-mono-note"> · одноцветные пробы</span></p>' + swatches(logo) + '</div>' +
            '<div><p class="ls-micro">Шрифты и контекст</p>' + guideList('thread') + '</div>' +
          '</section>' +
        '</div>' +
        foot('05', 'Нить', 'THREAD') +
      '</article>';
  }

  /* ------------------------------------------------------------------ */
  /*  Сборка пакета                                                       */
  /* ------------------------------------------------------------------ */

  var BUILDERS = {
    redact: renderRedact,
    bracket: renderBracket,
    slit: renderSlit,
    'return': renderReturn,
    thread: renderThread
  };

  function themeDecls(c) {
    return '--ls-bg:' + c.bg + ';--ls-ink:' + c.ink + ';--ls-muted:' + c.muted + ';--ls-accent:' + c.accent +
      ';--ls-accent-ink:' + c.accentInk + ';--ls-surface:' + c.surface + ';--ls-deep:' + c.deep +
      ';--ls-paper:' + c.paper + ';--ls-deep-muted:' + c.deepMuted + ';--ls-deep-accent:' + c.deepAccent +
      ';--ls-line:' + c.line + ';--ls-deep-line:' + c.deepLine;
  }

  function themeStyle(id, theme) {
    var set = THEMES[id] && THEMES[id][theme];

    return themeDecls(set || THEMES.redact.light);
  }

  /* Запасные значения тем в CSS: работают, даже если оболочка снимет style. */
  function themeVarsCss() {
    var themeNames = ['light', 'dark', 'mono'];

    return Object.keys(THEMES).map(function (id) {
      return themeNames.map(function (theme) {
        return '.logo-studio .logo-theme.logo-theme-' + theme + '.ls-' + id + '{' + themeDecls(THEMES[id][theme]) + '}';
      }).join('\n');
    }).join('\n');
  }

  function findLogo(logoId) {
    var i;

    for (i = 0; i < LOGOS.length; i += 1) {
      if (LOGOS[i].id === logoId) {
        return LOGOS[i];
      }
    }

    return LOGOS[0];
  }

  function render(logoId, theme) {
    var logo = findLogo(logoId);
    var safeTheme = theme === 'dark' || theme === 'mono' ? theme : 'light';
    var builder = BUILDERS[logo.id];

    if (!builder) {
      return '';
    }

    return '<div class="logo-theme logo-theme-' + safeTheme + ' ls-' + logo.id + '" data-logo="' + logo.id + '" data-theme="' + safeTheme + '" style="' + themeStyle(logo.id, safeTheme) + '">' +
      builder(logo) +
      '</div>';
  }

  /* ------------------------------------------------------------------ */
  /*  Стили                                                               */
  /* ------------------------------------------------------------------ */

  var BASE_CSS = `
/* ===== База студии ===== */
.logo-studio .logo-theme {
  container-type: inline-size;
  position: relative;
  overflow: hidden;
  margin: 0;
  background: var(--ls-bg);
  color: var(--ls-ink);
  font-family: 'Onest Variable', 'Golos Text Variable', system-ui, -apple-system, 'Segoe UI', sans-serif;
  font-size: 16px;
  font-weight: 400;
  line-height: 1.5;
  text-align: left;
  -webkit-font-smoothing: antialiased;
  text-rendering: optimizeLegibility;
  font-synthesis: none;
}
.logo-studio .logo-theme *,
.logo-studio .logo-theme *::before,
.logo-studio .logo-theme *::after { box-sizing: border-box; }
.logo-studio .logo-theme h2,
.logo-studio .logo-theme h3,
.logo-studio .logo-theme p,
.logo-studio .logo-theme figure,
.logo-studio .logo-theme dl,
.logo-studio .logo-theme dt,
.logo-studio .logo-theme dd,
.logo-studio .logo-theme ul,
.logo-studio .logo-theme li { margin: 0; padding: 0; }
.logo-studio .logo-theme ul { list-style: none; }
.logo-studio .logo-theme svg { display: inline-block; }
.logo-studio .ls-page { position: relative; padding-left: var(--ls-pad); padding-right: var(--ls-pad); --ls-pad: clamp(20px, 4.6cqw, 64px); }
.logo-studio .ls-micro { font-family: 'JetBrains Mono Variable', ui-monospace, 'SFMono-Regular', Consolas, monospace; font-size: 12px; line-height: 1.4; font-weight: 500; letter-spacing: 0.12em; text-transform: uppercase; color: var(--ls-muted); }
.logo-studio .ls-mono-note { display: none; }
.logo-studio .logo-theme-mono .ls-mono-note { display: inline; }
.logo-studio .ls-accent-fill { fill: var(--ls-accent); }
.logo-studio .ls-foot { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 20px; padding: 16px 0 24px; border-top: 1.5px solid var(--ls-ink); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; font-weight: 500; letter-spacing: 0.06em; text-transform: uppercase; color: var(--ls-muted); }

/* Версии: общая доска */
.logo-studio .ls-vgrid { display: grid; grid-template-columns: 1.08fr 1.08fr 0.84fr; gap: clamp(10px, 1.4cqw, 18px); }
.logo-studio .ls-vitem { min-width: 0; }
.logo-studio .ls-vtile { display: flex; align-items: center; justify-content: center; min-height: clamp(150px, 19cqw, 230px); border-radius: 4px; }
.logo-studio .ls-vtile[data-tone='light'], .logo-studio .ls-vtile[data-tone='mono'] { box-shadow: inset 0 0 0 1px rgba(11, 11, 11, 0.12); }
.logo-studio .ls-vtile[data-tone='dark'] { box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.12); }
.logo-studio .ls-vtile svg { width: clamp(54px, 6.4cqw, 82px); height: auto; }
.logo-studio .ls-vcap { margin-top: 10px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.45; font-weight: 500; letter-spacing: 0.05em; text-transform: uppercase; color: var(--ls-muted); }
.logo-studio .logo-theme-mono .ls-vtile[data-tone='light'],
.logo-studio .logo-theme-mono .ls-vtile[data-tone='mono'] { background: #FFFFFF !important; color: #0B0B0B !important; --ls-accent: #0B0B0B !important; box-shadow: inset 0 0 0 1px rgba(11, 11, 11, 0.3) !important; }
.logo-studio .logo-theme-mono .ls-vtile[data-tone='dark'] { background: #0B0B0B !important; color: #FFFFFF !important; --ls-accent: #FFFFFF !important; box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.2) !important; }

/* Палитра: общая раскладка */
.logo-studio .ls-swatches { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: clamp(8px, 1.2cqw, 14px); }
.logo-studio .ls-swatch { display: flex; flex-direction: column; min-width: 0; }
.logo-studio .ls-chip { display: block; height: clamp(52px, 6.2cqw, 82px); border: 1px solid var(--ls-line); }
.logo-studio .ls-sname { margin-top: 8px; font-size: clamp(13px, 1.15cqw, 14px); line-height: 1.3; font-weight: 600; overflow-wrap: anywhere; }
.logo-studio .ls-shex { margin-top: 2px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; letter-spacing: 0.03em; color: var(--ls-muted); }
.logo-studio .logo-theme-mono .ls-chip { background-color: #FFFFFF !important; background-image: none !important; border-color: #0B0B0B !important; }
.logo-studio .logo-theme-mono .ls-swatch:nth-child(1) .ls-chip { background: #0B0B0B !important; }
.logo-studio .logo-theme-mono .ls-swatch:nth-child(2) .ls-chip { background: #FFFFFF !important; }
.logo-studio .logo-theme-mono .ls-swatch:nth-child(3) .ls-chip { background: repeating-linear-gradient(135deg, #0B0B0B 0, #0B0B0B 2.5px, #FFFFFF 2.5px, #FFFFFF 6px) !important; }
.logo-studio .logo-theme-mono .ls-swatch:nth-child(4) .ls-chip { background: repeating-linear-gradient(135deg, #0B0B0B 0, #0B0B0B 1px, #FFFFFF 1px, #FFFFFF 6px) !important; }

/* Рекомендации: общий список */
.logo-studio .ls-guide-list { display: grid; gap: 14px; }
.logo-studio .ls-guide-list dt { margin-bottom: 4px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; font-weight: 500; letter-spacing: 0.08em; text-transform: uppercase; color: var(--ls-muted); }
.logo-studio .ls-guide-list dd { font-size: clamp(15px, 1.35cqw, 17px); line-height: 1.52; color: var(--ls-ink); max-width: 56ch; }

/* ===== 01 · ВЫМАРКА ===== */
.logo-studio .ls-rd { font-family: 'Golos Text Variable', 'Onest Variable', system-ui, sans-serif; }
.logo-studio .ls-rd .rd-mast { display: flex; justify-content: space-between; align-items: baseline; gap: 10px 24px; padding: 22px 0 14px; border-bottom: 1.5px solid var(--ls-ink); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.3; font-weight: 500; letter-spacing: 0.09em; text-transform: uppercase; }
.logo-studio .ls-rd .rd-mast-brand { font-weight: 700; letter-spacing: 0.13em; }
.logo-studio .ls-rd .rd-mast-mid { color: var(--ls-muted); text-align: center; }
.logo-studio .ls-rd .rd-hero { padding-top: clamp(34px, 6.2cqw, 82px); padding-bottom: clamp(34px, 5.2cqw, 68px); }
.logo-studio .ls-rd .rd-kicker { display: flex; align-items: center; gap: 10px; margin-bottom: clamp(20px, 2.8cqw, 34px); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; font-weight: 500; letter-spacing: 0.12em; text-transform: uppercase; color: var(--ls-muted); }
.logo-studio .ls-rd .rd-kicker::before { content: ''; flex: none; width: 9px; height: 9px; background: var(--ls-accent); }
.logo-studio .ls-rd .rd-word { display: block; font-family: 'Oswald Variable', 'Arial Narrow', 'Liberation Sans Narrow', sans-serif; font-weight: 700; font-size: clamp(36px, 12.3cqw, 178px); line-height: 0.84; letter-spacing: -0.004em; white-space: nowrap; color: var(--ls-ink); }
.logo-studio .ls-rd .rd-init { display: inline-block; height: 0.813em; width: 0.993em; margin-right: 0.022em; vertical-align: baseline; overflow: visible; }
.logo-studio .ls-rd .rd-bar { fill: var(--ls-accent); }
.logo-studio .ls-rd .rd-latin { display: block; margin-top: clamp(12px, 1.7cqw, 24px); font-family: 'Oswald Variable', 'Arial Narrow', 'Liberation Sans Narrow', sans-serif; font-weight: 600; font-size: clamp(18px, 5cqw, 74px); line-height: 0.9; letter-spacing: 0.055em; white-space: nowrap; color: var(--ls-ink); }
.logo-studio .ls-rd .rd-latin .rd-init { margin-right: 0.012em; }
.logo-studio .ls-rd .rd-hero-foot { display: grid; grid-template-columns: minmax(0, 1.12fr) minmax(0, 0.88fr); gap: clamp(24px, 4.6cqw, 64px); align-items: start; margin-top: clamp(28px, 4.2cqw, 56px); padding-top: clamp(18px, 2.2cqw, 28px); border-top: 1px solid var(--ls-line); }
.logo-studio .ls-rd .rd-lead { max-width: 38ch; font-size: clamp(16px, 1.6cqw, 21px); line-height: 1.5; font-weight: 500; color: var(--ls-ink); }
.logo-studio .ls-rd .rd-facts { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: clamp(12px, 1.8cqw, 26px); }
.logo-studio .ls-rd .rd-facts dt { margin-bottom: 5px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.3; font-weight: 500; letter-spacing: 0.08em; text-transform: uppercase; color: var(--ls-muted); }
.logo-studio .ls-rd .rd-facts dd { font-size: clamp(13px, 1.25cqw, 15.5px); line-height: 1.4; font-weight: 500; color: var(--ls-ink); }
.logo-studio .ls-rd .rd-print { display: grid; grid-template-columns: minmax(0, 0.8fr) minmax(0, 1.2fr); gap: clamp(26px, 5cqw, 76px); align-items: center; margin-left: calc(-1 * var(--ls-pad)); margin-right: calc(-1 * var(--ls-pad)); padding: clamp(38px, 6.4cqw, 86px) var(--ls-pad); background: var(--ls-deep); color: var(--ls-paper); }
.logo-studio .ls-rd .rd-print-mark { display: flex; justify-content: center; color: var(--ls-paper); }
.logo-studio .ls-rd .rd-print-svg { width: clamp(148px, 22cqw, 264px); height: auto; }
.logo-studio .ls-rd .rd-print .rd-bar { fill: var(--ls-deep-accent); }
.logo-studio .ls-rd .rd-print .ls-micro { color: var(--ls-deep-accent); }
.logo-studio .ls-rd .rd-print h3 { margin-bottom: clamp(14px, 1.8cqw, 22px); font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 600; font-size: clamp(30px, 3.6cqw, 48px); line-height: 1.04; letter-spacing: 0.005em; text-transform: uppercase; color: var(--ls-paper); }
.logo-studio .ls-rd .rd-print p:not(.ls-micro) { max-width: 52ch; font-size: clamp(15.5px, 1.45cqw, 18px); line-height: 1.6; color: var(--ls-deep-muted); }
.logo-studio .ls-rd .rd-specs { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: clamp(14px, 2.4cqw, 34px); margin-top: clamp(22px, 2.8cqw, 34px); padding-top: clamp(16px, 2cqw, 24px); border-top: 1px solid var(--ls-deep-line); }
.logo-studio .ls-rd .rd-specs dt { margin-bottom: 5px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.3; font-weight: 500; letter-spacing: 0.08em; text-transform: uppercase; color: var(--ls-deep-accent); }
.logo-studio .ls-rd .rd-specs dd { font-size: clamp(13.5px, 1.3cqw, 15.5px); line-height: 1.45; font-weight: 500; color: var(--ls-paper); }
.logo-studio .ls-rd .rd-versions { padding-top: clamp(34px, 5.4cqw, 72px); padding-bottom: clamp(34px, 5.4cqw, 72px); }
.logo-studio .ls-rd .rd-micro { margin-bottom: 16px; }
.logo-studio .ls-rd .ls-vtile { border-radius: 3px; }
.logo-studio .ls-rd .rd-apps { display: grid; grid-template-columns: minmax(0, 0.86fr) minmax(0, 1.14fr); gap: clamp(24px, 4.4cqw, 64px); align-items: center; padding-top: clamp(34px, 5.2cqw, 68px); padding-bottom: clamp(34px, 5.2cqw, 68px); border-top: 1px solid var(--ls-line); }
.logo-studio .ls-rd .rd-apps h3 { margin-bottom: 12px; font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 600; font-size: clamp(26px, 2.9cqw, 38px); line-height: 1.08; letter-spacing: 0.005em; text-transform: uppercase; color: var(--ls-ink); }
.logo-studio .ls-rd .rd-apps-copy p:last-child { max-width: 44ch; font-size: clamp(15.5px, 1.4cqw, 17.5px); line-height: 1.58; color: var(--ls-muted); }
.logo-studio .ls-rd .rd-apps-board { display: flex; flex-wrap: wrap; align-items: center; gap: clamp(12px, 1.7cqw, 22px); }
.logo-studio .ls-rd .rd-tab { display: inline-flex; align-items: center; gap: 8px; padding: 11px 16px 10px 12px; border-radius: 10px 10px 4px 4px; background: var(--ls-surface); border: 1px solid var(--ls-line); font-family: 'Golos Text Variable', sans-serif; font-size: 13.5px; line-height: 1; font-weight: 500; color: var(--ls-ink); }
.logo-studio .ls-rd .rd-tab-mark { display: inline-flex; color: var(--ls-ink); }
.logo-studio .ls-rd .rd-appicon { display: inline-flex; align-items: center; justify-content: center; width: 48px; height: 48px; border-radius: 11px; background: var(--ls-accent); color: var(--ls-accent-ink); }
.logo-studio .ls-rd .rd-sizes { display: flex; align-items: flex-end; gap: clamp(8px, 1.1cqw, 14px); }
.logo-studio .ls-rd .rd-size { display: flex; flex-direction: column; align-items: center; gap: 8px; padding: 10px 11px 8px; border-radius: 6px; background: var(--ls-surface); border: 1px solid var(--ls-line); color: var(--ls-ink); }
.logo-studio .ls-rd .rd-size-mark { display: inline-flex; align-items: center; justify-content: center; }
.logo-studio .ls-rd .rd-size span:last-child { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1; color: var(--ls-muted); }
.logo-studio .ls-rd .rd-story { display: grid; grid-template-columns: minmax(0, 0.95fr) minmax(0, 1.05fr); gap: clamp(24px, 4.8cqw, 72px); padding-top: clamp(34px, 5.2cqw, 68px); padding-bottom: clamp(34px, 5.2cqw, 68px); border-top: 1px solid var(--ls-line); }
.logo-studio .ls-rd .rd-idea { font-family: 'Oswald Variable', 'Arial Narrow', sans-serif; font-weight: 500; font-size: clamp(24px, 2.85cqw, 40px); line-height: 1.14; letter-spacing: 0.002em; color: var(--ls-ink); text-wrap: balance; }
.logo-studio .ls-rd .rd-story-body p { max-width: 60ch; font-size: clamp(16px, 1.42cqw, 18px); line-height: 1.64; color: var(--ls-ink); }
.logo-studio .ls-rd .rd-spec { display: grid; grid-template-columns: minmax(0, 0.92fr) minmax(0, 1.08fr); gap: clamp(24px, 4.8cqw, 72px); padding-bottom: clamp(36px, 5.2cqw, 66px); }
.logo-studio .ls-rd .rd-spec .ls-guide-list dd { color: var(--ls-ink); }
.logo-studio .ls-rd .rd-chip { border-radius: 3px; }

/* ===== Адаптив (дублируется для @media и @container) ===== */
`;

  var MORE_CSS = `
/* ===== Общие блоки: вкладка, иконка, размеры, версии ===== */
.logo-studio .ls-tab { display: inline-flex; align-items: center; gap: 8px; padding: 11px 16px 10px 12px; border-radius: 10px 10px 4px 4px; font-family: 'Onest Variable', sans-serif; font-size: 13.5px; line-height: 1; font-weight: 500; }
.logo-studio .ls-tab-mark { display: inline-flex; align-items: center; justify-content: center; }
.logo-studio .ls-appicon { display: inline-flex; align-items: center; justify-content: center; flex: none; width: 48px; height: 48px; border-radius: 12px; }
.logo-studio .ls-sizes { display: flex; align-items: flex-end; gap: clamp(8px, 1.1cqw, 14px); }
.logo-studio .ls-size { display: flex; flex-direction: column; align-items: center; gap: 8px; padding: 10px 11px 8px; border-radius: 8px; }
.logo-studio .ls-size-mark { display: inline-flex; align-items: center; justify-content: center; }
.logo-studio .ls-size span:last-child { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1; font-weight: 500; color: var(--ls-muted); }
.logo-studio .rt-arrow-stroke { stroke: var(--ls-accent); }
.logo-studio .rt-arrow-head { fill: var(--ls-accent); }

/* ===== 02 · СКОБКИ ===== */
.logo-studio .ls-br .br-mast { display: flex; justify-content: space-between; align-items: baseline; gap: 10px 24px; padding: 22px 0 14px; border-bottom: 1px solid var(--ls-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.3; font-weight: 500; letter-spacing: 0.1em; text-transform: uppercase; }
.logo-studio .ls-br .br-mast-brand { font-weight: 700; letter-spacing: 0.14em; }
.logo-studio .ls-br .br-mast-mid { color: var(--ls-muted); text-align: center; }
.logo-studio .ls-br .br-hero { text-align: center; padding-top: clamp(46px, 8.4cqw, 112px); padding-bottom: clamp(40px, 6.4cqw, 84px); }
.logo-studio .ls-br .br-note { margin-bottom: clamp(22px, 3cqw, 40px); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; font-weight: 500; letter-spacing: 0.14em; text-transform: uppercase; color: var(--ls-muted); }
.logo-studio .ls-br .br-lockup { display: block; font-family: 'Unbounded Variable', 'Onest Variable', sans-serif; font-weight: 500; font-size: clamp(30px, 8.7cqw, 124px); line-height: 0.92; letter-spacing: -0.015em; color: var(--ls-ink); white-space: nowrap; }
.logo-studio .ls-br .br-lock-line { display: inline-block; white-space: nowrap; }
.logo-studio .ls-br .br-brk { display: inline-block; width: 0.2067em; height: 0.8em; vertical-align: baseline; color: var(--ls-accent); overflow: visible; }
.logo-studio .ls-br .br-lock-line > .br-brk:nth-child(1) { margin-right: 0.055em; }
.logo-studio .ls-br .br-lock-line > .br-brk:nth-child(3) { margin-left: 0.06em; margin-right: 0.025em; }
.logo-studio .ls-br .br-latin { margin-top: clamp(18px, 2.6cqw, 36px); font-family: 'Unbounded Variable', sans-serif; font-weight: 500; font-size: clamp(16px, 3.5cqw, 50px); line-height: 1; letter-spacing: -0.005em; color: var(--ls-ink); white-space: nowrap; }
.logo-studio .ls-br .br-creed { display: flex; flex-wrap: wrap; justify-content: center; align-items: center; gap: 10px 18px; margin-top: clamp(30px, 4.6cqw, 58px); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; font-weight: 500; letter-spacing: 0.12em; text-transform: uppercase; color: var(--ls-ink); }
.logo-studio .ls-br .br-creed i { display: block; width: 5px; height: 5px; border-radius: 50%; background: var(--ls-accent); }
.logo-studio .ls-br .br-sign { display: grid; grid-template-columns: minmax(0, 0.82fr) minmax(0, 1.18fr); gap: clamp(26px, 5cqw, 76px); align-items: center; padding: clamp(38px, 5.6cqw, 72px) 0; border-top: 1px solid var(--ls-line); }
.logo-studio .ls-br .br-plate-col { min-width: 0; }
.logo-studio .ls-br .br-plate { display: flex; align-items: center; justify-content: center; width: 100%; max-width: clamp(230px, 29cqw, 360px); aspect-ratio: 1 / 1; margin: 0 auto; border: 1px solid var(--ls-line); border-radius: 4px; background-color: var(--ls-surface); background-image: linear-gradient(var(--ls-line) 1px, transparent 1px), linear-gradient(90deg, var(--ls-line) 1px, transparent 1px); background-size: 25% 25%; }
.logo-studio .ls-br .br-plate-mark { display: flex; align-items: center; justify-content: center; color: var(--ls-ink); }
.logo-studio .ls-br .br-mark { width: 56%; height: auto; }
.logo-studio .ls-br .br-acc { fill: var(--ls-accent); }
.logo-studio .ls-br .br-plate-cap { margin-top: 12px; text-align: center; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.5; letter-spacing: 0.02em; color: var(--ls-muted); }
.logo-studio .ls-br .br-sign-copy > .ls-micro { margin-bottom: 14px; color: var(--ls-accent); }
.logo-studio .ls-br .br-sign-copy h3 { margin-bottom: 18px; font-family: 'Unbounded Variable', sans-serif; font-weight: 500; font-size: clamp(25px, 3cqw, 42px); line-height: 1.12; letter-spacing: -0.012em; color: var(--ls-ink); text-wrap: balance; }
.logo-studio .ls-br .br-sign-copy > p:not(.ls-micro) { max-width: 54ch; font-size: clamp(15.5px, 1.42cqw, 18px); line-height: 1.62; color: var(--ls-muted); }
.logo-studio .ls-br .br-points { margin-top: clamp(20px, 2.6cqw, 30px); border-top: 1px solid var(--ls-line); }
.logo-studio .ls-br .br-points li { display: grid; grid-template-columns: 36px minmax(0, 1fr); gap: 10px; align-items: baseline; padding: 13px 0; border-bottom: 1px solid var(--ls-line); }
.logo-studio .ls-br .br-points span { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; font-weight: 500; letter-spacing: 0.06em; color: var(--ls-accent); }
.logo-studio .ls-br .br-points p { font-size: clamp(14.5px, 1.35cqw, 16.5px); line-height: 1.5; color: var(--ls-ink); }
.logo-studio .ls-br .br-band { display: grid; grid-template-columns: minmax(0, 1.14fr) minmax(0, 0.86fr); gap: clamp(28px, 4.4cqw, 64px); align-items: center; margin-left: calc(-1 * var(--ls-pad)); margin-right: calc(-1 * var(--ls-pad)); padding: clamp(38px, 5.8cqw, 78px) var(--ls-pad); background: var(--ls-deep); color: var(--ls-paper); }
.logo-studio .ls-br .br-band .ls-micro { margin-bottom: 12px; color: var(--ls-deep-accent); }
.logo-studio .ls-br .br-band h3 { margin-bottom: clamp(20px, 2.4cqw, 28px); font-family: 'Unbounded Variable', sans-serif; font-weight: 500; font-size: clamp(23px, 2.7cqw, 38px); line-height: 1.14; letter-spacing: -0.012em; color: var(--ls-paper); }
.logo-studio .ls-br .br-band .ls-vtile { min-height: clamp(118px, 13cqw, 170px); border-radius: 12px; }
.logo-studio .ls-br .br-band .ls-vtile svg { width: clamp(50px, 5.4cqw, 68px); }
.logo-studio .ls-br .br-band .ls-vcap { color: var(--ls-deep-muted); }
.logo-studio .ls-br .br-band-right > .ls-micro { margin-bottom: 16px; }
.logo-studio .ls-br .ls-tab { background: var(--ls-paper); color: var(--ls-deep); }
.logo-studio .ls-br .ls-appicon { background: var(--ls-deep-accent); color: var(--ls-deep); border-radius: 13px; }
.logo-studio .ls-br .br-band-row { display: flex; flex-wrap: wrap; align-items: center; gap: clamp(12px, 1.6cqw, 20px); margin-top: 16px; }
.logo-studio .ls-br .ls-size { background: transparent; border: 1px solid var(--ls-deep-line); color: var(--ls-paper); }
.logo-studio .ls-br .ls-size span:last-child { color: var(--ls-deep-muted); }
.logo-studio .ls-br .br-band-note { margin-top: 20px; max-width: 44ch; font-size: 14px; line-height: 1.56; color: var(--ls-deep-muted); }
.logo-studio .ls-br .br-story { display: grid; grid-template-columns: minmax(0, 0.94fr) minmax(0, 1.06fr); gap: clamp(24px, 4.8cqw, 72px); padding: clamp(36px, 5.4cqw, 72px) 0 clamp(30px, 4.2cqw, 56px); }
.logo-studio .ls-br .br-story-lead .ls-micro { margin-bottom: 14px; color: var(--ls-accent); }
.logo-studio .ls-br .br-idea { font-family: 'Unbounded Variable', sans-serif; font-weight: 500; font-size: clamp(21px, 2.45cqw, 34px); line-height: 1.22; letter-spacing: -0.012em; color: var(--ls-ink); text-wrap: balance; }
.logo-studio .ls-br .br-story-body p { max-width: 60ch; font-size: clamp(15.5px, 1.4cqw, 17.5px); line-height: 1.64; color: var(--ls-ink); }
.logo-studio .ls-br .br-spec { display: grid; grid-template-columns: minmax(0, 0.92fr) minmax(0, 1.08fr); gap: clamp(24px, 4.8cqw, 72px); padding-bottom: clamp(36px, 5.2cqw, 66px); }
.logo-studio .ls-br .br-spec > div > .ls-micro { margin-bottom: 16px; }
.logo-studio .ls-br .ls-chip { border-radius: 6px; }
.logo-studio .ls-br .ls-foot { border-top-color: var(--ls-line); }

/* ===== 03 · ПРОСВЕТ ===== */
.logo-studio .ls-sl { font-family: 'Onest Variable', 'Golos Text Variable', sans-serif; }
.logo-studio .ls-sl .sl-mast { display: flex; justify-content: space-between; align-items: baseline; gap: 10px 24px; padding: 22px 0 15px; border-bottom: 1px solid var(--ls-ink); font-family: 'Onest Variable', sans-serif; font-size: 12px; line-height: 1.3; font-weight: 600; letter-spacing: 0.18em; text-transform: uppercase; }
.logo-studio .ls-sl .sl-mast-mid { color: var(--ls-muted); text-align: center; }
.logo-studio .ls-sl .sl-hero { padding-top: clamp(40px, 7.2cqw, 96px); padding-bottom: clamp(26px, 4.2cqw, 54px); }
.logo-studio .ls-sl .sl-word { display: block; font-family: 'Playfair Display Variable', 'Literata Variable', Georgia, serif; font-weight: 600; font-size: clamp(38px, 12.1cqw, 174px); line-height: 0.98; letter-spacing: -0.018em; white-space: nowrap; color: var(--ls-ink); }
.logo-studio .ls-sl .sl-line { display: inline-block; white-space: nowrap; }
.logo-studio .ls-sl .sl-o { display: inline-block; width: 0.6em; height: 0.6em; margin: 0 -0.014em 0 -0.008em; vertical-align: -0.045em; overflow: visible; }
.logo-studio .ls-sl .sl-sub { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: flex-end; gap: 18px 32px; margin-top: clamp(16px, 2.4cqw, 30px); padding-bottom: clamp(24px, 3.2cqw, 40px); border-bottom: 1px solid var(--ls-line); }
.logo-studio .ls-sl .sl-epigraph { font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(20px, 2.5cqw, 34px); line-height: 1.2; letter-spacing: -0.005em; color: var(--ls-ink); }
.logo-studio .ls-sl .sl-dot { color: var(--ls-accent); }
.logo-studio .ls-sl .sl-latin { font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(24px, 3.7cqw, 52px); line-height: 1; letter-spacing: 0.005em; white-space: nowrap; color: var(--ls-ink); }
.logo-studio .ls-sl .sl-editorial { display: grid; grid-template-columns: minmax(0, 0.94fr) minmax(0, 1.06fr); gap: clamp(28px, 5.6cqw, 86px); align-items: start; padding: clamp(32px, 5cqw, 64px) 0 clamp(34px, 5.4cqw, 70px); border-bottom: 1px solid var(--ls-line); }
.logo-studio .ls-sl .sl-story-col .ls-micro { margin-bottom: 16px; }
.logo-studio .ls-sl .sl-idea { margin-bottom: 18px; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(23px, 2.8cqw, 38px); line-height: 1.26; letter-spacing: -0.006em; color: var(--ls-ink); text-wrap: balance; }
.logo-studio .ls-sl .sl-story { max-width: 56ch; font-size: clamp(15px, 1.36cqw, 17px); line-height: 1.68; color: var(--ls-ink); }
.logo-studio .ls-sl .sl-figure { margin: 0; }
.logo-studio .ls-sl .sl-beamwrap { position: relative; width: min(100%, clamp(200px, 23cqw, 300px)); aspect-ratio: 1 / 1; margin: 0 auto; }
.logo-studio .ls-sl .sl-figure-mark { position: relative; z-index: 1; display: block; width: 100%; height: 100%; color: var(--ls-ink); }
.logo-studio .ls-sl .sl-beam { position: absolute; z-index: 0; left: -18%; right: -18%; top: 54.1667%; height: clamp(2px, 0.22cqw, 3px); transform: translateY(-50%); background: var(--ls-accent); }
.logo-studio .ls-sl .sl-figcap { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 6px 20px; width: min(100%, clamp(200px, 23cqw, 300px)); margin: clamp(12px, 1.6cqw, 20px) auto 0; padding-top: 10px; border-top: 1px solid var(--ls-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; letter-spacing: 0.04em; text-transform: uppercase; color: var(--ls-muted); }
.logo-studio .ls-sl .sl-night { display: grid; grid-template-columns: minmax(0, 0.78fr) minmax(0, 1.22fr); gap: clamp(28px, 4.8cqw, 70px); align-items: center; margin-left: calc(-1 * var(--ls-pad)); margin-right: calc(-1 * var(--ls-pad)); padding: clamp(38px, 5.8cqw, 78px) var(--ls-pad); background: var(--ls-deep); color: var(--ls-paper); }
.logo-studio .ls-sl .sl-night-copy .ls-micro { margin-bottom: 14px; color: var(--ls-deep-accent); }
.logo-studio .ls-sl .sl-night h3 { margin-bottom: 14px; font-family: 'Playfair Display Variable', Georgia, serif; font-weight: 500; font-size: clamp(28px, 3.3cqw, 44px); line-height: 1.1; letter-spacing: -0.006em; color: var(--ls-paper); }
.logo-studio .ls-sl .sl-night-copy > p:last-child { max-width: 38ch; font-size: clamp(15px, 1.4cqw, 17px); line-height: 1.64; color: var(--ls-deep-muted); }
.logo-studio .ls-sl .sl-night .ls-vtile { min-height: clamp(104px, 12.4cqw, 156px); border-radius: 3px; }
.logo-studio .ls-sl .sl-night .ls-vtile svg { width: clamp(44px, 5cqw, 66px); }
.logo-studio .ls-sl .sl-night .ls-vcap { color: var(--ls-deep-muted); }
.logo-studio .ls-sl .sl-night-apps { display: flex; flex-wrap: wrap; align-items: center; gap: clamp(12px, 1.6cqw, 20px); margin-top: clamp(20px, 2.4cqw, 28px); padding-top: clamp(18px, 2.2cqw, 24px); border-top: 1px solid var(--ls-deep-line); }
.logo-studio .ls-sl .ls-tab { background: var(--ls-paper); color: var(--ls-deep); }
.logo-studio .ls-sl .ls-appicon { background: var(--ls-deep-accent); color: var(--ls-deep); }
.logo-studio .ls-sl .ls-size { background: transparent; border: 1px solid var(--ls-deep-line); color: var(--ls-paper); }
.logo-studio .ls-sl .ls-size span:last-child { color: var(--ls-deep-muted); }
.logo-studio .ls-sl .sl-spec { display: grid; grid-template-columns: minmax(0, 0.92fr) minmax(0, 1.08fr); gap: clamp(24px, 4.8cqw, 72px); padding-top: clamp(34px, 5cqw, 64px); padding-bottom: clamp(36px, 5.2cqw, 66px); }
.logo-studio .ls-sl .sl-spec > div > .ls-micro { margin-bottom: 16px; }
.logo-studio .ls-sl .ls-chip { border-radius: 2px; }
.logo-studio .ls-sl .ls-idea, .logo-studio .ls-sl .sl-guide-list dd { color: var(--ls-ink); }
.logo-studio .ls-sl .ls-foot { border-top-color: var(--ls-line); }

/* ===== 04 · ВОЗВРАТ ===== */
.logo-studio .ls-rt { font-family: 'Onest Variable', 'Golos Text Variable', sans-serif; }
.logo-studio .ls-rt .rt-mast { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 12px 24px; padding: 20px 0 16px; border-bottom: 1px solid var(--ls-ink); }
.logo-studio .ls-rt .rt-stamp { display: inline-flex; align-items: center; gap: 12px; }
.logo-studio .ls-rt .rt-stamp-no { display: inline-flex; align-items: center; justify-content: center; min-width: 38px; height: 38px; padding: 0 6px; border: 1.5px solid var(--ls-ink); border-radius: 3px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 13px; line-height: 1; font-weight: 600; letter-spacing: 0.04em; color: var(--ls-ink); }
.logo-studio .ls-rt .rt-stamp-text { display: flex; align-items: baseline; gap: 10px; }
.logo-studio .ls-rt .rt-stamp-text b { font-family: 'Golos Text Variable', sans-serif; font-weight: 700; font-size: 17px; line-height: 1.2; letter-spacing: 0.01em; color: var(--ls-ink); }
.logo-studio .ls-rt .rt-stamp-text i { font-style: normal; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; font-weight: 500; letter-spacing: 0.12em; text-transform: uppercase; color: var(--ls-muted); }
.logo-studio .ls-rt .rt-mast-note { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; font-weight: 500; letter-spacing: 0.08em; text-transform: uppercase; color: var(--ls-muted); }
.logo-studio .ls-rt .rt-hero { padding-top: clamp(36px, 6cqw, 78px); padding-bottom: clamp(30px, 4.4cqw, 56px); }
.logo-studio .ls-rt .rt-word { display: block; font-family: 'Golos Text Variable', 'Onest Variable', sans-serif; font-weight: 700; font-size: clamp(36px, 12.4cqw, 180px); line-height: 0.9; letter-spacing: -0.025em; white-space: nowrap; color: var(--ls-ink); }
.logo-studio .ls-rt .rt-init { display: inline-block; width: 0.73em; height: 0.703em; margin-right: 0.035em; vertical-align: baseline; overflow: visible; }
.logo-studio .ls-rt .rt-latin { display: block; margin-top: clamp(12px, 1.8cqw, 24px); font-family: 'Golos Text Variable', sans-serif; font-weight: 600; font-size: clamp(20px, 5.3cqw, 76px); line-height: 0.95; letter-spacing: -0.018em; white-space: nowrap; color: var(--ls-ink); }
.logo-studio .ls-rt .rt-steps { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); margin-top: clamp(30px, 4.4cqw, 58px); border-top: 1.5px solid var(--ls-ink); border-bottom: 1px solid var(--ls-line); }
.logo-studio .ls-rt .rt-step { padding: clamp(16px, 2cqw, 26px) clamp(14px, 2cqw, 28px) clamp(18px, 2.2cqw, 28px); border-left: 1px solid var(--ls-line); }
.logo-studio .ls-rt .rt-step:first-child { padding-left: 0; border-left: none; }
.logo-studio .ls-rt .rt-step:last-child { padding-right: 0; }
.logo-studio .ls-rt .rt-step-no { display: inline-block; margin-bottom: 10px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.3; font-weight: 600; letter-spacing: 0.08em; color: var(--ls-accent); }
.logo-studio .ls-rt .rt-step h3 { margin-bottom: 8px; font-family: 'Golos Text Variable', sans-serif; font-weight: 700; font-size: clamp(19px, 1.9cqw, 25px); line-height: 1.15; letter-spacing: -0.01em; color: var(--ls-ink); }
.logo-studio .ls-rt .rt-step p { max-width: 34ch; font-size: clamp(13.5px, 1.24cqw, 15.5px); line-height: 1.5; color: var(--ls-muted); }
.logo-studio .ls-rt .rt-pass { display: grid; grid-template-columns: minmax(0, 0.8fr) minmax(0, 1.2fr); gap: clamp(28px, 5cqw, 78px); align-items: center; margin-left: calc(-1 * var(--ls-pad)); margin-right: calc(-1 * var(--ls-pad)); padding: clamp(38px, 5.8cqw, 78px) var(--ls-pad); background: var(--ls-deep); color: var(--ls-paper); }
.logo-studio .ls-rt .rt-pass-mark { display: flex; justify-content: center; color: var(--ls-paper); }
.logo-studio .ls-rt .rt-bigmark { width: clamp(150px, 22cqw, 270px); height: auto; }
.logo-studio .ls-rt .rt-pass .rt-arrow-stroke { stroke: var(--ls-deep-accent); }
.logo-studio .ls-rt .rt-pass .rt-arrow-head { fill: var(--ls-deep-accent); }
.logo-studio .ls-rt .rt-pass .ls-micro { margin-bottom: 14px; color: var(--ls-deep-accent); }
.logo-studio .ls-rt .rt-pass h3 { margin-bottom: 16px; font-family: 'Golos Text Variable', sans-serif; font-weight: 700; font-size: clamp(28px, 3.3cqw, 46px); line-height: 1.08; letter-spacing: -0.022em; color: var(--ls-paper); }
.logo-studio .ls-rt .rt-pass-copy > p:not(.ls-micro) { max-width: 52ch; font-size: clamp(15.5px, 1.42cqw, 18px); line-height: 1.62; color: var(--ls-deep-muted); }
.logo-studio .ls-rt .rt-legend { margin-top: clamp(20px, 2.6cqw, 30px); border-top: 1px solid var(--ls-deep-line); }
.logo-studio .ls-rt .rt-legend li { display: grid; grid-template-columns: 88px minmax(0, 1fr); gap: 12px; align-items: baseline; padding: 11px 0; border-bottom: 1px solid var(--ls-deep-line); }
.logo-studio .ls-rt .rt-key { font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; font-weight: 500; letter-spacing: 0.08em; text-transform: uppercase; color: var(--ls-deep-accent); }
.logo-studio .ls-rt .rt-legend p { font-size: clamp(14px, 1.3cqw, 16px); line-height: 1.5; color: var(--ls-paper); }
.logo-studio .ls-rt .rt-board { display: grid; grid-template-columns: minmax(0, 1.08fr) minmax(0, 0.92fr); gap: clamp(26px, 4.4cqw, 64px); align-items: center; padding: clamp(34px, 5.2cqw, 68px) 0; border-bottom: 1px solid var(--ls-line); }
.logo-studio .ls-rt .rt-board .ls-micro { margin-bottom: 16px; }
.logo-studio .ls-rt .rt-board .ls-vtile { min-height: clamp(118px, 13.4cqw, 172px); border-radius: 14px; }
.logo-studio .ls-rt .rt-board .ls-vtile svg { width: clamp(50px, 5.6cqw, 72px); }
.logo-studio .ls-rt .rt-apps { display: flex; flex-wrap: wrap; align-items: center; gap: clamp(12px, 1.6cqw, 20px); }
.logo-studio .ls-rt .ls-tab { background: var(--ls-surface); color: var(--ls-ink); border: 1px solid var(--ls-line); border-radius: 11px 11px 3px 3px; }
.logo-studio .ls-rt .ls-appicon { background: var(--ls-accent); color: var(--ls-accent-ink); border-radius: 11px; }
.logo-studio .ls-rt .ls-size { background: var(--ls-surface); border: 1px solid var(--ls-line); color: var(--ls-ink); border-radius: 7px; }
.logo-studio .ls-rt .ls-size span:last-child { color: var(--ls-muted); }
.logo-studio .ls-rt .rt-board-note { margin-top: 16px; max-width: 42ch; font-size: 14px; line-height: 1.55; color: var(--ls-muted); }
.logo-studio .ls-rt .rt-story { display: grid; grid-template-columns: minmax(0, 0.94fr) minmax(0, 1.06fr); gap: clamp(24px, 4.8cqw, 72px); padding: clamp(34px, 5cqw, 66px) 0 clamp(28px, 4cqw, 52px); }
.logo-studio .ls-rt .rt-story-lead .ls-micro { margin-bottom: 14px; color: var(--ls-accent); }
.logo-studio .ls-rt .rt-idea { font-family: 'Golos Text Variable', sans-serif; font-weight: 700; font-size: clamp(23px, 2.7cqw, 38px); line-height: 1.16; letter-spacing: -0.02em; color: var(--ls-ink); text-wrap: balance; }
.logo-studio .ls-rt .rt-story-body p { max-width: 60ch; font-size: clamp(15.5px, 1.4cqw, 17.5px); line-height: 1.64; color: var(--ls-ink); }
.logo-studio .ls-rt .rt-spec { display: grid; grid-template-columns: minmax(0, 0.92fr) minmax(0, 1.08fr); gap: clamp(24px, 4.8cqw, 72px); padding-bottom: clamp(36px, 5.2cqw, 66px); }
.logo-studio .ls-rt .rt-spec > div > .ls-micro { margin-bottom: 16px; }
.logo-studio .ls-rt .ls-chip { border-radius: 4px; }
.logo-studio .ls-rt .ls-foot { border-top-color: var(--ls-line); }

/* ===== 05 · НИТЬ ===== */
.logo-studio .ls-th { font-family: 'Onest Variable', sans-serif; }
.logo-studio .ls-th .th-mast { display: flex; justify-content: space-between; align-items: baseline; gap: 10px 24px; padding: 22px 0 14px; border-bottom: 1px solid var(--ls-line); font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.3; font-weight: 500; letter-spacing: 0.08em; text-transform: uppercase; color: var(--ls-muted); }
.logo-studio .ls-th .th-mast-brand { color: var(--ls-ink); font-weight: 700; letter-spacing: 0.12em; }
.logo-studio .ls-th .th-mast-mid { text-align: center; }
.logo-studio .ls-th .th-rail { position: relative; --th-indent: clamp(20px, 2.9cqw, 40px); --th-gap: clamp(36px, 5.4cqw, 68px); padding-left: var(--th-indent); padding-bottom: clamp(24px, 3.6cqw, 48px); }
.logo-studio .ls-th .th-rail::before { content: ''; position: absolute; left: 0; top: 8px; bottom: 8px; width: 1px; background: linear-gradient(to bottom, transparent 0, var(--ls-accent) clamp(28px, 4cqw, 52px), var(--ls-accent) calc(100% - 40px), transparent 100%); opacity: 0.7; }
.logo-studio .ls-th .th-hero { padding-top: clamp(34px, 5.6cqw, 72px); padding-bottom: clamp(30px, 4.6cqw, 58px); }
.logo-studio .ls-th .th-lockup { display: block; font-family: 'Literata Variable', 'Playfair Display Variable', Georgia, serif; font-weight: 600; font-size: clamp(30px, 9.8cqw, 134px); line-height: 1.02; letter-spacing: -0.022em; white-space: nowrap; color: var(--ls-ink); }
.logo-studio .ls-th .th-loop { display: inline-block; width: 1.06em; height: 1.06em; margin-right: 0.07em; vertical-align: -0.09em; overflow: visible; }
.logo-studio .ls-th .th-latin { display: block; margin-top: clamp(10px, 1.4cqw, 18px); font-family: 'Literata Variable', Georgia, serif; font-weight: 500; font-size: clamp(18px, 3.7cqw, 52px); line-height: 1.05; letter-spacing: -0.012em; white-space: nowrap; color: var(--ls-ink); }
.logo-studio .ls-th .th-latin .th-loop { margin-right: 0.09em; vertical-align: -0.075em; }
.logo-studio .ls-th .th-hero-foot { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: flex-end; gap: 18px 32px; margin-top: clamp(24px, 3.4cqw, 44px); padding-top: clamp(16px, 2cqw, 24px); border-top: 1px solid var(--ls-line); }
.logo-studio .ls-th .th-lead { max-width: 48ch; font-size: clamp(16px, 1.5cqw, 19.5px); line-height: 1.58; font-weight: 500; color: var(--ls-ink); }
.logo-studio .ls-th .th-epigraph { font-family: 'Literata Variable', Georgia, serif; font-weight: 500; font-size: clamp(17px, 1.9cqw, 25px); line-height: 1.3; color: var(--ls-accent); text-align: right; }
.logo-studio .ls-th .th-sec { position: relative; padding-top: var(--th-gap); }
.logo-studio .ls-th .th-sec::before { content: ''; position: absolute; left: calc(-1 * var(--th-indent)); top: calc(var(--th-gap) + 4px); width: 9px; height: 9px; margin-left: -4px; border-radius: 50%; background: var(--ls-accent); box-shadow: 0 0 0 4px var(--ls-bg); }
.logo-studio .ls-th .th-sec > .ls-micro { margin-bottom: 16px; }
.logo-studio .ls-th .th-idea { max-width: 28ch; margin-bottom: 16px; font-family: 'Literata Variable', Georgia, serif; font-weight: 600; font-size: clamp(24px, 3cqw, 42px); line-height: 1.22; letter-spacing: -0.012em; color: var(--ls-ink); text-wrap: balance; }
.logo-studio .ls-th .th-story-text { max-width: 66ch; font-size: clamp(15.5px, 1.42cqw, 18px); line-height: 1.68; color: var(--ls-muted); }
.logo-studio .ls-th .th-panel { display: grid; grid-template-columns: minmax(0, 0.72fr) minmax(0, 1.28fr); gap: clamp(24px, 4.6cqw, 68px); align-items: center; padding: clamp(28px, 4.4cqw, 58px) clamp(24px, 4.4cqw, 58px); border-radius: 22px; background: var(--ls-deep); color: var(--ls-paper); }
.logo-studio .ls-th .th-panel-mark { display: flex; justify-content: center; color: var(--ls-paper); }
.logo-studio .ls-th .th-panel-svg { width: clamp(140px, 17cqw, 226px); height: auto; }
.logo-studio .ls-th .th-panel .ls-accent-fill { fill: var(--ls-deep-accent); }
.logo-studio .ls-th .th-panel h3 { margin-bottom: 14px; font-family: 'Literata Variable', Georgia, serif; font-weight: 600; font-size: clamp(25px, 2.9cqw, 40px); line-height: 1.14; letter-spacing: -0.012em; color: var(--ls-paper); }
.logo-studio .ls-th .th-panel p { max-width: 50ch; font-size: clamp(15px, 1.38cqw, 17px); line-height: 1.62; color: var(--ls-deep-muted); }
.logo-studio .ls-th .th-panel .th-spec-line { margin-top: 16px; font-family: 'JetBrains Mono Variable', ui-monospace, monospace; font-size: 12px; line-height: 1.4; letter-spacing: 0.06em; text-transform: uppercase; color: var(--ls-deep-accent); }
.logo-studio .ls-th .th-versions .ls-vtile { min-height: clamp(118px, 13cqw, 168px); border-radius: 18px; }
.logo-studio .ls-th .th-versions .ls-vtile svg { width: clamp(60px, 6.8cqw, 86px); }
.logo-studio .ls-th .th-apps-grid { display: grid; grid-template-columns: minmax(0, 0.82fr) minmax(0, 1.18fr); gap: clamp(24px, 4.4cqw, 64px); align-items: center; }
.logo-studio .ls-th .th-apps h3 { margin-bottom: 10px; font-family: 'Literata Variable', Georgia, serif; font-weight: 600; font-size: clamp(22px, 2.4cqw, 32px); line-height: 1.18; letter-spacing: -0.01em; color: var(--ls-ink); }
.logo-studio .ls-th .th-apps-grid > div > p:not(.ls-micro) { max-width: 42ch; font-size: clamp(15px, 1.36cqw, 17px); line-height: 1.58; color: var(--ls-muted); }
.logo-studio .ls-th .th-apps-row { display: flex; flex-wrap: wrap; align-items: center; gap: clamp(12px, 1.6cqw, 20px); }
.logo-studio .ls-th .ls-tab { background: var(--ls-surface); color: var(--ls-ink); border: 1px solid var(--ls-line); border-radius: 12px; }
.logo-studio .ls-th .ls-appicon { background: var(--ls-accent); color: var(--ls-accent-ink); border-radius: 14px; }
.logo-studio .ls-th .ls-size { background: var(--ls-surface); border: 1px solid var(--ls-line); color: var(--ls-ink); border-radius: 12px; }
.logo-studio .ls-th .ls-size span:last-child { color: var(--ls-muted); }
.logo-studio .ls-th .th-spec { display: grid; grid-template-columns: minmax(0, 0.92fr) minmax(0, 1.08fr); gap: clamp(24px, 4.8cqw, 72px); padding-bottom: clamp(8px, 1.6cqw, 24px); }
.logo-studio .ls-th .th-spec .ls-micro { margin-bottom: 16px; }
.logo-studio .ls-th .ls-chip { width: clamp(48px, 5.2cqw, 68px); height: clamp(48px, 5.2cqw, 68px); border-radius: 50%; }
.logo-studio .ls-th .ls-swatches { justify-items: start; gap: clamp(8px, 1.1cqw, 16px); }
.logo-studio .ls-th .ls-sname { margin-top: 10px; font-size: 12.5px; }
.logo-studio .ls-th .ls-foot { border-top-color: var(--ls-line); }
`;

  var MOBILE_CSS = `
.logo-studio .ls-rd .rd-mast-mid { display: none; }
.logo-studio .ls-rd .rd-mast { padding-top: 16px; }
.logo-studio .ls-rd .rd-hero { padding-top: 30px; padding-bottom: 32px; }
.logo-studio .ls-rd .rd-kicker { margin-bottom: 18px; font-size: 12px; letter-spacing: 0.09em; }
.logo-studio .ls-rd .rd-word { font-size: clamp(33px, 12cqw, 48px); }
.logo-studio .ls-rd .rd-latin { font-size: clamp(17px, 5.2cqw, 22px); margin-top: 12px; }
.logo-studio .ls-rd .rd-hero-foot { grid-template-columns: 1fr; gap: 22px; margin-top: 28px; }
.logo-studio .ls-rd .rd-facts { gap: 10px; }
.logo-studio .ls-rd .rd-facts dd { font-size: 13px; }
.logo-studio .ls-rd .rd-print { grid-template-columns: 1fr; gap: 30px; padding-top: 38px; padding-bottom: 40px; }
.logo-studio .ls-rd .rd-print-mark { justify-content: flex-start; padding-left: 6px; }
.logo-studio .ls-rd .rd-print-svg { width: 148px; }
.logo-studio .ls-rd .rd-specs { grid-template-columns: 1fr; gap: 14px; }
.logo-studio .ls-rd .rd-versions { padding-top: 32px; padding-bottom: 32px; }
.logo-studio .ls-vtile { min-height: 120px; }
.logo-studio .ls-vtile svg { width: 48px; }
.logo-studio .ls-vcap { font-size: 12px; letter-spacing: 0.02em; }
.logo-studio .ls-rd .rd-apps { grid-template-columns: 1fr; gap: 24px; padding-top: 32px; padding-bottom: 32px; }
.logo-studio .ls-rd .rd-story { grid-template-columns: 1fr; gap: 18px; padding-top: 32px; padding-bottom: 32px; }
.logo-studio .ls-rd .rd-idea { font-size: 25px; line-height: 1.18; }
.logo-studio .ls-rd .rd-spec { grid-template-columns: 1fr; gap: 30px; padding-bottom: 34px; }
.logo-studio .ls-chip { height: 54px; }
.logo-studio .ls-sname { font-size: 13px; }
.logo-studio .ls-foot { padding-bottom: 20px; }

/* Скобки */
.logo-studio .ls-br .br-mast-mid { display: none; }
.logo-studio .ls-br .br-mast { padding-top: 16px; }
.logo-studio .ls-br .br-hero { padding-top: 38px; padding-bottom: 38px; }
.logo-studio .ls-br .br-note { margin-bottom: 20px; }
.logo-studio .ls-br .br-lockup { font-size: clamp(27px, 8.3cqw, 56px); }
.logo-studio .ls-br .br-latin { font-size: clamp(15px, 3.6cqw, 25px); margin-top: 16px; }
.logo-studio .ls-br .br-creed { gap: 8px 12px; margin-top: 28px; letter-spacing: 0.07em; }
.logo-studio .ls-br .br-sign { grid-template-columns: 1fr; gap: 28px; padding-top: 34px; padding-bottom: 34px; }
.logo-studio .ls-br .br-plate { max-width: 270px; }
.logo-studio .ls-br .br-band { grid-template-columns: 1fr; gap: 32px; padding-top: 36px; padding-bottom: 38px; }
.logo-studio .ls-br .br-band .ls-vtile { min-height: 114px; }
.logo-studio .ls-br .br-band .ls-vtile svg { width: 46px; }
.logo-studio .ls-br .br-story, .logo-studio .ls-br .br-spec { grid-template-columns: 1fr; gap: 20px; }
.logo-studio .ls-br .br-story { padding-top: 34px; padding-bottom: 30px; }
.logo-studio .ls-br .br-spec { gap: 28px; padding-bottom: 34px; }

/* Просвет */
.logo-studio .ls-sl .sl-mast-mid { display: none; }
.logo-studio .ls-sl .sl-mast { padding-top: 16px; }
.logo-studio .ls-sl .sl-hero { padding-top: 34px; padding-bottom: 26px; }
.logo-studio .ls-sl .sl-word { font-size: clamp(36px, 12cqw, 66px); }
.logo-studio .ls-sl .sl-sub { margin-top: 16px; padding-bottom: 24px; }
.logo-studio .ls-sl .sl-epigraph { font-size: 21px; }
.logo-studio .ls-sl .sl-latin { font-size: 26px; }
.logo-studio .ls-sl .sl-editorial { grid-template-columns: 1fr; gap: 32px; padding-top: 30px; padding-bottom: 34px; }
.logo-studio .ls-sl .sl-night { grid-template-columns: 1fr; gap: 28px; padding-top: 36px; padding-bottom: 38px; }
.logo-studio .ls-sl .sl-night .ls-vtile { min-height: 112px; }
.logo-studio .ls-sl .sl-night .ls-vtile svg { width: 44px; }
.logo-studio .ls-sl .sl-spec { grid-template-columns: 1fr; gap: 28px; padding-top: 32px; padding-bottom: 34px; }

/* Возврат */
.logo-studio .ls-rt .rt-mast-note { display: none; }
.logo-studio .ls-rt .rt-hero { padding-top: 32px; padding-bottom: 30px; }
.logo-studio .ls-rt .rt-word { font-size: clamp(34px, 11.9cqw, 66px); }
.logo-studio .ls-rt .rt-latin { font-size: clamp(18px, 5.4cqw, 30px); }
.logo-studio .ls-rt .rt-steps { grid-template-columns: 1fr; margin-top: 28px; }
.logo-studio .ls-rt .rt-step { padding: 16px 0 18px; border-left: none; border-top: 1px solid var(--ls-line); }
.logo-studio .ls-rt .rt-step:first-child { border-top: none; padding-top: 18px; }
.logo-studio .ls-rt .rt-pass { grid-template-columns: 1fr; gap: 28px; padding-top: 36px; padding-bottom: 38px; }
.logo-studio .ls-rt .rt-pass-mark { justify-content: flex-start; padding-left: 4px; }
.logo-studio .ls-rt .rt-bigmark { width: 156px; }
.logo-studio .ls-rt .rt-legend li { grid-template-columns: 74px minmax(0, 1fr); }
.logo-studio .ls-rt .rt-board { grid-template-columns: 1fr; gap: 30px; padding-top: 32px; padding-bottom: 34px; }
.logo-studio .ls-rt .rt-board .ls-vtile { min-height: 114px; }
.logo-studio .ls-rt .rt-board .ls-vtile svg { width: 46px; }
.logo-studio .ls-rt .rt-story, .logo-studio .ls-rt .rt-spec { grid-template-columns: 1fr; gap: 20px; }
.logo-studio .ls-rt .rt-story { padding-top: 32px; padding-bottom: 28px; }
.logo-studio .ls-rt .rt-spec { gap: 28px; padding-bottom: 34px; }

/* Нить */
.logo-studio .ls-th .th-mast-mid { display: none; }
.logo-studio .ls-th .th-mast { padding-top: 16px; }
.logo-studio .ls-th .th-rail { --th-indent: 18px; --th-gap: 36px; padding-bottom: 14px; }
.logo-studio .ls-th .th-hero { padding-top: 30px; padding-bottom: 28px; }
.logo-studio .ls-th .th-lockup { font-size: clamp(28px, 9.2cqw, 66px); }
.logo-studio .ls-th .th-latin { font-size: clamp(17px, 3.8cqw, 30px); }
.logo-studio .ls-th .th-hero-foot { gap: 14px; margin-top: 24px; }
.logo-studio .ls-th .th-epigraph { text-align: left; }
.logo-studio .ls-th .th-panel { grid-template-columns: 1fr; gap: 22px; padding: 26px 22px 28px; border-radius: 18px; }
.logo-studio .ls-th .th-panel-mark { justify-content: flex-start; padding-left: 2px; }
.logo-studio .ls-th .th-panel-svg { width: 140px; }
.logo-studio .ls-th .th-versions .ls-vtile { min-height: 114px; border-radius: 16px; }
.logo-studio .ls-th .th-versions .ls-vtile svg { width: 58px; }
.logo-studio .ls-th .th-apps-grid { grid-template-columns: 1fr; gap: 20px; }
.logo-studio .ls-th .th-spec { grid-template-columns: 1fr; gap: 28px; }
.logo-studio .ls-th .ls-chip { width: 52px; height: 52px; }
`;

  var css = BASE_CSS + MORE_CSS + themeVarsCss() + '\n@media (max-width: 760px) {' + MOBILE_CSS + '}\n@container (max-width: 760px) {' + MOBILE_CSS + '}\n';

  window.AnonymizerLogoPack = {
    css: css,
    logos: LOGOS,
    render: render
  };
})();
