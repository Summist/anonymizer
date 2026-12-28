# Документация

Это карта проекта. Канонический язык — русский.

## С чего начать

| Документ | Назначение |
|---|---|
| [VISION.md](VISION.md) | Зачем существует продукт, для кого он и чем не является |
| [ROADMAP.md](ROADMAP.md) | Этапы, вехи и границы |
| [STATUS.md](STATUS.md) | Текущее состояние, следующие шаги, блокеры |
| [ARCHITECTURE.md](ARCHITECTURE.md) | Модули, правила зависимостей, поток данных |
| [AUTHORIZATION.md](AUTHORIZATION.md) | Авторизация: реализованная системная часть, системные роли и permissions, будущая ресурсная модель, диаграммы, `Restore__Scope` |
| [CONVENTIONS.md](CONVENTIONS.md) | Стиль кода, языковая политика, правила ревью |
| [TESTING.md](TESTING.md) | Уровни тестов, инструменты и команды |
| [CODE-MAP.md](CODE-MAP.md) | Текущая и целевая структура кода, точки входа для чтения |
| [GLOSSARY.md](GLOSSARY.md) | Термины проекта и их английские эквиваленты |
| [DEVOPS.md](DEVOPS.md) | Деплой, конфигурация, бэкап, обновление, диагностика |
| [OBSERVABILITY.md](OBSERVABILITY.md) | Метрики, логи, трейсы, дашборды и алерты |
| [RUNBOOKS.md](RUNBOOKS.md) | Процедуры инцидентов |
| [ADR-0000](decisions/ADR-0000-current-solution.md) | Базовый снимок крупных организационных и архитектурных решений |
| [ADR-0001](decisions/ADR-0001-postgres-infrastructure.md) | Исторический: инфраструктурный проект PostgreSQL и транзакционные примитивы; сохраняет выбор Testcontainers и PostgreSQL 18 |
| [ADR-0002](decisions/ADR-0002-identity-local-auth.md) | Локальная аутентификация и серверные сессии Identity |
| [ADR-0003](decisions/ADR-0003-anonymization-domain.md) | Доменные типы Anonymization, общие результаты и замеры выделений памяти |
| [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md) | Единый `IPipeline`, типизированные адаптеры и декораторы CQRS |
| [ADR-0005](decisions/ADR-0005-authorization-and-permissions.md) | Системная авторизация, `Result<TResult, PipelineError>`, permissions и будущая ресурсная модель |
| [ADR-0006](decisions/ADR-0006-anonymization-application-pipeline.md) | Перевод `ScanText` Anonymization на общий CQRS-конвейер: `[RequireAuthentication]`, удаление локальных типов, DI и ответственность потребителя |
| [ADR-0007](decisions/ADR-0007-transactional-messaging.md) | Транзакционная межмодульная доставка: Outbox и Inbox, владение таблицами, повторная обработка и границы гарантий |

Документация реализованных модулей: [Identity](../src/Modules/Identity/README.md)
с [подробными документами](../src/Modules/Identity/docs/ARCHITECTURE.md)
и [Anonymization](../src/Modules/Anonymization/README.md) с
[архитектурой](../src/Modules/Anonymization/Anonymization/docs/ARCHITECTURE.md),
[сценариями](../src/Modules/Anonymization/Anonymization/docs/USE-CASES.md),
[авторизацией](../src/Modules/Anonymization/Anonymization/docs/AUTHORIZATION.md),
[моделью данных](../src/Modules/Anonymization/Anonymization/docs/DATA-MODEL.md),
[картой классов](../src/Modules/Anonymization/Anonymization/docs/CLASS-MAP.md) и
[тестированием](../src/Modules/Anonymization/Anonymization/docs/TESTING.md).

## Источник истины

`docs/` — поддерживаемая документация проекта. Архитектура, конвенции,
тестирование и решения записываются здесь. Если деталь ещё не описана, она
добавляется документом или ADR, а не хранится вне репозитория.

Крупные архитектурные и организационные решения собраны в ADR-0000; уточнения
по CQRS-конвейеру и результатам — в ADR-0004.
Системная авторизация и permissions закреплены в
[ADR-0005](decisions/ADR-0005-authorization-and-permissions.md), общая
модель и будущая ресурсная модель — в
[AUTHORIZATION.md](AUTHORIZATION.md); ресурсная модель пока является планом,
а не реализованным поведением.
Применение общего конвейера к `Anonymization.ScanText`, его системная
политика и ответственность потребителя зарегистрировать детекторы и
`IPermissionChecker` закреплены в
[ADR-0006](decisions/ADR-0006-anonymization-application-pipeline.md).
Транзакционная доставка межмодульных событий описана в
[ADR-0007](decisions/ADR-0007-transactional-messaging.md) и
[README Infrastructure](../src/Infrastructure/README.md).
Повседневные правила стиля, документации и ревью ведутся в
[CONVENTIONS.md](CONVENTIONS.md), текущее состояние — в
[STATUS.md](STATUS.md). Прежние черновые ADR удалены до первого коммита.
Если появится новое значимое изменение, его ADR получит следующий свободный
номер; мелкие уточнения правил нового ADR не требуют.

## Что намеренно отсутствует

- Каталога `specs/` пока нет. Спецификация создаётся для задачи больше
  одного вечера или пересекающей границы модулей.
- Файлов задач нет. Задачи ведёт GitHub Issues.
- Журнала нет. Его заменяют `STATUS.md`, `CHANGELOG.md` и история pull
  request.
- Каталога `state/` нет. `STATUS.md` — единственный файл текущего
  состояния.
- Файла памяти проекта нет. Достаточно `AGENTS.md` и этого каталога.
- Отдельного русского слоя `docs/ru/` нет: вся документация уже на русском.
- README модулей создаются вместе с кодом соответствующего модуля, а не
  заранее; сейчас README и подробные документы в `docs/` есть у `Identity`
  и `Anonymization`. README также есть у общих проектов `BuildingBlocks` и
  `Infrastructure`, хоста `Web.Api`, тестов и стенда замеров.
