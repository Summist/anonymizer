using Anonymizer.Identity.Domain.Users.Rules;

namespace Anonymizer.Identity.Benchmarks;

/// <summary>
/// Проверяет перед замерами, что все варианты нормализации ФИО и production-метод дают одинаковый результат на каждом наборе.
/// </summary>
internal static class PersonNameNormalizationGuard
{
    /// <summary>
    /// Сверяет результаты всех реализаций с эталонными значениями синтетических наборов.
    /// </summary>
    /// <exception cref="InvalidOperationException">Хотя бы одна реализация вернула результат, отличный от эталона.</exception>
    internal static void Verify()
    {
        // Перебираем все наборы и для каждого сравниваем три варианта и текущий production-метод с ожидаемой строкой.
        foreach (string name in PersonNameSamples.Names)
        {
            (string? input, string expected) = PersonNameSamples.Resolve(name);
            EnsureEqual(
                name,
                nameof(PersonNameNormalizationVariants.Baseline),
                expected,
                PersonNameNormalizationVariants.Baseline(input));
            EnsureEqual(
                name,
                nameof(PersonNameNormalizationVariants.FastPath),
                expected,
                PersonNameNormalizationVariants.FastPath(input));
            EnsureEqual(
                name,
                nameof(PersonNameNormalizationVariants.StringCreate),
                expected,
                PersonNameNormalizationVariants.StringCreate(input));
            EnsureEqual(
                name,
                nameof(PersonNameRules.Normalize),
                expected,
                PersonNameRules.Normalize(input));
        }
    }

    /// <summary>
    /// Сравнивает фактический результат реализации с эталоном и при расхождении сообщает только имена набора и реализации.
    /// </summary>
    /// <param name="sampleName">Идентификатор синтетического набора.</param>
    /// <param name="implementationName">Имя проверяемой реализации.</param>
    /// <param name="expected">Ожидаемый нормализованный результат.</param>
    /// <param name="actual">Фактический результат реализации.</param>
    /// <exception cref="InvalidOperationException">Результат не совпадает с эталоном.</exception>
    private static void EnsureEqual(
        string sampleName,
        string implementationName,
        string expected,
        string actual)
    {
        // Сравниваем строки ordinally и не выводим в сообщение содержимое значения, только длины для диагностики.
        if (!string.Equals(
            expected,
            actual,
            StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Реализация {implementationName} вернула неожиданный результат на наборе «{sampleName}»: "
                + $"ожидалось символов — {expected.Length}, получено — {actual.Length}.");
        }
    }
}
