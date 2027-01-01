using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;

namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Дисковый индекс общих строк XLSX. Текст сохраняется отдельными записями AES-GCM
/// с эфемерным ключом и извлекается по порядковому номеру без полного словаря в памяти.
/// </summary>
internal sealed class EncryptedSharedStringSpool : IDisposable
{
    private const int IndexRecordSize = 12;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int MaximumRecordBytes = 2 * 1024 * 1024;
    private const int MaximumCachedEntries = 256;
    private const int MaximumCachedBytes = 4 * 1024 * 1024;

    private readonly Stream _data;
    private readonly Stream _index;
    private readonly byte[] _key;
    private readonly AesGcm _cipher;
    private readonly StreamingDocumentLimits _limits;

    // Кэш ограничен одновременно количеством и фактическим объёмом XML.
    private readonly Dictionary<int, CacheEntry> _cached = [];
    private readonly LinkedList<int> _order = new LinkedList<int>();
    private int _cachedBytes;

    internal EncryptedSharedStringSpool(StreamingDocumentLimits limits)
        : this(
            limits,
            CreateTemporaryFile)
    {
    }

    /// <summary>
    /// Создаёт индекс с потоками временного хранения, шифруя содержимое независимо от их реализации.
    /// </summary>
    internal EncryptedSharedStringSpool(
        StreamingDocumentLimits limits,
        Func<Stream> temporaryFileFactory)
    {
        _limits = limits;

        _data = temporaryFileFactory();

        Stream? index = null;
        byte[]? key = null;

        try
        {
            index = temporaryFileFactory();
            key = RandomNumberGenerator.GetBytes(32);
            _cipher = new AesGcm(
                key,
                TagSize);

            _index = index;
            _key = key;
        }
        catch
        {
            index?.Dispose();

            if (key is not null)
            {
                CryptographicOperations.ZeroMemory(key);
            }

            _data.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Количество зашифрованных общих строк.
    /// </summary>
    internal int Count { get; private set; }

    /// <summary>
    /// Добавляет новую ограниченную строку в зашифрованное временное хранилище.
    /// </summary>
    internal void Add(
        XElement entry,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        byte[] plain = Serialize(entry);

        try
        {
            if (plain.Length > MaximumRecordBytes || Count >= _limits.MaximumSegments ||
                _data.Length + _index.Length + plain.Length + NonceSize + TagSize + IndexRecordSize > _limits.MaximumSpoolBytes)
            {
                throw new InvalidDataException("Превышен допустимый размер индекса общих строк XLSX.");
            }

            byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
            byte[] encrypted = new byte[plain.Length];
            byte[] tag = new byte[TagSize];

            Span<byte> associated = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(
                associated,
                Count);

            _cipher.Encrypt(
                nonce,
                plain,
                encrypted,
                tag,
                associated);

            long offset = _data.Length;

            _data.Position = offset;
            _data.Write(nonce);
            _data.Write(tag);
            _data.Write(encrypted);

            Span<byte> indexRecord = stackalloc byte[IndexRecordSize];

            BinaryPrimitives.WriteInt64LittleEndian(
                indexRecord,
                offset);

            BinaryPrimitives.WriteInt32LittleEndian(
                indexRecord[8..],
                encrypted.Length);

            _index.Position = _index.Length;
            _index.Write(indexRecord);

            Count++;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>
    /// Извлекает и проверяет отдельную общую строку по её индексу.
    /// </summary>
    internal XElement Get(
        int index,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (index < 0 || index >= Count)
        {
            throw new InvalidDataException("Некорректная ссылка на общую строку XLSX.");
        }

        if (_cached.TryGetValue(
            index,
            out CacheEntry? found))
        {
            _order.Remove(found.Node);
            _order.AddLast(found.Node);

            return found.Element;
        }

        Span<byte> indexRecord = stackalloc byte[IndexRecordSize];

        _index.Position = (long)index * IndexRecordSize;
        _index.ReadExactly(indexRecord);

        long offset = BinaryPrimitives.ReadInt64LittleEndian(indexRecord);
        int length = BinaryPrimitives.ReadInt32LittleEndian(indexRecord[8..]);

        if (length < 0 || length > MaximumRecordBytes || offset < 0 ||
            offset > _data.Length - length - NonceSize - TagSize)
        {
            throw new InvalidDataException("Некорректный индекс общих строк XLSX.");
        }

        byte[] nonce = new byte[NonceSize];
        byte[] tag = new byte[TagSize];
        byte[] encrypted = new byte[length];
        byte[] plain = new byte[length];

        _data.Position = offset;
        _data.ReadExactly(nonce);
        _data.ReadExactly(tag);
        _data.ReadExactly(encrypted);

        Span<byte> associated = stackalloc byte[4];

        BinaryPrimitives.WriteInt32LittleEndian(
            associated,
            index);

        try
        {
            _cipher.Decrypt(
                nonce,
                encrypted,
                tag,
                plain,
                associated);

            using var stream = new MemoryStream(
                plain,
                writable: false);

            using XmlReader reader = StreamingXml.CreateReader(
                stream,
                MaximumRecordBytes);

            reader.MoveToContent();

            XElement element = StreamingXml.ReadElement(
                reader,
                StreamingXml.MaximumCellXmlCharacters,
                cancellationToken);

            AddCache(
                index,
                element,
                length);

            return element;
        }
        catch (CryptographicException)
        {
            throw new InvalidDataException("Не удалось проверить целостность общих строк XLSX.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private void AddCache(
        int index,
        XElement element,
        int length)
    {
        if (length > MaximumCachedBytes)
        {
            return;
        }

        while (_cached.Count >= MaximumCachedEntries || _cachedBytes + length > MaximumCachedBytes)
        {
            int oldest = _order.First!.Value;
            _order.RemoveFirst();
            CacheEntry removed = _cached[oldest];

            _cached.Remove(oldest);

            _cachedBytes -= removed.Length;
        }

        LinkedListNode<int> node = _order.AddLast(index);

        _cached.Add(
            index,
            new CacheEntry(
                element,
                length,
                node));

        _cachedBytes += length;
    }

    /// <summary>
    /// Сериализует одну строку без нормализации возвратов каретки.
    /// </summary>
    private static byte[] Serialize(XElement element)
    {
        using var buffer = new MemoryStream();

        try
        {
            using (XmlWriter writer = StreamingXml.CreateWriter(buffer))
            {
                element.WriteTo(writer);
            }

            return buffer.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer.GetBuffer().AsSpan(
                0,
                checked((int)buffer.Length)));
        }
    }

    private static FileStream CreateTemporaryFile()
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            ".anonymization-shared-" + Guid.NewGuid().ToString("N"));

        return new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.ReadWrite,
            FileShare.None,
            bufferSize: 64 * 1024,
            FileOptions.DeleteOnClose | FileOptions.RandomAccess);
    }

    /// <summary>
    /// Очищает кэш и ключ и удаляет оба временных файла.
    /// </summary>
    public void Dispose()
    {
        _cached.Clear();
        _order.Clear();
        _cipher.Dispose();

        CryptographicOperations.ZeroMemory(_key);

        try
        {
            _index.Dispose();
        }
        finally
        {
            _data.Dispose();
        }
    }

    private sealed record CacheEntry(
        XElement Element,
        int Length,
        LinkedListNode<int> Node);
}
