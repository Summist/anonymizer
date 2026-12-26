<div align="center">

<h1>Анонимизатор</h1>

<p><strong>Находит персональные данные в документах.<br/>Заменяет их обратимыми маркерами. Восстанавливает оригиналы.</strong></p>

<p>Российский self-hosted WebUI для безопасной работы с документами во внешних ИИ-ассистентах.</p>

<p>
  <a href="https://github.com/Summist/anonymizer"><img alt="GitHub: Summist/anonymizer" src="https://img.shields.io/badge/GitHub-Summist%2Fanonymizer-181717?style=for-the-badge&logo=github&logoColor=white" /></a>
  <img alt=".NET 11" src="https://img.shields.io/badge/.NET-11-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" />
  <img alt="React 19" src="https://img.shields.io/badge/React-19-61DAFB?style=for-the-badge&logo=react&logoColor=black" />
  <img alt="TypeScript strict" src="https://img.shields.io/badge/TypeScript-strict-3178C6?style=for-the-badge&logo=typescript&logoColor=white" />
  <img alt="PostgreSQL" src="https://img.shields.io/badge/PostgreSQL-БД-4169E1?style=for-the-badge&logo=postgresql&logoColor=white" />
  <img alt="MinIO S3" src="https://img.shields.io/badge/MinIO-S3-C72C48?style=for-the-badge" />
  <img alt="ClamAV" src="https://img.shields.io/badge/ClamAV-антивирус-00AEEF?style=for-the-badge" />
</p>

<p>
  <img alt="Только WebUI" src="https://img.shields.io/badge/WebUI-только%20браузер-6C63FF?style=for-the-badge&logo=googlechrome&logoColor=white" />
  <img alt="Русский язык" src="https://img.shields.io/badge/язык-русский-2EA44F?style=for-the-badge" />
  <img alt="Российский продукт" src="https://img.shields.io/badge/продукт-российский-1F5FA8?style=for-the-badge" />
  <img alt="Лицензия Apache 2.0" src="https://img.shields.io/badge/лицензия-Apache--2.0-blue?style=for-the-badge&logo=apache&logoColor=white" />
  <img alt="Статус: ранняя разработка" src="https://img.shields.io/badge/статус-ранняя%20разработка-orange?style=for-the-badge" />
</p>

<p>
  <a href="#возможности">Возможности</a> ·
  <a href="#как-это-работает">Как это работает</a> ·
  <a href="#стек">Стек</a> ·
  <a href="#быстрый-старт">Быстрый старт</a> ·
  <a href="#документация">Документация</a>
</p>

</div>

---

**Анонимизатор** — русскоязычный self-hosted инструмент для команд, которым нужно отправлять договоры, резюме, выписки, счета и внутренние документы внешним ИИ-ассистентам, не раскрывая персональные данные. Исходные файлы обрабатываются на сервере компании и не покидают контролируемый контур в открытом виде.

Единственный пользовательский интерфейс — **WebUI в браузере**. Загрузка, ревью находок, экспорт и восстановление оригиналов выполняются в одном веб-интерфейсе; отдельный десктоп-клиент не планируется.

> [!IMPORTANT]
> Сейчас ранний этап разработки. В репозитории уже есть доменное ядро `Anonymization` (`TextRange`, `SourceText`, `Finding`, `EntityCategory`, строковые коды отказов и общие `Result`/`OperationError`), контракты CQRS и два общих типа результатов в `BuildingBlocks`, общая инфраструктура PostgreSQL, минимальный `Web.Api` с health-check, тесты и стенд замеров. В ветке T-0009 добавлен первый срез `Application` — сценарий `ScanText` с портом `IEntityDetector`. Адаптеров форматов, NER, ревью, маркеров, экспорта, восстановления, `Worker`, `Migrator`, WebUI и деплоя ещё нет. Подробности — в разделе [«Статус проекта»](#статус-проекта).

## Возможности

Ниже — целевые возможности продукта; реализованное состояние описано в разделе
[«Статус проекта»](#статус-проекта).

| Возможность | Что даёт |
|---|---|
| **Self-hosted обработка** | Документы, ключи и результаты остаются на инфраструктуре компании. |
| **Человек в цикле** | Автоматика предлагает находки, окончательное решение принимает сотрудник. |
| **Обратимые маркеры** | Одна сущность получает один стабильный маркер во всём проекте; оригиналы восстанавливаются после ответа ИИ. |
| **Сохранение формата** | DOCX остаётся DOCX, XLSX — XLSX: структура и оформление документа не теряются. |
| **Проверка остатков** | После экспорта файл проверяется повторно; при найденных остатках возвращается в ревью. |
| **Понятные решения** | У каждой находки есть категория, диапазон, уверенность и причина. |
| **Безопасные умолчания** | Нет скрытых сетевых вызовов и телеметрии; обязательный антивирус работает по принципу fail-closed. |

## Как это работает

Целевой сквозной поток; в текущем `main` он ещё не реализован целиком:

```mermaid
flowchart LR
    U1["Загрузка документа"] --> A1["Антивирус и анализ"]
    A1 --> U2["Ревью находок"]
    U2 --> A2["Маркеры и экспорт"]
    A2 --> A3["Проверка остатков"]
    A3 -->|Остатки найдены| U2
    A3 -->|Чисто| U3["Отправка во внешний ИИ"]
    U3 --> X1["Внешний ИИ"]
    X1 --> U4["Импорт ответа"]
    U4 --> A4["Восстановление оригиналов"]
```

Оригиналы не отправляются во внешний ИИ: пользователь получает обезличенный файл с маркерами, сам передаёт его ассистенту и импортирует ответ обратно в WebUI. После восстановления сохраняются новая ревизия проекта и аудит.

## Стек

Целевой стек:

| Слой | Технологии |
|---|---|
| **WebUI** | React 19, TypeScript в строгом режиме, Vite |
| **Бэкенд** | .NET 11, C# 15, ASP.NET Core API, Worker |
| **Хранение** | PostgreSQL, MinIO (S3-совместимое объектное хранилище) |
| **Безопасность** | ClamAV, корпоративные AV-адаптеры и KMS/Vault — по плану |
| **Документы** | TXT/MD, DOCX, XLSX, CSV; PDF и OCR — позже |

Архитектура — модульный монолит по бизнес-модулям. В целевом составе:
модули `Identity`, `Projects`, `Anonymization`, `Jobs`, `Audit`; общие
проекты `BuildingBlocks` и `Infrastructure`; хосты `Web.Api`, `Worker` и
`Migrator`. Сейчас в решении есть `BuildingBlocks` (контракты CQRS,
`Result<TValue, TError>` и `OperationError`), `Infrastructure` (регистрация
`NpgsqlDataSource`), минимальный `Web.Api` и `Anonymization` с доменным ядром
на общих результатах; в ветке T-0009 добавлен первый срез `Application` —
`ScanText`. Остальные модули и хосты ещё не созданы.
Каждый модуль публикует только контракты, владеет своей схемой PostgreSQL и
имеет собственный README. CQRS-lite использует собственные абстракции, а
фоновые задания и прогресс будут храниться в PostgreSQL. Подробности — в
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

**Модули:** `Identity` · `Projects` · `Anonymization` · `Jobs` · `Audit`.
Сейчас код есть у `Anonymization`: доменное ядро на общих
`Result`/`OperationError` и первый срез `Application` — `ScanText`;
`BuildingBlocks` и `Infrastructure` — общие библиотеки, а не бизнес-модули.
README есть у `Anonymization`,
`BuildingBlocks`, `Infrastructure`, `Web.Api`, тестов и стенда замеров.

<!--
  Демонстрация: после первого сквозного сценария добавить сюда GIF интерфейса,
  видео-демонстрацию и скриншоты ревью, экспорта и восстановления.
-->

## Статус проекта

Проект в ранней разработке. В ветке T-0009:

- решение `.NET 11` / C# 15 из семи проектов: `BuildingBlocks`,
  `Infrastructure`, `Web.Api`, `Anonymization`, два тестовых проекта и
  `Benchmarks`;
- `Anonymizer.BuildingBlocks` — контракты CQRS (`ICommand`,
  `ICommandHandler`, `IQuery`, `IQueryHandler`), общий
  `Result<TValue, TError>` и `OperationError`; из T-0006 перенесены только эти
  два типа результатов, конвейера и общего UnitOfWork пока нет;
- `Anonymizer.Anonymization` — доменное ядро текста и находок (`TextRange`,
  `SourceText`, `Finding`, `EntityCategory`, `AnonymizationErrorCodes` и
  `Result<TValue, OperationError>` вместо доменных исключений) и срез
  `Application`: `ScanTextQuery` с портом `IEntityDetector`, `ScanTextResult`
  и валидацией входа через FluentValidation. В ветке 145 тестов: 105 доменных
  и 40 прикладных. Слоёв `Infrastructure` и `Presentation`, адаптеров форматов,
  NER, ревью, маркеров, экспорта и восстановления пока нет;
- `Anonymizer.Infrastructure` — общая инфраструктура с регистрацией
  `NpgsqlDataSource` для PostgreSQL; модульных `DbContext`, миграций и
  транзакций ещё нет;
- `Anonymizer.Web.Api` — минимальный HTTP-хост с `/health/live`,
  `/health/ready`, OpenAPI в Development и 12 интеграционными тестами на
  PostgreSQL 18 через Testcontainers;
- `Anonymizer.Benchmarks` — отдельный стенд замеров доменных значений,
  памяти, `ArrayPool`/арены и JSON; в продукт не входит. Замеры 2026-12-26
  показали упаковку структур при возврате через `Result` (около 32 Б на
  `TextRange` и 72 Б на `Finding`), поэтому старые выводы до union сохранены
  только как история.

Ещё не созданы `Identity`, `Projects`, `Jobs`, `Audit`, `Worker`, `Migrator`,
WebUI (`frontend/`), `deploy/`, адаптеры форматов, NER, `Anonymization.Contracts`,
остальные сценарии Application и сквозной пользовательский сценарий. План
развития — в
[docs/ROADMAP.md](docs/ROADMAP.md).

## Быстрый старт

> [!NOTE]
> Команды ниже соответствуют текущему составу репозитория. Для `dotnet`
> нужен .NET 11 SDK `11.0.101`; `check.ps1 -Quick` не требует Docker, а
> интеграционные тесты и `-Full` требуют запущенный Docker Desktop. WebUI и
> `deploy/` ещё не созданы.

```bash
# Сборка решения
dotnet restore src/Anonymizer.slnx
dotnet build src/Anonymizer.slnx -c Debug --no-restore --nologo -v:m

# Тесты Anonymization (без Docker)
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build -v:q

# Быстрая локальная проверка без Docker
pwsh ./scripts/check.ps1 -Quick

# Полная проверка с интеграционными тестами (нужен Docker Desktop)
pwsh ./scripts/check.ps1 -Full
```

Минимальный `Web.Api` можно запустить командой:

```bash
dotnet run --project src/Hosts/Anonymizer.Web.Api
```

Для `/health/ready` нужен доступный PostgreSQL и строка подключения
`ConnectionStrings:Postgres`; настройка user-secrets или переменной окружения
описана в [README хоста](src/Hosts/Anonymizer.Web.Api/README.md). Бизнес-эндпоинтов,
WebUI и `deploy/docker-compose.yml` пока нет.

## Документация

| Раздел | Документы |
|---|---|
| **О продукте** | [Видение](docs/VISION.md) · [Роадмап](docs/ROADMAP.md) · [Статус](docs/STATUS.md) |
| **Разработка** | [Архитектура](docs/ARCHITECTURE.md) · [Конвенции](docs/CONVENTIONS.md) · [Тестирование](docs/TESTING.md) · [Карта кода](docs/CODE-MAP.md) · [Словарь терминов](docs/GLOSSARY.md) |
| **Эксплуатация** | [DevOps](docs/DEVOPS.md) · [Наблюдаемость](docs/OBSERVABILITY.md) · [Runbook'и](docs/RUNBOOKS.md) · [Безопасность](SECURITY.md) |
| **Решения** | [ADR-0000 — исходные архитектурные решения](docs/decisions/ADR-0000-current-solution.md) · [ADR-0003 — домен Anonymization](docs/decisions/ADR-0003-anonymization-domain.md) · [Все документы](docs/README.md) |

## Участие

Перед pull request прочитай [CONTRIBUTING.md](CONTRIBUTING.md) и [AGENTS.md](AGENTS.md). Документация, интерфейс и коммиты ведутся на русском, идентификаторы кода — на английском. Разработкой руководит мейнтейнер: план и тесты согласуются до реализации, merge выполняет человек.

## Безопасность

Не сообщай об уязвимостях в публичных issues и не прикладывай реальные персональные данные. Порядок приватного сообщения описан в [SECURITY.md](SECURITY.md).

## Лицензия

Проект распространяется по лицензии [Apache-2.0](LICENSE). Уведомления о сторонних компонентах — в [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

<div align="center">

<sub>Apache-2.0 · Русский язык · Только WebUI</sub>

</div>
