using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Unicode;

using Anonymizer.Notifications.Application.Abstractions.Templates;

using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

using AccountEmailPage = Anonymizer.Notifications.Infrastructure.Emails.Templates.Infrastructure_Emails_Templates_AccountEmail;

namespace Anonymizer.Notifications.Infrastructure.Emails.Templates;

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
    /// Преобразование данных одного сценария в содержимое макета.
    /// </summary>
    private readonly Func<TModel, AccountEmailContent> _compose;

    /// <summary>
    /// Задаёт способ формирования содержимого конкретного письма.
    /// </summary>
    /// <param name="compose">Преобразование модели в данные общего макета.</param>
    /// <exception cref="ArgumentNullException">Не передан способ формирования содержимого.</exception>
    public RazorEmailTemplateRenderer(Func<TModel, AccountEmailContent> compose)
    {
        // Модель определяется типом регистрации, без выбора файла по внешним данным.
        ArgumentNullException.ThrowIfNull(compose);
        _compose = compose;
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
        // Содержимое вычисляем один раз для обеих версий.
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(model);
        AccountEmailContent content = _compose(model);

        // Каждому письму принадлежат собственные страница, данные и буфер вывода.
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var data = new ViewDataDictionary<AccountEmailContent>(_metadata, new ModelStateDictionary()) { Model = content };
        var page = new AccountEmailPage
        {
            ViewContext = new ViewContext { Writer = writer, ViewData = data },
            ViewData = data,
            HtmlEncoder = _encoder
        };
        await page.ExecuteAsync().ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return new RenderedEmail(content.Subject, content.ToPlainText(), writer.ToString());
    }
}
