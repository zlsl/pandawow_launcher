using PandaWOW.Launcher.Bridge;

namespace PandaWOW.Launcher.Reforge;

public static class ReforgeInputBuilder
{
  private static readonly int[] EquipmentSlotOrder =
  [
    1, 2, 3, 15, 5, 4, 19, 9,
    10, 6, 7, 8, 11, 12, 13, 14,
    16, 17, 18
  ];

  public static readonly IReadOnlyDictionary<int, string> SlotNames =
    new Dictionary<int, string>
    {
      [1] = "Голова",
      [2] = "Шея",
      [3] = "Плечи",
      [4] = "Рубашка",
      [5] = "Грудь",
      [6] = "Пояс",
      [7] = "Ноги",
      [8] = "Ступни",
      [9] = "Запястья",
      [10] = "Кисти рук",
      [11] = "Кольцо 1",
      [12] = "Кольцо 2",
      [13] = "Аксессуар 1",
      [14] = "Аксессуар 2",
      [15] = "Спина",
      [16] = "Правая рука",
      [17] = "Левая рука",
      [18] = "Дальний бой",
      [19] = "Гербовая накидка"
    };

  public static ReforgeCharacterInput Build(BridgeCharacterDetail character)
  {
    var equipmentBySlot = character.Equipment
      .Select(item => new { Slot = item.EquipSlot ?? item.Slot, Item = item })
      .Where(entry => entry.Slot is > 0)
      .GroupBy(entry => entry.Slot!.Value)
      .ToDictionary(group => group.Key, group => group.First().Item);

    var items = new List<ReforgeItemInput>();
    foreach (var slot in EquipmentSlotOrder)
    {
      if (!equipmentBySlot.TryGetValue(slot, out var record)) continue;
      items.Add(new ReforgeItemInput
      {
        Slot = slot,
        Stats = record.ResolvedItemStats,
        ReforgeId = record.ReforgeId,
        EffectiveItemLevel = record.EffectiveItemLevel,
        Name = record.DisplayName,
        Locked = (record.EffectiveItemLevel ?? 0) < ReforgeConstants.MinReforgeItemLevel
      });
    }

    var classToken = character.ClassToken ?? string.Empty;
    var level = character.Level ?? 90;

    return new ReforgeCharacterInput
    {
      ClassToken = classToken,
      RaceToken = character.RaceToken,
      Level = level,
      SpecializationIndex = character.SpecializationIndex,
      SpecializationName = character.SpecializationName,
      BaselineStats = BuildBaselineStats(
        character.Stats,
        classToken,
        character.SpecializationIndex,
        level),
      Stats = character.Stats,
      Items = items
    };
  }

  private static int[] BuildBaselineStats(
    BridgeCharacterStats? stats,
    string? classToken,
    int? specializationIndex,
    int level)
  {
    var result = new int[ReforgeConstants.StatCount + 1];
    if (stats is null) return result;

    result[(int)ReforgeStat.Spirit] = ToInt(stats.Primary?.Spirit);
    result[(int)ReforgeStat.Dodge] = ToInt(stats.Defense?.Dodge);
    result[(int)ReforgeStat.Parry] = ToInt(stats.Defense?.Parry);
    result[(int)ReforgeStat.Hit] = ReforgeStatDisplay.GetCombinedHitRating(
      stats,
      classToken,
      specializationIndex,
      level);
    result[(int)ReforgeStat.Crit] = ToInt(stats.Crit?.Melee ?? stats.Crit?.Spell);
    result[(int)ReforgeStat.Haste] = ToInt(stats.Haste?.Melee ?? stats.Haste?.Spell);
    result[(int)ReforgeStat.Expertise] = ToInt(stats.Expertise?.Main);
    result[(int)ReforgeStat.Mastery] = ToInt(stats.Mastery?.Rating);
    return result;
  }

  private static int ToInt(double? value) =>
    value is null ? 0 : (int)Math.Round(value.Value);
}
