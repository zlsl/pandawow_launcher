using Avalonia.Controls;
using PandaWOW.Launcher.Localization;
using PandaWOW.Launcher.ViewModels;
using PandaWOW.Launcher.Views;

namespace PandaWOW.Launcher.Services;

public sealed class LoginDialogService
{
    public async Task<LoginDialogResult?> ShowAsync(
        Window owner,
        LauncherText text,
        string? existingLogin,
        string? existingPassword)
    {
        var viewModel = new LoginDialogViewModel(text, existingLogin, existingPassword);
        var dialog = new LoginDialog
        {
            DataContext = viewModel
        };
        viewModel.Dialog = dialog;
        return await dialog.ShowDialog<LoginDialogResult?>(owner);
    }
}
