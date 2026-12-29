# Сценарии работы с письмом

## Формирование письма

Вызовите `AddNotificationEmailTemplates` в точке сборки приложения.
Адреса ниже предназначены для примера. Рабочие маршруты пока не созданы.

```csharp
services.AddNotificationEmailTemplates(
    new Uri("https://example.test/confirm"),
    new Uri("https://example.test/reset"));
```

Модель смены пароля объявлена в `Application.Features.PasswordChanged`,
интерфейс рендерера и результат — в `Application.Abstractions.Emails`.
Для уведомления о смене пароля запросите у контейнера
`IEmailTemplateRenderer<PasswordChangedEmailModel>`. Следующий фрагмент
показывает передачу обеих версий в домен.

```csharp
var model = new PasswordChangedEmailModel(firstName, changedAtUtc);
RenderedEmail email = await renderer.RenderAsync(model, cancellationToken);
Result<EmailMessage, OperationError> result = EmailMessage.Create(
    recipient, email.Subject, email.TextBody, timeProvider.GetUtcNow(), email.HtmlBody);
```

| Модель | Что получит пользователь |
|---|---|
| `PasswordChangedEmailModel` | Время смены пароля и рекомендацию обратиться к администратору. Ссылок нет. |
| `EmailConfirmationEmailModel` | Кнопку «Подтвердить адрес» и срок действия ссылки. |
| `PasswordResetEmailModel` | Кнопку «Задать новый пароль» и срок действия ссылки. |

Имя должно занимать одну строку длиной до 100 единиц UTF-16. Две последние
модели принимают исходное одноразовое значение до 2 048 единиц UTF-16
и момент окончания действия. Текстовая версия содержит ссылку на отдельной
строке. Для писем со ссылками используйте только синтетические данные до
согласования защищённого хранения.

## Учёт попыток

Предположим, письмо создано в 12:00. Сервер временно недоступен,
а следующая попытка назначена на 12:05.

| Время по UTC | Вызов | Результат |
|---|---|---|
| 12:00 | `EmailMessage.Create` | Письмо ожидает отправки. Попыток ещё нет. |
| 12:01 | `RegisterFailure` со сроком 12:05 | Учтена одна попытка. Письмо ждёт повтора. |
| 12:04 | `MarkAsSent` | Отказ `notifications.invalid_attempt_time`. Состояние не меняется. |
| 12:05 | `MarkAsSent` | Сервер принял письмо со второй попытки. Срок повтора снят. |
| 12:06 | Любой новый результат | Отказ `notifications.already_completed`. Сохраняется результат 12:05. |

Если повтор не предусмотрен, вызывающий код передаёт в `RegisterFailure`
вместо срока `null`. Письмо переходит в окончательное состояние `Failed`.
Срок повтора должен быть строго позже момента сбоя. Политика задержек
и предел числа попыток пока не реализованы.

Методы фиксируют результат уже выполненного действия. Перед отправкой
будущему обработчику потребуется отдельно захватить доступное письмо в очереди.
