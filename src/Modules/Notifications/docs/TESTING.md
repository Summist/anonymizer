# Проверки модуля уведомлений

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

Пять прикладных проверок охватывают [результат шаблона](../../../tests/Anonymizer.Notifications.Tests/Application/Templates/RenderedEmailTests.cs),
[данные отправителя](../../../tests/Anonymizer.Notifications.Tests/Application/Delivery/EmailDeliveryRequestTests.cs)
и [три исхода отправки](../../../tests/Anonymizer.Notifications.Tests/Application/Delivery/EmailSendResultTests.cs).
Тесты проверяют сохранение полей, сокрытие содержимого при вызове `ToString()`
и передачу `OperationError` в обоих вариантах отказа.

Внешние службы не требуются. Сигнатуры интерфейсов проверяются сборкой.
Когда появится прикладной сценарий, его тесты должны проверить вызов
`AddAsync` до `SaveChangesAsync`, передачу токена отмены и прекращение
операции при ошибке добавления. Совместный откат письма и квитанции Inbox,
конкурентная отправка, восстановление после сбоя и доставка в Mailpit
относятся к будущим интеграционным проверкам.
