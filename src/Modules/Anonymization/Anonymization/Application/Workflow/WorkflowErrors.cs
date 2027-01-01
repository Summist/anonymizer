using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Формирует ожидаемые отказы сценария без исходных данных.
/// </summary>
internal static class WorkflowErrors
{
    /// <summary>
    /// Формирует безопасный отказ проверки входных данных.
    /// </summary>
    internal static OperationError Input(string code)
    {
        return new OperationError(
            code,
            "Данные операции не прошли проверку.");
    }

    /// <summary>
    /// Формирует безопасный отказ перехода состояния.
    /// </summary>
    internal static OperationError Conflict(string code)
    {
        return new OperationError(
            code,
            "Состояние задания изменилось или операция недоступна.");
    }

    /// <summary>
    /// Возвращает одинаковый отказ отсутствующего и чужого задания.
    /// </summary>
    internal static OperationError NotFound()
    {
        return new OperationError(
            "anonymization.not_found",
            "Задание или результат не найден.");
    }
}