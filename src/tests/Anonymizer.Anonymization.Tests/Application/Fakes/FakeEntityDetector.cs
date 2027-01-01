using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

namespace Anonymizer.Anonymization.Tests.Application.Fakes;

/// <summary>
/// Управляемая реализация <see cref="IEntityDetector"/> для unit-тестов Application.
/// </summary>
/// <remarks>
/// Позволяет вернуть заранее заданные находки или <see langword="null"/>, выбросить исключение
/// и проверить переданные окно текста и токен отмены без запуска реальных правил или NER.
/// </remarks>
public sealed class FakeEntityDetector : IEntityDetector
{
    /// <summary>
    /// Создаёт фейковый детектор с заранее заданными находками.
    /// </summary>
    /// <param name="findings">Находки, которые вернёт детектор; по умолчанию список пуст.</param>
    public FakeEntityDetector(params Finding[] findings)
    {
        // Копируем массив, чтобы изменение исходного массива в тесте не меняло поведение детектора.
        Findings = findings.ToArray();
    }

    /// <summary>
    /// Возвращает или задаёт список находок, который вернёт детектор; <see langword="null"/> имитирует нарушение контракта.
    /// </summary>
    public IReadOnlyList<Finding>? Findings { get; set; }

    /// <summary>
    /// Возвращает или задаёт исключение, выбрасываемое детектором вместо возврата находок.
    /// </summary>
    public Exception? ExceptionToThrow { get; set; }

    /// <summary>
    /// Возвращает или задаёт действие, выполняемое во время вызова детектора до возврата результата.
    /// </summary>
    /// <remarks>
    /// Используется для имитации отмены или побочного эффекта в момент работы детектора.
    /// </remarks>
    public Action? OnDetect { get; set; }

    /// <summary>
    /// Возвращает количество вызовов детектора.
    /// </summary>
    public int CallCount { get; private set; }

    /// <summary>
    /// Возвращает окно текста, переданное в последнем вызове, или <see langword="null"/>.
    /// </summary>
    public SourceText? ReceivedText { get; private set; }

    /// <summary>
    /// Возвращает токен отмены, переданный в последнем вызове.
    /// </summary>
    public CancellationToken ReceivedCancellationToken { get; private set; }

    /// <summary>
    /// Фиксирует аргументы вызова и возвращает заранее заданные находки или выбрасывает исключение.
    /// </summary>
    /// <param name="text">Окно текста, в котором детектор должен искать находки.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с заранее заданным списком находок; он может быть <see langword="null"/> в тесте нарушения контракта.</returns>
    /// <exception cref="Exception">Исключение, заданное в <see cref="ExceptionToThrow"/>.</exception>
    public Task<IReadOnlyList<Finding>> DetectAsync(
        SourceText text,
        CancellationToken cancellationToken)
    {
        // Фиксируем вызов и аргументы до возможного исключения, чтобы тест мог проверить факт вызова и переданный токен.
        CallCount++;
        ReceivedText = text;
        ReceivedCancellationToken = cancellationToken;

        // Действие позволяет сымитировать отмену или побочный эффект во время работы детектора.
        OnDetect?.Invoke();

        // Исключение имитирует сбой детектора; оно должно дойти до вызывающего кода без частичного результата.
        if (ExceptionToThrow is not null)
        {
            throw ExceptionToThrow;
        }

        // null в Findings намеренно возвращается как есть, чтобы проверить обработку нарушения контракта.
        return Task.FromResult(Findings!);
    }
}
