using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;

using Anonymizer.Notifications.Application.Abstractions.Emails;

using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

using EmailLayout = Anonymizer.Notifications.Infrastructure.Emails.Templates.Shared.Infrastructure_Emails_Templates_Shared__Layout;

namespace Anonymizer.Notifications.Infrastructure.Emails.Rendering;

/// <summary>
/// Создаёт обе версии письма из общих данных без веб-сервера и чтения файлов.
/// </summary>
/// <typeparam name="TModel">Тип исходных данных конкретного письма.</typeparam>
internal sealed class RazorEmailTemplateRenderer<TModel> : IEmailTemplateRenderer<TModel>
    where TModel : class
{
    /// <summary>
    /// Кодировщик оставляет кириллицу читаемой и экранирует специальные символы разметки.
    /// </summary>
    private static readonly HtmlEncoder _encoder = HtmlEncoder.Create(
        UnicodeRanges.BasicLatin, UnicodeRanges.Cyrillic, UnicodeRanges.Latin1Supplement, UnicodeRanges.GeneralPunctuation);

    /// <summary>
    /// Источник метаданных для страницы без привязки к веб-приложению.
    /// </summary>
    private static readonly EmptyModelMetadataProvider _metadata = new EmptyModelMetadataProvider();

    /// <summary>
    /// Создаёт отдельную страницу для каждого вызова.
    /// </summary>
    private readonly Func<EmailPage<TModel>> _createPage;

    /// <summary>
    /// Задаёт способ формирования содержимого конкретного письма.
    /// </summary>
    /// <param name="createPage">Фабрика скомпилированной страницы конкретного письма.</param>
    /// <exception cref="ArgumentNullException">Не передана фабрика страницы.</exception>
    public RazorEmailTemplateRenderer(Func<EmailPage<TModel>> createPage)
    {
        // Модель определяется типом регистрации, без выбора файла по внешним данным.
        ArgumentNullException.ThrowIfNull(createPage);
        _createPage = createPage;
    }

    /// <summary>
    /// Формирует текст и разметку с помощью скомпилированного почтового макета.
    /// </summary>
    /// <param name="model">Данные конкретного уведомления.</param>
    /// <param name="cancellationToken">Токен отмены формирования.</param>
    /// <returns>Согласованные версии письма с общей темой.</returns>
    /// <exception cref="ArgumentNullException">Модель отсутствует.</exception>
    /// <exception cref="ArgumentException">Данные модели не подходят для шаблона.</exception>
    /// <exception cref="OperationCanceledException">Формирование отменено.</exception>
    public async Task<RenderedEmail> RenderAsync(TModel model, CancellationToken cancellationToken)
    {
        // Учитываем отмену до создания страницы.
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(model);
        EmailPage<TModel> page = _createPage();
        string body = await ExecuteAsync(page, model).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        // Только результат работы Razor уже экранирован и может быть вставлен в макет как разметка.
        var layout = new EmailLayout { BodyContent = new HtmlString(body), Preview = page.Message };
        string html = await ExecuteAsync(layout, page.Subject).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return new RenderedEmail(page.Subject, $"{page.TextBody}\n\n{EmailLayout.Footer}", html);
    }

    /// <summary>
    /// Выполняет страницу с собственными данными и буфером без веб-сервера.
    /// </summary>
    /// <typeparam name="T">Тип модели страницы.</typeparam>
    /// <param name="page">Страница письма или общий макет.</param>
    /// <param name="model">Данные страницы.</param>
    /// <returns>Разметка страницы с экранированными значениями.</returns>
    private static async Task<string> ExecuteAsync<T>(RazorPage<T> page, T model)
    {
        // Изолируем состояние одновременных вызовов одного обработчика.
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var data = new ViewDataDictionary<T>(_metadata, new ModelStateDictionary()) { Model = model };
        page.ViewContext = new ViewContext { Writer = writer, ViewData = data };
        page.ViewData = data;
        page.HtmlEncoder = _encoder;
        await page.ExecuteAsync().ConfigureAwait(false);
        return writer.ToString();
    }
}
