namespace Anonymizer.Anonymization.Infrastructure.Ner;

/// <summary>
/// Токен словаря с диапазоном по UTF-16 исходной строки.
/// </summary>
internal readonly record struct NerToken(
    int Id,
    int Start,
    int Length,
    bool IsContinuation);
