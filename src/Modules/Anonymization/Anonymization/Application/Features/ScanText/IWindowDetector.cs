using Anonymizer.Anonymization.Application.Abstractions;

namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>
/// Детектор, для которого известна конечная область влияния каждой начальной позиции.
/// </summary>
/// <remarks>
/// Все размеры заданы в кодовых единицах UTF-16. При наличии заявленного контекста
/// детектор обязан выдавать те же совпадения по началу, что и на целом документе.
/// Детекторы с неограниченными совпадениями или зависящие от глобального состояния
/// не должны реализовывать этот контракт.
/// </remarks>
public interface IWindowDetector : IEntityDetector
{
    /// <summary>
    /// Верхняя граница длины одной находки.
    /// </summary>
    int MaxLength { get; }

    /// <summary>
    /// Необходимый контекст перед началом находки.
    /// </summary>
    int LeftContext { get; }

    /// <summary>
    /// Необходимый контекст после конца находки.
    /// </summary>
    int RightContext { get; }

    /// <summary>
    /// Записывает находки с локальными координатами, не удерживая окно после возврата.
    /// </summary>
    /// <param name="text">Окно с контекстом, включая соседние участки.</param>
    /// <param name="offset">Глобальное начало окна для распознавания начала документа.</param>
    /// <param name="final">Правая граница совпадает с концом документа.</param>
    /// <param name="output">Приёмник локальных находок для текущего детектора.</param>
    /// <param name="token">Сигнал отмены.</param>
    void DetectWindow(
        ReadOnlySpan<char> text,
        long offset,
        bool final,
        ref WindowFindings output,
        CancellationToken token);
}
