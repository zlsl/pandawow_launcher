namespace PandaWOW.Launcher.Reforge;

public enum ReforgeStat
{
    Spirit = 1,
    Dodge = 2,
    Parry = 3,
    Hit = 4,
    Crit = 5,
    Haste = 6,
    Expertise = 7,
    Mastery = 8
}

public static class ReforgeStatExtensions
{
    public static string ToRussianName(this ReforgeStat stat) => stat switch
    {
        ReforgeStat.Spirit => "Дух",
        ReforgeStat.Dodge => "Уклонение",
        ReforgeStat.Parry => "Парирование",
        ReforgeStat.Hit => "Меткость",
        ReforgeStat.Crit => "Крит",
        ReforgeStat.Haste => "Скорость",
        ReforgeStat.Expertise => "Мастерство",
        ReforgeStat.Mastery => "Искусность",
        _ => stat.ToString()
    };

    public static int ToIndex(this ReforgeStat stat) => (int)stat;

    public static ReforgeStat FromIndex(int index) =>
        index is >= 1 and <= 8 ? (ReforgeStat)index : ReforgeStat.Spirit;
}

public sealed record ReforgeStatOption(int Id, string Name)
{
  public static IReadOnlyList<ReforgeStatOption> All { get; } =
    Enum.GetValues<ReforgeStat>()
      .Select(stat => new ReforgeStatOption(stat.ToIndex(), stat.ToRussianName()))
      .ToArray();

  public static IReadOnlyList<ReforgeStatOption> AllFor(ReforgeCharacterInput input) =>
    Enum.GetValues<ReforgeStat>()
      .Select(stat => new ReforgeStatOption(
        stat.ToIndex(),
        ReforgeStatDisplay.GetStatDisplayName(stat, input)))
      .ToArray();
}
