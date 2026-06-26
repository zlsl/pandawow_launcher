namespace PandaWOW.Launcher.Reforge;

public static class ReforgePresets
{
  private static readonly Dictionary<string, Dictionary<string, List<ReforgePriorityEntry>>> Presets =
    new(StringComparer.OrdinalIgnoreCase)
    {
      ["DEATHKNIGHT"] = new(StringComparer.OrdinalIgnoreCase)
      {
        ["Blood"] =
        [
          new() { Stat = (int)ReforgeStat.Mastery },
          new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.MeleeHitCap },
          new() { Stat = (int)ReforgeStat.Expertise, Capped = true, Preset = ReforgeCapPresets.ExpertiseSoftCap },
          new() { Stat = (int)ReforgeStat.Parry },
          new() { Stat = (int)ReforgeStat.Dodge },
          new() { Stat = (int)ReforgeStat.Haste }
        ],
        ["Frost"] =
        [
          new() { Stat = (int)ReforgeStat.Expertise, Capped = true, Preset = ReforgeCapPresets.ExpertiseSoftCap },
          new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.MeleeHitCap },
          new() { Stat = (int)ReforgeStat.Crit },
          new() { Stat = (int)ReforgeStat.Mastery },
          new() { Stat = (int)ReforgeStat.Haste }
        ],
        ["Unholy"] =
        [
          new() { Stat = (int)ReforgeStat.Expertise, Capped = true, Preset = ReforgeCapPresets.ExpertiseSoftCap },
          new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.MeleeHitCap },
          new() { Stat = (int)ReforgeStat.Crit },
          new() { Stat = (int)ReforgeStat.Mastery },
          new() { Stat = (int)ReforgeStat.Haste }
        ]
      },
      ["DRUID"] = new(StringComparer.OrdinalIgnoreCase)
      {
        ["Balance"] =
        [
          new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.SpellHitCap },
          new() { Stat = (int)ReforgeStat.Haste },
          new() { Stat = (int)ReforgeStat.Crit },
          new() { Stat = (int)ReforgeStat.Mastery }
        ],
        ["Feral"] =
        [
          new() { Stat = (int)ReforgeStat.Expertise, Capped = true, Preset = ReforgeCapPresets.ExpertiseSoftCap },
          new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.MeleeHitCap },
          new() { Stat = (int)ReforgeStat.Mastery },
          new() { Stat = (int)ReforgeStat.Crit },
          new() { Stat = (int)ReforgeStat.Haste }
        ],
        ["Guardian"] =
        [
          new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.MeleeHitCap },
          new() { Stat = (int)ReforgeStat.Expertise, Capped = true, Preset = ReforgeCapPresets.ExpertiseHardCap },
          new() { Stat = (int)ReforgeStat.Crit },
          new() { Stat = (int)ReforgeStat.Haste },
          new() { Stat = (int)ReforgeStat.Mastery },
          new() { Stat = (int)ReforgeStat.Dodge }
        ],
        ["Restoration"] =
        [
          new() { Stat = (int)ReforgeStat.Spirit },
          new() { Stat = (int)ReforgeStat.Haste },
          new() { Stat = (int)ReforgeStat.Mastery },
          new() { Stat = (int)ReforgeStat.Crit }
        ]
      },
      ["HUNTER"] = new(StringComparer.OrdinalIgnoreCase)
      {
        ["Beast Mastery"] = DefaultPhysicalRanged(),
        ["Marksmanship"] = DefaultPhysicalRanged(),
        ["Survival"] = DefaultPhysicalRanged()
      },
      ["MAGE"] = new(StringComparer.OrdinalIgnoreCase)
      {
        ["Arcane"] = DefaultCaster(),
        ["Fire"] = DefaultCasterFire(),
        ["Frost"] = DefaultCasterFrost()
      },
      ["MONK"] = new(StringComparer.OrdinalIgnoreCase)
      {
        ["Brewmaster"] =
        [
          new() { Stat = (int)ReforgeStat.Expertise, Capped = true, Preset = ReforgeCapPresets.ExpertiseHardCap },
          new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.MeleeHitCap },
          new() { Stat = (int)ReforgeStat.Mastery },
          new() { Stat = (int)ReforgeStat.Crit },
          new() { Stat = (int)ReforgeStat.Haste },
          new() { Stat = (int)ReforgeStat.Parry },
          new() { Stat = (int)ReforgeStat.Dodge }
        ],
        ["Mistweaver"] =
        [
          new() { Stat = (int)ReforgeStat.Spirit },
          new() { Stat = (int)ReforgeStat.Haste },
          new() { Stat = (int)ReforgeStat.Crit },
          new() { Stat = (int)ReforgeStat.Mastery }
        ],
        ["Windwalker"] = DefaultPhysicalMelee()
      },
      ["PALADIN"] = new(StringComparer.OrdinalIgnoreCase)
      {
        ["Holy"] =
        [
          new() { Stat = (int)ReforgeStat.Spirit },
          new() { Stat = (int)ReforgeStat.Mastery },
          new() { Stat = (int)ReforgeStat.Haste },
          new() { Stat = (int)ReforgeStat.Crit }
        ],
        ["Protection"] =
        [
          new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.MeleeHitCap },
          new() { Stat = (int)ReforgeStat.Expertise, Capped = true, Preset = ReforgeCapPresets.ExpertiseHardCap },
          new() { Stat = (int)ReforgeStat.Haste },
          new() { Stat = (int)ReforgeStat.Mastery },
          new() { Stat = (int)ReforgeStat.Parry },
          new() { Stat = (int)ReforgeStat.Dodge }
        ],
        ["Retribution"] = DefaultPhysicalMelee()
      },
      ["PRIEST"] = new(StringComparer.OrdinalIgnoreCase)
      {
        ["Discipline"] =
        [
          new() { Stat = (int)ReforgeStat.Spirit },
          new() { Stat = (int)ReforgeStat.Crit },
          new() { Stat = (int)ReforgeStat.Mastery },
          new() { Stat = (int)ReforgeStat.Haste }
        ],
        ["Holy"] =
        [
          new() { Stat = (int)ReforgeStat.Spirit },
          new() { Stat = (int)ReforgeStat.Haste },
          new() { Stat = (int)ReforgeStat.Mastery },
          new() { Stat = (int)ReforgeStat.Crit }
        ],
        ["Shadow"] =
        [
          new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.SpellHitCap },
          new() { Stat = (int)ReforgeStat.Haste },
          new() { Stat = (int)ReforgeStat.Crit },
          new() { Stat = (int)ReforgeStat.Mastery }
        ]
      },
      ["ROGUE"] = new(StringComparer.OrdinalIgnoreCase)
      {
        ["Assassination"] = DefaultPhysicalMeleeDw(),
        ["Combat"] = DefaultPhysicalMeleeDw(),
        ["Subtlety"] = DefaultPhysicalMeleeDw()
      },
      ["SHAMAN"] = new(StringComparer.OrdinalIgnoreCase)
      {
        ["Elemental"] = DefaultCaster(),
        ["Enhancement"] = DefaultPhysicalMelee(),
        ["Restoration"] =
        [
          new() { Stat = (int)ReforgeStat.Spirit },
          new() { Stat = (int)ReforgeStat.Haste },
          new() { Stat = (int)ReforgeStat.Mastery },
          new() { Stat = (int)ReforgeStat.Crit }
        ]
      },
      ["WARLOCK"] = new(StringComparer.OrdinalIgnoreCase)
      {
        ["Affliction"] = DefaultCasterHaste(),
        ["Demonology"] = DefaultCasterHaste(),
        ["Destruction"] = DefaultCasterDestruction()
      },
      ["WARRIOR"] = new(StringComparer.OrdinalIgnoreCase)
      {
        ["Arms"] = DefaultPhysicalMelee(),
        ["Fury"] = DefaultPhysicalMelee(),
        ["Protection"] =
        [
          new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.MeleeHitCap },
          new() { Stat = (int)ReforgeStat.Expertise, Capped = true, Preset = ReforgeCapPresets.ExpertiseHardCap },
          new() { Stat = (int)ReforgeStat.Mastery },
          new() { Stat = (int)ReforgeStat.Parry },
          new() { Stat = (int)ReforgeStat.Dodge }
        ]
      }
    };

  public static IReadOnlyList<string> GetPresetNames(string? classToken, string? specializationName) =>
    GetOrderedPresetNames(classToken).Length > 0
      ? FilterPresetNamesBySpecialization(classToken, specializationName)
      : [];

  public static string[] GetOrderedPresetNames(string? classToken)
  {
    if (string.IsNullOrWhiteSpace(classToken)
        || !Presets.TryGetValue(classToken, out var classPresets))
    {
      return [];
    }

    return classPresets.Keys.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
  }

  public static string? ResolvePresetName(
    string? classToken,
    int? specializationIndex,
    string? specializationName)
  {
    var ordered = GetOrderedPresetNames(classToken);
    if (ordered.Length == 0) return null;

    if (specializationIndex is >= 1 and var index && index <= ordered.Length)
    {
      return ordered[index - 1];
    }

    return FilterPresetNamesBySpecialization(classToken, specializationName).FirstOrDefault();
  }

  private static string[] FilterPresetNamesBySpecialization(
    string? classToken,
    string? specializationName)
  {
    var ordered = GetOrderedPresetNames(classToken);
    if (ordered.Length == 0) return [];

    var specKey = NormalizeSpecName(specializationName);
    if (!string.IsNullOrWhiteSpace(specKey))
    {
      var matched = ordered
        .Where(name => NormalizeSpecName(name).Contains(specKey, StringComparison.OrdinalIgnoreCase)
                       || specKey.Contains(NormalizeSpecName(name), StringComparison.OrdinalIgnoreCase))
        .ToArray();
      if (matched.Length > 0) return matched;
    }

    return ordered;
  }

  public static ReforgeProfile BuildProfile(
    string? classToken,
    string presetName,
    ReforgeCharacterInput input,
    Bridge.BridgeCharacterStats? stats)
  {
    if (string.IsNullOrWhiteSpace(classToken)
        || !Presets.TryGetValue(classToken, out var classPresets)
        || !classPresets.TryGetValue(presetName, out var priority))
    {
      priority = DefaultPhysicalMelee();
    }

    var profile = new ReforgeProfile { Priority = ClonePriority(priority) };
    PrioToWeights(profile, input, stats);
    return profile;
  }

  public static List<ReforgePriorityEntry> ClonePriority(
    IReadOnlyList<ReforgePriorityEntry> priority) =>
    priority.Select(entry => entry.Clone()).ToList();

  public static List<ReforgePriorityEntry> GetPresetPriority(
    string? classToken,
    string presetName,
    ReforgeCustomPresetStore? customStore = null)
  {
    var custom = customStore?.TryGet(classToken, presetName);
    if (custom is { Count: > 0 })
    {
      return ClonePriority(custom);
    }

    if (string.IsNullOrWhiteSpace(classToken)
        || !Presets.TryGetValue(classToken, out var classPresets)
        || !classPresets.TryGetValue(presetName, out var priority))
    {
      return ClonePriority(DefaultPhysicalMelee());
    }

    return ClonePriority(priority);
  }

  public static IReadOnlyList<ReforgePresetOption> GetPresetOptions(
    string? classToken,
    string? specializationName,
    int? specializationIndex = null,
    ReforgeCustomPresetStore? customStore = null)
  {
    var preferred = ResolvePresetName(classToken, specializationIndex, specializationName);
    var builtIn = GetOrderedPresetNames(classToken)
      .OrderByDescending(name => !string.IsNullOrWhiteSpace(preferred)
                                 && name.Equals(preferred, StringComparison.OrdinalIgnoreCase))
      .ThenBy(name => name, StringComparer.OrdinalIgnoreCase)
      .Select(name => new ReforgePresetOption(name, false));
    var custom = customStore?.GetNames(classToken)
      .Select(name => new ReforgePresetOption(name, true))
      ?? [];
    return builtIn.Concat(custom).ToArray();
  }

  public static ReforgeProfile BuildProfileFromPriority(
    IReadOnlyList<ReforgePriorityEntry> priority,
    ReforgeCharacterInput input,
    Bridge.BridgeCharacterStats? stats)
  {
    var profile = new ReforgeProfile { Priority = ClonePriority(priority) };
    PrioToWeights(profile, input, stats);
    return profile;
  }

  public static ReforgeProfile BuildDefaultProfile(
    string? classToken,
    string? specializationName,
    ReforgeCharacterInput input,
    Bridge.BridgeCharacterStats? stats,
    int? specializationIndex = null)
  {
    var ordered = GetOrderedPresetNames(classToken);
    if (ordered.Length == 0)
    {
      var profile = new ReforgeProfile
      {
        Priority = ClonePriority(DefaultPhysicalMelee())
      };
      PrioToWeights(profile, input, stats);
      return profile;
    }

    var presetName = ResolvePresetName(classToken, specializationIndex, specializationName)
      ?? FilterPresetNamesBySpecialization(classToken, specializationName).FirstOrDefault()
      ?? ordered[0];
    return BuildProfile(classToken, presetName, input, stats);
  }

  public static void PrioToWeights(
    ReforgeProfile profile,
    ReforgeCharacterInput input,
    Bridge.BridgeCharacterStats? stats)
  {
    Array.Clear(profile.Weights, 0, profile.Weights.Length);
    foreach (var cap in profile.Caps)
    {
      cap.Stat = 0;
      cap.Points.Clear();
    }

    if (profile.Priority is null || profile.Priority.Count == 0) return;

    var limits = new int[ReforgeConstants.StatCount + 1];
    var value = profile.Priority.Count * 20 + 100;
    var defaultMethod = 1;

    foreach (var entry in profile.Priority)
    {
      if (entry.Stat == 0) continue;

      var limit = 1_000_000;
      if (entry.Capped)
      {
        var resolved = entry.Preset is > ReforgeCapPresets.Manual
          ? ReforgeCapPresets.ResolveCapValue(entry.Preset.Value, input, stats)
          : entry.Value ?? 0;
        limit = entry.Value ?? resolved;
      }

      if (limit <= limits[entry.Stat]) continue;

      if (profile.Caps[0].Stat == entry.Stat || profile.Caps[1].Stat == entry.Stat)
      {
        var capIndex = profile.Caps[0].Stat == entry.Stat ? 0 : 1;
        var points = profile.Caps[capIndex].Points;
        if (points.Count == 0)
        {
          points.Add(new ReforgeCapPoint
          {
            Method = defaultMethod,
            Preset = entry.Preset ?? ReforgeCapPresets.Manual,
            Value = entry.Value ?? 0,
            After = 0
          });
        }

        points[^1].After = value;
        if (entry.Capped)
        {
          points.Add(new ReforgeCapPoint
          {
            Method = 3,
            Preset = entry.Preset ?? ReforgeCapPresets.Manual,
            Value = entry.Value ?? limit,
            After = 0
          });
        }
      }
      else if (entry.Capped && (profile.Caps[0].Stat == 0 || profile.Caps[1].Stat == 0))
      {
        var capIndex = profile.Caps[0].Stat == 0 ? 0 : 1;
        profile.Weights[entry.Stat] = value;
        profile.Caps[capIndex].Stat = entry.Stat;
        profile.Caps[capIndex].Points.Add(new ReforgeCapPoint
        {
          Method = defaultMethod,
          Preset = entry.Preset ?? ReforgeCapPresets.Manual,
          Value = entry.Value ?? limit,
          After = 0
        });
      }
      else
      {
        defaultMethod = 3;
        profile.Weights[entry.Stat] = value;
        limit = 1_000_000;
      }

      limits[entry.Stat] = limit;
      value -= 20;
    }

    for (var index = 0; index < profile.Caps.Length; index++)
    {
      if (profile.Caps[index].Points.Count == 0)
      {
        profile.Caps[index].Points.Add(new ReforgeCapPoint
        {
          Method = 1,
          Preset = ReforgeCapPresets.Manual,
          Value = 0,
          After = 0
        });
      }
    }
  }

  private static List<ReforgePriorityEntry> DefaultPhysicalRanged() =>
  [
    new() { Stat = (int)ReforgeStat.Expertise, Capped = true, Preset = ReforgeCapPresets.ExpertiseSoftCap },
    new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.MeleeHitCap },
    new() { Stat = (int)ReforgeStat.Crit },
    new() { Stat = (int)ReforgeStat.Haste },
    new() { Stat = (int)ReforgeStat.Mastery }
  ];

  private static List<ReforgePriorityEntry> DefaultPhysicalMelee() =>
  [
    new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.MeleeHitCap },
    new() { Stat = (int)ReforgeStat.Expertise, Capped = true, Preset = ReforgeCapPresets.ExpertiseSoftCap },
    new() { Stat = (int)ReforgeStat.Haste },
    new() { Stat = (int)ReforgeStat.Mastery },
    new() { Stat = (int)ReforgeStat.Crit }
  ];

  private static List<ReforgePriorityEntry> DefaultPhysicalMeleeDw() =>
  [
    new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.MeleeHitCap },
    new() { Stat = (int)ReforgeStat.Expertise, Capped = true, Preset = ReforgeCapPresets.ExpertiseSoftCap },
    new() { Stat = (int)ReforgeStat.Haste },
    new() { Stat = (int)ReforgeStat.Crit },
    new() { Stat = (int)ReforgeStat.Mastery }
  ];

  private static List<ReforgePriorityEntry> DefaultCaster() =>
  [
    new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.SpellHitCap },
    new() { Stat = (int)ReforgeStat.Mastery },
    new() { Stat = (int)ReforgeStat.Haste },
    new() { Stat = (int)ReforgeStat.Crit }
  ];

  private static List<ReforgePriorityEntry> DefaultCasterFire() =>
  [
    new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.SpellHitCap },
    new() { Stat = (int)ReforgeStat.Crit },
    new() { Stat = (int)ReforgeStat.Haste },
    new() { Stat = (int)ReforgeStat.Mastery }
  ];

  private static List<ReforgePriorityEntry> DefaultCasterFrost() =>
  [
    new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.SpellHitCap },
    new() { Stat = (int)ReforgeStat.Haste },
    new() { Stat = (int)ReforgeStat.Mastery },
    new() { Stat = (int)ReforgeStat.Crit }
  ];

  private static List<ReforgePriorityEntry> DefaultCasterHaste() =>
  [
    new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.SpellHitCap },
    new() { Stat = (int)ReforgeStat.Haste },
    new() { Stat = (int)ReforgeStat.Mastery },
    new() { Stat = (int)ReforgeStat.Crit }
  ];

  private static List<ReforgePriorityEntry> DefaultCasterDestruction() =>
  [
    new() { Stat = (int)ReforgeStat.Hit, Capped = true, Preset = ReforgeCapPresets.SpellHitCap },
    new() { Stat = (int)ReforgeStat.Mastery },
    new() { Stat = (int)ReforgeStat.Haste },
    new() { Stat = (int)ReforgeStat.Crit }
  ];

  private static string NormalizeSpecName(string? value)
  {
    if (string.IsNullOrWhiteSpace(value)) return string.Empty;
    return value
      .Replace("<", string.Empty, StringComparison.Ordinal)
      .Replace(">", string.Empty, StringComparison.Ordinal)
      .Split('-', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)[0]
      .Trim();
  }
}
