# Карта классов

| Тип | Назначение |
|---|---|
| [EmailMessage](../Notifications/Domain/Emails/EmailMessage.cs) | Создание, проверки содержимого, регистрация успеха и отказа. Закрытый метод `RecordAttempt` проверяет сроки до изменения состояния. |
| [EmailMessageStatus](../Notifications/Domain/Emails/EmailMessageStatus.cs) | Ожидание, приём сервером или окончательный отказ. |
| [NotificationErrorCodes](../Notifications/Domain/Errors/NotificationErrorCodes.cs) | Стабильные коды отказов при создании письма и нарушении правил перехода. |
| [IEmailMessageRepository](../Notifications/Application/Abstractions/Persistence/IEmailMessageRepository.cs) | Метод `AddAsync` подготавливает новое письмо к сохранению. |
| [INotificationsUnitOfWork](../Notifications/Application/Abstractions/Persistence/INotificationsUnitOfWork.cs) | Метод `SaveChangesAsync` сохраняет изменения текущего контекста. Транзакцией входящего события управляет Inbox. |
| [`IEmailTemplateRenderer<TModel>`](../Notifications/Application/Abstractions/Templates/IEmailTemplateRenderer%601.cs) | Формирование содержимого по типизированной модели через `RenderAsync`. |
| [RenderedEmail](../Notifications/Application/Abstractions/Templates/IEmailTemplateRenderer%601.cs) | Тема и текст для создания письма. |
| [EmailDeliveryRequest](../Notifications/Application/Abstractions/Delivery/IEmailSender.cs) | Данные одной отправки без ссылки на изменяемую доменную сущность. |
| [IEmailSender и EmailSendResult](../Notifications/Application/Abstractions/Delivery/IEmailSender.cs) | Одна попытка отправки и три исхода с разными правилами повтора. |
| [EmailMessageTests](../../../tests/Anonymizer.Notifications.Tests/Domain/EmailMessageTests.cs) | Проверки доменных правил на синтетических данных. |
| [RenderedEmailTests](../../../tests/Anonymizer.Notifications.Tests/Application/Templates/RenderedEmailTests.cs) | Проверка полей шаблона и безопасного строкового представления. |
| [EmailDeliveryRequestTests](../../../tests/Anonymizer.Notifications.Tests/Application/Delivery/EmailDeliveryRequestTests.cs) | Поля запроса и отсутствие адреса и содержимого в строковом представлении. |
| [EmailSendResultTests](../../../tests/Anonymizer.Notifications.Tests/Application/Delivery/EmailSendResultTests.cs) | Три исхода отправки и сохранение причины отказа. |
