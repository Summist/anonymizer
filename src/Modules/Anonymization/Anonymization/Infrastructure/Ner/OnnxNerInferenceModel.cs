using Microsoft.ML.OnnxRuntime;

namespace Anonymizer.Anonymization.Infrastructure.Ner;

/// <summary>
/// Выполняет только CPU-инференс проверенного русского NER ONNX.
/// PII передаётся нативной библиотеке в виде токенов, без сетевых обращений.
/// </summary>
internal sealed class OnnxNerInferenceModel : INerInferenceModel
{
    /// <summary>
    /// Ограничение размера входного окна ONNX.
    /// </summary>
    private const int MaxWindowTokens = 240;

    /// <summary>
    /// Число меток классификатора выбранной модели.
    /// </summary>
    private const int LabelCount = 27;

    /// <summary>
    /// Идентификатор начального токена классификатора.
    /// </summary>
    private const int ClassifierTokenId = 2;

    /// <summary>
    /// Идентификатор завершающего токена модели.
    /// </summary>
    private const int SeparatorTokenId = 3;

    /// <summary>
    /// Локальная сессия ONNX Runtime.
    /// </summary>
    private readonly InferenceSession _session;

    internal OnnxNerInferenceModel(byte[] model)
    {
        ArgumentNullException.ThrowIfNull(model);

        using var options = new SessionOptions
        {
            IntraOpNumThreads = 2,
            InterOpNumThreads = 1,
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_FATAL
        };

        try
        {
            // Загружаем уже проверенные байты вместо повторного открытия пути.
            _session = new InferenceSession(
                model,
                options);
        }
        catch (OnnxRuntimeException)
        {
            throw new InvalidOperationException("Не удалось инициализировать локальную модель NER.");
        }
    }

    /// <summary>
    /// Возвращает метки токенов окна без служебных CLS и SEP.
    /// </summary>
    public int[] Predict(
        ReadOnlySpan<int> tokenIds,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (tokenIds.Length is <= 0 or > MaxWindowTokens)
        {
            throw new InvalidOperationException("Некорректный размер окна NER.");
        }

        int sequenceLength = tokenIds.Length + 2;
        long[] ids = new long[sequenceLength];
        long[] mask = new long[sequenceLength];
        long[] typeIds = new long[sequenceLength];

        ids[0] = ClassifierTokenId;
        ids[^1] = SeparatorTokenId;

        for (int i = 0; i < tokenIds.Length; i++)
        {
            ids[i + 1] = tokenIds[i];
        }

        Array.Fill(
            mask,
            1L);

        long[] dimensions = [1, sequenceLength];

        using var idsValue = OrtValue.CreateTensorValueFromMemory(
            ids,
            dimensions);
        using var maskValue = OrtValue.CreateTensorValueFromMemory(
            mask,
            dimensions);
        using var typeValue = OrtValue.CreateTensorValueFromMemory(
            typeIds,
            dimensions);

        var inputs = new Dictionary<string, OrtValue>(StringComparer.Ordinal)
        {
            ["input_ids"] = idsValue,
            ["attention_mask"] = maskValue,
            ["token_type_ids"] = typeValue
        };

        using var runOptions = new RunOptions
        {
            LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_FATAL
        };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        deadline.CancelAfter(TimeSpan.FromSeconds(15));

        using CancellationTokenRegistration registration = deadline.Token.Register(() => runOptions.Terminate = true);

        try
        {
            using IDisposableReadOnlyCollection<OrtValue> output = _session.Run(
                runOptions,
                inputs,
                ["logits"]);

            deadline.Token.ThrowIfCancellationRequested();

            if (output.Count != 1)
            {
                throw new InvalidOperationException("Некорректный выход модели NER.");
            }

            ReadOnlySpan<float> logits = output[0].GetTensorDataAsSpan<float>();

            if (logits.Length != sequenceLength * LabelCount)
            {
                throw new InvalidOperationException("Некорректная форма выхода модели NER.");
            }

            int[] labels = new int[tokenIds.Length];

            for (int i = 0; i < labels.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                ReadOnlySpan<float> values = logits.Slice(
                    (i + 1) * LabelCount,
                    LabelCount);

                labels[i] = GetBestLabel(values);
            }

            return labels;
        }
        catch (OnnxRuntimeException)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Не передаём наружу сообщения нативной библиотеки и содержимое входа.
            throw new InvalidOperationException("Не удалось завершить локальный вывод модели NER.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("Превышено время локального вывода модели NER.");
        }
    }

    /// <summary>
    /// Выбирает метку с максимальной оценкой модели.
    /// </summary>
    private static int GetBestLabel(ReadOnlySpan<float> values)
    {
        int selected = 0;
        float best = float.NegativeInfinity;

        for (int i = 0; i < values.Length; i++)
        {
            if (!float.IsFinite(values[i]))
            {
                throw new InvalidOperationException("Модель NER вернула некорректные значения.");
            }

            if (values[i] > best)
            {
                selected = i;
                best = values[i];
            }
        }

        return selected;
    }

    /// <summary>
    /// Освобождает нативную сессию.
    /// </summary>
    public void Dispose()
    {
        _session.Dispose();
    }
}
