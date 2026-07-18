using Avalonia;
using PandaWOW.Launcher.Bridge;
using PandaWOW.Launcher.Configuration;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Security;
using PandaWOW.Launcher.Services;
using PandaWOW.Launcher.Updates;

namespace PandaWOW.Launcher;

internal static class Program
{
    private static string? _updateAcknowledgementPath;

    public static CredentialProtector CredentialProtector { get; } = new();

    public static ILauncherConfigurationStore ConfigurationStore { get; private set; } =
        new LauncherConfigurationStore(CredentialProtector);

    public static SingleInstanceService? SingleInstance { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        if (LauncherUpdateHelper.IsHelperInvocation(args))
        {
            return LauncherUpdateHelper.Run(args);
        }

        args = ExtractUpdateAcknowledgement(args);
        SingleInstance = SingleInstanceService.Acquire(out var isPrimary);
        if (!isPrimary)
        {
            SingleInstanceService.SignalPrimaryInstance();
            SingleInstance.Dispose();
            SingleInstance = null;
            return 0;
        }
        SingleInstance.StartListening();

        RegisterGlobalErrorHandlers();
        LauncherLog.Info("Startup", $"Launcher starting. OS={Environment.OSVersion}, BaseDir={AppContext.BaseDirectory}");
        ConfigurationStore.LoadOrCreate();
        var gameDirectory = LauncherPaths.ResolveGameDirectory(
            ConfigurationStore.Current.GameDirectory);
        BridgeStartupService.Run(
            gameDirectory,
            ConfigurationStore.FilePath,
            ConfigurationStore.Current.TransferGameData,
            ConfigurationStore.Current.BridgeAddonDebug);

        try
        {
            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
            return 0;
        }
        catch (Exception error)
        {
            LauncherLog.Error("Fatal", "Unhandled exception on the main thread.", error);
            return 1;
        }
        finally
        {
            SingleInstance?.Dispose();
            SingleInstance = null;
        }
    }

    public static void AcknowledgeUpdatedStartup()
    {
        if (string.IsNullOrWhiteSpace(_updateAcknowledgementPath))
        {
            return;
        }

        try
        {
            var path = Path.GetFullPath(_updateAcknowledgementPath);
            var updatesRoot = Path.GetFullPath(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PandaWOW.Launcher",
                "updates")) + Path.DirectorySeparatorChar;
            if (!path.StartsWith(updatesRoot, StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(path).StartsWith(
                    "ack-",
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Unsafe update acknowledgement path.");
            }

            Directory.CreateDirectory(
                Path.GetDirectoryName(path)
                ?? throw new InvalidOperationException(
                    "Could not determine update acknowledgement directory."));
            File.WriteAllText(path, LauncherBuildInfo.Tag);
            LauncherLog.Info("LauncherUpdate", "Updated startup acknowledged.");
            var updateDirectory = Path.GetDirectoryName(path);
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(10));
                try
                {
                    if (updateDirectory is not null
                        && Directory.Exists(updateDirectory))
                    {
                        Directory.Delete(updateDirectory, true);
                    }
                }
                catch (Exception error)
                {
                    LauncherLog.Warning(
                        "LauncherUpdate",
                        $"Could not clean staging directory: {error.Message}");
                }
            });
        }
        catch (Exception error)
        {
            LauncherLog.Error(
                "LauncherUpdate",
                "Could not write update acknowledgement.",
                error);
        }
        finally
        {
            _updateAcknowledgementPath = null;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

        if (OperatingSystem.IsWindows())
        {
            // ANGLE is Avalonia's default Windows renderer and loads d3d11.dll.
            // A game-local DXVK/proxy d3d11.dll next to the launcher would then
            // be loaded into the launcher instead of the Windows system DLL.
            // Software rendering keeps the game DLL untouched and out of the
            // launcher process.
            builder = builder.With(new Win32PlatformOptions
            {
                RenderingMode = [Win32RenderingMode.Software]
            });
        }

        return builder;
    }

    private static void RegisterGlobalErrorHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
        {
            if (eventArgs.ExceptionObject is Exception error)
            {
                LauncherLog.Error(
                    "AppDomain",
                    $"Unhandled exception. IsTerminating={eventArgs.IsTerminating}.",
                    error);
            }
            else
            {
                LauncherLog.Error(
                    "AppDomain",
                    $"Unhandled non-Exception object: {eventArgs.ExceptionObject}");
            }
        };

        TaskScheduler.UnobservedTaskException += (_, eventArgs) =>
        {
            LauncherLog.Error(
                "TaskScheduler",
                "Unobserved task exception.",
                eventArgs.Exception);
            eventArgs.SetObserved();
        };
    }

    private static string[] ExtractUpdateAcknowledgement(string[] args)
    {
        var index = Array.IndexOf(args, "--update-ack");
        if (index < 0 || index + 1 >= args.Length)
        {
            return args;
        }

        _updateAcknowledgementPath = args[index + 1];
        return args
            .Where((_, argumentIndex) =>
                argumentIndex != index && argumentIndex != index + 1)
            .ToArray();
    }
}
