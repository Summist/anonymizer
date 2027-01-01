using System.Net;
using System.Net.Sockets;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Принимает TCP-соединения на loopback-порту и не отвечает, имитируя зависшую базу данных.
/// </summary>
internal sealed class NonRespondingTcpServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new TcpListener(
        IPAddress.Loopback,
        0);
    private readonly List<TcpClient> _clients = new List<TcpClient>();
    private readonly CancellationTokenSource _stopSource = new CancellationTokenSource();
    private Task? _acceptLoop;

    /// <summary>
    /// Запускает прослушивание и возвращает номер выделенного loopback-порта.
    /// </summary>
    /// <returns>Порт, на который можно направить строку подключения PostgreSQL.</returns>
    public int Start()
    {
        // Начинаем слушать эфемерный порт: клиент сможет установить TCP-соединение, но не получит ответа.
        _listener.Start();

        // Приём соединений идёт в фоне и прекращается по токену остановки.
        _acceptLoop = Task.Run(AcceptLoopAsync);

        // Возвращаем фактически выделенный порт, чтобы не занимать заранее выбранный.
        return ((IPEndPoint)_listener.LocalEndpoint).Port;
    }

    /// <summary>
    /// Останавливает приём, закрывает удерживаемые соединения и освобождает слушатель.
    /// </summary>
    /// <returns>Задача освобождения ресурсов.</returns>
    public async ValueTask DisposeAsync()
    {
        // Отменяем приём и закрываем слушатель, чтобы ожидание соединения завершилось.
        await _stopSource.CancelAsync().ConfigureAwait(false);
        _listener.Stop();

        // Дожидаемся фонового цикла, чтобы он не обращался к освобождённым ресурсам.
        if (_acceptLoop is not null)
        {
            await _acceptLoop.ConfigureAwait(false);
        }

        // Закрываем все удерживаемые клиентские соединения и освобождаем токен.
        foreach (TcpClient client in _clients)
        {
            client.Dispose();
        }

        _stopSource.Dispose();
    }

    /// <summary>
    /// Принимает входящие соединения и удерживает их открытыми без отправки данных.
    /// </summary>
    /// <returns>Задача фонового цикла приёма.</returns>
    private async Task AcceptLoopAsync()
    {
        try
        {
            // Каждое соединение принимаем и оставляем открытым: Npgsql будет ждать ответа до отмены.
            while (!_stopSource.IsCancellationRequested)
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(_stopSource.Token).ConfigureAwait(false);
                _clients.Add(client);
            }
        }
        catch (OperationCanceledException)
        {
            // Отмена ожидания при остановке — штатное завершение цикла.
        }
        catch (SocketException) when (_stopSource.IsCancellationRequested)
        {
            // Закрытие слушателя при остановке тоже штатно; другие ошибки сокета не скрываем.
        }
        catch (ObjectDisposedException) when (_stopSource.IsCancellationRequested)
        {
            // Некоторые реализации сокета сообщают об остановке через ObjectDisposedException.
        }
    }
}
