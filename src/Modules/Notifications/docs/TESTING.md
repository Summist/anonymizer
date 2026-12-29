# Проверки модуля уведомлений

Из корня рабочего дерева выполните команды по очереди. Запускайте тесты
после успешной сборки.

```powershell
dotnet build src/tests/Anonymizer.Notifications.Tests/Anonymizer.Notifications.Tests.csproj -c Debug --nologo -v:m
dotnet test src/tests/Anonymizer.Notifications.Tests/Anonymizer.Notifications.Tests.csproj --no-build -v:q
```

[Тесты письма](../../../tests/Anonymizer.Notifications.Tests/Domain/EmailMessageTests.cs)
используют фиксированное время и синтетические адреса. Проверяются размеры
текста и HTML на границе и за ней, заголовки, безопасные отказы, приведение к UTC,
первая отправка, повтор точно в срок, запрет ранней попытки и неизменность
обоих окончательных состояний.

Пять прикладных проверок охватывают [результат шаблона](../../../tests/Anonymizer.Notifications.Tests/Application/Emails/RenderedEmailTests.cs),
[данные отправителя](../../../tests/Anonymizer.Notifications.Tests/Application/Emails/EmailDeliveryRequestTests.cs)
и [три исхода отправки](../../../tests/Anonymizer.Notifications.Tests/Application/Emails/EmailSendResultTests.cs).
Тесты проверяют сохранение полей, сокрытие содержимого при вызове `ToString()`
и передачу `OperationError` в обоих вариантах отказа.

[Проверки шаблонов](../../../tests/Anonymizer.Notifications.Tests/Infrastructure/Emails/EmailTemplateTests.cs)
запускают три скомпилированные страницы через контейнер зависимостей.
Проверяются однократное применение макета, соответствие текста и разметки,
экранирование имени, время в UTC, адреса и кодирование ссылок, ошибки
модели и настроек, отмена и изоляция параллельных вызовов. Обе версии
проходят через домен до запроса отправителю.

Внешние службы не требуются. Сигнатуры интерфейсов проверяются сборкой.
Когда появится прикладной сценарий, его тесты должны проверить вызов
`AddAsync` до `SaveChangesAsync`, передачу токена отмены и прекращение
операции при ошибке добавления. Совместный откат письма и квитанции Inbox,
конкурентная отправка, восстановление после сбоя и доставка в Mailpit
относятся к будущим интеграционным проверкам.
