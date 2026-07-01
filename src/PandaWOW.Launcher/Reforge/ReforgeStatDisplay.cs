using PandaWOW.Launcher.Bridge;

namespace PandaWOW.Launcher.Reforge;

public static class ReforgeStatDisplay
{
  public const string HitWithExpertiseName = "Меткость (+ мастерство)";

  public static bool HasExpertiseToHitConversion(
    string? classToken,
    int? specializationIndex,
    int level) =>
    TryGetExpertiseToHitFactor(classToken, specializationIndex, level, out _);

  public static bool HasExpertiseToHitConversion(ReforgeCharacterInput input) =>
    HasExpertiseToHitConversion(
      input.ClassToken,
      input.SpecializationIndex,
      input.Level);

  public static int GetCombinedHitRating(
    BridgeCharacterStats? stats,
    string? classToken,
    int? specializationIndex,
    int level)
  {
    if (stats is null) return 0;

    var hit = ToInt(ResolveHitRating(stats, classToken));
    if (TryGetExpertiseToHitFactor(classToken, specializationIndex, level, out var factor))
    {
      hit += (int)Math.Floor(ToInt(stats.Expertise?.Rating) * factor);
    }

    return hit;
  }

  public static int GetCombinedHitRating(ReforgeCharacterInput input, BridgeCharacterStats? stats) =>
    GetCombinedHitRating(stats, input.ClassToken, input.SpecializationIndex, input.Level);

  public static string GetStatDisplayName(ReforgeStat stat, ReforgeCharacterInput input)
  {
    if (stat == ReforgeStat.Hit && HasExpertiseToHitConversion(input))
    {
      return HitWithExpertiseName;
    }

    return stat.ToRussianName();
  }

  public static string GetStatDisplayName(int statIndex, ReforgeCharacterInput input) =>
    GetStatDisplayName(ReforgeStatExtensions.FromIndex(statIndex), input);

  public static string FormatCombinedHitHint(ReforgeCharacterInput input, BridgeCharacterStats? stats)
  {
    var combined = GetCombinedHitRating(input, stats);
    return $"На персонаже: {combined} (меткость + мастерство)";
  }

  private static bool TryGetExpertiseToHitFactor(
    string? classToken,
    int? specializationIndex,
    int level,
    out double factor)
  {
    factor = 0;
    var conversions = StatConversions.GetConversion(classToken, specializationIndex, level);
    return conversions.TryGetValue((int)ReforgeStat.Expertise, out var targets)
           && targets.TryGetValue((int)ReforgeStat.Hit, out factor);
  }

  private static double? ResolveHitRating(BridgeCharacterStats stats, string? classToken)
  {
    if (string.Equals(classToken, "HUNTER", StringComparison.OrdinalIgnoreCase))
    {
      return stats.Hit?.Ranged?.Rating
        ?? stats.Hit?.Melee?.Rating
        ?? stats.Hit?.Spell?.Rating;
    }

    return stats.Hit?.Spell?.Rating
      ?? stats.Hit?.Melee?.Rating
      ?? stats.Hit?.Ranged?.Rating;
  }

  private static int ToInt(double? value) =>
    value is null ? 0 : (int)Math.Round(value.Value);
}
