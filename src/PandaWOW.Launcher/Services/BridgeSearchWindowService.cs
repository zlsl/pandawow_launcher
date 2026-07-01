using Avalonia.Controls;
using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.ViewModels;
using PandaWOW.Launcher.Views;

namespace PandaWOW.Launcher.Services;

public sealed class BridgeSearchWindowService(
    BridgeCharacterRepository repository,
    ItemIconService itemIconService)
{
    public void Show(
        Window owner,
        string query,
        Action<long> openPlayerCharacter,
        Action<string, string> openGuild)
    {
        var viewModel = new BridgeSearchWindowViewModel(
            query,
            repository,
            itemIconService,
            openPlayerCharacter,
            openGuild);
        var window = new BridgeSearchWindow { DataContext = viewModel };
        window.Show(owner);
        _ = viewModel.LoadAsync();
    }
}
