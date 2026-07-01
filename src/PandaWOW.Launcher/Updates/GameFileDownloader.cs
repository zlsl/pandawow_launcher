using System.Buffers;
using System.Diagnostics;
using System.Net;
using PandaWOW.Launcher.Configuration;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.Updates;

public sealed class GameFileDownloader : IDisposable
{
    private const int BufferSize = 256 * 1024;
    private static readonly TimeSpan FirstMirrorAttemptTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan NextMirrorAttemptTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(15);
    private const string BlizzardPrefix =
        "http://dist.blizzard.com.edgesuite.net/wow-pod-retail/EU/15890.direct/";

    private readonly LauncherApiOptions _apiOptions;
    private readonly FileHashService _hashService;
    private readonly ILauncherConfigurationStore _configurationStore;
    private readonly HttpClient _httpClient;
    private string? _preferredMirrorOrigin;

    public GameFileDownloader(
        LauncherApiOptions apiOptions,
        FileHashService hashService,
        ILauncherConfigurationStore configurationStore)
    {
        _apiOptions = apiOptions;
        _hashService = hashService;
        _configurationStore = configurationStore;
        _preferredMirrorOrigin =
            configurationStore.Current.PreferredDownloadMirror;
        _httpClient = new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseCookies = true,
            UseProxy = true,
            Proxy = apiOptions.Proxy
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(apiOptions.UserAgent);
        LauncherLog.Info(
            "Download",
            $"Preferred mirror loaded from config: "
            + $"{_preferredMirrorOrigin ?? "<not selected>"}.");
    }

    public async Task DownloadAsync(
        string gameDirectory,
        IReadOnlyList<FileUpdateItem> items,
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var totalBytes = items.Sum(item => Math.Max(0, item.File.Size));
        long completedBytes = 0;
        var stopwatch = Stopwatch.StartNew();
        LauncherLog.Info(
            "Download",
            $"Queue started. Files={items.Count}, ExpectedBytes={totalBytes}, "
            + $"GameDirectory={gameDirectory}");

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var file = item.File;
            var target = SafeGamePath.Resolve(gameDirectory, file.FileName);
            LauncherLog.Info(
                "Download",
                $"File started. Name={file.FileName}, Reason={item.Reason}, "
                + $"ExpectedSize={file.Size}, ExpectedMD5={DisplayHash(file.Hash)}, "
                + $"Target={target}");
            Directory.CreateDirectory(
                Path.GetDirectoryName(target)
                ?? throw new InvalidDataException($"Нет каталога для {file.FileName}."));

            var completedForFile = await DownloadOneAsync(
                file,
                target,
                completedBytes,
                totalBytes,
                stopwatch,
                progress,
                index + 1,
                items.Count,
                cancellationToken);
            completedBytes += completedForFile;
        }

        LauncherLog.Info(
            "Download",
            $"Queue completed. Files={items.Count}, DownloadedBytes={completedBytes}, "
            + $"Elapsed={stopwatch.Elapsed}.");
    }

    public void Dispose() => _httpClient.Dispose();

    private async Task<long> DownloadOneAsync(
        PatchFileDto file,
        string target,
        long completedBeforeFile,
        long totalBytes,
        Stopwatch stopwatch,
        IProgress<LauncherProgress>? progress,
        int fileIndex,
        int totalFiles,
        CancellationToken cancellationToken)
    {
        var temporary = target + ".pwdownload";
        DeleteIfExists(temporary);
        var attemptErrors = new List<Exception>();
        var candidates = OrderCandidates(BuildUrlCandidates(file.Url)).ToArray();
        var preferredOrigin = Volatile.Read(ref _preferredMirrorOrigin);
        LauncherLog.Info(
            "Download",
            $"Candidates for {file.FileName}: "
            + string.Join(", ", candidates.Select(LauncherLog.SafeUri))
            + $". PreferredMirror={preferredOrigin ?? "<not selected>"}");
        OperationDiagnosticsSession.Record(
            "Download",
            $"Файл {file.FileName} ({fileIndex}/{totalFiles}). "
            + $"Кандидаты: {string.Join(", ", candidates.Select(LauncherLog.SafeUri))}. "
            + $"PreferredMirror={preferredOrigin ?? "<not selected>"}");
        ReportDownloadProgress(
            progress,
            file,
            fileIndex,
            totalFiles,
            completedBeforeFile,
            totalBytes,
            downloaded: 0,
            fileTotalBytes: file.Size,
            stopwatch);

        for (var attempt = 0; attempt < candidates.Length; attempt++)
        {
            var candidate = candidates[attempt];
            var safeCandidate = LauncherLog.SafeUri(candidate);
            var mirrorTimeout = GetMirrorAttemptTimeout(attempt);
            long downloaded = 0;
            try
            {
                LauncherLog.Info(
                    "Download",
                    $"Attempt {attempt + 1}/{candidates.Length}: "
                    + $"{file.FileName} from {safeCandidate}. "
                    + $"ConnectTimeout={mirrorTimeout.TotalSeconds:0}s");
                OperationDiagnosticsSession.Record(
                    "Download",
                    $"Попытка {attempt + 1}/{candidates.Length}: {file.FileName} "
                    + $"с {safeCandidate}. ConnectTimeout={mirrorTimeout.TotalSeconds:0} с.");
                using var connectTimeout = CancellationTokenSource
                    .CreateLinkedTokenSource(cancellationToken);
                connectTimeout.CancelAfter(mirrorTimeout);
                using var request = new HttpRequestMessage(HttpMethod.Get, candidate);
                HttpResponseMessage response;
                try
                {
                    response = await _httpClient.SendAsync(
                        request,
                        HttpCompletionOption.ResponseHeadersRead,
                        connectTimeout.Token);
                }
                catch (OperationCanceledException error)
                    when (connectTimeout.IsCancellationRequested
                          && !cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException(
                        $"Зеркало не ответило за {mirrorTimeout.TotalSeconds:0} с. "
                        + $"Файл={file.FileName}, URL={safeCandidate}.",
                        error);
                }

                long expectedSize = file.Size;
                using (response)
                {
                if (!response.IsSuccessStatusCode)
                {
                    throw new HttpRequestException(
                        $"Mirror returned {(int)response.StatusCode} "
                        + $"{response.ReasonPhrase} for {safeCandidate}.",
                        null,
                        response.StatusCode);
                }

                expectedSize = file.Size > 0
                    ? file.Size
                    : response.Content.Headers.ContentLength ?? 0;
                LauncherLog.Info(
                    "Download",
                    $"Response accepted. File={file.FileName}, Mirror={safeCandidate}, "
                    + $"HTTP={(int)response.StatusCode}, "
                    + $"FinalUrl={LauncherLog.SafeUri(response.RequestMessage?.RequestUri ?? candidate)}, "
                    + $"ContentLength={response.Content.Headers.ContentLength?.ToString() ?? "<missing>"}, "
                    + $"ExpectedSize={expectedSize}, "
                    + $"ReadIdleTimeout={ReadTimeout.TotalSeconds:0}s.");
                OperationDiagnosticsSession.Record(
                    "Download",
                    $"Ответ принят. Файл={file.FileName}, зеркало={safeCandidate}, "
                    + $"HTTP={(int)response.StatusCode}, ExpectedSize={expectedSize}.");
                await using (var source =
                    await response.Content.ReadAsStreamAsync(cancellationToken))
                await using (var destination = new FileStream(
                    temporary,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    BufferSize,
                    FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
                    try
                    {
                        while (true)
                        {
                            int count;
                            using (var readTimeout = CancellationTokenSource
                                .CreateLinkedTokenSource(cancellationToken))
                            {
                                readTimeout.CancelAfter(ReadTimeout);
                                try
                                {
                                    count = await source.ReadAsync(
                                        buffer.AsMemory(0, buffer.Length),
                                        readTimeout.Token);
                                }
                                catch (OperationCanceledException error)
                                    when (readTimeout.IsCancellationRequested
                                          && !cancellationToken.IsCancellationRequested)
                                {
                                    throw new TimeoutException(
                                        $"Зеркало не передало данные за {ReadTimeout.TotalSeconds:0} с. "
                                        + $"Файл={file.FileName}, URL={safeCandidate}, "
                                        + $"получено={downloaded} байт.",
                                        error);
                                }
                            }

                            if (count == 0)
                            {
                                break;
                            }

                            await destination.WriteAsync(
                                buffer.AsMemory(0, count),
                                cancellationToken);
                            downloaded += count;

                            ReportDownloadProgress(
                                progress,
                                file,
                                fileIndex,
                                totalFiles,
                                completedBeforeFile,
                                totalBytes,
                                downloaded,
                                fileTotalBytes: file.Size > 0 ? file.Size : expectedSize,
                                stopwatch);
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(buffer);
                    }

                    await destination.FlushAsync(cancellationToken);
                }
                }

                LauncherLog.Info(
                    "Download",
                    $"Temporary file closed; starting validation. "
                    + $"File={file.FileName}, Temporary={temporary}, Bytes={downloaded}.");
                if (expectedSize > 0 && downloaded != expectedSize)
                {
                    throw new InvalidDataException(
                        $"Размер {file.FileName}: получено {downloaded}, ожидалось {expectedSize}.");
                }

                if (!string.IsNullOrWhiteSpace(file.Hash))
                {
                    var hash = await _hashService.ComputeMd5Async(
                        temporary,
                        cancellationToken: cancellationToken);
                    if (!hash.Equals(file.Hash, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException(
                            $"MD5 {file.FileName} не совпала: "
                            + $"получено {hash}, ожидалось {file.Hash}.");
                    }

                    LauncherLog.Info(
                        "Download",
                        $"Hash verified. File={file.FileName}, MD5={hash}.");
                }

                ReplaceAtomically(temporary, target);
                await RememberSuccessfulMirrorAsync(candidate, cancellationToken);
                LauncherLog.Info(
                    "Download",
                    $"File completed. Name={file.FileName}, Mirror={safeCandidate}, "
                    + $"Bytes={downloaded}, Target={target}.");
                return downloaded;
            }
            catch (Exception error) when (
                error is HttpRequestException
                or IOException
                or UnauthorizedAccessException
                or OperationCanceledException
                or TimeoutException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    LauncherLog.Warning(
                        "Download",
                        $"Download cancelled. File={file.FileName}, "
                        + $"Mirror={safeCandidate}, Bytes={downloaded}.");
                    throw;
                }

                var attemptError = new IOException(
                    $"Попытка {attempt + 1}/{candidates.Length}, "
                    + $"зеркало {safeCandidate}, получено {downloaded} байт: "
                    + error.Message,
                    error);
                attemptErrors.Add(attemptError);
                OperationDiagnosticsSession.Record(
                    "Download",
                    $"Зеркало {safeCandidate} не сработало для {file.FileName}. "
                    + $"Получено {downloaded} байт.",
                    error);
                LauncherLog.Error(
                    "Download",
                    $"Mirror failed. File={file.FileName}, "
                    + $"Attempt={attempt + 1}/{candidates.Length}, "
                    + $"Mirror={safeCandidate}, DownloadedBytes={downloaded}, "
                    + $"ExpectedSize={file.Size}, ExpectedMD5={DisplayHash(file.Hash)}.",
                    error);
                DeleteIfExists(temporary);
            }
        }

        var allMirrorsError = new AggregateException(
            $"Не удалось скачать {file.FileName}: отказали все "
            + $"{candidates.Length} зеркала.",
            attemptErrors);
        LauncherLog.Error(
            "Download",
            $"All mirrors failed. File={file.FileName}.",
            allMirrorsError);
        throw allMirrorsError;
    }

    private IEnumerable<Uri> OrderCandidates(IEnumerable<Uri> candidates)
    {
        var uniqueCandidates = candidates
            .DistinctBy(candidate => candidate.AbsoluteUri, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var preferredOrigin = Volatile.Read(ref _preferredMirrorOrigin);
        if (string.IsNullOrEmpty(preferredOrigin))
        {
            return uniqueCandidates;
        }

        return uniqueCandidates
            .OrderBy(candidate =>
                GetOrigin(candidate).Equals(
                    preferredOrigin,
                    StringComparison.OrdinalIgnoreCase)
                    ? 0
                    : 1);
    }

    private async Task RememberSuccessfulMirrorAsync(
        Uri candidate,
        CancellationToken cancellationToken)
    {
        var successfulOrigin = GetOrigin(candidate);
        var previousOrigin = Interlocked.Exchange(
            ref _preferredMirrorOrigin,
            successfulOrigin);
        if (!successfulOrigin.Equals(
                previousOrigin,
                StringComparison.OrdinalIgnoreCase))
        {
            LauncherLog.Info(
                "Download",
                $"Preferred mirror changed: "
                + $"{previousOrigin ?? "<not selected>"} -> {successfulOrigin}.");
            OperationDiagnosticsSession.Record(
                "Download",
                $"Предпочтительное зеркало: "
                + $"{previousOrigin ?? "<not selected>"} -> {successfulOrigin}.");
            await _configurationStore.UpdateAsync(
                configuration =>
                    configuration.PreferredDownloadMirror = successfulOrigin,
                cancellationToken);
        }
    }

    private static string GetOrigin(Uri uri) => uri.GetLeftPart(UriPartial.Authority);

    private IEnumerable<Uri> BuildUrlCandidates(string originalUrl)
    {
        if (originalUrl.StartsWith('/'))
        {
            foreach (var host in _apiOptions.Hosts)
            {
                yield return new Uri(host, originalUrl);
            }
            yield break;
        }

        if (!Uri.TryCreate(originalUrl, UriKind.Absolute, out var original))
        {
            throw new InvalidDataException($"Некорректный URL файла: {originalUrl}");
        }

        yield return original;
        if (!originalUrl.StartsWith(BlizzardPrefix, StringComparison.OrdinalIgnoreCase))
        {
            yield break;
        }

        var tail = originalUrl[BlizzardPrefix.Length..];
        yield return new Uri("http://cdn.pandawow.me:90/" + tail);
        yield return new Uri("http://cdn2.pandawow.me:90/" + tail);
    }

    private static void ReplaceAtomically(string temporary, string target)
    {
        if (File.Exists(target))
        {
            File.SetAttributes(target, FileAttributes.Normal);
        }

        File.Move(temporary, target, true);
    }

    private static void DeleteIfExists(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        File.SetAttributes(path, FileAttributes.Normal);
        File.Delete(path);
    }

    private static string FormatBytes(double bytesPerSecond)
    {
        string[] units = ["Б", "КБ", "МБ", "ГБ"];
        var value = bytesPerSecond;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.0} {units[unit]}";
    }

    private static string DisplayHash(string hash) =>
        string.IsNullOrWhiteSpace(hash) ? "<not provided>" : hash;

    private static TimeSpan GetMirrorAttemptTimeout(int attempt) =>
        attempt == 0 ? FirstMirrorAttemptTimeout : NextMirrorAttemptTimeout;

    private static void ReportDownloadProgress(
        IProgress<LauncherProgress>? progress,
        PatchFileDto file,
        int fileIndex,
        int totalFiles,
        long completedBeforeFile,
        long totalBytes,
        long downloaded,
        long fileTotalBytes,
        Stopwatch stopwatch)
    {
        if (progress is null)
        {
            return;
        }

        var aggregateBytes = completedBeforeFile + downloaded;
        var percentage = totalBytes > 0
            ? aggregateBytes * 100d / totalBytes
            : 0;
        var speed = aggregateBytes
            / Math.Max(0.001, stopwatch.Elapsed.TotalSeconds);
        TimeSpan? remaining = speed > 0 && totalBytes > 0
            ? TimeSpan.FromSeconds(
                Math.Max(0, (totalBytes - aggregateBytes) / speed))
            : null;
        progress.Report(new LauncherProgress(
            percentage,
            "Скачивание клиента",
            $"{file.FileName} · {fileIndex}/{totalFiles}",
            remaining,
            file.FileName,
            fileIndex,
            totalFiles,
            speed,
            aggregateBytes,
            totalBytes,
            downloaded,
            fileTotalBytes > 0 ? fileTotalBytes : null));
    }
}
