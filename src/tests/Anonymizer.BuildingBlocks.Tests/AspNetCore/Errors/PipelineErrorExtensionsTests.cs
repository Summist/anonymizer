using System.Text.Json;

using Anonymizer.BuildingBlocks.AspNetCore.Errors;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.BuildingBlocks.Tests.AspNetCore.Errors;

/// <summary>
/// Проверяет HTTP-ответы для ошибок общего конвейера.
/// </summary>
public sealed class PipelineErrorExtensionsTests
{
    /// <summary>
    /// Проверяет группировку сообщений по полям с сохранением порядка ошибок.
    /// </summary>
    /// <returns>Задача проверки ответа с кодом 400.</returns>
    [Fact]
    public async Task ToProblem_ValidationFailed_GroupsMessagesByField()
    {
        // Между двумя ошибками одного поля есть ошибка другого поля.
        PipelineError error = new ValidationFailed(
        [
            new FieldError(
                "firstName",
                "Недопустимый символ."),
            new FieldError(
                "email",
                "Укажите адрес."),
            new FieldError(
                "firstName",
                "Имя слишком длинное.")
        ]);

        JsonElement problem = await ReadProblemAsync(
            error,
            StatusCodes.Status400BadRequest);

        // Клиент получает все сообщения с исходными именами полей.
        Assert.Equal(
            "pipeline.validation_failed",
            problem.GetProperty("code").GetString());
        Assert.Equal(
            "Проверьте введённые данные.",
            problem.GetProperty("title").GetString());

        JsonElement errors = problem.GetProperty("errors");
        Assert.Equal(
            2,
            errors.EnumerateObject().Count());
        Assert.Collection(
            errors.GetProperty("firstName").EnumerateArray(),
            message => Assert.Equal(
                "Недопустимый символ.",
                message.GetString()),
            message => Assert.Equal(
                "Имя слишком длинное.",
                message.GetString()));

        JsonElement email = Assert.Single(errors.GetProperty("email").EnumerateArray());
        Assert.Equal(
            "Укажите адрес.",
            email.GetString());
    }

    /// <summary>
    /// Проверяет отказ при отсутствии подтверждённой сессии.
    /// </summary>
    /// <returns>Задача проверки ответа с кодом 401.</returns>
    [Fact]
    public async Task ToProblem_Unauthenticated_ReturnsUnauthorized()
    {
        // Клиенту не передаём причину отклонения сессии.
        JsonElement problem = await ReadProblemAsync(
            new Unauthenticated(),
            StatusCodes.Status401Unauthorized);

        Assert.Equal(
            "pipeline.unauthenticated",
            problem.GetProperty("code").GetString());
        Assert.Equal(
            "Требуется вход в систему.",
            problem.GetProperty("title").GetString());
        Assert.False(problem.TryGetProperty(
            "detail",
            out _));
        Assert.False(problem.TryGetProperty(
            "errors",
            out _));
    }

    /// <summary>
    /// Проверяет отказ в доступе без сведений о недостающем разрешении.
    /// </summary>
    /// <returns>Задача проверки ответа с кодом 403.</returns>
    [Fact]
    public async Task ToProblem_Forbidden_ReturnsForbidden()
    {
        // Ответ не зависит от роли и правила доступа к операции.
        JsonElement problem = await ReadProblemAsync(
            new Forbidden(),
            StatusCodes.Status403Forbidden);

        Assert.Equal(
            "pipeline.forbidden",
            problem.GetProperty("code").GetString());
        Assert.Equal(
            "Доступ запрещён.",
            problem.GetProperty("title").GetString());
        Assert.False(problem.TryGetProperty(
            "detail",
            out _));
        Assert.False(problem.TryGetProperty(
            "errors",
            out _));
    }

    /// <summary>
    /// Выполняет результат в контексте запроса и проверяет общий формат ответа.
    /// </summary>
    /// <param name="error">Ошибка конвейера.</param>
    /// <param name="expectedStatus">Ожидаемый код состояния.</param>
    /// <returns>Сериализованное описание ошибки.</returns>
    private static async Task<JsonElement> ReadProblemAsync(
        PipelineError error,
        int expectedStatus)
    {
        // Проверяем фактический ответ без запуска сетевого сервера.
        await using ServiceProvider services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var body = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = body;

        await error.ToProblem().ExecuteAsync(context);

        // Код в теле ответа должен совпадать с кодом в строке состояния.
        Assert.Equal(
            expectedStatus,
            context.Response.StatusCode);
        Assert.StartsWith(
            "application/problem+json",
            context.Response.ContentType,
            StringComparison.Ordinal);

        body.Position = 0;
        JsonElement problem = await JsonSerializer.DeserializeAsync<JsonElement>(body);
        Assert.Equal(
            expectedStatus,
            problem.GetProperty("status").GetInt32());

        return problem;
    }
}
