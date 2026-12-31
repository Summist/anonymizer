# Карта классов

| Тип | Назначение |
|---|---|
| [EmailActionInboxHandler](../Notifications/Infrastructure/Inbox/EmailActionInboxHandler.cs) | Запись задания со ссылкой вместе с квитанцией. |
| [EmailActionRenderer](../Notifications/Application/Features/EmailDelivery/EmailActionRenderer.cs) | Получение действующей ссылки, выбор шаблона и подготовка к передаче. |
| [EmailDeliveryWorker](../Notifications/Infrastructure/Workers/EmailDeliveryWorker.cs) | Запускает [общий цикл](../../../Infrastructure/Anonymizer.Infrastructure/Queues/QueuePolling.cs) с обработчиком одного письма. |
| [EmailCleanupOptions](../Notifications/Infrastructure/Workers/EmailCleanupOptions.cs) | Сроки хранения, интервал и размер пачки. Проверяет настройки при включении очистки. |
| [EmailCleanupWorker](../Notifications/Infrastructure/Workers/EmailCleanupWorker.cs) | Периодическое удаление завершённых писем с отдельным лимитом на каждый статус. |
| [EmailMessageCleanup](../Notifications/Infrastructure/Persistence/EmailMessageCleanup.cs) | Удаление одной пачки по статусу и времени завершения. |
| [EmailDeliveryMetrics](../Notifications/Infrastructure/Workers/EmailDeliveryMetrics.cs) | Измерения сохранённых попыток, публикация снимка и журнал отказов. |
| [EmailQueueSnapshot](../Notifications/Application/Abstractions/Persistence/IEmailDeliveryStore.cs) | Число незавершённых, готовых и арендованных писем и время создания старейшего. |
| [EmailDeliveryProcessor](../Notifications/Application/Features/EmailDelivery/EmailDeliveryProcessor.cs) | Одна попытка отправки, ограничение времени и переход состояния. |
| [IEmailDeliveryStore](../Notifications/Application/Abstractions/Persistence/IEmailDeliveryStore.cs) и [EmailDeliveryStore](../Notifications/Infrastructure/Persistence/Repositories/EmailDeliveryStore.cs) | Чтение снимка, выдача письма на минуту, проверка аренды и возврат состояния после фиксации. |
| [SmtpEmailSender](../Notifications/Infrastructure/Emails/Smtp/SmtpEmailSender.cs) и [SmtpOptions](../Notifications/Infrastructure/Emails/Smtp/SmtpOptions.cs) | Подключение, безопасные настройки, обе версии письма и результат одной попытки. |
| [EmailMessage](../Notifications/Domain/Emails/EmailMessage.cs) | Создание, проверки содержимого, регистрация успеха и отказа. Закрытый метод `RecordAttempt` проверяет сроки до изменения состояния. |
| [EmailMessageStatus](../Notifications/Domain/Emails/EmailMessageStatus.cs) | Ожидание, приём сервером или окончательный отказ. |
| [NotificationErrorCodes](../Notifications/Domain/Errors/NotificationErrorCodes.cs) | Стабильные коды отказов при создании письма и нарушении правил перехода. |
| [IEmailMessageRepository](../Notifications/Application/Abstractions/Persistence/IEmailMessageRepository.cs) | Метод `AddAsync` подготавливает новое письмо к сохранению. |
| [INotificationsUnitOfWork](../Notifications/Application/Abstractions/Persistence/INotificationsUnitOfWork.cs) | Метод `SaveChangesAsync` сохраняет изменения текущего контекста. Транзакцией входящего события управляет Inbox. |
| [`IEmailTemplateRenderer<TModel>`](../Notifications/Application/Abstractions/Emails/IEmailTemplateRenderer%601.cs) | Формирование содержимого по типизированной модели через `RenderAsync`. |
| [RenderedEmail](../Notifications/Application/Abstractions/Emails/IEmailTemplateRenderer%601.cs) | Тема, текст и необязательная разметка для создания письма. |
| [EmailDeliveryRequest](../Notifications/Application/Abstractions/Emails/IEmailSender.cs) | Данные одной отправки без ссылки на изменяемую доменную сущность. |
| [IEmailSender и EmailSendResult](../Notifications/Application/Abstractions/Emails/IEmailSender.cs) | Одна попытка отправки и три исхода с разными правилами повтора. |
| [EmailConfirmationEmailModel](../Notifications/Application/Features/EmailConfirmation/EmailConfirmationEmailModel.cs) | Подтверждение почты. [Разметка](../Notifications/Infrastructure/Emails/Templates/Identity/EmailConfirmation.cshtml) и [EmailConfirmationEmail](../Notifications/Infrastructure/Emails/Templates/Identity/EmailConfirmation.cshtml.cs) с темой и текстом. |
| [PasswordChangedEmailModel](../Notifications/Application/Features/PasswordChanged/PasswordChangedEmailModel.cs) | Смена пароля. [Разметка](../Notifications/Infrastructure/Emails/Templates/Identity/PasswordChanged.cshtml) и [PasswordChangedEmail](../Notifications/Infrastructure/Emails/Templates/Identity/PasswordChanged.cshtml.cs) с темой и текстом. |
| [PasswordResetEmailModel](../Notifications/Application/Features/PasswordReset/PasswordResetEmailModel.cs) | Сброс пароля. [Разметка](../Notifications/Infrastructure/Emails/Templates/Identity/PasswordReset.cshtml) и [PasswordResetEmail](../Notifications/Infrastructure/Emails/Templates/Identity/PasswordReset.cshtml.cs) с темой и текстом. |
| [NotificationEmailServiceCollectionExtensions](../Notifications/Infrastructure/DependencyInjection/NotificationEmailServiceCollectionExtensions.cs) | Проверка адресов действий и регистрация типизированных шаблонов. |
| [`EmailPage<TModel>`](../Notifications/Infrastructure/Emails/Rendering/EmailPage%601.cs) | Подготовка приветствия, времени и ссылки. |
| [`RazorEmailTemplateRenderer<TModel>`](../Notifications/Infrastructure/Emails/Rendering/RazorEmailTemplateRenderer%601.cs) | Выполнение страницы письма и [общего макета](../Notifications/Infrastructure/Emails/Templates/Shared/_Layout.cshtml). |
| [EmailTemplateTests](../../../tests/Anonymizer.Notifications.Tests/Infrastructure/Emails/EmailTemplateTests.cs) | Согласованность версий, экранирование, адреса действий, отмена и параллельные вызовы. |
| [EmailMessageTests](../../../tests/Anonymizer.Notifications.Tests/Domain/EmailMessageTests.cs) | Проверки доменных правил на синтетических данных. |
| [RenderedEmailTests](../../../tests/Anonymizer.Notifications.Tests/Application/Emails/RenderedEmailTests.cs) | Проверка полей шаблона и безопасного строкового представления. |
| [EmailDeliveryRequestTests](../../../tests/Anonymizer.Notifications.Tests/Application/Emails/EmailDeliveryRequestTests.cs) | Поля запроса и отсутствие адреса и содержимого в строковом представлении. |
| [EmailSendResultTests](../../../tests/Anonymizer.Notifications.Tests/Application/Emails/EmailSendResultTests.cs) | Три исхода отправки и сохранение причины отказа. |
| [NotificationsServiceCollectionExtensions](../Notifications/Infrastructure/DependencyInjection/NotificationsServiceCollectionExtensions.cs) | Подключение хранилища и подписки на событие смены пароля. |
| [PasswordChangedInboxHandler](../Notifications/Infrastructure/Inbox/PasswordChangedInboxHandler.cs) | Присоединение контекста к транзакции Inbox и обработка отказа. |
| [PasswordChangedEventHandler](../Notifications/Application/Features/PasswordChanged/PasswordChangedEventHandler.cs) | Чтение [получателя](../../Identity/Contracts/Users/IUserEmailRecipientReader.cs), формирование письма и постановка в очередь. |
| [NotificationsDbContext](../Notifications/Infrastructure/Persistence/NotificationsDbContext.cs) | [Конфигурации таблиц](../Notifications/Infrastructure/Persistence/Configurations), [фабрика для миграций](../Notifications/Infrastructure/Persistence/NotificationsDbContextFactory.cs) и [миграции](../Notifications/Infrastructure/Persistence/Migrations). |
| [EmailMessageRepository](../Notifications/Infrastructure/Persistence/Repositories/EmailMessageRepository.cs) и [NotificationsUnitOfWork](../Notifications/Infrastructure/Persistence/NotificationsUnitOfWork.cs) | Добавление письма в контекст и сохранение изменений. |
| [PasswordChangedEventHandlerTests](../../../tests/Anonymizer.Notifications.Tests/Application/Features/PasswordChangedEventHandlerTests.cs) | Сценарий приёма события без базы. |
| [Интеграционные тесты](../../../tests/Anonymizer.Integration.Tests/Notifications) | Миграция, доставка события, повтор и откат на PostgreSQL. |
