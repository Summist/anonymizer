using System.Reflection;

using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.BuildingBlocks.Tests.Results;

/// <summary>
/// Проверяет общий union ошибок конвейера и его безопасные варианты без данных.
/// </summary>
public sealed class PipelineErrorTests
{
    /// <summary>
    /// Проверяет, что вариант <see cref="ValidationFailed"/> сохраняет исходный объект ошибок валидации.
    /// </summary>
    [Fact]
    public void PipelineError_ValidationFailedVariant_KeepsValidationErrors()
    {
        // Создаём ошибку валидации с синтетическими данными и помещаем её в union.
        var validationFailed = new ValidationFailed([new FieldError(
            "email",
            "Укажите email.")]);
        PipelineError error = validationFailed;

        // Чтение варианта возвращает тот же объект с исходными ошибками полей.
        ValidationFailed stored = Assert.IsType<ValidationFailed>(error.Value);

        Assert.Same(validationFailed, stored);

        FieldError fieldError = Assert.Single(stored.Errors);

        Assert.Equal("email", fieldError.Field);
        Assert.Equal("Укажите email.", fieldError.Message);
    }

    /// <summary>
    /// Проверяет, что вариант <see cref="Unauthenticated"/> не содержит данных и читается как собственный тип.
    /// </summary>
    [Fact]
    public void PipelineError_UnauthenticatedVariant_KeepsOutcomeWithoutData()
    {
        // Аутентификация не подтверждена: вариант не несёт причины, имени пользователя или иных данных.
        var unauthenticated = new Unauthenticated();
        PipelineError error = unauthenticated;

        // Union сохраняет именно вариант Unauthenticated.
        Unauthenticated stored = Assert.IsType<Unauthenticated>(error.Value);

        Assert.Same(unauthenticated, stored);
    }

    /// <summary>
    /// Проверяет, что вариант <see cref="Forbidden"/> не содержит данных и читается как собственный тип.
    /// </summary>
    [Fact]
    public void PipelineError_ForbiddenVariant_KeepsOutcomeWithoutData()
    {
        // Прав недостаточно: вариант не раскрывает, какое разрешение отсутствует или кто вызвал команду.
        var forbidden = new Forbidden();
        PipelineError error = forbidden;

        // Union сохраняет именно вариант Forbidden.
        Forbidden stored = Assert.IsType<Forbidden>(error.Value);

        Assert.Same(forbidden, stored);
    }

    /// <summary>
    /// Проверяет вложенное чтение ошибки конвейера внутри внешнего <see cref="Result{TValue, TError}"/> для отказа в доступе.
    /// </summary>
    [Fact]
    public void PipelineError_InResult_NestedReadReturnsForbiddenVariant()
    {
        // Ошибка конвейера может быть TError внешнего Result; читаем оба уровня по одному варианту.
        PipelineError error = new Forbidden();
        Result<string, PipelineError> result = error;

        // Сначала внешний union содержит PipelineError, затем внутренний — Forbidden.
        PipelineError storedError = Assert.IsType<PipelineError>(result.Value);
        Forbidden storedForbidden = Assert.IsType<Forbidden>(storedError.Value);

        Assert.NotNull(storedForbidden);
    }

    /// <summary>
    /// Проверяет вложенное чтение ошибки валидации внутри внешнего <see cref="Result{TValue, TError}"/>.
    /// </summary>
    [Fact]
    public void PipelineError_InResult_NestedReadReturnsValidationFailedVariant()
    {
        // Ошибка валидации остаётся отдельным вариантом внутри PipelineError, а не смешивается с отказами доступа.
        var validationFailed = new ValidationFailed([new FieldError(
            "name",
            "Укажите имя.")]);
        PipelineError error = validationFailed;
        Result<int, PipelineError> result = error;

        // Двухуровневое чтение возвращает исходный объект ValidationFailed.
        PipelineError storedError = Assert.IsType<PipelineError>(result.Value);
        ValidationFailed stored = Assert.IsType<ValidationFailed>(storedError.Value);

        Assert.Same(validationFailed, stored);
    }

    /// <summary>
    /// Проверяет, что <see cref="Unauthenticated"/> является закрытым record без публичного состояния и чувствительного текста.
    /// </summary>
    [Fact]
    public void Unauthenticated_Record_HasNoPublicStateAndNoSensitiveText()
    {
        // Вариант отказа не должен хранить идентификатор, причину или иные данные пользователя.
        var first = new Unauthenticated();
        var second = new Unauthenticated();

        // У типа нет публичных свойств и полей, экземпляры равны, а строковое представление содержит только имя типа и пустые скобки.
        Assert.True(typeof(Unauthenticated).IsSealed);
        Assert.Empty(typeof(Unauthenticated).GetProperties(BindingFlags.Public | BindingFlags.Instance));
        Assert.Empty(typeof(Unauthenticated).GetFields(BindingFlags.Public | BindingFlags.Instance));
        Assert.Equal(first, second);
        Assert.Equal($"{nameof(Unauthenticated)} {{ }}", first.ToString());
    }

    /// <summary>
    /// Проверяет, что <see cref="Forbidden"/> является закрытым record без публичного состояния и чувствительного текста.
    /// </summary>
    [Fact]
    public void Forbidden_Record_HasNoPublicStateAndNoSensitiveText()
    {
        // Отказ в доступе не должен хранить имя разрешения, идентификатор пользователя или иную причину.
        var first = new Forbidden();
        var second = new Forbidden();

        // У типа нет публичных свойств и полей, экземпляры равны, а строковое представление содержит только имя типа и пустые скобки.
        Assert.True(typeof(Forbidden).IsSealed);
        Assert.Empty(typeof(Forbidden).GetProperties(BindingFlags.Public | BindingFlags.Instance));
        Assert.Empty(typeof(Forbidden).GetFields(BindingFlags.Public | BindingFlags.Instance));
        Assert.Equal(first, second);
        Assert.Equal($"{nameof(Forbidden)} {{ }}", first.ToString());
    }
}
