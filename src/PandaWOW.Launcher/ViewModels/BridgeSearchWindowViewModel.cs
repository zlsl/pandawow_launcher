using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.ViewModels;

public sealed class BridgeSearchWindowViewModel(
    string query,
    BridgeCharacterRepository repository,
    ItemIconService itemIconService,
    Action<long> openPlayerCharacter,
    Action<string, string> openGuild) : ViewModelBase
{
    private bool _isLoading = true;
    private string _statusText = "Поиск в локальной базе…";

    public string Query { get; } = query;
    public string Title => $"Поиск: {Query}";
    public ObservableCollection<SearchCharacterViewModel> Characters { get; } = [];
    public ObservableCollection<SearchItemViewModel> Items { get; } = [];
    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public async Task LoadAsync()
    {
        var result = await Task.Run(() => repository.Search(Query));
        foreach (var character in result.Characters)
        {
            Characters.Add(new SearchCharacterViewModel(
                character,
                new RelayCommand(_ =>
                {
                    if (character.IsPlayer) openPlayerCharacter(character.Id);
                    else if (character.Realm is not null && character.GuildName is not null)
                        openGuild(character.Realm, character.GuildName);
                })));
        }
        foreach (var item in result.Items)
        {
            var viewModel = new SearchItemViewModel(item);
            Items.Add(viewModel);
            viewModel.Icon = await itemIconService.LoadAsync(item.TextureName);
        }
        IsLoading = false;
        StatusText = result.Characters.Count == 0 && result.Items.Count == 0
            ? "Совпадений не найдено"
            : $"Персонажей: {result.Characters.Count} · предметов: {result.Items.Sum(item => item.Quantity)}";
    }
}

public sealed record SearchCharacterViewModel(
    BridgeSearchCharacter Record,
    System.Windows.Input.ICommand OpenCommand)
{
    public string Name => Record.Name;
    public string Details => Record.Details;
}

public sealed class SearchItemViewModel(BridgeSearchItem record) : ViewModelBase
{
    private Bitmap? _icon;
    public BridgeSearchItem Record { get; } = record;
    public string Name => Record.Name;
    public string Location => Record.LocationText;
    public string Position => Record.PositionText;
    public string QuantityText => $"×{Record.Quantity}";
    public Bitmap? Icon
    {
        get => _icon;
        set => SetProperty(ref _icon, value);
    }
}
