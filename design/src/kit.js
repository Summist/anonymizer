/*
 * Общие данные витрины. Скрипт не обращается к сети и не содержит реальных
 * персональных данных: документы, пользователь, сессии и IP синтетические.
 */
(function () {
  'use strict';

  var DEMO_EMAIL = 'a.volkova@example.test';
  var DEMO_PASSWORD = 'demo-pass-2027';

  var sampleLines = [
    'Прошу согласовать оплату по договору № 17-Б.',
    'Контакт: +7 916 000-00-00, m.ivanova@example.test.',
    'ИНН 0000000000. Резервный телефон +7 495 000-00-00,',
    'почта finance@example.test.'
  ];

  var sampleText = sampleLines.join('\n');

  var categoryMeta = {
    phone: { label: 'Телефон', enumValue: 1 },
    email: { label: 'Эл. почта', enumValue: 2 },
    inn: { label: 'ИНН', enumValue: 3 }
  };

  var patterns = [
    { cat: 'phone', expression: /\+(?:7|8)[\s-]?\d{3}[\s-]?\d{3}[\s-]?\d{2}[\s-]?\d{2}/g },
    { cat: 'email', expression: /[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}/g },
    { cat: 'inn', expression: /\b\d{10}\b/g }
  ];

  function escapeHtml(value) {
    return String(value)
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  }

  function collectFindings(text) {
    var found = [];

    patterns.forEach(function (pattern) {
      var match;

      pattern.expression.lastIndex = 0;

      while ((match = pattern.expression.exec(text)) !== null) {
        var value = match[0];
        var start = match.index;

        // ИНН не должен случайно находиться внутри более длинного числа.
        if (pattern.cat === 'inn') {
          var before = start > 0 ? text[start - 1] : '';
          var after = text[start + value.length] || '';

          if (/\d/.test(before) || /\d/.test(after)) {
            continue;
          }
        }

        found.push({
          cat: pattern.cat,
          value: value,
          start: start,
          length: value.length
        });
      }
    });

    found.sort(function (left, right) {
      if (left.start !== right.start) {
        return left.start - right.start;
      }

      return left.length - right.length;
    });

    var deduplicated = [];

    found.forEach(function (item) {
      var duplicate = deduplicated.some(function (existing) {
        return existing.start === item.start && existing.length === item.length && existing.cat === item.cat;
      });

      if (!duplicate) {
        deduplicated.push(item);
      }
    });

    return deduplicated.map(function (item, index) {
      var meta = categoryMeta[item.cat];

      return {
        id: 'f' + (index + 1),
        cat: item.cat,
        label: meta.label,
        value: item.value,
        start: item.start,
        length: item.length,
        enumValue: meta.enumValue
      };
    });
  }

  function wrapEntities(text, findings) {
    var cursor = 0;
    var html = '';

    findings.forEach(function (finding) {
      html += escapeHtml(text.slice(cursor, finding.start));
      html += '<mark class="ent ent-' + finding.cat + '" data-cat="' + finding.cat + '" data-finding="' + finding.id + '">' +
        escapeHtml(text.slice(finding.start, finding.start + finding.length)) +
        '</mark>';
      cursor = finding.start + finding.length;
    });

    html += escapeHtml(text.slice(cursor));

    return html.replace(/\n/g, '<br>');
  }

  var findings = collectFindings(sampleText);
  var counts = {
    phone: 0,
    email: 0,
    inn: 0,
    total: findings.length
  };

  findings.forEach(function (finding) {
    counts[finding.cat] += 1;
  });

  var lineParts = [];
  var absoluteOffset = 0;

  sampleLines.forEach(function (line, lineIndex) {
    var lineEnd = absoluteOffset + line.length;
    var lineFindings = findings
      .filter(function (finding) {
        return finding.start >= absoluteOffset && finding.start + finding.length <= lineEnd;
      })
      .map(function (finding) {
        return {
          cat: finding.cat,
          id: finding.id,
          length: finding.length,
          text: finding.value,
          relativeStart: finding.start - absoluteOffset
        };
      });

    var lineHtml = '';
    var cursor = 0;

    lineFindings.forEach(function (finding) {
      lineHtml += escapeHtml(line.slice(cursor, finding.relativeStart));
      lineHtml += '<mark class="ent ent-' + finding.cat + '" data-cat="' + finding.cat + '" data-finding="' + finding.id + '">' +
        escapeHtml(finding.text) +
        '</mark>';
      cursor = finding.relativeStart + finding.length;
    });

    lineHtml += escapeHtml(line.slice(cursor));
    lineParts.push({
      number: String(lineIndex + 1).padStart(2, '0'),
      plain: line,
      html: lineHtml
    });

    absoluteOffset = lineEnd + 1;
  });

  var sample = {
    title: 'Договор № 17-Б',
    subtitle: 'Приложение к заявке на оплату · синтетический документ',
    text: sampleText,
    html: wrapEntities(sampleText, findings),
    lines: lineParts.map(function (part) {
      return part.html;
    }),
    numberedLines: lineParts,
    findings: findings,
    counts: counts,
    categories: {
      phone: categoryMeta.phone.label,
      email: categoryMeta.email.label,
      inn: categoryMeta.inn.label
    }
  };

  var user = {
    id: '7f6e5c2a-3b1d-4c8e-9a10-000000000017',
    email: DEMO_EMAIL,
    role: 'User',
    roleLabel: 'Пользователь',
    name: 'Анна Волкова',
    initials: 'АВ'
  };

  var sessions = [
    {
      id: '1f5a0b6d-8ec2-4a4e-b7a7-000000000017',
      current: true,
      device: 'Chrome · Windows',
      browser: 'Chrome',
      system: 'Windows',
      place: 'Москва, RU',
      ip: '192.0.2.17',
      createdLabel: 'сегодня, 09:42',
      activityLabel: 'сейчас',
      expiresLabel: 'через 11 ч 58 мин'
    },
    {
      id: '4c93ac2e-2a70-4a4b-9418-0000000000a4',
      current: false,
      device: 'Safari · iPhone',
      browser: 'Safari',
      system: 'iPhone',
      place: 'Москва, RU',
      ip: '198.51.100.24',
      createdLabel: 'вчера, 18:10',
      activityLabel: 'вчера, 21:37',
      expiresLabel: 'через 8 ч 20 мин'
    },
    {
      id: '7a1e37d4-3f93-4a21-a4f2-0000000000d9',
      current: false,
      device: 'Firefox · macOS',
      browser: 'Firefox',
      system: 'macOS',
      place: 'Санкт-Петербург, RU',
      ip: '203.0.113.9',
      createdLabel: '30 декабря, 12:05',
      activityLabel: '2 дня назад',
      expiresLabel: 'через 3 дня'
    }
  ];

  function route(definition) {
    return {
      id: definition.id,
      group: definition.group,
      method: definition.method,
      path: definition.path,
      title: definition.title,
      access: definition.access,
      csrf: definition.csrf || '—',
      success: definition.success,
      errors: definition.errors || '—',
      note: definition.note || '',
      tag: definition.tag || ''
    };
  }

  var authRoutes = [
    route({
      id: 'csrf',
      group: 'auth',
      method: 'GET',
      path: '/api/auth/csrf',
      title: 'Получить CSRF-токен',
      access: 'Любой запрос по HTTPS',
      success: '200 · { token }',
      errors: '—',
      note: 'Ставит cookie __Host-anonymizer.csrf. Токен передаётся в X-CSRF-TOKEN.'
    }),
    route({
      id: 'setup',
      group: 'auth',
      method: 'POST',
      path: '/api/auth/setup',
      title: 'Создать первого администратора',
      access: 'Одноразовый секрет из конфигурации',
      csrf: 'Да',
      success: '201 · профиль Admin',
      errors: '400 · 403 · 409 · 429 · 500',
      note: 'Сессия не создаётся. Секрет передаётся только в теле запроса.'
    }),
    route({
      id: 'login',
      group: 'auth',
      method: 'POST',
      path: '/api/auth/login',
      title: 'Войти по почте и паролю',
      access: 'Анонимный',
      csrf: 'Да',
      success: '200 · { id, email, role }',
      errors: '400 · 401 · 403 · 429',
      note: 'Ставит cookie __Host-anonymizer.session. Все отказы входа — 401 identity.invalid_credentials.'
    }),
    route({
      id: 'me',
      group: 'auth',
      method: 'GET',
      path: '/api/auth/me',
      title: 'Профиль текущего пользователя',
      access: 'Действующая сессия',
      success: '200 · { id, email, role }',
      errors: '401',
      note: 'Ответ не кешируется; id пользователя берётся из сессии, не из параметров.'
    }),
    route({
      id: 'logout',
      group: 'auth',
      method: 'POST',
      path: '/api/auth/logout',
      title: 'Завершить текущую сессию',
      access: 'Действующая сессия',
      csrf: 'Да',
      success: '204',
      errors: '401 · 403 · 409',
      note: 'Удаляет cookie текущей сессии; остальные устройства продолжают работу.'
    }),
    route({
      id: 'register',
      group: 'auth',
      method: 'POST',
      path: '/api/auth/register',
      title: 'Самостоятельная регистрация',
      access: 'Анонимный',
      csrf: 'Да',
      success: '201 · { id, email, role }',
      errors: '400 · 403 · 409 · 429 · 500',
      note: 'Роль назначает сервер (User). Для обычного входа нужен подтверждённый email.'
    }),
    route({
      id: 'change-password',
      group: 'auth',
      method: 'POST',
      path: '/api/auth/change-password',
      title: 'Сменить пароль',
      access: 'Действующая сессия',
      csrf: 'Да',
      success: '204',
      errors: '400 · 401 · 403 · 429',
      note: 'Атомарно меняет пароль, отзывает все сессии и удаляет cookie после фиксации.'
    })
  ];

  var userRoutes = [
    route({
      id: 'create-user',
      group: 'users',
      method: 'POST',
      path: '/api/auth/users',
      title: 'Создать пользователя администратором',
      access: 'Users.Create; для роли Admin — Users.CreateAdmin',
      csrf: 'Да',
      success: '201 · { id, email, role }',
      errors: '400 · 401 · 403 · 409 · 500',
      note: 'Роль передаётся в теле как каноническое Admin или User. Сессия не создаётся.'
    })
  ];

  var sessionRoutes = [
    route({
      id: 'my-sessions',
      group: 'sessions',
      method: 'GET',
      path: '/api/auth/sessions',
      title: 'Список своих активных сессий',
      access: 'Действующая сессия',
      success: '200 · массив сессий',
      errors: '401',
      note: 'Поля: sessionId, isCurrent, createdAtUtc, expiresAtUtc, lastActivityAtUtc, ipAddress, userAgent. Сырые токены не выдаются.'
    }),
    route({
      id: 'revoke-own',
      group: 'sessions',
      method: 'DELETE',
      path: '/api/auth/sessions/{sessionId}',
      title: 'Завершить выбранную свою сессию',
      access: 'Действующая сессия; только владелец',
      csrf: 'Да',
      success: '204',
      errors: '400 · 401 · 403 · 404 · 409',
      note: 'При отзыве текущей сессии cookie удаляется; при отзыве другой — сохраняется.'
    }),
    route({
      id: 'logout-others',
      group: 'sessions',
      method: 'POST',
      path: '/api/auth/logout-other-sessions',
      title: 'Завершить остальные свои сессии',
      access: 'Действующая сессия',
      csrf: 'Да',
      success: '204',
      errors: '401 · 403 · 409',
      note: 'Текущая сессия и её cookie сохраняются.'
    }),
    route({
      id: 'logout-all',
      group: 'sessions',
      method: 'POST',
      path: '/api/auth/logout-all',
      title: 'Завершить все свои сессии',
      access: 'Действующая сессия',
      csrf: 'Да',
      success: '204',
      errors: '401 · 403 · 409',
      note: 'Отзывает все сессии и удаляет cookie.'
    }),
    route({
      id: 'user-sessions',
      group: 'sessions',
      method: 'GET',
      path: '/api/auth/users/{userId}/sessions',
      title: 'Сессии выбранного пользователя',
      access: 'Sessions.ReadOthers',
      success: '200 · массив сессий',
      errors: '400 · 401 · 403 · 404',
      note: 'Административный просмотр. Недоступная цель даёт общий 404, не раскрывающий владельца.'
    }),
    route({
      id: 'revoke-user-session',
      group: 'sessions',
      method: 'DELETE',
      path: '/api/auth/users/{userId}/sessions/{sessionId}',
      title: 'Завершить сессию пользователя',
      access: 'Sessions.RevokeOthers',
      csrf: 'Да',
      success: '204',
      errors: '400 · 401 · 403 · 404 · 409',
      note: 'Отзыв собственных сессий через административный маршрут отклоняется.'
    }),
    route({
      id: 'revoke-user-sessions',
      group: 'sessions',
      method: 'DELETE',
      path: '/api/auth/users/{userId}/sessions',
      title: 'Завершить все сессии пользователя',
      access: 'Sessions.RevokeOthers',
      csrf: 'Да',
      success: '204',
      errors: '400 · 401 · 403 · 404 · 409',
      note: 'Административный отзыв не удаляет cookie вызывающего пользователя.'
    })
  ];

  var emailRoutes = [
    route({
      id: 'confirm-page',
      group: 'email',
      method: 'HTML',
      path: '/account/confirm-email',
      title: 'Страница подтверждения почты',
      access: 'Анонимный',
      success: 'HTML',
      errors: '—',
      note: 'Открытие ссылки не расходует одноразовый токен; отправка формы — отдельный POST.',
      tag: 'при включённой почте'
    }),
    route({
      id: 'confirm-request',
      group: 'email',
      method: 'POST',
      path: '/account/confirm-email/request',
      title: 'Запросить письмо для подтверждения почты',
      access: 'Анонимный',
      csrf: 'Да',
      success: '202',
      errors: '400 · 403 · 429',
      note: 'Ответ не раскрывает, существует ли учётная запись.',
      tag: 'при включённой почте'
    }),
    route({
      id: 'confirm-apply',
      group: 'email',
      method: 'POST',
      path: '/account/confirm-email',
      title: 'Подтвердить почту по одноразовой ссылке',
      access: 'Одноразовый токен в теле',
      csrf: 'Да',
      success: '204',
      errors: '400 · 403 · 429',
      note: 'Недействительная или уже применённая ссылка даёт общий 400.',
      tag: 'при включённой почте'
    }),
    route({
      id: 'reset-page',
      group: 'email',
      method: 'HTML',
      path: '/account/reset-password',
      title: 'Страница установки нового пароля',
      access: 'Анонимный',
      success: 'HTML',
      errors: '—',
      note: 'Страница получает токен из фрагмента ссылки и ждёт подтверждения кнопкой.',
      tag: 'при включённой почте'
    }),
    route({
      id: 'reset-request',
      group: 'email',
      method: 'POST',
      path: '/account/reset-password/request',
      title: 'Запросить письмо для сброса пароля',
      access: 'Анонимный',
      csrf: 'Да',
      success: '202',
      errors: '400 · 403 · 429',
      note: 'Ответ не раскрывает, существует ли учётная запись.',
      tag: 'при включённой почте'
    }),
    route({
      id: 'reset-apply',
      group: 'email',
      method: 'POST',
      path: '/account/reset-password',
      title: 'Установить новый пароль по одноразовой ссылке',
      access: 'Одноразовый токен в теле',
      csrf: 'Да',
      success: '204',
      errors: '400 · 403 · 429',
      note: 'Успешный сброс отзывает активные сессии и публикует PasswordChanged.',
      tag: 'при включённой почте'
    })
  ];

  var healthRoutes = [
    route({
      id: 'health-live',
      group: 'health',
      method: 'GET',
      path: '/health/live',
      title: 'Liveness процесса',
      access: 'Анонимный',
      success: '200 · { "status": "ok" }',
      errors: '—',
      note: 'Не обращается к внешним зависимостям.'
    }),
    route({
      id: 'health-ready',
      group: 'health',
      method: 'GET',
      path: '/health/ready',
      title: 'Готовность сервиса',
      access: 'Анонимный',
      success: '200 · { "status": "ok" }',
      errors: '503 · { "status": "unavailable" }',
      note: 'Проверяет PostgreSQL запросом SELECT 1 с таймаутом около двух секунд.'
    }),
    route({
      id: 'openapi',
      group: 'health',
      method: 'GET',
      path: '/openapi/v1.json',
      title: 'Документ OpenAPI',
      access: 'Только окружение Development',
      success: '200 · JSON',
      errors: '404',
      note: 'Подключён только в Development. Scalar и Swagger UI не подключены.',
      tag: 'только Development'
    })
  ];

  var pipelineRoute = route({
    id: 'scan-text',
    group: 'pipeline',
    method: 'CQRS',
    path: 'ScanTextQuery',
    title: 'Поиск персональных данных в тексте',
    access: 'Только подтверждённая личность · RequireAuthentication',
    success: 'ScannedTextDto · { findings: [{ start, length, category }] }',
    errors: 'ValidationFailed · Unauthenticated · Forbidden',
    note: 'HTTP-маршрута пока нет. Вход — IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>. Текст: 1…1 000 000 единиц UTF-16; EntityCategory: Phone = 1, Email = 2, Inn = 3.',
    tag: 'CQRS · HTTP не подключён'
  });

  var apiGroups = [
    {
      id: 'auth',
      label: 'Вход и доступ',
      note: 'Основные операции Identity. Изменяющие запросы требуют HTTPS и CSRF.',
      routes: authRoutes
    },
    {
      id: 'users',
      label: 'Пользователи',
      note: 'Административное создание учётной записи.',
      routes: userRoutes
    },
    {
      id: 'sessions',
      label: 'Сессии',
      note: 'Свои устройства и административное управление сессиями других пользователей.',
      routes: sessionRoutes
    },
    {
      id: 'email',
      label: 'Почтовые действия',
      note: 'Подключаются только при Notifications:Enabled и заданном публичном HTTPS-адресе.',
      routes: emailRoutes
    },
    {
      id: 'health',
      label: 'Диагностика',
      note: 'Проверки доступности и документ OpenAPI.',
      routes: healthRoutes
    },
    {
      id: 'pipeline',
      label: 'Anonymization · CQRS',
      note: 'Прикладной конвейер уже есть; HTTP-слой ещё не подключён.',
      routes: [pipelineRoute]
    }
  ];

  var allRoutes = [];

  apiGroups.forEach(function (group) {
    group.routes.forEach(function (item) {
      allRoutes.push(item);
    });
  });

  window.AnonymizerKit = {
    escapeHtml: escapeHtml,
    esc: escapeHtml,
    sample: sample,
    user: user,
    sessions: sessions,
    demo: {
      email: DEMO_EMAIL,
      password: DEMO_PASSWORD,
      csrf: 'demo-csrf-token'
    },
    api: {
      groups: apiGroups,
      routes: allRoutes,
      httpCount: allRoutes.filter(function (item) {
        return item.group !== 'pipeline';
      }).length,
      pipeline: pipelineRoute
    }
  };
})();
