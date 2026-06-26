namespace PandaWOW.Launcher.Localization;

public sealed record GraphicsApiOption(string Code, string DisplayName)
{
    public override string ToString() => DisplayName;
}
