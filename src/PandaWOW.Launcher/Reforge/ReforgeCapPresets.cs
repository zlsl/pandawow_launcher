using PandaWOW.Launcher.Bridge;

namespace PandaWOW.Launcher.Reforge;

public static class ReforgeCapPresets
{
  public const int Manual = 1;
  public const int MeleeHitCap = 2;
  public const int SpellHitCap = 3;
  public const int MeleeDwHitCap = 4;
  public const int ExpertiseSoftCap = 5;
  public const int ExpertiseHardCap = 6;

  private static readonly double[] HitRatingPerPoint =
  [
    0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
    9.38, 9.77, 10.18, 10.60, 11.03, 11.48, 11.94, 12.42, 12.92, 13.43,
    13.96, 14.51, 15.08, 15.66, 16.26, 16.88, 17.52, 18.18, 18.86, 19.56,
    20.28, 21.02, 21.78, 22.56, 23.37, 24.20, 25.05, 25.93, 26.83, 27.75,
    28.70, 29.67, 30.67, 31.69, 32.74, 33.82, 34.92, 36.05, 37.21, 38.39,
    39.60, 40.84, 42.11, 43.41, 44.74, 46.10, 47.49, 48.91, 50.36, 51.84,
    53.36, 54.91, 56.49, 58.11, 59.76, 61.45, 63.17, 64.93, 66.72, 68.55,
    70.42, 72.32, 74.26, 76.24, 78.26, 80.32, 82.41, 84.55, 86.72, 88.94,
    91.20, 93.50, 95.84, 98.23, 100.66, 103.13, 105.65, 108.21, 110.82, 113.47
  ];

  private static readonly double[] ExpertiseRatingPerPoint = HitRatingPerPoint;

  public static double RatingPerPoint(ReforgeStat stat, int level)
  {
    level = Math.Clamp(level, 1, HitRatingPerPoint.Length - 1);
    return stat switch
    {
      ReforgeStat.Hit => HitRatingPerPoint[level],
      ReforgeStat.Expertise => ExpertiseRatingPerPoint[level],
      _ => HitRatingPerPoint[level]
    };
  }

  public static int GetNeededMeleeHit(int targetLevel) =>
    Math.Max(0, (int)Math.Round(3 + 1.5 * targetLevel));

  public static int GetNeededSpellHit(int targetLevel) =>
    targetLevel <= 3
      ? Math.Max(0, 6 + 3 * targetLevel)
      : 11 * targetLevel - 18;

  public static int GetNeededExpertiseSoft(int targetLevel) =>
    Math.Max(0, (int)Math.Round(3 + 1.5 * targetLevel));

  public static int GetNeededExpertiseHard(int targetLevel) =>
    Math.Max(0, 6 + 3 * targetLevel);

  public static int ResolveCapValue(
    int preset,
    ReforgeCharacterInput input,
    BridgeCharacterStats? stats)
  {
    var level = input.Level;
    var targetLevel = input.TargetLevel;
    return preset switch
    {
      MeleeHitCap => ResolveRatingCap(
        ReforgeStat.Hit,
        level,
        GetNeededMeleeHit(targetLevel),
        GetMeleeHitBonus(stats)),
      SpellHitCap => ResolveSpellHitCap(input, stats, level, targetLevel),
      MeleeDwHitCap => ResolveRatingCap(
        ReforgeStat.Hit,
        level,
        GetNeededMeleeHit(targetLevel) + 19,
        GetMeleeHitBonus(stats)),
      ExpertiseSoftCap => ResolveRatingCap(
        ReforgeStat.Expertise,
        level,
        GetNeededExpertiseSoft(targetLevel),
        GetExpertiseBonus(stats, level)),
      ExpertiseHardCap => ResolveRatingCap(
        ReforgeStat.Expertise,
        level,
        GetNeededExpertiseHard(targetLevel),
        GetExpertiseBonus(stats, level)),
      _ => 0
    };
  }

  private static int ResolveSpellHitCap(
    ReforgeCharacterInput input,
    BridgeCharacterStats? stats,
    int level,
    int targetLevel)
  {
    var result = ResolveRatingCap(
      ReforgeStat.Hit,
      level,
      GetNeededSpellHit(targetLevel),
      GetSpellHitBonus(stats));

    var conversions = StatConversions.GetConversion(
      input.ClassToken,
      input.SpecializationIndex,
      level);
    if (conversions.TryGetValue((int)ReforgeStat.Expertise, out var targets)
        && targets.TryGetValue((int)ReforgeStat.Hit, out var factor))
    {
      var expertiseRating = stats?.Expertise?.Rating ?? 0;
      result += (int)Math.Floor(expertiseRating * factor);
    }

    return result;
  }

  private static int ResolveRatingCap(
    ReforgeStat stat,
    int level,
    int needed,
    double bonus) =>
    Math.Max(0, (int)Math.Ceiling(
      RatingPerPoint(stat, level) * Math.Max(0, needed - bonus)));

  private static double GetMeleeHitBonus(BridgeCharacterStats? stats) =>
    stats?.Hit?.Melee?.Modifier
    ?? stats?.Hit?.Melee?.Chance
    ?? 0;

  private static double GetSpellHitBonus(BridgeCharacterStats? stats) =>
    stats?.Hit?.Spell?.Modifier
    ?? stats?.Hit?.Spell?.Chance
    ?? 0;

  private static double GetExpertiseBonus(BridgeCharacterStats? stats, int level)
  {
    var total = stats?.Expertise?.Main ?? 0;
    var rating = stats?.Expertise?.Rating ?? 0;
    if (rating <= 0)
    {
      return total;
    }

    var ratingBonus = rating / RatingPerPoint(ReforgeStat.Expertise, level);
    return total - ratingBonus;
  }
}
