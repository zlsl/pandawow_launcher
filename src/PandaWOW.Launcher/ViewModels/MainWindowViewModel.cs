using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.Configuration;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Localization;
using PandaWOW.Launcher.Models;
using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.Services;
using PandaWOW.Launcher.Updates;
using PandaWOW.Launcher.Security;

namespace PandaWOW.Launcher.ViewModels;

public sealed class MainWindowViewModel : ViewModelBase
{
    private static readonly Uri WebsiteUri = new("https://pandawow.me");
    private static readonly Uri ForumUri = new("https://forum.pandawow.me");
    private static readonly Uri AccountUri = new("https://cp.pandawow.me");

    private readonly IPlatformService _platformService;
    private readonly ILauncherService _launcherService;
    private readonly INewsFeedClient _newsFeedClient;
    private readonly NewsImageService _newsImageService;
    private readonly ILauncherConfigurationStore _configurationStore;
    private readonly LauncherRuntimeOptions _runtimeOptions;
    private readonly GameConfigurationService _gameConfigurationService;
    private readonly DxvkInstallService _dxvkInstallService;
    private readonly AddonsInstallService _addonsInstallService;
    private readonly LoginDialogService _loginDialogService;
    private readonly CharactersWindowService _charactersWindowService;
    private readonly RaidLogsWindowService _raidLogsWindowService;
    private readonly BridgeCharacterRepository _characterRepository;
    private readonly BridgeCalendarEventRepository _calendarEventRepository;
    private readonly CredentialProtector _credentialProtector;
    private readonly GameProcessService _gameProcessService;
    private readonly WebAccountLoginService _webAccountLoginService;
    private readonly WebAccountWindowService _webAccountWindowService;
    private readonly WebAccountRealmDialogService _webAccountRealmDialogService;
    private readonly LauncherUpdateService _launcherUpdateService;
    private readonly LauncherUpdateDialogService _launcherUpdateDialogService;
    private readonly OperationLogDialogService _operationLogDialogService;
    private Window? _ownerWindow;
    private string _launcherLanguage;
    private string _statusText = string.Empty;
    private string _statusDetail = string.Empty;
    private ClientState _clientState = ClientState.Unknown;
    private double _progress;
    private string _progressSummary = string.Empty;
    private double _fileProgress;
    private string _fileProgressSummary = string.Empty;
    private bool _hasFileProgress;
    private bool _isBusy;
    private bool _showStatus;
    private bool _initialized;
    private bool _showWineUpdateButton;
    private string _wineUpdateButtonText = string.Empty;
    private NewsItem? _selectedNews;
    private bool _isNewsDetailVisible;
    private LeftPanel _leftPanel = LeftPanel.Home;
    private LauncherText _text;
    private LanguageOption _selectedLauncherLanguage;
    private LanguageOption _selectedGameLanguage;
    private bool _use64BitClient;
    private bool _enableConsole;
    private bool _enableDxvk;
    private bool _dxvkHud;
    private bool _transferGameData;
    private IReadOnlyList<GraphicsApiOption> _graphicsApiOptions;
    private GraphicsApiOption _selectedGraphicsApi;
    private string? _savedAccountLogin;
    private string _settingsMessage = string.Empty;
    private string _addonsStatusText = string.Empty;
    private string _addonsPackVersionText = string.Empty;
    private bool _hasAddonsCatalog;
    private bool _canToggleAddons;
    private AddonsCatalogDto? _loadedAddonsCatalog;
    private bool _hasCharacters;
    private LauncherAccountOption? _selectedAccount;
    private string? _selectedRealm;
    private CancellationTokenSource? _operationCancellation;
    private bool _isGameRunning;
    private bool _suppressSelectionPersistence;
    private bool _isAccountMenuOpen;
    private string _lastErrorReport = string.Empty;

    public MainWindowViewModel(
        IPlatformService platformService,
        ILauncherService launcherService,
        INewsFeedClient newsFeedClient,
        NewsImageService newsImageService,
        ILauncherConfigurationStore configurationStore,
        LauncherRuntimeOptions runtimeOptions,
        GameConfigurationService gameConfigurationService,
        DxvkInstallService dxvkInstallService,
        AddonsInstallService addonsInstallService,
        LoginDialogService loginDialogService,
        CharactersWindowService charactersWindowService,
        RaidLogsWindowService raidLogsWindowService,
        BridgeCharacterRepository characterRepository,
        BridgeCalendarEventRepository calendarEventRepository,
        CredentialProtector credentialProtector,
        GameProcessService gameProcessService,
        WebAccountLoginService webAccountLoginService,
        WebAccountWindowService webAccountWindowService,
        WebAccountRealmDialogService webAccountRealmDialogService,
        LauncherUpdateService launcherUpdateService,
        LauncherUpdateDialogService launcherUpdateDialogService,
        OperationLogDialogService operationLogDialogService)
    {
        _platformService = platformService;
        _launcherService = launcherService;
        _newsFeedClient = newsFeedClient;
        _newsImageService = newsImageService;
        _configurationStore = configurationStore;
        _runtimeOptions = runtimeOptions;
        _gameConfigurationService = gameConfigurationService;
        _dxvkInstallService = dxvkInstallService;
        _addonsInstallService = addonsInstallService;
        _loginDialogService = loginDialogService;
        _charactersWindowService = charactersWindowService;
        _raidLogsWindowService = raidLogsWindowService;
        _characterRepository = characterRepository;
        _calendarEventRepository = calendarEventRepository;
        _credentialProtector = credentialProtector;
        _gameProcessService = gameProcessService;
        _webAccountLoginService = webAccountLoginService;
        _webAccountWindowService = webAccountWindowService;
        _webAccountRealmDialogService = webAccountRealmDialogService;
        _launcherUpdateService = launcherUpdateService;
        _launcherUpdateDialogService = launcherUpdateDialogService;
        _operationLogDialogService = operationLogDialogService;
        _gameProcessService.ProcessChanged += OnGameProcessChanged;
        _launcherLanguage = runtimeOptions.LauncherLanguage;
        _text = LocalizationCatalog.GetText(_launcherLanguage);
        _selectedLauncherLanguage = FindLanguage(
            LocalizationCatalog.LauncherLanguages,
            _launcherLanguage,
            () => LocalizationCatalog.ResolveLauncherLanguage());
        _selectedGameLanguage = FindLanguage(
            LocalizationCatalog.GameLanguages,
            runtimeOptions.GameLanguage,
            () => LocalizationCatalog.ResolveGameLanguage());
        _use64BitClient = !runtimeOptions.Use32BitClient;
        _enableConsole = runtimeOptions.EnableConsole;
        _enableDxvk = runtimeOptions.EnableDxvk;
        _dxvkHud = runtimeOptions.DxvkHud;
        _transferGameData = runtimeOptions.TransferGameData;
        _graphicsApiOptions = GraphicsApiCatalog.CreateOptions(_text);
        _selectedGraphicsApi = GraphicsApiCatalog.Resolve(
            _graphicsApiOptions,
            runtimeOptions.GraphicsApi);

        News = [];
        Addons = [];
        Accounts = [];
        Realms = [];
        ReloadAccounts();
        _selectedRealm = runtimeOptions.SelectedRealm;

        OpenWebsiteCommand = new RelayCommand(_ => Open(WebsiteUri));
        OpenForumCommand = new RelayCommand(_ => Open(ForumUri));
        OpenAccountCommand = new AsyncRelayCommand(OpenAccountAsync);
        OpenLogsCommand = new RelayCommand(_ => OpenRaidLogs());
        LoginCommand = new AsyncRelayCommand(HandleLoginAsync);
        AddAccountCommand = new AsyncRelayCommand(AddAccountAsync);
        DeleteAccountCommand = new AsyncRelayCommand(
            DeleteSelectedAccountAsync,
            () => SelectedAccount is not null);
        NewsCommand = new RelayCommand(_ => ShowNewsHome());
        AddonsCommand = new RelayCommand(_ => OpenAddonsPanel());
        SettingsCommand = new RelayCommand(_ => OpenLeftPanel(LeftPanel.Settings));
        CharactersCommand = new RelayCommand(_ => OpenCharacters(), _ => HasCharacters);

        PlayCommand = new AsyncRelayCommand(
            HandlePrimaryActionAsync,
            () => !IsGameRunning);
        CheckFilesCommand = new AsyncRelayCommand(() => RunOperationAsync(
            Text.FullCheck,
            (progress, cancellationToken) =>
                _launcherService.CheckFilesAsync(
                    progress,
                    forceFullVerification: true,
                    cancellationToken)));
        UpdateCommand = new AsyncRelayCommand(() => RunOperationAsync(
            Text.CheckingUpdates,
            _launcherService.UpdateClientAsync));
        RepairCommand = new AsyncRelayCommand(RepairClientAsync);
        UpdateWineCommand = new AsyncRelayCommand(HandleUpdateWineAsync);
        UpdateLauncherCommand = new AsyncRelayCommand(
            ForceLauncherUpdateAsync,
            () => !IsBusy);
        InstallLatestLauncherCommand = new AsyncRelayCommand(
            InstallLatestLauncherAsync,
            () => !IsBusy);
        BackFromNewsCommand = new RelayCommand(_ => CloseNews());
        PreviousNewsCommand = new RelayCommand(_ => MoveNews(-1));
        NextNewsCommand = new RelayCommand(_ => MoveNews(1));
        SaveSettingsCommand = new AsyncRelayCommand(SaveSettingsAsync);
        UpdateAddonsCatalogCommand = new AsyncRelayCommand(HandleUpdateAddonsCatalogAsync);
        CancelOperationCommand = new RelayCommand(
            _ => _operationCancellation?.Cancel(),
            _ => IsBusy);
        ShowErrorDetailsCommand = new AsyncRelayCommand(
            ShowErrorDetailsAsync,
            () => HasErrorDetails);
    }

    public ObservableCollection<NewsItem> News { get; }
    public ObservableCollection<AddonItemViewModel> Addons { get; }
    public ObservableCollection<LauncherAccountOption> Accounts { get; }
    public ObservableCollection<string> Realms { get; }
    public Action? HideLauncherToTray { get; set; }
    public Action? RestoreLauncher { get; set; }
    public Action? ExitLauncher { get; set; }
    public IReadOnlyList<LanguageOption> LauncherLanguages =>
        LocalizationCatalog.LauncherLanguages;
    public IReadOnlyList<LanguageOption> GameLanguages =>
        LocalizationCatalog.GameLanguages;

    public LauncherText Text
    {
        get => _text;
        private set => SetProperty(ref _text, value);
    }

    public string LoginButtonText =>
        string.IsNullOrWhiteSpace(_savedAccountLogin) ? Text.Login : _savedAccountLogin;

    public LauncherAccountOption? SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            var previousAccountId = _selectedAccount?.Id;
            if (!SetProperty(ref _selectedAccount, value))
            {
                return;
            }

            _savedAccountLogin = value?.Login;
            RefreshLoginButtonText();
            OnPropertyChanged(nameof(CanDeleteAccount));
            if (DeleteAccountCommand is AsyncRelayCommand deleteCommand)
            {
                deleteCommand.NotifyCanExecuteChanged();
            }
            if (!_suppressSelectionPersistence)
            {
                if (!string.IsNullOrWhiteSpace(previousAccountId)
                    && !previousAccountId.Equals(value?.Id, StringComparison.Ordinal))
                {
                    _ = _webAccountLoginService.ClearSessionAsync(previousAccountId);
                }

                var configuration = _configurationStore.Current;
                configuration.SelectedAccountId = value?.Id;
                var selected = configuration.Accounts.FirstOrDefault(account =>
                    account.Id.Equals(value?.Id, StringComparison.Ordinal));
                configuration.AccountLogin = selected?.Login;
                configuration.AccountPassword = selected?.Password;
                _ = PersistSelectedAccountAsync(value?.Id);
            }
        }
    }

    public bool HasAccounts => Accounts.Count > 0;
    public bool CanDeleteAccount => SelectedAccount is not null;

    public bool IsAccountMenuOpen
    {
        get => _isAccountMenuOpen;
        set => SetProperty(ref _isAccountMenuOpen, value);
    }

    public string? SelectedRealm
    {
        get => _selectedRealm;
        set
        {
            if (!SetProperty(ref _selectedRealm, value)
                || _suppressSelectionPersistence)
            {
                return;
            }

            _runtimeOptions.SelectedRealm = value;
            SettingsMessage = string.Empty;
            _ = _configurationStore.UpdateAsync(
                configuration => configuration.SelectedRealm = value);
        }
    }

    public bool HasRealms => Realms.Count > 0;

    public LanguageOption SelectedLauncherLanguage
    {
        get => _selectedLauncherLanguage;
        set
        {
            if (SetProperty(ref _selectedLauncherLanguage, value))
            {
                Text = LocalizationCatalog.GetText(value.Code);
                RefreshGraphicsApiOptions();
                RefreshLoginButtonText();
                SettingsMessage = string.Empty;
                OnPropertyChanged(nameof(PlayButtonText));
            }
        }
    }

    public LanguageOption SelectedGameLanguage
    {
        get => _selectedGameLanguage;
        set
        {
            if (SetProperty(ref _selectedGameLanguage, value))
            {
                SettingsMessage = string.Empty;
            }
        }
    }

    public bool Use64BitClient
    {
        get => _use64BitClient;
        set
        {
            if (SetProperty(ref _use64BitClient, value))
            {
                SettingsMessage = string.Empty;
            }
        }
    }

    public bool EnableConsole
    {
        get => _enableConsole;
        set
        {
            if (SetProperty(ref _enableConsole, value))
            {
                SettingsMessage = string.Empty;
            }
        }
    }

    public bool IsDxvkAvailable =>
        OperatingSystem.IsWindows() || OperatingSystem.IsLinux();

    public bool IsWineAvailable => OperatingSystem.IsLinux();
    public bool IsLauncherUpdateAvailable => OperatingSystem.IsWindows();

    public bool EnableDxvk
    {
        get => _enableDxvk;
        set
        {
            if (SetProperty(ref _enableDxvk, value))
            {
                if (!value)
                {
                    DxvkHud = false;
                }
                SettingsMessage = string.Empty;
                OnPropertyChanged(nameof(CanEnableDxvkHud));
            }
        }
    }

    public bool DxvkHud
    {
        get => _dxvkHud;
        set
        {
            if (SetProperty(ref _dxvkHud, value))
            {
                SettingsMessage = string.Empty;
            }
        }
    }

    public bool TransferGameData
    {
        get => _transferGameData;
        set
        {
            if (SetProperty(ref _transferGameData, value))
            {
                SettingsMessage = string.Empty;
            }
        }
    }

    public bool CanEnableDxvkHud => EnableDxvk;

    public IReadOnlyList<GraphicsApiOption> GraphicsApiOptions => _graphicsApiOptions;

    public GraphicsApiOption SelectedGraphicsApi
    {
        get => _selectedGraphicsApi;
        set
        {
            // Avalonia temporarily clears SelectedItem when ItemsSource is
            // replaced after a launcher language change. Keep the current
            // selection until the localized options are ready.
            if (value is null)
            {
                return;
            }

            if (SetProperty(ref _selectedGraphicsApi, value))
            {
                SettingsMessage = string.Empty;
            }
        }
    }

    public string SettingsMessage
    {
        get => _settingsMessage;
        private set
        {
            if (SetProperty(ref _settingsMessage, value))
            {
                OnPropertyChanged(nameof(HasSettingsMessage));
            }
        }
    }

    public bool HasSettingsMessage => !string.IsNullOrWhiteSpace(SettingsMessage);

    public string AddonsStatusText
    {
        get => _addonsStatusText;
        private set
        {
            if (SetProperty(ref _addonsStatusText, value))
            {
                OnPropertyChanged(nameof(HasAddonsStatusText));
            }
        }
    }

    public bool HasAddonsStatusText => !string.IsNullOrWhiteSpace(AddonsStatusText);

    public string AddonsPackVersionText
    {
        get => _addonsPackVersionText;
        private set => SetProperty(ref _addonsPackVersionText, value);
    }

    public bool HasAddonsCatalog
    {
        get => _hasAddonsCatalog;
        private set
        {
            if (SetProperty(ref _hasAddonsCatalog, value))
            {
                OnPropertyChanged(nameof(ShowAddonsEmptyState));
            }
        }
    }

    public bool CanToggleAddons
    {
        get => _canToggleAddons;
        private set
        {
            if (SetProperty(ref _canToggleAddons, value))
            {
                RefreshAddonToggleState();
            }
        }
    }

    public bool ShowAddonsEmptyState => !HasAddonsCatalog;

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string StatusDetail
    {
        get => _statusDetail;
        private set => SetProperty(ref _statusDetail, value);
    }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public string ProgressSummary
    {
        get => _progressSummary;
        private set => SetProperty(ref _progressSummary, value);
    }

    public double FileProgress
    {
        get => _fileProgress;
        private set => SetProperty(ref _fileProgress, value);
    }

    public string FileProgressSummary
    {
        get => _fileProgressSummary;
        private set => SetProperty(ref _fileProgressSummary, value);
    }

    public bool ShowFileProgress => _hasFileProgress && IsBusy;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(ShowProgress));
                OnPropertyChanged(nameof(ShowFileProgress));
                if (CancelOperationCommand is RelayCommand cancelCommand)
                {
                    cancelCommand.NotifyCanExecuteChanged();
                }
            }
        }
    }

    public bool IsGameRunning
    {
        get => _isGameRunning;
        private set
        {
            if (!SetProperty(ref _isGameRunning, value))
            {
                return;
            }

            OnPropertyChanged(nameof(PlayButtonText));
            if (PlayCommand is AsyncRelayCommand playCommand)
            {
                playCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string PlayButtonText =>
        IsGameRunning
            ? Text.GameRunning
            : _clientState == ClientState.Ready ? Text.Play : Text.Update;

    public bool IsClientReady => _clientState == ClientState.Ready;

    public bool ShowStatus
    {
        get => _showStatus;
        private set => SetProperty(ref _showStatus, value);
    }

    public bool ShowProgress => IsBusy;

    public bool ShowWineUpdateButton
    {
        get => _showWineUpdateButton;
        private set => SetProperty(ref _showWineUpdateButton, value);
    }

    public string WineUpdateButtonText
    {
        get => _wineUpdateButtonText;
        private set => SetProperty(ref _wineUpdateButtonText, value);
    }

    public NewsItem? SelectedNews
    {
        get => _selectedNews;
        private set => SetProperty(ref _selectedNews, value);
    }

    public bool IsNewsDetailVisible
    {
        get => _isNewsDetailVisible;
        private set
        {
            if (SetProperty(ref _isNewsDetailVisible, value))
            {
                NotifyLeftPanelVisibilityChanged();
            }
        }
    }

    public bool IsLauncherHomeVisible =>
        !IsNewsDetailVisible && _leftPanel == LeftPanel.Home;

    public bool IsSettingsPanelVisible =>
        !IsNewsDetailVisible && _leftPanel == LeftPanel.Settings;

    public bool IsAddonsPanelVisible =>
        !IsNewsDetailVisible && _leftPanel == LeftPanel.Addons;

    public bool IsSidePanelVisible => !IsNewsDetailVisible;

    public bool HasCharacters
    {
        get => _hasCharacters;
        private set
        {
            if (SetProperty(ref _hasCharacters, value)
                && CharactersCommand is RelayCommand command)
            {
                command.NotifyCanExecuteChanged();
            }
        }
    }

    public ICommand OpenWebsiteCommand { get; }
    public ICommand OpenForumCommand { get; }
    public ICommand OpenAccountCommand { get; }
    public ICommand OpenLogsCommand { get; }
    public ICommand LoginCommand { get; }
    public ICommand AddAccountCommand { get; }
    public ICommand DeleteAccountCommand { get; }
    public ICommand NewsCommand { get; }
    public ICommand AddonsCommand { get; }
    public ICommand SettingsCommand { get; }
    public ICommand CharactersCommand { get; }
    public ICommand PlayCommand { get; }
    public ICommand CheckFilesCommand { get; }
    public ICommand UpdateCommand { get; }
    public ICommand RepairCommand { get; }
    public ICommand UpdateWineCommand { get; }
    public ICommand UpdateLauncherCommand { get; }
    public ICommand InstallLatestLauncherCommand { get; }
    public ICommand BackFromNewsCommand { get; }
    public ICommand PreviousNewsCommand { get; }
    public ICommand NextNewsCommand { get; }
    public ICommand SaveSettingsCommand { get; }
    public ICommand UpdateAddonsCatalogCommand { get; }
    public ICommand CancelOperationCommand { get; }
    public ICommand ShowErrorDetailsCommand { get; }

    public bool HasErrorDetails => !string.IsNullOrWhiteSpace(_lastErrorReport);

    public void BindOwnerWindow(Window ownerWindow) => _ownerWindow = ownerWindow;

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        RefreshCharactersAvailability();
        _ = CheckLauncherUpdateAtStartupAsync();
        var newsTask = LoadNewsAsync();
        var realmsTask = LoadRealmsAsync();
        await RunOperationAsync(
            Text.CheckingClient,
            (progress, cancellationToken) =>
                _launcherService.CheckFilesAsync(progress, cancellationToken: cancellationToken));
        await Task.WhenAll(newsTask, realmsTask);
    }

    private async Task LoadRealmsAsync()
    {
        try
        {
            var realms = await _launcherService.GetRealmsAsync();
            _suppressSelectionPersistence = true;
            Realms.Clear();
            foreach (var realm in realms)
            {
                Realms.Add(realm);
            }
            var configured = _configurationStore.Current.SelectedRealm;
            SelectedRealm = Realms.FirstOrDefault(realm =>
                                realm.Equals(configured, StringComparison.OrdinalIgnoreCase))
                            ?? Realms.FirstOrDefault();
            _runtimeOptions.SelectedRealm = SelectedRealm;
            OnPropertyChanged(nameof(HasRealms));
        }
        catch (Exception error)
        {
            LauncherLog.Error("Realms", "Could not load realm list.", error);
        }
        finally
        {
            _suppressSelectionPersistence = false;
        }
        if (SelectedRealm is not null
            && string.IsNullOrWhiteSpace(_configurationStore.Current.SelectedRealm))
        {
            await _configurationStore.UpdateAsync(
                configuration => configuration.SelectedRealm = SelectedRealm);
        }
    }

    private void OpenCharacters()
    {
        RefreshCharactersAvailability();
        if (!HasCharacters || _ownerWindow is null) return;
        _charactersWindowService.Show(_ownerWindow);
    }

    private void OpenRaidLogs()
    {
        if (_ownerWindow is null)
        {
            return;
        }

        _raidLogsWindowService.Show(_ownerWindow);
    }

    private void RefreshCharactersAvailability()
    {
        try
        {
            HasCharacters = _characterRepository.HasCharacters();
        }
        catch (Exception error)
        {
            HasCharacters = false;
            LauncherLog.Error("Characters", "Could not check character database.", error);
        }
    }

    private async Task LoadNewsAsync()
    {
        News.Clear();
        var calendarNews = CreateCalendarNews();
        if (calendarNews is not null)
        {
            News.Add(calendarNews);
            _ = LoadCalendarImageAsync(calendarNews);
        }

        try
        {
            var news = await _newsFeedClient.GetNewsAsync(
                _launcherLanguage,
                CancellationToken.None);
            var colors = new[] { "#F2A93B", "#54C7B3", "#7E91FF" };

            for (var index = 0; index < news.Count; index++)
            {
                var item = news[index];
                Uri? articleUri = TryCreateArticleUri(
                    item.Url,
                    item.ImageUrl);
                var openExternalCommand = new RelayCommand(
                    _ =>
                    {
                        if (articleUri is not null)
                        {
                            Open(articleUri);
                        }
                    },
                    _ => articleUri is not null);

                NewsItem? newsItem = null;
                var viewCommand = new RelayCommand(
                    _ =>
                    {
                        if (newsItem is not null)
                        {
                            _ = ShowNewsAsync(newsItem);
                        }
                    });
                newsItem = new NewsItem
                {
                    Category = Text.NewsCategory,
                    Title = string.IsNullOrWhiteSpace(item.Head)
                        ? Text.NewsDefaultTitle
                        : item.Head.Trim(),
                    Summary = string.IsNullOrWhiteSpace(item.Body)
                        ? Text.OpenFullPublication
                        : item.Body.Trim(),
                    PublishedAt = string.IsNullOrWhiteSpace(item.PublishedAt)
                        ? "PANDAWOW"
                        : item.PublishedAt.Trim(),
                    AccentColor = colors[index % colors.Length],
                    ImageUrl = item.ImageUrl,
                    ArticleUri = articleUri,
                    ViewCommand = viewCommand,
                    OpenExternalCommand = openExternalCommand
                };
                News.Add(newsItem);
                _ = LoadNewsImageAsync(newsItem);
                if (articleUri is not null
                    && articleUri.Host.Equals(
                        PandaWowWebsiteNewsClient.NewsPageUri.Host,
                        StringComparison.OrdinalIgnoreCase))
                {
                    _ = LoadArticleAsync(newsItem);
                }
            }

            LauncherLog.Info("News", $"Displayed news items: {News.Count}.");
        }
        catch (Exception error)
        {
            LauncherLog.Error("News", "Could not load news from any channel.", error);
            News.Add(CreateFallbackNews());
        }
    }

    private NewsItem? CreateCalendarNews()
    {
        BridgeCalendarEvent? calendarEvent;
        try
        {
            calendarEvent = _calendarEventRepository.GetFeaturedEvent(DateTimeOffset.Now);
        }
        catch (Exception error)
        {
            LauncherLog.Error("Calendar", "Could not read calendar events.", error);
            return null;
        }

        if (calendarEvent is null)
        {
            return null;
        }

        var now = DateTimeOffset.Now;
        var status = FormatCalendarStatus(calendarEvent, now);
        var period = FormatCalendarPeriod(calendarEvent);
        var description = string.IsNullOrWhiteSpace(calendarEvent.Description)
            ? $"{Text.CalendarEventDescription}\n\n{period}"
            : $"{calendarEvent.Description.Trim()}\n\n{period}";

        NewsItem? newsItem = null;
        var viewCommand = new RelayCommand(
            _ =>
            {
                if (newsItem is not null)
                {
                    _ = ShowNewsAsync(newsItem);
                }
            });
        newsItem = new NewsItem
        {
            Category = Text.CalendarCategory,
            Title = calendarEvent.Title,
            Summary = status,
            PublishedAt = period,
            AccentColor = "#B77CFF",
            ImageUrl = calendarEvent.Texture?.Trim() ?? string.Empty,
            IsCalendarEvent = true,
            CalendarStatus = status,
            ArticleText = description,
            ViewCommand = viewCommand,
            OpenExternalCommand = new RelayCommand(_ => { }, _ => false)
        };
        return newsItem;
    }

    private string FormatCalendarStatus(
        BridgeCalendarEvent calendarEvent,
        DateTimeOffset now)
    {
        var localStart = calendarEvent.StartsAt.ToLocalTime();
        var localEnd = calendarEvent.EndsAt.ToLocalTime();
        if (now >= localStart && now <= localEnd)
        {
            var days = Math.Max(
                0,
                (localEnd.Date - now.Date).Days);
            return days == 0
                ? Text.EventNowEndsToday
                : string.Format(Text.EventNowDaysRemaining, days);
        }

        if (localStart.Date == now.Date)
        {
            return string.Format(Text.EventStartsToday, $"{localStart:HH:mm}");
        }

        var daysUntil = Math.Max(1, (localStart.Date - now.Date).Days);
        return string.Format(Text.EventStartsInDays, daysUntil);
    }

    private static string FormatCalendarPeriod(BridgeCalendarEvent calendarEvent)
    {
        var start = calendarEvent.StartsAt.ToLocalTime();
        var end = calendarEvent.EndsAt.ToLocalTime();
        return start.Date == end.Date
            ? $"{start:dd.MM.yyyy HH:mm}–{end:HH:mm}"
            : $"{start:dd.MM.yyyy HH:mm} — {end:dd.MM.yyyy HH:mm}";
    }

    private async Task LoadCalendarImageAsync(NewsItem item)
    {
        var texture = item.ImageUrl;
        if (Uri.TryCreate(texture, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https")
        {
            item.Image = await _newsImageService.LoadAsync(
                texture,
                CancellationToken.None);
            return;
        }

        var localPath = ResolveCalendarTexturePath(texture);
        if (localPath is null)
        {
            return;
        }

        try
        {
            await using var stream = new FileStream(
                localPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 64 * 1024,
                useAsync: true);
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            memory.Position = 0;
            item.Image = new Bitmap(memory);
        }
        catch (Exception error) when (
            error is IOException
            or UnauthorizedAccessException
            or ArgumentException)
        {
            LauncherLog.Warning(
                "Calendar",
                $"Could not load calendar texture {localPath}: {error.Message}");
        }
    }

    private string? ResolveCalendarTexturePath(string texture)
    {
        if (string.IsNullOrWhiteSpace(texture))
        {
            return null;
        }

        var normalized = texture
            .Replace('\\', Path.DirectorySeparatorChar)
            .Replace('/', Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar);
        var extension = Path.GetExtension(normalized);
        var candidates = extension.Length == 0
            ? new[] { normalized + ".png", normalized + ".jpg", normalized + ".jpeg" }
            : new[] { normalized };
        var gameRoot = Path.GetFullPath(_runtimeOptions.GameDirectory);
        foreach (var candidate in candidates)
        {
            var path = Path.GetFullPath(Path.Combine(gameRoot, candidate));
            var pathExtension = Path.GetExtension(path);
            if (path.StartsWith(gameRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                && File.Exists(path)
                && (pathExtension.Equals(".png", StringComparison.OrdinalIgnoreCase)
                    || pathExtension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                    || pathExtension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)))
            {
                return path;
            }
        }

        return null;
    }

    private NewsItem CreateFallbackNews()
    {
        NewsItem? newsItem = null;
        var viewCommand = new RelayCommand(
            _ =>
            {
                if (newsItem is not null)
                {
                    _ = ShowNewsAsync(newsItem);
                }
            });
        newsItem = new NewsItem
        {
            Category = Text.NewsCategory,
            Title = Text.NewsUnavailableTitle,
            Summary = Text.NewsUnavailableSummary,
            PublishedAt = Text.ForumLabel,
            AccentColor = "#F2A93B",
            ImageUrl = string.Empty,
            ArticleUri = ForumUri,
            ViewCommand = viewCommand,
            OpenExternalCommand = new RelayCommand(_ => Open(ForumUri))
        };
        return newsItem;
    }

    private async Task LoadNewsImageAsync(NewsItem item)
    {
        item.Image = await _newsImageService.LoadAsync(
            item.ImageUrl,
            CancellationToken.None);
    }

    private async Task ShowNewsAsync(NewsItem item)
    {
        OpenLeftPanel(LeftPanel.Home);
        SelectedNews = item;
        IsNewsDetailVisible = true;
        await LoadArticleAsync(item);
    }

    private void ShowNewsHome()
    {
        CloseNews();
        OpenLeftPanel(LeftPanel.Home);
    }

    private void OpenLeftPanel(LeftPanel panel)
    {
        if (_leftPanel == panel)
        {
            return;
        }

        _leftPanel = panel;
        NotifyLeftPanelVisibilityChanged();
    }

    private void OpenAddonsPanel()
    {
        if (_leftPanel != LeftPanel.Addons)
        {
            _leftPanel = LeftPanel.Addons;
            NotifyLeftPanelVisibilityChanged();
        }

        _ = LoadAddonsPanelAsync();
    }

    private async Task LoadAddonsPanelAsync()
    {
        try
        {
            var catalog = await _addonsInstallService.LoadLocalCatalogAsync(
                _runtimeOptions.GameDirectory);
            _loadedAddonsCatalog = catalog;
            HasAddonsCatalog = catalog is not null;
            CanToggleAddons = IsClientReady && HasAddonsCatalog;
            Addons.Clear();

            if (catalog is null)
            {
                AddonsPackVersionText = string.Empty;
                AddonsStatusText = Text.AddonsNotInstalled;
                return;
            }

            AddonsPackVersionText = string.Format(
                Text.AddonsPackVersion,
                catalog.PackVersion);
            AddonsStatusText = string.Empty;

            var enabledIds = _addonsInstallService.GetInstalledAddonIds(
                _runtimeOptions.GameDirectory,
                catalog);
            await _addonsInstallService.SynchronizeInstalledAddonIdsAsync(enabledIds);

            foreach (var addon in catalog.Addons)
            {
                var description = string.IsNullOrWhiteSpace(addon.Description)
                    ? addon.Summary
                    : addon.Description;
                var item = new AddonItemViewModel(
                    addon.Id,
                    addon.Title,
                    description,
                    enabledIds.Contains(addon.Id, StringComparer.OrdinalIgnoreCase),
                    HandleAddonEnabledChangedAsync);
                Addons.Add(item);
            }

            RefreshAddonToggleState();
        }
        catch (Exception error)
        {
            LauncherLog.Error("Addons", "Failed to load addons panel.", error);
            AddonsStatusText = LauncherLog.FormatReasonChain(error);
        }
    }

    private async Task HandleUpdateAddonsCatalogAsync()
    {
        await RunOperationAsync(
            Text.UpdateAddonsCatalog,
            async (progress, cancellationToken) =>
            {
                var result = await _addonsInstallService.UpdateCatalogAsync(
                    _runtimeOptions.GameDirectory,
                    progress,
                    cancellationToken);
                if (result.IsSuccess)
                {
                    await LoadAddonsPanelAsync();
                    AddonsStatusText = result.Message;
                }

                return result;
            });
    }

    private async Task HandleAddonEnabledChangedAsync(string addonId, bool enabled)
    {
        if (_loadedAddonsCatalog is null)
        {
            throw new InvalidOperationException(Text.AddonsNotInstalled);
        }

        if (!IsClientReady)
        {
            throw new InvalidOperationException(Text.AddonsRequiresClient);
        }

        try
        {
            await _addonsInstallService.SetAddonEnabledAsync(
                _runtimeOptions.GameDirectory,
                _loadedAddonsCatalog,
                addonId,
                enabled);
        }
        catch (Exception error)
        {
            LauncherLog.Error(
                "Addons",
                $"Failed to {(enabled ? "enable" : "disable")} addon {addonId}.",
                error);
            AddonsStatusText = LauncherLog.FormatReasonChain(error);
            throw;
        }
    }

    private void RefreshAddonToggleState()
    {
        foreach (var addon in Addons)
        {
            addon.CanToggle = CanToggleAddons;
        }
    }

    private async Task HandleLoginAsync()
    {
        await EditAccountAsync(null);
    }

    private async Task AddAccountAsync()
    {
        await EditAccountAsync(null);
    }

    private async Task EditAccountAsync(LauncherAccountOption? account)
    {
        if (_ownerWindow is null)
        {
            LauncherLog.Warning("Login", "Main window is not available for login dialog.");
            return;
        }

        string? existingLogin = account?.Login;
        string? existingPassword = null;
        var storedAccount = account is null
            ? null
            : _configurationStore.Current.Accounts.FirstOrDefault(item =>
                item.Id.Equals(account.Id, StringComparison.Ordinal));
        if (storedAccount is not null
            && AccountCredentials.TryDecrypt(
                storedAccount,
                _credentialProtector,
                out _,
                out var password))
        {
            existingPassword = password;
        }

        var result = await _loginDialogService.ShowAsync(
            _ownerWindow,
            Text,
            existingLogin,
            existingPassword);
        if (result is null)
        {
            return;
        }

        await _configurationStore.UpdateAsync(configuration =>
        {
            var target = account is null
                ? null
                : configuration.Accounts.FirstOrDefault(item =>
                    item.Id.Equals(account.Id, StringComparison.Ordinal));
            if (target is null)
            {
                target = new LauncherAccountConfiguration();
                configuration.Accounts.Add(target);
            }
            target.Login = _credentialProtector.Protect(result.Login);
            target.Password = _credentialProtector.Protect(result.Password);
            configuration.SelectedAccountId = target.Id;
            configuration.AccountLogin = target.Login;
            configuration.AccountPassword = target.Password;
        });

        LauncherLog.Info("Login", "Account credentials saved.");
        ReloadAccounts();
    }

    private void RefreshSavedAccountLogin()
    {
        ReloadAccounts();
    }

    private void ReloadAccounts()
    {
        var selectedId = _configurationStore.Current.SelectedAccountId;
        _suppressSelectionPersistence = true;
        Accounts.Clear();
        foreach (var account in _configurationStore.Current.Accounts)
        {
            if (AccountCredentials.TryDecrypt(
                    account,
                    _credentialProtector,
                    out var login,
                    out _))
            {
                Accounts.Add(new LauncherAccountOption(
                    account.Id,
                    login,
                    selected =>
                    {
                        SelectedAccount = selected;
                        IsAccountMenuOpen = false;
                    }));
            }
        }
        SelectedAccount = Accounts.FirstOrDefault(account =>
                              account.Id.Equals(selectedId, StringComparison.Ordinal))
                          ?? Accounts.FirstOrDefault();
        _savedAccountLogin = SelectedAccount?.Login;
        _suppressSelectionPersistence = false;
        OnPropertyChanged(nameof(HasAccounts));
        OnPropertyChanged(nameof(CanDeleteAccount));
        RefreshLoginButtonText();
    }

    private async Task PersistSelectedAccountAsync(string? accountId)
    {
        await _configurationStore.UpdateAsync(configuration =>
        {
            configuration.SelectedAccountId = accountId;
            var selected = configuration.Accounts.FirstOrDefault(account =>
                account.Id.Equals(accountId, StringComparison.Ordinal));
            configuration.AccountLogin = selected?.Login;
            configuration.AccountPassword = selected?.Password;
        });
    }

    private async Task DeleteSelectedAccountAsync()
    {
        var account = SelectedAccount;
        if (account is null)
        {
            return;
        }

        await _configurationStore.UpdateAsync(configuration =>
        {
            configuration.Accounts.RemoveAll(item =>
                item.Id.Equals(account.Id, StringComparison.Ordinal));
            configuration.SelectedAccountId = configuration.Accounts.FirstOrDefault()?.Id;
        });
        await _webAccountLoginService.ClearSessionAsync(account.Id);
        ReloadAccounts();
    }

    private void RefreshLoginButtonText() => OnPropertyChanged(nameof(LoginButtonText));

    private async Task SaveSettingsAsync()
    {
        var launcherLanguage = SelectedLauncherLanguage.Code;
        var gameLanguage = SelectedGameLanguage.Code;
        var use32BitClient = !Use64BitClient;
        var graphicsApi = SelectedGraphicsApi.Code;
        var selectedRealm = SelectedRealm;

        await _gameConfigurationService.WriteLocaleAsync(
            _runtimeOptions.GameDirectory,
            gameLanguage);
        await _dxvkInstallService.UpdateAndSynchronizeAsync(
            _runtimeOptions.GameDirectory,
            EnableDxvk,
            use32BitClient,
            DxvkHud,
            cancellationToken: default,
            ensureLatest: EnableDxvk);
        BridgeAddonInstaller.Synchronize(
            _runtimeOptions.GameDirectory,
            TransferGameData);
        await _configurationStore.UpdateAsync(
            configuration =>
            {
                configuration.LauncherLanguage = launcherLanguage;
                configuration.GameLanguage = gameLanguage;
                configuration.Use32BitClient = use32BitClient;
                configuration.EnableConsole = EnableConsole;
                configuration.GraphicsApi = graphicsApi;
                configuration.EnableDxvk = EnableDxvk;
                configuration.DxvkHud = DxvkHud;
                configuration.TransferGameData = TransferGameData;
                configuration.SelectedRealm = selectedRealm;
            });

        _runtimeOptions.LauncherLanguage = launcherLanguage;
        _runtimeOptions.GameLanguage = gameLanguage;
        _runtimeOptions.Use32BitClient = use32BitClient;
        _runtimeOptions.EnableConsole = EnableConsole;
        _runtimeOptions.GraphicsApi = graphicsApi;
        _runtimeOptions.EnableDxvk = EnableDxvk;
        _runtimeOptions.DxvkHud = DxvkHud;
        _runtimeOptions.TransferGameData = TransferGameData;
        _runtimeOptions.SelectedRealm = selectedRealm;
        var launcherLanguageChanged = !_launcherLanguage.Equals(
            launcherLanguage,
            StringComparison.OrdinalIgnoreCase);
        _launcherLanguage = launcherLanguage;
        Text = LocalizationCatalog.GetText(launcherLanguage);
        RefreshGraphicsApiOptions();
        RefreshLoginButtonText();
        OnPropertyChanged(nameof(PlayButtonText));
        SettingsMessage = Text.SettingsSaved;

        LauncherLog.Info(
            "Settings",
            $"Settings saved. Launcher={launcherLanguage}, Game={gameLanguage}, "
            + $"Use64BitClient={Use64BitClient}, EnableConsole={EnableConsole}, "
            + $"GraphicsApi={graphicsApi}, EnableDxvk={EnableDxvk}, "
            + $"DxvkHud={DxvkHud}, TransferGameData={TransferGameData}.");
        if (launcherLanguageChanged)
        {
            await LoadNewsAsync();
        }
    }

    private void RefreshGraphicsApiOptions()
    {
        var selectedCode = _selectedGraphicsApi?.Code
                           ?? _runtimeOptions.GraphicsApi;
        var options = GraphicsApiCatalog.CreateOptions(Text);
        var selected = GraphicsApiCatalog.Resolve(options, selectedCode);
        _graphicsApiOptions = options;
        _selectedGraphicsApi = selected;
        OnPropertyChanged(nameof(GraphicsApiOptions));
        OnPropertyChanged(nameof(SelectedGraphicsApi));
    }

    private static LanguageOption FindLanguage(
        IReadOnlyList<LanguageOption> languages,
        string code,
        Func<string> defaultCode)
    {
        var resolvedCode = string.IsNullOrWhiteSpace(code) ? defaultCode() : code;
        return languages.FirstOrDefault(item =>
                   item.Code.Equals(resolvedCode, StringComparison.OrdinalIgnoreCase))
               ?? languages.First(item =>
                   item.Code.Equals(defaultCode(), StringComparison.OrdinalIgnoreCase));
    }

    private void NotifyLeftPanelVisibilityChanged()
    {
        OnPropertyChanged(nameof(IsLauncherHomeVisible));
        OnPropertyChanged(nameof(IsSettingsPanelVisible));
        OnPropertyChanged(nameof(IsAddonsPanelVisible));
        OnPropertyChanged(nameof(IsSidePanelVisible));
    }

    private void CloseNews()
    {
        IsNewsDetailVisible = false;
        SelectedNews = null;
    }

    private void MoveNews(int offset)
    {
        if (News.Count == 0)
        {
            return;
        }

        var currentIndex = SelectedNews is null
            ? 0
            : News.IndexOf(SelectedNews);
        if (currentIndex < 0)
        {
            currentIndex = 0;
        }

        var nextNews = News[(currentIndex + offset + News.Count) % News.Count];
        SelectedNews = nextNews;
        IsNewsDetailVisible = true;
        _ = LoadArticleAsync(nextNews);
    }

    private async Task LoadArticleAsync(NewsItem item)
    {
        if (item.HasArticleText || item.IsArticleLoading)
        {
            return;
        }

        if (item.ArticleUri is null)
        {
            item.ArticleStatus = Text.MissingArticleLink;
            return;
        }

        item.IsArticleLoading = true;
        item.ArticleStatus = string.Empty;
        try
        {
            var articleText = await _newsFeedClient.GetArticleTextAsync(
                item.ArticleUri,
                CancellationToken.None);
            item.ArticleText = RemoveRepeatedArticleTitle(
                articleText,
                item.Title);
            item.ArticleStatus = string.Empty;
        }
        catch (Exception error)
        {
            LauncherLog.Error(
                "News",
                $"Could not load full article {item.ArticleUri}.",
                error);
            item.ArticleStatus = Text.ArticleLoadFailed;
        }
        finally
        {
            item.IsArticleLoading = false;
        }
    }

    private static string RemoveRepeatedArticleTitle(
        string articleText,
        string title)
    {
        var firstLineEnd = articleText.IndexOf('\n');
        var firstLine = firstLineEnd < 0
            ? articleText
            : articleText[..firstLineEnd];
        if (!firstLine.Trim().Equals(
                title.Trim(),
                StringComparison.OrdinalIgnoreCase))
        {
            return articleText;
        }

        return firstLineEnd < 0
            ? string.Empty
            : articleText[(firstLineEnd + 1)..].TrimStart();
    }

    private async Task RefreshWineUpdateStatusAsync()
    {
        if (!OperatingSystem.IsLinux())
        {
            ShowWineUpdateButton = false;
            WineUpdateButtonText = string.Empty;
            return;
        }

        try
        {
            var status = await _launcherService.GetWineUpdateStatusAsync(CancellationToken.None);
            if (status is null)
            {
                ShowWineUpdateButton = false;
                WineUpdateButtonText = string.Empty;
                return;
            }

            ShowWineUpdateButton = true;
            WineUpdateButtonText =
                $"{Text.UpdateWine} ({status.InstalledVersion} → {status.LatestVersion})";
        }
        catch (Exception error)
        {
            LauncherLog.Warning("UI", $"Could not check Wine update status: {error.Message}");
            ShowWineUpdateButton = false;
            WineUpdateButtonText = string.Empty;
        }
    }

    private Task HandleUpdateWineAsync() =>
        RunOperationAsync(Text.UpdateWine, _launcherService.UpdateWineAsync);

    private async Task CheckLauncherUpdateAtStartupAsync()
    {
        try
        {
            var release = await _launcherUpdateService.CheckAsync(
                force: false,
                cancellationToken: CancellationToken.None);
            if (release is null
                || release.Tag.Equals(
                    _configurationStore.Current.SkippedLauncherVersion,
                    StringComparison.Ordinal))
            {
                return;
            }

            while (IsBusy)
            {
                await Task.Delay(250);
            }

            if (_ownerWindow is null)
            {
                return;
            }

            var choice = await _launcherUpdateDialogService.ShowAsync(
                _ownerWindow,
                Text,
                release.Tag,
                release.Description);
            if (choice != LauncherUpdateDialogResult.Update)
            {
                await _configurationStore.UpdateAsync(configuration =>
                    configuration.SkippedLauncherVersion = release.Tag);
                return;
            }

            await InstallLauncherUpdateAsync(release);
        }
        catch (Exception error)
        {
            LauncherLog.Error(
                "LauncherUpdate",
                "Background launcher update check failed.",
                error);
        }
    }

    private async Task ForceLauncherUpdateAsync()
    {
        await RunForcedLauncherUpdateAsync(allowDowngrade: false);
    }

    private async Task InstallLatestLauncherAsync()
    {
        await RunForcedLauncherUpdateAsync(allowDowngrade: true);
    }

    private async Task RunForcedLauncherUpdateAsync(bool allowDowngrade)
    {
        if (!OperatingSystem.IsWindows())
        {
            SettingsMessage = Text.LauncherUpdateUnavailable;
            return;
        }

        IsBusy = true;
        ShowStatus = true;
        ResetProgressIndicators();
        SettingsMessage = string.Empty;
        StatusText = Text.CheckingLauncherUpdate;
        StatusDetail = Text.PleaseWait;
        _operationCancellation?.Dispose();
        _operationCancellation = new CancellationTokenSource();
        try
        {
            var release = await _launcherUpdateService.CheckAsync(
                force: true,
                allowDowngrade,
                _operationCancellation.Token);
            if (release is null)
            {
                SettingsMessage = Text.LauncherUpToDate;
                ShowStatus = false;
                return;
            }

            await InstallLauncherUpdateCoreAsync(release);
        }
        catch (Exception error)
        {
            LauncherLog.Error("LauncherUpdate", "Forced launcher update failed.", error);
            ResetProgressIndicators();
            if (error is OperationCanceledException)
            {
                ClearErrorReport();
                StatusText = Text.OperationCancelled;
                StatusDetail = Text.OperationCancelled;
            }
            else
            {
                CaptureOperationError(error);
                StatusText = Text.Error;
                StatusDetail = LauncherLog.FormatReasonChain(error);
            }
            ShowStatus = true;
        }
        finally
        {
            IsBusy = false;
            _operationCancellation?.Dispose();
            _operationCancellation = null;
        }
    }

    private async Task InstallLauncherUpdateAsync(LauncherUpdateRelease release)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ShowStatus = true;
        ResetProgressIndicators();
        StatusText = Text.DownloadingLauncherUpdate;
        StatusDetail = release.Tag;
        try
        {
            await InstallLauncherUpdateCoreAsync(release);
        }
        catch (Exception error)
        {
            LauncherLog.Error("LauncherUpdate", "Launcher update failed.", error);
            ResetProgressIndicators();
            if (error is OperationCanceledException)
            {
                ClearErrorReport();
                StatusText = Text.OperationCancelled;
                StatusDetail = Text.OperationCancelled;
            }
            else
            {
                CaptureOperationError(error);
                StatusText = Text.Error;
                StatusDetail = LauncherLog.FormatReasonChain(error);
            }
            ShowStatus = true;
        }
        finally
        {
            IsBusy = false;
            _operationCancellation?.Dispose();
            _operationCancellation = null;
        }
    }

    private async Task InstallLauncherUpdateCoreAsync(LauncherUpdateRelease release)
    {
        _operationCancellation?.Dispose();
        _operationCancellation = new CancellationTokenSource();
        var progress = new Progress<LauncherProgress>(value =>
            ApplyLauncherProgress(value, Text.DownloadingLauncherUpdate));
        var stagedPath = await _launcherUpdateService.DownloadAsync(
            release,
            progress,
            _operationCancellation.Token);
        await _configurationStore.UpdateAsync(
            configuration => configuration.SkippedLauncherVersion = null);
        _launcherUpdateService.StartHelper(release, stagedPath);
        ExitLauncher?.Invoke();
    }

    private Task RepairClientAsync()
    {
        _newsImageService.ClearDiskCache();
        return RunOperationAsync(
            Text.Repair,
            _launcherService.UpdateClientAsync);
    }

    private void Open(Uri uri)
    {
        try
        {
            LauncherLog.Info(
                "ExternalUrl",
                $"Opening external URL: {uri.GetLeftPart(UriPartial.Path)}");
            _platformService.OpenUrl(uri);
        }
        catch (Exception error)
        {
            LauncherLog.Error("UI", $"Could not open URL {uri}.", error);
            StatusText = Text.LinkOpenFailed;
            StatusDetail = LauncherLog.FormatReasonChain(error);
            ShowStatus = true;
        }
    }

    private async Task OpenAccountAsync()
    {
        if (!_webAccountLoginService.IsEmbeddedLoginAvailable
            || SelectedAccount is null)
        {
            Open(AccountUri);
            return;
        }

        var storedAccount = _configurationStore.Current.Accounts.FirstOrDefault(account =>
            account.Id.Equals(SelectedAccount.Id, StringComparison.Ordinal));
        if (storedAccount is null
            || !AccountCredentials.TryDecrypt(
                storedAccount,
                _credentialProtector,
                out var login,
                out var password))
        {
            Open(AccountUri);
            return;
        }

        try
        {
            // TODO: When cabinet HTTP requests are added, detect expired web
            // sessions and offer this authorization flow again. Persisted cookies
            // are not proof that the server still accepts the session.
            var info = await _webAccountLoginService.ShowAsync(
                storedAccount.Id,
                login,
                password,
                SelectWebAccountRealmAsync);
            if (info is not null && _ownerWindow is not null)
            {
                _webAccountWindowService.Show(
                    _ownerWindow,
                    storedAccount.Id,
                    info);
            }
        }
        catch (Exception error)
        {
            LauncherLog.Error("WebAccount", "Embedded account login failed.", error);
            StatusText = Text.Error;
            StatusDetail = LauncherLog.FormatReasonChain(error);
            ShowStatus = true;
        }
    }

    private async Task<WebAccountRealm?> SelectWebAccountRealmAsync()
    {
        if (_ownerWindow is null)
        {
            return null;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            return await _webAccountRealmDialogService.ShowAsync(_ownerWindow);
        }

        return await Dispatcher.UIThread.InvokeAsync(
            () => _webAccountRealmDialogService.ShowAsync(_ownerWindow));
    }

    private static Uri? TryCreateArticleUri(
        string articleUrl,
        string imageUrl)
    {
        if (!Uri.TryCreate(articleUrl, UriKind.Absolute, out var articleUri)
            || articleUri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        if (Uri.TryCreate(imageUrl, UriKind.Absolute, out var imageUri)
            && Uri.Compare(
                articleUri,
                imageUri,
                UriComponents.HttpRequestUrl,
                UriFormat.SafeUnescaped,
                StringComparison.OrdinalIgnoreCase) == 0)
        {
            LauncherLog.Warning(
                "News",
                $"Rejected article URL because it equals image URL: "
                + $"{articleUri.GetLeftPart(UriPartial.Path)}");
            return null;
        }

        var path = articleUri.AbsolutePath;
        if (path.Contains("/uploads/", StringComparison.OrdinalIgnoreCase)
            || IsImagePath(path))
        {
            LauncherLog.Warning(
                "News",
                $"Rejected media URL as article URL: "
                + $"{articleUri.GetLeftPart(UriPartial.Path)}");
            return null;
        }

        return articleUri;
    }

    private static bool IsImagePath(string path)
    {
        ReadOnlySpan<string> extensions =
        [
            ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".avif"
        ];
        foreach (var extension in extensions)
        {
            if (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
                || path.Contains(
                    extension + ".",
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void ShowPlaceholder(string title, string message)
    {
        StatusText = title;
        StatusDetail = message;
        ResetProgressIndicators();
        ShowStatus = true;
    }

    private async Task RunOperationAsync(
        string operationName,
        Func<IProgress<LauncherProgress>?, CancellationToken, Task<LauncherOperationResult>> operation,
        Action<LauncherOperationResult>? onSuccess = null)
    {
        _operationCancellation?.Dispose();
        _operationCancellation = new CancellationTokenSource();
        var cancellationToken = _operationCancellation.Token;
        IsBusy = true;
        ShowStatus = true;
        StatusText = operationName;
        StatusDetail = Text.PleaseWait;
        ResetProgressIndicators();
        ClearErrorReport();

        using var diagnosticsSession = OperationDiagnosticsSession.Begin(operationName);
        try
        {
            var progress = new Progress<LauncherProgress>(value => ApplyLauncherProgress(value));
            var result = await operation(progress, cancellationToken);
            if (!result.IsSuccess)
            {
                LauncherLog.Warning(
                    "UI",
                    $"Operation '{operationName}' returned failure: {result.Message}");
            }

            ApplyClientState(result.ClientState);
            if (cancellationToken.IsCancellationRequested)
            {
                ResetProgressIndicators();
                ClearErrorReport();
                StatusText = Text.OperationCancelled;
                StatusDetail = Text.OperationCancelled;
                ShowStatus = true;
                return;
            }
            if (result.IsSuccess)
            {
                ResetProgressIndicators();
                ClearErrorReport();
                StatusText = string.Empty;
                StatusDetail = string.Empty;
                ShowStatus = false;
                onSuccess?.Invoke(result);
            }
            else
            {
                ResetProgressIndicators();
                CaptureOperationError(null, result.Message);
                StatusText = Text.AttentionRequired;
                StatusDetail = result.Message;
                ShowStatus = true;
            }
        }
        catch (Exception exception)
        {
            LauncherLog.Error("UI", $"Operation '{operationName}' failed.", exception);
            ResetProgressIndicators();
            if (exception is OperationCanceledException)
            {
                ClearErrorReport();
                StatusText = Text.OperationCancelled;
                StatusDetail = Text.OperationCancelled;
            }
            else
            {
                CaptureOperationError(exception);
                StatusText = Text.Error;
                StatusDetail = LauncherLog.FormatReasonChain(exception);
            }
            ShowStatus = true;
        }
        finally
        {
            IsBusy = false;
            _operationCancellation?.Dispose();
            _operationCancellation = null;
            _ = RefreshWineUpdateStatusAsync();
        }
    }

    private Task HandlePrimaryActionAsync()
    {
        return _clientState == ClientState.Ready
            ? RunOperationAsync(
                Text.StartingGame,
                _launcherService.StartGameAsync,
                HideAfterSuccessfulGameStart)
            : RunOperationAsync(
                Text.DownloadingAndStarting,
                _launcherService.DownloadAndStartAsync,
                HideAfterSuccessfulGameStart);
    }

    private void HideAfterSuccessfulGameStart(LauncherOperationResult result)
    {
        if (result.IsSuccess
            && result.ClientState == ClientState.Ready
            && _gameProcessService.IsRunning)
        {
            IsGameRunning = true;
            StatusText = Text.GameRunning;
            StatusDetail = Text.GameRunningDetail;
            ShowStatus = true;
            HideLauncherToTray?.Invoke();
        }
    }

    private void OnGameProcessChanged(
        object? sender,
        GameProcessChangedEventArgs eventArgs)
    {
        Dispatcher.UIThread.Post(() =>
        {
            IsGameRunning = eventArgs.IsRunning;
            if (eventArgs.IsRunning)
            {
                StatusText = Text.GameRunning;
                StatusDetail = Text.GameRunningDetail;
                ShowStatus = true;
                return;
            }

            RestoreLauncher?.Invoke();
            StatusText = eventArgs.Crashed ? Text.GameCrashed : Text.GameExited;
            StatusDetail = eventArgs.Crashed
                ? Text.RepairAfterCrash
                : string.Empty;
            ShowStatus = true;
        });
    }

    private void ApplyClientState(ClientState state)
    {
        if (state == ClientState.Unknown || _clientState == state)
        {
            return;
        }

        _clientState = state;
        OnPropertyChanged(nameof(PlayButtonText));
        OnPropertyChanged(nameof(IsClientReady));
        CanToggleAddons = IsClientReady && HasAddonsCatalog;
    }

    private void ResetProgressIndicators()
    {
        Progress = 0;
        ProgressSummary = string.Empty;
        FileProgress = 0;
        FileProgressSummary = string.Empty;
        if (_hasFileProgress)
        {
            _hasFileProgress = false;
            OnPropertyChanged(nameof(ShowFileProgress));
        }
    }

    private void ClearErrorReport()
    {
        if (string.IsNullOrEmpty(_lastErrorReport))
        {
            return;
        }

        _lastErrorReport = string.Empty;
        NotifyErrorDetailsChanged();
    }

    private void CaptureOperationError(Exception? error, string? fallbackMessage = null)
    {
        var report = OperationDiagnosticsSession.BuildReport(error);
        if (string.IsNullOrWhiteSpace(report))
        {
            report = fallbackMessage ?? string.Empty;
        }
        else if (!string.IsNullOrWhiteSpace(fallbackMessage))
        {
            report = report
                + Environment.NewLine
                + Environment.NewLine
                + "Итог: "
                + fallbackMessage;
        }

        if (string.IsNullOrWhiteSpace(report))
        {
            return;
        }

        _lastErrorReport = report;
        NotifyErrorDetailsChanged();
    }

    private void NotifyErrorDetailsChanged()
    {
        OnPropertyChanged(nameof(HasErrorDetails));
        if (ShowErrorDetailsCommand is AsyncRelayCommand showErrorDetailsCommand)
        {
            showErrorDetailsCommand.NotifyCanExecuteChanged();
        }
    }

    private async Task ShowErrorDetailsAsync()
    {
        if (_ownerWindow is null || string.IsNullOrWhiteSpace(_lastErrorReport))
        {
            return;
        }

        await _operationLogDialogService.ShowAsync(
            _ownerWindow,
            Text.ErrorLogTitle,
            _lastErrorReport,
            Text.CopyErrorLog,
            Text.CloseErrorLog);
    }

    private void ApplyLauncherProgress(LauncherProgress progress, string? statusTextOverride = null)
    {
        Progress = Math.Clamp(progress.Percentage, 0, 100);
        ProgressSummary = FormatProgressSummary(progress);
        UpdateFileProgress(progress);
        StatusText = statusTextOverride ?? LocalizeProgressStage(progress.Stage);
        StatusDetail = FormatProgressDetail(progress);
    }

    private void UpdateFileProgress(LauncherProgress progress)
    {
        var shouldShow = progress.CurrentFileTotalBytes is > 0
            && progress.TotalFiles is > 1
            && !string.IsNullOrWhiteSpace(progress.CurrentFile);
        if (!shouldShow)
        {
            if (_hasFileProgress)
            {
                _hasFileProgress = false;
                OnPropertyChanged(nameof(ShowFileProgress));
            }

            FileProgress = 0;
            FileProgressSummary = string.Empty;
            return;
        }

        var processed = progress.CurrentFileProcessedBytes ?? 0;
        var total = progress.CurrentFileTotalBytes!.Value;
        FileProgress = Math.Clamp(processed * 100d / total, 0, 100);
        FileProgressSummary = FormatCurrentFileProgressSummary(progress);
        if (!_hasFileProgress)
        {
            _hasFileProgress = true;
            OnPropertyChanged(nameof(ShowFileProgress));
        }
    }

    private string FormatProgressDetail(LauncherProgress progress)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(progress.CurrentFile))
        {
            parts.Add(progress.CurrentFile);
        }
        else if (!string.IsNullOrWhiteSpace(progress.Detail))
        {
            parts.Add(LocalizeProgressDetail(progress.Detail));
        }

        if (progress.CurrentFileIndex is { } index
            && progress.TotalFiles is { } total
            && total > 0)
        {
            parts.Add($"{index}/{total}");
        }
        if (progress.BytesPerSecond is > 0)
        {
            parts.Add($"{FormatBytes(progress.BytesPerSecond.Value)}/s");
        }
        if (progress.RemainingTime is { } remaining && remaining > TimeSpan.Zero)
        {
            parts.Add(string.Format(Text.RemainingTime, FormatDuration(remaining)));
        }
        return string.Join(" · ", parts.Distinct());
    }

    private static string FormatProgressSummary(LauncherProgress progress)
    {
        var percentage = $"{Math.Clamp(progress.Percentage, 0, 100):0}%";
        var byteProgress = FormatByteProgress(progress);
        return byteProgress is null ? percentage : $"{percentage} · {byteProgress}";
    }

    private static string? FormatByteProgress(LauncherProgress progress)
    {
        if (progress.TotalBytes is not > 0)
        {
            return null;
        }

        var processed = progress.ProcessedBytes ?? 0;
        return $"{FormatMegabytes(processed)} / {FormatMegabytes(progress.TotalBytes.Value)} MB";
    }

    private static string FormatMegabytes(long bytes) =>
        (bytes / (1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture);

    private static string FormatCurrentFileProgressSummary(LauncherProgress progress)
    {
        var processed = progress.CurrentFileProcessedBytes ?? 0;
        var total = progress.CurrentFileTotalBytes!.Value;
        var percentage = Math.Clamp(processed * 100d / total, 0, 100);
        var bytes = $"{FormatMegabytes(processed)} / {FormatMegabytes(total)} MB";
        return $"{progress.CurrentFile} · {percentage:0}% · {bytes}";
    }

    private string LocalizeProgressStage(string stage) => stage switch
    {
        "Проверка файлов" or "Быстрая проверка" or "Контрольная проверка" =>
            Text.CheckingClient,
        "Скачивание клиента" => Text.DownloadingAndStarting,
        "Подготовка игры" => Text.StartingGame,
        "Получение manifest" => Text.CheckingUpdates,
        "Игра запущена" => Text.GameRunning,
        "Клиент готов" => Text.ClientState,
        _ when stage.Contains("Wine", StringComparison.OrdinalIgnoreCase) =>
            Text.UpdateWine,
        _ => stage
    };

    private string LocalizeProgressDetail(string detail) => detail switch
    {
        "Загрузка параметров игрового мира"
            or "Подключение к API PandaWOW"
            or "Проверка загруженных файлов" => Text.PleaseWait,
        _ => detail
    };

    private static string FormatBytes(double bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        var unit = 0;
        while (bytes >= 1024 && unit < units.Length - 1)
        {
            bytes /= 1024;
            unit++;
        }
        return $"{bytes:0.0} {units[unit]}";
    }

    private static string FormatDuration(TimeSpan value)
    {
        if (value.TotalHours >= 1)
        {
            return $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}";
        }

        return $"{Math.Max(0, (int)value.TotalMinutes):00}:{Math.Max(0, value.Seconds):00}";
    }
}

public sealed class LauncherAccountOption
{
    public LauncherAccountOption(
        string id,
        string login,
        Action<LauncherAccountOption> select)
    {
        Id = id;
        Login = login;
        SelectCommand = new RelayCommand(_ => select(this));
    }

    public string Id { get; }
    public string Login { get; }
    public ICommand SelectCommand { get; }

    public override string ToString() => Login;
}
