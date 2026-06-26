using Avalonia.Controls;
using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.ViewModels;
using PandaWOW.Launcher.Views;

namespace PandaWOW.Launcher.Services;

public sealed class GeneralNotesWindowService(
    BridgeNotesRepository notesRepository,
    BridgeNotesExporter notesExporter)
{
    private GeneralNotesWindow? _window;

    public void Show(Window owner, BridgeAccountSummary account)
    {
        if (_window is not null)
        {
            if (_window.DataContext is GeneralNotesWindowViewModel existing)
            {
                existing.SetAccount(account);
            }

            _window.Activate();
            return;
        }

        var viewModel = new GeneralNotesWindowViewModel(
            notesRepository,
            notesExporter,
            account);
        _window = new GeneralNotesWindow { DataContext = viewModel };
        viewModel.BindOwner(_window);
        _window.Closed += (_, _) => _window = null;
        _window.Show(owner);
    }
}
