using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.Updates;

public sealed class LauncherUpdateService : IDisposable
{
    private const string ExecutableAssetName = "PandaWOW.Launcher.exe";
    private const string ChecksumAssetName = "PandaWOW.Launcher.exe.sha256";
    private static readonly Uri LatestReleaseUri =
        new("https://api.github.com/repos/zlsl/pandawow_launcher/releases/latest");

    private readonly HttpClient _httpClient;

    public LauncherUpdateService()
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression =
                System.Net.DecompressionMethods.GZip
                | System.Net.DecompressionMethods.Deflate
        };
        _httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
            $"PandaWOW-Launcher/{LauncherBuildInfo.Tag}");
        _httpClient.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        _httpClient.DefaultRequestHeaders.Add(
            "X-GitHub-Api-Version",
            "2022-11-28");
    }

    public async Task<LauncherUpdateRelease?> CheckAsync(
        bool force,
        bool allowDowngrade = false,
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var response = await _httpClient.GetAsync(
            LatestReleaseUri,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var release = await JsonSerializer.DeserializeAsync(
                          stream,
                          LauncherUpdateJsonContext.Default.GitHubLauncherReleaseDto,
                          cancellationToken)
                      ?? throw new JsonException("GitHub returned an empty launcher release.");

        if (release.Draft || release.Prerelease
            || !LauncherReleaseVersion.TryParse(release.TagName, out var releaseVersion))
        {
            return null;
        }

        if (allowDowngrade)
        {
            return CreateRelease(release, releaseVersion);
        }

        if (!LauncherReleaseVersion.TryParse(
                LauncherBuildInfo.Tag,
                out var currentVersion))
        {
            return force
                ? CreateRelease(release, releaseVersion)
                : null;
        }

        var comparison = releaseVersion.CompareTo(currentVersion);
        if (comparison < 0 || (!force && comparison == 0))
        {
            return null;
        }

        return CreateRelease(release, releaseVersion);
    }

    private static LauncherUpdateRelease CreateRelease(
        GitHubLauncherReleaseDto release,
        LauncherReleaseVersion releaseVersion)
    {
        var executable = FindSingleAsset(release, ExecutableAssetName);
        var checksum = FindOptionalSingleAsset(release, ChecksumAssetName);
        if (executable.Size <= 0)
        {
            throw new InvalidDataException("GitHub release contains an empty launcher asset.");
        }

        var digest = ParseDigest(executable.Digest);
        if (digest is null && checksum is null)
        {
            throw new InvalidDataException(
                "GitHub release has neither an asset SHA-256 digest nor a checksum asset.");
        }

        return new LauncherUpdateRelease(
            release.TagName,
            releaseVersion,
            (release.Body ?? string.Empty).Trim(),
            ValidateAssetUri(executable.DownloadUrl, release.TagName, ExecutableAssetName),
            executable.Size,
            digest ?? string.Empty,
            checksum is null
                ? null
                : ValidateAssetUri(
                    checksum.DownloadUrl,
                    release.TagName,
                    ChecksumAssetName));
    }

    public async Task<string> DownloadAsync(
        LauncherUpdateRelease release,
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        var updateDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PandaWOW.Launcher",
            "updates",
            release.Tag,
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(updateDirectory);
        var stagedPath = Path.Combine(updateDirectory, ExecutableAssetName);
        var temporaryPath = stagedPath + ".download";

        var expectedHash = release.ExpectedSha256;
        if (string.IsNullOrWhiteSpace(expectedHash))
        {
            var checksumText = await _httpClient.GetStringAsync(
                release.ChecksumUri
                ?? throw new InvalidDataException("Launcher checksum URL is missing."),
                cancellationToken);
            expectedHash = ParseChecksum(checksumText);
        }

        try
        {
            using var response = await _httpClient.GetAsync(
                release.ExecutableUri,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            response.EnsureSuccessStatusCode();
            var responseLength = response.Content.Headers.ContentLength;
            if (responseLength is not null && responseLength != release.ExecutableSize)
            {
                throw new InvalidDataException(
                    $"Launcher asset size mismatch: expected {release.ExecutableSize}, "
                    + $"received {responseLength}.");
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long received = 0;
            var stopwatch = Stopwatch.StartNew();
            // The FileShare.None stream must be disposed before Windows can rename
            // the completed download into the executable staging path.
            await using (var input =
                         await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var output = new FileStream(
                             temporaryPath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             128 * 1024,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[128 * 1024];
                while (true)
                {
                    var count = await input.ReadAsync(buffer, cancellationToken);
                    if (count == 0)
                    {
                        break;
                    }

                    await output.WriteAsync(
                        buffer.AsMemory(0, count),
                        cancellationToken);
                    hash.AppendData(buffer, 0, count);
                    received += count;
                    var speed =
                        received / Math.Max(stopwatch.Elapsed.TotalSeconds, 0.1);
                    TimeSpan? remaining = speed > 0
                        ? TimeSpan.FromSeconds(
                            Math.Max(0, release.ExecutableSize - received) / speed)
                        : null;
                    progress?.Report(new LauncherProgress(
                        release.ExecutableSize == 0
                            ? 0
                            : received * 100d / release.ExecutableSize,
                        "Скачивание обновления лаунчера",
                        release.Tag,
                        remaining,
                        ExecutableAssetName,
                        ProcessedBytes: received,
                        TotalBytes: release.ExecutableSize,
                        BytesPerSecond: speed));
                }

                await output.FlushAsync(cancellationToken);
            }

            if (received != release.ExecutableSize)
            {
                throw new InvalidDataException(
                    $"Launcher asset size mismatch: expected {release.ExecutableSize}, "
                    + $"received {received}.");
            }

            var actualHash = Convert.ToHexString(hash.GetHashAndReset());
            if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"Launcher SHA-256 mismatch: expected {expectedHash}, got {actualHash}.");
            }

            await LauncherUpdateFileOperations.MoveAsync(
                temporaryPath,
                stagedPath,
                overwrite: true,
                cancellationToken);
            return stagedPath;
        }
        catch
        {
            try
            {
                LauncherUpdateFileOperations.Delete(temporaryPath);
            }
            catch (Exception cleanupError)
            {
                LauncherLog.Warning(
                    "LauncherUpdate",
                    $"Could not remove incomplete download: {cleanupError.Message}");
            }

            throw;
        }
    }

    public void StartHelper(
        LauncherUpdateRelease release,
        string stagedPath)
    {
        var targetPath = Environment.ProcessPath
                         ?? throw new InvalidOperationException(
                             "Could not determine launcher executable path.");
        string expectedHash;
        using (var stagedStream = File.OpenRead(stagedPath))
        {
            expectedHash = Convert.ToHexString(SHA256.HashData(stagedStream));
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = stagedPath,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(targetPath) ?? AppContext.BaseDirectory
        };
        startInfo.ArgumentList.Add("--apply-update");
        startInfo.ArgumentList.Add("--parent-pid");
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString());
        startInfo.ArgumentList.Add("--target");
        startInfo.ArgumentList.Add(targetPath);
        startInfo.ArgumentList.Add("--staged");
        startInfo.ArgumentList.Add(stagedPath);
        startInfo.ArgumentList.Add("--expected-version");
        startInfo.ArgumentList.Add(release.Tag);
        startInfo.ArgumentList.Add("--expected-sha256");
        startInfo.ArgumentList.Add(expectedHash);
        _ = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start launcher update helper.");
    }

    public void Dispose() => _httpClient.Dispose();

    private static GitHubLauncherAssetDto FindSingleAsset(
        GitHubLauncherReleaseDto release,
        string name)
    {
        var matches = release.Assets
            .Where(asset => asset.Name.Equals(name, StringComparison.Ordinal))
            .ToArray();
        return matches.Length == 1
            ? matches[0]
            : throw new InvalidDataException(
                $"GitHub release must contain exactly one '{name}' asset.");
    }

    private static GitHubLauncherAssetDto? FindOptionalSingleAsset(
        GitHubLauncherReleaseDto release,
        string name)
    {
        var matches = release.Assets
            .Where(asset => asset.Name.Equals(name, StringComparison.Ordinal))
            .ToArray();
        return matches.Length switch
        {
            0 => null,
            1 => matches[0],
            _ => throw new InvalidDataException(
                $"GitHub release contains multiple '{name}' assets.")
        };
    }

    private static Uri ValidateAssetUri(string value, string tag, string assetName)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || !uri.AbsolutePath.Equals(
                $"/zlsl/pandawow_launcher/releases/download/{tag}/{assetName}",
                StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Unexpected GitHub asset URL for {assetName}.");
        }

        return uri;
    }

    private static string ParseChecksum(string value)
    {
        var token = value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();
        return token is { Length: 64 } && token.All(Uri.IsHexDigit)
            ? token
            : throw new InvalidDataException("Invalid launcher SHA-256 sidecar.");
    }

    private static string? ParseDigest(string? value)
    {
        const string prefix = "sha256:";
        if (string.IsNullOrWhiteSpace(value)
            || !value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var hash = value[prefix.Length..];
        return hash.Length == 64 && hash.All(Uri.IsHexDigit)
            ? hash
            : throw new InvalidDataException("Invalid GitHub launcher asset digest.");
    }
}
