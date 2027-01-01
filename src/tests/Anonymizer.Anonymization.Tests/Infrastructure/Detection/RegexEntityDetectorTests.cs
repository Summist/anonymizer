using System.Text.RegularExpressions;

using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.Anonymization.Infrastructure.Detection;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.Detection;

/// <summary>
/// Проверяет общую защиту приватности детекторов.
/// </summary>
public sealed class RegexEntityDetectorTests
{
    /// <summary>
    /// Проверяет, что исключение таймаута не раскрывает исходный текст.
    /// </summary>
    [Fact]
    public async Task DetectAsync_RegexTimeout_ThrowsSafeException()
    {
        const string input = "synthetic-secret";

        SourceText text = Assert.IsType<SourceText>(SourceText.Create(input).Value);

        var detector = new TimeoutDetector();

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => detector.DetectAsync(
                text,
                CancellationToken.None));

        Assert.DoesNotContain(
            input,
            error.ToString());

        Assert.Null(error.InnerException);
    }

    private sealed class TimeoutDetector : RegexEntityDetector
    {
        protected override void Detect(
            SourceText text,
            List<Finding> findings,
            CancellationToken cancellationToken)
        {
            throw new RegexMatchTimeoutException(
                text.Value,
                "test",
                TimeSpan.FromSeconds(2));
        }
    }
}