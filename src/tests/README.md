# Тесты Anonymizer

В этом каталоге лежат тестовые проекты решения. Общие уровни тестирования,
правила TDD и требования к проверкам описаны в
[docs/TESTING.md](../../docs/TESTING.md); этот файл — краткая карта каталога
и практические команды запуска. Авторизация и её тесты описаны в
[docs/AUTHORIZATION.md](../../docs/AUTHORIZATION.md) и
[docs/Identity/AUTHORIZATION.md](../Modules/Identity/docs/AUTHORIZATION.md).

## Проекты

| Проект | Назначение | Особенности запуска |
|---|---|---|
| [Anonymizer.Notifications.Tests](../Modules/Notifications/docs/TESTING.md) | Обработчик смены пароля, создание письма, сроки повторов, текст и HTML трёх шаблонов Razor, данные отправителя и результаты отправки | Без БД, Docker и почтового сервера |
| `Anonymizer.Anonymization.Tests` | Доменные тесты `Anonymization`, контракт и DTO `ScanText`, архитектурные проверки, DI-композиция и реальный общий конвейер с фейковыми `IEntityDetector`/`IPermissionChecker` | Без Docker; входят в `check.ps1 -Quick`; `FrameworkReference Microsoft.AspNetCore.App` только для тестового DI |
| `Anonymizer.BuildingBlocks.Tests` | Конвейер, адаптеры, политики доступа, декораторы, регистрация в DI и [HTTP-ответы для ошибок конвейера](Anonymizer.BuildingBlocks.Tests/AspNetCore/Errors/PipelineErrorExtensionsTests.cs) | Без БД и Docker |
| `Anonymizer.Identity.Tests` | Быстрые тесты домена и правил Identity (`PersonNameRules`, `PasswordPolicy`, `TryGetRoleName`, `IsKnown`, `TryGetKnownRole`, `TryGetSingleRole`), `UserProfileMapper`, общих компонентов и валидаторов создания учётной записи, бизнес-обработчиков Setup/Register/CreateUser/Login/GetCurrentUser, `CurrentUser`, `PermissionChecker`, `IdentityPermissions`/`RolePermissions`, `PasswordVerifier`, `SessionTokenService`, форматов и результатов сессий, реальных конвейеров авторизации/валидации и DI модуля без PostgreSQL | Быстрый, без БД и Docker; production-порты зарегистрированы, фейки используются для управляемых ответов |
| `Anonymizer.Integration.Tests` | Интеграционные тесты PostgreSQL и `Web.Api`: health-check, DI, запуск хоста, миграции и первичная настройка Identity, публичный `IPipeline` Setup, самостоятельная регистрация и административное создание, вход, выпуск и проверка сессий с ролью, репозитории и единица работы, системная авторизация (`IdentityAuthorizationTests`), транзакционные проверки и гонки, Outbox/Inbox и повторная доставка | Нужен Docker Desktop; PostgreSQL 18 поднимается через Testcontainers |
| `Anonymizer.Notifications.E2E` | Регистрация, подтверждение, сброс, повтор доставки, очистка и сверка очередей | Отдельный запуск через [скрипт Docker](../../scripts/check-docker-notifications.ps1) |
| `Anonymizer.Anonymization.Benchmarks` | Замеры обработки текста и находок | Отдельный запуск в Release |
| `Anonymizer.Identity.Benchmarks` (в `src/benchmarks/`, не в `src/tests/`) | BenchmarkDotNet-замеры вариантов `PersonNameRules.Normalize` (`MemoryDiagnoser`, `Release`) | Не тестовый проект; запускается вручную, Docker не нужен |

По мере развития модулей появятся их тестовые проекты (`Anonymizer.Projects.Tests`,
`Anonymizer.Jobs.Tests`,
`Anonymizer.Audit.Tests`), а также `Anonymizer.Architecture.Tests` и
`Anonymizer.Security.Tests`. Каждый новый проект добавляется в `src/Anonymizer.slnx`
в папку `/tests/`. Ресурсная модель авторизации пока не реализована, поэтому
отдельных тестов проектных/документных permissions нет.

## Фактические результаты

Сводка последнего прогона находится в [статусе проекта](../../docs/STATUS.md).
После ревью T-0015 прошли все 1432 теста решения: 1170 модульных и
262 интеграционных, включая 52 проверки Inbox. Тесты модели, хранилища и
процессора Inbox расположены в `Anonymizer.Integration.Tests`, сквозная
доставка из Outbox — в `Identity/IdentityOutboxInboxTests.cs`.
[Проверки первой версии события смены пароля](Anonymizer.Integration.Tests/Identity/PasswordChangedTests.cs)
и [регистрации событий модулей](Anonymizer.Integration.Tests/IntegrationEventRegistrationTests.cs)
выполняются в памяти в составе быстрой проверки.
[Публикация при смене пароля](Anonymizer.Integration.Tests/Identity/ChangePasswordTests.cs)
проверяется на PostgreSQL, включая откат при блокировке таблицы исходящей очереди.
[Приём события в Notifications](Anonymizer.Integration.Tests/Notifications/PasswordChangedInboxTests.cs)
проверяется на миграциях обоих модулей. [Проверки фоновых служб](Anonymizer.Integration.Tests/Notifications/EmailDeliveryWorkerTests.cs)
запускают хост с PostgreSQL и Mailpit в отдельных контейнерах. Нужен Docker.

Исторические срезы:

- **До изменений авторизации (2026-12-26):** сборка `Debug` успешна
  (0 предупреждений, 0 ошибок); **563 теста, 0 падений и 0 пропусков**
  (35 + 428 + 100) — состояние до контрактов авторизации.
- **После коммитов `07cb303`, `347b9d4`, `e2af1f6` (контракты, роль в
  сессии/`CurrentUser`, permissions/`PermissionChecker`):**
  `Anonymizer.BuildingBlocks.Tests` — **79** тестов,
  `Anonymizer.Identity.Tests` — **572** теста (до миграции тестов Commit 4–5
  на новый внешний контракт).

## Запуск

Команды выполняются из корня репозитория:

```powershell
dotnet restore src/Anonymizer.slnx
dotnet build src/Anonymizer.slnx -c Debug --no-restore --nologo -v:m

# Доменные unit-тесты Anonymization (без Docker)
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build -v:q

# Все тесты без интеграционных (без Docker)
dotnet test src/Anonymizer.slnx --no-build -v:q --filter "Category!=Integration&Category!=E2E"

# Только интеграционные тесты (нужен Docker Desktop)
dotnet test src/Anonymizer.slnx --no-build -v:q --filter "Category=Integration"

# Только быстрые тесты без Docker
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj --nologo -v:q
dotnet test src/tests/Anonymizer.Identity.Tests/Anonymizer.Identity.Tests.csproj --nologo -v:q

# Интеграционные тесты PostgreSQL и Web.Api (нужен Docker Desktop)
dotnet test src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj --nologo -v:q

# Бенчмарки PersonNameRules (BenchmarkDotNet, Release)
dotnet run -c Release --project src/benchmarks/Anonymizer.Identity.Benchmarks/Anonymizer.Identity.Benchmarks.csproj -- --filter "*"

# Быстрая локальная проверка без Docker
powershell -NoProfile -ExecutionPolicy Bypass -File ./scripts/check.ps1 -Quick

# Полная проверка, включая интеграционные тесты (нужен Docker Desktop)
powershell -NoProfile -ExecutionPolicy Bypass -File ./scripts/check.ps1 -Full
```

`check.ps1 -Quick` исключает тесты с `Category=Integration` и `Category=E2E`.
`check.ps1 -Full` запускает все тесты и требует запущенного Docker Desktop.
Методика, команда, отчёт и выводы по бенчмаркам — в
[README бенчмарков](../benchmarks/Anonymizer.Identity.Benchmarks/README.md).

## Быстрые тесты

`Anonymizer.BuildingBlocks.Tests` (без Docker и PostgreSQL) включает:

- `Authorization/AuthorizationAttributesTests.cs`,
  `Authorization/AuthorizationPolicyTests.cs`,
  `Authorization/AuthorizationPolicyResolverTests.cs` — атрибуты, политика,
  запрет по умолчанию, собственные атрибуты (`inherit: false`), конфликты,
  ошибки пустых имён, общий кеш метаданных и конкурентные вызовы;
- `Pipeline/AuthorizationDecoratorTests.cs` — анонимный доступ без checker-а,
  ошибка конфигурации защищённой политики без checker-а,
  `PipelineError.Unauthenticated`/`Forbidden`, несколько разрешений как И,
  приоритет отмены, проброс исключений, отсутствие вызова следующего этапа;
- `Pipeline/AdaptersAndValidationDecoratorTests.cs` — единый внешний
  `Result<TResult, PipelineError>`, два адаптера, `ValidationDecorator`
  возвращает `PipelineError.ValidationFailed` и агрегирует ошибки;
- `Results/PipelineErrorTests.cs` — варианты `PipelineError`, пустые
  `Unauthenticated`/`Forbidden`, вложенное чтение;
- `DependencyInjection/PipelineServiceCollectionExtensionsTests.cs` — все
  четыре `Add*Pipeline`, политика при регистрации, keyed-сокрытие handler-а,
  `decorate` снаружи авторизации, порядок
  `decorate → Authorization → Validation → Adapter → Handler`, scoped
  lifetime, ошибка разрешения защищённого конвейера без `IPermissionChecker`,
  отклонение повторной/смешанной регистрации и старых контрактов.

`Anonymizer.Identity.Tests` выполняется без Docker и PostgreSQL. В набор входят

- `Application/Authorization/IdentityPermissionsTests.cs` — точные значения
  семи констант и полнота состава;
- `Application/Authorization/RolePermissionsTests.cs` — `Admin` получает все
  известные разрешения, `User` — пустое множество; неизвестные роли/имена,
  пустые, пробельные и неверный регистр отклоняются; множества заморожены;
- `Infrastructure/Authorization/PermissionCheckerTests.cs` — полный контекст
  `ICurrentUser`, `Admin`/`User`, отказы при неполном/анонимном контексте,
  отсутствие кеша, изоляция параллельных запросов, разрешение из строгого
  контейнера;
- `Infrastructure/Authentication/CurrentUserTests.cs` — claims `UserId`,
  `SessionId`, `Role`, ровно по одному каждого типа, неверный регистр роли,
  вторичные личности, `IsAuthenticated`, отсутствие кеша и изоляция scope;
- `Application/Fakes/FakePermissionCheckerTests.cs` — поведение тестового
  двойника;
- `Infrastructure/DependencyInjection/IdentityAuthorizationPipelineTests.cs` —
  реальные конвейеры `AddIdentityModule` с фейками портов: анонимные
  `Setup`/`Register`/`Login`; `GetCurrentUser` без/с неполным контекстом и
  аутентифицированный; `CreateUser` — `Unauthenticated`, `Forbidden`,
  `ValidationFailed`, бизнес-`Forbidden` при нехватке `CreateAdmin`,
  `PipelineError.Forbidden` при нехватке `Users.Create`, успешный вызов порта;
- `Infrastructure/DependencyInjection/RegistrationPipelineTests.cs` — реальные
  валидаторы возвращают `PipelineError.ValidationFailed` до персистентности;
- `Application/Features/CreateUser/CreateUserCommandHandlerTests.cs` — условное
  `Users.CreateAdmin` при роли `Admin`, его отсутствие для роли `User`,
  бизнес-`Forbidden`/`Unauthenticated` без вызова порта, успешные сценарии;
- остальные быстрые тесты: `PersonNameRulesTests`, `PasswordPolicy`,
  `UserRoleNameTests`, `UserRoleTests`, `RoleTests`, `UserTests`,
  `UserProfileMapper`, `UserAccountInput`, `UserCreationValidator<T>`,
  валидаторы и бизнес-обработчики всех пяти сценариев, `PasswordVerifierTests`,
  `SessionTokenServiceTests`, `SessionTokenFormatTests`,
  `SessionLifetimeTests`, `SessionIssueResultTests`,
  `IdentityServiceCollectionExtensionsTests` (lifetimes, строгий контейнер,
  сокрытие внутренних компонентов, подмена портов).

Тестовые двойники лежат в `Application/Fakes`: `FakeCurrentUser`,
`FakePermissionChecker`, `FakePasswordVerifier`, `FakeUserRepository`,
`FakeUserProfileReader`, `FakeUserRegistrationService`,
`FakeInitialSetupService`, `FakeTimeProvider`, `FakeSessionIssuer` и другие.
Production-реализации всех портов зарегистрированы в `AddIdentityModule`,
поэтому полный граф конвейеров собирается без подмен. Неиспользуемые
`FakeIdentityUnitOfWork`, `FakeSessionRepository` и `FakeSessionTokenService`
удалены.

## Доменные тесты Anonymization

`Anonymizer.Anonymization.Tests/Domain` содержит 192 теста:

- `Domain/Text/TextRangeTests.cs` — `Result<TextRange, OperationError>`,
  точный код `anonymization.invalid_range`, инварианты и координаты `long`,
  граница `long.MaxValue`, равенство, вложенность, касание, пересечение и
  `false` для невалидного `default`, а также исчерпывающие проверки точных
  сообщений и приоритетов отказов;
- `Domain/Text/SourceTextTests.cs` — окно над строкой, глобальные координаты,
  пробелы, переводы строк, пустое окно, суррогатные пары при нулевом и
  ненулевом смещении, комбинируемые символы, `ValidateRange` и `GetText` с
  одинаковыми причинами отказа, точные строковые коды и отсутствие исходного
  текста в ошибках и строковых представлениях, CRLF, ZWJ, селектор варианта,
  одиночные и перевёрнутые суррогаты, смещения больше `int.MaxValue`;
- `Domain/Findings/FindingTests.cs` — `Finding` только из диапазона и
  категории, значения enum `Phone=1`/`Email=2`/`Inn=3`,
  `Result<Finding, OperationError>`, приоритет `InvalidRange` при двух
  дефектах, неизвестные категории, включая границы `int`, и безопасный
  `ToString`;
- `Domain/Findings/PrimitiveEquivalenceTests.cs` — дифференциальная проверка
  домена с независимым оракулом на фиксированном seed 10010: все границы
  коротких строк, смещения до `long.MaxValue`, фабрики, `ValidateRange` и
  `GetText`; диагностика содержит только координаты и номер случая;
- `Domain/Text/WindowEquivalenceTests.cs` — полный текст против согласованных
  окон, все разрезы коротких Unicode-примеров, уже обрезанное окно с
  одиночным суррогатом, модель правого контекста `L-1` и отказ при `L-2`,
  ленивый поток окон с логическим размахом больше `int.MaxValue`.

## Тесты Anonymization

Документация T-0010 заявляет исторический снимок 291 теста — 192 доменных,
57 прикладных и 42 проверки стенда. **Проверено 27.12.2026 после исправлений
T-0011 по R-01–R-06:** Debug-сборка всего решения — 0 ошибок, 0
предупреждений; Debug-прогон `Anonymizer.Anonymization.Tests` с
`--no-build` при `DOTNET_PROCESSOR_COUNT=2`, `-m:1` — **398/398**. Группы:
Domain — 192, Application.Authorization — 25, Application.Features.ScanText —
41, Infrastructure.DependencyInjection — 40, Benchmarks — 100. Вместе с
`BuildingBlocks` (115/115) и `Identity` (619/619) три проекта дают
**1132/1132**. Число до T-0011 отдельным свежим прогоном не подтверждалось;
промежуточный фактический прогон до исправлений ревью давал 314/314 и
1048/1048. В проходе ревью добавлено **84 случая**: 16 в Authorization,
11 в DependencyInjection, 3 факта и 54 случая в Benchmarks.

### Что изменилось в T-0011

- `Application/Features/ScanText/ScanTextQueryHandlerTests.cs` теперь вызывает
  handler напрямую и проверяет возвращаемый `Task<ScannedTextDto>` без
  `IValidator`: успех, отсутствие нормализации, несколько детекторов,
  дедупликацию/сортировку, `null`-результат и исключения детектора, диапазон
  вне текста, разрез суррогата, `default`, ошибки конструктора, `null`-запрос,
  отмену до/во время/после ожидания и прямой вызов с `null`-текстом в обход
  валидатора. Ожидаемые `ValidationFailed` больше не возвращает handler.
- `Application/Features/ScanText/ScanTextQueryValidatorTests.cs` остаётся
  проверкой FluentValidation: `NotEmpty`, предел 1 000 000 UTF-16-единиц,
  включительная граница, отсутствие эха текста.
- `Application/Fakes/FakeEntityDetector.cs` — управляемый фейк порта
  `IEntityDetector`; `Application/Fakes/FakePermissionChecker.cs` — двойник
  `IPermissionChecker` с ручными `IsAuthenticated`/`Grant` и счётчиками.
- `Application/Features/ScanText/ScanTextQueryTests.cs` — **перенос**
  существующего теста `ScanTextQuery_ToString_DoesNotExposeText` из
  `ScanTextQueryHandlerTests.cs`: безопасный `ToString()` и неизменное
  хранение `Text`. Новым сценарием не является.
- `Application/Features/ScanText/ScannedTextDtoTests.cs` — R-06: фактические
  типы `IReadOnlyList<FindingDto> Findings`, `long Start/Length`,
  `EntityCategory Category`, без лишних public instance properties.
  Бессодержательная проверка `ToString()` удалена. Отсутствие утечки
  переданного текста и вымышленных маркеров в `ToString()` и
  `System.Text.Json` проверяет сквозной R-06-тест в `ScanTextPipelineTests`.
- `Application/Authorization/AnonymizationAuthorizationArchitectureTests.cs`
  (**25** сценариев: 9 первого прохода + 16 контрольных R-02/R-05) — политика
  `[RequireAuthentication]` без permissions, общие атрибуты, отсутствие
  локальных копий ошибок и технических вариантов в бизнес-результате.
  R-02 `DomainTypeSignatures_DoNotReferenceForbiddenDependencies` обходит
  объявления и сигнатуры: базу/цепочку наследования, интерфейсы, поля,
  свойства/индексаторы, события, конструкторы, методы, generic-ограничения
  типа/методов, массивы/byref/указатели и вложенные generic-аргументы.
  Ordinal-сравнение namespace учитывает корень и дочерние через точку;
  запрещены `System.Net`, `System.IO` целиком, `System.Data`,
  `Microsoft.AspNetCore`, `Microsoft.EntityFrameworkCore`,
  `Microsoft.Extensions.DependencyInjection/Hosting/Logging`, `Npgsql`,
  `FluentValidation`, `Application`/`Infrastructure`/`Presentation` модуля и
  потомки. Контроли проверяют forbidden base/interface, nested generic,
  array element и generic constraint. **Тела методов не анализируются** —
  это граница и возможное будущее усиление отдельным IL-анализатором.
  R-05 обходит полный граф метаданных handler-а: запрещены любые объявления
  и ссылки FluentValidation, сохраняются `IQueryHandler<ScanTextQuery,
  ScannedTextDto>` и `Task<ScannedTextDto>`. Helper
  `FindFluentValidationDependencies` контрольно обнаруживает
  `IValidator<ScanTextQuery>` в ctor-параметре, поле, свойстве и вложенной
  коллекции; положительный контроль — класс с несколькими допустимыми
  зависимостями без FluentValidation.
- `Infrastructure/DependencyInjection/AnonymizationServiceCollectionExtensionsTests.cs`
  (12) — единственный scoped общий конвейер и валидатор, keyed-сокрытие
  handler-а, отсутствие старых контрактов, передача всех детекторов,
  разрешение с checker+детектором, ошибки без них, `null`-сервисов и при
  повторной регистрации.
- `Application/Features/ScanText/WindowScannerTests.cs` обновлён на
  `ScannedTextDto`; оконный алгоритм делегирован общему
  `Application/Fakes/FakeWindowDetector.cs`, сохранён прямой тест fallback с
  `FakeEntityDetector`. Проверяются стыки, контекст, пересечения, суррогатные
  пары, отмена и предельные смещения. `FakeWindowDetector` — новый
  вспомогательный двойник без собственных тестов.
- `Infrastructure/DependencyInjection/AnonymizationAuthorizationPipelineTests.cs`
  (3) — реальный общий конвейер: анонимный вызов с невалидным `null` даёт
  `Unauthenticated` без валидатора/детектора/`HasPermission`; подтверждённый
  пользователь доходит до handler без проверки permissions; отмена имеет
  приоритет.
- `Infrastructure/DependencyInjection/ScanTextPipelineTests.cs` (**15**):
  прежние 14 сценариев (успешный DTO, исходная строка и токен, общие
  `FieldError`, граница длины, несколько детекторов, отмена в последнем
  валидаторе, исключение детектора, однократный вызов дополнительного
  валидатора, безопасная диагностика) и новый сквозной R-06-тест отсутствия
  исходного текста и маркеров находки в строковых/JSON-представлениях.
- `Infrastructure/DependencyInjection/ScanTextWindowPipelineTests.cs` — **10
  новых сквозных R-01-тестов**. Каждый идёт через `ServiceCollection`,
  `FakePermissionChecker`, зарегистрированные `IEntityDetector`,
  `AddAnonymizationModule`, strict provider (`ValidateOnBuild`,
  `ValidateScopes`), scope и
  `IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`: порог
  250 000 идёт целой строкой; 250 001 — окнами и обрабатывает неполный
  хвост; несколько оконных детекторов на трёх участках с дублями и
  детерминированным порядком; mixed с обычным детектором откатывается на
  целую строку; пересечение стыка 250 000 с глобальными координатами;
  суррогатная пара на стыке; максимум 1 000 000 по четырём участкам;
  1 000 001 даёт `ValidationFailed` до детекторов; `Unauthenticated` не
  запускает детектор; детерминированная отмена из первого окна даёт
  `OperationCanceledException` с тем же токеном и `Windows == 1`, без
  таймеров. Продуктовый код при R-01 не менялся; прежние
  `WindowScannerTests` и `ScanTextPipelineTests` сохранены.

`Benchmarks/BenchmarkCorrectnessTests.cs` и `Benchmarks` теперь содержат
**100** проверок корректности (было 43; +3 факта R-04 и +54 случая шести
`Theory`×9 профилей R-03). `ScanBatchWorker` во всех девяти профилях
проверяет `ascii bytes.Length > 1_000_000` до декодирования/аренды;
string-профили декодируют один раз и валидируют до буфера/handler-а,
span-профили — в `BufferLease<char>` до буфера/`Normalize`; дубль проверки из
`Normalize` удалён. Шесть Theory×9: `Empty`/`Whitespace`/`AboveLimit` —
отклонение, `AtLimit` — принятие, `Valid` — эквивалентность,
`AfterValidationFailure` — повторное использование. R-04: новый
`Primitives/ScanTextBenchmarkInputs.cs` даёт шесть независимых сценариев и 12
пар Handler/Pipeline Ready/Creating; три факта сверяют их с независимым
эталоном. Это проверки корректности, не измерения производительности.
Матрица и методика — в [README стенда](../benchmarks/Anonymizer.Anonymization.Benchmarks/README.md).

Новых сценариев в первом проходе T-0011 было 40; проход R-01–R-06 добавил
84. `FakePermissionChecker.cs` и `FakeWindowDetector.cs` — вспомогательные
классы без собственных тестов. Подробная карта и ограничения доказательств —
в [TESTING модуля Anonymization](../Modules/Anonymization/Anonymization/docs/TESTING.md).

`Infrastructure` модуля теперь содержит только регистрацию в DI;
`Presentation` пока нет. T-0010 подтвердил эквивалентность публичных
примитивов оракулу и ограничения окон: уже обрезанное окно не видит
отсутствующую половину суррогатной пары, правый контекст `L-1` достаточен
только для находок ограниченной длины. Числа и сырые результаты T-0010 в
[отчёте стенда](../benchmarks/Anonymizer.Anonymization.Benchmarks/docs/T-0010-domain-performance.md)
остаются историческими для ревизий T-0010. Стенды уже адаптированы к T-0011:
`ScanTextPipelineBenchmarks` переработан, каталог входов и девять профилей
`ScanBatchWorker` проверены correctness-тестами. Долгие BenchmarkDotNet-
замеры не запускались; новых метрик T-0011 нет. Docker в окружении
недоступен, поэтому интеграционные тесты в этом проходе не запускались и не
подтверждены. `dotnet format --verify-no-changes` по 11 C# текущего прохода
прошёл; полный format без `--include` сохраняет известное замечание T-0010.
## Интеграционные тесты PostgreSQL

`Anonymizer.Integration.Tests` использует `Testcontainers.PostgreSql 4.17.0`
и образ `postgres:18`:

- `PostgresDatabaseFixture` поднимает контейнер, ждёт готовности PostgreSQL,
  создаёт `NpgsqlDataSource`, а после тестов останавливает и удаляет контейнер;
- локальный PostgreSQL, ручное создание базы и переменные окружения с паролями
  не нужны; достаточно Docker Desktop;
- при недоступном Docker или ошибке запуска контейнера тесты падают с ошибкой,
  а не пропускаются молча;
- каждый интеграционный тест помечается `[Trait("Category", "Integration")]`;
- тесты не должны зависеть от данных, оставшихся от другого теста: каждая
  фикстура создаёт изолированное окружение и синтетические данные.

Файлы текущего интеграционного набора:

- `Anonymizer.Integration.Tests/PostgresDatabaseFixture.cs` — фикстура
  Testcontainers;
- `Anonymizer.Integration.Tests/PostgresWebApiCollectionDefinition.cs` — общая
  коллекция тестов с одним контейнером;
- `Anonymizer.Integration.Tests/HealthEndpointsTests.cs`,
  `WebApiDependencyInjectionTests.cs`, `WebApiStartupTests.cs` — проверки
  `Web.Api`;
- `Anonymizer.Integration.Tests/WebApiTestFactory.cs` — фабрика тестового
  хоста;
- `Anonymizer.Integration.Tests/Identity/IdentityDatabaseTests.cs` — миграции и
  seed ролей Identity;
- `Anonymizer.Integration.Tests/Identity/IdentityInitialSetupTests.cs` —
  атомарный setup через PostgreSQL, откаты, гонка и публичный Pipeline Setup;
- `Anonymizer.Integration.Tests/Identity/IdentityRegistrationTestBase.cs` —
  общая подготовка базы, областей зависимостей и проверок состояния;
- `Anonymizer.Integration.Tests/Identity/IdentityAuthorizationTests.cs` —
  системная авторизация на реальном PostgreSQL и реальных адаптерах:
  - `RealAuthorizationChain_AdminSession_AllowsCreatingAdministrator`,
  - `RealAuthorizationChain_UserSession_CannotCreateUserOrAdmin`,
  - `RealAuthorizationChain_CreatedAdmin_CanCreateUserAndAdmin`,
  - `Register_AfterSetup_AlwaysCreatesUserAndNoAdminPermission`,
  - `DeactivatedAdmin_NextSessionCheckAndStaleContext_AreDenied`,
  - `RoleChangedToUser_NextSessionCheckReturnsUserAndBlocksAdminPipeline`,
  - `StaleAdminClaims_AfterDemotion_TransactionRejectsCreateUser`,
  - `UserWithInvalidCreateCommand_ReceivesForbiddenBeforeValidation`,
  - `AdminWithInvalidCreateCommand_ReceivesValidationFailedWithoutWrite`;
- `Anonymizer.Integration.Tests/Identity/IdentityRegistrationTests.cs` —
  самостоятельная регистрация и административное создание пользователя на
  PostgreSQL, назначение ролей, отказы конвейера (`Unauthenticated` для
  анонимного, `Forbidden` для обычного пользователя и бизнес-`Forbidden`
  после деактивации) без изменений БД, дубли и гонки;
- `Anonymizer.Integration.Tests/Identity/IdentityRegistrationEdgeCaseTests.cs` —
  конкурентные сценарии `CreateUser+CreateUser` и `Register+CreateUser`,
  неверный регистр исходного имени роли, отсутствие роли `Admin`
  (`CreateUser_MissingAdminRole_ReturnsForbiddenWithoutChanges`), неизвестный
  администратор, администратор с дополнительной ролью `User`, защита строк до
  фиксации, отмена и повторная попытка после технического сбоя;
- `Anonymizer.Integration.Tests/Identity/IdentityAuthenticationTests.cs` —
  сквозной вход с настоящими адаптерами: в БД только хеш токена, `PasswordHash`
  не меняется; отказы не создают сессий; повреждённый профиль даёт
  `InvalidCredentials`; `GetCurrentUser` и `CreateUser` по доверенным claims;
- `Anonymizer.Integration.Tests/Identity/SessionIssuerTests.cs` — выпуск
  сессии на реальном PostgreSQL: 12-часовой срок по управляемым часам, хеш
  вместо сырого токена, независимые сессии, `CredentialsChanged` при
  удалении/деактивации/смене `SecurityStamp`, отказ при несохранённых
  изменениях контекста без потери изменений вызывающего, отмена и технические
  сбои с откатом и точечным отсоединением, повтор в той же области, гонки
  `FOR SHARE` против `FOR UPDATE`, параллельные входы одного пользователя и
  независимость разных пользователей;
- `Anonymizer.Integration.Tests/Identity/SessionValidatorTests.cs` — проверка
  сессии с актуальной ролью: действующий токен возвращает
  `UserId`/`SessionId`/`Role`; отсутствие ролей, несколько ролей, неизвестная
  роль и неверный регистр дают единый `identity.invalid_session`; смена роли в
  БД видна тому же валидатору на следующей проверке; граница срока, отзыв,
  деактивация, отсутствие влияния на `ICurrentUser`/`HttpContext`, отсутствие
  отслеживания. Прежние числа случаев относились к версии без ролей;
- `Anonymizer.Integration.Tests/Identity/IdentityPersistenceTests.cs` —
  `AddAsync` только отслеживает, `FindByIdAsync` возвращает отслеживаемую
  сессию для доменного `Revoke`, `IIdentityUnitOfWork.SaveChangesAsync`
  сохраняет/откатывает, `UserRepository` и `UserProfileReader` читают через
  `AsNoTracking`/проекции без `PasswordHash` в профиле, отмена предотменённым
  токеном до сохранения;
- `Anonymizer.Integration.Tests/Identity/IdentityDatabaseTestBase.cs` — общая
  подготовка БД для классов аутентификации, сессий, персистентности и
  авторизации.

## Что покрыто и что нет

- Быстрые тесты Identity покрывают `PersonNameRulesTests`, `PasswordPolicy`,
  `UserRoleExtensions.TryGetRoleName`, `Role.Create`, `UserProfileMapper`,
  общую нормализацию `UserAccountInput`, общие правила
  `UserCreationValidator<TCommand>` и сообщения валидаторов
  Setup/Register/CreateUser, бизнес-обработчики всех пяти сценариев со всеми
  вариантами результатов, `CurrentUserTests`, `PermissionCheckerTests`,
  `IdentityPermissionsTests`, `RolePermissionsTests`,
  `FakePermissionCheckerTests`, `IdentityAuthorizationPipelineTests`,
  `PasswordVerifierTests`, `SessionTokenServiceTests`,
  `SessionIssueResultTests`, `SessionTokenFormatTests`,
  `SessionLifetimeTests`, а также реальные конвейеры и DI модуля без
  PostgreSQL. `IdentityServiceCollectionExtensionsTests` проверяют регистрацию
  без подмен (`ValidateOnBuild=true`, `ValidateScopes=true`), сокрытие
  внутренних компонентов, scoped/singleton lifetimes (включая
  `IPermissionChecker`), ошибку отсутствующего checker-а у защищённой
  политики и тестовую подмену портов.
- Интеграционные тесты Identity проверяют на реальном PostgreSQL атомарность
  и откаты setup/регистрации/выпуска сессии, реальный вход с `UserRepository`,
  `PasswordVerifier`, `SessionIssuer`, чтение профиля и сессий,
  `SessionValidator`, репозитории и единицу работы, а также системную
  авторизацию: реальную цепочку «сессия → роль → `PermissionChecker` →
  конвейер», смену и деактивацию роли, устаревшие claims против
  транзакционной проверки `LockAndCheckAdministratorAsync`.
- [Проверки Web.Api](Anonymizer.Integration.Tests/Notifications/EmailDeliveryWorkerTests.cs)
  охватывают регистрацию Identity без SMTP, условия публикации почтовых
  форм, OpenAPI, ограничение частоты запросов, подтверждение адреса
  и сброс пароля с доставкой писем в Mailpit.
- [Проверки сессии](../Modules/Identity/docs/TESTING.md#аутентификация-http-запроса)
  охватывают проверку cookie, текущую роль, изменение прав и отзыв сессии.
- [Тесты первичной настройки](Anonymizer.Integration.Tests/Identity/SetupEndpointTests.cs)
  проверяют создание одного администратора, секрет, CSRF, откат и лимит.
- [Тесты входа](Anonymizer.Integration.Tests/Identity/LoginEndpointTests.cs) проверяют
  выдачу cookie, защиту от CSRF, роль, единый отказ и лимит запросов.
- [Тесты текущей сессии](Anonymizer.Integration.Tests/Identity/SessionEndpointTests.cs)
  проверяют чтение профиля, выход, защиту от CSRF и сохранение других сессий.
- В плане остаются регистрация по HTTP,
  аудит, защита последнего администратора,
  фоновая очистка сессий и внешние декораторы. Производственного сценария
  смены роли (`ChangeRole`) нет: роль в `IdentityAuthorizationTests` меняется
  прямым SQL; пять зарезервированных permissions не проверяются сценариями.
  Ресурсная модель (проектные и документные permissions, будущие контракты,
  Worker-проверки) не реализована и не тестируется. Конкурентная ротация
  `SecurityStamp` в `SessionIssuerTests` моделируется вручную.
- `Anonymizer.Integration.Tests` требует запущенного Docker Desktop и образа
  `postgres:18`; `Anonymizer.BuildingBlocks.Tests` и
  `Anonymizer.Identity.Tests` работают без Docker и PostgreSQL. Документ не
  заявляет стопроцентное покрытие.

## Правила

- Используются только синтетические данные: реальные персональные данные,
  документы, секреты и ключи в тесты, фикстуры и логи не попадают.
- Тесты не ослабляются и не пропускаются ради зелёной сборки.
- Имена тестов следуют шаблону `Method_Scenario_Expected`; XML-документация
  на русском языке обязательна у тестовых методов, конструкторов и helper-ов.
- Интеграционный тест изолирует своё состояние и не зависит от общего
  состояния локальной базы.
- Новые тестовые проекты и их фикстуры должны следовать тем же правилам и
  документироваться в этом README при добавлении.
