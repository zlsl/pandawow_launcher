using System.IO.Compression;
using System.Net;
using System.Text.Json;
using PandaWOW.Launcher.Configuration;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.Updates;

public sealed class AddonsInstallService : IDisposable
{
    private const string RawCatalogUrl =
        "https://raw.githubusercontent.com/zlsl/pandawow_launcher_addons/main/catalog.json";
    private const string ApiCatalogUrl =
        "https://api.github.com/repos/zlsl/pandawow_launcher_addons/"
        + "contents/catalog.json?ref=main";
    private const string DefaultReleaseOwner = "zlsl";
    private const string DefaultReleaseRepo = "pandawow_launcher_addons";
    private const string AddonsRootFolderName = "launcher_addons";
    private const string PackFolderName = "pack";
    private const string PreviousFolderName = "previous";
    private const string CatalogFileName = "catalog.json";
    private const string AddonsTargetRelativePath = "Interface/AddOns";

    private readonly ILauncherConfigurationStore _configurationStore;
    private readonly HttpClient _httpClient;
    private readonly TimeSpan _metadataTimeout;

    public AddonsInstallService(
        LauncherApiOptions options,
        ILauncherConfigurationStore configurationStore)
    {
        _configurationStore = configurationStore;
        _metadataTimeout = options.MetadataTimeout;
        var handler = new HttpClientHandler
        {
            AutomaticDecompression =
                DecompressionMethods.GZip | DecompressionMethods.Deflate,
        };
        if (options.Proxy is not null)
        {
            handler.UseProxy = true;
            handler.Proxy = options.Proxy;
        }

        _httpClient = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(15)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
    }

    public void Dispose() => _httpClient.Dispose();

    public static string GetAddonsRoot(string gameDirectory) =>
        Path.Combine(gameDirectory, AddonsRootFolderName);

    public static string GetPackDirectory(string gameDirectory) =>
        Path.Combine(GetAddonsRoot(gameDirectory), PackFolderName);

    public static string GetCatalogPath(string gameDirectory) =>
        Path.Combine(GetAddonsRoot(gameDirectory), CatalogFileName);

    public static string GetAddonsTargetDirectory(string gameDirectory) =>
        SafeGamePath.Resolve(gameDirectory, AddonsTargetRelativePath);

    public IReadOnlySet<string> GetInstalledAddonIds(
        string gameDirectory,
        AddonsCatalogDto catalog)
    {
        var installedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var addon in catalog.Addons)
        {
            if (addon.Folders.Length == 0)
            {
                continue;
            }

            var isInstalled = addon.Folders.All(folder =>
                !string.IsNullOrWhiteSpace(folder.Name)
                && Directory.Exists(SafeGamePath.Resolve(
                    gameDirectory,
                    $"{AddonsTargetRelativePath}/{folder.Name}")));
            if (isInstalled)
            {
                installedIds.Add(addon.Id);
            }
        }

        return installedIds;
    }

    public Task SynchronizeInstalledAddonIdsAsync(
        IReadOnlySet<string> installedIds,
        CancellationToken cancellationToken = default)
    {
        var currentIds = _configurationStore.Current.EnabledAddonIds;
        if (currentIds.Count == installedIds.Count
            && currentIds.All(installedIds.Contains))
        {
            return Task.CompletedTask;
        }

        return _configurationStore.UpdateAsync(
            configuration =>
            {
                configuration.EnabledAddonIds =
                    installedIds.Order(StringComparer.OrdinalIgnoreCase).ToList();
            },
            cancellationToken);
    }

    public async Task<AddonsCatalogDto?> LoadLocalCatalogAsync(
        string gameDirectory,
        CancellationToken cancellationToken = default)
    {
        var catalogPath = GetCatalogPath(gameDirectory);
        if (!File.Exists(catalogPath))
        {
            return null;
        }

        await using var stream = File.OpenRead(catalogPath);
        return await JsonSerializer.DeserializeAsync(
            stream,
            LauncherJsonContext.Default.AddonsCatalogDto,
            cancellationToken);
    }

    public async Task<LauncherOperationResult> UpdateCatalogAsync(
        string gameDirectory,
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            LauncherPaths.EnsureGameDirectoryConfigured(gameDirectory);
            Directory.CreateDirectory(GetAddonsRoot(gameDirectory));

            progress?.Report(new LauncherProgress(
                5,
                "Аддоны",
                "Загрузка catalog.json"));
            var remoteCatalog = await DownloadCatalogAsync(cancellationToken);
            ValidateCatalog(remoteCatalog);

            var localVersion = _configurationStore.Current.AddonsPackVersion;
            var packUpToDate = !string.IsNullOrWhiteSpace(localVersion)
                && string.Equals(
                    localVersion,
                    remoteCatalog.PackVersion,
                    StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(GetPackDirectory(gameDirectory));

            if (!packUpToDate)
            {
                progress?.Report(new LauncherProgress(
                    15,
                    "Аддоны",
                    $"Загрузка пака {remoteCatalog.PackVersion}"));
                await DownloadAndInstallPackAsync(
                    gameDirectory,
                    remoteCatalog,
                    progress,
                    cancellationToken);
            }

            await SaveCatalogAsync(gameDirectory, remoteCatalog, cancellationToken);
            await _configurationStore.UpdateAsync(
                configuration =>
                    configuration.AddonsPackVersion = remoteCatalog.PackVersion,
                cancellationToken);

            if (!packUpToDate)
            {
                await SynchronizeEnabledAddonsAsync(
                    gameDirectory,
                    remoteCatalog,
                    cancellationToken);
            }

            progress?.Report(new LauncherProgress(
                100,
                "Аддоны",
                packUpToDate
                    ? "Каталог актуален"
                    : $"Каталог обновлён до {remoteCatalog.PackVersion}"));

            var message = packUpToDate
                ? $"Каталог актуален ({remoteCatalog.PackVersion})."
                : $"Каталог обновлён до {remoteCatalog.PackVersion}.";

            LauncherLog.Info(
                "Addons",
                $"Catalog update finished. PackVersion={remoteCatalog.PackVersion}, "
                + $"PackUpdated={!packUpToDate}.");

            return new LauncherOperationResult(true, message);
        }
        catch (Exception error)
        {
            LauncherLog.Error("Addons", "Catalog update failed.", error);
            return new LauncherOperationResult(
                false,
                LauncherLog.FormatReasonChain(error));
        }
    }

    public async Task SetAddonEnabledAsync(
        string gameDirectory,
        AddonsCatalogDto catalog,
        string addonId,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        LauncherPaths.EnsureGameDirectoryConfigured(gameDirectory);

        var addon = catalog.Addons.FirstOrDefault(item =>
                        item.Id.Equals(addonId, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException(
                        $"Аддон не найден в каталоге: {addonId}");

        var packDirectory = GetPackDirectory(gameDirectory);
        var targetDirectory = GetAddonsTargetDirectory(gameDirectory);
        Directory.CreateDirectory(targetDirectory);

        if (enabled)
        {
            foreach (var folder in addon.Folders)
            {
                var sourcePath = Path.Combine(packDirectory, folder.Name);
                if (!Directory.Exists(sourcePath))
                {
                    throw new DirectoryNotFoundException(
                        $"Папка аддона не найдена в паке: {folder.Name}. "
                        + "Обновите каталог аддонов.");
                }

                var destinationPath = SafeGamePath.Resolve(
                    gameDirectory,
                    $"{AddonsTargetRelativePath}/{folder.Name}");
                CopyDirectory(sourcePath, destinationPath, overwrite: true);
            }

            await _configurationStore.UpdateAsync(
                configuration =>
                {
                    if (!configuration.EnabledAddonIds.Contains(
                            addonId,
                            StringComparer.OrdinalIgnoreCase))
                    {
                        configuration.EnabledAddonIds.Add(addonId);
                    }
                },
                cancellationToken);
        }
        else
        {
            foreach (var folder in addon.Folders)
            {
                var destinationPath = SafeGamePath.Resolve(
                    gameDirectory,
                    $"{AddonsTargetRelativePath}/{folder.Name}");
                if (Directory.Exists(destinationPath))
                {
                    Directory.Delete(destinationPath, true);
                }
            }

            await _configurationStore.UpdateAsync(
                configuration =>
                {
                    configuration.EnabledAddonIds.RemoveAll(id =>
                        id.Equals(addonId, StringComparison.OrdinalIgnoreCase));
                },
                cancellationToken);
        }

        LauncherLog.Info(
            "Addons",
            $"Addon {(enabled ? "enabled" : "disabled")}: {addonId}.");
    }

    public async Task SynchronizeEnabledAddonsAsync(
        string gameDirectory,
        AddonsCatalogDto catalog,
        CancellationToken cancellationToken = default)
    {
        var enabledIds = _configurationStore.Current.EnabledAddonIds.ToArray();
        foreach (var addonId in enabledIds)
        {
            await SetAddonEnabledAsync(
                gameDirectory,
                catalog,
                addonId,
                enabled: true,
                cancellationToken);
        }
    }

    private async Task<AddonsCatalogDto> DownloadCatalogAsync(
        CancellationToken cancellationToken)
    {
        (string Url, string? Accept)[] candidates =
        [
            (RawCatalogUrl, null),
            (ApiCatalogUrl, "application/vnd.github.raw+json"),
        ];
        var errors = new List<Exception>();

        foreach (var candidate in candidates)
        {
            try
            {
                LauncherLog.Info("Addons", $"Downloading catalog from {candidate.Url}.");
                using var request = new HttpRequestMessage(HttpMethod.Get, candidate.Url);
                request.Headers.CacheControl =
                    new System.Net.Http.Headers.CacheControlHeaderValue
                    {
                        NoCache = true,
                    };
                if (candidate.Accept is not null)
                {
                    request.Headers.Accept.ParseAdd(candidate.Accept);
                    request.Headers.TryAddWithoutValidation(
                        "X-GitHub-Api-Version",
                        "2022-11-28");
                }

                using var timeoutSource =
                    CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutSource.CancelAfter(_metadataTimeout);
                using var response = await _httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeoutSource.Token);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(
                    timeoutSource.Token);
                var catalog = await JsonSerializer.DeserializeAsync(
                    stream,
                    LauncherJsonContext.Default.AddonsCatalogDto,
                    timeoutSource.Token);
                return catalog
                       ?? throw new JsonException("Пустой ответ catalog.json.");
            }
            catch (OperationCanceledException error)
                when (!cancellationToken.IsCancellationRequested)
            {
                var timeoutError = new TimeoutException(
                    $"Тайм-аут загрузки catalog.json: {_metadataTimeout.TotalSeconds:0} с.",
                    error);
                errors.Add(timeoutError);
                LauncherLog.Warning(
                    "Addons",
                    $"{candidate.Url} timed out after "
                    + $"{_metadataTimeout.TotalSeconds:0} seconds.");
            }
            catch (Exception error) when (
                error is HttpRequestException
                or JsonException
                or NotSupportedException)
            {
                errors.Add(error);
                LauncherLog.Warning(
                    "Addons",
                    $"Could not download catalog from {candidate.Url}: "
                    + $"{error.Message}");
            }
        }

        throw new AggregateException(
            "Не удалось загрузить catalog.json ни с одного адреса.",
            errors);
    }

    private async Task DownloadAndInstallPackAsync(
        string gameDirectory,
        AddonsCatalogDto catalog,
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken)
    {
        var downloadUrl = BuildReleaseDownloadUrl(catalog);
        var assetName = ResolveReleaseAssetName(catalog);
        var addonsRoot = GetAddonsRoot(gameDirectory);
        var archivePath = Path.Combine(addonsRoot, ".pack.download.tmp");
        var extractDirectory = Path.Combine(addonsRoot, ".pack.extract.tmp");
        var packDirectory = GetPackDirectory(gameDirectory);

        try
        {
            progress?.Report(new LauncherProgress(
                18,
                "Аддоны",
                $"Скачивание {assetName}"));
            LauncherLog.Info("Addons", $"Downloading pack from {downloadUrl}.");
            await DownloadReleaseAsync(
                downloadUrl,
                assetName,
                archivePath,
                progress,
                cancellationToken);

            if (Directory.Exists(extractDirectory))
            {
                Directory.Delete(extractDirectory, true);
            }

            Directory.CreateDirectory(extractDirectory);
            progress?.Report(new LauncherProgress(
                85,
                "Аддоны",
                "Распаковка пака"));
            ZipFile.ExtractToDirectory(
                archivePath,
                extractDirectory,
                overwriteFiles: true);

            BackupCurrentPack(addonsRoot);

            if (Directory.Exists(packDirectory))
            {
                Directory.Delete(packDirectory, true);
            }

            Directory.Move(extractDirectory, packDirectory);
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

    private static void BackupCurrentPack(string addonsRoot)
    {
        var previousRoot = Path.Combine(addonsRoot, PreviousFolderName);
        var catalogPath = Path.Combine(addonsRoot, CatalogFileName);
        var packPath = Path.Combine(addonsRoot, PackFolderName);

        if (!File.Exists(catalogPath) && !Directory.Exists(packPath))
        {
            return;
        }

        if (Directory.Exists(previousRoot))
        {
            Directory.Delete(previousRoot, true);
        }

        Directory.CreateDirectory(previousRoot);

        if (File.Exists(catalogPath))
        {
            File.Move(
                catalogPath,
                Path.Combine(previousRoot, CatalogFileName));
        }

        if (Directory.Exists(packPath))
        {
            Directory.Move(
                packPath,
                Path.Combine(previousRoot, PackFolderName));
        }
    }

    private static string ResolveReleaseAssetName(AddonsCatalogDto catalog)
    {
        if (!string.IsNullOrWhiteSpace(catalog.Release?.Asset))
        {
            return catalog.Release.Asset;
        }

        return $"pandawow_addons_{catalog.PackVersion}.zip";
    }

    private static string BuildReleaseDownloadUrl(AddonsCatalogDto catalog)
    {
        var owner = string.IsNullOrWhiteSpace(catalog.Release?.Owner)
            ? DefaultReleaseOwner
            : catalog.Release.Owner;
        var repo = string.IsNullOrWhiteSpace(catalog.Release?.Repo)
            ? DefaultReleaseRepo
            : catalog.Release.Repo;
        var tag = string.IsNullOrWhiteSpace(catalog.Release?.Tag)
            ? null
            : Uri.EscapeDataString(catalog.Release.Tag);
        var assetName = ResolveReleaseAssetName(catalog);
        var releasePath = tag is null
            ? "releases/latest/download"
            : $"releases/download/{tag}";
        return $"https://github.com/{Uri.EscapeDataString(owner)}/"
               + $"{Uri.EscapeDataString(repo)}/{releasePath}/"
               + Uri.EscapeDataString(assetName);
    }

    private async Task DownloadReleaseAsync(
        string downloadUrl,
        string assetName,
        string destinationPath,
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(
            downloadUrl,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();
        var totalBytes = response.Content.Headers.ContentLength ?? 0;
        progress?.Report(new LauncherProgress(
            20,
            "Аддоны",
            totalBytes > 0
                ? $"{assetName}: 0 / {FormatBytes(totalBytes)}"
                : assetName));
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
                ? 20 + Math.Min(60, downloaded * 60d / totalBytes)
                : 20 + Math.Min(60, downloaded / (256d * 1024));
            progress?.Report(new LauncherProgress(
                percentage,
                "Аддоны",
                totalBytes > 0
                    ? $"{assetName}: {FormatBytes(downloaded)} / {FormatBytes(totalBytes)}"
                    : $"{assetName}: {FormatBytes(downloaded)}"));
        }
    }

    private static async Task SaveCatalogAsync(
        string gameDirectory,
        AddonsCatalogDto catalog,
        CancellationToken cancellationToken)
    {
        var catalogPath = GetCatalogPath(gameDirectory);
        var temporaryPath = catalogPath + ".tmp";
        await using (var stream = new FileStream(
                         temporaryPath,
                         FileMode.Create,
                         FileAccess.Write,
                         FileShare.None,
                         4096,
                         FileOptions.Asynchronous))
        {
            await JsonSerializer.SerializeAsync(
                stream,
                catalog,
                LauncherJsonContext.Default.AddonsCatalogDto,
                cancellationToken);
        }

        File.Move(temporaryPath, catalogPath, overwrite: true);
    }

    private static void ValidateCatalog(AddonsCatalogDto catalog)
    {
        if (catalog.SchemaVersion != 1)
        {
            throw new InvalidDataException(
                $"Неподдерживаемая schemaVersion: {catalog.SchemaVersion}.");
        }

        if (string.IsNullOrWhiteSpace(catalog.PackVersion))
        {
            throw new InvalidDataException("catalog.json не содержит packVersion.");
        }

        if (catalog.Addons.Length == 0)
        {
            throw new InvalidDataException("catalog.json не содержит аддонов.");
        }
    }

    private static void CopyDirectory(
        string sourceDirectory,
        string destinationDirectory,
        bool overwrite)
    {
        Directory.CreateDirectory(destinationDirectory);
        foreach (var directory in Directory.EnumerateDirectories(
                     sourceDirectory,
                     "*",
                     SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceDirectory, directory);
            Directory.CreateDirectory(Path.Combine(destinationDirectory, relative));
        }

        foreach (var file in Directory.EnumerateFiles(
                     sourceDirectory,
                     "*",
                     SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceDirectory, file);
            var destinationPath = Path.Combine(destinationDirectory, relative);
            var destinationFolder = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(destinationFolder))
            {
                Directory.CreateDirectory(destinationFolder);
            }

            File.Copy(file, destinationPath, overwrite);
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
                "Addons",
                $"Could not delete temporary file {path}: {error.Message}");
        }
    }
}
