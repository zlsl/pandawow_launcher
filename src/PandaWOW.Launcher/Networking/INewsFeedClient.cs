namespace PandaWOW.Launcher.Networking;

public interface INewsFeedClient
{
    Task<IReadOnlyList<LauncherNewsDto>> GetNewsAsync(
        string launcherLanguage,
        CancellationToken cancellationToken = default);

    Task<string> GetArticleTextAsync(
        Uri articleUri,
        CancellationToken cancellationToken = default);
}
