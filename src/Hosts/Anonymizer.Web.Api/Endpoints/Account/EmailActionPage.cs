using System.Security.Cryptography;

using Anonymizer.Identity.Domain.Users.Rules;
using Anonymizer.Identity.Presentation.Endpoints.Authentication;

namespace Anonymizer.Web.Api.Endpoints.Account;

/// <summary>
/// Страница запроса письма и применения ссылки без внешних ресурсов.
/// </summary>
internal static class EmailActionPage
{
    /// <summary>
    /// Возвращает форму, которая передаёт секрет только после действия пользователя.
    /// </summary>
    /// <param name="context">Контекст ответа.</param>
    /// <param name="reset">Признак страницы сброса пароля.</param>
    /// <returns>Страница без пользовательских данных.</returns>
    internal static IResult Show(
        HttpContext context,
        bool reset)
    {
        // Запрещаем кеширование, встраивание и загрузку стороннего кода.
        string nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18));
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";

        context.Response.Headers.ContentSecurityPolicy =
            $"default-src 'none'; script-src 'nonce-{nonce}'; style-src 'nonce-{nonce}'; " +
            "connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

        string title = reset ? "Сброс пароля" : "Подтверждение почты";
        string action = reset ? "Сохранить новый пароль" : "Подтвердить адрес";
        string done = reset ? "Пароль изменён. Войдите с новым паролем." : "Адрес подтверждён.";

        return Results.Content(
            $$"""
            <!doctype html>
            <html lang="ru">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>{{title}} · Анонимизатор</title>
              <style nonce="{{nonce}}">
                body { margin: 0; background: #f3f6fa; color: #17243b; font: 1rem/1.5 system-ui, sans-serif; }
                main { max-width: 24rem; margin: 10vh auto; padding: 2rem; background: white; border-radius: 1rem; }
                h1 { font-size: 1.65rem; margin: .4rem 0 1.5rem; }
                small { color: #445674; }
                input, button { box-sizing: border-box; width: 100%; padding: .8rem; border-radius: .5rem; font: inherit; }
                input { border: 1px solid #8794ab; margin: .4rem 0; }
                button { background: #194bab; color: white; border: 0; margin-top: 1rem; cursor: pointer; }
                button:disabled { opacity: .6; }
              </style>
            </head>
            <body>
              <main>
                <small>Анонимизатор</small>
                <h1>{{title}}</h1>
                <noscript>Для работы формы включите JavaScript.</noscript>
                <form hidden>
                  <label>Электронная почта
                    <input type="email" autocomplete="email" required>
                  </label>
                  <label>Новый пароль
                    <input type="password" autocomplete="new-password" required
                           minlength="{{PasswordPolicy.MinLength}}" maxlength="{{PasswordPolicy.MaxLength}}">
                    <small>От {{PasswordPolicy.MinLength}} до {{PasswordPolicy.MaxLength}} символов</small>
                  </label>
                  <button type="submit">Получить письмо</button>
                </form>
                <p role="status" aria-live="polite"></p>
              </main>
              <script nonce="{{nonce}}">
                // При переходе по новой ссылке в той же вкладке меняется только фрагмент.
                window.addEventListener('hashchange', () => location.reload());

                const token = new URLSearchParams(location.hash.slice(1)).get('token');
                history.replaceState(null, '', location.pathname);

                const form = document.querySelector('form');
                const email = form.querySelector('[type=email]');
                const password = form.querySelector('[type=password]');
                const button = form.querySelector('button');
                const status = document.querySelector('[role=status]');

                email.parentElement.hidden = email.disabled = Boolean(token);
                password.parentElement.hidden = password.disabled = !token || {{(reset ? "false" : "true")}};
                if (token) button.textContent = '{{action}}';
                form.hidden = false;

                form.addEventListener('submit', async event => {
                  event.preventDefault();
                  button.disabled = true;
                  status.textContent = '';

                  const path = location.pathname + (token ? '' : '/request');
                  const data = token ? { token } : { email: email.value };
                  if (!password.disabled) data.newPassword = password.value;

                  try {
                    // Сессия могла измениться после открытия страницы.
                    const csrf = await fetch('{{CsrfEndpoint.Path}}', { cache: 'no-store' });
                    if (!csrf.ok) {
                      status.textContent = 'Не удалось подготовить форму. Проверьте подключение по HTTPS.';
                      return;
                    }

                    const { token: csrfToken } = await csrf.json();
                    const response = await fetch(path, {
                      method: 'POST',
                      headers: {
                        'Content-Type': 'application/json',
                        '{{CsrfEndpoint.HeaderName}}': csrfToken
                      },
                      body: JSON.stringify(data)
                    });

                    if (response.ok) {
                      form.reset();
                      form.hidden = true;
                      status.textContent = token ? '{{done}}' : 'Если запрос доступен, письмо придёт на указанный адрес.';
                    } else if (response.status === 403) {
                      status.textContent = 'Не удалось подтвердить запрос. Разрешите cookie и повторите попытку.';
                    } else if (response.status === 429) {
                      status.textContent = 'Слишком много попыток. Повторите через минуту.';
                    } else {
                      status.textContent = 'Проверьте данные или запросите новое письмо.';
                    }
                  } catch {
                    status.textContent = 'Не удалось связаться с сервером. Повторите попытку.';
                  } finally {
                    button.disabled = false;
                  }
                });
              </script>
            </body>
            </html>
            """,
            "text/html; charset=utf-8");
    }
}
