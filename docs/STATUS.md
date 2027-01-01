# Статус

**Обновлено:** 2027-01-02
**Ветка:** `main` (T-0022 влита).

**T-0022. Приватный рабочий сценарий Anonymization.**

Добавлены 23 категории и пять локальных детекторов, которые регистрируются
в `AddAnonymizationModule`. Обрабатываются текстовые кандидаты, координаты
UTF-16, контрольные цифры и локальный NER. Реализованы безопасные файловые
адаптеры, приватное хранилище EF Core, ревью, маркеры, экспорт и восстановление;
HTTP и SignalR принадлежат Presentation модуля; UI использует реальные операции.
TXT/MD/CSV/XLSX поддерживают потоковую загрузку до 1 ГиБ, зашифрованные
артефакты, пакетное хранение находок и маркеров и постраничное ревью.
DOCX остаётся в ограниченном сценарии до 4 МиБ. Пользователь выбирает
категории и отдельные находки; анализ и экспорт показывают прогресс.
Проектный доступ и общий каталог, PDF/OCR, отдельный Worker и Audit остаются
следующими этапами.
[Правила и ограничения](../src/Modules/Anonymization/Anonymization/docs/DETECTION.md).

Финальные проверки T-0022: сборка Debug и Docker Release без ошибок,
734/734 теста Anonymization и 69/69 тестов WebUI. Ранее в этой ветке
полный прогон решения дал 1918/1918 .NET-тестов (447 интеграционных);
после пакетной переработки дополнительно проверены HTTP и PostgreSQL.
Проверки гигабайтной загрузки и зашифрованного хранения не означают
полного сквозного прогона гигабайтного файла. EF Core не
обнаруживает незаписанных изменений модели. На изолированном HTTPS-стенде
с PostgreSQL, ClamAV и локальной ONNX-моделью прошёл браузерный цикл
загрузки TXT, ревью, экспорта, скачивания и точного восстановления текста;
тест получил 33 реальных SignalR-события, включая прогресс анализа CSV.
Отдельный API-прогон MD, CSV, DOCX и XLSX подтвердил удаление выбранных
значений и восстановление их в открываемых выходных файлах.

**T-0021. WebUI Identity и HTTPS.**

В [frontend](../frontend/) находится самостоятельная демонстрация на
вымышленных записях. Установка — `npm --prefix frontend ci`, запуск —
`npm --prefix frontend run dev`, сборка — `npm --prefix frontend run build`.
Таблица, сцена и выгрузка CSV показывают [формат маркера](ARCHITECTURE.md#домен-и-маркеры)
с условными контрольными суммами. Демонстрация не создаёт маркеры для
восстановления. Формы Identity используют реальный HTTPS API: первичная настройка,
вход, регистрация, личный кабинет, пароль и сессии, административные действия
и почтовые запросы. Неизвестный пользовательский URL получает страницу 404.
Для локальной работы предусмотрен [HTTPS и отдельный шаг миграций](../deploy/README.md#https-для-identity).
Обновлён [общий макет трёх писем](../src/Modules/Notifications/docs/ARCHITECTURE.md#шаблоны-razor)
и добавлены примеры для просмотра в браузере. Dockerfile собирает WebUI
в `wwwroot` общего образа; при запуске Compose главная страница и API
доступны на одном порту. Это не зависит от окружения.

Проверки T-0021: 31 тест WebUI, 40 целевых интеграционных тестов 404/health/аутентификации,
сборка WebUI и Docker. На отдельной PostgreSQL с Mailpit в браузере прошли
первичная настройка, вход, регистрация, почтовое подтверждение и восстановление,
смена пароля, административное создание пользователя и управление сессиями.

**T-0018. HTTP API всех реализованных сценариев Identity.**

В Web.Api подключена [аутентификация по cookie](../src/Modules/Identity/docs/AUTHENTICATION.md#аутентификация-http-запроса).
Обработчик проверяет токен через `ISessionValidator` и формирует личность
с идентификаторами владельца и сессии и актуальной ролью. Недействительная
cookie удаляется. При отмене запроса или сбое хранилища она сохраняется.
Маршруты диагностики работают без проверки сессии.

[Первичная настройка](../src/Modules/Identity/docs/AUTHENTICATION.md#первичная-настройка-по-http)
доступна через `POST /api/auth/setup`. Нужны HTTPS, токен CSRF и одноразовый
секрет из `Identity:SetupSecret`. После создания администратора сервер
возвращает `201` без сессии. Отсутствующий или пустой секрет даёт `400`;
при неверном непустом секрете ответ `403` не раскрывает
состояние базы. Повтор с верным секретом даёт `409`. Первичная настройка
и вход имеют независимые лимиты.

[Вход по HTTP](../src/Modules/Identity/docs/AUTHENTICATION.md#вход-по-http)
доступен по `POST /api/auth/login` независимо от настройки почты. Для
обычного пользователя подтверждение адреса обязательно, для администратора — нет. После
проверки CSRF и учётных данных сервер устанавливает cookie сессии и
возвращает только `id`, `email` и `role`. Все отказы в учётных данных дают
`401 identity.invalid_credentials`. Лимит входа составляет 15 запросов
в минуту с одного IP на экземпляр API. У почтовых форм отдельный счётчик.

[Профиль и выход](../src/Modules/Identity/docs/AUTHENTICATION.md#профиль-и-выход)
подключены к существующим конвейерам Identity. `GET /api/auth/me` возвращает
те же три поля, что и при входе. При отсутствии сессии или недоступном профиле
ответ одинаков — `401 identity.unauthenticated`. Для `POST /api/auth/logout`
нужен свежий токен CSRF. Успешный выход отзывает только текущую сессию,
удаляет её cookie и возвращает `204`.

Регистрация, административное создание, смена пароля и семь оставшихся
сценариев управления сессиями подключены к существующим конвейерам.
Всего реализовано 18 операций Identity: 14 основных доступны независимо
от почтовой доставки, ещё четыре почтовых при настроенном публичном
адресе и уведомлениях. Отдельно предоставляется токен CSRF.
[Контракты HTTP](../src/Modules/Identity/docs/AUTHENTICATION.md#регистрация-и-управление-учётными-записями).
Изменяющие запросы защищены CSRF, регистрация и смена пароля используют
самостоятельные лимиты. Ошибки преобразуются в безопасные `ProblemDetails`.

Для [защиты от CSRF](../src/Modules/Identity/docs/AUTHENTICATION.md#защита-от-csrf)
добавлен `GET /api/auth/csrf`. Обе страницы получают токен перед отправкой
и передают его в заголовке `X-CSRF-TOKEN`. Все четыре почтовые команды
требуют HTTPS и корректную пару cookie и токена. При отказе фильтр
возвращает `403 identity.csrf_rejected` до вызова команды.

В [Anonymizer.BuildingBlocks.AspNetCore](../src/BuildingBlocks/README.md#ошибки-конвейера-в-http)
добавлен метод `PipelineError.ToProblem()`. Он возвращает `ProblemDetails`
для ошибок валидации, отсутствия аутентификации и отказа в доступе.

В [Presentation модуля Identity](../src/Modules/Identity/docs/ARCHITECTURE.md#почтовые-формы)
перенесены четыре POST-маршрута подтверждения адреса и сброса пароля.
Метод `AddIdentityPresentation` задаёт лимиты запросов, а `MapIdentityEndpoints`
явно подключает маршруты. При успешной проверке CSRF действуют прежние коды и тела ответов.
Хост регистрирует Identity и сериализатор событий независимо от доставки.
Для четырёх действий и двух HTML-страниц нужны включённые уведомления
и корректный публичный адрес приложения.

После объединения с T-0019 и добавления оставшихся маршрутов:
`dotnet build src/Anonymizer.slnx --no-restore --nologo -v:q` прошёл
без предупреждений и ошибок; `dotnet test src/Anonymizer.slnx --no-build
--no-restore --nologo -v:q` прошёл: 1 633 теста, из них 397 интеграционных.
Проверены все HTTP-маршруты, в том числе OpenAPI, права, CSRF, отдельные
лимиты регистрации и смены пароля, состояние cookie после отзыва сессий.
После дополнительного запрета сессионной аутентификации по HTTP
повторно проверены три набора HTTP-тестов аутентификации и сессий:
32 теста прошли; сборка чистая.

До объединения с T-0019 `pwsh ./scripts/check.ps1 -Full` прошёл без ошибок и предупреждений сборки.
Успешно прошли 1 592 теста, включая 352 интеграционных. Проверены
[преобразование ошибок](../src/tests/Anonymizer.BuildingBlocks.Tests/AspNetCore/Errors/PipelineErrorExtensionsTests.cs),
[регистрация маршрутов и OpenAPI](../src/tests/Anonymizer.Integration.Tests/Notifications/EmailDeliveryWorkerTests.cs),
[первичная настройка](../src/tests/Anonymizer.Integration.Tests/Identity/SetupEndpointTests.cs),
[вход по HTTP](../src/tests/Anonymizer.Integration.Tests/Identity/LoginEndpointTests.cs),
[профиль и выход](../src/tests/Anonymizer.Integration.Tests/Identity/SessionEndpointTests.cs)
и [аутентификация по серверной сессии](../src/Modules/Identity/docs/TESTING.md#аутентификация-http-запроса).
В Chromium проверены обе формы, отказ без заголовка, повторная отправка
и обработка недействительных ссылок.
Мутационная проверка пропущена из-за отсутствия `dotnet-stryker`.
Оба сценария Docker прошли. `check-docker-dev.ps1` проверил работу API
с выключенной доставкой, а `check-docker-notifications.ps1` — подтверждение
адреса после пересоздания API, повтор доставки после сбоя SMTP, сброс пароля
и уведомление о его смене. Вход проверен через HTTPS до и после сброса.
Прежняя сессия отозвана, старый пароль отклонён, новый открывает одну сессию.
С новой cookie профиль доступен. После выхода тот же клиент получает `401`.

**T-0019. Ревью кодовой базы и единый стиль.**
Упрощены политика авторизации и проверка прав, общий компонент создания
учётной записи вынесен в `Infrastructure/Users`, в Setup проверяется
обязательность секрета, а обычному пользователю для входа нужен подтверждённый
email. Администратор может входить сразу. Сервис одноразовых ссылок
переименован в `EmailActionService`. Конвенции отступов, аргументов и именования
контекстов и источников времени закреплены в [CONVENTIONS.md](CONVENTIONS.md).
T-0019 влита в main; изменения учтены в T-0018.

**T-0017. Уведомления, подтверждение почты и сброс пароля.**
В [Notifications](../src/Modules/Notifications/README.md) реализованы создание
письма одному адресату, учёт попыток, проверка срока повтора и завершение
отправки. В слое `Application` объявлены [интерфейсы сохранения](../src/Modules/Notifications/docs/ARCHITECTURE.md#сохранение-письма)
`IEmailMessageRepository` и `INotificationsUnitOfWork`, а также
[интерфейсы формирования и отправки](../src/Modules/Notifications/docs/ARCHITECTURE.md#формирование-и-отправка)
`IEmailTemplateRenderer<TModel>` и `IEmailSender`. Модели писем сгруппированы
по сценариям в `Application/Features`, почтовые интерфейсы — в `Application/Abstractions/Emails`.
[Шаблоны Razor](../src/Modules/Notifications/docs/ARCHITECTURE.md#шаблоны-razor)
формируют текст и HTML для смены пароля, подтверждения почты и сброса пароля.
У каждого письма своя страница и парный файл с текстом. Макет общий.

В [Anonymizer.Identity.Contracts](../src/Modules/Identity/Contracts/Anonymizer.Identity.Contracts.csproj)
определено [событие смены пароля](../src/Modules/Identity/docs/ARCHITECTURE.md#событие-смены-пароля)
`identity.password-changed.v1`. Модуль объявляет его при вызове `AddIdentityModule`
или `AddIdentityIntegrationEvents`. [Общий сериализатор](../src/Infrastructure/README.md#регистрация-событий)
собирает регистрации модулей через DI. При [смене пароля](../src/Modules/Identity/docs/USE-CASES.md#changepassword)
Identity фиксирует новый хеш, отзыв активных сессий и `PasswordChanged`
в одной транзакции. При ошибке записи в Outbox изменения откатываются.

[Приём события](../src/Modules/Notifications/docs/USE-CASES.md#приём-события-смены-пароля)
подключается через `AddNotificationsModule`. Identity предоставляет имя и
подтверждённую почту через `IUserEmailRecipientReader`. Миграция `InitialNotifications`
создаёт `notifications.inbox_messages` и `notifications.email_messages`.
В одной транзакции сохраняются квитанция и письмо в состоянии `Pending`.
Без подтверждённого адреса остаётся только квитанция.
`AddEmailDeliveryLease` добавляет аренду письма на минуту и защиту от записи
результата прежним обработчиком. `EmailDeliveryProcessor` ограничивает
отправку пятью попытками с задержками 1, 2, 4 и 8 минут. Отправитель на MailKit проверен в Mailpit.
[Web.Api](../src/Hosts/Anonymizer.Web.Api/README.md#отправка-писем) запускает
[обработку очередей](../src/Modules/Notifications/docs/ARCHITECTURE.md#обработка-очереди)
при `Notifications:Enabled=true`. По умолчанию доставка выключена.
Миграции применяются отдельно.

[Очистка завершённых писем](../src/Hosts/Anonymizer.Web.Api/README.md#очистка-почтовой-очереди)
включается отдельно через `Notifications:Cleanup:Enabled`. По умолчанию
она выключена. Миграция `AddEmailCleanupIndex` добавляет частичный индекс.
При включении служба удаляет письма старше заданных сроков от завершения
отправки или окончательного отказа. Ожидающие письма и квитанции Inbox
сохраняются. [Модель хранения](../src/Modules/Notifications/docs/DATA-MODEL.md#сроки-хранения).

[Метрики почтовой очереди](OBSERVABILITY.md#почтовая-очередь) доступны через
`Anonymizer.Notifications`. Воркеры событий и писем используют общий
[QueueMetrics](../src/Infrastructure/Anonymizer.Infrastructure/Queues/QueueMetrics.cs).
Для писем измеряются число и длительность зафиксированных попыток,
размер очереди, возраст старейшего письма, число доступных и арендованных
писем. Воркер читает снимок только при наличии подписчика на состояние
очереди. Экспортёр не подключён.

[Одноразовые ссылки](../src/Modules/Identity/docs/USE-CASES.md#одноразовые-ссылки)
доступны после миграции `AddEmailActions` и настройки
[`Notifications:PublicOrigin`](../src/Hosts/Anonymizer.Web.Api/README.md#одноразовые-ссылки).
Четыре анонимные команды подключаются через `AddIdentityEmailActions`.
События `identity.email-confirmation-requested.v1` и `identity.password-reset-requested.v1` передают только идентификаторы
и время. Ссылка выдаётся перед отправкой. Сброс отзывает активные сессии
и публикует `PasswordChanged`. Уведомления через SignalR остаются в плане.

[Постоянные ключи защиты ссылок](../src/Hosts/Anonymizer.Web.Api/README.md#ключи-защиты-данных)
настраиваются через `DataProtection:KeysPath`. Локальный Compose сохраняет
их в томе `data-protection-keys`. Вне разработки для одноразовых ссылок
требуются постоянный каталог и сертификат. [Проверены](../src/tests/Anonymizer.Integration.Tests/WebApiDataProtectionTests.cs)
перезапуск, общий каталог нескольких хостов, изоляция хранилищ, защита
ключей на диске и отказ при несовместимом сертификате.

[Самостоятельная регистрация](../src/Modules/Identity/docs/USE-CASES.md#register--самостоятельная-регистрация)
при подключённом `AddIdentityEmailActions` сохраняет первый запрос подтверждения
и событие в одной транзакции с пользователем и ролью. Отправка начинается
после фиксации. `Setup` и `CreateUser` не запрашивают письма. Условия входа
не изменились.

[Сквозная проверка Notifications в Docker](../src/Modules/Notifications/docs/TESTING.md#сквозная-проверка-в-docker)
запускается отдельно командой `pwsh ./scripts/check-docker-notifications.ps1`.
На изолированном стенде подтверждение сработало после пересоздания API.
При остановке Mailpit письмо сброса пароля доставлено со второй попытки
после восстановления сервера. Проверены отзыв сессии, одноразовость ссылок,
очистка очереди и доставка трёх писем без дублей. Токены из писем и оба
тестовых пароля в очередях и журналах API не обнаружены.

[Формы подтверждения и сброса пароля](../src/Modules/Notifications/docs/TESTING.md#проверка-форм-в-браузере)
проверены отдельно в Chromium. Если в открытой вкладке менялся только
фрагмент ссылки, форма оставалась прежней. Теперь страница повторно читает
ссылку, удаляет фрагмент из адресной строки и ждёт нажатия кнопки.
Проверены оба способа перехода, ошибки ввода и отказ при повторном применении.

Полная проверка `pwsh ./scripts/check.ps1 -Full` прошла за 265,6 секунды.
Для процесса проверки задано `DOTNET_PROCESSOR_COUNT=8`.
Прошли все 1 562 теста без пропусков, включая 63 модульные проверки
Notifications и 325 тестов интеграционного проекта. Проверены
подтверждение адреса по ссылке из Mailpit после перезапуска и отказ при повторном применении,
[очистка почтовой очереди и индекс](../src/Modules/Notifications/docs/TESTING.md#проверка-индекса-очистки),
[метрики очереди и восстановление после ошибки чтения](../src/tests/Anonymizer.Integration.Tests/Notifications/EmailDeliveryMetricsTests.cs),
автоматическое письмо при регистрации, откат при отказе Outbox,
[доставка трёх видов писем до Mailpit](../src/tests/Anonymizer.Integration.Tests/Notifications/EmailDeliveryWorkerTests.cs),
[замена и срок ссылок, конкурентное подтверждение и откат сброса](../src/tests/Anonymizer.Integration.Tests/Identity/EmailActionTests.cs),
аренда писем, повторы и отмена. Известных уязвимостей зависимостей не найдено.
В изолированном контейнере Linux проверены два запуска в режиме Production
с временным сертификатом и сохранением зашифрованного ключа в томе.
Каталог без права записи останавливает запуск.
Отдельный прогон `pwsh ./scripts/check-docker-dev.ps1` подтвердил
сохранение файла ключа при пересоздании API, права каталога и сохранение
данных PostgreSQL и Mailpit.
`xunit 2.9.3` помечен как устаревший. Мутационные тесты пропущены,
поскольку `dotnet-stryker` не установлен.

**T-0016. Docker-инфраструктура локальной разработки.**
Добавлены Dockerfile Web.Api с многоэтапной сборкой и запуском не от root,
Compose для API, PostgreSQL 18 и Mailpit, приватные сети базы и почты,
именованные тома, пример настроек разработки и отдельная [проверка стенда](../deploy/README.md).
Доставка почты и страницы действий по ссылкам добавлены в T-0017.
Отдельные Worker, Migrator и производственное развёртывание остаются в плане.
Проверка `pwsh ./scripts/check-docker-dev.ps1` прошла: сборка Linux-образа,
HTTP live/ready, OpenAPI в Development, непривилегированный пользователь,
SMTP и переход readiness 200 → 503 → 200 при остановке и запуске PostgreSQL.
Compose ожидает готовности API по `/health/ready`. При остановке и запуске
PostgreSQL проверен переход состояния контейнера API `healthy → unhealthy → healthy`.
Скрипт `dev.ps1` получает фактический порт API у Docker Compose.
Расширенный прогон проверяет, что только API публикует порт, сети базы и почты
внутренние и изолированные, а запись PostgreSQL и письмо Mailpit сохраняются
после перезапуска, пересоздания контейнеров и обычного down/up.

**T-0015. Транзакционный Inbox — реализован и влит в main (PR №16).**
В общей инфраструктуре добавлены `InboxMessage`, `PostgresInboxStore`, `PostgresInboxProcessor` и `PostgresInboxEventHandler<TEvent>`.
Хранилище атомарно добавляет квитанцию по составному ключу события и
получателя в переданной транзакции Npgsql. Процессор владеет этой
транзакцией на соединении модуля, вызывает получателя только при захвате
нового ключа и обновляет время окончания обработки перед COMMIT.
Хранилище сверяет ключ при вставке и обновлении. Если вставка не вернула
строку, отдельный запрос подтверждает дубль по обоим полям ключа.
Отсутствие квитанции и подмена ключа прерывают обработку. Адаптер отклоняет
пустой идентификатор события до открытия соединения.
Проверки на реальном PostgreSQL охватывают гонки, дубли, независимые
ключи и схемы, откаты при ошибках
и отмене, ошибку COMMIT и сохранение отслеживаемых изменений EF Core
в той же транзакции. Адаптер зарегистрирован через существующий контракт
обработчика в сквозных тестах: потеря подтверждения Outbox, сбой второго
получателя и отмена не повторяют зафиксированные бизнес-изменения.
Первый получатель и его таблицы добавлены в T-0017.
Сборка прошла без предупреждений. Полная проверка прошла без пропусков
во всех 1432 тестах решения, включая 262 теста проекта
`Anonymizer.Integration.Tests`. Отдельно проверены все 52 теста Inbox.

**T-0014. Транзакционная доставка интеграционных событий (Outbox) — реализована и влита в main.**
В BuildingBlocks добавлены контракты событий, публикации и обработки.
В общей инфраструктуре добавлена модель исходящего сообщения `OutboxMessage`
и JSON-сериализатор с явным соответствием стабильных имён типам событий.
В Identity миграция AddOutboxMessages создаёт собственную таблицу
`identity.outbox_messages`. Издатель подготавливает запись в контексте
текущей операции. Атомарность и конкурентная уникальность проверены
на PostgreSQL. Общий OutboxProcessor и OutboxWorker<TStore> реализуют
поштучный конкурентный захват, доставку зарегистрированным обработчикам,
экспоненциальные повторы и окончательный отказ; Identity предоставляет
собственное хранилище с блокировкой строки. Запуск из хоста добавлен в T-0017.
Первое событие и получатель появились в T-0017.

После ревью добавлены ограниченные повторы для неизвестной версии события
и непредвиденных ошибок чтения. Повреждённые события с нарушением
обязательной структуры отклоняются сразу. Реестр и модель учитывают
ограничения длины полей в PostgreSQL. Воркер публикует
[метрики попыток и очереди](OBSERVABILITY.md#исходящие-интеграционные-события)
и регистрирует отказы без содержимого события и текста исключения.

Сериализатор принимает время возникновения только с явным обозначением
UTC (`Z` или `+00:00`). Интервал опроса и таймаут доставки задаются
от 1 мс. Воркер проверяет хранилище, сериализатор и диспетчер до начала
опроса. [Локальная проверка](TESTING.md) охватывает изменения ветки
от общей базы с `main`, включая уже созданные коммиты.
Полная проверка охватила 29 файлов C# и 1 380 тестов решения.
Все тесты прошли без пропусков, включая 210 тестов проекта
`Anonymizer.Integration.Tests`. Два прохода ревью добавили 24 проверки.
Мутационное тестирование не выполнялось из-за отсутствия `dotnet-stryker`.

**T-0013. Смена собственного пароля — реализована и влита в main.**
[ChangePassword](../src/Modules/Identity/docs/USE-CASES.md#changepassword)
реализован через защищённый конвейер Identity. Пользователь подтверждает
текущий пароль. Замена хеша и отзыв всех активных сессий фиксируются вместе.
Требуется повторный вход на всех устройствах. Изменений схемы БД и новых
зависимостей нет. HTTP и WebUI остаются отдельными задачами.

**T-0012. Управление сессиями.** Реализованы шесть команд и два запроса
в Identity. Владельцы управляют своими устройствами, администраторы также
могут просматривать и отзывать чужие сессии. До запуска требуется миграция
`AddSessionManagement`. В T-0018 по HTTP доступен выход с удалением cookie.
Просмотр и отзыв остальных сессий через HTTP и фоновая очистка остаются в плане.
[Описание сценариев](../src/Modules/Identity/docs/USE-CASES.md#управление-сессиями).

**Первичная настройка Identity.** Для создания первого администратора через
`SetupCommand` нужен одноразовый секрет. Миграция `AddSetupCompletion`
закрывает повторную настройку для баз с пользователями. В новой базе
отметка фиксируется вместе с первым администратором.
[Настройка секрета](../src/Modules/Identity/README.md#одноразовый-секрет-первичной-настройки).

В [решении из 16 проектов](../README.md#архитектура) есть отдельная проверка
`Anonymizer.Notifications.E2E`. Хост предоставляет проверки доступности.
При включённой доставке и заданном `Notifications:PublicOrigin` доступны
[страницы подтверждения почты и сброса пароля](../src/Hosts/Anonymizer.Web.Api/README.md#одноразовые-ссылки).

**Состояние:** единый `IPipeline`, рефакторинг Identity, локальная
аутентификация (серверные сессии, проверка паролей, `CurrentUser`,
репозитории и единица работы), самостоятельная регистрация и
административное создание пользователя, оптимизация `PersonNameRules` по
измерениям, а также **системная авторизация T-0006** (общие контракты и
`AuthorizationDecorator`, единый внешний результат
`Result<TResult, PipelineError>`, системные permissions Identity,
`PermissionChecker`, актуальная роль в сессии/claims, атрибуты сценариев,
условное разрешение `Users.CreateAdmin`) реализованы в ветке. **T-0010**
добавил оптимизации доменных примитивов, внутренний оконный путь и
синтетические замеры `ScanText`. **T-0011** перевёл `ScanText` на общий
конвейер: `[RequireAuthentication]` без permissions, `IQuery<ScannedTextDto>`,
обработчик без валидатора, `AddAnonymizationModule`, общие типы ошибок и
архитектурные/DI/конвейерные тесты. Локальные `ScanTextResult`,
`ValidationFailed`, `FieldError` и `Application/Common` Anonymization удалены.

**Ресурсная модель** (проектные роли, несколько владельцев, точечные
проектные и индивидуальные документные permissions, таблицы `projects.*`,
будущие контракты ресурсных проверок) — **только план**, описанный в
[AUTHORIZATION.md](AUTHORIZATION.md) и
[ADR-0005](decisions/ADR-0005-authorization-and-permissions.md). Кода,
таблиц и миграций для неё нет.

HTTP-слой не входил в T-0006. На этом этапе `Web.Api` ещё не подключал `AddIdentityModule` и
`AddAnonymizationModule`. Схема БД и миграции в T-0006, T-0010 и T-0011 не
менялись; `Restore__Scope=company`
остаётся действующим историческим согласованным значением по умолчанию,
предложение `own_projects` не согласовано как замена.

## Что работает

**Проверка рефакторинга Identity от 28.12.2026**

Сборка решения: 0 ошибок, 0 предупреждений. Проверены 118 тестов
BuildingBlocks, 654 модульных теста Identity и 50 интеграционных тестов
Identity (управление сессиями, смена пароля, первичная настройка и персистентность).
Это целевой прогон, а не новый полный прогон решения.
Обновлены контракты чтения сессий, фабрика контекста, расположение портов,
проверки GUID и системных ролей, оформление конструкторов и XML-комментариев.

**Проверка T-0013 от 28.12.2026**

`pwsh ./scripts/check.ps1 -Full` завершился успешно. Сборка без предупреждений
и ошибок. Прошёл 1 291 тест без пропусков, включая 142 интеграционных.
В T-0013 добавлено 9 модульных и 13 интеграционных проверок.
Проверка форматирования изменённых файлов C# относительно `4f31c699` прошла.
Мутационную проверку скрипт пропустил. Версия `xunit 2.9.3` отмечена как
устаревшая, зависимости не менялись.

### Платформа, сборка и тесты

**Проверка одноразовой настройки Identity 28.12.2026**

- `pwsh ./scripts/check.ps1 -Quick` — форматирование изменённых файлов,
  сборка без предупреждений и ошибок, 1133 быстрых теста прошли.
- `dotnet test src/Anonymizer.slnx --no-build -v:q` — 1251 тест прошёл
  без пропусков. Из них 115 в BuildingBlocks, 620 в Identity,
  398 в Anonymization и 118 интеграционных.

**Проверка решения после T-0006, до T-0010**

- `dotnet build src/Anonymizer.slnx -c Debug --nologo -v:m` — 0 предупреждений и 0 ошибок.
- `dotnet test src/Anonymizer.slnx --no-build -v:q` — **995 тестов прошли**,
  0 падений, 0 пропусков. Из них 115 в BuildingBlocks, 619 в Identity,
  145 в Anonymization
  и 116 интеграционных на PostgreSQL.
- `pwsh ./scripts/check.ps1 -Quick` проверяет форматирование, сборку и 879 быстрых тестов.
- .NET 11 / C# 15, nullable, анализаторы и предупреждения как ошибки.

**Проверено 27.12.2026 после исправлений T-0011 по R-01–R-06.**

- Debug-сборка всего решения — 0 ошибок, 0 предупреждений.
- Debug-тесты с `--no-build` при `DOTNET_PROCESSOR_COUNT=2` и `-m:1`:
  `BuildingBlocks` — 115/115, `Identity` — 619/619, `Anonymization` —
  **398/398**. Итого три unit/архитектурных проекта — **1132/1132**.
  В Anonymization: Domain — 192, Application.Authorization — 25,
  Application.Features.ScanText — 41, Infrastructure.DependencyInjection — 40,
  Benchmarks — 100. Сумма: 192 + 25 + 41 + 40 + 100 = 398.
- Промежуточный фактический прогон T-0011 до исправлений ревью давал
  314/314 в Anonymization и 1048/1048 в трёх проектах. Исправления R-01–R-06
  добавили **84 тестовых случая**: 16 контрольных R-02/R-05 в
  Application.Authorization; 10 сквозных оконных R-01 и один R-06 в
  Infrastructure.DependencyInjection; 3 факта R-04 и 54 случая шести Theory×
  9 профилей R-03 в Benchmarks. В Application.Features.ScanText общее число
  осталось 41: существующий тест `ToString()` перенесён в
  `ScanTextQueryTests.cs` внутри той же группы; R-06-тест в
  `ScanTextPipelineTests` относится к Infrastructure.DependencyInjection.
- `dotnet format --verify-no-changes` по 11 C#-файлам текущего прохода —
  успешно. Полный format без `--include` по-прежнему имеет известное
  замечание T-0010: имена `private const` с `_` в `FindingNormalizer`,
  `WindowFindings`, `WindowScanner` и старых тестах; это не относится к
  исправлениям T-0011.
- Docker в окружении недоступен (`docker info` не подключается к
  `npipe:////./pipe/dockerDesktopLinuxEngine`). Интеграционные тесты в этом
  проходе не запускались и не подтверждены; их прохождение не заявляется.
  Отдельно проверены Release-сборка всего решения (0 ошибок, 0 предупреждений)
  и Release-тесты трёх unit/архитектурных проектов — 398/398, 115/115,
  619/619. `scripts/check.ps1 -Quick` завершился успешно за 81,4 с
  (115/115, 619/619, 398/398). Команда `--list flat` стенда завершилась с
  кодом 0 и обнаружила `ScanTextBenchmarks` и `ScanTextPipelineBenchmarks`;
  это проверка обнаружения, а не замер производительности.
- Долгие BenchmarkDotNet-замеры не выполнялись; correctness-тесты стенда
  зелёные. Новых чисел производительности T-0011 нет — только методика и
  матрица сценариев. Числа T-0010 остаются историческим синтетическим срезом
  своих ревизий.

Документация T-0010 заявляет исторический снимок **291 тест**; фактический
прогон текущего дерева после T-0011 и ревью — **398**. Число до T-0011
отдельным свежим прогоном не подтверждалось. T-0011 добавил архитектурные,
DI-, авторизационные, сквозные оконные тесты, тест DTO и correctness-проверки
стенда; перенёс существующий тест `ToString()` запроса из handler-файла в
`ScanTextQueryTests.cs`; удалил тесты локального `ValidationFailed.From`.
`FakePermissionChecker` и `FakeWindowDetector` — вспомогательные двойники без
собственных тестов. Полный состав и границы доказательств —
[TESTING модуля](../src/Modules/Anonymization/Anonymization/docs/TESTING.md).

Исторические срезы:
- **Исторический baseline до изменений авторизации (2026-12-26):** полный
  прогон `dotnet test src/Anonymizer.slnx --no-build -v:q` — **563 теста,
  0 падений, 0 пропусков**: `Anonymizer.BuildingBlocks.Tests` — 35,
  `Anonymizer.Identity.Tests` — 428 (включая `PersonNameRulesTests`),
  `Anonymizer.Integration.Tests` — 100 (включая
  `IdentityAuthenticationTests`, `SessionIssuerTests`,
  `SessionValidatorTests`, `IdentityPersistenceTests`).
- **После коммитов `07cb303` (контракты авторизации),
  `347b9d4` (роль в сессии и `CurrentUser`),
  `e2af1f6` (permissions и `PermissionChecker`):**
  `Anonymizer.BuildingBlocks.Tests` — **79** тестов,
  `Anonymizer.Identity.Tests` — **572** теста (до миграции тестов
  Commit 4–5 на новый внешний контракт).
- **Commit 4–5** (`AuthorizationDecorator`, единый внешний
  `Result<TResult, PipelineError>`, атрибуты сценариев, условный
  `Users.CreateAdmin`, обновлённые тесты) до ревью — 847 тестов (115 + 617 + 115).
- В решении пять тестовых проектов и два стенда замеров. Оба используют
  BenchmarkDotNet 0.16.0-preview.2 из `main` с поддержкой .NET 11.
- Подробности по тестам — в [TESTING.md](TESTING.md),
  [docs модуля Identity](../src/Modules/Identity/docs/TESTING.md) и
  [docs/AUTHORIZATION.md](AUTHORIZATION.md).

### Обработка текста

`ScanTextQuery : IQuery<ScannedTextDto>` объявляет общий атрибут
`[RequireAuthentication]`: нужна подтверждённая личность, отдельные системные
permissions модулю не требуются и не заведены. Публичный контракт —
`IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`;
`AddAnonymizationModule` публикует его scoped через
`AddValidatedQueryPipeline`. Потребитель отдельно регистрирует хотя бы один
`IEntityDetector` и `IPermissionChecker` (для защищённой политики); без них
разрешение конвейера даёт ошибку конфигурации. На этом этапе `Web.Api` модуль не подключал.

`AuthorizationDecorator` находится снаружи `ValidationDecorator`: анонимный
вызов получает `Unauthenticated` без вызова валидатора и детекторов. Общий
`ScanTextQueryValidator` проверяет непустой текст и предел 1 000 000 единиц
UTF-16; ошибки возвращаются как `PipelineError.ValidationFailed` с общими
`FieldError`. `ScanTextQueryHandler` не принимает валидатор, не вызывает
FluentValidation и возвращает `Task<ScannedTextDto>`; адаптер помещает DTO в
успешную ветку внешнего `Result`. Локальных `ScanTextResult`,
`ValidationFailed.From`, `FieldError` и каталога `Application/Common` больше
нет. Доменные фабрики и `GetText` по-прежнему возвращают
`Result<TValue, OperationError>`.

В тестах порты заменены `FakeEntityDetector`, `FakePermissionChecker` и общим
управляемым `FakeWindowDetector`; регистрация и конвейер проверяются реальным
DI. Десять сквозных `ScanTextWindowPipelineTests` проходят окна через
`ServiceCollection`, `AddAnonymizationModule`, строгий provider
(`ValidateOnBuild`/`ValidateScopes`), scope и `IPipeline`: проверены порог
250 000/250 001, неполный хвост, несколько оконных детекторов и дубли,
mixed fallback, пересечение стыка, суррогатная пара на стыке, максимум
1 000 000 и отказ 1 000 001 до детекторов, `Unauthenticated` без запуска
детектора и детерминированная отмена из первого окна без таймеров. Это
проверки существующего кода с двойниками, а не появление реальных оконных
продуктовых детекторов. Структурный тест DTO подтверждает фактические типы
`IReadOnlyList<FindingDto>`, `long`, `EntityCategory`; сквозной R-06-тест
показывает отсутствие переданного текста и значений находки в `ToString()` и
стандартном JSON. R-02 проверяет объявления и сигнатуры типов, но не
инструкции внутри тел методов.

Обработчик вызывает детекторы последовательно, проверяет диапазоны, удаляет
точные дубликаты, сохраняет пересечения и выдаёт `FindingDto` с `Start`,
`Length`, `Category`, без исходного текста. Нарушение контракта детектора
и отмена — технические
исключения, не бизнес-результат. Домен хранит глобальные `long`-координаты
UTF-16 и учитывает смещение окна, переполнение и суррогатные пары.
[Описание сценария](../src/Modules/Anonymization/README.md#сценарий-scantext),
[решение T-0011](decisions/ADR-0006-anonymization-application-pipeline.md) и
[документация модуля](../src/Modules/Anonymization/Anonymization/docs/ARCHITECTURE.md).

### Проверки и замеры

Для быстрой проверки запустите `pwsh ./scripts/check.ps1 -Quick`.
Затем при запущенном Docker команда `dotnet test src/Anonymizer.slnx --no-build -v:q`
проверит все пять тестовых проектов. [Все команды](TESTING.md#команды).

В замерах от 26 декабря на создание диапазона через `Result` приходилось
около 32 Б временных выделений. На последовательное создание диапазона и
находки вместе — около 72 Б. Время в коротких сериях заметно менялось.
Исторический срез T-0010: для массового создания добавлены внутренние
фабрики без упаковки, публичный `Result` сохранён, локальные ключи по 64 бита
используются для упорядоченной выдачи и множества повторов.

- Ручная проба `gc` не создаёт секундомер внутри измерения памяти: используются
  `Stopwatch.GetTimestamp()` и `Stopwatch.GetElapsedTime`. На строках и массивах
  контрольные замеры снизились на 40 Б за операцию. Сравнение приведено в
  [описании стенда](../src/benchmarks/Anonymizer.Anonymization.Benchmarks/README.md#контрольная-проба-2026-12-27).

T-0010 сохранил оконный путь: строки длиннее 250 000 единиц UTF-16
обрабатываются с перекрытием, только если каждый детектор реализует
внутренний `IWindowDetector`; иначе текст обрабатывается целиком. Публичный
предел — 1 000 000 единиц. Реальных оконных детекторов, файлового/байтового
продуктового конвейера и очереди нет — очередь и оконные профили существуют
в синтетическом стенде. Отчёт T-0010 фиксирует для своих ревизий и данных
рост времени оконного пути на 4–9% относительно стенда без перекрытий; это
историческое синтетическое измерение, не RPS продукта и не метрика T-0011.
Существующие стенды уже адаптированы к контракту T-0011, добавлен
`ScanTextPipelineBenchmarks`. Долгие замеры T-0011 не запускались, новых
чисел производительности нет; correctness-тесты стенда зелёные.
[Отчёт и ограничения T-0010](../src/benchmarks/Anonymizer.Anonymization.Benchmarks/docs/T-0010-domain-performance.md),
[документация модуля и история замеров](../src/Modules/Anonymization/Anonymization/docs/TESTING.md).

### BuildingBlocks

- Контракты CQRS (`ICommand<TResult>`, `ICommandHandler<TCommand, TResult>`,
  `IQuery<TResult>`, `IQueryHandler<TQuery, TResult>`) не менялись.
- Единый `IPipeline<in TRequest, TResponse>`; **любой** зарегистрированный
  сценарий снаружи имеет
  `IPipeline<TRequest, Result<TResult, PipelineError>>`.
- `PipelineError(ValidationFailed, Unauthenticated, Forbidden)` —
  `public readonly union` в `BuildingBlocks.Results`; `Unauthenticated` и
  `Forbidden` — пустые безопасные записи без причины и данных запроса;
  `ValidationFailed` остаётся безопасным набором `FieldError`.
- Два адаптера — `CommandHandlerAdapter` и `QueryHandlerAdapter` — вызывают
  бизнес-обработчик и помещают `TResult` в успешную ветку внешнего
  `Result`. Прежние `ValidatedCommandHandlerAdapter` и
  `ValidatedQueryHandlerAdapter` удалены.
- `ValidationDecorator<TRequest, TResult>` реализует
  `IPipeline<TRequest, Result<TResult, PipelineError>>`: все валидаторы
  вызываются последовательно, ошибки агрегируются в порядке регистрации в
  `PipelineError.ValidationFailed`, при ошибке следующий этап не вызывается,
  ноль валидаторов — ошибка конфигурации, исключения и отмена
  пробрасываются. У невалидируемых операций декоратора нет.
- `Authorization/`: `IPermissionChecker` (`IsAuthenticated`,
  `HasPermission(string)`), `AllowAnonymousAttribute`,
  `RequireAuthenticationAttribute`, `RequirePermissionAttribute`,
  `AuthorizationPolicy` (признак аутентификации и обязательные разрешения), `AuthorizationPolicyResolver`
  (`Resolve<TRequest>()`/`Resolve(Type)`, собственные атрибуты
  `inherit: false`, запрет по умолчанию, ошибки конфликтов/пустых имён,
  общий статический кеш только метаданных `Type → AuthorizationPolicy`).
- `AuthorizationDecorator<TRequest, TResult>` находится снаружи
  `ValidationDecorator` (и снаружи адаптера без валидации): анонимная
  политика не требует `IPermissionChecker`; защищённая без checker-а —
  ошибка конфигурации в конструкторе; `IsAuthenticated == false` →
  `PipelineError.Unauthenticated`; отсутствие разрешения →
  `PipelineError.Forbidden`; валидаторы и handler не вызываются; отмена
  имеет приоритет, исключения пробрасываются.
- `PipelineServiceCollectionExtensions` (`AddCommandPipeline`,
  `AddQueryPipeline`, `AddValidatedCommandPipeline`,
  `AddValidatedQueryPipeline`, `AddCommandValidator`, `AddQueryValidator`):
  политика строится при регистрации; keyed-сокрытие внутреннего handler-а;
  публичен только финальный `IPipeline`; scoped lifetime; необязательный
  `decorate` снаружи авторизации; ошибки повторной/смешанной регистрации,
  включая старые контракты. Защищённая политика без зарегистрированного
  `IPermissionChecker` даёт `InvalidOperationException` при разрешении
  конвейера; анонимная checker не резолвит.
- Общие результаты — `Result<TValue, TError>`, `OperationError`, `Unit`,
  `ValidationFailed`, `FieldError`, `ValidationFailedExtensions`,
  `PipelineError`, `Unauthenticated`, `Forbidden`.

### Identity: домен и общие правила

- `Domain/Users`: `User`; `Domain/Users/Rules`: `EmailRules`, `UsernameRules`, `PersonNameRules`,
  `PasswordPolicy`; `Domain/Roles`: `Role`, `UserRole`,
  `UserRoleExtensions` (`TryGetRoleName` и `TryParseRoleName` без
  `Enum.ToString()`/`Enum.Parse()`); `Domain/Sessions`: `Session` с
  `Create`, `IsActiveAt`, `Revoke`; `Domain/Errors`: `IdentityErrorCodes`,
  включая `InvalidSession = "identity.invalid_session"`.
- `PasswordPolicy`: создание учётной записи — 12–128 символов;
  `IsValidLogin` — непустой пароль длиной до 128 символов (обратная
  совместимость с ранее созданными короткими паролями). `SuccessRehashNeeded`
  подтверждает вход, но хеш не обновляется неявно.
- `PersonNameRules`: по BenchmarkDotNet-замерам выбран и внедрён `FastPath`;
  семантика не изменилась. Методика и результаты — в
  [README бенчмарков](../src/benchmarks/Anonymizer.Identity.Benchmarks/README.md).
- `UserRoleExtensions.TryGetRoleName`/`TryParseRoleName` используются также
  в `CurrentUser`, `SessionValidator`, `RolePermissions`/`PermissionChecker`
  и `UserAccountCreator`; сравнение имён ролей и разрешений — точное.

### Identity: Application и системные разрешения

- `Application/Authorization`:
  - `IdentityPermissions` — восемь констант: `Users.Read`
    (`identity.users.read`), `Users.Create` (`identity.users.create`),
    `Users.CreateAdmin` (`identity.users.create-admin`), `Users.Deactivate`
    (`identity.users.deactivate`), `Users.Activate`
    (`identity.users.activate`), `Users.ChangeRole`
    (`identity.users.change-role`), `Sessions.ReadOthers` (`identity.sessions.read-others`), `Sessions.RevokeOthers`
    (`identity.sessions.revoke-others`). Используются `Users.Create` и
    условно `Users.CreateAdmin`, а также оба права сессий. Остальные четыре зарезервированы и не
    проверяются.
  - `RolePermissions` — неизменяемая карта
    на приватном `FrozenSet<string>` с ordinal-сравнением и публичным `HasPermission`:
    `Admin` получает все известные разрешения, `User` — пустое множество;
    неизвестная роль, неизвестное/пустое/пробельное/неверного регистра
    разрешение дают `false` никому, включая `Admin`.
- `Application/Abstractions/Authentication`:
  - `ICurrentUser`: `Guid? UserId`, `Guid? SessionId`, `UserRole? Role`,
    `bool IsAuthenticated`.
  - `IPasswordVerifier`, `ISessionTokenService`, `ISessionIssuer`
    (`IssueAsync` → `SessionIssueResult` с `Issued(Token, ExpiresAtUtc)` и
    `CredentialsChanged`), `ISessionValidator` (`ValidateAsync` →
    `Task<Result<ValidatedSession, OperationError>>`) с
    `ValidatedSession(UserId, SessionId, Role)`.
- `Application/Abstractions/Persistence`: `IUserRepository`
  (`FindByEmailAsync`, `GetRoleNamesAsync`), `ISessionRepository` (только
  `AddAsync` и `FindByIdAsync`), `IIdentityUnitOfWork` (только
  `SaveChangesAsync`), `IUserProfileReader` (`GetByIdAsync`).
- `Application/Features/Setup`: `IInitialSetupService` с union-результатом.
- `Application/Features/ChangePassword`: `IChangePasswordService`.
- `Application/Abstractions/Services`: `IUserRegistrationService` со своими union-результатами.
- `Application/Sessions`: `SessionLifetime.Default` — 12 часов;
  `SessionTokenFormat` — 43 символа base64url без дополнения, `IsValid`.
- `Application/Users/Creation`: `UserAccountInput`,
  `UserCreationValidator<TCommand>`, `RegistrationConflict`,
  `RegistrationRoleUnavailable`.
- `Application/Users/Profiles`: `UserDto`,
  `UserProfileMapper`, `UserProfileViolation`.
- `Application/Features`: `Setup`, `Register`, `CreateUser`, `Login`,
  `GetCurrentUser`; обработчики остаются небольшими и возвращают только
  бизнес-результат, без FluentValidation и без универсальных проверок
  авторизации. Внешние контракты:
  `IPipeline<SetupCommand, Result<SetupResult, PipelineError>>`,
  `IPipeline<RegisterCommand, Result<RegisterResult, PipelineError>>`,
  `IPipeline<CreateUserCommand, Result<CreateUserResult, PipelineError>>`,
  `IPipeline<LoginCommand, Result<LoginResult, PipelineError>>`,
  `IPipeline<GetCurrentUserQuery, Result<GetCurrentUserResult, PipelineError>>`.
  Атрибуты: `SetupCommand`, `RegisterCommand`, `LoginCommand` —
  `[AllowAnonymous]`; `GetCurrentUserQuery` — `[RequireAuthentication]`;
  `CreateUserCommand` — `[RequirePermission(IdentityPermissions.Users.Create)]`.
- `CreateUserCommandHandler` зависит от `IUserRegistrationService`,
  `ICurrentUser`, `IPermissionChecker`, `TimeProvider`. После `null`-команды и
  отмены без `UserId`/`Guid.Empty` возвращает бизнес-вариант
  `CreateUserResult.Unauthenticated` без порта; при `Role == Admin` без
  `HasPermission(Users.CreateAdmin)` — бизнес-вариант
  `CreateUserResult.Forbidden` до порта; для `Role == User` условие
  `CreateAdmin` не проверяется. Затем вызывает
  `CreateAsAdministratorAsync` и исчерпывающе переводит результат порта.
- `CreateUserResult.Unauthenticated`/`Forbidden` и
  `GetCurrentUserResult.Unauthenticated` сохранены как внутренние/поздние
  бизнес-отказы; они не смешиваются с `PipelineError`.
- `LoginCommandHandler` по-прежнему зависит от трёх портов:
  `IUserRepository`, `IPasswordVerifier`, `ISessionIssuer`; его логика не
  менялась. `GetCurrentUserQueryHandler` зависит от `ICurrentUser` и
  `IUserProfileReader` с `UserProfile`; без `UserId` возвращает бизнес-`Unauthenticated`,
  через стандартный конвейер неполный контекст раньше отклоняет
  `AuthorizationDecorator`.
- `Register`, `CreateUser` и `Setup` используют общие правила
  (`UserAccountInput`, `UserCreationValidator<TCommand>`), общий
  `UserProfileMapper` и `IUserRegistrationService`. Подробности — в
  [USE-CASES.md модуля](../src/Modules/Identity/docs/USE-CASES.md).

### Identity: Infrastructure

- `Infrastructure/Authorization`: `PermissionChecker` (`internal sealed`,
  scoped) — реализация `IPermissionChecker` только поверх `ICurrentUser` и
  `RolePermissions`; без БД, `HttpContext`, `UserManager` и кеша. Каждый
  вызов заново читает контекст; полный доверенный контекст требует
  `IsAuthenticated`, непустых `UserId`/`SessionId`, известной роли.
- `Infrastructure/Authentication`:
  - `IdentityClaimTypes`: `UserId = ClaimTypes.NameIdentifier`,
    `SessionId = "session_id"`, `Role = ClaimTypes.Role`.
  - `CurrentUser` (`internal`, scoped) — адаптер `ICurrentUser` над
    `IHttpContextAccessor`. Читает только основную аутентифицированную
    `ClaimsIdentity`, ровно один claim каждого типа; отсутствие/дублирование,
    повреждённый GUID, `Guid.Empty`, неизвестная или неверная по регистру
    роль дают `null`/`false`; `IsAuthenticated` истинно только при всех трёх
    корректных значениях. Без БД, cookie, setter-ов, методов инициализации и
    кеша. Дополнительные личности не используются.
- `Infrastructure/Sessions`:
  - `SessionIssuer` — без изменений T-0006: выпуск сессии в явной
    EF-транзакции с `FOR SHARE` по `security_stamp`, сравнением со снимком,
    вставкой и commit до выдачи `Issued`; при отказе/отмене/сбое
    отсоединяется только подготовленная сессия. В T-0013 смена пароля
    обновляет `security_stamp` и отзывает активные сессии в одной транзакции.
  - `SessionValidator` (`internal`, scoped) теперь одним EF LINQ-запросом с
    `AsNoTracking` читает `Sessions` (`INNER JOIN users`, `LEFT JOIN
    user_roles/roles`) и проецирует сессию, `OwnerIsActive` и исходные имена
    ролей. Действующей считается ровно одна строка (`Count == 1`) с
    известным точным именем роли, активным владельцем и
    `Session.IsActiveAt(now)`. Ноль строк, несколько ролей, отсутствующая,
    неизвестная или набранная в другом регистре роль, деактивация, отзыв или
    истечение дают единый `OperationError(identity.invalid_session,
    "Сессия недействительна.")`. `PasswordHash`, `SecurityStamp` и профиль не
    читаются. Успех — `ValidatedSession(UserId, SessionId, Role)`; роль
    читается из БД при каждой проверке, кеша нет.
  - `SessionTokenService` — без изменений: 32 случайных байта CSPRNG →
    base64url; SHA-256 в нижнем hex.
- `Infrastructure/Passwords`: `PasswordVerifier`,
  `DummyPasswordHash`/`DummyPasswordHashCache` — без изменений.
- `Infrastructure/Persistence` содержит миграцию `AddSetupCompletion`.
  Служебная таблица принадлежит Identity и не требует отдельной сущности EF.
- `Infrastructure/Registration`: `UserRegistrationService` —
  `RegisterAsync` и `CreateAsAdministratorAsync`. Транзакционная проверка
  `LockAndCheckAdministratorAsync` сохранена: `SELECT is_active ... FOR
  UPDATE` по вызывающему, затем `SELECT r.name ... JOIN ... FOR SHARE OF ur,
  r`; требуются активность и ровно одна роль с точным именем `Admin`, иначе
  бизнес-`Forbidden` без записи.
- `Infrastructure/Setup/InitialSetupService` проверяет секрет до транзакции.
  Под блокировкой `identity.users` он ставит отметку и вызывает `UserAccountCreator`.
- `Infrastructure/DependencyInjection/AddIdentityModule`:
  - прежние регистрации `IdentityDbContext`, `AddIdentityCore<User>` с
    `PasswordPolicy`/`UsernameRules`, роли и EF stores, порты, hosted-сервисы
    без изменений;
  - scoped `ICurrentUser → CurrentUser` и **новый scoped**
    `IPermissionChecker → PermissionChecker`;
  - конвейеры `Setup`, `Register`, `CreateUser`, `Login` —
    `AddValidatedCommandPipeline`, `GetCurrentUser` — `AddQueryPipeline`;
    scoped, внутренние handler-ы скрыты keyed-регистрацией; внешние типы —
    `IPipeline<TRequest, Result<TResult, PipelineError>>`;
  - регистрация без подмен проходит `ValidateOnBuild=true` и
    `ValidateScopes=true`; тестовая подмена портов работает.

### Документация

  [общая модель](AUTHORIZATION.md) с матрицами прав, схемой хранения,
  порядком фоновых проверок и открытым вопросом о `Restore__Scope`,
  реализованную и будущую, — будущая ресурсная модель и `Restore__Scope`),
  [Identity docs/AUTHORIZATION.md](../src/Modules/Identity/docs/AUTHORIZATION.md)
  (фактическая реализация Identity).
- Актуализированы `AGENTS.md`, `docs/CONVENTIONS.md`,
  `docs/ARCHITECTURE.md`, `docs/TESTING.md`, `docs/CODE-MAP.md`,
  `docs/GLOSSARY.md`, `docs/README.md`, `docs/DEVOPS.md` (примечание о
  `Restore__Scope`), `src/BuildingBlocks/README.md`,
  `src/Modules/Identity/README.md`, `src/tests/README.md` и
  документация Identity (`ARCHITECTURE`, `AUTHENTICATION`, `USE-CASES`,
  `DATA-MODEL`, `CLASS-MAP`, `TESTING`). В [ADR-0000](decisions/ADR-0000-current-solution.md),
  [ADR-0002](decisions/ADR-0002-identity-local-auth.md) и
  [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md) добавлены
  датированные дополнения от 2026-12-27; исторические разделы сохранены.
- После ревью конвейер проверяет точный тип запроса, архитектурный тест
  проверяет и вложенные варианты бизнес-результата. `PermissionChecker`
  читает утверждения один раз на каждую проверку. Для валидации сессии
  интеграционный тест проверяет один запрос с ограничением в две строки
  без полей профиля.

### Исторические ограничения этапа T-0006

- Нет регистрации по HTTP и JWT/Bearer.
- Ресурсной модели авторизации нет: проектные роли `Owner`/`Editor`/`Viewer`,
  несколько владельцев, `AdditionalProjectPermissions`,
  `project_member_permissions`, индивидуальные `document_permissions`,
  таблицы `projects.*`, `IProjectPermissionChecker`,
  `IDocumentPermissionChecker`, `[RequireProjectPermission]`,
  `[RequireDocumentPermission]` и Worker-проверки — только план в
  [AUTHORIZATION.md](AUTHORIZATION.md). Миграций и таблиц ресурсной модели нет.
- Нет производственных сценариев `Users.Read`, `Users.Deactivate`,
  `Users.Activate`, `Users.ChangeRole`. Четыре
  permissions зарезервированы, команд/атрибутов/проверок для них нет.
- Нет аудита, блокировки после неудачных попыток,
  очистки истёкших и отозванных сессий, защиты последнего
  администратора. При создании пользователя хеширование выполняет `UserManager`; вход
  проверяет пароль через `IPasswordVerifier`.
- Нет внешних декораторов `LoggingDecorator`, `MetricsDecorator`,
  `TransactionDecorator`; точки подключения — `decorate` и общий
  `IPipeline`, проверены только тестовыми двойниками.
- `Restore__Scope=company` — исторически согласованное значение по умолчанию
  (ADR-0000/ADR-0002); T-0006 настройку, схему конфигурации и поведение
  восстановления не менял, сценарий восстановления не реализован.
  Предложение `own_projects` с явными документными разрешениями **не
  согласовано**; до реализации восстановления нужно отдельное продуктовое
  решение.

## Что запланировано и ещё не сделано

- Эндпоинты самостоятельной регистрации и административного создания,
  обработка бизнес-отказов, конфликтов и аудит отказов без персональных данных.
- Добавить внутренние уведомления в WebUI.
- Подключить к HTTP просмотр сессий и отзыв на других устройствах.
  Добавить фоновую очистку истёкших и отозванных сессий.
- Блокировка после повторных отказов во входе и аудит действий
  Identity, защита последнего администратора.
- Производственные сценарии для четырёх зарезервированных permissions
  (`Users.Read`, `Users.Deactivate`, `Users.Activate`, `Users.ChangeRole`): команды, атрибуты, проверки, тесты, аудит.
- Реализация будущей ресурсной модели после отдельных продуктовых решений:
  проектные роли и матрица, несколько владельцев и защита последнего
  активного `Owner`, точечные проектные permissions и перечень делегируемых
  прав, индивидуальные документные permissions и семь уровней доступа,
  схема `projects.*` и миграции, владельческие проверки, Worker-контекст и
  повторная проверка при получении результата, аудит изменений прав.
- Отдельное продуктовое решение о `Restore__Scope` (`company` против
  предложения `own_projects`) до реализации восстановления.
- Внешние декораторы `LoggingDecorator`/`MetricsDecorator`.

## Риски и ограничения

- **Роль в claims может отставать от БД в пределах уже начатого запроса.**
  `SessionValidator` читает актуальную роль при каждой проверке сессии, но
  `CurrentUser`/`PermissionChecker` в рамках одного HTTP-запроса видят
  сформированные claims. Следующий запрос получит новую роль; критичные
  изменения полномочий (сейчас `CreateUser`) дополнительно проверяются в
  транзакции владельца (`LockAndCheckAdministratorAsync`). Для будущих
  критичных сценариев этот принцип обязателен; полагаться только на
  предварительную проверку нельзя.
- **Четыре разрешения зарезервированы и пока не используются.** Наличие их в
  карте `Admin` не означает реализованности операций; при добавлении команд
  нужны проверки, тесты и матрица.
- **Ограничения HTTP-слоя.** Регистрация и административное создание пока
  недоступны через `Web.Api`. Для существующих сессий проверены смена роли
  и отзыв при повторном обращении с тем же токеном.
- **Ресурсная модель не реализована.** Продуктовые правила (делегируемый
  перечень, связь `EditFindings`/`Approve` с исходными значениями,
  `DownloadOriginal`/`Restore`, судьба прямых документных разрешений при
  удалении участника) остаются открытыми; реализация не должна выдавать план
  за согласованное поведение.
- **`Restore__Scope` не урегулирован для замены.** Действует историческое
  `company`; предложение `own_projects` не согласовано. Реализация
  восстановления без нового продуктового решения недопустима.
- Внутри модуля самостоятельная регистрация доступна после настройки. После
  публикации по HTTP обязательны ограничение частоты запросов, подтверждение
  почты и аудит.
- Защиты последнего администратора нет (это системная роль, не путать с
  инвариантом последнего активного `Owner` будущего проекта, который тоже
  не реализован).
- Одновременные команды создания пользователей от одного администратора
  выполняются последовательно до завершения транзакции; разные
  администраторы не блокируют друг друга.
- Новые действия (самостоятельная регистрация, административное создание,
  вход) не аудируются; `Audit.Contracts` отсутствует.
- Истёкшие и отозванные сессии не очищаются фоновой задачей; утерянная cookie
  действует не дольше абсолютного TTL 12 часов и может быть отозвана в БД, но
  строки сессий накапливаются.
- `SuccessRehashNeeded` при входе не обновляет устаревший хеш; неявное
  обновление хеша при входе потребует отдельного решения и явной записи.
- Сброс пароля по ссылке использует тот же порядок блокировок,
  обновления версии и отзыва сессий, что и `ChangePasswordService`.

## Дальше

- Реализовать реальные оконные детекторы телефонов, адресов почты и ИНН и проверить их на синтетическом корпусе. Сам оконный путь, порог 250 000, стыки, суррогаты, отмена и fallback уже покрыты тестами с управляемыми двойниками; реальных продуктовых оконных детекторов по-прежнему нет.
- После запуска долгих бенчмарков T-0011 внести новые числа производительности; сейчас измерений T-0011 нет.

1. Предусмотреть фоновую очистку истёкших и отозванных сессий с
   согласованным сроком хранения.
2. Спроектировать аудит действий Identity и дополнительные ограничения
   попыток входа перед производственным запуском.
3. Подключить Anonymization к хосту после согласования HTTP-контрактов.
4. Отдельно согласовать и реализовать сценарии для зарезервированных
   permissions (`Users.Read`, `Deactivate`, `Activate`, `ChangeRole`), защиту последнего администратора,
   блокировку после неудачных попыток входа и аудит действий Identity.
5. Отдельной задачей и после продуктовых решений спроектировать и
   реализовать ресурсную модель по [AUTHORIZATION.md](AUTHORIZATION.md):
   проектные роли/владельцев/дополнительные и документные permissions,
   владельческие проверки и транзакционные инварианты, будущие контракты и
   Worker-проверки. До этого не создавать будущие типы и таблицы.
6. Отдельно принять продуктовое решение по `Restore__Scope` до реализации
   прямого восстановления; `company` остаётся действующим историческим
   значением по умолчанию.
7. При необходимости добавить первые внешние декораторы `LoggingDecorator` и
   `MetricsDecorator` через `decorate` (снаружи `AuthorizationDecorator`), не
   меняя обработчики и адаптеры.
8. При необходимости отдельно обсудить миграцию существующих записей с
   пустыми ФИО и замер/решение по Scrutor.

## Блокеры

Для реализованной системной авторизации блокеров нет.
HTTP-маршруты всех реализованных сценариев доступны. Аудит и фоновая
очистка сессий остаются отдельными задачами.
Для уведомлений о смене пароля новым пользователям
нужно подтвердить адрес через страницу подтверждения. Реализация ресурсной модели и
восстановления заблокирована до отдельных продуктовых решений (перечень
делегируемых прав, правила уровней доступа, судьба `Restore__Scope`,
инвариант владения).

## Заметки

- Временные проверочные проекты для `IPipeline` создавались только вне
  репозитория и в решение не входят.
- Тесты с PostgreSQL требуют Docker Desktop и образа `postgres:18`; быстрые
  проекты `BuildingBlocks.Tests`, `Identity.Tests` и `Anonymization.Tests`
  запускаются без Docker. В окружении 27.12.2026 Docker недоступен
  (`dockerDesktopLinuxEngine`), поэтому интеграционные тесты не запускались и
  не подтверждены; это не влияет на 1132 unit- и архитектурных теста.
- Бенчмарки `PersonNameRules` запускаются из
  `src/benchmarks/Anonymizer.Identity.Benchmarks` в конфигурации `Release`;
  команда и фактические результаты приведены в README проекта.
- Историческая заметка этапа T-0006: в той задаче менялись только
  документация, `AGENTS.md` и README/docs модулей. T-0011, напротив, изменил
  production-код, тесты и DI-регистрацию; его документация обновляется в той
  же ветке.

## История ветки (для контекста)

- На предыдущем этапе T-0006 в `BuildingBlocks` был внедрён единый
  `IPipeline` с `ValidationDecorator`, четырьмя адаптерами и внешним
  `Result<TResult, ValidationFailed>`; в Identity реализованы Setup,
  самостоятельная регистрация и административное создание пользователя с
  общими компонентами профиля и `UserRegistrationService` (см. дополнение
  в [ADR-0002](decisions/ADR-0002-identity-local-auth.md) и
  [ADR-0004](decisions/ADR-0004-cqrs-validation-pipeline.md)). На том этапе
  production-адаптеры входа/сессий ещё не были написаны,
  `LoginCommandHandler` зависел от шести портов, а `Application/Common` ещё
  существовал.
- Этап от 2026-12-26 завершил рефакторинг Identity: `Application/Common`
  удалён, `LoginCommandHandler` зависит от трёх портов, добавлены
  `SessionIssuer`, `SessionValidator`, `CurrentUser`, `PasswordVerifier`,
  репозитории и тонкая `IdentityUnitOfWork`, бенчмарки `PersonNameRules` и
  документация модуля. Исторические числа тестов того среза (423, 332, 56 и
  затем 563 = 35 + 428 + 100) относятся только к истории.
- Этап от 2026-12-27 (T-0006): системная авторизация. Коммиты `07cb303`
  (контракты авторизации и `PipelineError`), `347b9d4` (роль в сессии и
  `CurrentUser`), `e2af1f6` (permissions и `PermissionChecker`), затем
  Commit 4–5 (декоратор, единый результат, DI, атрибуты сценариев,
  условный `CreateAdmin`, тесты). Созданы
  [ADR-0005](decisions/ADR-0005-authorization-and-permissions.md) и
  документы авторизации. Исторические решения сохранены в ADR.
- Этап 2026-12-27 (T-0010): доменные примитивы, внутренние безупаковочные
  фабрики, оконный путь с `IWindowDetector`, `WindowScanner`,
  `WindowFindings`, `FindingNormalizer`, 64-битные ключи и синтетические
  замеры. Числа T-0010 сохранены как история своих ревизий.
- Этап 2026-12-27 (T-0011): `ScanText` переведён на общий конвейер.
  `ScanTextQuery : IQuery<ScannedTextDto>` с `[RequireAuthentication]`;
  handler без `IValidator` возвращает `Task<ScannedTextDto>`;
  `AddAnonymizationModule` публикует scoped
  `IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>`;
  локальные `ScanTextResult`, `Application/Common`, `ValidationFailed.From`
  удалены. Добавлены архитектурные, DI-, авторизационные, контрактные и
  сквозные тесты. После ревью R-01–R-06 усилены оконные сквозные проверки,
  граф метаданных handler-а, структурные типы DTO и защита от утечек,
  архитектурные сигнатуры и correctness benchmark-профилей; продуктовые
  Domain/Application/Infrastructure не менялись. См.
  [ADR-0006](decisions/ADR-0006-anonymization-application-pipeline.md).

### T-0019: подтверждение электронной почты

- Обычный пользователь (`User`) получает и использует сессию только после
  подтверждения email. Для `Admin` подтверждение не требуется.
- При настроенной доставке регистрация и административное создание обычного
  пользователя запрашивают письмо в транзакции создания учётной записи.
