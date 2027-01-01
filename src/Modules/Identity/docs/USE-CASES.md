# Сценарии использования модуля Identity

В диаграммах `ct` означает
`CancellationToken`. Общая архитектура конвейера, транзакций и результатов —
в [ARCHITECTURE.md](ARCHITECTURE.md), правила аутентификации — в
[AUTHENTICATION.md](AUTHENTICATION.md), схема данных — в
[DATA-MODEL.md](DATA-MODEL.md).

## Реализованные сценарии

| Сценарий | Тип | Внешний контракт | Транзакция |
|---|---|---|---|
| [Setup](#setup--первичная-настройка-первого-администратора) | команда, `[AllowAnonymous]` | `IPipeline<SetupCommand, Result<SetupResult, PipelineError>>` | да, `InitialSetupService` |
| [Register](#register--самостоятельная-регистрация) | команда, `[AllowAnonymous]` | `IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>` | да, `UserRegistrationService` |
| [CreateUser](#createuser--административное-создание-пользователя) | команда, `[RequirePermission(Users.Create)]` | `IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>` | да, `UserRegistrationService` |
| [Login](#login--вход-по-email-и-паролю) | команда, `[AllowAnonymous]` | `IPipeline<LoginCommand, Result<LoginResult, PipelineError>>` | да, `SessionIssuer`; проверка пароля вне транзакции |
| [ChangePassword](#changepassword) | команда, `[RequireAuthentication]` | `IPipeline<ChangePasswordCommand, Result<Result<Unit, OperationError>, PipelineError>>` | да, `ChangePasswordService` |
| [RequestEmailConfirmation](#requestemailconfirmation) | команда, `[AllowAnonymous]` | `IPipeline<RequestEmailConfirmationCommand, Result<Result<Unit, OperationError>, PipelineError>>` | да, `EmailConfirmationService` |
| [ConfirmEmail](#confirmemail) | команда, `[AllowAnonymous]` | `IPipeline<ConfirmEmailCommand, Result<Result<Unit, OperationError>, PipelineError>>` | да, `EmailConfirmationService` |
| [RequestPasswordReset](#requestpasswordreset) | команда, `[AllowAnonymous]` | `IPipeline<RequestPasswordResetCommand, Result<Result<Unit, OperationError>, PipelineError>>` | да, `PasswordResetService` |
| [ResetPassword](#resetpassword) | команда, `[AllowAnonymous]` | `IPipeline<ResetPasswordCommand, Result<Result<Unit, OperationError>, PipelineError>>` | да, `PasswordResetService` |
| [GetCurrentUser](#getcurrentuser--профиль-текущего-пользователя) | запрос, `[RequireAuthentication]` | `IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>` | нет, только чтение |

Все сценарии проходят `AuthorizationDecorator` снаружи `ValidationDecorator`
(если он есть) и адаптера. Отказ авторизации приходит как `PipelineError.Unauthenticated`
или `PipelineError.Forbidden`, ошибки полей — как `PipelineError.ValidationFailed`
в ветке ошибки внешнего `Result`; бизнес-отказы остаются вариантами бизнес-union
в успешной ветке. Анонимные команды, включая четыре действия по почте, не требуют
`IPermissionChecker`; `GetCurrentUser` требует полный доверенный контекст;
`CreateUser` требует личность и `Users.Create`, а при роли `Admin` — ещё и
`Users.CreateAdmin` в handler-е. Подробности — в [AUTHORIZATION.md](AUTHORIZATION.md).

Общие свойства команд создания пользователя (`Setup`, `Register`,
`CreateUser`):

- Команды наследуют `UserAccountInput`. Его конструктор нормализует email и
  username удалением пробелов по краям, ФИО — удалением краевых пробелов и
  схлопыванием повторных обычных пробелов, отчество — так же, причём пустая
  или пробельная строка становится `null`. Пароль сохраняется без изменений:
  пробелы по краям для него значимы.
- `ToString()` команд возвращает только имя типа и не раскрывает профиль или
  пароль.
- Валидаторы наследуют `UserCreationValidator<TCommand>` и проверяют только
  входной формат, без обращения к БД. Домен и инфраструктура повторно
  проверяют профиль и роль; бизнес-отказы возвращаются вариантами union.
- Все три сценария создают активного пользователя с `IsActive = true`,
  `CreatedAtUtc` из `TimeProvider` и ролью, назначенной через Identity.
  Сессия, cookie и автоматический вход не создаются.
- Технические исключения (БД, EF, `UserManager`, отмена, сбой commit) не
  перехватываются и не подменяются бизнес-результатом.

### Setup — первичная настройка первого администратора

[Маршрут `POST /api/auth/setup`](AUTHENTICATION.md#первичная-настройка-по-http)
принимает секрет вместе с данными первого администратора. После ответа
`201` для получения сессии требуется отдельный вход.

**Назначение.** Однократно создать первого администратора с ролью `Admin`
по [секрету настройки](../README.md#одноразовый-секрет-первичной-настройки). Сценарий является
единственным способом создать первую учётную запись; `Register` до его
завершения возвращает `SetupRequired`.

**Входные данные.** `SetupCommand` (файл
[SetupCommand.cs](../Identity/Application/Features/Setup/SetupCommand.cs)):
`SetupCommand(string email, string username, string password, string firstName, string lastName, string setupSecret, string? patronymic = null)`.
Профиль нормализует `UserAccountInput`. Секрет передаётся без изменений,
не входит в `ToString()` и требуется для успеха. Роль всегда `Admin`.

**Предусловия.**

- Применены миграции модуля; роли `Admin` и `User` существуют, причём
  исходное имя роли `Admin` записано именно как `Admin`.
- Сессия не требуется. Секрет совпадает с `Identity:SetupSecret` в конфигурации хоста.
- В `identity.users` нет пользователей, в `identity.setup_completion` нет отметки.

**Контракт конвейера.**
`IPipeline<SetupCommand, Result<SetupResult, PipelineError>>` →
`AuthorizationDecorator<SetupCommand, SetupResult>` (политика `[AllowAnonymous]`,
checker не требуется и не вызывается) →
`ValidationDecorator<SetupCommand, SetupResult>` →
`CommandHandlerAdapter<SetupCommand, SetupResult>` →
`ICommandHandler<SetupCommand, SetupResult>` (`SetupCommandHandler`).
Валидатор — `SetupCommandValidator : UserCreationValidator<SetupCommand>`.

**Последовательность действий.**

1. `ValidationDecorator` вызывает `SetupCommandValidator`. Ошибки полей
   возвращаются как `PipelineError.ValidationFailed` в ветке ошибки внешнего
   `Result`; обработчик не вызывается. До валидации `AuthorizationDecorator`
   с анонимной политикой пропускает вызов без обращения к checker-у.
2. `SetupCommandHandler.HandleAsync` проверяет `command` на `null`, затем
   проверяет отмену и фиксирует `createdAtUtc = TimeProvider.GetUtcNow()`.
3. Обработчик вызывает
   `IInitialSetupService.TryCreateAdministratorAsync(email, username, password, firstName, lastName, patronymic, setupSecret, createdAtUtc, ct)`.
4. `InitialSetupService` проверяет отмену и секрет. При отказе к БД не обращается.
   При успехе открывает явную EF-транзакцию и
   выполняет `LOCK TABLE identity.users IN EXCLUSIVE MODE`. Параллельные
   вызовы ждут освобождения блокировки. После успешной настройки они увидят
   отметку, после отката смогут повторить попытку.
5. Сервис вставляет в `identity.setup_completion` строку с ключом `TRUE`,
   только если пользователей нет. Если пользователи или отметка уже есть,
   вставка затрагивает ноль строк и сервис возвращает `SetupAlreadyInitialized`.
6. Иначе сервис ещё раз проверяет отмену и вызывает доменную фабрику
   `User.Create(email, username, firstName, lastName, patronymic, createdAtUtc)`.
   Отказ домена (`OperationError` с кодом профиля) переводится в
   `InitialSetupFailed` с причиной `InvalidEmail`, `InvalidUsername`,
   `InvalidFirstName`, `InvalidLastName` или `InvalidPatronymic`. Отметка откатывается.
7. Для валидного `User` вызывается `UserAccountCreator.CreateAsync(user, password, UserRole.Admin, ct)`:
   `UserManager<User>.CreateAsync(user, password)` хеширует пароль и назначает
   Identity-поля; затем читается роль по `normalized_name` канонического
   имени `Admin` с `FOR SHARE`, исходное `name` проверяется через
   `UserRoleExtensions.TryParseRoleName` на точное совпадение с `Admin`;
   выполняется `AddToRoleAsync(user, "Admin")`; затем
   `IdentityDbContext.SaveChangesAsync`.
8. Только при успешной записи пользователя и роли `InitialSetupService`
   вызывает `transaction.CommitAsync`. При отказе `UserManager` или роли
   транзакция откатывается, а `finally` очищает `ChangeTracker`. Исключения и
   отмена после начала записи также приводят к откату и очистке контекста.
9. Обработчик читает `InitialSetupResult` исчерпывающим `switch`. Для
   созданного `User` вызывается
   `UserProfileMapper.MapCreated(administrator, UserRole.Admin)`; успешный
   результат — `UserDto`, нарушение профиля переводится в
   `InitialSetupFailed` с соответствующей причиной. Адаптер помещает
   `SetupResult` в успешный вариант `Result<SetupResult, PipelineError>`.

```mermaid
sequenceDiagram
    actor Caller as Вызывающий код
    participant Pipeline as IPipeline
    participant Auth as AuthorizationDecorator (AllowAnonymous)
    participant Validator as ValidationDecorator
    participant Handler as SetupCommandHandler
    participant Service as InitialSetupService
    participant Writer as UserAccountCreator
    participant Identity as UserManager
    participant DB as PostgreSQL
    Caller->>Pipeline: ExecuteAsync(SetupCommand, ct)
    Pipeline->>Auth: ExecuteAsync (checker не требуется)
    Auth->>Validator: ExecuteAsync
    Note over Validator: SetupCommandValidator
    alt ошибки валидации
        Validator-->>Caller: PipelineError.ValidationFailed
    else ввод корректен
        Validator->>Handler: HandleAsync
        Handler->>Handler: null, отмена, TimeProvider.GetUtcNow
        Handler->>Service: TryCreateAdministratorAsync
        break секрет не подтверждён
            Service-->>Handler: InitialSetupFailed(InvalidSetupSecret)
            Handler-->>Caller: InitialSetupFailed
        end
        Service->>DB: BEGIN
        Service->>DB: LOCK TABLE identity.users IN EXCLUSIVE MODE
        Service->>DB: вставить отметку при отсутствии пользователей
        alt уже есть пользователь или отметка
            Service-->>Handler: SetupAlreadyInitialized
            Handler-->>Caller: SetupAlreadyInitialized
        else отметка вставлена
            Service->>Service: User.Create
            alt профиль отклонён доменом
                Service->>DB: откат отметки
                Service-->>Handler: InitialSetupFailed с причиной
                Handler-->>Caller: InitialSetupFailed
            else профиль валиден
                Service->>Writer: CreateAsync(user, password, Admin, ct)
                Writer->>Identity: CreateAsync(user, password)
                Identity-->>Writer: IdentityResult, пароль захеширован
                Writer->>DB: SELECT name FROM identity.roles FOR SHARE
                Writer->>Identity: AddToRoleAsync(user, Admin)
                Writer->>DB: SaveChangesAsync в транзакции
                alt пользователь и роль записаны
                    Writer-->>Service: User
                    Service->>DB: COMMIT
                    Service-->>Handler: User
                    Handler->>Handler: UserProfileMapper.MapCreated
                    Handler-->>Caller: SetupResult с UserDto
                else отказ создания или роли
                    Writer-->>Service: CreationRejected или RoleUnavailable
                    Service->>Service: ChangeTracker.Clear и откат
                    Service-->>Handler: InitialSetupFailed
                    Handler-->>Caller: InitialSetupFailed
                end
            end
        end
    end
```

**Зависимости обработчика.**

| Зависимость | Назначение |
|---|---|
| `IInitialSetupService` | атомарное создание администратора; реализация `InitialSetupService` |
| `TimeProvider` | момент создания учётной записи; singleton `TimeProvider.System` через `TryAddSingleton` |

**Результаты.** `SetupResult` объявлен в `SetupCommand.cs` и содержит
варианты `UserDto`, `SetupAlreadyInitialized` и `InitialSetupFailed`.
`PipelineError.ValidationFailed` возможен только в ветке ошибки внешнего
`Result<SetupResult, PipelineError>`.
Ошибки конвейера (`ValidationFailed`, `Unauthenticated`, `Forbidden`) находятся
в ветке `PipelineError` внешнего `Result<SetupResult, PipelineError>`;
`SetupResult` — в успешной ветке.

| Вариант | Когда возвращается |
|---|---|
| `UserDto` | администратор создан, роль `Admin` назначена и транзакция зафиксирована |
| `SetupAlreadyInitialized` | после подтверждения секрета обнаружены пользователи или отметка завершения |
| `InitialSetupFailed(InvalidSetupSecret)` | сервис не подтвердил секрет: конфигурация отсутствует, секрет имеет неверный формат или значения не совпадают; при прямом вызове также отклоняется отсутствие секрета |
| `InitialSetupFailed(InitialSetupFailureReason)` | `UserCreationFailed` — `UserManager.CreateAsync` вернул неуспешный `IdentityResult`; `RoleAssignmentFailed` — роль `Admin` отсутствует, её исходное имя не совпадает с `Admin` или `AddToRoleAsync` не сработал; `InvalidEmail`, `InvalidUsername`, `InvalidFirstName`, `InvalidLastName`, `InvalidPatronymic` — доменный отказ профиля или нарушение, найденное маппером после создания |

**Ошибки валидации.** Валидатор — `SetupCommandValidator`, наследует все
правила `UserCreationValidator<SetupCommand>` и проверяет обязательность секрета. Имена полей во внешнем
`ValidationFailed` — camelCase.

| Поле | Правило | Сообщение |
|---|---|---|
| `email` | обязательно | «Укажите email.» |
| `email` | не длиннее 320 символов | «Email не может быть длиннее 320 символов.» |
| `email` | формат `EmailAddressAttribute`, без пробельных и управляющих символов | «Укажите корректный email.» |
| `username` | обязательно | «Укажите username.» |
| `username` | длина 3–50 символов | «Username должен содержать от 3 до 50 символов.» |
| `username` | только латинские буквы, цифры, `.`, `_`, `-` | «Username может содержать только латинские буквы, цифры, точку, дефис и подчёркивание.» |
| `password` | обязательно | «Укажите пароль.» |
| `password` | не пробельный, длина 12–128 символов | «Пароль должен содержать от 12 до 128 символов.» |
| `firstName` | обязательно | «Укажите имя.» |
| `firstName` | не длиннее 100 символов | «Имя не может быть длиннее 100 символов.» |
| `firstName` | буквы Unicode, пробел, дефис, апостроф | «Имя может содержать только буквы, пробелы, дефис и апостроф.» |
| `lastName` | обязательно | «Укажите фамилию.» |
| `lastName` | не длиннее 100 символов | «Фамилия не может быть длиннее 100 символов.» |
| `lastName` | буквы Unicode, пробел, дефис, апостроф | «Фамилия может содержать только буквы, пробелы, дефис и апостроф.» |
| `patronymic` | необязательно; если задано — не длиннее 100 символов | «Отчество не может быть длиннее 100 символов.» |
| `patronymic` | необязательно; буквы Unicode, пробел, дефис, апостроф | «Отчество может содержать только буквы, пробелы, дефис и апостроф.» |
| `setupSecret` | обязательно | «Укажите секрет первичной настройки.» |

**Бизнес-отказы.** `SetupAlreadyInitialized` — повторный вызов или
параллельный вызов после фиксации первого администратора;
`InitialSetupFailed` — причины из таблицы результатов. Технические сбои
`UserManager`, EF, PostgreSQL, отмена и ошибка commit остаются исключениями.

**Транзакционная граница и изменяемые данные.** Границей владеет
`InitialSetupService`: явная EF-транзакция, `LOCK TABLE identity.users IN EXCLUSIVE MODE`,
условная вставка отметки, запись через `UserAccountCreator`, фиксация только после
успеха. В одной транзакции меняются `identity.setup_completion`, `identity.users` и
`identity.user_roles` (назначение `Admin`); строка роли читается с
`FOR SHARE`. `identity.sessions` не затрагивается. При выходе без commit
транзакция откатывается; если запись уже началась, `ChangeTracker.Clear()`
выполняется в `finally`. `SetupAlreadyInitialized` и доменный отказ профиля
возвращаются до записи пользователя. Подробнее — в
[DATA-MODEL.md](DATA-MODEL.md#транзакционные-гарантии).

**Исходники и тесты.**

- Исходники: [SetupCommand.cs](../Identity/Application/Features/Setup/SetupCommand.cs),
  [SetupCommandHandler.cs](../Identity/Application/Features/Setup/SetupCommandHandler.cs),
  [SetupCommandValidator.cs](../Identity/Application/Features/Setup/SetupCommandValidator.cs),
  [IInitialSetupService.cs](../Identity/Application/Features/Setup/IInitialSetupService.cs),
  [InitialSetupService.cs](../Identity/Infrastructure/Setup/InitialSetupService.cs),
  [UserAccountCreator.cs](../Identity/Infrastructure/Users/UserAccountCreator.cs),
  [UserProfileMapper.cs](../Identity/Application/Users/Profiles/UserProfileMapper.cs).
- Unit-тесты: [SetupCommandTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Setup/SetupCommandTests.cs),
  [SetupCommandValidatorTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Setup/SetupCommandValidatorTests.cs),
  [SetupValidationTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Setup/SetupValidationTests.cs),
  [SetupCommandHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Setup/SetupCommandHandlerTests.cs),
  [IdentityServiceCollectionExtensionsTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/IdentityServiceCollectionExtensionsTests.cs).
- Интеграционные тесты: [IdentityInitialSetupTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityInitialSetupTests.cs)
  (создание, повтор, отсутствие и регистр роли, гонка, публичный конвейер),
  [IdentityRegistrationEdgeCaseTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationEdgeCaseTests.cs)
  (отмена после вставки и повтор).

### Register — самостоятельная регистрация

**Назначение.** Создать обычного пользователя с ролью `User` после
завершения первичной настройки. Роль не передаётся: сценарий всегда
назначает `User`. Аутентификация вызывающего не проверяется и
`ICurrentUser` не используется. Сессия и автоматический вход не создаются.

**Входные данные.** `RegisterCommand` (файл
[RegisterCommand.cs](../Identity/Application/Features/Register/RegisterCommand.cs)):
`RegisterCommand(string? email, string? username, string? password, string? firstName, string? lastName, string? patronymic = null)`.
Нормализация — как в `Setup`; роль отсутствует.

**Предусловия.**

- Первичная настройка завершена: в `identity.users` есть хотя бы один
  пользователь. Иначе возвращается `RegisterResult.SetupRequired`.
- Роль `User` существует, её исходное имя `User`; при нарушении —
  `RegistrationRoleUnavailable`.
- Нормализованные `NormalizedEmail` и `NormalizedUserName` не должны
  совпадать с существующими: гонки разрешают уникальные индексы
  `ux_users_normalized_email` и `ux_users_normalized_user_name`.

**Контракт конвейера.**
`IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>` →
`AuthorizationDecorator<RegisterCommand, RegisterResult>` (политика
`[AllowAnonymous]`, checker не требуется и не вызывается) →
`ValidationDecorator<RegisterCommand, RegisterResult>` →
`CommandHandlerAdapter<RegisterCommand, RegisterResult>` →
`ICommandHandler<RegisterCommand, RegisterResult>` (`RegisterCommandHandler`).
Валидатор — `RegisterCommandValidator : UserCreationValidator<RegisterCommand>`.

**Последовательность действий.**

1. `ValidationDecorator` проверяет команду `RegisterCommandValidator`; при
   ошибках в ветке ошибки внешнего `Result` возвращается
   `PipelineError.ValidationFailed`.
2. `RegisterCommandHandler.HandleAsync` проверяет `command` на `null`,
   проверяет отмену, фиксирует `createdAtUtc = TimeProvider.GetUtcNow()`.
3. Обработчик вызывает
   `IUserRegistrationService.RegisterAsync(command, createdAtUtc, ct)`.
4. `UserRegistrationService.RegisterAsync` проверяет аргумент и отмену,
   открывает явную EF-транзакцию и проверяет `AnyAsync` по `identity.users`.
   Если пользователей нет, возвращает `SelfRegistrationResult.SetupRequired`;
   транзакция закрывается без commit, запись не начинается.
5. Иначе вызывается общий `CreateAndCommitAsync` с ролью `User` и сервисом подтверждения, если он подключён.
   Доменная фабрика `User.Create` создаёт сущность (отказ после валидации —
   нарушение контракта, `InvalidOperationException`); затем
   `UserAccountCreator.CreateAsync` создаёт пользователя через
   `UserManager.CreateAsync` (хеширование пароля), читает роль `User` с
   `FOR SHARE` по `normalized_name`, проверяет точное исходное имя `User`,
   вызывает `AddToRoleAsync` и `SaveChangesAsync`.
6. `DbUpdateException`, базовое исключение которого — `PostgresException` с
   SQLSTATE `23505` и именем ограничения `ux_users_normalized_email` или
   `ux_users_normalized_user_name`, превращается в `RegistrationConflict`.
   Неуспешный `IdentityResult` с непустым набором кодов, целиком состоящим
   из `DuplicateEmail` и/или `DuplicateUserName`, также даёт
   `RegistrationConflict`. Смешанные или иные коды — `InvalidOperationException`
   только с кодами, без описаний и персональных данных.
7. После назначения роли при подключённом `AddIdentityEmailActions`
   сервис [EmailConfirmationService](../Identity/Infrastructure/Passwords/EmailConfirmationService.cs)
   записывает первый запрос подтверждения и событие `EmailConfirmationRequested`
   в контексте регистрации. Они используют те же правила, что
   [ручной запрос](#requestemailconfirmation), включая паузу в одну минуту
   перед повторной выдачей.
8. Сервис фиксирует транзакцию. Сбой записи запроса или события откатывает
   всю регистрацию. При выходе без фиксации `finally` очищает контекст.
   [Доставка](../../Notifications/docs/USE-CASES.md#одноразовые-ссылки)
   начинается после фиксации. Ошибки SMTP не отменяют создание пользователя.
9. Обработчик читает `SelfRegistrationResult`: созданный `User` превращается
   в `UserDto` через `UserProfileMapper.MapRegistered(user, UserRole.User)`;
   `SetupRequired`, `RegistrationConflict` и `RegistrationRoleUnavailable`
   становятся одноимёнными вариантами `RegisterResult`. Нарушение профиля у
   только что созданной записи — `InvalidOperationException`.

```mermaid
sequenceDiagram
    actor Caller as Вызывающий код
    participant Pipeline as IPipeline
    participant Auth as AuthorizationDecorator (AllowAnonymous)
    participant Validator as ValidationDecorator
    participant Handler as RegisterCommandHandler
    participant Service as UserRegistrationService
    participant Writer as UserAccountCreator
    participant Identity as UserManager
    participant DB as PostgreSQL
    Caller->>Pipeline: ExecuteAsync(RegisterCommand, ct)
    Pipeline->>Auth: ExecuteAsync (checker не требуется)
    Auth->>Validator: ExecuteAsync
    Note over Validator: RegisterCommandValidator
    alt ошибки валидации
        Validator-->>Caller: PipelineError.ValidationFailed
    else ввод корректен
        Validator->>Handler: HandleAsync
        Handler->>Handler: null, отмена, TimeProvider.GetUtcNow
        Handler->>Service: RegisterAsync(command, createdAtUtc, ct)
        Service->>DB: BEGIN
        Service->>DB: AnyAsync по identity.users
        alt пользователей ещё нет
            Service-->>Handler: SelfRegistrationResult.SetupRequired
            Handler-->>Caller: RegisterResult.SetupRequired
        else пользователи есть
            Service->>Service: User.Create
            Service->>Writer: CreateAsync(user, password, User, ct)
            Writer->>Identity: CreateAsync(user, password)
            Identity-->>Writer: IdentityResult, пароль захеширован
            Writer->>DB: SELECT name FROM identity.roles FOR SHARE
            Writer->>Identity: AddToRoleAsync(user, User)
            Writer->>DB: SaveChangesAsync в транзакции
            alt запись успешна
                Writer-->>Service: User
                opt Подключены одноразовые ссылки
                    Service->>DB: Запрос подтверждения и EmailConfirmationRequested
                end
                Service->>DB: COMMIT
                Service-->>Handler: User
                Handler->>Handler: UserProfileMapper.MapRegistered
                Handler-->>Caller: RegisterResult с UserDto
            else дубль email или username
                Service->>Service: откат, ChangeTracker.Clear
                Service-->>Handler: RegistrationConflict
                Handler-->>Caller: RegistrationConflict
            else роль User недоступна
                Service->>Service: откат, ChangeTracker.Clear
                Service-->>Handler: RegistrationRoleUnavailable
                Handler-->>Caller: RegistrationRoleUnavailable
            end
        end
    end
```

**Зависимости обработчика.**

| Зависимость | Назначение |
|---|---|
| `IUserRegistrationService` | атомарная проверка предусловий, создание пользователя и роли; реализация `UserRegistrationService` |
| `TimeProvider` | момент создания учётной записи |

**Результаты.** `RegisterResult` объявлен в `RegisterCommand.cs`:
`UserDto`, `RegisterResult.SetupRequired`, `RegistrationConflict`,
`RegistrationRoleUnavailable`.

| Вариант | Когда возвращается |
|---|---|
| `UserDto` | пользователь с ролью `User` создан и транзакция зафиксирована |
| `RegisterResult.SetupRequired` | в `identity.users` ещё нет пользователей |
| `RegistrationConflict` | нормализованный email или username уже занят; дубль обнаружен по кодам Identity или по уникальному индексу PostgreSQL |
| `RegistrationRoleUnavailable` | роль `User` отсутствует, её исходное имя не равно `User` с учётом регистра или `AddToRoleAsync` не сработал |

**Ошибки валидации.** Валидатор — `RegisterCommandValidator`; собственных
правил не добавляет и наследует таблицу сообщений из раздела [Setup](#setup--первичная-настройка-первого-администратора):
поля `email`, `username`, `password`, `firstName`, `lastName`, `patronymic`.
Роли в команде нет, поэтому поля `role` и ошибки роли у `Register`
отсутствуют.

**Бизнес-отказы.** `SetupRequired` — до первичной настройки;
`RegistrationConflict` — дубль email или username, в том числе после
параллельной команды; `RegistrationRoleUnavailable` — нет роли `User` или
её исходное имя не совпадает с каноническим. Остальные отказы
`IdentityResult` и технические сбои не маскируются.

**Транзакционная граница и изменяемые данные.** Собственная явная
транзакция EF в `UserRegistrationService.RegisterAsync`; табличная
блокировка не берётся. Проверка наличия пользователей выполняется в этой
транзакции; при отсутствии пользователей запись не начинается. В случае
успеха в одной транзакции добавляются строка `identity.users` и строка
`identity.user_roles`. При подключённых ссылках также добавляются записи
в `identity.user_tokens` и `identity.outbox_messages`. Строка целевой роли
удерживается `FOR SHARE` до конца транзакции. При откате после начала записи
`ChangeTracker.Clear()` очищает контекст. `identity.sessions` не
затрагивается. Ограничения уникальности и разбор ошибок — в
[DATA-MODEL.md](DATA-MODEL.md#транзакционные-гарантии).

**Исходники и тесты.**

- Исходники: [RegisterCommand.cs](../Identity/Application/Features/Register/RegisterCommand.cs),
  [RegisterCommandHandler.cs](../Identity/Application/Features/Register/RegisterCommandHandler.cs),
  [RegisterCommandValidator.cs](../Identity/Application/Features/Register/RegisterCommandValidator.cs),
  [IUserRegistrationService.cs](../Identity/Application/Abstractions/Services/IUserRegistrationService.cs),
  [UserRegistrationService.cs](../Identity/Infrastructure/Registration/UserRegistrationService.cs),
  [UserAccountCreator.cs](../Identity/Infrastructure/Users/UserAccountCreator.cs).
- Unit-тесты: [RegisterCommandTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Register/RegisterCommandTests.cs),
  [RegisterCommandHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Register/RegisterCommandHandlerTests.cs),
  [RegistrationPipelineTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/RegistrationPipelineTests.cs).
- Интеграционные тесты: [IdentityRegistrationTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationTests.cs)
  (порядок setup, успех, дубли, гонки, отсутствие роли),
  [IdentityRegistrationEdgeCaseTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationEdgeCaseTests.cs)
  (неверный регистр роли, гонки `Register+CreateUser`, отмена после вставки).

### CreateUser — административное создание пользователя

**Назначение.** Действующий активный администратор создаёт пользователя с
запрошенной ролью `User` или `Admin`. Сначала `AuthorizationDecorator`
проверяет полный доверенный контекст и `Users.Create` по claims, затем
handler при роли `Admin` требует `Users.CreateAdmin`. Активность и
единственная точная роль `Admin` всё равно читаются из БД внутри транзакции
создания. Новый
пользователь, в том числе администратор, не получает сессию и может сразу
выполнять `CreateUser`, если ему назначена роль `Admin`.

**Входные данные.** `CreateUserCommand` (файл
[CreateUserCommand.cs](../Identity/Application/Features/CreateUser/CreateUserCommand.cs)):
`CreateUserCommand(string? email, string? username, string? password, string? firstName, string? lastName, UserRole role, string? patronymic = null)`.
`role` — значение `UserRole.Admin` или `UserRole.User`; допустимость
проверяет валидатор через `role.IsKnown()`.

**Предусловия.**

- Вызывающий аутентифицирован с полным доверенным контекстом
  (`IPermissionChecker.IsAuthenticated`), иначе `AuthorizationDecorator`
  возвращает `PipelineError.Unauthenticated` до валидации и handler-а.
  Контекст должен иметь разрешение `Users.Create`, иначе —
  `PipelineError.Forbidden` до валидации и handler-а.
- В `ICurrentUser.UserId` есть непустой идентификатор вызывающего. Если
  `UserId` равен `null` или `Guid.Empty`, handler возвращает бизнес-вариант
  `CreateUserResult.Unauthenticated` без обращения к БД. `SessionId` в этой
  проверке не участвует.
- Если запрошена роль `Admin`, у доверенного контекста должно быть
  разрешение `Users.CreateAdmin`; иначе handler возвращает бизнес-вариант
  `CreateUserResult.Forbidden` до вызова порта и БД. Для роли `User` это
  условие не проверяется.
- В `identity.users` существует активная запись вызывающего, и ей назначена
  ровно одна роль с точным исходным именем `Admin`. Иначе возвращается
  бизнес-вариант `CreateUserResult.Forbidden` без раскрытия причины.
- Целевая роль (та же, что запрошена) существует в `identity.roles` с точным
  исходным именем. Если удалена роль `Admin`, каскадно удаляются и
  назначения, поэтому вызывающий перестаёт быть администратором и получает
  `Forbidden` ещё до проверки целевой роли.

**Контракт конвейера.**
`IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>` →
`AuthorizationDecorator<CreateUserCommand, CreateUserResult>` (политика
`[RequirePermission(IdentityPermissions.Users.Create)]`: `IsAuthenticated`,
затем `HasPermission(Users.Create)`) →
`ValidationDecorator<CreateUserCommand, CreateUserResult>` →
`CommandHandlerAdapter<CreateUserCommand, CreateUserResult>` →
`ICommandHandler<CreateUserCommand, CreateUserResult>` (`CreateUserCommandHandler`).
Валидатор — `CreateUserCommandValidator : UserCreationValidator<CreateUserCommand>`
с дополнительным правилом `role`.

**Последовательность действий.**

1. `AuthorizationDecorator` проверяет личность и `Users.Create`. При отказе
   возвращается `PipelineError.Unauthenticated` или `PipelineError.Forbidden`;
   валидатор и handler не вызываются (даже для невалидной команды).
2. `ValidationDecorator` вызывает `CreateUserCommandValidator`: общие
   правила профиля и пароля, затем правило роли. Ошибки дают
   `PipelineError.ValidationFailed` в ветке ошибки внешнего `Result` до
   обращения к `ICurrentUser`, handler-у и БД.
3. `CreateUserCommandHandler.HandleAsync` проверяет `command` на `null`, затем
   проверяет отмену. Предотменённый токен даёт `OperationCanceledException`;
   при прямом вызове handler-а предотмена имеет приоритет над бизнес-отказом.
4. Обработчик читает `_currentUser.UserId`. Если значение отсутствует или
   равно `Guid.Empty`, возвращается бизнес-вариант
   `CreateUserResult.Unauthenticated` (без `TimeProvider` и без вызова порта).
5. Если `command.Role == UserRole.Admin` и
   `!_permissionChecker.HasPermission(IdentityPermissions.Users.CreateAdmin)` —
   возвращается бизнес-вариант `CreateUserResult.Forbidden` до `TimeProvider`
   и вызова порта. Для роли `User` проверка `CreateAdmin` не выполняется;
   `Users.Create` здесь не дублируется.
6. Обработчик фиксирует `createdAtUtc = TimeProvider.GetUtcNow()` и вызывает
   `IUserRegistrationService.CreateAsAdministratorAsync(administratorId, command, command.Role, createdAtUtc, ct)`.
7. `UserRegistrationService` проверяет аргументы (`account` не `null`;
   пустой `administratorId` или неизвестная роль — `ArgumentException`),
   проверяет отмену и открывает явную EF-транзакцию.
8. `LockAndCheckAdministratorAsync` выполняет `SELECT is_active FROM identity.users WHERE id = @id FOR UPDATE`.
   Если строка не найдена или не активна — бизнес-`Forbidden`. Затем отдельным
   запросом читает `r.name` из `identity.user_roles` и `identity.roles` с
   `FOR SHARE OF ur, r`. Требуется ровно одна роль, распознанная как
   `UserRole.Admin`. Иначе — `Forbidden`. Блокировки удерживаются до конца
   транзакции.
9. После успешной проверки вызывается тот же `CreateAndCommitAsync`, что и в
   `Register`, но с запрошенной ролью: `User.Create`, `UserAccountCreator`
   (создание через `UserManager`, `FOR SHARE` на целевой роли, точная
   проверка её имени, `AddToRoleAsync`, `SaveChangesAsync`), разбор дублей и
   откатов. Commit — только при успешной записи.
10. Обработчик читает `AdministrativeUserCreationResult`: `User` превращается
   в `UserDto` через `UserProfileMapper.MapRegistered(user, command.Role)`,
   `Forbidden` — в `CreateUserResult.Forbidden`, остальные варианты
   переходят как есть. Нарушение профиля созданной записи —
   `InvalidOperationException`.

```mermaid
sequenceDiagram
    actor Caller as Вызывающий код
    participant Pipeline as IPipeline
    participant Auth as AuthorizationDecorator
    participant Checker as IPermissionChecker
    participant Validator as ValidationDecorator
    participant Handler as CreateUserCommandHandler
    participant Current as ICurrentUser
    participant Service as UserRegistrationService
    participant Writer as UserAccountCreator
    participant DB as PostgreSQL
    Caller->>Pipeline: ExecuteAsync(CreateUserCommand, ct)
    Pipeline->>Auth: ExecuteAsync
    Auth->>Checker: IsAuthenticated
    alt нет полного доверенного контекста
        Auth-->>Caller: PipelineError.Unauthenticated
    else контекст подтверждён
        Auth->>Checker: HasPermission("identity.users.create")
        alt разрешения Users.Create нет
            Auth-->>Caller: PipelineError.Forbidden (валидатор и handler не вызываются)
        else Users.Create есть
    Auth->>Validator: ExecuteAsync
    Note over Validator: CreateUserCommandValidator<br/>профиль, пароль, роль
    alt ошибки валидации
        Validator-->>Caller: PipelineError.ValidationFailed
    else ввод корректен
        Validator->>Handler: HandleAsync
        Handler->>Handler: null, отмена
        Handler->>Current: UserId
        Current-->>Handler: Guid или null
        alt UserId отсутствует или Guid.Empty
            Handler-->>Caller: бизнес-CreateUserResult.Unauthenticated
        else UserId задан
            alt Role == Admin и нет Users.CreateAdmin
                Handler->>Checker: HasPermission("identity.users.create-admin")
                Checker-->>Handler: false
                Handler-->>Caller: бизнес-CreateUserResult.Forbidden (порт не вызывается)
            else роль User или CreateAdmin есть
            Handler->>Handler: TimeProvider.GetUtcNow
            Handler->>Service: CreateAsAdministratorAsync(administratorId, account, role, createdAtUtc, ct)
            Service->>DB: BEGIN
            Service->>DB: SELECT is_active FROM identity.users WHERE id = @id FOR UPDATE
            alt вызывающий не найден или неактивен
                Service-->>Handler: AdministrativeUserCreationResult.Forbidden
                Handler-->>Caller: бизнес-CreateUserResult.Forbidden
            else вызывающий активен
                Service->>DB: SELECT r.name JOIN user_roles, roles FOR SHARE OF ur, r
                alt ролей не одна или это не Admin
                    Service-->>Handler: AdministrativeUserCreationResult.Forbidden
                    Handler-->>Caller: бизнес-CreateUserResult.Forbidden
                else вызывающий — активный Admin
                    Service->>Service: User.Create
                    Service->>Writer: CreateAsync(user, password, role, ct)
                    Writer->>DB: UserManager.CreateAsync и AddToRoleAsync
                    Writer->>DB: FOR SHARE на целевой роли и SaveChangesAsync
                    alt запись успешна
                        Writer-->>Service: User
                        Service->>DB: COMMIT
                        Service-->>Handler: User
                        Handler->>Handler: UserProfileMapper.MapRegistered
                        Handler-->>Caller: CreateUserResult с UserDto
                    else дубль или роль недоступна
                        Service->>Service: откат, ChangeTracker.Clear
                        Service-->>Handler: RegistrationConflict или RegistrationRoleUnavailable
                        Handler-->>Caller: соответствующий вариант
                    end
                end
            end
            end
        end
    end
        end
    end
```

**Зависимости обработчика.**

| Зависимость | Назначение |
|---|---|
| `IUserRegistrationService` | проверка полномочий и атомарное создание пользователя; реализация `UserRegistrationService` |
| `ICurrentUser` | идентификатор вызывающего из доверенных claims; реализация `CurrentUser` |
| `IPermissionChecker` | условная проверка `Users.CreateAdmin` при запросе роли `Admin`; для анонимного/неполного контекста и неизвестных имён возвращает `false` |
| `TimeProvider` | момент создания учётной записи |

**Результаты.** Внешний результат — `Result<CreateUserResult, PipelineError>`.
Ветка `PipelineError` содержит `Unauthenticated`/`Forbidden` конвейера и
`ValidationFailed`; в успешной ветке находится бизнес-`CreateUserResult`,
объявленный в `CreateUserCommand.cs`:
`UserDto`, `CreateUserResult.Unauthenticated`, `CreateUserResult.Forbidden`,
`RegistrationConflict`, `RegistrationRoleUnavailable`.

| Вариант | Когда возвращается |
|---|---|
| `UserDto` | пользователь с запрошенной ролью создан и транзакция зафиксирована |
| `CreateUserResult.Unauthenticated` | поздний/внутренний бизнес-вариант: `ICurrentUser.UserId` равен `null` или `Guid.Empty` в handler-е; порт и БД не затрагиваются. Через стандартный конвейер анонимный вызов раньше отклоняет декоратор как `PipelineError.Unauthenticated` |
| `CreateUserResult.Forbidden` | бизнес-вариант: (1) handler при `Role == Admin` не получил `Users.CreateAdmin` — порт не вызывается; либо (2) вызывающий отсутствует, неактивен, имеет не ровно одну роль или его единственная роль не `Admin` — транзакционная проверка, запись не начинается. Не `PipelineError.Forbidden` |
| `RegistrationConflict` | дубль нормализованного email или username |
| `RegistrationRoleUnavailable` | целевая роль отсутствует, её исходное имя не совпадает с каноническим или `AddToRoleAsync` не сработал |

**Ошибки валидации.** Валидатор — `CreateUserCommandValidator`. Он
наследует таблицу сообщений из раздела [Setup](#setup--первичная-настройка-первого-администратора)
для полей `email`, `username`, `password`, `firstName`, `lastName`,
`patronymic` и добавляет одно правило:

| Поле | Правило | Сообщение |
|---|---|---|
| `role` | значение проверяется через `role.IsKnown()` (только `Admin` или `User`; неизвестные и составные значения отклоняются) | «Укажите одну из ролей: Admin или User.» |

**Бизнес-отказы.** `CreateUserResult.Unauthenticated` — нет идентификатора
вызывающего; `CreateUserResult.Forbidden` — нет условного `Users.CreateAdmin`
при роли `Admin` либо в БД нет активной записи с единственной ролью `Admin`
(в том числе после удаления роли `Admin`); `RegistrationConflict` и
`RegistrationRoleUnavailable` — как в `Register`. Предварительная
авторизация (`PipelineError.Unauthenticated`/`Forbidden`) выполняется в
декораторе до валидации. При прямом вызове порта с `null`-учёткой,
пустым `administratorId` или неизвестной ролью — стандартные
`ArgumentNullException`/`ArgumentException`; обработчик получает уже
проверенную команду и непустой идентификатор.

**Транзакционная граница и изменяемые данные.** Явная EF-транзакция в
`UserRegistrationService.CreateAsAdministratorAsync`. До конца транзакции
удерживаются: `FOR UPDATE` на строке вызывающего в `identity.users`,
`FOR SHARE OF ur, r` на его назначениях и строках ролей, `FOR SHARE` на
строке целевой роли (в `UserAccountCreator`). Параллельные команды одного
администратора выполняются последовательно; разные администраторы не
блокируют друг друга. Бизнес-`Forbidden` транзакционной проверки
возвращается до записи и не требует очистки контекста; отказы конвейера и
условный `Forbidden` handler-а происходят до вызова порта. При успехе в одной
транзакции добавляются
`identity.users` и `identity.user_roles`; `identity.sessions` не
затрагивается. При любом выходе без commit — откат; `ChangeTracker.Clear()`
выполняется в `finally`, если commit не состоялся. Доказательство удержания
блокировок — интеграционный тест с независимым подключением.

**Исходники и тесты.**

- Исходники: [CreateUserCommand.cs](../Identity/Application/Features/CreateUser/CreateUserCommand.cs),
  [CreateUserCommandHandler.cs](../Identity/Application/Features/CreateUser/CreateUserCommandHandler.cs),
  [CreateUserCommandValidator.cs](../Identity/Application/Features/CreateUser/CreateUserCommandValidator.cs),
  [UserRegistrationService.cs](../Identity/Infrastructure/Registration/UserRegistrationService.cs),
  [UserAccountCreator.cs](../Identity/Infrastructure/Users/UserAccountCreator.cs),
  [UserRoleExtensions.cs](../Identity/Domain/Roles/UserRoleExtensions.cs),
  [IdentityPermissions.cs](../Identity/Application/Authorization/IdentityPermissions.cs),
  [PermissionChecker.cs](../Identity/Infrastructure/Authorization/PermissionChecker.cs).
- Unit-тесты: [CreateUserCommandTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/CreateUser/CreateUserCommandTests.cs),
  [CreateUserCommandHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/CreateUser/CreateUserCommandHandlerTests.cs),
  [RegistrationPipelineTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/RegistrationPipelineTests.cs),
  [IdentityAuthorizationPipelineTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/IdentityAuthorizationPipelineTests.cs).
- Интеграционные тесты: [IdentityRegistrationTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationTests.cs)
  (роли `User`/`Admin`, новый администратор, анонимный и обычный
  пользователь, деактивированный администратор),
  [IdentityRegistrationEdgeCaseTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityRegistrationEdgeCaseTests.cs)
  (гонки, неверный регистр роли, отсутствие роли `Admin`, лишняя роль,
  удержание блокировок, сбой сохранения),
  [IdentityAuthenticationTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityAuthenticationTests.cs)
  (реальный `CurrentUser` с доверенными claims),
  [IdentityAuthorizationTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityAuthorizationTests.cs)
  (реальная цепочка `Admin`/`User`, смена и деактивация роли, устаревшие
  claims против транзакционной проверки, `PipelineError` до валидации).

### Login — вход по email и паролю

**Назначение.** Проверить email и пароль, убедиться в активности учётной
записи и согласованности её ролей и профиля, затем выпустить новую
непрозрачную серверную сессию. Сырой токен возвращается вызывающему коду в
`LoginResult.Authenticated`. [Маршрут входа](AUTHENTICATION.md#вход-по-http)
устанавливает cookie и возвращает идентификатор, адрес и роль.

**Входные данные.** `LoginCommand` (файл
[LoginCommand.cs](../Identity/Application/Features/Login/LoginCommand.cs)):
`LoginCommand(string? email, string? password)`. Email обрезается по краям,
пароль сохраняется без изменений; `null` превращается в пустую строку.
`ToString()` возвращает только `LoginCommand`.

**Предусловия.**

- В `identity.users` есть запись с нормализованным email, совпадающим с
  нормализованным вводом. Регистр букв в email не важен.
- У пользователя есть сохранённый `PasswordHash`, запись активна, профиль
  проходит `UserProfileMapper`, назначена ровно одна известная роль.
- Применены миграции схемы `identity`.

**Контракт конвейера.**
`IPipeline<LoginCommand, Result<LoginResult, PipelineError>>` →
`AuthorizationDecorator<LoginCommand, LoginResult>` (политика
`[AllowAnonymous]`, checker не требуется и не вызывается) →
`ValidationDecorator<LoginCommand, LoginResult>` →
`CommandHandlerAdapter<LoginCommand, LoginResult>` →
`ICommandHandler<LoginCommand, LoginResult>` (`LoginCommandHandler`).
Валидатор — `LoginCommandValidator` (не наследует `UserCreationValidator`).

**Последовательность действий.**

1. `ValidationDecorator` проверяет `LoginCommandValidator`: email (обязателен,
   не длиннее 320, корректный формат) и пароль (не пустой, не длиннее 128;
   минимальная длина 12 на входе не проверяется). Ошибки дают
   `PipelineError.ValidationFailed` в ветке ошибки внешнего `Result`.
2. `LoginCommandHandler.HandleAsync` проверяет `command` на `null`, проверяет
   отмену и вызывает `IUserRepository.FindByEmailAsync(command.Email, ct)`.
   `UserRepository` нормализует email через `ILookupNormalizer.NormalizeEmail`
   (после `EmailRules.Normalize`) и читает `AsNoTracking` по
   `NormalizedEmail`. Возвращается снимок с `PasswordHash` и
   `SecurityStamp` либо `null`.
3. Обработчик **всегда** вызывает `IPasswordVerifier.VerifyAsync(user, password, ct)` —
   и для `null`, и для найденного пользователя. Для `null` или пустого
   `PasswordHash` выполняется проверка по фиктивному хешу с возвратом
   `false`. При успехе хеш не переписывается.
4. Если `user is null`, возвращается
   `LoginResult.InvalidCredentials("Пользователь с указанным email не найден.")`.
   Если пароль не совпал — `InvalidCredentials("Неверный пароль.")`. Если
   `!user.CanSignIn()` (запись неактивна) —
   `InvalidCredentials("Учётная запись деактивирована.")`. Во всех трёх
   случаях сессия не выпускается, роли не читаются.
5. Обработчик вызывает `IUserRepository.GetRoleNamesAsync(user.Id, ct)` и
   передаёт снимок и имена ролей в `UserProfileMapper.Map(user, roleNames)`.
   Нарушение (`UserProfileViolation`) превращается в `InvalidCredentials` с
   внутренним текстом: некорректный набор ролей, отсутствие email или
   username, отсутствие имени или фамилии, некорректное отчество.
6. Для валидного `UserDto` проверяется подтверждение email: роль `User` без
   подтверждения получает `InvalidCredentials`, роль `Admin` не требует подтверждения.
   Только после этого вызывается `ISessionIssuer.IssueAsync(user, ct)`.
   `SessionIssuer` проверяет аргумент и отмену, берёт момент времени из
   `TimeProvider`, генерирует токен и хеш через `ISessionTokenService`,
   создаёт `Session` доменной фабрикой с `SessionLifetime.Default` (12 часов).
   Затем в явной EF-транзакции читает
   `SELECT security_stamp FROM identity.users WHERE id = @id AND is_active FOR SHARE`.
   Если строка отсутствует, пуста или `SecurityStamp` не равен снимку
   `user.SecurityStamp`, возвращается `SessionIssueResult.CredentialsChanged`
   без вставки. Иначе `ISessionRepository.AddAsync` добавляет сессию в
   контекст, `IIdentityUnitOfWork.SaveChangesAsync` сохраняет её в
   транзакции, выполняется `CommitAsync`, и только после commit возвращается
   `SessionIssueResult.Issued(rawToken, expiresAtUtc)`. При `!committed` блок
   `finally` вызывает `DetachPreparedSession(session)`: если сессия была
   добавлена в контекст, отсоединяется только она, без `ChangeTracker.Clear()`.
7. Обработчик читает `SessionIssueResult`: `Issued` становится
   `LoginResult.Authenticated(dto, token, expiresAtUtc)`; `CredentialsChanged` —
   `LoginResult.InvalidCredentials("Учётные данные изменились во время входа.")`.
8. Адаптер помещает `LoginResult` в успешный вариант
   `Result<LoginResult, PipelineError>`.

```mermaid
sequenceDiagram
    actor Caller as Вызывающий код
    participant Pipeline as IPipeline
    participant Auth as AuthorizationDecorator (AllowAnonymous)
    participant Validator as ValidationDecorator
    participant Handler as LoginCommandHandler
    participant Users as IUserRepository
    participant Pwd as IPasswordVerifier
    participant Mapper as UserProfileMapper
    participant Issuer as SessionIssuer
    participant DB as PostgreSQL
    Caller->>Pipeline: ExecuteAsync(LoginCommand, ct)
    Pipeline->>Auth: ExecuteAsync (checker не требуется)
    Auth->>Validator: ExecuteAsync
    Note over Validator: LoginCommandValidator
    alt ошибки валидации
        Validator-->>Caller: PipelineError.ValidationFailed
    else ввод корректен
        Validator->>Handler: HandleAsync
        Handler->>Handler: null, отмена
        Handler->>Users: FindByEmailAsync(email, ct)
        Users->>DB: SELECT по normalized_email, AsNoTracking
        DB-->>Users: снимок User или null
        Users-->>Handler: User или null
        Handler->>Pwd: VerifyAsync(user, password, ct)
        Note over Pwd: для null или пустого хеша<br/>проверка по фиктивному хешу, false
        Pwd-->>Handler: true или false
        alt пользователь не найден, пароль неверен или запись неактивна
            Handler-->>Caller: LoginResult.InvalidCredentials
        else пароль верен и запись активна
            Handler->>Users: GetRoleNamesAsync(user.Id, ct)
            Users-->>Handler: имена ролей
            Handler->>Mapper: Map(user, roleNames)
            alt профиль или роли повреждены
                Mapper-->>Handler: UserProfileViolation
                Handler-->>Caller: LoginResult.InvalidCredentials
            else профиль валиден
                Mapper-->>Handler: UserDto
                Handler->>Issuer: IssueAsync(user, ct)
                Issuer->>Issuer: токен, SHA-256 хеш, Session.Create
                Issuer->>DB: BEGIN
                Issuer->>DB: SELECT security_stamp FOR SHARE
                alt владелец удалён, неактивен или stamp изменился
                    Issuer-->>Handler: SessionIssueResult.CredentialsChanged
                    Handler-->>Caller: LoginResult.InvalidCredentials
                else stamp совпал
                    Issuer->>DB: AddAsync, SaveChangesAsync, COMMIT
                    Issuer-->>Handler: SessionIssueResult.Issued с токеном и сроком
                    Handler-->>Caller: LoginResult.Authenticated
                end
            end
        end
    end
```

**Зависимости обработчика.** Только три прикладных порта; транзакция,
время, генерация токена и хеширование скрыты за `ISessionIssuer`.

| Зависимость | Назначение |
|---|---|
| `IUserRepository` | поиск снимка пользователя по email и чтение имён ролей; реализация `UserRepository` |
| `IPasswordVerifier` | проверка пароля по сохранённому хешу и фиктивная проверка; реализация `PasswordVerifier` |
| `ISessionIssuer` | выпуск и атомарное сохранение сессии с проверкой `SecurityStamp`; реализация `SessionIssuer` |

**Результаты.** `LoginResult` объявлен в `LoginCommand.cs`.

| Вариант | Данные и когда возвращается |
|---|---|
| `LoginResult.Authenticated(UserDto User, string SessionToken, DateTimeOffset ExpiresAtUtc)` | пароль верен, запись активна, профиль согласован, сессия зафиксирована. `SessionToken` — сырой токен для cookie; в БД хранится только хеш. `ToString()` не выводит токен, email, username и ФИО |
| `LoginResult.InvalidCredentials(string Message)` | неизвестный email, неверный пароль, деактивированная запись, нарушение профиля или ролей, `CredentialsChanged`. `Message` — внутренняя причина без email, пароля и ФИО; HTTP-слой для всех причин возвращает `401 identity.invalid_credentials` без выдачи сессии |

**Ошибки валидации.** Валидатор — `LoginCommandValidator`.

| Поле | Правило | Сообщение |
|---|---|---|
| `email` | обязательно | «Укажите email.» |
| `email` | не длиннее 320 символов | «Email не может быть длиннее 320 символов.» |
| `email` | формат `EmailAddressAttribute`, без пробельных и управляющих символов | «Укажите корректный email.» |
| `password` | обязательно | «Укажите пароль.» |
| `password` | не пробельный, не длиннее 128 символов; минимальная длина не проверяется | «Пароль не может быть длиннее 128 символов.» |

**Бизнес-отказы.** Все варианты — `LoginResult.InvalidCredentials` с
безопасным внутренним текстом: «Пользователь с указанным email не найден.»,
«Неверный пароль.», «Учётная запись деактивирована.», «Учётная запись
содержит некорректный набор ролей.», «Учётная запись не содержит email.»,
«Учётная запись не содержит username.», «Учётная запись не содержит имени.»,
«Учётная запись не содержит фамилии.», «Учётная запись содержит некорректное
отчество.», «Учётные данные изменились во время входа.». Отсутствие ролей,
несколько ролей или неизвестная роль дают первую из причин. Технические
исключения портов и выпуска не перехватываются.

**Транзакционная граница и изменяемые данные.** Проверка пароля выполняется
до всякой транзакции и не удерживает блокировок БД. Только выпуск сессии
открывает явную EF-транзакцию в `SessionIssuer`: `FOR SHARE` на строке
владельца, сравнение `SecurityStamp`, вставка в `identity.sessions`,
`SaveChangesAsync`, commit. В БД меняется только `identity.sessions` (одна
строка); `identity.users`, пароль и `SecurityStamp` не изменяются. Сырой
токен в БД не попадает. При отказе до commit транзакция откатывается; если
сессия уже была добавлена в контекст, отсоединяется только она, без
`ChangeTracker.Clear()`. Конкурентные входы одного пользователя совместимы
(`FOR SHARE`), разные пользователи не блокируют друг друга. Полный разбор —
в [AUTHENTICATION.md](AUTHENTICATION.md#конкурентная-выдача-и-смена-учётных-данных).

**Исходники и тесты.**

- Исходники: [LoginCommand.cs](../Identity/Application/Features/Login/LoginCommand.cs),
  [LoginCommandHandler.cs](../Identity/Application/Features/Login/LoginCommandHandler.cs),
  [LoginCommandValidator.cs](../Identity/Application/Features/Login/LoginCommandValidator.cs),
  [UserRepository.cs](../Identity/Infrastructure/Persistence/Repositories/UserRepository.cs),
  [PasswordVerifier.cs](../Identity/Infrastructure/Passwords/PasswordVerifier.cs),
  [SessionIssuer.cs](../Identity/Infrastructure/Sessions/SessionIssuer.cs),
  [SessionTokenService.cs](../Identity/Infrastructure/Sessions/SessionTokenService.cs),
  [Session.cs](../Identity/Domain/Sessions/Session.cs),
  [SessionLifetime.cs](../Identity/Application/Sessions/SessionLifetime.cs).
- Unit-тесты: [LoginCommandTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Login/LoginCommandTests.cs),
  [LoginCommandValidatorTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Login/LoginCommandValidatorTests.cs),
  [LoginValidationTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Login/LoginValidationTests.cs),
  [LoginCommandHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/Login/LoginCommandHandlerTests.cs),
  [PasswordVerifierTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Passwords/PasswordVerifierTests.cs),
  [SessionTokenServiceTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Sessions/SessionTokenServiceTests.cs),
  [SessionLifetimeTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Sessions/SessionLifetimeTests.cs),
  [SessionTokenFormatTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Sessions/SessionTokenFormatTests.cs),
  [SessionIssueResultTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Abstractions/Authentication/SessionIssueResultTests.cs).
- Интеграционные тесты: [IdentityAuthenticationTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityAuthenticationTests.cs)
  (вход с реальными адаптерами, хранение только хеша, TTL 12 часов,
  отсутствие rehash, отказы без сессий),
  [SessionIssuerTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/SessionIssuerTests.cs)
  (выпуск, `CredentialsChanged`, отмена, сбой, откат, конкурентные сценарии),
  [IdentityPersistenceTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityPersistenceTests.cs)
  (репозитории и единица работы).

### GetCurrentUser — профиль текущего пользователя

**Назначение.** Вернуть безопасный снимок `UserDto` текущего
аутентифицированного пользователя по его идентификатору из доверенных
claims. Запрос не принимает параметров: идентификатор нельзя подменить
извне. Профиль читается из БД заново, поэтому деактивация или повреждение
данных после аутентификации видны сразу. Сессия здесь не проверяется — это
делает `SessionAuthenticationHandler` через `ISessionValidator` до формирования
`ClaimsPrincipal`.

**Входные данные.** `GetCurrentUserQuery` (файл
[GetCurrentUserQuery.cs](../Identity/Application/Features/GetCurrentUser/GetCurrentUserQuery.cs)) —
пустая запись без свойств.

**Предусловия.**

- В текущем HTTP-контексте есть аутентифицированный `ClaimsPrincipal` с
  корректными непустыми GUID в claims `ClaimTypes.NameIdentifier` и
  `session_id`, а также известной ролью в claim `ClaimTypes.Role` (или тест
  подменил `ICurrentUser`). Политика `[RequireAuthentication]` проверяется
  `AuthorizationDecorator` до handler-а: без полного доверенного контекста
  возвращается `PipelineError.Unauthenticated`, профиль не читается.
- Пользователь с этим идентификатором существует, активен, имеет ровно одну
  известную роль и согласованный профиль. Иначе — `ProfileUnavailable` с
  внутренней причиной.

**Контракт конвейера.**
`IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>`
→ `AuthorizationDecorator<GetCurrentUserQuery, GetCurrentUserResult>`
(политика `[RequireAuthentication]`) → `QueryHandlerAdapter<GetCurrentUserQuery, GetCurrentUserResult>` →
`IQueryHandler<GetCurrentUserQuery, GetCurrentUserResult>`
(`GetCurrentUserQueryHandler`). Валидатора и `ValidationDecorator` нет;
внешний `Result<GetCurrentUserResult, PipelineError>` создаёт адаптер.

**Последовательность действий.**

1. Вызывающий код разрешает
   `IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>`
   и вызывает `ExecuteAsync(new GetCurrentUserQuery(), ct)`.
   `AuthorizationDecorator` при неполном/анонимном контексте возвращает
   `PipelineError.Unauthenticated` до вызова handler-а и чтения профиля.
2. `GetCurrentUserQueryHandler.HandleAsync` (при пропущенном декоратором
   полном контексте или прямом вызове) проверяет `query` на `null` и
   отмену, читает `ICurrentUser.UserId`. Если значение отсутствует, сразу
   возвращается бизнес-вариант `GetCurrentUserResult.Unauthenticated` без
   обращения к БД.
3. Иначе вызывается `IUserProfileReader.GetByIdAsync(userId, ct)`.
   `UserProfileReader` одной `AsNoTracking`-проекцией читает пользователя и
   подзапросом имена его ролей в `UserProfile`; `PasswordHash` и служебные
   поля Identity не загружаются. Если записи нет — `null`.
4. При `profile is null` возвращается
   `ProfileUnavailable("Профиль текущего пользователя не найден.")`; при
   `!profile.IsActive` —
   `ProfileUnavailable("Учётная запись текущего пользователя деактивирована.")`.
5. Для активного профиля вызывается `UserProfileMapper.Map(profile)`.
   Успешный результат — `UserDto`. Нарушение ролей или полей переводится в
   `ProfileUnavailable` с внутренним текстом: некорректный набор ролей,
   отсутствие email, отсутствие username, отсутствие имени, отсутствие
   фамилии, некорректное отчество.
6. Технические исключения чтения (БД, EF, сеть, отмена) пробрасываются и не
   маскируются `ProfileUnavailable`.

```mermaid
sequenceDiagram
    actor Caller as Вызывающий код
    participant Pipeline as IPipeline
    participant Auth as AuthorizationDecorator
    participant Checker as IPermissionChecker
    participant Adapter as QueryHandlerAdapter
    participant Handler as GetCurrentUserQueryHandler
    participant Current as ICurrentUser
    participant Reader as IUserProfileReader
    participant DB as PostgreSQL
    Caller->>Pipeline: ExecuteAsync(GetCurrentUserQuery, ct)
    Pipeline->>Auth: ExecuteAsync
    Auth->>Checker: IsAuthenticated
    alt нет полного доверенного контекста
        Auth-->>Caller: PipelineError.Unauthenticated (профиль не читается)
    else контекст подтверждён
    Auth->>Adapter: ExecuteAsync
    Adapter->>Handler: HandleAsync
    Handler->>Handler: null, отмена
    Handler->>Current: UserId
    Current-->>Handler: Guid или null
    alt идентификатор отсутствует
        Handler-->>Caller: GetCurrentUserResult.Unauthenticated
    else идентификатор задан
        Handler->>Reader: GetByIdAsync(userId, ct)
        Reader->>DB: SELECT профиля и ролей, AsNoTracking
        DB-->>Reader: строки или пусто
        Reader-->>Handler: UserProfile или null
        alt профиль не найден
            Handler-->>Caller: ProfileUnavailable с причиной
        else профиль деактивирован
            Handler-->>Caller: ProfileUnavailable с причиной
        else профиль активен
            Handler->>Handler: UserProfileMapper.Map(profile)
            alt роли или поля повреждены
                Handler-->>Caller: ProfileUnavailable с причиной
            else профиль валиден
                Handler-->>Caller: GetCurrentUserResult с UserDto
            end
        end
    end
    end
```

**Зависимости обработчика.**

| Зависимость | Назначение |
|---|---|
| `ICurrentUser` | `UserId`, `SessionId`, `Role`, `IsAuthenticated` из доверенных claims; реализация `CurrentUser` поверх `IHttpContextAccessor` |
| `IUserProfileReader` | чтение профиля и ролей без отслеживания; реализация `UserProfileReader` |

**Результаты.** Внешний результат — `Result<GetCurrentUserResult, PipelineError>`:
ветка `PipelineError` содержит `Unauthenticated` (политика требует только
личность), `ValidationFailed` не создаётся. В успешной ветке находится
бизнес-`GetCurrentUserResult`, объявленный в `GetCurrentUserQuery.cs` и
содержащий `UserDto`, `Unauthenticated` и `ProfileUnavailable(string Message)`.

| Вариант | Когда возвращается |
|---|---|
| `UserDto` | пользователь найден, активен, профиль и роль согласованы |
| `GetCurrentUserResult.Unauthenticated` | поздний/внутренний бизнес-вариант: `ICurrentUser.UserId` отсутствует в handler-е (прямой вызов или нестандартный checker); через стандартный конвейер неполный контекст раньше даёт `PipelineError.Unauthenticated`. Не `PipelineError` |
| `GetCurrentUserResult.ProfileUnavailable(Message)` | профиль не найден, деактивирован, роли или обязательные поля повреждены; `Message` — внутренняя причина без персональных данных |

**Ошибки валидации.** Отсутствуют: валидатора у запроса нет,
`ValidationFailed` не формируется. Отказ `AuthorizationDecorator` —
`PipelineError.Unauthenticated` в ветке ошибки внешнего `Result`.

**Бизнес-отказы.** [GetCurrentUserEndpoint](../Identity/Presentation/Endpoints/Authentication/GetCurrentUserEndpoint.cs)
записывает `ProfileUnavailable.Message` в журнал без персональных данных.
Для обоих отказов и отсутствия аутентификации на входе в конвейер
`GET /api/auth/me` возвращает `401 identity.unauthenticated`.

**Транзакционная граница и изменяемые данные.** Только чтение
`AsNoTracking`; транзакция не открывается, `ChangeTracker` остаётся пустым,
данные не изменяются. Деактивация или смена ролей, зафиксированные другим
контекстом, видны при следующем запросе.

**Исходники и тесты.**

- Исходники: [GetCurrentUserQuery.cs](../Identity/Application/Features/GetCurrentUser/GetCurrentUserQuery.cs),
  [GetCurrentUserQueryHandler.cs](../Identity/Application/Features/GetCurrentUser/GetCurrentUserQueryHandler.cs),
  [IUserProfileReader.cs](../Identity/Application/Abstractions/Persistence/IUserProfileReader.cs),
  [UserProfileReader.cs](../Identity/Infrastructure/Persistence/Repositories/UserProfileReader.cs),
  [IUserProfileReader.cs](../Identity/Application/Abstractions/Persistence/IUserProfileReader.cs),
  [CurrentUser.cs](../Identity/Infrastructure/Authentication/CurrentUser.cs),
  [IdentityClaimTypes.cs](../Identity/Infrastructure/Authentication/IdentityClaimTypes.cs),
  [PermissionChecker.cs](../Identity/Infrastructure/Authorization/PermissionChecker.cs),
  [AuthorizationDecorator`2.cs](../../../BuildingBlocks/Anonymizer.BuildingBlocks/Pipeline/Decorators/AuthorizationDecorator%602.cs).
- Unit-тесты: [GetCurrentUserQueryHandlerTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Features/GetCurrentUser/GetCurrentUserQueryHandlerTests.cs),
  [UserProfileMapperTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Users/Profiles/UserProfileMapperTests.cs),
  [UserDtoTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Users/Profiles/UserDtoTests.cs),
  [UserProfileTests.cs](../../../tests/Anonymizer.Identity.Tests/Application/Users/Profiles/UserProfileTests.cs),
  [CurrentUserTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/Authentication/CurrentUserTests.cs),
  [IdentityServiceCollectionExtensionsTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/IdentityServiceCollectionExtensionsTests.cs),
  [IdentityAuthorizationPipelineTests.cs](../../../tests/Anonymizer.Identity.Tests/Infrastructure/DependencyInjection/IdentityAuthorizationPipelineTests.cs).
- Интеграционные тесты: [IdentityAuthenticationTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityAuthenticationTests.cs)
  (`GetCurrentUser_WithTrustedClaims_ReturnsProfileDto`),
  [IdentityPersistenceTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/IdentityPersistenceTests.cs)
  (чтение профиля без хеша пароля и отслеживания),
  [SessionValidatorTests.cs](../../../tests/Anonymizer.Integration.Tests/Identity/SessionValidatorTests.cs)
  (валидатор сессии не заполняет `ICurrentUser`).

## Управление сессиями

| Сценарий | Входные поля | Действие |
|---|---|---|
| `LogoutCommand` | — | Завершает текущую сессию |
| `LogoutAllCommand` | — | Завершает все свои сессии |
| `LogoutOtherSessionsCommand` | — | Завершает остальные свои сессии |
| `RevokeSessionCommand` | `SessionId` | Завершает выбранную сессию владельца |
| `RevokeUserSessionCommand` | `UserId`, `SessionId` | Завершает выбранную сессию другого пользователя |
| `RevokeUserSessionsCommand` | `UserId` | Завершает все сессии другого пользователя |
| `GetMySessionsQuery` | — | Возвращает активные сессии владельца |
| `GetUserSessionsQuery` | `UserId` | Возвращает активные сессии указанного пользователя (административный запрос) |

Для команд внутренний результат равен `Result<Unit, OperationError>`, для запросов
`Result<IReadOnlyList<SessionDto>, OperationError>`. Наружная ошибка конвейера остаётся
`PipelineError`. Пустые идентификаторы отклоняет валидатор после авторизации.
Несуществующий объект, несовпадение владельца, отозванная сессия инициатора
и утрата прав дают одинаковый отказ `identity.session_unavailable`.

1. Обработчик передаёт управление `ISessionReader` либо `ISessionRevocationService`.
   Для чтения явно передаётся идентификатор владельца: `GetMySessions` берёт его
   из `ICurrentUser` с проверкой `TryGetNonEmpty`, а `GetUserSessions` получает из запроса. Для чтения чужих
   сессий сервис проверяет `Sessions.ReadOthers`; внешний административный
   запрос по-прежнему требует этого разрешения и для своего идентификатора.
2. `SessionReader` или `SessionRevocationService` получает один снимок вызывающего из `ICurrentUser`.
   В отдельном контексте, созданном через `IDbContextFactory<IdentityDbContext>`, и транзакции
   `SessionAccessGuard` блокирует строки пользователей по возрастанию
   идентификаторов через `FOR UPDATE`. Проверяет активность инициатора, его назначение
   и роль под `FOR SHARE` (`TryGetSingleRole`), актуальность его сессии и право на действие с чужими данными.
3. Для чтения сервис выбирает неотозванные, неистёкшие сессии владельца. Сначала
   идут недавно активные устройства. Токен и хеш в проекцию не входят.
4. Для отзыва сервис ограничивает выборку владельцем и условием команды.
   У каждой действующей сессии `Session.Revoke` фиксирует время, инициатора и причину.
   Один вызов `SaveChangesAsync` и одна фиксация охватывают весь набор.
   Повторное завершение уже неактивной сессии доступного владельца успешно и ничего
   не меняет. Повторный запрос с уже отозванным токеном не проходит аутентификацию.

Вход, взявший `FOR SHARE` первым, завершает выпуск до массового отзыва, и новая
сессия попадает в выборку. Если первым блокировку получил отзыв, следующий вход
допустим после фиксации. Отзыв не блокирует учётную запись и не меняет пароль.
При следующей проверке отозванного токена `SessionAuthenticationHandler`
удаляет cookie. При [выходе по HTTP](AUTHENTICATION.md#профиль-и-выход)
`LogoutEndpoint` удаляет её сразу после отзыва текущей сессии и возвращает `204`.

## ChangePassword

**T-0013.** Пользователь меняет собственный пароль, зная текущий. После
успеха требуется повторный вход на всех устройствах. Для восстановления пароля без текущей сессии предназначен
[сброс по ссылке](#resetpassword). При успехе Identity публикует
[PasswordChanged](ARCHITECTURE.md#событие-смены-пароля) в своём Outbox.
При доставке [Notifications](../../Notifications/docs/USE-CASES.md#приём-события-смены-пароля)
ставит письмо в очередь только при наличии подтверждённого адреса.

`ChangePasswordCommand(CurrentPassword, NewPassword)` зарегистрирована
через `AddValidatedCommandPipeline` с правилом `[RequireAuthentication]`.
Анонимный вызов получает `Unauthenticated` до проверки полей. Ошибки
ввода возвращаются через `ValidationFailed`. Пароли не выводятся в
сообщениях и строковом представлении команды.

1. `ChangePasswordCommandValidator` проверяет текущий пароль через
   `PasswordPolicy.IsValidLogin` (включая ранее созданные короткие пароли),
   новый — через `PasswordPolicy.IsValidCreation` (12–128 символов).
   Пустые и пробельные значения отклоняются. Обработчик передаёт поля
   в `IChangePasswordService`.
2. `ChangePasswordService` получает идентификаторы из `ICurrentUser`.
   Оба идентификатора должны быть непустыми (`TryGetNonEmpty`); иначе
  возвращается отказ до обращения к базе. До начала транзакции сервис
  читает снимок без отслеживания, проверяет
   текущий пароль через `IPasswordVerifier` и вычисляет новый хеш через
   `IPasswordHasher<User>`.
3. В транзакции сервис читает владельца с `SELECT ... FOR UPDATE`,
   сверяет `SecurityStamp` со снимком и проверяет активность записи,
   наличие ровно одной известной роли и текущей сессии среди активных
   сессий этого владельца. Если другая смена уже завершилась, проверка
   версии защищает её результат от перезаписи.
4. `User.ChangePassword` обновляет `PasswordHash`, `SecurityStamp` и
   `ConcurrencyStamp`. Каждая активная сессия, включая текущую, получает
   отзыв через `Session.Revoke` с причиной `PasswordChanged`. Сервис
   сохраняет историю предыдущих отзывов. Проверка токена не сравнивает
   `SecurityStamp`, поэтому одного обновления версии недостаточно.
5. Сервис создаёт `PasswordChanged` с новым идентификатором события,
   временем отзыва сессий и идентификатором заблокированного владельца.
   Издатель добавляет запись в `identity.outbox_messages` через тот же контекст.
6. Сервис сохраняет изменения через `IdentityUnitOfWork` и возвращает
   `Unit` только после фиксации. Неверный пароль и устаревшие данные
   дают `OperationError` с кодом `identity.password_change_denied`.
   Ошибка или отмена до фиксации откатывает смену пароля, отзыв сессий и событие.

```mermaid
sequenceDiagram
    participant P as Конвейер
    participant S as ChangePasswordService
    participant DB as PostgreSQL
    P->>S: Проверенные поля команды
    S->>DB: Прочитать снимок владельца
    S->>S: Проверить пароль и вычислить новый хеш
    S->>DB: Начать транзакцию и заблокировать владельца
    S->>DB: Проверить версию, роль и сессии
    alt Данные актуальны
        S->>S: Подготовить PasswordChanged
        S->>DB: Сохранить хеш, версии, отзывы и запись Outbox
        S->>DB: Зафиксировать транзакцию
        S-->>P: Unit
    else Данные устарели
        S->>DB: Откатить транзакцию
        S-->>P: OperationError
    end
```

Два возможных порядка при конкуренции со входом:

- **Смена пароля получила блокировку первой.** Вход ждёт на `FOR SHARE` в
  `SessionIssuer`. После commit смены вход читает новую строку: если
  `SecurityStamp` изменился, снимок `user.SecurityStamp` из старого чтения
  не совпадёт и будет возвращён `CredentialsChanged`; если запись
  деактивирована или удалена — тоже `CredentialsChanged`. Новая сессия по
  старому паролю не создаётся, в `identity.sessions` не появляется строка.
- **Вход получил `FOR SHARE` первым.** `SessionIssuer` вставляет и
  фиксирует сессию; смена пароля ждёт освобождения разделяемой блокировки,
  затем получает блокировку записи и в своей транзакции отзывает все
  активные сессии пользователя, включая только что зафиксированную
  конкурентную. После завершения смены активных сессий по старому паролю не
  остаётся. Уже выданный токен может быть возвращён вызывающему коду входа,
  но при первой же проверке `SessionValidator` увидит `revoked_at_utc` и
  откажет.

## Одноразовые ссылки

[Команды](../Identity/Application/Features) используют
[IEmailConfirmationService](../Identity/Application/Abstractions/Services/IEmailConfirmationService.cs) или
[IPasswordResetService](../Identity/Application/Abstractions/Services/IPasswordResetService.cs). Их реализации — [EmailConfirmationService](../Identity/Infrastructure/Passwords/EmailConfirmationService.cs) и [PasswordResetService](../Identity/Infrastructure/Passwords/PasswordResetService.cs), использующие общий
[механизм одноразовых ссылок](../Identity/Infrastructure/Passwords/EmailActionService.cs).
Проверка полей выполняется перед началом транзакции. Для корректного адреса
ответ на запрос письма одинаков независимо от наличия и состояния владельца.
Повтор в течение минуты для того же назначения не создаёт второе событие.
Следующий принятый запрос заменяет предыдущую ссылку.

Для погашения ссылки после перезапуска экземплярам нужна общая
[настройка ключей хоста](../../../Hosts/Anonymizer.Web.Api/README.md#ключи-защиты-данных).
Identity использует предоставленный хостом механизм защиты. Однократность
проверяется по состоянию запроса в базе и сохраняется при смене экземпляра.

### RequestEmailConfirmation

После [самостоятельной регистрации](#register--самостоятельная-регистрация)
или административного создания учётной записи с ролью `User` первое письмо
запрашивается автоматически при настроенной доставке. Команда доступна и для повторной отправки.
Вход обычного пользователя разрешён только после подтверждения почты;
администратор может войти сразу. Если доставка отключена, обычный пользователь
сможет подтвердить адрес после её настройки и запроса письма.

Для активного владельца с неподтверждённым адресом команда сохраняет
время и отпечаток запроса в `identity.user_tokens` и публикует
`EmailConfirmationRequested` одной транзакцией. Срок действия составляет 24 часа.
[Notifications](../../Notifications/docs/USE-CASES.md#одноразовые-ссылки)
получает данные перед отправкой. В событии нет адреса и секрета.

### ConfirmEmail

Команда проверяет защиту ссылки и блокирует строку пользователя на запись.
Под блокировкой сверяет отпечаток, назначение и срок, вызывает
`User.ConfirmEmail()` и удаляет запись запроса в той же транзакции.
Повторное подтверждение, в том числе конкурентное, возвращает
`identity.invalid_email_action`. Активные сессии сохраняются.

### RequestPasswordReset

Запрос доступен только активному владельцу подтверждённого адреса.
Он проходит тот же путь, что запрос подтверждения, но публикует событие `PasswordResetRequested`. Срок действия составляет
30 минут. Подмена назначения, смена адреса или версии учётных данных
делают ссылку непригодной.

### ResetPassword

Валидатор применяет `PasswordPolicy.IsValidCreation`. В транзакции с
блокировкой владельца команда повторно проверяет запрос и вызывает
`ChangePasswordService.ApplyAsync`. Этот же метод используется при
[обычной смене пароля](#changepassword). Он меняет хеш и версию учётных
данных, отзывает активные сессии и публикует `PasswordChanged`.
Вместе с ними фиксируется удаление запроса. При сбое записи события
прежний пароль, сессии и ссылка сохраняются.
