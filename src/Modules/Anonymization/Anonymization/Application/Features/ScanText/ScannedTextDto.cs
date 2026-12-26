namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>
/// Содержит результат успешного сканирования текста: нормализованные кандидаты-находки.
/// </summary>
/// <param name="Findings">Находки, упорядоченные по началу, длине и категории, без точных дубликатов.</param>
/// <remarks>
/// DTO не содержит исходный текст и сниппеты: они не покидают сценарий сканирования.<br/>
/// Пересекающиеся находки сохраняются для последующего ревью; слияние гипотез здесь не выполняется.
/// </remarks>
public sealed record ScannedTextDto(IReadOnlyList<FindingDto> Findings);
