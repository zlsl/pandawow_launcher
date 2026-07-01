using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Models;
using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.ViewModels;

public sealed class RaidLogsWindowViewModel : ViewModelBase
{
    private readonly RaidLogsClient _client;
    private readonly RaidLogsImageService _images;
    private CancellationTokenSource? _loadCancellation;
    private CancellationTokenSource? _searchCancellation;
    private RaidLogsScreen _screen;
    private bool _isBusy;
    private string _errorText = string.Empty;
    private string _title = "Последние логи";
    private string _subtitle = "Свежие убийства боссов PandaWoW";
    private string _searchText = string.Empty;
    private int _page = 1;
    private int _totalPages = 1;
    private RaidFilterOption _selectedDifficulty;
    private RaidFilterOption _selectedRealm;
    private RaidFilterOption _selectedRole;
    private RaidClassOption _selectedClass;
    private string _metric = "DPS";
    private int _encounterId;
    private int _currentRealmId = 10;
    private int _currentPlayerGuid;
    private int _currentPlayerClass;
    private int _selectedSpecId;
    private Bitmap? _heroImage;
    private string _fightKilledAt = string.Empty;
    private string _fightDuration = string.Empty;
    private string _fightDifficulty = string.Empty;
    private string _fightGroup = string.Empty;
    private string _fightAverageItemLevel = string.Empty;
    private string _fightWipes = string.Empty;
    private string _fightDeaths = string.Empty;

    public RaidLogsWindowViewModel(
        RaidLogsClient client,
        RaidLogsImageService images)
    {
        _client = client;
        _images = images;
        _selectedDifficulty = Difficulties.First(item => item.Id == 0);
        _selectedRealm = Realms.First(item => item.Id == 0);
        _selectedRole = Roles.First(item => item.Id == 9);
        _selectedClass = Classes[0];
        Logs = [];
        Rankings = [];
        FightPlayers = [];
        PlayerStats = [];
        PlayerLogs = [];
        SearchResults = [];
        RaidGroups = RaidLogsCatalog.Bosses
            .GroupBy(item => new { item.MapId, item.RaidName })
            .Select(group => new RaidGroupViewModel(
                group.Key.MapId,
                group.Key.RaidName,
                group.Select(item => new RaidBossItemViewModel(item)).ToList()))
            .ToList();

        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        BackCommand = new AsyncRelayCommand(GoBackAsync, () => Screen != RaidLogsScreen.Latest);
        PreviousPageCommand = new AsyncRelayCommand(
            () => ChangePageAsync(-1),
            () => Page > 1);
        NextPageCommand = new AsyncRelayCommand(
            () => ChangePageAsync(1),
            () => Page < TotalPages);
        OpenLogCommand = new AsyncRelayCommandWithParameter<RaidLogRowViewModel>(
            OpenLogAsync);
        OpenRankingCommand =
            new AsyncRelayCommandWithParameter<RaidBossItemViewModel>(
                boss => OpenEncounterAsync(boss.Info.Id));
        OpenRankingRowCommand =
            new AsyncRelayCommandWithParameter<RaidRankingRowViewModel>(
                row => OpenFightAsync(row.RealmId, row.LogId));
        OpenFightPlayerCommand =
            new AsyncRelayCommandWithParameter<RaidFightPlayerRowViewModel>(
                row => OpenPlayerAsync(row.RealmId, row.PlayerGuid));
        OpenSearchResultCommand =
            new AsyncRelayCommandWithParameter<RaidSearchResultViewModel>(
                SelectSearchResultAsync);
        ToggleMetricCommand = new AsyncRelayCommand(ToggleMetricAsync);
        LoadMorePlayerLogsCommand = new AsyncRelayCommand(LoadMorePlayerLogsAsync);
    }

    public ObservableCollection<RaidLogRowViewModel> Logs { get; }
    public ObservableCollection<RaidRankingRowViewModel> Rankings { get; }
    public ObservableCollection<RaidFightPlayerRowViewModel> FightPlayers { get; }
    public ObservableCollection<RaidPlayerStatRowViewModel> PlayerStats { get; }
    public ObservableCollection<RaidLogRowViewModel> PlayerLogs { get; }
    public ObservableCollection<RaidSearchResultViewModel> SearchResults { get; }
    public IReadOnlyList<RaidGroupViewModel> RaidGroups { get; }
    public IReadOnlyList<RaidFilterOption> Difficulties =>
        RaidLogsCatalog.Difficulties;
    public IReadOnlyList<RaidFilterOption> Realms => RaidLogsCatalog.Realms;
    public IReadOnlyList<RaidFilterOption> Roles => RaidLogsCatalog.Roles;
    public IReadOnlyList<RaidClassOption> Classes => RaidLogsCatalog.Classes;

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand BackCommand { get; }
    public AsyncRelayCommand PreviousPageCommand { get; }
    public AsyncRelayCommand NextPageCommand { get; }
    public AsyncRelayCommand ToggleMetricCommand { get; }
    public AsyncRelayCommand LoadMorePlayerLogsCommand { get; }
    public AsyncRelayCommandWithParameter<RaidLogRowViewModel> OpenLogCommand { get; }
    public AsyncRelayCommandWithParameter<RaidBossItemViewModel> OpenRankingCommand { get; }
    public AsyncRelayCommandWithParameter<RaidRankingRowViewModel> OpenRankingRowCommand { get; }
    public AsyncRelayCommandWithParameter<RaidFightPlayerRowViewModel> OpenFightPlayerCommand { get; }
    public AsyncRelayCommandWithParameter<RaidSearchResultViewModel> OpenSearchResultCommand { get; }

    public RaidLogsScreen Screen
    {
        get => _screen;
        private set
        {
            if (!SetProperty(ref _screen, value)) return;
            OnPropertyChanged(nameof(IsLatest));
            OnPropertyChanged(nameof(IsEncounter));
            OnPropertyChanged(nameof(IsFight));
            OnPropertyChanged(nameof(IsPlayer));
            OnPropertyChanged(nameof(ShowPagedFilters));
            BackCommand.NotifyCanExecuteChanged();
        }
    }

    public bool IsLatest => Screen == RaidLogsScreen.Latest;
    public bool IsEncounter => Screen == RaidLogsScreen.Encounter;
    public bool IsFight => Screen == RaidLogsScreen.Fight;
    public bool IsPlayer => Screen == RaidLogsScreen.Player;
    public bool ShowPagedFilters => IsLatest || IsEncounter;
    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public string ErrorText
    {
        get => _errorText;
        private set
        {
            SetProperty(ref _errorText, value);
            OnPropertyChanged(nameof(HasError));
        }
    }
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);
    public string Title { get => _title; private set => SetProperty(ref _title, value); }
    public string Subtitle { get => _subtitle; private set => SetProperty(ref _subtitle, value); }
    public Bitmap? HeroImage { get => _heroImage; private set => SetProperty(ref _heroImage, value); }
    public string FightKilledAt { get => _fightKilledAt; private set => SetProperty(ref _fightKilledAt, value); }
    public string FightDuration { get => _fightDuration; private set => SetProperty(ref _fightDuration, value); }
    public string FightDifficulty { get => _fightDifficulty; private set => SetProperty(ref _fightDifficulty, value); }
    public string FightGroup { get => _fightGroup; private set => SetProperty(ref _fightGroup, value); }
    public string FightAverageItemLevel { get => _fightAverageItemLevel; private set => SetProperty(ref _fightAverageItemLevel, value); }
    public string FightWipes { get => _fightWipes; private set => SetProperty(ref _fightWipes, value); }
    public string FightDeaths { get => _fightDeaths; private set => SetProperty(ref _fightDeaths, value); }
    public string Metric => _metric;
    public string PageText => $"{Page:N0} / {TotalPages:N0}";
    public int Page
    {
        get => _page;
        private set
        {
            if (!SetProperty(ref _page, value)) return;
            OnPropertyChanged(nameof(PageText));
            NotifyPagination();
        }
    }
    public int TotalPages
    {
        get => _totalPages;
        private set
        {
            if (!SetProperty(ref _totalPages, Math.Max(1, value))) return;
            OnPropertyChanged(nameof(PageText));
            NotifyPagination();
        }
    }

    public RaidFilterOption SelectedDifficulty
    {
        get => _selectedDifficulty;
        set
        {
            if (!SetProperty(ref _selectedDifficulty, value)) return;
            Page = 1;
            if (ShowPagedFilters) _ = RefreshAsync();
            else if (IsPlayer) _ = LoadPlayerAsync();
        }
    }
    public RaidFilterOption SelectedRealm
    {
        get => _selectedRealm;
        set
        {
            if (!SetProperty(ref _selectedRealm, value)) return;
            Page = 1;
            if (ShowPagedFilters) _ = RefreshAsync();
        }
    }
    public RaidFilterOption SelectedRole
    {
        get => _selectedRole;
        set
        {
            if (!SetProperty(ref _selectedRole, value)) return;
            Page = 1;
            if (IsEncounter) _ = RefreshAsync();
        }
    }
    public RaidClassOption SelectedClass
    {
        get => _selectedClass;
        set
        {
            if (!SetProperty(ref _selectedClass, value)) return;
            Page = 1;
            if (IsEncounter) _ = RefreshAsync();
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value)) return;
            _ = SearchAsync(value);
        }
    }
    public bool HasSearchResults => SearchResults.Count > 0;

    public async Task InitializeAsync()
    {
        foreach (var group in RaidGroups)
        {
            _ = LoadRaidGroupImagesAsync(group);
        }
        await LoadLatestAsync();
    }

    private async Task RefreshAsync()
    {
        switch (Screen)
        {
            case RaidLogsScreen.Latest: await LoadLatestAsync(); break;
            case RaidLogsScreen.Encounter: await LoadEncounterAsync(); break;
            case RaidLogsScreen.Fight: await LoadFightAsync(); break;
            case RaidLogsScreen.Player: await LoadPlayerAsync(); break;
        }
    }

    private async Task LoadLatestAsync()
    {
        Screen = RaidLogsScreen.Latest;
        _currentPlayerGuid = 0;
        Title = "Последние логи";
        Subtitle = "Свежие убийства боссов PandaWoW";
        HeroImage = null;
        await RunLoadAsync(async token =>
        {
            var result = await _client.GetLatestAsync(
                Page, SelectedDifficulty.Id, SelectedRealm.Id, token);
            TotalPages = (int)Math.Ceiling(result.Total / 20d);
            Logs.Clear();
            foreach (var dto in result.Data ?? [])
            {
                var row = RaidLogRowViewModel.From(dto);
                Logs.Add(row);
                _ = LoadLogImagesAsync(row, dto, token);
            }
        });
    }

    private async Task OpenEncounterAsync(int encounterId)
    {
        _encounterId = encounterId;
        _currentPlayerGuid = 0;
        Page = 1;
        Screen = RaidLogsScreen.Encounter;
        if (SelectedDifficulty.Id == 0)
        {
            _selectedDifficulty = Difficulties.First(item => item.Id == 5);
            OnPropertyChanged(nameof(SelectedDifficulty));
        }
        if (SelectedRealm.Id == 0)
        {
            _selectedRealm = Realms.First(item => item.Id == 10);
            OnPropertyChanged(nameof(SelectedRealm));
        }
        await LoadEncounterAsync();
    }

    private async Task LoadEncounterAsync()
    {
        var boss = RaidLogsCatalog.FindBoss(_encounterId);
        Title = boss?.Name ?? $"Босс #{_encounterId}";
        Subtitle = boss?.RaidName ?? "Рейтинг игроков";
        if (boss is not null)
            HeroImage = await _images.LoadAsync($"/img/raids/{boss.MapId}.webp");
        await RunLoadAsync(async token =>
        {
            var result = await _client.GetEncounterAsync(
                _encounterId, Page, SelectedDifficulty.Id, SelectedRealm.Id,
                SelectedRole.Id, SelectedClass.ClassId, SelectedClass.SpecId,
                Metric.ToLowerInvariant(), "desc", token);
            TotalPages = (int)Math.Ceiling(result.Total / 20d);
            Rankings.Clear();
            var index = 0;
            foreach (var dto in result.Data ?? [])
            {
                var row = RaidRankingRowViewModel.From(
                    dto, ((Page - 1) * 20) + ++index, Metric);
                Rankings.Add(row);
                _ = LoadRankingImagesAsync(row, dto, token);
            }
        });
    }

    private Task OpenLogAsync(RaidLogRowViewModel row) =>
        OpenFightAsync(row.RealmId, row.LogId);

    private async Task OpenFightAsync(int realmId, int logId)
    {
        _currentRealmId = realmId;
        _encounterId = logId;
        Screen = RaidLogsScreen.Fight;
        await LoadFightAsync();
    }

    private async Task LoadFightAsync()
    {
        await RunLoadAsync(async token =>
        {
            var response = await _client.GetFightAsync(
                _currentRealmId, _encounterId, token);
            var data = response.Data
                ?? throw new InvalidDataException("Бой не найден.");
            var boss = RaidLogsCatalog.FindBoss(data.Fight.EncounterId);
            Title = boss?.Name ?? $"Бой #{data.Fight.LogId}";
            Subtitle =
                $"{boss?.RaidName} · {RaidLogsCatalog.DifficultyName(data.Fight.DifficultyId)}"
                + $" · {FormatDuration(data.Fight.FightDuration)}"
                + $" · смертей: {data.Fight.Deaths}";
            HeroImage = boss is null
                ? null
                : await _images.LoadAsync($"/img/raids/{boss.MapId}.webp", token);
            FightKilledAt = DateTimeOffset.FromUnixTimeSeconds(data.Fight.LogDate)
                .ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss");
            FightDuration = FormatDuration(data.Fight.FightDuration);
            FightDifficulty = RaidLogsCatalog.DifficultyName(data.Fight.DifficultyId);
            FightGroup = string.IsNullOrWhiteSpace(data.Fight.GuildName)
                ? "Случайная группа"
                : data.Fight.GuildName;
            FightAverageItemLevel = data.Players.Count == 0
                ? "—"
                : data.Players.Average(item => item.ItemLevel).ToString("0.0");
            FightWipes = data.Fight.Wipes.ToString();
            FightDeaths = data.Fight.Deaths.ToString();
            FightPlayers.Clear();
            var maximum = data.Players.Count == 0
                ? 1
                : Math.Max(
                    1,
                    data.Players.Max(item => Metric == "DPS" ? item.Dps : item.Hps));
            foreach (var dto in SortPlayers(data.Players))
            {
                var row = RaidFightPlayerRowViewModel.From(
                    dto, data.Fight.RealmId, data.Fight.Leader, Metric, maximum);
                FightPlayers.Add(row);
                _ = LoadFightPlayerImagesAsync(row, dto, token);
            }
        });
    }

    private async Task OpenPlayerAsync(int realmId, int playerGuid)
    {
        _currentRealmId = realmId;
        _currentPlayerGuid = playerGuid;
        Screen = RaidLogsScreen.Player;
        await LoadPlayerAsync();
    }

    private async Task SelectSearchResultAsync(RaidSearchResultViewModel row)
    {
        _searchCancellation?.Cancel();
        _searchText = string.Empty;
        OnPropertyChanged(nameof(SearchText));
        SearchResults.Clear();
        OnPropertyChanged(nameof(HasSearchResults));
        await OpenPlayerAsync(row.RealmId, row.PlayerGuid);
    }

    private async Task LoadPlayerAsync()
    {
        await RunLoadAsync(async token =>
        {
            var response = await _client.GetPlayerAsync(
                _currentRealmId, _currentPlayerGuid, token);
            var player = response.Data
                ?? throw new InvalidDataException("Игрок не найден.");
            _currentPlayerClass = player.PlayerClass;
            _selectedSpecId = RaidLogsCatalog.Classes
                .FirstOrDefault(item => item.ClassId == player.PlayerClass
                                        && item.SpecId is not null)?.SpecId ?? 0;
            Title = player.PlayerName;
            Subtitle =
                $"{RaidLogsCatalog.RealmName(_currentRealmId)} · "
                + (RaidLogsCatalog.Classes.FirstOrDefault(
                    item => item.ClassId == player.PlayerClass
                            && item.SpecId is null)?.Name ?? "Персонаж");
            HeroImage = await _images.LoadAsync(
                $"/img/specs/{player.PlayerClass}.webp", token);

            PlayerStats.Clear();
            foreach (var raid in RaidLogsCatalog.Bosses
                         .GroupBy(item => item.MapId)
                         .Select(group => group.First()))
            {
                var stats = await _client.GetPlayerStatsAsync(
                    _currentRealmId, _currentPlayerGuid,
                    SelectedDifficulty.Id == 0 ? 5 : SelectedDifficulty.Id,
                    Metric, _selectedSpecId, raid.MapId, token);
                foreach (var stat in stats.Data ?? [])
                {
                    var boss = RaidLogsCatalog.FindBoss(stat.EncounterId);
                    PlayerStats.Add(new RaidPlayerStatRowViewModel(
                        boss?.Name ?? $"Босс #{stat.EncounterId}",
                        raid.RaidName,
                        stat.Rank,
                        FormatAmount(stat.Highest),
                        stat.Kills,
                        stat.LogId,
                        _currentRealmId));
                }
            }

            PlayerLogs.Clear();
            var latest = await _client.GetPlayerLatestAsync(
                _currentRealmId, _currentPlayerGuid, 1, token);
            foreach (var dto in latest.Data ?? [])
            {
                var row = RaidLogRowViewModel.From(dto);
                PlayerLogs.Add(row);
                _ = LoadLogImagesAsync(row, dto, token);
            }
        });
    }

    private async Task LoadMorePlayerLogsAsync()
    {
        if (!IsPlayer) return;
        var page = (PlayerLogs.Count / 20) + 1;
        await RunLoadAsync(async token =>
        {
            var result = await _client.GetPlayerLatestAsync(
                _currentRealmId, _currentPlayerGuid, page, token);
            foreach (var dto in result.Data ?? [])
            {
                var row = RaidLogRowViewModel.From(dto);
                PlayerLogs.Add(row);
                _ = LoadLogImagesAsync(row, dto, token);
            }
        }, clearError: false);
    }

    private async Task ToggleMetricAsync()
    {
        _metric = Metric == "DPS" ? "HPS" : "DPS";
        OnPropertyChanged(nameof(Metric));
        if (IsFight)
        {
            var sorted = FightPlayers
                .OrderByDescending(item => Metric == "DPS" ? item.DpsValue : item.HpsValue)
                .ToList();
            var maximum = sorted.Count == 0
                ? 1
                : Math.Max(
                    1,
                    sorted.Max(item => Metric == "DPS" ? item.DpsValue : item.HpsValue));
            FightPlayers.Clear();
            foreach (var item in sorted)
            {
                item.UpdateMetric(Metric, maximum);
                FightPlayers.Add(item);
            }
            return;
        }
        await RefreshAsync();
    }

    private async Task GoBackAsync()
    {
        if (Screen == RaidLogsScreen.Fight && _currentPlayerGuid != 0)
        {
            await OpenPlayerAsync(_currentRealmId, _currentPlayerGuid);
            return;
        }
        Page = 1;
        await LoadLatestAsync();
    }

    private async Task ChangePageAsync(int delta)
    {
        Page = Math.Clamp(Page + delta, 1, TotalPages);
        await RefreshAsync();
    }

    private async Task SearchAsync(string text)
    {
        _searchCancellation?.Cancel();
        SearchResults.Clear();
        OnPropertyChanged(nameof(HasSearchResults));
        text = text.Trim();
        if (text.Length < 3) return;
        _searchCancellation = new CancellationTokenSource();
        var token = _searchCancellation.Token;
        try
        {
            await Task.Delay(500, token);
            var response = await _client.SearchPlayersAsync(text, token);
            foreach (var dto in (response.Data ?? []).Take(50))
            {
                var row = RaidSearchResultViewModel.From(dto);
                SearchResults.Add(row);
                _ = LoadSearchImageAsync(row, dto, token);
            }
            OnPropertyChanged(nameof(HasSearchResults));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            LauncherLog.Warning("RaidLogs", $"Player search failed: {error.Message}");
        }
    }

    private async Task RunLoadAsync(
        Func<CancellationToken, Task> action,
        bool clearError = true)
    {
        _loadCancellation?.Cancel();
        _loadCancellation = new CancellationTokenSource();
        var token = _loadCancellation.Token;
        if (clearError) ErrorText = string.Empty;
        IsBusy = true;
        try
        {
            await action(token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            ErrorText = "Не удалось загрузить логи. " + error.Message;
            LauncherLog.Error("RaidLogs", "Raid Logs request failed.", error);
        }
        finally
        {
            if (!token.IsCancellationRequested) IsBusy = false;
        }
    }

    private IEnumerable<RaidFightPlayerDto> SortPlayers(
        IEnumerable<RaidFightPlayerDto> players) =>
        Metric == "DPS"
            ? players.OrderByDescending(item => item.Dps)
            : players.OrderByDescending(item => item.Hps);

    private async Task LoadLogImagesAsync(
        RaidLogRowViewModel row,
        RaidLogSummaryDto dto,
        CancellationToken token) =>
        row.Icon = await _images.LoadAsync(
            $"/img/raids/bosses/{dto.Encounter.IconName}.webp", token);

    private async Task LoadRankingImagesAsync(
        RaidRankingRowViewModel row,
        RaidRankingEntryDto dto,
        CancellationToken token)
    {
        row.ClassIcon = await _images.LoadAsync(
            $"/img/specs/{dto.PlayerClass}.webp", token);
        row.SpecIcon = await _images.LoadAsync(
            $"/img/specs/{dto.PlayerClass}-{dto.SpecId}.webp", token);
    }

    private async Task LoadFightPlayerImagesAsync(
        RaidFightPlayerRowViewModel row,
        RaidFightPlayerDto dto,
        CancellationToken token)
    {
        row.ClassIcon = await _images.LoadAsync(
            $"/img/specs/{dto.PlayerClass}.webp", token);
        row.SpecIcon = await _images.LoadAsync(
            $"/img/specs/{dto.PlayerClass}-{dto.SpecId}.webp", token);
        row.RaceIcon = await _images.LoadAsync(
            $"/img/races/{dto.Race}-{dto.Gender}.webp", token);
        foreach (var talent in row.Talents)
        {
            if (talent.IconName is not null)
            {
                talent.Icon = await _images.LoadAsync(
                    $"https://db.pandawow.me/static/images/wow/icons/large/{talent.IconName}.jpg",
                    token);
            }
        }
        foreach (var trinket in row.Trinkets)
        {
            trinket.Icon = await _images.LoadAsync(
                $"https://db.pandawow.me/static/images/wow/icons/large/{trinket.IconName}.jpg",
                token);
        }
    }

    private async Task LoadSearchImageAsync(
        RaidSearchResultViewModel row,
        RaidPlayerSearchDto dto,
        CancellationToken token) =>
        row.Icon = await _images.LoadAsync(
            $"/img/specs/{dto.PlayerClass}.webp", token);

    private async Task LoadRaidGroupImagesAsync(RaidGroupViewModel group)
    {
        group.Cover = await _images.LoadAsync(
            $"/img/raids/{group.MapId}.webp");
        foreach (var boss in group.Bosses)
        {
            boss.Icon = await _images.LoadAsync(
                $"/img/raids/bosses/{boss.Info.Icon}.webp");
        }
    }

    private void NotifyPagination()
    {
        PreviousPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }

    internal static string FormatDuration(int seconds) =>
        TimeSpan.FromSeconds(seconds).ToString(
            seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss");

    internal static string FormatAmount(long value) =>
        Math.Abs(value) switch
        {
            >= 1_000_000 => $"{value / 1_000_000d:0.##}M",
            >= 1_000 => $"{value / 1_000d:0.#}K",
            _ => value.ToString("N0")
        };
}

public enum RaidLogsScreen { Latest, Encounter, Fight, Player }

public sealed class RaidGroupViewModel(
    int mapId,
    string name,
    IReadOnlyList<RaidBossItemViewModel> bosses) : ViewModelBase
{
    private Bitmap? _cover;
    public int MapId { get; } = mapId;
    public string Name { get; } = name;
    public IReadOnlyList<RaidBossItemViewModel> Bosses { get; } = bosses;
    public Bitmap? Cover
    {
        get => _cover;
        set => SetProperty(ref _cover, value);
    }
}

public sealed class RaidBossItemViewModel(RaidBossInfo info) : ViewModelBase
{
    private Bitmap? _icon;
    public RaidBossInfo Info { get; } = info;
    public string Name => Info.Name;
    public Bitmap? Icon
    {
        get => _icon;
        set => SetProperty(ref _icon, value);
    }
}

public sealed class RaidLogRowViewModel : ViewModelBase
{
    private Bitmap? _icon;
    public required int LogId { get; init; }
    public required int RealmId { get; init; }
    public required string Boss { get; init; }
    public required string Date { get; init; }
    public required string Difficulty { get; init; }
    public required string Guild { get; init; }
    public required string Duration { get; init; }
    public required string Realm { get; init; }
    public Bitmap? Icon { get => _icon; set => SetProperty(ref _icon, value); }
    public bool HasIcon => Icon is not null;

    public static RaidLogRowViewModel From(RaidLogSummaryDto dto) => new()
    {
        LogId = dto.LogId,
        RealmId = dto.RealmId,
        Boss = string.IsNullOrWhiteSpace(dto.Encounter.NameRu)
            ? dto.Encounter.Name : dto.Encounter.NameRu,
        Date = DateTimeOffset.FromUnixTimeSeconds(dto.LogDate)
            .ToLocalTime().ToString("dd.MM.yyyy HH:mm"),
        Difficulty = RaidLogsCatalog.DifficultyName(dto.DifficultyId),
        Guild = string.IsNullOrWhiteSpace(dto.GuildName) ? "Случайная группа" : dto.GuildName,
        Duration = RaidLogsWindowViewModel.FormatDuration(dto.FightDuration),
        Realm = RaidLogsCatalog.RealmName(dto.RealmId)
    };
}

public sealed class RaidRankingRowViewModel : ViewModelBase
{
    private Bitmap? _classIcon;
    private Bitmap? _specIcon;
    public required int LogId { get; init; }
    public required int RealmId { get; init; }
    public required string Rank { get; init; }
    public required string PlayerName { get; init; }
    public required string Value { get; init; }
    public required string ItemLevel { get; init; }
    public required string Duration { get; init; }
    public required string ClassColor { get; init; }
    public Bitmap? ClassIcon { get => _classIcon; set => SetProperty(ref _classIcon, value); }
    public Bitmap? SpecIcon { get => _specIcon; set => SetProperty(ref _specIcon, value); }

    public static RaidRankingRowViewModel From(
        RaidRankingEntryDto dto, int rank, string metric) => new()
    {
        LogId = dto.LogId, RealmId = dto.RealmId, Rank = $"#{rank}",
        PlayerName = dto.PlayerName,
        Value = RaidLogsWindowViewModel.FormatAmount(metric == "DPS" ? dto.Dps : dto.Hps),
        ItemLevel = dto.ItemLevel.ToString(),
        Duration = RaidLogsWindowViewModel.FormatDuration(dto.FightDuration),
        ClassColor = RaidLogsCatalog.ClassColor(dto.PlayerClass)
    };
}

public sealed class RaidFightPlayerRowViewModel : ViewModelBase
{
    private Bitmap? _raceIcon;
    private Bitmap? _classIcon;
    private Bitmap? _specIcon;
    private string _value = string.Empty;
    private string _rank = string.Empty;
    private double _barPercent;
    public required int RealmId { get; init; }
    public required int PlayerGuid { get; init; }
    public required string PlayerName { get; init; }
    public required string ItemLevel { get; init; }
    public required string Details { get; init; }
    public required string ClassColor { get; init; }
    public required long DpsValue { get; init; }
    public required long HpsValue { get; init; }
    public required long DamageDone { get; init; }
    public required long HealingDone { get; init; }
    public required int RankDps { get; init; }
    public required int RankHps { get; init; }
    public ObservableCollection<RaidAbilityIconViewModel> Talents { get; } = [];
    public ObservableCollection<RaidAbilityIconViewModel> Trinkets { get; } = [];
    public Bitmap? RaceIcon { get => _raceIcon; set => SetProperty(ref _raceIcon, value); }
    public Bitmap? ClassIcon { get => _classIcon; set => SetProperty(ref _classIcon, value); }
    public Bitmap? SpecIcon { get => _specIcon; set => SetProperty(ref _specIcon, value); }
    public string Value { get => _value; private set => SetProperty(ref _value, value); }
    public string Rank { get => _rank; private set => SetProperty(ref _rank, value); }
    public double BarPercent { get => _barPercent; private set => SetProperty(ref _barPercent, value); }

    public void UpdateMetric(string metric, long maximum)
    {
        var perSecond = metric == "DPS" ? DpsValue : HpsValue;
        var total = metric == "DPS" ? DamageDone : HealingDone;
        Value = $"{RaidLogsWindowViewModel.FormatAmount(total)}"
                + $" ({RaidLogsWindowViewModel.FormatAmount(perSecond)})";
        Rank = $"#{(metric == "DPS" ? RankDps : RankHps)}";
        BarPercent = Math.Clamp(perSecond * 100d / Math.Max(1, maximum), 0, 100);
    }

    public static RaidFightPlayerRowViewModel From(
        RaidFightPlayerDto dto,
        int realmId,
        int leader,
        string metric,
        long maximum)
    {
        var row = new RaidFightPlayerRowViewModel
        {
            RealmId = realmId, PlayerGuid = dto.PlayerGuid,
            PlayerName = (dto.PlayerGuid == leader ? "♛ " : "") + dto.PlayerName,
            ItemLevel = $"ilvl {dto.ItemLevel}",
            Details = $"Урон {RaidLogsWindowViewModel.FormatAmount(dto.DamageDone)}"
                      + $" · Лечение {RaidLogsWindowViewModel.FormatAmount(dto.HealingDone + dto.AbsorbDone)}"
                      + $" · Получено {RaidLogsWindowViewModel.FormatAmount(dto.DamageTaken)}",
            ClassColor = RaidLogsCatalog.ClassColor(dto.PlayerClass),
            DpsValue = dto.Dps,
            HpsValue = dto.Hps,
            DamageDone = dto.DamageDone,
            HealingDone = dto.HealingDone + dto.AbsorbDone,
            RankDps = dto.RankDPS,
            RankHps = dto.RankHPS
        };
        foreach (var text in dto.Talents.Split(
                     ' ',
                     StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(text, out var spellId))
            {
                row.Talents.Add(new RaidAbilityIconViewModel(
                    spellId,
                    RaidTalentIcons.Get(spellId),
                    $"Талант #{spellId}"));
            }
        }
        foreach (var item in dto.Trinkets.Take(2))
        {
            row.Trinkets.Add(new RaidAbilityIconViewModel(
                item.Id,
                item.Icon,
                $"Аксессуар #{item.Id}"));
        }
        row.UpdateMetric(metric, maximum);
        return row;
    }
}

public sealed class RaidAbilityIconViewModel(
    int id,
    string? iconName,
    string tooltip) : ViewModelBase
{
    private Bitmap? _icon;
    public int Id { get; } = id;
    public string? IconName { get; } = iconName;
    public string Tooltip { get; } = tooltip;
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

public sealed record RaidPlayerStatRowViewModel(
    string Boss, string Raid, int Rank, string Value, int Kills,
    int LogId, int RealmId);

public sealed class RaidSearchResultViewModel : ViewModelBase
{
    private Bitmap? _icon;
    public required int RealmId { get; init; }
    public required int PlayerGuid { get; init; }
    public required string PlayerName { get; init; }
    public required string Realm { get; init; }
    public required string ClassColor { get; init; }
    public Bitmap? Icon { get => _icon; set => SetProperty(ref _icon, value); }
    public static RaidSearchResultViewModel From(RaidPlayerSearchDto dto) => new()
    {
        RealmId = dto.RealmId, PlayerGuid = dto.PlayerGuid,
        PlayerName = dto.PlayerName,
        Realm = RaidLogsCatalog.RealmName(dto.RealmId),
        ClassColor = RaidLogsCatalog.ClassColor(dto.PlayerClass)
    };
}

public sealed class AsyncRelayCommandWithParameter<T>(
    Func<T, Task> execute,
    Predicate<T>? canExecute = null) : System.Windows.Input.ICommand
{
    private bool _isExecuting;
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) =>
        !_isExecuting && parameter is T value && (canExecute?.Invoke(value) ?? true);
    public async void Execute(object? parameter)
    {
        if (parameter is not T value || !CanExecute(value)) return;
        _isExecuting = true;
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        try { await execute(value); }
        catch (Exception error)
        {
            LauncherLog.Error("Command", "Parameterized command failed.", error);
        }
        finally
        {
            _isExecuting = false;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
