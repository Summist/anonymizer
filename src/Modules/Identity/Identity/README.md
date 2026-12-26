# Модуль Identity

Модуль локальной идентификации и аутентификации Anonymizer. Он отвечает за
первичную настройку первого администратора, самостоятельную регистрацию
обычного пользователя после настройки, административное создание пользователя
с выбором роли, вход по email и паролю, серверные сессии и чтение профиля
текущего пользователя. Внешние провайдеры, восстановление пароля, rate limiting,
подтверждение email, аудит, cookie-аутентификация и HTTP-эндпоинты в этот срез
не входят: регистрация реализована в Domain/Application/Infrastructure и не
является готовым HTTP-сценарием.

Архитектурные решения:
[ADR-0002](../../../../docs/decisions/ADR-0002-identity-local-auth.md) (включая
дополнение от 2026-12-26 о регистрации и административном создании) и
[ADR-0004](../../../../docs/decisions/ADR-0004-cqrs-validation-pipeline.md).

## Границы и слои

```text
Domain/
  Users/       User, EmailRules, UsernameRules, PersonNameRules, PasswordPolicy
  Roles/       Role, UserRole, UserRoleExtensions (TryGetRoleName, TryParseRoleName)
  Sessions/    Session
  Errors/      IdentityErrorCodes
Application/
  Abstractions/            IInitialSetupService, IUserRegistrationService
                           (+ SelfRegistrationResult, AdministrativeUserCreationResult),
                           IIdentityUnitOfWork, IUserRepository, ICurrentUser,
                           IUserProfileReader и порты Login
  Common/                  UserAccountInput, UserCreationValidator`1,
                           RegistrationConflict, RegistrationRoleUnavailable,
                           UserDto, UserProfileMapper, UserProfileViolation
  Features/Setup/          SetupCommand, SetupResult, валидатор, бизнес-обработчик
  Features/Register/       RegisterCommand, RegisterResult, валидатор, бизнес-обработчик
  Features/CreateUser/     CreateUserCommand, CreateUserResult, валидатор, бизнес-обработчик
  Features/Login/          LoginCommand, LoginResult, валидатор, бизнес-обработчик
  Features/GetCurrentUser/ IUserProfileReader, UserProfile, запрос, результат, обработчик
Infrastructure/
  Persistence/             IdentityDbContext, конфигурации EF Core и миграции
  Setup/                   InitialSetupService
  Registration/            UserRegistrationService, UserAccountWriter,
                           UserAccountWriteResult (internal)
  DependencyInjection/     AddIdentityModule
```

`Domain` не зависит от FluentValidation, `DbContext` и ASP.NET Core (осознанное
исключение — наследование `User`/`Role` от типов ASP.NET Core Identity).
`Application` не зависит от EF Core. `Infrastructure` реализует порты и
регистрирует модуль. Слоя `Presentation` и публичного проекта `*.Contracts` в
этом срезе нет.

## Сценарии и конвейер

Существующие CQRS-контракты не менялись. Бизнес-обработчики возвращают только
бизнес-результат и не содержат FluentValidation. Публичный контракт сценария —
`IPipeline<TRequest, TResponse>` из `BuildingBlocks.Pipeline`:

| Сценарий | Бизнес-обработчик | Внешний контракт |
|---|---|---|
| Первичная настройка | `SetupCommandHandler : ICommandHandler<SetupCommand, SetupResult>` | `IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>` |
| Самостоятельная регистрация | `RegisterCommandHandler : ICommandHandler<RegisterCommand, RegisterResult>` | `IPipeline<RegisterCommand, Result<RegisterResult, ValidationFailed>>` |
| Административное создание | `CreateUserCommandHandler : ICommandHandler<CreateUserCommand, CreateUserResult>` | `IPipeline<CreateUserCommand, Result<CreateUserResult, ValidationFailed>>` |
| Вход | `LoginCommandHandler : ICommandHandler<LoginCommand, LoginResult>` | `IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>` |
| Текущий пользователь | `GetCurrentUserQueryHandler : IQueryHandler<GetCurrentUserQuery, GetCurrentUserResult>` | `IPipeline<GetCurrentUserQuery, GetCurrentUserResult>` без валидационной обёртки |

Для валидируемых сценариев поток:

```text
IPipeline<TCommand, Result<TResult, ValidationFailed>>
  → ValidationDecorator<TCommand, TResult>
      → ValidatedCommandHandlerAdapter<TCommand, TResult>
          → ICommandHandler<TCommand, TResult>
```

Бизнес-union не содержит `ValidationFailed`:

- `SetupResult(UserDto, SetupAlreadyInitialized, InitialSetupFailed)`;
- `RegisterResult(UserDto, RegisterResult.SetupRequired, RegistrationConflict,
  RegistrationRoleUnavailable)`;
- `CreateUserResult(UserDto, CreateUserResult.Unauthenticated,
  CreateUserResult.Forbidden, RegistrationConflict,
  RegistrationRoleUnavailable)`;
- `LoginResult(LoginResult.Authenticated, LoginResult.InvalidCredentials)`;
- `GetCurrentUserResult(UserDto, GetCurrentUserResult.Unauthenticated,
  GetCurrentUserResult.ProfileUnavailable)`.

Ошибки FluentValidation находятся только во внешнем
`Result<TResult, ValidationFailed>`. Бизнес-отказы остаются внутри успешного
внешнего `Result`. На границе результат читается двумя исчерпывающими
`switch`: сначала внешний `Result`, затем бизнес-union.
`GetCurrentUserQuery` не валидируется: для него нет ни `ValidationDecorator`,
ни `Result<..., ValidationFailed>`, ни валидаторов; адаптер передаёт
`GetCurrentUserResult` напрямую.

## Регистрация и административное создание

### Самостоятельная регистрация (`Register`)

- `RegisterCommand(email, username, password, firstName, lastName,
  patronymic = null)` не содержит роли: сценарий всегда создаёт пользователя с
  ролью `User`. `RegisterCommandValidator` наследует общие правила
  `UserCreationValidator<RegisterCommand>` и не добавляет своих.
- `RegisterCommandHandler` зависит от `IUserRegistrationService` и
  `TimeProvider`; `ICurrentUser` не используется, то есть аутентификация в
  сценарии не проверяется. Обработчик передаёт нормализованные данные и момент
  времени порту `RegisterAsync(UserAccountInput, DateTimeOffset,
  CancellationToken)` и переводит `SelfRegistrationResult` в `RegisterResult`.
- `UserRegistrationService.RegisterAsync` открывает явную EF-транзакцию и до
  создания записи проверяет, есть ли в системе хотя бы один пользователь. Если
  пользователей нет, транзакция откатывается и возвращается
  `RegisterResult.SetupRequired`: до завершения первичной настройки
  самостоятельная регистрация запрещена и не позволяет обойти bootstrap первого
  администратора.
- Дубли нормализованных email или username дают `RegistrationConflict`.
  Отсутствие роли `User`, неверный исходный регистр её имени в БД или
  неуспешный `AddToRoleAsync` дают `RegistrationRoleUnavailable` с откатом.
  Успех возвращает `UserDto` с ролью `User`.
- Сессия, cookie и автоматический вход не создаются.

### Административное создание (`CreateUser`)

- `CreateUserCommand(email, username, password, firstName, lastName,
  UserRole role, patronymic = null)` принимает роль `User` или `Admin`.
  `CreateUserCommandValidator` наследует общие правила профиля и пароля и
  дополнительно проверяет роль через
  `UserRoleExtensions.TryGetRoleName(role, out _)`; неизвестные и составные
  значения отклоняются сообщением «Укажите одну из ролей: Admin или User.».
- `CreateUserCommandHandler` зависит от `IUserRegistrationService`,
  `ICurrentUser` и `TimeProvider`. Если `ICurrentUser.UserId` отсутствует
  (`null`) или равен `Guid.Empty`, возвращается
  `CreateUserResult.Unauthenticated` без обращения к БД; `SessionId` при этом
  не проверяется. Предотменённый токен даёт `OperationCanceledException` до
  этого бизнес-исхода.
- Иначе вызывается
  `CreateAsAdministratorAsync(Guid administratorId, UserAccountInput account,
  UserRole role, DateTimeOffset createdAtUtc, CancellationToken)`. Сервис
  проверяет контракт аргументов (`null`-учётка → `ArgumentNullException`,
  пустой идентификатор или неизвестная роль → `ArgumentException`) и в явной
  транзакции проверяет активность и роли вызывающего. Требуется единственная
  роль с точным именем `Admin`. Если запись отсутствует, неактивна или набор
  ролей отличается, результатом будет `Forbidden`.
- `LockAndCheckAdministratorAsync` блокирует строку пользователя через
  `FOR UPDATE`, затем читает его назначения и роли с `FOR SHARE`. Их нельзя
  изменить до завершения транзакции. Параллельные команды одного
  администратора ждут завершения предыдущей команды.
- После успешной авторизации создаётся пользователь с запрошенной ролью.
  Отсутствие целевой роли, неверный исходный регистр её имени или неуспешный
  `AddToRoleAsync` дают `RegistrationRoleUnavailable` и откат. Успех
  возвращает `UserDto` с запрошенной ролью. Новый администратор не получает
  сессию, но может сразу выполнять эту команду: полномочия каждый раз читаются
  из БД.
- Авторизация проверяется раньше целевой роли. Поэтому при удалённой роли
  `Admin` каскад уже снял назначение с вызывающего, и `CreateUser(Admin)`
  возвращает `Forbidden` до проверки целевой роли.

### Запись учётной записи, атомарность и уникальность

- `UserAccountWriter` (`Infrastructure/Registration`, `internal`) — общее место
  записи нового пользователя и назначения роли для `InitialSetupService` и
  `UserRegistrationService`. `CreateAsync` вызывает `UserManager.CreateAsync`
  (хеширование пароля), получает каноническое имя роли через
  `TryGetRoleName`, ищет роль по `NormalizedName` с `FOR SHARE`, проверяет `Name`
  через `TryParseRoleName` против канонического имени (регистр должен
  совпадать), назначает роль через `AddToRoleAsync(canonical)` и явно вызывает
  `SaveChangesAsync`. Компонент не открывает транзакцию, не
  фиксирует и не откатывает её, не очищает `ChangeTracker` и не перехватывает
  исключения. Его внутренний результат —
  `UserAccountWriteResult(User, CreationRejected, RoleUnavailable)`.
- `InitialSetupService` сохраняет прежнюю границу транзакции, включая
  явную EF-транзакцию, `LOCK TABLE identity.users IN EXCLUSIVE MODE`, проверку
  пустоты `identity.users`, приоритет доменной ошибки профиля, откат с
  `ChangeTracker.Clear()` и прежние `InitialSetupFailureReason`. При
  отсутствии роли `Admin` или несовпадении её исходного имени (`admin` вместо
  `Admin`) транзакция откатывается, чтобы настройку можно было повторить после
  исправления роли.
- `UserRegistrationService` проверяет разные предусловия в `RegisterAsync` и
  `CreateAsAdministratorAsync`. Оба метода передают открытую транзакцию в
  `CreateAndCommitAsync`. Он возвращает единый внутренний `RegistrationWriteResult`
  и фиксирует только успешно записанного пользователя с ролью. Гонки за
  адрес и имя пользователя разрешают уникальные индексы PostgreSQL.
- `RegistrationConflict` возвращается только в двух случаях:
  непустой набор кодов `IdentityResult` целиком состоит из `DuplicateEmail`
  и/или `DuplicateUserName`; либо в цепочке `DbUpdateException` есть
  `PostgresException` с SQLSTATE `23505` и именем индекса
  `ux_users_normalized_email` или `ux_users_normalized_user_name`. Прочие
  отказы `IdentityResult` дают откат и `InvalidOperationException`, в тексте
  которой только коды Identity без описаний и персональных данных. Прочие
  `DbUpdateException`, технические исключения, отмена и сбои commit не
  маскируются бизнес-исходом.
- При выходе без фиксации транзакция откатывается. Если запись уже началась,
  сервис очищает `ChangeTracker` также при отмене или техническом сбое.
  `SetupRequired` и `Forbidden` возвращаются до записи и не затрагивают
  отслеживание. Регистрация не создаёт сессий, cookie и автовхода.

## Общие правила профиля и пароля

`UserAccountInput` (`Application/Common`) — абстрактный базовый тип
`SetupCommand`, `RegisterCommand` и `CreateUserCommand`. Он в конструкторе
нормализует email и username (удаляет пробелы по краям), ФИО (удаляет краевые
пробелы и схлопывает повторные обычные пробелы) и необязательное отчество
(пустая или пробельная строка становится `null`), а пароль сохраняет без
изменений. Общий `UserAccountInput.ToString()` возвращает только имя типа.
Производные команды не могут переопределить этот метод.

`UserCreationValidator<TCommand>` (`Application/Common`) — общий набор правил
и сообщений FluentValidation для email, username, пароля по политике создания,
имени, фамилии и отчества. Он не обращается к БД. `SetupCommandValidator` и
`RegisterCommandValidator` его только наследуют; `CreateUserCommandValidator`
добавляет проверку роли. Доменные правила остаются в `Domain/Users`:

- Email нормализуется удалением пробелов по краям, длина — до 320 символов;
  формат проверяется `EmailAddressAttribute` с дополнительным запретом
  пробельных и управляющих символов. Регистр сохраняется; апостроф допустим.
- Username нормализуется удалением пробелов по краям; длина 3–50; только
  латинские буквы, цифры, `.`, `_`, `-`.
- ФИО: удаление краевых пробелов и схлопывание повторных обычных пробелов;
  длина до 100; буквы Unicode, пробел, дефис, апостроф. Отчество необязательно;
  пробельное значение нормализуется в `null`.
- Пароль при создании — 12–128 символов, без требований к составу; на входе
  допускается любой непустой пароль до 128 символов (минимальная длина входа не
  применяется), пароль не обрезается.

`UserRoleExtensions.TryGetRoleName(UserRole, out string)` возвращает точные
имена `Admin`/`User` через `nameof` и явный `switch` без `Enum.ToString()` и
зависимости от культуры; неизвестное или составное значение даёт `false` и
пустую строку. На него переведены `Role.Create`, валидатор `CreateUser`,
`UserAccountWriter`, `UserRegistrationService` и `UserProfileMapper.MapCreated`.
`TryParseRoleName` по-прежнему разбирает исходные имена ролей из БД и не
подменяет неизвестное имя.

`UserProfileMapper` (`Application/Common`) — единая точка проверки и
нормализации профиля и ролей. `Map(User, IReadOnlyList<string>)` возвращает
`Result<UserDto, UserProfileViolation>` для чтения сохранённого профиля;
`MapCreated(User, UserRole)` проверяет каноническое имя уже назначенной роли
через `TryGetRoleName` (неизвестное значение enum → `InvalidRoleSet`) и
вызывает общее ядро. Типизированная причина нарушения:
`InvalidRoleSet | InvalidEmail | InvalidUsername | InvalidFirstName |
InvalidLastName | InvalidPatronymic`; порядок проверки детерминирован: роли,
email, username, имя, фамилия, отчество. Нарушение не содержит персональных
данных; `SetupCommandHandler` переводит его в `InitialSetupFailed`,
`LoginCommandHandler` — в `LoginResult.InvalidCredentials`,
`GetCurrentUserQueryHandler` — в `GetCurrentUserResult.ProfileUnavailable`, а
обработчики `Register` и `CreateUser` вызывают общий `MapRegistered`.
Он сообщает о нарушении контракта порта через `InvalidOperationException`. Неактивность и отсутствие записи остаются
отдельными бизнес-исходами.

## Сессии и первичная настройка

`IIdentityUnitOfWork` — обязательный локальный порт сохранения Identity; он не
удалён и не переименован. `ISessionRepository.AddAsync` только добавляет
сущность в контекст, а `LoginCommandHandler` после выпуска и подготовки сессии
ровно один раз вызывает `IIdentityUnitOfWork.SaveChangesAsync`. Сценарий Login
зависит от `IUserRepository`, `IPasswordVerifier`, `ISessionTokenService`,
`ISessionRepository`, `IIdentityUnitOfWork` и `TimeProvider`. Сырой токен в БД
не хранится; строковое представление результата не содержит токен и PII.
Новые сценарии регистрации сессии не создают.

Первичная настройка идёт через `IInitialSetupService` и
`InitialSetupService`: исключительная блокировка таблицы сериализует
параллельные вызовы setup, после успешного создания пользователя и назначения
точного имени роли `Admin` транзакция фиксируется; при уже существующих
пользователях возвращается `SetupAlreadyInitialized`, при отказе создания или
назначения роли — `InitialSetupFailed` с прежней причиной и откатом. Подробный
порядок шагов и общий writer описаны выше в разделах о регистрации.

## Регистрация DI

`AddIdentityModule(services, connectionString)` регистрирует контекст,
Identity Core/EF stores, scoped `IInitialSetupService`, scoped
`IUserRegistrationService → UserRegistrationService`,
`TryAddSingleton(TimeProvider.System)` и конвейеры через общие расширения
`Anonymizer.BuildingBlocks.DependencyInjection`:

```csharp
services.AddValidatedCommandPipeline<
    SetupCommand, SetupResult, SetupCommandHandler, SetupCommandValidator>();
services.AddValidatedCommandPipeline<
    RegisterCommand, RegisterResult, RegisterCommandHandler, RegisterCommandValidator>();
services.AddValidatedCommandPipeline<
    CreateUserCommand, CreateUserResult, CreateUserCommandHandler, CreateUserCommandValidator>();
services.AddValidatedCommandPipeline<
    LoginCommand, LoginResult, LoginCommandHandler, LoginCommandValidator>();
services.AddQueryPipeline<
    GetCurrentUserQuery, GetCurrentUserResult, GetCurrentUserQueryHandler>();
```

Обработчики, адаптеры, валидаторы и конвейеры scoped; `TimeProvider` singleton
через `TryAddSingleton`. Внутренние handler-ы скрыты keyed-регистрацией и не
доступны как обычные сервисы. Дополнительные валидаторы добавляются
`AddCommandValidator<TCommand, TValidator>()`; все валидаторы выполняются в
порядке регистрации. `ICurrentUser` модуль не регистрирует: его должна
предоставить будущая production-инфраструктура или хост.

## Что реализовано не полностью

- `IUserRegistrationService` уже имеет production-реализацию
  `UserRegistrationService`; конвейер `Register` и Setup разрешаются из
  реального модуля и работают с PostgreSQL. `CreateUser` зарегистрирован в DI,
  но для разрешения из контейнера требует регистрацию `ICurrentUser`, которой
  в production пока нет (в тестах используется `FakeCurrentUser`).
- Production-реализаций `IUserRepository`, `IPasswordVerifier`,
  `ISessionTokenService`, `ISessionRepository`, `IIdentityUnitOfWork`,
  `ICurrentUser` и `IUserProfileReader` по-прежнему нет: для них есть контракты
  и тестовые фейки. Поэтому конвейеры `Login` и `GetCurrentUser` разрешаются
  только с подстановкой портов; эти сценарии не готовы к production.
- `Web.Api` не подключает `AddIdentityModule`; HTTP-эндпоинтов (включая
  регистрацию), cookie-слоя, CSRF, Presentation и фронтенда для этих сценариев
  нет. Rate limiting, подтверждение email, аудит, защита последнего
  администратора и логирование новых действий не реализованы.
  Самостоятельная регистрация не должна
  публиковаться как HTTP-сценарий до появления согласованных мер безопасности.

## Проверка

Фактический прогон ветки на 2026-12-26: сборка `Debug` — 0 предупреждений и
0 ошибок; всего **423 теста, 0 падений и 0 пропусков**:

- `Anonymizer.BuildingBlocks.Tests` — 35;
- `Anonymizer.Identity.Tests` — 332 (включая `UserRoleNameTests`,
  `RegisterCommandHandlerTests`, `CreateUserCommandHandlerTests`,
  `RegistrationPipelineTests`, `RegisterCommandTests`, `CreateUserCommandTests`);
- `Anonymizer.Integration.Tests` — 56 (включая `IdentityRegistrationTests` — 15
  и `IdentityRegistrationEdgeCaseTests` — 13).

Команды:

```bash
dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m
dotnet test src/Anonymizer.slnx --no-build -v:q

dotnet test src/tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj --nologo -v:q
dotnet test src/tests/Anonymizer.Identity.Tests/Anonymizer.Identity.Tests.csproj --nologo -v:q
dotnet test src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj --nologo -v:q
```

`Anonymizer.Identity.Tests` и `Anonymizer.BuildingBlocks.Tests` не требуют
PostgreSQL и Docker. `Anonymizer.Integration.Tests` использует Testcontainers и
Docker-образ `postgres:18`; в нём проверяются setup, `Register` и `CreateUser`
на реальном PostgreSQL, включая откаты, дубли и конкурентные сценарии.
Подробнее о покрытии и непокрытых ветках — в
[docs/TESTING.md](../../../../docs/TESTING.md).
