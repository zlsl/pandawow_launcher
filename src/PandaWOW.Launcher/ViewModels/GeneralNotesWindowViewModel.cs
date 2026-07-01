using Avalonia.Controls;
using PandaWOW.Launcher.Bridge;

namespace PandaWOW.Launcher.ViewModels;

public sealed class GeneralNotesWindowViewModel : ViewModelBase
{
    private BridgeAccountSummary _account;

    public GeneralNotesWindowViewModel(
        BridgeNotesRepository notesRepository,
        BridgeNotesExporter notesExporter,
        BridgeAccountSummary account)
    {
        _account = account;
        Editor = new NotesEditorViewModel(
            notesRepository,
            notesExporter,
            BridgeNotesScope.General,
            () => _account.Id,
            () => _account.Name);
        Editor.Refresh();
    }

    public NotesEditorViewModel Editor { get; }
    public string Title => $"Общие заметки · {_account.DisplayName}";

    public void BindOwner(Window owner) => Editor.BindOwner(owner);

    public void SetAccount(BridgeAccountSummary account)
    {
        _account = account;
        OnPropertyChanged(nameof(Title));
        Editor.Refresh();
    }
}
