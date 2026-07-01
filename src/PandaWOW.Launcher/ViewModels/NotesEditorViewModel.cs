using System.Collections.ObjectModel;
using Avalonia.Controls;
using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.ViewModels;

public sealed class NotesEditorViewModel : ViewModelBase
{
    private readonly BridgeNotesRepository _repository;
    private readonly BridgeNotesExporter _exporter;
    private readonly BridgeNotesScope _scope;
    private readonly Func<long?> _accountIdProvider;
    private readonly Func<string?> _accountKeyProvider;
    private readonly Func<(string Realm, string Name)?> _characterProvider;
    private Window? _owner;
    private NoteItemViewModel? _selectedNote;
    private string _editTitle = string.Empty;
    private string _editBody = string.Empty;
    private string _statusText = string.Empty;
    private bool _isGameRunning;

    public NotesEditorViewModel(
        BridgeNotesRepository repository,
        BridgeNotesExporter exporter,
        BridgeNotesScope scope,
        Func<long?> accountIdProvider,
        Func<string?> accountKeyProvider,
        Func<(string Realm, string Name)?>? characterProvider = null)
    {
        _repository = repository;
        _exporter = exporter;
        _scope = scope;
        _accountIdProvider = accountIdProvider;
        _accountKeyProvider = accountKeyProvider;
        _characterProvider = characterProvider ?? (() => null);
        Notes = [];
        NewNoteCommand = new RelayCommand(_ => CreateNote(), _ => CanEdit);
        DeleteNoteCommand = new RelayCommand(_ => DeleteSelectedNote(), _ => SelectedNote is not null && CanEdit);
        SaveCommand = new RelayCommand(_ => SaveToFile(), _ => CanEdit && HasUnsavedChanges);
        RefreshGameState();
    }

    public ObservableCollection<NoteItemViewModel> Notes { get; }
    public RelayCommand NewNoteCommand { get; }
    public RelayCommand DeleteNoteCommand { get; }
    public RelayCommand SaveCommand { get; }

    public NoteItemViewModel? SelectedNote
    {
        get => _selectedNote;
        set
        {
            if (!SetProperty(ref _selectedNote, value)) return;
            ApplySelectedNoteToEditor();
            DeleteNoteCommand.NotifyCanExecuteChanged();
        }
    }

    public string EditTitle
    {
        get => _editTitle;
        set
        {
            if (!SetProperty(ref _editTitle, value)) return;
            PersistEditorChanges();
        }
    }

    public string EditBody
    {
        get => _editBody;
        set
        {
            if (!SetProperty(ref _editBody, value)) return;
            PersistEditorChanges();
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public bool IsGameRunning
    {
        get => _isGameRunning;
        private set => SetProperty(ref _isGameRunning, value);
    }

    public bool IsNotGameRunning => !IsGameRunning;

    public bool HasUnsavedChanges
    {
        get
        {
            var accountId = _accountIdProvider();
            return accountId is not null && _repository.IsDirty(accountId.Value);
        }
    }

    public bool CanEdit => _accountIdProvider() is not null
                           && (_scope == BridgeNotesScope.General || _characterProvider() is not null);

    public bool HasNotes => Notes.Count > 0;
    public bool HasSelectedNote => SelectedNote is not null;

    public void BindOwner(Window owner) => _owner = owner;

    public void Refresh()
    {
        try
        {
            RefreshCore();
        }
        catch (Exception error)
        {
            LauncherLog.Error("Notes", "Could not refresh notes editor.", error);
            StatusText = $"Не удалось загрузить заметки: {error.Message}";
            NotifyCommands();
        }
    }

    private void RefreshCore()
    {
        RefreshGameState();
        Notes.Clear();
        SelectedNote = null;
        EditTitle = string.Empty;
        EditBody = string.Empty;

        var accountId = _accountIdProvider();
        if (accountId is null)
        {
            StatusText = "Выберите аккаунт.";
            NotifyCommands();
            OnPropertyChanged(nameof(HasUnsavedChanges));
            OnPropertyChanged(nameof(HasNotes));
            return;
        }

        string? realm = null;
        string? name = null;
        if (_scope == BridgeNotesScope.Character)
        {
            var character = _characterProvider();
            if (character is null)
            {
                StatusText = "Выберите персонажа.";
                NotifyCommands();
                OnPropertyChanged(nameof(HasUnsavedChanges));
                OnPropertyChanged(nameof(HasNotes));
                return;
            }

            realm = character.Value.Realm;
            name = character.Value.Name;
        }

        foreach (var note in _repository.GetNotes(accountId.Value, _scope, realm, name))
        {
            Notes.Add(new NoteItemViewModel(note));
        }

        if (Notes.Count > 0)
        {
            SelectedNote = Notes[0];
        }

        UpdateStatusText(accountId.Value);
        NotifyCommands();
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(HasNotes));
    }

    private void CreateNote()
    {
        var accountId = _accountIdProvider();
        if (accountId is null) return;

        string? realm = null;
        string? name = null;
        if (_scope == BridgeNotesScope.Character)
        {
            var character = _characterProvider();
            if (character is null) return;
            realm = character.Value.Realm;
            name = character.Value.Name;
        }

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var record = new BridgeNoteRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = "Новая заметка",
            Body = string.Empty,
            UpdatedAt = timestamp,
            Deleted = false
        };
        _repository.UpsertNote(accountId.Value, _scope, record, realm, name);
        var item = new NoteItemViewModel(new BridgeNoteListItem(
            record.Id,
            record.Title,
            record.Body,
            record.UpdatedAt,
            record.Deleted));
        Notes.Insert(0, item);
        SelectedNote = item;
        EditTitle = record.Title;
        EditBody = record.Body;
        UpdateStatusText(accountId.Value);
        NotifyCommands();
        OnPropertyChanged(nameof(HasNotes));
        OnPropertyChanged(nameof(HasUnsavedChanges));
    }

    private void DeleteSelectedNote()
    {
        if (SelectedNote is null) return;
        var accountId = _accountIdProvider();
        if (accountId is null) return;

        string? realm = null;
        string? name = null;
        if (_scope == BridgeNotesScope.Character)
        {
            var character = _characterProvider();
            if (character is null) return;
            realm = character.Value.Realm;
            name = character.Value.Name;
        }

        _repository.DeleteNote(accountId.Value, _scope, SelectedNote.Id, realm, name);
        var index = Notes.IndexOf(SelectedNote);
        Notes.Remove(SelectedNote);
        SelectedNote = Notes.Count == 0
            ? null
            : Notes[Math.Min(index, Notes.Count - 1)];
        UpdateStatusText(accountId.Value);
        NotifyCommands();
        OnPropertyChanged(nameof(HasNotes));
        OnPropertyChanged(nameof(HasUnsavedChanges));
    }

    private void PersistEditorChanges()
    {
        if (SelectedNote is null) return;
        var accountId = _accountIdProvider();
        if (accountId is null) return;

        string? realm = null;
        string? name = null;
        if (_scope == BridgeNotesScope.Character)
        {
            var character = _characterProvider();
            if (character is null) return;
            realm = character.Value.Realm;
            name = character.Value.Name;
        }

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var record = new BridgeNoteRecord
        {
            Id = SelectedNote.Id,
            Title = EditTitle,
            Body = EditBody,
            UpdatedAt = timestamp,
            Deleted = false
        };
        _repository.UpsertNote(accountId.Value, _scope, record, realm, name);
        SelectedNote.Update(record);
        UpdateStatusText(accountId.Value);
        NotifyCommands();
        OnPropertyChanged(nameof(HasUnsavedChanges));
    }

    private void SaveToFile()
    {
        RefreshGameState();
        var accountKey = _accountKeyProvider();
        if (string.IsNullOrWhiteSpace(accountKey))
        {
            StatusText = "Аккаунт не выбран.";
            return;
        }

        var result = _exporter.TrySave(accountKey);
        if (result.Blocked || !result.Success)
        {
            StatusText = result.Message ?? "Не удалось сохранить заметки.";
            if (_owner is not null && result.Blocked)
            {
                _ = NotesDialogService.ShowWarningAsync(_owner, result.Message ?? GameProcessGuard.SaveBlockedMessage);
            }

            NotifyCommands();
            OnPropertyChanged(nameof(HasUnsavedChanges));
            return;
        }

        var accountId = _accountIdProvider();
        if (accountId is not null)
        {
            UpdateStatusText(accountId.Value);
        }

        NotifyCommands();
        OnPropertyChanged(nameof(HasUnsavedChanges));
    }

    private void ApplySelectedNoteToEditor()
    {
        if (SelectedNote is null)
        {
            EditTitle = string.Empty;
            EditBody = string.Empty;
            return;
        }

        _editTitle = SelectedNote.Title;
        _editBody = SelectedNote.Body;
        OnPropertyChanged(nameof(EditTitle));
        OnPropertyChanged(nameof(EditBody));
    }

    private void UpdateStatusText(long accountId)
    {
        if (_repository.IsDirty(accountId))
        {
            StatusText = IsGameRunning
                ? "Есть несохранённые изменения. " + GameProcessGuard.SaveBlockedMessage
                : "Есть несохранённые изменения. Нажмите «Сохранить», чтобы записать в файл аддона.";
            return;
        }

        var syncedAt = _repository.GetLastSyncedUtc(accountId);
        StatusText = syncedAt is null
            ? "Заметки синхронизированы с локальной базой."
            : $"Последнее сохранение в файл: {syncedAt.Value.ToLocalTime():g}";
    }

    private void RefreshGameState()
    {
        IsGameRunning = GameProcessGuard.IsGameRunning();
        OnPropertyChanged(nameof(IsNotGameRunning));
    }

    private void NotifyCommands()
    {
        NewNoteCommand.NotifyCanExecuteChanged();
        DeleteNoteCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(HasSelectedNote));
    }
}

public sealed class NoteItemViewModel(BridgeNoteListItem record) : ViewModelBase
{
    private string _title = record.Title;
    private string _body = record.Body;
    private long _updatedAt = record.UpdatedAt;

    public string Id { get; } = record.Id;
    public string Title => _title;
    public string Body => _body;
    public string Preview => string.IsNullOrWhiteSpace(_body)
        ? "Пустая заметка"
        : _body.ReplaceLineEndings(" ").Trim();
    public string UpdatedText =>
        DateTimeOffset.FromUnixTimeSeconds(_updatedAt).ToLocalTime().ToString("g");

    public void Update(BridgeNoteRecord record)
    {
        _title = record.Title;
        _body = record.Body;
        _updatedAt = record.UpdatedAt;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Body));
        OnPropertyChanged(nameof(Preview));
        OnPropertyChanged(nameof(UpdatedText));
    }
}
