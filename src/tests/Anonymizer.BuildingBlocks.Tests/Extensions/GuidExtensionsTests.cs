using Anonymizer.BuildingBlocks.Extensions;

using Xunit;

namespace Anonymizer.BuildingBlocks.Tests.Extensions;

/// <summary>
/// Проверяет получение непустого идентификатора из nullable Guid.
/// </summary>
public sealed class GuidExtensionsTests
{
    /// <summary>
    /// Проверяет отказ при отсутствии идентификатора.
    /// </summary>
    [Fact]
    public void TryGetNonEmpty_Null_ReturnsFalse()
    {
        Guid? value = null;

        Assert.False(value.TryGetNonEmpty(out Guid result));
        Assert.Equal(Guid.Empty, result);
    }

    /// <summary>
    /// Проверяет отказ при пустом идентификаторе.
    /// </summary>
    [Fact]
    public void TryGetNonEmpty_Empty_ReturnsFalse()
    {
        Guid? value = Guid.Empty;

        Assert.False(value.TryGetNonEmpty(out Guid result));
        Assert.Equal(Guid.Empty, result);
    }

    /// <summary>
    /// Проверяет возврат исходного непустого идентификатора.
    /// </summary>
    [Fact]
    public void TryGetNonEmpty_NonEmpty_ReturnsOriginalIdentifier()
    {
        Guid? value = Guid.Parse("01900000-0000-7000-8000-000000000001");

        Assert.True(value.TryGetNonEmpty(out Guid result));
        Assert.Equal(value.Value, result);
    }
}
