using System.Text.Json;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Localization;
using PandaWOW.Launcher.Security;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.Configuration;

public sealed class LauncherConfigurationStore : ILauncherConfigurationStore
{
    private const string DefaultConfigFileName = "pconfig.json";

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly CredentialProtector _credentialProtector;

    public LauncherConfigurationStore(CredentialProtector? credentialProtector = null)
    {
        _credentialProtector = credentialProtector ?? new CredentialProtector();
        FilePath = Environment.GetEnvironmentVariable("PANDAWOW_CONFIG_PATH")
            ?? Path.Combine(LauncherPaths.WritableDataDirectory, DefaultConfigFileName);
    }

    public string FilePath { get; }

    public LauncherConfiguration Current { get; private set; } = new();

    public void LoadOrCreate()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                using var stream = File.OpenRead(FilePath);
                Current = JsonSerializer.Deserialize(
                              stream,
                              LauncherConfigurationJsonContext.Default.LauncherConfiguration)
                          ?? new LauncherConfiguration();
                Validate(Current, _credentialProtector);
                LauncherLog.Info(
                    "Configuration",
                    $"Configuration loaded from {FilePath}.");
                return;
            }

            Directory.CreateDirectory(
                Path.GetDirectoryName(FilePath)
                ?? throw new InvalidOperationException(
                    $"Не удалось определить каталог config: {FilePath}"));
            ApplyFirstRunDefaults(Current);
            Validate(Current, _credentialProtector);
            SaveAtomicAsync(Current, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            LauncherLog.Info(
                "Configuration",
                $"Default configuration created at {FilePath}.");
        }
        catch (Exception error)
        {
            LauncherLog.Error(
                "Configuration",
                $"Could not load or create {FilePath}; defaults will be used.",
                error);
            Current = new LauncherConfiguration();
            Validate(Current, _credentialProtector);
        }
    }

    public async Task UpdateAsync(
        Action<LauncherConfiguration> update,
        CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            update(Current);
            Validate(Current, _credentialProtector);
            await SaveAtomicAsync(Current, cancellationToken);
            LauncherLog.Info(
                "Configuration",
                $"Configuration saved to {FilePath}.");
        }
        catch (Exception error)
        {
            LauncherLog.Error(
                "Configuration",
                $"Could not save configuration to {FilePath}.",
                error);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task SaveAtomicAsync(
        LauncherConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var temporaryPath = FilePath + ".tmp";
        Directory.CreateDirectory(
            Path.GetDirectoryName(FilePath)
            ?? throw new InvalidOperationException(
                $"Не удалось определить каталог config: {FilePath}"));

        await using (var stream = new FileStream(
                         temporaryPath,
                         FileMode.Create,
                         FileAccess.Write,
                         FileShare.None,
                         16 * 1024,
                         FileOptions.Asynchronous))
        {
            await JsonSerializer.SerializeAsync(
                stream,
                configuration,
                LauncherConfigurationJsonContext.Default.LauncherConfiguration,
                cancellationToken);
            await stream.FlushAsync(cancellationToken);
        }

        File.Move(temporaryPath, FilePath, true);
    }

    private static void Validate(
        LauncherConfiguration configuration,
        CredentialProtector credentialProtector)
    {
        if (string.IsNullOrWhiteSpace(configuration.GameDirectory))
        {
            configuration.GameDirectory = LauncherPaths.DefaultGameDirectory;
        }

        if (string.IsNullOrWhiteSpace(configuration.LauncherLanguage))
        {
            configuration.LauncherLanguage =
                LocalizationCatalog.ResolveLauncherLanguage();
        }

        if (string.IsNullOrWhiteSpace(configuration.GameLanguage))
        {
            configuration.GameLanguage =
                LocalizationCatalog.ResolveGameLanguage();
        }

        configuration.LogonHost = LauncherLogonHosts.Normalize(configuration.LogonHost);

        if (!string.IsNullOrWhiteSpace(configuration.PreferredDownloadMirror)
            && (!Uri.TryCreate(
                    configuration.PreferredDownloadMirror,
                    UriKind.Absolute,
                    out var mirror)
                || mirror.Scheme is not ("http" or "https")))
        {
            LauncherLog.Warning(
                "Configuration",
                $"Invalid preferredDownloadMirror ignored: "
                + $"{configuration.PreferredDownloadMirror}");
            configuration.PreferredDownloadMirror = null;
        }

        ValidateAccountCredentials(configuration, credentialProtector);
        ValidateVpn(configuration);
    }

    private static void ApplyFirstRunDefaults(LauncherConfiguration configuration)
    {
        configuration.Use32BitClient = !Environment.Is64BitOperatingSystem;

        if (!OperatingSystem.IsLinux())
        {
            configuration.EnableDxvk = false;
            configuration.DxvkHud = false;

            LauncherLog.Info(
                "FirstRun",
                $"Automatic platform defaults applied. "
                + $"OS64Bit={Environment.Is64BitOperatingSystem}, "
                + $"Use32BitClient={configuration.Use32BitClient}, "
                + "EnableDxvk=False, Vulkan check skipped on this platform.");
            return;
        }

        var vulkan = VulkanAvailability.Check();
        configuration.EnableDxvk = vulkan.IsAvailable;
        configuration.DxvkHud = false;

        LauncherLog.Info(
            "FirstRun",
            $"Automatic platform defaults applied. "
            + $"OS64Bit={Environment.Is64BitOperatingSystem}, "
            + $"Use32BitClient={configuration.Use32BitClient}, "
            + $"VulkanLoader={vulkan.LoaderName ?? "<not found>"}, "
            + $"VulkanApi={vulkan.ApiVersion?.ToString() ?? "<unknown>"}, "
            + $"VulkanInstance={vulkan.InstanceCreated}, "
            + $"VulkanDevices={vulkan.PhysicalDeviceCount}, "
            + $"EnableDxvk={configuration.EnableDxvk}, "
            + $"Reason={vulkan.Error ?? "<none>"}.");
    }

    private static void ValidateAccountCredentials(
        LauncherConfiguration configuration,
        CredentialProtector credentialProtector)
    {
        configuration.Accounts ??= [];
        if (configuration.Accounts.Count == 0
            && !string.IsNullOrWhiteSpace(configuration.AccountLogin)
            && !string.IsNullOrWhiteSpace(configuration.AccountPassword)
            && credentialProtector.TryUnprotect(configuration.AccountLogin, out _)
            && credentialProtector.TryUnprotect(configuration.AccountPassword, out _))
        {
            var migrated = new LauncherAccountConfiguration
            {
                Login = configuration.AccountLogin,
                Password = configuration.AccountPassword
            };
            configuration.Accounts.Add(migrated);
            configuration.SelectedAccountId = migrated.Id;
        }

        configuration.Accounts.RemoveAll(account =>
            string.IsNullOrWhiteSpace(account.Id)
            || !AccountCredentials.TryDecrypt(
                account,
                credentialProtector,
                out _,
                out _));
        if (configuration.Accounts.All(account =>
                !account.Id.Equals(
                    configuration.SelectedAccountId,
                    StringComparison.Ordinal)))
        {
            configuration.SelectedAccountId = configuration.Accounts.FirstOrDefault()?.Id;
        }

        var selected = configuration.Accounts.FirstOrDefault(account =>
            account.Id.Equals(configuration.SelectedAccountId, StringComparison.Ordinal));
        configuration.AccountLogin = selected?.Login;
        configuration.AccountPassword = selected?.Password;

        var hasLogin = !string.IsNullOrWhiteSpace(configuration.AccountLogin);
        var hasPassword = !string.IsNullOrWhiteSpace(configuration.AccountPassword);
        if (!hasLogin && !hasPassword)
        {
            return;
        }

        if (hasLogin
            && hasPassword
            && AccountCredentials.TryDecrypt(
                configuration,
                credentialProtector,
                out _,
                out _))
        {
            return;
        }

        LauncherLog.Warning(
            "Configuration",
            "Stored account credentials are invalid and were cleared.");
        configuration.AccountLogin = null;
        configuration.AccountPassword = null;
    }

    private static void ValidateVpn(LauncherConfiguration configuration)
    {
        configuration.Vpn ??= new LauncherVpnConfiguration();
        if (!LauncherVpnModes.IsKnown(configuration.Vpn.Mode))
        {
            LauncherLog.Warning(
                "Configuration",
                $"Unknown VPN mode ignored: {configuration.Vpn.Mode}");
            configuration.Vpn.Mode = LauncherVpnModes.Disabled;
        }

        if (configuration.Vpn.Socks5Port is < 1 or > 65535)
        {
            configuration.Vpn.Socks5Port = 1080;
        }

        configuration.Vpn.Socks5Host = configuration.Vpn.Socks5Host.Trim();
        configuration.Vpn.Socks5Username = configuration.Vpn.Socks5Username.Trim();
        configuration.Vpn.XrayLink = configuration.Vpn.XrayLink.Trim();
        configuration.Vpn.XrayExecutablePath = configuration.Vpn.XrayExecutablePath.Trim();
    }
}
