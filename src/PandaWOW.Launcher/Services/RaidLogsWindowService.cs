using Avalonia.Controls;
using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.ViewModels;
using PandaWOW.Launcher.Views;

namespace PandaWOW.Launcher.Services;

public sealed class RaidLogsWindowService(
    RaidLogsClient client,
    RaidLogsImageService images)
{
    private RaidLogsWindow? _window;

    public void Show(Window owner)
    {
        if (_window is not null)
        {
            _window.Activate();
            return;
        }

        try
        {
            var viewModel = new RaidLogsWindowViewModel(client, images);
            _window = new RaidLogsWindow { DataContext = viewModel };
            _window.Closed += (_, _) => _window = null;
            _window.Show(owner);
            _ = viewModel.InitializeAsync();
        }
        catch (Exception error)
        {
            Diagnostics.LauncherLog.Error(
                "RaidLogs", "Could not open Raid Logs window.", error);
            _ = NotesDialogService.ShowWarningAsync(
                owner,
                "Не удалось открыть окно логов. Подробности записаны в журнал.");
        }
    }
}
