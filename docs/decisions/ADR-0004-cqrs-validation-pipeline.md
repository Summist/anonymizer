# ADR-0004: Единый IPipeline, типизированные адаптеры и декораторы CQRS

**Статус:** принято
**Дата:** 2026-12-26
**Дополнено:** 2026-12-27

> **Дополнение от 2026-12-26.** После первых сценариев Setup/Login в Identity
> добавлены самостоятельная регистрация `Register` и административное создание
> `CreateUser`; они используют тот же `IPipeline`, `ValidationDecorator` и
> общий валидатор. История ниже сохранена, актуальные дополнения — в разделах
> 5–7 и «Последствиях».
>
> **Дополнение от 2026-12-27 (T-0006): системная авторизация и единый
> `PipelineError`.** [ADR-0005](ADR-0005-authorization-and-permissions.md)
> заменяет внешний результат `Result<TResult, ValidationFailed>` и операции
> без `Result` единым `IPipeline<TRequest, Result<TResult, PipelineError>>`
> для всех команд и запросов, оставляет два адаптера
> (`CommandHandlerAdapter`, `QueryHandlerAdapter`) и добавляет
> `AuthorizationDecorator` снаружи `ValidationDecorator`. `ValidationFailed`
> становится вариантом `PipelineError`. Исторические разделы и текстовая
> диаграмма потока ниже сохранены как история; что именно заменено —
> перечислено в разделе «Дополнение от 2026-12-27» в конце документа.

## Контекст

Первые сценарии Identity (`Setup`, `Login`) вручную вызывали `IValidator<T>` внутри
бизнес-обработчиков и возвращали `ValidationFailed` вариантом бизнес-union. Это
смешивало бизнес-исходы с ошибками входного формата, дублировало техническую
обвязку в каждом handler-е и не давало единого места для логирования, метрик и
других сквозных механизмов. Попытка ввести отдельные `IValidatedCommandHandler` и
`IValidatedQueryHandler` также разделяла обработчики на два несовместимых вида и
затрудняла подключение общих декораторов.

Требовалось:

- сохранить существующие CQRS-контракты и независимость бизнес-обработчиков от
  валидации и логирования;
- для валидируемой операции снаружи возвращать `Result<TResult, ValidationFailed>`,
  а бизнес-обработчик оставить с бизнес-результатом `TResult`;
- обеспечить строгую типобезопасность без `static abstract`, `dynamic`, рефлексии
  во время выполнения, небезопасных приведений, фабрик преобразования ошибок на
  каждую команду и исключений для ожидаемых ошибок валидации;
- не оборачивать операции без валидации лишним `Result<..., ValidationFailed>`;
- централизованно регистрировать сценарии через стандартный
  Microsoft.Extensions.DependencyInjection и исключить случайный обход валидации.

## Решение

### 1. Единый контракт выполнения

В `BuildingBlocks.Pipeline` введён единственный контракт:

```csharp
public interface IPipeline<in TRequest, TResponse>
{
    Task<TResponse> ExecuteAsync(TRequest request, CancellationToken cancellationToken);
}
```

Существующие `ICommand<TResult>`, `ICommandHandler<TCommand, TResult>`,
`IQuery<TResult>` и `IQueryHandler<TQuery, TResult>` не изменены. Бизнес-обработчик
возвращает `Task<TResult>` и не содержит FluentValidation.

Поток выполнения:

```text
Endpoint / вызывающий код
  → IPipeline<TRequest, TResponse>
      → LoggingDecorator (будущее)
          → MetricsDecorator (будущее)
              → ValidationDecorator
                  → HandlerAdapter
                      → ICommandHandler / IQueryHandler
```

Все декораторы реализуют один `IPipeline<TRequest, TResponse>` и оборачивают
следующий этап того же типа. Внешний декоратор не знает, валидируемый ли это
сценарий: его `TResponse` — либо `Result<TResult, ValidationFailed>`, либо
непосредственно бизнес-результат.

### 2. Типизированные адаптеры

В `BuildingBlocks.Pipeline.Adapters` объявлены четыре тонких адаптера:

- `CommandHandlerAdapter<TCommand, TResult>` и `QueryHandlerAdapter<TQuery, TResult>`
  реализуют `IPipeline<TCommand, TResult>` / `IPipeline<TQuery, TResult>` для
  невалидируемых операций и возвращают результат handler-а напрямую;
- `ValidatedCommandHandlerAdapter<TCommand, TResult>` и
  `ValidatedQueryHandlerAdapter<TQuery, TResult>` реализуют
  `IPipeline<TCommand, Result<TResult, ValidationFailed>>` и
  `IPipeline<TQuery, Result<TResult, ValidationFailed>>`; они вызывают
  бизнес-обработчик и штатным неявным преобразованием union помещают его
  результат в успешный внешний вариант.

Адаптер не создаёт `ValidationFailed`: бизнес-отказы (`SetupAlreadyInitialized`,
`InvalidCredentials` и т. п.) остаются вариантами внутри `TResult`, а технические
исключения и отмена не перехватываются. Никаких фабрик преобразования ошибок или
небезопасных приведений не требуется.

### 3. Один ValidationDecorator для команд и запросов

`ValidationDecorator<TRequest, TResult>` реализует
`IPipeline<TRequest, Result<TResult, ValidationFailed>>` и не имеет ограничений
`ICommand`/`IQuery`. Он принимает следующий `IPipeline` того же типа и коллекцию
`IEnumerable<IValidator<TRequest>>`.

- Все валидаторы вызываются последовательно с исходным запросом и одним
  `CancellationToken`. Отмена проверяется перед каждым валидатором и после
  последнего. При одновременной отмене и ошибках полей приоритет имеет отмена.
- Ошибки всех валидаторов агрегируются в порядке регистрации и преобразуются в
  `ValidationFailed` существующим `ToValidationFailed()`; следующий этап при
  ошибках не вызывается.
- Успех возвращает результат следующего этапа без изменений.
- Ноль валидаторов — `InvalidOperationException` при создании декоратора
  (fail-closed): валидируемая операция не должна молча выполниться без проверок.
- `null` запроса → `ArgumentNullException`; предотменённый токен →
  `OperationCanceledException` до валидаторов и следующего этапа.
- Технические исключения и отмена не перехватываются и не подменяются
  `ValidationFailed`.

`IValidatedCommandHandler` и `IValidatedQueryHandler` не вводятся.

### 4. Централизованная регистрация и защита от обхода

`BuildingBlocks.DependencyInjection.PipelineServiceCollectionExtensions` содержит
generic-методы `AddCommandPipeline`, `AddQueryPipeline`,
`AddValidatedCommandPipeline`, `AddValidatedQueryPipeline`,
`AddCommandValidator` и `AddQueryValidator`.

- `THandler` регистрируется keyed scoped с приватным ключом, созданным внутри
  generic-хелпера, и не доступен как обычный `ICommandHandler`/`IQueryHandler` или
  конкретный тип через контейнер.
- Наружу регистрируется только финальный scoped `IPipeline<TRequest, TResponse>`;
  его фабрика собирает адаптер, при необходимости `ValidationDecorator` и
  применяет необязательный `decorate` для внешних декораторов.
- Регистрация обходится без сканирования сборок и рефлексии. В .NET 11
  `Microsoft.Extensions.DependencyInjection.Abstractions` входит в `Microsoft.NETCore.App`.
- Обработчики, адаптеры, валидаторы и конвейеры — scoped. `TimeProvider`
  регистрируется через `TryAddSingleton(TimeProvider.System)`.
- `AddCommandValidator`/`AddQueryValidator` добавляют разные типы валидаторов в
  порядке регистрации без дублирования одного типа реализации.
- Повторная или смешанная регистрация одного сценария, уже существующая
  публичная регистрация `ICommandHandler`/`IQueryHandler` этого сценария или
  регистрация того же класса handler-а под другим сервисным типом отклоняются
  `InvalidOperationException` на этапе регистрации без изменения коллекции.
- Внешние декораторы добавляются явной вложенностью в `decorate`:
  `Logging → Metrics → Validation → Adapter → Handler`. Они не меняют
  бизнес-обработчики, адаптеры и `ValidationDecorator`.

### 5. Внешний и внутренний результаты

- Для валидируемых `Setup` и `Login` внешний контракт —
  `IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>` и
  `IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>`.
- `SetupResult(UserDto, SetupAlreadyInitialized, InitialSetupFailed)` и
  `LoginResult(LoginResult.Authenticated, LoginResult.InvalidCredentials)` больше
  не содержат `ValidationFailed`.
- `Register` и `CreateUser` устроены так же: внешние контракты —
  `IPipeline<RegisterCommand, Result<RegisterResult, ValidationFailed>>` и
  `IPipeline<CreateUserCommand, Result<CreateUserResult, ValidationFailed>>`.
  `RegisterResult(UserDto, RegisterResult.SetupRequired, RegistrationConflict,
  RegistrationRoleUnavailable)` и `CreateUserResult(UserDto,
  CreateUserResult.Unauthenticated, CreateUserResult.Forbidden,
  RegistrationConflict, RegistrationRoleUnavailable)` не содержат
  `ValidationFailed`. Общие маркеры `RegistrationConflict` и
  `RegistrationRoleUnavailable` лежат в `Application/Common` отдельными
  файлами и переиспользуются обоими union и портом.
- Вспомогательные union порта `IUserRegistrationService` —
  `SelfRegistrationResult(User, SetupRequired, RegistrationConflict,
  RegistrationRoleUnavailable)` и `AdministrativeUserCreationResult(User,
  Forbidden, RegistrationConflict, RegistrationRoleUnavailable)` — объявлены
  рядом с портом в `Application/Abstractions`. Бизнес-обработчики
  исчерпывающе переводят их в union команд; `ValidationFailed` в них нет.
- `GetCurrentUserQuery` не валидируется: его контракт —
  `IPipeline<GetCurrentUserQuery, GetCurrentUserResult>` без внешней обёртки и
  без `ValidationDecorator`; используется обычный адаптер.
- Чтение результата двухуровневое: сначала внешний `Result` исчерпывающим
  `switch`, затем в успешной ветке — бизнес-union. В тестах допустим
  `Assert.IsType<T>` по одному ожидаемому варианту за проверку.

### 6. Identity и общие правила профиля

- `SetupCommandHandler` зависит от `IInitialSetupService` и `TimeProvider`,
  возвращает `SetupResult`; `LoginCommandHandler` зависит от `IUserRepository`,
  `IPasswordVerifier`, `ISessionTokenService`, `ISessionRepository`,
  `IIdentityUnitOfWork` и `TimeProvider`, возвращает `LoginResult`.
  `IIdentityUnitOfWork` сохранён без изменений и вызывается после подготовки
  сессии.
- `RegisterCommandHandler` зависит от `IUserRegistrationService` и
  `TimeProvider`, `CreateUserCommandHandler` — от `IUserRegistrationService`,
  `ICurrentUser` и `TimeProvider`; конкретные адаптеры и транзакции скрыты за
  портом `IUserRegistrationService`. Оба обработчика возвращают бизнес-union и
  не содержат FluentValidation.
- Валидаторы команд остаются в Application и используют общие доменные правила
  `EmailRules`, `UsernameRules`, `PersonNameRules`, `PasswordPolicy`. Правила не
  зависят от FluentValidation и применяются также доменом, EF-конфигурацией и
  опциями Identity.
- `UserProfileMapper` — единая точка проверки и нормализации сохранённого
  профиля и ролей для Setup, Login и GetCurrentUser. Он возвращает
  `Result<UserDto, UserProfileViolation>`; сценарии переводят нарушение в свои
  бизнес-исходы с безопасными внутренними причинами. Пробельное отчество
  нормализуется в `null` одинаково во всех сценариях.
- `InitialSetupService` проверяет наличие роли `Admin` по `NormalizedName`
  внутри транзакции после успешного `User.Create`/`UserManager.CreateAsync` и
  до `AddToRoleAsync`; при отсутствии роли транзакция откатывается.
  Широкий `catch (InvalidOperationException)` удалён, технические исключения
  не маскируются бизнес-отказом. Приоритет доменной ошибки профиля и
  `UserCreationFailed` сохранён. Совпадения `NormalizedName` недостаточно.
  Исходное имя проверяет `UserRoleExtensions.TryParseRoleName`, как и при
  чтении профиля. Ожидается именно `Admin`. При расхождении настройка
  возвращает `RoleAssignmentFailed` и откатывает создание пользователя,
  чтобы после исправления роли можно было повторить настройку.

### 7. Самостоятельная регистрация и административное создание (дополнение от 2026-12-26)

- **Общая нормализация и валидация.** `UserAccountInput` — абстрактный базовый
  тип `SetupCommand`, `RegisterCommand` и `CreateUserCommand`; он нормализует
  email, username, ФИО и необязательное отчество и не обрезает пароль.
  `UserCreationValidator<TCommand>` содержит общие правила и сообщения
  FluentValidation; `SetupCommandValidator` и `RegisterCommandValidator` только
  наследуют их, `CreateUserCommandValidator` добавляет правило известной роли
  через `UserRoleExtensions.TryGetRoleName`. Нормативные правила и сообщения
  не менялись; `RegisterCommand` роли не содержит, `CreateUserCommand`
  принимает роль перед необязательным отчеством.
- **Порт и инфраструктура.** `IUserRegistrationService` объявляет
  `RegisterAsync(UserAccountInput, DateTimeOffset, CancellationToken)` и
  `CreateAsAdministratorAsync(Guid, UserAccountInput, UserRole, DateTimeOffset,
  CancellationToken)`; результаты — `SelfRegistrationResult` и
  `AdministrativeUserCreationResult`. `UserRegistrationService` —
  production-реализация порта, регистрируется scoped в `AddIdentityModule`.
  `AddIdentityModule` также регистрирует оба новых валидируемых конвейера
  (`Register` и `CreateUser`) через `AddValidatedCommandPipeline`; их
  обработчики скрыты keyed-регистрацией.
  Оба сценария используют общий `internal UserAccountWriter`: он создаёт
  пользователя через `UserManager.CreateAsync`, ищет роль по `NormalizedName`,
  требует точного исходного имени роли (`TryParseRoleName` против
  канонического имени), назначает роль по каноническому имени и сохраняет
  изменения. Writer не владеет транзакцией, не откатывает и не очищает
  контекст и не перехватывает технические исключения. `InitialSetupService`
  переведён на этот writer с сохранением своей транзакции, табличной
  блокировки, приоритета доменной ошибки и прежних вариантов отказа.
- **Авторизация.** `CreateUserCommandHandler` до обращения к порту возвращает
  `Unauthenticated`, если `ICurrentUser.UserId` отсутствует или пуст;
  `SessionId` не проверяется. `CreateAsAdministratorAsync` в транзакции
  блокирует строку вызывающего и читает его роли. Требуются активность и
  единственная роль `Admin`, иначе возвращается `Forbidden`.
  `RegisterAsync` вызывающего не проверяет: роль всегда `User`, а до
  завершения setup возвращается `SetupRequired`.
- **Атомарность и уникальность.** Сервис фиксирует пользователя вместе с
  назначением роли. Нарушение уникальности адреса или имени даёт
  `RegistrationConflict`, отказ назначения роли — `RegistrationRoleUnavailable`.
  Отмена и технические исключения передаются вызывающему. Правила блокировок,
  отката и очистки контекста определены в
  [ADR-0002](ADR-0002-identity-local-auth.md).
- **Профиль и границы.** `UserProfileMapper.MapCreated(User, UserRole)` —
  перегрузка для только что созданной записи: она проверяет каноническое имя
  роли через `TryGetRoleName` и вызывает общее ядро `MapCore`. Сессии, cookie и
  автоматический вход не создаются; пароль хеширует только `UserManager`.
  Логирования и аудита нет. `ICurrentUser` не имеет production-реализации,
  поэтому `CreateUser` разрешается только с тестовой заменой этого порта;
  `Register` разрешается без дополнительных адаптеров. `IUserRepository`,
  порты Login/GetCurrentUser и подключение `Web.Api` остаются вне этого этапа.

## Отклонённые альтернативы

- **Ручная валидация в business handler-ах.** Дублирует обвязку, смешивает
  валидацию с бизнес-исходом и не даёт общего порядка декораторов.
- **`IValidatedCommandHandler`/`IValidatedQueryHandler`.** Разделяет handler-ы на
  несовместимые виды и требует отдельных путей регистрации и декораторов.
- **Маркеры команд со `static abstract` или фабриками преобразования.** Лишняя
  церемония на каждом сценарии; типизированные адаптеры и `IPipeline` решают
  задачу без них.
- **Один `ICommandHandler<TCommand, Result<TResult, ValidationFailed>>` для
  всех операций.** Заставляет и невалидируемые операции возвращать внешний
  `Result` и смешивает бизнес-результат с ошибками валидации.
- **MediatR, рефлексивный диспетчер, Scrutor или сканирование сборок.** Не
  нужны для явной типобезопасной регистрации; добавляют неявность и зависимости.
  Замер альтернатив автоматического сканирования остаётся отдельной задачей.
- **Транзакционный декоратор сейчас.** Обмен с БД требует отдельного решения о
  границе транзакции; `IIdentityUnitOfWork` остаётся явным модульным портом.

## Последствия

- Endpoint/вызывающий код зависит только от `IPipeline<TRequest, TResponse>`;
  бизнес-обработчики остаются простыми и тестируемыми напрямую.
- Новый валидируемый сценарий требует handler-а, валидатора и одной явной
  регистрации через `AddValidatedCommandPipeline`/`AddValidatedQueryPipeline`.
  Операция без валидации регистрируется через `AddCommandPipeline`/`AddQueryPipeline`.
- Logging, Metrics, Transaction и другие сквозные механизмы в этом этапе не
  реализованы; их точки подключения — внешние `decorate` и общий `IPipeline`.
- Реализации портов `IUserRepository`, `IPasswordVerifier`,
  `ISessionTokenService`, `ISessionRepository`, `IIdentityUnitOfWork`,
  `ICurrentUser`, `IUserProfileReader` и подключение Identity к `Web.Api`
  остаются отдельным этапом. Модуль уже регистрирует соответствующие конвейеры,
  но для разрешения Login/GetCurrentUser нужны эти адаптеры (в тестах —
  управляемые замены портов).
- `IUserRegistrationService` уже имеет production-реализацию
  `UserRegistrationService` (scoped). Поэтому `Register` разрешается из
  реального модуля, а `CreateUser` — только при наличии production- или
  тестовой реализации `ICurrentUser`; без неё административное создание через
  DI не разрешается.
- Для регистрации конвейеров в `BuildingBlocks` не потребовались новые пакеты
  или ссылка на `Microsoft.AspNetCore.App`. Выбор Scrutor и замеры сканирования
  остаются за рамками этого решения.

## Актуализация от 2026-12-26 (T-0006): три порта Login, DI и границы `ValidationFailed`

Настоящий раздел — **дополнение к истории решения, а не её переписывание**.
Решения выше о едином `IPipeline`, адаптерах, `ValidationDecorator`,
keyed-сокрытии handler-ов и `Application` без FluentValidation сохранены.
Прежние фразы о том, что `ICurrentUser` и порты входа/сессий не имеют
production-реализаций, относятся к предыдущему срезу; ниже — фактическое
состояние ветки T-0006. Полная картина — в
[ADR-0002](ADR-0002-identity-local-auth.md) и
[документации модуля Identity](../../src/Modules/Identity/Identity/README.md).

### Контракты и состав Application

- Внешние контракты не изменились:
  `IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>`,
  `IPipeline<GetCurrentUserQuery, GetCurrentUserResult>` без валидационной
  обёртки; `ValidationFailed` остаётся только внешним `TError`
  валидируемых операций и не входит в бизнес-union. Скрытые
  keyed-регистрации внутренних обработчиков сохранены.
- Каталог `Application/Common` удалён. Компоненты сгруппированы по
  назначению: `Application/Users/Creation` (`UserAccountInput`,
  `UserCreationValidator<TCommand>`, `RegistrationConflict`,
  `RegistrationRoleUnavailable`), `Application/Users/Profiles` (`UserDto`,
  `UserProfile`, `UserProfileMapper`, `UserProfileViolation`),
  `Application/Abstractions/Authentication`, `Application/Abstractions/Persistence`,
  `Application/Abstractions/Services` и `Application/Sessions`
  (`SessionLifetime.Default` = 12 часов, `SessionTokenFormat` = 43 символа
  base64url). Пути в разделах 5–7 выше, указывающие на
  `Application/Common` и `Application/Abstractions` без подкаталогов,
  заменяются этими.
- `LoginCommandHandler` теперь зависит ровно от трёх портов:
  `IUserRepository`, `IPasswordVerifier`, `ISessionIssuer`. Он возвращает
  `LoginResult` и делегирует проверку пароля, а также выпуск и атомарное
  сохранение сессии соответствующим портам. `CredentialsChanged` от
  `ISessionIssuer` переводится в
  `LoginResult.InvalidCredentials("Учётные данные изменились во время входа.")`.
  Обработчик не генерирует токен и хеш, не создаёт сессию, не открывает
  транзакцию, не сохраняет и не знает `TimeProvider`, срок жизни,
  `ISessionValidator`, `DbContext` и HTTP. Транзакция, проверка
  `SecurityStamp`, срок жизни и токены принадлежат `SessionIssuer` в
  `Infrastructure/Sessions`.
- `GetCurrentUserQueryHandler` зависит от `ICurrentUser` и
  `IUserProfileReader`; без `UserId` возвращает
  `GetCurrentUserResult.Unauthenticated` без обращения к БД. Остальные
  обработчики (`Setup`, `Register`, `CreateUser`) сохраняют прежние
  зависимости и возвращают бизнес-результат без FluentValidation.

### Результаты вне `ValidationFailed`

- `SessionIssueResult` — конкретный `public readonly union` порта
  `ISessionIssuer`: `Issued(Token, ExpiresAtUtc)` или `CredentialsChanged`.
  `Issued.ToString()` не раскрывает сырой токен. Это результат порта
  прикладного сценария, а не `ValidationFailed`; преобразование выполняет
  `LoginCommandHandler` внутри бизнес-результата.
- `ISessionValidator.ValidateAsync` возвращает штатный
  `Result<ValidatedSession, OperationError>` с единственным безопасным
  отказом `IdentityErrorCodes.InvalidSession` (`identity.invalid_session`).
  `ValidatedSession(UserId, SessionId)` содержит только проверенные
  идентификаторы. Это не union и не `ValidationFailed`; валидатор не
  участвует в `ValidationDecorator` и не выдаёт ошибок полей FluentValidation.
- Внешний `Result<LoginResult, ValidationFailed>` читается двухуровнево:
  сначала `ValidationFailed` либо `LoginResult`, затем вариант
  `LoginResult.Authenticated` / `InvalidCredentials`. Внутренние отказы
  `InvalidCredentials` по-прежнему несут только безопасную причину для лога
  границы. `GetCurrentUser` остаётся невалидируемым запросом.

### Состав DI и lifetimes

`AddIdentityModule(services, connectionString)`:

- `AddDbContext<IdentityDbContext>` — scoped; `AddIdentityCore<User>` с
  `PasswordPolicy` (создание 12–128 символов) и `UsernameRules`,
  `AddRoles<Role>()`, `AddEntityFrameworkStores<IdentityDbContext>()`;
  `IPasswordHasher<User>` и `UserManager<User>` из Identity — scoped;
  `TryAddSingleton(TimeProvider.System)`; `AddHttpContextAccessor()`
  (стандартный singleton).
- scoped: `IInitialSetupService → InitialSetupService`,
  `IUserRegistrationService → UserRegistrationService`,
  `IUserRepository → UserRepository`,
  `IUserProfileReader → UserProfileReader`,
  `ISessionRepository → SessionRepository`,
  `IIdentityUnitOfWork → IdentityUnitOfWork`,
  `ISessionIssuer → SessionIssuer`, `ISessionValidator → SessionValidator`,
  `IPasswordVerifier → PasswordVerifier`,
  `ICurrentUser → CurrentUser`.
- singleton: `ISessionTokenService → SessionTokenService`, `TimeProvider`,
  `IHttpContextAccessor`, `DummyPasswordHashCache`. Кеш хранит созданную
  по требованию пару `DummyPasswordHash` из фиктивного пользователя и хеша.
  `IPasswordHasher<User>` остаётся в области текущего запроса.
- Конвейеры `Setup`, `Register`, `CreateUser` и `Login` регистрируются
  `AddValidatedCommandPipeline`, `GetCurrentUserQuery` — `AddQueryPipeline`;
  конвейеры, валидаторы и адаптеры scoped, внутренние handler-ы скрыты
  keyed-регистрацией и не разрешаются как обычные сервисы. Повторная и
  смешанная регистрация отклоняются как прежде.
- Регистрация без подмен проходит `ValidateOnBuild=true` и
  `ValidateScopes=true` и разрешает все пять публичных конвейеров; это
  проверено тестом без PostgreSQL. Тестовая подмена портов после
  `AddIdentityModule` (последняя регистрация побеждает) работает и
  проверена сквозным тестом реального конвейера входа с фейками. Подробно —
  в [TESTING.md](../../src/Modules/Identity/Identity/docs/TESTING.md).

### Последствия

- Прикладные обработчики остаются небольшими: транзакции, токены, пароли,
  HTTPS-независимая проверка сессии и доступ к данным находятся за портами.
  `ValidationDecorator` и внешние `decorate`-декораторы по-прежнему не знают
  о бизнес-вариантах.
- `IIdentityUnitOfWork` содержит только `SaveChangesAsync`; методы
  конкретных сценариев в нём не появляются. `ISessionRepository` содержит
  только `AddAsync` и `FindByIdAsync` (отслеживаемая сессия для доменного
  `Revoke`).
- HTTP-эндпоинты, `SessionAuthenticationHandler`, cookie/CSRF и
  `Presentation` не реализованы; `Web.Api` модуль не подключает. План по
  http-границе и смене пароля — в
  [ADR-0002](ADR-0002-identity-local-auth.md) и
  [AUTHENTICATION.md](../../src/Modules/Identity/Identity/docs/AUTHENTICATION.md).

## Дополнение от 2026-12-27 (T-0006): `PipelineError` и `AuthorizationDecorator`

Настоящий раздел — **датированное дополнение к истории решения, а не её
переписывание**. Он фиксирует [ADR-0005](ADR-0005-authorization-and-permissions.md)
и фактическое состояние после коммитов `07cb303`/`347b9d4`/`e2af1f6` и
Commit 4–5. Где исторические разделы и диаграммы выше противоречат этому
дополнению, действуют дополнение и ADR-0005.

### Что заменено

- **Четыре адаптера заменены двумя.** В `Pipeline/Adapters/` остались
  `CommandHandlerAdapter<TCommand, TResult>` и
  `QueryHandlerAdapter<TQuery, TResult>`; оба реализуют
  `IPipeline<TRequest, Result<TResult, PipelineError>>` и помещают
  бизнес-результат в успешную ветку. `ValidatedCommandHandlerAdapter` и
  `ValidatedQueryHandlerAdapter` удалены; внешний контракт больше не
  зависит от наличия валидации.
- **`Result<TResult, ValidationFailed>` и операции без `Result` заменены.**
  Любая команда или запрос (включая невалидируемый `GetCurrentUserQuery`)
  снаружи имеют `IPipeline<TRequest, Result<TResult, PipelineError>>`.
  `PipelineError` — `public readonly union` с вариантами `ValidationFailed`,
  `Unauthenticated`, `Forbidden`. `Unauthenticated` и `Forbidden` — пустые
  безопасные записи. `ValidationFailed` — только вариант `PipelineError`,
  не непосредственный `TError` внешнего `Result` и не вариант
  бизнес-union. Исторические требования «не оборачивать операции без
  валидации» и «возвращать `Result<TResult, ValidationFailed>` для
  валидируемых» заменены единым контрактом. Двухуровневое чтение осталось:
  сначала `Result<TResult, PipelineError>` (ветка `PipelineError` или
  успешный `TResult`), затем бизнес-union.
- **`ValidationDecorator` возвращает `PipelineError.ValidationFailed`.**
  Он по-прежнему общий для команд и запросов, запускает все
  `IValidator<TRequest>`, агрегирует ошибки в порядке регистрации и не
  вызывает следующий этап при ошибке; ноль валидаторов — ошибка
  конфигурации. Для невалидируемых операций декоратор не регистрируется.
- **Порядок и диаграмма потока заменены.** Вместо
  `Validation → Adapter → Handler` действует
  `внешние decorate-декораторы → AuthorizationDecorator →
  ValidationDecorator (если есть) → Adapter → Handler`; при сборке DI:
  keyed handler → адаптер → при необходимости `ValidationDecorator` →
  `AuthorizationDecorator` → `decorate`. Будущие `LoggingDecorator` /
  `MetricsDecorator` / `TransactionDecorator` остаются будущими и
  оборачивают `AuthorizationDecorator` через `decorate`; историческая
  диаграмма `Logging → Metrics → Validation → Adapter → Handler` из
  раздела «Решение» является историей.
- **Добавлены контракты и декоратор авторизации.** В
  `BuildingBlocks.Authorization`: `IPermissionChecker` (`IsAuthenticated`,
  `HasPermission(string)`), `AllowAnonymousAttribute`,
  `RequireAuthenticationAttribute`, `RequirePermissionAttribute`,
  `AuthorizationPolicy`, `AuthorizationPolicyResolver` (собственные
  атрибуты `inherit: false`, запрет по умолчанию, ошибки конфигурации,
  общий кеш только метаданных политик). `AuthorizationDecorator` проверяет
  политику снаружи валидации/адаптера: анонимная политика не требует
  checker-а; защищённая без него — ошибка конфигурации; отказы —
  `PipelineError.Unauthenticated` (нет полного доверенного контекста) и
  `PipelineError.Forbidden` (нет разрешения); валидаторы и handler не
  вызываются; отмена имеет приоритет, исключения пробрасываются.
- **Имена и правила DI сохранены с уточнениями.** `AddCommandPipeline`,
  `AddQueryPipeline`, `AddValidatedCommandPipeline`,
  `AddValidatedQueryPipeline`, `AddCommandValidator`, `AddQueryValidator`
  сохранены. Политика строится при регистрации
  `AuthorizationPolicyResolver.Default.Resolve<T>()` до изменения
  коллекции; невалидные метаданные дают `InvalidOperationException`.
  Защищённая политика без зарегистрированного `IPermissionChecker` даёт
  `InvalidOperationException` при разрешении конвейера (в конструкторе
  декоратора); анонимная checker не резолвит. Повторная/смешанная
  регистрация, включая старые контракты с `ValidationFailed` или прямым
  `TResult`, отклоняется. Внутренние handler-ы по-прежнему скрыты
  keyed-регистрацией; публичен только финальный `IPipeline`.
- **Системные permissions реализованы в Identity.** `IdentityPermissions`
  (7 констант), неизменяемая `RolePermissions` (`Admin` — все известные,
  `User` — пусто), scoped `PermissionChecker` поверх `ICurrentUser`.
  Используются `Users.Create` и условно `Users.CreateAdmin` (в
  `CreateUserCommandHandler` при запросе роли `Admin`); остальные пять
  зарезервированы. Неизвестные/пустые/неверного регистра разрешения не
  выдаются никому, включая `Admin`. Предварительная авторизация не отменяет
  транзакционную проверку `LockAndCheckAdministratorAsync` в
  `UserRegistrationService`. Атрибуты сценариев: `Setup`/`Register`/`Login`
  — `[AllowAnonymous]`; `GetCurrentUserQuery` — `[RequireAuthentication]`;
  `CreateUserCommand` — `[RequirePermission(Users.Create)]`.
- **`ValidatedSession` и `CurrentUser` расширены ролью** (это также
  относится к фактическому состоянию Identity, см.
  [ADR-0002](ADR-0002-identity-local-auth.md)): `ValidatedSession(UserId,
  SessionId, Role)`; `SessionValidator` читает роли одним запросом
  `AsNoTracking` с `LEFT JOIN`, требует ровно одну известную точную роль;
  `ICurrentUser`/`CurrentUser` возвращают `Role?` и `IsAuthenticated` по
  трём доверенным claims (`UserId`, `SessionId`, `Role`). Кеша
  пользовательских решений нет.
- **Старые числа тестов не являются итогом.** Исторические 35 тестов
  `BuildingBlocks.Tests` и 563 суммарно — прошлый срез; после коммитов 1–3
  были зафиксированы промежуточные BuildingBlocks 79 и Identity 572 (до
  миграции Commit 4–5). Итоговый полный прогон T-0006 (2026-12-27): сборка
  `Debug` — 0 предупреждений/0 ошибок; **847 тестов, 0 падений, 0 пропусков**:
  `BuildingBlocks.Tests` — **115**, `Identity.Tests` — **617**,
  `Integration.Tests` — **115** (PostgreSQL 18/Testcontainers); штатный
  `scripts/check.ps1 -Quick` (через `powershell`) успешно проверил
  форматирование, выполнил сборку и прогнал unit+архитектурные тесты 115 + 617.
- **`Admin` и доступ к данным.** Подтверждено: `Admin` имеет полный доступ к
  данным, включая будущие проекты и документы, без членства в проекте;
  альтернатива с ограничением членством отклонена. `Admin` не обходит
  активность/сессию, валидацию, инварианты, аудит и антивирус.
  Ресурсная модель (проектные/документные permissions, владельцы, будущие
  контракты) — только план в [docs/AUTHORIZATION.md](../AUTHORIZATION.md);
  `Restore__Scope=company` остаётся историческим значением по умолчанию,
  `own_projects` не согласован как замена.
- **HTTP-граница по-прежнему не реализована.** `Unauthenticated → 401`,
  `Forbidden → 403`, `ValidationFailed → 400`, бизнес-конфликты → `409`
  при соответствующем контракте — будущий маппинг, а не реализованное
  поведение. Ветка не содержит `Presentation`, `SessionAuthenticationHandler`,
  cookie/CSRF и не подключает `AddIdentityModule` в `Web.Api`.
