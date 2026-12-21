namespace Anonymizer.Integration.Tests;

/// <summary>
/// Представляет синтетическую строку тестовой таблицы <c>transaction_probes</c>.
/// </summary>
internal sealed class TransactionProbe
{
    /// <summary>
    /// Возвращает или задаёт идентификатор строки.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// Возвращает или задаёт синтетическое значение строки.
    /// </summary>
    public string Payload { get; set; } = string.Empty;
}
