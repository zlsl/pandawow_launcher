using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using PandaWOW.Launcher.Configuration;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.Updates;

public sealed class XrayInstallService : IDisposable
{
    private const string LatestReleaseUrl =
        "https://api.github.com/repos/XTLS/Xray-core/releases/latest";
    private readonly ILauncherConfigurationStore _configurationStore;
    private readonly HttpClient _httpClient;
    private XrayReleaseInfo? _cachedRelease;

    public XrayInstallService(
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

    public static string XrayDirectory =>
        Path.Combine(LauncherPaths.WritableDataDirectory, "xray");

    public static string XrayBinaryPath =>
        Path.Combine(XrayDirectory, OperatingSystem.IsWindows() ? "xray.exe" : "xray");

    public static string WintunDllPath =>
        Path.Combine(XrayDirectory, "wintun.dll");

    public bool IsInstalled() => File.Exists(XrayBinaryPath);

    public string? GetInstalledVersion() => _configurationStore.Current.XrayVersion;

    public async Task EnsureLatestAsync(
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var release = await GetLatestReleaseAsync(cancellationToken);
        if (IsInstalled()
            && string.Equals(
                _configurationStore.Current.XrayVersion,
                release.Version,
                StringComparison.OrdinalIgnoreCase))
        {
            LauncherLog.Info("Xray", $"Xray {release.Version} is already installed.");
            return;
        }

        await DownloadAndInstallAsync(release, progress, cancellationToken);
    }

    public Task EnsureWintunAsync(
        string? targetDirectory = null,
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return Task.CompletedTask;
        }

        targetDirectory = string.IsNullOrWhiteSpace(targetDirectory)
            ? XrayDirectory
            : targetDirectory;
        var destinationPath = Path.Combine(targetDirectory, "wintun.dll");
        if (File.Exists(destinationPath))
        {
            return Task.CompletedTask;
        }

        if (TryExtractBundledWintun(destinationPath, cancellationToken))
        {
            LauncherLog.Info("Xray", $"Bundled Wintun extracted to {destinationPath}.");
            return Task.CompletedTask;
        }

        if (TryCopyLocalWintun(destinationPath))
        {
            LauncherLog.Info("Xray", $"Wintun copied to {destinationPath}.");
            return Task.CompletedTask;
        }

        progress?.Report(new LauncherProgress(
            100,
            "Wintun",
            "wintun.dll is missing"));
        throw new FileNotFoundException(
            "wintun.dll не найден во встроенных ресурсах лаунчера. "
            + "Проверьте, что dlls/amd64/wintun.dll включен в проект.",
            "wintun.dll");
    }

    private async Task<XrayReleaseInfo> GetLatestReleaseAsync(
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
                          LauncherJsonContext.Default.XrayReleaseDto,
                          cancellationToken)
                      ?? throw new JsonException("GitHub returned an empty Xray release.");
        if (release.Draft || release.Prerelease)
        {
            throw new InvalidDataException(
                $"Latest Xray release {release.TagName} is not stable.");
        }

        var assetName = GetAssetName();
        var asset = release.Assets.FirstOrDefault(item =>
            item.Name.Equals(assetName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException(
                $"Xray release {release.TagName} has no {assetName} asset.");
        if (string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl))
        {
            throw new InvalidDataException(
                $"Xray release {release.TagName} asset {assetName} has no download URL.");
        }

        var sha256 = asset.Digest?.StartsWith(
                "sha256:",
                StringComparison.OrdinalIgnoreCase) == true
            ? asset.Digest[7..]
            : null;

        _cachedRelease = new XrayReleaseInfo(
            release.TagName.TrimStart('v', 'V'),
            asset.Name,
            asset.BrowserDownloadUrl,
            asset.Size,
            sha256);
        return _cachedRelease;
    }

    private async Task DownloadAndInstallAsync(
        XrayReleaseInfo release,
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken)
    {
        var archivePath = Path.Combine(
            LauncherPaths.WritableDataDirectory,
            "xray.download.tmp");
        var extractDirectory = Path.Combine(
            LauncherPaths.WritableDataDirectory,
            "xray.extract.tmp");
        try
        {
            progress?.Report(new LauncherProgress(
                0,
                "Xray",
                $"Downloading Xray {release.Version}"));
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
                "Xray",
                $"Extracting Xray {release.Version}"));
            ExtractArchive(archivePath, extractDirectory);
            ValidateInstallation(extractDirectory);

            if (Directory.Exists(XrayDirectory))
            {
                Directory.Delete(XrayDirectory, true);
            }

            Directory.Move(extractDirectory, XrayDirectory);
            if (!OperatingSystem.IsWindows())
            {
                await MakeExecutableAsync(cancellationToken);
            }

            await _configurationStore.UpdateAsync(
                configuration => configuration.XrayVersion = release.Version,
                cancellationToken);
            progress?.Report(new LauncherProgress(
                100,
                "Xray",
                $"Xray {release.Version} installed"));
            LauncherLog.Info(
                "Xray",
                $"Xray {release.Version} installed to {XrayDirectory}.");
        }
        finally
        {
            TryDeleteFile(archivePath);
            TryDeleteDirectory(extractDirectory);
        }
    }

    private async Task DownloadAsync(
        XrayReleaseInfo release,
        string destinationPath,
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken)
    {
        await DownloadFileAsync(
            release.DownloadUrl,
            destinationPath,
            "Xray",
            progress,
            cancellationToken,
            release.Size);
    }

    private async Task DownloadFileAsync(
        string downloadUrl,
        string destinationPath,
        string stage,
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken,
        long fallbackSize = 0)
    {
        using var response = await _httpClient.GetAsync(
            downloadUrl,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();
        var totalBytes = response.Content.Headers.ContentLength ?? fallbackSize;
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
                stage,
                $"{FormatBytes(downloaded)} / {FormatBytes(totalBytes)}"));
        }
    }

    private static bool TryCopyLocalWintun(string destinationPath)
    {
        var destinationFullPath = Path.GetFullPath(destinationPath);
        foreach (var candidate in GetLocalWintunCandidates())
        {
            try
            {
                if (!File.Exists(candidate))
                {
                    continue;
                }

                var candidateFullPath = Path.GetFullPath(candidate);
                if (candidateFullPath.Equals(destinationFullPath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
                File.Copy(candidateFullPath, destinationFullPath, overwrite: true);
                return true;
            }
            catch (Exception error) when (
                error is IOException
                    or UnauthorizedAccessException
                    or NotSupportedException)
            {
                LauncherLog.Warning(
                    "Xray",
                    $"Could not copy local Wintun from {candidate}: {error.Message}");
            }
        }

        return false;
    }

    private static bool TryExtractBundledWintun(
        string destinationPath,
        CancellationToken cancellationToken)
    {
        var resourceName = GetBundledWintunResourceName();
        if (string.IsNullOrWhiteSpace(resourceName))
        {
            return false;
        }

        var assembly = typeof(XrayInstallService).Assembly;
        using var source = assembly.GetManifestResourceStream(resourceName);
        if (source is null)
        {
            LauncherLog.Warning(
                "Xray",
                $"Bundled Wintun resource not found: {resourceName}");
            return false;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            using var destination = new FileStream(
                destinationPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None);
            source.CopyTo(destination);
            return true;
        }
        catch (Exception error) when (
            error is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
        {
            LauncherLog.Warning(
                "Xray",
                $"Could not extract bundled Wintun to {destinationPath}: {error.Message}");
            return false;
        }
    }

    private static string? GetBundledWintunResourceName() =>
        RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "PandaWOW.Launcher.dlls.amd64.wintun.dll",
            Architecture.X86 => "PandaWOW.Launcher.dlls.x86.wintun.dll",
            _ => null
        };

    private static IEnumerable<string> GetLocalWintunCandidates()
    {
        var architectureDirectory = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "amd64",
            Architecture.X86 => "x86",
            Architecture.Arm64 => "arm64",
            Architecture.Arm => "arm",
            _ => null
        };
        if (!string.IsNullOrWhiteSpace(architectureDirectory))
        {
            foreach (var bundleRoot in GetBundledDllRoots())
            {
                yield return Path.Combine(
                    bundleRoot,
                    architectureDirectory,
                    "wintun.dll");
            }
        }

        yield return Path.Combine(AppContext.BaseDirectory, "wintun.dll");
        yield return Path.Combine(XrayDirectory, "wintun.dll");

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            yield return Path.Combine(programFiles, "WireGuard", "wintun.dll");
        }

        var systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        if (!string.IsNullOrWhiteSpace(systemDirectory))
        {
            yield return Path.Combine(systemDirectory, "wintun.dll");
        }
    }

    private static IEnumerable<string> GetBundledDllRoots()
    {
        foreach (var startDirectory in new[]
                 {
                     AppContext.BaseDirectory,
                     Environment.CurrentDirectory
                 })
        {
            if (string.IsNullOrWhiteSpace(startDirectory))
            {
                continue;
            }

            var directory = new DirectoryInfo(startDirectory);
            for (var depth = 0; directory is not null && depth < 6; depth++)
            {
                yield return Path.Combine(directory.FullName, "dlls");
                directory = directory.Parent;
            }
        }
    }

    private static void ExtractArchive(string archivePath, string destination)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Name))
            {
                continue;
            }

            var fileName = Path.GetFileName(entry.FullName);
            if (!IsSupportedPayloadFile(fileName))
            {
                continue;
            }

            entry.ExtractToFile(Path.Combine(destination, fileName), overwrite: true);
        }
    }

    private static bool IsSupportedPayloadFile(string fileName) =>
        fileName.Equals("xray.exe", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("xray", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("geoip.dat", StringComparison.OrdinalIgnoreCase)
        || fileName.Equals("geosite.dat", StringComparison.OrdinalIgnoreCase);

    private static void ValidateInstallation(string directory)
    {
        var binaryPath = Path.Combine(
            directory,
            OperatingSystem.IsWindows() ? "xray.exe" : "xray");
        if (!File.Exists(binaryPath))
        {
            throw new InvalidDataException(
                $"Xray archive does not contain {Path.GetFileName(binaryPath)}.");
        }
    }

    private static async Task MakeExecutableAsync(CancellationToken cancellationToken)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo("chmod")
        {
            UseShellExecute = false,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("+x");
        startInfo.ArgumentList.Add(XrayBinaryPath);

        using var process = System.Diagnostics.Process.Start(startInfo)
                            ?? throw new InvalidOperationException(
                                "Could not start chmod for Xray.");
        var stderr = await process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"chmod for Xray failed with code {process.ExitCode}: {stderr.Trim()}");
        }
    }

    private static string GetAssetName()
    {
        if (OperatingSystem.IsWindows())
        {
            return "Xray-windows-64.zip";
        }

        if (OperatingSystem.IsLinux())
        {
            return "Xray-linux-64.zip";
        }

        throw new PlatformNotSupportedException(
            "Automatic Xray download is supported only on Windows and Linux.");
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
                $"Xray SHA-256 mismatch. Expected={expected}, Actual={actual}.");
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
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
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception error)
        {
            LauncherLog.Warning(
                "Xray",
                $"Could not delete temporary file {path}: {error.Message}");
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
            LauncherLog.Warning(
                "Xray",
                $"Could not delete temporary directory {path}: {error.Message}");
        }
    }

    public void Dispose() => _httpClient.Dispose();
}
