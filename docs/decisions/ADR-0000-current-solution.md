# ADR-0000: Текущий снимок решения

**Статус:** принято
**Дата:** 2026-12-20
**Актуализировано:** 2026-12-26
**Дополнено:** 2026-12-27

> **Актуализация от 2026-12-26.** Снимок дополнен по фактическому состоянию
> ветки T-0006: в `Identity` добавлены самостоятельная регистрация и
> административное создание пользователя, общие компоненты профиля и
> production-реализация `IUserRegistrationService`; ниже уточнены перечень
> union, валидируемых конвейеров и границы сохранения. Исторический контекст
> этапа 0 и ранее записанные решения сохранены.
>
> **Актуализация от 2026-12-26 (T-0006): рефакторинг Identity, серверные
> сессии и проверка паролей.** Следующий этап той же ветки: порты Login и
> GetCurrentUser получили production-адаптеры, структура Application
> сгруппирована по назначению, выпуск и проверка сессий вынесены в
> `SessionIssuer`/`SessionValidator`, добавлены `CurrentUser`,
> `PasswordVerifier`, `DummyPasswordHash`/`DummyPasswordHashCache`,
> репозитории и тонкая `IdentityUnitOfWork`, бенчмарки `PersonNameRules` и
> документация модуля. В T-0018 реализована проверка сессии из cookie.
> Настройка, почтовые формы, вход и выход защищены от CSRF. Сводный раздел —
> в конце документа; [ADR-0002](ADR-0002-identity-local-auth.md) и
> [ADR-0004](ADR-0004-cqrs-validation-pipeline.md) дополнены отдельными
> актуализациями. Исторические решения ниже сохранены.
>
> **Дополнение от 2026-12-27 (T-0006): системная авторизация и permissions.**
> Принят [ADR-0005](ADR-0005-authorization-and-permissions.md): системная
> авторизация реализована в `BuildingBlocks.Authorization`/`Pipeline` и
> Identity; внешний результат любого CQRS-сценария —
> `Result<TResult, PipelineError>`; `ValidatedSession` и `CurrentUser`
> получили роль; `Admin` имеет полный доступ к данным без членства в
> проекте, а альтернатива с ограничением `Admin` членством отклонена.
> Ресурсная модель (проектные роли, владельцы, точечные и документные
> permissions, таблицы `projects.*`) — только план. Исторические разделы и
> диаграммы ниже сохранены как история; заменённые решения перечислены в
> разделе «Дополнение от 2026-12-27» в конце документа.

> **Дополнение от 2026-12-27 (имя стенда замеров Anonymization).** Стенд
> замеров `Anonymization` переименован в
> `Anonymizer.Anonymization.Benchmarks`; исторические упоминания в разделе
> «Физическая структура» сохранены.

## Контекст

Проект находится на этапе 0: есть документация, пустое решение и
подготовленные скрипты; production-кода ещё нет. До первого коммита
история решений пересобрана в один чистый базовый ADR. Прежние черновые
ADR-0001…ADR-0005 удалены. Этот документ фиксирует крупные архитектурные и
организационные решения. Повседневные правила стиля, документации методов и
ревью ведутся в [CONVENTIONS.md](../CONVENTIONS.md), а текущее состояние — в
[STATUS.md](../STATUS.md). Следующие ADR, если понадобятся, начинаются с
ADR-0001 и фиксируют только значимые изменения относительно этого снимка.

## 1. Продукт, пользователь и границы

- Анонимизатор — российский русскоязычный self-hosted инструмент для
  безопасной работы с документами, которые сотрудники отправляют внешним
  ИИ-ассистентам.
- Единственный пользовательский интерфейс — WebUI в браузере. Отдельные
  десктоп- и мобильные приложения не планируются; каталог `desktop/`,
  формат `.anonproj`, Avalonia и DPAPI исключены из области продукта.
- Необязательные CLI и MCP в роадмапе — сервисные интерфейсы автоматизации,
  а не пользовательские приложения.
- Пользователь может иметь несколько проектов; проект содержит документы,
  ревизии, настройки и ссылки на ключи.
- Основной сценарий: загрузка документа в проект → антивирусная проверка →
  фоновый анализ и поиск ПДн → ручное ревью → выдача обратимых маркеров →
  экспорт с сохранением формата → проверка остатков → пользователь сам
  отправляет обезличенный файл во внешний ИИ → импорт ответа → восстановление
  оригиналов → новая ревизия и аудит.
- Если после экспорта найдены остатки, документ возвращается в ревью. Старая
  ревизия никогда не перезаписывается новой.
- Прямое восстановление — отдельный сценарий: пользователь загружает файл с
  маркерами и получает оригинал без предварительной загрузки, анализа,
  ревью и экспорта этого файла в текущей сессии.
- Внешний ИИ не входит в контур продукта: Анонимизатор не отправляет ему
  документы автоматически и не имеет встроенного чата с моделью.
- Вне рамок: публичный SaaS, мультитенантность, совместная работа в реальном
  времени, замена офисных редакторов, управление жизненным циклом
  документов, генерация фейковых данных как основной режим, автоматическое
  исправление юридических формулировок, гарантия соответствия 152-ФЗ или
  GDPR «из коробки».
- Язык интерфейса и документации — русский. Продукт позиционируется как
  российский; юридическая сертификация и реестр ПО пока не заявляются.

## 2. Стек и платформа

- Целевая платформа — **.NET 11**, язык **C# 15**, TFM `net11.0`.
- SDK фиксируется в `global.json`: `11.0.101`, `rollForward: latestFeature`,
  `allowPrerelease: false`. Версия языка — `15.0`.
- На дату решения .NET 11 находится в GA с 10 ноября 2026 года, это STS с
  поддержкой до 14 ноября 2028 года; .NET 10 LTS поддерживается до того же
  срока. Актуальные стабильные выпуски — .NET 11.0.1 и SDK 11.0.101.
  Источники: [Releases and support](https://learn.microsoft.com/en-us/dotnet/core/releases-and-support),
  [What's new in .NET 11](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/overview),
  [What's new in C# 15](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-15).
- Бэкенд: ASP.NET Core API (`Web.Api`) и Worker. Фронтенд: React 19,
  TypeScript в строгом режиме, Vite.
- Хранение: PostgreSQL (состояние, очереди, аудит), MinIO
  (S3-совместимое объектное хранилище), KMS/Vault для ключей.
- Антивирус: ClamAV как базовый сканер, позже корпоративные адаптеры
  (Kaspersky Scan Engine, ICAP, CLI).
- Документы: сначала TXT/MD, DOCX, XLSX, CSV; PDF/OCR — позже.
- Локально на момент решения установлен только SDK 10.0.401; для сборки
  нужен .NET 11 SDK 11.0.101. Конфигурация оболочки переводится на .NET 11
  без создания проектов и кода.
- Nullable reference types и implicit usings включены. Предупреждения — ошибки.
- Внешние NuGet-пакеты — только под конкретную задачу. FluentValidation
  используется в `BuildingBlocks` и валидаторах модулей (см. ADR-0004);
  MediatR, AutoMapper, Hangfire, MassTransit и универсальные DDD-фреймворки
  не используются.

## 3. Модульный монолит и физические проекты

Архитектурный стиль — **модульный монолит по бизнес-модулям**. Код
организуется вокруг возможностей продукта, а не вокруг глобальных слоёв
`Core`/`Application`/`Infrastructure`.

### Модули

| Модуль | Ответственность | Владеет данными |
|---|---|---|
| `Identity` | Пользователи (первичная настройка, самостоятельная регистрация и административное создание), локальный вход, сессии, роли и разрешения; позже AD/Negotiate, OIDC, LDAP | Схема `identity` |
| `Projects` | Проекты, документы, ревизии, контрольные точки, MinIO, ключи KMS/Vault, антивирус и карантин | Схема `projects`, бакеты MinIO, ссылки на ключи |
| `Anonymization` | Форматы, поиск ПДн, NER, находки, ревью, маркеры, каталог, экспорт, проверка остатков, прямое восстановление | Схема `anonymization` |
| `Jobs` | Очередь заданий в PostgreSQL: постановка, аренда, heartbeat, повторы, прогресс, отмена, dead-letter | Схема `jobs` |
| `Audit` | Append-only журнал действий пользователей и значимых операций | Схема `audit` |

- `Review`, экспорт, проверка остатков и восстановление — сценарии внутри
  `Anonymization`, а не отдельные модули.
- `Documents`, `Detection` и `Ner` — внутренние части `Anonymization`;
  `ProjectStorage` — внутренняя инфраструктура `Projects`.
- `Identity` отвечает за личность, вход, роли и разрешения. Доступ к
  конкретному проекту, документу или действию проверяет владелец объекта.
- `Jobs` не знает бизнес-логику: модули реализуют обработчики, а `Worker`
  загружает и запускает их.

### Физическая структура

Одно решение `src/Anonymizer.slnx`. Целевой состав с учётом
`Anonymizer.Infrastructure` из ADR-0001 и `Anonymizer.BuildingBlocks.Tests`
из ADR-0004 — **25 физических проектов**:

- **12 production-библиотек классов:**
  - `Anonymizer.BuildingBlocks` — 1;
  - `Anonymizer.Infrastructure` — 1;
  - контракты: `Anonymizer.Identity.Contracts`,
    `Anonymizer.Projects.Contracts`, `Anonymizer.Anonymization.Contracts`,
    `Anonymizer.Jobs.Contracts`, `Anonymizer.Audit.Contracts` — 5;
  - реализации модулей: `Anonymizer.Identity`, `Anonymizer.Projects`,
    `Anonymizer.Anonymization`, `Anonymizer.Jobs`, `Anonymizer.Audit` — 5.
- **3 исполняемых хоста:** `Anonymizer.Web.Api`, `Anonymizer.Worker`,
  `Anonymizer.Migrator`.
- **9 тестовых проектов:** `Anonymizer.BuildingBlocks.Tests`, `Anonymizer.Identity.Tests`,
  `Anonymizer.Projects.Tests`, `Anonymizer.Anonymization.Tests`,
  `Anonymizer.Jobs.Tests`, `Anonymizer.Audit.Tests`,
  `Anonymizer.Architecture.Tests`, `Anonymizer.Integration.Tests`,
  `Anonymizer.Security.Tests`.
- **1 исполняемый проект бенчмарков:** `Anonymizer.Benchmarks`.

Итого 15 production-проектов, 9 тестовых и 1 проект бенчмарков; всего 25.
Фактически в ветке T-0006 созданы восемь проектов: `Anonymizer.BuildingBlocks`,
`Anonymizer.Infrastructure`, `Anonymizer.Identity`, `Anonymizer.Web.Api`,
`Anonymizer.BuildingBlocks.Tests`, `Anonymizer.Identity.Tests`,
`Anonymizer.Integration.Tests` и профильный проект бенчмарков
`Anonymizer.Identity.Benchmarks` (целевой `Anonymizer.Benchmarks` он не
заменяет). Остальные целевые проекты появятся вместе с модулями. Фронтенд —
отдельный npm-проект и в эти 25 проектов не входит.

Внутри модуля `Domain`, `Application`, `Infrastructure`, `Presentation` —
папки одного проекта реализации, а не отдельные `.csproj`. Простые модули
`Jobs` и `Audit` не обязаны содержать все слои.

Целевые каталоги: `src/BuildingBlocks`, `src/Modules/<Модуль>`,
`src/Hosts`, `src/tests`, `src/benchmarks`, `frontend/`, `deploy/`,
`fixtures/corpus/`, `docs/`. Историческая запись этапа 0 сохранена в ADR-0002;
в ветке T-0006 уже существуют `BuildingBlocks`, `Infrastructure`, `Web.Api`,
модуль `Identity` и три тестовых проекта. Целевой состав остальных модулей
описан в [ARCHITECTURE.md](../ARCHITECTURE.md).

### `BuildingBlocks`

Один минимальный общий проект. Допустимо:

- `CQRS/` — собственные интерфейсы `ICommand`, `ICommandHandler`, `IQuery`,
  `IQueryHandler` без изменений и без MediatR;
- `Pipeline/` — единый `IPipeline<TRequest, TResponse>`, типизированные адаптеры
  handler-ов (`Adapters/`) и общие декораторы (`Decorators/ValidationDecorator`);
- `DependencyInjection/` — централизованная регистрация конвейеров через
  стандартный Microsoft DI без рефлексии и сканирования сборок;
- `Results/` — общие технические типы результатов операций:
  `Result<TValue, TError>`, `OperationError`, `Unit`, `ValidationFailed`,
  `FieldError` и extension-методы `ValidationFailedExtensions` для
  преобразования ошибок FluentValidation;
- при реальной необходимости — типизированные идентификаторы вроде
  `EntityId<T>`; время — встроенный `TimeProvider`.

Запрещено: доменные типы, коды и правила, бизнес-логика, `DbContext`, SQL,
миграции, репозитории, базовые `Entity`/`AggregateRoot`, HTTP, middleware,
адаптеры MinIO/KMS/ClamAV/AD/NER/форматов, настройки наблюдаемости.
`FluentValidation` используется для валидаторов, общего декоратора и
extension-методов преобразования ошибок. `IJobQueue` принадлежит
`Jobs.Contracts`, `IAuditRecorder` — `Audit.Contracts`.

### Границы и взаимодействие

- У каждого модуля своя схема PostgreSQL, миграции и `DbContext`, если он
  использует EF Core. Физическая база одна.
- Модуль не читает и не изменяет таблицы другого модуля, не использует чужой
  `DbContext`; прямые SQL-соединения между схемами модулей запрещены.
- Другие модули видят только `*.Contracts`: команды, запросы, DTO,
  интеграционные контракты. Внутренние слои чужого модуля недоступны.
- Синхронный вызов внутри процесса допустим через контракт, когда ответ
  нужен сразу. Длительная работа выполняется через `Jobs`.
- Сохранение изменений выполняет инфраструктура затронутого модуля в его
  собственной транзакции PostgreSQL. В Identity это явные EF-транзакции
  `SessionIssuer` (выпуск сессии), сервисов первичной настройки и регистрации;
  `IIdentityUnitOfWork` — локальный порт только с `SaveChangesAsync`, без
  методов конкретных сценариев. Общего `IUnitOfWork` в `BuildingBlocks` нет.
  Межмодульные события передаются по контрактам. Для публикации из Identity
  реализован транзакционный Outbox. Для получателей реализован общий
  механизм Inbox. Прямой доступ к чужим таблицам запрещён.
- Модули не ссылаются на хосты. Хосты — тонкие точки сборки, знающие все
  модули. Направления зависимостей проверяются
  `Anonymizer.Architecture.Tests`.
- У каждого модуля есть `README.md` с навигацией и подробная документация в
  `docs/`: архитектура и слои, сценарии, аутентификация, модель данных, карта
  классов и тесты. README `BuildingBlocks` фиксирует допустимое содержимое.
  README слоёв по умолчанию не ведутся; только для нетривиальных внутренних
  узлов вроде `Formats` или `PostgresQueue`. Для Identity созданы
  `src/Modules/Identity/README.md` и `docs/*.md`; они обновляются в
  том же изменении, что архитектура, зависимости или поведение модуля.

### Хосты, CQRS-lite и результаты

- `Web.Api` — постоянный процесс HTTP, WebSocket/SignalR и точки входа SPA.
- `Worker` — постоянный процесс исполнения заданий.
- `Migrator` — короткоживущая утилита: применяет миграции всех модулей и
  завершается. Не постоянный сервис и не бизнес-модуль.
- CQRS-lite внутри каждого модуля: команды и запросы разделены, публичный вход
  сценария — `IPipeline<TRequest, TResponse>`, общая
  PostgreSQL, сильная согласованность, без отдельных read-баз и eventual
  consistency на старте. Материализованные read-модели — по потребности.
- Ожидаемые результаты операций по умолчанию выражаются общим
  **`Result<TValue, TError>`** C# 15 из `Anonymizer.BuildingBlocks.Results`.
  Обычная форма — `Result<TValue, OperationError>`: `OperationError` содержит
  стабильный строковый `Code` и безопасное русское `Message`; константы кодов
  и типы ошибок принадлежат модулям. Для команд без значения используется
  `Result<Unit, OperationError>`. Когда нужен типизированный отказ, тот же
  generic применяется как `Result<TValue, TError>`, а для валидируемой
  CQRS-операции внешний результат — `Result<TResult, ValidationFailed>`.
  Отдельного `Result<T>` и `Outcome` с третьим слотом валидации нет.
- Конкретный `public readonly union` — точечный инструмент для нескольких
  семантически разных исходов с разными данными, реакциями или статусами
  (`InitialSetupResult`, `GetCurrentUserResult`, `SetupResult`, `LoginResult`).
  Сейчас в Identity это `InitialSetupResult` и `SetupResult` (первичная
  настройка), `RegisterResult` (самостоятельная регистрация),
  `CreateUserResult` (административное создание), `LoginResult` (вход),
  `GetCurrentUserResult` (текущий профиль) и `SessionIssueResult` (выпуск
  сессии: `Issued` или `CredentialsChanged`); рядом с портом
  `IUserRegistrationService` объявлены `SelfRegistrationResult` и
  `AdministrativeUserCreationResult`. Общие кейсы `SetupAlreadyInitialized`,
  `InitialSetupFailed`, `RegistrationConflict`, `RegistrationRoleUnavailable`
  переиспользуются, а кейсы по умолчанию (`SetupRequired`, `Unauthenticated`,
  `Forbidden`, `InvalidCredentials`, `ProfileUnavailable`) вложены в свои
  union. `ISessionValidator.ValidateAsync` возвращает штатный
  `Result<ValidatedSession, OperationError>` с кодом
  `IdentityErrorCodes.InvalidSession`, а не отдельный union.
  Бизнес-union не содержит `ValidationFailed`. Он объявляется
  верхнеуровневым типом в файле владельца, кейсы по умолчанию вкладываются в
  него, общие кейсы объявляются рядом и переиспользуются; успешные сущности и
  DTO переиспользуются. Простые операции с одним успехом и одним отказом
  (`User.Create`, `Role.Create`, `Session.Create`, `Session.Revoke`) используют
  `Result<T, OperationError>`, а не собственный `...Result`.
- Ожидаемые ошибки валидации по полям представлены общими
  `ValidationFailed`/`FieldError` из `BuildingBlocks.Results` только как
  `TError` внешнего `Result` валидируемой операции; `ValidationFailed` не входит
  в бизнес-union. Общий `ValidationDecorator` в `BuildingBlocks` выполняет все
  валидаторы FluentValidation и агрегирует ошибки; бизнес-обработчики не
  вызывают FluentValidation вручную. Общие правила и сообщения для команд
  создания учётной записи вынесены в `UserCreationValidator<TCommand>`, их
  наследуют `SetupCommandValidator`, `RegisterCommandValidator` и
  `CreateUserCommandValidator` (последний добавляет проверку роли), а единую
  нормализацию профиля и пароля задаёт `UserAccountInput`. Валидируемые
  сценарии Identity — Setup, Register, CreateUser и Login; GetCurrentUser
  остаётся невалидируемым запросом. Операции без валидации не оборачиваются в
  `Result<..., ValidationFailed>`. Типизированные адаптеры и регистрация
  закреплены в [ADR-0004](ADR-0004-cqrs-validation-pipeline.md).
- Результаты читаются только исчерпывающим `switch` expression напрямую по
  результату; запрещены `.Value is`, касты и `switch` по `.Value`,
  `if/else`-цепочки по вариантам, `switch`-statement и ветки `_`/`var`/
  `default` в union-switch (кроме явной технической ветки неизвестного enum).
  Валидируемый результат читается в два уровня: внешний `Result`, затем
  бизнес-union. В тестах допустим `Assert.IsType<T>` по одному варианту.
  Для нового типа-варианта конкретного union
  компилятор даёт CS8509; новый строковый код ошибки или член enum проверяется
  явными маппингами и тестами.
- Для состояний с поведением допустимы `closed`-иерархии. Результаты и
  конкретные union не являются EF-сущностями или транспортными DTO; на
  границе БД и HTTP — явные типы. Подробные правила — в разделе
  [«Результаты операций и union»](../CONVENTIONS.md#результаты-операций-и-union).
- Исключения — для неожиданных сбоев. Ожидаемые бизнес-отказы — типизированные
  варианты результата с кодом и понятным текстом причины, в том числе в
  доменных фабриках и операциях. Если разные причины должны выглядеть для
  клиента одинаково, текст причины остаётся внутренним: граница логирует его
  без PII и отдаёт общий безопасный ответ. Технические сбои, отмена и ошибки
  контракта остаются стандартными исключениями; отдельный класс доменного
  исключения не используется.

## 4. Асинхронная обработка и прогресс

- Очередь заданий хранится в PostgreSQL, схема `jobs`. Внешние брокеры
  (Redis, RabbitMQ, Kafka) на старте не используются.
- API принимает загрузку или команду, сохраняет состояние, задание и аудит и
  сразу возвращает `202 Accepted` с идентификатором задания; долгий HTTP не
  удерживается.
- `Jobs` использует Npgsql и явный SQL: аренда через `FOR UPDATE SKIP LOCKED`,
  heartbeat, освобождение зависших заданий, повторы с backoff, dead-letter.
  Обработчики идемпотентны по заданию и шагу.
- В нагрузке задания хранятся идентификаторы и ссылки на объекты, а не
  содержимое документов и ПДн.
- Прогресс и финальный статус сохраняются в PostgreSQL. API доставляет
  обновления через WebSocket/SignalR; при переподключении клиент получает
  снимок состояния по `job_id`. Polling или SSE — резервный путь. Проценты
  отражают реальные шаги; прогресс загрузки файла считает браузер.

## 5. Аудит, ошибки, Event Sourcing, Outbox и Saga

- `Audit` — append-only журнал бизнес-действий: вход, загрузка, ревью,
  экспорт, восстановление, отказ в доступе, системные операции. Поля: кто,
  когда, действие, результат, непрозрачные идентификаторы, объём и формат
  файла, корреляционный идентификатор, разрешённые счётчики в `metadata`.
- В аудите нет содержимого файлов, имён файлов, путей и ссылок на скачивание,
  оригиналов, маркеров и ПДн. Имя документа при необходимости запрашивается
  у `Projects` с проверкой прав. Если файл удалён, история действия с
  идентификатором и объёмом остаётся, но скачать файл нельзя.
- События аудита пишутся в той же транзакции, что и действие, через
  `IAuditRecorder`. Записи не изменяются и не удаляются приложением; очистка
  только по утверждённой политике хранения.
- Это **не Event Sourcing**: состояние по событиям не восстанавливается,
  replay и проекции не применяются. Полный Event Sourcing для домена не
  используется.
- Технические исключения, стектрейсы и диагностика в `Audit` не пишутся.
  Они идут в структурные JSON-логи и OTLP через `ILogger`/OpenTelemetry.
  Неожиданные исключения перехватываются на границах HTTP и Worker, не
  глотаются молча; пользователь получает безопасное сообщение и
  `correlation_id`. Сбой задания сохраняется в его статусе и повторяется или
  уходит в dead-letter. Если позже понадобится экран ошибок, появится
  отдельный модуль диагностики.
- **Outbox** применяется для доставки событий между независимыми
  транзакциями модулей. В T-0014 реализованы исходящая очередь Identity,
  публикация в рамках бизнес-транзакции и фоновая доставка с повторами.
  С T-0017 хост запускает обработку Outbox при `Notifications:Enabled=true`.
  Очередь заданий обработки документов
  остаётся отдельной. См. [ADR-0007](ADR-0007-transactional-messaging.md).
- **Inbox** в T-0015 позволяет модулю сохранить квитанцию и бизнес-изменения
  в одной транзакции PostgreSQL. Повтор с тем же идентификатором события и
  именем получателя пропускает уже выполненную операцию. В T-0017
  [Notifications](../../src/Modules/Notifications/README.md) использует этот механизм
  для постановки в очередь уведомления о смене пароля и заданий на
  подтверждение почты и сброс пароля.
- **Saga** не нужна: распределённых транзакций между сервисами нет. Долгий
  процесс — workflow с сохранёнными шагами, повторами и компенсациями внутри
  модульного монолита.

## 6. Данные, ORM, миграции и безопасность

- Первичная настройка Identity требует одноразового секрета из конфигурации.
  Отметка `identity.setup_completion` фиксируется атомарно с первым
  администратором и сохраняется при удалении пользователей.
  [Решение о первичной настройке](ADR-0002-identity-local-auth.md#7-первый-администратор).
- PostgreSQL — источник истины для состояния модулей. Текст документов в
  PostgreSQL не хранится; файлы находятся в приватных бакетах MinIO
  (`sources`, `processing`, `results`, `quarantine`, `restore`), доступ
  только через приложение.
- Базовый ORM: EF Core + Npgsql для `Identity`, `Projects`, `Anonymization`,
  `Audit`. Каждый модуль владеет своими сущностями, конфигурацией,
  `DbContext` и миграциями.
- `Jobs` использует Npgsql и SQL напрямую. Dapper не назначается модулям
  заранее и добавляется только после бенчмарка для конкретного горячего
  чтения или сложного запроса, если EF Core не укладывается в цель; Dapper
  работает с теми же таблицами и миграциями.
- `Migrator` применяет миграции всех модулей. Миграции не запускаются при
  старте API: это отдельный шаг развёртывания после бэкапа и до запуска
  новых версий API/Worker.
- `Directory.Packages.props` — черновой список; перед созданием проектов он
  пересматривается под .NET 11, лишние пакеты удаляются.
- Домен и адаптеры форматов не знают про ASP.NET Core, React, PostgreSQL,
  MinIO и файловую систему; сетевых вызовов в них нет.
- `SourceText` неизменяем; диапазоны проверяются по границам code points;
  выбранные замены не пересекаются. Одна сущность имеет одну категорию и
  стабильный номер во всём проекте; маркер не содержит исходное значение.
- Формат маркера:
  `⟦ANON-<тег-проекта>-<категория>-<номер>-<вариант>-<контрольная-сумма>⟧`;
  ASCII-диалект `[[ANON-...]]` принимается на входе. Контрольная сумма —
  keyed BLAKE2s. Оригинал не подставляется из другого проекта.
- Ключи проектов — конвертная схема: мастер-ключ организации в KMS/Vault,
  у каждого проекта свой ключ данных, зашифрованный мастер-ключом; каталог
  и зашифрованное содержимое проекта защищены ключом проекта. В environment
  и репозитории ключей нет. Локальный провайдер ключей допустим только для
  разработки.
- Прямое восстановление разбирает маркеры, проверяет тег проекта и
  контрольную сумму, находит каталог и ключ, проверяет политику
  `Restore__Scope`: `company` — любой аутентифицированный сотрудник может
  восстановить файл проекта компании (значение по умолчанию для
  однотенантного контура), `own_projects` — только проекты с доступом.
  Успех и отказ аудируются. Уничтожение ключа проекта делает его файлы
  невосстановимыми.
- Загрузки и экспорт проходят антивирус; недоступность обязательного
  сканера означает отказ (fail-closed). Заражённые файлы уходят в карантин.
- Внедрения предотвращаются архитектурно: параметризованный SQL, экранирование
  React, санитизация HTML-проекции и CSP, проверка структуры и лимиты
  распаковки ZIP/OOXML, защита от XXE, path traversal, formula injection,
  активного содержимого PDF, макросов и внешних связей. Для каждого класса
  есть синтетический корпус атакующих файлов и security-тесты, включая
  EICAR. Реальные документы и ПДн не попадают в репозиторий, логи, метрики,
  трейсы, аудит и сообщения об ошибках.

## 7. Наблюдаемость и DevOps

- Наблюдаемость опциональна: продукт работает без Grafana, Loki,
  Prometheus и OTel Collector. Приложение всегда отдаёт структурные JSON-логи
  без PII, `/health/live`, `/health/ready`; `/metrics` и OTLP включаются
  конфигурацией. Опциональный профиль `observability` поднимает
  Prometheus, Grafana, Loki, Tempo, OTel Collector и Alertmanager.
- Недоступность опционального стека не ломает продукт; обязательные
  зависимости безопасности проверяются readiness и работают fail-closed.
- Целевое развёртывание: Linux, Docker Compose, обратный прокси с TLS,
  приватные PostgreSQL и MinIO, один тенант. Kubernetes в первой версии не
  требуется. Поддерживается air-gapped контур: зеркала образов и пакетов,
  локальные сигнатуры ClamAV, KMS/Vault внутри сети.
- Секреты — из хранилища секретов; `.env` и примеры не содержат реальных
  значений. Бэкап включает PostgreSQL, нужные бакеты MinIO, конфигурацию без
  секретов и ссылки на KMS/Vault; цели RPO ≤ 24 ч, RTO ≤ 4 ч, учебное
  восстановление ежеквартально. Процедуры обновления, отката и инцидентов —
  в `docs/DEVOPS.md` и `docs/RUNBOOKS.md`.
- TDD обязательно: падающий тест → минимальная реализация. DDD применяется
  в лёгкой форме: богатый домен, единый язык, инварианты без лишней
  церемонии. Тесты: unit/property в проектах модулей, contract и golden для
  форматов, интеграционные с реальными зависимостями, архитектурные,
  security; E2E в `frontend/e2e`; мутации по расписанию.
- Оптимизация только после измерения: BenchmarkDotNet для горячих операций,
  нагрузочные замеры API/очереди, память NER, сравнение с базовой линией на
  одинаковом стенде и корпусе.

## 8. Обновления

- Production не делает `git pull`. Репозиторий разработки и CI — источник
  кода; на тег `vX.Y.Z` CI собирает образы API/Worker/SPA, публикует
  неизменяемые digest, changelog, подписанный манифест релиза и подпись.
- Приложение и updater читают подписанный манифест канала обновлений,
  например `stable.json`, с версией, digest, совместимостью и ссылками.
  Настройки: `Updates__FeedUrl`, `Updates__Channel=stable`,
  `Updates__PublicKey`, `Updates__AutoApply=false`.
- Обновление: проверка подписи и digest → бэкап → `Migrator` → новые образы
  → health-check и smoke-тест; при ошибке возврат предыдущих образов и при
  несовместимой миграции восстановление БД.
- Обновление применяет отдельный updater с минимальными правами (сначала
  скрипт/CLI в `deploy/`, позже при необходимости агент). API-контейнер не
  получает Docker socket и не обновляет сам себя. WebUI может показывать
  доступную версию и запускать согласованное администратором обновление.
- Автообновление по умолчанию выключено. Для air-gapped контура —
  офлайн-пакет с образами, манифестом, подписью и changelog. Простой
  `docker compose pull` или Watchtower не заменяют этот процесс.

## 9. Стиль, качество кода и линтер

- Язык: документация, интерфейс, комментарии, XML-doc, сообщения об ошибках,
  коммиты, pull request и issues — на русском; идентификаторы кода, имена
  файлов и путей — на английском. Служебные слова Git/GitHub и текст
  лицензии Apache-2.0 — на английском. Один файл — на одном языке.
- Глобальное решение: строгий стиль, nullable, предупреждения компилятора и
  анализаторов как ошибки, включённые стилевые анализаторы и генерация
  XML-документации. Конкретные правила `.editorconfig`, документации
  методов (включая приватные), комментариев и форматирования ведутся в
  [CONVENTIONS.md](../CONVENTIONS.md); их уточнение не требует нового ADR.
- Внешний StyleCop подключается отдельным решением только при нехватке
  встроенных анализаторов. Для фронтенда позже настраиваются ESLint/Prettier.
- TDD и тесты обязательны для любого поведения. Не ослаблять тесты ради
  зелёной сборки. Архитектурные тесты защищают границы модулей и запреты
  `BuildingBlocks`.
- Разработкой руководит мейнтейнер: он ставит задачу, утверждает план,
  тесты, имена, зависимости, коммиты и изменения безопасности. Агент не
  пушит, не выполняет merge, не переписывает историю и не коммитит без явной
  команды и одобренного текста коммита.
- Создание проектов, кода и README модулей отложено до отдельной задачи;
  история Git начинается с первого базового коммита.

## Последствия

- Один базовый документ описывает целостную архитектуру и крупные принятые
  решения; следующие ADR начинают новую историю изменений.
- .NET 11 и строгий линтер дают современный язык и автоматическую проверку
  стиля, но требуют SDK 11.0.101 в рабочем окружении и CI.
- Жёсткие ошибки стиля могут замедлить первый набор кода, зато стиль
  одинаков с первого файла и не требует ручных замечаний.
- Модульный монолит использует PostgreSQL для очередей. Для доставки
  интеграционных событий через Outbox не требуется внешний брокер.
  Saga и Event Sourcing не применяются.
- Проекты, код, README модулей, `.editorconfig`-проверка на реальном коде и
  сборка появятся позже; сейчас создаётся только документация и оболочка.

## Открытые вопросы

- Модель NER и итоговые метрики после бенчмарков.
- Провайдер KMS/Vault для корпоративного контура.
- Стратегия PDF/OCR.
- Финальное название и бренд, коммерческая модель, телеметрия.
- Состав и сроки хранения журнала аудита.

## Актуализация от 2026-12-26 (T-0006): рефакторинг Identity, серверные сессии и пароли

Раздел дополняет снимок фактическим состоянием ветки T-0006 и **не
переписывает исторические решения** выше. Где прежний текст говорил об
отсутствии адаптеров или о шести зависимостях Login, действует этот раздел.
Решения по регистрации и административному созданию сохранены; подробности —
в [ADR-0002](ADR-0002-identity-local-auth.md),
[ADR-0004](ADR-0004-cqrs-validation-pipeline.md) и документации модуля:
[README](../../src/Modules/Identity/README.md),
[ARCHITECTURE](../../src/Modules/Identity/docs/ARCHITECTURE.md),
[USE-CASES](../../src/Modules/Identity/docs/USE-CASES.md),
[AUTHENTICATION](../../src/Modules/Identity/docs/AUTHENTICATION.md),
[DATA-MODEL](../../src/Modules/Identity/docs/DATA-MODEL.md),
[CLASS-MAP](../../src/Modules/Identity/docs/CLASS-MAP.md),
[TESTING](../../src/Modules/Identity/docs/TESTING.md).

### Структура Identity и направление зависимостей

- `Domain` — сущности и правила (`User`, `Role`, `Session`,
  `EmailRules`, `UsernameRules`, `PersonNameRules`, `PasswordPolicy`,
  `UserRoleExtensions`, `IdentityErrorCodes`); не зависит от FluentValidation,
  EF Core и HTTP (осознанное исключение — наследование от `IdentityUser`/
  `IdentityRole`).
- `Application` не зависит от EF Core, `DbContext`, HTTP, `HttpContext`,
  `ClaimsPrincipal`, `IHttpContextAccessor` и `Infrastructure`. Каталог
  `Application/Common` удалён; компоненты сгруппированы по назначению:
  - `Application/Abstractions/Authentication`: `ICurrentUser` (`UserId?`,
    `SessionId?`), `IPasswordVerifier`, `ISessionTokenService`,
    `ISessionIssuer` (с `SessionIssueResult`: `Issued(Token, ExpiresAtUtc)` и
    `CredentialsChanged`; `Issued.ToString()` не содержит токен),
    `ISessionValidator` (с `ValidatedSession(UserId, SessionId)`);
  - `Application/Abstractions/Persistence`: `IUserRepository`,
    `ISessionRepository`, `IIdentityUnitOfWork`, `IUserProfileReader` с `UserProfile`;
  - `Application/Features/Setup`: `IInitialSetupService` с union-результатом;
  - `Application/Features/ChangePassword`: `IChangePasswordService`;
  - `Application/Abstractions/Services`: `IUserRegistrationService` с union-результатами;
  - `Application/Sessions`: `SessionLifetime.Default` (12 часов),
    `SessionTokenFormat` (43 символа base64url, `IsValid`);
  - `Application/Users/Creation`: `UserAccountInput`,
    `UserCreationValidator<TCommand>`, `RegistrationConflict`,
    `RegistrationRoleUnavailable`;
  - `Application/Users/Profiles`: `UserDto`,
    `UserProfileMapper`, `UserProfileViolation`;
  - `Application/Features`: `Setup`, `Register`, `CreateUser`, `Login`,
    `GetCurrentUser`.
- `Infrastructure` реализует порты и владеет EF Core, Identity Core и
  транзакциями:
  - `Infrastructure/Authentication`: `CurrentUser` (`internal`, scoped) над
    `IHttpContextAccessor` и `IdentityClaimTypes` (`UserId =
    ClaimTypes.NameIdentifier`, `SessionId = "session_id"`, `Role = ClaimTypes.Role`).
    `SessionAuthenticationHandler` использует `SessionCookie` и `ISessionValidator`
    и формирует доверенную личность текущего запроса.
  - `Infrastructure/Sessions`: `SessionIssuer`, `SessionValidator`,
    `SessionTokenService`;
  - `Infrastructure/Passwords`: `PasswordVerifier`, `DummyPasswordHash`,
    `DummyPasswordHashCache`;
  - `Infrastructure/Persistence`: `IdentityDbContext`, конфигурации, миграции,
    `Repositories/` (`SessionRepository`, `UserRepository`,
    `UserProfileReader`) и `IdentityUnitOfWork`;
  - `Infrastructure/Setup`: `InitialSetupService`;
    `Infrastructure/Registration`: `UserRegistrationService`;
    `Infrastructure/Users`: `UserAccountCreator`, `UserAccountCreationResult`;
  - `Infrastructure/DependencyInjection`: `AddIdentityModule`.
- `Identity.Contracts` содержит события и контракты чтения данных для писем.
  Хост всегда регистрирует Identity и сериализатор событий.
  [Слой Presentation](../../src/Modules/Identity/docs/ARCHITECTURE.md#почтовые-формы)
  подключает команды форм при включённой доставке и настроенном публичном адресе.
  Проверка серверной сессии включена независимо от доставки.
  Защита от CSRF включена на четырёх почтовых командах, при настройке, входе и выходе.
  `POST /api/auth/setup` создаёт первого администратора без сессии.
  `POST /api/auth/login` выдаёт cookie сессии. Для настройки, входа и почтовых форм
  действуют [отдельные лимиты](../../src/Modules/Identity/docs/AUTHENTICATION.md#вход-по-http).
  [Профиль и выход](../../src/Modules/Identity/docs/AUTHENTICATION.md#профиль-и-выход)
  используют текущую сессию. После успешного выхода сервер удаляет её cookie.

### Контракты, обработчики и результаты

- Внешние контракты сценариев сохранены: валидируемые Setup/Register/
  CreateUser/Login возвращают внешний `Result<..., ValidationFailed>`,
  `GetCurrentUserQuery` — `IPipeline<GetCurrentUserQuery,
  GetCurrentUserResult>` без валидационной обёртки. `ValidationFailed`
  остаётся только внешним `TError` и не входит в бизнес-union.
- `LoginCommandHandler` зависит ровно от трёх портов: `IUserRepository`,
  `IPasswordVerifier`, `ISessionIssuer` (а не от шести зависимостей, как было
  в предыдущем срезе). Последовательность: поиск по email → всегда
  `VerifyAsync` (с фиктивной проверкой для неизвестного) → отказ
  `InvalidCredentials` при неизвестном/неверном пароле, неактивной записи
  или повреждённом профиле → `GetRoleNamesAsync` → `UserProfileMapper.Map` →
  `ISessionIssuer.IssueAsync` → `LoginResult.Authenticated` либо
  `InvalidCredentials("Учётные данные изменились во время входа.")` для
  `CredentialsChanged`. Обработчик не генерирует токен/хеш, не создаёт
  сессию, не открывает транзакции, не сохраняет, не знает `TimeProvider`,
  срок жизни, валидацию и HTTP.
- `GetCurrentUserQueryHandler` зависит от `ICurrentUser` и
  `IUserProfileReader` с `UserProfile`; без `UserId` возвращает
  `GetCurrentUserResult.Unauthenticated` без обращения к БД.
- `SessionIssueResult` — конкретный `public readonly union` порта
  `ISessionIssuer`. `ISessionValidator.ValidateAsync` возвращает штатный
  `Result<ValidatedSession, OperationError>` с кодом
  `IdentityErrorCodes.InvalidSession` (`identity.invalid_session`) и пустым
  для клиента раскрытием причины; это не `ValidationFailed` и не
  бизнес-union. `ValidatedSession` содержит только `UserId` и `SessionId`.
  Полный перечень union и кодов — в
  [CONVENTIONS.md](../CONVENTIONS.md#результаты-операций-и-union) и
  [CLASS-MAP](../../src/Modules/Identity/docs/CLASS-MAP.md).

### Единица работы, репозитории и сохранение

- `IIdentityUnitOfWork` содержит только `SaveChangesAsync`; `TrySaveLoginAsync`
  удалён. `IdentityUnitOfWork` — тонкая обёртка над
  `IdentityDbContext.SaveChangesAsync`, без методов конкретных
  бизнес-сценариев. Транзакции, блокировки и проверка `SecurityStamp`
  принадлежат `SessionIssuer`, `InitialSetupService` и
  `UserRegistrationService`.
- `ISessionRepository` содержит только `AddAsync` и `FindByIdAsync`.
  `AddAsync` лишь добавляет сущность в контекст; `FindByIdAsync` намеренно
  возвращает отслеживаемую сессию для будущего отзыва через
  `Session.Revoke` и `SaveChangesAsync`. `UpdateAsync` и
  `FindByTokenHashAsync` удалены: проверка сессии использует
  специализированную `AsNoTracking`-проекцию `SessionValidator`.
- `UserRepository` читает без отслеживания: `FindByEmailAsync` — снимок по
  нормализованному email, `GetRoleNamesAsync` — проекцию имён ролей.
  `UserProfileReader` — `AsNoTracking`-проекция профиля и ролей без
  `PasswordHash`. Репозитории лежат в
  `Infrastructure/Persistence/Repositories`, `IdentityDbContext` и
  `IdentityUnitOfWork` — в `Infrastructure/Persistence`.

### Сессии, `CurrentUser`, пароли и конкурентность

- `SessionIssuer` (`Infrastructure/Sessions`, `internal`, scoped): зависит от
  `IdentityDbContext`, `ISessionTokenService`, `ISessionRepository`,
  `IIdentityUnitOfWork`, `TimeProvider`. В локальной EF-транзакции берёт
  `SELECT security_stamp ... WHERE id=@id AND is_active FOR SHARE`, сверяет
  отметку со снимком пользователя после проверки пароля, при расхождении
  возвращает `CredentialsChanged`; иначе `ISessionRepository.AddAsync` →
  `IIdentityUnitOfWork.SaveChangesAsync` → `CommitAsync`; `Issued` с сырым
  токеном и абсолютным сроком возвращается только после фиксации. Если
  контекст содержит несохранённые изменения, вызов отклоняется до выпуска
  токена. При сбое до фиксации транзакция откатывается. При потере связи
  во время фиксации результат в базе может быть неизвестен. Без подтверждения
  фиксации токен не выдаётся, отсоединяется только подготовленная сессия.
  Срок жизни — `SessionLifetime.Default` = 12 часов, момент — по `TimeProvider`.
- `SessionValidator` (`Infrastructure/Sessions`, `internal`, scoped):
  проверяет отмену, формат токена `SessionTokenFormat` (43 символа
  base64url), хеширует токен тем же `ISessionTokenService`, одним
  `JOIN`-запросом с `AsNoTracking` читает `Session` и `OwnerIsActive` без
  `PasswordHash` и профиля; действующей считается сессия с
  `Session.IsActiveAt(now)` (`RevokedAtUtc is null && now < ExpiresAtUtc`) и
  активным владельцем. Не хранит личность, не меняет `HttpContext`, не
  работает с cookie; изменения других контекстов видны при следующей
  проверке. Возвращает `ValidatedSession` или единый
  `OperationError(IdentityErrorCodes.InvalidSession, "Сессия недействительна.")`.
- `CurrentUser` (`Infrastructure/Authentication`, `internal`, scoped) —
  адаптер `ICurrentUser` над `IHttpContextAccessor`
  (`AddHttpContextAccessor`). Читает только основную аутентифицированную
  `ClaimsIdentity` из `HttpContext.User.Identity`, её `UserId`
  (`ClaimTypes.NameIdentifier`) и `SessionId` (`"session_id"`), проверяет
  `Guid.TryParse` и `!= Guid.Empty`; без контекста, claim или при
  повреждении возвращает `null`. Без БД, токенов, cookie, кеша, публичных
  setter-ов и инициализации. `ISessionAuthenticator` удалён.
  В T-0018 подключён `SessionAuthenticationHandler`.
- `PasswordVerifier` (`Infrastructure/Passwords`, `internal`, scoped) зависит
  от `IPasswordHasher<User>` (регистрируется Identity) и
  `DummyPasswordHashCache`. Для отсутствующего пользователя или пустого `PasswordHash`
  выполняет фиктивную проверку и всегда возвращает `false`;
  `Success`/`SuccessRehashNeeded` → `true`; `Rehash` не выполняется, запись
  не меняется, в БД ничего не пишется; отмена проверяется до и после
  хешера. `DummyPasswordHashCache` при первом обращении под блокировкой
  создаёт пару из заглушки и её хеша (`DummyPasswordHash`). Хешер запроса
  и исходный секрет в кеше не сохраняются.
- `PasswordPolicy`: создание — 12–128 символов; `IsValidLogin` — непустой
  пароль до 128 символов. Различие намеренное: после усиления правил
  создания ранее созданные короткие пароли должны доходить до проверки
  хеша. `SuccessRehashNeeded` подтверждает вход, но не обновляет хеш
  неявно; автоматический rehash — отдельное будущее решение.
- Смена пароля (T-0013): в одной транзакции `FOR UPDATE` по строке
  пользователя, обновление хеша и `security_stamp`, отзыв всех сессий
  пользователя. Оба порядка с `SessionIssuer` (`FOR SHARE`) безопасны: либо
  `SessionIssuer` после ожидания видит новый `security_stamp` и возвращает
  `CredentialsChanged`, либо смена пароля отзывает уже выпущенную сессию в
  той же транзакции. Сценарий проверен
  интеграционными тестами и описана в
  [ADR-0002](ADR-0002-identity-local-auth.md) и
  [AUTHENTICATION.md](../../src/Modules/Identity/docs/AUTHENTICATION.md).

### DI и активности

- `AddIdentityModule`: `AddDbContextFactory<IdentityDbContext>` (singleton-фабрика и scoped-контекст), `AddIdentityCore<User>`
  с политикой пароля/username, `AddRoles<Role>()`,
  `AddEntityFrameworkStores<IdentityDbContext>()`,
  `TryAddSingleton(TimeProvider.System)`, `AddHttpContextAccessor()`.
  Scoped: `IInitialSetupService → InitialSetupService`,
  `IUserRegistrationService → UserRegistrationService`,
  `IUserRepository → UserRepository`,
  `IUserProfileReader → UserProfileReader`,
  `ISessionRepository → SessionRepository`,
  `IIdentityUnitOfWork → IdentityUnitOfWork`,
  `ISessionIssuer → SessionIssuer`, `ISessionValidator → SessionValidator`,
  `IPasswordVerifier → PasswordVerifier`,
  `ICurrentUser → CurrentUser`. Singleton: `ISessionTokenService →
  SessionTokenService`, `TimeProvider`, `IHttpContextAccessor`,
  `DummyPasswordHashCache`. Конвейеры и обработчики scoped, внутренние
  handler-ы скрыты keyed-регистрацией. Без подмен проходят
  `ValidateOnBuild=true` и `ValidateScopes=true`; тестовая подмена портов
  работает и проверена сквозным тестом входа. Подробнее —
  [ADR-0004](ADR-0004-cqrs-validation-pipeline.md).

### Бенчмарки `PersonNameRules`

- Нормализация ФИО — горячий путь валидаторов и маппера. По результатам
  BenchmarkDotNet-замеров выбрана и внедрена в `PersonNameRules.Normalize`
  реализация `FastPath`: после `Trim()` строка без повторяющихся обычных
  пробелов возвращается сразу, без `StringBuilder`; при повторяющихся
  пробелах работает прежний путь через `StringBuilder`. Проект замеров —
  `src/benchmarks/Anonymizer.Identity.Benchmarks`
  (`BenchmarkDotNet`, `MemoryDiagnoser`, конфигурация `Release`), методика,
  команда запуска и фактические числа — в
  [README бенчмарков](../../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md).
  Семантика нормализации сохранена и закреплена `PersonNameRulesTests`.

### Тесты, документация и границы

- Фактический прогон 2026-12-26: сборка `Debug` — 0 предупреждений и
  0 ошибок; `dotnet test src/Anonymizer.slnx --no-build -v:q` — **563 тестов,
  0 падений, 0 пропусков**: `BuildingBlocks.Tests` — 35, `Identity.Tests` —
  428 (включая `PersonNameRulesTests`), `Integration.Tests` — 100 (включая
  `IdentityAuthenticationTests` — 5 и 39 новых случаев
  `SessionIssuerTests`/`SessionValidatorTests`/`IdentityPersistenceTests`).
  Детали — в [TESTING.md](../TESTING.md) и
  [TESTING модуля](../../src/Modules/Identity/docs/TESTING.md).
- У модуля Identity есть README с навигацией и подробные документы
  `docs/ARCHITECTURE.md`, `USE-CASES.md`, `AUTHENTICATION.md`,
  `DATA-MODEL.md`, `CLASS-MAP.md`, `TESTING.md`. Общие документы
  (`AGENTS.md`, `CONVENTIONS.md`, `ARCHITECTURE.md`, `TESTING.md`,
  `CODE-MAP.md`, `STATUS.md`, `src/tests/README.md`) актуализированы под
  новую структуру; README модуля и его `docs/` ведутся как источник
  подробностей по Identity.
- Вне рамок описанного этапа оставались HTTP-эндпоинты
  и `Presentation`, cookie, CSRF, JWT/Bearer, восстановление пароля,
  `Logout`/`LogoutAll`, подтверждение email и SMTP, аудит, rate limiting/
  lockout, очистка сессий, защита последнего администратора, внешние
  декораторы `LoggingDecorator`/`MetricsDecorator`/`TransactionDecorator`.
  Оптимизации без измерений не допускаются; замер Scrutor остаётся
  открытым вопросом.

## Дополнение от 2026-12-27 (T-0006): системная авторизация и permissions

Настоящий раздел — **датированное дополнение**, а не переписывание истории.
Он фиксирует решения [ADR-0005](ADR-0005-authorization-and-permissions.md)
и фактические изменения T-0006. Там, где исторические разделы ниже
противоречат этому дополнению, действует дополнение и ADR-0005; сами
исторические формулировки сохранены для прослеживаемости.

### Что заменено и что подтверждено

- **Отсутствие permissions заменено реализацией системных permissions.**
  Утверждение исторического снимка об отсутствии permissions и о том, что
  permissions «не проектируются» (включая раздел 10 ADR-0002), относится к
  прошлому срезу. Теперь в Identity реализованы `IdentityPermissions`
  (7 констант), неизменяемая `RolePermissions` и scoped `PermissionChecker`
  (`IPermissionChecker`). `Admin` получает все известные разрешения, `User` —
  пустой набор; используются `Users.Create` и условно `Users.CreateAdmin`,
  остальные пять зарезервированы. Неизвестное/пустое/неверного регистра
  разрешение не выдаётся никому, включая `Admin`. Способ через `role_claims`
  и политики ASP.NET Core не выбран; `role_claims` остаётся неиспользуемой
  стандартной таблицей.
- **`ValidationFailed` во внешнем контракте и операции без `Result`
  заменены единым `Result<TResult, PipelineError>`.** Все CQRS-команды и
  запросы, включая `GetCurrentUser`, снаружи имеют
  `IPipeline<TRequest, Result<TResult, PipelineError>>`. `ValidationFailed`
  — вариант `PipelineError`, а не непосредственный `TError` внешнего
  `Result`. Прежние `Validated*HandlerAdapter` и «операции без Result»
  относятся к истории; остались два адаптера —
  `CommandHandlerAdapter`/`QueryHandlerAdapter`.
- **Порядок CQRS-конвейера заменён.** Вместо
  `Validation → Adapter → Handler` действует
  `decorate → AuthorizationDecorator → ValidationDecorator (если есть) →
  Adapter → Handler`; `AuthorizationDecorator` возвращает
  `PipelineError.Unauthenticated`/`Forbidden` до валидации и handler-а.
  Политика каждого сценария объявляется явным атрибутом на типе, запрет по
  умолчанию. Старые текстовые диаграммы потока в ADR-0004 и документации
  модуля заменены; исторические диаграммы в ADR сохранены как история.
  Будущие `LoggingDecorator`/`MetricsDecorator` остаются будущими и
  подключаются через `decorate` снаружи авторизации.
- **`ValidatedSession` без `Role` заменён.** `ValidatedSession(UserId,
  SessionId, Role)` — результат `SessionValidator`. Валидатор одним EF
  LINQ-запросом `AsNoTracking` (`INNER JOIN users`, `LEFT JOIN
  user_roles/roles`) требует ровно одну строку с известным точным именем
  роли, активным владельцем и действующей сессией; любой дефект — единый
  `identity.invalid_session`. Роль читается из БД при каждой проверке
  сессии; кеша по пользователям нет.
- **`CurrentUser` без `Role`/`IsAuthenticated` заменён.** `ICurrentUser`
  теперь содержит `UserId?`, `SessionId?`, `Role?`, `IsAuthenticated`.
  `CurrentUser` читает только основную аутентифицированную
  `ClaimsIdentity` и ровно по одному claim каждого типа:
  `IdentityClaimTypes.UserId = ClaimTypes.NameIdentifier`,
  `SessionId = "session_id"`, `Role = ClaimTypes.Role`; отсутствие,
  дублирование, повреждённые значения, неизвестная/неверная по регистру
  роль дают `null`/`false`. Публичных setter-ов и инициализации нет.
- **Атрибуты сценариев и условное разрешение.** `Setup`/`Register`/`Login`
  помечены `[AllowAnonymous]`; `GetCurrentUserQuery` —
  `[RequireAuthentication]`; `CreateUserCommand` —
  `[RequirePermission(IdentityPermissions.Users.Create)]`.
  `CreateUserCommandHandler` дополнительно проверяет `Users.CreateAdmin`
  при запросе роли `Admin` и возвращает бизнес-`Forbidden` до порта.
  Транзакционная проверка `LockAndCheckAdministratorAsync` (активность и
  ровно одна точная роль `Admin`, блокировки `FOR UPDATE`/`FOR SHARE`)
  сохранена; бизнес-варианты `CreateUserResult.Unauthenticated`/`Forbidden`,
  `GetCurrentUserResult.Unauthenticated` сохранены как поздние/внутренние
  отказы и не смешиваются с `PipelineError`.
- **`Admin` и доступ к данным.** Подтверждено: `Admin` имеет полный доступ к
  данным, включая будущие проекты и документы, и **не требует членства** в
  проекте. Альтернатива ограничить `Admin` членством отклонена. `Admin` не
  обходит активность/сессию, валидацию, инварианты, аудит и антивирус;
  неизвестные permissions ему также не разрешаются. В плане ресурсной
  модели `Admin` без членства не считается активным `Owner` проекта.
- **Восстановление.** Историческое согласованное значение по умолчанию
  `Restore__Scope=company` остаётся действующим; T-0006 настройку, схему
  конфигурации и поведение восстановления не менял. Предложение
  `own_projects` с явными документными разрешениями не согласовано как
  замена; конфликт не разрешён, до реализации восстановления нужно
  отдельное продуктовое решение.
- **Старые числа тестов не являются итогом.** Исторические числа (563 =
  35 + 428 + 100 на 2026-12-26, а также более ранние 423/332/56) сохранены
  как история. После коммитов `07cb303`/`347b9d4`/`e2af1f6` были
  зафиксированы промежуточные BuildingBlocks 79 и Identity 572 (до миграции
  Commit 4–5). Последний прогон описан в [статусе проекта](../STATUS.md).
- **Новый канон документации.** Актуальная общая модель —
  [docs/AUTHORIZATION.md](../AUTHORIZATION.md), фактическая реализация
  Identity — [Identity docs/AUTHORIZATION.md](../../src/Modules/Identity/docs/AUTHORIZATION.md),
  решение — [ADR-0005](ADR-0005-authorization-and-permissions.md).
  Ресурсная модель, будущие таблицы `projects.*`, будущие контракты
  `IProjectPermissionChecker`/`IDocumentPermissionChecker` и будущие
  атрибуты — только план, не реализованы.


## Дополнение T-0012 от 2026-12-28. Управление сессиями

В Identity реализованы шесть команд завершения сессий и два запроса списка.
Действуют четыре из восьми системных прав. Миграция `AddSessionManagement`
добавляет сведения об устройстве, активности и первом отзыве.
В T-0018 по HTTP доступен выход из текущей сессии. Остальные маршруты управления сессиями, аудит и фоновая очистка остаются в плане.
[Принятое решение](ADR-0002-identity-local-auth.md#дополнение-t-0012-от-2026-12-28-управление-серверными-сессиями).

## Дополнение T-0013. Смена собственного пароля

В Identity реализован [порядок из ADR-0002](ADR-0002-identity-local-auth.md).
`ChangePasswordCommand` требует аутентификации. Текущий пароль проверяется
до транзакции. Под блокировкой владельца сервис повторно проверяет версию,
активность, роль и текущую сессию. Изменение пароля и отзыв активных
сессий фиксируются вместе.
## Дополнение T-0017. Действия по почте

Обычная смена и сброс пароля используют одну операцию отзыва сессий,
обновления учётных данных и публикации `PasswordChanged`.
В [ADR-0007](ADR-0007-transactional-messaging.md#одноразовые-ссылки-в-t-0017)
зафиксирована доставка подтверждения адреса и сброса пароля без хранения
секретов в очередях. [Маршруты](../../src/Hosts/Anonymizer.Web.Api/README.md#одноразовые-ссылки)
включаются отдельно от обычных уведомлений.

[Ключи защиты ссылок](ADR-0007-transactional-messaging.md#дополнение-от-2026-12-31-сохранение-ключей-защиты-ссылок)
настраивает хост. В локальном Compose они сохраняются в отдельном томе
API. Вне разработки для одноразовых ссылок требуется защита ключей сертификатом.

[Очистка почтовой очереди](../../src/Modules/Notifications/docs/DATA-MODEL.md#сроки-хранения)
выключена по умолчанию. При её включении удаляются только завершённые
письма с истёкшим сроком хранения. Защита от повторной обработки событий
сохраняется за счёт квитанций Inbox.
