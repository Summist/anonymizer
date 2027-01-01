using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Notifications.Application.Abstractions.Emails;

using Xunit;

namespace Anonymizer.Notifications.Tests.Application.Emails;

/// <summary>
/// Проверяет различимость результатов одной попытки отправки.
/// </summary>
public sealed class EmailSendResultTests
{
    /// <summary>
    /// Приём письма сервером представлен отдельным успешным исходом.
    /// </summary>
    [Fact]
    public void Sent_AcceptedMessage_ReturnsSuccess()
    {
        // При успехе отправителю не требуется создавать описание ошибки.
        EmailSendResult result = new EmailSendResult.Sent();

        Assert.IsType<EmailSendResult.Sent>(result.Value);
    }

    /// <summary>
    /// Временный отказ сохраняет причину для решения о повторе.
    /// </summary>
    [Fact]
    public void TransientFailure_TemporaryRejection_PreservesError()
    {
        // Прикладной сценарий определяет возможность повтора по варианту результата.
        var error = new OperationError(
            "notifications.temporary_rejection",
            "Отправка временно недоступна.");
        EmailSendResult result = new EmailSendResult.TransientFailure(error);

        Assert.Equal(error, Assert.IsType<EmailSendResult.TransientFailure>(result.Value).Error);
    }

    /// <summary>
    /// Окончательный отказ сохраняет причину прекращения отправки.
    /// </summary>
    [Fact]
    public void PermanentFailure_FinalRejection_PreservesError()
    {
        // Отказ получателя должен отличаться от временной недоступности.
        var error = new OperationError(
            "notifications.permanent_rejection",
            "Сервер отклонил письмо.");
        EmailSendResult result = new EmailSendResult.PermanentFailure(error);

        Assert.Equal(error, Assert.IsType<EmailSendResult.PermanentFailure>(result.Value).Error);
    }
}
