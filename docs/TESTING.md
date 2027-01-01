# Тестирование

## Принципы

- Тест, написанный первым, — доказательство. Тест, написанный после кода, —
  заявление.
- Не ослаблять, не удалять и не пропускать тест, чтобы сборка прошла.
- Проверять поведение, а не детали реализации.
- Баг-репорт получает фикстуру, воспроизводящую его.
- Быстрые тесты идут на каждое изменение. Медленные — перед merge и ночью.
- Покрытие важно для инвариантов и ветвей, а не для геттеров и конфигурации.
  Документ не заявляет стопроцентное покрытие: ниже перечислено и то, что
  остаётся вне проверок.

## Проекты и уровни

В таблице приведён целевой набор проверок.

| Уровень | Что покрывает | Где | Когда |
|---|---|---|---|
| Unit | [Регистрация событий модулей](../src/tests/Anonymizer.Integration.Tests/IntegrationEventRegistrationTests.cs) и общий сериализатор без БД | `src/tests/Anonymizer.Integration.Tests` | Каждое изменение |
| Unit | [Контракт смены пароля](../src/Modules/Identity/docs/TESTING.md#исходящая-очередь), формат и восстановление события через сериализатор Outbox без БД | `src/tests/Anonymizer.Integration.Tests/Identity/PasswordChangedTests.cs` | Каждое изменение |
| Unit | [Notifications](../src/Modules/Notifications/docs/TESTING.md), ограничения письма, повторы, формирование текста и HTML, данные отправителя, исходы отправки | `src/tests/Anonymizer.Notifications.Tests` | Каждое изменение |
| Unit | Контракты `IPipeline`, два адаптера, `AuthorizationPolicy`/`AuthorizationPolicyResolver` и атрибуты, `AuthorizationDecorator`, `ValidationDecorator`, `PipelineError`, DI-расширения, порядок декораторов, `GuidExtensions.TryGetNonEmpty` | `src/tests/Anonymizer.BuildingBlocks.Tests` | Каждое изменение |
| Unit | Домен Identity, правила профиля и `PersonNameRules`, `PasswordPolicy`, общие компоненты создания учётной записи, валидаторы, mapper, бизнес-обработчики, `CurrentUser`, `PermissionChecker`, `IdentityPermissions`/`RolePermissions`, `PasswordVerifier`, `SessionTokenService`, форматы и результаты сессий, DI модуля без PostgreSQL | `src/tests/Anonymizer.Identity.Tests` | Каждое изменение |
| Unit | Домен Anonymization, `ScanText` через реальный DI/общий конвейер, авторизация по `[RequireAuthentication]`, архитектурные границы модуля, DTO и валидатор | `src/tests/Anonymizer.Anonymization.Tests` | Каждое изменение |
| Property-based | Инварианты диапазонов, маркеров, CSV, OOXML | Тестовые проекты соответствующих модулей | Каждое изменение |
| Contract | Адаптеры документов, провайдеры входа, порты хранилища | Тестовые проекты модулей | Каждое изменение |
| Golden | Round-trip DOCX/XLSX, HTML-проекция, отчёты об остатках | `Anonymizer.Anonymization.Tests` и `fixtures/corpus/` | Каждое изменение |
| Architecture | Целевые границы модулей, контрактов, слоёв и владения схемами; в T-0011 архитектурные проверки Anonymization выполняются в `Anonymizer.Anonymization.Tests`, отдельный `Anonymizer.Architecture.Tests` пока не создан | `src/tests/Anonymizer.Anonymization.Tests/Application/Authorization/`, будущий `src/tests/Anonymizer.Architecture.Tests` | Каждое изменение |
| Integration | HTTP API, PostgreSQL, MinIO, ClamAV, WebSocket/SignalR, задания Worker; в текущем решении — PostgreSQL и `Web.Api`, включая вход, выпуск и проверку сессий, репозитории и единицу работы Identity, системную авторизацию, Outbox/Inbox и [путь от смены пароля до Mailpit](../src/Modules/Notifications/docs/TESTING.md#проверки-на-postgresql) | `src/tests/Anonymizer.Integration.Tests` | Перед merge |
| Security | Остатки, PII в логах, fail-closed, инъекции, path traversal, права восстановления | `src/tests/Anonymizer.Security.Tests` | Перед merge |
| E2E | [Почтовые сценарии в Docker](../src/Modules/Notifications/docs/TESTING.md#сквозная-проверка-в-docker) с PostgreSQL, Web.Api и Mailpit | `pwsh ./scripts/check-docker-notifications.ps1` | Отдельно перед слиянием |
| Браузер | [Формы подтверждения и сброса пароля](../src/Modules/Notifications/docs/TESTING.md#проверка-форм-в-браузере) | Страницы Web.Api на тестовом стенде | При изменении страниц или ссылок |
| Performance | Горячие пути, API, очередь, память NER; сейчас — `PersonNameRules.Normalize`, микробенчмарки доменных примитивов Anonymization и синтетические замеры `ScanText`/окон | `src/benchmarks/Anonymizer.Identity.Benchmarks` и существующий общий `src/benchmarks/Anonymizer.Anonymization.Benchmarks` (BenchmarkDotNet и ручные пробы) | По расписанию и перед оптимизацией |
| Mutation | Качество набора тестов на критических модулях | CI | По расписанию, опционально |

В решении пять проектов с тестами xUnit, консольная проверка почты и два
стенда замеров. Четыре проекта xUnit запускаются без Docker. Интеграционный
проект использует Testcontainers для PostgreSQL и Mailpit. После сборки образа API
отдельный скрипт запускает консольный проект `Anonymizer.Notifications.E2E`.

В T-0017 команда `pwsh ./scripts/check.ps1 -Full` выполнила 1 562 теста без
пропусков. Из них 325 относятся к интеграционному проекту. Скрипт проверки
почты и сценарии браузера в это число не входят.

**Проверка T-0015 после ревью (28.12.2026):** сборка без ошибок и предупреждений;
все 1432 теста решения прошли без пропусков, включая 262 интеграционных
на PostgreSQL и 52 целевые проверки Inbox. Проверены атомарность,
конкурентная обработка, откаты при ошибках и отмене, ошибка COMMIT,
сохранение через EF Core в транзакции получателя и повторная доставка Outbox.
В T-0017 добавлены получатели событий Identity и запуск фоновых служб в Web.Api.
Подробности: [Infrastructure](../src/Infrastructure/README.md) и
[тесты Identity](../src/Modules/Identity/docs/TESTING.md).

**Проверка рефакторинга Identity 28.12.2026:** сборка без ошибок и предупреждений;
118 тестов BuildingBlocks, 654 модульных теста Identity и 50 целевых
интеграционных тестов Identity прошли. Новые проверки покрывают nullable GUID,
неизвестную или множественную роль, отказ при пустой личности до чтения БД,
независимое создание контекстов и явный идентификатор владельца списка сессий.
Полный прогон решения в этом проходе не выполнялся.

**Проверено 27.12.2026 после исправлений T-0011 по R-01–R-06.** Debug-сборка
всего решения — 0 ошибок, 0 предупреждений. Debug-тесты с `--no-build` при
`DOTNET_PROCESSOR_COUNT=2` и `-m:1`: `BuildingBlocks` — 115/115, `Identity` —
619/619, `Anonymization` — **398/398**. Итого три unit/архитектурных проекта —
**1132/1132**. Разбивка Anonymization: Domain — 192, Application.Authorization
— 25, Application.Features.ScanText — 41, Infrastructure.DependencyInjection —
40, Benchmarks — 100.

Промежуточный фактический прогон до исправлений ревью давал 314/314 в
Anonymization и 1048/1048 в трёх проектах. В этом проходе добавлено 84
тестовых случая: 16 контрольных R-02/R-05 в Application.Authorization; 10
сквозных оконных R-01 и один R-06 в Infrastructure.DependencyInjection; три
факта R-04 и 54 случая шести Theory×9 профилей R-03 в Benchmarks.
Application.Features.ScanText сохранила 41: существующий `ToString()`
перенесён в `ScanTextQueryTests.cs` внутри той же группы. R-06-тест в
`ScanTextPipelineTests` относится к Infrastructure.DependencyInjection.
`FakeWindowDetector` — общий управляемый оконный двойник без собственных
тестов.

Интеграционные тесты в этом проходе не запускались: `docker info` не
подключается к `npipe:////./pipe/dockerDesktopLinuxEngine`. Их прохождение не
заявляется. Release-сборка всего решения прошла с 0 ошибок и 0 предупреждений;
Release-тесты трёх unit/архитектурных проектов — 398/398, 115/115 и 619/619.
`scripts/check.ps1 -Quick` завершился успешно за 81,4 с.
`dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release --no-build -- --list flat`
завершился с кодом 0 и перечислил методы обоих ScanText-стендов; длительного
замера и сбора новых чисел производительности не было.

`dotnet format --verify-no-changes` по 11 C#-файлам текущего прохода завершён
с кодом 0. Полный format без `--include` по-прежнему падает на ранее
существовавших в T-0010 именах `private const` с `_` в `FindingNormalizer`,
`WindowFindings`, `WindowScanner` и старых тестах; это не связано с T-0011.
Долгие BenchmarkDotNet-замеры не запускались; correctness-тесты стенда
зелёные, новых чисел производительности T-0011 нет.

**Исторический срез T-0010:** 291 тест в `Anonymizer.Anonymization.Tests` —
192 доменных, 57 прикладных и 42 проверки стенда. Это исторический снимок,
заявленный документацией T-0010. Фактический прогон текущего дерева после
T-0011 и ревью — **398 тестов**, включая 100 в группе `Benchmarks`. Число до
T-0011 отдельным свежим прогоном не подтверждалось. В первом проходе T-0011
было добавлено 40 новых сценариев, в проходе R-01–R-06 — ещё 84. Удалены
тесты локального `ValidationFailed.From` и ручной валидации handler-а.
Подробный состав — в
[TESTING модуля Anonymization](../src/Modules/Anonymization/Anonymization/docs/TESTING.md)
и [src/tests/README.md](../src/tests/README.md).

## Команды

```bash
# Сборка перед запуском тестов из корня репозитория
dotnet restore src/Anonymizer.slnx
dotnet build src/Anonymizer.slnx -c Debug --no-restore --nologo -v:m

# Все тесты, включая интеграционные (нужен Docker)
dotnet test src/Anonymizer.slnx --no-build -v:q

# Только быстрые тесты Pipeline/Authorization, Identity и Anonymization (Docker не нужен)
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj --nologo -v:q
dotnet test src/tests/Anonymizer.Identity.Tests/Anonymizer.Identity.Tests.csproj --nologo -v:q
dotnet test src/tests/Anonymizer.Anonymization.Tests/Anonymizer.Anonymization.Tests.csproj --nologo -v:q

# Интеграционные тесты PostgreSQL (нужен Docker Desktop)
dotnet test src/Anonymizer.slnx --no-build -v:q --filter "Category=Integration"
dotnet test src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj --nologo -v:q

# Один модуль и один фильтр по доменному типу
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build --filter "FullyQualifiedName~SourceText"

# Бенчмарки PersonNameRules (BenchmarkDotNet, Release)
dotnet run -c Release --project src/benchmarks/Anonymizer.Identity.Benchmarks/Anonymizer.Identity.Benchmarks.csproj -- --filter "*"

# Фронтенд
npm --prefix frontend test
npm --prefix frontend run e2e
# Локальная проверка
pwsh ./scripts/check.ps1 -Quick
pwsh ./scripts/check.ps1 -Full

# Стенд: список замеров, группа, один метод, ручная GC-проба
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- --list flat
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- --filter "*Values*"
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- --filter "*FindingCreationBenchmarks*"
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- gc
```

Оба режима `scripts/check.ps1` проверяют форматирование файлов C# от общей
базы текущей ветки с локальной `main` или, если она недоступна, с
`origin/main`. Учитываются коммиты ветки, изменения в индексе, рабочем
каталоге и новые неигнорируемые файлы. Удалённые файлы и каталоги
`bin` и `obj` исключаются. Если общая база недоступна, скрипт выдаёт
предупреждение и проверяет локальные изменения относительно `HEAD`.

В каталоге миграций Identity локальный `.editorconfig` учитывает группировку
директив импорта, которую создаёт генератор EF Core. Остальные каталоги
используют общее правило. Окончания строк в исходниках должны быть LF.

При наличии `dotnet-stryker` полная проверка запускает мутационные тесты для
`src/Modules/Anonymization/Anonymization/Anonymizer.Anonymization.csproj`.
Отсутствие инструмента выводится как пропуск, неверный путь к проекту
завершает проверку с ошибкой.

`check.ps1 -Quick` исключает тесты с `Category=Integration` и `Category=E2E`,
поэтому Docker для него не нужен. Для `Category=Integration` и
`check.ps1 -Full` нужен запущенный Docker Desktop. Параметры `--filter`,
`--list`, `--job` и другие передаются `BenchmarkSwitcher` из
`Anonymizer.Identity.Benchmarks`; подробности и фактические результаты — в
[README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md)
(там же пример запуска одного варианта `--filter "*FastPath*"`).

## Тесты Pipeline, авторизации и BuildingBlocks

`Anonymizer.BuildingBlocks.Tests` не ссылается на Identity и не требует
PostgreSQL. В T-0018 добавлены [проверки HTTP-ответов](../src/tests/Anonymizer.BuildingBlocks.Tests/AspNetCore/Errors/PipelineErrorExtensionsTests.cs).
Тесты выполняют `IResult` в `DefaultHttpContext` и читают JSON из потока
ответа. Проверяются статусы 400, 401 и 403, тип содержимого, коды и заголовки
ошибок, группировка сообщений по полям и отсутствие подробностей отказа
в доступе. Сетевой сервер для этого не нужен.

В основном проекте проверяются:

- `CQRS`: контракты `ICommand`/`IQuery`/handler-ов не менялись; два адаптера
  (`CommandHandlerAdapter`, `QueryHandlerAdapter`) помещают бизнес-результат
  в успешную ветку `Result<TResult, PipelineError>` и не перехватывают
  исключения;
- `Results/PipelineErrorTests`: варианты `PipelineError.ValidationFailed`
  сохраняют ошибки полей, `Unauthenticated`/`Forbidden` — пустые безопасные
  записи без состояния и чувствительного текста; вложенное чтение
  `Result<TResult, PipelineError>` возвращает ожидаемые варианты;
- `Authorization/AuthorizationAttributesTests`: `AttributeUsage` атрибутов
  (только класс, `Inherited = false`, `AllowMultiple` только у
  `RequirePermission`), значения разрешений;
- `Authorization/AuthorizationPolicyTests`: анонимная политика, требование входа и разрешений, запрет конфликтов, неизменяемость набора разрешений и
  защита от `null`/изменения исходного массива;
- `Authorization/AuthorizationPolicyResolverTests`: `Resolve<T>()`/`Resolve(Type)`,
  собственные атрибуты без наследования, запрет по умолчанию, сочетание
  `[RequireAuthentication]` и `[RequirePermission]` как И, ошибки конфликтов
  с `[AllowAnonymous]`, пустых/пробельных имён и дубликатов, общий кеш
  метаданных и конкурентные вызовы;
- `Pipeline/AuthorizationDecoratorTests` проверяет точное соответствие типа
  запроса политике и анонимный доступ без проверки прав,
  защищённая политика без checker-а — ошибка конфигурации; `Unauthenticated`
  и `Forbidden` до следующего этапа; несколько разрешений как И;
  `[RequireAuthentication]`; проброс исключений checker-а/следующего этапа;
  приоритет отмены до/во время проверок и `HasPermission`; отсутствие
  вызова `ValidationFailed` со стороны декоратора;
- `Pipeline/AdaptersAndValidationDecoratorTests`: единый внешний контракт для
  валидируемых и невалидируемых операций; `ValidationDecorator` возвращает
  `PipelineError.ValidationFailed` при ошибках, агрегирует валидаторы в
  порядке регистрации, не вызывает следующий этап при ошибке, при успехе
  передаёт результат без изменений; ноль валидаторов, `null`-запрос,
  предотмена, проброс исключений;
- `DependencyInjection/PipelineServiceCollectionExtensionsTests`: регистрация
  всех четырёх `Add*Pipeline`, политика при регистрации (ошибка метаданных до
  изменения коллекции), keyed-сокрытие handler-а, публичный только
  `IPipeline<TRequest, Result<TResult, PipelineError>>`, scoped lifetime,
  `decorate` снаружи `AuthorizationDecorator`, порядок
  `decorate → Authorization → Validation → Adapter → Handler`, защищённый
  конвейер без `IPermissionChecker` падает при разрешении, анонимный — нет,
  повторная/смешанная регистрация (включая старые контракты) отклоняется.

Подробное описание поведения — в [AUTHORIZATION.md](AUTHORIZATION.md) и
[ADR-0005](decisions/ADR-0005-authorization-and-permissions.md).

## Быстрые тесты Identity

`Anonymizer.Identity.Tests` выполняется без PostgreSQL и Docker. В набор входят

- домен и правила: `UserTests`, `UserRulesTests`, `RoleTests`,
  `UserRoleTests`, `UserRoleNameTests`, `SessionTests`,
  `PersonNameRulesTests` (подробные свойства `Normalize`/`NormalizeOptional`),
  `PasswordPolicy`;
- `UserProfileMapper`, общие компоненты `UserAccountInput` и
  `UserCreationValidator<T>`, `RegistrationConflict`,
  `RegistrationRoleUnavailable`;
- валидаторы и бизнес-обработчики `Setup`, `Register`, `CreateUser`, `Login`,
  `GetCurrentUser` с фейками портов;
- `Infrastructure/Authentication/CurrentUserTests`: без `HttpContext`,
  анонимный/неаутентифицированный пользователь, валидные claims, отсутствие и
  дублирование claims `UserId`/`SessionId`/`Role`, повреждённый GUID,
  `Guid.Empty`, неизвестная роль и неверный регистр, роль только во вторичной
  личности, неаутентифицированная основная личность с аутентифицированной
  вторичной, `IsAuthenticated` только при полном контексте, чтение без
  кеширования, изоляция двух scope;
- `Application/Authorization/IdentityPermissionsTests`: точные значения семи
  констант, отсутствие лишних констант;
- `Application/Authorization/RolePermissionsTests`: `HasPermission` проверяет все объявленные константы; `Admin` — все известные, `User` — пустой набор;
  неизвестная роль/разрешение, пустые, пробельные и неверный регистр — `false`
  для всех ролей, включая `Admin`;
- `Infrastructure/Authorization/PermissionCheckerTests`: полный контекст с
  `Admin`/`User`; `IsAuthenticated` ложен при анонимном контексте или
  отсутствии/пустоте `UserId`/`SessionId`/`Role`, неизвестной роли;
  `HasPermission` для `Admin`/`User` и неизвестных/неверных имён; отсутствие
  кеша при смене `ICurrentUser` и реального `HttpContext`; изоляция двух
  параллельных запросов; разрешение `IPermissionChecker` из строгого
  контейнера `AddIdentityModule`;
- `Application/Fakes/FakePermissionCheckerTests`: поведение тестового
  двойника (анонимный по умолчанию, точное ordinal-совпадение, `Grant` не
  принимает пустые/дубли, снимок выданных прав);
- `Infrastructure/DependencyInjection/IdentityAuthorizationPipelineTests`:
  реальные конвейеры `AddIdentityModule` с фейками портов:
  - `Setup`/`Register`/`Login` с валидной командой от анонимного вызывающего
    доходят до портов; невалидная команда даёт `PipelineError.ValidationFailed`
    без вызова портов;
  - `GetCurrentUser`: анонимный и неполный вызывающий получают
    `PipelineError.Unauthenticated` без чтения профиля; аутентифицированный —
    бизнес-`UserDto` и одно чтение профиля;
  - `CreateUser`: анонимный → `PipelineError.Unauthenticated` до валидации и
    handler-а; `User` → `PipelineError.Forbidden` до валидации и handler-а;
    `Admin` с невалидной командой → `PipelineError.ValidationFailed` без
    вызова порта; `Admin` с валидной командой → handler и порт; `Admin`
    только с `Create` и ролью `Admin` → бизнес-`CreateUserResult.Forbidden`
    без порта; `Admin` только с `CreateAdmin` → `PipelineError.Forbidden` без
    порта;
- `Infrastructure/DependencyInjection/RegistrationPipelineTests`: реальные
  валидаторы `Register`/`CreateUser` возвращают внешний
  `PipelineError.ValidationFailed` до персистентности; предотмена
  пробрасывается;
- `Application/Features/CreateUser/CreateUserCommandHandlerTests`: условное
  `Users.CreateAdmin` при роли `Admin`, отсутствие этой проверки для роли
  `User`, бизнес-`Forbidden` без вызова порта при нехватке `CreateAdmin` или
  анонимном checker-е, бизнес-`Unauthenticated` без порта при
  отсутствующем/пустом `UserId` (даже с заданным `SessionId`), успешные
  сценарии с одним/двумя разрешениями, проброс исключений и отмены;
- `Infrastructure/DependencyInjection/IdentityServiceCollectionExtensionsTests`:
  реальные конвейеры и сокрытие внутренних компонентов; `GetCurrentUser` без
  `HttpContext` возвращает `PipelineError.Unauthenticated` без БД; scoped
  lifetime, включая `IPermissionChecker → PermissionChecker`; singleton
  `ISessionTokenService`, `DummyPasswordHashCache`; `ValidateOnBuild=true` и
  `ValidateScopes=true` без подмен; тестовая подмена портов работает;
- `PasswordVerifierTests`, `SessionTokenServiceTests`, `SessionTokenFormatTests`,
  `SessionLifetimeTests`, `SessionIssueResultTests` — без изменения смысла;
  `PasswordVerifier` не пишет в БД и не обновляет хеш неявно.

Тестовые двойники лежат в `Application/Fakes`: `FakeCurrentUser`,
`FakePermissionChecker`, `FakePasswordVerifier`, `FakeSessionIssuer`,
`FakeInitialSetupService`, `FakeUserRegistrationService`, `FakeUserRepository`,
`FakeUserProfileReader` и другие. `FakePermissionChecker` — управляемый
двойник `IPermissionChecker` для unit-тестов handler-а и конвейера; его
собственное поведение покрыто `FakePermissionCheckerTests`.

## Доменные тесты Anonymization

`src/tests/Anonymizer.Anonymization.Tests/Domain` в историческом срезе T-0010
содержит 192 теста; T-0011 не менял доменные типы по существу:

- `Text/TextRangeTests.cs` — `Result<TextRange, OperationError>`, точный
  строковый код `anonymization.invalid_range`, инварианты непустого
  полуоткрытого диапазона, координаты `long`, граница `long.MaxValue`,
  равенство, вложенность, касание, пересечение, `false` для невалидного
  `default`, исчерпывающие сообщения и приоритеты отказов;
- `Text/SourceTextTests.cs` — окно над строкой, глобальные координаты,
  CRLF, ZWJ, селектор варианта, одиночные/перевёрнутые суррогаты, смещения
  больше `int.MaxValue`, одинаковые причины `ValidateRange`/`GetText`,
  точные коды и отсутствие исходного текста в ошибках и `ToString`;
- `Findings/FindingTests.cs` — `Finding` только с диапазоном и категорией,
  значения enum `Phone=1`/`Email=2`/`Inn=3`, `Result<Finding, OperationError>`,
  неизвестные категории, включая границы `int`, приоритет `InvalidRange` и
  безопасный `ToString`;
- `Findings/PrimitiveEquivalenceTests.cs` — дифференциальная сверка с
  независимым оракулом на seed 10010, смещения до `long.MaxValue`,
  фабрики, `ValidateRangeCore` и `GetText`;
- `Text/WindowEquivalenceTests.cs` — полный текст против окон, все разрезы
  коротких Unicode-примеров, правый контекст `L-1`/`L-2`, уже обрезанное
  окно, ленивые окна с размахом больше `int.MaxValue`.

**Срез T-0011 после ревью R-01–R-06.** Локальный `ValidationFailed.From`
удалён, поэтому удалён `Application/Common/ValidationFailedTests.cs`.
`ScanTextQueryHandlerTests` вызывает handler напрямую и проверяет
`Task<ScannedTextDto>` без валидатора: успех, отсутствие нормализации,
несколько детекторов, дедупликацию/сортировку, ошибки конфигурации,
технические сбои детектора/диапазонов и отмену. `ScanTextQueryValidatorTests`
остаётся проверкой правил FluentValidation. `ScanTextQueryTests` содержит
существующий тест `ToString()`, перенесённый из handler-файла.

Фактические группы Anonymization:

- `Domain` — 192 без изменения;
- `Application.Authorization` — **25**: 9 архитектурных сценариев первого
  прохода и 16 контрольных R-02/R-05. Проверка R-02 переименована в
  `DomainTypeSignatures_DoNotReferenceForbiddenDependencies` и обходит
  объявления и сигнатуры: базовые типы и цепочку наследования, интерфейсы,
  поля, свойства, индексаторы, события, конструкторы, методы, generic-
  ограничения типа и методов, массивы, byref, указатели и вложенные
  generic-аргументы. Точное ordinal-сравнение namespace учитывает корень и
  дочерние через точку (`DomainSomethingElse` не считается `Domain`).
  Запрещены `System.Net`, `System.IO` целиком без исключений, `System.Data`,
  `Microsoft.AspNetCore`, `Microsoft.EntityFrameworkCore`,
  `Microsoft.Extensions.DependencyInjection/Hosting/Logging`, `Npgsql`,
  `FluentValidation`, собственные `Application`/`Infrastructure`/
  `Presentation` и потомки. Разрешены стандартные типы вне списка, свой
  `Domain` и `BuildingBlocks.Results`. Контроли включают отрицательные
  `HttpClient`, `FileStream`, `Socket`, `DbConnection`, `IValidator<...>`,
  положительные `string`, `long`, `CancellationToken`, `ReadOnlySpan<char>`,
  коллекции, доменные типы и `Result<...>`, а также forbidden base/interface,
  nested generic, array element и generic constraint. **Граница:** это
  метаданные объявлений и сигнатур, а не инструкции внутри тел методов;
  усиление отдельным IL-анализатором остаётся возможным. R-05 проверяет
  полный граф метаданных обработчика на отсутствие объявлений и ссылок
  FluentValidation, сохраняя реализации `IQueryHandler<ScanTextQuery,
  ScannedTextDto>` и `Task<ScannedTextDto>`; helper
  `FindFluentValidationDependencies` испытан положительными и отрицательными
  контролями, включая поле, свойство, параметр ctor и вложенную коллекцию;
- `Application.Features.ScanText` — **41** без изменения общего числа:
  существующий тест `ToString()` перенесён в `ScanTextQueryTests.cs` внутри
  этой же группы. Структурный тест R-06 в `ScannedTextDtoTests.cs` проверяет
  фактические типы: `ScannedTextDto.Findings : IReadOnlyList<FindingDto>`,
  `FindingDto.Start/Length : long`, `Category : EntityCategory`, без лишних
  public instance properties. Бессодержательная проверка `ToString()` с
  текстом, которого DTO не получал, удалена;
- `Infrastructure.DependencyInjection` — **40**: 29 первого прохода, включая
  12 DI, 3 авторизации и 14 `ScanTextPipelineTests`, плюс 10 сквозных
  `ScanTextWindowPipelineTests` (R-01) и один R-06-тест
  `ExecuteAsync_SuccessfulScan_DoesNotExposeSourceTextOrFindingValue` в
  `ScanTextPipelineTests`. В R-06 два вымышленных ASCII-маркера — вне и внутри
  находки; реальный конвейер передаёт точный исходный текст/`Offset=0`/длину и
  возвращает точную тройку. `ToString()` запроса, результата, DTO, элемента
  DTO и стандартный `System.Text.Json` не содержат исходный текст и маркеры;
  `JsonDocument` подтверждает только безопасные поля
  `Findings`/`Start`/`Length`/`Category`. Продуктовый код при
  R-02/R-05/R-06 не менялся. R-01 проходит через реальные `ServiceCollection` →
  `FakePermissionChecker` → зарегистрированные `IEntityDetector` →
  `AddAnonymizationModule` → strict provider `ValidateOnBuild`/`ValidateScopes`
  → scope → `IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`.
  Десять случаев: порог 250 000 идёт целой строкой; 250 001 идёт окнами и
  обрабатывает неполный хвост; несколько оконных детекторов на трёх участках
  с дублями и детерминированным порядком; mixed с обычным детектором
  откатывается на целую строку и объединяет выдачи; пересечение стыка 250 000
  с глобальными координатами; суррогатная пара ровно на стыке; максимум
  1 000 000 по четырём участкам; 1 000 001 отклоняется `ValidationFailed` до
  детекторов; `Unauthenticated` не запускает детектор; детерминированная
  отмена из первого окна даёт `OperationCanceledException` с тем же токеном и
  `Windows == 1`, без таймеров. `FakeWindowDetector` вынесен из
  `WindowScannerTests` как общий управляемый оконный двойник;
  `WindowScannerTests` и прежние `ScanTextPipelineTests` сохранены, включая
  прямой fallback с `FakeEntityDetector`. Продуктовый код R-01 не менялся;
- `Benchmarks` — **100**: 43 промежуточного среза и +57 в R-03/R-04
  (3 новых факта и 54 случая шести Theory×9 профилей). Это correctness-тесты
  стендовых входов и профилей, не измерения производительности.

`Application.Authorization` итого 25, `Infrastructure.DependencyInjection`
итого 40. В тестовом проекте используется `FrameworkReference
Microsoft.AspNetCore.App` только ради DI-контейнера; production-проект
модуля от ASP.NET Core не зависит.

Слой `Infrastructure` Anonymization теперь содержит
`AnonymizationServiceCollectionExtensions` с `AddAnonymizationModule`;
`Presentation`, БД и файловых адаптеров по-прежнему нет; T-0022 добавил локальные детекторы и новые тесты.
Оконный путь T-0010 использует `ArrayPool` во внутренних `WindowFindings` и
`WindowScanner.ScanPart`, но публичный строковый путь не является потоковым
файловым конвейером. Подробности и ограничения — в
[TESTING модуля](../src/Modules/Anonymization/Anonymization/docs/TESTING.md),
[README стенда](../src/benchmarks/Anonymizer.Anonymization.Benchmarks/README.md) и
[отчёте T-0010](../src/benchmarks/Anonymizer.Anonymization.Benchmarks/docs/T-0010-domain-performance.md).
Числа T-0010 относятся к указанным там ревизиям и синтетическим сценариям:
они не являются RPS продукта или измерениями T-0011. Подробнее в
[ADR-0003](decisions/ADR-0003-anonymization-domain.md) и
[ADR-0006](decisions/ADR-0006-anonymization-application-pipeline.md).

## Интеграционные тесты PostgreSQL и Web.Api

`Anonymizer.Integration.Tests` требует Docker Desktop и образа `postgres:18`.
`PostgresDatabaseFixture` поднимает контейнер через
`Testcontainers.PostgreSql`, ждёт готовности, создаёт `NpgsqlDataSource` и
останавливает контейнер после тестов; каждый тест/класс изолирует своё
состояние. Локальный PostgreSQL и переменные окружения с паролями не нужны.
Интеграционные тесты помечены `[Trait("Category", "Integration")]`.

### Системная авторизация Identity (после Commit 4–5)

- `Identity/IdentityAuthorizationTests`:
  - `RealAuthorizationChain_AdminSession_AllowsCreatingAdministrator` —
    реальные сессия, claims, `CurrentUser`, `PermissionChecker`, конвейер и
    PostgreSQL: администратор создаёт администратора;
  - `RealAuthorizationChain_UserSession_CannotCreateUserOrAdmin` — сессия с
    ролью `User` не может создать ни пользователя, ни администратора;
  - `RealAuthorizationChain_CreatedAdmin_CanCreateUserAndAdmin` — созданный
    администратор сразу проходит цепочку;
  - `Register_AfterSetup_AlwaysCreatesUserAndNoAdminPermission` — регистрация
    создаёт только `User` и не выдаёт административных разрешений;
  - `DeactivatedAdmin_NextSessionCheckAndStaleContext_AreDenied` — после
    деактивации следующая проверка сессии и устаревшие claims не дают
    административного доступа;
  - `RoleChangedToUser_NextSessionCheckReturnsUserAndBlocksAdminPipeline` —
    смена роли в БД видна следующей проверке сессии, конвейер блокирует
    `CreateUser` для новой роли `User`;
  - `StaleAdminClaims_AfterDemotion_TransactionRejectsCreateUser` — даже если
    предварительные проверки прошли по устаревшим claims, транзакционная
    проверка отклоняет создание (бизнес-`Forbidden`) без записи;
  - `UserWithInvalidCreateCommand_ReceivesForbiddenBeforeValidation` — отказ
    авторизации раньше валидации;
  - `AdminWithInvalidCreateCommand_ReceivesValidationFailedWithoutWrite` —
    `PipelineError.ValidationFailed` без записи в БД.
- `Identity/SessionValidatorTests` проверяет один запрос с `LIMIT 2` без полей
  профиля и следующие условия для роли:
  `ValidateAsync_ActiveUserSession_ReturnsUserRole`,
  `ValidateAsync_UserWithoutRoles_ReturnsInvalidSession`,
  `ValidateAsync_UserWithMultipleRoles_ReturnsInvalidSession`,
  `ValidateAsync_UserWithUnknownRole_ReturnsInvalidSession`,
  `ValidateAsync_UserRoleNameWithWrongCase_ReturnsInvalidSession`,
  `ValidateAsync_RoleChangedInDatabase_SameValidatorReturnsUpdatedRole`;
  остальные случаи — граница срока, отзыв, деактивация, единый
  `identity.invalid_session`, отсутствие отслеживания и побочных эффектов.
  Прежнее описание «12 случаев: 9 Fact + 3 InlineData» относится к срезу до
  появления ролей и заменено фактическим составом тестов.
- `Identity/IdentityRegistrationEdgeCaseTests`: транзакционные отказы и
  блокировки — `CreateUser_MissingAdminRole_ReturnsForbiddenWithoutChanges`,
  `CreateUser_UnknownAdministratorId_ReturnsForbiddenWithoutChanges`,
  `CreateUser_AdministratorWithAdditionalUserRole_ReturnsForbiddenWithoutChanges`,
  `CreateUser_DuringRoleAssignment_ProtectsAdministratorAndTargetRoleUntilCommit`;
  также дубли/гонки `CreateUser+CreateUser` и `Register+CreateUser`, неверный
  регистр целевой роли, отмена и повтор, сбой сохранения.
- `Identity/IdentityRegistrationTests`: успешные сценарии ролей, дубли и
  регистрация; `CreateUser_Anonymous_ReturnsUnauthenticatedWithoutChanges` и
  `CreateUser_OrdinaryUser_ReturnsForbiddenWithoutChanges` проверяют отказ
  конвейера без изменений БД; `CreateUser_DeactivatedAdministrator_ReturnsForbiddenWithoutChanges`
  — поздний бизнес-`Forbidden` после деактивации.
- `Identity/IdentityAuthenticationTests`: реальный вход, хеш токена и сессии,
  `GetCurrentUser_WithTrustedClaims_ReturnsProfileDto`,
  `CreateUser_WithTrustedAdminClaims_CreatesUserWithRole` — работа через
  `CurrentUser` с доверенными claims и реальной БД без HTTP.
- Публичные контракты всех конвейеров — `IPipeline<TRequest, Result<TResult, PipelineError>>`;
  в тестах проверяется как ветка `PipelineError` (`Unauthenticated`,
  `Forbidden`, `ValidationFailed`), так и бизнес-вариант в успешной ветке.

### Остальные интеграционные тесты Identity

- `Identity/IdentityInitialSetupTests` проверяет секрет, создание администратора,
  роль, хеш пароля, откаты, гонку и запрет повтора даже после удаления всех
  пользователей. Ошибки полей возвращаются как `PipelineError.ValidationFailed`.
  `IdentityDatabaseTests` проверяет отметку настройки в новой и обновлённой базе.
- `Identity/IdentityRegistrationTests`: `Register` до setup/после setup,
  активный пользователь с ролью `User` без сессии, дубли, отсутствие роли
  `User`.
- `Identity/IdentityAuthenticationTests`: вход с валидными и невалидными
  учётными данными, повреждённый профиль, отсутствие сессии при отказе,
  доверенные claims для `GetCurrentUser` и `CreateUser`, только хеш токена в
  БД.
- `Identity/SessionIssuerTests`: выпуск сессии, TTL 12 часов, хеш токена,
  `CredentialsChanged`, отзыв, конкурентные входы, блокировки, отказ до
  фиксации и поведение после сбоя commit.
- `Identity/SessionValidatorTests`: проверка сессии с актуальной ролью, срок,
  отзыв, деактивация, единый отказ, отсутствие отслеживания.
- `Identity/IdentityPersistenceTests`: репозитории и `IIdentityUnitOfWork`,
  `AsNoTracking`-чтение, отсутствие лишних изменений.
- `Identity/IdentityDatabaseTests`: миграции, seed ролей, дефектные данные.

Подробный каталог тестовых файлов и матрица покрытия — в
[docs модуля Identity](../src/Modules/Identity/docs/TESTING.md).

### Интеграционные тесты Web.Api

Хост `Anonymizer.Web.Api` проверяется в памяти через
`WebApplicationFactory<Program>` (`WebApiTestFactory`), а PostgreSQL для
readiness и DI поднимается той же фикстурой `PostgresDatabaseFixture`:

- [EmailDeliveryWorkerTests](../src/tests/Anonymizer.Integration.Tests/Notifications/EmailDeliveryWorkerTests.cs)
  проверяют доступность служб Identity без доставки, условия подключения
  почтовых форм, отсутствие дубликатов маршрутов и описание ответов в OpenAPI.
  После исчерпания общего лимита отправки форм проверяется доступность
  страницы сброса пароля и `/health/live`.
- `HealthEndpointsTests`: `GET /health/live` отвечает `200` и
  `{"status":"ok"}` при заведомо недоступной БД (закрытый loopback-порт);
  `GET /health/ready` отвечает `200` при доступном контейнере и `503` с телом
  `{"status":"unavailable"}` при недоступном; тело и перехваченные логи не
  содержат пароля, строки подключения и стектрейса; запрос к молчащему
  TCP-приёмнику (`NonRespondingTcpServer`) завершается `503` примерно за две
  секунды; в Development `/openapi/v1.json` содержит `/health/live` и
  `/health/ready`, а в Production этот маршрут даёт `404`;
- `WebApiDependencyInjectionTests`: `Theory` с `null`, пустой и пробельной
  строкой отклоняет `AddPostgresInfrastructure`; в scope из DI разрешается
  `NpgsqlDataSource`, который является singleton и общим для всех scope; через
  него открывается соединение и выполняется `SELECT 1`;
- `WebApiStartupTests`: без строки подключения `CreateClient()` падает с
  `InvalidOperationException`, в сообщении есть `ConnectionStrings:Postgres` и
  нет секрета.

`HealthEndpointsTests` и `WebApiDependencyInjectionTests` входят в
xUnit-коллекцию `PostgresWebApiCollectionDefinition` и делят один контейнер.
Для проверки отсутствия утечек в логи используется `RecordingLoggerProvider`.

[Проверки CSRF](../src/Modules/Identity/docs/TESTING.md#защита-от-csrf)
охватывают выдачу токена и привязку к браузеру и текущей личности.
[Первичная настройка по HTTP](../src/Modules/Identity/docs/TESTING.md#одноразовая-настройка)
проверяется на PostgreSQL через тестовый хост Web.Api.
[Вход через Web.Api](../src/Modules/Identity/docs/TESTING.md#вход-по-http)
проверяется с PostgreSQL. В Docker этот маршрут вызывается до и после сброса пароля.
[Профиль и выход](../src/Modules/Identity/docs/TESTING.md#профиль-и-выход)
проверяются с двумя независимыми HTTP-клиентами в интеграционных тестах.
В Docker после входа с новым паролем проверяются чтение профиля, выход
и отказ повторного чтения.

### Что не покрыто

- HTTP-эндпоинты регистрации и административного создания. Для проверки
  [аутентификации по cookie](../src/Modules/Identity/docs/TESTING.md#аутентификация-http-запроса)
  тесты получают токен через прикладную команду входа.
  `IdentityAuthenticationTests` и `IdentityAuthorizationTests` проверяют
  вход/чтение профиля/создание пользователя/авторизацию на уровне реальных
  адаптеров, конвейеров, `PermissionChecker`, PostgreSQL и доверенных claims.
  [Преобразование PipelineError](../src/tests/Anonymizer.BuildingBlocks.Tests/AspNetCore/Errors/PipelineErrorExtensionsTests.cs)
  проверяется отдельно от маршрутов Identity.
- Производственный сценарий смены роли (`ChangeRole`) не реализован; в
  `IdentityAuthorizationTests` роль меняется прямым SQL. Зарезервированные
  permissions (`Users.Read`, `Deactivate`, `Activate`, `ChangeRole`) не проверяются сценариями.
- Права на чтение и отзыв чужих сессий проверяются в `SessionManagementTests` вместе с отзывом, сменой роли и конкурирующим входом.
- Ресурсная модель (проектные/документные permissions, будущие контракты,
  Worker-проверки) не реализована и не тестируется.
- [Смена собственного пароля](../src/Modules/Identity/docs/TESTING.md#смена-собственного-пароля)
  проверяется через конвейер на PostgreSQL. HTTP-контракт и восстановление
  по электронной почте пока отсутствуют.
- Подтверждение email, реальная отправка писем по SMTP, аудит, rate
  limiting/lockout, защита последнего администратора и фоновая очистка сессий
  отсутствуют и не проверяются.
- Нет автоматического теста, искусственно вызывающего техническое
  `InvalidOperationException` внутри `UserManager.AddToRoleAsync`: широкий
  `catch` удалён, ожидаемый путь отсутствия роли покрыт интеграционным тестом,
  а технические сбои EF/БД не превращаются в бизнес-результат.
- Автоматический rehash устаревшего пароля (`SuccessRehashNeeded`) не
  реализован и не проверяется; тест подтверждает лишь успешный вход без
  мутации записи.
- Документ не заявляет стопроцентное покрытие; метрика покрытия — сигнал для
  инвариантов и ветвей, а не цель.

## Бенчмарки `PersonNameRules`

`src/benchmarks/Anonymizer.Identity.Benchmarks` — исполняемый проект
BenchmarkDotNet, ссылающийся на `Anonymizer.Identity` и не входящий в
production-поставку. Он сравнивает три варианта нормализации
`PersonNameRules.Normalize` на 15 синтетических наборах (`PersonNameSamples`:
`null`, пустая строка, пробелы, короткое/обычное/двойное имя, краевые и
повторные пробелы, дефис, апостроф, Unicode, внутренняя табуляция, значения
около и выше 100 символов):

- `Baseline` — исходная реализация через `StringBuilder` (базовая линия);
- `FastPath` — быстрый возврат обрезанной строки, когда после `Trim` нет
  повторяющихся обычных пробелов;
- `StringCreate` — предварительный расчёт длины и заполнение строки через
  `string.Create` без `StringBuilder` и промежуточных строк при схлопывании.

По результатам измерений выбрана и внедрена в `PersonNameRules.Normalize`
реализация `FastPath`: для строки без повторяющихся обычных пробелов после
`Trim()` возвращается сам обрезанный результат, а `StringBuilder` создаётся
только при необходимости схлопывания. `Baseline` и `StringCreate` остаются в
проекте как базовая линия и альтернатива для сравнения.

Перед замерами `PersonNameNormalizationGuard.Verify()` проверяет, что все
варианты дают одинаковый результат на каждом наборе. Класс помечен
`[MemoryDiagnoser]`, поэтому отчёт содержит время и аллокации/сборки мусора.
Оба стенда используют BenchmarkDotNet 0.16.0-preview.2 и штатную поддержку
.NET 11. Для Identity сохранено задание `Job.ShortRun`. Методика, команда, фактический отчёт и выбранная по измерению
реализация описаны в
[README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md);
выбор реализации `PersonNameRules` опирается на эти измерения, а семантика
закреплена `PersonNameRulesTests`.

### Бенчмарки Anonymization и границы чисел T-0010

`src/benchmarks/Anonymizer.Anonymization.Benchmarks` — существующий отдельный исполняемый
стенд, а не тестовый проект. Он измеряет доменные значения и коллекции,
чтение текста, JSON, синтетические сценарии `ScanText`, кандидатов
нормализации, очередь и окна. Микробенчмарки и стресс-профили помогают
выбирать реализацию, но не равны RPS продукта, p99 HTTP-сервиса или
поведению на реальных документах и NER.

Числа и отчёты T-0010, включая аллокации на находку, проценты оконного пути и
очередь частей, относятся к ревизиям и синтетическим условиям, указанным в
[отчёте T-0010](../src/benchmarks/Anonymizer.Anonymization.Benchmarks/docs/T-0010-domain-performance.md),
и сохраняются как история. Стенды уже адаптированы к контракту T-0011:
`ScanTextPipelineBenchmarks` переработан, `ScanTextBenchmarkInputs.CreateAll()`
даёт шесть независимых сценариев, а `ScanBatchWorker` проверяет вход до
декодирования/аренды для всех девяти профилей. Шесть Theory×9 профилей
проверяют пустой/пробельный/слишком длинный вход, границу, эквивалентность и
переиспользование после ошибки; три факта R-04 сверяют сценарии и эталон.
Подробная матрица и методика — в
[README стенда](../src/benchmarks/Anonymizer.Anonymization.Benchmarks/README.md). Долгие
BenchmarkDotNet-замеры не запускались, новых чисел производительности T-0011
нет; correctness-тесты стенда зелёные.

## Протокол TDD

1. Сформулировать поведение и критерии приёмки.
2. Написать минимальный падающий тест.
3. Запустить и убедиться, что он падает по правильной причине.
4. Написать минимальное изменение, которое делает тест зелёным.
5. Отрефакторить, не меняя поведения.
6. Запустить затронутые тесты и локальную проверку.
7. Показать команду и фактический вывод.

Коммит с красным тестом и коммит с зелёной реализацией разделяются, когда это
практично.

## Golden-корпус

Golden-корпус — набор синтетических документов с известными находками
персональных данных. Он лежит в `fixtures/corpus/` и описан в его `README.md`.

- Реальные документы никогда не попадают в репозиторий.
- У каждого документа есть ожидаемые находки, категории и диапазоны.
- Корпус покрывает договоры, резюме, выписки, счета, таблицы и письма.
- Русские и английские документы представлены оба.
- Изменения корпуса ревьюятся как код.

## Покрытие, мутации и бенчмарки

- Покрытие — сигнал, а не цель. Не добавлять тесты на геттеры и конфигурацию
  ради числа.
- Для домена `Anonymization` и сценариев важнее покрытие поведения, а не строк.
- Мутационное тестирование применяется к критическим модулям, чтобы проверить,
  что тесты ловят изменения.
- Регрессия покрытия или мутаций исследуется, а не игнорируется.
- Любая оптимизация начинается с BenchmarkDotNet или нагрузочного теста.
  Нужны базовая линия, одинаковые стенд и корпус, повторяемые результаты и
  сравнение до/после. Без числа изменение не считается оптимизацией. Для
  `PersonNameRules` это выполнено и описано в
  [README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md).

## Тесты безопасности

- После экспорта проверить, что ни одно исходное значение не осталось в
  тексте, свойствах, комментариях, скрытых листах или вложенных файлах.
- Проверить, что логи, метрики, трейсы, аудит и сообщения об ошибках не
  содержат текста документов, значений находок и ПДн.
- Проверить, что недоступность обязательного сканера ведёт к отказу.
- Проверить защиту от path traversal, архивных бомб, XXE, formula injection,
  SQL-инъекций, XSS, активного содержимого PDF, макросов и внешних связей.
- Проверить, что маркер из чужого проекта не восстанавливается и что
  политика `Restore__Scope` соблюдается (будущие тесты восстановления;
  политика по умолчанию пока историческое `company`, замена `own_projects` не
  согласована).
- Проверить, что технические исключения не попадают в журнал аудита и не
  раскрывают пользователю стектрейсы и внутренние детали.
- Для Identity: сырой токен сессии не попадает в БД и `ToString()`
  результатов; `SessionValidator` не раскрывает причину отказа; `CurrentUser`
  не доверяет неаутентифицированным claims и требует ровно один claim каждого
  типа; `PasswordVerifier` не пишет в БД и не обновляет хеш неявно;
  неизвестный email проходит фиктивную проверку. Для системной авторизации:
  неизвестные permissions и неверный регистр отклоняются даже `Admin`;
  `User` не получает административных прав; `[AllowAnonymous]` не сочетается
  с ограничениями; защищённый конвейер без `IPermissionChecker` — ошибка
  конфигурации; отказ авторизации не вызывает валидатор и handler; бизнес-
  `Forbidden` не смешивается с `PipelineError.Forbidden`.
- Для будущей ресурсной модели (когда появится код): проверять, что
  переданный клиентом `ProjectId`/`documentId`/`jobId` не даёт доступа, что
  Viewer не получает оригиналы и исходные значения, что `Editor` без
  дополнительного разрешения не восстанавливает данные, что удаление
  участника лишает доп. проектных прав, а прямой документный доступ
  отзывается отдельно, и что доступ перепроверяется после смены полномочий
  между запуском задания и получением результата. Сейчас эти тесты написать
  не на чем: кода ресурсной модели нет.
- Для `Anonymization.ScanText`: `[RequireAuthentication]` без permissions;
  анонимный вызов с невалидным текстом получает `Unauthenticated` без вызова
  валидатора и детектора; `ValidationFailed` содержит общие `FieldError`,
  но не текст; DTO не содержит исходной строки; локальные копии технических
  ошибок и атрибутов отсутствуют. Это проверки уровня модуля с тестовыми
  двойниками, а не production-сессии и не HTTP.

## Готовность тестовой задачи

- Поведение описано в имени теста.
- Тест падает без реализации.
- Тест проходит с реализацией.
- Тест детерминирован. Интеграционные тесты требуют Docker и доступного образа
  `postgres:18` (первый запуск может скачать его из сети), но не зависят от
  локальной СУБД и данных на машине.
- Тестовые данные синтетические и не содержат реальных персональных данных.
