# Словарь терминов

> Термины проекта и их английские эквиваленты в идентификаторах кода.

| Русский | English | Значение |
|---|---|---|
| ПДн | PII / personal data | Персональные данные: имя, телефон, паспорт, адрес, ИНН и т. п. |
| Сущность | Entity | Реальный человек, организация или адрес, которому соответствует маркер. |
| Упоминание | Mention | Конкретное место в тексте, где встречается сущность. |
| Маркер | Marker | Обратимая метка вместо значения. |
| Canonical | Canonical | Нормализованное значение для сравнения. |
| Surface | Surface | То, как значение выглядит в тексте. |
| Детектор | Detector | Правило поиска одного типа данных. |
| NER | NER | Распознавание именованных сущностей моделью. |
| Ревью | Review | Ручная проверка находок: заменить, оставить, связать, исправить. |
| Профиль | Profile | Настройки поиска и порогов. |
| Выдача | Issuance | Присвоение маркеров выбранным находкам. |
| Каталог | Catalog | Справочник «маркер → оригинал». |
| Восстановление | Restoration | Обратная замена маркеров. |
| Остаток | Residue | Исходные данные, оставшиеся в файле вне основного текста. |
| Проекция | Projection | Представление документа единым текстом с картой обратно. |
| Чекпоинт | Checkpoint | Снимок состояния проекта. |
| OCR | OCR | Распознавание текста с изображения. |
| OPC / OOXML | OPC / OOXML | Формат Office: ZIP + XML. |
| Golden-корпус | Golden corpus | Набор документов с заранее известными находками. |
| ADR | ADR | Architecture Decision Record — запись о решении. |
| Модульный монолит | Modular monolith | Одно приложение с явными модулями без микросервисов. |
| Fail-closed | Fail-closed | При недоступности обязательной зависимости операция блокируется. |
| Human-in-the-loop | Human-in-the-loop | Автоматика предлагает, человек подтверждает. |
| Проверка остатков | Residue check | Повторная проверка файла после обезличивания. |
| CQRS-lite | CQRS-lite | Разделение команд и запросов внутри модуля без отдельных баз и eventual consistency на старте. |
| Конвейер выполнения | Pipeline | Единый типизированный `IPipeline<TRequest, TResponse>` — публичный вход сценария и общая точка подключения декораторов. |
| Адаптер обработчика | Handler adapter | Типизированный мост от `IPipeline` к `ICommandHandler`/`IQueryHandler`; `CommandHandlerAdapter`/`QueryHandlerAdapter` помещают бизнес-результат в успешную ветку внешнего `Result<TResult, PipelineError>`. |
| Декоратор валидации | Validation decorator | Общий `ValidationDecorator<TRequest, TResult>`: запускает все `IValidator<TRequest>`, агрегирует ошибки в `PipelineError.ValidationFailed` и вызывает следующий этап только при успехе. |
| Декоратор авторизации | Authorization decorator | Общий `AuthorizationDecorator<TRequest, TResult>`: снаружи валидации проверяет политику доступа и возвращает `PipelineError.Unauthenticated`/`Forbidden` до вызова валидаторов и handler-а. |
| Внешний результат валидации | Outer pipeline result | `Result<TResult, PipelineError>` для любой команды или запроса CQRS; ошибки `ValidationFailed`, `Unauthenticated`, `Forbidden` находятся в ветке `PipelineError`, а бизнес-результат — в успешной ветке. |
| Ошибка конвейера | Pipeline error | `PipelineError(ValidationFailed, Unauthenticated, Forbidden)` — типизированная ожидаемая ошибка внешнего результата CQRS. |
| Неаутентифицированный отказ конвейера | Unauthenticated | `PipelineError.Unauthenticated`: полный доверенный контекст не подтверждён; безопасная запись без данных. |
| Запрещённый отказ конвейера | Forbidden | `PipelineError.Forbidden`: личность подтверждена, но системного разрешения политики нет; безопасная запись без данных. |
| Атрибуты доступа | Authorization attributes | `AllowAnonymousAttribute`, `RequireAuthenticationAttribute`, `RequirePermissionAttribute` в `BuildingBlocks.Authorization`; ставятся на класс команды/запроса, не наследуются; отсутствие атрибута запрещает доступ. |
| Политика авторизации | Authorization policy | Неизменяемая `AuthorizationPolicy` (признак аутентификации и обязательные разрешения), построенная `AuthorizationPolicyResolver` по собственным атрибутам типа. |
| Проверка разрешений | Permission checker | `IPermissionChecker` (`IsAuthenticated`, `HasPermission`); в Identity — scoped `PermissionChecker` по полному контексту `ICurrentUser` и карте `RolePermissions`, без БД и кеша. |
| Системное разрешение | Permission (system) | Именованное право на системное действие, например `identity.users.create`; константы `IdentityPermissions`, карта ролей `RolePermissions`; сравнение точное ordinal. |
| Системная роль | System role | Фиксированная роль `Admin` или `User` (`UserRole`), не зависящая от проектов; назначается доверенными сценариями Identity, не берётся из параметров клиента. |
| Проектная роль | Project role | Будущая (план) базовая роль участника проекта: `Owner`, `Editor` или `Viewer`. В T-0006 не реализована. |
| Ресурс | Resource | Объект, над которым выполняется действие (пользователь, проект, документ, ревизия, задание); доступ к нему проверяет владелец ресурса. |
| ACL | Access control list | Общее название механизма прав на объект; будущие ACL Anonymizer — проектные роли, дополнительные проектные разрешения и индивидуальные разрешения документа. |
| Дополнительное проектное разрешение | Additional project permission | Будущее (план) точечное право участника проекта сверх базовой роли (`project_member_permissions`); аддитивно, не меняет роль, не переживает удаление членства. |
| Действующие разрешения | Effective permissions | Вычисляемое объединение источников прав пользователя на ресурс; для проекта — `RolePermissions ∪ AdditionalProjectPermissions`, для документа дополнительно индивидуальные разрешения; не хранится как готовая роль. |
| ClaimsPrincipal | ClaimsPrincipal | Стандартный класс .NET — набор личностей в `HttpContext.User`; читается только `CurrentUser` в Infrastructure. |
| ClaimsIdentity | ClaimsIdentity | Стандартная личность .NET; `CurrentUser` доверяет только основной аутентифицированной личности и требует ровно один claim каждого типа (`UserId`, `SessionId`, `Role`). |
| Текущий пользователь | CurrentUser / ICurrentUser | Прикладной порт с `UserId?`, `SessionId?`, `Role?`, `IsAuthenticated` и его scoped-адаптер над доверенными claims; в Worker контекст инициатора должен передаваться явно. |
| Восстановление и область | Restore / Restore__Scope | Прямое восстановление оригинала из маркированного файла. Действующее историческое значение по умолчанию — `company` (ADR-0000/0002); предложение `own_projects` не согласовано как замена; T-0006 поведение не менял. |
| Бизнес-результат | Business result | Тип, который возвращает бизнес-обработчик: конкретный union (`LoginResult`, `SetupResult`), DTO или `Result` с ошибкой модуля; без `ValidationFailed`. |
| Область декораторов | Decorate callback | Необязательная фабрика в регистрации Pipeline, задающая явный детерминированный порядок внешних декораторов. |
| Внутренний keyed-обработчик | Keyed handler | Бизнес-обработчик, зарегистрированный scoped под приватным ключом DI и доступный только фабрике конвейера, а не потребителям напрямую. |
| Контракт модуля | Module contract | Публичный проект `*.Contracts`, единственный способ синхронного обращения к модулю. |
| Хост | Host | Точка сборки и запуска: `Web.Api`, `Worker` или `Migrator`. |
| Мигратор | Migrator | Короткоживущая утилита применения миграций всех модулей. |
| Журнал аудита | Audit log | Append-only журнал действий пользователей и операций без содержимого файлов и ПДн. |
| Event Sourcing | Event Sourcing | Построение состояния из событий; в продукте не применяется. |
| Outbox | Transactional outbox | Атомарная запись интеграционного события вместе с бизнес-изменениями отправителя в его схеме БД и последующая доставка с повторами. |
| Inbox | Transactional inbox | Квитанция успешной обработки по составному ключу `(EventId, ConsumerId)` в транзакции принимающего модуля; предотвращает повторное применение зафиксированных изменений. |
| Идентификатор получателя | ConsumerId | Стабильное логическое имя обработчика в схеме получателя, часть ключа Inbox. |
| Доставка как минимум один раз | At-least-once | Событие может быть доставлено повторно после сбоя; идемпотентность бизнес-изменений обеспечивает Inbox. |
| Saga | Saga | Распределённая транзакция с компенсациями; в модульном монолите не применяется. |
| Конвертное шифрование | Envelope encryption | Мастер-ключ организации из KMS/Vault защищает отдельные ключи проектов. |
| Union-тип | Union type | Тип C# 15, значение которого принадлежит одному из объявленных вариантов. |
| Диапазон текста | TextRange | Полуоткрытый непустой интервал `[start, start + length)` в UTF-16 code units; `readonly record struct`, `default` невалиден. |
| Окно текста | SourceText | Неизменяемое окно над строкой с глобальным смещением и длиной; `GetText` по запросу копирует проверенную подстроку, `ValidateRange` проверяет без копирования. |
| Кандидат-находка | Finding | Предположение алгоритма о ПДн в диапазоне: только `Range` и `Category`, без исходного текста, статуса и уверенности; `readonly record struct`. |
| Категория сущности | EntityCategory | Закрытый набор из 23 категорий находок; исходные `Phone = 1`, `Email = 2`, `Inn = 3` сохранены. |
| Результат операции | Result<TValue, TError> | Общий `readonly union` из `Anonymizer.BuildingBlocks.Results`: успешное значение или ожидаемый отказ; читается исчерпывающим `switch` с явными типами обоих вариантов. |
| Ожидаемый отказ операции | OperationError | Общая запись `OperationError(string Code, string Message)` со стабильным строковым кодом и безопасным русским сообщением без текста, значений ПДн и исключений. |
| Код отказа Anonymization | AnonymizationErrorCodes | Статический класс строковых констант кодов ожидаемых отказов доменных операций: `InvalidRange = "anonymization.invalid_range"`, `RangeOutOfBounds`, `InvalidCategory`, `InvalidText`; доменные исключения не используются. |
| Порт детектора Anonymization | IEntityDetector | Публичный порт `DetectAsync(SourceText, CancellationToken)`: получает окно с глобальными координатами и возвращает доменные находки; реализации предоставляет потребитель или инфраструктура. |
| Оконный детектор | IWindowDetector | Внутренний контракт `Anonymization` для детектора с ограниченными `MaxLength`/`LeftContext`/`RightContext`; позволяет обрабатывать строки длиннее 250 000 единиц UTF-16 частями с перекрытием. Не публичный API. |
| Нормализатор находок | FindingNormalizer | Внутренний компонент `Anonymization`: проверяет диапазоны выдачи, убирает точные дубликаты, сортирует по началу, длине и категории и материализует `FindingDto`; хранит локальные ключи `UInt128`. |
| Результат ScanText | ScannedTextDto | Публичный безопасный DTO успешного `ScanText`: только `IReadOnlyList<FindingDto> Findings` с `Start`, `Length`, `Category`; исходный текст не содержит. |
| Регистрация Anonymization | AddAnonymizationModule | Расширение `IServiceCollection`, публикующее scoped `IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`; не регистрирует детекторы и `IPermissionChecker`. |
| Арена | Arena | Экспериментальный прототип пула участков памяти в стенде `Values/BenchmarkArena.cs`, не продуктовый тип. |
| Локальный UnitOfWork Identity | IIdentityUnitOfWork | Модульный порт сохранения изменений Identity через `SaveChangesAsync`; не является общим UnitOfWork между модулями. |
