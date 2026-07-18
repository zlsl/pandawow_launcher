using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.Services;
using PandaWOW.Launcher.Updates;
using PandaWOW.Launcher.ViewModels;
using PandaWOW.Launcher.Views;

namespace PandaWOW.Launcher;

public sealed partial class App : Application
{
    private WindowsTrayService? _windowsTrayService;

    public override void Initialize()
    {
        Window.KeyDownEvent.AddClassHandler<Window>(
            OnWindowKeyDown,
            RoutingStrategies.Tunnel);
        AvaloniaXamlLoader.Load(this);
    }

    private static void OnWindowKeyDown(Window window, KeyEventArgs eventArgs)
    {
        if (eventArgs.Key != Key.W
            || eventArgs.KeyModifiers != KeyModifiers.Control)
        {
            return;
        }

        eventArgs.Handled = true;
        window.Close();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var platformService = new PlatformService();
            var apiOptions = new LauncherApiOptions();
            var configurationStore = Program.ConfigurationStore;
            var credentialProtector = Program.CredentialProtector;
            var runtimeOptions = new LauncherRuntimeOptions(configurationStore.Current);
            var hashService = new FileHashService();
            var apiClient = new LauncherApiClient(apiOptions);
            var newsFeedClient = new NewsFeedClient(apiOptions, apiClient);
            var configurationDirectory =
                Path.GetDirectoryName(configurationStore.FilePath)
                ?? AppContext.BaseDirectory;
            var bridgeDatabasePath =
                Path.Combine(configurationDirectory, "pandawow_bridge.sqlite3");
            var characterRepository = new BridgeCharacterRepository(bridgeDatabasePath);
            var calendarEventRepository = new BridgeCalendarEventRepository(bridgeDatabasePath);
            var notesRepository = new BridgeNotesRepository(bridgeDatabasePath);
            var notesExporter = new BridgeNotesExporter(notesRepository, runtimeOptions.GameDirectory);
            var itemIconService = new ItemIconService(
                apiOptions,
                Path.Combine(configurationDirectory, "cache", "item-icons"));
            var newsImageService = new NewsImageService(
                apiOptions,
                Path.Combine(configurationDirectory, "cache", "news-images"));
            var raidLogsClient = new RaidLogsClient(apiOptions);
            var raidLogsImageService = new RaidLogsImageService(
                raidLogsClient,
                Path.Combine(configurationDirectory, "cache", "raid-logs-images"));
            var raidLogsWindowService = new RaidLogsWindowService(
                raidLogsClient,
                raidLogsImageService);
            var questDetailsService = new QuestDetailsService(
                new WowheadQuestClient(apiOptions),
                platformService,
                newsImageService);
            var guildWindowService = new GuildWindowService(
                characterRepository,
                itemIconService);
            var reforgeWindowService = new ReforgeWindowService(
                itemIconService,
                configurationDirectory);
            var bridgeSearchWindowService = new BridgeSearchWindowService(
                characterRepository,
                itemIconService);
            var generalNotesWindowService = new GeneralNotesWindowService(
                notesRepository,
                notesExporter);
            var charactersWindowService = new CharactersWindowService(
                characterRepository,
                itemIconService,
                questDetailsService,
                guildWindowService,
                bridgeSearchWindowService,
                notesRepository,
                notesExporter,
                generalNotesWindowService,
                reforgeWindowService,
                runtimeOptions.GameDirectory,
                bridgeDatabasePath);
            var gameConfigurationService = new GameConfigurationService();
            var wineInstallService = new WineInstallService(apiOptions, configurationStore);
            var xrayInstallService = new XrayInstallService(apiOptions, configurationStore);
            var dxvkInstallService = new DxvkInstallService(apiOptions, configurationStore);
            var addonsInstallService = new AddonsInstallService(apiOptions, configurationStore);
            var launcherUpdateService = new LauncherUpdateService();
            var launcherUpdateDialogService = new LauncherUpdateDialogService();
            var operationLogDialogService = new OperationLogDialogService();
            var logonHealthService = new LogonHealthService();
            var gameProcessService = new GameProcessService();
            var gameVpnService = new GameVpnService(xrayInstallService);
            var downloader = new GameFileDownloader(
                apiOptions,
                hashService,
                configurationStore);
            var legacyLauncherEnsureService = new LegacyLauncherEnsureService(downloader);
            var launcherService = new LauncherClientService(
                apiClient,
                new GameUpdatePlanner(hashService),
                downloader,
                legacyLauncherEnsureService,
                gameConfigurationService,
                gameProcessService,
                gameVpnService,
                wineInstallService,
                dxvkInstallService,
                runtimeOptions,
                configurationStore,
                credentialProtector);
            var loginDialogService = new LoginDialogService();
            var webAccountLoginService = new WebAccountLoginService();
            var webAccountRealmDialogService = new WebAccountRealmDialogService();
            var webAccountWindowService = new WebAccountWindowService(
                webAccountLoginService,
                webAccountRealmDialogService);

            var mainWindow = new MainWindow
            {
                DataContext = new MainWindowViewModel(
                    platformService,
                    launcherService,
                    newsFeedClient,
                    newsImageService,
                    configurationStore,
                    runtimeOptions,
                    gameConfigurationService,
                    dxvkInstallService,
                    xrayInstallService,
                    addonsInstallService,
                    loginDialogService,
                    charactersWindowService,
                    raidLogsWindowService,
                    characterRepository,
                    calendarEventRepository,
                    credentialProtector,
                    gameProcessService,
                    webAccountLoginService,
                    webAccountWindowService,
                    webAccountRealmDialogService,
                    launcherUpdateService,
                    launcherUpdateDialogService,
                    operationLogDialogService,
                    logonHealthService)
            };
            desktop.MainWindow = mainWindow;
            Program.AcknowledgeUpdatedStartup();

            void ActivateMainWindow()
            {
                mainWindow.Show();
                if (mainWindow.WindowState == WindowState.Minimized)
                {
                    mainWindow.WindowState = WindowState.Normal;
                }
                mainWindow.Activate();
            }
            Program.SingleInstance?.SetActivationHandler(
                () => Dispatcher.UIThread.Post(ActivateMainWindow));
            if (mainWindow.DataContext is MainWindowViewModel activationViewModel)
            {
                activationViewModel.RestoreLauncher = ActivateMainWindow;
                activationViewModel.HideLauncherToTray = mainWindow.Hide;
                activationViewModel.ExitLauncher = () => desktop.Shutdown();
            }

            if (OperatingSystem.IsWindows())
            {
                _windowsTrayService = new WindowsTrayService(
                    this,
                    desktop,
                    mainWindow);
                if (mainWindow.DataContext is MainWindowViewModel viewModel)
                {
                    viewModel.HideLauncherToTray = _windowsTrayService.HideWindow;
                }
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
