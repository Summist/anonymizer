using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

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
        var detector = new LiteralDetector();
        var scanner = new WindowScanner([detector, detector]);
        FindingDto[] expected = Expected(text);
        Assert.NotEmpty(expected);
        for (int step = 1; step <= text.Length; step++)
        {
            var actual = new List<FindingDto>();
            for (int start = 0; start < text.Length; start += step)
            {
                ScannedTextDto chunk = scanner.ScanPart(text.Length, start, step, (offset, buffer, _) =>
                {
                    text.AsSpan((int)offset, buffer.Length).CopyTo(buffer);
                    return buffer.Length;
                }, CancellationToken.None);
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
        string text = new string(' ', 249_998) + "a😀b" + new string(' ', 249_996) + "a😀b ";
        var detector = new LiteralDetector();
        var query = new ScanTextQuery(text);
        var handler = new ScanTextQueryHandler(new ScanTextQueryValidator(), [detector, detector]);
        ScanTextResult output = await handler.HandleAsync(query, CancellationToken.None);
        Assert.Equal(Expected(text), Assert.IsType<ScannedTextDto>(output.Value).Findings);
        Assert.Equal(6, detector.Windows);
        Assert.Equal(0, detector.Whole);

        // Детектор без гарантии ограниченного контекста требует целого текста.
        var fallback = new ScanTextQueryHandler(new ScanTextQueryValidator(), [detector, new WholeDetector()]);
        ScanTextResult whole = await fallback.HandleAsync(query, CancellationToken.None);
        Assert.Equal(Expected(text), Assert.IsType<ScannedTextDto>(whole.Value).Findings);
        Assert.Equal(1, detector.Whole);
        Assert.Equal(6, detector.Windows);
    }

    /// <summary>Проверяет глобальные координаты без упаковки старших битов в локальный ключ.</summary>
    [Fact]
    public void ScanPart_LastWindowAtLongLimit_RetainsOffsets()
    {
        // Виртуальный документ не материализуется, читается только запрошенный хвост.
        var scanner = new WindowScanner([new LiteralDetector()]);
        ScannedTextDto result = scanner.ScanPart(long.MaxValue, long.MaxValue - 5, 64, (_, destination, _) =>
        {
            destination.Fill(' ');
            "a😀b".AsSpan().CopyTo(destination[^4..]);
            return destination.Length;
        }, CancellationToken.None);
        Assert.Equal(long.MaxValue - 4, Assert.Single(result.Findings).Start);
    }

    /// <summary>Ошибку чтения, нарушение объявленного предела и отмену нельзя принять за пустую выдачу.</summary>
    [Fact]
    public void ScanPart_InvalidInputOrCancellation_NeverReturnsPartialSuccess()
    {
        // Неполное окно не даёт достаточного контекста для принятия решения.
        var detector = new LiteralDetector();
        var scanner = new WindowScanner([detector]);
        Assert.Throws<EndOfStreamException>(() => scanner.ScanPart(100, 4, 8, (_, _, _) => 0, CancellationToken.None));
        Assert.Throws<InvalidOperationException>(() => new WindowScanner([new LiteralDetector(0)]));
        var invalid = new WindowScanner([new LiteralDetector(3)]);
        Assert.Throws<InvalidOperationException>(() => invalid.ScanPart(4, 0, 4, (_, buffer, _) =>
        {
            "a😀b".AsSpan().CopyTo(buffer);
            return 4;
        }, CancellationToken.None));

        using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => scanner.ScanPart(10, 0, 5, (_, buffer, _) =>
        {
            cancel.Cancel();
            return buffer.Length;
        }, cancel.Token));
        Assert.Equal(0, detector.Windows);
    }

    /// <summary>Проверяет перекрытия, разные категории и сохранение данных при росте аренды.</summary>
    [Fact]
    public void ScanPart_DenseOverlapsAndCategories_StayDistinctAfterGrowth()
    {
        // Координаты за пределами локального ключа должны вернуться без усечения и общей сортировки по файлу.
        const long start = (long)int.MaxValue + 20;
        var scanner = new WindowScanner([new DenseDetector()]);
        ScannedTextDto output = scanner.ScanPart(start + 6000, start, 5000, (_, buffer, _) =>
        {
            buffer.Fill('x');
            return buffer.Length;
        }, CancellationToken.None);

        Assert.Equal(10_000, output.Findings.Count);
        for (int i = 0; i < 5000; i++)
        {
            Assert.Equal(new FindingDto(start + i, 4, EntityCategory.Phone), output.Findings[i * 2]);
            Assert.Equal(new FindingDto(start + i, 4, EntityCategory.Email), output.Findings[(i * 2) + 1]);
        }
    }

    /// <summary>Выдаёт пересекающиеся диапазоны с повторами и разными категориями.</summary>
    private sealed class DenseDetector : IWindowDetector
    {
        public int MaxLength => 4;
        public int LeftContext => 1;
        public int RightContext => 0;

        /// <summary>Создаёт больше записей, чем в первой аренде, и меняет направление.</summary>
        public void DetectWindow(ReadOnlySpan<char> text, long offset, bool final, ref WindowFindings output, CancellationToken token)
        {
            // Отдельно проверяем начало из левого контекста и выход конца за основной участок.
            for (int i = text.Length - 4; i >= 0; i--)
            {
                Assert.True(TextRange.TryCreate(i, 4, out TextRange range, out _));
                Assert.True(Finding.TryCreate(range, EntityCategory.Phone, out Finding first, out _));
                Assert.True(Finding.TryCreate(range, EntityCategory.Email, out Finding second, out _));
                output.Add(first);
                output.Add(second);
                output.Add(first);
            }
        }

        /// <summary>Отклоняет неожиданный вызов пути целого текста в оконном тесте.</summary>
        public Task<IReadOnlyList<Finding>> DetectAsync(SourceText text, CancellationToken cancellationToken)
        {
            // Тест проверяет только оконный вход.
            throw new InvalidOperationException("Ожидалась оконная обработка.");
        }
    }

    /// <summary>Вычисляет ожидаемые начала по целой строке без обращения к оконному коду.</summary>
    private static FindingDto[] Expected(string text)
    {
        // Независимое правило опирается на полное окружение каждой позиции.
        var result = new List<FindingDto>();
        for (int i = 0; i + 4 <= text.Length; i++)
        {
            if (text.AsSpan(i, 4).SequenceEqual("a😀b") && (i == 0 || text[i - 1] != '!')
                && (i + 4 == text.Length || text[i + 4] != '!'))
            {
                result.Add(new FindingDto(i, 4, EntityCategory.Phone));
            }
        }

        return result.ToArray();
    }

    /// <summary>Ищет синтетическую последовательность с одним знаком контекста слева и справа.</summary>
    private sealed class LiteralDetector(int maximum = 4) : IWindowDetector
    {
        public int Windows { get; private set; }
        public int Whole { get; private set; }
        public int MaxLength => maximum;
        public int LeftContext => 1;
        public int RightContext => 1;

        /// <summary>Возвращает точные дубликаты в обратном порядке специально для проверки нормализации.</summary>
        public void DetectWindow(ReadOnlySpan<char> text, long offset, bool final, ref WindowFindings output, CancellationToken token)
        {
            // Внутренние границы не разрезают корректные пары.
            Windows++;
            Assert.False(char.IsLowSurrogate(text[0]));
            Assert.False(char.IsHighSurrogate(text[^1]));
            for (int i = text.Length - 4; i >= 0; i--)
            {
                if (text.Slice(i, 4).SequenceEqual("a😀b") && (i == 0 || text[i - 1] != '!')
                    && (i + 4 == text.Length || text[i + 4] != '!'))
                {
                    Finding finding = Create(i);
                    output.Add(finding);
                    output.Add(finding);
                }
            }
        }

        /// <summary>Обрабатывает целый запрос при совместной работе с обычным детектором.</summary>
        public Task<IReadOnlyList<Finding>> DetectAsync(SourceText text, CancellationToken cancellationToken)
        {
            // Возвращаем такую же выдачу при отсутствии окон.
            Whole++;
            return Task.FromResult<IReadOnlyList<Finding>>(Expected(text.Value).Select(x => Create(x.Start)).ToArray());
        }

        /// <summary>Создаёт корректную тестовую находку.</summary>
        private static Finding Create(long start)
        {
            // Обе фабрики обязаны принять координаты известной последовательности.
            Assert.True(TextRange.TryCreate(start, 4, out TextRange range, out _));
            Assert.True(Finding.TryCreate(range, EntityCategory.Phone, out Finding finding, out _));
            return finding;
        }
    }

    /// <summary>Обычный детектор не заявляет возможность сканирования по частям.</summary>
    private sealed class WholeDetector : IEntityDetector
    {
        /// <summary>Проверяет однократное получение всего текста.</summary>
        public Task<IReadOnlyList<Finding>> DetectAsync(SourceText text, CancellationToken cancellationToken)
        {
            // Ограничивать этот вход размером окна нельзя.
            Assert.Equal(500_003, text.Length);
            return Task.FromResult<IReadOnlyList<Finding>>([]);
        }
    }
}
