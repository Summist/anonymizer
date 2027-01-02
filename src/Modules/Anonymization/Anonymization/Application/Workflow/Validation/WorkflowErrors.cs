using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Формирует ожидаемые отказы сценария без исходных данных.
/// </summary>
/// <remarks>
/// Фабрика объединяет машинный код и единообразное сообщение без исходного документа; конкретный код задаёт вызывающий сценарий.
/// Отсутствующее и чужое задание намеренно не различаются в ответе.
/// </remarks>
public static class WorkflowErrors
{
    /// <summary>
    /// Формирует безопасный отказ проверки входных данных.
    /// </summary>
    /// <param name="code">Безопасный машинный код причины отклонения входных данных.</param>
    /// <returns>Ошибка с указанным кодом и единым сообщением о недопустимых данных.</returns>
    public static OperationError Input(string code)
    {
        return new OperationError(
            code,
            "Данные операции не прошли проверку.");
    }

    /// <summary>
    /// Формирует безопасный отказ перехода состояния.
    /// </summary>
    /// <param name="code">Безопасный машинный код конфликта текущего состояния или операции.</param>
    /// <returns>Ошибка с указанным кодом и единым сообщением о конфликте состояния.</returns>
    public static OperationError Conflict(string code)
    {
        return new OperationError(
            code,
            "Состояние задания изменилось или операция недоступна.");
    }

    /// <summary>
    /// Возвращает одинаковый отказ отсутствующего и чужого задания.
    /// </summary>
    /// <returns>Ошибка anonymization.not_found с общим сообщением без раскрытия принадлежности задания или результата.</returns>
    public static OperationError NotFound()
    {
        return new OperationError(
            "anonymization.not_found",
            "Задание или результат не найден.");
    }
}
