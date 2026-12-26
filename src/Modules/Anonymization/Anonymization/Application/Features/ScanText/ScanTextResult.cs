using Anonymizer.Anonymization.Application.Common;

namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>
/// Возвращает результат сценария сканирования текста.
/// </summary>
/// <remarks>
/// Успешный исход содержит нормализованные находки в <see cref="ScannedTextDto"/>.<br/>
/// Некорректный или слишком длинный вход даёт <see cref="ValidationFailed"/>.<br/>
/// Сбой детектора или нарушение контракта с его стороны не являются ожидаемым исходом и приводят к исключению.<br/>
/// Тип объявлен <see langword="readonly"/>: компилятор синтезирует union как неизменяемую структуру.
/// </remarks>
public readonly union ScanTextResult(ScannedTextDto, ValidationFailed);
