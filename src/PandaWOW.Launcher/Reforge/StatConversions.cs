namespace PandaWOW.Launcher.Reforge;

public static class StatConversions
{
  public static Dictionary<int, Dictionary<int, double>> GetConversion(
    string? classToken,
    int? specializationIndex,
    int level)
  {
    var result = new Dictionary<int, Dictionary<int, double>>();
    var className = classToken?.ToUpperInvariant() ?? string.Empty;
    var spec = specializationIndex ?? 0;

    switch (className)
    {
      case "PRIEST":
        Add(result, (int)ReforgeStat.Expertise, (int)ReforgeStat.Hit, 1);
        if (spec == 3 && level >= 20)
        {
          Add(result, (int)ReforgeStat.Spirit, (int)ReforgeStat.Hit, 1);
        }
        break;
      case "MAGE":
      case "WARLOCK":
        Add(result, (int)ReforgeStat.Expertise, (int)ReforgeStat.Hit, 1);
        break;
      case "DRUID":
        if (spec == 1)
        {
          if (level >= 64)
          {
            Add(result, (int)ReforgeStat.Spirit, (int)ReforgeStat.Hit, 1);
          }
          Add(result, (int)ReforgeStat.Expertise, (int)ReforgeStat.Hit, 1);
        }
        else if (spec == 4)
        {
          Add(result, (int)ReforgeStat.Expertise, (int)ReforgeStat.Hit, 1);
        }
        break;
      case "SHAMAN":
        if (spec == 1)
        {
          Add(result, (int)ReforgeStat.Spirit, (int)ReforgeStat.Hit, 1);
          Add(result, (int)ReforgeStat.Expertise, (int)ReforgeStat.Hit, 1);
        }
        else if (spec == 3)
        {
          Add(result, (int)ReforgeStat.Expertise, (int)ReforgeStat.Hit, 1);
        }
        break;
      case "MONK":
        if (spec == 2)
        {
          Add(result, (int)ReforgeStat.Spirit, (int)ReforgeStat.Hit, 0.5);
          Add(result, (int)ReforgeStat.Spirit, (int)ReforgeStat.Expertise, 0.5);
        }
        break;
      case "PALADIN":
        if (spec == 1)
        {
          Add(result, (int)ReforgeStat.Expertise, (int)ReforgeStat.Hit, 1);
        }
        break;
    }

    return result;
  }

  private static void Add(
    Dictionary<int, Dictionary<int, double>> map,
    int source,
    int destination,
    double factor)
  {
    if (!map.TryGetValue(source, out var targets))
    {
      targets = new Dictionary<int, double>();
      map[source] = targets;
    }

    targets[destination] = factor;
  }
}
