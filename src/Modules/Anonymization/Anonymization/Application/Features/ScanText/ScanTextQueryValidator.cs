using FluentValidation;

namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>
/// Проверяет входные данные запроса сканирования текста.
/// </summary>
/// <remarks>
/// Валидатор проверяет только наличие непустого текста и его длину в UTF-16-единицах.<br/>
/// Инварианты находок — диапазоны, суррогатные пары и категории — проверяются в сценарии и домене, а не здесь.<br/>
/// Текст не обрезается и не нормализуется: координаты находок должны относиться к исходной строке.<br/>
/// Сообщения не содержат исходный текст.
/// </remarks>
public sealed class ScanTextQueryValidator : AbstractValidator<ScanTextQuery>
{
    /// <summary>
    /// Максимальная допустимая длина текста запроса в кодовых единицах UTF-16.
    /// </summary>
    private const int MaxTextLength = 1_000_000;

    /// <summary>
    /// Создаёт валидатор запроса сканирования текста.
    /// </summary>
    public ScanTextQueryValidator()
    {
        // Текст обязателен: null, пустая строка и строка из одних пробелов отклоняются до вызова детекторов.
        RuleFor(query => query.Text)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .WithMessage("Укажите текст для проверки.");

        // Длина считается в UTF-16-единицах, как и координаты находок; верхняя граница включительна.
        RuleFor(query => query.Text)
            .Cascade(CascadeMode.Stop)
            .MaximumLength(MaxTextLength)
            .WithMessage("Текст не может быть длиннее 1 000 000 символов (единиц кода UTF-16).");
    }
}
