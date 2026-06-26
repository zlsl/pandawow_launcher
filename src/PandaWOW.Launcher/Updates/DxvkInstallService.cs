using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using PandaWOW.Launcher.Configuration;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.Updates;

public sealed class DxvkInstallService : IDisposable
{
    private static readonly HashSet<string> SupportedLibraries =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "d3d8.dll",
            "d3d9.dll",
            "d3d10core.dll",
            "d3d11.dll",
            "dxgi.dll"
        };

    private const string LatestReleaseUrl =
        "https://api.github.com/repos/doitsujin/dxvk/releases/latest";
    private const string InstalledFilesManifest = ".pandawow-dxvk-files";

    private readonly ILauncherConfigurationStore _configurationStore;
    private readonly HttpClient _httpClient;
    private DxvkReleaseInfo? _cachedRelease;

    public DxvkInstallService(
        LauncherApiOptions options,
        ILauncherConfigurationStore configurationStore)
    {
        _configurationStore = configurationStore;
        _httpClient = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression =
                DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseProxy = true,
            Proxy = options.Proxy
        })
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
        _httpClient.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        _httpClient.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    public static string DxvkDirectory =>
        Path.Combine(LauncherPaths.WritableDataDirectory, "dxvk");

    public async Task UpdateAndSynchronizeAsync(
        string gameDirectory,
        bool enabled,
        bool use32BitClient,
        bool enableHud,
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default,
        bool ensureLatest = true)
    {
        if (ensureLatest || enabled)
        {
            await EnsureLatestAsync(progress, cancellationToken);
        }
        SynchronizeLibraries(
            gameDirectory,
            enabled,
            use32BitClient,
            enableHud && enabled);
    }

    public void SynchronizeInstalledLibraries(
        string gameDirectory,
        bool enabled,
        bool use32BitClient,
        bool enableHud)
    {
        if (enabled && !IsInstalled())
        {
            throw new InvalidOperationException(
                "DXVK ещё не загружен. Выполните обновление клиента.");
        }

        SynchronizeLibraries(
            gameDirectory,
            enabled,
            use32BitClient,
            enableHud);
    }

    public void Dispose() => _httpClient.Dispose();

    private bool IsInstalled() =>
        Directory.Exists(Path.Combine(DxvkDirectory, "x32"))
        && Directory.Exists(Path.Combine(DxvkDirectory, "x64"));

    public async Task EnsureLatestAsync(
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken)
    {
        var release = await GetLatestReleaseAsync(cancellationToken);
        if (IsInstalled()
            && string.Equals(
                _configurationStore.Current.DxvkVersion,
                release.Version,
                StringComparison.OrdinalIgnoreCase))
        {
            LauncherLog.Info("DXVK", $"DXVK {release.Version} is already installed.");
            return;
        }

        await DownloadAndInstallAsync(release, progress, cancellationToken);
    }

    private async Task<DxvkReleaseInfo> GetLatestReleaseAsync(
        CancellationToken cancellationToken)
    {
        if (_cachedRelease is not null)
        {
            return _cachedRelease;
        }

        using var response = await _httpClient.GetAsync(
            LatestReleaseUrl,
            cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var release = await JsonSerializer.DeserializeAsync(
                          stream,
                          LauncherJsonContext.Default.DxvkReleaseDto,
                          cancellationToken)
                      ?? throw new JsonException("GitHub returned an empty DXVK release.");
        if (release.Draft || release.Prerelease)
        {
            throw new InvalidDataException(
                $"Latest DXVK release {release.TagName} is not stable.");
        }

        var version = release.TagName.TrimStart('v', 'V');
        var expectedName = $"dxvk-{version}.tar.gz";
        var asset = release.Assets.FirstOrDefault(item =>
            item.Name.Equals(expectedName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException(
                $"DXVK release {release.TagName} has no {expectedName} asset.");
        var sha256 = asset.Digest?.StartsWith(
                "sha256:",
                StringComparison.OrdinalIgnoreCase) == true
            ? asset.Digest[7..]
            : null;

        _cachedRelease = new DxvkReleaseInfo(
            version,
            asset.Name,
            asset.BrowserDownloadUrl,
            asset.Size,
            sha256);
        return _cachedRelease;
    }

    private async Task DownloadAndInstallAsync(
        DxvkReleaseInfo release,
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken)
    {
        var archivePath = Path.Combine(
            LauncherPaths.WritableDataDirectory,
            "dxvk.download.tmp");
        var extractDirectory = Path.Combine(
            LauncherPaths.WritableDataDirectory,
            "dxvk.extract.tmp");
        try
        {
            progress?.Report(new LauncherProgress(
                0,
                "DXVK",
                $"Скачивание DXVK {release.Version}"));
            await DownloadAsync(
                release,
                archivePath,
                progress,
                cancellationToken);
            if (!string.IsNullOrWhiteSpace(release.Sha256))
            {
                await VerifySha256Async(
                    archivePath,
                    release.Sha256,
                    cancellationToken);
            }

            if (Directory.Exists(extractDirectory))
            {
                Directory.Delete(extractDirectory, true);
            }

            Directory.CreateDirectory(extractDirectory);
            progress?.Report(new LauncherProgress(
                92,
                "DXVK",
                $"Распаковка DXVK {release.Version}"));
            await ExtractLibrariesAsync(
                archivePath,
                extractDirectory,
                cancellationToken);

            if (Directory.Exists(DxvkDirectory))
            {
                Directory.Delete(DxvkDirectory, true);
            }

            Directory.Move(extractDirectory, DxvkDirectory);
            await _configurationStore.UpdateAsync(
                configuration => configuration.DxvkVersion = release.Version,
                cancellationToken);
            progress?.Report(new LauncherProgress(
                100,
                "DXVK",
                $"DXVK {release.Version} установлен"));
            LauncherLog.Info(
                "DXVK",
                $"DXVK {release.Version} installed to {DxvkDirectory}.");
        }
        finally
        {
            TryDeleteFile(archivePath);
            if (Directory.Exists(extractDirectory))
            {
                Directory.Delete(extractDirectory, true);
            }
        }
    }

    private async Task DownloadAsync(
        DxvkReleaseInfo release,
        string destinationPath,
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(
            release.DownloadUrl,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();
        var totalBytes = response.Content.Headers.ContentLength ?? release.Size;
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
            var percentage = totalBytes > 0
                ? Math.Min(90, downloaded * 90d / totalBytes)
                : 0;
            progress?.Report(new LauncherProgress(
                percentage,
                "DXVK",
                $"{FormatBytes(downloaded)} / {FormatBytes(totalBytes)}"));
        }
    }

    private static async Task ExtractLibrariesAsync(
        string archivePath,
        string destination,
        CancellationToken cancellationToken)
    {
        await using var archive = File.OpenRead(archivePath);
        await using var gzip = new GZipStream(
            archive,
            CompressionMode.Decompress,
            leaveOpen: false);
        using var reader = new TarReader(gzip);
        var extracted = 0;
        while (await reader.GetNextEntryAsync(
                   copyData: false,
                   cancellationToken) is { } entry)
        {
            if (entry.EntryType is not TarEntryType.RegularFile
                || entry.DataStream is null)
            {
                continue;
            }

            var normalized = entry.Name.Replace('\\', '/');
            var architecture = normalized.Contains(
                "/x64/",
                StringComparison.OrdinalIgnoreCase)
                ? "x64"
                : normalized.Contains(
                    "/x32/",
                    StringComparison.OrdinalIgnoreCase)
                    ? "x32"
                    : null;
            var fileName = Path.GetFileName(normalized);
            if (architecture is null || !SupportedLibraries.Contains(fileName))
            {
                continue;
            }

            var architectureDirectory = Path.Combine(destination, architecture);
            Directory.CreateDirectory(architectureDirectory);
            var outputPath = Path.Combine(architectureDirectory, fileName);
            await using var output = new FileStream(
                outputPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                64 * 1024,
                FileOptions.Asynchronous);
            await entry.DataStream.CopyToAsync(output, cancellationToken);
            extracted++;
        }

        if (extracted < 10)
        {
            throw new InvalidDataException(
                $"DXVK archive contains only {extracted} supported DLL files.");
        }
    }

    private static void SynchronizeLibraries(
        string gameDirectory,
        bool enabled,
        bool use32BitClient,
        bool enableHud)
    {
        Directory.CreateDirectory(gameDirectory);
        var manifestPath = Path.Combine(gameDirectory, InstalledFilesManifest);
        var previouslyInstalled = File.Exists(manifestPath)
            ? File.ReadAllLines(manifestPath)
                .Where(SupportedLibraries.Contains)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : [];

        var architecture = use32BitClient ? "x32" : "x64";
        var sourceDirectory = Path.Combine(DxvkDirectory, architecture);
        if (enabled && !Directory.Exists(sourceDirectory))
        {
            throw new DirectoryNotFoundException(
                $"DXVK architecture directory not found: {sourceDirectory}");
        }

        foreach (var fileName in previouslyInstalled)
        {
            var path = SafeGamePath.Resolve(gameDirectory, fileName);
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }

        if (!enabled)
        {
            TryDeleteFile(manifestPath);
            UpdateDxvkConfiguration(gameDirectory, false);
            LauncherLog.Info("DXVK", "DXVK libraries removed from game directory.");
            return;
        }

        var installed = new List<string>();
        foreach (var sourcePath in Directory.EnumerateFiles(sourceDirectory, "*.dll"))
        {
            var fileName = Path.GetFileName(sourcePath);
            if (!SupportedLibraries.Contains(fileName))
            {
                continue;
            }

            var destinationPath = SafeGamePath.Resolve(gameDirectory, fileName);
            if (File.Exists(destinationPath)
                && !previouslyInstalled.Contains(
                    fileName,
                    StringComparer.OrdinalIgnoreCase))
            {
                throw new IOException(
                    $"Нельзя включить DXVK: файл {fileName} уже существует "
                    + "и не был установлен лаунчером.");
            }

            File.Copy(sourcePath, destinationPath, true);
            installed.Add(fileName);
        }

        if (installed.Count == 0)
        {
            throw new InvalidDataException(
                $"No DXVK libraries found in {sourceDirectory}.");
        }

        File.WriteAllLines(manifestPath, installed);
        UpdateDxvkConfiguration(gameDirectory, enableHud);
        LauncherLog.Info(
            "DXVK",
            $"DXVK {architecture} libraries synchronized. Files={installed.Count}, "
            + $"Hud={enableHud}.");
    }

    private static void UpdateDxvkConfiguration(
        string gameDirectory,
        bool enableHud)
    {
        const string hudSettingName = "dxvk.hud";
        const string hudSetting = "dxvk.hud = full";
        var configPath = SafeGamePath.Resolve(gameDirectory, "dxvk.conf");
        var lines = File.Exists(configPath)
            ? File.ReadAllLines(configPath).ToList()
            : [];

        lines.RemoveAll(line =>
        {
            var trimmed = line.TrimStart();
            return !trimmed.StartsWith('#')
                   && trimmed.StartsWith(
                       hudSettingName,
                       StringComparison.OrdinalIgnoreCase)
                   && trimmed.AsSpan(hudSettingName.Length).TrimStart()
                       .StartsWith("=", StringComparison.Ordinal);
        });

        if (enableHud)
        {
            lines.Add(hudSetting);
        }

        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
        {
            lines.RemoveAt(lines.Count - 1);
        }

        if (lines.Count == 0)
        {
            TryDeleteFile(configPath);
            return;
        }

        File.WriteAllLines(configPath, lines);
    }

    private static async Task VerifySha256Async(
        string path,
        string expected,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var actual = Convert.ToHexString(
            await SHA256.HashDataAsync(stream, cancellationToken));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"DXVK SHA-256 mismatch. Expected={expected}, Actual={actual}.");
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["Б", "КБ", "МБ", "ГБ"];
        var value = (double)Math.Max(0, bytes);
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
            File.Delete(path);
        }
        catch (Exception error) when (
            error is IOException
            or UnauthorizedAccessException)
        {
            LauncherLog.Warning(
                "DXVK",
                $"Could not delete temporary file {path}: {error.Message}");
        }
    }
}
