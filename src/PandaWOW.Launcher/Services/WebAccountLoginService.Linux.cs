#if !WINDOWS
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Platform;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Models;

namespace PandaWOW.Launcher.Services;

public sealed partial class WebAccountLoginService
{
    private static readonly Lazy<bool> LinuxWebKitAvailable =
        new(DetectLinuxWebKit);

    private static partial bool IsLinuxWebKitAvailable() =>
        LinuxWebKitAvailable.Value;

    private static partial Task<WebAccountMainInfo?> ShowLinuxAsync(
        string accountId,
        string login,
        string password,
        Func<Task<WebAccountRealm?>> selectRealmAsync)
    {
        if (!IsLinuxWebKitAvailable())
        {
            throw new PlatformNotSupportedException("WebKitGTK is not available.");
        }

        return new LinuxAccountSession(
                accountId,
                login,
                password,
                selectRealmAsync)
            .RunAsync();
    }

    private static partial async Task<WebAccountMainInfo> SwitchLinuxRealmAsync(
        string accountId,
        WebAccountRealm realm)
    {
        if (!IsLinuxWebKitAvailable())
        {
            throw new PlatformNotSupportedException("WebKitGTK is not available.");
        }

        return await new LinuxAccountSession(accountId, realm).RunAsync()
               ?? throw new InvalidOperationException(
                   "Не удалось получить данные после переключения игрового мира.");
    }

    private static bool DetectLinuxWebKit()
    {
        if (!OperatingSystem.IsLinux() || !CanLoadLibrary("libgtk-3.so.0"))
        {
            return false;
        }

        var available =
            CanLoadLibrary("libwebkit2gtk-4.1.so.0")
            || CanLoadLibrary("libwebkit2gtk-4.0.so.37");
        LauncherLog.Info(
            "WebAccount",
            available
                ? "WebKitGTK is available for embedded account login."
                : "WebKitGTK is unavailable; account links will use the external browser.");
        return available;
    }

    private static bool CanLoadLibrary(string name)
    {
        if (!NativeLibrary.TryLoad(name, out var handle))
        {
            return false;
        }

        NativeLibrary.Free(handle);
        return true;
    }

    private sealed class LinuxAccountSession : IDisposable
    {
        private readonly NativeWebDialog _dialog = new()
        {
            Title = "PandaWOW — вход в личный кабинет",
            CanUserResize = true
        };
        private readonly TaskCompletionSource<WebAccountMainInfo?> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly string _sessionDirectory;
        private readonly string? _login;
        private readonly string? _password;
        private readonly Func<Task<WebAccountRealm?>>? _selectRealmAsync;
        private readonly WebAccountRealm? _switchRealm;
        private RealmSelectionState _state;
        private WebAccountRealm? _selectedRealm;
        private WebAccountMainInfo? _pendingMainInfo;
        private bool _loginFormSeen;
        private bool _completed;

        public LinuxAccountSession(
            string accountId,
            string login,
            string password,
            Func<Task<WebAccountRealm?>> selectRealmAsync)
        {
            _sessionDirectory = GetSessionDirectory(accountId);
            _login = login;
            _password = password;
            _selectRealmAsync = selectRealmAsync;
            AttachHandlers();
        }

        public LinuxAccountSession(string accountId, WebAccountRealm realm)
        {
            _sessionDirectory = GetSessionDirectory(accountId);
            _switchRealm = realm;
            _selectedRealm = realm;
            _state = RealmSelectionState.SelectingRealm;
            AttachHandlers();
        }

        public async Task<WebAccountMainInfo?> RunAsync()
        {
            try
            {
                Directory.CreateDirectory(_sessionDirectory);
                _dialog.Source = _switchRealm is null
                    ? MainUri
                    : CreateRealmUri(_switchRealm);
                _dialog.Show();
                if (_switchRealm is null)
                {
                    _dialog.Resize(1100, 800);
                }
                else
                {
                    _dialog.Resize(1, 1);
                    _dialog.Move(-10000, -10000);
                }

                return await _completion.Task;
            }
            catch
            {
                Complete(null);
                throw;
            }
            finally
            {
                Dispose();
            }
        }

        private void AttachHandlers()
        {
            _dialog.EnvironmentRequested += OnEnvironmentRequested;
            _dialog.NavigationCompleted += OnNavigationCompleted;
            _dialog.NewWindowRequested += OnNewWindowRequested;
            _dialog.Closing += OnClosing;
        }

        private void OnEnvironmentRequested(
            object? sender,
            WebViewEnvironmentRequestedEventArgs eventArgs)
        {
            eventArgs.EnableDevTools = false;
            if (eventArgs is GtkWebViewEnvironmentRequestedEventArgs gtk)
            {
                gtk.BaseDataDirectory = Path.Combine(_sessionDirectory, "data");
                gtk.BaseCacheDirectory = Path.Combine(_sessionDirectory, "cache");
                gtk.SharedProcessModel = false;
            }
        }

        private async void OnNavigationCompleted(
            object? sender,
            WebViewNavigationCompletedEventArgs eventArgs)
        {
            if (_completed)
            {
                return;
            }

            if (!eventArgs.IsSuccess)
            {
                Fail(new InvalidOperationException(
                    $"Не удалось открыть страницу личного кабинета: {eventArgs.Request}."));
                return;
            }

            var currentUri = eventArgs.Request;
            if (currentUri is null)
            {
                Fail(new InvalidOperationException(
                    "WebKitGTK не сообщил адрес открытой страницы."));
                return;
            }

            if (!IsAllowedNavigation(currentUri))
            {
                _dialog.Stop();
                _dialog.Navigate(AccountUri);
                return;
            }

            if (!IsAccountOrigin(currentUri))
            {
                return;
            }

            try
            {
                await _dialog.InvokeScript(LauncherStylesScript);
                if (await HasLoginFormAsync())
                {
                    if (_switchRealm is not null)
                    {
                        throw new InvalidOperationException(
                            "Сессия личного кабинета устарела. Выполните авторизацию заново.");
                    }

                    _loginFormSeen = true;
                    await FillAndSubmitLoginAsync();
                    return;
                }

                if (!await IsAuthenticatedPageAsync())
                {
                    return;
                }

                if (_switchRealm is null
                    && !_loginFormSeen
                    && currentUri.AbsolutePath.Equals(
                        "/main",
                        StringComparison.OrdinalIgnoreCase))
                {
                    _pendingMainInfo = await ParseMainPageAsync();
                    _state = RealmSelectionState.LoadingCharacters;
                    _dialog.Navigate(new Uri(AccountUri, "characters"));
                    return;
                }

                if (_state == RealmSelectionState.None)
                {
                    var realm = await (_selectRealmAsync?.Invoke()
                                       ?? Task.FromResult<WebAccountRealm?>(null));
                    if (realm is null)
                    {
                        Complete(null);
                        _dialog.Close();
                        return;
                    }

                    _selectedRealm = realm;
                    _state = RealmSelectionState.SelectingRealm;
                    _dialog.Navigate(CreateRealmUri(realm));
                    return;
                }

                if (_state == RealmSelectionState.SelectingRealm)
                {
                    _state = RealmSelectionState.LoadingMain;
                    _dialog.Navigate(MainUri);
                    return;
                }

                if (_state == RealmSelectionState.LoadingMain
                    && currentUri.AbsolutePath.Equals(
                        "/main",
                        StringComparison.OrdinalIgnoreCase))
                {
                    var result = await ParseMainPageAsync();
                    if (_selectedRealm is not null
                        && !result.Realm.Contains(
                            _selectedRealm.Name,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(
                            $"Сервер не подтвердил выбор мира {_selectedRealm.Name}. "
                            + $"Текущий мир: {result.Realm}.");
                    }

                    _pendingMainInfo = result;
                    _state = RealmSelectionState.LoadingCharacters;
                    _dialog.Navigate(new Uri(AccountUri, "characters"));
                    return;
                }

                if (_state == RealmSelectionState.LoadingCharacters
                    && currentUri.AbsolutePath.Equals(
                        "/characters",
                        StringComparison.OrdinalIgnoreCase))
                {
                    var result = (_pendingMainInfo
                                  ?? throw new InvalidOperationException(
                                      "Основная информация аккаунта не загружена."))
                        with
                        {
                            Characters = await ParseCharactersAsync()
                        };
                    await PersistSessionCookiesAsync();
                    Complete(result);
                    _dialog.Close();
                }
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }

        private void OnNewWindowRequested(
            object? sender,
            WebViewNewWindowRequestedEventArgs eventArgs)
        {
            eventArgs.Handled = true;
            if (eventArgs.Request is { } request
                && IsAllowedNavigation(request))
            {
                _dialog.Navigate(request);
            }
        }

        private void OnClosing(object? sender, EventArgs eventArgs) =>
            Complete(null);

        private async Task<bool> HasLoginFormAsync() =>
            IsTrue(await _dialog.InvokeScript(
                "!!document.querySelector('#Account_username, #Account_password')"));

        private async Task<bool> IsAuthenticatedPageAsync() =>
            IsTrue(await _dialog.InvokeScript(
                """
                (() => {
                  const hasLoginForm =
                    !!document.querySelector('#Account_username, #Account_password');
                  const path = location.pathname.toLowerCase();
                  const protectedPage =
                    path === '/main'
                    || path.startsWith('/realm')
                    || path.startsWith('/characters')
                    || path.startsWith('/shop')
                    || path.startsWith('/pay');
                  return !hasLoginForm && protectedPage;
                })()
                """));

        private Task<string?> FillAndSubmitLoginAsync()
        {
            var loginJson = JsonSerializer.Serialize(
                _login,
                typeof(string),
                WebAccountJsonContext.Default);
            var passwordJson = JsonSerializer.Serialize(
                _password,
                typeof(string),
                WebAccountJsonContext.Default);
            return _dialog.InvokeScript(
                $$"""
                (() => {
                  const login = document.querySelector('#Account_username');
                  const password = document.querySelector('#Account_password');
                  const form = login?.form || password?.form;
                  if (!login || !password || !form) return false;
                  const setValue = (element, value) => {
                    element.focus();
                    element.value = value;
                    element.dispatchEvent(new Event('input', { bubbles: true }));
                    element.dispatchEvent(new Event('change', { bubbles: true }));
                  };
                  setValue(login, {{loginJson}});
                  setValue(password, {{passwordJson}});
                  if (sessionStorage.getItem('pw-launcher-login-submitted') !== '1'
                      && !window.__pwLauncherCaptchaWatcher) {
                    window.__pwLauncherCaptchaWatcher = setInterval(() => {
                      const token = form.querySelector(
                        '[name="g-recaptcha-response"], [name="cf-turnstile-response"]');
                      if (!token || !token.value.trim()) return;
                      clearInterval(window.__pwLauncherCaptchaWatcher);
                      window.__pwLauncherCaptchaWatcher = null;
                      sessionStorage.setItem('pw-launcher-login-submitted', '1');
                      if (form.requestSubmit) form.requestSubmit();
                      else form.submit();
                    }, 250);
                  }
                  return true;
                })()
                """);
        }

        private async Task<WebAccountMainInfo> ParseMainPageAsync()
        {
            var json = UnwrapScriptResult(
                await _dialog.InvokeScript(MainPageParserScript));
            var payload = JsonSerializer.Deserialize(
                              json,
                              typeof(MainPagePayload),
                              WebAccountJsonContext.Default)
                          as MainPagePayload
                          ?? throw new InvalidOperationException(
                              "Страница личного кабинета не вернула данные.");
            if (string.IsNullOrWhiteSpace(payload.Email)
                || string.IsNullOrWhiteSpace(payload.Realm))
            {
                throw new InvalidOperationException(
                    "Структура страницы личного кабинета изменилась.");
            }

            return CreateMainInfo(payload);
        }

        private async Task<IReadOnlyList<WebAccountCharacter>> ParseCharactersAsync()
        {
            var json = UnwrapScriptResult(
                await _dialog.InvokeScript(
                    $"JSON.stringify({CharactersParserScript})"));
            var payload = JsonSerializer.Deserialize(
                              json,
                              typeof(List<CharacterPayload>),
                              WebAccountJsonContext.Default)
                          as List<CharacterPayload>
                          ?? [];
            return payload
                .Where(character => !string.IsNullOrWhiteSpace(character.Name))
                .Select(CreateCharacter)
                .ToArray();
        }

        private async Task PersistSessionCookiesAsync()
        {
            var manager = _dialog.TryGetCookieManager();
            if (manager is null)
            {
                return;
            }

            var cookies = await manager.GetCookiesAsync();
            var localExpiration = DateTime.UtcNow.AddDays(30);
            foreach (var cookie in cookies.Where(cookie =>
                         cookie.Domain.EndsWith(
                             "pandawow.me",
                             StringComparison.OrdinalIgnoreCase)
                         && cookie.Expires == DateTime.MinValue))
            {
                cookie.Expires = localExpiration;
                manager.AddOrUpdateCookie(cookie);
            }
        }

        private void Fail(Exception error)
        {
            LauncherLog.Error(
                "WebAccount",
                "Could not process the Linux WebKitGTK account session.",
                error);
            if (!_completed)
            {
                _completed = true;
                _completion.TrySetException(error);
            }
            _dialog.Close();
        }

        private void Complete(WebAccountMainInfo? result)
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            _completion.TrySetResult(result);
        }

        public void Dispose()
        {
            _dialog.EnvironmentRequested -= OnEnvironmentRequested;
            _dialog.NavigationCompleted -= OnNavigationCompleted;
            _dialog.NewWindowRequested -= OnNewWindowRequested;
            _dialog.Closing -= OnClosing;
            _dialog.Dispose();
        }

        private static Uri CreateRealmUri(WebAccountRealm realm) =>
            new(AccountUri, $"realm?realm_id={realm.Id}");

        private static bool IsAllowedNavigation(Uri uri) =>
            uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && (uri.Host.Equals(
                    "cp.pandawow.me",
                    StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals(
                    "challenges.cloudflare.com",
                    StringComparison.OrdinalIgnoreCase));

        private static bool IsAccountOrigin(Uri uri) =>
            uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && uri.Host.Equals(
                "cp.pandawow.me",
                StringComparison.OrdinalIgnoreCase);

        private static bool IsTrue(string? value)
        {
            var normalized = UnwrapScriptResult(value);
            return normalized.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        private static string UnwrapScriptResult(string? value)
        {
            var normalized = value?.Trim() ?? string.Empty;
            if (normalized.Length >= 2 && normalized[0] == '"')
            {
                try
                {
                    using var document = JsonDocument.Parse(normalized);
                    if (document.RootElement.ValueKind == JsonValueKind.String)
                    {
                        return document.RootElement.GetString() ?? string.Empty;
                    }
                }
                catch (JsonException)
                {
                    // Some WebKit versions already return the unwrapped JS value.
                }
            }

            return normalized;
        }
    }

    private const string LauncherStylesScript =
        """
        (() => {
          if (document.getElementById('pw-launcher-style')) return;
          const style = document.createElement('style');
          style.id = 'pw-launcher-style';
          style.textContent = `
            html, body { min-width: 0 !important; width: 100% !important; overflow-x: hidden !important; }
            header, .greeting, ul.acount, footer { display: none !important; }
            .news, .news > .container, .main-section, .main-section > .content {
              box-sizing: border-box !important; width: 100% !important;
              min-width: 0 !important; max-width: none !important; margin: 0 !important;
            }
            .news { min-height: 100vh !important; padding: 32px 16px !important; }
            .main-section { float: none !important; display: flex !important; justify-content: center !important; }
            .main-section > .content { max-width: 520px !important; }
            .main-section form, .main-section form input, .main-section form button {
              max-width: 100% !important; box-sizing: border-box !important;
            }
            [id="greCaptcha"], .cf-turnstile { max-width: 100% !important; overflow: visible !important; }
          `;
          (document.head || document.documentElement).appendChild(style);
        })()
        """;

    private const string MainPageParserScript =
        """
        JSON.stringify((() => {
          const clean = value => (value || '').replace(/\s+/g, ' ').trim();
          const findItem = (selector, labelSelector, label) =>
            [...document.querySelectorAll(selector)].find(item =>
              clean(item.querySelector(labelSelector)?.textContent).toLowerCase()
                === label.toLowerCase());
          const infoValue = label => {
            const item = findItem('ul.info > li', '.yellow', label);
            return [...(item?.children || [])]
              .filter(element =>
                element.tagName === 'SPAN'
                && !element.classList.contains('yellow'))
              .map(element => clean(element.textContent))
              .find(Boolean) || '';
          };
          const statusValue = label => {
            const item = findItem('ul.dop > li', '.top', label);
            return clean(item?.querySelector('.content')?.textContent);
          };
          const balanceItem =
            findItem('ul.info > li', '.yellow', 'Баланс аккаунта');
          const balanceText =
            clean(balanceItem?.querySelector('div span')?.textContent);
          const balances = balanceText.match(/\d+(?:[.,]\d+)?/g) || [];
          return {
            realm: clean(document.querySelector('.acount_3 a')?.textContent),
            email: infoValue('Почтовый адрес'),
            phone: infoValue('Телефонный номер'),
            goldBalance: balances[0] || '0',
            silverBalance: balances[1] || '0',
            lastLogin: infoValue('Последний вход'),
            lastIp: infoValue('Последний IP'),
            twoFactorAuthentication: statusValue('Двухфакторная авторизация'),
            premiumAccount: statusValue('Премиум аккаунт'),
            premiumTransmogrification: statusValue('Премиум трансмогрификация'),
            banned: statusValue('Забанен'),
            muted: statusValue('Мут')
          };
        })())
        """;
}
#endif
