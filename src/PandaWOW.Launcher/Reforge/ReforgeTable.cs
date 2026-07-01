namespace PandaWOW.Launcher.Reforge;

public static class ReforgeTable
{
  private static readonly (int Src, int Dst)[] Pairs =
  [
    (1, 2), (1, 3), (1, 4), (1, 5), (1, 6), (1, 7), (1, 8),
    (2, 1), (2, 3), (2, 4), (2, 5), (2, 6), (2, 7), (2, 8),
    (3, 1), (3, 2), (3, 4), (3, 5), (3, 6), (3, 7), (3, 8),
    (4, 1), (4, 2), (4, 3), (4, 5), (4, 6), (4, 7), (4, 8),
    (5, 1), (5, 2), (5, 3), (5, 4), (5, 6), (5, 7), (5, 8),
    (6, 1), (6, 2), (6, 3), (6, 4), (6, 5), (6, 7), (6, 8),
    (7, 1), (7, 2), (7, 3), (7, 4), (7, 5), (7, 6), (7, 8),
    (8, 1), (8, 2), (8, 3), (8, 4), (8, 5), (8, 6), (8, 7)
  ];

  public static int PairCount => Pairs.Length;

  public static (int Src, int Dst) GetPair(int tableIndex)
  {
    if (tableIndex < 1 || tableIndex > Pairs.Length)
    {
      throw new ArgumentOutOfRangeException(nameof(tableIndex));
    }

    return Pairs[tableIndex - 1];
  }

  public static int? DecodeTableIndex(int? reforgeId)
  {
    if (reforgeId is null or 0) return null;
    var index = reforgeId.Value - ReforgeConstants.ReforgeTableBase;
    if (index < 1 || index > Pairs.Length) return null;
    return index;
  }

  public static int EncodeReforgeId(int tableIndex) =>
    ReforgeConstants.ReforgeTableBase + tableIndex;

  public static (int? Src, int? Dst) DecodeReforgeId(int? reforgeId)
  {
    var index = DecodeTableIndex(reforgeId);
    if (index is null) return (null, null);
    var pair = GetPair(index.Value);
    return (pair.Src, pair.Dst);
  }

  public static int? FindTableIndex(int src, int dst)
  {
    for (var index = 0; index < Pairs.Length; index++)
    {
      if (Pairs[index].Src == src && Pairs[index].Dst == dst)
      {
        return index + 1;
      }
    }

    return null;
  }

  public static int CalculateAmount(int sourceRating) =>
    (int)Math.Floor(sourceRating * ReforgeConstants.ReforgeCoeff);
}
