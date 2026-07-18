using System.Diagnostics;

namespace PandaWOW.Launcher.Updates;

public sealed class GameProcessService
{
    private readonly object _sync = new();
    private Process? _process;
    private IDisposable? _sidecar;

    public event EventHandler<GameProcessChangedEventArgs>? ProcessChanged;

    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return _process is { HasExited: false };
            }
        }
    }

    public Process Start(
        string gameDirectory,
        bool use32BitClient,
        string? launchArguments = null,
        IDisposable? sidecar = null)
    {
        lock (_sync)
        {
            if (_process is { HasExited: false })
            {
                throw new InvalidOperationException("Игровой клиент уже запущен.");
            }
        }

        var executableName =
            Environment.Is64BitOperatingSystem && !use32BitClient
                ? "PandaWoW-64.exe"
                : "PandaWoW-32.exe";
        var executable = SafeGamePath.Resolve(gameDirectory, executableName);
        if (!File.Exists(executable))
        {
            throw new FileNotFoundException(
                $"Игровой клиент {executableName} не найден.",
                executable);
        }

        ProcessStartInfo startInfo;
        if (OperatingSystem.IsWindows())
        {
            startInfo = new ProcessStartInfo(executable)
            {
                WorkingDirectory = gameDirectory,
                UseShellExecute = false
            };
            if (!string.IsNullOrWhiteSpace(launchArguments))
            {
                startInfo.Arguments = launchArguments;
            }
        }
        else
        {
            var wineBinary = WineInstallService.WineBinaryPath;
            if (!File.Exists(wineBinary))
            {
                throw new FileNotFoundException(
                    "Wine не установлен. Сначала скачайте клиент.",
                    wineBinary);
            }

            Directory.CreateDirectory(WineInstallService.WinePrefixPath);
            startInfo = new ProcessStartInfo(wineBinary)
            {
                WorkingDirectory = gameDirectory,
                UseShellExecute = false
            };
            startInfo.Environment["WINEARCH"] = use32BitClient ? "win32" : "win64";
            startInfo.Environment["WINEPREFIX"] = WineInstallService.WinePrefixPath;
            startInfo.ArgumentList.Add(executable);
            if (!string.IsNullOrWhiteSpace(launchArguments))
            {
                foreach (var argument in launchArguments.Split(
                             ' ',
                             StringSplitOptions.RemoveEmptyEntries))
                {
                    startInfo.ArgumentList.Add(argument);
                }
            }
        }

        Process process;
        try
        {
            process = Process.Start(startInfo)
                      ?? throw new InvalidOperationException(
                          "Не удалось запустить игровой процесс.");
        }
        catch
        {
            sidecar?.Dispose();
            throw;
        }

        lock (_sync)
        {
            _process?.Dispose();
            _sidecar?.Dispose();
            _process = process;
            _sidecar = sidecar;
        }
        process.Exited += OnProcessExited;
        process.EnableRaisingEvents = true;
        ProcessChanged?.Invoke(
            this,
            new GameProcessChangedEventArgs(true, null, false));
        return process;
    }

    private void OnProcessExited(object? sender, EventArgs eventArgs)
    {
        if (sender is not Process process)
        {
            return;
        }

        int? exitCode = null;
        try
        {
            exitCode = process.ExitCode;
        }
        catch (InvalidOperationException)
        {
        }

        var wasCurrent = false;
        lock (_sync)
        {
            if (ReferenceEquals(_process, process))
            {
                _process = null;
                _sidecar?.Dispose();
                _sidecar = null;
                wasCurrent = true;
            }
        }
        if (!wasCurrent)
        {
            return;
        }

        process.Exited -= OnProcessExited;
        process.Dispose();
        ProcessChanged?.Invoke(
            this,
            new GameProcessChangedEventArgs(
                false,
                exitCode,
                exitCode is not null and not 0));
    }
}

public sealed record GameProcessChangedEventArgs(
    bool IsRunning,
    int? ExitCode,
    bool Crashed);
