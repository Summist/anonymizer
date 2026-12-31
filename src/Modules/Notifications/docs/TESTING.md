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

[Проверки обработчика](../../../tests/Anonymizer.Notifications.Tests/Application/Features/PasswordChangedEventHandlerTests.cs)
проверяют получение адреса, подготовку модели, порядок добавления и сохранения,
пропуск, отказ домена, сбой записи и отмену. Внешние службы для них не нужны.

[Тесты обработки очереди](../../../tests/Anonymizer.Notifications.Tests/Application/Features/EmailDeliveryProcessorTests.cs)
проверяют пустую очередь, успешный повтор, исчерпание попыток, окончательный
отказ, техническую ошибку и отмену. При потере аренды или сбое фиксации
проверяется отсутствие измерения, даже если сервер принял письмо.

[Тесты транспорта](../../../tests/Anonymizer.Notifications.Tests/Infrastructure/Emails/SmtpEmailSenderTests.cs)
проверяют ограничения настроек, ответы 450 и 550, таймаут и отмену.
[Интеграционный тест Mailpit](../../../tests/Anonymizer.Integration.Tests/Notifications/SmtpEmailSenderTests.cs)
запускает отдельный контейнер, передаёт письмо через SMTP и сверяет адреса,
идентификатор, тему, текст и HTML через интерфейс чтения Mailpit.

## Проверки на PostgreSQL

Для интеграционных тестов нужны Docker, `postgres:18` и Mailpit из локального стенда.
Тесты запускают собственные контейнеры с динамическими портами.
Тесты применяют миграции к одноразовым базам.

```powershell
dotnet build src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj -c Debug --nologo -v:m
dotnet test src/tests/Anonymizer.Integration.Tests/Anonymizer.Integration.Tests.csproj --no-build -v:q --filter 'FullyQualifiedName~Tests.Notifications|FullyQualifiedName~UserEmailRecipientReaderTests'
```

- [Проверка хоста](../../../tests/Anonymizer.Integration.Tests/Notifications/EmailDeliveryWorkerTests.cs)
  проверяет выключенный режим и доставку от смены пароля до Mailpit без ручного
  вызова процессоров, публикацию четырёх показателей очереди и одной успешной
  попытки с её длительностью. Для одноразовых ссылок проверяются запрос, доставка
  обеих версий в Mailpit, отсутствие секретов в очереди, отказ при повторном
  подтверждении и слабом пароле, вход после сброса и ограничение частоты.
  Сценарий `Host_Register_DeliversConfirmationToNewUser` запускает команду
  регистрации через конвейер хоста, получает письмо в Mailpit и подтверждает
  адрес нового пользователя по ссылке из письма.
  В `Host_Restart_ConsumesExistingConfirmationOnce` первый хост отправляет
  письмо в Mailpit и останавливается. Второй хост открывает тот же каталог
  ключей и принимает ссылку один раз. [Проверки ключей](../../../tests/Anonymizer.Integration.Tests/WebApiDataProtectionTests.cs)
  отдельно охватывают изоляцию каталогов и защиту сертификатом.
  Тесты экземпляров воркера Identity объединены в одну
  коллекцию, поскольку слушатель метрик видит все экземпляры внутри процесса.
- [Проверки метрик](../../../tests/Anonymizer.Integration.Tests/Notifications/EmailDeliveryMetricsTests.cs)
  проверяют метки отказов, безопасные записи в журнале, значения и обнуление
  снимка, пропуск чтения без подписки и восстановление после ошибки через 30 секунд.
- [Чтение получателя](../../../tests/Anonymizer.Integration.Tests/Identity/UserEmailRecipientReaderTests.cs)
  проверяет отсутствие пользователя и выдачу адреса только после подтверждения.
- [Удаление писем](../../../tests/Anonymizer.Integration.Tests/Notifications/EmailMessageCleanupTests.cs)
  проверяет индекс после повторного применения миграций, границу срока
  завершения, ограничение пачки, конкуренцию, отмену и сохранение
  квитанций, ожидающих, отложенных и арендованных писем.
- [Служба очистки](../../../tests/Anonymizer.Integration.Tests/Notifications/EmailCleanupWorkerTests.cs)
  проверяет отключение по умолчанию, недопустимые параметры, первый запуск
  до появления схемы и восстановление по сигналу таймера. На каждый статус
  выделяется отдельный лимит пачек. Регистрация службы через настройки
  приложения проверяется в `EmailDeliveryWorkerTests`.
- [Аренда](../../../tests/Anonymizer.Integration.Tests/Notifications/EmailDeliveryStoreTests.cs)
  проверяет два конкурентных захвата, срок первой попытки, восстановление после
  истечения аренды и защиту от записи прежним владельцем. Снимки сверяются
  с выдачей писем на границе срока аренды, при отложенном повторе и при
  включении одноразовых ссылок.
- [Хранилище](../../../tests/Anonymizer.Integration.Tests/Notifications/NotificationsPersistenceTests.cs)
  проверяет повторное применение миграций, соответствие модели и чтение записей новым контекстом.
- [Приём события](../../../tests/Anonymizer.Integration.Tests/Notifications/PasswordChangedInboxTests.cs)
  проводит команду смены пароля через Outbox и Inbox вплоть до письма.
  Проверяются повтор после пропуска, некорректный адрес, сбой обновления
  квитанции и отмена после сохранения письма до фиксации транзакции.
  Фоновая служба и почтовый сервер не запускаются.

## Проверка индекса очистки

На одноразовой базе PostgreSQL 18 в Docker сравнили удаление пачки из 500
писем до и после создания `ix_email_messages_completed`. В таблице было
100 000 синтетических строк. Доля `Sent` составляла 90 %, доли `Failed`
и `Pending` по 5 %. Возраст распределён по дням от 0 до 60. Длина текста
180 символов, длина разметки 900 символов.

Для каждого статуса выполнили `EXPLAIN (ANALYZE, BUFFERS, TIMING OFF)`
для удаления по идентификаторам из выборки с фильтром по статусу и сроку,
сортировкой по `completed_at_utc, id` и ограничением `LIMIT 500`.
Каждое удаление откатывали. После одного прогрева взяли медиану трёх
запусков на тех же данных.

| Статус и срок | Без индекса | С индексом |
|---|---:|---:|
| `Sent`, 7 суток | 25,812 мс | 1,944 мс |
| `Failed`, 30 суток | 20,000 мс | 2,079 мс |

План выбора кандидатов сменился с `Seq Scan` на `Index Only Scan`.
Измерено время выполнения запроса в базе. Затраты на подключение и работу
фоновой службы в эти числа не входят.
