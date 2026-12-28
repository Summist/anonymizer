# Проверки домена уведомлений

Из корня рабочего дерева выполните команды по очереди. Запускайте тесты
после успешной сборки.

```powershell
dotnet build src/tests/Anonymizer.Notifications.Tests/Anonymizer.Notifications.Tests.csproj -c Debug --nologo -v:m
dotnet test src/tests/Anonymizer.Notifications.Tests/Anonymizer.Notifications.Tests.csproj --no-build -v:q
```

[Тесты письма](../../../tests/Anonymizer.Notifications.Tests/Domain/EmailMessageTests.cs)
используют фиксированное время и синтетические адреса. Проверяются размеры
полей на границе и за ней, заголовки, безопасные отказы, приведение к UTC,
первая отправка, повтор точно в срок, запрет ранней попытки и неизменность
обоих окончательных состояний.

Внешние службы не требуются. Квитанции Inbox, конкурентная отправка,
восстановление после сбоя и доставка в Mailpit относятся к будущим
интеграционным проверкам.
