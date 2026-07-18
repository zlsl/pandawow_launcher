using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PandaWOW.Launcher.Services;
using PandaWOW.Launcher.ViewModels;

namespace PandaWOW.Launcher.Views;

public sealed partial class MainWindow : Window
{
    private static readonly TimeSpan LauncherUpdateHoldDuration =
        TimeSpan.FromMilliseconds(1200);

    private CancellationTokenSource? _launcherUpdateHoldCancellation;
    private bool _launcherUpdateLongPressTriggered;
    private CancellationTokenSource? _logonRefreshHoldCancellation;
    private bool _logonRefreshLongPressTriggered;

    public MainWindow()
    {
        InitializeComponent();
        UpdateLauncherButton.AddHandler(
            PointerPressedEvent,
            OnUpdateLauncherPointerPressed,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        UpdateLauncherButton.AddHandler(
            PointerReleasedEvent,
            OnUpdateLauncherPointerReleased,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        UpdateLauncherButton.AddHandler(
            PointerCaptureLostEvent,
            OnUpdateLauncherPointerCaptureLost,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        LogonRefreshButton.AddHandler(
            PointerPressedEvent,
            OnLogonRefreshPointerPressed,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        LogonRefreshButton.AddHandler(
            PointerReleasedEvent,
            OnLogonRefreshPointerReleased,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        LogonRefreshButton.AddHandler(
            PointerCaptureLostEvent,
            OnLogonRefreshPointerCaptureLost,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        Opened += OnOpened;
        Closed += OnClosed;
        Deactivated += OnDeactivated;
        PropertyChanged += OnWindowPropertyChanged;
    }

    private void OnClosed(object? sender, EventArgs eventArgs)
    {
        CancelLauncherUpdateHold();
        CancelLogonRefreshHold();
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.StopLogonHealthMonitor();
        }
    }

    private void OnDeactivated(object? sender, EventArgs eventArgs)
    {
        CloseTransientPopups();
    }

    private void OnWindowPropertyChanged(
        object? sender,
        AvaloniaPropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.Property == WindowStateProperty
            && WindowState == WindowState.Minimized)
        {
            CloseTransientPopups();
        }
    }

    private void CloseTransientPopups()
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        viewModel.IsWorldPingOpen = false;
        viewModel.IsAccountMenuOpen = false;
    }

    private void OnUpdateLauncherPointerPressed(
        object? sender,
        PointerPressedEventArgs eventArgs)
    {
        if (sender is not Button button
            || !button.IsEnabled
            || !eventArgs.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
        {
            return;
        }

        CancelLauncherUpdateHold();
        _launcherUpdateLongPressTriggered = false;
        _launcherUpdateHoldCancellation = new CancellationTokenSource();
        var cancellationToken = _launcherUpdateHoldCancellation.Token;
        _ = DetectLauncherUpdateLongPressAsync(button, cancellationToken);
    }

    private void OnUpdateLauncherPointerReleased(
        object? sender,
        PointerReleasedEventArgs eventArgs)
    {
        CancelLauncherUpdateHold();
    }

    private void OnUpdateLauncherPointerCaptureLost(
        object? sender,
        PointerCaptureLostEventArgs eventArgs)
    {
        CancelLauncherUpdateHold();
    }

    private void OnUpdateLauncherClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (_launcherUpdateLongPressTriggered)
        {
            _launcherUpdateLongPressTriggered = false;
            eventArgs.Handled = true;
            return;
        }

        if (viewModel.UpdateLauncherCommand.CanExecute(null))
        {
            viewModel.UpdateLauncherCommand.Execute(null);
        }
    }

    private async Task DetectLauncherUpdateLongPressAsync(
        Button button,
        CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(LauncherUpdateHoldDuration, cancellationToken);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (cancellationToken.IsCancellationRequested
                    || !button.IsEnabled
                    || DataContext is not MainWindowViewModel viewModel
                    || !viewModel.InstallLatestLauncherCommand.CanExecute(null))
                {
                    return;
                }

                _launcherUpdateLongPressTriggered = true;
                _ = ResetLauncherUpdateLongPressFlagAsync();
                viewModel.InstallLatestLauncherCommand.Execute(null);
            });
        }
        catch (OperationCanceledException)
        {
            // The pointer was released before the hold threshold.
        }
    }

    private void CancelLauncherUpdateHold()
    {
        _launcherUpdateHoldCancellation?.Cancel();
        _launcherUpdateHoldCancellation?.Dispose();
        _launcherUpdateHoldCancellation = null;
    }

    private async Task ResetLauncherUpdateLongPressFlagAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
        await Dispatcher.UIThread.InvokeAsync(() =>
            _launcherUpdateLongPressTriggered = false);
    }

    private void OnLogonRefreshPointerPressed(
        object? sender,
        PointerPressedEventArgs eventArgs)
    {
        if (sender is not Button button
            || !button.IsEnabled
            || !eventArgs.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
        {
            return;
        }

        CancelLogonRefreshHold();
        _logonRefreshLongPressTriggered = false;
        _logonRefreshHoldCancellation = new CancellationTokenSource();
        var cancellationToken = _logonRefreshHoldCancellation.Token;
        _ = DetectLogonRefreshLongPressAsync(button, cancellationToken);
    }

    private void OnLogonRefreshPointerReleased(
        object? sender,
        PointerReleasedEventArgs eventArgs)
    {
        CancelLogonRefreshHold();
    }

    private void OnLogonRefreshPointerCaptureLost(
        object? sender,
        PointerCaptureLostEventArgs eventArgs)
    {
        CancelLogonRefreshHold();
    }

    private void OnLogonRefreshClick(object? sender, RoutedEventArgs eventArgs)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (_logonRefreshLongPressTriggered)
        {
            _logonRefreshLongPressTriggered = false;
            eventArgs.Handled = true;
            return;
        }

        if (viewModel.RefreshLogonHealthCommand.CanExecute(null))
        {
            viewModel.RefreshLogonHealthCommand.Execute(null);
        }
    }

    private async Task DetectLogonRefreshLongPressAsync(
        Button button,
        CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(LauncherUpdateHoldDuration, cancellationToken);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (cancellationToken.IsCancellationRequested
                    || !button.IsEnabled
                    || DataContext is not MainWindowViewModel viewModel
                    || !viewModel.FullLogonHealthCommand.CanExecute(null))
                {
                    return;
                }

                _logonRefreshLongPressTriggered = true;
                _ = ResetLogonRefreshLongPressFlagAsync();
                viewModel.FullLogonHealthCommand.Execute(null);
            });
        }
        catch (OperationCanceledException)
        {
            // The pointer was released before the hold threshold.
        }
    }

    private void CancelLogonRefreshHold()
    {
        _logonRefreshHoldCancellation?.Cancel();
        _logonRefreshHoldCancellation?.Dispose();
        _logonRefreshHoldCancellation = null;
    }

    private async Task ResetLogonRefreshLongPressFlagAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(2));
        await Dispatcher.UIThread.InvokeAsync(() =>
            _logonRefreshLongPressTriggered = false);
    }

    private void OnOpened(object? sender, EventArgs eventArgs)
    {
        X11WindowHints.MarkAsUtilityWindow(this);
        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.BindOwnerWindow(this);
            _ = viewModel.InitializeAsync();
        }
    }

    private void OnNewsPointerWheelChanged(
        object? sender,
        PointerWheelEventArgs eventArgs)
    {
        if (sender is not ScrollViewer scrollViewer)
        {
            return;
        }

        var wheelDelta = Math.Abs(eventArgs.Delta.X) > Math.Abs(eventArgs.Delta.Y)
            ? eventArgs.Delta.X
            : eventArgs.Delta.Y;
        if (wheelDelta == 0)
        {
            return;
        }

        var maximumOffset = Math.Max(
            0,
            scrollViewer.Extent.Width - scrollViewer.Viewport.Width);
        var nextOffset = Math.Clamp(
            scrollViewer.Offset.X - (wheelDelta * 72),
            0,
            maximumOffset);
        if (Math.Abs(nextOffset - scrollViewer.Offset.X) < 0.1)
        {
            return;
        }

        scrollViewer.Offset = new Vector(nextOffset, scrollViewer.Offset.Y);
        eventArgs.Handled = true;
    }
}
