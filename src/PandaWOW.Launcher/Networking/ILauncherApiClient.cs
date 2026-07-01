namespace PandaWOW.Launcher.Networking;

public interface ILauncherApiClient
{
    Task<LauncherManifest> GetLauncherDataAsync(
        string launcherLanguage,
        string gameLanguage,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LauncherNewsDto>> GetNewsAsync(
        string launcherLanguage,
        CancellationToken cancellationToken = default);
}
