using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Anonymization.Infrastructure.Ner;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.Ner;

/// <summary>
/// Проверяет токенизацию, координаты и обработку последовательности предсказаний NER.
/// </summary>
public sealed class NerDetectorTests
{
    /// <summary>
    /// Подслова, пунктуация, управляющие символы и emoji не смещают исходные позиции.
    /// </summary>
    [Fact]
    public void Tokenize_CasedWordPiece_PreservesUtf16Offsets()
    {
        NerTokenizer tokenizer = CreateTokenizer();

        IReadOnlyList<NerToken> tokens = tokenizer.Tokenize(
            "🧪\tТесто\u0001в, Абв",
            CancellationToken.None);

        Assert.Collection(
            tokens,
            token => Assert.Equal(
                new NerToken(1, 0, 2, false),
                token),
            token => Assert.Equal(
                new NerToken(5, 3, 5, false),
                token),
            token => Assert.Equal(
                new NerToken(6, 9, 1, true),
                token),
            token => Assert.Equal(
                new NerToken(7, 10, 1, false),
                token),
            token => Assert.Equal(
                new NerToken(8, 12, 3, false),
                token));
    }

    /// <summary>
    /// Нераспознаваемое слово целиком отображается как неизвестный токен.
    /// </summary>
    [Fact]
    public void Tokenize_UnknownWord_DoesNotReturnPartialWord()
    {
        NerTokenizer tokenizer = CreateTokenizer();

        IReadOnlyList<NerToken> tokens = tokenizer.Tokenize(
            "Тестон",
            CancellationToken.None);

        Assert.Equal(
            new NerToken(1, 0, 6, false),
            Assert.Single(tokens));
    }

    /// <summary>
    /// Большой текст не обрезается после первого окна, пересекающиеся окна не дублируют находки.
    /// </summary>
    [Fact]
    public async Task DetectAsync_LongText_JoinsEntityAcrossWindowBoundary()
    {
        NerTokenizer tokenizer = CreateTokenizer();

        var model = new FakeNerModel();

        using var detector = new NerEntityDetector(
            tokenizer,
            model);

        string prefix = string.Concat(Enumerable.Repeat("x ", 175));
        string suffix = string.Concat(Enumerable.Repeat(" y", 200));
        string input = prefix + "Тестов Абв" + suffix;
        const long offset = 4_000_000_000;

        SourceText text = Assert.IsType<SourceText>(SourceText.Create(
            input,
            offset).Value);

        IReadOnlyList<Finding> findings = await detector.DetectAsync(
            text,
            CancellationToken.None);

        Finding found = Assert.Single(findings);

        Assert.Equal(
            EntityCategory.Person,
            found.Category);

        Assert.Equal(
            offset + prefix.Length,
            found.Range.Start);

        Assert.Equal(
            "Тестов Абв".Length,
            found.Range.Length);

        Assert.True(model.Calls > 1);
    }

    /// <summary>
    /// Одиночный токен продолжения расширяется до границ исходного слова.
    /// </summary>
    [Fact]
    public async Task DetectAsync_PositiveContinuation_PreservesWholeWord()
    {
        NerTokenizer tokenizer = CreateTokenizer();

        using var detector = new NerEntityDetector(
            tokenizer,
            new FakeNerModel());

        SourceText text = Assert.IsType<SourceText>(SourceText.Create(
            "Тестов").Value);

        Finding found = Assert.Single(await detector.DetectAsync(
            text,
            CancellationToken.None));

        Assert.Equal(
            0,
            found.Range.Start);

        Assert.Equal(
            6,
            found.Range.Length);
    }

    /// <summary>
    /// Общая география и неподдержанные категории модели не становятся адресом.
    /// </summary>
    [Fact]
    public async Task DetectAsync_UnsupportedLabels_IgnoresThem()
    {
        NerTokenizer tokenizer = CreateTokenizer();

        using var detector = new NerEntityDetector(
            tokenizer,
            new FakeNerModel());

        SourceText text = Assert.IsType<SourceText>(SourceText.Create(
            "x y").Value);

        Assert.Empty(await detector.DetectAsync(
            text,
            CancellationToken.None));
    }

    /// <summary>
    /// Отмена прерывает обработку до запуска модели.
    /// </summary>
    [Fact]
    public async Task DetectAsync_Cancelled_DoesNotRunModel()
    {
        using var source = new CancellationTokenSource();

        source.Cancel();

        var model = new FakeNerModel();

        using var detector = new NerEntityDetector(
            CreateTokenizer(),
            model);

        SourceText text = Assert.IsType<SourceText>(SourceText.Create(
            "Тестов").Value);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => detector.DetectAsync(
            text,
            source.Token));

        Assert.Equal(
            0,
            model.Calls);
    }

    private static NerTokenizer CreateTokenizer()
    {
        var vocabulary = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["[PAD]"] = 0,
            ["[UNK]"] = 1,
            ["[CLS]"] = 2,
            ["[SEP]"] = 3,
            ["[MASK]"] = 4,
            ["Тесто"] = 5,
            ["##в"] = 6,
            [","] = 7,
            ["Абв"] = 8,
            ["x"] = 9,
            ["y"] = 10
        };

        return new NerTokenizer(vocabulary);
    }

    private sealed class FakeNerModel : INerInferenceModel
    {
        public int Calls { get; private set; }

        public int[] Predict(
            ReadOnlySpan<int> tokenIds,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Calls++;

            int[] labels = new int[tokenIds.Length];

            for (int i = 0; i < labels.Length; i++)
            {
                if (tokenIds[i] is 6 or 8)
                {
                    labels[i] = 2;
                }
                else if (tokenIds[i] == 10)
                {
                    labels[i] = 7;
                }
            }

            return labels;
        }

        public void Dispose()
        {
        }
    }
}
