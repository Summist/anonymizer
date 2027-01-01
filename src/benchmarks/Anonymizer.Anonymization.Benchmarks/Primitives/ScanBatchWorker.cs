using System.Buffers;
using System.Text;

using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Benchmarks.Values;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>Один последовательный исполнитель стенда. Заимствованные данные доступны только до возврата результата.</summary>
internal sealed class ScanBatchWorker : IEntityDetector, IDisposable
{
    private const int MaxTextLength = 1_000_000;
    private const string InvalidTextMessage = "Некорректное окно синтетического документа.";

    private readonly string _profile;
    private readonly int _count;
    private readonly SyntheticEntityDetector _generator;
    private readonly ScanTextQueryHandler _handler;
    private readonly Finding[]? _findings;
    private readonly char[]? _characters;
    private IReadOnlyList<Finding>? _current;
    private bool _disposed;

    /// <summary>Подготавливает координаты и резервирует постоянные массивы только в выбранном режиме.</summary>
    internal ScanBatchWorker(
        Finding[] input,
        int capacity,
        string profile)
    {
        // Один и тот же набор координат заново проходит доменные проверки на каждой части.
        if (profile is not ("public" or "new" or "pool" or "arena" or "worker" or "window-string"
            or "window-worker" or "window-pool" or "window-arena"))
        {
            throw new ArgumentOutOfRangeException(nameof(profile));
        }

        _profile = profile;
        _count = input.Length;
        ScanTextBenchmarks.ExtractCoordinates(
            input,
            out long[] starts,
            out long[] lengths,
            out EntityCategory[] categories);
        _generator = SyntheticEntityDetector.FromCoordinates(
            starts,
            lengths,
            categories,
            _count);
        _handler = new ScanTextQueryHandler([this]);

        if (profile is "worker" or "window-worker" or "window-string")
        {
            _findings = new Finding[_count];
        }

        if (profile == "window-worker")
        {
            _characters = new char[capacity];
        }
    }

    /// <summary>Передаёт выдачу только текущему синхронно завершающемуся вызову обработчика.</summary>
    public Task<IReadOnlyList<Finding>> DetectAsync(
        SourceText text,
        CancellationToken cancellationToken)
    {
        // После завершения сканирования доступ к арендованной памяти закрыт.
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(_current ?? throw new InvalidOperationException("Нет активной выдачи."));
    }

    /// <summary>Обрабатывает одну часть однобайтового синтетического файла и возвращает независимый результат.</summary>
    internal ScannedTextDto Scan(
        ReadOnlySpan<byte> bytes,
        CancellationToken token)
    {
        // Проверяем состояние и отмену до любых проверок и аренды рабочих буферов.
        ObjectDisposedException.ThrowIf(
            _disposed,
            this);

        token.ThrowIfCancellationRequested();

        // Однобайтовый ASCII даёт ровно один UTF-16 code unit на байт, поэтому длину можно отсечь до декодирования и аренды.
        if (bytes.Length > MaxTextLength)
        {
            throw new InvalidOperationException(InvalidTextMessage);
        }

        // Span-профили декодируют байты прямо в арендованный массив символов и не создают строку ради проверки.
        if (_profile is "window-worker" or "window-pool" or "window-arena")
        {
            using var characters = new BufferLease<char>(
                _profile,
                _characters,
                bytes.Length);
            Span<char> destination = characters.Segment.AsSpan();
            int written = Encoding.ASCII.GetChars(
                bytes,
                destination);
            ReadOnlySpan<char> span = destination[..written];
            ValidateText(span);

            using var windowBuffer = new BufferLease<Finding>(
                _profile,
                _findings,
                _count);
            _generator.Fill(
                windowBuffer.Segment.AsSpan(),
                publicFactories: false,
                token);

            return Normalize(
                span,
                windowBuffer.Segment,
                token);
        }

        // String-профили декодируют вход один раз и проверяют уже готовую строку до аренды буфера находок и обработчика.
        string text = Encoding.ASCII.GetString(bytes);
        ValidateText(text);

        using var buffer = new BufferLease<Finding>(
            _profile,
            _findings,
            _count);
        _generator.Fill(
            buffer.Segment.AsSpan(),
            _profile == "public",
            token);

        if (_profile == "window-string")
        {
            return Normalize(
                text,
                buffer.Segment,
                token);
        }

        _current = buffer.Segment;

        try
        {
            // Полный бизнес-обработчик используется для всех способов хранения находок в профилях без суффикса window-.
            return ScanTextBenchmarks.Execute(
                _handler,
                new ScanTextQuery(text),
                token);
        }
        finally
        {
            _current = null;
        }
    }

    /// <summary>
    /// Проверяет уже декодированный локальный текст по единым правилам всех профилей стенда.
    /// </summary>
    /// <param name="text">Декодированный текст части; может быть пустым или состоять только из пробельных символов.</param>
    /// <exception cref="InvalidOperationException">
    /// Текст пуст, состоит только из пробельных символов или длиннее 1 000 000 единиц UTF-16.
    /// </exception>
    private static void ValidateText(ReadOnlySpan<char> text)
    {
        // Проверяем длину и содержимое без копирования и без включения текста в безопасное сообщение.
        if (text.IsEmpty || text.IsWhiteSpace() || text.Length > MaxTextLength)
        {
            throw new InvalidOperationException(InvalidTextMessage);
        }
    }

    /// <summary>Передаёт уже проверенный локальный текст общему нормализатору без удержания среза.</summary>
    private static ScannedTextDto Normalize(
        ReadOnlySpan<char> text,
        IReadOnlyList<Finding> values,
        CancellationToken token)
    {
        // Проверка текста уже выполнена один раз до аренды буфера находок; здесь остаётся только нормализация.
        var normalizer = new FindingNormalizer();
        normalizer.Append(
            text,
            values,
            token);

        return normalizer.Finish(token);
    }

    /// <summary>Завершает работу исполнителя. Использованные участки очищаются после каждой части.</summary>
    public void Dispose()
    {
        // После завершения волны исполнитель не должен начинать новое чтение.
        _disposed = true;
        _current = null;
    }

    /// <summary>Ограничивает доступ к запрошенной длине и очищает записанный участок при любом исходе.</summary>
    private readonly ref struct BufferLease<T> where T : struct
    {
        private readonly BenchmarkArena<T>? _arena;
        private readonly T[]? _rented;

        /// <summary>Выбирает источник памяти без выдачи незапрошенного хвоста массива.</summary>
        internal BufferLease(
            string profile,
            T[]? persistent,
            int length)
        {
            // За сроком жизни постоянной памяти следит один исполнитель.
            if (persistent is not null)
            {
                Segment = new ArraySegment<T>(
                    persistent,
                    0,
                    length);
            }
            else if (profile is "pool" or "window-pool")
            {
                _rented = ArrayPool<T>.Shared.Rent(length);
                Segment = new ArraySegment<T>(
                    _rented,
                    0,
                    length);
            }
            else if (profile is "arena" or "window-arena")
            {
                _arena = BenchmarkArena<T>.Rent(length);
                Segment = _arena.AllocateSegment(length);
            }
            else
            {
                Segment = new ArraySegment<T>(new T[length]);
            }
        }

        /// <summary>Рабочий участок для одного вызова.</summary>
        internal ArraySegment<T> Segment { get; }

        /// <summary>Очищает все доступные исполнителю элементы до возврата памяти.</summary>
        public void Dispose()
        {
            // Хвост вне рабочего участка не читался и не заполнялся.
            Segment.AsSpan().Clear();

            if (_rented is not null)
            {
                ArrayPool<T>.Shared.Return(_rented);
            }

            _arena?.Dispose();
        }
    }
}
