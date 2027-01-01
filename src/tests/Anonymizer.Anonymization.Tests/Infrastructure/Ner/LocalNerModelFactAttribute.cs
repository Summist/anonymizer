using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.Ner;

/// <summary>
/// Запускает реальную NER-модель только при наличии явно настроенного локального комплекта.
/// </summary>
public sealed class LocalNerModelFactAttribute : FactAttribute
{
    internal const string VariableName = "ANONYMIZER_TEST_NER_DIR";

    /// <summary>
    /// Помечает проверку как пропущенную, если веса не установлены.
    /// </summary>
    public LocalNerModelFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(VariableName)))
        {
            Skip = "Не задан абсолютный путь к локальному комплекту ANONYMIZER_TEST_NER_DIR.";
        }
    }
}
