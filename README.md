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
  <a href="#о-проекте">О проекте</a> ·
  <a href="#что-уже-реализовано">Возможности</a> ·
  <a href="#как-работает">Как работает</a> ·
  <a href="#архитектура">Архитектура</a> ·
  <a href="#быстрый-старт">Быстрый старт</a> ·
  <a href="#документация">Документация</a>
</p>

<p><img src="docs/screenshots/frontend-home.png" alt="Интерфейс Anonymizer" /></p>

</div>

## О проекте

Anonymizer — self-hosted приложение для безопасной подготовки документов к
работе с внешними ИИ-ассистентами. Цель проекта — находить чувствительные
данные, заменять их обратимыми маркерами и восстанавливать исходные значения
после получения ответа ИИ, не передавая оригиналы за пределы инфраструктуры
компании.

**Статус:** Identity и приватный цикл Anonymization работают через HTTPS API.
Совместные проекты, полноценная проверка качества распознавания и PDF/OCR
остаются следующими этапами. Перед передачей результата внешнему ИИ
необходимо проверить находки.

## Что уже реализовано

- **Identity:** первичная настройка администратора, регистрация, вход,
  профиль, роли, подтверждение почты, восстановление пароля и управление
  сессиями. HTTPS, HttpOnly cookie и CSRF-защита.
- **Anonymization:** 23 категории, локальные детекторы и опциональный NER;
  потоковая загрузка до 1 ГиБ на файл (TXT/MD/CSV/XLSX), до трёх файлов
  одновременно и возобновление по контрольным суммам. Базовый DOCX до 4 МиБ.
  Выбор категорий поиска и скрытия, постраничное ревью, обратимые маркеры,
  восстановление, ClamAV и прогресс SignalR.
- **Notifications:** HTML-письма, SMTP-доставка, очереди и повторные попытки.
- **Инфраструктура:** транзакционные Outbox/Inbox на PostgreSQL,
  Docker Compose и модульный CQRS-конвейер.

## Как работает

```mermaid
flowchart TD
    subgraph Local["Внутри инфраструктуры компании"]
        A["1. Загрузка: выбор документов"] --> B["2. Настройки: поиск и скрытие"]
        B --> C["3. Антивирус и анализ"]
        C --> D["4. Проверка находок"]
        D --> E["5. Обезличивание и контроль остатков"]
        E -->|"Новые находки"| D
        E -->|"Проверка пройдена"| F["6. Результат: обезличенная копия"]
        H["7. Загрузка ответа ИИ"] --> I["8. Восстановление исходных значений"]
    end
    F --> G["Внешний ИИ-ассистент"]
    G --> H
```

Пользователь выбирает категории для поиска и скрытия, проверяет найденные
значения и скачивает обезличенную копию. Он самостоятельно передаёт её ИИ,
а затем загружает ответ с маркерами для восстановления. Оригиналы, каталог
маркеров и ключи остаются внутри инфраструктуры компании.

[Подробный рабочий процесс](src/Modules/Anonymization/Anonymization/docs/WORKFLOW.md).

## Архитектура

Модульный монолит на C# и .NET, React/TypeScript на фронтенде.
Модули используют общие BuildingBlocks, но сохраняют собственные
прикладные и инфраструктурные границы.

```mermaid
flowchart LR
    UI["WebUI"] --> API["ASP.NET Core"]
    API --> Identity
    Identity -->|"Outbox → Inbox"| Notifications
    Identity --> DB[("PostgreSQL")]
    Notifications --> DB
    Notifications --> SMTP["SMTP"]
    API --> Anonymization
    Anonymization --> DB
    Anonymization --> ClamAV
    Anonymization --> Files[("Зашифрованные файлы")]
```

[Архитектура](docs/ARCHITECTURE.md) · [Карта кода](docs/CODE-MAP.md) · [Дорожная карта](docs/ROADMAP.md)

## Быстрый старт

**Требования:** Docker Desktop с Docker Compose.

```bash
docker compose -f deploy/docker-compose.dev.yml up -d --build --wait
```

Откройте **http://localhost:5080/**. WebUI и API работают на одном порту;
PostgreSQL и Mailpit доступны только внутри Docker.

Для создания администратора, входа и остальных реальных сценариев Identity
настройте [локальный HTTPS и миграции](deploy/README.md#https-для-identity).
После настройки приложение доступно по **https://localhost:5443/**.

Для обработки документов после подготовки HTTPS и миграций:

```powershell
pwsh ./scripts/dev.ps1 -Https -Anonymization
```

[Настройка Anonymization и локального NER](deploy/README.md#anonymization-приватная-обработка-документов).

### Проверки

```bash
dotnet test src/Anonymizer.slnx
npm --prefix frontend ci
npm --prefix frontend test
npm --prefix frontend run build
```

Для интеграционных .NET-тестов необходим работающий Docker.
Требуемая версия .NET SDK указана в [global.json](global.json).

## Документация

[Состояние и ограничения](docs/STATUS.md) · [Identity](src/Modules/Identity/README.md) ·
[Anonymization](src/Modules/Anonymization/README.md) · [Notifications](src/Modules/Notifications/README.md) ·
[WebUI](frontend/README.md) · [Развёртывание](deploy/README.md)

[Участие в разработке](CONTRIBUTING.md) · [Безопасность](SECURITY.md) · [Лицензия](LICENSE)
