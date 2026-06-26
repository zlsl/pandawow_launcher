using Avalonia.Controls;
using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.ViewModels;
using PandaWOW.Launcher.Views;

namespace PandaWOW.Launcher.Services;

public sealed class CharactersWindowService(
    BridgeCharacterRepository repository,
    ItemIconService itemIconService,
    QuestDetailsService questDetailsService,
    GuildWindowService guildWindowService,
    BridgeSearchWindowService bridgeSearchWindowService,
    BridgeNotesRepository notesRepository,
    BridgeNotesExporter notesExporter,
    GeneralNotesWindowService generalNotesWindowService,
    ReforgeWindowService reforgeWindowService,
    string gameDirectory,
    string databasePath)
{
    private CharactersWindow? _window;

    public void Show(Window owner)
    {
        try
        {
            _ = new BridgeSavedVariablesScanner(databasePath).Scan(gameDirectory);
        }
        catch (Exception error)
        {
            Diagnostics.LauncherLog.Error(
                "Characters",
                "Could not refresh bridge data before opening characters.",
                error);
        }

        if (_window is not null)
        {
            if (_window.DataContext is CharactersWindowViewModel existingViewModel)
            {
                existingViewModel.Refresh();
            }
            _window.Activate();
            return;
        }

        try
        {
            var viewModel = new CharactersWindowViewModel(
                repository,
                itemIconService,
                questDetailsService,
                guildWindowService,
                bridgeSearchWindowService,
                notesRepository,
                notesExporter,
                generalNotesWindowService,
                reforgeWindowService);
            _window = new CharactersWindow { DataContext = viewModel };
            viewModel.BindOwner(_window);
            _window.Closed += (_, _) => _window = null;
            _window.Show(owner);
        }
        catch (Exception error)
        {
            Diagnostics.LauncherLog.Error(
                "Characters",
                "Could not open characters window.",
                error);
            _ = NotesDialogService.ShowWarningAsync(
                owner,
                "Не удалось открыть окно персонажей. Подробности записаны в журнал.");
        }
    }
}
