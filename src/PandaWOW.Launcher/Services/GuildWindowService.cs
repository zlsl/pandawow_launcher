using Avalonia.Controls;
using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.ViewModels;
using PandaWOW.Launcher.Views;

namespace PandaWOW.Launcher.Services;

public sealed class GuildWindowService(
    BridgeCharacterRepository repository,
    ItemIconService itemIconService)
{
    private GuildWindow? _window;

    public void Show(Window owner, string realm, string guildName)
    {
        if (_window is not null)
        {
            _window.Close();
        }

        var viewModel = new GuildWindowViewModel(
            realm,
            guildName,
            repository,
            itemIconService);
        _window = new GuildWindow { DataContext = viewModel };
        viewModel.BindOwner(_window);
        _window.Closed += (_, _) => _window = null;
        _window.Show(owner);
        _ = viewModel.LoadAsync();
    }
}
