using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

namespace Anonymizer.Anonymization.Infrastructure.Ner;

/// <summary>
/// Локально распознаёт имена, организации и почтовые адреса нейросетевой моделью.
/// Контекст пересекающихся окон не дублирует находки.
/// </summary>
internal sealed class NerEntityDetector : IEntityDetector, IDisposable, TextScanner.ICategorized
{
    /// <summary>
    /// Предельная длина входного текста в UTF-16.
    /// </summary>
    private const int MaxTextLength = 1_000_000;

    /// <summary>
    /// Число токенов основного участка NER.
    /// </summary>
    private const int CoreSize = 176;

    /// <summary>
    /// Размер перекрывающегося контекста NER.
    /// </summary>
    private const int ContextSize = 32;

    /// <summary>
    /// Локальное преобразование текста в токены модели.
    /// </summary>
    private readonly NerTokenizer _tokenizer;

    /// <summary>
    /// Модель локального распознавания именованных сущностей.
    /// </summary>
    private readonly INerInferenceModel _model;

    /// <summary>
    /// Ограничитель одновременных вызовов модели.
    /// </summary>
    private readonly SemaphoreSlim _inferenceLock = new SemaphoreSlim(
        1,
        1);

    internal NerEntityDetector(
        NerTokenizer tokenizer,
        INerInferenceModel model)
    {
        ArgumentNullException.ThrowIfNull(tokenizer);
        ArgumentNullException.ThrowIfNull(model);

        _tokenizer = tokenizer;
        _model = model;
    }

    /// <summary>
    /// Возвращает кандидатов в исходных глобальных координатах UTF-16.
    /// </summary>
    public async Task<IReadOnlyList<Finding>> DetectAsync(
        SourceText text,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);

        cancellationToken.ThrowIfCancellationRequested();

        if (text.Length > MaxTextLength)
        {
            throw new InvalidOperationException("Превышен допустимый размер текста для NER.");
        }

        IReadOnlyList<NerToken> tokens = _tokenizer.Tokenize(
            text.Value,
            cancellationToken);

        if (tokens.Count == 0)
        {
            return [];
        }

        int[] labels = await PredictAsync(
            tokens,
            cancellationToken).ConfigureAwait(false);

        return CreateFindings(
            text,
            tokens,
            labels,
            cancellationToken);
    }

    /// <summary>
    /// Запускает локальное распознавание для ограниченного окна токенов.
    /// </summary>
    private async Task<int[]> PredictAsync(
        IReadOnlyList<NerToken> tokens,
        CancellationToken cancellationToken)
    {
        int[] labels = new int[tokens.Count];

        // Одна модель работает с ограниченным числом потоков. Очередь отменяема.
        await _inferenceLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            for (int coreStart = 0; coreStart < tokens.Count; coreStart += CoreSize)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int coreEnd = Math.Min(
                    tokens.Count,
                    coreStart + CoreSize);
                int windowStart = Math.Max(
                    0,
                    coreStart - ContextSize);
                int windowEnd = Math.Min(
                    tokens.Count,
                    coreEnd + ContextSize);

                int[] windowIds = new int[windowEnd - windowStart];

                for (int i = windowStart; i < windowEnd; i++)
                {
                    windowIds[i - windowStart] = tokens[i].Id;
                }

                int[] prediction = _model.Predict(
                    windowIds,
                    cancellationToken);

                if (prediction.Length != windowIds.Length)
                {
                    throw new InvalidOperationException("Некорректная длина предсказания NER.");
                }

                // Каждая позиция принадлежит ровно одному главному участку.
                prediction.AsSpan(
                    coreStart - windowStart,
                    coreEnd - coreStart).CopyTo(labels.AsSpan(coreStart));
            }
        }
        finally
        {
            _inferenceLock.Release();
        }

        cancellationToken.ThrowIfCancellationRequested();

        return labels;
    }

    /// <summary>
    /// Преобразует метки модели в проверенные текстовые диапазоны.
    /// </summary>
    private static List<Finding> CreateFindings(
        SourceText text,
        IReadOnlyList<NerToken> tokens,
        int[] labels,
        CancellationToken cancellationToken)
    {
        var result = new List<Finding>();
        EntityCategory? activeCategory = null;
        int start = 0;
        int end = 0;

        for (int i = 0; i < tokens.Count;)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int wordEnd = i + 1;

            while (wordEnd < tokens.Count && tokens[wordEnd].IsContinuation)
            {
                wordEnd++;
            }

            // Положительная метка подслова закрывает всё слово, а не только отдельный слог.
            int label = 0;

            for (int token = i; token < wordEnd; token++)
            {
                if (GetCategory(labels[token]) is not null)
                {
                    label = labels[token];
                    break;
                }
            }

            EntityCategory? category = GetCategory(label);
            bool startsEntity = label is 1 or 3 or 5;

            if (category is null ||
                category != activeCategory ||
                startsEntity)
            {
                if (activeCategory is not null)
                {
                    AddFinding(
                        result,
                        text,
                        activeCategory.Value,
                        start,
                        end);
                }

                activeCategory = category;
                start = tokens[i].Start;
            }

            if (category is not null)
            {
                NerToken lastToken = tokens[wordEnd - 1];

                end = lastToken.Start + lastToken.Length;
            }

            i = wordEnd;
        }

        if (activeCategory is not null)
        {
            AddFinding(
                result,
                text,
                activeCategory.Value,
                start,
                end);
        }

        return result;
    }

    /// <summary>
    /// Сопоставляет метку модели с категорией сущности.
    /// </summary>
    private static EntityCategory? GetCategory(int label)
    {
        // Профиль проверенного checkpoint: PER, ORG и ADDRESS, без произвольной географии.
        return label switch
        {
            1 or 2 => EntityCategory.Person,
            3 or 4 => EntityCategory.Organization,
            5 or 6 => EntityCategory.Address,
            _ => null
        };
    }

    /// <summary>
    /// Добавляет проверенную находку с исходными координатами.
    /// </summary>
    private static void AddFinding(
        List<Finding> result,
        SourceText text,
        EntityCategory category,
        int start,
        int end)
    {
        if (!TextRange.TryCreate(
                checked(text.Offset + start),
                end - start,
                out TextRange range,
                out _) ||
            text.ValidateRangeCore(range) is not null ||
            !Finding.TryCreate(
                range,
                category,
                out Finding finding,
                out _))
        {
            throw new InvalidOperationException("NER вернул некорректный диапазон.");
        }

        result.Add(finding);
    }

    /// <summary>
    /// Освобождает нативную модель и синхронизатор.
    /// </summary>
    public void Dispose()
    {
        _model.Dispose();
        _inferenceLock.Dispose();
    }

    /// <summary>
    /// Определяет, может ли детектор вернуть находку выбранной категории.
    /// </summary>
    bool TextScanner.ICategorized.Supports(EntityCategory category)
    {
        // Пропускаем весь поиск, если пользователь исключил все категории детектора.
        return category is EntityCategory.Person or
            EntityCategory.Organization or
            EntityCategory.Address;
    }
}
