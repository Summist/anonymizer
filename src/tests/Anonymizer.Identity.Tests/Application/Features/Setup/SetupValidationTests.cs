using Anonymizer.BuildingBlocks.Pipeline.Adapters;
using Anonymizer.BuildingBlocks.Pipeline.Decorators;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Tests.Application.Fakes;

using Xunit;

namespace Anonymizer.Identity.Tests.Application.Features.Setup;

/// <summary>
/// Проверяет связку Setup: реальный FluentValidation → ValidationDecorator → CommandHandlerAdapter → бизнес-обработчик.
/// </summary>
public sealed class SetupValidationTests
{
    private static readonly DateTimeOffset _createdAtUtc = new(
        2026,
        12,
        21,
        12,
        0,
        0,
        TimeSpan.Zero);

    /// <summary>
    /// Проверяет, что невалидный ввод возвращает PipelineError с ValidationFailed и не вызывает сервис setup.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_InvalidInput_ReturnsPipelineErrorWithValidationFailedWithoutCallingSetup()
    {
        // Создаём реальный бизнес-обработчик с фейковым сервисом и оборачиваем его в валидируемый конвейер.
        var setup = new FakeInitialSetupService();
        var handler = new SetupCommandHandler(
            setup,
            new FakeTimeProvider(_createdAtUtc));
        ValidationDecorator<SetupCommand, SetupResult> pipeline = CreatePipeline(handler);
        var command = new SetupCommand(
            "not-an-email",
            "admin",
            "short",
            "Иван",
            "Иванов",
            setupSecret: new string(
                'A',
                64),
            patronymic: "Иванович");

        // Вызываем конвейер с ошибками email и пароля.
        Result<SetupResult, PipelineError> outer =
            await pipeline.ExecuteAsync(
                command,
                CancellationToken.None);

        // Ошибки находятся в PipelineError.ValidationFailed снаружи бизнес-union и читаются первым вариантом.
        PipelineError error = Assert.IsType<PipelineError>(outer.Value);
        ValidationFailed failed = Assert.IsType<ValidationFailed>(error.Value);

        Assert.Collection(
            failed.Errors,
            fieldError =>
            {
                Assert.Equal("email", fieldError.Field);
                Assert.Equal("Укажите корректный email.", fieldError.Message);
            },
            fieldError =>
            {
                Assert.Equal("password", fieldError.Field);
                Assert.Equal("Пароль должен содержать от 12 до 128 символов.", fieldError.Message);
            });
        Assert.Equal(0, setup.CallCount);
    }

    /// <summary>
    /// Проверяет, что валидная команда доходит до бизнес-обработчика и возвращает SetupResult внутри внешнего успеха.
    /// </summary>
    [Fact]
    public async Task ExecuteAsync_ValidInput_ReturnsSetupResultInsideOuterSuccess()
    {
        // Фейковый сервис без администратора возвращает бизнес-вариант SetupAlreadyInitialized.
        var setup = new FakeInitialSetupService();
        var handler = new SetupCommandHandler(
            setup,
            new FakeTimeProvider(_createdAtUtc));
        ValidationDecorator<SetupCommand, SetupResult> pipeline = CreatePipeline(handler);
        var command = new SetupCommand(
            "admin@example.test",
            "admin",
            "correct-horse-battery",
            "Иван",
            "Иванов",
            setupSecret: new string(
                'A',
                64),
            patronymic: "Иванович");

        // Конвейер успешно валидирует ввод и один раз вызывает бизнес-обработчик.
        Result<SetupResult, PipelineError> outer =
            await pipeline.ExecuteAsync(
                command,
                CancellationToken.None);

        // Внешний успех содержит бизнес-union, а внутри него — ожидаемый бизнес-вариант, а не PipelineError.
        SetupResult business = Assert.IsType<SetupResult>(outer.Value);

        Assert.IsType<SetupAlreadyInitialized>(business.Value);
        Assert.Equal(1, setup.CallCount);
    }

    /// <summary>
    /// Создаёт реальную цепочку валидации и адаптера для команды Setup.
    /// </summary>
    /// <param name="handler">Бизнес-обработчик команды Setup.</param>
    /// <returns>Внешний конвейер с реальным SetupCommandValidator.</returns>
    private static ValidationDecorator<SetupCommand, SetupResult> CreatePipeline(
        SetupCommandHandler handler)
    {
        // Адаптер помещает бизнес-результат в успешный внешний Result, а декоратор проверяет вход.
        var adapter = new CommandHandlerAdapter<SetupCommand, SetupResult>(handler);

        return new ValidationDecorator<SetupCommand, SetupResult>(
            adapter,
            [new SetupCommandValidator()]);
    }
}
