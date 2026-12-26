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
  <img alt="Статус: ранний каркас" src="https://img.shields.io/badge/статус-ранний%20каркас-orange?style=for-the-badge" />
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
> В ветке T-0006 уже есть `Anonymizer.BuildingBlocks` с единым `IPipeline`,
> адаптерами и декоратором валидации, модуль `Identity` (Domain/Application/
> Infrastructure, первичная настройка в PostgreSQL), `Anonymizer.Infrastructure`,
> `Web.Api` с health-check и три тестовых проекта. WebUI, остальные модули,
> production-адаптеры входа и подключение Identity к HTTP ещё не реализованы.
> Актуальное состояние — в [docs/STATUS.md](docs/STATUS.md).

## Возможности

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

| Слой | Технологии |
|---|---|
| **WebUI** | React 19, TypeScript в строгом режиме, Vite |
| **Бэкенд** | .NET 11, C# 15, ASP.NET Core API, Worker |
| **Хранение** | PostgreSQL, MinIO (S3-совместимое объектное хранилище) |
| **Безопасность** | ClamAV, корпоративные AV-адаптеры и KMS/Vault — по плану |
| **Документы** | TXT/MD, DOCX, XLSX, CSV; PDF и OCR — позже |

Архитектура — модульный монолит по бизнес-модулям. `Web.Api` и `Worker` — тонкие хосты, `Migrator` применяет миграции; логика и данные разделены между `Identity`, `Projects`, `Anonymization`, `Jobs` и `Audit`. Каждый модуль публикует только контракты, владеет своей схемой PostgreSQL и имеет собственный README. CQRS-lite использует собственные абстракции, а фоновые задания и прогресс хранятся в PostgreSQL. Подробности — в [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

**Модули:** `Identity` · `Projects` · `Anonymization` · `Jobs` · `Audit` · `BuildingBlocks`. В этой ветке уже есть [README BuildingBlocks](src/BuildingBlocks/README.md) и [README Identity](src/Modules/Identity/Identity/README.md); README остальных модулей появятся вместе с их кодом.

<!--
  Демонстрация: после первого сквозного сценария добавить сюда GIF интерфейса,
  видео-демонстрацию и скриншоты ревью, экспорта и восстановления.
-->

## Статус проекта

Проект развивается поэтапно. В текущей ветке реализованы общие примитивы
`BuildingBlocks` (CQRS, единый `IPipeline`, адаптеры, `ValidationDecorator`,
результаты, DI), домен/Application/Infrastructure модуля `Identity` с общими
правилами профиля и атомарным первичным setup в PostgreSQL, а также быстрые
и интеграционные тесты. Остальные модули, WebUI, production-адаптеры Login/
GetCurrentUser, HTTP-эндпоинты Identity и деплой появятся на следующих этапах.
Подробности — в [docs/STATUS.md](docs/STATUS.md) и
[docs/ROADMAP.md](docs/ROADMAP.md).

## Быстрый старт

> [!WARNING]
> Для сборки и тестов нужен .NET SDK 11.0.101. Интеграционные тесты требуют
> Docker Desktop с образом `postgres:18` (Testcontainers); быстрые тесты
> `BuildingBlocks.Tests` и `Identity.Tests` запускаются без Docker. `frontend/`
> и `deploy/docker-compose.yml` в этой ветке ещё не созданы.

```bash
# Сборка и все тесты backend (интеграционным нужен Docker Desktop)
dotnet restore src/Anonymizer.slnx
dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m
dotnet test src/Anonymizer.slnx --no-build -v:q

# Быстрые тесты без Docker
dotnet test src/tests/Anonymizer.BuildingBlocks.Tests/Anonymizer.BuildingBlocks.Tests.csproj --nologo -v:q
dotnet test src/tests/Anonymizer.Identity.Tests/Anonymizer.Identity.Tests.csproj --nologo -v:q

# Локальная проверка
powershell -NoProfile -ExecutionPolicy Bypass -File ./scripts/check.ps1 -Quick
```

## Документация

| Раздел | Документы |
|---|---|
| **О продукте** | [Видение](docs/VISION.md) · [Роадмап](docs/ROADMAP.md) · [Статус](docs/STATUS.md) |
| **Разработка** | [Архитектура](docs/ARCHITECTURE.md) · [Конвенции](docs/CONVENTIONS.md) · [Тестирование](docs/TESTING.md) · [Карта кода](docs/CODE-MAP.md) · [Словарь терминов](docs/GLOSSARY.md) |
| **Эксплуатация** | [DevOps](docs/DEVOPS.md) · [Наблюдаемость](docs/OBSERVABILITY.md) · [Runbook'и](docs/RUNBOOKS.md) · [Безопасность](SECURITY.md) |
| **Решения** | [ADR-0000 — все действующие решения](docs/decisions/ADR-0000-current-solution.md) · [Все документы](docs/README.md) |

## Участие

Перед pull request прочитай [CONTRIBUTING.md](CONTRIBUTING.md) и [AGENTS.md](AGENTS.md). Документация, интерфейс и коммиты ведутся на русском, идентификаторы кода — на английском. Разработкой руководит мейнтейнер: план и тесты согласуются до реализации, merge выполняет человек.

## Безопасность

Не сообщай об уязвимостях в публичных issues и не прикладывай реальные персональные данные. Порядок приватного сообщения описан в [SECURITY.md](SECURITY.md).

## Лицензия

Проект распространяется по лицензии [Apache-2.0](LICENSE). Уведомления о сторонних компонентах — в [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

<div align="center">

<sub>Apache-2.0 · Русский язык · Только WebUI</sub>

</div>
