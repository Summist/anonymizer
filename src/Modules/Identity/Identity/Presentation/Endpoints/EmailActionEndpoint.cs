using Anonymizer.BuildingBlocks.AspNetCore.Errors;
using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Presentation.Endpoints.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Anonymizer.Identity.Presentation.Endpoints;

/// <summary>
/// Выполняет команды почтовых форм с одинаковым форматом ответа.
/// </summary>
internal static class EmailActionEndpoint
{
    /// <summary>
    /// Связывает почтовую форму с конвейером команды и описывает её ответы.
    /// </summary>
    /// <typeparam name="TCommand">Команда запроса письма или применения ссылки.</typeparam>
    /// <param name="group">Группа почтовых действий.</param>
    /// <param name="path">Путь отправки формы.</param>
    /// <param name="successStatus">Код принятого запроса или выполненного действия.</param>
    /// <returns>Построитель зарегистрированного маршрута.</returns>
    internal static RouteHandlerBuilder MapEmailAction<TCommand>(
        this RouteGroupBuilder group,
        string path,
        int successStatus)
        where TCommand : ICommand<Result<Unit, OperationError>>
    {
        // Команда поступает из тела запроса, а проверку полей выполняет её штатный конвейер.
        RouteHandlerBuilder endpoint = group.MapPost(
            path,
            async (
            [FromBody] TCommand command,
            [FromServices] IPipeline<TCommand, Result<Result<Unit, OperationError>, PipelineError>> pipeline,
            CancellationToken cancellationToken) =>
        {
            Result<Result<Unit, OperationError>, PipelineError> result =
                await pipeline
                    .ExecuteAsync(
                        command,
                        cancellationToken)
                    .ConfigureAwait(false);

            return ToResponse(
                result,
                successStatus);
        });

        return endpoint
            .WithDescription($"Передайте токен из GET {CsrfEndpoint.Path} в заголовке {CsrfEndpoint.HeaderName}.")
            .Produces(successStatus)
            .Produces(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status429TooManyRequests);
    }

    /// <summary>
    /// Преобразует результат команды в ответ без данных учётной записи и одноразовой ссылки.
    /// </summary>
    /// <param name="result">Результат конвейера почтовой формы.</param>
    /// <param name="successStatus">Код успешного ответа для выбранного действия.</param>
    /// <returns>Ответ для страницы подтверждения почты или сброса пароля.</returns>
    private static IResult ToResponse(
        Result<Result<Unit, OperationError>, PipelineError> result,
        int successStatus)
    {
        // Ошибки полей и недействительные ссылки дают одинаковый пустой ответ.
        return result switch
        {
            PipelineError error => error switch
            {
                ValidationFailed => TypedResults.BadRequest(),
                Unauthenticated or Forbidden => error.ToProblem()
            },

            Result<Unit, OperationError> outcome => outcome switch
            {
                OperationError => TypedResults.BadRequest(),
                Unit => TypedResults.StatusCode(successStatus)
            }
        };
    }
}
