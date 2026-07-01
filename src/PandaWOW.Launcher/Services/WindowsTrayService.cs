using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using PandaWOW.Launcher.Diagnostics;

namespace PandaWOW.Launcher.Services;

public sealed class WindowsTrayService : IDisposable
{
    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly Window _window;
    private readonly TrayIcon _trayIcon;
    private bool _exitRequested;

    public WindowsTrayService(
        Application application,
        IClassicDesktopStyleApplicationLifetime desktop,
        Window window)
    {
        _desktop = desktop;
        _window = window;
        _desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var openItem = new NativeMenuItem
        {
            Header = "Открыть лаунчер"
        };
        openItem.Click += (_, _) => ShowWindow();

        var exitItem = new NativeMenuItem
        {
            Header = "Выйти"
        };
        exitItem.Click += (_, _) => ExitApplication();

        var menu = new NativeMenu();
        menu.Items.Add(openItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(exitItem);

        _trayIcon = new TrayIcon
        {
            Icon = new WindowIcon(
                AssetLoader.Open(
                    new Uri("avares://PandaWOW.Launcher/Assets/app.ico"))),
            ToolTipText = "PandaWOW Launcher",
            Menu = menu,
            IsVisible = true
        };
        _trayIcon.Clicked += (_, _) => ShowWindow();
        TrayIcon.SetIcons(application, [_trayIcon]);

        _window.Closing += OnWindowClosing;
        _desktop.Exit += OnDesktopExit;
        LauncherLog.Info("Tray", "Windows tray integration initialized.");
    }

    public void HideWindow()
    {
        if (_exitRequested)
        {
            return;
        }

        _window.Hide();
        LauncherLog.Info("Tray", "Launcher window hidden to tray.");
    }

    public void ShowWindow()
    {
        if (_exitRequested)
        {
            return;
        }

        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.Activate();
        LauncherLog.Info("Tray", "Launcher window restored from tray.");
    }

    public void Dispose()
    {
        _window.Closing -= OnWindowClosing;
        _desktop.Exit -= OnDesktopExit;
        _trayIcon.Dispose();
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs eventArgs)
    {
        if (_exitRequested)
        {
            return;
        }

        eventArgs.Cancel = true;
        HideWindow();
    }

    private void ExitApplication()
    {
        if (_exitRequested)
        {
            return;
        }

        _exitRequested = true;
        _trayIcon.IsVisible = false;
        LauncherLog.Info("Tray", "Full launcher shutdown requested from tray menu.");
        _desktop.Shutdown();
    }

    private void OnDesktopExit(object? sender, ControlledApplicationLifetimeExitEventArgs eventArgs)
    {
        _exitRequested = true;
        Dispose();
    }
}
