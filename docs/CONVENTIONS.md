# Конвенции

## Язык

| Область | Язык |
|---|---|
| Код: идентификаторы, ключевые слова, API | английский |
| Комментарии и XML-doc | русский |
| Документация | русский |
| Коммиты, pull request, issues | русский |
| Интерфейс и сообщения об ошибках | русский (`ru-RU`), другие локали — позже |
| Тестовые данные | русский и английский |

Правила:

- Один файл пишется на одном языке. Английские идентификаторы допустимы в
  русском тексте как термины.
- Служебные слова Git и GitHub (`Closes #12`, `BREAKING CHANGE:`) — английские.
- Другие локали интерфейса не поддерживаются, пока их не попросят.
- Обычные комментарии пишутся по-русски, объясняют назначение, ключевые шаги
  и *почему* выбрано решение, а не пересказывают очевидное построчно.

## C# и платформа

- Целевая платформа: `net11.0`, C# 15, SDK фиксируется в `global.json`.
- Nullable reference types включены.
- Implicit usings включены.
- File-scoped namespaces.
- Предупреждения компилятора и анализаторов — ошибки; включены
  `EnforceCodeStyleInBuild`, `CodeAnalysisTreatWarningsAsErrors` и генерация
  XML-документации. Правила жёстко заданы в `.editorconfig`.
- **Явный тип для неочевидного, `var` для очевидного:** для встроенных типов
  и результатов методов тип пишется явно; когда создаваемый тип назван справа,
  используется `var` (`var builder = new StringBuilder();`). Нарушения —
  ошибки сборки IDE0007/IDE0008. Target-typed `new()` без имени типа остаётся
  нежелательным: используется `var widget = new Widget();`. Настройка
  `csharp_style_implicit_object_creation_when_type_is_apparent = false:error`
  присутствует, но встроенный анализатор в проверенном окружении её не
  применяет. Отдельный анализатор и дополнительные проекты решили не
  добавлять, поэтому это пожелание к стилю, а не автоматическая проверка.
- File-scoped namespace, фигурные скобки в управляющих конструкциях, явные
  модификаторы доступа у неинтерфейсных членов, `readonly` у неизменяемых
  полей и `sealed` там, где наследование не предусмотрено, проверяются как
  ошибки стиля.
- `dotnet format --verify-no-changes` проверяет форматирование.
- Директивы `using` сортируются по корневым пространствам имён: сначала
  `System.*`, затем остальные корни по алфавиту. Группы разделяются пустой
  строкой; правило задано в `.editorconfig` через
  `dotnet_sort_system_directives_first` и
  `dotnet_separate_import_directive_groups`.
- Один публичный тип верхнего уровня на файл. Имя файла совпадает с именем
  типа. Для обобщённого типа к имени добавляется обратная кавычка и число
  параметров типа: ``ICommand`1.cs``, ``ICommandHandler`2.cs``. В объявлении
  C# этот суффикс не пишется. Исключение из правила одного типа на файл —
  сорасположение: рядом с владельцем в его файле допускаются его специальные
  типы результата, отказа и read-модели (`IInitialSetupService.cs` содержит
  порт, `InitialSetupResult`, `SetupAlreadyInitialized`, `InitialSetupFailed`
  и `InitialSetupFailureReason`; `SetupCommand.cs` — команду и `SetupResult`;
  `RegisterCommand.cs` — команду и `RegisterResult`; `CreateUserCommand.cs` —
  команду и `CreateUserResult`; `IUserRegistrationService.cs` — порт,
  `SelfRegistrationResult` и `AdministrativeUserCreationResult`;
  `ISessionIssuer.cs` — порт, `SessionIssueResult`, `SessionIssueResult.Issued`
  и `SessionIssueResult.CredentialsChanged`; `ISessionValidator.cs` — порт и
  `ValidatedSession`), а также вложенные в конкретный union кейсы. Общие типы
  результатов лежат отдельными файлами по правилу имени: ``Result`2.cs``,
  `OperationError.cs`, `Unit.cs`, `ValidationFailed.cs`, `FieldError.cs`,
  `ValidationFailedExtensions.cs`, `PipelineError.cs`, `Unauthenticated.cs`,
  `Forbidden.cs`. Контракты авторизации лежат отдельными файлами в
  `BuildingBlocks/Authorization` (`IPermissionChecker.cs`,
  `Attributes/AllowAnonymousAttribute.cs`, `Attributes/RequireAuthenticationAttribute.cs`,
  `Attributes/RequirePermissionAttribute.cs`, `AuthorizationPolicy.cs`,
  `AuthorizationPolicyResolver.cs`). Общие кейсы `RegistrationConflict` и
  `RegistrationRoleUnavailable` для union регистрации — отдельные
  `sealed record` в `Application/Users/Creation` модуля `Identity`; `UserDto`,
  `UserProfileMapper` и `UserProfileViolation` лежат в
  `Application/Users/Profiles`, а `IUserProfileReader` вместе с `UserProfile` — в
  `Application/Abstractions/Persistence`. Каталога `Application/Common` в
  модуле нет: общие компоненты сгруппированы по назначению.
- В обычных классах проекта первичные конструкторы не используются; они
  допустимы только для событий и `record`-типов.
  Внедряемые зависимости сохраняются в приватных `readonly`-полях;
  используется обычный конструктор с `ArgumentNullException.ThrowIfNull` для
  обязательных зависимостей. Каждое поле имеет трёхстрочный `summary` и
  отделено от соседних полей пустой строкой. XML-теги `<summary>` размещаются
  на отдельных строках, в том числе у коротких описаний.
- Локальные переменные и параметры любого контекста EF Core называются
  `dbContext`, поля — `_dbContext`. Если в одной области используются несколько
  контекстов, уточнять их назначение: `readDbContext`, `writeDbContext`,
  `firstDbContext`, `secondDbContext`; не использовать сокращение `db`.
- Зависимость типа `TimeProvider` называется `timeProvider`, поле —
  `_timeProvider`, а не `clock` или `_clock`. Отдельные управляемые источники
  времени в тестах могут иметь уточняющие имена, если их несколько.
- Разделять метод пустыми строками по смыслу: проверки аргументов одним
  блоком, проверка отмены отдельно; затем получение данных, проверка
  результата, изменение состояния или вызов следующего компонента и
  финальный `return`. Пустые строки нужны и после законченных
  `if`, `foreach`, `switch`, `try` перед следующим блоком. Не склеивать
  разные действия в одну строку. Не вставлять многократные пустые строки подряд.
- В объявлении метода, конструктора и при вызове с несколькими параметрами
  или аргументами каждый пишется на своей строке, даже если выражение
  умещается в строку. Один аргумент может оставаться в той же строке.
  В Domain Anonymization короткие сигнатуры и вызовы с небольшим количеством
  простых параметров или аргументов можно оставлять в одной строке; длинные
  и сложные выражения сохраняют многострочное оформление.
  Сохранять визуальный отступ вложенных выражений и цепочек LINQ/EF; `await`
  и `.ConfigureAwait(false)` оформлять последовательно. Простые однотипные
  проверки в тестах могут быть компактными, если это улучшает чтение.
- Приоритет — прямой читаемый код. Если тернарное выражение или сложный
  шаблон скрывает действия, использовать обычный `if` с фигурными скобками.
  Не усложнять простое условие дополнительными классами или комментариями.
- При стилевом рефакторинге не менять поведение, контракты и порядок действий:
  блокировки, транзакции, отмену, порядок проверки доступа и результаты.
  Рукописные production-файлы, тесты и бенчмарки оформляются одинаково;
  сгенерированные миграции, снимки модели и `bin/obj` не правятся вручную.
- Контракты, нужные только одной фиче, располагаются рядом с ней
  (например, `Features/Setup/IInitialSetupService.cs` и
  `Features/ChangePassword/IChangePasswordService.cs`); общие контракты
  остаются в `Application/Abstractions`.
- Общие проверки обязательных nullable Guid используют `TryGetNonEmpty`
  из `BuildingBlocks/Extensions`. Не заменять им проверки присутствия
  необязательных идентификаторов, если null означает отдельный сценарий.
- Предпочитать `sealed`, если наследование не предусмотрено.
- Предпочитать неизменяемые типы для состояния домена.
- Использовать `CancellationToken` для любой операции, которая может занять
  время или пересечь границу.
- Ожидаемые исходы операций выражать через `Result<TValue, TError>` и
  точечные конкретные `union` по правилам раздела «Результаты операций и
  union» ниже. Для состояний с поведением допустимы `closed`-иерархии, когда
  это упрощает исчерпывающие проверки.
- **Исключения — только для технических сбоев и ошибок контракта:** БД, EF,
  сеть, файлы, `OperationCanceledException`, ошибки DI/конфигурации, `null`
  в обязательном аргументе и невозможная ветка union. Не бросать `Exception`
  и `ApplicationException`; использовать стандартные исключения BCL и не
  ловить их без необходимости. Такой сбой логируется без персональных данных
  на границе и даёт клиенту общий `500`/ProblemDetails; он не превращается в
  бизнес-вариант union. Порты-репозитории читают данные как есть и не
  проверяют доменные инварианты; согласованность проверяет Application.
- Неиспользуемые директивы `using` запрещены: `IDE0005` включён как ошибка
  сборки. Исключение — только сгенерированные файлы миграций, для которых
  анализатор отключён локальным `.editorconfig`.
- Асинхронные методы заканчиваются на `Async` и не блокируют.
- Использовать `ConfigureAwait(false)` в библиотечном коде, где уместно.
- В логах никогда нет текста документов, значений находок, оригиналов
  маркеров, секретов и персональных данных.
- Публичные типы и члены получают XML-документацию на русском. Для методов
  требование шире: XML-документацию получает **каждый метод типа**,
  независимо от доступности (`public`, `internal`, `protected`, `private`),
  а не только публичный API. У каждого метода есть `<summary>`, а когда
  применимо — `<param>`, `<returns>`, `<exception>`, `<remarks>`.
  XML-блок ставится непосредственно перед объявлением типа или метода; весь
  контракт метода находится в XML-тегах. Обычные комментарии `//` перед
  XML-блоком не ставятся. Встроенная проверка CS1591 не покрывает приватные
  методы, поэтому требование к ним проверяется на ревью.
- В каждом реализованном методе с телом, включая приватные, внутри тела
  находятся отдельные обычные поясняющие комментарии `//`: назначение,
  ключевые шаги и причина выбранного решения. XML-блок фиксирует контракт и
  не заменяет обычный комментарий; обычный комментарий не заменяет
  XML-документацию. У методов интерфейсов и других объявлений без тела
  обычных комментариев нет — только XML-документация. Это требование к агентам
  и ревью.

## Результаты операций и union

Этот раздел заменяет прежние разрозненные правила о union и является
рабочим каноном Anonymizer. Архитектурное решение и его причины записаны в
[ADR-0000](decisions/ADR-0000-current-solution.md); единый конвейер CQRS,
адаптеры и декораторы валидации закреплены в
[ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md); системная
авторизация, единый внешний результат `Result<TResult, PipelineError>` и
разрешения закреплены в
[ADR-0005](decisions/ADR-0005-authorization-and-permissions.md) и
[docs/AUTHORIZATION.md](AUTHORIZATION.md).

### Базовые типы

В `Anonymizer.BuildingBlocks.Results` объявлены:

- `public readonly union Result<TValue, TError>(TValue, TError)` — один общий
  generic-примитив для результата операции. Отдельного `Result<T>` нет.
- `OperationError(string Code, string Message)` — общий технический конверт
  ожидаемого отказа. Имя `Error` не используется: его запрещает `CA1716`.
- `Unit` — успешное значение для операции без полезного результата
  (`Result<Unit, OperationError>`).
- `ValidationFailed(IReadOnlyList<FieldError> Errors)` и
  `FieldError(string Field, string Message)` — общее безопасное представление
  ошибок валидации по полям. `ValidationFailed` — вариант `PipelineError`,
  а не непосредственный `TError` внешнего `Result` CQRS-сценария.
- `PipelineError` — `public readonly union PipelineError(ValidationFailed,
  Unauthenticated, Forbidden)` — типизированная ожидаемая ошибка внешнего
  результата конвейера. `Unauthenticated` и `Forbidden` — пустые безопасные
  записи без причины, имени роли, разрешения, токена и данных запроса.
- `ValidationFailedExtensions` с методами
  `ToValidationFailed(this IEnumerable<ValidationFailure>)` и
  `ToValidationFailed(this ValidationResult)` — преобразование ошибок
  FluentValidation в `ValidationFailed`: порядок и сообщения сохраняются,
  `PropertyName` приводится к camelCase только по первой букве, пустое имя
  остаётся пустым, `null` даёт `ArgumentNullException`.

`OperationError.Code` — стабильный машиночитаемый строковый код, который не
локализуется и не зависит от формулировки сообщения. Константы кодов
объявляются в модуле, например `IdentityErrorCodes` в
`Identity/Domain/Errors`: `InvalidEmail = "identity.invalid_email"` и т. п.
`BuildingBlocks` не знает доменных кодов, enum и бизнес-правил.

`OperationError.Message` — понятное русское сообщение, безопасное для
показа и логов. В нём нет email, username, ФИО, исходного текста, значений
находок, паролей, токенов, секретов, стектрейсов и подробностей исключений.
Если внутреннюю причину нельзя раскрывать клиенту, она передаётся типизированным
вариантом конкретного union или типом `TError` модуля; логирует и скрывает её
граница Presentation.

`FluentValidation` подключён в `BuildingBlocks` для общих декораторов валидации
и extension-методов преобразования ошибок. `ValidationFailed` — только вариант
`PipelineError`; он не может быть вариантом бизнес-union. Другие внешние
зависимости в `BuildingBlocks` без отдельного решения не добавляются.

### Какой результат выбрать

| Ситуация | Решение |
|---|---|
| Обычная операция: один успешный результат и ожидаемый отказ | `Result<TValue, OperationError>`; код — константа модуля |
| Любая команда или запрос CQRS (валидируемая и невалидируемая) | внешний `IPipeline<TRequest, Result<TResult, PipelineError>>`; бизнес-обработчик возвращает только `TResult`; авторизация выполняется всегда, `ValidationDecorator` — только при наличии валидатора |
| Нужен типизированный отказ внутри бизнес-результата | `Result<TValue, TError>` с типом ошибки модуля или конкретный бизнес-union |
| Операция без успешного значения | `Result<Unit, OperationError>` |
| Несколько семантически разных исходов: разные данные, реакции или статус, важна закрытость набора | конкретный `public readonly union`; кейсы по умолчанию вкладываются в него |

Типизированный `Result<TValue, TError>` — тот же generic-примитив, а не второй
API. `TValue` и `TError` должны быть различимы: не используйте
`Result<string, string>`. `TError` не является исключением, `object`, HTTP-статусом
или другим `Result`.

Конкретный union — точечный инструмент, а не шаблон на каждый метод. Сейчас
он оправдан там, где исходов несколько и они действительно разные:
`InitialSetupResult(User, SetupAlreadyInitialized, InitialSetupFailed)` и
`InitialSetupFailureReason` в `IInitialSetupService.cs`;
`SelfRegistrationResult(User, SelfRegistrationResult.SetupRequired,
RegistrationConflict, RegistrationRoleUnavailable)` и
`AdministrativeUserCreationResult(User,
AdministrativeUserCreationResult.Forbidden, RegistrationConflict,
RegistrationRoleUnavailable)` в `IUserRegistrationService.cs`;
`GetCurrentUserResult(UserDto, GetCurrentUserResult.Unauthenticated,
GetCurrentUserResult.ProfileUnavailable)` в `GetCurrentUserQuery.cs`;
`SetupResult(UserDto, SetupAlreadyInitialized, InitialSetupFailed)`
в `SetupCommand.cs`;
`RegisterResult(UserDto, RegisterResult.SetupRequired, RegistrationConflict,
RegistrationRoleUnavailable)` в `RegisterCommand.cs`;
`CreateUserResult(UserDto, CreateUserResult.Unauthenticated,
CreateUserResult.Forbidden, RegistrationConflict,
RegistrationRoleUnavailable)` в `CreateUserCommand.cs`;
`LoginResult(LoginResult.Authenticated, LoginResult.InvalidCredentials)`
в `LoginCommand.cs`; `SessionIssueResult(SessionIssueResult.Issued,
SessionIssueResult.CredentialsChanged)` в `ISessionIssuer.cs`.

`ValidationFailed` не входит в эти бизнес-union. Внешний результат всех
команд и запросов — `Result<TResult, PipelineError>`: например,
`Result<SetupResult, PipelineError>`,
`Result<CreateUserResult, PipelineError>`,
`Result<LoginResult, PipelineError>` и
`Result<GetCurrentUserResult, PipelineError>`. Бизнес-отказ
(`SetupAlreadyInitialized`, `InitialSetupFailed`, `SetupRequired`,
`RegistrationConflict`, `RegistrationRoleUnavailable`, `Unauthenticated`,
`Forbidden`, `InvalidCredentials`) остаётся вариантом бизнес-union внутри
успешной ветки внешнего `Result`; ошибки FluentValidation приходят как
вариант `PipelineError.ValidationFailed`, а отказы авторизации —
`PipelineError.Unauthenticated`/`PipelineError.Forbidden`. Обратите
внимание: бизнес-варианты `CreateUserResult.Unauthenticated`/`Forbidden` и
`GetCurrentUserResult.Unauthenticated` — это не `PipelineError`, а
поздние/внутренние отказы handler-а/порта.

Простые операции с успехом и одним отказом не получают собственный
`...Result`: `User.Create`, `Role.Create`, `Session.Create` и `Session.Revoke`
возвращают `Result<T, OperationError>`. Новые конкретные union не заводятся
по привычке и существующие не переписываются механически: упрощение —
отдельная согласованная задача. `Outcome` с третьим слотом валидации,
`Ok<T>`/`Err<E>`, `AppResult<T>`, `IsSuccess`-обёртки и `using static` для
результатов не вводятся.

`ISessionValidator.ValidateAsync` возвращает штатный
`Result<ValidatedSession, OperationError>` с кодом
`IdentityErrorCodes.InvalidSession` (`identity.invalid_session`), а не
отдельный union: у операции один безопасный отказ. `ValidatedSession`
содержит проверенные `UserId`, `SessionId` и актуальную `Role`. `ISessionIssuer.IssueAsync` возвращает
конкретный `SessionIssueResult`: успешный `Issued(Token, ExpiresAtUtc)` или
`CredentialsChanged`; сырой токен не входит в `ToString()` ни `Issued`, ни
`LoginResult.Authenticated`.

### Ожидаемый исход или исключение

- Ожидаемый бизнес-исход (нарушение доменного правила, «уже инициализировано»,
  «не найдено», конфликт, отказ шага сценария) возвращается вариантом `Result`
  или конкретного бизнес-union.
- Ошибка входных данных FluentValidation возвращается вариантом
  `PipelineError.ValidationFailed` из `ValidationDecorator`; исключения для
  неё не бросаются, и в бизнес-union она не попадает. Отказы системной
  авторизации возвращаются `PipelineError.Unauthenticated`/`Forbidden` из
  `AuthorizationDecorator` и также не входят в бизнес-union.
- Технические сбои БД/EF/сети/файлов, `OperationCanceledException`, ошибки
  DI/конфигурации, `null` в обязательном аргументе, неизвестное значение enum
  от внутреннего кода, повреждённые данные и невозможный по контракту исход
  остаются стандартными исключениями BCL. Собственный доменный класс
  исключений не заводится.
- Порты-репозитории могут вернуть `null` как «сырая запись не найдена»;
  Application превращает это в ожидаемый исход. Ловить технические исключения
  и исключения бизнес-логики ради ветвления запрещено.

### Размещение

Общие generic-типы и extension-методы лежат в
`src/BuildingBlocks/Anonymizer.BuildingBlocks/Results` (включая `PipelineError`,
`Unauthenticated` и `Forbidden`). Общие контракты системной авторизации
(`IPermissionChecker`, атрибуты, `AuthorizationPolicy`,
`AuthorizationPolicyResolver`) лежат в `Authorization/`. Единый контракт
выполнения `IPipeline<TRequest, TResponse>` лежит в `Pipeline/`, типизированные
адаптеры handler-ов — в `Pipeline/Adapters`, общие декораторы — в
`Pipeline/Decorators`, централизованная регистрация Microsoft DI — в
`DependencyInjection/PipelineServiceCollectionExtensions.cs`. Валидаторы
конкретных команд и запросов, константы и карты разрешений, и общие доменные
правила остаются в модуле; `BuildingBlocks` не знает модулей и их permissions.
Конкретный union
объявляется отдельным верхнеуровневым `public readonly union` в том же файле,
что и владелец (сущность, команда, запрос или интерфейс порта). Общие кейсы
нескольких union объявляются рядом с основным union как обычные
верхнеуровневые `sealed record` и переиспользуются; успешные сущности и DTO
переиспользуются, а не оборачиваются лишним названием.

Все объявления получают русскую XML-документацию; внутри методов с телом
остаются обычные поясняющие комментарии `//`.

### Чтение результата

В рабочем коде `Result<TValue, TError>` и любой конкретный union читаются
только **исчерпывающим `switch` expression напрямую по результату** или по
типизированной переменной результата. Каждый вариант называется явно в своей
ветке и получает типизированную переменную:

```csharp
return result switch
{
    User user => BuildDto(user),
    OperationError error => LogAndHide(error)
};
```

Ветка, невозможная по контракту на этом слое, всё равно называется явно и
бросает стандартное исключение с безопасным сообщением. Запрещены
`.Value is`, касты `(Вариант)result.Value`, `switch` по `.Value`,
`switch`-statement по union, цепочки `if/else` по вариантам, ветки `_`, `var`
или `default` в union-switch, `IsSuccess`/`IsFailure`-обёртки и защитные
throw «неизвестный вариант» после частичных проверок. Правила чтения enum
внутри отдельного маппинга (`_` для неизвестного значения enum) не относятся
к чтению union.

Добавление нового типа-варианта в конкретный union ломает сборку во всех
неполных `switch` expression (`CS8509`; предупреждения в проекте — ошибки).
Новый строковый `OperationError.Code` или член enum компилятор так не
проверит: обновляйте явные маппинги, HTTP-границу и тесты.

У любой операции CQRS чтение двухуровневое. Сначала исчерпывающе читается
внешний `Result<TResult, PipelineError>`: ветка `PipelineError` разбирает
`ValidationFailed`, `Unauthenticated` и `Forbidden`; в успешной ветке
находится бизнес-результат, который при необходимости читается как
бизнес-union:

```csharp
return result switch
{
    PipelineError error => error switch
    {
        ValidationFailed failed => MapValidationProblem(failed),
        Unauthenticated => MapUnauthenticated(),
        Forbidden => MapForbidden()
    },
    LoginResult business => business switch
    {
        LoginResult.Authenticated authenticated => IssueCookie(authenticated),
        LoginResult.InvalidCredentials => MapInvalidCredentials()
    }
};
```

`AuthorizationDecorator` не разбирает бизнес-результат: при успешной проверке
он возвращает результат следующего `IPipeline` без изменений, а при отказе
создаёт `PipelineError.Unauthenticated` или `PipelineError.Forbidden`.
`ValidationDecorator` не разбирает бизнес-результат: при успешной проверке он
возвращает результат следующего `IPipeline` без изменений, а при ошибках
создаёт `PipelineError.ValidationFailed` штатным `ToValidationFailed()`.
`CommandHandlerAdapter` и `QueryHandlerAdapter` — единственное место, где
бизнес-результат становится успешным вариантом внешнего `Result`.

### Тесты и границы

- В тестах один тест проверяет один ожидаемый вариант через
  `Assert.IsType<TExpected>(result.Value)` и затем его данные. Для внешнего
  `Result<LoginResult, PipelineError>` сначала проверяется внешний вариант
  (`PipelineError` либо `LoginResult`), затем при необходимости —
  `Assert.IsType<LoginResult.Authenticated>(business.Value)`. `IsType` по
  `.Value` допустим в тестах; ветвление `if (result.Value is ...)` в рабочем
  коде и тестах запрещено. Покрывайте все варианты, значимые коды ошибок и
  сообщения; не ослабляйте тесты ради сборки.
- HTTP/Presentation: не возвращайте union (включая `Result`) напрямую из
  Minimal API или в JSON. Граница делает явный `switch`, возвращает `IResult`
  или безопасный DTO. Для общего ответа на `PipelineError` используйте
  [`ToProblem()`](../src/BuildingBlocks/README.md#ошибки-конвейера-в-http).
  Бизнес-отказы обрабатывает модуль согласно контракту операции. Например,
  конфликт может соответствовать `409`. Внутренние причины логируйте без
  персональных данных. Одинаковые для клиента причины дают одинаковый ответ.
- БД и EF: хранятся явные поля, сущности и DTO, не union.
- Другие модули видят только `*.Contracts` с явными типами; протаскивать
  доменные union или generic-результат в межмодульный контракт без отдельного
  решения нельзя.

## IPipeline, адаптеры и декораторы

Единый публичный контракт выполнения команды или запроса — только
`IPipeline<in TRequest, TResponse>` с методом
`Task<TResponse> ExecuteAsync(TRequest request, CancellationToken cancellationToken)`.
Существующие `ICommand<TResult>`, `ICommandHandler<TCommand, TResult>`,
`IQuery<TResult>` и `IQueryHandler<TQuery, TResult>` не меняются:
бизнес-обработчики возвращают только бизнес-результат.

- Любая команда или запрос снаружи имеет
  `IPipeline<TRequest, Result<TResult, PipelineError>>` — и валидируемая, и
  невалидируемая. Два адаптера, `CommandHandlerAdapter` и
  `QueryHandlerAdapter`, вызывают `ICommandHandler`/`IQueryHandler` и помещают
  бизнес-результат в успешную ветку внешнего `Result`. Прежние
  `ValidatedCommandHandlerAdapter`/`ValidatedQueryHandlerAdapter` и внешний
  `Result<TResult, ValidationFailed>` как отдельный контракт удалены.
- Единый `ValidationDecorator<TRequest, TResult>` реализует
  `IPipeline<TRequest, Result<TResult, PipelineError>>` и не имеет
  ограничений command/query. Он передаёт тот же запрос и `CancellationToken`
  каждому `IValidator<TRequest>`; все валидаторы выполняются последовательно,
  ошибки агрегируются в порядке регистрации. При ошибках следующий этап не
  вызывается, возвращается `PipelineError.ValidationFailed`; технические
  исключения и отмена пробрасываются без перехвата. Ноль валидаторов —
  `InvalidOperationException` при создании декоратора. Операции без валидации
  регистрируются без `ValidationDecorator`.
- `AuthorizationDecorator<TRequest, TResult>` реализует тот же внешний контракт
  и находится снаружи `ValidationDecorator` и адаптера. Каждая внешняя команда
  или запрос явно объявляет политику атрибутом `[AllowAnonymous]`,
  `[RequireAuthentication]` или `[RequirePermission(...)]` на типе; отсутствие
  атрибута, конфликт атрибутов и пустое имя — ошибка конфигурации, а не
  открытый доступ. Атрибуты не наследуются. Для защищённой политики
  отсутствие зарегистрированного `IPermissionChecker` — ошибка конфигурации;
  для анонимной политики checker может быть `null` и не вызывается. Отказы:
  `PipelineError.Unauthenticated` (нет полного доверенного контекста),
  `PipelineError.Forbidden` (нет системного разрешения). Валидаторы и
  handler при отказе не вызываются. Подробнее —
  [docs/AUTHORIZATION.md](AUTHORIZATION.md).
- Любой внешний декоратор, включая будущие логирование и метрики, реализует
  общий `IPipeline<TRequest, TResponse>` и оборачивает `next` того же типа.
  Он не зависит от бизнес-результата: для всех CQRS-сценариев `TResponse`
  равен `Result<TResult, PipelineError>`.
- `AuthorizationDecorator` всегда снаружи `ValidationDecorator` (если она есть)
  и адаптера. Внешние декораторы применяются через необязательный параметр
  `decorate` регистрации; при `decorate` и валидации порядок выполнения:
  `Logging → Metrics → Authorization → Validation → Adapter → Handler`
  (`Logging`/`Metrics` — будущие). Без валидатора:
  `Authorization → Adapter → Handler`. Изменение бизнес-обработчиков и
  декораторов для добавления нового внешнего слоя не требуется.
- `AddCommandPipeline`, `AddQueryPipeline`, `AddValidatedCommandPipeline`,
  `AddValidatedQueryPipeline`, `AddCommandValidator`, `AddQueryValidator`
  находятся в `BuildingBlocks.DependencyInjection` и используют только
  стандартный Microsoft.Extensions.DependencyInjection. Единственное
  применение рефлексии в этом процессе — чтение атрибутов типа запроса.
  Сканирование сборок, `static abstract`, `dynamic`, небезопасные приведения
  и фабрики преобразования ошибок на команду запрещены. Политика строится при
  регистрации через `AuthorizationPolicyResolver.Resolve<T>()` до
  изменения коллекции сервисов.
- Регистрация скрывает `THandler` под keyed-сервисом с приватным ключом и
  публикует только финальный `IPipeline<TRequest, TResponse>`. Внутренние
  обработчики, адаптеры, `AuthorizationDecorator` и `ValidationDecorator`
  нельзя получить как обычные сервисы. Повторная или смешанная регистрация
  одного сценария (включая старые контракты с `ValidationFailed` или прямым
  `TResult`) — явная
  `InvalidOperationException`. Обработчики, адаптеры, валидаторы и конвейеры —
  scoped; `TimeProvider` регистрируется singleton через `TryAddSingleton`.
- Системные разрешения принадлежат модулю: константы (`IdentityPermissions`),
  неизменяемая карта ролей (`RolePermissions`) и реализация
  `IPermissionChecker` (`PermissionChecker`, scoped) живут в Identity.
  Неизвестное, пустое или набранное в другом регистре разрешение не
  разрешается никому, включая `Admin`; `User` не получает административных
  прав. Предварительная проверка по доверенным claims не отменяет актуальную
  проверку в транзакции владельца для критичных изменений полномочий.
  [Добавление разрешения в Identity](../src/Modules/Identity/docs/AUTHORIZATION.md#добавление-сценария)
  и [модель прав на ресурсы](AUTHORIZATION.md) описаны отдельно.
- `IIdentityUnitOfWork` — локальный модульный порт сохранения Identity, а не
  общий UnitOfWork. Он содержит только `SaveChangesAsync`: в `Identity` это
  тонкая обёртка над `IdentityDbContext.SaveChangesAsync`. Методы конкретных
  бизнес-сценариев («сохранить вход», «выпустить сессию» и подобные) в
  единицу работы не добавляются. Транзакция, `FOR SHARE` по строке владельца, проверка
  `SecurityStamp`, добавление сессии через `ISessionRepository.AddAsync`,
  сохранение через `IIdentityUnitOfWork.SaveChangesAsync` и `CommitAsync`
  находятся в инфраструктурном `SessionIssuer`.
- `LoginCommandHandler` зависит ровно от трёх портов: `IUserRepository`,
  `IPasswordVerifier` и `ISessionIssuer`. Генерация токена, хеширование,
  создание `Session`, срок жизни, транзакция и проверка конкурентной смены
  учётных данных остаются в инфраструктуре за `ISessionIssuer`; обработчик не
  знает `TimeProvider`, срок жизни сессии, `DbContext` и HTTP.

## Модули и зависимости

- Бэкенд организован по `src/Modules/<Модуль>`, а не по глобальным слоям.
- Модуль публикует только `*.Contracts`. Другие модули не видят его
  `Domain`, `Application`, `Infrastructure` и `Presentation`.
- У каждого модуля своя схема PostgreSQL, миграции и `DbContext` (если он
  использует EF Core). Чужие таблицы и общий `DbContext` запрещены.
- Связь модулей — контракт или задание через `Jobs.Contracts`. Ссылки на
  чужие доменные типы и сборки реализации запрещены.
- Общего UnitOfWork между модулями нет. Модуль сохраняет изменения и при
  необходимости открывает явную транзакцию средствами своего доступа к данным
  (`DbContext` для EF Core); прямые запросы в чужие таблицы запрещены.
  Межмодульная согласованность при необходимости строится через контракты,
  события, Outbox и Inbox, а не через общую транзакцию разных ORM.
- `BuildingBlocks` содержит только технические примитивы: CQRS-контракты,
  `IPipeline`, типизированные адаптеры handler-ов, общие декораторы
  (`AuthorizationDecorator`, `ValidationDecorator`), общие контракты системной
  авторизации (`IPermissionChecker`, атрибуты, `AuthorizationPolicy`,
  `AuthorizationPolicyResolver`) и типы результатов (`Result<TValue, TError>`,
  `OperationError`, `Unit`, `ValidationFailed`, `FieldError`,
  `ValidationFailedExtensions`, `PipelineError`, `Unauthenticated`,
  `Forbidden`). Доменные типы, коды и правила, константы и карты разрешений
  модулей, конкретные адаптеры инфраструктуры и универсальные репозитории
  туда не кладутся. Ресурсная бизнес-логика будущих `Projects`/`Documents`
  (проектные роли, владельцы, ACL, проверки объектов) в `BuildingBlocks` не
  переносится.
- `Web.Api`, `Worker`, `Migrator` — тонкие хосты без бизнес-логики.
- CQRS-lite внутри модуля: команды и запросы разделены, MediatR и
  рефлексивные диспетчеры не используются. Сквозные механизмы подключаются
  только общими `IPipeline`-декораторами в `BuildingBlocks`; новые модули и
  сценарии обязаны регистрироваться через тот же Pipeline.
- Базовый ORM — EF Core + Npgsql. Обычные чтения, вставки, изменения и
  удаления выполняются через EF Core; явный параметризованный SQL допустим
  только там, где необходима специальная транзакционная блокировка.
  Схема изменяется миграциями EF Core.
  Dapper допустим только после бенчмарка для конкретного горячего пути.
- Новые NuGet-пакеты добавляются осознанно и с одобрения мейнтейнера.
- У каждого модуля есть короткий `README.md`; при изменении границ,
  контрактов или схемы он обновляется в том же изменении. У реализованного
  модуля `README.md` служит навигацией, а подробная документация по
  архитектуре и сценариям лежит в `docs/` модуля. README слоёв по умолчанию
  не ведутся.

### Документация, данные и эволюция модуля

Эти правила обязательны для агентов и проверяются на ревью:

- **Документация модуля.** Каждый реализованный модуль имеет `README.md` с
  навигацией и подробную документацию в `docs/`: архитектура и слои,
  сценарии, аутентификация, авторизация, модель данных, карта классов и тесты. При
  изменении архитектуры, зависимостей или поведения агент обязан
  актуализировать соответствующую документацию модуля в том же изменении.
  Пример Identity — `src/Modules/Identity/README.md` и
  `src/Modules/Identity/docs/*.md`.
- **Соответствие коду.** Карта классов, диаграммы и README соответствуют
  фактическому коду. Описание целевой архитектуры явно помечается как план;
  устаревшие утверждения о текущем состоянии заменяются, а не остаются рядом
  с новыми.
- **Единица работы.** `IUnitOfWork` модуля не содержит методов конкретных
  бизнес-сценариев. В Identity `IIdentityUnitOfWork` умеет только
  `SaveChangesAsync`; «сохранить вход», «выпустить сессию» и т. п. — не
  методы единицы работы. Транзакции, блокировки и проверки конкурентности
  выполняет инфраструктурный сервис сценария.
- **Изменение сущностей в EF Core.** Отслеживаемую сущность изменяют через
  доменный метод (например, `Session.Revoke`), после чего вызывают
  сохранение (`IIdentityUnitOfWork.SaveChangesAsync`). Присваивание полей в
  обход домена и `Update(entity)` для сценариев изменения не используются:
  репозиторий `FindByIdAsync` возвращает отслеживаемую сущность именно для
  этого.
- **Чтение в EF Core.** Запросы чтения избегают ненужного отслеживания:
  `AsNoTracking()` и/или проекции только необходимых полей. Отслеживание
  оправдано, когда сущность будет изменена доменным методом и сохранена;
  для проверки, отображения и DTO оно не нужно.
- **Группировка по назначению.** Общие компоненты модуля группируются по
  назначению (`Users/Creation`, `Users/Profiles`,
  `Abstractions/Authentication`, `Abstractions/Persistence`,
  `Abstractions/Services`, `Sessions`), а не складываются в один общий
  каталог. Бесконтрольно разрастающиеся `Common` и `Helpers` не создаются:
  если каталог перестал выражать одну тему, компоненты перегруппируются.
- **Обратная совместимость правил.** При усилении правил создания новых
  данных отдельно учитывается обратная совместимость с уже созданными
  записями. Нельзя ужесточать правило чтения/входа так, чтобы существующие
  данные перестали проверяться. Пример — `PasswordPolicy`: создание требует
  12–128 символов, а вход допускает любой непустой пароль до 128 символов,
  чтобы ранее созданные короткие пароли доходили до проверки хеша; устаревший
  хеш (`SuccessRehashNeeded`) подтверждает вход, но не обновляется неявно.
- **Оптимизации по измерению.** Оптимизация производительности выполняется
  только после измерения: BenchmarkDotNet или нагрузочный тест, базовая
  линия, одинаковый стенд и корпус, сравнение до/после. Без чисел изменение
  не считается оптимизацией. Пример — выбор реализации `PersonNameRules` по
  замерам в `src/benchmarks/Anonymizer.Identity.Benchmarks` (внедрён
  `FastPath`) с описанием в README проекта.
- **Тонкие прикладные обработчики.** Прикладные обработчики остаются
  небольшими и делегируют специализированную инфраструктурную работу
  соответствующим портам: `IPasswordVerifier` — проверку и фиктивную
  проверку пароля, `ISessionIssuer` — выпуск и атомарное сохранение сессии,
  `IUserRegistrationService` — атомарную запись учётной записи,
  `ICurrentUser` — чтение идентификаторов и роли из доверенных claims;
  `ISessionValidator` — проверка токена и чтение актуальной роли для
  HTTP-обработчика аутентификации. Универсальные проверки личности
  и системных разрешений остаются в `AuthorizationDecorator`; handler не
  дублирует их и содержит только условные проверки, зависящие от состояния
  команды (например, `Users.CreateAdmin` при запросе роли `Admin`), и
  ресурсные/доменные проверки. Обработчик не открывает транзакции, не
  генерирует токены и хеши, не работает с `DbContext`, cookie и
  `HttpContext`.

## TypeScript и React

- TypeScript в режиме `strict`.
- Функциональные компоненты и хуки.
- Один компонент на файл; имя файла совпадает с именем компонента.
- Никаких захардкоженных строк интерфейса. Использовать `frontend/src/i18n/`.
- Никакого `any`, кроме изолированной границы с внешним кодом и с
  комментарием-обоснованием.
- Явные возвращаемые типы у экспортируемых функций.
- Держать компоненты сфокусированными. Выносить хук или дочерний компонент,
  когда файл перестаёт отвечать за одну вещь.
- Каждый интерактивный элемент доступен с клавиатуры и имеет видимый фокус.
- Реализовывать пустое, загрузочное, ошибочное и отключённое состояния, а не
  только успешный путь.
- Использовать токены дизайна проекта; не придумывать цвета и отступы в
  каждом компоненте.
- WebUI показывает реальный прогресс заданий из сохранённого состояния, а
  не выдуманные проценты.

## Имена

- C#: `PascalCase` для типов и членов; все константы, включая приватные
  `const`, называются в `PascalCase` без ведущего подчёркивания; `_camelCase`
  используется для приватных полей, не являющихся константами.
- TypeScript: `PascalCase` для компонентов и типов, `camelCase` для функций
  и переменных.
- Тесты: английские идентификаторы, шаблон `Method_Scenario_Expected`;
  пояснение — русским комментарием.
- Файлы: совпадают с основным типом или компонентом.
- Ветки: `feat/T-0012-short-name`, `fix/T-0031-short-name`.
- Коммиты: свободный текст по-русски, см. `CONTRIBUTING.md`.

## Ошибки и лимиты

- Ожидаемые ошибки типизированы и несут стабильный код и понятное
  человеку сообщение; в сценариях они выражаются `Result<TValue, TError>` или
  конкретными union по разделу «Результаты операций и union».
- Технические исключения не попадают в `Audit`; они логируются без PII и
  отображаются пользователю безопасным сообщением.
- У внешних входных данных есть лимиты размера, количества и времени.
- Долгие операции сообщают о прогрессе и уважают отмену.
- Если обязательная зависимость безопасности недоступна, система
  отказывает (fail closed).
- Частичный сбой не скрывается. Если что-то не обработано или не заменено,
  об этом сообщается.

## Файлы и структура

- Держать файлы маленькими и сфокусированными. Разделять по ответственности,
  а не по количеству строк.
- Логика домена не знает про ASP.NET Core, React, PostgreSQL, MinIO и
  файловую систему.
- Адаптеры форматов не знают про ревью и интерфейс.
- Интерфейс не знает про XML и схему БД.
- Никаких спекулятивных абстракций. Добавлять интерфейс, когда есть вторая
  реальная реализация или граница для теста.

## Тестирование и бенчмарки

- Писать падающий тест до поведения, которое можно протестировать.
- Не ослаблять и не удалять тесты, чтобы набор прошёл.
- Предпочитать тесты поведения тестам реализации.
- Использовать фейки на портах; не мокать структуры данных.
- Golden-файлы ревьюятся как код.
- Баг-репорт получает фикстуру, воспроизводящую его.
- Оптимизировать только после замера. Для горячих путей нужна базовая
  линия BenchmarkDotNet или нагрузочного теста и сравнение на одинаковом
  стенде и корпусе. Бенчмарки лежат в `src/benchmarks/<Проект>` и имеют
  `README.md` с вариантами, командами запуска и измеренными результатами
  (`MemoryDiagnoser`, конфигурация `Release`); результаты не выдумываются и
  не переносятся из другого стенда.

## Git и ревью

- Trunk-based development. `main` защищён.
- Одна задача на ветку и pull request. Держать изменения примерно до 400 строк.
- Коммит с красным тестом и коммит с зелёной реализацией разделяются, когда
  это практично.
- Merge делает человек. Агент не выполняет merge, не пушит и не одобряет.
- Pull request описывает, что изменилось, почему, как проверено и как
  откатить.
- Коммиты не создаются без явной команды и одобренного текста.

## Документация

- Обновлять `docs/STATUS.md`, когда меняется состояние.
- Добавлять ADR для значимых решений.
- Обновлять `docs/ARCHITECTURE.md`, когда меняются границы модулей или поток
  данных.
- Не добавлять новый файл документации, если достаточно раздела в
  существующем. README модуля обязателен и краток как навигация; подробности
  по архитектуре и сценариям ведутся в `docs/` модуля.
- У реализованного модуля есть и README с навигацией, и подробная документация
  по архитектуре и сценариям. При изменении архитектуры, зависимостей или
  поведения агент актуализирует соответствующую документацию модуля в том же
  изменении.
- Карта классов и диаграммы должны соответствовать фактическому коду. Если
  тип переехал или изменился контракт, обновляются карта кода, документация
  модуля и затронутые ADR/статус; целевое и реализованное состояние явно
  различаются.
