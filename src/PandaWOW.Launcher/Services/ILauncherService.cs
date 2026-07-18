namespace PandaWOW.Launcher.Services;

public interface ILauncherService
{
    Task<LauncherOperationResult> StartGameAsync(
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<LauncherOperationResult> DownloadAndStartAsync(
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<LauncherOperationResult> DownloadClientAsync(
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<LauncherOperationResult> CheckFilesAsync(
        IProgress<LauncherProgress>? progress = null,
        bool forceFullVerification = false,
        CancellationToken cancellationToken = default);

    Task<LauncherOperationResult> UpdateClientAsync(
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<bool> IsWineUpdateAvailableAsync(CancellationToken cancellationToken = default);

    Task<WineUpdateStatus?> GetWineUpdateStatusAsync(
        CancellationToken cancellationToken = default);

    Task<LauncherOperationResult> UpdateWineAsync(
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetRealmsAsync(
        CancellationToken cancellationToken = default);

    Task<string> GetLogonHostAsync(
        CancellationToken cancellationToken = default);
}

public enum ClientState
{
    Unknown,
    Missing,
    Incomplete,
    Ready
}

public sealed record LauncherOperationResult(
    bool IsSuccess,
    string Message,
    ClientState ClientState = ClientState.Unknown,
    ClientOperationSummary? Summary = null);

public sealed record ClientOperationSummary(
    int CheckedFiles,
    int DownloadedFiles,
    int DeletedFiles,
    long DownloadBytes,
    string ManifestVersion,
    string ManifestSource,
    string ManifestPreview,
    DateTimeOffset CompletedAt);

public sealed record LauncherProgress(
    double Percentage,
    string Stage,
    string Detail,
    TimeSpan? RemainingTime = null,
    string? CurrentFile = null,
    int? CurrentFileIndex = null,
    int? TotalFiles = null,
    double? BytesPerSecond = null,
    long? ProcessedBytes = null,
    long? TotalBytes = null,
    long? CurrentFileProcessedBytes = null,
    long? CurrentFileTotalBytes = null);

public sealed record WineUpdateStatus(
    string InstalledVersion,
    string LatestVersion);
