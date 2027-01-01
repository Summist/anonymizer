# Аутентификация и серверные сессии Identity

Документ описывает, как модуль создаёт и проверяет пароли, выпускает и
проверяет непрозрачные серверные сессии, читает личность и роль текущего
пользователя из доверенных claims и как в будущем с этим должен работать
HTTP-слой. Фактическое состояние: пароли, выпуск сессии, проверка сессии с
актуальной ролью и адаптер `CurrentUser` (`UserId?`, `SessionId?`, `Role?`,
`IsAuthenticated`) реализованы в `Domain`, `Application` и `Infrastructure`;
системная авторизация конвейера и `PermissionChecker` описаны в
[AUTHORIZATION.md](AUTHORIZATION.md) и общей
[docs/AUTHORIZATION.md](../../../../docs/AUTHORIZATION.md).
HTTP-обработчик аутентификации, cookie, middleware и эндпоинты
**не реализованы**. Все пароли, токены и идентификаторы ниже — синтетические
плейсхолдеры.


Вход и действительность серверной сессии обычного пользователя (`User`) требуют
подтверждённого email. Для `Admin` подтверждение необязательно; активность
учётной записи обязательна для обеих ролей. Запросить письмо и подтвердить
адрес можно до входа.
## Пароли

### Создание и хеширование

Пароль в открытом виде существует только в памяти на время команды
создания и передаётся в `UserManager<User>.CreateAsync(user, password)`.
Хеширование выполняет зарегистрированный ASP.NET Core Identity
`IPasswordHasher<User>` (штатный `PasswordHasher<User>`); собственной
криптографии в модуле нет.

Цепочка создания:

1. `Application`-валидатор (`SetupCommandValidator`,
   `RegisterCommandValidator`, `CreateUserCommandValidator` через
   `UserCreationValidator<TCommand>`) проверяет пароль по
   `PasswordPolicy.IsValidCreation`: не пробельный, длина 12–128 символов,
   без требований к составу. `UserAccountInput` не обрезает пароль.
2. `SetupCommandHandler`, `RegisterCommandHandler` или
`CreateUserCommandHandler` (после предварительной авторизации и условной
проверки `Users.CreateAdmin`, см. [AUTHORIZATION.md](AUTHORIZATION.md))
передаёт команду в прикладной порт
   (`IInitialSetupService` или `IUserRegistrationService`).
3. Только для `Setup` сервис сначала проверяет [секрет настройки](../README.md#одноразовый-секрет-первичной-настройки)
   и в транзакции резервирует единственную отметку `identity.setup_completion`.
   Затем инфраструктурный сервис создаёт доменного `User` через `User.Create`
   (профиль, но не пароль) и вызывает `UserAccountCreator.CreateAsync(user, password, role, ct)`.
4. `UserAccountCreator` вызывает `UserManager<User>.CreateAsync(user, password)`.
   `UserManager` проверяет username и пароль по настроенным опциям Identity,
   нормализует `NormalizedUserName`/`NormalizedEmail`, хеширует пароль через
   `IPasswordHasher<User>`, заполняет `PasswordHash`, `SecurityStamp` и
   служебные поля. Открытый пароль не сохраняется.
5. `UserAccountCreator` находит целевую роль по `normalized_name` с
   `FOR SHARE`, проверяет точное исходное имя роли, вызывает
   `UserManager.AddToRoleAsync(user, canonicalRoleName)` и
   `IdentityDbContext.SaveChangesAsync` в уже открытой транзакции
   вызывающего сервиса. Только после этого сервис фиксирует транзакцию.

`AddIdentityModule` настраивает `AddIdentityCore<User>` так:

| Опция Identity | Значение | Зачем |
|---|---|---|
| `Password.RequiredLength` | `PasswordPolicy.MinLength` = 12 | нижняя граница политики создания |
| `Password.RequiredUniqueChars` | 1 | не требовать разнообразия символов сверх непустоты |
| `Password.RequireDigit`, `RequireLowercase`, `RequireUppercase`, `RequireNonAlphanumeric` | `false` | политика модуля — только длина; состав не ограничивается |
| `User.AllowedUserNameCharacters` | `UsernameRules.AllowedCharacters` | username подчиняется доменному латинскому алфавиту, а не формату email |

Верхняя граница 128 символов обеспечивается валидатором, `PasswordPolicy` и
доменом, а не опцией `RequiredLength`. Пароль не логируется, не возвращается
в результатах и не входит в `ToString()` команд: `UserAccountInput.ToString()`
возвращает имя типа.

```mermaid
sequenceDiagram
    participant Handler as Обработчик Setup, Register или CreateUser
    participant Service as InitialSetupService или UserRegistrationService
    participant Writer as UserAccountCreator
    participant Manager as UserManager
    participant Hasher as IPasswordHasher
    participant RoleManager as Роль и identity.user_roles
    participant DB as PostgreSQL
    Handler->>Service: запись учётной записи
    opt Setup
        Service->>Service: проверка секрета до обращения к базе
    end
    Service->>DB: BEGIN, при необходимости блокировки
    opt Setup
        Service->>DB: вставка единственной отметки при отсутствии пользователей
    end
    Service->>Service: User.Create, профиль без пароля
    Service->>Writer: CreateAsync(user, password, role, ct)
    Writer->>Manager: CreateAsync(user, password)
    Manager->>Hasher: HashPassword(user, password)
    Hasher-->>Manager: сохранённый хеш
    Manager->>DB: при успешной проверке INSERT identity.users с password_hash, security_stamp и нормализованными полями
    Manager-->>Writer: IdentityResult
    Writer->>DB: SELECT name FROM identity.roles WHERE normalized_name = @name FOR SHARE
    Writer->>Writer: точная проверка исходного имени роли
    Writer->>RoleManager: AddToRoleAsync(user, каноническое имя роли)
    Writer->>DB: SaveChangesAsync в открытой транзакции
    alt запись пользователя и роли успешна
        Writer-->>Service: User
        Service->>DB: COMMIT
    else отказ Identity или роли
        Writer-->>Service: CreationRejected или RoleUnavailable
        Service->>Service: откат и ChangeTracker.Clear
    end
```

### Проверка пароля

Проверку выполняет `PasswordVerifier` (`internal sealed`,
`Infrastructure/Passwords/PasswordVerifier.cs`), реализующий прикладной порт
`IPasswordVerifier`. Он scoped, потому что `IPasswordHasher<User>`
регистрируется ASP.NET Core Identity как scoped. `UserManager.CheckPasswordAsync`
во входе не используется: `PasswordVerifier` вызывает внедрённый
`IPasswordHasher<User>.VerifyHashedPassword(user, hash, password)`
напрямую, поэтому проверка использует тот же зарегистрированный хешер и его
параметры, что и создание.

Алгоритм `VerifyAsync(User? user, string password, CancellationToken ct)`:

1. Проверить отмену до криптографической операции.
2. Если у пользователя есть непустой `PasswordHash`, проверить его через
   `VerifyHashedPassword` с этим же пользователем. При обычном входе кеш
   фиктивной пары не используется.
3. Если пользователя или хеша нет, получить пару из `DummyPasswordHashCache`,
   повторно проверить отмену и вызвать `VerifyHashedPassword` с
   `dummy.Subject` и `dummy.Value`. Результат такой проверки всегда `false`.
4. После проверки пароля проверить отмену. Для сохранённого хеша принять
   только `Success` и `SuccessRehashNeeded`.

`PasswordVerifier` не обращается к БД, не сохраняет сущности, не меняет
`user.PasswordHash` и не пишет в лог. Это важно: проверка пароля выполняется
вне транзакции и не удерживает блокировок.

`LoginCommandHandler` вызывает `VerifyAsync` **всегда**, в том числе когда
`IUserRepository.FindByEmailAsync` вернул `null`. Поэтому неизвестный email
проходит дорогостоящую проверку по фиктивному хешу и по вычислительной
нагрузке меньше отличается от неверного пароля существующего пользователя.

### Фиктивный хеш: `DummyPasswordHash` и `DummyPasswordHashCache`

`DummyPasswordHashCache` зарегистрирован один раз на контейнер. При первом
вызове `GetOrCreate` под блокировкой создаётся `DummyPasswordHash`. Он
содержит синтетического пользователя из `User.Create` и хеш случайного
32-байтного секрета для этого же пользователя. Заглушка не отслеживается
контекстом и используется только для чтения. Секрет не сохраняется.

Кеш не удерживает `IPasswordHasher<User>`. Каждая область использует свой
хешер для проверки пароля вне блокировки. При одновременных первых вызовах
вычисление хеша заглушки выполняется один раз.

### Политика создания и политика входа

| Правило | Создание (`PasswordPolicy.IsValidCreation`) | Вход (`PasswordPolicy.IsValidLogin`) |
|---|---|---|
| Не пустой и не пробельный | да | да |
| Минимальная длина | 12 (`PasswordPolicy.MinLength`) | не проверяется |
| Максимальная длина | 128 (`PasswordPolicy.MaxLength`) | 128 |
| Требования к составу символов | нет | нет |
| Обрезка пробелов | нет | нет |

Намеренное различие — отсутствие минимальной длины при входе. Политика
создания ужесточилась до 12 символов, но в системе могут существовать
учётные записи, созданные по прежним правилам с более коротким паролем.
Если бы вход отклонял такой пароль как ошибку входного формата (`400`), его
владелец не смог бы дойти до проверки хеша и войти. Поэтому на входе
допускается любой непустой пароль длиной до 128 символов, а решение о
верности принимает только `PasswordVerifier`. Верхний предел 128 защищает от
чрезмерно длинного ввода и на создании, и на входе. Пароль не обрезается:
пробелы по краям являются значимыми символами, что подтверждают
интеграционные тесты регистрации.

`LoginCommandValidator` повторяет это правило сообщениями «Укажите пароль.»
(пустой ввод) и «Пароль не может быть длиннее 128 символов.» (пробельный
или длиннее 128). Политика входа не делает записей в БД.

### `SuccessRehashNeeded` не обновляет хеш неявно

Если `VerifyHashedPassword` вернул `PasswordVerificationResult.SuccessRehashNeeded`,
пароль считается верным: `PasswordVerifier` возвращает `true`. Однако
сохранённый хеш не переписывается: `PasswordVerifier` не имеет доступа к
записи в БД и не меняет сущность. Обновление устаревшего хеша при
успешном входе — отдельное будущее решение и отдельный сценарий с явным
сохранением; сейчас его нет. Тесты
`PasswordVerifierTests.VerifyAsync_SuccessRehashNeeded_ReturnsTrueWithoutMutatingUser`
и `IdentityAuthenticationTests.Login_ValidCredentials_PersistsOnlyTokenHashAndKeepsPasswordHash`
фиксируют это поведение.

## Серверные сессии

При входе `SessionIssuer` берёт адрес подключения и описание клиента из
`IHttpContextAccessor`, если доступен контекст. Слишком длинное описание
(больше 512 символов) и строки с управляющими символами отбрасываются.
Адрес берётся из соединения. Заголовки пересылки модуль не разбирает.
Устройство не подтверждает личность. Эти поля доступны только владельцу и
администратору с правом чтения. Время активности при выдаче равно времени входа.
Оно не продлевает срок сессии. [Управление сессиями](USE-CASES.md#управление-сессиями).

### Токен, формат и срок

- `ISessionTokenService` (`Application/Abstractions/Authentication`) —
  порт генерации и хеширования; реализация `SessionTokenService` (`internal
  sealed`, singleton).
- `Issue()` вызывает `WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32))`:
  32 случайных байта CSPRNG в base64url без дополнения, ровно 43 символа.
- `Hash(rawToken)` отклоняет `null`/пустую строку
  (`ArgumentException.ThrowIfNullOrEmpty`) и возвращает
  `Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)))`:
  SHA-256 в нижнем регистре hex, 64 символа. Хеш зависит от регистра
  символов токена.
- `SessionTokenFormat` (`Application/Sessions`) — единое правило формата
  сырого токена: `Length = 43`, только латинские буквы, цифры, `-` и `_`.
  `SessionValidator` проверяет его до хеширования и запроса к БД.
- `SessionLifetime.Default` = 12 часов. Срок **абсолютный**: продление по
  активности, скользящее окно, refresh-токены и «запомнить меня» не
  реализованы. `SessionIssuer` берёт `createdAtUtc = TimeProvider.GetUtcNow()`;
  `Session.Create` вычисляет `ExpiresAtUtc = createdAtUtc + lifetime`.
- `Session.IsActiveAt(now)` возвращает `true`, только если
  `RevokedAtUtc is null && now < ExpiresAtUtc`. В момент, равный
  `ExpiresAtUtc`, сессия уже недействительна; за один тик до — действует.
- `Session.Create(Guid userId, string tokenHash, DateTimeOffset createdAtUtc, TimeSpan lifetime)`
  проверяет непустой `userId`, формат хеша (64 символа нижнего hex) и
  положительный срок; возвращает `Result<Session, OperationError>` с кодами
  `identity.invalid_user_id`, `identity.invalid_token_hash`,
  `identity.invalid_session_lifetime`. Идентификатор сессии —
  `Guid.CreateVersion7()`.
- `Session.Revoke(DateTimeOffset revokedAtUtc)` идемпотентен: первый вызов
  при `revokedAtUtc >= CreatedAtUtc` фиксирует момент; повторный возвращает
  ту же сессию и не переписывает время; момент раньше создания даёт
  `OperationError` с кодом `identity.invalid_revocation_time` и не меняет
  состояние.

В БД (`identity.sessions`) хранится только `token_hash` типа
`character(64)` с уникальным индексом `ux_sessions_token_hash`; колонки для
сырого токена нет. Сырой токен не логируется и не выводится в
`ToString()`: `SessionIssueResult.Issued.ToString()` содержит только
`ExpiresAtUtc`, `LoginResult.Authenticated.ToString()` — идентификатор
пользователя и срок.

### Выпуск сессии: `SessionIssuer`

`SessionIssuer` (`internal sealed`, scoped, `Infrastructure/Sessions/SessionIssuer.cs`)
реализует `ISessionIssuer`. Зависимости: `IdentityDbContext`,
`ISessionTokenService`, `ISessionRepository`, `IIdentityUnitOfWork`,
`TimeProvider`.

Порядок `IssueAsync(User user, CancellationToken ct)`:

1. Проверить `user` на `null` и отмену. При `ChangeTracker.HasChanges()`
   выбросить `InvalidOperationException` до выпуска токена и открытия
   транзакции. Несохранённые изменения остаются у вызывающего кода.
2. Получить `createdAtUtc = _timeProvider.GetUtcNow()`.
3. Выпустить `rawToken = _tokens.Issue()` и вычислить
   `tokenHash = _tokens.Hash(rawToken)`.
4. Вызвать `Session.Create(user.Id, tokenHash, createdAtUtc, SessionLifetime.Default)`.
   Отказ доменной фабрики на данных, которые уже прошли проверки портов, —
   нарушение контракта: `InvalidOperationException` с кодом, без возврата
   бизнес-отказа.
5. Проверить отмену: после подготовки сущности она не должна попасть в
   контекст или открыть транзакцию.
6. Открыть локальную EF-транзакцию (`BeginTransactionAsync`).
7. Выполнить параметризованный запрос
   `SELECT security_stamp AS "Value" FROM identity.users WHERE id = {user.Id} AND is_active FOR SHARE`
   и прочитать единственное значение (`SingleOrDefaultAsync`).
8. Если значение `null`/пустое (пользователь удалён или деактивирован) или не
   равно `user.SecurityStamp` (снимок устарел) — вернуть
   `SessionIssueResult.CredentialsChanged()`. Транзакция закрывается без
   commit; сессия в контекст ещё не добавлялась.
9. Проверить отмену после ожидания блокировки.
10. Вызвать `ISessionRepository.AddAsync(session, ct)` — сессия добавляется в
    `ChangeTracker` как `Added`, без записи в БД.
11. Проверить отмену; вызвать `IIdentityUnitOfWork.SaveChangesAsync(ct)` —
    `INSERT` в `identity.sessions` внутри открытой транзакции.
12. Проверить отмену до фиксации; вызвать `transaction.CommitAsync(ct)`;
    установить `committed = true`.
13. Только после commit вернуть `SessionIssueResult.Issued(rawToken, session.ExpiresAtUtc)`.

В `finally`: если `!committed`, вызывается `DetachPreparedSession(session)`.
Он проверяет `_context.Entry(session).State`: если состояние не
`EntityState.Detached`, переводит **только эту** сессию в `Detached`. Это
срабатывает и при отказе, отмене или сбое после добавления, и при ошибке
внутри `AddAsync` уже после добавления; для ещё не добавленной сущности
операция безвредна. `ChangeTracker.Clear()` не вызывается, поэтому остальные
отслеживаемые сущности контекста не затрагиваются. До начала фиксации выход
из транзакции без подтверждения приводит к откату. При потере связи во
время `CommitAsync` результат в базе может быть неизвестен. Исключение
передаётся вызывающему коду, а токен без подтверждения фиксации не выдаётся.

```mermaid
sequenceDiagram
    participant Handler as LoginCommandHandler
    participant Issuer as SessionIssuer
    participant Tokens as ISessionTokenService
    participant Session as Session
    participant Repo as ISessionRepository
    participant UoW as IIdentityUnitOfWork
    participant DB as PostgreSQL
    Handler->>Issuer: IssueAsync(user snapshot, ct)
    Issuer->>Issuer: проверка аргумента, отмены и ChangeTracker.HasChanges()
    break есть несохранённые изменения
        Issuer-->>Handler: InvalidOperationException
    end
    Issuer->>Issuer: TimeProvider.GetUtcNow
    Issuer->>Tokens: Issue()
    Tokens-->>Issuer: сырой токен, 32 случайных байта base64url
    Issuer->>Tokens: Hash(rawToken)
    Tokens-->>Issuer: SHA-256 lower hex, 64 символа
    Issuer->>Session: Create(user.Id, hash, now, 12 часов)
    Session-->>Issuer: Session или OperationError
    Issuer->>DB: BEGIN
    Issuer->>DB: SELECT security_stamp WHERE id = @id AND is_active FOR SHARE
    alt владелец удалён, неактивен или stamp изменился
        DB-->>Issuer: нет строки, пустой stamp или другой stamp
        Issuer-->>Handler: SessionIssueResult.CredentialsChanged
    else stamp совпал
        DB-->>Issuer: актуальный security_stamp
        Issuer->>Repo: AddAsync(session, ct)
        Repo-->>Issuer: сущность Added в контексте, без записи в БД
        Issuer->>UoW: SaveChangesAsync(ct)
        UoW->>DB: INSERT identity.sessions с token_hash и моментами
        Issuer->>DB: COMMIT
        alt фиксация подтверждена
            DB-->>Issuer: подтверждение
            Issuer-->>Handler: SessionIssueResult.Issued с токеном и ExpiresAtUtc
        else связь прервана во время фиксации
            Issuer-->>Handler: исключение без выдачи токена
        end
    end
```

### Проверка сессии: `SessionValidator`

`SessionValidator` (`internal sealed`, scoped, `Infrastructure/Sessions/SessionValidator.cs`)
реализует `ISessionValidator`. Зависимости: `IdentityDbContext`,
`ISessionTokenService`, `TimeProvider`. Порт возвращает
`Task<Result<ValidatedSession, OperationError>>`;
`ValidatedSession(Guid UserId, Guid SessionId, UserRole Role)` содержит
проверенные идентификаторы сессии и актуальную системную роль владельца из
БД. Схема БД не менялась: роли уже хранятся в `identity.user_roles` и
`identity.roles`.

Порядок `ValidateAsync(string? token, CancellationToken ct)`:

1. Проверить отмену — она имеет приоритет над любым отказом.
2. Если `!SessionTokenFormat.IsValid(token)` — вернуть
   `OperationError(IdentityErrorCodes.InvalidSession, "Сессия недействительна.")`
   без хеширования и обращения к БД.
3. Вычислить `tokenHash = _tokens.Hash(token!)`.
4. Одним EF LINQ-запросом с `AsNoTracking`, материализуемым `ToListAsync`:
   - `Sessions` фильтруются по `session.TokenHash == tokenHash`;
   - `INNER JOIN` с `Users` по `session.UserId == user.Id` (сессия без
     пользователя не даёт строки);
   - два левых соединения с `UserRoles` и `Roles` сохраняют сессию
     без назначения роли в виде строки с `RoleName = null`;
   - в выборку входят сессия, признак активности владельца и имя роли.
     `Take(2)` ограничивает результат на стороне PostgreSQL. Вторая строка
     уже означает, что роль неоднозначна.
   `PasswordHash`, `SecurityStamp` и профиль не загружаются; сущности не
   отслеживаются.
5. Проверить отмену после чтения.
6. Если `candidates.Count != 1` — вернуть единый `InvalidSession`. Ноль
   строк означает отсутствие сессии/владельца; больше одной строки —
   несколько назначений ролей; оба случая неотличимы для клиента.
7. `UserRoleExtensions.TryParseRoleName(candidate.RoleName, out UserRole role)`:
   `null`, отсутствующая, неизвестная, числовая, составная или набранная в
   другом регистре роль — единый `InvalidSession`. `Enum.TryParse` не
   используется.
8. Если владелец неактивен, есть отметка отзыва или достигнут абсолютный срок — единый
   `InvalidSession` (неактивный владелец, отзыв или истечение).
9. После успешной проверки записать время активности, если с прошлой отметки
   прошло не менее пяти минут или отметки нет. Условное обновление повторяет
   проверку срока, отсутствия отзыва и давности отметки непосредственно в базе.
10. Вернуть
   `ValidatedSession(candidate.Session.UserId, candidate.Session.Id, role)`.

Все причины отказа — отсутствующий, пустой, некорректный по формату,
неизвестный, отозванный, истёкший токен, неактивный владелец, отсутствие
роли, несколько ролей, неизвестная роль или неверный регистр её имени —
дают один и тот же тип, код `identity.invalid_session` и сообщение «Сессия
недействительна.». Токен, причина и имя роли в сообщение не попадают.
Валидатор не сохраняет личность, не меняет `HttpContext`, не работает с
cookie и не вызывает `SaveChanges`. Поскольку чтение идёт без
отслеживания и без кеша, отзыв, истечение, деактивация владельца или смена
его роли, зафиксированные другим контекстом, видны при следующей валидации
в том же экземпляре валидатора. Роль в `ValidatedSession` — актуальная на
момент проверки; при следующем запросе она читается снова.

```mermaid
sequenceDiagram
    participant Caller as Будущий HTTP-обработчик или вызывающий код
    participant Validator as SessionValidator
    participant Tokens as ISessionTokenService
    participant DB as PostgreSQL
    Caller->>Validator: ValidateAsync(rawToken, ct)
    Validator->>Validator: проверка отмены
    alt токен отсутствует или формат неверен
        Validator-->>Caller: OperationError identity.invalid_session
    else формат 43 символа base64url
        Validator->>Tokens: Hash(rawToken)
        Tokens-->>Validator: SHA-256 lower hex
        Validator->>DB: один запрос: Sessions INNER JOIN Users LEFT JOIN UserRoles/Roles, AsNoTracking
        DB-->>Validator: 0, 1 или несколько строк: Session, OwnerIsActive, RoleName
        Validator->>Validator: проверка отмены
        alt строк не ровно одна, или роль отсутствует/неизвестна/другой регистр, или владелец неактивен, или сессия неактивна
            Validator-->>Caller: OperationError identity.invalid_session
        else ровно одна строка, известная точная роль, активный владелец и активная сессия
            opt Отметка отсутствует или устарела
                Validator->>DB: Условно обновить время активности
            end
            Validator-->>Caller: ValidatedSession(UserId, SessionId, Role)
        end
    end
```

### `CurrentUser`: чтение доверенных claims и роли

`CurrentUser` (`internal sealed`, scoped,
`Infrastructure/Authentication/CurrentUser.cs`) реализует `ICurrentUser`.
Зависимость — `IHttpContextAccessor`; `AddIdentityModule` вызывает
`AddHttpContextAccessor()`. Порт отдаёт `Guid? UserId`, `Guid? SessionId`,
`UserRole? Role`, `bool IsAuthenticated`. Адаптер:

- при каждом обращении к свойству читает текущую личность и за один
  проход по её утверждениям собирает `CurrentUserSnapshot`. Для каждой
  проверки `PermissionChecker` берёт один такой снимок без кеширования;
- использует только основную `ClaimsIdentity` из `HttpContext.User.Identity`.
  Если она отсутствует или не аутентифицирована, все значения пусты, даже
  если вторичная личность аутентифицирована; другие личности не дополняют
  основную;
- для каждого из трёх типов claims требует **ровно одно** совпадение в
  основной личности (`StringComparison.Ordinal`). Отсутствие, дублирование,
  некорректное значение или `Guid.Empty` дают `null`/`false`; при
  дублировании не берётся ни первое, ни последнее значение;
- берёт идентификатор пользователя из claim
  `ClaimTypes.NameIdentifier` (`IdentityClaimTypes.UserId`), идентификатор
  сессии — из claim `"session_id"` (`IdentityClaimTypes.SessionId`), роль —
  из claim `ClaimTypes.Role` (`IdentityClaimTypes.Role`). `IdentityClaimTypes`
  — `public static class` в `Infrastructure/Authentication` с тремя
  константами. Значение роли разбирается точным
  `UserRoleExtensions.TryParseRoleName`: известные канонические имена
  `Admin`/`User`; неизвестное, числовое, составное или набранное в другом
  регистре имя даёт `null`. `Enum.TryParse` не используется;
- `IsAuthenticated` истинно только при одновременных корректных `UserId`,
  `SessionId` и `Role`; иначе `false`. `CurrentUserSnapshot.AuthenticatedRole`
  проверяет оба nullable GUID через `TryGetNonEmpty` и роль через
  `TryGetKnownRole`; пустой GUID и неизвестная роль не подтверждают личность;
- не обращается к БД, не читает токены и cookie, не проверяет сессию, не
  вызывает `SessionValidator`. Доверенную личность должен сформировать
  только будущий обработчик аутентификации после успешной проверки
  `ISessionValidator`; до этого и при повреждённых claims значения пусты.

`Role` и `IsAuthenticated` нужны для системной авторизации:
`PermissionChecker` требует полный доверенный контекст и берёт разрешения
роли из `RolePermissions`. `CreateUserCommandHandler` и
`GetCurrentUserQueryHandler` по-прежнему читают `UserId`; `CreateUser`
дополнительно использует `IPermissionChecker.HasPermission(Users.CreateAdmin)`
при запросе роли `Admin`. Профиль и email для ответа `GetCurrentUser`
Application читает из репозитория (`IUserProfileReader`, `AsNoTracking`), а
не из claims. Роль в claims относится к моменту проверки сессии; в рамках
уже начатого запроса она не перечитывается, поэтому критичные изменения
полномочий дополнительно проверяются в транзакции владельца (см.
[AUTHORIZATION.md](AUTHORIZATION.md)).

### Жизненный цикл серверной сессии

```mermaid
stateDiagram-v2
    state "Активна" as Active
    state "Истекла" as Expired
    state "Отозвана" as Revoked
    state "Владелец неактивен или удалён" as OwnerUnavailable
    [*] --> Active: Session.Create, now раньше ExpiresAtUtc
    Active --> Expired: now не раньше ExpiresAtUtc
    Active --> Revoked: Session.Revoke, RevokedAtUtc задан
    Active --> OwnerUnavailable: деактивация или удаление владельца
    Expired --> [*]
    Revoked --> [*]
    OwnerUnavailable --> [*]
```

| Состояние | Условие | Что видит `SessionValidator` |
|---|---|---|
| Создана | строка в `identity.sessions` вставлена и зафиксирована; `RevokedAtUtc` = `NULL` | до `ExpiresAtUtc` — `ValidatedSession` при ровно одной известной роли |
| Активна | `RevokedAtUtc is null` и `now < ExpiresAtUtc`, владелец активен, ровно одна известная точная роль | `ValidatedSession(UserId, SessionId, Role)` |
| Истекла | `now >= ExpiresAtUtc` | `invalid_session`; строка остаётся в БД |
| Отозвана | `RevokedAtUtc` установлен в момент не раньше `CreatedAtUtc` | `invalid_session`; время первого отзыва не перезаписывается |
| Владелец деактивирован | `identity.users.is_active = false` | `invalid_session`; сама строка сессии не меняется |
| Владелец удалён | строки `identity.users` нет | каскадный `DELETE` удаляет сессии по `fk_sessions_users_user_id`; проверить токен нельзя |
| Роль отсутствует, не одна, неизвестна или неверный регистр | нет строки `user_roles`/`roles`, несколько назначений, неизвестное/неканоническое имя | `invalid_session`; строка сессии не меняется |

[Сброс пароля по ссылке](USE-CASES.md#resetpassword) отзывает все активные сессии
с причиной `PasswordChanged`. Фоновая
очистка истёкших/отозванных строк и ограничение числа активных сессий **не
реализованы**. Сессия не продлевается; refresh-токенов нет. Удаление
пользователя каскадно удаляет его сессии (ограничение `ON DELETE CASCADE`).

## Конкурентная выдача и смена учётных данных

Проверка пароля в `Login` выполняется **вне** транзакции БД: хеширование
может быть дорогим, и удерживать блокировку на это время нельзя. После
успешной проверки `LoginCommandHandler` передаёт снимок `User`, прочитанный
`UserRepository.FindByEmailAsync` без отслеживания, в `ISessionIssuer`.
Снимок содержит `SecurityStamp` на момент чтения (до проверки пароля).

`SessionIssuer` открывает транзакцию и берёт на строку владельца
разделяемую блокировку `FOR SHARE` в запросе
`SELECT security_stamp ... WHERE id = @id AND is_active FOR SHARE`, затем
сравнивает прочитанный stamp со снимком и вставляет сессию в той же
транзакции. Разделяемая блокировка:

- совместима с другими `FOR SHARE`: параллельные успешные входы одного
  пользователя не мешают друг другу и создают независимые сессии;
- несовместима с `UPDATE`/`DELETE` той же строки: изменение
  `security_stamp`, `password_hash`, `is_active` или удаление пользователя
  ждёт завершения транзакции входа;
- берётся по `id` конкретного пользователя: входы разных пользователей не
  блокируют друг друга.

[Смена собственного пароля](USE-CASES.md#changepassword) реализована в
T-0013. Сервис проверяет текущий пароль и вычисляет новый хеш до транзакции.
Внутри неё он получает `FOR UPDATE` по владельцу и заново проверяет
`SecurityStamp`, активность, роль и сессию. Обновление хеша и обеих версий
записи, а также отзыв всех активных сессий с причиной `PasswordChanged`
фиксируются вместе. После успеха пользователь входит заново.
[Восстановление забытого пароля](USE-CASES.md#resetpassword) использует тот же порядок блокировок.

Два возможных порядка при конкуренции со входом:

| Порядок | Что происходит | Итог |
|---|---|---|
| Смена пароля получила блокировку первой | вход в `SessionIssuer` ждёт на `FOR SHARE`, пока смена не зафиксируется; затем читает строку и видит новый `security_stamp` (или отсутствие активной строки) | снимок `user.SecurityStamp` не совпадает → `CredentialsChanged`, новая сессия не создаётся и не вставляется |
| Вход получил `FOR SHARE` первым | `SessionIssuer` вставляет сессию и фиксирует её; смена ждёт освобождения разделяемой блокировки, затем в своей транзакции отзывает все активные сессии пользователя, включая только что зафиксированную | выпущенная конкурентная сессия оказывается отозванной; после завершения смены активных сессий по старому паролю нет |

Почему отзыв всех сессий обязателен: `SessionValidator` проверяет
существование сессии, `RevokedAtUtc is null`, `now < ExpiresAtUtc` и
`is_active` владельца, но **не** сравнивает `SecurityStamp` с каким-либо
сохранённым значением. Поэтому простого обновления `security_stamp` без
отзыва недостаточно: ранее выданные токены продолжали бы действовать до
истечения 12-часового абсолютного срока. Деактивация владельца действует на
все сессии сразу, потому что `SessionValidator` читает `is_active` при
каждой проверке.

Обе ветки конкурентного порядка и совместимость параллельных входов
смоделированы интеграционными тестами
`SessionIssuerTests.IssueAsync_ConcurrentCredentialChangeHoldsOwnerRowLock_ReturnsCredentialsChangedAfterCommit`,
`SessionIssuerTests.IssueAsync_LoginHoldsShareLockDuringSave_CredentialChangeWaitsThenRevokesIssuedSession`,
`SessionIssuerTests.IssueAsync_ConcurrentLoginsForSameUser_CreateTwoIndependentActiveSessions`
и `SessionIssuerTests.IssueAsync_HeldLoginForOneUser_DoesNotBlockAnotherUser`.
В дополнение к моделям на SQL тесты `ChangePasswordTests` проверяют оба
порядка через реальные конвейеры входа и смены пароля.

## Целевая интеграция с HTTP

> **Целевая архитектура, не реализовано.** В модуле нет
> `SessionAuthenticationHandler`, cookie-аутентификации, middleware,
> `UseAuthentication`/`UseAuthorization`, HTTP-входа, antiforgery/CSRF и
> JWT/Bearer. Готовы только контракты и адаптеры: `ISessionValidator` /
> `SessionValidator`, `ICurrentUser` / `CurrentUser`, `IdentityClaimTypes`,
> а также `ISessionIssuer`, возвращающий сырой токен и срок для будущей
> cookie. Системная авторизация конвейера (`AuthorizationDecorator`,
> `PermissionChecker`, атрибуты сценариев) реализована отдельно; HTTP-
> маппинг `PipelineError` в статусы — план.

Целевая цепочка:

```text
Браузер (cookie) → будущий SessionAuthenticationHandler
  → ISessionValidator.ValidateAsync(rawToken)
      → ValidatedSession(UserId, SessionId, Role)
  → ClaimsPrincipal: ClaimTypes.NameIdentifier = UserId, "session_id" = SessionId, ClaimTypes.Role = каноническое имя роли
  → HttpContext.User = principal
  → CurrentUser (IHttpContextAccessor) → ICurrentUser (UserId?, SessionId?, Role?, IsAuthenticated)
  → PermissionChecker (IPermissionChecker: полный контекст + RolePermissions)
  → AuthorizationDecorator проверяет политику сценария
  → ValidationDecorator (если есть) → адаптер → бизнес-обработчик
       (LoginCommandHandler / CreateUserCommandHandler / GetCurrentUserQueryHandler)
```

Предполагаемые элементы HTTP-слоя (план из ADR-0002, в коде отсутствуют):

- cookie `__Host-anonymizer.session` с флагами `HttpOnly`, `Secure`,
  `SameSite=Strict`, `Path=/`, без `Domain`; `Expires`/`MaxAge` совпадают с
  `ExpiresAtUtc` сессии (абсолютный срок 12 часов, без скользящего
  продления);
- обработчик аутентификации на каждом запросе читает cookie, вызывает
  `ISessionValidator` и при успехе формирует `ClaimsPrincipal` с claims
  `IdentityClaimTypes.UserId`, `IdentityClaimTypes.SessionId` и
  `IdentityClaimTypes.Role` (каноническое имя роли из `ValidatedSession`); при
  отказе запрос остаётся анонимным, а недействительная cookie удаляется;
- будущий HTTP-эндпоинт входа получает `LoginResult.Authenticated` с
  `SessionToken` и `ExpiresAtUtc` и устанавливает cookie; сам
  `LoginCommandHandler` cookie не трогает;
- после успешного `Logout` или `LogoutAll` будущий обработчик удаляет cookie текущей сессии, если она отозвана.
- CSRF-защита изменяющих запросов (Antiforgery) и rate limiting в модуле не
  реализованы.

```mermaid
sequenceDiagram
    actor Browser as Браузер
    participant Handler as SessionAuthenticationHandler, не реализовано
    participant Validator as ISessionValidator, реализовано
    participant DB as PostgreSQL
    participant Principal as ClaimsPrincipal, не реализовано
    participant Current as CurrentUser, реализовано
    participant App as IPipeline Identity, реализовано
    Browser->>Handler: HTTP-запрос с cookie сессии
    Handler->>Handler: извлечь сырой токен из cookie
    Handler->>Validator: ValidateAsync(rawToken, ct)
    Validator->>DB: один запрос: сессия, активность владельца и роли (LEFT JOIN), AsNoTracking
    alt сессия недействительна
        DB-->>Validator: нет действующей сессии
        Validator-->>Handler: OperationError identity.invalid_session
        Handler-->>Browser: анонимный запрос, cookie удаляется
    else сессия действует
        DB-->>Validator: ровно одна строка с известной точной ролью и активным владельцем
        Validator-->>Handler: ValidatedSession(UserId, SessionId, Role)
        Handler->>Principal: claims NameIdentifier, session_id, ClaimTypes.Role
        Handler->>Handler: HttpContext.User = principal
        Handler->>App: вызов сценария через IPipeline&lt;TRequest, Result&lt;TResult, PipelineError&gt;&gt;
        App->>Current: UserId, SessionId, Role, IsAuthenticated из HttpContext.User
        Current-->>App: значения или null/false
        App->>App: AuthorizationDecorator → PermissionChecker → ValidationDecorator → handler
        App-->>Handler: Result&lt;TResult, PipelineError&gt; (бизнес-результат или ошибка конвейера)
        Handler-->>Browser: HTTP-ответ без деталей внутренних причин
    end
```

В этой диаграмме `ISessionValidator`, `CurrentUser`, `PermissionChecker`,
`AuthorizationDecorator`, `ValidationDecorator` и `IPipeline`
соответствуют реализованным компонентам; обработчик аутентификации, чтение
cookie, заполнение `ClaimsPrincipal` в реальном запросе, HTTP-маппинг и
HTTP-ответы — целевая архитектура, которой в коде нет. JWT, Bearer-токены и
подписанные самостоятельные токены не используются: сессия — случайный
непрозрачный токен, проверяемый по БД.
