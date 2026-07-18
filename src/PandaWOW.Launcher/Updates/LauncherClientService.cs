using System.Text;
using PandaWOW.Launcher.Configuration;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.Security;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.Updates;

public sealed class LauncherClientService(
    ILauncherApiClient apiClient,
    GameUpdatePlanner updatePlanner,
    GameFileDownloader downloader,
    LegacyLauncherEnsureService legacyLauncherEnsureService,
    GameConfigurationService configurationService,
    GameProcessService processService,
    GameVpnService vpnService,
    WineInstallService wineInstallService,
    DxvkInstallService dxvkInstallService,
    LauncherRuntimeOptions options,
    ILauncherConfigurationStore configurationStore,
    CredentialProtector credentialProtector) : ILauncherService
{
    public Task<LauncherOperationResult> DownloadClientAsync(
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        UpdateCoreAsync(progress, cancellationToken);

    public async Task<LauncherOperationResult> CheckFilesAsync(
        IProgress<LauncherProgress>? progress = null,
        bool forceFullVerification = false,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var manifest = await LoadManifestAsync(progress, cancellationToken);
            var fingerprint = ManifestFingerprint.Compute(manifest);
            var configuration = configurationStore.Current;
            var useFastCheck = !forceFullVerification
                && configuration.ClientInstalled
                && !string.IsNullOrWhiteSpace(configuration.VerifiedManifestFingerprint)
                && configuration.VerifiedManifestFingerprint.Equals(
                    fingerprint,
                    StringComparison.OrdinalIgnoreCase);

            if (useFastCheck)
            {
                LauncherLog.Info(
                    "LauncherService",
                    "Using fast size-only client verification.");
            }

            var verificationMode = useFastCheck
                ? GameUpdateVerificationMode.SizeOnly
                : GameUpdateVerificationMode.Full;
            var plan = await updatePlanner.CreatePlanAsync(
                options.GameDirectory,
                manifest,
                progress,
                verificationMode,
                cancellationToken);
            var state = DetermineClientState(plan);

            if (state == ClientState.Ready)
            {
                await SetClientVerificationAsync(true, fingerprint, cancellationToken);
                return new LauncherOperationResult(
                    true,
                    useFastCheck
                        ? "Все файлы клиента актуальны (быстрая проверка)."
                        : "Все файлы клиента актуальны.",
                    ClientState.Ready,
                    CreateSummary(
                        manifest,
                        plan,
                        downloadedFiles: 0,
                        deletedFiles: 0));
            }

            await SetClientVerificationAsync(false, null, cancellationToken);
            return new LauncherOperationResult(
                true,
                $"Требуют загрузки: {plan.Downloads.Count} файлов, "
                + $"{FormatBytes(plan.DownloadBytes)}.",
                state,
                CreateSummary(
                    manifest,
                    plan,
                    downloadedFiles: 0,
                    deletedFiles: 0));
        }
        catch (Exception error)
        {
            return Failure(error);
        }
    }

    public Task<LauncherOperationResult> UpdateClientAsync(
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        UpdateCoreAsync(progress, cancellationToken);

    public Task<bool> IsWineUpdateAvailableAsync(CancellationToken cancellationToken = default) =>
        wineInstallService.IsUpdateAvailableAsync(cancellationToken);

    public async Task<WineUpdateStatus?> GetWineUpdateStatusAsync(
        CancellationToken cancellationToken = default)
    {
        var updateInfo = await wineInstallService.GetUpdateInfoAsync(cancellationToken);
        if (updateInfo is null)
        {
            return null;
        }

        return new WineUpdateStatus(
            wineInstallService.GetInstalledVersion() ?? "неизвестно",
            updateInfo.Version);
    }

    public async Task<LauncherOperationResult> UpdateWineAsync(
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await wineInstallService.UpdateAsync(progress, cancellationToken);
            return new LauncherOperationResult(
                true,
                $"Wine обновлён до версии {wineInstallService.GetInstalledVersion()}.",
                ClientState.Unknown);
        }
        catch (Exception error)
        {
            return Failure(error);
        }
    }

    public async Task<IReadOnlyList<string>> GetRealmsAsync(
        CancellationToken cancellationToken = default)
    {
        var manifest = await apiClient.GetLauncherDataAsync(
            options.LauncherLanguage,
            options.GameLanguage,
            cancellationToken);
        return manifest.Data.LauncherInfo.Realms
            .Where(realm => !string.IsNullOrWhiteSpace(realm))
            .Select(realm => realm.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public Task<string> GetLogonHostAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult(LauncherLogonHosts.Normalize(configurationStore.Current.LogonHost));

    public async Task<LauncherOperationResult> DownloadAndStartAsync(
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var updateResult = await UpdateCoreAsync(progress, cancellationToken);
        if (!updateResult.IsSuccess || updateResult.ClientState != ClientState.Ready)
        {
            return updateResult;
        }

        return await StartGameAsync(progress, cancellationToken);
    }

    public async Task<LauncherOperationResult> StartGameAsync(
        IProgress<LauncherProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            progress?.Report(new LauncherProgress(
                10,
                "Подготовка игры",
                "Загрузка параметров игрового мира"));
            var manifest = await apiClient.GetLauncherDataAsync(
                options.LauncherLanguage,
                options.GameLanguage,
                cancellationToken);
            await configurationService.WriteRealmConfigurationAsync(
                options.GameDirectory,
                options.GameLanguage,
                manifest.Data.LauncherInfo,
                configurationStore.Current.LogonHost,
                options.SelectedRealm,
                cancellationToken);
            dxvkInstallService.SynchronizeInstalledLibraries(
                options.GameDirectory,
                options.EnableDxvk,
                options.Use32BitClient,
                options.EnableDxvk && options.DxvkHud);
            var launchArguments = BuildLaunchArguments();
            var vpnSession = await vpnService.StartAsync(
                configurationStore.Current.Vpn,
                progress,
                cancellationToken);
            processService.Start(
                options.GameDirectory,
                options.Use32BitClient,
                launchArguments,
                vpnSession);
            progress?.Report(new LauncherProgress(100, "Игра запущена", string.Empty));
            return new LauncherOperationResult(
                true,
                "Игровой клиент запущен.",
                ClientState.Ready);
        }
        catch (Exception error)
        {
            return Failure(error);
        }
    }

    private async Task<LauncherOperationResult> UpdateCoreAsync(
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken)
    {
        try
        {
            LauncherLog.Info(
                "LauncherService",
                $"Client update started. GameDirectory={options.GameDirectory}, "
                + $"LauncherLanguage={options.LauncherLanguage}, "
                + $"GameLanguage={options.GameLanguage}.");
            Directory.CreateDirectory(options.GameDirectory);
            if (OperatingSystem.IsLinux())
            {
                await wineInstallService.EnsureInstalledAsync(progress, cancellationToken);
            }
            if (options.EnableDxvk)
            {
                await dxvkInstallService.EnsureLatestAsync(progress, cancellationToken);
            }

            var manifest = await LoadManifestAsync(progress, cancellationToken);
            var plan = await updatePlanner.CreatePlanAsync(
                options.GameDirectory,
                manifest,
                progress,
                GameUpdateVerificationMode.Full,
                cancellationToken);
            var initialState = DetermineClientState(plan);
            if (initialState != ClientState.Ready)
            {
                await SetClientVerificationAsync(false, null, cancellationToken);
            }

            LauncherLog.Info(
                "LauncherService",
                $"Update plan created. Downloads={plan.Downloads.Count}, "
                + $"DownloadBytes={plan.DownloadBytes}, Deletes={plan.FilesToDelete.Count}.");

            foreach (var item in plan.Downloads)
            {
                LauncherLog.Info(
                    "LauncherService",
                    $"Planned download: {item.File.FileName}; Reason={item.Reason}; "
                    + $"Size={item.File.Size}; MD5="
                    + $"{(string.IsNullOrWhiteSpace(item.File.Hash) ? "<not provided>" : item.File.Hash)}.");
            }

            if (plan.Downloads.Count > 0)
            {
                EnsureSufficientDiskSpace(options.GameDirectory, plan.DownloadBytes);
                await downloader.DownloadAsync(
                    options.GameDirectory,
                    plan.Downloads,
                    progress,
                    cancellationToken);
            }

            await legacyLauncherEnsureService.EnsureAsync(
                options.GameDirectory,
                manifest.Data.LauncherInfo.LegacyLauncherUrl,
                manifest.Data.LauncherInfo.LegacyLauncherVersion,
                progress,
                cancellationToken);

            var deletedFiles = DeleteObsoleteFiles(plan.FilesToDelete);
            await configurationService.WriteRealmConfigurationAsync(
                options.GameDirectory,
                options.GameLanguage,
                manifest.Data.LauncherInfo,
                configurationStore.Current.LogonHost,
                options.SelectedRealm,
                cancellationToken);

            progress?.Report(new LauncherProgress(
                0,
                "Контрольная проверка",
                "Проверка загруженных файлов"));
            var verificationPlan = await updatePlanner.CreatePlanAsync(
                options.GameDirectory,
                manifest,
                progress,
                GameUpdateVerificationMode.Full,
                cancellationToken);
            if (verificationPlan.Downloads.Count > 0)
            {
                await SetClientVerificationAsync(false, null, cancellationToken);
                return new LauncherOperationResult(
                    false,
                    $"После загрузки проверку не прошли "
                    + $"{verificationPlan.Downloads.Count} файлов.",
                    ClientState.Incomplete,
                    CreateSummary(
                        manifest,
                        verificationPlan,
                        downloadedFiles: plan.Downloads.Count,
                        deletedFiles: 0));
            }

            dxvkInstallService.SynchronizeInstalledLibraries(
                options.GameDirectory,
                options.EnableDxvk,
                options.Use32BitClient,
                options.EnableDxvk && options.DxvkHud);

            await SetClientVerificationAsync(
                true,
                ManifestFingerprint.Compute(manifest),
                cancellationToken);
            progress?.Report(new LauncherProgress(
                100,
                "Клиент готов",
                $"Обновлено файлов: {plan.Downloads.Count}"));
            LauncherLog.Info(
                "LauncherService",
                $"Client update completed. UpdatedFiles={plan.Downloads.Count}.");
            return new LauncherOperationResult(
                true,
                plan.Downloads.Count == 0
                    ? "Клиент уже обновлён."
                    : $"Успешно обновлено файлов: {plan.Downloads.Count}.",
                ClientState.Ready,
                CreateSummary(
                    manifest,
                    plan,
                    downloadedFiles: plan.Downloads.Count,
                    deletedFiles: deletedFiles));
        }
        catch (Exception error)
        {
            return Failure(error);
        }
    }

    private async Task<LauncherManifest> LoadManifestAsync(
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(new LauncherProgress(
            0,
            "Получение manifest",
            "Подключение к API PandaWOW"));
        return await apiClient.GetLauncherDataAsync(
            options.LauncherLanguage,
            options.GameLanguage,
            cancellationToken);
    }

    private static int DeleteObsoleteFiles(IEnumerable<string> paths)
    {
        var deletedFiles = 0;
        foreach (var path in paths)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
            deletedFiles++;
        }

        return deletedFiles;
    }

    private static ClientOperationSummary CreateSummary(
        LauncherManifest manifest,
        GameUpdatePlan plan,
        int downloadedFiles,
        int deletedFiles)
    {
        var fingerprint = ManifestFingerprint.Compute(manifest);
        var version = string.IsNullOrWhiteSpace(manifest.Data.LauncherInfo.LegacyLauncherVersion)
            ? fingerprint[..12]
            : manifest.Data.LauncherInfo.LegacyLauncherVersion;
        return new ClientOperationSummary(
            manifest.Files.Count,
            downloadedFiles,
            deletedFiles,
            plan.DownloadBytes,
            version,
            manifest.SourceHost.GetLeftPart(UriPartial.Authority),
            BuildManifestPreview(manifest),
            DateTimeOffset.Now);
    }

    private static string BuildManifestPreview(LauncherManifest manifest)
    {
        var builder = new StringBuilder()
            .AppendLine($"source: {manifest.SourceHost.GetLeftPart(UriPartial.Authority)}")
            .AppendLine($"files: {manifest.Files.Count}")
            .AppendLine($"legacy launcher version: {manifest.Data.LauncherInfo.LegacyLauncherVersion}")
            .AppendLine($"legacy launcher url: {manifest.Data.LauncherInfo.LegacyLauncherUrl}")
            .AppendLine($"realm list: {manifest.Data.LauncherInfo.RealmList}")
            .AppendLine();

        foreach (var file in manifest.Files
                     .OrderBy(file => file.FileName, StringComparer.OrdinalIgnoreCase))
        {
            builder
                .Append(file.FileName)
                .Append(" | ")
                .Append(file.Size)
                .Append(" bytes | ")
                .Append(file.Hash)
                .AppendLine();
        }

        return builder.ToString();
    }

    private ClientState DetermineClientState(GameUpdatePlan plan)
    {
        if (plan.Downloads.Count == 0)
        {
            return ClientState.Ready;
        }

        var hasExecutable =
            File.Exists(Path.Combine(options.GameDirectory, "PandaWoW-64.exe"))
            || File.Exists(Path.Combine(options.GameDirectory, "PandaWoW-32.exe"));
        return hasExecutable
            ? ClientState.Incomplete
            : ClientState.Missing;
    }

    private Task SetClientVerificationAsync(
        bool installed,
        string? fingerprint,
        CancellationToken cancellationToken = default)
    {
        var current = configurationStore.Current;
        if (current.ClientInstalled == installed
            && string.Equals(
                current.VerifiedManifestFingerprint,
                fingerprint,
                StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        return configurationStore.UpdateAsync(
            configuration =>
            {
                configuration.ClientInstalled = installed;
                configuration.VerifiedManifestFingerprint = installed ? fingerprint : null;
            },
            cancellationToken);
    }

    private static void EnsureSufficientDiskSpace(
        string gameDirectory,
        long downloadBytes)
    {
        if (downloadBytes <= 0)
        {
            return;
        }

        var fullPath = Path.GetFullPath(gameDirectory);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var drive = DriveInfo.GetDrives()
            .Where(candidate => fullPath.StartsWith(
                candidate.RootDirectory.FullName,
                comparison))
            .OrderByDescending(candidate => candidate.RootDirectory.FullName.Length)
            .FirstOrDefault();
        if (drive is null || !drive.IsReady)
        {
            return;
        }

        var reserve = Math.Max(256L * 1024 * 1024, downloadBytes / 20);
        var required = checked(downloadBytes + reserve);
        if (drive.AvailableFreeSpace >= required)
        {
            return;
        }

        throw new IOException(
            $"Недостаточно места на диске. Для загрузки и временных файлов нужно "
            + $"{FormatBytes(required)}, доступно {FormatBytes(drive.AvailableFreeSpace)}.");
    }

    private string? BuildLaunchArguments() =>
        GameLaunchArguments.Build(
            configurationStore.Current,
            credentialProtector,
            options.EnableConsole,
            options.GraphicsApi);

    private static LauncherOperationResult Failure(Exception error)
    {
        LauncherLog.Error("LauncherService", "Launcher operation failed.", error);
        return new(false, error switch
        {
            OperationCanceledException => "Операция отменена.",
            UnauthorizedAccessException => "Нет прав на изменение каталога игры.",
            _ => LauncherLog.FormatReasonChain(error)
        });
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
}
