using System.Diagnostics;
using System.Security.Cryptography;
using PandaWOW.Launcher.Diagnostics;

namespace PandaWOW.Launcher.Updates;

internal static class LauncherUpdateHelper
{
    private const int AcknowledgementTimeoutSeconds = 45;

    public static bool IsHelperInvocation(string[] args) =>
        args.Contains("--apply-update", StringComparer.Ordinal);

    public static int Run(string[] args)
    {
        ConfigureFileLogging();
        try
        {
            var options = ParseArguments(args);
            Apply(options);
            return 0;
        }
        catch (Exception error)
        {
            LauncherLog.Error("LauncherUpdateHelper", "Update failed.", error);
            return 1;
        }
    }

    private static void Apply(UpdateHelperOptions options)
    {
        ValidatePaths(options);
        ValidateStagedFile(options);
        WaitForParent(options.ParentProcessId);

        var backupPath = options.TargetPath + ".update-backup";
        var acknowledgementPath = Path.Combine(
            Path.GetDirectoryName(options.StagedPath)!,
            $"ack-{Guid.NewGuid():N}");
        LauncherUpdateFileOperations.Delete(acknowledgementPath);
        LauncherUpdateFileOperations.Delete(backupPath);

        LauncherUpdateFileOperations.Move(options.TargetPath, backupPath);
        try
        {
            LauncherUpdateFileOperations.Copy(
                options.StagedPath,
                options.TargetPath,
                overwrite: false);
            var process = StartUpdatedLauncher(options.TargetPath, acknowledgementPath);
            if (!WaitForAcknowledgement(acknowledgementPath, process))
            {
                TryStop(process);
                throw new InvalidOperationException(
                    "Updated launcher did not confirm successful startup.");
            }

            TryDeleteWithWarning(backupPath, "obsolete launcher backup");
        }
        catch
        {
            LauncherUpdateFileOperations.Delete(options.TargetPath);
            LauncherUpdateFileOperations.Move(
                backupPath,
                options.TargetPath,
                overwrite: true);
            Process.Start(new ProcessStartInfo
            {
                FileName = options.TargetPath,
                UseShellExecute = true,
                WorkingDirectory =
                    Path.GetDirectoryName(options.TargetPath) ?? AppContext.BaseDirectory
            });
            throw;
        }
        finally
        {
            TryDeleteWithWarning(
                acknowledgementPath,
                "update acknowledgement file");
        }
    }

    private static void TryDeleteWithWarning(string path, string description)
    {
        try
        {
            LauncherUpdateFileOperations.Delete(path);
        }
        catch (Exception error)
        {
            LauncherLog.Warning(
                "LauncherUpdateHelper",
                $"Could not remove {description}: {error.Message}");
        }
    }

    private static void ConfigureFileLogging()
    {
        try
        {
            var self = Path.GetFullPath(
                Environment.ProcessPath
                ?? throw new InvalidOperationException(
                    "Could not determine update helper executable path."));
            var updatesRoot = Path.GetFullPath(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PandaWOW.Launcher",
                "updates")) + Path.DirectorySeparatorChar;
            if (!self.StartsWith(updatesRoot, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var directory = Path.GetDirectoryName(self);
            if (directory is not null)
            {
                LauncherLog.ConfigureFile(
                    Path.Combine(directory, "update-helper.log"));
            }
        }
        catch
        {
            // Logging must never prevent the helper from applying an update.
        }
    }

    private static Process StartUpdatedLauncher(
        string targetPath,
        string acknowledgementPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = targetPath,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(targetPath) ?? AppContext.BaseDirectory
        };
        startInfo.ArgumentList.Add("--update-ack");
        startInfo.ArgumentList.Add(acknowledgementPath);
        return Process.Start(startInfo)
               ?? throw new InvalidOperationException("Could not start updated launcher.");
    }

    private static bool WaitForAcknowledgement(string path, Process process)
    {
        var deadline = DateTime.UtcNow.AddSeconds(AcknowledgementTimeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(path))
            {
                return true;
            }

            if (process.HasExited)
            {
                return false;
            }

            Thread.Sleep(200);
        }

        return false;
    }

    private static void TryStop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
                process.WaitForExit(10_000);
            }
        }
        catch (Exception error)
        {
            LauncherLog.Warning(
                "LauncherUpdateHelper",
                $"Could not stop failed updated launcher: {error.Message}");
        }
    }

    private static void WaitForParent(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (!process.WaitForExit(60_000))
            {
                throw new TimeoutException("Launcher did not exit before update timeout.");
            }
        }
        catch (ArgumentException)
        {
            // Parent already exited.
        }
    }

    private static void ValidateStagedFile(UpdateHelperOptions options)
    {
        string hash;
        using (var stream = File.OpenRead(options.StagedPath))
        {
            hash = Convert.ToHexString(SHA256.HashData(stream));
        }

        if (!hash.Equals(options.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Staged launcher SHA-256 does not match.");
        }

        var productVersion = FileVersionInfo
            .GetVersionInfo(options.StagedPath)
            .ProductVersion;
        if (!options.ExpectedVersion.Equals(productVersion, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Staged launcher version is '{productVersion}', "
                + $"expected '{options.ExpectedVersion}'.");
        }
    }

    private static void ValidatePaths(UpdateHelperOptions options)
    {
        var target = Path.GetFullPath(options.TargetPath);
        var staged = Path.GetFullPath(options.StagedPath);
        var updatesRoot = Path.GetFullPath(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PandaWOW.Launcher",
            "updates")) + Path.DirectorySeparatorChar;
        var self = Path.GetFullPath(
            Environment.ProcessPath
            ?? throw new InvalidOperationException(
                "Could not determine update helper executable path."));
        if (!OperatingSystem.IsWindows()
            || !File.Exists(target)
            || !File.Exists(staged)
            || !staged.Equals(self, StringComparison.OrdinalIgnoreCase)
            || !staged.StartsWith(updatesRoot, StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(target).Equals(
                "PandaWOW.Launcher.exe",
                StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(staged).Equals(
                "PandaWOW.Launcher.exe",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Unsafe launcher update paths.");
        }
    }

    private static UpdateHelperOptions ParseArguments(string[] args)
    {
        string Required(string name)
        {
            var index = Array.IndexOf(args, name);
            if (index < 0 || index + 1 >= args.Length)
            {
                throw new ArgumentException($"Missing update argument: {name}");
            }
            return args[index + 1];
        }

        return new UpdateHelperOptions(
            int.Parse(Required("--parent-pid")),
            Required("--target"),
            Required("--staged"),
            Required("--expected-version"),
            Required("--expected-sha256"));
    }

    private sealed record UpdateHelperOptions(
        int ParentProcessId,
        string TargetPath,
        string StagedPath,
        string ExpectedVersion,
        string ExpectedSha256);
}
