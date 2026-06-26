using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Models;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

#if WINDOWS
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using WinForms = System.Windows.Forms;
#endif

namespace PandaWOW.Launcher.Services;

public sealed partial class WebAccountLoginService
{
    private static readonly Uri AccountUri = new("https://cp.pandawow.me/");
    private static readonly Uri MainUri = new("https://cp.pandawow.me/main");

    public bool IsEmbeddedLoginAvailable =>
        OperatingSystem.IsWindows()
        || (OperatingSystem.IsLinux() && IsLinuxWebKitAvailable());

    public Task<WebAccountMainInfo?> ShowAsync(
        string accountId,
        string login,
        string password,
        Func<Task<WebAccountRealm?>> selectRealmAsync)
    {
        if (OperatingSystem.IsLinux())
        {
            return ShowLinuxAsync(
                accountId,
                login,
                password,
                selectRealmAsync);
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Embedded account login is available only on Windows.");
        }

#if WINDOWS
        var completion = new TaskCompletionSource<WebAccountMainInfo?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                WinForms.Application.SetHighDpiMode(WinForms.HighDpiMode.PerMonitorV2);
                WinForms.Application.EnableVisualStyles();
                WinForms.Application.SetCompatibleTextRenderingDefault(false);
                using var form = new AccountLoginForm(
                    accountId,
                    login,
                    password,
                    selectRealmAsync);
                WinForms.Application.Run(form);
                completion.TrySetResult(form.Result);
            }
            catch (Exception error)
            {
                completion.TrySetException(error);
            }
        })
        {
            IsBackground = true,
            Name = "PandaWOW Web Account Login"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
#else
        return Task.FromResult<WebAccountMainInfo?>(null);
#endif
    }

    public Task<WebAccountMainInfo> SwitchRealmAsync(
        string accountId,
        WebAccountRealm realm)
    {
        if (OperatingSystem.IsLinux())
        {
            return SwitchLinuxRealmAsync(accountId, realm);
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Embedded account realm switching is available only on Windows.");
        }

#if WINDOWS
        var completion = new TaskCompletionSource<WebAccountMainInfo>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                WinForms.Application.SetHighDpiMode(WinForms.HighDpiMode.PerMonitorV2);
                WinForms.Application.EnableVisualStyles();
                WinForms.Application.SetCompatibleTextRenderingDefault(false);
                using var form = new RealmSwitchForm(accountId, realm);
                WinForms.Application.Run(form);
                if (form.Failure is not null)
                {
                    throw form.Failure;
                }
                if (form.Result is null)
                {
                    throw new InvalidOperationException(
                        "Не удалось получить данные после переключения игрового мира.");
                }
                completion.TrySetResult(form.Result);
            }
            catch (Exception error)
            {
                completion.TrySetException(error);
            }
        })
        {
            IsBackground = true,
            Name = "PandaWOW Web Account Realm Switch"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
#else
        return Task.FromException<WebAccountMainInfo>(
            new PlatformNotSupportedException());
#endif
    }

    public async Task ClearSessionAsync(string accountId)
    {
        if ((!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            || string.IsNullOrWhiteSpace(accountId))
        {
            return;
        }

        var sessionDirectory = GetSessionDirectory(accountId);
        await Task.Run(() =>
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (Directory.Exists(sessionDirectory))
                    {
                        Directory.Delete(sessionDirectory, recursive: true);
                    }
                    return;
                }
                catch (IOException) when (attempt < 2)
                {
                    Thread.Sleep(150);
                }
                catch (UnauthorizedAccessException) when (attempt < 2)
                {
                    Thread.Sleep(150);
                }
            }

            LauncherLog.Warning(
                "WebAccount",
                $"Could not remove web session for account profile {GetProfileKey(accountId)}.");
        });
    }

    private static string GetSessionDirectory(string accountId) =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PandaWOW.Launcher",
            "WebView2",
            GetProfileKey(accountId));

    private static string GetProfileKey(string accountId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(accountId));
        return Convert.ToHexString(hash.AsSpan(0, 12)).ToLowerInvariant();
    }

#if WINDOWS
    private sealed class AccountLoginForm : WinForms.Form
    {
        private readonly string _accountId;
        private readonly string _login;
        private readonly string _password;
        private readonly Func<Task<WebAccountRealm?>> _selectRealmAsync;
        private readonly WebView2 _webView = new();
        private RealmSelectionState _state;
        private WebAccountRealm? _selectedRealm;
        private WebAccountMainInfo? _pendingMainInfo;
        private bool _loginFormSeen;
        private bool _browserRevealed;

        public AccountLoginForm(
            string accountId,
            string login,
            string password,
            Func<Task<WebAccountRealm?>> selectRealmAsync)
        {
            _accountId = accountId;
            _login = login;
            _password = password;
            _selectRealmAsync = selectRealmAsync;

            Text = "PandaWOW — вход в личный кабинет";
            Width = 1100;
            Height = 800;
            MinimumSize = new System.Drawing.Size(760, 600);
            StartPosition = WinForms.FormStartPosition.CenterScreen;
            Opacity = 0;
            ShowInTaskbar = false;

            _webView.Dock = WinForms.DockStyle.Fill;
            Controls.Add(_webView);
            Shown += OnShown;
        }

        public WebAccountMainInfo? Result { get; private set; }

        private async void OnShown(object? sender, EventArgs eventArgs)
        {
            try
            {
                var environment = await CoreWebView2Environment.CreateAsync(
                    userDataFolder: GetSessionDirectory(_accountId));
                await _webView.EnsureCoreWebView2Async(environment);

                _webView.CoreWebView2.Settings.AreDevToolsEnabled = true;
                _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
                _webView.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
                _webView.CoreWebView2.NewWindowRequested += OnNewWindowRequested;
                _webView.CoreWebView2.Navigate(MainUri.AbsoluteUri);
            }
            catch (Exception error)
            {
                LauncherLog.Error("WebAccount", "Could not initialize WebView2.", error);
                ShowError(
                    "Не удалось открыть WebView2.\r\n\r\n"
                    + "Убедитесь, что Microsoft Edge WebView2 Runtime установлен.\r\n\r\n"
                    + error.Message);
            }
        }

        private void OnNewWindowRequested(
            object? sender,
            CoreWebView2NewWindowRequestedEventArgs eventArgs)
        {
            eventArgs.Handled = true;
            if (Uri.TryCreate(eventArgs.Uri, UriKind.Absolute, out var uri)
                && IsAllowedNavigation(uri))
            {
                _webView.CoreWebView2.Navigate(uri.AbsoluteUri);
            }
        }

        private async void OnNavigationCompleted(
            object? sender,
            CoreWebView2NavigationCompletedEventArgs eventArgs)
        {
            if (!eventArgs.IsSuccess)
            {
                return;
            }

            try
            {
                var currentUri = new Uri(_webView.Source.ToString());
                if (!IsAllowedNavigation(currentUri))
                {
                    _webView.CoreWebView2.Stop();
                    _webView.CoreWebView2.Navigate(AccountUri.AbsoluteUri);
                    return;
                }

                if (!IsAccountOrigin(currentUri))
                {
                    return;
                }

                await InjectLauncherStylesAsync();
                if (await HasLoginFormAsync())
                {
                    _loginFormSeen = true;
                    RevealBrowser();
                    await FillAndSubmitLoginAsync();
                    return;
                }

                if (!await IsAuthenticatedPageAsync())
                {
                    RevealBrowser();
                    return;
                }

                if (!_loginFormSeen
                    && currentUri.AbsolutePath.Equals(
                        "/main",
                        StringComparison.OrdinalIgnoreCase))
                {
                    _pendingMainInfo = await ParseMainPageAsync();
                    _state = RealmSelectionState.LoadingCharacters;
                    _webView.CoreWebView2.Navigate(
                        "https://cp.pandawow.me/characters");
                    return;
                }

                if (_state == RealmSelectionState.None)
                {
                    Hide();
                    var realm = await _selectRealmAsync();
                    if (realm is null)
                    {
                        Close();
                        return;
                    }

                    _selectedRealm = realm;
                    _state = RealmSelectionState.SelectingRealm;
                    _webView.CoreWebView2.Navigate(
                        $"https://cp.pandawow.me/realm?realm_id={realm.Id}");
                    return;
                }

                if (_state == RealmSelectionState.SelectingRealm)
                {
                    _state = RealmSelectionState.LoadingMain;
                    _webView.CoreWebView2.Navigate(
                        "https://cp.pandawow.me/main");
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
                    _webView.CoreWebView2.Navigate(
                        "https://cp.pandawow.me/characters");
                    return;
                }

                if (_state == RealmSelectionState.LoadingCharacters
                    && currentUri.AbsolutePath.Equals(
                        "/characters",
                        StringComparison.OrdinalIgnoreCase))
                {
                    Result = (_pendingMainInfo
                              ?? throw new InvalidOperationException(
                                  "Основная информация аккаунта не загружена."))
                        with
                        {
                            Characters = await ParseCharactersAsync()
                        };
                    await PersistSessionCookiesAsync();
                    Close();
                }
            }
            catch (Exception error)
            {
                LauncherLog.Error(
                    "WebAccount",
                    "Could not process account page navigation.",
                    error);
                ShowError(
                    "Не удалось обработать ответ личного кабинета.\r\n\r\n"
                    + error.Message);
            }
        }

        private void RevealBrowser()
        {
            if (_browserRevealed)
            {
                return;
            }

            _browserRevealed = true;
            Opacity = 1;
            ShowInTaskbar = true;
            Activate();
        }

        private async Task InjectLauncherStylesAsync()
        {
            const string script =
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
                })();
                """;
            await _webView.CoreWebView2.ExecuteScriptAsync(script);
        }

        private async Task FillAndSubmitLoginAsync()
        {
            var loginJson = JsonSerializer.Serialize(_login);
            var passwordJson = JsonSerializer.Serialize(_password);
            var script =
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
                })();
                """;
            await _webView.CoreWebView2.ExecuteScriptAsync(script);
        }

        private async Task<bool> IsAuthenticatedPageAsync()
        {
            // TODO: Future cabinet requests must detect redirect/login form/401/403
            // and offer WebView authorization again when this session expires.
            const string script =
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
                })();
                """;
            var json = await _webView.CoreWebView2.ExecuteScriptAsync(script);
            return string.Equals(json, "true", StringComparison.OrdinalIgnoreCase);
        }

        private async Task<bool> HasLoginFormAsync()
        {
            var json = await _webView.CoreWebView2.ExecuteScriptAsync(
                "!!document.querySelector('#Account_username, #Account_password')");
            return string.Equals(json, "true", StringComparison.OrdinalIgnoreCase);
        }

        private async Task<WebAccountMainInfo> ParseMainPageAsync()
        {
            const string script =
                """
                (() => {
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
                })();
                """;
            var json = await _webView.CoreWebView2.ExecuteScriptAsync(script);
            var payload = JsonSerializer.Deserialize<MainPagePayload>(
                              json,
                              new JsonSerializerOptions
                              {
                                  PropertyNameCaseInsensitive = true
                              })
                          ?? throw new InvalidOperationException(
                              "The account main page returned no data.");
            if (string.IsNullOrWhiteSpace(payload.Email)
                || string.IsNullOrWhiteSpace(payload.Realm))
            {
                throw new InvalidOperationException(
                    "The account main page has an unexpected layout.");
            }

            return new WebAccountMainInfo(
                payload.Realm,
                payload.Email,
                payload.Phone,
                payload.GoldBalance,
                payload.SilverBalance,
                payload.LastLogin,
                payload.LastIp,
                payload.TwoFactorAuthentication,
                payload.PremiumAccount,
                payload.PremiumTransmogrification,
                payload.Banned,
                payload.Muted);
        }

        private async Task PersistSessionCookiesAsync()
        {
            // The profile remains until another account is selected or deleted.
            var manager = _webView.CoreWebView2.CookieManager;
            var cookies = await manager.GetCookiesAsync(AccountUri.AbsoluteUri);
            var localExpiration = DateTime.UtcNow.AddDays(30);
            foreach (var cookie in cookies.Where(cookie => cookie.IsSession))
            {
                cookie.Expires = localExpiration;
                manager.AddOrUpdateCookie(cookie);
            }
        }

        private async Task<IReadOnlyList<WebAccountCharacter>> ParseCharactersAsync()
        {
            var json = await _webView.CoreWebView2.ExecuteScriptAsync(
                CharactersParserScript);
            var payload = JsonSerializer.Deserialize<List<CharacterPayload>>(
                              json,
                              new JsonSerializerOptions
                              {
                                  PropertyNameCaseInsensitive = true
                              })
                          ?? [];
            return payload
                .Where(character => !string.IsNullOrWhiteSpace(character.Name))
                .Select(CreateCharacter)
                .ToArray();
        }

        private static bool IsAllowedNavigation(Uri uri) =>
            uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && (uri.Host.Equals("cp.pandawow.me", StringComparison.OrdinalIgnoreCase)
                || uri.Host.Equals(
                    "challenges.cloudflare.com",
                    StringComparison.OrdinalIgnoreCase));

        private static bool IsAccountOrigin(Uri uri) =>
            uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && uri.Host.Equals("cp.pandawow.me", StringComparison.OrdinalIgnoreCase);

        private void ShowError(string message)
        {
            WinForms.MessageBox.Show(
                this,
                message,
                "PandaWOW",
                WinForms.MessageBoxButtons.OK,
                WinForms.MessageBoxIcon.Error);
            Close();
        }
    }

    private sealed class RealmSwitchForm : WinForms.Form
    {
        private readonly WebAccountRealm _realm;
        private readonly WebView2 _webView = new();
        private bool _mainRequested;
        private bool _charactersRequested;
        private WebAccountMainInfo? _pendingMainInfo;

        public RealmSwitchForm(string accountId, WebAccountRealm realm)
        {
            _realm = realm;
            Opacity = 0;
            ShowInTaskbar = false;
            Width = 1;
            Height = 1;
            _webView.Dock = WinForms.DockStyle.Fill;
            Controls.Add(_webView);
            Shown += async (_, _) =>
            {
                try
                {
                    var environment = await CoreWebView2Environment.CreateAsync(
                        userDataFolder: GetSessionDirectory(accountId));
                    await _webView.EnsureCoreWebView2Async(environment);
                    _webView.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
                    _webView.CoreWebView2.Navigate(
                        $"https://cp.pandawow.me/realm?realm_id={realm.Id}");
                }
                catch (Exception error)
                {
                    Failure = error;
                    Close();
                }
            };
        }

        public WebAccountMainInfo? Result { get; private set; }
        public Exception? Failure { get; private set; }

        private async void OnNavigationCompleted(
            object? sender,
            CoreWebView2NavigationCompletedEventArgs eventArgs)
        {
            try
            {
                if (!eventArgs.IsSuccess)
                {
                    throw new InvalidOperationException(
                        $"Запрос выбора игрового мира завершился ошибкой: {eventArgs.WebErrorStatus}.");
                }

                var currentUri = new Uri(_webView.Source.ToString());
                if (!currentUri.Host.Equals(
                        "cp.pandawow.me",
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "Сайт перенаправил запрос выбора мира на неожиданный адрес.");
                }

                if (await HasLoginFormAsync())
                {
                    throw new InvalidOperationException(
                        "Сессия личного кабинета устарела. Выполните авторизацию заново.");
                }

                if (!_mainRequested)
                {
                    _mainRequested = true;
                    _webView.CoreWebView2.Navigate(MainUri.AbsoluteUri);
                    return;
                }

                if (!_charactersRequested
                    && currentUri.AbsolutePath.Equals(
                        "/main",
                        StringComparison.OrdinalIgnoreCase))
                {
                    _pendingMainInfo = await ParseMainPageAsync();
                    if (!_pendingMainInfo.Realm.Contains(
                            _realm.Name,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException(
                            $"Сервер не подтвердил выбор мира {_realm.Name}. "
                            + $"Текущий мир: {_pendingMainInfo.Realm}.");
                    }

                    _charactersRequested = true;
                    _webView.CoreWebView2.Navigate(
                        "https://cp.pandawow.me/characters");
                    return;
                }

                if (_charactersRequested
                    && currentUri.AbsolutePath.Equals(
                        "/characters",
                        StringComparison.OrdinalIgnoreCase))
                {
                    Result = (_pendingMainInfo
                              ?? throw new InvalidOperationException(
                                  "Основная информация аккаунта не загружена."))
                        with
                        {
                            Characters = await ParseCharactersAsync()
                        };
                    await PersistSessionCookiesAsync();
                    Close();
                }
            }
            catch (Exception error)
            {
                Failure = error;
                Close();
            }
        }

        private async Task<bool> HasLoginFormAsync()
        {
            var json = await _webView.CoreWebView2.ExecuteScriptAsync(
                "!!document.querySelector('#Account_username, #Account_password')");
            return string.Equals(json, "true", StringComparison.OrdinalIgnoreCase);
        }

        private async Task<WebAccountMainInfo> ParseMainPageAsync()
        {
            const string script =
                """
                (() => {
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
                })();
                """;
            var json = await _webView.CoreWebView2.ExecuteScriptAsync(script);
            var payload = JsonSerializer.Deserialize<MainPagePayload>(
                              json,
                              new JsonSerializerOptions
                              {
                                  PropertyNameCaseInsensitive = true
                              })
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

        private async Task PersistSessionCookiesAsync()
        {
            var manager = _webView.CoreWebView2.CookieManager;
            var cookies = await manager.GetCookiesAsync(AccountUri.AbsoluteUri);
            var localExpiration = DateTime.UtcNow.AddDays(30);
            foreach (var cookie in cookies.Where(cookie => cookie.IsSession))
            {
                cookie.Expires = localExpiration;
                manager.AddOrUpdateCookie(cookie);
            }
        }

        private async Task<IReadOnlyList<WebAccountCharacter>> ParseCharactersAsync()
        {
            var json = await _webView.CoreWebView2.ExecuteScriptAsync(
                CharactersParserScript);
            var payload = JsonSerializer.Deserialize<List<CharacterPayload>>(
                              json,
                              new JsonSerializerOptions
                              {
                                  PropertyNameCaseInsensitive = true
                              })
                          ?? [];
            return payload
                .Where(character => !string.IsNullOrWhiteSpace(character.Name))
                .Select(CreateCharacter)
                .ToArray();
        }
    }
#endif

    private sealed class MainPagePayload
    {
        public string Realm { get; init; } = string.Empty;
        public string Email { get; init; } = string.Empty;
        public string Phone { get; init; } = string.Empty;
        public string GoldBalance { get; init; } = string.Empty;
        public string SilverBalance { get; init; } = string.Empty;
        public string LastLogin { get; init; } = string.Empty;
        public string LastIp { get; init; } = string.Empty;
        public string TwoFactorAuthentication { get; init; } = string.Empty;
        public string PremiumAccount { get; init; } = string.Empty;
        public string PremiumTransmogrification { get; init; } = string.Empty;
        public string Banned { get; init; } = string.Empty;
        public string Muted { get; init; } = string.Empty;
    }

    private sealed class CharacterPayload
    {
        public string Name { get; init; } = string.Empty;
        public int ClassId { get; init; }
        public int RaceId { get; init; }
        public string Faction { get; init; } = string.Empty;
        public int Level { get; init; }
        public string PlayTime { get; init; } = string.Empty;
        public string ArmoryUrl { get; init; } = string.Empty;
    }

    [JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
    [JsonSerializable(typeof(MainPagePayload))]
    [JsonSerializable(typeof(List<CharacterPayload>))]
    [JsonSerializable(typeof(string))]
    private sealed partial class WebAccountJsonContext : JsonSerializerContext;

    private static WebAccountMainInfo CreateMainInfo(MainPagePayload payload) =>
        new(
            payload.Realm,
            payload.Email,
            payload.Phone,
            payload.GoldBalance,
            payload.SilverBalance,
            payload.LastLogin,
            payload.LastIp,
            payload.TwoFactorAuthentication,
            payload.PremiumAccount,
            payload.PremiumTransmogrification,
            payload.Banned,
            payload.Muted);

    private static WebAccountCharacter CreateCharacter(CharacterPayload payload) =>
        new(
            payload.Name,
            payload.ClassId,
            GetClassName(payload.ClassId),
            payload.Faction,
            GetRaceName(payload.RaceId),
            payload.Level,
            payload.PlayTime,
            payload.ArmoryUrl);

    private static string GetClassName(int id) => id switch
    {
        1 => "Воин",
        2 => "Паладин",
        3 => "Охотник",
        4 => "Разбойник",
        5 => "Жрец",
        6 => "Рыцарь смерти",
        7 => "Шаман",
        8 => "Маг",
        9 => "Чернокнижник",
        10 => "Монах",
        11 => "Друид",
        _ => $"Класс {id}"
    };

    private static string GetRaceName(int id) => id switch
    {
        1 => "Человек",
        2 => "Орк",
        3 => "Дворф",
        4 => "Ночной эльф",
        5 => "Нежить",
        6 => "Таурен",
        7 => "Гном",
        8 => "Тролль",
        9 => "Гоблин",
        10 => "Эльф крови",
        11 => "Дреней",
        22 => "Ворген",
        24 or 25 or 26 => "Пандарен",
        _ => $"Раса {id}"
    };

    private const string CharactersParserScript =
        """
        (() => {
          const clean = value => (value || '').replace(/\s+/g, ' ').trim();
          const idFromImage = (element, pattern) => {
            const source = element?.getAttribute('src') || '';
            const match = source.match(pattern);
            return match ? Number(match[1]) : 0;
          };
          return [...document.querySelectorAll('ul.character > li.character')]
            .map(card => {
              const link = card.querySelector('.content h5 a');
              const classImage = card.querySelector('.content > img.class-img');
              const raceImage = card.querySelector('.fraction_3 img');
              return {
                name: clean(link?.textContent),
                classId: idFromImage(
                  classImage,
                  /\/(\d+)\.(?:webp|png|jpg|gif)(?:\?|$)/i),
                raceId: idFromImage(
                  raceImage,
                  /\/(\d+)-\d+\.(?:jpg|png|webp)(?:\?|$)/i),
                faction: clean(card.querySelector('.fraction_1 span')?.textContent),
                level: Number(
                  clean(card.querySelector('.fraction_4 span')?.textContent)) || 0,
                playTime: clean(card.querySelector('.time')?.textContent),
                armoryUrl: link?.href || ''
              };
            });
        })();
        """;

    private enum RealmSelectionState
    {
        None,
        SelectingRealm,
        LoadingMain,
        LoadingCharacters
    }

    private static partial bool IsLinuxWebKitAvailable();

    private static partial Task<WebAccountMainInfo?> ShowLinuxAsync(
        string accountId,
        string login,
        string password,
        Func<Task<WebAccountRealm?>> selectRealmAsync);

    private static partial Task<WebAccountMainInfo> SwitchLinuxRealmAsync(
        string accountId,
        WebAccountRealm realm);

#if WINDOWS
    private static partial bool IsLinuxWebKitAvailable() => false;

    private static partial Task<WebAccountMainInfo?> ShowLinuxAsync(
        string accountId,
        string login,
        string password,
        Func<Task<WebAccountRealm?>> selectRealmAsync) =>
        Task.FromException<WebAccountMainInfo?>(
            new PlatformNotSupportedException());

    private static partial Task<WebAccountMainInfo> SwitchLinuxRealmAsync(
        string accountId,
        WebAccountRealm realm) =>
        Task.FromException<WebAccountMainInfo>(
            new PlatformNotSupportedException());
#endif
}
