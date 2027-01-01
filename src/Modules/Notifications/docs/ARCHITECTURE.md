# Архитектура уведомлений

## Реализовано

В [проекте модуля](../Notifications/Anonymizer.Notifications.csproj) есть
слои `Domain`, `Application` и `Infrastructure`. Как и в [Identity](../../Identity/docs/ARCHITECTURE.md),
фабрика и методы сущности отвечают за её допустимые состояния. Ожидаемые
отказы возвращаются через `Result<EmailMessage, OperationError>` из
`BuildingBlocks`. Для приёма событий используются `Anonymizer.Identity.Contracts`
и общая инфраструктура `Anonymizer.Infrastructure`. Для сборки
шаблонов проект использует `Microsoft.NET.Sdk.Razor` и общую платформу
`Microsoft.AspNetCore.App`. Она также нужна в среде запуска обработчика.

Проверка адреса через `MailAddress.TryCreate` разбирает строку локально.
Она не проверяет существование ящика. Домен получает время от вызывающего кода
и не открывает сетевых соединений.

## Границы модуля

Identity сохраняет [PasswordChanged](../../Identity/Contracts/Events/PasswordChanged.cs)
в своём Outbox и объявляет соответствие имени `identity.password-changed.v1`
типу события. Сериализатор читает данные из очереди, а диспетчер запрашивает
все реализации `IIntegrationEventHandler<PasswordChanged>` в текущей области.

[AddNotificationsModule](../Notifications/Infrastructure/DependencyInjection/NotificationsServiceCollectionExtensions.cs)
подключает [PostgresInboxEventHandler](../../../Infrastructure/Anonymizer.Infrastructure/Inbox/PostgresInboxEventHandler%601.cs)
для получателя `notifications.password-changed.v1`. Имя получателя хранится
в квитанции и должно оставаться стабильным. Подписчик получает типизированное
событие. Разбирать JSON и читать таблицы Identity ему не требуется.

[Прикладной обработчик](../Notifications/Application/Features/PasswordChanged/PasswordChangedEventHandler.cs)
получает текущие адрес и имя через [IUserEmailRecipientReader](../../Identity/Contracts/Users/IUserEmailRecipientReader.cs).
Контракт реализован в Identity. Если к моменту обработки адрес не подтверждён
или пользователь отсутствует, фиксируется только квитанция. В противном случае
обработчик формирует письмо и ставит его в очередь. Публичных операций
Notifications пока нет. В журнал нельзя выводить адрес, содержимое письма или секреты.

## Шаблоны Razor

[Регистрация](../Notifications/Infrastructure/DependencyInjection/NotificationEmailServiceCollectionExtensions.cs)
связывает три типа моделей с реализациями `IEmailTemplateRenderer<TModel>`.
Модели находятся в [Application/Features](../Notifications/Application/Features)
по папкам сценариев. Прикладные интерфейсы сгруппированы по каналу
в [Abstractions/Emails](../Notifications/Application/Abstractions/Emails).
Группа [Templates/Identity](../Notifications/Infrastructure/Emails/Templates/Identity/) принадлежит Notifications.
Зависимость от проекта Identity для формирования письма не нужна.

У каждого письма есть страница `.cshtml` и её базовый класс в парном
файле `.cshtml.cs`. Например, [разметка сброса пароля](../Notifications/Infrastructure/Emails/Templates/Identity/PasswordReset.cshtml)
использует те же фразы и адрес действия, что и [текстовая версия](../Notifications/Infrastructure/Emails/Templates/Identity/PasswordReset.cshtml.cs).
[EmailPage<TModel>](../Notifications/Infrastructure/Emails/Rendering/EmailPage%601.cs) проверяет имя и
одноразовое значение, формирует ссылку и выводит время в UTC.

[Рендерер](../Notifications/Infrastructure/Emails/Rendering/RazorEmailTemplateRenderer%601.cs)
создаёт страницу для одного вызова, выполняет её и передаёт полученную
разметку в [общий макет](../Notifications/Infrastructure/Emails/Templates/Shared/_Layout.cshtml)
через `BodyContent`. Только результат выполнения страницы передаётся как
готовая разметка. Razor экранирует подставленные значения. Макет выводит
тему, предварительный просмотр и результат `RenderBody()`. Одна подпись
используется в обеих версиях.

В шапке общего макета знак Anonymizer собран из трёх элементов HTML с
встроенными стилями. Название сервиса остаётся текстом, даже если почтовая
программа игнорирует наклон и обрезку фигур. Внешние изображения и шрифты
не загружаются. Кнопка есть только в письмах с одноразовой ссылкой.

Для просмотра в браузере есть статические примеры с вымышленными данными и
отключёнными ссылками. Это [подтверждение почты](../../../../frontend/public/emails/confirmation.html),
[сброс пароля](../../../../frontend/public/emails/password-reset.html) и
[уведомление о смене пароля](../../../../frontend/public/emails/password-changed.html).
При правках макета сверяйте примеры с разметкой Razor. При отправке писем эти
файлы не используются.

Шаблоны компилируются при сборке. Обработчики тегов MVC отключены.
Для формирования письма не нужны веб-сервер, текущий HTTP-запрос или
файлы на диске. При переносе страниц нужно обновить псевдонимы типов
в регистрации, при переносе макета — в рендерере.

**Одноразовые ссылки.** Хост должен передавать доверенные адреса действий из
конфигурации. На этапе регистрации проверяются абсолютный адрес HTTPS,
отсутствие учётных данных, строки запроса и фрагмента. Проверка формата
не проверяет принадлежность домена. Данные запроса пользователя нельзя
использовать для выбора узла. Шаблон добавляет фрагмент `#token=…`, кодируя
значение только один раз. Токен и срок передаёт вызывающая сторона.

Для событий `identity.email-confirmation-requested.v1` и `identity.password-reset-requested.v1` зарегистрированы потребители
`notifications.email-confirmation-requested.v1` и `notifications.password-reset-requested.v1`. Общий обработчик сохраняет задание. Квитанция и задание фиксируются
вместе. После захвата задания [EmailActionRenderer](../Notifications/Application/Features/EmailDelivery/EmailActionRenderer.cs)
запрашивает у [IEmailActionService](../../Identity/Contracts/Users/IEmailActionService.cs)
данные для текущей попытки. Ссылка попадает в текст и HTML только в памяти.
При повторе выпуск разрешён лишь для действующего запроса. Без настройки
страниц хост не захватывает такие задания.

## Формирование и отправка

В `Application/Abstractions/Emails` объявлены два отдельных интерфейса. Первые два шага выполняет
обработчик события, следующие два выполняют обработчик очереди писем и клиент SMTP.

1. [`IEmailTemplateRenderer<TModel>`](../Notifications/Application/Abstractions/Emails/IEmailTemplateRenderer%601.cs)
   принимает типизированную модель и токен отмены. Метод `RenderAsync` возвращает
   [RenderedEmail](../Notifications/Application/Abstractions/Emails/IEmailTemplateRenderer%601.cs)
   с темой, обычным текстом и HTML. Адрес определяет вызывающий сценарий.
2. Сценарий передаёт адрес, тему, текст, время создания и разметку в `EmailMessage.Create`.
   Домен проверяет данные до постановки письма в очередь.
3. Когда наступает срок отправки, обработчик очереди формирует
   [EmailDeliveryRequest](../Notifications/Application/Abstractions/Emails/IEmailSender.cs)
   из идентификатора письма, адреса, темы и двух версий. Повтор использует тот же
   идентификатор и уже сохранённое содержимое.
4. [IEmailSender.SendAsync](../Notifications/Application/Abstractions/Emails/IEmailSender.cs)
   выполняет одну попытку с ограничением времени и поддержкой отмены.
   Отправитель получает только данные письма. Управление состоянием
   `EmailMessage` остаётся у обработчика очереди.

| Вариант `EmailSendResult` | Действие обработчика очереди |
|---|---|
| `Sent` | Вызвать `MarkAsSent`. Сервер принял письмо. |
| `TransientFailure` | Проверить лимит попыток. Вызвать `RegisterFailure` со сроком повтора или с `null`, если попытки исчерпаны. |
| `PermanentFailure` | Вызвать `RegisterFailure` с `null`. Повторов больше нет. |

Оба отказа содержат `OperationError` с безопасным сообщением. Отмена и
непредвиденные технические сбои передаются исключениями. [SmtpEmailSender](../Notifications/Infrastructure/Emails/Smtp/SmtpEmailSender.cs)
использует MailKit и создаёт отдельное соединение на попытку. Если есть
разметка, клиент формирует одно письмо `multipart/alternative` с частями `text/plain`
и `text/html` в этом порядке. Идентификатор сообщения строится из идентификатора
письма и домена отправителя. Ожидание ограничено общим сроком от 1 до 45 секунд.
`StartTls` требует перехода к защищённому соединению, `SslOnConnect` включает
защиту при подключении. `None` разрешён только при разработке без учётных данных.
Ошибки сети, таймаут и ответы 4xx допускают повтор. Отказ 5xx для адресата
или содержимого окончательный. Ошибки аутентификации не являются отказом адресату.

Метод `ToString()` у `RenderedEmail` возвращает только имя типа, а у
`EmailDeliveryRequest` также показывает идентификатор письма. При сериализации
поля остаются доступны. Нельзя передавать эти объекты целиком в журналы.

## Сохранение письма

В `Application/Abstractions/Persistence` объявлены два интерфейса.
[PasswordChangedInboxHandler](../Notifications/Infrastructure/Inbox/PasswordChangedInboxHandler.cs)
создаёт отдельный контекст на каждую доставку и присоединяет его к открытому
соединению и транзакции процессора Inbox.

1. [IEmailMessageRepository.AddAsync](../Notifications/Application/Abstractions/Persistence/IEmailMessageRepository.cs)
   принимает созданное письмо и добавляет его в текущий контекст.
2. [INotificationsUnitOfWork.SaveChangesAsync](../Notifications/Application/Abstractions/Persistence/INotificationsUnitOfWork.cs)
   записывает подготовленные изменения. Обе реализации работают
   с одним контекстом в пределах операции.
3. При приёме события процессор Inbox обновляет квитанцию и фиксирует
   транзакцию. Если после сохранения письма обновление квитанции завершится
   ошибкой, обе записи откатываются.

Оба метода принимают `CancellationToken`. Отмена и технические сбои
передаются вызывающему коду через исключения. Доменный отказ обработчик
возвращает как `OperationError`. Адаптер прерывает обработку исключением
с безопасным кодом, чтобы Inbox откатил квитанцию, а Outbox применил политику повторов.

## Аутентификация и авторизация

Внешних команд, запросов, разрешений и маршрутов пока нет. Создание объекта
в памяти не даёт права отправить письмо. Проверка личности, выпуск и погашение
одноразовых токенов остаются ответственностью Identity. Будущие внешние
операции подчиняются [общим правилам доступа](../../../../docs/AUTHORIZATION.md).

## Интеграция

По [ADR-0007](../../../../docs/decisions/ADR-0007-transactional-messaging.md)
получатель фиксирует письмо и квитанцию независимо от транзакции издателя.
[Хост](../../../Hosts/Anonymizer.Web.Api/Program.cs) всегда регистрирует Identity
и общий сериализатор. При `Notifications:Enabled=true` он подключает
Notifications и запускает обработку исходящих событий и отправку писем.
По умолчанию доставка выключена. Миграции применяются отдельно.

При [явном включении очистки](../../../Hosts/Anonymizer.Web.Api/README.md#очистка-почтовой-очереди)
хост дополнительно запускает `EmailCleanupWorker`. Эта служба выполняет
первый проход при запуске, затем ждёт очередного сигнала `PeriodicTimer`.
У отправки и очистки независимые циклы. Служба использует `TimeProvider`
для вычисления обеих границ хранения на начало прохода. Каждая пачка
удаляется одним запросом в собственном контексте уведомлений.
[Правила отбора](DATA-MODEL.md#сроки-хранения) исключают ожидающие письма.

Для будущих уведомлений в браузере предлагаем хранить состояние прочтения
отдельно от результатов отправки писем. Хаб SignalR в `Web.Api` сможет
сообщать клиенту о новых записях. [Прогресс заданий](../../../../docs/ARCHITECTURE.md#фоновые-задания-и-прогресс)
остаётся у владельца задания.

## Обработка очереди

[QueuePolling](../../../Infrastructure/Anonymizer.Infrastructure/Queues/QueuePolling.cs)
задаёт общий цикл опроса для исходящих событий и писем. Для каждой попытки
открывается отдельная область зависимостей. Пустая выборка или ошибка
завершает текущую пачку. Обе службы обрабатывают до десяти записей за цикл
и делают секундную паузу после пачки. Метрики Outbox относятся только к событиям.

[Показатели почтовой очереди](../../../../docs/OBSERVABILITY.md#почтовая-очередь)
публикует `EmailDeliveryMetrics`. Общий [QueueMetrics](../../../Infrastructure/Anonymizer.Infrastructure/Queues/QueueMetrics.cs)
ограничивает частоту и длительность чтения снимка. Перед пачкой воркер
запрашивает у хранилища число незавершённых, доступных и арендованных
писем и время создания старейшего письма. Запрос выполняется отдельно
от отправки, только при наличии подписчика на состояние очереди.

После фиксации транзакции хранилище возвращает процессору состояние письма.
По нему воркер учитывает исход и длительность попытки. Потеря аренды
и откат не дают подтверждённого результата. Отказ на последней попытке
учитывается как окончательный, даже если сервер предложил повторить отправку.

```mermaid
sequenceDiagram
    participant Source as Identity
    participant Outbox as Outbox издателя
    participant Inbox as Inbox получателя
    participant Queue as Очередь писем
    participant Worker as Обработчик писем
    participant SMTP as Почтовый сервер
    Source->>Outbox: Сохранить событие вместе с изменениями издателя
    Outbox->>Inbox: Доставить событие с постоянным идентификатором
    alt У события уже есть квитанция
        Inbox-->>Outbox: Подтвердить повтор без нового письма
    else Первая обработка
        Inbox->>Source: Запросить получателя по UserId
        alt Есть подтверждённый адрес
            Inbox->>Queue: Сохранить письмо и квитанцию одной транзакцией
        else Нет получателя
            Inbox->>Inbox: Сохранить только квитанцию
        end
        Inbox-->>Outbox: Подтвердить обработку после фиксации
    end
    Worker->>Queue: Захватить доступное письмо и завершить транзакцию
    Worker->>SMTP: Отправить письмо с ограничением времени
    SMTP-->>Worker: Вернуть результат попытки
    Worker->>Queue: Сохранить результат при действующей аренде
```

### Сбои и восстановление

- Повтор исходного события находит сохранённую квитанцию. Второе письмо
  в очередь не добавляется.
- [Обработчик отправки](../Notifications/Application/Features/EmailDelivery/EmailDeliveryProcessor.cs)
  использует [аренду письма](DATA-MODEL.md#аренда-письма). Сетевой вызов
  выполняется вне обеих транзакций. После сбоя процесса истёкшая аренда
  допускает следующий захват. Старый ключ перестаёт действовать.
- Если почтовый сервер принял письмо, но подтверждение потеряно или запись
  результата не удалась, возможен дубль. Стабильный заголовок `Message-Id`
  помогает сопоставить попытки и не гарантирует устранение дублей.
- Для срока повтора обе очереди используют [RetryDelay](../../../BuildingBlocks/Anonymizer.BuildingBlocks/Timing/RetryDelay.cs).
  [Пределы отправки писем](USE-CASES.md#учёт-попыток) определяет Notifications.
  Фоновая служба регистрирует тип технического исключения без его текста.
