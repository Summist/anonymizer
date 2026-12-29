# Карта классов

| Тип | Назначение |
|---|---|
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
