using Avalonia.Controls;
using PandaWOW.Launcher.Models;
using PandaWOW.Launcher.ViewModels;
using PandaWOW.Launcher.Views;

namespace PandaWOW.Launcher.Services;

public sealed class WebAccountWindowService(
    WebAccountLoginService loginService,
    WebAccountRealmDialogService realmDialogService)
{
    private WebAccountWindow? _window;
    private WebAccountWindowViewModel? _viewModel;

    public void Show(Window owner, string accountId, WebAccountMainInfo info)
    {
        if (_window is not null)
        {
            _viewModel?.Update(info);
            _window.Activate();
            return;
        }

        _viewModel = new WebAccountWindowViewModel(
            info,
            async () =>
            {
                var realm = await realmDialogService.ShowAsync(owner);
                return realm is null
                    ? null
                    : await loginService.SwitchRealmAsync(accountId, realm);
            });
        _window = new WebAccountWindow { DataContext = _viewModel };
        _window.Closed += (_, _) =>
        {
            _window = null;
            _viewModel = null;
        };
        _window.Show(owner);
    }
}
