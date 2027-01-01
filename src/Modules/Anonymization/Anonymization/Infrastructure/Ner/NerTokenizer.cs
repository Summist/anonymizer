using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Anonymizer.Anonymization.Infrastructure.Ner;

/// <summary>
/// Cased BERT WordPiece для закреплённого локального словаря.
/// Сохраняет исходные диапазоны, включая символы вне BMP и удалённые управляющие символы.
/// </summary>
internal sealed class NerTokenizer
{
    /// <summary>
    /// Предельная длина слова при разбиении на токены.
    /// </summary>
    private const int MaxWordRunes = 100;

    /// <summary>
    /// Идентификатор неизвестного токена.
    /// </summary>
    private const int UnknownId = 1;

    /// <summary>
    /// Неизменяемый словарь токенов модели.
    /// </summary>
    private readonly FrozenDictionary<string, int> _vocabulary;

    internal NerTokenizer(IReadOnlyDictionary<string, int> vocabulary)
    {
        ArgumentNullException.ThrowIfNull(vocabulary);

        _vocabulary = vocabulary.ToFrozenDictionary(StringComparer.Ordinal);

        if (!_vocabulary.TryGetValue(
                "[UNK]",
                out int unknownId) ||
            unknownId != UnknownId)
        {
            throw new InvalidOperationException("Некорректный словарь NER.");
        }
    }

    /// <summary>
    /// Читает словарь из проверенного tokenizer.json заданной модели.
    /// </summary>
    internal static NerTokenizer Create(byte[] json)
    {
        using var document = JsonDocument.Parse(json);
        JsonElement model = document.RootElement.GetProperty("model");

        if (model.GetProperty("type").GetString() != "WordPiece" ||
            model.GetProperty("continuing_subword_prefix").GetString() != "##" ||
            model.GetProperty("max_input_chars_per_word").GetInt32() != MaxWordRunes)
        {
            throw new InvalidOperationException("Неподдерживаемый тип словаря NER.");
        }

        var vocabulary = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (JsonProperty property in model.GetProperty("vocab").EnumerateObject())
        {
            vocabulary.Add(
                property.Name,
                property.Value.GetInt32());
        }

        return new NerTokenizer(vocabulary);
    }

    /// <summary>
    /// Не создаёт специальные токены из содержимого документа: их добавляет модель для каждого окна.
    /// </summary>
    internal IReadOnlyList<NerToken> Tokenize(
        string text,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);

        cancellationToken.ThrowIfCancellationRequested();

        var result = new List<NerToken>();
        var word = new StringBuilder(MaxWordRunes);
        var offsets = new List<RuneOffset>(MaxWordRunes);

        int wordStart = -1;
        int wordEnd = 0;
        int runeCount = 0;
        Span<char> runeBuffer = stackalloc char[2];

        for (int position = 0; position < text.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();

            OperationStatus status = Rune.DecodeFromUtf16(
                text.AsSpan(position),
                out Rune rune,
                out int consumed);

            if (status != OperationStatus.Done)
            {
                consumed = 1;
                rune = Rune.ReplacementChar;
            }

            int start = position;
            position += consumed;

            if (IsWhitespace(rune))
            {
                FlushWord(
                    word,
                    offsets,
                    result,
                    wordStart,
                    wordEnd,
                    runeCount);

                wordStart = -1;
                runeCount = 0;
                continue;
            }

            if (IsDiscarded(rune))
            {
                continue;
            }

            if (IsPunctuation(rune) || IsChinese(rune))
            {
                FlushWord(
                    word,
                    offsets,
                    result,
                    wordStart,
                    wordEnd,
                    runeCount);

                wordStart = -1;
                runeCount = 0;

                string value = rune.ToString();

                if (!_vocabulary.TryGetValue(
                        value,
                        out int id))
                {
                    id = UnknownId;
                }

                result.Add(new NerToken(
                    id,
                    start,
                    consumed,
                    false));

                continue;
            }

            if (wordStart < 0)
            {
                wordStart = start;
            }

            wordEnd = position;
            runeCount++;

            // Ограничиваем рабочую область: сверхдлинный непрерывный фрагмент станет одним UNK.
            if (runeCount <= MaxWordRunes)
            {
                offsets.Add(new RuneOffset(
                    word.Length,
                    start,
                    position));

                int written = rune.EncodeToUtf16(runeBuffer);
                word.Append(runeBuffer[..written]);
            }
        }

        FlushWord(
            word,
            offsets,
            result,
            wordStart,
            wordEnd,
            runeCount);

        return result;
    }

    /// <summary>
    /// Завершает накопленное слово для разбиения на токены.
    /// </summary>
    private void FlushWord(
        StringBuilder word,
        List<RuneOffset> offsets,
        List<NerToken> result,
        int wordStart,
        int wordEnd,
        int runeCount)
    {
        if (wordStart < 0)
        {
            return;
        }

        if (runeCount > MaxWordRunes)
        {
            result.Add(new NerToken(
                UnknownId,
                wordStart,
                wordEnd - wordStart,
                false));
        }
        else
        {
            AddWordPieces(
                word.ToString(),
                offsets,
                result,
                wordStart,
                wordEnd);
        }

        word.Clear();
        offsets.Clear();
    }

    /// <summary>
    /// Разбивает слово по словарю WordPiece с сохранением координат.
    /// </summary>
    private void AddWordPieces(
        string word,
        List<RuneOffset> offsets,
        List<NerToken> result,
        int wordStart,
        int wordEnd)
    {
        int initialCount = result.Count;
        int start = 0;

        while (start < offsets.Count)
        {
            int end = offsets.Count;
            int id = UnknownId;

            while (end > start)
            {
                int localStart = offsets[start].NormalizedStart;
                int localEnd = end == offsets.Count
                    ? word.Length
                    : offsets[end].NormalizedStart;

                string value = word[localStart..localEnd];

                if (start > 0)
                {
                    value = "##" + value;
                }

                if (_vocabulary.TryGetValue(
                        value,
                        out id))
                {
                    break;
                }

                end--;
            }

            if (end == start)
            {
                // Частичное слово с неизвестным окончанием не должно выдавать ложные подслова.
                result.RemoveRange(
                    initialCount,
                    result.Count - initialCount);

                result.Add(new NerToken(
                    UnknownId,
                    wordStart,
                    wordEnd - wordStart,
                    false));

                return;
            }

            int sourceStart = offsets[start].SourceStart;
            int sourceEnd = offsets[end - 1].SourceEnd;

            result.Add(new NerToken(
                id,
                sourceStart,
                sourceEnd - sourceStart,
                start != 0));

            start = end;
        }
    }

    /// <summary>
    /// Определяет пробельный разделитель токенизатора.
    /// </summary>
    private static bool IsWhitespace(Rune rune)
    {
        return rune.Value is ' ' or '\t' or '\n' or '\r' ||
               Rune.GetUnicodeCategory(rune) == UnicodeCategory.SpaceSeparator;
    }

    /// <summary>
    /// Определяет символ, который пропускается при токенизации.
    /// </summary>
    private static bool IsDiscarded(Rune rune)
    {
        return rune.Value is 0 or 0xFFFD ||
               Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format;
    }

    /// <summary>
    /// Определяет пунктуацию, отделяющую токены.
    /// </summary>
    private static bool IsPunctuation(Rune rune)
    {
        int value = rune.Value;

        return value is >= 33 and <= 47 or >= 58 and <= 64 or >= 91 and <= 96 or >= 123 and <= 126 ||
               Rune.GetUnicodeCategory(rune) is UnicodeCategory.ConnectorPunctuation
                   or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation
                   or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation
                   or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation;
    }

    /// <summary>
    /// Определяет китайский иероглиф для отдельной токенизации.
    /// </summary>
    private static bool IsChinese(Rune rune)
    {
        return rune.Value is >= 0x4E00 and <= 0x9FFF
            or >= 0x3400 and <= 0x4DBF
            or >= 0x20000 and <= 0x2A6DF
            or >= 0x2A700 and <= 0x2B73F
            or >= 0x2B740 and <= 0x2B81F
            or >= 0x2B820 and <= 0x2CEAF
            or >= 0xF900 and <= 0xFAFF
            or >= 0x2F800 and <= 0x2FA1F;
    }

    /// <summary>
    /// Сохраняет Unicode-символ и его исходное смещение.
    /// </summary>
    private readonly record struct RuneOffset(
        int NormalizedStart,
        int SourceStart,
        int SourceEnd);
}
