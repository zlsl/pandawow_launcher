namespace PandaWOW.Launcher.Models;

public sealed record WebAccountMainInfo(
    string Realm,
    string Email,
    string Phone,
    string GoldBalance,
    string SilverBalance,
    string LastLogin,
    string LastIp,
    string TwoFactorAuthentication,
    string PremiumAccount,
    string PremiumTransmogrification,
    string Banned,
    string Muted,
    IReadOnlyList<WebAccountCharacter>? Characters = null);
