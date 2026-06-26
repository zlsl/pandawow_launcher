using PandaWOW.Launcher.Bridge;

namespace PandaWOW.Launcher.Reforge;

public sealed class ReforgeItemInput
{
  public required int Slot { get; init; }
  public required int[] Stats { get; init; }
  public int? ReforgeId { get; init; }
  public int? EffectiveItemLevel { get; init; }
  public string? Name { get; init; }
  public bool Locked { get; init; }
}

public sealed class ReforgeCharacterInput
{
  public required string ClassToken { get; init; }
  public string? RaceToken { get; init; }
  public int Level { get; init; } = 90;
  public int? SpecializationIndex { get; init; }
  public string? SpecializationName { get; init; }
  public required int[] BaselineStats { get; init; }
  public required IReadOnlyList<ReforgeItemInput> Items { get; init; }
  public BridgeCharacterStats? Stats { get; init; }
  public int TargetLevel { get; init; } = ReforgeConstants.DefaultTargetLevel;
}

public sealed record ReforgeSlotResult(
  int Slot,
  string SlotName,
  string? ItemName,
  int? CurrentSrc,
  int? CurrentDst,
  int? SuggestedSrc,
  int? SuggestedDst,
  int Amount,
  bool Changed,
  int? CurrentReforgeId);

public sealed class ReforgePlan
{
  public required IReadOnlyList<ReforgeSlotResult> Slots { get; init; }
  public required int[] FinalStats { get; init; }
  public required int[] InitialStats { get; init; }
  public double ScoreDelta { get; init; }
  public bool HasItemStats { get; init; }
  public string? ErrorMessage { get; init; }

  public string StatsDeltaText
  {
    get
    {
      var parts = new List<string>();
      for (var index = 1; index <= ReforgeConstants.StatCount; index++)
      {
        var delta = FinalStats[index] - InitialStats[index];
        if (delta == 0) continue;
        parts.Add(
          $"{ReforgeStatExtensions.ToRussianName(ReforgeStatExtensions.FromIndex(index))} "
          + $"{(delta > 0 ? "+" : "")}{delta}");
      }

      return parts.Count == 0 ? "Без изменений" : string.Join(" · ", parts);
    }
  }
}

public sealed class ReforgeCapPoint
{
  public int Method { get; set; } = 1;
  public int Preset { get; set; }
  public int Value { get; set; }
  public int After { get; set; }
}

public sealed class ReforgeCap
{
  public int Stat { get; set; }
  public List<ReforgeCapPoint> Points { get; } = [];
  public int Init { get; set; }
}

public sealed class ReforgePriorityEntry
{
  public int Stat { get; set; } = (int)ReforgeStat.Mastery;
  public bool Capped { get; set; }
  public int? Preset { get; set; }
  public int? Value { get; set; }

  public ReforgePriorityEntry Clone() => new()
  {
    Stat = Stat,
    Capped = Capped,
    Preset = Preset,
    Value = Value
  };
}

public sealed class ReforgeProfile
{
  public double[] Weights { get; } = new double[ReforgeConstants.StatCount + 1];
  public ReforgeCap[] Caps { get; } = [new(), new()];
  public List<ReforgePriorityEntry> Priority { get; set; } = [];
}

internal sealed class ReforgeOption
{
  public int D1 { get; init; }
  public int D2 { get; init; }
  public int? Src { get; init; }
  public int? Dst { get; init; }
  public double Score { get; init; }
}

internal sealed class ReforgeMethodItem
{
  public int? Src { get; set; }
  public int? Dst { get; set; }
  public int? Reforge { get; set; }
  public int Amount { get; set; }
  public int[] Stats { get; } = new int[ReforgeConstants.StatCount + 1];
}

internal sealed class ReforgeMethod
{
  public int[] Stats { get; } = new int[ReforgeConstants.StatCount + 1];
  public List<ReforgeMethodItem> Items { get; } = [];
}

internal sealed class ReforgeComputeData
{
  public required ReforgeMethod Method { get; init; }
  public required double[] Weights { get; init; }
  public required ReforgeCap[] Caps { get; init; }
  public required double[] Initial { get; init; }
  public required Dictionary<int, double> Multipliers { get; init; }
  public required Dictionary<int, Dictionary<int, double>> Conversions { get; init; }
  public int Cheat { get; init; } = 1;
}
