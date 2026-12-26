# Модуль Identity

Модуль локальной идентификации и аутентификации Anonymizer. Он отвечает за
первичную настройку первого администратора, вход по email и паролю, серверные
сессии и чтение профиля текущего пользователя. Внешние провайдеры, регистрация
пользователей, восстановление пароля, rate limiting, cookie-аутентификация и
HTTP-эндпоинты в текущий срез не входят.

Архитектурные решения: [ADR-0002](../../../../docs/decisions/ADR-0002-identity-local-auth.md)
и [ADR-0004](../../../../docs/decisions/ADR-0004-cqrs-validation-pipeline.md).

## Границы и слои

```text
Domain/
  Users/       User, EmailRules, UsernameRules, PersonNameRules, PasswordPolicy
  Roles/       Role, UserRole, UserRoleExtensions
  Sessions/    Session
  Errors/      IdentityErrorCodes
Application/
  Abstractions/            IInitialSetupService, IIdentityUnitOfWork и порты Login
  Common/                  UserDto, UserProfileMapper, UserProfileViolation
  Features/Setup/          SetupCommand, SetupResult, валидатор, бизнес-обработчик
  Features/Login/          LoginCommand, LoginResult, валидатор, бизнес-обработчик
  Features/GetCurrentUser/ IUserProfileReader, UserProfile, запрос, результат, обработчик
Infrastructure/
  Persistence/             IdentityDbContext, конфигурации EF Core и миграции
  Setup/                   InitialSetupService
  DependencyInjection/     AddIdentityModule
```

`Domain` не зависит от FluentValidation, `DbContext` и ASP.NET Core (осознанное
исключение — наследование `User`/`Role` от типов ASP.NET Core Identity).
`Application` не зависит от EF Core. `Infrastructure` реализует порты и
регистрирует модуль.

## Сценарии и конвейер

Существующие CQRS-контракты не менялись. Бизнес-обработчики возвращают только
бизнес-результат и не содержат FluentValidation. Публичный контракт сценария —
`IPipeline<TRequest, TResponse>` из `BuildingBlocks.Pipeline`:

| Сценарий | Бизнес-обработчик | Внешний контракт |
|---|---|---|
| Первичная настройка | `SetupCommandHandler : ICommandHandler<SetupCommand, SetupResult>` | `IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>` |
| Вход | `LoginCommandHandler : ICommandHandler<LoginCommand, LoginResult>` | `IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>` |
| Текущий пользователь | `GetCurrentUserQueryHandler : IQueryHandler<GetCurrentUserQuery, GetCurrentUserResult>` | `IPipeline<GetCurrentUserQuery, GetCurrentUserResult>` без валидационной обёртки |

Для валидируемых сценариев поток:

```text
IPipeline<TCommand, Result<TResult, ValidationFailed>>
  → ValidationDecorator<TCommand, TResult>
      → ValidatedCommandHandlerAdapter<TCommand, TResult>
          → ICommandHandler<TCommand, TResult>
```

`SetupResult` не содержит `ValidationFailed`:
`SetupResult(UserDto, SetupAlreadyInitialized, InitialSetupFailed)`.
`LoginResult` не содержит `ValidationFailed`:
`LoginResult(LoginResult.Authenticated, LoginResult.InvalidCredentials)`.
Ошибки FluentValidation находятся только во внешнем
`Result<TResult, ValidationFailed>`. Бизнес-отказы (`SetupAlreadyInitialized`,
`InitialSetupFailed`, `LoginResult.InvalidCredentials`) остаются внутри бизнес-union
успешного внешнего `Result`. На границе результат читается двумя исчерпывающими
`switch`: сначала внешний `Result`, затем бизнес-union.

`GetCurrentUserQuery` не валидируется: для него нет ни `ValidationDecorator`, ни
`Result<..., ValidationFailed>`, ни валидаторов. Адаптер передаёт
`GetCurrentUserResult` напрямую.

## Правила профиля и пароля

`EmailRules`, `UsernameRules`, `PersonNameRules` и `PasswordPolicy` в
`Domain/Users` — единый источник нормализации и проверок для валидаторов
FluentValidation, доменной фабрики `User.Create`, `SetupCommand`/`LoginCommand`
и EF-конфигурации. Валидаторы остаются в `Application` и не содержат
дублирующих предикатов.

- Email нормализуется удалением пробелов по краям, длина — до 320 символов;
  формат проверяется `EmailAddressAttribute` с дополнительным запретом пробельных
  и управляющих символов. Регистр сохраняется; апостроф допустим.
- Username нормализуется удалением пробелов по краям; длина 3–50; только
  латинские буквы, цифры, `.`, `_`, `-`.
- ФИО: удаление краевых пробелов и схлопывание повторных обычных пробелов;
  длина до 100; буквы Unicode, пробел, дефис, апостроф. Отчество необязательно;
  пробельное значение нормализуется в `null`.
- Пароль при создании — 12–128 символов, без требований к составу; на входе
  допускается любой непустой пароль до 128 символов (минимальная длина входа не
  применяется), пароль не обрезается.

`UserProfileMapper` (`Application/Common`) — единая точка проверки и нормализации
сохранённого профиля и ролей. Возвращает
`Result<UserDto, UserProfileViolation>` с типизированной причиной
`InvalidRoleSet | InvalidEmail | InvalidUsername | InvalidFirstName |
InvalidLastName | InvalidPatronymic`. Порядок проверки детерминирован: роли,
email, username, имя, фамилия, отчество. Нарушение не содержит персональных
данных; `SetupCommandHandler` переводит его в `InitialSetupFailed`,
`LoginCommandHandler` — в `LoginResult.InvalidCredentials`,
`GetCurrentUserQueryHandler` — в `GetCurrentUserResult.ProfileUnavailable`.
Неактивность и отсутствие записи остаются отдельными бизнес-исходами.

## Сессии и сохранение

`IIdentityUnitOfWork` — обязательный локальный порт сохранения Identity; он не
удалён и не переименован. `ISessionRepository.AddAsync` только добавляет
сущность в контекст, а `LoginCommandHandler` после выпуска и подготовки сессии
ровно один раз вызывает `IIdentityUnitOfWork.SaveChangesAsync`. Сценарий Login
зависит от `IUserRepository`, `IPasswordVerifier`, `ISessionTokenService`,
`ISessionRepository`, `IIdentityUnitOfWork` и `TimeProvider`. Сырой токен в БД
не хранится; строковое представление результата не содержит токен и PII.

`InitialSetupService` открывает явную EF-транзакцию, берёт исключительную
блокировку `identity.users` и проверяет отсутствие пользователей. После
успешного `User.Create` и `UserManager<User>.CreateAsync` он находит роль по
`NormalizedName` и проверяет исходное имя тем же способом, что и при чтении
профиля. Только точное имя `Admin` допускает вызов `AddToRoleAsync`. Если
роль отсутствует или имя не совпадает, сервис откатывает транзакцию. Ожидаемые отказы возвращаются `InitialSetupResult`;
широкий `catch` вокруг назначения роли удалён — технические исключения не
маскируются бизнес-отказом, а приоритет ошибки профиля сохранён.

## Регистрация DI

`AddIdentityModule(services, connectionString)` регистрирует контекст, Identity
Core/EF stores, `IInitialSetupService`, `TryAddSingleton(TimeProvider.System)` и
конвейеры через общие расширения `Anonymizer.BuildingBlocks.DependencyInjection`:

```csharp
services.AddValidatedCommandPipeline<
    SetupCommand, SetupResult, SetupCommandHandler, SetupCommandValidator>();
services.AddValidatedCommandPipeline<
    LoginCommand, LoginResult, LoginCommandHandler, LoginCommandValidator>();
services.AddQueryPipeline<
    GetCurrentUserQuery, GetCurrentUserResult, GetCurrentUserQueryHandler>();
```

Обработчики, адаптеры, валидаторы и конвейеры scoped; `TimeProvider` singleton
через `TryAddSingleton`. Внутренние handler-ы скрыты keyed-регистрацией и не
доступны как обычные сервисы. Дополнительные валидаторы добавляются
`AddCommandValidator<TCommand, TValidator>()`; все валидаторы выполняются в
порядке регистрации.

## Что реализовано не полностью

В production-коде Infrastructure пока нет реализаций
`IUserRepository`, `IPasswordVerifier`, `ISessionTokenService`,
`ISessionRepository`, `IIdentityUnitOfWork`, `ICurrentUser` и
`IUserProfileReader`; для них есть контракты и тестовые фейки. Поэтому:

- `IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>` разрешается из
  реального модуля и может выполнить невалидную команду через настоящий
  валидатор декоратора; успешный путь создаёт администратора в PostgreSQL;
- `IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>` разрешается
  при подстановке портов (в unit-тестах — фейками) и остаётся незавершённым в
  production до появления адаптеров;
- `IPipeline<GetCurrentUserQuery, GetCurrentUserResult>` аналогично разрешается
  с тестовыми заменами `ICurrentUser`/`IUserProfileReader`.

`Web.Api` пока не подключает `AddIdentityModule`; HTTP-эндпоинты и cookie-слой
будут добавлены отдельной задачей. Публичных Presentation-контрактов в этом
срезе нет.

## Проверка

```bash
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj --nologo -v:q
dotnet test src/tests/Anonymizer.Identity.Tests/Anonymizer.Identity.Tests.csproj --nologo -v:q
dotnet test src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj --nologo -v:q
```

`Anonymizer.Identity.Tests` и `Anonymizer.BuildingBlocks.Tests` не требуют
PostgreSQL. `Anonymizer.Integration.Tests` использует Testcontainers и Docker
образ `postgres:18`; успешный setup через публичный `IPipeline` и инфраструктурные
сценарии отката проверяются там.
