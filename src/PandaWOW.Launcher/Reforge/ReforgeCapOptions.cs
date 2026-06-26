using PandaWOW.Launcher.Bridge;

namespace PandaWOW.Launcher.Reforge;

public sealed record ReforgeCapOption(int Id, string Name);

public static class ReforgeCapOptions
{
  public const int NoCap = 0;
  public const int ManualCap = ReforgeCapPresets.Manual;

  public static IReadOnlyList<ReforgeCapOption> Modes { get; } =
  [
    new(NoCap, "Без капа"),
    new(ReforgeCapPresets.MeleeHitCap, "Меткость (мили)"),
    new(ReforgeCapPresets.SpellHitCap, "Меткость (заклинания)"),
    new(ReforgeCapPresets.MeleeDwHitCap, "Меткость (ДВ мили)"),
    new(ReforgeCapPresets.ExpertiseSoftCap, "Мастерство (мягкий)"),
    new(ReforgeCapPresets.ExpertiseHardCap, "Мастерство (жёсткий)"),
    new(ManualCap, "Фикс. рейтинг")
  ];

  public static int ResolveMode(ReforgePriorityEntry entry)
  {
    if (!entry.Capped) return NoCap;
    if (entry.Preset is > ManualCap) return entry.Preset.Value;
    if (entry.Value is > 0) return ManualCap;
    return ManualCap;
  }

  public static void ApplyMode(ReforgePriorityEntry entry, int mode)
  {
    if (mode == NoCap)
    {
      entry.Capped = false;
      entry.Preset = null;
      entry.Value = null;
      return;
    }

    entry.Capped = true;
    entry.Preset = mode == ManualCap ? ManualCap : mode;
    if (mode != ManualCap)
    {
      entry.Value = null;
    }
  }

  public static void SyncCapValue(
    ReforgePriorityEntry entry,
    ReforgeCharacterInput input,
    BridgeCharacterStats? stats)
  {
    if (!entry.Capped)
    {
      entry.Value = null;
      return;
    }

    if (entry.Preset is > ManualCap)
    {
      entry.Value = ReforgeCapPresets.ResolveCapValue(entry.Preset.Value, input, stats);
    }
  }

  public static void SyncAllCapValues(
    IEnumerable<ReforgePriorityEntry> priority,
    ReforgeCharacterInput input,
    BridgeCharacterStats? stats)
  {
    foreach (var entry in priority)
    {
      SyncCapValue(entry, input, stats);
    }
  }

  public static string FormatCapPresetLabel(ReforgePriorityEntry entry) =>
    entry.Preset is > ManualCap
      ? Modes.FirstOrDefault(option => option.Id == entry.Preset)?.Name ?? "Кап"
      : string.Empty;

  public static string FormatCap(
    ReforgePriorityEntry entry,
    ReforgeCharacterInput input,
    BridgeCharacterStats? stats)
  {
    if (!entry.Capped) return string.Empty;

    if (entry.Preset is > ManualCap)
    {
      var name = Modes.FirstOrDefault(option => option.Id == entry.Preset)?.Name ?? "Кап";
      var value = ReforgeCapPresets.ResolveCapValue(entry.Preset.Value, input, stats);
      return value > 0 ? $"{name} ≥ {value}" : name;
    }

    return entry.Value is > 0 ? $"≥ {entry.Value}" : "Фикс. рейтинг";
  }

  public static string FormatRow(
    ReforgePriorityEntry entry,
    ReforgeCharacterInput input,
    BridgeCharacterStats? stats)
  {
    var statName = ReforgeStatDisplay.GetStatDisplayName(entry.Stat, input);
    var capText = FormatCap(entry, input, stats);
    return string.IsNullOrWhiteSpace(capText) ? statName : $"{statName} · {capText}";
  }
}
