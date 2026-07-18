using System.Diagnostics;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.Updates;

/// <summary>
/// Downloads the legacy companion launcher into the game directory during client updates.
/// Does not participate in this launcher's GitHub self-update channel.
/// </summary>
public sealed class LegacyLauncherEnsureService(GameFileDownloader downloader)
{
    public async Task EnsureAsync(
        string gameDirectory,
        string launcherUrl,
        string launcherVersion,
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDirectory);

        if (string.IsNullOrWhiteSpace(launcherUrl))
        {
            LauncherLog.Info(
                "LegacyLauncher",
                "Skipped: launcherInfo.launcherUrl is empty.");
            return;
        }

        var fileName = GetFileNameFromUrl(launcherUrl);
        var target = SafeGamePath.Resolve(gameDirectory, fileName);
        var expectedVersion = launcherVersion.Trim();

        if (IsUpToDate(target, expectedVersion))
        {
            LauncherLog.Info(
                "LegacyLauncher",
                $"Already up to date. Path={target}, Version={expectedVersion}.");
            return;
        }

        LauncherLog.Info(
            "LegacyLauncher",
            $"Download required. Path={target}, ExpectedVersion="
            + $"{(string.IsNullOrEmpty(expectedVersion) ? "<none>" : expectedVersion)}, "
            + $"Url={launcherUrl}.");

        progress?.Report(new LauncherProgress(
            0,
            "Legacy-лаунчер",
            $"Загрузка {fileName}"));

        var item = new FileUpdateItem(
            new PatchFileDto
            {
                FileName = fileName,
                Url = launcherUrl.Trim(),
                Hash = string.Empty,
                Size = 0
            },
            File.Exists(target)
                ? FileUpdateReason.HashMismatch
                : FileUpdateReason.Missing);

        await downloader.DownloadAsync(
            gameDirectory,
            [item],
            progress,
            cancellationToken);

        LauncherLog.Info(
            "LegacyLauncher",
            $"Download completed. Path={target}, "
            + $"InstalledVersion={ReadFileVersion(target) ?? "<unavailable>"}.");
    }

    private static bool IsUpToDate(string target, string expectedVersion)
    {
        if (!File.Exists(target))
        {
            return false;
        }

        if (string.IsNullOrEmpty(expectedVersion))
        {
            return true;
        }

        var installed = ReadFileVersion(target);
        return !string.IsNullOrEmpty(installed)
            && installed.Equals(expectedVersion, StringComparison.OrdinalIgnoreCase);
    }

    private static string? ReadFileVersion(string path)
    {
        try
        {
            var version = FileVersionInfo.GetVersionInfo(path).FileVersion;
            return string.IsNullOrWhiteSpace(version) ? null : version.Trim();
        }
        catch (Exception error)
        {
            LauncherLog.Warning(
                "LegacyLauncher",
                $"Could not read FileVersion from {path}: {error.Message}");
            return null;
        }
    }

    private static string GetFileNameFromUrl(string url)
    {
        string path;
        if (Uri.TryCreate(url.Trim(), UriKind.Absolute, out var absolute))
        {
            path = absolute.AbsolutePath;
        }
        else
        {
            path = url.Trim();
            var queryIndex = path.IndexOf('?');
            if (queryIndex >= 0)
            {
                path = path[..queryIndex];
            }
        }

        var fileName = Path.GetFileName(path.Replace('\\', '/'));
        return string.IsNullOrWhiteSpace(fileName)
            ? "PandaWoWLauncher.exe"
            : fileName;
    }
}
