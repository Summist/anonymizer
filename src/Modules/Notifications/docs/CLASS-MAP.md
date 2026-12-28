# Карта классов

| Тип | Назначение |
|---|---|
| [EmailMessage](../Notifications/Domain/Emails/EmailMessage.cs) | Создание, проверки содержимого, регистрация успеха и отказа. Закрытый метод `RecordAttempt` проверяет сроки до изменения состояния. |
| [EmailMessageStatus](../Notifications/Domain/Emails/EmailMessageStatus.cs) | Ожидание, приём сервером или окончательный отказ. |
| [NotificationErrorCodes](../Notifications/Domain/Errors/NotificationErrorCodes.cs) | Стабильные коды отказов при создании письма и нарушении правил перехода. |
| [EmailMessageTests](../../../tests/Anonymizer.Notifications.Tests/Domain/EmailMessageTests.cs) | Проверки доменных правил на синтетических данных. |
