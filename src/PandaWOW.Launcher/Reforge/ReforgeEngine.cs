namespace PandaWOW.Launcher.Reforge;

public static class ReforgeEngine
{
  public static ReforgePlan Compute(
    ReforgeCharacterInput input,
    ReforgeProfile profile,
    IReadOnlyDictionary<int, string>? slotNames = null)
  {
    if (!input.Items.Any(item => item.Stats is { Length: > 0 } stats && stats.Any(value => value > 0)))
    {
      return new ReforgePlan
      {
        Slots = BuildCurrentSlots(input, slotNames),
        FinalStats = CloneStats(input.BaselineStats),
        InitialStats = CloneStats(input.BaselineStats),
        HasItemStats = false,
        ErrorMessage = "Нет данных о статах предметов. Обновите данные в игре (/reload)."
      };
    }

    var data = InitReforge(input, profile);
    var initialStats = UpdateMethodStats(
      data,
      data.Method,
      input.Items,
      applyCurrentReforge: true);
    var initialScore = GetMethodScore(data, initialStats);

    var reforgeOptions = new List<List<ReforgeOption>>();
    for (var index = 0; index < input.Items.Count; index++)
    {
      reforgeOptions.Add(GetItemReforgeOptions(data, data.Method.Items[index], input.Items[index], index));
    }

    var (scores, codes) = ComputeReforgeCore(data, reforgeOptions);
    var code = ChooseReforgeClassic(data, reforgeOptions, scores, codes);
    if (code is null)
    {
      return new ReforgePlan
      {
        Slots = BuildCurrentSlots(input, slotNames),
        FinalStats = initialStats,
        InitialStats = initialStats,
        HasItemStats = true,
        ErrorMessage = "Не удалось подобрать план перековки."
      };
    }

    for (var index = 0; index < input.Items.Count; index++)
    {
      if (index >= code.Length)
      {
        break;
      }

      var optionIndex = code[index] - 'A';
      if (optionIndex < 0 || optionIndex >= reforgeOptions[index].Count)
      {
        continue;
      }

      var option = reforgeOptions[index][optionIndex];
      var methodItem = data.Method.Items[index];
      methodItem.Src = option.Src;
      methodItem.Dst = option.Dst;

      if (data.Conversions.TryGetValue((int)ReforgeStat.Spirit, out var spiritConv)
          && spiritConv.TryGetValue((int)ReforgeStat.Hit, out var factor)
          && Math.Abs(factor - 1) < 0.001
          && option.Dst == (int)ReforgeStat.Hit
          && methodItem.Stats[(int)ReforgeStat.Spirit] == 0)
      {
        methodItem.Dst = (int)ReforgeStat.Spirit;
      }
    }

    var finalStats = UpdateMethodStats(data, data.Method, input.Items, applyCurrentReforge: false);
    var finalScore = GetMethodScore(data, finalStats);
    var slots = BuildResultSlots(input, data.Method, slotNames);

    return new ReforgePlan
    {
      Slots = slots,
      FinalStats = finalStats,
      InitialStats = initialStats,
      ScoreDelta = finalScore - initialScore,
      HasItemStats = true
    };
  }

  private static ReforgeComputeData InitReforge(ReforgeCharacterInput input, ReforgeProfile profile)
  {
    var method = new ReforgeMethod();
    var statsSum = 0;

    foreach (var item in input.Items)
    {
      var methodItem = new ReforgeMethodItem();
      for (var stat = 1; stat <= ReforgeConstants.StatCount; stat++)
      {
        var value = GetStatRating(item.Stats, stat);
        methodItem.Stats[stat] = value;
        statsSum += value;
      }

      var tableIndex = ReforgeTable.DecodeTableIndex(item.ReforgeId);
      if (tableIndex is not null)
      {
        var pair = ReforgeTable.GetPair(tableIndex.Value);
        methodItem.Src = pair.Src;
        methodItem.Dst = pair.Dst;
        methodItem.Reforge = tableIndex;
      }

      method.Items.Add(methodItem);
    }

    var weights = new double[ReforgeConstants.StatCount + 1];
    Array.Copy(profile.Weights, weights, weights.Length);

    var caps = new[]
    {
      CloneCap(profile.Caps[0]),
      CloneCap(profile.Caps[1])
    };

    var multipliers = GetStatMultipliers(input);
    var conversions = StatConversions.GetConversion(
      input.ClassToken,
      input.SpecializationIndex,
      input.Level);

    for (var capIndex = 0; capIndex < caps.Length; capIndex++)
    {
      foreach (var point in caps[capIndex].Points)
      {
        if (point.Preset > ReforgeCapPresets.Manual)
        {
          point.Value = ReforgeCapPresets.ResolveCapValue(point.Preset, input, input.Stats);
        }
      }
    }

    var cheat = Math.Max(1, (int)Math.Ceiling(statsSum / 1000.0));
    var initial = new double[ReforgeConstants.StatCount + 1];
    Array.Copy(input.BaselineStats, initial, initial.Length);

    for (var itemIndex = 0; itemIndex < input.Items.Count; itemIndex++)
    {
      for (var stat = 1; stat <= ReforgeConstants.StatCount; stat++)
      {
        initial[stat] -= method.Items[itemIndex].Stats[stat];
      }
    }

    var reforged = new int[ReforgeConstants.StatCount + 1];
    for (var itemIndex = 0; itemIndex < input.Items.Count; itemIndex++)
    {
      var item = input.Items[itemIndex];
      var tableIndex = ReforgeTable.DecodeTableIndex(item.ReforgeId);
      if (tableIndex is null) continue;

      var pair = ReforgeTable.GetPair(tableIndex.Value);
      var amount = ReforgeTable.CalculateAmount(method.Items[itemIndex].Stats[pair.Src]);
      initial[pair.Src] += amount;
      initial[pair.Dst] -= amount;
      reforged[pair.Src] -= amount;
      reforged[pair.Dst] += amount;
    }

    foreach (var (source, targets) in conversions)
    {
      foreach (var (destination, factor) in targets)
      {
        initial[destination] -= Math.Floor(reforged[source] * (multipliers.GetValueOrDefault(source, 1) * factor));
      }
    }

    if (caps[0].Stat > 0)
    {
      caps[0].Init = (int)Math.Round(initial[caps[0].Stat]);
      foreach (var methodItem in method.Items)
      {
        caps[0].Init += methodItem.Stats[caps[0].Stat];
      }
    }

    if (caps[1].Stat > 0)
    {
      caps[1].Init = (int)Math.Round(initial[caps[1].Stat]);
      foreach (var methodItem in method.Items)
      {
        caps[1].Init += methodItem.Stats[caps[1].Stat];
      }
    }

    if (caps[0].Stat == 0)
    {
      (caps[0], caps[1]) = (caps[1], caps[0]);
    }

    if (caps[1].Stat == caps[0].Stat)
    {
      caps[1].Stat = 0;
      caps[1].Init = 0;
    }

    if (caps[1].Stat == 0)
    {
      cheat = 1;
    }

    foreach (var (source, targets) in conversions)
    {
      if (weights[source] != 0) continue;
      if (targets.ContainsKey(caps[0].Stat) || targets.ContainsKey(caps[1].Stat))
      {
        weights[source] = source == (int)ReforgeStat.Expertise ? -1 : 1;
      }
    }

    return new ReforgeComputeData
    {
      Method = method,
      Weights = weights,
      Caps = caps,
      Initial = initial,
      Multipliers = multipliers,
      Conversions = conversions,
      Cheat = cheat
    };
  }

  private static ReforgeCap CloneCap(ReforgeCap source)
  {
    var clone = new ReforgeCap { Stat = source.Stat, Init = source.Init };
    foreach (var point in source.Points)
    {
      clone.Points.Add(new ReforgeCapPoint
      {
        Method = point.Method,
        Preset = point.Preset,
        Value = point.Value,
        After = point.After
      });
    }

    return clone;
  }

  private static Dictionary<int, double> GetStatMultipliers(ReforgeCharacterInput input)
  {
    var result = new Dictionary<int, double>();
    if (string.Equals(input.RaceToken, "Human", StringComparison.OrdinalIgnoreCase))
    {
      result[(int)ReforgeStat.Spirit] = 1.03;
    }

    return result;
  }

  private static List<ReforgeOption> GetItemReforgeOptions(
    ReforgeComputeData data,
    ReforgeMethodItem item,
    ReforgeItemInput sourceItem,
    int slotIndex)
  {
    if (sourceItem.Locked)
    {
      return [MakeReforgeOption(data, item, item.Src, item.Dst)];
    }

    var grouped = new Dictionary<int, ReforgeOption> { [0] = MakeReforgeOption(data, item) };
    for (var src = 1; src <= ReforgeConstants.StatCount; src++)
    {
      if (item.Stats[src] <= 0) continue;
      for (var dst = 1; dst <= ReforgeConstants.StatCount; dst++)
      {
        if (item.Stats[dst] != 0) continue;
        var option = MakeReforgeOption(data, item, src, dst);
        var key = option.D1 + option.D2 * 10000;
        if (!grouped.TryGetValue(key, out var existing) || existing.Score < option.Score)
        {
          grouped[key] = option;
        }
      }
    }

    return grouped.Values.ToList();
  }

  private static ReforgeOption MakeReforgeOption(
    ReforgeComputeData data,
    ReforgeMethodItem item,
    int? src = null,
    int? dst = null)
  {
    var delta1 = 0;
    var delta2 = 0;
    var score = 0.0;

    if (src is not null && dst is not null)
    {
      var amountRaw = ReforgeTable.CalculateAmount(item.Stats[src.Value]);
      var amount = (int)Math.Floor(amountRaw * data.Multipliers.GetValueOrDefault(src.Value, 1));

      ApplyStatDelta(data, src.Value, -amount, ref delta1, ref delta2, ref score);
      ApplyConversionDelta(data, src.Value, amount, -1, ref delta1, ref delta2, ref score);

      amount = (int)Math.Floor(amountRaw * data.Multipliers.GetValueOrDefault(dst.Value, 1));
      ApplyStatDelta(data, dst.Value, amount, ref delta1, ref delta2, ref score);
      ApplyConversionDelta(data, dst.Value, amount, 1, ref delta1, ref delta2, ref score);
    }

    return new ReforgeOption
    {
      D1 = delta1,
      D2 = delta2,
      Src = src,
      Dst = dst,
      Score = score
    };
  }

  private static void ApplyStatDelta(
    ReforgeComputeData data,
    int stat,
    int amount,
    ref int delta1,
    ref int delta2,
    ref double score)
  {
    if (stat == data.Caps[0].Stat)
    {
      delta1 += amount;
      return;
    }

    if (stat == data.Caps[1].Stat)
    {
      delta2 += amount;
      return;
    }

    score += data.Weights[stat] * amount;
  }

  private static void ApplyConversionDelta(
    ReforgeComputeData data,
    int stat,
    int amount,
    int sign,
    ref int delta1,
    ref int delta2,
    ref double score)
  {
    if (!data.Conversions.TryGetValue(stat, out var targets)) return;

    foreach (var (destination, factor) in targets)
    {
      var converted = (int)Math.Floor(amount * factor);
      if (sign < 0) converted = -converted;
      ApplyStatDelta(data, destination, converted, ref delta1, ref delta2, ref score);
    }
  }

  private static (Dictionary<int, double> Scores, Dictionary<int, string> Codes) ComputeReforgeCore(
    ReforgeComputeData data,
    List<List<ReforgeOption>> reforgeOptions)
  {
    const int tableSize = 10000;
    var scores = new Dictionary<int, double>();
    var codes = new Dictionary<int, string>();
    var initialKey = Quantize(data.Caps[0].Init, data.Caps[1].Init, data.Cheat, tableSize);
    scores[initialKey] = 0;
    codes[initialKey] = string.Empty;

    foreach (var options in reforgeOptions)
    {
      var newScores = new Dictionary<int, double>();
      var newCodes = new Dictionary<int, string>();

      foreach (var (key, score) in scores)
      {
        var code = codes[key];
        var s1 = key % tableSize;
        var s2 = key / tableSize;

        for (var optionIndex = 0; optionIndex < options.Count; optionIndex++)
        {
          var option = options[optionIndex];
          var nextScore = score + option.Score;
          var nextKey = s1
                        + QuantizePart(option.D1, data.Cheat)
                        + (s2 + QuantizePart(option.D2, data.Cheat)) * tableSize;

          if (!newScores.TryGetValue(nextKey, out var existing) || nextScore > existing)
          {
            newScores[nextKey] = nextScore;
            newCodes[nextKey] = code + (char)('A' + optionIndex);
          }
        }
      }

      scores = newScores;
      codes = newCodes;
    }

    return (scores, codes);
  }

  private static int Quantize(int cap1, int cap2, int cheat, int tableSize) =>
    QuantizePart(cap1, cheat) + QuantizePart(cap2, cheat) * tableSize;

  private static int QuantizePart(int value, int cheat) =>
    (int)Math.Floor(value / (double)cheat);

  private static string? ChooseReforgeClassic(
    ReforgeComputeData data,
    List<List<ReforgeOption>> reforgeOptions,
    Dictionary<int, double> scores,
    Dictionary<int, string> codes)
  {
    string?[] bestCode = [null, null, null, null];
    var bestScore = new double[4];

    foreach (var (key, score) in scores)
    {
      var s1 = data.Caps[0].Init;
      var s2 = data.Caps[1].Init;
      var code = codes[key];
      for (var index = 0; index < code.Length && index < reforgeOptions.Count; index++)
      {
        var optionIndex = code[index] - 'A';
        if (optionIndex < 0 || optionIndex >= reforgeOptions[index].Count)
        {
          continue;
        }

        var option = reforgeOptions[index][optionIndex];
        s1 += option.D1;
        s2 += option.D2;
      }

      var totalScore = score;
      var allowCap1 = true;
      var allowCap2 = true;
      if (data.Caps[0].Stat > 0)
      {
        allowCap1 = CapAllows(data.Caps[0], s1);
        totalScore += GetCapScore(data, data.Caps[0], s1);
      }

      if (data.Caps[1].Stat > 0)
      {
        allowCap2 = CapAllows(data.Caps[1], s2);
        totalScore += GetCapScore(data, data.Caps[1], s2);
      }

      var tier = allowCap1 && allowCap2 ? 0
        : allowCap1 ? 1
        : allowCap2 ? 2
        : 3;

      if (bestCode[tier] is null || totalScore > bestScore[tier])
      {
        bestCode[tier] = code;
        bestScore[tier] = totalScore;
      }
    }

    return bestCode[0] ?? bestCode[1] ?? bestCode[2] ?? bestCode[3];
  }

  private static bool CapAllows(ReforgeCap cap, int value)
  {
    foreach (var point in cap.Points)
    {
      if (point.Method == 1 && value < point.Value) return false;
      if (point.Method == 2 && value > point.Value) return false;
      if (point.Method == 3 && value < point.Value) return false;
    }

    return true;
  }

  private static double GetCapScore(ReforgeComputeData data, ReforgeCap cap, int value)
  {
    var score = 0.0;
    var remaining = value;
    for (var index = cap.Points.Count - 1; index >= 0; index--)
    {
      var point = cap.Points[index];
      if (remaining <= point.Value) continue;
      score += point.After * (remaining - point.Value);
      remaining = point.Value;
    }

    return score + data.Weights[cap.Stat] * remaining;
  }

  private static double GetMethodScore(ReforgeComputeData data, int[] stats)
  {
    var score = 0.0;
    for (var stat = 1; stat <= ReforgeConstants.StatCount; stat++)
    {
      score += GetStatScore(data, stat, stats[stat]);
    }

    return score;
  }

  private static double GetStatScore(ReforgeComputeData data, int stat, int value)
  {
    if (stat == data.Caps[0].Stat) return GetCapScore(data, data.Caps[0], value);
    if (stat == data.Caps[1].Stat) return GetCapScore(data, data.Caps[1], value);
    return data.Weights[stat] * value;
  }

  private static int[] UpdateMethodStats(
    ReforgeComputeData data,
    ReforgeMethod method,
    IReadOnlyList<ReforgeItemInput> items,
    bool applyCurrentReforge)
  {
    var stats = new int[ReforgeConstants.StatCount + 1];
    for (var stat = 1; stat <= ReforgeConstants.StatCount; stat++)
    {
      stats[stat] = (int)Math.Round(data.Initial[stat]);
    }

    for (var stat = 1; stat <= ReforgeConstants.StatCount; stat++)
    {
      stats[stat] = (int)Math.Round(stats[stat] * data.Multipliers.GetValueOrDefault(stat, 1));
    }

    for (var itemIndex = 0; itemIndex < method.Items.Count; itemIndex++)
    {
      var methodItem = method.Items[itemIndex];
      var item = items[itemIndex];

      for (var stat = 1; stat <= ReforgeConstants.StatCount; stat++)
      {
        stats[stat] += methodItem.Stats[stat];
      }

      int? src;
      int? dst;
      if (applyCurrentReforge)
      {
        var tableIndex = ReforgeTable.DecodeTableIndex(item.ReforgeId);
        if (tableIndex is null) continue;
        var pair = ReforgeTable.GetPair(tableIndex.Value);
        src = pair.Src;
        dst = pair.Dst;
      }
      else
      {
        src = methodItem.Src;
        dst = methodItem.Dst;
      }

      if (src is null || dst is null) continue;

      var amount = ReforgeTable.CalculateAmount(methodItem.Stats[src.Value]);
      methodItem.Amount = amount;
      stats[src.Value] -= amount;
      stats[dst.Value] += amount;
    }

    for (var stat = 1; stat <= ReforgeConstants.StatCount; stat++)
    {
      stats[stat] = (int)Math.Floor(stats[stat] * data.Multipliers.GetValueOrDefault(stat, 1) + 0.5);
    }

    foreach (var (source, targets) in data.Conversions)
    {
      var baseValue = (int)Math.Round(data.Initial[source]);
      var delta = stats[source] - baseValue;
      foreach (var (destination, factor) in targets)
      {
        stats[destination] += (int)Math.Floor(delta * factor + 0.5);
      }
    }

    return stats;
  }

  private static IReadOnlyList<ReforgeSlotResult> BuildCurrentSlots(
    ReforgeCharacterInput input,
    IReadOnlyDictionary<int, string>? slotNames) =>
    input.Items.Select(item =>
    {
      var (currentSrc, currentDst) = ReforgeTable.DecodeReforgeId(item.ReforgeId);
      return new ReforgeSlotResult(
        item.Slot,
        GetSlotName(item.Slot, slotNames),
        item.Name,
        currentSrc,
        currentDst,
        currentSrc,
        currentDst,
        currentSrc is not null
          ? ReforgeTable.CalculateAmount(GetStatRating(item.Stats, currentSrc.Value))
          : 0,
        false,
        item.ReforgeId);
    }).ToArray();

  private static IReadOnlyList<ReforgeSlotResult> BuildResultSlots(
    ReforgeCharacterInput input,
    ReforgeMethod method,
    IReadOnlyDictionary<int, string>? slotNames)
  {
    var results = new List<ReforgeSlotResult>();
    for (var index = 0; index < input.Items.Count; index++)
    {
      var item = input.Items[index];
      var methodItem = method.Items[index];
      var (currentSrc, currentDst) = ReforgeTable.DecodeReforgeId(item.ReforgeId);
      var changed = methodItem.Src != currentSrc || methodItem.Dst != currentDst;
      results.Add(new ReforgeSlotResult(
        item.Slot,
        GetSlotName(item.Slot, slotNames),
        item.Name,
        currentSrc,
        currentDst,
        methodItem.Src,
        methodItem.Dst,
        methodItem.Amount,
        changed,
        item.ReforgeId));
    }

    return results;
  }

  private static string GetSlotName(int slot, IReadOnlyDictionary<int, string>? slotNames) =>
    slotNames is not null && slotNames.TryGetValue(slot, out var name) ? name : $"Слот {slot}";

  private static int GetStatRating(int[]? stats, int statIndex)
  {
    if (stats is null || statIndex < 1 || statIndex > ReforgeConstants.StatCount)
    {
      return 0;
    }

    var arrayIndex = statIndex - 1;
    return arrayIndex < stats.Length ? stats[arrayIndex] : 0;
  }

  private static int[] CloneStats(int[] stats)
  {
    var clone = new int[stats.Length];
    Array.Copy(stats, clone, stats.Length);
    return clone;
  }
}
