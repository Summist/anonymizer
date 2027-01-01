<div align="center">

# Anonymizer

**Обратимое обезличивание документов для работы с ИИ-ассистентами**

[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![React](https://img.shields.io/badge/React-19-149ECA?logo=react&logoColor=white)](https://react.dev/)
[![PostgreSQL](https://img.shields.io/badge/PostgreSQL-18-4169E1?logo=postgresql&logoColor=white)](https://www.postgresql.org/)
[![Apache 2.0](https://img.shields.io/badge/License-Apache%202.0-blue)](LICENSE)

![Интерфейс Anonymizer](docs/screenshots/frontend-home.png)

</div>

## О проекте

Anonymizer — self-hosted приложение для безопасной подготовки документов к
работе с внешними ИИ-ассистентами. Цель проекта — находить чувствительные
данные, заменять их обратимыми маркерами и восстанавливать исходные значения
после получения ответа ИИ, не передавая оригиналы за пределы инфраструктуры
компании.

**Статус:** Identity и его веб-интерфейс работают через реальный API.
Обезличивание пока демонстрируется на синтетических данных; обработка
реальных документов и восстановление значений находятся в разработке.

## Что уже реализовано

- **Identity:** первичная настройка администратора, регистрация, вход,
  профиль, роли, подтверждение почты, восстановление пароля и управление
  сессиями. HTTPS, HttpOnly cookie и CSRF-защита.
- **Anonymization:** прикладной сценарий `ScanText`, оконная обработка текста,
  дедупликация находок и тесты с синтетическими детекторами.
- **Notifications:** HTML-письма, SMTP-доставка, очереди и повторные попытки.
- **Инфраструктура:** транзакционные Outbox/Inbox на PostgreSQL,
  Docker Compose и модульный CQRS-конвейер.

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
    API -. "в разработке" .-> Anonymization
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
