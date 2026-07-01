using PandaWOW.Launcher.Diagnostics;

namespace PandaWOW.Launcher.Networking;

public sealed class NewsFeedClient : INewsFeedClient, IDisposable
{
    private readonly PandaWowWebsiteNewsClient _websiteClient;
    private readonly ILauncherApiClient _legacyApiClient;

    public NewsFeedClient(
        LauncherApiOptions options,
        ILauncherApiClient legacyApiClient)
    {
        _websiteClient = new PandaWowWebsiteNewsClient(options);
        _legacyApiClient = legacyApiClient;
    }

    public async Task<IReadOnlyList<LauncherNewsDto>> GetNewsAsync(
        string launcherLanguage,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var news = await _websiteClient.GetNewsAsync(cancellationToken);
            LauncherLog.Info(
                "News",
                $"Primary website news channel succeeded. Items={news.Count}.");
            return news;
        }
        catch (Exception error) when (
            error is HttpRequestException
            or TaskCanceledException
            or InvalidDataException)
        {
            LauncherLog.Error(
                "News",
                "Primary website news channel failed; falling back to legacy API.",
                error);
        }

        var legacyNews = await _legacyApiClient.GetNewsAsync(
            launcherLanguage,
            cancellationToken);
        LauncherLog.Info(
            "News",
            $"Legacy API news fallback succeeded. Items={legacyNews.Count}.");
        return legacyNews;
    }

    public Task<string> GetArticleTextAsync(
        Uri articleUri,
        CancellationToken cancellationToken = default) =>
        _websiteClient.GetArticleTextAsync(articleUri, cancellationToken);

    public void Dispose() => _websiteClient.Dispose();
}
