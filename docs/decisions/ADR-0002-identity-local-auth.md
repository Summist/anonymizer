# ADR-0002: Локальный вход Identity и серверные сессии

**Статус:** принято
**Дата:** 2026-12-21

> **Уточнение от 2026-12-26:** части о форме результатов, валидации и
> сохранении ниже дополнены [ADR-0004](ADR-0004-cqrs-validation-pipeline.md) и
> фактическим состоянием ветки T-0006. `ValidationFailed` больше не входит в
> `SetupResult`/`LoginResult`, валидация вынесена в общий
> `ValidationDecorator` конвейера `IPipeline`, а сохранение Identity идёт через
> локальный `IIdentityUnitOfWork`. Планы по Carter/HTTP ниже относятся к
> будущему Presentation-этапу и в текущей ветке не реализованы.

## Контекст

Модуль `Identity` начинает локальный режим: первый администратор, вход по email и
паролю, выход и текущий пользователь. Внешние провайдеры (AD/Negotiate, OIDC,
LDAP), восстановление пароля, регистрация пользователей, rate limiting и
аудит в этот срез не входят. `Web.Api` и DI-расширение PostgreSQL развиваются
параллельно в T-0005; подключение Identity к хосту выполняет T-0007.

Требования по безопасности: пароли хранятся только в виде стойкого хеша; сессия
использует случайный непрозрачный токен, в БД хранится только его хеш; cookie
имеет флаги `HttpOnly`, `Secure`, `SameSite`; сессия имеет абсолютный срок и
может быть отозвана; первый администратор создаётся только при пустой таблице
пользователей, включая гонку параллельных запросов; изменяющие запросы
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

- `POST /api/auth/setup` доступен анонимно, только пока `identity.users` пуста.
- Создание атомарное: EF-транзакция → `LOCK TABLE identity.users IN EXCLUSIVE
  MODE` → проверка отсутствия пользователей → создание `User` через
  `UserManager` → назначение роли `Admin` → commit.
- Параллельные запросы сериализуются блокировкой: ровно один получает `201`,
  остальные — `409 identity.setup_already_completed`; в БД остаётся один
  администратор. При откате первой транзакции следующий запрос может стать
  первым.
- Автовхода после `setup` нет: ответ `201` не ставит cookie сессии; клиент
  затем вызывает `POST /api/auth/login`. Так `setup` только создаёт
  администратора, а `login` только аутентифицирует.
- Пароль администратора задаёт пользователь; дефолтных паролей и секретов в
  репозитории нет.
- Остаточный риск: до создания первого администратора `setup` открыт любому,
  кто достучался до API. В срезе он ограничивается периметром развёртывания;
  одноразовый bootstrap-токен из окружения и rate limiting — возможное
  расширение позже.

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
| `POST /api/auth/setup` | анонимно + CSRF | `201 { id, email, role: "Admin" }`, без cookie сессии | `400` валидация; `409 identity.setup_already_completed`; `403` CSRF |
| `POST /api/auth/login` | анонимно + CSRF | `200 { id, email, role }` + cookie сессии | `401 identity.invalid_credentials`; `400`; `403` CSRF |
| `POST /api/auth/logout` | сессия + CSRF | `204`, cookie сессии истекает, сессия отозвана | `401`; `403` CSRF |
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
- Нужен ли одноразовый bootstrap-токен для `setup` и rate limiting/lockout.
- Когда понадобится outbox для межмодульной согласованности; локальные
  транзакции остаются на EF `DbContext`.
- Стратегия очистки истёкших сессий и ограничение числа активных сессий.
- Обновление `THIRD_PARTY_NOTICES.md` под новые runtime-зависимости.
