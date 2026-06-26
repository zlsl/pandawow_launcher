using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.Reforge;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.ViewModels;

public sealed class ReforgeWindowViewModel : ViewModelBase
{
  private readonly BridgeCharacterDetail _character;
  private readonly Dictionary<int, BridgeItemRecord> _equipmentBySlot;
  private readonly ItemIconService _itemIconService;
  private readonly ReforgeCustomPresetStore _customPresetStore;
  private readonly List<ReforgePriorityEntry> _priorityEntries = [];
  private ReforgeCharacterInput _input;
  private ReforgeProfile _profile;
  private ReforgePlan? _plan;
  private ReforgePresetOption? _selectedPreset;
  private string _presetEditorName = string.Empty;
  private string _statusText = string.Empty;
  private bool _isLoadingPriority;

  private ObservableCollection<ReforgeSlotRowViewModel> _slots = [];
  private int _resultsRevision;

  public ReforgeWindowViewModel(
    BridgeCharacterDetail character,
    ItemIconService itemIconService,
    ReforgeCustomPresetStore customPresetStore)
  {
    _character = character;
    _itemIconService = itemIconService;
    _customPresetStore = customPresetStore;
    _equipmentBySlot = character.Equipment
      .Select(item => new { Slot = item.EquipSlot ?? item.Slot, Item = item })
      .Where(entry => entry.Slot is > 0)
      .GroupBy(entry => entry.Slot!.Value)
      .ToDictionary(group => group.Key, group => group.First().Item);

    _input = ReforgeInputBuilder.Build(character);
    _profile = ReforgePresets.BuildDefaultProfile(
      character.ClassToken,
      character.SpecializationName,
      _input,
      character.Stats,
      character.SpecializationIndex);
    PresetOptions = [];
    PriorityRows = [];
    _slots = [];
    ComputeCommand = new RelayCommand(_ => Compute(), _ => true);
    AddPriorityCommand = new RelayCommand(_ => AddPriorityRow(), _ => true);
    ResetPresetCommand = new RelayCommand(_ => ResetToPreset(), _ => CanResetPreset);
    SavePresetCommand = new RelayCommand(_ => SavePreset(), _ => CanSavePreset);
    SavePresetAsCommand = new RelayCommand(_ => SavePresetAs(), _ => CanSavePresetAs);
    DeletePresetCommand = new RelayCommand(_ => DeletePreset(), _ => CanDeletePreset);
    MovePriorityUpCommand = new RelayCommand(MovePriorityUp, CanMovePriority);
    MovePriorityDownCommand = new RelayCommand(MovePriorityDown, CanMovePriority);
    RemovePriorityCommand = new RelayCommand(RemovePriority, CanRemovePriority);

    ReloadPresetOptions();
    var defaultPresetName = ReforgePresets.ResolvePresetName(
      character.ClassToken,
      character.SpecializationIndex,
      character.SpecializationName);
    var initialPreset = PresetOptions.FirstOrDefault(
      option => !string.IsNullOrWhiteSpace(defaultPresetName)
                && option.Name.Equals(defaultPresetName, StringComparison.OrdinalIgnoreCase)
                && !option.IsCustom)
      ?? PresetOptions.FirstOrDefault();
    if (initialPreset is not null)
    {
      SelectedPreset = initialPreset;
    }
    else
    {
      _priorityEntries.AddRange(_profile.Priority);
      RebuildPriorityRows();
      try
      {
        Compute();
      }
      catch (Exception error)
      {
        StatusText = $"Ошибка расчёта: {error.Message}";
      }
    }
  }

  public string CharacterTitle => $"{_character.Name} · {_character.Realm}";
  public string ClassSubtitle =>
    $"{_character.ClassName ?? "Класс"} · {_character.SpecializationName ?? "Специализация"} · ур. {_character.Level ?? 0}";
  public ObservableCollection<ReforgePresetOption> PresetOptions { get; }
  public ObservableCollection<ReforgePriorityRowViewModel> PriorityRows { get; }
  public ObservableCollection<ReforgeSlotRowViewModel> Slots
  {
    get => _slots;
    private set
    {
      _slots = value;
      OnPropertyChanged(nameof(Slots));
    }
  }

  public int ResultsRevision
  {
    get => _resultsRevision;
    private set => SetProperty(ref _resultsRevision, value);
  }

  public RelayCommand ComputeCommand { get; }
  public RelayCommand AddPriorityCommand { get; }
  public RelayCommand ResetPresetCommand { get; }
  public RelayCommand SavePresetCommand { get; }
  public RelayCommand SavePresetAsCommand { get; }
  public RelayCommand DeletePresetCommand { get; }
  public RelayCommand MovePriorityUpCommand { get; }
  public RelayCommand MovePriorityDownCommand { get; }
  public RelayCommand RemovePriorityCommand { get; }

  public ReforgePresetOption? SelectedPreset
  {
    get => _selectedPreset;
    set
    {
      if (!SetProperty(ref _selectedPreset, value) || value is null) return;
      PresetEditorName = value.Name;
      LoadPresetPriority(value);
    }
  }

  public string PresetEditorName
  {
    get => _presetEditorName;
    set
    {
      if (!SetProperty(ref _presetEditorName, value)) return;
      NotifyPresetCommandsChanged();
    }
  }

  public string StatusText
  {
    get => _statusText;
    private set => SetProperty(ref _statusText, value);
  }

  public string SummaryText => _plan?.StatsDeltaText ?? "—";
  public string ScoreDeltaText => _plan is null ? "—" : $"Δ score: {_plan.ScoreDelta:F0}";
  public bool HasItemStats => _input.Items.Any(
    item => item.Stats is { Length: > 0 } stats && stats.Any(value => value > 0));
  public bool ShowMissingDataHint => !HasItemStats;
  public bool CanResetPreset =>
    SelectedPreset is not null && IsPriorityCustomized;
  public bool CanSavePreset =>
    SelectedPreset?.IsCustom == true
    && !string.IsNullOrWhiteSpace(PresetEditorName)
    && (IsPriorityCustomized
        || !PresetEditorName.Trim().Equals(SelectedPreset.Name, StringComparison.OrdinalIgnoreCase));
  public bool CanSavePresetAs => !string.IsNullOrWhiteSpace(PresetEditorName);
  public bool CanDeletePreset => SelectedPreset?.IsCustom == true;
  public bool IsPriorityCustomized =>
    SelectedPreset is not null
    && !PriorityListsEqual(
      _priorityEntries,
      ReforgePresets.GetPresetPriority(
        _character.ClassToken,
        SelectedPreset.Name,
        _customPresetStore));
  public string HintText =>
    "Рекомендации носят ориентировочный характер. Примените перековку у кузнеца в игре.";

  private void ReloadPresetOptions()
  {
    PresetOptions.Clear();
    foreach (var option in ReforgePresets.GetPresetOptions(
               _character.ClassToken,
               _character.SpecializationName,
               _character.SpecializationIndex,
               _customPresetStore))
    {
      PresetOptions.Add(option);
    }
  }

  private void LoadPresetPriority(ReforgePresetOption option)
  {
    _priorityEntries.Clear();
    _priorityEntries.AddRange(
      ReforgePresets.GetPresetPriority(
        _character.ClassToken,
        option.Name,
        _customPresetStore));
    ReforgeCapOptions.SyncAllCapValues(_priorityEntries, _input, _character.Stats);
    RebuildPriorityRows();
    ApplyProfileFromPriority();
    Compute();
  }

  private void ResetToPreset()
  {
    if (SelectedPreset is null) return;
    LoadPresetPriority(SelectedPreset);
  }

  private void SavePreset()
  {
    if (SelectedPreset is not { IsCustom: true } option) return;
    var name = PresetEditorName.Trim();
    if (string.IsNullOrWhiteSpace(name)) return;

    if (!name.Equals(option.Name, StringComparison.OrdinalIgnoreCase))
    {
      _customPresetStore.Rename(_character.ClassToken, option.Name, name);
    }

    _customPresetStore.Set(_character.ClassToken, name, _priorityEntries);
    ReloadPresetOptions();
    SelectedPreset = PresetOptions.FirstOrDefault(
      preset => preset.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                && preset.IsCustom)
      ?? SelectedPreset;
    NotifyPresetCommandsChanged();
  }

  private void SavePresetAs()
  {
    var name = PresetEditorName.Trim();
    if (string.IsNullOrWhiteSpace(name)) return;

    _customPresetStore.Set(_character.ClassToken, name, _priorityEntries);
    ReloadPresetOptions();
    SelectedPreset = PresetOptions.FirstOrDefault(
      preset => preset.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                && preset.IsCustom);
    NotifyPresetCommandsChanged();
  }

  private void DeletePreset()
  {
    if (SelectedPreset is not { IsCustom: true } option) return;
    _customPresetStore.Delete(_character.ClassToken, option.Name);
    ReloadPresetOptions();
    SelectedPreset = PresetOptions.FirstOrDefault();
    if (SelectedPreset is null)
    {
      _priorityEntries.Clear();
      _priorityEntries.AddRange(_profile.Priority);
      RebuildPriorityRows();
      ApplyProfileFromPriority();
      Compute();
    }

    NotifyPresetCommandsChanged();
  }

  private void AddPriorityRow()
  {
    _priorityEntries.Add(new ReforgePriorityEntry
    {
      Stat = (int)ReforgeStat.Mastery
    });
    RebuildPriorityRows();
    ApplyProfileFromPriority();
    Compute();
  }

  private void MovePriorityUp(object? parameter)
  {
    if (parameter is not ReforgePriorityRowViewModel row) return;
    var index = PriorityRows.IndexOf(row);
    if (index <= 0) return;

    (_priorityEntries[index], _priorityEntries[index - 1]) =
      (_priorityEntries[index - 1], _priorityEntries[index]);
    RebuildPriorityRows();
    ApplyProfileFromPriority();
    Compute();
  }

  private void MovePriorityDown(object? parameter)
  {
    if (parameter is not ReforgePriorityRowViewModel row) return;
    var index = PriorityRows.IndexOf(row);
    if (index < 0 || index >= _priorityEntries.Count - 1) return;

    (_priorityEntries[index], _priorityEntries[index + 1]) =
      (_priorityEntries[index + 1], _priorityEntries[index]);
    RebuildPriorityRows();
    ApplyProfileFromPriority();
    Compute();
  }

  private void RemovePriority(object? parameter)
  {
    if (parameter is not ReforgePriorityRowViewModel row) return;
    var index = PriorityRows.IndexOf(row);
    if (index < 0 || _priorityEntries.Count <= 1) return;

    _priorityEntries.RemoveAt(index);
    RebuildPriorityRows();
    ApplyProfileFromPriority();
    Compute();
  }

  private bool CanMovePriority(object? parameter)
  {
    if (parameter is not ReforgePriorityRowViewModel row) return false;
    return PriorityRows.IndexOf(row) >= 0;
  }

  private bool CanRemovePriority(object? parameter)
  {
    if (parameter is not ReforgePriorityRowViewModel row) return false;
    return PriorityRows.IndexOf(row) >= 0 && _priorityEntries.Count > 1;
  }

  private void RebuildPriorityRows()
  {
    _isLoadingPriority = true;
    try
    {
      PriorityRows.Clear();
      for (var index = 0; index < _priorityEntries.Count; index++)
      {
        PriorityRows.Add(new ReforgePriorityRowViewModel(
          _priorityEntries[index],
          index + 1,
          _input,
          _character.Stats,
          OnPriorityRowChanged));
      }
    }
    finally
    {
      _isLoadingPriority = false;
    }

    NotifyPresetCommandsChanged();
    MovePriorityUpCommand.NotifyCanExecuteChanged();
    MovePriorityDownCommand.NotifyCanExecuteChanged();
    RemovePriorityCommand.NotifyCanExecuteChanged();
  }

  private void OnPriorityRowChanged()
  {
    if (_isLoadingPriority) return;
    ApplyProfileFromPriority();
    foreach (var row in PriorityRows)
    {
      row.Refresh();
    }

    NotifyPresetCommandsChanged();
    Compute();
  }

  private void NotifyPresetCommandsChanged()
  {
    OnPropertyChanged(nameof(IsPriorityCustomized));
    OnPropertyChanged(nameof(CanResetPreset));
    OnPropertyChanged(nameof(CanSavePreset));
    OnPropertyChanged(nameof(CanSavePresetAs));
    OnPropertyChanged(nameof(CanDeletePreset));
    ResetPresetCommand.NotifyCanExecuteChanged();
    SavePresetCommand.NotifyCanExecuteChanged();
    SavePresetAsCommand.NotifyCanExecuteChanged();
    DeletePresetCommand.NotifyCanExecuteChanged();
  }

  private void ApplyProfileFromPriority()
  {
    ReforgeCapOptions.SyncAllCapValues(_priorityEntries, _input, _character.Stats);
    _profile = ReforgePresets.BuildProfileFromPriority(
      _priorityEntries,
      _input,
      _character.Stats);
  }

  private static bool PriorityListsEqual(
    IReadOnlyList<ReforgePriorityEntry> left,
    IReadOnlyList<ReforgePriorityEntry> right)
  {
    if (left.Count != right.Count) return false;

    for (var index = 0; index < left.Count; index++)
    {
      var a = left[index];
      var b = right[index];
      if (a.Stat != b.Stat
          || a.Capped != b.Capped
          || a.Preset != b.Preset
          || a.Value != b.Value)
      {
        return false;
      }
    }

    return true;
  }

  private void Compute()
  {
    ApplyProfileFromPriority();
    foreach (var row in PriorityRows)
    {
      row.Refresh();
    }

    try
    {
      _plan = ReforgeEngine.Compute(_input, _profile, ReforgeInputBuilder.SlotNames);
      var nextSlots = new ObservableCollection<ReforgeSlotRowViewModel>();
      foreach (var slot in _plan.Slots)
      {
        _equipmentBySlot.TryGetValue(slot.Slot, out var item);
        nextSlots.Add(new ReforgeSlotRowViewModel(slot, item, _itemIconService));
      }

      Slots = nextSlots;
      ResultsRevision++;
      StatusText = _plan.ErrorMessage ?? string.Empty;
    }
    catch (Exception error)
    {
      _plan = null;
      Slots = [];
      ResultsRevision++;
      StatusText = $"Ошибка расчёта: {error.Message}";
      Diagnostics.LauncherLog.Error("Reforge", "Compute failed.", error);
    }

    OnPropertyChanged(nameof(SummaryText));
    OnPropertyChanged(nameof(ScoreDeltaText));
    OnPropertyChanged(nameof(ShowMissingDataHint));
    ComputeCommand.NotifyCanExecuteChanged();
  }
}

public sealed class ReforgeSlotRowViewModel : ViewModelBase
{
  private static readonly IBrush KeepBrush = new SolidColorBrush(Color.Parse("#55DF8A"));
  private static readonly IBrush ChangeBrush = new SolidColorBrush(Color.Parse("#FF5C5C"));
  private Bitmap? _icon;

  public ReforgeSlotRowViewModel(
    ReforgeSlotResult slot,
    BridgeItemRecord? item,
    ItemIconService itemIconService)
  {
    SlotName = slot.SlotName;
    ItemName = slot.ItemName ?? "—";
    CurrentText = FormatReforge(slot.CurrentSrc, slot.CurrentDst, slot.Amount, "Сейчас: ");
    SuggestedText = slot.Changed
      ? FormatReforge(slot.SuggestedSrc, slot.SuggestedDst, slot.Amount, "Нужно: ")
      : string.Empty;
    HasSuggestion = slot.Changed;
    HasCurrentReforge = slot.CurrentSrc is not null && slot.CurrentDst is not null;
    ItemQualityColor = ResolveQualityColor(item?.Quality);
    _ = LoadIconAsync(itemIconService, item);
  }

  public string SlotName { get; }
  public string ItemName { get; }
  public string CurrentText { get; }
  public string SuggestedText { get; }
  public bool HasSuggestion { get; }
  public bool HasCurrentReforge { get; }
  public IBrush ItemQualityColor { get; }
  public IBrush StatusBrush => HasSuggestion ? ChangeBrush : KeepBrush;
  public string StatusToolTip => HasSuggestion ? "Рекомендуется изменить" : "Оставить как есть";

  public Bitmap? Icon
  {
    get => _icon;
    private set
    {
      if (SetProperty(ref _icon, value))
      {
        OnPropertyChanged(nameof(HasIcon));
      }
    }
  }

  public bool HasIcon => Icon is not null;

  private async Task LoadIconAsync(ItemIconService itemIconService, BridgeItemRecord? item)
  {
    var texture = item?.TextureName;
    Icon = await itemIconService.LoadAsync(texture);
  }

  private static string FormatReforge(int? src, int? dst, int amount, string prefix)
  {
    if (src is null || dst is null) return $"{prefix}—";
    var source = ReforgeStatExtensions.ToRussianName(ReforgeStatExtensions.FromIndex(src.Value));
    var destination = ReforgeStatExtensions.ToRussianName(ReforgeStatExtensions.FromIndex(dst.Value));
    return amount > 0
      ? $"{prefix}{source} → {destination} (−{amount} / +{amount})"
      : $"{prefix}{source} → {destination}";
  }

  private static IBrush ResolveQualityColor(int? quality) => new SolidColorBrush(
    Color.Parse(quality switch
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
    }));
}
