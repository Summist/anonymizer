using Anonymizer.Anonymization.Application.Features.ScanText;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Application.Features.ScanText;

/// <summary>
/// Проверяет контракт данных запроса <see cref="ScanTextQuery"/>.
/// </summary>
/// <remarks>
/// Автоматически сгенерированный <c>ToString</c> позиционной записи раскрыл бы исходный текст,
/// поэтому запрос обязан переопределять его безопасное представление.
/// </remarks>
public sealed class ScanTextQueryTests
{
    /// <summary>
    /// Проверяет, что строковое представление запроса не раскрывает исходный текст.
    /// </summary>
    [Fact]
    public void ScanTextQuery_ToString_DoesNotExposeText()
    {
        // Автоматический ToString записи напечатал бы Text, поэтому запрос обязан переопределить его.
        const string text = "Синтетический текст, который нельзя печатать в логах.";
        var query = new ScanTextQuery(text);

        // Свойство хранит текст без изменений, а ToString возвращает только имя типа.
        Assert.Equal(text, query.Text);
        Assert.Equal(nameof(ScanTextQuery), query.ToString());
        Assert.DoesNotContain(text, query.ToString());
    }
}
