using Avalonia.Controls;
using PandaWOW.Launcher.Localization;
using PandaWOW.Launcher.ViewModels;
using PandaWOW.Launcher.Views;

namespace PandaWOW.Launcher.Services;

public sealed class LauncherUpdateDialogService
{
    public async Task<LauncherUpdateDialogResult?> ShowAsync(
        Window owner,
        LauncherText text,
        string version,
        string description)
    {
        var viewModel = new LauncherUpdateDialogViewModel(
            text,
            version,
            description);
        var dialog = new LauncherUpdateDialog
        {
            DataContext = viewModel
        };
        viewModel.Dialog = dialog;
        return await dialog.ShowDialog<LauncherUpdateDialogResult?>(owner);
    }
}
