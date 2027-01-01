namespace Anonymizer.Identity.Presentation.Endpoints;

/// <summary>
/// Пути, общие для страниц хоста, ссылок в письмах и команд Identity.
/// </summary>
public static class EmailActionRoutes
{
    /// <summary>
    /// Подтверждение электронной почты.
    /// </summary>
    public const string ConfirmEmail = "/account/confirm-email";

    /// <summary>
    /// Установка нового пароля по одноразовой ссылке.
    /// </summary>
    public const string ResetPassword = "/account/reset-password";
}
