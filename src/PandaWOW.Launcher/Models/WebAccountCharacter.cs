namespace PandaWOW.Launcher.Models;

public sealed record WebAccountCharacter(
    string Name,
    int ClassId,
    string ClassName,
    string Faction,
    string Race,
    int Level,
    string PlayTime,
    string ArmoryUrl);
