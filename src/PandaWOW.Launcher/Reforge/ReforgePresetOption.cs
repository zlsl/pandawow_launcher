namespace PandaWOW.Launcher.Reforge;

public sealed record ReforgePresetOption(string Name, bool IsCustom)
{
  public string DisplayName => IsCustom ? $"★ {Name}" : Name;

  public override string ToString() => DisplayName;
}
