using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.Services;
using PandaWOW.Launcher.Views;

namespace PandaWOW.Launcher.ViewModels;

public sealed class GuildWindowViewModel : ViewModelBase
{
    private readonly string _realm;
    private readonly BridgeCharacterRepository _repository;
    private readonly ItemIconService _itemIconService;
    private Window? _owner;
    private BridgeGuildDetail? _guild;
    private bool _isLoading = true;
    private string _statusText = "Загрузка состава гильдии…";
    private bool _hasError;

    public GuildWindowViewModel(
        string realm,
        string guildName,
        BridgeCharacterRepository repository,
        ItemIconService itemIconService)
    {
        _realm = realm;
        GuildName = guildName;
        _repository = repository;
        _itemIconService = itemIconService;
        Ranks = [];
        Members = [];
        BankTabs = [];
        GuildEvents = [];
        BankEvents = [];
    }

    public string GuildName { get; }
    public BridgeGuildDetail? Guild
    {
        get => _guild;
        private set
        {
            if (!SetProperty(ref _guild, value)) return;
            OnPropertyChanged(nameof(MemberCountText));
            OnPropertyChanged(nameof(CapturedText));
            OnPropertyChanged(nameof(HasMotd));
            OnPropertyChanged(nameof(HasInfo));
            OnPropertyChanged(nameof(HasContent));
            OnPropertyChanged(nameof(BankMoneyText));
            OnPropertyChanged(nameof(HasBankMoney));
            OnPropertyChanged(nameof(BankCapturedText));
        }
    }
    public ObservableCollection<BridgeGuildRankRecord> Ranks { get; }
    public ObservableCollection<GuildMemberViewModel> Members { get; }
    public ObservableCollection<GuildBankTabViewModel> BankTabs { get; }
    public ObservableCollection<BridgeGuildEventRecord> GuildEvents { get; }
    public ObservableCollection<GuildBankEventViewModel> BankEvents { get; }
    public string MemberCountText =>
        $"{Guild?.TotalMembers ?? Members.Count} участников · {Guild?.OnlineMembers ?? Members.Count(x => x.Online)} в сети";
    public string BankMoneyText => Guild?.BankMoneyText ?? "Банк не сканировался";
    public bool HasBankMoney => Guild?.HasBankMoney == true || Guild?.BankCapturedAt is not null;
    public string BankCapturedText => Guild?.BankCapturedText ?? string.Empty;
    public bool HasGuildEvents => GuildEvents.Count > 0;
    public bool HasBankEvents => BankEvents.Count > 0;
    public string GuildEventsEmptyText =>
        "События появятся после входа в гильдию и /reload.";
    public string BankEventsEmptyText =>
        "Журнал банка появится после открытия банка гильдии и /reload.";
    public string CapturedText => Guild?.CapturedAt is > 0
        ? $"Обновлено {DateTimeOffset.FromUnixTimeSeconds(Guild.CapturedAt.Value).ToLocalTime():dd.MM.yyyy HH:mm}"
        : "Время обновления неизвестно";
    public bool HasMotd => !string.IsNullOrWhiteSpace(Guild?.Motd);
    public bool HasInfo => !string.IsNullOrWhiteSpace(Guild?.Info);
    public bool HasContent => Guild is not null && !IsLoading;
    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(HasContent));
            }
        }
    }
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }
    public bool HasError
    {
        get => _hasError;
        private set => SetProperty(ref _hasError, value);
    }

    public void BindOwner(Window owner) => _owner = owner;

    public async Task LoadAsync()
    {
        try
        {
            var guild = await Task.Run(
                () => _repository.GetGuild(_realm, GuildName));
            if (guild is null)
            {
                HasError = true;
                StatusText = "Снимок гильдии пока отсутствует. Зайдите персонажем в игру и выполните /reload.";
                return;
            }

            Guild = guild;
            foreach (var rank in guild.Ranks) Ranks.Add(rank);
            foreach (var entry in guild.Events) GuildEvents.Add(entry);

            var textureByItemId = guild.BankTabs
                .SelectMany(tab => tab.Items)
                .Where(item => item.ItemId is > 0 && !string.IsNullOrWhiteSpace(item.TextureName))
                .GroupBy(item => item.ItemId!.Value)
                .ToDictionary(group => group.Key, group => group.First().TextureName!);
            var missingItemIds = guild.BankEvents
                .Select(entry => entry.ItemId)
                .Where(itemId => itemId is > 0 && !textureByItemId.ContainsKey(itemId.Value))
                .Select(itemId => itemId!.Value)
                .Distinct()
                .ToArray();
            if (missingItemIds.Length > 0)
            {
                foreach (var (itemId, texture) in _repository.ResolveItemTextures(missingItemIds))
                {
                    textureByItemId.TryAdd(itemId, texture);
                }
            }

            foreach (var entry in guild.BankEvents)
            {
                string? textureName = null;
                if (entry.ItemId is int itemId)
                {
                    textureByItemId.TryGetValue(itemId, out textureName);
                }

                var viewModel = new GuildBankEventViewModel(entry, textureName);
                BankEvents.Add(viewModel);
            }

            foreach (var tab in guild.BankTabs)
            {
                var tabViewModel = new GuildBankTabViewModel(tab);
                BankTabs.Add(tabViewModel);
            }

            const int batchSize = 40;
            for (var index = 0; index < guild.Members.Count; index++)
            {
                var item = new GuildMemberViewModel(
                    guild.Members[index],
                    OpenProfession);
                Members.Add(item);
                _ = LoadProfessionIconsAsync(item);
                if ((index + 1) % batchSize == 0)
                {
                    StatusText = $"Подготовка списка: {index + 1} из {guild.Members.Count}";
                    await Task.Yield();
                }
            }

            _ = LoadGuildBankIconsAsync();
            _ = LoadBankEventIconsAsync();
        }
        catch (Exception)
        {
            HasError = true;
            StatusText = "Не удалось загрузить данные гильдии.";
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(MemberCountText));
            OnPropertyChanged(nameof(HasGuildEvents));
            OnPropertyChanged(nameof(HasBankEvents));
        }
    }

    private void OpenProfession(GuildProfessionViewModel profession)
    {
        if (_owner is null) return;
        new GuildProfessionWindow
        {
            DataContext = new GuildProfessionWindowViewModel(profession)
        }.Show(_owner);
    }

    private async Task LoadProfessionIconsAsync(GuildMemberViewModel member)
    {
        foreach (var profession in member.Professions)
        {
            var texture = profession.Record.Icon?
                .Replace('\\', '/')
                .Split('/')
                .LastOrDefault();
            profession.Icon = await _itemIconService.LoadAsync(texture);
        }
    }

    private async Task LoadGuildBankIconAsync(GuildBankItemViewModel item)
    {
        item.Icon = await _itemIconService.LoadAsync(item.Record.TextureName);
    }

    private async Task LoadGuildBankIconsAsync()
    {
        const int batchSize = 12;
        var items = BankTabs.SelectMany(tab => tab.Items).ToArray();
        for (var index = 0; index < items.Length; index += batchSize)
        {
            var batch = items
                .Skip(index)
                .Take(batchSize)
                .Select(LoadGuildBankIconAsync);
            await Task.WhenAll(batch);
            await Task.Yield();
        }
    }

    private async Task LoadBankEventIconsAsync()
    {
        const int batchSize = 12;
        var items = BankEvents
            .Where(entry => !string.IsNullOrWhiteSpace(entry.TextureName))
            .ToArray();
        for (var index = 0; index < items.Length; index += batchSize)
        {
            var batch = items
                .Skip(index)
                .Take(batchSize)
                .Select(LoadBankEventIconAsync);
            await Task.WhenAll(batch);
            await Task.Yield();
        }
    }

    private async Task LoadBankEventIconAsync(GuildBankEventViewModel entry)
    {
        entry.Icon = await _itemIconService.LoadAsync(entry.TextureName);
    }
}

public sealed class GuildMemberViewModel
{
    public GuildMemberViewModel(
        BridgeGuildMemberRecord record,
        Action<GuildProfessionViewModel> openProfession)
    {
        Record = record;
        var professions = new List<GuildProfessionViewModel>();
        foreach (var profession in record.Professions)
        {
            GuildProfessionViewModel? item = null;
            item = new GuildProfessionViewModel(
                profession,
                new RelayCommand(_ => openProfession(item!)));
            professions.Add(item);
        }
        Professions = professions;
    }

    public BridgeGuildMemberRecord Record { get; }
    public IReadOnlyList<GuildProfessionViewModel> Professions { get; } = [];
    public string Name => Record.DisplayName;
    public string Rank => Record.RankName ?? $"Ранг {(Record.RankIndex ?? 0) + 1}";
    public string CharacterText => $"Уровень {Record.Level ?? 0} · {Record.ClassName ?? "Класс неизвестен"}";
    public string ZoneText => Record.Zone ?? "Местоположение неизвестно";
    public string AchievementText => $"{Record.AchievementPoints ?? 0:N0} очков";
    public string LastOnlineText => Record.LastOnlineText;
    public string NoteText => string.IsNullOrWhiteSpace(Record.Note) ? "—" : Record.Note;
    public string OfficerNoteText => string.IsNullOrWhiteSpace(Record.OfficerNote) ? "—" : Record.OfficerNote;
    public bool Online => Record.Online;
    public bool IsOwnCharacter => Record.IsOwnCharacter;
    public bool HasProfessions => Professions.Count > 0;
    public string RowBackground => IsOwnCharacter
        ? "#332F6FD6"
        : Online ? "#171B2734" : "#10151D27";
}

public sealed class GuildProfessionViewModel(
    BridgeGuildProfessionRecord record,
    System.Windows.Input.ICommand openCommand) : ViewModelBase
{
    private Bitmap? _icon;
    public BridgeGuildProfessionRecord Record { get; } = record;
    public string Name => Record.DisplayName;
    public string SkillText => Record.SkillText;
    public string AbilityText => Record.NumAbilities is > 0
        ? $"{Record.NumAbilities} навыков/рецептов"
        : "Список рецептов клиентом не передан";
    public System.Windows.Input.ICommand OpenCommand { get; } = openCommand;
    public Bitmap? Icon
    {
        get => _icon;
        set
        {
            if (SetProperty(ref _icon, value)) OnPropertyChanged(nameof(HasIcon));
        }
    }
    public bool HasIcon => Icon is not null;
}

public sealed class GuildProfessionWindowViewModel(GuildProfessionViewModel profession)
{
    public GuildProfessionViewModel Profession { get; } = profession;
    public string Title => Profession.Name;
    public string SkillText => $"Навык: {Profession.SkillText}";
    public string AbilityText => Profession.AbilityText;
    public string Explanation =>
        "WoW 5.4.8 не предоставляет аддону полный список рецептов произвольного "
        + "согильдейца. Здесь показаны все сведения, которые клиент сохранил "
        + "для этой профессии.";
}

public sealed class GuildBankTabViewModel
{
    public GuildBankTabViewModel(BridgeGuildBankTabRecord record)
    {
        Record = record;
        Items = record.Items.Select(item => new GuildBankItemViewModel(item)).ToArray();
    }

    public BridgeGuildBankTabRecord Record { get; }
    public string Name => Record.DisplayName;
    public string Header => $"{Name} · {Record.ItemCount}";
    public IReadOnlyList<GuildBankItemViewModel> Items { get; }
}

public sealed class GuildBankItemViewModel(BridgeGuildBankItemRecord record) : ViewModelBase
{
    private Bitmap? _icon;
    public BridgeGuildBankItemRecord Record { get; } = record;
    public string Name => Record.DisplayName;
    public string QuantityText => Record.QuantityText;
    public string TooltipText => Record.TooltipText;
    public Bitmap? Icon
    {
        get => _icon;
        set => SetProperty(ref _icon, value);
    }
}

public sealed class GuildBankEventViewModel : ViewModelBase
{
    private Bitmap? _icon;

    public GuildBankEventViewModel(BridgeGuildBankEventRecord record, string? textureName)
    {
        Record = record;
        TextureName = textureName;
    }

    public BridgeGuildBankEventRecord Record { get; }
    public string? TextureName { get; }
    public bool ShowDepositArrow => Record.ShowDepositArrow;
    public bool ShowWithdrawArrow => Record.ShowWithdrawArrow;
    public bool IsItemEvent => Record.IsItemEvent;
    public bool HasQuantity => Record.HasQuantity;
    public string DescriptionText => Record.DescriptionText;
    public string QuantityText => Record.QuantityText;
    public string OccurredAtText => Record.OccurredAtText;
    public Bitmap? Icon
    {
        get => _icon;
        set
        {
            if (!SetProperty(ref _icon, value)) return;
            OnPropertyChanged(nameof(HasIcon));
        }
    }

    public bool HasIcon => Icon is not null;
}
