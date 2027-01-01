using System.Net;
using System.Net.Sockets;

using Anonymizer.Notifications.Application.Abstractions.Emails;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;
using Anonymizer.Notifications.Infrastructure.Emails.Smtp;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Notifications.Tests.Infrastructure.Emails;

/// <summary>
/// Проверяет ограничения транспорта и безопасные результаты попыток.
/// </summary>
public sealed class SmtpEmailSenderTests
{
    private static readonly EmailDeliveryRequest _request = new(
        Guid.CreateVersion7(),
        "user@example.test",
        "Тема",
        "Текст");

    /// <summary>
    /// Ошибочные настройки отклоняются до первого подключения.
    /// </summary>
    /// <param name="security">Режим защиты канала.</param>
    /// <param name="development">Признак среды разработки.</param>
    /// <param name="port">Порт сервера.</param>
    /// <param name="withLogin">Передавать ли имя пользователя.</param>
    /// <param name="withPassword">Передавать ли пароль.</param>
    [Theory]
    [InlineData("None", false, 25, false, false)]
    [InlineData("None", true, 25, true, true)]
    [InlineData("Auto", true, 25, false, false)]
    [InlineData("StartTls", false, 587, true, false)]
    [InlineData("SslOnConnect", false, 0, false, false)]
    public void AddSmtpEmailSender_RejectsInvalidConfiguration(
        string security,
        bool development,
        int port,
        bool withLogin,
        bool withPassword)
    {
        // Нельзя передавать учётные данные открытым текстом даже при разработке.
        var options = new SmtpOptions
        {
            Host = "localhost",
            Port = port,
            FromAddress = "sender@example.test",
            Security = security,
            Username = withLogin ? "test" : null,
            Password = withPassword ? "synthetic-only" : null
        };

        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddSmtpEmailSender(
            options,
            development));
        Assert.DoesNotContain("synthetic-only", options.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Почтовый отказ получателю определяет возможность повтора без утечки ответа сервера.
    /// </summary>
    /// <param name="status">Код ответа на передачу адреса.</param>
    /// <param name="temporary">Ожидается ли временный отказ.</param>
    /// <returns>Задача проверки результата.</returns>
    [Theory]
    [InlineData(450, true)]
    [InlineData(550, false)]
    public async Task SendAsync_MapsRecipientRejection(
        int status,
        bool temporary)
    {
        // Имитируем только начало диалога до отказа получателю.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        CancellationToken token = limit.Token;
        using var listener = new TcpListener(
            IPAddress.Loopback,
            0);
        listener.Start();
        SmtpEmailSender sender = CreateSender(listener);
        Task<EmailSendResult> attempt = sender.SendAsync(
            _request,
            token);
        using TcpClient peer = await listener.AcceptTcpClientAsync(token);
        using NetworkStream stream = peer.GetStream();
        using var reader = new StreamReader(stream);
        await using var writer = new StreamWriter(stream) { AutoFlush = true, NewLine = "\r\n" };
        await writer.WriteLineAsync("220 localhost");

        foreach (string command in new[] { "EHLO", "MAIL FROM", "RCPT TO" })
        {
            Assert.StartsWith(command, await reader.ReadLineAsync(token), StringComparison.Ordinal);

            await writer.WriteLineAsync(command == "RCPT TO" ? $"{status} {_request.Recipient}" : "250 localhost");
        }

        // Клиент может попытаться сбросить транзакцию после отказа.
        peer.Client.Shutdown(SocketShutdown.Send);
        EmailSendResult result = await attempt;
        string message = temporary
            ? Assert.IsType<EmailSendResult.TransientFailure>(result.Value).Error.Message
            : Assert.IsType<EmailSendResult.PermanentFailure>(result.Value).Error.Message;

        Assert.DoesNotContain(_request.Recipient, message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Различает отмену вызывающей стороны и истечение срока отправки.
    /// </summary>
    /// <returns>Задача проверки обоих вариантов остановки.</returns>
    [Fact]
    public async Task SendAsync_DistinguishesTimeoutAndCancellation()
    {
        // Сервер принимает соединение, но не присылает приветствие.
        using var listener = new TcpListener(
            IPAddress.Loopback,
            0);
        listener.Start();
        SmtpEmailSender sender = CreateSender(listener);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        Assert.IsType<EmailSendResult.TransientFailure>((await sender.SendAsync(
            _request,
            limit.Token)).Value);

        await limit.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sender.SendAsync(
            _request,
            limit.Token));
    }

    /// <summary>
    /// Подключает клиент к локальному серверу с коротким ограничением времени.
    /// </summary>
    /// <param name="listener">Слушающий порт теста.</param>
    /// <returns>Отправитель для тестового соединения.</returns>
    private static SmtpEmailSender CreateSender(TcpListener listener)
    {
        // В тестовом диалоге нет аутентификации и реальных данных.
        var options = new SmtpOptions
        {
            Host = "127.0.0.1",
            Port = ((IPEndPoint)listener.LocalEndpoint).Port,
            Security = "None",
            FromAddress = "sender@example.test",
            TimeoutSeconds = 2
        };

        return new SmtpEmailSender(options);
    }
}
