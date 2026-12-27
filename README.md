<div align="center">

<h1>Анонимизатор</h1>

<p><strong>Обратимое обезличивание документов для работы с ИИ-ассистентами</strong></p>

<p>Проект в ранней разработке · Развёртывание на сервере компании · Интерфейс на русском языке</p>

<p>
  <a href="https://github.com/Summist/anonymizer"><img alt="GitHub: Summist/anonymizer" src="https://img.shields.io/badge/GitHub-Summist%2Fanonymizer-181717?style=for-the-badge&logo=github&logoColor=white" /></a>
  <img alt=".NET 11" src="https://img.shields.io/badge/.NET-11-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" />
  <img alt="C# 15" src="https://img.shields.io/badge/C%23-15-512BD4?style=for-the-badge" />
  <img alt="PostgreSQL" src="https://img.shields.io/badge/PostgreSQL-БД-4169E1?style=for-the-badge&logo=postgresql&logoColor=white" />
</p>

<p>
  <img alt="Только WebUI" src="https://img.shields.io/badge/WebUI-только%20браузер-6C63FF?style=for-the-badge&logo=googlechrome&logoColor=white" />
  <img alt="Русский язык" src="https://img.shields.io/badge/язык-русский-2EA44F?style=for-the-badge" />
  <img alt="Российский продукт" src="https://img.shields.io/badge/продукт-российский-1F5FA8?style=for-the-badge" />
  <img alt="Лицензия Apache 2.0" src="https://img.shields.io/badge/лицензия-Apache--2.0-blue?style=for-the-badge&logo=apache&logoColor=white" />
  <img alt="Статус: ранняя разработка" src="https://img.shields.io/badge/статус-ранняя%20разработка-orange?style=for-the-badge" />
</p>

<p>
  <a href="#статус-проекта">Статус</a> ·
  <a href="#возможности">Возможности</a> ·
  <a href="#архитектура">Архитектура</a> ·
  <a href="#производительность">Замеры</a> ·
  <a href="#быстрый-старт">Быстрый старт</a> ·
  <a href="#документация">Документация</a>
</p>

</div>

---

**Анонимизатор** разрабатывается для команд, которым нужно передать договор,
резюме или выписку внешнему ИИ-ассистенту без раскрытия персональных данных.
По замыслу пользователь проверит найденные фрагменты в браузере, заменит их
маркерами и после получения ответа восстановит исходные значения на сервере компании.

> [!IMPORTANT]
> Можно запустить тесты Identity и обработки текста и проверить доступность API и PostgreSQL.
> Реальных детекторов, загрузки документов, замены данных и веб-интерфейса ещё нет.
> Используйте для экспериментов только синтетические данные.

## Статус проекта

В ветке T-0011 реализован первый прикладной сценарий
[`ScanText`](src/Modules/Anonymization/README.md#сценарий-scantext), подключённый
к общему CQRS-конвейеру. Он требует подтверждённой личности
(`[RequireAuthentication]`), но не отдельного системного разрешения. Запрос
принимает одну строку длиной до 1 000 000 единиц UTF-16, проходит общую
авторизацию и валидацию, затем оконный или обычный путь детекторов. Точные
дубликаты удаляются, пересечения сохраняются; результат отсортирован по
началу, длине и категории. Наружу сценарий публикует только
`IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>` через
`AddAnonymizationModule`. В [тестах](src/tests/README.md) находки задают
управляемые тестовые детекторы; реальных детекторов и подключения к HTTP нет.

| Модуль | Что доступно в ветке T-0011 | Что предстоит |
|---|---|---|
| Anonymization | Диапазоны, окна, находки, `ScanText` в общем конвейере с `[RequireAuthentication]` и DI-регистрацией; оконный путь и защита от утечек покрыты сквозными тестами с двойниками | Реальные оконные детекторы, адаптеры форматов, хранение, HTTP/Worker, маркеры и восстановление |
| Identity | [Регистрация, вход, сессии и системные разрешения](src/Modules/Identity/Identity/README.md) | Подключение к HTTP и управление учётной записью |
| Projects | Запланирован | Проекты, документы, файлы и ревизии |
| Jobs | Запланирован | Очередь и выполнение заданий |
| Audit | Запланирован | Журнал действий |

[Состояние разработки и ограничения](docs/STATUS.md).

### Ближайшие шаги

1. Реализовать реальные детекторы телефонов, адресов электронной почты и ИНН и проверить их на синтетическом корпусе.
2. Реализовать реальные оконные детекторы и проверить их с оконным путём на пропуски и дубликаты на границах; сам путь, порог 250 000, стыки, суррогаты, отмена и fallback уже покрыты сквозными тестами с управляемыми двойниками.
3. Подключить модуль и его системную авторизацию к будущей HTTP/Worker-композиции; сейчас `Web.Api` содержит только health, PostgreSQL и OpenAPI.

Первая продуктовая цель — [обезличивание и восстановление TXT и Markdown](docs/ROADMAP.md#этап-1--сквозной-цикл-на-txtmd).

## Возможности

После реализации полного цикла пользователю будут доступны следующие возможности.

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

Планируемый путь документа от загрузки до восстановления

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

Пользователь сам передаст обезличенный файл ассистенту и загрузит ответ
в веб-интерфейс. Исходный документ и соответствия маркеров останутся
на инфраструктуре компании.

## Стек

В таблице приведён целевой стек. Состав текущего решения показан ниже.

| Слой | Технологии |
|---|---|
| **WebUI** | React 19, TypeScript в строгом режиме, Vite |
| **Бэкенд** | .NET 11, C# 15, ASP.NET Core API, Worker |
| **Хранение** | PostgreSQL, MinIO (S3-совместимое объектное хранилище) |
| **Безопасность** | ClamAV, корпоративные AV-адаптеры и KMS/Vault — по плану |
| **Документы** | TXT/MD, DOCX, XLSX, CSV; PDF и OCR — позже |

## Архитектура

Проект строится как модульный монолит. В [решении](src/Anonymizer.slnx)
сейчас 11 проектов. Стрелки показывают ссылки между проектами.

```mermaid
flowchart LR
    ModuleTests["Anonymization.Tests"] --> Anon["Anonymization"]
    Bench["Benchmarks"] --> Anon
    Anon --> Blocks["BuildingBlocks"]
    Integration["Integration.Tests"] --> Api["Web.Api"]
    Integration --> Infra["Infrastructure"]
    IdentityTests["Identity.Tests"] --> Identity
    IdentityBench["Identity.Benchmarks"] --> Identity
    BlockTests["BuildingBlocks.Tests"] --> Blocks
    Integration --> Identity
    Identity --> Blocks
    Api --> Infra
```

[Web.Api](src/Hosts/Anonymizer.Web.Api/README.md) использует
[общую инфраструктуру](src/Infrastructure/README.md) для подключения к PostgreSQL.
Сценарий `ScanText` работает внутри библиотеки и пока не доступен через HTTP;
хост не подключает `AddAnonymizationModule`.
[BuildingBlocks](src/BuildingBlocks/README.md) предоставляет контракты команд
и запросов, общие результаты и конвейер авторизации и валидации. Через него
проходят пять операций Identity и `ScanText`; для `ScanText` потребитель
отдельно регистрирует детекторы и `IPermissionChecker`. Подробности —
[ADR-0006](docs/decisions/ADR-0006-anonymization-application-pipeline.md) и
[документация Anonymization](src/Modules/Anonymization/Anonymization/docs/ARCHITECTURE.md).

Подробнее о [границах модулей](docs/ARCHITECTURE.md) и [расположении кода](docs/CODE-MAP.md).

## Производительность

Перед оптимизацией сравниваем варианты на одинаковых синтетических данных.
Измеряем время, объём выделений и память, которую удерживает результат.
В стенде есть микробенчмарки доменных значений, коллекций, текста и JSON, а
также синтетические замеры `ScanText`, кандидатов нормализации и очереди.
Стенд запускается отдельно от тестов. Он уже адаптирован к контракту T-0011:
`ScanTextPipelineBenchmarks` переработан, `ScanTextBenchmarkInputs` задаёт шесть
независимых сценариев, а все девять профилей `ScanBatchWorker` покрыты
correctness-тестами. Долгие BenchmarkDotNet-замеры не запускались, новых
чисел производительности T-0011 нет; матрица и методика — в
[README стенда](src/benchmarks/Anonymizer.Anonymization.Benchmarks/README.md). Числа T-0010 в
[отчёте](src/benchmarks/Anonymizer.Anonymization.Benchmarks/docs/T-0010-domain-performance.md)
относятся к указанным там ревизиям и не являются RPS продукта или метриками
T-0011.

```bash
dotnet run --project src/benchmarks/Anonymizer.Anonymization.Benchmarks -c Release -- --list flat
```

[Команды, результаты и ограничения замеров](src/benchmarks/Anonymizer.Anonymization.Benchmarks/README.md).

## Быстрый старт

Выполняйте команды из корня репозитория. Базовая версия .NET SDK в
[global.json](global.json) — `11.0.101`. Для сборки и тестов модуля Docker
не требуется. Для скриптов нужен PowerShell, для интеграционных тестов —
доступный Docker. Testcontainers сам поднимает PostgreSQL 18.


```bash
# Сборка решения
dotnet restore src/Anonymizer.slnx
dotnet build src/Anonymizer.slnx -c Debug --no-restore --nologo -v:m

# Тесты Anonymization (без Docker)
dotnet test src/tests/Anonymizer.Anonymization.Tests --no-build -v:q

# Тесты Identity и общих компонентов (без Docker)
dotnet test src/tests/Anonymizer.Identity.Tests --no-build -v:q
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests --no-build -v:q

# Быстрая локальная проверка без Docker
pwsh ./scripts/check.ps1 -Quick

# Полная проверка с интеграционными тестами (нужен Docker Desktop)
pwsh ./scripts/check.ps1 -Full
```

### Запуск Web.Api

**До запуска** задайте `ConnectionStrings:Postgres` через пользовательские секреты
.NET или переменную окружения `ConnectionStrings__Postgres`. Без этой настройки
хост не запустится. [Примеры настройки](src/Hosts/Anonymizer.Web.Api/README.md#запуск).

```bash
dotnet run --project src/Hosts/Anonymizer.Web.Api
```

Профиль разработки по умолчанию слушает `http://localhost:5080`.

| Запрос | Что проверяет |
|---|---|
| `GET /health/live` | Процесс запущен. Обращения к базе нет. |
| `GET /health/ready` | PostgreSQL отвечает на `SELECT 1`. При недоступной базе хост возвращает 503. |
| `GET /openapi/v1.json` | Спецификация API в окружении `Development`. |

## Документация

| Раздел | Документы |
|---|---|
| **О продукте** | [Видение](docs/VISION.md) · [Роадмап](docs/ROADMAP.md) · [Статус](docs/STATUS.md) |
| **Разработка** | [Архитектура](docs/ARCHITECTURE.md) · [Конвенции](docs/CONVENTIONS.md) · [Тестирование](docs/TESTING.md) · [Карта кода](docs/CODE-MAP.md) · [Словарь терминов](docs/GLOSSARY.md) |
| **Эксплуатация** | [DevOps](docs/DEVOPS.md) · [Наблюдаемость](docs/OBSERVABILITY.md) · [Runbook'и](docs/RUNBOOKS.md) · [Безопасность](SECURITY.md) |
| **Решения** | [ADR-0000 — исходные архитектурные решения](docs/decisions/ADR-0000-current-solution.md) · [ADR-0003 — домен Anonymization](docs/decisions/ADR-0003-anonymization-domain.md) · [ADR-0006 — ScanText в общем конвейере](docs/decisions/ADR-0006-anonymization-application-pipeline.md) · [Все документы](docs/README.md) |

## Участие

Перед pull request прочитай [CONTRIBUTING.md](CONTRIBUTING.md) и [AGENTS.md](AGENTS.md). Документация, интерфейс и коммиты ведутся на русском, идентификаторы кода — на английском. Разработкой руководит мейнтейнер: план и тесты согласуются до реализации, merge выполняет человек.

## Безопасность

Не сообщай об уязвимостях в публичных issues и не прикладывай реальные персональные данные. Порядок приватного сообщения описан в [SECURITY.md](SECURITY.md).

## Лицензия

Проект распространяется по лицензии [Apache-2.0](LICENSE). Уведомления о сторонних компонентах — в [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

<div align="center">

<sub>Apache-2.0 · Русский язык · Только WebUI</sub>

</div>
