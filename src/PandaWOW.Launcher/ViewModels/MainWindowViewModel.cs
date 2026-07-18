using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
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
    private readonly XrayInstallService _xrayInstallService;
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
    private readonly LogonHealthService _logonHealthService;
    private Window? _ownerWindow;
    private string _launcherLanguage;
    private string _statusText = string.Empty;
    private string _statusDetail = string.Empty;
    private ClientState _clientState = ClientState.Unknown;
    private double _progress;
    private string _progressSummary = string.Empty;
    private double _fileProgress;
    private string _fileProgressSummary = string.Empty;
    private string _clientHealthStatus = "Unknown";
    private string _clientHealthDetail = string.Empty;
    private string _lastClientOperationSummary = string.Empty;
    private string _lastClientManifestReport = "No client check has completed yet.";
    private string _gameSessionText = string.Empty;
    private double? _smoothedBytesPerSecond;
    private bool _hasFileProgress;
    private bool _isBusy;
    private bool _showStatus;
    private bool _isCompactMode;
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
    private bool _bridgeAddonDebug;
    private IReadOnlyList<GraphicsApiOption> _graphicsApiOptions;
    private GraphicsApiOption _selectedGraphicsApi;
    private string _selectedLogonHost = LauncherLogonHosts.Default;
    private VpnModeOption _selectedVpnMode;
    private string _vpnSocks5Host = string.Empty;
    private string _vpnSocks5Port = "1080";
    private string _vpnSocks5Username = string.Empty;
    private string _vpnSocks5Password = string.Empty;
    private string _vpnXrayLink = string.Empty;
    private string _vpnXrayExecutablePath = string.Empty;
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
    private string _logonHost = LogonHealthService.DefaultHost;
    private string _logonHostText = LogonHealthService.DefaultHost;
    private string _logonLatencyText = "…";
    private string _logonStatusTooltip = string.Empty;
    private IBrush _logonStatusBrush = new SolidColorBrush(Color.Parse("#F2A93B"));
    private bool _isLogonChecking;
    private int _logonHealthRequestVersion;
    private int _operationProgressVersion;
    private CancellationTokenSource? _logonHealthCancellation;
    private Task? _logonHealthMonitorTask;
    private bool _isWorldPingOpen;
    private CancellationTokenSource? _worldPingCancellation;
    private Task? _worldPingMonitorTask;
    private DateTimeOffset? _gameSessionStartedAt;
    private DispatcherTimer? _gameSessionTimer;

    public MainWindowViewModel(
        IPlatformService platformService,
        ILauncherService launcherService,
        INewsFeedClient newsFeedClient,
        NewsImageService newsImageService,
        ILauncherConfigurationStore configurationStore,
        LauncherRuntimeOptions runtimeOptions,
        GameConfigurationService gameConfigurationService,
        DxvkInstallService dxvkInstallService,
        XrayInstallService xrayInstallService,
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
        OperationLogDialogService operationLogDialogService,
        LogonHealthService logonHealthService)
    {
        _platformService = platformService;
        _launcherService = launcherService;
        _newsFeedClient = newsFeedClient;
        _newsImageService = newsImageService;
        _configurationStore = configurationStore;
        _runtimeOptions = runtimeOptions;
        _gameConfigurationService = gameConfigurationService;
        _dxvkInstallService = dxvkInstallService;
        _xrayInstallService = xrayInstallService;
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
        _logonHealthService = logonHealthService;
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
        _bridgeAddonDebug = runtimeOptions.BridgeAddonDebug;
        _graphicsApiOptions = GraphicsApiCatalog.CreateOptions(_text);
        _selectedGraphicsApi = GraphicsApiCatalog.Resolve(
            _graphicsApiOptions,
            runtimeOptions.GraphicsApi);
        _selectedLogonHost = LauncherLogonHosts.Normalize(configurationStore.Current.LogonHost);
        _logonHost = _selectedLogonHost;
        _logonHostText = _selectedLogonHost;
        _selectedVpnMode = ResolveVpnMode(configurationStore.Current.Vpn.Mode);
        _vpnSocks5Host = configurationStore.Current.Vpn.Socks5Host;
        _vpnSocks5Port = configurationStore.Current.Vpn.Socks5Port.ToString(CultureInfo.InvariantCulture);
        _vpnSocks5Username = configurationStore.Current.Vpn.Socks5Username;
        _vpnSocks5Password = configurationStore.Current.Vpn.Socks5Password;
        _vpnXrayLink = configurationStore.Current.Vpn.XrayLink;
        _vpnXrayExecutablePath = configurationStore.Current.Vpn.XrayExecutablePath;

        News = [];
        Addons = [];
        Accounts = [];
        Realms = [];
        WorldServerPings =
        [
            new("PandaWoW Fun", "138.199.237.238", 12504),
            new("PandaWoW x100", "138.199.237.238", 15700),
            new("PandaWoW PTR", "138.199.237.238", 15260),
            new("PandaWoW Fun [RU]", "81.163.22.214", 12504),
            new("PandaWoW Fun [CN/KZ]", "213.148.5.34", 12504),
            new("PandaWoW x100 [RU]", "81.163.22.214", 15700),
            new("PandaWoW x100 [KZ]", "213.148.5.34", 15700)
        ];
        ReloadAccounts();
        _selectedRealm = runtimeOptions.SelectedRealm;
        SeedSelectedRealmOption();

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
        Play64BitCommand = new AsyncRelayCommand(
            () => LaunchWithBitnessAsync(use64BitClient: true),
            () => !IsGameRunning && !IsBusy);
        Play32BitCommand = new AsyncRelayCommand(
            () => LaunchWithBitnessAsync(use64BitClient: false),
            () => !IsGameRunning && !IsBusy);
        ShowClientDetailsCommand = new AsyncRelayCommand(ShowClientDetailsAsync);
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
        UpdateXrayCommand = new AsyncRelayCommand(
            HandleUpdateXrayAsync,
            () => !IsBusy);
        UpdateAddonsCatalogCommand = new AsyncRelayCommand(HandleUpdateAddonsCatalogAsync);
        CancelOperationCommand = new RelayCommand(
            _ => _operationCancellation?.Cancel(),
            _ => IsBusy);
        ShowErrorDetailsCommand = new AsyncRelayCommand(
            ShowErrorDetailsAsync,
            () => HasErrorDetails);
        ToggleCompactModeCommand = new RelayCommand(_ => IsCompactMode = !IsCompactMode);
        RefreshLogonHealthCommand = new AsyncRelayCommand(
            () => RefreshLogonHealthAsync(force: true),
            () => !IsLogonChecking);
        FullLogonHealthCommand = new AsyncRelayCommand(
            () => RefreshLogonHealthAsync(force: true, fullLogin: true),
            () => !IsLogonChecking);
        ToggleWorldPingPanelCommand = new RelayCommand(_ =>
            IsWorldPingOpen = !IsWorldPingOpen);
        AutoRecommendNetworkCommand = new AsyncRelayCommand(
            AutoRecommendNetworkAsync,
            () => !IsBusy && !IsLogonChecking);
        ShowNetworkDiagnosticsCommand = new AsyncRelayCommand(
            ShowNetworkDiagnosticsAsync,
            () => !IsBusy);
    }

    public ObservableCollection<NewsItem> News { get; }
    public ObservableCollection<AddonItemViewModel> Addons { get; }
    public ObservableCollection<LauncherAccountOption> Accounts { get; }
    public ObservableCollection<string> Realms { get; }
    public ObservableCollection<WorldServerPingViewModel> WorldServerPings { get; }
    public Action? HideLauncherToTray { get; set; }
    public Action? RestoreLauncher { get; set; }
    public Action? ExitLauncher { get; set; }
    public IReadOnlyList<LanguageOption> LauncherLanguages =>
        LocalizationCatalog.LauncherLanguages;
    public IReadOnlyList<LanguageOption> GameLanguages =>
        LocalizationCatalog.GameLanguages;
    public IReadOnlyList<string> LogonHosts => LauncherLogonHosts.All;
    public IReadOnlyList<VpnModeOption> VpnModeOptions { get; } =
    [
        new(LauncherVpnModes.Disabled, "Выключен"),
        new(LauncherVpnModes.Socks5, "SOCKS5"),
        new(LauncherVpnModes.XrayLink, "Xray-ссылка")
    ];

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

    public bool IsWorldPingOpen
    {
        get => _isWorldPingOpen;
        set
        {
            if (!SetProperty(ref _isWorldPingOpen, value))
            {
                return;
            }

            if (value)
            {
                StartWorldPingMonitor();
            }
            else
            {
                StopWorldPingMonitor();
            }
        }
    }

    public string? SelectedRealm
    {
        get => _selectedRealm;
        set
        {
            if (!SetProperty(ref _selectedRealm, value))
            {
                return;
            }

            RefreshSelectedWorldPing();
            OnPropertyChanged(nameof(LaunchContextText));
            if (_suppressSelectionPersistence)
            {
                return;
            }

            _runtimeOptions.SelectedRealm = value;
            _configurationStore.Current.SelectedRealm = value;
            SettingsMessage = string.Empty;
            _ = PersistSelectedRealmAsync(value);
        }
    }

    public bool HasRealms => Realms.Count > 0;

    public string LogonHostText
    {
        get => _logonHostText;
        private set
        {
            if (SetProperty(ref _logonHostText, value))
            {
                OnPropertyChanged(nameof(LaunchContextText));
            }
        }
    }

    public string LogonLatencyText
    {
        get => _logonLatencyText;
        private set => SetProperty(ref _logonLatencyText, value);
    }

    public IBrush LogonStatusBrush
    {
        get => _logonStatusBrush;
        private set => SetProperty(ref _logonStatusBrush, value);
    }

    public string LogonStatusTooltip
    {
        get => _logonStatusTooltip;
        private set => SetProperty(ref _logonStatusTooltip, value);
    }

    public bool IsLogonChecking
    {
        get => _isLogonChecking;
        private set
        {
            if (!SetProperty(ref _isLogonChecking, value))
            {
                return;
            }

            if (RefreshLogonHealthCommand is AsyncRelayCommand command)
            {
                command.NotifyCanExecuteChanged();
            }

            if (FullLogonHealthCommand is AsyncRelayCommand fullCommand)
            {
                fullCommand.NotifyCanExecuteChanged();
            }
        }
    }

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

    public bool BridgeAddonDebug
    {
        get => _bridgeAddonDebug;
        set
        {
            if (SetProperty(ref _bridgeAddonDebug, value))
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

    public string SelectedLogonHost
    {
        get => _selectedLogonHost;
        set
        {
            var normalized = LauncherLogonHosts.Normalize(value);
            if (SetProperty(ref _selectedLogonHost, normalized))
            {
                _logonHost = normalized;
                var (displayHost, _) = LogonHealthService.ParseHost(normalized);
                LogonHostText = displayHost;
                SettingsMessage = string.Empty;
                _ = RefreshLogonHealthAsync(force: true);
            }
        }
    }

    public VpnModeOption SelectedVpnMode
    {
        get => _selectedVpnMode;
        set
        {
            if (value is null)
            {
                return;
            }

            if (SetProperty(ref _selectedVpnMode, value))
            {
                SettingsMessage = string.Empty;
                OnPropertyChanged(nameof(IsVpnEnabled));
                OnPropertyChanged(nameof(IsSocks5VpnMode));
                OnPropertyChanged(nameof(IsXrayVpnMode));
            }
        }
    }

    public bool IsVpnEnabled => SelectedVpnMode.Code != LauncherVpnModes.Disabled;
    public bool IsSocks5VpnMode => SelectedVpnMode.Code == LauncherVpnModes.Socks5;
    public bool IsXrayVpnMode => SelectedVpnMode.Code == LauncherVpnModes.XrayLink;

    public string VpnSocks5Host
    {
        get => _vpnSocks5Host;
        set
        {
            if (SetProperty(ref _vpnSocks5Host, value))
            {
                SettingsMessage = string.Empty;
            }
        }
    }

    public string VpnSocks5Port
    {
        get => _vpnSocks5Port;
        set
        {
            if (SetProperty(ref _vpnSocks5Port, value))
            {
                SettingsMessage = string.Empty;
            }
        }
    }

    public string VpnSocks5Username
    {
        get => _vpnSocks5Username;
        set
        {
            if (SetProperty(ref _vpnSocks5Username, value))
            {
                SettingsMessage = string.Empty;
            }
        }
    }

    public string VpnSocks5Password
    {
        get => _vpnSocks5Password;
        set
        {
            if (SetProperty(ref _vpnSocks5Password, value))
            {
                SettingsMessage = string.Empty;
            }
        }
    }

    public string VpnXrayLink
    {
        get => _vpnXrayLink;
        set
        {
            if (SetProperty(ref _vpnXrayLink, value))
            {
                SettingsMessage = string.Empty;
            }
        }
    }

    public string VpnXrayExecutablePath
    {
        get => _vpnXrayExecutablePath;
        set
        {
            if (SetProperty(ref _vpnXrayExecutablePath, value))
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

    public string ClientHealthStatus
    {
        get => _clientHealthStatus;
        private set => SetProperty(ref _clientHealthStatus, value);
    }

    public string ClientHealthDetail
    {
        get => _clientHealthDetail;
        private set => SetProperty(ref _clientHealthDetail, value);
    }

    public string LastClientOperationSummary
    {
        get => _lastClientOperationSummary;
        private set
        {
            if (SetProperty(ref _lastClientOperationSummary, value))
            {
                OnPropertyChanged(nameof(HasClientOperationSummary));
            }
        }
    }

    public bool HasClientOperationSummary =>
        !string.IsNullOrWhiteSpace(LastClientOperationSummary);

    public string LaunchContextText
    {
        get
        {
            var realm = string.IsNullOrWhiteSpace(SelectedRealm)
                ? "realm: ?"
                : $"realm: {SelectedRealm}";
            var logon = string.IsNullOrWhiteSpace(LogonHostText)
                ? "logon: ?"
                : $"logon: {LogonHostText}";
            return $"{realm} · {logon}";
        }
    }

    public string GameSessionText
    {
        get => _gameSessionText;
        private set => SetProperty(ref _gameSessionText, value);
    }

    public bool ShowGameSessionStatus => IsGameRunning;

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
                if (UpdateXrayCommand is AsyncRelayCommand updateXrayCommand)
                {
                    updateXrayCommand.NotifyCanExecuteChanged();
                }
                if (Play64BitCommand is AsyncRelayCommand play64BitCommand)
                {
                    play64BitCommand.NotifyCanExecuteChanged();
                }
                if (Play32BitCommand is AsyncRelayCommand play32BitCommand)
                {
                    play32BitCommand.NotifyCanExecuteChanged();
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
            OnPropertyChanged(nameof(ShowGameSessionStatus));
            UpdateGameSessionTracking(value);
            if (PlayCommand is AsyncRelayCommand playCommand)
            {
                playCommand.NotifyCanExecuteChanged();
            }
            if (Play64BitCommand is AsyncRelayCommand play64BitCommand)
            {
                play64BitCommand.NotifyCanExecuteChanged();
            }
            if (Play32BitCommand is AsyncRelayCommand play32BitCommand)
            {
                play32BitCommand.NotifyCanExecuteChanged();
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

    public bool IsCompactMode
    {
        get => _isCompactMode;
        set
        {
            if (!SetProperty(ref _isCompactMode, value))
            {
                return;
            }

            OnPropertyChanged(nameof(IsFullMode));
            OnPropertyChanged(nameof(WindowWidth));
            OnPropertyChanged(nameof(WindowHeight));
            OnPropertyChanged(nameof(WindowMinWidth));
            OnPropertyChanged(nameof(WindowMinHeight));
            OnPropertyChanged(nameof(WindowMaxWidth));
            OnPropertyChanged(nameof(WindowMaxHeight));
            IsAccountMenuOpen = false;
            IsWorldPingOpen = false;
        }
    }

    public bool IsFullMode => !IsCompactMode;

    public double WindowWidth => IsCompactMode ? 920 : 1200;
    public double WindowHeight => IsCompactMode ? 220 : 720;
    public double WindowMinWidth => WindowWidth;
    public double WindowMinHeight => WindowHeight;
    public double WindowMaxWidth => WindowWidth;
    public double WindowMaxHeight => WindowHeight;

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
    public ICommand Play64BitCommand { get; }
    public ICommand Play32BitCommand { get; }
    public ICommand ShowClientDetailsCommand { get; }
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
    public ICommand UpdateXrayCommand { get; }
    public ICommand UpdateAddonsCatalogCommand { get; }
    public ICommand CancelOperationCommand { get; }
    public ICommand ShowErrorDetailsCommand { get; }
    public ICommand ToggleCompactModeCommand { get; }
    public ICommand RefreshLogonHealthCommand { get; }
    public ICommand FullLogonHealthCommand { get; }
    public ICommand ToggleWorldPingPanelCommand { get; }
    public ICommand AutoRecommendNetworkCommand { get; }
    public ICommand ShowNetworkDiagnosticsCommand { get; }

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
        StartLogonHealthMonitor();
    }

    public void StopLogonHealthMonitor()
    {
        _logonHealthCancellation?.Cancel();
        _logonHealthCancellation?.Dispose();
        _logonHealthCancellation = null;
        _logonHealthMonitorTask = null;
        StopWorldPingMonitor();
    }

    private void StartLogonHealthMonitor()
    {
        if (_logonHealthCancellation is not null)
        {
            return;
        }

        _logonHealthCancellation = new CancellationTokenSource();
        var token = _logonHealthCancellation.Token;
        _logonHealthMonitorTask = Task.Run(() => RunLogonHealthMonitorAsync(token), token);
    }

    private async Task RunLogonHealthMonitorAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RefreshLogonHealthAsync(force: false, cancellationToken: cancellationToken);
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await RefreshLogonHealthAsync(force: false, cancellationToken: cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Monitor stopped with the main window.
        }
        catch (Exception error)
        {
            LauncherLog.Error("LogonHealth", "Logon health monitor failed.", error);
        }
    }

    private void StartWorldPingMonitor()
    {
        if (_worldPingCancellation is not null)
        {
            return;
        }

        RefreshSelectedWorldPing();
        _worldPingCancellation = new CancellationTokenSource();
        var token = _worldPingCancellation.Token;
        _worldPingMonitorTask = Task.Run(() => RunWorldPingMonitorAsync(token), token);
    }

    private void StopWorldPingMonitor()
    {
        _worldPingCancellation?.Cancel();
        _worldPingCancellation?.Dispose();
        _worldPingCancellation = null;
        _worldPingMonitorTask = null;
    }

    private async Task RunWorldPingMonitorAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var results = await Task.WhenAll(
                    WorldServerPings.Select(server =>
                        PingWorldServerAsync(server.Host, server.Port, cancellationToken)));

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    for (var i = 0; i < WorldServerPings.Count; i++)
                    {
                        WorldServerPings[i].UpdateLatency(results[i]);
                    }
                });

                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Popup closed.
        }
        catch (Exception error)
        {
            LauncherLog.Warning("WorldPing", $"World ping monitor stopped: {error.Message}");
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                foreach (var server in WorldServerPings)
                {
                    server.UpdateLatency(null);
                }
            });
        }
    }

    private static async Task<int?> PingWorldServerAsync(
        string host,
        int port,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(1500));
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, timeout.Token);
            stopwatch.Stop();
            return (int)Math.Clamp(stopwatch.ElapsedMilliseconds, 0, int.MaxValue);
        }
        catch (Exception error) when (
            error is SocketException
                or IOException
                or ObjectDisposedException
                or OperationCanceledException)
        {
            return null;
        }
    }

    private async Task AutoRecommendNetworkAsync()
    {
        StatusText = "Network recommendation";
        StatusDetail = "Checking logon/world endpoints...";
        ShowStatus = true;

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var logonResults = await Task.WhenAll(
            LauncherLogonHosts.All.Select(host =>
            {
                var (parsedHost, parsedPort) = LogonHealthService.ParseHost(host);
                return ProbeEndpointAsync("logon", host, parsedHost, parsedPort, timeout.Token);
            }));
        var worldResults = await Task.WhenAll(
            WorldServerPings.Select(server =>
                ProbeEndpointAsync("world", server.Name, server.Host, server.Port, timeout.Token)));

        var bestLogon = logonResults
            .Where(result => result.IsTcpOnline)
            .OrderBy(result => result.TcpLatencyMs)
            .FirstOrDefault();
        var bestWorld = SelectBestWorldRecommendation(worldResults);

        var builder = BuildNetworkDiagnosticsReport(logonResults, worldResults);
        if (bestLogon is not null)
        {
            SelectedLogonHost = bestLogon.Name;
            await _configurationStore.UpdateAsync(configuration =>
                configuration.LogonHost = LauncherLogonHosts.Normalize(bestLogon.Name));
        }

        StatusText = "Network recommendation";
        StatusDetail = bestLogon is null
            ? "No online logon endpoint found."
            : $"Best logon: {bestLogon.Name} ({bestLogon.TcpLatencyMs} ms)"
              + (bestWorld is null ? string.Empty : $" / world: {bestWorld.Name} ({bestWorld.TcpLatencyMs} ms)");
        ShowStatus = true;

        if (_ownerWindow is not null)
        {
            await _operationLogDialogService.ShowAsync(
                _ownerWindow,
                "Network recommendation",
                builder,
                Text.CopyErrorLog,
                Text.CloseErrorLog);
        }
    }

    private async Task ShowNetworkDiagnosticsAsync()
    {
        if (_ownerWindow is null)
        {
            return;
        }

        StatusText = "Network diagnostics";
        StatusDetail = "Checking DNS/TCP...";
        ShowStatus = true;

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var logonResults = await Task.WhenAll(
            LauncherLogonHosts.All.Select(host =>
            {
                var (parsedHost, parsedPort) = LogonHealthService.ParseHost(host);
                return ProbeEndpointAsync("logon", host, parsedHost, parsedPort, timeout.Token);
            }));
        var worldResults = await Task.WhenAll(
            WorldServerPings.Select(server =>
                ProbeEndpointAsync("world", server.Name, server.Host, server.Port, timeout.Token)));

        StatusText = "Network diagnostics";
        StatusDetail = "DNS/TCP report is ready.";
        ShowStatus = true;

        await _operationLogDialogService.ShowAsync(
            _ownerWindow,
            "DNS/TCP diagnostics",
            BuildNetworkDiagnosticsReport(logonResults, worldResults),
            Text.CopyErrorLog,
            Text.CloseErrorLog);
    }

    private NetworkProbeResult? SelectBestWorldRecommendation(
        IEnumerable<NetworkProbeResult> worldResults)
    {
        var selected = NormalizeRealmOption(SelectedRealm ?? string.Empty);
        var online = worldResults
            .Where(result => result.IsTcpOnline)
            .ToList();
        if (online.Count == 0)
        {
            return null;
        }

        var selectedRealmResults = online
            .Where(result => !string.IsNullOrWhiteSpace(selected)
                             && NormalizeRealmOption(result.Name)
                                 .Contains(selected, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return (selectedRealmResults.Count > 0 ? selectedRealmResults : online)
            .OrderBy(result => result.TcpLatencyMs)
            .FirstOrDefault();
    }

    private static async Task<NetworkProbeResult> ProbeEndpointAsync(
        string kind,
        string name,
        string host,
        int port,
        CancellationToken cancellationToken)
    {
        var dnsWatch = Stopwatch.StartNew();
        string[] addresses = [];
        string? dnsError = null;
        try
        {
            addresses = (await Dns.GetHostAddressesAsync(host, cancellationToken))
                .Select(address => address.ToString())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception error) when (
            error is SocketException
                or OperationCanceledException)
        {
            dnsError = error.Message;
        }
        finally
        {
            dnsWatch.Stop();
        }

        var tcpWatch = Stopwatch.StartNew();
        string? tcpError = null;
        int? latency = null;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linked.CancelAfter(TimeSpan.FromMilliseconds(1800));
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, linked.Token);
            tcpWatch.Stop();
            latency = (int)Math.Clamp(tcpWatch.ElapsedMilliseconds, 0, int.MaxValue);
        }
        catch (Exception error) when (
            error is SocketException
                or IOException
                or ObjectDisposedException
                or OperationCanceledException)
        {
            tcpWatch.Stop();
            tcpError = error.Message;
        }

        return new NetworkProbeResult(
            kind,
            name,
            host,
            port,
            addresses,
            dnsError,
            (int)Math.Clamp(dnsWatch.ElapsedMilliseconds, 0, int.MaxValue),
            latency,
            tcpError);
    }

    private string BuildNetworkDiagnosticsReport(
        IReadOnlyCollection<NetworkProbeResult> logonResults,
        IReadOnlyCollection<NetworkProbeResult> worldResults)
    {
        var bestLogon = logonResults
            .Where(result => result.IsTcpOnline)
            .OrderBy(result => result.TcpLatencyMs)
            .FirstOrDefault();
        var bestWorld = SelectBestWorldRecommendation(worldResults);
        var builder = new StringBuilder()
            .AppendLine("Network diagnostics")
            .AppendLine($"Generated: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}")
            .AppendLine($"Selected logon: {SelectedLogonHost}")
            .AppendLine($"Selected realm: {SelectedRealm}")
            .AppendLine()
            .AppendLine("Recommendation")
            .AppendLine(bestLogon is null
                ? "Best logon: none online"
                : $"Best logon: {bestLogon.Name} / {bestLogon.TcpLatencyMs} ms / {bestLogon.Endpoint}")
            .AppendLine(bestWorld is null
                ? "Best world: none online"
                : $"Best world: {bestWorld.Name} / {bestWorld.TcpLatencyMs} ms / {bestWorld.Endpoint}")
            .AppendLine();

        AppendProbeGroup(builder, "Logon endpoints", logonResults);
        AppendProbeGroup(builder, "World endpoints", worldResults);
        return builder.ToString();
    }

    private static void AppendProbeGroup(
        StringBuilder builder,
        string title,
        IEnumerable<NetworkProbeResult> results)
    {
        builder.AppendLine(title);
        foreach (var result in results.OrderBy(item => item.Kind).ThenBy(item => item.Name))
        {
            builder
                .AppendLine($"- {result.Name} ({result.Endpoint})")
                .AppendLine($"  DNS: {(result.IsDnsResolved ? "ok" : "failed")} / {result.DnsLatencyMs} ms"
                            + (result.DnsError is null ? string.Empty : $" / {result.DnsError}"))
                .AppendLine($"  IP: {(result.Addresses.Count == 0 ? "<none>" : string.Join(", ", result.Addresses))}")
                .AppendLine($"  TCP: {(result.IsTcpOnline ? "ok" : "failed")}"
                            + (result.TcpLatencyMs is null ? string.Empty : $" / {result.TcpLatencyMs} ms")
                            + (result.TcpError is null ? string.Empty : $" / {result.TcpError}"));
        }
        builder.AppendLine();
    }

    private async Task RefreshLogonHealthAsync(
        bool force,
        bool fullLogin = false,
        CancellationToken cancellationToken = default)
    {
        if (IsLogonChecking && !force)
        {
            return;
        }

        var requestVersion = Interlocked.Increment(ref _logonHealthRequestVersion);
        var host = LauncherLogonHosts.Normalize(_selectedLogonHost);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            IsLogonChecking = true;
            var (displayHost, _) = LogonHealthService.ParseHost(host);
            LogonHostText = displayHost;
            LogonLatencyText = "…";
            LogonStatusBrush = new SolidColorBrush(Color.Parse("#F2A93B"));
            LogonStatusTooltip = Text.LogonStatusChecking;
        });

        try
        {
            if (string.IsNullOrWhiteSpace(host))
            {
                host = LogonHealthService.DefaultHost;
            }

            _logonHost = host;
            var (displayHost, _) = LogonHealthService.ParseHost(host);
            var result = fullLogin
                ? await CheckFullLogonHealthAsync(host, cancellationToken)
                : await _logonHealthService.CheckAsync(host, cancellationToken);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (requestVersion == Volatile.Read(ref _logonHealthRequestVersion))
                {
                    ApplyLogonHealthResult(result, displayHost);
                }
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LauncherLog.Error("LogonHealth", "Logon health check failed.", error);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (requestVersion != Volatile.Read(ref _logonHealthRequestVersion))
                {
                    return;
                }

                var (displayHost, _) = LogonHealthService.ParseHost(_logonHost);
                LogonHostText = displayHost;
                LogonLatencyText = "—";
                LogonStatusBrush = new SolidColorBrush(Color.Parse("#E05555"));
                LogonStatusTooltip = $"{displayHost} · {Text.LogonStatusOffline}";
            });
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (requestVersion == Volatile.Read(ref _logonHealthRequestVersion))
                {
                    IsLogonChecking = false;
                }
            });
        }
    }

    private async Task<LogonHealthResult> CheckFullLogonHealthAsync(
        string host,
        CancellationToken cancellationToken)
    {
        if (!AccountCredentials.TryDecrypt(
                _configurationStore.Current,
                _credentialProtector,
                out var login,
                out var password))
        {
            var (parsedHost, parsedPort) = LogonHealthService.ParseHost(host);
            return new LogonHealthResult(
                false,
                null,
                parsedHost,
                parsedPort,
                LogonAuthResult.CredentialsUnavailable,
                Text.LoginValidationError);
        }

        return await _logonHealthService.CheckLoginAsync(
            host,
            login,
            password,
            SelectedRealm,
            cancellationToken);
    }

    private void ApplyLogonHealthResult(LogonHealthResult result, string displayHost)
    {
        LogonHostText = displayHost;
        if (result.IsOnline && result.LatencyMs is int latency)
        {
            LogonLatencyText = $"{latency} ms";
            LogonStatusBrush = new SolidColorBrush(Color.Parse("#3ECC6E"));
            var authLabel = FormatLogonAuthResult(result.AuthResult);
            var onlineDetail = string.IsNullOrWhiteSpace(result.ErrorMessage)
                ? authLabel
                : $"{authLabel}: {result.ErrorMessage}";
            LogonStatusTooltip =
                $"{displayHost} · {latency} ms · BNet {LogonHealthService.ClientVersion} · {onlineDetail}";
            return;
        }

        LogonLatencyText = "—";
        LogonStatusBrush = new SolidColorBrush(Color.Parse("#E05555"));
        var detail = result.AuthResult switch
        {
            LogonAuthResult.Timeout => Text.LogonStatusTimeout,
            LogonAuthResult.CredentialsUnavailable => Text.LoginValidationError,
            LogonAuthResult.ConnectionFailed => Text.LogonStatusOffline,
            _ => FormatLogonAuthResult(result.AuthResult)
        };
        LogonStatusTooltip = string.IsNullOrWhiteSpace(result.ErrorMessage)
            ? $"{displayHost} · {detail}"
            : $"{displayHost} · {detail}: {result.ErrorMessage}";
    }

    private string FormatLogonAuthResult(LogonAuthResult authResult) =>
        authResult switch
        {
            LogonAuthResult.Success => Text.LogonAuthOk,
            LogonAuthResult.Challenge => Text.LogonAuthOk,
            LogonAuthResult.UnknownAccount => Text.LogonAuthUnknownAccount,
            LogonAuthResult.IncorrectPassword => Text.LogonAuthIncorrectPassword,
            LogonAuthResult.Banned => Text.LogonAuthBanned,
            LogonAuthResult.Suspended => Text.LogonAuthSuspended,
            LogonAuthResult.VersionInvalid => Text.LogonAuthVersionInvalid,
            LogonAuthResult.VersionUpdate => Text.LogonAuthVersionUpdate,
            LogonAuthResult.AlreadyOnline => Text.LogonAuthAlreadyOnline,
            LogonAuthResult.CredentialsUnavailable => Text.LoginValidationError,
            LogonAuthResult.InvalidProtocol => Text.LogonAuthInvalidProtocol,
            LogonAuthResult.UnexpectedResponse => Text.LogonAuthUnexpectedResponse,
            _ => Text.LogonAuthOk
        };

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
            var configured = _configurationStore.Current.SelectedRealm
                             ?? _runtimeOptions.SelectedRealm
                             ?? SelectedRealm;
            SelectedRealm = FindRealmOption(configured)
                            ?? Realms.FirstOrDefault();
            _runtimeOptions.SelectedRealm = SelectedRealm;
            RefreshSelectedWorldPing();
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
            && !string.Equals(
                _configurationStore.Current.SelectedRealm,
                SelectedRealm,
                StringComparison.Ordinal))
        {
            await _configurationStore.UpdateAsync(
                configuration => configuration.SelectedRealm = SelectedRealm);
        }
    }

    private string? FindRealmOption(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }

        var normalized = NormalizeRealmOption(configured);
        return Realms.FirstOrDefault(realm =>
                   realm.Equals(configured, StringComparison.OrdinalIgnoreCase))
               ?? Realms.FirstOrDefault(realm =>
                   NormalizeRealmOption(realm).Equals(
                       normalized,
                       StringComparison.OrdinalIgnoreCase));
    }

    private void SeedSelectedRealmOption()
    {
        var configured = _configurationStore.Current.SelectedRealm
                         ?? _runtimeOptions.SelectedRealm;
        if (string.IsNullOrWhiteSpace(configured))
        {
            return;
        }

        _selectedRealm = configured;
        if (!Realms.Any(realm =>
                realm.Equals(configured, StringComparison.OrdinalIgnoreCase)))
        {
            Realms.Add(configured);
            OnPropertyChanged(nameof(HasRealms));
        }

        RefreshSelectedWorldPing();
        OnPropertyChanged(nameof(SelectedRealm));
    }

    private static string NormalizeRealmOption(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(char.ToUpperInvariant(ch));
            }
        }

        return builder.ToString();
    }

    private void RefreshSelectedWorldPing()
    {
        var selected = NormalizeRealmOption(SelectedRealm ?? string.Empty);
        foreach (var server in WorldServerPings)
        {
            server.IsSelected = !string.IsNullOrWhiteSpace(selected)
                                && NormalizeRealmOption(server.Name)
                                    .Equals(selected, StringComparison.OrdinalIgnoreCase);
        }
    }

    private async Task PersistSelectedRealmAsync(string? selectedRealm)
    {
        await _configurationStore.UpdateAsync(
            configuration => configuration.SelectedRealm = selectedRealm);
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
        var logonHost = LauncherLogonHosts.Normalize(SelectedLogonHost);
        if (!TryBuildVpnConfiguration(out var vpnConfiguration, out var vpnError))
        {
            SettingsMessage = vpnError;
            return;
        }

        await _gameConfigurationService.WriteLocaleAsync(
            _runtimeOptions.GameDirectory,
            gameLanguage,
            logonHost);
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
        if (TransferGameData)
        {
            BridgeDebugSettingsSynchronizer.Synchronize(
                _runtimeOptions.GameDirectory,
                BridgeAddonDebug);
        }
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
                configuration.BridgeAddonDebug = BridgeAddonDebug;
                configuration.SelectedRealm = selectedRealm;
                configuration.LogonHost = logonHost;
                configuration.Vpn = vpnConfiguration;
            });

        _runtimeOptions.LauncherLanguage = launcherLanguage;
        _runtimeOptions.GameLanguage = gameLanguage;
        _runtimeOptions.Use32BitClient = use32BitClient;
        _runtimeOptions.EnableConsole = EnableConsole;
        _runtimeOptions.GraphicsApi = graphicsApi;
        _runtimeOptions.EnableDxvk = EnableDxvk;
        _runtimeOptions.DxvkHud = DxvkHud;
        _runtimeOptions.TransferGameData = TransferGameData;
        _runtimeOptions.BridgeAddonDebug = BridgeAddonDebug;
        _runtimeOptions.SelectedRealm = selectedRealm;
        SelectedLogonHost = logonHost;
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
            + $"DxvkHud={DxvkHud}, TransferGameData={TransferGameData}, "
            + $"BridgeAddonDebug={BridgeAddonDebug}, "
            + $"LogonHost={logonHost}, "
            + $"VpnMode={vpnConfiguration.Mode}.");
        if (launcherLanguageChanged)
        {
            await LoadNewsAsync();
        }
    }

    private bool TryBuildVpnConfiguration(
        out LauncherVpnConfiguration vpnConfiguration,
        out string error)
    {
        vpnConfiguration = new LauncherVpnConfiguration
        {
            Mode = SelectedVpnMode.Code,
            Socks5Host = VpnSocks5Host.Trim(),
            Socks5Username = VpnSocks5Username.Trim(),
            Socks5Password = VpnSocks5Password,
            XrayLink = VpnXrayLink.Trim(),
            XrayExecutablePath = VpnXrayExecutablePath.Trim()
        };
        error = string.Empty;

        if (vpnConfiguration.Mode == LauncherVpnModes.Disabled)
        {
            vpnConfiguration.Socks5Port = 1080;
            return true;
        }

        if (vpnConfiguration.Mode == LauncherVpnModes.Socks5)
        {
            if (string.IsNullOrWhiteSpace(vpnConfiguration.Socks5Host))
            {
                error = "Укажите SOCKS5 хост.";
                return false;
            }

            if (!int.TryParse(
                    VpnSocks5Port,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var port)
                || port is < 1 or > 65535)
            {
                error = "Укажите корректный SOCKS5 порт.";
                return false;
            }

            vpnConfiguration.Socks5Port = port;
            return true;
        }

        if (vpnConfiguration.Mode == LauncherVpnModes.XrayLink)
        {
            vpnConfiguration.Socks5Port = 1080;
            if (string.IsNullOrWhiteSpace(vpnConfiguration.XrayLink))
            {
                error = "Вставьте Xray-ссылку или полный JSON-конфиг.";
                return false;
            }

            return true;
        }

        error = "Выбран неизвестный режим VPN.";
        return false;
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

    private VpnModeOption ResolveVpnMode(string? code) =>
        VpnModeOptions.FirstOrDefault(option =>
            option.Code.Equals(code, StringComparison.Ordinal))
        ?? VpnModeOptions[0];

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

    private Task HandleUpdateXrayAsync() =>
        RunOperationAsync(
            "Xray",
            async (progress, cancellationToken) =>
            {
                await _xrayInstallService.EnsureLatestAsync(progress, cancellationToken);
                return new LauncherOperationResult(
                    true,
                    $"Xray {_xrayInstallService.GetInstalledVersion()} installed.",
                    _clientState);
            });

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

    private async Task RepairClientAsync()
    {
        if (_ownerWindow is null)
        {
            await RunRepairFilesAsync();
            return;
        }

        var options = await ShowRepairOptionsDialogAsync(_ownerWindow);
        if (options is null)
        {
            return;
        }

        if (options.ClearCache || options.ClearErrors || options.ClearLogs || options.ClearScreenshots)
        {
            var cleanupSummary = ClearSelectedGameFolders(options);
            StatusText = "Cleanup completed";
            StatusDetail = cleanupSummary;
            ShowStatus = true;
        }

        if (options.CheckFiles)
        {
            _newsImageService.ClearDiskCache();
            await RunRepairFilesAsync();
        }

        if (options.UpdateLauncher)
        {
            await ForceLauncherUpdateAsync();
        }
    }

    private Task RunRepairFilesAsync() =>
        RunOperationAsync(
            Text.Repair,
            _launcherService.UpdateClientAsync);

    private static async Task<RepairOptions?> ShowRepairOptionsDialogAsync(Window owner)
    {
        var dialog = new Window
        {
            Title = "Repair",
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#121722")),
            ShowInTaskbar = false
        };

        var checkFiles = new CheckBox { Content = "Check and repair game files", IsChecked = true };
        var clearCache = new CheckBox { Content = "Clear Cache" };
        var clearErrors = new CheckBox { Content = "Clear Errors" };
        var clearLogs = new CheckBox { Content = "Clear Logs" };
        var clearScreenshots = new CheckBox { Content = "Clear Screenshots" };
        var updateLauncher = new CheckBox { Content = "Update launcher" };

        var cancelButton = new Button
        {
            Content = "Cancel",
            MinWidth = 110
        };
        cancelButton.Click += (_, _) => dialog.Close(null);

        var runButton = new Button
        {
            Content = "Run",
            MinWidth = 110,
            Classes = { "settingsSave" }
        };
        runButton.Click += (_, _) => dialog.Close(new RepairOptions(
            checkFiles.IsChecked == true,
            clearCache.IsChecked == true,
            clearErrors.IsChecked == true,
            clearLogs.IsChecked == true,
            clearScreenshots.IsChecked == true,
            updateLauncher.IsChecked == true));

        dialog.Content = new Border
        {
            Margin = new Thickness(24),
            Padding = new Thickness(24),
            Background = new SolidColorBrush(Color.Parse("#E1141924")),
            BorderBrush = new SolidColorBrush(Color.Parse("#2CFFFFFF")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = new StackPanel
            {
                Spacing = 16,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Repair actions",
                        Classes = { "settingsTitle" }
                    },
                    new TextBlock
                    {
                        Text = "Select what the launcher should do now.",
                        Classes = { "muted" },
                        TextWrapping = TextWrapping.Wrap
                    },
                    new StackPanel
                    {
                        Spacing = 8,
                        Children =
                        {
                            checkFiles,
                            clearCache,
                            clearErrors,
                            clearLogs,
                            clearScreenshots,
                            updateLauncher
                        }
                    },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 10,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Children = { cancelButton, runButton }
                    }
                }
            }
        };

        return await dialog.ShowDialog<RepairOptions?>(owner);
    }

    private string ClearSelectedGameFolders(RepairOptions options)
    {
        var targets = new List<string>();
        if (options.ClearCache)
        {
            targets.Add("Cache");
        }
        if (options.ClearErrors)
        {
            targets.Add("Errors");
        }
        if (options.ClearLogs)
        {
            targets.Add("Logs");
        }
        if (options.ClearScreenshots)
        {
            targets.Add("Screenshots");
        }

        var gameRoot = Path.GetFullPath(_runtimeOptions.GameDirectory);
        var deletedFiles = 0;
        var deletedDirectories = 0;
        foreach (var target in targets)
        {
            var targetPath = Path.GetFullPath(Path.Combine(gameRoot, target));
            if (!IsPathInsideDirectory(targetPath, gameRoot) || !Directory.Exists(targetPath))
            {
                continue;
            }

            deletedFiles += Directory.EnumerateFiles(targetPath, "*", SearchOption.AllDirectories).Count();
            deletedDirectories += Directory.EnumerateDirectories(targetPath, "*", SearchOption.AllDirectories).Count() + 1;
            Directory.Delete(targetPath, recursive: true);
        }

        return $"Deleted {deletedFiles} files, {deletedDirectories} folders";
    }

    private static bool IsPathInsideDirectory(string path, string directory)
    {
        var normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
        var normalizedDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
        return normalizedPath.StartsWith(normalizedDirectory, StringComparison.OrdinalIgnoreCase);
    }

    private async Task LaunchWithBitnessAsync(bool use64BitClient)
    {
        if (Use64BitClient != use64BitClient)
        {
            Use64BitClient = use64BitClient;
            await SaveSettingsAsync();
        }

        await HandlePrimaryActionAsync();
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
        var progressVersion = Interlocked.Increment(ref _operationProgressVersion);

        using var diagnosticsSession = OperationDiagnosticsSession.Begin(operationName);
        try
        {
            var progress = new Progress<LauncherProgress>(value =>
            {
                if (progressVersion == Volatile.Read(ref _operationProgressVersion))
                {
                    ApplyLauncherProgress(value);
                }
            });
            var result = await operation(progress, cancellationToken);
            CompleteOperationProgress(progressVersion);
            if (!result.IsSuccess)
            {
                LauncherLog.Warning(
                    "UI",
                    $"Operation '{operationName}' returned failure: {result.Message}");
            }

            ApplyClientState(result.ClientState);
            ApplyClientOperationResult(result);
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
            CompleteOperationProgress(progressVersion);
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
            CompleteOperationProgress(progressVersion);
            IsBusy = false;
            _operationCancellation?.Dispose();
            _operationCancellation = null;
            _ = RefreshWineUpdateStatusAsync();
        }
    }

    private void CompleteOperationProgress(int progressVersion)
    {
        if (progressVersion == Volatile.Read(ref _operationProgressVersion))
        {
            _ = Interlocked.Increment(ref _operationProgressVersion);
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

    private void UpdateGameSessionTracking(bool isRunning)
    {
        if (!isRunning)
        {
            _gameSessionTimer?.Stop();
            _gameSessionTimer = null;
            _gameSessionStartedAt = null;
            GameSessionText = string.Empty;
            return;
        }

        _gameSessionStartedAt ??= DateTimeOffset.Now;
        _gameSessionTimer ??= new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _gameSessionTimer.Tick -= OnGameSessionTimerTick;
        _gameSessionTimer.Tick += OnGameSessionTimerTick;
        _gameSessionTimer.Start();
        RefreshGameSessionText();
    }

    private void OnGameSessionTimerTick(object? sender, EventArgs eventArgs)
    {
        RefreshGameSessionText();
    }

    private void RefreshGameSessionText()
    {
        if (_gameSessionStartedAt is not { } startedAt)
        {
            GameSessionText = string.Empty;
            return;
        }

        GameSessionText = $"Game running / {FormatDuration(DateTimeOffset.Now - startedAt)}";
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

    private void ApplyClientOperationResult(LauncherOperationResult result)
    {
        if (result.ClientState != ClientState.Unknown)
        {
            ClientHealthStatus = FormatClientHealthStatus(result.ClientState);
        }

        if (result.Summary is not { } summary)
        {
            return;
        }

        ClientHealthDetail =
            $"manifest {summary.ManifestVersion} / {summary.CompletedAt:dd.MM HH:mm} / {summary.ManifestSource}";
        LastClientOperationSummary =
            $"Checked {summary.CheckedFiles}, downloaded {summary.DownloadedFiles}, deleted {summary.DeletedFiles}";
        _lastClientManifestReport = BuildClientManifestReport(result, summary);
    }

    private string BuildClientManifestReport(
        LauncherOperationResult result,
        ClientOperationSummary summary)
    {
        var builder = new StringBuilder()
            .AppendLine("Client health")
            .AppendLine($"Status: {FormatClientHealthStatus(result.ClientState)}")
            .AppendLine($"Message: {result.Message}")
            .AppendLine($"Completed: {summary.CompletedAt:yyyy-MM-dd HH:mm:ss zzz}")
            .AppendLine($"Game directory: {_runtimeOptions.GameDirectory}")
            .AppendLine($"Realm: {SelectedRealm}")
            .AppendLine($"Logon: {LogonHostText}")
            .AppendLine()
            .AppendLine("Operation summary")
            .AppendLine($"Checked files: {summary.CheckedFiles}")
            .AppendLine($"Downloaded files: {summary.DownloadedFiles}")
            .AppendLine($"Deleted files: {summary.DeletedFiles}")
            .AppendLine($"Download bytes: {summary.DownloadBytes}")
            .AppendLine()
            .AppendLine("Manifest")
            .AppendLine($"Version: {summary.ManifestVersion}")
            .AppendLine($"Source: {summary.ManifestSource}")
            .AppendLine()
            .Append(summary.ManifestPreview);

        return builder.ToString();
    }

    private static string FormatClientHealthStatus(ClientState state) => state switch
    {
        ClientState.Ready => "Ready",
        ClientState.Incomplete => "Needs repair",
        ClientState.Missing => "Not found",
        _ => "Unknown"
    };

    private void ResetProgressIndicators()
    {
        Progress = 0;
        ProgressSummary = string.Empty;
        FileProgress = 0;
        FileProgressSummary = string.Empty;
        _smoothedBytesPerSecond = null;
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

    private async Task ShowClientDetailsAsync()
    {
        if (_ownerWindow is null)
        {
            return;
        }

        await _operationLogDialogService.ShowAsync(
            _ownerWindow,
            "Client details",
            _lastClientManifestReport,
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
        var speed = UpdateSmoothedSpeed(progress);
        if (speed is > 0)
        {
            parts.Add($"{FormatBytes(speed.Value)}/s");
        }
        var remaining = EstimateRemainingTime(progress, speed);
        if (remaining is { TotalSeconds: >= 1.5 })
        {
            parts.Add(string.Format(Text.RemainingTime, FormatDuration(remaining.Value)));
        }
        return string.Join(" · ", parts.Distinct());
    }

    private double? UpdateSmoothedSpeed(LauncherProgress progress)
    {
        if (progress.BytesPerSecond is not > 0)
        {
            return _smoothedBytesPerSecond;
        }

        _smoothedBytesPerSecond = _smoothedBytesPerSecond is > 0
            ? (_smoothedBytesPerSecond.Value * 0.75d) + (progress.BytesPerSecond.Value * 0.25d)
            : progress.BytesPerSecond.Value;
        return _smoothedBytesPerSecond;
    }

    private static TimeSpan? EstimateRemainingTime(
        LauncherProgress progress,
        double? bytesPerSecond)
    {
        if (progress.TotalBytes is > 0
            && progress.ProcessedBytes is { } processedBytes
            && bytesPerSecond is > 0)
        {
            var remainingBytes = Math.Max(0, progress.TotalBytes.Value - processedBytes);
            if (remainingBytes > 0)
            {
                return TimeSpan.FromSeconds(remainingBytes / bytesPerSecond.Value);
            }
        }

        return progress.RemainingTime is { TotalSeconds: >= 1.5 } remaining
            ? remaining
            : null;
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

public sealed record RepairOptions(
    bool CheckFiles,
    bool ClearCache,
    bool ClearErrors,
    bool ClearLogs,
    bool ClearScreenshots,
    bool UpdateLauncher);

public sealed record NetworkProbeResult(
    string Kind,
    string Name,
    string Host,
    int Port,
    IReadOnlyList<string> Addresses,
    string? DnsError,
    int DnsLatencyMs,
    int? TcpLatencyMs,
    string? TcpError)
{
    public string Endpoint => $"{Host}:{Port}";
    public bool IsDnsResolved => Addresses.Count > 0;
    public bool IsTcpOnline => TcpLatencyMs is not null;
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

public sealed record VpnModeOption(string Code, string Title)
{
    public override string ToString() => Title;
}

public sealed class WorldServerPingViewModel(
    string name,
    string host,
    int port) : ViewModelBase
{
    private const int SampleLimit = 18;
    private static readonly IBrush GreenBrush = new SolidColorBrush(Color.Parse("#3ECC6E"));
    private static readonly IBrush OrangeBrush = new SolidColorBrush(Color.Parse("#F2A93B"));
    private static readonly IBrush RedBrush = new SolidColorBrush(Color.Parse("#E05555"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#5E6A7A"));

    private string _latencyText = "…";
    private bool _isSelected;

    public string Name { get; } = name;
    public string Host { get; } = host;
    public int Port { get; } = port;
    public string Endpoint => $"{Host}:{Port}";
    public ObservableCollection<WorldPingSampleViewModel> Samples { get; } =
        CreateInitialSamples();

    public string LatencyText
    {
        get => _latencyText;
        private set => SetProperty(ref _latencyText, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public void UpdateLatency(int? latencyMs)
    {
        if (latencyMs is null)
        {
            LatencyText = "offline";
            AddSample(null);
            return;
        }

        LatencyText = $"{latencyMs.Value} ms";
        AddSample(latencyMs.Value);
    }

    private void AddSample(int? latencyMs)
    {
        Samples.Add(CreateSample(latencyMs));
        while (Samples.Count > SampleLimit)
        {
            Samples.RemoveAt(0);
        }
    }

    private static ObservableCollection<WorldPingSampleViewModel> CreateInitialSamples()
    {
        var samples = new ObservableCollection<WorldPingSampleViewModel>();
        for (var i = 0; i < SampleLimit; i++)
        {
            samples.Add(new WorldPingSampleViewModel(4, MutedBrush));
        }

        return samples;
    }

    private static WorldPingSampleViewModel CreateSample(int? latencyMs)
    {
        if (latencyMs is null)
        {
            return new WorldPingSampleViewModel(28, RedBrush);
        }

        var height = Math.Clamp(6 + (latencyMs.Value * 0.22), 6, 28);
        var brush = latencyMs.Value switch
        {
            < 50 => GreenBrush,
            <= 100 => OrangeBrush,
            _ => RedBrush
        };
        return new WorldPingSampleViewModel(height, brush);
    }
}

public sealed record WorldPingSampleViewModel(
    double Height,
    IBrush Brush);
