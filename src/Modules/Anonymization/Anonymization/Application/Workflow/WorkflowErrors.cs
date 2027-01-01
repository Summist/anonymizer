using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Формирует ожидаемые отказы сценария без исходных данных.
/// </summary>
internal static class WorkflowErrors
{
    internal static OperationError Input(string code)
    {
        return new OperationError(
            code,
            "Данные операции не прошли проверку.");
    }

    internal static OperationError Conflict(string code)
    {
        return new OperationError(
            code,
            "Состояние задания изменилось или операция недоступна.");
    }

    internal static OperationError NotFound()
    {
        return new OperationError(
            "anonymization.not_found",
            "Задание или результат не найден.");
    }
}