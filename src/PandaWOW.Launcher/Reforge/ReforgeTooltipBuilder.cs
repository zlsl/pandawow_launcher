using PandaWOW.Launcher.Bridge;

namespace PandaWOW.Launcher.Reforge;

public static class ReforgeTooltipBuilder
{
  public static string BuildCurrent(BridgeItemRecord item) =>
    Build(item.ReforgeId, item.ResolvedItemStats, item.ReforgeLines);

  public static string BuildSuggestion(
    int? src,
    int? dst,
    int[] itemStats,
    int amount) =>
    FormatSummary(src, dst, amount, itemStats);

  public static string Build(int? reforgeId, int[] itemStats, IReadOnlyList<string> reforgeLines)
  {
    var (src, dst) = ReforgeTable.DecodeReforgeId(reforgeId);
    if (src is null || dst is null)
    {
      return BuildFallback(reforgeLines);
    }

    var sourceIndex = src.Value - 1;
    var sourceRating = sourceIndex >= 0 && sourceIndex < itemStats.Length
      ? itemStats[sourceIndex]
      : 0;
    var amount = sourceRating > 0
      ? ReforgeTable.CalculateAmount(sourceRating)
      : TryParseAmount(reforgeLines);
    return FormatSummary(src, dst, amount, itemStats, reforgeLines);
  }

  private static string FormatSummary(
    int? src,
    int? dst,
    int amount,
    int[] itemStats,
    IReadOnlyList<string>? reforgeLines = null)
  {
    if (src is null || dst is null) return BuildFallback(reforgeLines ?? []);

    var sourceName = ReforgeStatExtensions.ToRussianName(ReforgeStatExtensions.FromIndex(src.Value));
    var destinationName = ReforgeStatExtensions.ToRussianName(ReforgeStatExtensions.FromIndex(dst.Value));
    if (amount <= 0)
    {
      return $"Перековка: {sourceName} → {destinationName}";
    }

    return $"Перековка: {sourceName} → {destinationName} (−{amount} / +{amount})";
  }

  private static string BuildFallback(IReadOnlyList<string> reforgeLines)
  {
    var useful = reforgeLines
      .Where(line => !string.IsNullOrWhiteSpace(line))
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .Take(3)
      .ToArray();
    return useful.Length == 0 ? string.Empty : $"Перековка: {string.Join("; ", useful)}";
  }

  private static int TryParseAmount(IReadOnlyList<string> reforgeLines)
  {
    foreach (var line in reforgeLines)
    {
      var match = System.Text.RegularExpressions.Regex.Match(line, @"(\d+)");
      if (match.Success && int.TryParse(match.Groups[1].Value, out var amount))
      {
        return amount;
      }
    }

    return 0;
  }
}
