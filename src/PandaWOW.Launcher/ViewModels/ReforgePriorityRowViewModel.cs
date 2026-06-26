using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.Reforge;

namespace PandaWOW.Launcher.ViewModels;

public sealed class ReforgePriorityRowViewModel : ViewModelBase
{
  private readonly ReforgeCharacterInput _input;
  private readonly BridgeCharacterStats? _stats;
  private readonly Action _onChanged;
  private int _rank;

  public ReforgePriorityRowViewModel(
    ReforgePriorityEntry entry,
    int rank,
    ReforgeCharacterInput input,
    BridgeCharacterStats? stats,
    Action onChanged)
  {
    Entry = entry;
    _rank = rank;
    _input = input;
    _stats = stats;
    _onChanged = onChanged;
    StatOptions = ReforgeStatOption.AllFor(_input);
    ReforgeCapOptions.SyncCapValue(Entry, _input, _stats);
  }

  public ReforgePriorityEntry Entry { get; }

  public int Rank
  {
    get => _rank;
    set => SetProperty(ref _rank, value);
  }

  public IReadOnlyList<ReforgeStatOption> StatOptions { get; }
  public static IReadOnlyList<ReforgeCapOption> CapOptions => ReforgeCapOptions.Modes;

  public ReforgeStatOption? SelectedStat
  {
    get => StatOptions.FirstOrDefault(option => option.Id == Entry.Stat);
    set
    {
      if (value is null || value.Id == Entry.Stat) return;
      Entry.Stat = value.Id;
      NotifyPriorityChanged();
    }
  }

  public ReforgeCapOption? SelectedCapMode
  {
    get => CapOptions.FirstOrDefault(option => option.Id == ReforgeCapOptions.ResolveMode(Entry));
    set
    {
      if (value is null || value.Id == ReforgeCapOptions.ResolveMode(Entry)) return;
      ReforgeCapOptions.ApplyMode(Entry, value.Id);
      ReforgeCapOptions.SyncCapValue(Entry, _input, _stats);
      NotifyPriorityChanged();
    }
  }

  public bool ShowCapValue => Entry.Capped;

  public bool IsCapValueReadOnly =>
    Entry.Capped && Entry.Preset is > ReforgeCapPresets.Manual;

  public string CapPresetLabel =>
    IsCapValueReadOnly ? ReforgeCapOptions.FormatCapPresetLabel(Entry) : string.Empty;

  public bool ShowCombinedHitHint =>
    Entry.Stat == (int)ReforgeStat.Hit
    && ReforgeStatDisplay.HasExpertiseToHitConversion(_input);

  public string CombinedHitHint =>
    ShowCombinedHitHint
      ? ReforgeStatDisplay.FormatCombinedHitHint(_input, _stats)
      : string.Empty;

  public string CapValueText
  {
    get => Entry.Value?.ToString() ?? string.Empty;
    set
    {
      if (IsCapValueReadOnly) return;

      if (!int.TryParse(value, out var parsed))
      {
        if (string.IsNullOrWhiteSpace(value))
        {
          if (Entry.Value is null) return;
          Entry.Value = null;
          NotifyPriorityChanged();
        }

        return;
      }

      if (Entry.Value == parsed) return;
      Entry.Value = parsed;
      Entry.Capped = true;
      Entry.Preset = ReforgeCapPresets.Manual;
      NotifyPriorityChanged();
    }
  }

  public string SummaryText => ReforgeCapOptions.FormatRow(Entry, _input, _stats);

  public void Refresh()
  {
    ReforgeCapOptions.SyncCapValue(Entry, _input, _stats);
    OnPropertyChanged(nameof(SelectedStat));
    OnPropertyChanged(nameof(SelectedCapMode));
    OnPropertyChanged(nameof(ShowCapValue));
    OnPropertyChanged(nameof(IsCapValueReadOnly));
    OnPropertyChanged(nameof(CapPresetLabel));
    OnPropertyChanged(nameof(CapValueText));
    OnPropertyChanged(nameof(ShowCombinedHitHint));
    OnPropertyChanged(nameof(CombinedHitHint));
    OnPropertyChanged(nameof(SummaryText));
  }

  private void NotifyPriorityChanged()
  {
    OnPropertyChanged(nameof(SelectedStat));
    OnPropertyChanged(nameof(SelectedCapMode));
    OnPropertyChanged(nameof(ShowCapValue));
    OnPropertyChanged(nameof(IsCapValueReadOnly));
    OnPropertyChanged(nameof(CapPresetLabel));
    OnPropertyChanged(nameof(CapValueText));
    OnPropertyChanged(nameof(ShowCombinedHitHint));
    OnPropertyChanged(nameof(CombinedHitHint));
    OnPropertyChanged(nameof(SummaryText));
    _onChanged();
  }
}
