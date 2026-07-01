using PandaWOW.Launcher.Networking;
using PandaWOW.Launcher.Services;
using System.Diagnostics;

namespace PandaWOW.Launcher.Updates;

public sealed class GameUpdatePlanner(FileHashService hashService)
{
    private const long OneMegabyte = 1024 * 1024;
    private const long MpqHashLimit = 100 * OneMegabyte;

    public async Task<GameUpdatePlan> CreatePlanAsync(
        string gameDirectory,
        LauncherManifest manifest,
        IProgress<LauncherProgress>? progress = null,
        GameUpdateVerificationMode verificationMode = GameUpdateVerificationMode.Full,
        CancellationToken cancellationToken = default)
    {
        var downloads = new List<FileUpdateItem>();
        var files = manifest.Files;
        var stopwatch = Stopwatch.StartNew();
        var progressTitle = verificationMode == GameUpdateVerificationMode.SizeOnly
            ? "Быстрая проверка"
            : "Проверка файлов";

        progress?.Report(new LauncherProgress(
            0,
            progressTitle,
            files.Count == 0
                ? "Manifest не содержит файлов"
                : $"Подготовка к проверке {files.Count} файлов"));

        for (var index = 0; index < files.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = files[index];

            var target = SafeGamePath.Resolve(gameDirectory, file.FileName);
            var reason = await GetUpdateReasonAsync(
                target,
                file,
                verificationMode,
                cancellationToken);
            if (reason is not null)
            {
                downloads.Add(new FileUpdateItem(file, reason.Value));
            }

            var completed = index + 1;
            var percentage = files.Count == 0 ? 100 : completed * 100d / files.Count;
            var remaining = EstimateRemaining(
                stopwatch.Elapsed,
                completed,
                files.Count);
            progress?.Report(new LauncherProgress(
                percentage,
                progressTitle,
                $"{file.FileName} · {completed}/{files.Count}",
                remaining,
                file.FileName,
                completed,
                files.Count));
        }

        var activeFiles = manifest.Files
            .Select(file => SafeGamePath.Resolve(gameDirectory, file.FileName))
            .ToHashSet(PathComparer);
        var deletes = manifest.Data.LauncherInfo.FilesToDelete
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => SafeGamePath.Resolve(gameDirectory, path))
            .Distinct(PathComparer)
            .ToArray();
        if (deletes.Any(activeFiles.Contains))
        {
            throw new InvalidDataException(
                "Manifest одновременно требует скачать и удалить один и тот же файл.");
        }

        return new GameUpdatePlan(downloads, deletes);
    }

    private static TimeSpan? EstimateRemaining(
        TimeSpan elapsed,
        int completed,
        int total)
    {
        if (completed <= 0 || completed >= total || elapsed <= TimeSpan.Zero)
        {
            return completed >= total ? TimeSpan.Zero : null;
        }

        var seconds = elapsed.TotalSeconds / completed * (total - completed);
        return TimeSpan.FromSeconds(Math.Max(0, seconds));
    }

    private async Task<FileUpdateReason?> GetUpdateReasonAsync(
        string target,
        PatchFileDto file,
        GameUpdateVerificationMode verificationMode,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(target))
        {
            return FileUpdateReason.Missing;
        }

        var actualSize = new FileInfo(target).Length;
        var isMpq = string.Equals(
            Path.GetExtension(target),
            ".mpq",
            StringComparison.OrdinalIgnoreCase);

        if (isMpq)
        {
            // Legacy compatibility: MPQ can contain an appended tail up to 1 MiB.
            if (actualSize < file.Size || Math.Abs(actualSize - file.Size) > OneMegabyte)
            {
                return FileUpdateReason.SizeMismatch;
            }

            if (verificationMode == GameUpdateVerificationMode.Full
                && !string.IsNullOrWhiteSpace(file.Hash)
                && file.Size < MpqHashLimit)
            {
                var hash = await hashService.ComputeMd5Async(
                    target,
                    file.Size,
                    cancellationToken);
                if (!hash.Equals(file.Hash, StringComparison.OrdinalIgnoreCase))
                {
                    return FileUpdateReason.HashMismatch;
                }
            }

            return null;
        }

        if (file.Size > 0 && actualSize != file.Size)
        {
            return FileUpdateReason.SizeMismatch;
        }

        if (verificationMode == GameUpdateVerificationMode.Full
            && !string.IsNullOrWhiteSpace(file.Hash))
        {
            var hash = await hashService.ComputeMd5Async(
                target,
                cancellationToken: cancellationToken);
            if (!hash.Equals(file.Hash, StringComparison.OrdinalIgnoreCase))
            {
                return FileUpdateReason.HashMismatch;
            }
        }

        return null;
    }

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
}
