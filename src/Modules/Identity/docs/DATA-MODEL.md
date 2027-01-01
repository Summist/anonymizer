# Модель данных модуля Identity

Схема `identity` принадлежит модулю `Identity` и живёт в общей PostgreSQL.
Документ составлен по EF-конфигурациям (`Infrastructure/Persistence/Configurations`),
`IdentityDbContext` и миграциям. Слой Presentation и другие модули не
должны обращаться к таблицам `identity` напрямую.

> **Актуализация T-0006 (2026-12-27).** Системная авторизация
> (`IdentityPermissions`, `RolePermissions`, `PermissionChecker`) реализована
> **в коде** и новых таблиц или колонок не требует. Схема `identity` и обе
> миграции не менялись. `identity.role_claims` и `identity.user_claims` для
> permissions не используются. Будущие таблицы `projects.*`
> (`projects`, `documents`, `project_members`, `project_member_permissions`,
> `document_permissions`) — только предварительный план из
> [docs/AUTHORIZATION.md](../../../../docs/AUTHORIZATION.md); в этой
> схеме и в T-0006 их нет. `SessionValidator` теперь в том же одном запросе
> читает и роли (см. [AUTHENTICATION.md](AUTHENTICATION.md#проверка-сессии-sessionvalidator)).

## Сущности и связи

```mermaid
erDiagram
    users ||--o{ sessions : "user_id"
    users ||--o{ user_roles : "user_id"
    roles ||--o{ user_roles : "role_id"
    users ||--o{ user_claims : "user_id"
    roles ||--o{ role_claims : "role_id"
    users ||--o{ user_logins : "user_id"
    users ||--o{ user_tokens : "user_id"
    outbox_messages {
        uuid id PK
        varchar event_type
        jsonb payload
        timestamptz occurred_at_utc
        timestamptz processed_at_utc
        timestamptz failed_at_utc
        int attempt_count
        timestamptz next_attempt_at_utc
        varchar last_error_code
    }
    users {
        uuid id PK
        boolean is_active
        timestamptz created_at_utc
        varchar user_name
        varchar normalized_user_name
        varchar email
        varchar normalized_email
        boolean email_confirmed
        text password_hash
        text security_stamp
        text concurrency_stamp
        text phone_number
        boolean phone_number_confirmed
        boolean two_factor_enabled
        timestamptz lockout_end
        boolean lockout_enabled
        integer access_failed_count
        varchar first_name
        varchar last_name
        varchar patronymic
    }
    roles {
        uuid id PK
        varchar name
        varchar normalized_name
        text concurrency_stamp
    }
    sessions {
        uuid id PK
        uuid user_id FK
        char64 token_hash
        timestamptz created_at_utc
        timestamptz expires_at_utc
        timestamptz revoked_at_utc
        varchar ip_address
        varchar user_agent
        timestamptz last_activity_at_utc
        uuid revoked_by_user_id
        varchar revocation_reason
    }
    user_roles {
        uuid user_id PK
        uuid role_id PK
    }
    user_claims {
        integer id PK
        uuid user_id FK
        text claim_type
        text claim_value
    }
    role_claims {
        integer id PK
        uuid role_id FK
        text claim_type
        text claim_value
    }
    user_logins {
        text login_provider PK
        text provider_key PK
        text provider_display_name
        uuid user_id FK
    }
    user_tokens {
        uuid user_id PK
        text login_provider PK
        text name PK
        text value
    }
    setup_completion {
        boolean completed PK
    }
    ef_migrations_history {
        varchar MigrationId PK
        varchar ProductVersion
    }
```

Все сущности на диаграмме находятся в схеме `identity`. `ef_migrations_history`
на диаграмме обозначает служебную таблицу EF Core
`identity."__EFMigrationsHistory"`; она создаётся и ведётся EF Core, а не
миграцией вручную.

| Сущность | Тип в коде | Таблица | Назначение |
|---|---|---|---|
| Пользователь | `User : IdentityUser<Guid>` ([User.cs](../Identity/Domain/Users/User.cs)) | `identity.users` | учётная запись, профиль, активность, учётные данные Identity |
| Роль | `Role : IdentityRole<Guid>` ([Role.cs](../Identity/Domain/Roles/Role.cs)) | `identity.roles` | фиксированные системные роли `Admin`, `User` |
| Сессия | `Session` ([Session.cs](../Identity/Domain/Sessions/Session.cs)) | `identity.sessions` | непрозрачная серверная сессия; хранит только хеш токена |
| Назначение роли | `IdentityUserRole<Guid>` (тип Identity) | `identity.user_roles` | связь пользователя и роли; в срезе ровно одна роль на пользователя |
| Утверждения пользователя | `IdentityUserClaim<Guid>` | `identity.user_claims` | стандартная таблица Identity; сценариями не используется |
| Утверждения роли | `IdentityRoleClaim<Guid>` | `identity.role_claims` | стандартная таблица Identity; для permissions не используется: системные разрешения заданы кодом (`RolePermissions`), сценариями таблица не заполняется и не читается |
| Внешние входы | `IdentityUserLogin<Guid>` | `identity.user_logins` | задел под внешние провайдеры; не используется |
| Запросы одноразовых ссылок | `IdentityUserToken<Guid>` | `identity.user_tokens` | время выдачи и отпечаток запроса |
| Завершение настройки | служебная таблица без сущности EF | `identity.setup_completion` | запрет повторной настройки |
| История миграций | таблица EF Core | `identity."__EFMigrationsHistory"` | применённые миграции модуля |

`UserProfile` ([IUserProfileReader.cs](../Identity/Application/Abstractions/Persistence/IUserProfileReader.cs)) и
`UserDto` ([UserDto.cs](../Identity/Application/Users/Profiles/UserDto.cs)) — не
таблицы: первая является лёгкой read-моделью одного запроса, второй —
безопасным снимком для Application. Хеш пароля и служебные поля Identity в
них не входят.

## Таблицы PostgreSQL

Имена таблиц и колонок — snake_case в схеме `identity`. Типы приведены по
миграциям. «NULL» в таблицах ниже означает, допускает ли колонка `NULL` в
БД; обязательность значений в домене и Application может быть строже.

### Перечень физических таблиц

| Таблица | Назначение | Первичный ключ | Внешние ключи | Индексы и ограничения |
|---|---|---|---|---|
| `identity.users` | учётные записи, профиль, учётные данные Identity | `PK_users (id)` | — | `ux_users_normalized_email`, `ux_users_normalized_user_name` (оба UNIQUE) |
| `identity.roles` | системные роли `Admin`, `User` и задел под claims | `PK_roles (id)` | — | `ux_roles_normalized_name` (UNIQUE) |
| `identity.user_roles` | назначения ролей пользователям | `PK_user_roles (user_id, role_id)` | `FK_user_roles_users_user_id` → `users`, `FK_user_roles_roles_role_id` → `roles` (оба CASCADE) | `IX_user_roles_role_id` |
| `identity.user_claims` | утверждения пользователя; не используются | `PK_user_claims (id)` | `FK_user_claims_users_user_id` → `users` (CASCADE) | `IX_user_claims_user_id` |
| `identity.role_claims` | утверждения роли; не используются | `PK_role_claims (id)` | `FK_role_claims_roles_role_id` → `roles` (CASCADE) | `IX_role_claims_role_id` |
| `identity.user_logins` | внешние входы; не используются | `PK_user_logins (login_provider, provider_key)` | `FK_user_logins_users_user_id` → `users` (CASCADE) | `IX_user_logins_user_id` |
| `identity.user_tokens` | запросы подтверждения и сброса пароля | `PK_user_tokens (user_id, login_provider, name)` | `FK_user_tokens_users_user_id` → `users` (CASCADE) | — |
| `identity.sessions` | серверные сессии; хранят только хеш токена | `PK_sessions (id)` | `fk_sessions_users_user_id` → `users` (CASCADE) | `ux_sessions_token_hash` (UNIQUE), `IX_sessions_user_id`, `ck_sessions_expires_after_created`, `ck_sessions_revoked_after_created` |
| `identity.outbox_messages` | исходящие интеграционные события | `PK_outbox_messages (id)` | — | частичный индекс ожидания и ограничения состояний |
| `identity.setup_completion` | отметка завершения настройки | `completed` | — | `CHECK (completed)` допускает только `TRUE` |
| `identity."__EFMigrationsHistory"` | история применённых миграций EF Core | ключ EF Core по идентификатору миграции | — | создаётся и ведётся EF Core |

### `identity.setup_completion`

Таблица содержит не более одной строки. Единственная колонка `completed`
имеет тип `boolean`, первичный ключ запрещает `NULL` и повторы, ограничение
проверки исключает `FALSE`. Таблица не связана с пользователями внешним ключом.
При удалении пользователя отметка сохраняется. Секрет в БД не передаётся.

### `identity.users`

| Колонка | Тип | NULL | Назначение |
|---|---|---|---|
| `id` | `uuid` | нет | первичный ключ `PK_users`; `Guid.CreateVersion7()` в `User.Create` |
| `is_active` | `boolean` | нет | признак активности; `false` после `User.Deactivate()`; проверяется входом, `SessionIssuer` и `SessionValidator` |
| `created_at_utc` | `timestamptz` | нет | момент создания из `TimeProvider` |
| `user_name` | `varchar(320)` | да | исходный username после `Trim`; ширина 320 сохранена с начальной миграции, фактическую длину 3–50 проверяют домен и валидатор |
| `normalized_user_name` | `varchar(320)` | да | нормализованный username (верхний регистр) для уникальности и поиска Identity |
| `email` | `varchar(320)` | да | исходный email после `Trim`; логин |
| `normalized_email` | `varchar(320)` | да | нормализованный email для уникальности и поиска входа |
| `email_confirmed` | `boolean` | нет | устанавливается командой `ConfirmEmail` |
| `password_hash` | `text` | да | хеш пароля, создаваемый `UserManager`/`IPasswordHasher<User>`; открытый пароль не хранится |
| `security_stamp` | `text` | да | отметка безопасности Identity; снимок сверяется в `SessionIssuer` |
| `concurrency_stamp` | `text` | да | токен оптимистичной конкурентности Identity/EF (`IsConcurrencyToken`) |
| `phone_number` | `text` | да | стандартное поле Identity; не используется |
| `phone_number_confirmed` | `boolean` | нет | стандартное поле Identity; не используется |
| `two_factor_enabled` | `boolean` | нет | стандартное поле Identity; не используется |
| `lockout_end` | `timestamptz` | да | стандартное поле Identity; lockout не реализован |
| `lockout_enabled` | `boolean` | нет | стандартное поле Identity; lockout не реализован |
| `access_failed_count` | `integer` | нет | стандартное поле Identity; счётчик попыток не ведётся модулем |
| `first_name` | `varchar(100)` | нет | имя; добавлено миграцией `AddUserProfileFields` с `DEFAULT ''` |
| `last_name` | `varchar(100)` | нет | фамилия; добавлено той же миграцией с `DEFAULT ''` |
| `patronymic` | `varchar(100)` | да | отчество или `NULL`, если не задано; добавлено той же миграцией |

Уникальные индексы: `ux_users_normalized_email` (`normalized_email`),
`ux_users_normalized_user_name` (`normalized_user_name`). Обычного индекса по
`email` или `user_name` нет: поиск идёт по нормализованным колонкам.

### `identity.roles`

| Колонка | Тип | NULL | Назначение |
|---|---|---|---|
| `id` | `uuid` | нет | первичный ключ `PK_roles` |
| `name` | `varchar(256)` | да | исходное имя роли: `Admin` или `User`; проверяется с учётом регистра |
| `normalized_name` | `varchar(256)` | да | `ADMIN` или `USER`; уникальный индекс `ux_roles_normalized_name` |
| `concurrency_stamp` | `text` | да | токен конкурентности EF (`IsConcurrencyToken`); у seed-ролей фиксированные значения |

Начальные роли засеваются миграцией `InitialIdentity`:

| `id` | `name` | `normalized_name` | `concurrency_stamp` |
|---|---|---|---|
| `01900000-0000-7000-8000-000000000001` | `Admin` | `ADMIN` | `seed-admin-concurrency-stamp` |
| `01900000-0000-7000-8000-000000000002` | `User` | `USER` | `seed-user-concurrency-stamp` |

`RoleConfiguration` строит seed-роли через `Role.Create`, после чего
переопределяет `Id` и `ConcurrencyStamp` фиксированными значениями.

### `identity.sessions`

| Колонка | Тип | NULL | Назначение |
|---|---|---|---|
| `id` | `uuid` | нет | первичный ключ `PK_sessions`; `Guid.CreateVersion7()` в `Session.Create` |
| `user_id` | `uuid` | нет | владелец; внешний ключ `fk_sessions_users_user_id` → `identity.users(id)` с `ON DELETE CASCADE` |
| `token_hash` | `character(64)` | нет | SHA-256 сырого токена в нижнем регистре hex; уникальный индекс `ux_sessions_token_hash`; сырого токена в схеме нет |
| `created_at_utc` | `timestamptz` | нет | момент выпуска из `TimeProvider` |
| `expires_at_utc` | `timestamptz` | нет | абсолютный момент истечения `created_at_utc + 12 часов` |
| `ip_address` | `varchar(64)` | да | адрес подключения при входе |
| `user_agent` | `varchar(512)` | да | описание клиента при входе |
| `last_activity_at_utc` | `timestamptz` | да | последняя зафиксированная активность |
| `revoked_by_user_id` | `uuid` | да | инициатор первого отзыва, без внешнего ключа |
| `revocation_reason` | `varchar(32)` | да | имя значения `SessionRevocationReason` |
| `revoked_at_utc` | `timestamptz` | да | момент первого отзыва; `NULL`, пока сессия не отозвана |

Ограничения таблицы:

- `CHECK ck_sessions_expires_after_created`: `expires_at_utc > created_at_utc`.
- `CHECK ck_sessions_revoked_after_created`: `revoked_at_utc IS NULL OR revoked_at_utc >= created_at_utc`.
- `PRIMARY KEY (id)` — `PK_sessions`.
- `FOREIGN KEY (user_id) REFERENCES identity.users(id) ON DELETE CASCADE` — `fk_sessions_users_user_id`.
- `UNIQUE (token_hash)` — индекс `ux_sessions_token_hash`.
- индекс `IX_sessions_user_id` по `user_id` (создан миграцией `InitialIdentity`).

Сведения об устройстве относятся к персональным данным. Они не попадают в сообщения
ошибок и журналы. У старых сессий новые поля остаются пустыми до соответствующего
действия. Фоновая очистка пока отсутствует. Срок хранения нужно определить до запуска.

### `identity.outbox_messages`

| Колонка | Тип | Назначение |
|---|---|---|
| `id` | uuid | идентификатор события, первичный ключ, не генерируется БД |
| `event_type` | varchar(200) | стабильное логическое имя события |
| `payload` | jsonb | сериализованные данные |
| `occurred_at_utc` | timestamptz | время возникновения |
| `processed_at_utc` | timestamptz, null | успешная доставка |
| `failed_at_utc` | timestamptz, null | окончательный отказ |
| `attempt_count` | integer | число попыток с зафиксированным результатом |
| `next_attempt_at_utc` | timestamptz, null | время следующей попытки; отсутствует у завершённых |
| `last_error_code` | varchar(200), null | безопасный код последней ошибки |

Имена событий проверяются при регистрации и создании сообщения, коды
ошибок — до изменения счётчика попыток. Для обоих полей предел составляет
200 символов Юникода, как в колонках `varchar(200)`. Отклонённый код
оставляет сообщение в исходном состоянии.

CHECK-ограничения проверяют неотрицательное число попыток, несовместимость
двух окончательных состояний и наличие следующей попытки только для
незавершённого сообщения. Частичный индекс `ix_outbox_messages_pending`
по `next_attempt_at_utc, occurred_at_utc, id` включает только незавершённые
сообщения. Связи с бизнес-таблицами нет: событие может пережить удаление
исходной сущности.

### Стандартные таблицы Identity

| Таблица | Колонки | Первичный ключ | Внешние ключи и индексы |
|---|---|---|---|
| `identity.user_roles` | `user_id uuid NOT NULL`, `role_id uuid NOT NULL` | `PK_user_roles (user_id, role_id)` | `FK_user_roles_users_user_id` → `users(id)` cascade; `FK_user_roles_roles_role_id` → `roles(id)` cascade; `IX_user_roles_role_id` |
| `identity.user_claims` | `id integer GENERATED BY DEFAULT AS IDENTITY NOT NULL`, `user_id uuid NOT NULL`, `claim_type text NULL`, `claim_value text NULL` | `PK_user_claims (id)` | `FK_user_claims_users_user_id` → `users(id)` cascade; `IX_user_claims_user_id` |
| `identity.role_claims` | `id integer GENERATED BY DEFAULT AS IDENTITY NOT NULL`, `role_id uuid NOT NULL`, `claim_type text NULL`, `claim_value text NULL` | `PK_role_claims (id)` | `FK_role_claims_roles_role_id` → `roles(id)` cascade; `IX_role_claims_role_id` |
| `identity.user_logins` | `login_provider text NOT NULL`, `provider_key text NOT NULL`, `provider_display_name text NULL`, `user_id uuid NOT NULL` | `PK_user_logins (login_provider, provider_key)` | `FK_user_logins_users_user_id` → `users(id)` cascade; `IX_user_logins_user_id` |
| `identity.user_tokens` | `user_id uuid NOT NULL`, `login_provider text NOT NULL`, `name text NOT NULL`, `value text NULL` | `PK_user_tokens (user_id, login_provider, name)` | `FK_user_tokens_users_user_id` → `users(id)` cascade |

Имена первичных ключей, внешних ключей и индексов стандартных таблиц
Identity имеют вид, сгенерированный EF Core (`PK_...`, `FK_...`, `IX_...`), и
именно в таком виде записаны в миграцию `InitialIdentity`; переименование в
snake_case выполнено только для колонок и таблиц, а для сессий и уникальных
индексов — ещё и для ограничений/индексов явно. `user_logins` пока не используется.

В `user_tokens` для `Anonymizer.Email.v1` поле `name` принимает `ConfirmEmail`
или `ResetPassword`. Поле `value` содержит время выдачи и отпечаток запроса,
привязанный к владельцу, назначению, версии учётных данных и адресу.
Первичный ключ ограничивает число записей одной на назначение и владельца.
Срок проверяется при выдаче и применении ссылки. Погашение удаляет запись,
просроченная запись заменяется при следующем запросе.

### `identity."__EFMigrationsHistory"`

Служебная таблица EF Core, создаваемая и сопровождаемая самим EF Core.
`AddIdentityModule` и `IdentityDbContextFactory` настраивают её имя и схему:
`npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "identity")`.
Она хранит идентификатор применённой миграции (`MigrationId`) и версию
продукта (`ProductVersion`); вручную миграции её не создают и не изменяют.
Тест `IdentityDatabaseTests.Migrate_CreatesIdentitySchemaAndSeedsRoles`
проверяет существование `identity."__EFMigrationsHistory"` после
`MigrateAsync`.

### Сводка ограничений

| Вид | Имя | Где | Определение |
|---|---|---|---|
| PK | `PK_users` | `identity.users` | `(id)` |
| PK | `PK_roles` | `identity.roles` | `(id)` |
| PK | `PK_sessions` | `identity.sessions` | `(id)` |
| PK | `PK_user_roles` | `identity.user_roles` | `(user_id, role_id)` |
| PK | `PK_user_claims` | `identity.user_claims` | `(id)` |
| PK | `PK_role_claims` | `identity.role_claims` | `(id)` |
| PK | `PK_user_logins` | `identity.user_logins` | `(login_provider, provider_key)` |
| PK | `PK_user_tokens` | `identity.user_tokens` | `(user_id, login_provider, name)` |
| UNIQUE | `ux_users_normalized_email` | `identity.users` | `(normalized_email)` |
| UNIQUE | `ux_users_normalized_user_name` | `identity.users` | `(normalized_user_name)` |
| UNIQUE | `ux_roles_normalized_name` | `identity.roles` | `(normalized_name)` |
| UNIQUE | `ux_sessions_token_hash` | `identity.sessions` | `(token_hash)` |
| INDEX | `IX_sessions_user_id` | `identity.sessions` | `(user_id)` |
| INDEX | `IX_user_roles_role_id` | `identity.user_roles` | `(role_id)` |
| INDEX | `IX_user_claims_user_id` | `identity.user_claims` | `(user_id)` |
| INDEX | `IX_role_claims_role_id` | `identity.role_claims` | `(role_id)` |
| INDEX | `IX_user_logins_user_id` | `identity.user_logins` | `(user_id)` |
| CHECK | `ck_sessions_expires_after_created` | `identity.sessions` | `expires_at_utc > created_at_utc` |
| CHECK | `ck_sessions_revoked_after_created` | `identity.sessions` | `revoked_at_utc IS NULL OR revoked_at_utc >= created_at_utc` |

Внешние ключи:

| Имя | Дочерняя таблица | Родительская таблица | Удаление |
|---|---|---|---|
| `fk_sessions_users_user_id` | `identity.sessions.user_id` | `identity.users.id` | `ON DELETE CASCADE` |
| `FK_user_roles_users_user_id` | `identity.user_roles.user_id` | `identity.users.id` | `ON DELETE CASCADE` |
| `FK_user_roles_roles_role_id` | `identity.user_roles.role_id` | `identity.roles.id` | `ON DELETE CASCADE` |
| `FK_user_claims_users_user_id` | `identity.user_claims.user_id` | `identity.users.id` | `ON DELETE CASCADE` |
| `FK_role_claims_roles_role_id` | `identity.role_claims.role_id` | `identity.roles.id` | `ON DELETE CASCADE` |
| `FK_user_logins_users_user_id` | `identity.user_logins.user_id` | `identity.users.id` | `ON DELETE CASCADE` |
| `FK_user_tokens_users_user_id` | `identity.user_tokens.user_id` | `identity.users.id` | `ON DELETE CASCADE` |

## Нормализованные поля и уникальность

- Email и username хранятся в двух видах: исходное значение после
  `EmailRules.Normalize`/`UsernameRules.Normalize` (удаление пробелов по
  краям, регистр сохраняется) и нормализованное значение, которое формирует
  `UserManager` при создании (верхний регистр). Вход ищет пользователя по
  `normalized_email`; `UserRepository` нормализует введённый email тем же
  `ILookupNormalizer`, что и `UserManager`, поэтому регистр и пробелы по
  краям не влияют на вход.
- Уникальность обеспечивается индексами по нормализованным значениям:
  `ux_users_normalized_email` и `ux_users_normalized_user_name`. Гонки
  `Register+Register`, `CreateUser+CreateUser`, `Register+CreateUser`
  разрешает PostgreSQL: один `INSERT` побеждает, второй получает нарушение
  уникальности, которое `UserRegistrationService` превращает в
  `RegistrationConflict` только для этих двух индексов.
- Роли: исходное `name` (`Admin`, `User`) и `normalized_name` (`ADMIN`,
  `USER`); уникальность — по `normalized_name`. При назначении роль ищется по
  `normalized_name`, но её исходное `name` обязано точно совпасть с
  каноническим именем запрошенной роли (`TryParseRoleName`), иначе
  возвращается отказ роли и транзакция откатывается. Один только
  `normalized_name` не считается подтверждением.
- Ширина `user_name`/`normalized_user_name` в БД — 320 символов, как в
  начальной миграции; сужение колонки до 50 не выполнялось, чтобы не терять
  данные. Фактическая длина username 3–50 обеспечивается `UsernameRules`,
  `UserCreationValidator` и `UserManager` (`AllowedUserNameCharacters`).
- Поля `first_name`, `last_name`, `patronymic` добавлены аддитивной
  миграцией; нормализация пробелов и проверка длины/символов выполняются
  `PersonNameRules`, `User.Create`, валидаторами и `UserProfileMapper`.

## `SecurityStamp` и `ConcurrencyStamp`

| Поле | Где хранится | Кто и когда использует | Что важно знать |
|---|---|---|---|
| `SecurityStamp` | `identity.users.security_stamp` (`text`, nullable); свойство `User.SecurityStamp` из `IdentityUser<Guid>` | `UserManager` формирует отметку, `User.ChangePassword` обновляет её; `UserRepository.FindByEmailAsync` читает снимок; `SessionIssuer` сравнивает снимок с актуальным значением в БД под `FOR SHARE` | при несовпадении, отсутствии активной строки или пустом значении `SessionIssuer` возвращает `CredentialsChanged` и не создаёт сессию. В `UserDto` и логи не попадает. `SessionValidator` отметку **не** проверяет |
| `ConcurrencyStamp` | `identity.users.concurrency_stamp` и `identity.roles.concurrency_stamp` (`text`, nullable); свойство из Identity | EF Core и ASP.NET Core Identity; в `UserConfiguration` и `RoleConfiguration` настроено `.IsConcurrencyToken()` | оптимистичная конкурентность: при сохранении отслеживаемой сущности EF включает исходное значение токена в условие `UPDATE`/`DELETE`; если строка изменена конкурентно, возникает конфликт конкурентности. В логике выпуска и проверки сессии напрямую не участвует. `Role.Create` задаёт новый `Guid`-строковый штамп, seed-роли — фиксированные значения |

`SecurityStamp` — не срок действия и не токен сессии. Это отметка версии
учётных данных: `SessionIssuer` получает снимок `User` до проверки пароля,
а затем под разделяемой блокировкой сверяет, что учётные данные не
изменились, пока пароль проверялся и готовилась вставка сессии. Поскольку
`SessionValidator` проверяет состояние сессии, активность владельца и ровно
одну известную роль (но не пароль и не `SecurityStamp`),
`ChangePasswordService` вместе с обновлением `SecurityStamp`
отзывает все активные сессии пользователя в той же транзакции (порядок — в
[AUTHENTICATION.md](AUTHENTICATION.md#конкурентная-выдача-и-смена-учётных-данных)).

При смене пароля `revocation_reason` получает строку `PasswordChanged`,
`revoked_by_user_id` — идентификатор владельца. Истёкшие и ранее отозванные
сессии остаются без изменений. Существующая схема поддерживает эту причину.

В той же транзакции создаётся одна запись в `identity.outbox_messages`
с типом `identity.password-changed.v1`. Время события совпадает со временем
отзыва сессий. Идентификатор записи совпадает с `id` в [содержимом события](ARCHITECTURE.md#событие-смены-пароля).
Событие ожидает первой попытки доставки. Схема таблиц не меняется.

## Жизненный цикл сессии

- Создание: `Session.Create` проверяет непустой `UserId`, формат хеша (64
  символа нижнего hex) и положительный срок; вычисляет
  `ExpiresAtUtc = createdAtUtc + lifetime`, `RevokedAtUtc = null`.
- Активность: `Session.IsActiveAt(now)` — `RevokedAtUtc is null && now < ExpiresAtUtc`.
  Срок абсолютный, 12 часов; продление активностью не предусмотрено.
- Истечение: при `now >= ExpiresAtUtc` сессия недействительна, но строка
  остаётся в таблице. Фоновой очистки истёкших и отозванных строк нет.
- Отзыв через `Session.Revoke(revokedAtUtc, actorId, reason)` сохраняет инициатора, основание и первый момент не раньше
  `CreatedAtUtc`; повторный вызов идемпотентен и не перезаписывает время;
  момент раньше создания отклоняется `OperationError` с кодом
  `identity.invalid_revocation_time`. На уровне БД те же инварианты заданы
  CHECK-ограничениями `ck_sessions_expires_after_created` и
  `ck_sessions_revoked_after_created`.
- Неактивный владелец: `SessionValidator` читает `users.is_active` в том же
  запросе; при `false` возвращает `invalid_session`, не меняя строку
  сессии.
- Роль. Запрос с `LEFT JOIN user_roles/roles` ограничен двумя строками
  для обнаружения неоднозначности. Допускается только владелец ровно с одной
  известной ролью `Admin`/`User` с точным именем. Отсутствие роли,
  несколько ролей, неизвестное или набранное в другом регистре имя дают
  единый `invalid_session`. `ValidatedSession` содержит `Role`; изменения ролей видны со следующей
  проверки без кеша.
- Удаление владельца: `fk_sessions_users_user_id` с `ON DELETE CASCADE`
  удаляет его сессии.
- `ResetPassword`, ограничение числа
  активных сессий и очистка не реализованы.

Подробности проверки и конкурентной выдачи — в
[AUTHENTICATION.md](AUTHENTICATION.md#серверные-сессии).

## Транзакционные гарантии

Транзакциями владеют инфраструктурные сценарии модуля, а не
`IIdentityUnitOfWork` и не Application. `IIdentityUnitOfWork.SaveChangesAsync`
только вызывает `IdentityDbContext.SaveChangesAsync` в уже открытой
транзакции (или без неё, если сценарий её не открывал); никаких
бизнес-методов, `BeginTransaction`, `Commit` или `Rollback` в порту нет.

| Сценарий | Транзакция и блокировки | Условие фиксации | Откат и очистка контекста |
|---|---|---|---|
| `Setup` | `InitialSetupService`: проверка секрета до транзакции, `LOCK TABLE identity.users IN EXCLUSIVE MODE`; условная вставка `identity.setup_completion`, `UserManager.CreateAsync`; поиск роли `Admin` по `normalized_name` с `FOR SHARE`; `AddToRoleAsync`; `SaveChangesAsync` | только после того, как `UserAccountCreator` вернул созданного пользователя (пользователь и роль записаны) | при выходе без commit транзакция освобождается с откатом; если запись уже началась (`ContinueSetupAsync`), `finally` при `!committed` вызывает `ChangeTracker.Clear()`. `SetupAlreadyInitialized` и доменный отказ профиля до записи контекст не меняют |
| `Register` | `UserRegistrationService.RegisterAsync`: явная EF-транзакция; `AnyAsync` по `identity.users`; при наличии пользователей — `UserAccountCreator` с `FOR SHARE` на целевой роли; табличной блокировки нет | после сохранения пользователя и роли, а при подключении одноразовых ссылок также запроса подтверждения и события в Outbox | при любом выходе без commit — откат; в `CreateAndCommitAsync` `finally` при `!committed` вызывает `ChangeTracker.Clear()`. `SetupRequired` возвращается до записи |
| `CreateUser` | до транзакции: `AuthorizationDecorator` (личность + `Users.Create`), валидация и handler (при `Role == Admin` — `Users.CreateAdmin`, бизнес-`Forbidden` без вызова порта); затем `UserRegistrationService.CreateAsAdministratorAsync`: явная EF-транзакция; `SELECT is_active ... FROM identity.users WHERE id = @id FOR UPDATE`; затем `SELECT r.name ... user_roles JOIN roles ... FOR SHARE OF ur, r`; при успехе — тот же `UserAccountCreator` с `FOR SHARE` на целевой роли | только после успешной проверки полномочий, записи пользователя и роли | как в `Register`; бизнес-`Forbidden` транзакционной проверки возвращается до начала записи и контекст не очищает; отказы конвейера и условный `Forbidden` handler-а происходят до вызова порта и БД не затрагивают |
| Управление сессиями | `SessionAccessGuard` в транзакции чтения или отзыва блокирует владельцев в порядке идентификаторов через `FOR UPDATE`, проверяет роли под `FOR SHARE` и текущую сессию. Вход ждёт завершения отзыва либо фиксируется до выборки. |
| `ChangePassword` | `FOR UPDATE` по владельцу, `FOR SHARE` по назначению и роли, чтение активных сессий после блокировки | Актуальные версия и сессия, сохранены пользователь, отзывы и событие в Outbox | Откат при выходе до фиксации, собственный контекст освобождается |
| `Login` (выпуск сессии) | `SessionIssuer.IssueAsync`: токен, хеш и `Session.Create` до транзакции; затем явная EF-транзакция; `SELECT security_stamp ... WHERE id = @id AND is_active FOR SHARE`; `AddAsync`; `SaveChangesAsync`; `CommitAsync` | только после успешного `CommitAsync`; `Issued` возвращается после commit | при отказе/отмене/сбое до commit транзакция откатывается; `finally` при `!committed` вызывает `DetachPreparedSession(session)` и отсоединяет только эту сессию (`EntityState.Detached`), `ChangeTracker.Clear()` не вызывается |
| `GetCurrentUser` | транзакции нет, только `AsNoTracking`-чтение | — | — |

Дополнительные гарантии и разбор отказов:

- **Проверка пароля вне транзакции.** `IPasswordVerifier.VerifyAsync`
  выполняется до входа в `SessionIssuer` и не обращается к БД. Блокировка
  строки пользователя не удерживается на время проверки пароля.
- **Блокировки снимаются завершением транзакции.** `FOR UPDATE`, `FOR SHARE`,
  `FOR SHARE OF ur, r` и `LOCK TABLE ... IN EXCLUSIVE MODE` действуют до
  commit или отката соответствующей транзакции.
- **`FOR SHARE` в `SessionIssuer`.** Разделяемая блокировка строки активного
  пользователя совместима с другими разделяемыми блокировками (параллельные
  входы одного пользователя) и несовместима с изменением/удалением этой
  строки. Она защищает окно между проверкой `SecurityStamp` и фиксацией
  вставки сессии. Блокировка берётся по `id`, поэтому разные пользователи не
  блокируют друг друга.
- **Смена пароля.** Обновление `password_hash`, `security_stamp` и
  `concurrency_stamp` происходит в одной транзакции с блокировкой строки
  пользователя на запись и отзывом всех его активных сессий. Тогда либо вход
  после ожидания увидит новый `security_stamp` и вернёт `CredentialsChanged`,
  либо уже зафиксированная им сессия будет отозвана транзакцией смены.
  Подробный разбор двух порядков — в
  [AUTHENTICATION.md](AUTHENTICATION.md#конкурентная-выдача-и-смена-учётных-данных).
- **Очистка `ChangeTracker`.** `UserRegistrationService` и
  `InitialSetupService` очищают контекст при `!committed` после начала
  записи, потому что откат БД не отменяет отслеживаемые изменения в памяти.
  `SessionIssuer` до выпуска токена отклоняет вызов при наличии несохранённых
  изменений. При сбое отсоединяется только подготовленная сессия. Повторное
  сохранение контекста не вставит её снова. При обрыве связи во время фиксации
  результат в базе может быть неизвестен.
- **Отказ `Forbidden`/`Unauthenticated`/`SetupRequired`.** `Forbidden` и
  `SetupRequired` возвращаются до записи и не требуют отката изменений;
  `Unauthenticated` в `CreateUserCommandHandler` возникает ещё до вызова
  порта и вообще не открывает транзакцию.
- **Конфликты уникальности.** `RegistrationConflict` возвращается только в
  двух случаях: (1) непустой набор кодов неуспешного `IdentityResult`
  целиком состоит из `DuplicateEmail` и/или `DuplicateUserName`; (2) в
  цепочке `DbUpdateException` базовое исключение — `PostgresException` с
  `SqlState = 23505` и `ConstraintName` `ux_users_normalized_email` или
  `ux_users_normalized_user_name`. Прочие отказы `IdentityResult` дают откат и
  `InvalidOperationException`, в тексте которой только коды Identity, без
  описаний и персональных данных. Прочие `DbUpdateException`, технические
  исключения, отмена и сбои commit не маскируются бизнес-исходом.
- **Поиск роли и её блокировка.** `UserAccountCreator` находит роль по
  `normalized_name` через `SELECT name ... FOR SHARE` и требует точного
  совпадения исходного имени с каноническим; `AddToRoleAsync` вызывается с
  каноническим именем. Роль нельзя переименовать или удалить до конца
  транзакции. Для `Admin` в `CreateUser` это дополняется `FOR UPDATE` на
  строке вызывающего и `FOR SHARE OF ur, r` на его назначениях и ролях.
- **Табличная блокировка `Setup`.** `LOCK TABLE identity.users IN EXCLUSIVE MODE`
  сериализует параллельные `Setup`: второй вызов ждёт завершения первого и
  после освобождения блокировки учитывает результат первой транзакции.
  `INSERT … SELECT TRUE WHERE NOT EXISTS … ON CONFLICT DO NOTHING`
  вставляет отметку только при отсутствии пользователей и предыдущей отметки.
  Откат снимает отметку вместе с остальными изменениями. Обычные
  `SELECT` (включая проверку `AnyAsync` в `Register`) эта блокировка не
  блокирует, поэтому `Register`, увидев пустую таблицу, возвращает
  `SetupRequired`; создать первую запись он не может. `INSERT`/`UPDATE`/`DELETE`
  таблицы конфликтуют с `EXCLUSIVE` и ждут завершения `Setup`.

## Миграции

| Миграция | Файл | Что делает | Обратимость |
|---|---|---|---|
| `20261221204203_InitialIdentity` (`_20261221204203_InitialIdentity`) | [20261221204203_InitialIdentity.cs](../Identity/Infrastructure/Persistence/Migrations/20261221204203_InitialIdentity.cs) | создаёт схему `identity`; таблицы `roles`, `users`, `role_claims`, `sessions`, `user_claims`, `user_logins`, `user_roles`, `user_tokens`; первичные и внешние ключи, CHECK-ограничения сессий, уникальные индексы и `IX_*`; засевает роли `Admin` и `User` | `Down` удаляет таблицы в порядке зависимостей |
| `20261223165421_AddUserProfileFields` (`_20261223165421_AddUserProfileFields`) | [20261223165421_AddUserProfileFields.cs](../Identity/Infrastructure/Persistence/Migrations/20261223165421_AddUserProfileFields.cs) | аддитивно добавляет в `identity.users` колонки `first_name` (`varchar(100) NOT NULL DEFAULT ''`), `last_name` (`varchar(100) NOT NULL DEFAULT ''`) и `patronymic` (`varchar(100) NULL`) | `Down` удаляет эти три колонки |
| `20261227210000_AddSetupCompletion` | [20261227210000_AddSetupCompletion.cs](../Identity/Infrastructure/Persistence/Migrations/20261227210000_AddSetupCompletion.cs) | создаёт `identity.setup_completion`, добавляет отметку при наличии хотя бы одного пользователя | `Down` удаляет таблицу вместе с отметкой |
| `20261228131821_AddOutboxMessages` | [Миграция](../Identity/Infrastructure/Persistence/Migrations/20261228131821_AddOutboxMessages.cs) | создаёт собственную исходящую очередь модуля | откат удаляет таблицу исходящих сообщений |
| `20261227220212_AddSessionManagement` | [Миграция](../Identity/Infrastructure/Persistence/Migrations/20261227220212_AddSessionManagement.cs) | добавляет пять необязательных полей сессии | откат удаляет поля и их данные |

- История миграций EF Core хранится в
  `identity."__EFMigrationsHistory"`. Применение выполняет
  `Database.MigrateAsync` (в интеграционных тестах — на отдельной базе на
  тест). `EnsureCreated` не используется.
- `AddUserProfileFields` не сужает существующие колонки и не придумывает
  значения ФИО для старых записей: у пользователя, созданного до неё,
  `first_name` и `last_name` становятся пустыми строками, `patronymic` —
  `NULL`. `UserProfileMapper` считает такой профиль непригодным
  (`UserProfileViolation.InvalidFirstName` и т. п.) и не отдаёт DTO с
  пустыми обязательными полями; вход и `GetCurrentUser` отвечают безопасным
  отказом. Это проверяет интеграционный тест
  `IdentityDatabaseTests.Migrate_ExistingUserBeforeProfileFields_FailsClosedWithoutInventedNames`.
- Дизайновый контекст для `dotnet-ef` создаёт
  [IdentityDbContextFactory.cs](../Identity/Infrastructure/Persistence/IdentityDbContextFactory.cs)
  с фиктивной строкой подключения, не содержащей реальных секретов; в
  runtime и DI фабрика не участвует.
- При обновлении остановите предыдущие экземпляры приложения до миграции.
  После отката схемы или восстановления старой копии проверьте состояние
  пользователей и не используйте ранее выданный секрет повторно.
