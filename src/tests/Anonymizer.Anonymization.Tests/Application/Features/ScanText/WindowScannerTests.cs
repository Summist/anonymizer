using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Anonymization.Tests.Application.Fakes;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Application.Features.ScanText;

/// <summary>Проверяет эквивалентность окон и целого документа на одних и тех же символах.</summary>
public sealed class WindowScannerTests
{
    /// <summary>Сдвигает границу через каждую позицию совпадений, контекста и пар символов.</summary>
    [Fact]
    public void Scan_AllCuts_PreserveExactOutput()
    {
        // Соседние восклицательные знаки запрещают совпадение. Перенос строки и пробел разрешают его.
        const string text = "😀 a😀b a😀b!a😀b a😀b!\r\na😀b 😀a😀b";
        var detector = new FakeWindowDetector();
        var scanner = new WindowScanner([detector, detector]);
        FindingDto[] expected = Expected(text);

        Assert.NotEmpty(expected);

        for (int step = 1; step <= text.Length; step++)
        {
            var actual = new List<FindingDto>();

            for (int start = 0; start < text.Length; start += step)
            {
                ScannedTextDto chunk = scanner.ScanPart(
                    text.Length,
                    start,
                    step,
                    (offset, buffer, _) =>
                {
                    text.AsSpan(
                        (int)offset,
                        buffer.Length).CopyTo(buffer);

                    return buffer.Length;
                },
                    CancellationToken.None);
                actual.AddRange(chunk.Findings);
            }

            Assert.Equal(expected, actual);
        }
    }

    /// <summary>Проверяет, что именно прикладной обработчик выбирает окна и сохраняет общий порядок.</summary>
    [Fact]
    public async Task HandleAsync_LargeText_UsesWindowsOnlyForBoundedDetectors()
    {
        // Два совпадения пересекают реальные стыки, короткое последнее окно также обрабатывается.
        string text = new string(
            ' ',
            249_998) + "a😀b" + new string(
            ' ',
            249_996) + "a😀b ";
        var detector = new FakeWindowDetector();
        var query = new ScanTextQuery(text);
        var handler = new ScanTextQueryHandler([detector, detector]);
        ScannedTextDto output = await handler.HandleAsync(
            query,
            CancellationToken.None);

        Assert.Equal(Expected(text), output.Findings);
        Assert.Equal(6, detector.Windows);
        Assert.Equal(0, detector.Whole);

        // Детектор без гарантии ограниченного контекста требует целого текста.
        var wholeDetector = new FakeEntityDetector();
        var fallback = new ScanTextQueryHandler([detector, wholeDetector]);
        ScannedTextDto whole = await fallback.HandleAsync(
            query,
            CancellationToken.None);

        Assert.Equal(Expected(text), whole.Findings);
        Assert.Equal(1, detector.Whole);
        Assert.Equal(6, detector.Windows);
        Assert.Equal(1, wholeDetector.CallCount);

        SourceText received = Assert.IsType<SourceText>(wholeDetector.ReceivedText);

        Assert.Equal(500_003L, received.Length);
        Assert.Equal(0L, received.Offset);
    }

    /// <summary>Проверяет глобальные координаты без упаковки старших битов в локальный ключ.</summary>
    [Fact]
    public void ScanPart_LastWindowAtLongLimit_RetainsOffsets()
    {
        // Виртуальный документ не материализуется, читается только запрошенный хвост.
        var scanner = new WindowScanner([new FakeWindowDetector()]);
        ScannedTextDto result = scanner.ScanPart(
            long.MaxValue,
            long.MaxValue - 5,
            64,
            (_, destination, _) =>
        {
            destination.Fill(' ');
            "a😀b".AsSpan().CopyTo(destination[^4..]);

            return destination.Length;
        },
            CancellationToken.None);

        Assert.Equal(long.MaxValue - 4, Assert.Single(result.Findings).Start);
    }

    /// <summary>Ошибку чтения, нарушение объявленного предела и отмену нельзя принять за пустую выдачу.</summary>
    [Fact]
    public void ScanPart_InvalidInputOrCancellation_NeverReturnsPartialSuccess()
    {
        // Неполное окно не даёт достаточного контекста для принятия решения.
        var detector = new FakeWindowDetector();
        var scanner = new WindowScanner([detector]);

        Assert.Throws<EndOfStreamException>(() => scanner.ScanPart(
            100,
            4,
            8,
            (_, _, _) => 0,
            CancellationToken.None));
        Assert.Throws<InvalidOperationException>(() => new WindowScanner([new FakeWindowDetector(0)]));

        var invalid = new WindowScanner([new FakeWindowDetector(3)]);

        Assert.Throws<InvalidOperationException>(() => invalid.ScanPart(
            4,
            0,
            4,
            (_, buffer, _) =>
        {
            "a😀b".AsSpan().CopyTo(buffer);

            return 4;
        },
            CancellationToken.None));

        using var cancel = new CancellationTokenSource();

        Assert.Throws<OperationCanceledException>(() => scanner.ScanPart(
            10,
            0,
            5,
            (_, buffer, _) =>
        {
            cancel.Cancel();

            return buffer.Length;
        },
            cancel.Token));
        Assert.Equal(0, detector.Windows);
    }

    /// <summary>Проверяет перекрытия, разные категории и сохранение данных при росте аренды.</summary>
    [Fact]
    public void ScanPart_DenseOverlapsAndCategories_StayDistinctAfterGrowth()
    {
        // Координаты за пределами локального ключа должны вернуться без усечения и общей сортировки по файлу.
        const long start = (long)int.MaxValue + 20;
        var scanner = new WindowScanner([new DenseDetector()]);
        ScannedTextDto output = scanner.ScanPart(
            start + 6000,
            start,
            5000,
            (_, buffer, _) =>
        {
            buffer.Fill('x');

            return buffer.Length;
        },
            CancellationToken.None);

        Assert.Equal(10_000, output.Findings.Count);

        for (int i = 0; i < 5000; i++)
        {
            Assert.Equal(
                new FindingDto(
                    start + i,
                    4,
                    EntityCategory.Phone),
                output.Findings[i * 2]);
            Assert.Equal(
                new FindingDto(
                    start + i,
                    4,
                    EntityCategory.Email),
                output.Findings[(i * 2) + 1]);
        }
    }

    /// <summary>Выдаёт пересекающиеся диапазоны с повторами и разными категориями.</summary>
    private sealed class DenseDetector : IWindowDetector
    {
        public int MaxLength => 4;
        public int LeftContext => 1;
        public int RightContext => 0;

        /// <summary>Создаёт больше записей, чем в первой аренде, и меняет направление.</summary>
        public void DetectWindow(
            ReadOnlySpan<char> text,
            long offset,
            bool final,
            ref WindowFindings output,
            CancellationToken token)
        {
            // Отдельно проверяем начало из левого контекста и выход конца за основной участок.
            for (int i = text.Length - 4; i >= 0; i--)
            {
                Assert.True(TextRange.TryCreate(
                    i,
                    4,
                    out TextRange range,
                    out _));
                Assert.True(Finding.TryCreate(
                    range,
                    EntityCategory.Phone,
                    out Finding first,
                    out _));
                Assert.True(Finding.TryCreate(
                    range,
                    EntityCategory.Email,
                    out Finding second,
                    out _));

                output.Add(first);
                output.Add(second);
                output.Add(first);
            }
        }

        /// <summary>Отклоняет неожиданный вызов пути целого текста в оконном тесте.</summary>
        public Task<IReadOnlyList<Finding>> DetectAsync(
            SourceText text,
            CancellationToken cancellationToken)
        {
            // Тест проверяет только оконный вход.
            throw new InvalidOperationException("Ожидалась оконная обработка.");
        }
    }

    /// <summary>Вычисляет ожидаемые начала по целой строке без обращения к оконному коду.</summary>
    private static FindingDto[] Expected(string text)
    {
        // Независимый поиск по полной строке вынесен в общий тестовый детектор и не использует оконный код.
        return FakeWindowDetector.ExpectedFindings(text);
    }
}
