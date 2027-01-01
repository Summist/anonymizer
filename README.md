<div align="center">

<h1>Анонимизатор</h1>

<p><strong>Обратимое обезличивание документов для работы с ИИ-ассистентами</strong></p>

<p>Проект в ранней разработке · Развёртывание на сервере компании · Интерфейс на русском языке</p>

<p>
  <a href="https://github.com/Summist/anonymizer"><img alt="GitHub: Summist/anonymizer" src="https://img.shields.io/badge/GitHub-Summist%2Fanonymizer-181717?style=for-the-badge&logo=github&logoColor=white" /></a>
  <img alt=".NET 11" src="https://img.shields.io/badge/.NET-11-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" />
  <img alt="C# 15" src="https://img.shields.io/badge/C%23-15-512BD4?style=for-the-badge" />
  <img alt="PostgreSQL" src="https://img.shields.io/badge/PostgreSQL-БД-4169E1?style=for-the-badge&logo=postgresql&logoColor=white" />
</p>

<p>
  <img alt="Только WebUI" src="https://img.shields.io/badge/WebUI-только%20браузер-6C63FF?style=for-the-badge&logo=googlechrome&logoColor=white" />
  <img alt="Русский язык" src="https://img.shields.io/badge/язык-русский-2EA44F?style=for-the-badge" />
  <img alt="Российский продукт" src="https://img.shields.io/badge/продукт-российский-1F5FA8?style=for-the-badge" />
  <img alt="Лицензия Apache 2.0" src="https://img.shields.io/badge/лицензия-Apache--2.0-blue?style=for-the-badge&logo=apache&logoColor=white" />
  <img alt="Статус: ранняя разработка" src="https://img.shields.io/badge/статус-ранняя%20разработка-orange?style=for-the-badge" />
</p>

<p>
  <a href="#интерфейс">Интерфейс</a> · <a href="#статус-проекта">Статус</a> ·
  <a href="#возможности">Возможности</a> ·
  <a href="#архитектура">Архитектура</a> ·
  <a href="#производительность">Замеры</a> ·
  <a href="#быстрый-старт">Быстрый старт</a> ·
  <a href="#документация">Документация</a>
</p>

</div>

---

**Анонимизатор** разрабатывается для команд, которым нужно передать договор,
резюме или выписку внешнему ИИ-ассистенту без раскрытия персональных данных.
По замыслу пользователь проверит найденные фрагменты в браузере, заменит их
маркерами и после получения ответа восстановит исходные значения на сервере компании.

> [!IMPORTANT]
> Проект пока не готов к обработке реальных документов. Реализованы прикладное
> ядро Identity, сценарий анализа текста с синтетическими детекторами,
> общий механизм транзакционной доставки событий (Outbox/Inbox) и
> HTTP API Identity, подключённый WebUI и почтовые шаблоны. Загрузки
> документов, реальных детекторов и обратимого обезличивания пока нет.
> Используйте для экспериментов только синтетические данные.

## Интерфейс

В [WebUI](frontend/README.md) показаны визуальное направление
Anonymizer и принцип замены выбранных значений маркерами. Интерактивная 3D-сцена
на Three.js демонстрирует обработку синтетической таблицы: можно запускать,
приостанавливать и переключать строки, а после завершения выгрузить пример CSV.
Демонстрация обезличивания не обрабатывает реальные документы и не создаёт
маркеры для восстановления. Сценарии Identity подключены к реальному серверу.

![Главная страница: интерактивная 3D-демонстрация обезличивания](docs/screenshots/frontend-home.png)

[Демонстрация обработки](docs/screenshots/frontend-demo.png).

### Вход и регистрация

Формы используют HTTPS API Identity с серверными сессиями и CSRF-защитой.
Регистрация обычного пользователя требует подтверждения почты перед входом.

<table>
  <thead>
    <tr><th>Вход</th><th>Регистрация</th></tr>
  </thead>
  <tbody>
    <tr>
      <td align="center"><img src="docs/screenshots/frontend-login.png" alt="Экран входа" width="420" /></td>
      <td align="center"><img src="docs/screenshots/frontend-register.png" alt="Экран регистрации" width="420" /></td>
    </tr>
  </tbody>
</table>

[Мобильный экран регистрации](docs/screenshots/frontend-register-mobile.png).

### Первичная настройка, аккаунт и 404

Первая учётная запись администратора создаётся по отдельному секрету настройки.
После входа доступны данные профиля, управление собственными сессиями, смена
пароля и административные сценарии в пределах выданных разрешений.

<table>
  <thead>
    <tr><th>Первичная настройка</th><th>Личный кабинет</th></tr>
  </thead>
  <tbody>
    <tr>
      <td align="center"><img src="docs/screenshots/frontend-setup.png" alt="Создание первого администратора" width="420" /></td>
      <td align="center"><img src="docs/screenshots/frontend-account.png" alt="Мой аккаунт" width="420" /></td>
    </tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th>Управление сессиями</th><th>Страница 404</th></tr>
  </thead>
  <tbody>
    <tr>
      <td align="center"><img src="docs/screenshots/frontend-sessions.png" alt="Список активных сессий" width="420" /></td>
      <td align="center"><img src="docs/screenshots/frontend-404.png" alt="Страница не найдена" width="420" /></td>
    </tr>
  </tbody>
</table>

[Мобильная страница 404](docs/screenshots/frontend-404-mobile.png).

### Почтовые уведомления

Для трёх писем Identity обновлён общий HTML-макет Razor в модуле Notifications.
Показаны синтетические браузерные превью, а не письма из реального почтового ящика.

<table>
  <thead>
    <tr><th>Подтверждение почты</th><th>Сброс пароля</th><th>Пароль изменён</th></tr>
  </thead>
  <tbody>
    <tr>
      <td align="center"><img src="docs/screenshots/email-confirmation.png" alt="Подтверждение почты" width="260" /></td>
      <td align="center"><img src="docs/screenshots/email-password-reset.png" alt="Сброс пароля" width="260" /></td>
      <td align="center"><img src="docs/screenshots/email-password-changed.png" alt="Пароль изменён" width="260" /></td>
    </tr>
  </tbody>
</table>

Для реальной работы с Identity запустите [локальный HTTPS-стенд](deploy/README.md#https-для-identity).
Для отдельной визуальной разработки:

```bash
npm --prefix frontend ci
npm --prefix frontend run dev
```

Откройте http://127.0.0.1:5187/ в браузере.


## Статус проекта

Прикладные сценарии **Identity** и **Anonymization** используют общие
контракты CQRS и единый конвейер авторизации и валидации из `BuildingBlocks`.
[Вход по HTTP](src/Modules/Identity/docs/AUTHENTICATION.md#вход-по-http) выдаёт cookie серверной сессии. Доступны
[чтение профиля и выход](src/Modules/Identity/docs/AUTHENTICATION.md#профиль-и-выход).
Регистрация доступна через HTTP; подключение Anonymization к HTTP ещё предстоит. В **Notifications**
реализованы очередь, три шаблона Razor и отправка через SMTP.
[Подтверждение почты и восстановление доступа](src/Hosts/Anonymizer.Web.Api/README.md#одноразовые-ссылки)
доступны при включённой доставке и заданном публичном адресе HTTPS.

| Компонент | Что реализовано | Что предстоит |
|---|---|---|
| [Identity](src/Modules/Identity/README.md) | Первичная настройка администратора, самостоятельная регистрация, административное создание пользователя, смена пароля, просмотр и отзыв серверных сессий, системные роли и разрешения, подтверждение почты, восстановление пароля, HTTP API всех реализованных сценариев, cookie-аутентификация и защита изменяющих маршрутов от CSRF | Аудит |
| [Anonymization](src/Modules/Anonymization/README.md) | Домен текста и находок, `ScanText` в общем CQRS-конвейере, оконная обработка, сортировка и дедупликация находок; тесты с управляемыми детекторами | Реальные детекторы, адаптеры форматов, хранилище, HTTP/Worker, маркеры и восстановление |
| [BuildingBlocks](src/BuildingBlocks/README.md) | Контракты команд и запросов, типизированные результаты, авторизация, валидация, регистрация конвейеров, контракты интеграционных событий и общие расширения | Расширение общих компонентов по мере необходимости модулей |
| [Infrastructure](src/Infrastructure/README.md) | Общая регистрация PostgreSQL (`NpgsqlDataSource`), транзакционный Outbox и Inbox, сериализация событий, диспетчеризация, воркер с повторами и метриками | Другие инфраструктурные адаптеры |
| [Web.Api](src/Hosts/Anonymizer.Web.Api/README.md) | Проверки доступности, PostgreSQL, OpenAPI в Development, полный HTTP API реализованных сценариев Identity, cookie-аутентификация, фоновая доставка, формы подтверждения почты и сброса пароля | Подключение Anonymization |
| [WebUI](frontend/README.md) | Интерактивный демонстратор, реальные формы Identity, первичная настройка, личный кабинет, сессии, административные операции, 404 | Рабочие экраны Anonymization |
| Projects | Запланирован | Проекты, документы, файлы и ревизии |
| Jobs | Запланирован | Очередь и выполнение заданий |
| Audit | Запланирован | Журнал действий |
| [Notifications](src/Modules/Notifications/README.md) | Приём событий через Inbox, очередь писем в PostgreSQL, подтверждение почты, восстановление пароля и уведомление о смене пароля через SMTP с повторами | Уведомления в браузере |

### Identity

В модуле доступны 18 прикладных сценариев через `IPipeline`.
Серверные сессии проверяются по непрозрачному токену; в PostgreSQL
хранится только его хеш. Пользователь управляет своими сессиями,
администратор при наличии соответствующего разрешения может просматривать
и отзывать сессии других пользователей. Смена собственного пароля
атомарно обновляет данные учётной записи и отзывает все активные сессии.
Модуль владеет схемой PostgreSQL `identity`.

[Архитектура и сценарии Identity](src/Modules/Identity/README.md) ·
[Управление сессиями и смена пароля](src/Modules/Identity/docs/USE-CASES.md)

### Anonymization

[`ScanText`](src/Modules/Anonymization/README.md#сценарий-scantext)
принимает строку длиной до 1 000 000 единиц UTF-16, требует подтверждённой
личности (`[RequireAuthentication]`) и использует обычный или оконный путь
детекторов. Точные дубликаты удаляются, пересечения сохраняются; результат
отсортирован по началу, длине и категории. Реальных детекторов и HTTP-доступа
пока нет; текущие проверки используют синтетические находки.

[Состояние разработки и ограничения](docs/STATUS.md).

### Транзакционная доставка событий

В `main` реализованы Outbox (T-0014) и общий Inbox (T-0015).
Identity владеет таблицей `identity.outbox_messages`; при публикации событие
сохраняется в той же транзакции, что и бизнес-изменения. Общий воркер поддерживает доставку
с семантикой at-least-once, конкурентным захватом и ограниченными повторами.
Inbox обеспечивает идемпотентность бизнес-изменений получателя через
составной ключ `(EventId, ConsumerId)` в его собственной схеме PostgreSQL.
Связка проверена на реальной БД, включая гонки, откаты и повторную доставку.
При успешной смене пароля Identity сохраняет `PasswordChanged` в той же
транзакции, что и отзыв сессий. Notifications запрашивает подтверждённый адрес
и сохраняет письмо вместе с квитанцией Inbox. Доставка в [Web.Api](src/Hosts/Anonymizer.Web.Api/README.md#отправка-писем)
включается через `Notifications:Enabled` после применения миграций.

[Общая инфраструктура](src/Infrastructure/README.md) ·
[ADR-0007](docs/decisions/ADR-0007-transactional-messaging.md).
В T-0017 прошли все 1 562 теста, включая 325 тестов интеграционного проекта.
Отдельная [сквозная проверка в Docker](src/Modules/Notifications/docs/TESTING.md#сквозная-проверка-в-docker)
охватывает три письма, пересоздание API и повтор доставки после остановки Mailpit.

### Ближайшие шаги

1. Реализовать реальные детекторы телефонов, адресов электронной почты и ИНН и проверить их на синтетическом корпусе.
2. Реализовать реальные оконные детекторы и проверить их с оконным путём на пропуски и дубликаты на границах; сам путь, порог 250 000, стыки, суррогаты, отмена и fallback уже покрыты сквозными тестами с управляемыми двойниками.
3. Подключить Anonymization к хосту.

Первая продуктовая цель — [обезличивание и восстановление TXT и Markdown](docs/ROADMAP.md#этап-1--сквозной-цикл-на-txtmd).

## Возможности

После реализации полного цикла пользователю будут доступны следующие возможности.

| Возможность | Что даёт |
|---|---|
| **Self-hosted обработка** | Документы, ключи и результаты остаются на инфраструктуре компании. |
| **Человек в цикле** | Автоматика предлагает находки, окончательное решение принимает сотрудник. |
| **Обратимые маркеры** | Одна сущность получает один стабильный маркер во всём проекте; оригиналы восстанавливаются после ответа ИИ. |
| **Сохранение формата** | DOCX остаётся DOCX, XLSX — XLSX: структура и оформление документа не теряются. |
| **Проверка остатков** | После экспорта файл проверяется повторно; при найденных остатках возвращается в ревью. |
| **Понятные решения** | У каждой находки есть категория, диапазон, уверенность и причина. |
| **Безопасные умолчания** | Нет скрытых сетевых вызовов и телеметрии; обязательный антивирус работает по принципу fail-closed. |

## Как это работает

Планируемый путь документа от загрузки до восстановления

```mermaid
flowchart LR
    U1["Загрузка документа"] --> A1["Антивирус и анализ"]
    A1 --> U2["Ревью находок"]
    U2 --> A2["Маркеры и экспорт"]
    A2 --> A3["Проверка остатков"]
    A3 -->|Остатки найдены| U2
    A3 -->|Чисто| U3["Отправка во внешний ИИ"]
    U3 --> X1["Внешний ИИ"]
    X1 --> U4["Импорт ответа"]
    U4 --> A4["Восстановление оригиналов"]
```

Пользователь сам передаст обезличенный файл ассистенту и загрузит ответ
в веб-интерфейс. Исходный документ и соответствия маркеров останутся
на инфраструктуре компании.

## Стек

В таблице приведён целевой стек. Состав текущего решения показан ниже.

| Слой | Технологии |
|---|---|
| **WebUI** | React 19, TypeScript в строгом режиме, Vite |
| **Бэкенд** | .NET 11, C# 15, ASP.NET Core API, Worker |
| **Хранение** | PostgreSQL, MinIO (S3-совместимое объектное хранилище) |
| **Безопасность** | ClamAV, корпоративные AV-адаптеры и KMS/Vault — по плану |
| **Документы** | TXT/MD, DOCX, XLSX, CSV; PDF и OCR — позже |

## Архитектура

Проект строится как модульный монолит. В [решении](src/Anonymizer.slnx)
сейчас 16 проектов. Стрелки показывают ссылки между проектами.

```mermaid
flowchart LR
    ModuleTests["Anonymization.Tests"] --> Anon["Anonymization"]
    ModuleTests --> Bench["Anonymization.Benchmarks"]
    Bench --> Anon
    Anon --> Blocks["BuildingBlocks"]
    Integration["Integration.Tests"] --> Api["Web.Api"]
    Integration --> Infra["Infrastructure"]
    IdentityTests["Identity.Tests"] --> Identity
    NotificationTests["Notifications.Tests"] --> Notifications
    NotificationChecks["Notifications.E2E"] --> Identity
    NotificationChecks --> Notifications
    Notifications --> Blocks
    Notifications --> IdentityContracts
    Notifications --> Infra
    Integration --> Notifications
    IdentityBench["Identity.Benchmarks"] --> Identity
    BlockTests["BuildingBlocks.Tests"] --> Blocks
    BlockTests --> HttpBlocks["BuildingBlocks.AspNetCore"]
    HttpBlocks --> Blocks
    Integration --> Identity
    Integration --> IdentityContracts["Identity.Contracts"]
    Identity --> IdentityContracts
    IdentityContracts --> Blocks
    Identity --> Blocks
    Identity --> HttpBlocks
    Identity --> Infra
    Infra --> Blocks
    Api --> Infra
    Api --> Identity
    Api --> Notifications
```

[Identity.Contracts](src/Modules/Identity/Contracts/Anonymizer.Identity.Contracts.csproj)
содержит события `EmailConfirmationRequested`, `PasswordResetRequested` и
`PasswordChanged`. При подключении Identity модуль [регистрирует все три события](src/Modules/Identity/Identity/Infrastructure/DependencyInjection/IdentityIntegrationEventExtensions.cs)
для общего сериализатора Outbox.

[Web.Api](src/Hosts/Anonymizer.Web.Api/README.md) использует
[общую инфраструктуру](src/Infrastructure/README.md) для подключения к PostgreSQL.
Сценарий `ScanText` работает внутри библиотеки и пока не доступен через HTTP;
хост пока не подключает `AddAnonymizationModule`.
[BuildingBlocks](src/BuildingBlocks/README.md) предоставляет контракты команд
и запросов, общие результаты, технические расширения и конвейер авторизации и валидации. Через него
проходят четырнадцать операций Identity и `ScanText`; для `ScanText` потребитель
отдельно регистрирует детекторы и `IPermissionChecker`. Подробности —
[ADR-0006](docs/decisions/ADR-0006-anonymization-application-pipeline.md) и
[документация Anonymization](src/Modules/Anonymization/Anonymization/docs/ARCHITECTURE.md).

Подробнее о [границах модулей](docs/ARCHITECTURE.md) и [расположении кода](docs/CODE-MAP.md).

## Производительность

Перед оптимизацией сравниваем варианты на одинаковых синтетических данных.
Измеряем время, объём выделений и память, которую удерживает результат.
В стенде есть микробенчмарки доменных значений, коллекций, текста и JSON, а
также синтетические замеры `ScanText`, кандидатов нормализации и очереди.
Стенд запускается отдельно от тестов. Он уже адаптирован к контракту T-0011:
`ScanTextPipelineBenchmarks` переработан, `ScanTextBenchmarkInputs` задаёт шесть
независимых сценариев, а все девять профилей `ScanBatchWorker` покрыты
correctness-тестами. Долгие BenchmarkDotNet-замеры не запускались, новых
чисел производительности T-0011 нет; матрица и методика — в
[README стенда](src/benchmarks/Anonymizer.Anonymization.Benchmarks/README.md). Числа T-0010 в
[отчёте](src/benchmarks/Anonymizer.Anonymization.Benchmarks/docs/T-0010-domain-performance.md)
относятся к указанным там ревизиям и не являются RPS продукта или метриками
T-0011.

```bash
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- --list flat
```

[Команды, результаты и ограничения замеров](src/benchmarks/Anonymizer.Anonymization.Benchmarks/README.md).

## Быстрый старт

Выполняйте команды из корня репозитория. Базовая версия .NET SDK в
[global.json](global.json) — `11.0.101`. Сборка и быстрые тесты работают
без Docker. Для скриптов нужен PowerShell, для интеграционных тестов —
доступный Docker. Testcontainers запускает PostgreSQL 18 и Mailpit.


```bash
# Сборка решения
dotnet restore src/Anonymizer.slnx
dotnet build src/Anonymizer.slnx -c Debug --no-restore --nologo -v:m

# Тесты Anonymization (без Docker)
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build -v:q

# Тесты Identity, Notifications и общих компонентов (без Docker)
dotnet test src/tests/Anonymizer.Identity.Tests --no-build -v:q
dotnet test src/tests/Anonymizer.Notifications.Tests --no-build -v:q
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests --no-build -v:q

# Быстрая локальная проверка без Docker
pwsh ./scripts/check.ps1 -Quick

# Полная проверка с интеграционными тестами (нужен Docker Desktop)
pwsh ./scripts/check.ps1 -Full

# Отдельная проверка доставки почты (PowerShell 7.4+ и Docker Compose)
pwsh ./scripts/check-docker-notifications.ps1
```

### Запуск в Docker (локальная разработка)

```bash
docker compose -f deploy/docker-compose.dev.yml up -d --build --wait
```

Compose собирает общий образ Web.Api и WebUI, запускает PostgreSQL 18 и Mailpit.
Сайт доступен по `http://localhost:5080/`, API — на том же порту. PostgreSQL и Mailpit
работают в отдельных внутренних сетях Docker без опубликованных портов.
Данные базы и тестовые письма сохраняются в именованных томах.
[Настройки, запуск и проверка](deploy/README.md). Производственное развёртывание пока не настроено.

### Запуск Web.Api

**До запуска** задайте `ConnectionStrings:Postgres` через пользовательские секреты
.NET или переменную окружения `ConnectionStrings__Postgres`. Без этой настройки
хост не запустится. [Примеры настройки](src/Hosts/Anonymizer.Web.Api/README.md#запуск).

```bash
dotnet run --project src/Hosts/Anonymizer.Web.Api
```

Профиль разработки по умолчанию слушает `http://localhost:5080`.

| Запрос | Что проверяет |
|---|---|
| `GET /health/live` | Процесс запущен. Обращения к базе нет. |
| `GET /health/ready` | PostgreSQL отвечает на `SELECT 1`. При недоступной базе хост возвращает 503. |
| `GET /openapi/v1.json` | Спецификация API в окружении `Development`. |

## Документация

| Раздел | Документы |
|---|---|
| **О продукте** | [Видение](docs/VISION.md) · [Роадмап](docs/ROADMAP.md) · [Статус](docs/STATUS.md) |
| **Модули** | [Identity](src/Modules/Identity/README.md) · [Anonymization](src/Modules/Anonymization/README.md) · [BuildingBlocks](src/BuildingBlocks/README.md) · [Infrastructure](src/Infrastructure/README.md) · [Web.Api](src/Hosts/Anonymizer.Web.Api/README.md) |
| **Разработка** | [Архитектура](docs/ARCHITECTURE.md) · [Конвенции](docs/CONVENTIONS.md) · [Тестирование](docs/TESTING.md) · [Карта кода](docs/CODE-MAP.md) · [Словарь терминов](docs/GLOSSARY.md) |
| **Эксплуатация** | [DevOps](docs/DEVOPS.md) · [Наблюдаемость](docs/OBSERVABILITY.md) · [Runbook'и](docs/RUNBOOKS.md) · [Безопасность](SECURITY.md) |
| **Решения** | [ADR-0000 — исходные архитектурные решения](docs/decisions/ADR-0000-current-solution.md) · [ADR-0003 — домен Anonymization](docs/decisions/ADR-0003-anonymization-domain.md) · [ADR-0006 — ScanText в общем конвейере](docs/decisions/ADR-0006-anonymization-application-pipeline.md) · [ADR-0007 — транзакционная доставка](docs/decisions/ADR-0007-transactional-messaging.md) · [Все документы](docs/README.md) |

## Участие

Перед pull request прочитай [CONTRIBUTING.md](CONTRIBUTING.md) и [AGENTS.md](AGENTS.md). Документация, интерфейс и коммиты ведутся на русском, идентификаторы кода — на английском. Разработкой руководит мейнтейнер: план и тесты согласуются до реализации, merge выполняет человек.

## Безопасность

Не сообщай об уязвимостях в публичных issues и не прикладывай реальные персональные данные. Порядок приватного сообщения описан в [SECURITY.md](SECURITY.md).

## Лицензия

Проект распространяется по лицензии [Apache-2.0](LICENSE). Уведомления о сторонних компонентах — в [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

<div align="center">

<sub>Apache-2.0 · Русский язык · Только WebUI</sub>

</div>
