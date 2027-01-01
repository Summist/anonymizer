# ADR-0002: Локальный вход Identity и серверные сессии

**Статус:** принято
**Дата:** 2026-12-21
**Дополнено:** 2026-12-26
**Дополнено:** 2026-12-27

> **Уточнение от 2026-12-26:** части о форме результатов, валидации и
> сохранении ниже дополнены [ADR-0004](ADR-0004-cqrs-validation-pipeline.md) и
> фактическим состоянием ветки T-0006. `ValidationFailed` больше не входит в
> `SetupResult`/`LoginResult`, валидация вынесена в общий
> `ValidationDecorator` конвейера `IPipeline`, а сохранение Identity идёт через
> локальный `IIdentityUnitOfWork`. Планы по Carter/HTTP ниже относятся к
> будущему Presentation-этапу и в текущей ветке не реализованы.
>
> **Дополнение от 2026-12-27 (T-0006): системная авторизация.**
> [ADR-0005](ADR-0005-authorization-and-permissions.md) вводит системные
> permissions Identity, единый внешний `Result<TResult, PipelineError>`,
> `AuthorizationDecorator` и роль в `ValidatedSession`/`CurrentUser`.
> Исторические разделы ниже сохранены; заменённые решения перечислены в
> разделе «Дополнение от 2026-12-27». В дополнении T-0018 описана регистрация
> почтовых маршрутов через Minimal API. Для `PipelineError` есть общее
> преобразование в `ProblemDetails`. Проверка сессии по cookie реализована.
> При входе Web.Api выдаёт cookie сессии. Профиль и выход доступны по HTTP.
> Защита от CSRF включена для входа, выхода и почтовых форм.

## Дополнение от 2026-12-26: регистрация и административное создание пользователя

Настоящее дополнение **отменяет прежнее исключение регистрации пользователей**
из раздела «Контекст» и связанные с ним оговорки ниже: самостоятельная
регистрация и административное создание пользователя включены в срез T-0006 и
реализованы в `Domain`, `Application` и `Infrastructure` модуля `Identity`.
Остальная история решения сохранена: вход, сессии, роли, первый администратор,
а также планы по Carter/HTTP, cookie, CSRF, rate limiting и аудиту остаются в
силе. HTTP-эндпоинты, cookie-слой, CSRF, rate limiting, подтверждение email и
аудит в этой ветке по-прежнему не реализованы; регистрация не является готовым
HTTP-сценарием. Формы результатов и валидация дополнены
[ADR-0004](ADR-0004-cqrs-validation-pipeline.md), актуальный перечень решений —
в [ADR-0000](ADR-0000-current-solution.md). Уточнение выше о сохранении через
локальный `IIdentityUnitOfWork` относится к подготовке сессии Login; первичная
настройка и регистрация используют собственные явные EF-транзакции в
инфраструктуре модуля.

### Самостоятельная регистрация (`Register`)

- Сценарий `Features/Register` — валидируемая команда
  `IPipeline<RegisterCommand, Result<RegisterResult, ValidationFailed>>`.
  `RegisterCommand` не содержит роли: сценарий всегда создаёт пользователя с
  ролью `User`.
- `RegisterCommandHandler` зависит от `IUserRegistrationService` и
  `TimeProvider`. Обращение к `ICurrentUser` не требуется: регистрация не
  проверяет аутентификацию, но доступна только после завершения первичной
  настройки.
- `UserRegistrationService.RegisterAsync` в явной EF-транзакции проверяет
  наличие хотя бы одного пользователя. Если пользователей нет, транзакция
  откатывается и возвращается `RegisterResult.SetupRequired`: обойти
  bootstrap-настройку первого администратора нельзя.
- Бизнес-результат:
  `RegisterResult(UserDto, RegisterResult.SetupRequired, RegistrationConflict,
  RegistrationRoleUnavailable)`. Дубли нормализованных email или username дают
  `RegistrationConflict`; отсутствие роли `User`, неверный исходный регистр её
  имени или неуспешное назначение роли — `RegistrationRoleUnavailable`.
  Успех возвращает безопасный `UserDto` с ролью `User`.

### Административное создание (`CreateUser`)

- Сценарий `Features/CreateUser` — валидируемая команда
  `IPipeline<CreateUserCommand, Result<CreateUserResult, ValidationFailed>>`.
  `CreateUserCommand` содержит профиль, пароль, роль `User` или `Admin` и
  необязательное отчество; известность роли проверяет валидатор через
  доменный `UserRoleExtensions.TryGetRoleName`.
- `CreateUserCommandHandler` зависит от `IUserRegistrationService`,
  `ICurrentUser` и `TimeProvider`. Если `ICurrentUser.UserId` отсутствует
  (`null`) или равен `Guid.Empty`, возвращается
  `CreateUserResult.Unauthenticated` без обращения к БД; `SessionId` в этой
  проверке не участвует.
- `UserRegistrationService.CreateAsAdministratorAsync` проверяет полномочия
  в транзакции создания. Сначала `SELECT ... FOR UPDATE` блокирует строку
  вызывающего и читает `is_active`. После получения этой блокировки отдельный
  запрос читает назначения и имена ролей с `FOR SHARE OF ur, r`. Проверка
  требует активную запись и единственную роль с точным именем `Admin`.
  В остальных случаях возвращается `Forbidden` без создания пользователя.
- Эти блокировки удерживаются до конца транзакции. Смена статуса, удаление
  назначения или переименование роли не могут завершиться между успешной
  проверкой полномочий и фиксацией. Добавление назначения требует проверки
  внешнего ключа на заблокированную запись пользователя. Две команды
  одного администратора выполняются последовательно. У разных администраторов
  нет общей исключительной блокировки.
- Бизнес-результат:
  `CreateUserResult(UserDto, CreateUserResult.Unauthenticated,
  CreateUserResult.Forbidden, RegistrationConflict,
  RegistrationRoleUnavailable)`. Авторизация выполняется раньше проверки
  целевой роли. Поэтому при удалённой роли `Admin` каскад снимает назначение и
  с самого вызывающего, и `CreateUser(Admin)` даёт `Forbidden`. Если полномочия
  подтверждены, но целевая роль недоступна или назначить её не удалось,
  результатом будет `RegistrationRoleUnavailable`. При успехе возвращается
  `UserDto` с запрошенной ролью.
- Новый администратор не получает сессию и может выполнять эту же команду
  сразу: полномочия каждый раз читаются из БД.

### Общие правила, роли и сохранение

- `UserAccountInput` (`Application/Common`) — общий базовый тип команд
  `SetupCommand`, `RegisterCommand` и `CreateUserCommand`: единая нормализация
  email, username, ФИО и необязательного отчества, пароль не обрезается.
  `UserCreationValidator<TCommand>` — общий набор правил и сообщений
  FluentValidation для этих трёх команд; `SetupCommandValidator` и
  `RegisterCommandValidator` его только наследуют, `CreateUserCommandValidator`
  добавляет проверку роли. `User.Create` и правила профиля не изменились.
- `UserRoleExtensions.TryGetRoleName(UserRole, out string)` возвращает точные
  имена `Admin`/`User` через `nameof` и явный `switch`, без `Enum.ToString()` и
  культуры; неизвестное или составное значение даёт `false` и пустую строку.
  На него переведены `Role.Create`, проверка роли в `CreateUser`, общий writer
  и `UserRegistrationService`. Сравнение имени роли в БД с каноническим именем
  остаётся точным, с учётом регистра.
- `UserProfileMapper.MapCreated(User, UserRole)` — перегрузка для только что
  созданной записи, когда роль уже подтверждена сценарием; она проверяет имя
  роли через `TryGetRoleName` и вызывает общее ядро `MapCore`. Для чтения
  сохранённого профиля по-прежнему используется
  `Map(User, IReadOnlyList<string>)`.
- `UserAccountCreator` (`Infrastructure/Registration`, `internal`) — общий
  writer создания учётной записи: `UserManager.CreateAsync` (хеширование
  пароля), поиск роли по `NormalizedName`, точная проверка исходного `Name`
  через `TryParseRoleName` против канонического имени,
  `AddToRoleAsync(canonical)` и `SaveChangesAsync`. Writer не владеет
  транзакцией: не открывает, не фиксирует и не откатывает её, не очищает
  `ChangeTracker`, не перехватывает исключения и возвращает внутренний
  `UserAccountCreationResult(User, CreationRejected, RoleUnavailable)`.
- `InitialSetupService` переведён на `UserAccountCreator`, но сохранил прежнюю
  границу: явная EF-транзакция, `LOCK TABLE identity.users IN EXCLUSIVE MODE`,
  проверку пустоты таблицы, приоритет доменной ошибки профиля, откат с
  очисткой контекста и прежние варианты `InitialSetupFailureReason`.
- `IUserRegistrationService` (`Application/Abstractions`) — общий порт
  `RegisterAsync(UserAccountInput, DateTimeOffset, CancellationToken)` →
  `SelfRegistrationResult(User, SetupRequired, RegistrationConflict,
  RegistrationRoleUnavailable)` и
  `CreateAsAdministratorAsync(Guid, UserAccountInput, UserRole, DateTimeOffset,
  CancellationToken)` → `AdministrativeUserCreationResult(User, Forbidden,
  RegistrationConflict, RegistrationRoleUnavailable)`. Вспомогательные union
  объявлены рядом с портом. Production-реализация —
  `public sealed UserRegistrationService` в `Infrastructure/Registration`;
  `AddIdentityModule` регистрирует её scoped. `IUserRepository`,
  `IUserProfileReader`, `ICurrentUser`, `IIdentityUnitOfWork` и порты Login не
  менялись; их production-реализаций по-прежнему нет.

### Атомарность, уникальность и отказы

- Каждый новый сценарий открывает собственную явную EF-транзакцию и, в
  отличие от setup, не берёт табличную блокировку. Гонки за нормализованные
  email и username разрешает уникальный индекс PostgreSQL, а проигравшая
  транзакция откатывается и возвращает `RegistrationConflict`.
- `RegistrationConflict` возвращается только в двух случаях: непустой набор
  кодов неуспешного `IdentityResult` целиком состоит из `DuplicateEmail` и/или
  `DuplicateUserName`; либо `DbUpdateException` в цепочке содержит
  `PostgresException` с SQLSTATE `23505` и именем индекса
  `ux_users_normalized_email` или `ux_users_normalized_user_name`. Прочие
  отказы `IdentityResult` дают откат и `InvalidOperationException`, в тексте
  которой только коды Identity. Прочие `DbUpdateException`, технические
  исключения, отмена и сбои commit не маскируются бизнес-исходом.
- `UserAccountCreator` читает целевую роль с `FOR SHARE`, чтобы проверенное имя
  не изменилось до назначения. Этим же способом пользуется первичная настройка.
- Только успешная запись пользователя вместе с ролью допускает фиксацию.
  Выход из области незавершённой транзакции приводит к откату. При отказе,
  отмене или сбое во время записи сервис очищает `ChangeTracker`, чтобы
  повторная попытка в том же контексте не сохраняла отменённые изменения.
  `SetupRequired` и `Forbidden` возвращаются до начала записи.
- Сессии, cookie и автоматический вход не создаются. Пароль хеширует
  `UserManager`. Схема БД и зависимости не меняются.
- До публикации по HTTP остаются реализация `ICurrentUser`, подключение к
  `Web.Api`, ограничение частоты запросов, подтверждение почты и аудит.
  Отдельного решения требует защита последнего администратора.

## Контекст

Модуль `Identity` начинает локальный режим: первый администратор, вход по email и
паролю, выход и текущий пользователь. Внешние провайдеры (AD/Negotiate, OIDC,
LDAP), восстановление пароля, регистрация пользователей, rate limiting и
аудит в этот срез не входят. `Web.Api` и DI-расширение PostgreSQL развиваются
параллельно в T-0005; подключение Identity к хосту выполняет T-0007.

Требования по безопасности: пароли хранятся только в виде стойкого хеша; сессия
использует случайный непрозрачный токен, в БД хранится только его хеш; cookie
имеет флаги `HttpOnly`, `Secure`, `SameSite`; сессия имеет абсолютный срок и
может быть отозвана. Первый администратор создаётся по одноразовому секрету
при пустой таблице пользователей и отсутствии отметки настройки. Изменяющие запросы
защищены от CSRF.

## Решения

### 1. ASP.NET Core Identity Core, а не полный Identity

Используем ASP.NET Core Identity в объёме ядра:

- `AddIdentityCore<User>()` + `.AddRoles<Role>()` + EF-хранилище
  (`Microsoft.AspNetCore.Identity.EntityFrameworkCore 11.0.1`);
- `UserManager<User>`, `RoleManager<Role>`, `PasswordHasher<User>` и стандартные
  таблицы Identity;
- cookie-аутентификация Identity, `SignInManager`, UI, 2FA, подтверждение email
  и восстановление пароля **не используются**.

Полный `AddIdentity`/`AddDefaultIdentity` отклонён: его cookie-аутентификация
выдаёт зашифрованный `AuthenticationTicket`, а не непрозрачный случайный токен
с хешем в БД; для мгновенного отзыва и хранения только хеша пришлось бы
переопределять его cookie-схему или писать `ITicketStore`. Кроме того, полный
Identity тянет UI/2FA/восстановление пароля и редиректы вместо JSON-ответов.
Identity Core закрывает учётные записи, пароли, нормализацию и роли; серверные
сессии остаются нашим небольшим слоем.

### 2. Домен и осознанная зависимость от Identity

`User : IdentityUser<Guid>` и `Role : IdentityRole<Guid>` живут в `Domain`.
Это осознанное исключение из правила «домен не зависит от ASP.NET Core»:
- `User` добавляет `IsActive`, `CreatedAtUtc`, `CanSignIn()`, `Deactivate()`;
- `Role` создаётся только через `Role.Create(UserRole)` и выводит имя и
  нормализованное имя из фиксированного enum;
- `Session` — полностью доменная сущность без зависимостей от ASP.NET/EF:
  `Create`, `IsActiveAt`, `Revoke`;
- у `User`, `Role` и `Session` закрытые конструкторы и фабричные методы;
  инварианты проверяются в домене;
- ожидаемые отказы доменных операций возвращаются `Result<T, OperationError>`
  из `BuildingBlocks.Results`, а не исключениями: `User.Create` →
  `Result<User, OperationError>`, `Role.Create` → `Result<Role, OperationError>`,
  `Session.Create` и `Session.Revoke` → `Result<Session, OperationError>`.
  Стабильные строковые коды — константы `IdentityErrorCodes` в
  `Domain/Errors` (`identity.invalid_email`, `identity.invalid_username` и т. д.),
  сообщения `OperationError.Message` безопасны и не содержат введённых
  пользователем значений. Прежние `IdentityErrorCode`, `UserCreateResult`,
  `RoleCreateResult`, `SessionCreateResult`, `SessionRevokeResult`,
  `SessionValidationFailed` и вложенные `ValidationFailed` удалены;
- для нескольких семантически разных исходов сохранены конкретные union:
  `InitialSetupResult(User, SetupAlreadyInitialized, InitialSetupFailed)` и
  `InitialSetupFailureReason` — в `IInitialSetupService.cs`; union команды
  `SetupResult(UserDto, SetupAlreadyInitialized, InitialSetupFailed)`
  — в `SetupCommand.cs`. `SetupAlreadyInitialized` и `InitialSetupFailed`
  переиспользуются обоими union без статических контейнеров и `using static`.
  Общие `ValidationFailed` и `FieldError` перенесены в `BuildingBlocks.Results`;
  ошибки FluentValidation преобразует extension-метод `ToValidationFailed`
  внутри общего `ValidationDecorator`. `ValidationFailed` теперь только `TError`
  внешнего `Result<TResult, ValidationFailed>` валидируемой операции.
  `LoginResult(Authenticated, InvalidCredentials)` также не содержит
  `ValidationFailed`. Внешние контракты выполнения —
  `IPipeline<SetupCommand, Result<SetupResult, ValidationFailed>>` и
  `IPipeline<LoginCommand, Result<LoginResult, ValidationFailed>>`;
  `GetCurrentUserQuery` использует `IPipeline<GetCurrentUserQuery, GetCurrentUserResult>`
  без валидационной обёртки;
- `IdentityDomainException` удалён: бизнес-отказы не бросаются, а технические
  сбои (БД, EF, сеть, отмена), ошибки программиста и контракта выражаются
  стандартными исключениями (`ArgumentNullException`,
  `OperationCanceledException` и технические исключения чтения).
  `IUserRepository` читает имена ролей как есть (`GetRoleNamesAsync`) и не
  проверяет доменные инварианты; согласованность проверяет Application.
  `GetCurrentUserQueryHandler` возвращает `GetCurrentUserResult` (объявлен в
  `GetCurrentUserQuery.cs`):
  `GetCurrentUserResult(UserDto, GetCurrentUserResult.Unauthenticated,
  GetCurrentUserResult.ProfileUnavailable)`:
  отсутствующий, деактивированный или повреждённый профиль даёт
  `GetCurrentUserResult.ProfileUnavailable(string Message)` с понятной
  внутренней причиной.
  Presentation логирует этот текст без PII и отдаёт клиенту тот же общий
  `401 identity.unauthenticated`, что и для
  `GetCurrentUserResult.Unauthenticated`: клиент не узнаёт, существует ли
  пользователь и почему профиль недоступен.

Ограничение: публичные сеттеры `IdentityUser`/`IdentityRole` унаследованы и
нужны Identity и EF Core; полностью инкапсулировать их нельзя без отказа от
Identity Core. Домен не содержит `UserManager`, `DbContext`, HTTP и cookie.

Фиксированные роли описаны enum `UserRole` (`Admin`, `User`). Имя известной
роли формируется в `Role.Create` и разбирается в
`UserRoleExtensions.TryParseRoleName` через явный `switch` и константы
`nameof`, без `Enum.ToString()`/`Enum.Parse()`; неизвестное значение enum
возвращает `OperationError` с кодом `IdentityErrorCodes.InvalidRole`. Имена
ролей в БД совпадают с именами членов enum; переименование члена требует
миграции данных.

### 3. Email, username и профиль

- Email — логин; вход без учёта регистра.
- В `identity.users` хранятся `email` (исходный, после `Trim()`) и
  `normalized_email` (нормализация Identity, верхний регистр) с UNIQUE-индексом.
- Username — отдельное обязательное уникальное поле; в Identity это `UserName`.
  Допустимы 3–50 символов: латинские буквы, цифры, точка, дефис и подчёркивание;
  хранится в `user_name`/`normalized_user_name` с UNIQUE-индексом. Логин в этом
  срезе остаётся по email, username не является вторым логином.
- ФИО хранится в отдельных колонках: `first_name` и `last_name` обязательны,
  `patronymic` необязателен (`NULL`, если не задан); длина каждого поля — до 100
  символов. Допустимы буквы Unicode, пробел, дефис и апостроф; пробелы по краям
  обрезаются, повторные пробелы внутри схлопываются, управляющие символы и цифры
  отклоняются. Email, username и ФИО — персональные данные и не выводятся в
  `ToString` DTO и read-моделей.
- Пароль: `PasswordHasher<User>` через `UserManager`; политика длины 12–128
  символов, без обязательных классов символов; plaintext не сохраняется и не
  логируется.
- `Identity.Contracts` пока не создаётся: внешних потребителей у модуля нет.

### 4. Схема `identity` и миграции

Схема принадлежит модулю; чужие схемы не затрагиваются. Таблицы и колонки —
snake_case; история миграций EF — в схеме `identity`.

Стандартные таблицы Identity Core:
- `identity.users` — пользователи, включая `is_active`, `created_at_utc`,
  `first_name`, `last_name`, `patronymic`;
- `identity.roles` — роли; начальная миграция засевает `Admin` и `User`;
- `identity.user_roles`, `identity.user_claims`, `identity.role_claims`,
  `identity.user_logins`, `identity.user_tokens` — стандартные таблицы Identity;
  последние две сейчас пустые и оставлены заделом под внешние входы.

Собственная таблица сессий:
- `identity.sessions`: `id uuid PK`, `user_id uuid NOT NULL` → `users(id)` с
  `ON DELETE CASCADE`, `token_hash char(64) NOT NULL UNIQUE`,
  `created_at_utc timestamptz NOT NULL`, `expires_at_utc timestamptz NOT NULL`,
  `revoked_at_utc timestamptz NULL`;
- CHECK `expires_at_utc > created_at_utc` и
  `revoked_at_utc IS NULL OR revoked_at_utc >= created_at_utc`;
- индекс по `user_id`.

Начальная миграция `InitialIdentity` создаёт схему и seed ролей; аддитивная
`AddUserProfileFields` добавляет колонки ФИО и не сужает существующие колонки.
`AddSetupCompletion` создаёт служебную таблицу `identity.setup_completion`
и заполняет её для баз, в которых уже есть пользователи.
Миграции — EF Core (`IdentityDbContext<User, Role, Guid>`), история — таблица
`__EFMigrationsHistory` в схеме `identity`. Для генерации нужны
`Microsoft.EntityFrameworkCore.Design 11.0.1` (`PrivateAssets=all`) и локальный
`dotnet-ef 11.0.1` в `.config/dotnet-tools.json`; глобальный `dotnet-ef 10.0.10`
не используется. Применение миграций выполняет отдельный `Migrator` в T-0007
через расширение модуля `MigrateIdentityModuleAsync`; `Web.Api` миграции при
старте не применяет. `EnsureCreated` не используется.

### 5. Сессии

- Каждый успешный вход создаёт новую строку `identity.sessions`; несколько
  сессий пользователя (разные браузеры/устройства) допустимы.
- Токен — 32 случайных байта CSPRNG в base64url. В БД хранится только SHA-256
  в нижнем регистре hex (64 символа); исходный токен не логируется и не
  возвращается в JSON.
- TTL — **12 часов**, абсолютный, без скользящего продления. Cookie получает
  `Expires`/`MaxAge` на тот же момент (persistent cookie).
- Cookie: `__Host-anonymizer.session`, `HttpOnly`, `Secure`,
  `SameSite=Strict`, `Path=/`, без `Domain`.
- Аутентификация — собственный `AuthenticationHandler`: на каждом запросе
  читает cookie, ищет сессию по хешу, проверяет `RevokedAtUtc is null`,
  `now < ExpiresAtUtc` и `User.IsActive`, после чего формирует claims
  (`NameIdentifier`, `Email`, `Role`, `SessionId`). Мгновенный отзыв и
  деактивация пользователя действуют сразу.
- `POST /api/auth/logout` отзывает только текущую сессию и удаляет cookie;
  сессии в других браузерах продолжают жить до своего TTL.
- Скользящего продления, refresh-токенов и «запомнить меня» нет.

### 6. Пароли и вход

- Хеширование и проверка — `UserManager`/`PasswordHasher<User>`, без собственной
  криптографии.
- Неизвестный email, неверный пароль, неактивная учётная запись и
  повреждённые данные профиля/ролей дают клиенту один и тот же ответ `401` с
  одинаковым телом и кодом `identity.invalid_credentials`, без cookie. Для
  неизвестного email выполняется фиктивная проверка пароля, чтобы уменьшить
  различимость по времени.
- Текст внутренней причины отказа входа (пользователь не найден, неверный
  пароль, учётная запись деактивирована, роли повреждены) находится в
  union-варианте результата и пишется в лог на границе без email, пароля и
  ФИО; клиенту эти подробности не отдаются.
- Пароль и email не попадают в логи, `ProblemDetails` и ответы, кроме
  собственного email в успешном `/me`.
- Rate limiting, lockout и ограничение попыток входа в срез не входят.

### 7. Первый администратор

**Решение от 2026-12-27.** До появления первой учётной записи нельзя
проверить системную роль вызывающего. Право на настройку подтверждается
отдельным секретом, который оператор передаёт будущему администратору.

- `SetupCommand` сохраняет `[AllowAnonymous]`. `InitialSetupService` проверяет
  `setupSecret` по `Identity:SetupSecret` до открытия транзакции, в том числе
  при прямом вызове порта. Требуется точное совпадение 64 шестнадцатеричных
  символов. При отсутствии, неверном формате или несовпадении возвращается
  `InitialSetupFailed(InvalidSetupSecret)` без сведений о состоянии базы.
- Под `LOCK TABLE identity.users IN EXCLUSIVE MODE` сервис пытается вставить
  единственную строку `identity.setup_completion`, только если нет пользователей.
  Если строка не вставлена, сервис возвращает `SetupAlreadyInitialized`. Отметка фиксируется
  вместе с пользователем и ролью `Admin`. После отката можно повторить попытку.
- Состояние общее для всех экземпляров приложения. Удаление пользователей
  или замена секрета не открывают завершённую настройку. После потери всех
  учётных записей требуется административное восстановление данных.
  В таблице нет ни секрета, ни его хеша, ни идентификатора администратора.

**HTTP-слой T-0018.** Маршрут `POST /api/auth/setup` подключён независимо от почты.
Если несколько запросов с верным секретом пришли одновременно и один из
них завершился успешно, остальные получат `409 identity.setup_already_completed`.

- Автовхода после `setup` нет: ответ `201` не ставит cookie сессии; клиент
  затем вызывает `POST /api/auth/login`. Так `setup` только создаёт
  администратора, а `login` только аутентифицирует.
- Пароль администратора задаёт пользователь; дефолтных паролей и секретов в
  репозитории нет.
- Секрет передаётся по защищённому каналу и исключается из журналов.
  Ограничение частоты запросов остаётся отдельной задачей.

### 8. CSRF

Используется встроенный ASP.NET Core Antiforgery в дополнение к
`SameSite=Strict`:

- `GET /api/auth/csrf` (анонимный) выдаёт request-токен и ставит cookie
  `__Host-anonymizer.csrf` (`HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/`);
- все `POST` (`setup`, `login`, `logout`) требуют заголовок `X-CSRF-TOKEN`;
- проверка — `IAntiforgery.ValidateRequestAsync` в фильтре эндпоинта; ошибка
  даёт `403 identity.csrf_rejected`;
- CORS в модуле не разрешён;
- после входа/выхода request-токен привязан к сменившемуся пользователю,
  поэтому фронтенд T-0007 получает свежий токен через `GET /api/auth/csrf`
  перед изменяющими запросами;
- для развёртывания с несколькими экземплярами или перезапусками контейнеров
  нужно сохранять общий key ring Data Protection; это задача T-0007/DevOps.

### 9. HTTP API

Базовый путь — `/api/auth`. Ошибки — `ProblemDetails` с расширением `code`,
русскими сообщениями и без стектрейсов/PII.

| Метод и путь | Доступ | Успех | Ошибки |
|---|---|---|---|
| `GET /api/auth/csrf` | анонимно | `200 { token }` + cookie CSRF | — |
| `POST /api/auth/setup` | без сессии, одноразовый секрет и CSRF | `201 { id, email, role: "Admin" }`, без cookie сессии | `400` валидация, `409 identity.setup_already_completed`, `403` CSRF или отклонённый секрет, `429` лимит, `500 identity.setup_failed` |
| `POST /api/auth/login` | анонимно + CSRF | `200 { id, email, role }` + cookie сессии | `401 identity.invalid_credentials`, `400`, `403` CSRF, `429` |
| `POST /api/auth/logout` | сессия + CSRF | `204`, cookie сессии истекает, сессия отозвана | `401`, `403` CSRF, `409` конфликт отзыва |
| `GET /api/auth/me` | сессия | `200 { id, email, role }` | `401 identity.unauthenticated` |

Роль в JSON — строка `"Admin"` или `"User"`. В этом срезе у пользователя одна
роль; схема Identity допускает несколько на будущее.

Для `GET /api/auth/me` отсутствие сессии, отсутствующий профиль, деактивация и
повреждённый профиль дают клиенту одинаковый `401 identity.unauthenticated`.
Внутренний текст причины (`GetCurrentUserResult.ProfileUnavailable.Message`)
пишется в лог без персональных данных и не попадает в тело ответа.

Эндпоинты — вертикальные слайсы Carter (`ICarterModule`) с request/response
моделями рядом; `MapIdentityEndpoints` подключает только слайсы Identity.
Это план Presentation/T-0007: в текущей ветке Carter, HTTP-эндпоинты,
Antiforgery, cookie-слой и вызовы `UseAuthentication`/`UseAuthorization`
ещё не реализованы. Фактический
`AddIdentityModule(IServiceCollection, string connectionString)` регистрирует
`IdentityDbContext`, `AddIdentityCore<User>` с ролями и EF stores,
`IInitialSetupService`, `TimeProvider` через `TryAddSingleton`, а также
конвейеры и валидаторы Setup/Login/GetCurrentUser через BuildingBlocks DI.
Production-реализации портов Login/GetCurrentUser, репозитории сессий и
аутентификация/авторизация в этой ветке отсутствуют; модуль не меняет хосты.

### 10. Роли и permissions

- В срезе фиксированы роли `Admin` и `User`; permissions и таблицы разрешений
  не проектируются и не реализуются.
- `Admin` получает полный доступ к системе и всем данным, включая проекты и
  документы. Это осознанное продуктовое решение; число администраторов следует
  ограничивать, а их действия — аудировать в будущем.
- `User` получает доступ к проектам через членство и права в модуле `Projects`;
  Identity не владеет project ACL.
- Когда появится первая реально ограничиваемая возможность, permissions можно
  добавить через role claims Identity и политики ASP.NET Core; произвольные
  роли потребуют заменить enum `UserRole` на строковые имена/сущности.

### 11. Транзакционная граница

Identity использует EF-транзакции на собственном `IdentityDbContext` (включая
атомарный bootstrap). Общего `IUnitOfWork`/`IDbTransactionContext` в
`BuildingBlocks` нет. В Application для подготовки и сохранения сессии Login
явно используется локальный модульный порт `IIdentityUnitOfWork`:
`ISessionRepository.AddAsync` только добавляет сущность в контекст, а
`LoginCommandHandler` после выпуска токена и создания сессии вызывает
`IIdentityUnitOfWork.SaveChangesAsync`. Общая транзакция с аудитом появится
только при реализации `Audit.Contracts` и отдельного решения о её границе.

### 12. Зависимости

Добавляются:
- `Carter 11.0.0` (транзитивно `Carter.Analyzers 11.0.0` → Roslyn
  `Microsoft.CodeAnalysis.CSharp 5.9.0`, `FluentValidation 12.2.0`,
  `Microsoft.Extensions.DependencyModel 11.0.0`); вес Roslyn в рантайме принят
  осознанно;
- `Microsoft.AspNetCore.Identity.EntityFrameworkCore 11.0.1`;
- `Microsoft.EntityFrameworkCore.Design 11.0.1` (`PrivateAssets=all`);
- `Microsoft.AspNetCore.Mvc.Testing 11.0.1` для HTTP-тестов;
- локальный инструмент `dotnet-ef 11.0.1`.

Существующие версии: EF Core 11.0.1, Npgsql 11.0.0,
Npgsql.EntityFrameworkCore.PostgreSQL 11.0.0, Testcontainers.PostgreSql 4.17.0,
xunit 2.9.3, Test SDK 18.13.0.

## Последствия

- Пользователи, пароли, роли и claims — на ASP.NET Core Identity;
  непрозрачные серверные сессии и CSRF-интеграция — небольшая собственная
  обвязка, покрытая тестами.
- Домен Identity осознанно зависит от `IdentityUser`/`IdentityRole`;
  архитектурные тесты будущего должны учитывать это исключение.
- Logout и деактивация действуют мгновенно; утерянная cookie живёт не дольше
  TTL 12 часов и может быть отозвана в БД.
- В схеме `identity` появляются стандартные таблицы Identity, часть из них
  пока не используется.
- Аудит входа/выхода пока не пишется: `Audit.Contracts` отсутствует.
- Истёкшие и отозванные строки `identity.sessions` не очищаются фоновой
  задачей; это будущая эксплуатационная задача.

## Открытые вопросы

- Когда и в каком составе добавлять `Identity.Contracts` для других модулей.
- Нужен ли отдельный `display_name` и когда.
- Как масштабировать лимиты первичной настройки и входа на несколько экземпляров API.
- Подключение реальных интеграционных событий и получателей: общий Outbox
  и Inbox реализованы в T-0014/T-0015 ([ADR-0007](ADR-0007-transactional-messaging.md)).
  Локальные транзакции остаются на EF `DbContext`.
- Стратегия очистки истёкших сессий и ограничение числа активных сессий.
- Обновление `THIRD_PARTY_NOTICES.md` под новые runtime-зависимости.

## Актуализация от 2026-12-26 (T-0006): рефакторинг Identity, серверные сессии и проверка паролей

Настоящий раздел — **дополнение к истории решения, а не её переписывание**.
Разделы выше сохранены как принятые ранее; всё, что в них говорится об
отсутствии production-адаптеров `ICurrentUser`, портов входа и сессий,
относится к предыдущему срезу. Ниже зафиксировано фактическое состояние
ветки T-0006; при расхождении с прежними формулировками приоритет имеет этот
раздел. Общая структура и правила конвейера — в
[ADR-0004](ADR-0004-cqrs-validation-pipeline.md), снимок решения — в
[ADR-0000](ADR-0000-current-solution.md), подробности — в
[документации модуля](../../src/Modules/Identity/README.md).

### Что реализовано, а что остаётся целевой архитектурой

- Реализованы production-адаптеры портов `ICurrentUser`, `IPasswordVerifier`,
  `ISessionTokenService`, `ISessionIssuer`, `ISessionValidator`,
  `IUserRepository`, `ISessionRepository`, `IUserProfileReader`,
  `IIdentityUnitOfWork`; `Login`, `GetCurrentUser`, `Setup`, `Register` и
  `CreateUser` разрешаются из `AddIdentityModule`.
- **Не реализованы** и остаются планом: `SessionAuthenticationHandler`
  (ASP.NET Core `AuthenticationHandler`), HTTP-эндпоинты и `Presentation`,
  cookie-аутентификация, CSRF/Antiforgery, JWT/Bearer, `Logout`/`LogoutAll`,
  смена и восстановление пароля, подтверждение email и SMTP, аудит, rate
  limiting/lockout, очистка сессий. `Web.Api` по-прежнему не подключает
  `AddIdentityModule`. Разделы «Сессии» (п. 5), «CSRF» (п. 8) и «HTTP API»
  (п. 9) выше описывают целевой контракт этих будущих этапов, а не текущий
  код.

### Application: группировка по назначению и контракты

- Каталог `Application/Common` удалён. Общие компоненты сгруппированы по
  назначению: `Application/Users/Creation` (`UserAccountInput`,
  `UserCreationValidator<TCommand>`, `RegistrationConflict`,
  `RegistrationRoleUnavailable`), `Application/Users/Profiles` (`UserDto`,
  `UserProfileMapper`,
  `UserProfileViolation`), `Application/Abstractions/Authentication`,
  `Application/Abstractions/Persistence`,
  `Application/Abstractions/Services` и `Application/Sessions`
  (`SessionLifetime`, `SessionTokenFormat`). `Application` не зависит от EF
  Core, `DbContext`, `HttpContext`, `ClaimsPrincipal`,
  `IHttpContextAccessor` и `Infrastructure`.
- `ICurrentUser` остался простым: `Guid? UserId`, `Guid? SessionId`.
  `ISessionAuthenticator` удалён.
- `ISessionIssuer` (`Application/Abstractions/Authentication`) возвращает
  `Task<SessionIssueResult>`. `SessionIssueResult` — конкретный
  `public readonly union` с вариантами `Issued(string Token,
  DateTimeOffset ExpiresAtUtc)` и `CredentialsChanged`; `Issued.ToString()`
  не содержит сырой токен. Токен является секретом и возвращается только в
  `Issued` после фиксации транзакции; в БД хранится лишь его хеш.
- `ISessionValidator` возвращает
  `Task<Result<ValidatedSession, OperationError>>`; `ValidatedSession(Guid
  UserId, Guid SessionId)` содержит только проверенные идентификаторы. Это
  штатный `Result<TValue, TError>`, а не новый union; единственный отказ
  несёт код `IdentityErrorCodes.InvalidSession = "identity.invalid_session"`
  и безопасное сообщение без причины и данных запроса.
- `ISessionTokenService` (`Issue()` / `Hash(string)`) остаётся портом
  генерации токена и вычисления хеша; `SessionTokenFormat` задаёт длину 43
  символа base64url без дополнения и проверку формата; `SessionLifetime.Default`
  равен 12 часам.
- `LoginCommandHandler` зависит ровно от трёх портов: `IUserRepository`,
  `IPasswordVerifier`, `ISessionIssuer`. Последовательность: поиск по email →
  `VerifyAsync` (всегда, включая фиктивную проверку для неизвестного email) →
  `InvalidCredentials` при неизвестном пользователе, неверном пароле,
  неактивной записи или повреждённом профиле → `GetRoleNamesAsync` →
  `UserProfileMapper.Map` → `ISessionIssuer.IssueAsync` →
  `LoginResult.Authenticated` либо `InvalidCredentials("Учётные данные
  изменились во время входа.")` для `CredentialsChanged`. Обработчик не
  генерирует токен и хеш, не создаёт сессию, не открывает транзакции, не
  сохраняет данные и не знает `TimeProvider`, срок жизни, валидацию и HTTP.
  Внешний контракт `IPipeline<LoginCommand, Result<LoginResult,
  ValidationFailed>>` сохранён.

### Единица работы и репозитории

- `IIdentityUnitOfWork` содержит только
  `Task SaveChangesAsync(CancellationToken)`. Метод `TrySaveLoginAsync`
  удалён: единица работы больше не содержит методов конкретных
  бизнес-сценариев. `IdentityUnitOfWork` — тонкая обёртка над
  `IdentityDbContext.SaveChangesAsync`; транзакции, блокировки и проверки
  конкурентности принадлежат инфраструктурным сервисам (`SessionIssuer`,
  `InitialSetupService`, `UserRegistrationService`), а не единице работы.
- Конкурентная проверка `SecurityStamp` перенесена в `SessionIssuer`
  (`Infrastructure/Sessions`): только он открывает локальную транзакцию,
  берёт `FOR SHARE` по строке владельца, сравнивает отметку безопасности,
  добавляет сессию и фиксирует изменения.
- `ISessionRepository` содержит только `AddAsync` и `FindByIdAsync`.
  `AddAsync` лишь добавляет сущность в контекст; `FindByIdAsync` намеренно
  возвращает отслеживаемую сессию для будущего сценария отзыва: загрузить,
  вызвать доменный `Session.Revoke` и сохранить через
  `IIdentityUnitOfWork.SaveChangesAsync`. `UpdateAsync` и
  `FindByTokenHashAsync` удалены: проверка сессии использует
  специализированную проекцию `SessionValidator`, а неиспользуемые методы
  репозитория не сохраняются.
- `SessionRepository`, `UserRepository` и `UserProfileReader` находятся в
  `Infrastructure/Persistence/Repositories`; `IdentityUnitOfWork` и
  `IdentityDbContext` — в `Infrastructure/Persistence`.
  `UserRepository.FindByEmailAsync` читает `AsNoTracking`-снимок по
  нормализованному email, `GetRoleNamesAsync` — проекцию имён ролей без
  отслеживания; `UserProfileReader.GetByIdAsync` — `AsNoTracking`-проекцию
  профиля и ролей без `PasswordHash` и служебных полей.

### `SessionIssuer`: выпуск и атомарное сохранение сессии

- `SessionIssuer` (`internal`, scoped) зависит от `IdentityDbContext`,
  `ISessionTokenService`, `ISessionRepository`, `IIdentityUnitOfWork` и
  `TimeProvider`. Порядок `IssueAsync`:
  1. проверка аргумента и отмены. Если `ChangeTracker.HasChanges()`,
     выбрасывается `InvalidOperationException` до выпуска токена, изменения
     остаются у вызывающего кода. Затем берётся один момент времени
     `_clock.GetUtcNow()`; генерация сырого токена и его хеша;
     `Session.Create(user.Id, tokenHash, createdAtUtc,
     SessionLifetime.Default)` (абсолютный срок 12 часов); отказ доменной
     фабрики на данных порта — `InvalidOperationException`;
  2. проверка отмены; открытие локальной EF-транзакции
     (`Database.BeginTransactionAsync`);
  3. запрос
     `SELECT security_stamp AS "Value" FROM identity.users WHERE id = @id AND is_active FOR SHARE`;
     если строка не найдена, отметка пуста или не совпадает со снимком
     `user.SecurityStamp` — возврат `SessionIssueResult.CredentialsChanged`
     без добавления сессии (транзакция не фиксируется);
  4. проверка отмены; `ISessionRepository.AddAsync(session, ct)` (сущность
     только добавляется в контекст); проверка отмены;
     `IIdentityUnitOfWork.SaveChangesAsync(ct)`; проверка отмены;
     `transaction.CommitAsync(ct)`;
  5. только после успешной фиксации возвращается
     `SessionIssueResult.Issued(rawToken, session.ExpiresAtUtc)`. Сбой до
     начала фиксации приводит к откату. При потере связи во время фиксации
     результат в базе может быть неизвестен, токен не выдаётся.
- При отказе, отмене или техническом сбое после подготовки сущности
  `finally` отсоединяет **только** подготовленную этим вызовом `Session`
  (`_context.Entry(session).State = EntityState.Detached`, если состояние не
  `Detached`). `ChangeTracker.Clear()` не используется: остальные
  отслеживаемые сущности контекста остаются доступны. После подтверждённого
  отката выпуск можно повторить в том же контексте.
- `FOR SHARE` по строке владельца совместим с параллельными входами того же
  пользователя, не блокирует других пользователей и несовместим с
  конкурентным `UPDATE` строки при смене пароля. Смена пароля обязана в той
  же транзакции обновить `security_stamp` и отозвать все сессии
  пользователя (порядок — ниже).

### `SessionValidator`: проверка токена по актуальному состоянию

- `SessionValidator` (`internal`, scoped) зависит от `IdentityDbContext`,
  `ISessionTokenService` и `TimeProvider`. Отмена проверяется до любых
  действий и после чтения. Формат токена проверяется через
  `SessionTokenFormat.IsValid` (43 символа base64url; `null`, пустая строка,
  неверная длина или недопустимый символ отклоняются) до хеширования и
  запроса к БД. Хеш вычисляется тем же `ISessionTokenService.Hash`.
- Чтение — один запрос `JOIN` с `AsNoTracking`:
  `Session` + `OwnerIsActive = user.IsActive`; `PasswordHash` и поля профиля
  не загружаются. Сессия действительна, только если строка найдена, владелец
  активен и `session.IsActiveAt(_clock.GetUtcNow())` истинно, то есть
  `RevokedAtUtc is null && now < ExpiresAtUtc`. При любом несоответствии
  возвращается один и тот же `OperationError(InvalidSession,
  "Сессия недействительна.")`; неизвестный корректный токен неотличим от
  отозванного, истёкшего или неактивного владельца.
- Успех — `ValidatedSession(candidate.Session.UserId,
  candidate.Session.Id)`. Валидатор не сохраняет личность, не меняет
  `HttpContext`, не работает с cookie, не обращается к `ICurrentUser`.
  Благодаря `AsNoTracking` и чтению из БД на каждый вызов изменения сессии
  или пользователя другим контекстом (отзыв, истечение, деактивация) видны
  при следующей проверке.

### `CurrentUser` и claims

- `CurrentUser` (`Infrastructure/Authentication`, `internal`, scoped) —
  адаптер `ICurrentUser` над `IHttpContextAccessor`; в
  `AddIdentityModule` добавлен `AddHttpContextAccessor()`. Адаптер читает
  только основную `ClaimsIdentity` из `HttpContext.User.Identity`. Значения
  из дополнительных личностей не используются. При отсутствии контекста,
  основной аутентифицированной личности, нужного утверждения или
  повреждённом значении возвращается `null`. Claim пользователя —
  `IdentityClaimTypes.UserId = ClaimTypes.NameIdentifier`, claim сессии —
  `IdentityClaimTypes.SessionId = "session_id"`; значение должно быть
  корректным непустым `Guid` (`Guid.TryParse` и `!= Guid.Empty`).
- `CurrentUser` не обращается к БД, не проверяет токены, не работает с
  cookie, не кеширует значения (каждый доступ читает текущий контекст), не
  имеет публичных setter-ов и методов инициализации. `Application` и
  `Domain` не ссылаются на `HttpContext`, `ClaimsPrincipal` и
  `IHttpContextAccessor`; единственное упоминание — XML-документация
  `ICurrentUser` о будущем внешнем слое.
- `SessionAuthenticationHandler` пока не реализован. Целевая схема: будущий
  обработчик аутентификации в `Infrastructure/Authentication` вызывает
  `ISessionValidator` для токена из cookie, при успехе формирует
  аутентифицированный `ClaimsPrincipal` с claims `IdentityClaimTypes` и
  устанавливает cookie сессии; `CurrentUser` лишь читает этот доверенный
  субъект. HTTP-эндпоинты, cookie, JWT/Bearer и сам обработчик в эту ветку не
  входят.

### Проверка паролей: `PasswordVerifier`, `DummyPasswordHash` и `DummyPasswordHashCache`

- `PasswordVerifier` (`Infrastructure/Passwords`, `internal`, scoped) зависит
  от `IPasswordHasher<User>` (регистрируется `AddIdentityCore<User>` как
  scoped) и `DummyPasswordHashCache`. Он не использует `UserManager` и не
  обращается к БД. Отмена проверяется до и после вызова хешера.
- Логика `VerifyAsync(User? user, string password, CancellationToken)`:
  при непустом сохранённом хеше `VerifyHashedPassword` проверяет его вместе
  с пользователем. Успехом считаются `Success` и `SuccessRehashNeeded`.
  Если нет пользователя или хеша, проверка выполняется для фиктивной пары
  через тот же хешер и всегда даёт `false`. Запись не изменяется.
- `SuccessRehashNeeded` признаёт пароль верным, но `Rehash` не выполняется и
  устаревший хеш не обновляется неявно при входе. Автоматическое обновление
  хеша после успешного входа (с записью, конкурентностью и аудитом) —
  отдельное будущее решение, а не побочный эффект проверки.
- `DummyPasswordHashCache.GetOrCreate` при первой фиктивной проверке
  под блокировкой создаёт `DummyPasswordHash`. Он хранит заглушку из
  `User.Create` и хеш случайного 32-байтного секрета для этой же заглушки.
  В базе заглушка не сохраняется. Кеш не удерживает секрет, хешер или
  `DbContext`. Проверка пароля выполняется за пределами блокировки
  хешером текущего запроса.

### Политика паролей и обратная совместимость

- `PasswordPolicy.IsValidCreation`: непустая (не пробельная) строка длиной
  от 12 до 128 символов. `PasswordPolicy.IsValidLogin`: непустая строка
  длиной не более 128 символов, без требования минимальной длины. Различие
  намеренное: усиление правил создания не должно блокировать вход уже
  созданным учётным записям с более короткими паролями; такие пароли
  доходят до проверки хеша. Состав символов не ограничивается, пароль не
  обрезается. В `AddIdentityModule` для `AddIdentityCore<User>` заданы
  `RequiredLength = 12`, `RequiredUniqueChars = 1` и отключены требования к
  классам символов; создание пароля по-прежнему хеширует `UserManager`.
- При дальнейшем усилении правил создания это правило сохраняется: новое
  ограничение применяется к новым данным, а для ранее созданных записей
  проверяется совместимость входа/чтения.

### Порядок будущей смены и сброса пароля

- Сценарий смены/сброса пароля в эту ветку не входит и не реализован.
  Обязательный порядок для его будущей реализации: в **одной** транзакции
  заблокировать строку пользователя `SELECT ... FOR UPDATE`, обновить хеш
  пароля и `security_stamp`, отозвать все сессии пользователя (установить
  `revoked_at_utc`) и зафиксировать транзакцию. Раздельные транзакции для
  хеша, `security_stamp` и отзыва недопустимы.
- Анализ двух порядков с `SessionIssuer`, который берёт `FOR SHARE` по
  строке пользователя:
  - **Смена пароля получила `FOR UPDATE` первой.** `SessionIssuer` ждёт
    освобождения строки; после фиксации смены он читает уже новый
    `security_stamp`, не совпадающий со снимком, переданным после проверки
    пароля, возвращает `CredentialsChanged` и не вставляет сессию. Даже если
    проверка пароля прошла до смены, сессия со старыми учётными данными не
    выпускается.
  - **`SessionIssuer` получил `FOR SHARE` первой.** Он удерживает
    разделяемую блокировку до своей фиксации, поэтому `UPDATE` в смене
    пароля ждёт. После фиксации `SessionIssuer` возвращает `Issued`, но
    смена пароля затем в той же транзакции отзывает все сессии
    пользователя, включая только что вставленную. Полученный клиентом токен
    уже отозван, и `SessionValidator` при первой же проверке отклоняет его.
- В обоих порядках активная сессия со старыми учётными данными не
  переживает смену пароля; дорогая проверка пароля не удерживает блокировку
  БД. Разделяемые блокировки совместимы, поэтому параллельные успешные
  входы одного пользователя допустимы; смена пароля ожидает их фиксации.
  Порядок смоделирован интеграционными тестами `SessionIssuerTests` (в них
  конкурентная ротация выполняется вручную, поскольку production-сценария
  смены пароля пока нет) и описан в
  [AUTHENTICATION.md](../../src/Modules/Identity/docs/AUTHENTICATION.md)
  и [DATA-MODEL.md](../../src/Modules/Identity/docs/DATA-MODEL.md).

### `PersonNameRules` и бенчмарки

- Нормализация ФИО (`PersonNameRules.Normalize`) — горячий путь валидаторов
  и `UserProfileMapper`. По результатам измерений BenchmarkDotNet выбран и
  внедрён вариант `FastPath`: после `Trim()` строка без повторяющихся обычных
  пробелов возвращается сразу, без `StringBuilder`; иначе работает прежний
  путь через `StringBuilder`. Проект замеров —
  `src/benchmarks/Anonymizer.Identity.Benchmarks`, методика, команда запуска
  и фактические результаты — в
  [README бенчмарков](../../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md).
  Семантика нормализации не изменилась и закреплена `PersonNameRulesTests`.
- Оптимизации без измерения не допускаются; при последующих изменениях
  горячего пути нужна новая базовая линия и сравнение на одинаковом стенде
  и корпусе.

### DI, тесты и границы

- `AddIdentityModule` регистрирует scoped `InitialSetupService`,
  `UserRegistrationService`, `UserRepository`, `UserProfileReader`,
  `SessionRepository`, `IdentityUnitOfWork`, `SessionIssuer`,
  `SessionValidator`, `PasswordVerifier`,
  `CurrentUser`; singleton — `ISessionTokenService → SessionTokenService`,
  `TimeProvider` (`TryAddSingleton(TimeProvider.System)`),
  `IHttpContextAccessor` (`AddHttpContextAccessor`),
  `DummyPasswordHashCache`. `IPasswordHasher<User>`/`UserManager<User>`
  приходят из Identity и scoped. Конвейеры scoped, внутренние обработчики
  скрыты keyed-регистрацией; `ValidateOnBuild=true` и `ValidateScopes=true`
  проходят без подмен, тестовая подмена портов работает. Подробности —
  в [ADR-0004](ADR-0004-cqrs-validation-pipeline.md) и
  [ARCHITECTURE.md](../../src/Modules/Identity/docs/ARCHITECTURE.md).
- Тестами покрыты доменные правила и `PersonNameRulesTests`, маппер,
  валидаторы, обработчики с фейками, `CurrentUser`, `PasswordVerifier` и
  кеш фиктивного хеша, `SessionTokenService`, форматы и результаты сессий,
  реальные конвейеры и DI без PostgreSQL. На PostgreSQL проверяются
  `SessionIssuer` (срок, хеш, отказы `CredentialsChanged`, отмена, сбои,
  откат и точечный detach, повтор, блокировки и конкурентные входы),
  `SessionValidator` (граница срока, отзыв, деактивация, единый отказ,
  отсутствие отслеживания), репозитории и `IIdentityUnitOfWork`, а также
  сквозные `Login`/`GetCurrentUser`/`CreateUser`. См.
  [TESTING.md](../../src/Modules/Identity/docs/TESTING.md).
- Границы этапа: HTTP-эндпоинты, `SessionAuthenticationHandler`, cookie,
  CSRF, смена/восстановление пароля, `Logout`/`LogoutAll`, аудит, rate
  limiting и очистка сессий не реализованы. Планы разделов 5, 8 и 9 выше
  остаются в силе как целевая архитектура.

## Дополнение от 2026-12-27 (T-0006): системная авторизация и permissions

Настоящий раздел — **датированное дополнение к истории решения, а не её
переписывание**. Он фиксирует [ADR-0005](ADR-0005-authorization-and-permissions.md)
и фактическое состояние после коммитов `07cb303`, `347b9d4`, `e2af1f6` и
Commit 4–5. Где исторические разделы выше противоречат этому дополнению,
действуют дополнение и ADR-0005; исторический текст сохранён.

### Заменённые решения

- **Раздел 10 «Роли и permissions»: «permissions не проектируются и не
  реализуются» заменено.** В Identity реализованы семь констант
  `IdentityPermissions`, неизменяемая `RolePermissions`
  (приватный `FrozenSet<string>`, ordinal) и scoped
  `PermissionChecker : IPermissionChecker`. `Admin` получает все известные
  разрешения, `User` — пустое множество; используются `Users.Create`
  (обязательное для `CreateUser`) и `Users.CreateAdmin` (условное в
  handler-е при `Role == Admin`); `Users.Read`, `Users.Deactivate`,
  `Users.Activate`, `Users.ChangeRole`, `Sessions.RevokeOthers`
  зарезервированы и не проверяются. Неизвестное/пустое/набранное в другом
  регистре разрешение не разрешается никому, включая `Admin`; неизвестная
  роль не получает прав. Способ через `role_claims` и политики ASP.NET Core
  из исторического раздела не используется; `role_claims` остаётся
  неиспользуемой стандартной таблицей.
- **`Result<TResult, ValidationFailed>` и операции без `Result` заменены
  единым внешним `Result<TResult, PipelineError>`.** Все пять сценариев
  Identity, включая `GetCurrentUserQuery`, снаружи имеют
  `IPipeline<TRequest, Result<TResult, PipelineError>>`, где `PipelineError`
  — `ValidationFailed | Unauthenticated | Forbidden`. Бизнес-отказы
  (`InvalidCredentials`, `SetupRequired`, `RegistrationConflict`,
  `CreateUserResult.Forbidden` и т. п.) остаются вариантами бизнес-union в
  успешной ветке. Два адаптера — `CommandHandlerAdapter` и
  `QueryHandlerAdapter`; `Validated*HandlerAdapter` удалены.
- **Порядок конвейера заменён.** Для валидируемых сценариев:
  `AuthorizationDecorator → ValidationDecorator → адаптер → keyed handler`;
  для `GetCurrentUser` — `AuthorizationDecorator → QueryHandlerAdapter →
  handler`. `AuthorizationDecorator` возвращает `PipelineError.Unauthenticated`/
  `Forbidden` до валидации и handler-а; ошибки полей возвращает
  `ValidationDecorator` как `PipelineError.ValidationFailed`. Старые
  диаграммы/описания порядка в документации модуля заменены
  ([docs/AUTHORIZATION.md](../AUTHORIZATION.md),
  [Identity docs/AUTHORIZATION.md](../../src/Modules/Identity/docs/AUTHORIZATION.md)).
- **`ValidatedSession` без `Role` заменён.** `ValidatedSession(UserId,
  SessionId, Role)`. `SessionValidator` одним EF LINQ-запросом
  `AsNoTracking` (`INNER JOIN users`, `LEFT JOIN user_roles/roles`) требует
  `Count == 1`, известное точное имя роли, активного владельца и
  `Session.IsActiveAt(now)`; 0 строк, несколько ролей, отсутствующая,
  неизвестная или неверная по регистру роль дают единый
  `OperationError(identity.invalid_session, "Сессия недействительна.")`.
  `PasswordHash`, `SecurityStamp` и профиль не загружаются. Схема БД и
  миграции не менялись.
- **`CurrentUser` без `Role`/`IsAuthenticated` заменён.** `ICurrentUser`
  содержит `UserId?`, `SessionId?`, `Role?`, `IsAuthenticated`. `CurrentUser`
  читает только основную аутентифицированную `ClaimsIdentity` и ровно по
  одному claim каждого типа: `IdentityClaimTypes.UserId =
  ClaimTypes.NameIdentifier`, `SessionId = "session_id"`, `Role =
  ClaimTypes.Role`. Отсутствие/дублирование/повреждение, `Guid.Empty`,
  неизвестная роль или неверный регистр дают `null`/`false`;
  `IsAuthenticated` истинно только при полном корректном контексте.
  Публичных setter-ов и методов инициализации нет; кеша нет.
- **Атрибуты сценариев и предварительная авторизация.** `SetupCommand`,
  `RegisterCommand`, `LoginCommand` — `[AllowAnonymous]`;
  `GetCurrentUserQuery` — `[RequireAuthentication]`; `CreateUserCommand` —
  `[RequirePermission(IdentityPermissions.Users.Create)]`. Анонимный вызов
  `CreateUser` даёт `PipelineError.Unauthenticated`, вызов от `User` —
  `PipelineError.Forbidden` до валидации и handler-а.
  `CreateUserCommandHandler` дополнительно проверяет
  `IPermissionChecker.HasPermission(Users.CreateAdmin)` при запросе роли
  `Admin` и возвращает бизнес-`Forbidden` до `IUserRegistrationService`.
  Для роли `User` это условие не проверяется.
- **Транзакционная проверка сохранена.** `UserRegistrationService.LockAndCheckAdministratorAsync`
  по-прежнему в транзакции блокирует строку вызывающего (`FOR UPDATE`) и
  его роли (`FOR SHARE OF ur, r`) и требует активность и ровно одну роль с
  точным именем `Admin`; при несоответствии — бизнес-`Forbidden` без записи
  пользователя и назначения роли. Предварительные проверки её не заменяют.
  Бизнес-варианты `CreateUserResult.Unauthenticated`/`Forbidden` и
  `GetCurrentUserResult.Unauthenticated` сохранены как поздние/внутренние
  отказы.
- **`Admin`, `User` и доступ к данным.** Историческое решение о полном
  доступе `Admin` к системе и всем данным, включая будущие проекты и
  документы, **подтверждено**: `Admin` не требует членства в проекте.
  Альтернатива ограничить `Admin` членством отклонена
  ([ADR-0005](ADR-0005-authorization-and-permissions.md)). `Admin` не
  обходит активность/сессию, валидацию, инварианты, аудит и антивирус;
  неизвестные permissions ему не выдаются. `User` не получает
  административных разрешений и автоматического доступа к данным других
  пользователей; `Register` всегда создаёт `User`. В плане ресурсной модели
  `Admin` без членства не считается активным `Owner` проекта.
- **Восстановление и `Restore__Scope`.** Историческое согласованное значение
  по умолчанию — `company` (ADR-0000/ADR-0002); T-0006 настройку, схему
  конфигурации и поведение восстановления не менял. Предложение
  `own_projects` с явными документными разрешениями не согласовано как
  замена; конфликт не разрешён, саморегистрация не подтверждает
  организационную принадлежность. До реализации восстановления требуется
  отдельное продуктовое решение.
- **Старые числа тестов и диаграммы.** Исторические числа (563 = 35 + 428 +
  100 на 2026-12-26 и более ранние) сохранены как история. После коммитов
  1–3 были зафиксированы промежуточные BuildingBlocks 79 и Identity 572 (до
  миграции Commit 4–5). Итог приведён в [статусе проекта](../STATUS.md). Исторические
  диаграммы в документации модуля заменены актуальными; в ADR они остаются
  историей.
- **Ресурсная модель — только план.** Проектные роли `Owner`/`Editor`/`Viewer`,
  несколько владельцев, `AdditionalProjectPermissions`, индивидуальные
  документные permissions, таблицы `projects.*`, `IProjectPermissionChecker`,
  `IDocumentPermissionChecker`, будущие атрибуты и Worker-проверки не
  реализованы. Актуальная модель и открытые вопросы —
  [docs/AUTHORIZATION.md](../AUTHORIZATION.md).


## Дополнение T-0012 от 2026-12-28. Управление серверными сессиями

Решение принято для прикладного и инфраструктурного слоёв. Оно уточняет
предыдущие разделы о запланированном выходе. Подключение выхода по HTTP описано в дополнении T-0018.

- Четыре команды владельца завершают текущую сессию, все сессии, остальные
  либо выбранную сессию. Две административные команды отзывают одну или
  все сессии другого пользователя. Для списков выделены два запроса.
- Права чтения и отзыва чужих сессий разделены. Обе операции требуют
  повторной проверки полномочий инициатора в транзакции. Строки инициатора
  и владельца блокируются в порядке идентификаторов. Вход и массовый
  отзыв упорядочены несовместимыми блокировками одной строки владельца.
  Последующий вход разрешён, состояние учётной записи не меняется.
- Первое завершение сохраняет время, инициатора и основание. Истечение
  не считается принудительным отзывом. Эти поля не заменяют журнал аудита.
- Для различения устройств сохраняются адрес подключения, описание клиента
  и последняя активность. Запись активности ограничена одним обновлением
  за пять минут и не продлевает абсолютный срок. Данные не участвуют
  в подтверждении личности, не выводятся в диагностические сообщения
  и отсутствуют у старых записей до соответствующего события.
- Миграция `AddSessionManagement` добавляет пять необязательных полей.
  До ввода в эксплуатацию следует согласовать срок хранения и очистку.
  В T-0018 сервер удаляет cookie текущего устройства при выходе.

[Сценарии](../../src/Modules/Identity/docs/USE-CASES.md#управление-сессиями)
и [матрица прав](../AUTHORIZATION.md#управление-сессиями-в-identity).

## Дополнение T-0013. Реализация смены собственного пароля

Предусмотренный выше порядок блокировок реализован в
[ChangePasswordService](../../src/Modules/Identity/Identity/Infrastructure/Passwords/ChangePasswordService.cs).
После проверки пароля и подготовки хеша сервис получает `FOR UPDATE`,
сверяет `SecurityStamp` и повторно проверяет владельца и сессию.
`User.ChangePassword` обновляет также `ConcurrencyStamp`, чтобы устаревшие
изменения через EF не перезаписали новый хеш. Все активные сессии
отзываются с причиной `PasswordChanged`, история сохраняется.
Оба порядка со входом проверены в `ChangePasswordTests`. Решение
не включает восстановление пароля, уведомления и HTTP.

## Дополнение T-0017. Подтверждение почты и восстановление доступа

Ограничения ранних этапов в отношении одноразовых ссылок заменены
[четырьмя сценариями Identity](../../src/Modules/Identity/docs/USE-CASES.md#одноразовые-ссылки).
На этапе T-0017 подтверждение адреса не требовалось для входа (решение уточнено в T-0019 ниже). Для сброса пароля
по почте необходим подтверждённый адрес. Анонимные команды погашения
проверяют ссылку в транзакции владельца и не создают новую сессию.
Доставка и защита ссылки описаны в [ADR-0007](ADR-0007-transactional-messaging.md#одноразовые-ссылки-в-t-0017).

## Дополнение T-0018. Регистрация почтовых маршрутов

Для [HTTP-слоя Identity](../../src/Modules/Identity/docs/ARCHITECTURE.md#почтовые-формы)
выбраны Minimal API и явная регистрация через `MapIdentityEndpoints`.
Ранее предложенный Carter для этих маршрутов не нужен. Каждый сценарий
задаёт путь, команду и описание операции. Общее выполнение четырёх команд
остаётся внутри Identity. Хост отвечает за HTML-страницы, проверку публичного
адреса и передачу ссылок в Notifications. Одинаковые пути GET и POST
сохраняют работоспособность ранее выданных ссылок.

Регистрация Identity и сериализатора событий не зависит от SMTP. Условия
запуска фоновых служб и публикации почтовых форм сохранены.

## Дополнение T-0018. Проверка сессии в Web.Api

Хост регистрирует схему `Session` через `AddIdentityAuthentication` и вызывает
`UseAuthentication` после ограничения частоты запросов. Реализация находится
в [Infrastructure/Authentication](../../src/Modules/Identity/Identity/Infrastructure/Authentication).
Состояние сессии и роль проверяет существующий `ISessionValidator`.
В личность входят только идентификаторы пользователя и сессии и роль.
Адрес электронной почты для проверки доступа не требуется.

Пустые, повторные и недействительные значения приводят к удалению cookie.
Отмена и техническая ошибка не означают отзыв сессии. Диагностика хоста
не зависит от хранилища сессий. Решение о доступе к команде по-прежнему
принимает `AuthorizationDecorator`. [Поведение и границы](../../src/Modules/Identity/docs/AUTHENTICATION.md#аутентификация-http-запроса).

## Дополнение T-0018. Защита почтовых форм от CSRF

Решение из раздела 8 применяется к четырём существующим POST-маршрутам
подтверждения адреса и сброса пароля. Получение токена не требует входа,
но учитывает текущую личность. Фильтр группы проверяет cookie и заголовок
перед вызовом прикладного конвейера. Оба вида запросов требуют HTTPS.
Подробности в [описании защиты от CSRF](../../src/Modules/Identity/docs/AUTHENTICATION.md#защита-от-csrf).

Та же проверка применяется к первичной настройке, входу и выходу.

## Дополнение T-0018. Вход по HTTP

В рамках исходного прикладного сценария из раздела 6 частота попыток
не ограничивалась. При публикации `POST /api/auth/login` вводим отдельную
политику на границе HTTP. На каждом экземпляре API допускаем 15 запросов
с одного IP-адреса за минуту. Превышение даёт `429` до проверки пароля.
Исчерпание лимита почтовых форм не препятствует входу. Блокировка учётной
записи и аудит остаются в плане.

[Вход](../../src/Modules/Identity/docs/AUTHENTICATION.md#вход-по-http) требует
HTTPS и проверку CSRF. При успехе сервер устанавливает cookie с абсолютным
сроком сессии и возвращает только `id`, `email` и `role`. Повторный вход
выдаёт новую сессию без отзыва других сессий. Клиент заново получает токен
CSRF после входа. Для всех отказов в учётных данных ответ одинаков.

## Дополнение T-0018. Профиль и выход по HTTP

[Маршруты профиля и выхода](../../src/Modules/Identity/docs/AUTHENTICATION.md#профиль-и-выход)
используют существующие `GetCurrentUserQuery` и `LogoutCommand`.
Обе операции получают личность из серверной сессии. Клиент не выбирает
владельца или идентификатор сессии. Состав успешного ответа профиля совпадает
с ответом входа. Для отсутствующей сессии и недоступного профиля сохраняем
код `identity.unauthenticated` из раздела 9.

Выход требует проверки CSRF. После отзыва текущей сессии возвращаем
`204` и удаляем cookie. Если сессия уже недействительна при повторной
проверке в транзакции, удаляем cookie и возвращаем `401`. Конфликт времени
отзыва даёт `409` с сохранением cookie для повторного выхода. Отмена и
сбой хранилища не должны приводить к локальному удалению действующей сессии.

## Дополнение T-0018. Первичная настройка по HTTP

[Маршрут настройки](../../src/Modules/Identity/docs/AUTHENTICATION.md#первичная-настройка-по-http)
использует существующий конвейер `SetupCommand`. Секрет передаётся в поле
`setupSecret` тела JSON. Отсутствующее или пустое значение отклоняется
валидатором (`400 pipeline.validation_failed`). Отсутствие конфигурации
и неверное непустое значение дают одинаковый `403 identity.invalid_setup_secret`
до чтения состояния базы.
Если служба не смогла создать администратора или назначить роль, ответ
`500 identity.setup_failed` не содержит внутренних причин отказа.
Первичная настройка ограничена 15 запросами с одного IP в минуту
на экземпляр API. Счётчик независим от входа и почтовых форм.

### Уточнение T-0019: обязательное подтверждение для User

Роль `Admin` может входить сразу после создания. Роль `User` допускается
к входу и проверке действующей сессии только с подтверждённым email.
При настроенной доставке оба способа создания обычного пользователя публикуют
запрос подтверждения в транзакции учётной записи. Анонимные команды запроса
и погашения ссылки остаются доступными до входа. Это не меняет механизм
первичной настройки администратора.
