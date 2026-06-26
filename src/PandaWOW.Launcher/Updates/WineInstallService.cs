using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using PandaWOW.Launcher.Configuration;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.Updates;

public sealed class WineInstallService : IDisposable
{
    private const string ReleasesUrl =
        "https://api.github.com/repos/Kron4ek/Wine-Builds/releases?per_page=20";
    private const string AssetSuffix = "-staging-amd64-wow64.tar.xz";

    private readonly ILauncherConfigurationStore _configurationStore;
    private readonly HttpClient _httpClient;
    private WineUpdateInfo? _cachedUpdateInfo;

    public WineInstallService(
        LauncherApiOptions apiOptions,
        ILauncherConfigurationStore configurationStore)
    {
        _configurationStore = configurationStore;
        _httpClient = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseProxy = true,
            Proxy = apiOptions.Proxy
        })
        {
            Timeout = TimeSpan.FromMinutes(30)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(apiOptions.UserAgent);
        _httpClient.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static string LauncherDirectory => LauncherPaths.WritableDataDirectory;

    public static string WineDirectory => Path.Combine(LauncherDirectory, "wine");

    public static string WineBinaryPath => Path.Combine(WineDirectory, "bin", "wine");

    public static string WinePrefixPath => Path.Combine(WineDirectory, ".pandawow");

    public bool IsInstalled() => File.Exists(WineBinaryPath);

    public string? GetInstalledVersion() => _configurationStore.Current.WineVersion;

    public async Task<WineUpdateInfo?> GetUpdateInfoAsync(
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsLinux() || !IsInstalled())
        {
            return null;
        }

        if (_cachedUpdateInfo is not null)
        {
            return _cachedUpdateInfo;
        }

        var latest = await GetLatestReleaseAsync(cancellationToken);
        if (latest is null)
        {
            return null;
        }

        var installedVersion = GetInstalledVersion();
        if (string.IsNullOrWhiteSpace(installedVersion)
            || CompareWineVersions(latest.Version, installedVersion) > 0)
        {
            _cachedUpdateInfo = latest;
            return latest;
        }

        return null;
    }

    public async Task<bool> IsUpdateAvailableAsync(CancellationToken cancellationToken = default) =>
        await GetUpdateInfoAsync(cancellationToken) is not null;

    public async Task EnsureInstalledAsync(
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        if (IsInstalled())
        {
            return;
        }

        var latest = await GetLatestReleaseAsync(cancellationToken)
            ?? throw new InvalidOperationException(
                "Не удалось найти подходящий релиз Wine на GitHub.");
        await DownloadAndInstallAsync(latest, progress, cancellationToken);
    }

    public async Task UpdateAsync(
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("Wine устанавливается только на Linux.");
        }

        var latest = await GetLatestReleaseAsync(cancellationToken)
            ?? throw new InvalidOperationException(
                "Не удалось найти подходящий релиз Wine на GitHub.");
        await DownloadAndInstallAsync(latest, progress, cancellationToken);
        _cachedUpdateInfo = null;
    }

    public void InvalidateUpdateCache() => _cachedUpdateInfo = null;

    private async Task<WineUpdateInfo?> GetLatestReleaseAsync(
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(ReleasesUrl, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var releases = await JsonSerializer.DeserializeAsync(
                           stream,
                           WineReleaseJsonContext.Default.WineReleaseDtoArray,
                           cancellationToken)
                       ?? [];

        foreach (var release in releases)
        {
            if (!release.Name.StartsWith("Wine ", StringComparison.Ordinal))
            {
                continue;
            }

            var assetName = $"wine-{release.TagName}{AssetSuffix}";
            var asset = release.Assets.FirstOrDefault(
                item => string.Equals(item.Name, assetName, StringComparison.Ordinal));
            if (asset is null || string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl))
            {
                continue;
            }

            var expectedSha256 = ParseSha256(release.Body, assetName);
            return new WineUpdateInfo(
                release.TagName,
                assetName,
                asset.BrowserDownloadUrl,
                expectedSha256);
        }

        return null;
    }

    private async Task DownloadAndInstallAsync(
        WineUpdateInfo release,
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(new LauncherProgress(
            0,
            "Wine",
            $"Скачивание Wine {release.Version}"));

        var archivePath = Path.Combine(LauncherDirectory, "wine.download.tmp");
        var extractDirectory = Path.Combine(LauncherDirectory, "wine.extract.tmp");
        try
        {
            await DownloadFileAsync(
                release.DownloadUrl,
                archivePath,
                progress,
                release.Version,
                cancellationToken);

            if (!string.IsNullOrWhiteSpace(release.ExpectedSha256))
            {
                await VerifySha256Async(archivePath, release.ExpectedSha256, cancellationToken);
            }

            progress?.Report(new LauncherProgress(
                90,
                "Wine",
                $"Распаковка Wine {release.Version}"));

            if (Directory.Exists(extractDirectory))
            {
                Directory.Delete(extractDirectory, true);
            }

            Directory.CreateDirectory(extractDirectory);
            await ExtractArchiveAsync(archivePath, extractDirectory, cancellationToken);
            await InstallExtractedWineAsync(extractDirectory, cancellationToken);

            await _configurationStore.UpdateAsync(
                configuration => configuration.WineVersion = release.Version,
                cancellationToken);

            progress?.Report(new LauncherProgress(
                100,
                "Wine",
                $"Wine {release.Version} установлен"));
            LauncherLog.Info(
                "Wine",
                $"Wine {release.Version} installed to {WineDirectory}.");
        }
        finally
        {
            TryDeleteFile(archivePath);
            TryDeleteDirectory(extractDirectory);
        }
    }

    private async Task DownloadFileAsync(
        string url,
        string destinationPath,
        IProgress<LauncherProgress>? progress,
        string version,
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(
            url,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? 0;
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var destination = new FileStream(
            destinationPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            256 * 1024,
            FileOptions.Asynchronous);

        var buffer = new byte[256 * 1024];
        long downloaded = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            downloaded += read;
            if (totalBytes > 0)
            {
                var percentage = Math.Clamp(downloaded * 80.0 / totalBytes, 0, 80);
                progress?.Report(new LauncherProgress(
                    percentage,
                    "Wine",
                    $"Скачивание Wine {version}: {FormatBytes(downloaded)} / {FormatBytes(totalBytes)}"));
            }
        }
    }

    private static async Task VerifySha256Async(
        string filePath,
        string expectedSha256,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        var actual = Convert.ToHexString(hash);
        if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"SHA256 Wine не совпал. Ожидалось {expectedSha256}, получено {actual}.");
        }
    }

    private static async Task ExtractArchiveAsync(
        string archivePath,
        string extractDirectory,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("tar")
        {
            WorkingDirectory = extractDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("-xJf");
        startInfo.ArgumentList.Add(archivePath);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Не удалось запустить tar для распаковки Wine.");

        var stderr = await process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"tar завершился с кодом {process.ExitCode}: {stderr.Trim()}");
        }
    }

    private static async Task InstallExtractedWineAsync(
        string extractDirectory,
        CancellationToken cancellationToken)
    {
        var extractedRoot = Directory.GetDirectories(extractDirectory).FirstOrDefault()
            ?? throw new InvalidDataException("Архив Wine не содержит корневой каталог.");

        if (Directory.Exists(WineDirectory))
        {
            Directory.Delete(WineDirectory, true);
        }

        Directory.Move(extractedRoot, WineDirectory);
        await MakeWineBinariesExecutableAsync(cancellationToken);
    }

    private static async Task MakeWineBinariesExecutableAsync(CancellationToken cancellationToken)
    {
        var binDirectory = Path.Combine(WineDirectory, "bin");
        if (!Directory.Exists(binDirectory))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(binDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var startInfo = new ProcessStartInfo("chmod")
            {
                UseShellExecute = false,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("+x");
            startInfo.ArgumentList.Add(file);

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                continue;
            }

            await process.WaitForExitAsync(cancellationToken);
        }
    }

    private static string? ParseSha256(string releaseBody, string assetName)
    {
        foreach (var line in releaseBody.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.EndsWith(assetName, StringComparison.Ordinal))
            {
                continue;
            }

            var match = Regex.Match(trimmed, @"^([0-9a-fA-F]{64})\s+");
            if (match.Success)
            {
                return match.Groups[1].Value;
            }
        }

        return null;
    }

    internal static int CompareWineVersions(string left, string right)
    {
        var leftParts = ParseVersionParts(left);
        var rightParts = ParseVersionParts(right);
        var length = Math.Max(leftParts.Length, rightParts.Length);
        for (var index = 0; index < length; index++)
        {
            var leftValue = index < leftParts.Length ? leftParts[index] : 0;
            var rightValue = index < rightParts.Length ? rightParts[index] : 0;
            if (leftValue != rightValue)
            {
                return leftValue.CompareTo(rightValue);
            }
        }

        return 0;
    }

    private static int[] ParseVersionParts(string value)
    {
        return value
            .Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => int.TryParse(part, out var number) ? number : 0)
            .ToArray();
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["Б", "КБ", "МБ", "ГБ"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.##} {units[unit]}";
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception error)
        {
            LauncherLog.Warning("Wine", $"Could not delete temporary file {path}: {error.Message}");
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, true);
            }
        }
        catch (Exception error)
        {
            LauncherLog.Warning("Wine", $"Could not delete temporary directory {path}: {error.Message}");
        }
    }

    public void Dispose() => _httpClient.Dispose();
}

public sealed record WineUpdateInfo(
    string Version,
    string AssetName,
    string DownloadUrl,
    string? ExpectedSha256);
