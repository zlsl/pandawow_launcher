using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Media.Imaging;
using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.ViewModels;

public sealed class CharactersWindowViewModel : ViewModelBase
{
    private const int ChatPageSize = 50;
    private readonly BridgeCharacterRepository _repository;
    private readonly ItemIconService _itemIconService;
    private Dictionary<int, string> _itemTextureFallback = new();
    private readonly QuestDetailsService _questDetailsService;
    private readonly GuildWindowService _guildWindowService;
    private readonly BridgeSearchWindowService _searchWindowService;
    private readonly GeneralNotesWindowService _generalNotesWindowService;
    private readonly ReforgeWindowService _reforgeWindowService;
    private Window? _owner;
    private BridgeAccountSummary? _selectedAccount;
    private CharacterListItemViewModel? _selectedCharacter;
    private BridgeCharacterDetail? _character;
    private string _searchText = string.Empty;
    private CancellationTokenSource? _suggestionCancellation;
    private int _worldMessagesOffset;
    private int _whisperMessagesOffset;
    private int _sessionMessagesOffset;
    private bool _hasMoreWorldMessages;
    private bool _hasMoreWhisperMessages;
    private bool _hasMoreSessionMessages;
    private string _chatSearchText = string.Empty;
    private string _chatSearchSender = string.Empty;
    private string _chatSearchFrom = string.Empty;
    private string _chatSearchTo = string.Empty;
    private bool _includeWorldChat = true;
    private bool _includeWhisperChat = true;
    private bool _includeGuildChat = true;
    private bool _includeRaidChat = true;
    private string _chatSearchStatus = "Введите текст, ник или дату и нажмите Search.";

    public CharactersWindowViewModel(
        BridgeCharacterRepository repository,
        ItemIconService itemIconService,
        QuestDetailsService questDetailsService,
        GuildWindowService guildWindowService,
        BridgeSearchWindowService searchWindowService,
        BridgeNotesRepository notesRepository,
        BridgeNotesExporter notesExporter,
        GeneralNotesWindowService generalNotesWindowService,
        ReforgeWindowService reforgeWindowService)
    {
        _repository = repository;
        _itemIconService = itemIconService;
        _questDetailsService = questDetailsService;
        _guildWindowService = guildWindowService;
        _searchWindowService = searchWindowService;
        _generalNotesWindowService = generalNotesWindowService;
        _reforgeWindowService = reforgeWindowService;
        CharacterNotes = new NotesEditorViewModel(
            notesRepository,
            notesExporter,
            BridgeNotesScope.Character,
            () => SelectedAccount?.Id,
            () => SelectedAccount?.Name,
            () => SelectedCharacter is null
                ? null
                : (SelectedCharacter.Record.Realm, SelectedCharacter.Record.Name));
        Accounts = [];
        Characters = [];
        Equipment = [];
        Inventory = [];
        Bank = [];
        QuestGroups = [];
        StatGroups = [];
        Currencies = [];
        Reputations = [];
        WorldMessages = [];
        WhisperConversations = [];
        SelectedWhisperMessages = [];
        ChatSessions = [];
        SelectedSessionMessages = [];
        ChatSearchResults = [];
        WorldAuthors = [];
        CharacterTimeline = [];
        SearchSuggestions = [];
        SearchSuggestions.CollectionChanged += (_, _) =>
            OnPropertyChanged(nameof(HasSearchSuggestions));
        OpenGuildCommand = new RelayCommand(
            _ => OpenGuild(),
            _ => HasGuild);
        OpenGeneralNotesCommand = new RelayCommand(
            _ => OpenGeneralNotes(),
            _ => SelectedAccount is not null);
        OpenReforgeCommand = new RelayCommand(
            _ => OpenReforge(),
            _ => Character is not null && Character.Equipment.Count > 0);
        SearchCommand = new RelayCommand(_ => ExecuteSearch(), _ => !string.IsNullOrWhiteSpace(SearchText));
        ChatSearchCommand = new RelayCommand(_ => SearchChatMessages(), _ => Character is not null);
        LeftEquipmentSlots = CreateSlots(PlacementMode.Right, 1, 2, 3, 15, 5, 4, 19, 9);
        RightEquipmentSlots = CreateSlots(PlacementMode.Left, 10, 6, 7, 8, 11, 12, 13, 14);
        WeaponSlots = CreateSlots(PlacementMode.Top, 16, 17, 18);
        Refresh();
    }

    public ObservableCollection<BridgeAccountSummary> Accounts { get; }
    public ObservableCollection<CharacterListItemViewModel> Characters { get; }
    public ObservableCollection<BridgeItemViewModel> Equipment { get; }
    public ObservableCollection<BridgeItemViewModel> Inventory { get; }
    public ObservableCollection<BridgeItemViewModel> Bank { get; }
    public ObservableCollection<QuestGroupViewModel> QuestGroups { get; }
    public ObservableCollection<SearchSuggestionViewModel> SearchSuggestions { get; }
    public IReadOnlyList<EquipmentSlotViewModel> LeftEquipmentSlots { get; }
    public IReadOnlyList<EquipmentSlotViewModel> RightEquipmentSlots { get; }
    public IReadOnlyList<EquipmentSlotViewModel> WeaponSlots { get; }
    public RelayCommand OpenGuildCommand { get; }
    public RelayCommand OpenGeneralNotesCommand { get; }
    public RelayCommand OpenReforgeCommand { get; }
    public RelayCommand SearchCommand { get; }
    public NotesEditorViewModel CharacterNotes { get; }
    public bool HasSearchSuggestions => SearchSuggestions.Count > 0;
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value)) return;
            SearchCommand.NotifyCanExecuteChanged();
            _ = RefreshSuggestionsAsync(value);
        }
    }

    public void Refresh()
    {
        var selectedAccountName = SelectedAccount?.Name;
        var selectedCharacterName = SelectedCharacter?.Name;
        SelectedAccount = null;
        Accounts.Clear();
        foreach (var account in _repository.GetAccounts()) Accounts.Add(account);
        SelectedAccount = Accounts.FirstOrDefault(account =>
                              account.Name.Equals(
                                  selectedAccountName,
                                  StringComparison.OrdinalIgnoreCase))
                          ?? Accounts.FirstOrDefault();
        if (selectedCharacterName is not null)
        {
            SelectedCharacter = Characters.FirstOrDefault(character =>
                                    character.Name.Equals(
                                        selectedCharacterName,
                                        StringComparison.OrdinalIgnoreCase))
                                ?? Characters.FirstOrDefault();
        }
        CharacterNotes.Refresh();
    }

    public BridgeAccountSummary? SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            if (!SetProperty(ref _selectedAccount, value))
            {
                if (value is not null && Characters.Count == 0)
                {
                    LoadCharacters(value);
                }
                return;
            }
            if (value is null)
            {
                Characters.Clear();
                SelectedCharacter = null;
                OpenGeneralNotesCommand.NotifyCanExecuteChanged();
                CharacterNotes.Refresh();
                return;
            }
            LoadCharacters(value);
            OpenGeneralNotesCommand.NotifyCanExecuteChanged();
            CharacterNotes.Refresh();
        }
    }

    private void LoadCharacters(BridgeAccountSummary value)
    {
            Characters.Clear();
            foreach (var character in _repository.GetCharacters(value.Id))
            {
                var item = new CharacterListItemViewModel(character);
                Characters.Add(item);
                _ = LoadClassIconAsync(item);
            }
            SelectedCharacter = Characters.FirstOrDefault();
    }

    public CharacterListItemViewModel? SelectedCharacter
    {
        get => _selectedCharacter;
        set
        {
            if (!SetProperty(ref _selectedCharacter, value)) return;
            Character = value is null ? null : _repository.GetCharacter(value.Record.Id);
            PopulateItems();
            PopulateQuests();
            PopulateExtensions();
            CharacterNotes.Refresh();
            PopulateTimeline();
        }
    }

    public ObservableCollection<StatGroupViewModel> StatGroups { get; }
    public ObservableCollection<CurrencyViewModel> Currencies { get; }
    public ObservableCollection<BridgeReputationRecord> Reputations { get; }
    public ObservableCollection<BridgeChatMessageRecord> WorldMessages { get; }
    public ObservableCollection<BridgeWhisperConversationRecord> WhisperConversations { get; }
    public ObservableCollection<BridgeChatSessionRecord> ChatSessions { get; }
    public ObservableCollection<BridgeChatMessageRecord> SelectedSessionMessages { get; }
    public ObservableCollection<BridgeChatSearchResultRecord> ChatSearchResults { get; }
    public ObservableCollection<BridgeWorldAuthorRecord> WorldAuthors { get; }
    public ObservableCollection<CharacterTimelineItemViewModel> CharacterTimeline { get; }
    public RelayCommand ChatSearchCommand { get; }

    public string ChatSearchText
    {
        get => _chatSearchText;
        set => SetProperty(ref _chatSearchText, value);
    }

    public string ChatSearchSender
    {
        get => _chatSearchSender;
        set => SetProperty(ref _chatSearchSender, value);
    }

    public string ChatSearchFrom
    {
        get => _chatSearchFrom;
        set => SetProperty(ref _chatSearchFrom, value);
    }

    public string ChatSearchTo
    {
        get => _chatSearchTo;
        set => SetProperty(ref _chatSearchTo, value);
    }

    public bool IncludeWorldChat
    {
        get => _includeWorldChat;
        set => SetProperty(ref _includeWorldChat, value);
    }

    public bool IncludeWhisperChat
    {
        get => _includeWhisperChat;
        set => SetProperty(ref _includeWhisperChat, value);
    }

    public bool IncludeGuildChat
    {
        get => _includeGuildChat;
        set => SetProperty(ref _includeGuildChat, value);
    }

    public bool IncludeRaidChat
    {
        get => _includeRaidChat;
        set => SetProperty(ref _includeRaidChat, value);
    }

    public string ChatSearchStatus
    {
        get => _chatSearchStatus;
        private set => SetProperty(ref _chatSearchStatus, value);
    }

    public bool HasChatSearchResults => ChatSearchResults.Count > 0;
    public bool HasWorldAuthors => WorldAuthors.Count > 0;
    public bool HasTimeline => CharacterTimeline.Count > 0;

    private BridgeWhisperConversationRecord? _selectedWhisperConversation;
    public BridgeWhisperConversationRecord? SelectedWhisperConversation
    {
        get => _selectedWhisperConversation;
        set
        {
            if (!SetProperty(ref _selectedWhisperConversation, value)) return;
            SelectedWhisperMessages.Clear();
            _whisperMessagesOffset = 0;
            _hasMoreWhisperMessages = true;
            LoadOlderWhisperMessages();
            OnPropertyChanged(nameof(SelectedWhisperMessages));
            OnPropertyChanged(nameof(HasSelectedWhisperMessages));
        }
    }

    private BridgeChatSessionRecord? _selectedChatSession;
    public BridgeChatSessionRecord? SelectedChatSession
    {
        get => _selectedChatSession;
        set
        {
            if (!SetProperty(ref _selectedChatSession, value)) return;
            SelectedSessionMessages.Clear();
            _sessionMessagesOffset = 0;
            _hasMoreSessionMessages = true;
            LoadOlderSessionMessages();
            OnPropertyChanged(nameof(SelectedSessionMessages));
            OnPropertyChanged(nameof(HasSelectedSessionMessages));
        }
    }

    public ObservableCollection<BridgeChatMessageRecord> SelectedWhisperMessages { get; } = [];
    public bool HasWorldMessages => WorldMessages.Count > 0;
    public bool HasWhisperConversations => WhisperConversations.Count > 0;
    public bool HasSelectedWhisperMessages => SelectedWhisperMessages.Count > 0;
    public bool HasChatSessions => ChatSessions.Count > 0;
    public bool HasSelectedSessionMessages => SelectedSessionMessages.Count > 0;

    public bool LoadOlderWorldMessages() =>
        LoadOlderMessages(
            WorldMessages,
            ref _worldMessagesOffset,
            ref _hasMoreWorldMessages,
            () => Character is null
                ? []
                : _repository.GetCommonChatMessages(
                    Character.Id,
                    _worldMessagesOffset,
                    ChatPageSize),
            nameof(WorldMessages),
            nameof(HasWorldMessages));

    public bool LoadOlderWhisperMessages() =>
        LoadOlderMessages(
            SelectedWhisperMessages,
            ref _whisperMessagesOffset,
            ref _hasMoreWhisperMessages,
            () => Character is null || SelectedWhisperConversation is null
                ? []
                : _repository.GetWhisperMessages(
                    Character.Id,
                    SelectedWhisperConversation.Participant,
                    _whisperMessagesOffset,
                    ChatPageSize),
            nameof(SelectedWhisperMessages),
            nameof(HasSelectedWhisperMessages));

    public bool LoadOlderSessionMessages() =>
        LoadOlderMessages(
            SelectedSessionMessages,
            ref _sessionMessagesOffset,
            ref _hasMoreSessionMessages,
            () => Character is null || SelectedChatSession is null
                ? []
                : _repository.GetChatSessionMessages(
                    Character.Id,
                    SelectedChatSession,
                    _sessionMessagesOffset,
                    ChatPageSize),
            nameof(SelectedSessionMessages),
            nameof(HasSelectedSessionMessages));

    private bool LoadOlderMessages(
        ObservableCollection<BridgeChatMessageRecord> target,
        ref int offset,
        ref bool hasMore,
        Func<IReadOnlyList<BridgeChatMessageRecord>> load,
        string collectionPropertyName,
        string hasMessagesPropertyName)
    {
        if (!hasMore) return false;
        var page = load();
        if (page.Count == 0)
        {
            hasMore = false;
            return false;
        }

        for (var index = page.Count - 1; index >= 0; index--)
        {
            target.Insert(0, page[index]);
        }
        offset += page.Count;
        hasMore = page.Count >= ChatPageSize;
        OnPropertyChanged(collectionPropertyName);
        OnPropertyChanged(hasMessagesPropertyName);
        OnPropertyChanged(nameof(ChatSummaryText));
        return true;
    }

    private void SearchChatMessages()
    {
        ChatSearchResults.Clear();
        if (Character is null)
        {
            ChatSearchStatus = "Выберите персонажа для поиска.";
            OnPropertyChanged(nameof(HasChatSearchResults));
            return;
        }

        var from = ParseFilterDate(ChatSearchFrom, isEndOfDay: false);
        var to = ParseFilterDate(ChatSearchTo, isEndOfDay: true);
        if (!string.IsNullOrWhiteSpace(ChatSearchFrom) && from is null)
        {
            ChatSearchStatus = "Дата от: используйте формат dd.MM.yyyy.";
            OnPropertyChanged(nameof(HasChatSearchResults));
            return;
        }
        if (!string.IsNullOrWhiteSpace(ChatSearchTo) && to is null)
        {
            ChatSearchStatus = "Дата до: используйте формат dd.MM.yyyy.";
            OnPropertyChanged(nameof(HasChatSearchResults));
            return;
        }

        foreach (var result in _repository.SearchChatMessages(
                     Character.Id,
                     ChatSearchText,
                     ChatSearchSender,
                     from,
                     to,
                     IncludeWorldChat,
                     IncludeWhisperChat,
                     IncludeGuildChat,
                     IncludeRaidChat,
                     200))
        {
            ChatSearchResults.Add(result);
        }

        ChatSearchStatus = ChatSearchResults.Count == 0
            ? "Ничего не найдено."
            : $"Найдено {ChatSearchResults.Count:N0} сообщений.";
        OnPropertyChanged(nameof(HasChatSearchResults));
    }

    private static long? ParseFilterDate(string text, bool isEndOfDay)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!DateTime.TryParse(text.Trim(), out var date)) return null;
        var local = isEndOfDay ? date.Date.AddDays(1).AddSeconds(-1) : date.Date;
        return new DateTimeOffset(local).ToUnixTimeSeconds();
    }

    public BridgeCharacterDetail? Character
    {
        get => _character;
        private set
        {
            if (!SetProperty(ref _character, value)) return;
            OnPropertyChanged(nameof(HasCharacter));
            OnPropertyChanged(nameof(CharacterSubtitle));
            OnPropertyChanged(nameof(GuildText));
            OnPropertyChanged(nameof(HasGuild));
            OnPropertyChanged(nameof(MoneyText));
            OnPropertyChanged(nameof(GoldText));
            OnPropertyChanged(nameof(SilverText));
            OnPropertyChanged(nameof(CopperText));
            OnPropertyChanged(nameof(CapturedText));
            OnPropertyChanged(nameof(BankCapturedText));
            OnPropertyChanged(nameof(PlayedTimeText));
            OnPropertyChanged(nameof(LevelPlayedTimeText));
            OnPropertyChanged(nameof(ClassColor));
            OnPropertyChanged(nameof(EquipmentCountText));
            OnPropertyChanged(nameof(InventoryCountText));
            OnPropertyChanged(nameof(BankCountText));
            OnPropertyChanged(nameof(QuestCountText));
            OnPropertyChanged(nameof(LocationSummaryText));
            OnPropertyChanged(nameof(StatsSummaryText));
            OnPropertyChanged(nameof(HasLocation));
            OnPropertyChanged(nameof(HasStats));
            OnPropertyChanged(nameof(HasKills));
            OnPropertyChanged(nameof(HasAttackers));
            OnPropertyChanged(nameof(HasDeaths));
            OnPropertyChanged(nameof(HasNoKills));
            OnPropertyChanged(nameof(HasNoAttackers));
            OnPropertyChanged(nameof(HasNoDeaths));
            OnPropertyChanged(nameof(PvpSummaryText));
            OnPropertyChanged(nameof(ChatSummaryText));
            OnPropertyChanged(nameof(HasChatSearchResults));
            OnPropertyChanged(nameof(HasWorldAuthors));
            OnPropertyChanged(nameof(HasTimeline));
            OpenGuildCommand.NotifyCanExecuteChanged();
            OpenReforgeCommand.NotifyCanExecuteChanged();
            ChatSearchCommand.NotifyCanExecuteChanged();
        }
    }

    public bool HasCharacter => Character is not null;
    public string CharacterSubtitle => Character is null
        ? string.Empty
        : $"Уровень {Character.Level ?? 0} · {Character.RaceName ?? "Раса неизвестна"}"
          + $" · {Character.ClassName ?? "Класс неизвестен"}"
          + (string.IsNullOrWhiteSpace(Character.SpecializationName)
              ? string.Empty
              : $" · {Character.SpecializationName}");
    public string GuidText => string.IsNullOrWhiteSpace(Character?.Guid)
        ? "GUID: неизвестен"
        : $"GUID: {Character.Guid}";
    public string GuildText => Character is null || string.IsNullOrWhiteSpace(Character.GuildName)
        ? "Не состоит в гильдии"
        : $"<{Character.GuildName}>"
          + (string.IsNullOrWhiteSpace(Character.GuildRankName)
              ? string.Empty
              : $" · {Character.GuildRankName}");
    public bool HasGuild => Character is not null
                            && !string.IsNullOrWhiteSpace(Character.GuildName);
    public string MoneyText => FormatMoney(Character?.Money);
    public string GoldText => $"{MoneyValue / 10000:N0}";
    public string SilverText => $"{(MoneyValue / 100) % 100:00}";
    public string CopperText => $"{MoneyValue % 100:00}";
    public string CapturedText => $"Данные: {FormatTimestamp(Character?.CapturedAt)}";
    public string BankCapturedText => Character?.BankCapturedAt is null
        ? "Банк ещё не сканировался"
        : $"Банк: {FormatTimestamp(Character.BankCapturedAt)}";
    public string PlayedTimeText => BridgePlayedTime.FormatCompact(
        Character?.TotalTimePlayed);
    public string LevelPlayedTimeText => Character?.LevelTimePlayed is null
        ? "На текущем уровне: неизвестно"
        : BridgePlayedTime.FormatCompact(Character.LevelTimePlayed)
            .Replace("В игре:", "На текущем уровне:", StringComparison.Ordinal);
    public string ClassColor => Character?.ClassToken switch
    {
        "DEATHKNIGHT" => "#C41E3A",
        "DRUID" => "#FF7C0A",
        "HUNTER" => "#AAD372",
        "MAGE" => "#3FC7EB",
        "MONK" => "#00FF98",
        "PALADIN" => "#F48CBA",
        "PRIEST" => "#F5F5F5",
        "ROGUE" => "#FFF468",
        "SHAMAN" => "#0070DD",
        "WARLOCK" => "#8788EE",
        "WARRIOR" => "#C69B6D",
        _ => "#F2A93B"
    };
    public string EquipmentCountText => $"{Character?.Equipment.Count ?? 0} предметов";
    public string InventoryCountText => $"Инвентарь: {Character?.Inventory.Sum(item => item.Quantity) ?? 0} предметов";
    public string BankCountText => $"Банк: {Character?.Bank.Sum(item => item.Quantity) ?? 0} предметов";
    public string QuestCountText => $"{Character?.Quests.Count ?? 0} заданий";
    public bool HasLocation => !string.IsNullOrWhiteSpace(Character?.Location?.ZoneText);
    public bool HasStats => Character?.Stats is not null;
    public bool HasKills => Character?.Kills.Count > 0;
    public bool HasAttackers => Character?.Attackers.Count > 0;
    public bool HasDeaths => Character?.Deaths.Count > 0;
    public bool HasNoKills => !HasKills;
    public bool HasNoAttackers => !HasAttackers;
    public bool HasNoDeaths => !HasDeaths;
    public string PvpSummaryText => Character is null
        ? string.Empty
        : $"Убийств: {Character.Kills.Count} · атак: {Character.Attackers.Count} · смертей: {Character.Deaths.Count}";
    public string ChatSummaryText => Character is null
        ? string.Empty
        : $"Messages: common {WorldMessages.Count} · whispers {WhisperConversations.Count} · sessions {ChatSessions.Count}";
    public string LocationSummaryText => Character?.Location?.ZoneText is { } zone
        ? string.IsNullOrWhiteSpace(Character.Location.SubZoneText)
            ? zone
            : $"{zone} · {Character.Location.SubZoneText}"
        : "Локация неизвестна";
    public string StatsSummaryText
    {
        get
        {
            var stats = Character?.Stats;
            if (stats is null) return "Характеристики не сканировались";
            var parts = new List<string>();
            if (stats.Armor?.EffectiveArmor is { } armor)
            {
                parts.Add($"Броня {armor:N0}");
            }
            if (stats.Attack?.AttackPower is { } ap)
            {
                parts.Add($"Сила атаки {ap:N0}");
            }
            if (stats.Crit?.Melee is { } crit)
            {
                parts.Add($"Крит {crit:F1}%");
            }
            return parts.Count == 0 ? "Характеристики доступны" : string.Join(" · ", parts);
        }
    }

    private static string FormatMoney(long? copper)
    {
        var value = Math.Max(0, copper ?? 0);
        return $"{value / 10000:N0} з. {(value / 100) % 100:00} с. {value % 100:00} м.";
    }

    private long MoneyValue => Math.Max(0, Character?.Money ?? 0);

    private void OpenGuild()
    {
        if (_owner is null || Character is null
            || string.IsNullOrWhiteSpace(Character.GuildName)) return;
        _guildWindowService.Show(_owner, Character.Realm, Character.GuildName);
    }

    private void OpenGeneralNotes()
    {
        if (_owner is null || SelectedAccount is null) return;
        _generalNotesWindowService.Show(_owner, SelectedAccount);
    }

    private void OpenReforge()
    {
        if (_owner is null || Character is null) return;
        _reforgeWindowService.Show(_owner, Character);
    }

    private async Task RefreshSuggestionsAsync(string text)
    {
        _suggestionCancellation?.Cancel();
        _suggestionCancellation = new CancellationTokenSource();
        var token = _suggestionCancellation.Token;
        SearchSuggestions.Clear();
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length < 2) return;
        try
        {
            await Task.Delay(180, token);
            var suggestions = await Task.Run(
                () => _repository.GetSearchSuggestions(text.Trim()),
                token);
            if (token.IsCancellationRequested) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                SearchSuggestions.Clear();
                foreach (var suggestion in suggestions)
                {
                    var viewModel = new SearchSuggestionViewModel(
                        suggestion,
                        new RelayCommand(_ => ApplySuggestion(suggestion)));
                    SearchSuggestions.Add(viewModel);
                    _ = LoadSuggestionIconAsync(viewModel);
                }
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            LauncherLog.Error("Characters", "Could not load search suggestions.", error);
        }
    }

    private async Task LoadSuggestionIconAsync(SearchSuggestionViewModel suggestion)
    {
        suggestion.Icon = await _itemIconService.LoadAsync(suggestion.Record.IconName);
    }

    private void ApplySuggestion(BridgeSearchSuggestion suggestion)
    {
        SearchText = suggestion.Value;
        SearchSuggestions.Clear();
        if (suggestion.Kind == "character" && suggestion.ReferenceId is { } characterId)
        {
            SelectCharacterById(characterId);
        }
        else if (suggestion.Kind == "guild-member"
                 && _owner is not null
                 && suggestion.Realm is not null
                 && suggestion.GuildName is not null)
        {
            _guildWindowService.Show(_owner, suggestion.Realm, suggestion.GuildName);
        }
        else
        {
            ExecuteSearch();
        }
    }

    private void ExecuteSearch()
    {
        if (_owner is null || string.IsNullOrWhiteSpace(SearchText)) return;
        SearchSuggestions.Clear();
        _searchWindowService.Show(
            _owner,
            SearchText.Trim(),
            SelectCharacterById,
            (realm, guild) => _guildWindowService.Show(_owner, realm, guild));
    }

    private void SelectCharacterById(long characterId)
    {
        foreach (var account in Accounts)
        {
            var match = _repository.GetCharacters(account.Id)
                .FirstOrDefault(character => character.Id == characterId);
            if (match is null) continue;
            SelectedAccount = account;
            SelectedCharacter = Characters.FirstOrDefault(character =>
                character.Record.Id == characterId);
            _owner?.Activate();
            return;
        }
    }

    private void PopulateItems()
    {
        Equipment.Clear();
        Inventory.Clear();
        Bank.Clear();
        ClearEquipmentSlots();
        _itemTextureFallback = new Dictionary<int, string>();
        if (Character is null) return;

        foreach (var item in Character.Equipment
                     .Concat(Character.Inventory)
                     .Concat(Character.Bank))
        {
            if (item.ItemId is not > 0 || string.IsNullOrWhiteSpace(item.TextureName)) continue;
            _itemTextureFallback.TryAdd(item.ItemId.Value, item.TextureName);
        }

        var missingItemIds = Character.Equipment
            .Concat(Character.Inventory)
            .Concat(Character.Bank)
            .Where(item => string.IsNullOrWhiteSpace(item.TextureName) && item.ItemId is > 0)
            .Select(item => item.ItemId!.Value)
            .Distinct()
            .ToArray();
        if (missingItemIds.Length > 0)
        {
            foreach (var (itemId, texture) in _repository.ResolveItemTextures(missingItemIds))
            {
                _itemTextureFallback.TryAdd(itemId, texture);
            }
        }

        AddItems(Equipment, Character.Equipment);
        AddItems(Inventory, Character.Inventory);
        AddItems(Bank, Character.Bank);
        PopulateEquipmentSlots();
    }

    public void BindOwner(Window owner)
    {
        _owner = owner;
        CharacterNotes.BindOwner(owner);
    }

    private void PopulateQuests()
    {
        QuestGroups.Clear();
        if (Character is null) return;
        foreach (var group in Character.Quests
                     .GroupBy(quest => quest.GroupName)
                     .Select(group => new QuestGroupViewModel(group.Key)))
        {
            foreach (var quest in Character.Quests.Where(
                         quest => quest.GroupName == group.Name))
            {
                group.Quests.Add(new QuestItemViewModel(
                    quest,
                    async () =>
                    {
                        if (_owner is not null)
                        {
                            await _questDetailsService.ShowAsync(_owner, quest);
                        }
                    }));
            }
            QuestGroups.Add(group);
        }
    }

    private void PopulateExtensions()
    {
        StatGroups.Clear();
        Currencies.Clear();
        Reputations.Clear();
        WorldMessages.Clear();
        WhisperConversations.Clear();
        SelectedWhisperMessages.Clear();
        ChatSessions.Clear();
        SelectedSessionMessages.Clear();
        ChatSearchResults.Clear();
        WorldAuthors.Clear();
        CharacterTimeline.Clear();
        _worldMessagesOffset = 0;
        _whisperMessagesOffset = 0;
        _sessionMessagesOffset = 0;
        _hasMoreWorldMessages = true;
        _hasMoreWhisperMessages = true;
        _hasMoreSessionMessages = true;
        SelectedWhisperConversation = null;
        SelectedChatSession = null;
        OnPropertyChanged(nameof(HasWorldMessages));
        OnPropertyChanged(nameof(HasWhisperConversations));
        OnPropertyChanged(nameof(HasChatSessions));
        OnPropertyChanged(nameof(WorldMessages));
        OnPropertyChanged(nameof(SelectedWhisperMessages));
        OnPropertyChanged(nameof(SelectedSessionMessages));
        OnPropertyChanged(nameof(HasChatSearchResults));
        OnPropertyChanged(nameof(HasWorldAuthors));
        OnPropertyChanged(nameof(HasTimeline));
        if (Character is null) return;

        LoadOlderWorldMessages();
        foreach (var conversation in Character.WhisperConversations) WhisperConversations.Add(conversation);
        foreach (var session in Character.ChatSessions) ChatSessions.Add(session);
        foreach (var author in _repository.GetWorldAuthors(Character.Id, 80)) WorldAuthors.Add(author);
        SelectedWhisperConversation = WhisperConversations.FirstOrDefault();
        SelectedChatSession = ChatSessions.FirstOrDefault();
        OnPropertyChanged(nameof(HasWorldMessages));
        OnPropertyChanged(nameof(HasWhisperConversations));
        OnPropertyChanged(nameof(HasChatSessions));
        OnPropertyChanged(nameof(WorldMessages));
        OnPropertyChanged(nameof(SelectedWhisperMessages));
        OnPropertyChanged(nameof(SelectedSessionMessages));
        OnPropertyChanged(nameof(HasWorldAuthors));

        if (Character.Stats is { } stats)
        {
            var primary = BeginStatGroup("Основные");
            AddStat(primary, "Сила", stats.Primary?.Strength);
            AddStat(primary, "Ловкость", stats.Primary?.Agility);
            AddStat(primary, "Выносливость", stats.Primary?.Stamina);
            AddStat(primary, "Интеллект", stats.Primary?.Intellect);
            AddStat(primary, "Дух", stats.Primary?.Spirit);
            FinishStatGroup(primary);

            var resources = BeginStatGroup("Ресурсы");
            AddStat(resources, "HP", stats.Resources?.Health);
            AddStat(resources, "HP макс.", stats.Resources?.HealthMax);
            AddStat(resources, "Ресурс", stats.Resources?.Power);
            AddStat(resources, "Ресурс макс.", stats.Resources?.PowerMax);
            AddStatText(resources, "Тип ресурса", stats.Resources?.PowerTypeName);
            FinishStatGroup(resources);

            var armor = BeginStatGroup("Броня");
            AddStat(armor, "Броня", stats.Armor?.Armor);
            AddStat(armor, "Эффективная", stats.Armor?.EffectiveArmor);
            AddStat(armor, "Базовая", stats.Armor?.BaseArmor);
            FinishStatGroup(armor);

            var attack = BeginStatGroup("Атака");
            AddStat(attack, "Сила атаки", stats.Attack?.AttackPower);
            AddStat(attack, "Дальняя", stats.Attack?.RangedAttackPower);
            FinishStatGroup(attack);

            var haste = BeginStatGroup("Скорость");
            AddStat(haste, "Ближний бой", stats.Haste?.Melee, percent: true);
            AddStat(haste, "Заклинания", stats.Haste?.Spell, percent: true);
            AddStat(haste, "Дальний бой", stats.Haste?.Ranged, percent: true);
            FinishStatGroup(haste);

            var crit = BeginStatGroup("Крит");
            AddStat(crit, "Ближний бой", stats.Crit?.Melee, percent: true);
            AddStat(crit, "Заклинания", stats.Crit?.Spell, percent: true);
            AddStat(crit, "Дальний бой", stats.Crit?.Ranged, percent: true);
            FinishStatGroup(crit);

            var mastery = BeginStatGroup("Искусность");
            AddStat(mastery, "Рейтинг", stats.Mastery?.Rating);
            AddStat(mastery, "Эффект", stats.Mastery?.Effect, percent: true);
            FinishStatGroup(mastery);

            var hit = BeginStatGroup("Меткость");
            AddStat(hit, "Ближний · рейтинг", stats.Hit?.Melee?.Rating);
            AddStat(hit, "Ближний · шанс", stats.Hit?.Melee?.Chance, percent: true);
            AddStat(hit, "Заклинания · рейтинг", stats.Hit?.Spell?.Rating);
            AddStat(hit, "Заклинания · шанс", stats.Hit?.Spell?.Chance, percent: true);
            AddStat(hit, "Дальний · рейтинг", stats.Hit?.Ranged?.Rating);
            AddStat(hit, "Дальний · шанс", stats.Hit?.Ranged?.Chance, percent: true);
            FinishStatGroup(hit);

            var expertise = BeginStatGroup("Мастерство");
            AddStat(expertise, "Основная рука", stats.Expertise?.Main);
            AddStat(expertise, "Вторая рука", stats.Expertise?.OffHand);
            FinishStatGroup(expertise);

            var pvp = BeginStatGroup("PvP");
            AddStat(pvp, "PvP power", stats.Pvp?.Power);
            AddStat(pvp, "PvP resilience", stats.Pvp?.Resilience);
            AddStat(pvp, "PvP healing", stats.Pvp?.PowerHealing);
            FinishStatGroup(pvp);

            var defense = BeginStatGroup("Защита");
            AddStat(defense, "Уклонение", stats.Defense?.Dodge, percent: true);
            AddStat(defense, "Парирование", stats.Defense?.Parry, percent: true);
            AddStat(defense, "Блок", stats.Defense?.Block, percent: true);
            FinishStatGroup(defense);

            var regen = BeginStatGroup("Реген");
            AddStat(regen, "Мана", stats.Regen?.Mana);
            AddStat(regen, "В бою", stats.Regen?.Combat);
            FinishStatGroup(regen);

            var spellBonus = BeginStatGroup("Spell bonus");
            AddStat(spellBonus, "Исцеление", stats.SpellBonus?.Healing);
            if (stats.SpellBonus?.Schools is { } schools)
            {
                foreach (var school in schools)
                {
                    AddStat(
                        spellBonus,
                        school.Name ?? $"Школа {school.Id}",
                        school.BonusDamage);
                }
            }
            FinishStatGroup(spellBonus);
        }

        foreach (var currency in Character.Currencies)
        {
            var viewModel = new CurrencyViewModel(currency);
            Currencies.Add(viewModel);
            _ = LoadCurrencyIconAsync(viewModel);
        }

        foreach (var reputation in Character.Reputations)
        {
            Reputations.Add(reputation);
        }
    }

    private void PopulateTimeline()
    {
        CharacterTimeline.Clear();
        if (Character is null)
        {
            OnPropertyChanged(nameof(HasTimeline));
            return;
        }

        var entries = new List<CharacterTimelineItemViewModel>();
        AddTimelineEntry(entries, "Snapshot", Character.CapturedAt, "Bridge snapshot", CharacterSubtitle, "#F2A93B", 1);
        AddTimelineEntry(entries, "Bank", Character.BankCapturedAt, "Bank snapshot", BankCountText, "#6EA8F5", 1);

        var pvpEvents = Character.Kills
            .Concat(Character.Attackers)
            .Concat(Character.Deaths)
            .OrderByDescending(item => item.OccurredAt)
            .Take(18)
            .ToArray();
        foreach (var entry in pvpEvents)
        {
            var title = entry.Kind switch
            {
                "kill" => "PvP kill",
                "attacked" => "PvP attacked",
                "death" => "PvP death",
                _ => "PvP"
            };
            var color = entry.Kind switch
            {
                "kill" => "#45D483",
                "attacked" => "#F5B44F",
                "death" => "#F56E6E",
                _ => "#F2A93B"
            };
            AddTimelineEntry(entries, "PvP", entry.OccurredAt, title, $"{entry.DisplayName} / {entry.LocationText}", color, 1);
        }

        if (Character.Equipment.Count > 0)
        {
            AddTimelineEntry(
                entries,
                "Gear",
                Character.CapturedAt,
                "Equipment snapshot",
                $"{Character.Equipment.Count} equipped items",
                "#A77CFF",
                Math.Max(2, Character.Equipment.Count / 3));
        }

        if (CharacterNotes.Notes.Count > 0)
        {
            AddTimelineEntry(
                entries,
                "Notes",
                Character.CapturedAt,
                "Character notes",
                $"{CharacterNotes.Notes.Count} saved notes",
                "#72D8F2",
                Math.Max(1, CharacterNotes.Notes.Count));
        }

        foreach (var entry in entries
                     .OrderByDescending(item => item.OccurredAtValue ?? 0)
                     .ThenBy(item => item.Lane))
        {
            CharacterTimeline.Add(entry);
        }
        OnPropertyChanged(nameof(HasTimeline));
    }

    private static void AddTimelineEntry(
        List<CharacterTimelineItemViewModel> target,
        string lane,
        long? occurredAt,
        string title,
        string detail,
        string color,
        int weight)
    {
        target.Add(new CharacterTimelineItemViewModel(
            lane,
            occurredAt,
            title,
            detail,
            color,
            Math.Clamp(weight * 12, 28, 180)));
    }

    private static StatGroupViewModel BeginStatGroup(string title) => new(title);

    private void FinishStatGroup(StatGroupViewModel group)
    {
        if (group.Rows.Count > 0) StatGroups.Add(group);
    }

    private static void AddStat(
        StatGroupViewModel group,
        string label,
        double? value,
        bool percent = false)
    {
        var formatted = FormatStatValue(value, percent);
        if (string.IsNullOrWhiteSpace(formatted)) return;
        group.Rows.Add(new StatRowViewModel(label, formatted));
    }

    private static void AddStatText(StatGroupViewModel group, string label, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        group.Rows.Add(new StatRowViewModel(label, text));
    }

    private static string? FormatStatValue(double? value, bool percent)
    {
        if (value is null) return null;
        return percent ? $"{value.Value:F2}%" : $"{value.Value:N2}";
    }

    private async Task LoadCurrencyIconAsync(CurrencyViewModel currency)
    {
        currency.Icon = await _itemIconService.LoadAsync(currency.Record.TextureName);
    }

    private void AddItems(
        ObservableCollection<BridgeItemViewModel> target,
        IEnumerable<BridgeItemRecord> source)
    {
        foreach (var item in source)
        {
            var viewModel = new BridgeItemViewModel(item);
            target.Add(viewModel);
            _ = LoadIconAsync(viewModel);
        }
    }

    private async Task LoadIconAsync(BridgeItemViewModel item)
    {
        var texture = item.Record.TextureName;
        if (string.IsNullOrWhiteSpace(texture)
            && item.Record.ItemId is int itemId
            && _itemTextureFallback.TryGetValue(itemId, out var fallback))
        {
            texture = fallback;
        }

        item.Icon = await _itemIconService.LoadAsync(texture);
    }

    private async Task LoadClassIconAsync(CharacterListItemViewModel character)
    {
        character.Icon = await _itemIconService.LoadAsync(character.ClassIconName);
    }

    private void PopulateEquipmentSlots()
    {
        var slots = LeftEquipmentSlots
            .Concat(RightEquipmentSlots)
            .Concat(WeaponSlots)
            .ToDictionary(slot => slot.Slot);
        foreach (var item in Equipment)
        {
            if (item.Slot is { } slotNumber
                && slots.TryGetValue(slotNumber, out var slot))
            {
                slot.Item = item;
            }
        }
    }

    private void ClearEquipmentSlots()
    {
        foreach (var slot in LeftEquipmentSlots
                     .Concat(RightEquipmentSlots)
                     .Concat(WeaponSlots))
        {
            slot.Item = null;
        }
    }

    private static IReadOnlyList<EquipmentSlotViewModel> CreateSlots(
        PlacementMode tooltipPlacement,
        params int[] slots) =>
        slots.Select(slot => new EquipmentSlotViewModel(
                slot,
                GetSlotName(slot),
                tooltipPlacement))
            .ToArray();

    private static string GetSlotName(int slot) => slot switch
    {
        1 => "Голова",
        2 => "Шея",
        3 => "Плечи",
        4 => "Рубашка",
        5 => "Грудь",
        6 => "Пояс",
        7 => "Ноги",
        8 => "Ступни",
        9 => "Запястья",
        10 => "Кисти рук",
        11 => "Кольцо 1",
        12 => "Кольцо 2",
        13 => "Аксессуар 1",
        14 => "Аксессуар 2",
        15 => "Спина",
        16 => "Правая рука",
        17 => "Левая рука",
        18 => "Дальний бой",
        19 => "Гербовая накидка",
        _ => $"Ячейка {slot}"
    };

    private static string FormatTimestamp(long? timestamp)
    {
        if (timestamp is null or <= 0) return "время неизвестно";
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(timestamp.Value)
                .ToLocalTime()
                .ToString("dd.MM.yyyy HH:mm");
        }
        catch (ArgumentOutOfRangeException)
        {
            return "время неизвестно";
        }
    }
}

public sealed class QuestGroupViewModel(string name)
{
    public string Name { get; } = name;
    public ObservableCollection<QuestItemViewModel> Quests { get; } = [];
    public string CountText => $"{Quests.Count} заданий";
}

public sealed class SearchSuggestionViewModel(
    BridgeSearchSuggestion record,
    System.Windows.Input.ICommand selectCommand) : ViewModelBase
{
    private Bitmap? _icon;
    public BridgeSearchSuggestion Record { get; } = record;
    public System.Windows.Input.ICommand SelectCommand { get; } = selectCommand;
    public string Text => Record.Value;
    public string Detail => Record.Detail ?? Record.Kind;
    public string Initial => string.IsNullOrWhiteSpace(Text) ? "?" : Text[..1].ToUpperInvariant();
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

public sealed class QuestItemViewModel
{
    public QuestItemViewModel(BridgeQuestRecord record, Func<Task> open)
    {
        Record = record;
        OpenCommand = new AsyncRelayCommand(open);
    }
    public BridgeQuestRecord Record { get; }
    public string DisplayTitle => Record.DisplayTitle;
    public string LevelText => $"ур. {Record.Level ?? 0}";
    public string State => Record.State;
    public string ObjectivesText => Record.ObjectivesText;
    public bool HasObjectives => Record.Objectives.Count > 0;
    public System.Windows.Input.ICommand OpenCommand { get; }
}

public sealed class EquipmentSlotViewModel(
    int slot,
    string slotName,
    PlacementMode tooltipPlacement) : ViewModelBase
{
    private BridgeItemViewModel? _item;
    public int Slot { get; } = slot;
    public string SlotName { get; } = slotName;
    public PlacementMode TooltipPlacement { get; } = tooltipPlacement;
    public BridgeItemViewModel? Item
    {
        get => _item;
        set
        {
            if (!SetProperty(ref _item, value)) return;
            OnPropertyChanged(nameof(HasItem));
        }
    }
    public bool HasItem => Item is not null;
}

public sealed class CharacterListItemViewModel(
    BridgeCharacterSummary record) : ViewModelBase
{
    private Bitmap? _icon;
    public BridgeCharacterSummary Record { get; } = record;
    public Bitmap? Icon
    {
        get => _icon;
        set
        {
            if (SetProperty(ref _icon, value)) OnPropertyChanged(nameof(HasIcon));
        }
    }
    public bool HasIcon => Icon is not null;
    public string ClassIconName => $"classicon_{(Record.ClassToken ?? "unknown").ToLowerInvariant()}";
    public string Name => Record.Name;
    public string Realm => Record.Realm;
    public string LevelAndClass => Record.LevelAndClass;
    public string PlayedTimeText => Record.PlayedTimeText;
    public string Initial => Record.Initial;
}

public sealed class BridgeItemViewModel(BridgeItemRecord record) : ViewModelBase
{
    private Bitmap? _icon;
    public BridgeItemRecord Record { get; } = record;
    public Bitmap? Icon
    {
        get => _icon;
        set
        {
            if (SetProperty(ref _icon, value)) OnPropertyChanged(nameof(HasIcon));
        }
    }
    public bool HasIcon => Icon is not null;
    public int? Slot => Record.Slot;
    public int Quantity => Record.Quantity;
    public string DisplayName => Record.DisplayName;
    public string Position => Record.Position;
    public string Details => Record.Details;
    public string Enhancements => Record.Enhancements;
    public string ReforgeSummary => Reforge.ReforgeTooltipBuilder.BuildCurrent(Record);
    public bool HasReforgeSummary => !string.IsNullOrWhiteSpace(ReforgeSummary);
    public string QuantityText => Record.QuantityText;
    public bool IsStack => Record.IsStack;
    public string TooltipText => Record.TooltipText;
    public int? EffectiveItemLevel => Record.EffectiveItemLevel;
    public string TooltipDetails
    {
        get
        {
            var lines = Record.TooltipLines
                .Where(line => !line.Equals(
                    Record.DisplayName,
                    StringComparison.OrdinalIgnoreCase))
                .Where(line => !Record.Enhancements.Contains(
                    line,
                    StringComparison.OrdinalIgnoreCase))
                .ToArray();
            return lines.Length == 0 ? string.Empty : string.Join(Environment.NewLine, lines);
        }
    }
    public bool HasTooltipDetails => !string.IsNullOrWhiteSpace(TooltipDetails);
    public string QualityColor => Record.Quality switch
    {
        0 => "#9D9D9D",
        1 => "#FFFFFF",
        2 => "#1EFF00",
        3 => "#0070DD",
        4 => "#A335EE",
        5 => "#FF8000",
        6 => "#E6CC80",
        7 => "#00CCFF",
        _ => "#FFFFFF"
    };
}

public sealed class StatGroupViewModel(string name) : ViewModelBase
{
    public string Name { get; } = name;
    public ObservableCollection<StatRowViewModel> Rows { get; } = [];
}

public sealed class StatRowViewModel(string label, string value) : ViewModelBase
{
    public string Label { get; } = label;
    public string Value { get; } = value;
}

public sealed class CharacterTimelineItemViewModel(
    string lane,
    long? occurredAt,
    string title,
    string detail,
    string color,
    int barWidth) : ViewModelBase
{
    public string Lane { get; } = lane;
    public long? OccurredAtValue { get; } = occurredAt;
    public string Title { get; } = title;
    public string Detail { get; } = detail;
    public string Color { get; } = color;
    public int BarWidth { get; } = barWidth;
    public string OccurredText => OccurredAtValue is null or <= 0
        ? "time unknown"
        : DateTimeOffset.FromUnixTimeSeconds(OccurredAtValue.Value).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
}

public sealed class CurrencyViewModel(BridgeCurrencyRecord record) : ViewModelBase
{
    private Bitmap? _icon;
    public BridgeCurrencyRecord Record { get; } = record;
    public Bitmap? Icon
    {
        get => _icon;
        set
        {
            if (SetProperty(ref _icon, value)) OnPropertyChanged(nameof(HasIcon));
        }
    }
    public bool HasIcon => Icon is not null;
    public bool IsHeader => Record.IsHeader;
}
