using System.Text;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Буферизованное чтение символов с ограниченным возвратом первой записи для выбора разделителя.
/// </summary>
internal sealed class StreamingTextCursor : IDisposable
{
    private const int BufferSize = 8192;

    private readonly StreamReader _reader;
    private readonly char[] _buffer = new char[BufferSize];
    private int _position;
    private int _length;
    private string? _prefix;
    private int _prefixPosition;
    private bool _end;

    private StreamingTextCursor(
        StreamReader reader,
        Encoding encoding)
    {
        _reader = reader;
        Encoding = encoding;
    }

    internal Encoding Encoding { get; }

    /// <summary>
    /// Определяет BOM вручную, сохраняя строгую обработку ошибочных последовательностей Unicode.
    /// </summary>
    internal static async Task<StreamingTextCursor> OpenAsync(
        Stream source,
        CancellationToken cancellationToken)
    {
        byte[] bytes = new byte[3];
        int length = 0;

        while (length < bytes.Length)
        {
            int read = await source.ReadAsync(
                bytes.AsMemory(length),
                cancellationToken).ConfigureAwait(false);

            if (read == 0)
            {
                break;
            }

            length += read;
        }

        Encoding encoding;
        int skip = 0;

        if (length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encoding = new UTF8Encoding(
                true,
                true);

            skip = 3;
        }
        else if (length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encoding = new UnicodeEncoding(
                false,
                true,
                true);

            skip = 2;
        }
        else if (length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            encoding = new UnicodeEncoding(
                true,
                true,
                true);

            skip = 2;
        }
        else
        {
            encoding = new UTF8Encoding(
                false,
                true);
        }

        var prefixStream = new PrefixReadStream(
            source,
            bytes.AsMemory(
                skip,
                length - skip));

        var reader = new StreamReader(
            prefixStream,
            encoding,
            detectEncodingFromByteOrderMarks: false,
            bufferSize: BufferSize);

        return new StreamingTextCursor(
            reader,
            encoding);
    }

    /// <summary>
    /// Считывает следующий символ, не сдвигая позицию.
    /// </summary>
    internal async ValueTask<int> PeekAsync(CancellationToken cancellationToken)
    {
        if (_prefix is not null)
        {
            if (_prefixPosition < _prefix.Length)
            {
                return _prefix[_prefixPosition];
            }

            _prefix = null;
        }

        if (_position == _length)
        {
            if (_end)
            {
                return -1;
            }

            cancellationToken.ThrowIfCancellationRequested();

            _length = await _reader.ReadAsync(
                _buffer.AsMemory(),
                cancellationToken).ConfigureAwait(false);

            _position = 0;

            if (_length == 0)
            {
                _end = true;
                return -1;
            }
        }

        return _buffer[_position];
    }

    /// <summary>
    /// Возвращает символ и сдвигает позицию.
    /// </summary>
    internal async ValueTask<int> ReadAsync(CancellationToken cancellationToken)
    {
        int value = await PeekAsync(cancellationToken).ConfigureAwait(false);

        if (value >= 0)
        {
            if (_prefix is not null)
            {
                _prefixPosition++;
            }
            else
            {
                _position++;
            }
        }

        return value;
    }

    /// <summary>
    /// Возвращает ограниченную пробную запись перед текущим положением.
    /// </summary>
    internal void RewindProbe(string probe)
    {
        _prefix = probe;
        _prefixPosition = 0;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _reader.Dispose();
    }
}
