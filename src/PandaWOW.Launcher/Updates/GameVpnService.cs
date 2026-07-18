using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PandaWOW.Launcher.Configuration;
using PandaWOW.Launcher.Diagnostics;
using PandaWOW.Launcher.Services;

namespace PandaWOW.Launcher.Updates;

public sealed class GameVpnService(XrayInstallService xrayInstallService)
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private const string TunInboundTag = "pandawow-tun";
    private const string VpnOutboundTag = "pandawow-vpn";
    private const string DirectOutboundTag = "direct";

    public async Task<GameVpnSession?> StartAsync(
        LauncherVpnConfiguration configuration,
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (configuration.Mode == LauncherVpnModes.Disabled)
        {
            return null;
        }

        var xrayExecutable = await ResolveXrayExecutableAsync(
            configuration,
            progress,
            cancellationToken);
        var xrayDirectory = Path.GetDirectoryName(xrayExecutable);
        await xrayInstallService.EnsureWintunAsync(
            xrayDirectory,
            progress,
            cancellationToken);
        var configPath = Path.Combine(
            Path.GetTempPath(),
            $"pandawow-xray-{Guid.NewGuid():N}.json");
        var logPath = Path.ChangeExtension(configPath, ".log");
        var configJson = BuildXrayConfig(configuration, logPath);
        await File.WriteAllTextAsync(configPath, configJson, Utf8NoBom, cancellationToken);

        try
        {
            await ValidateConfigAsync(
                xrayExecutable,
                xrayDirectory,
                configPath,
                cancellationToken);
            var process = Process.Start(CreateStartInfo(
                              xrayExecutable,
                              xrayDirectory,
                              configPath))
                          ?? throw new InvalidOperationException(
                              "Не удалось запустить Xray.");
            var session = new GameVpnSession(process, configPath, logPath);
            try
            {
                await session.WaitForStartupAsync(cancellationToken);
            }
            catch
            {
                session.Dispose();
                throw;
            }

            LauncherLog.Info(
                "GameVpn",
                $"Xray started for mode {configuration.Mode}. Executable={xrayExecutable}");
            return session;
        }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223)
        {
            TryDelete(configPath);
            throw new OperationCanceledException(
                "Запуск Xray с повышенными правами отменен пользователем.",
                error);
        }
        catch
        {
            TryDelete(configPath);
            TryDelete(logPath);
            throw;
        }
    }

    internal static string BuildXrayConfig(
        LauncherVpnConfiguration configuration,
        string? logPath = null)
    {
        if (configuration.Mode == LauncherVpnModes.Socks5)
        {
            return BuildConfigWithOutbound(BuildSocksOutbound(configuration), logPath);
        }

        if (configuration.Mode == LauncherVpnModes.XrayLink)
        {
            var value = configuration.XrayLink.Trim();
            if (value.StartsWith("{", StringComparison.Ordinal))
            {
                return value;
            }

            return BuildConfigWithOutbound(BuildOutboundFromShareLink(value), logPath);
        }

        throw new InvalidOperationException("VPN отключен или выбран неизвестный режим.");
    }

    private static ProcessStartInfo CreateStartInfo(
        string xrayExecutable,
        string? workingDirectory,
        string configPath)
    {
        if (OperatingSystem.IsWindows() && !IsWindowsAdministrator())
        {
            return new ProcessStartInfo(xrayExecutable)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = workingDirectory ?? string.Empty,
                Arguments = $"run -c {QuoteArgument(configPath)}"
            };
        }

        var startInfo = new ProcessStartInfo(xrayExecutable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = workingDirectory ?? string.Empty
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add(configPath);
        return startInfo;
    }

    private static async Task ValidateConfigAsync(
        string xrayExecutable,
        string? workingDirectory,
        string configPath,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(xrayExecutable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory ?? string.Empty
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("-test");
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add(configPath);

        using var process = Process.Start(startInfo)
                            ?? throw new InvalidOperationException(
                                "Could not start Xray config validation.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        if (process.ExitCode == 0)
        {
            return;
        }

        var output = stdout + Environment.NewLine + stderr;
        if (IsTunPermissionValidationFailure(output))
        {
            LauncherLog.Info(
                "GameVpn",
                "Xray config validation needs elevated TUN permissions; continuing to UAC launch.");
            return;
        }

        throw new InvalidOperationException(
            "Xray rejected generated config before start."
            + Environment.NewLine
            + TailLines(output, 16));
    }

    private static bool IsTunPermissionValidationFailure(string output) =>
        OperatingSystem.IsWindows()
        && !IsWindowsAdministrator()
        && Contains(output, "Access is denied")
        && (Contains(output, "failed to create server")
            || Contains(output, "Failed to create private namespace")
            || Contains(output, "Failed to take device installation mutex")
            || Contains(output, "Code 0x00000005"));

    private static bool Contains(string value, string search) =>
        value.Contains(search, StringComparison.OrdinalIgnoreCase);

    private static string TailLines(string value, int count)
    {
        var lines = value
            .Split(
                ['\r', '\n'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .TakeLast(count)
            .ToArray();
        return lines.Length == 0
            ? "<no Xray output>"
            : string.Join(Environment.NewLine, lines);
    }

    private static bool IsWindowsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static string QuoteArgument(string value) =>
        "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static JsonObject BuildSocksOutbound(LauncherVpnConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration.Socks5Host))
        {
            throw new InvalidOperationException("Укажите SOCKS5 хост.");
        }

        if (configuration.Socks5Port is < 1 or > 65535)
        {
            throw new InvalidOperationException("Укажите корректный SOCKS5 порт.");
        }

        var server = new JsonObject
        {
            ["address"] = configuration.Socks5Host,
            ["port"] = configuration.Socks5Port
        };
        if (!string.IsNullOrWhiteSpace(configuration.Socks5Username))
        {
            server["users"] = new JsonArray
            {
                new JsonObject
                {
                    ["user"] = configuration.Socks5Username,
                    ["pass"] = configuration.Socks5Password
                }
            };
        }

        return new JsonObject
        {
            ["tag"] = VpnOutboundTag,
            ["protocol"] = "socks",
            ["settings"] = new JsonObject
            {
                ["servers"] = new JsonArray { server }
            }
        };
    }

    private static string BuildConfigWithOutbound(
        JsonObject outbound,
        string? logPath = null)
    {
        var routingRules = BuildRoutingRules(outbound);
        outbound["tag"] = VpnOutboundTag;
        var log = new JsonObject
        {
            ["loglevel"] = "warning"
        };
        if (!string.IsNullOrWhiteSpace(logPath))
        {
            log["access"] = logPath;
            log["error"] = logPath;
        }

        var config = new JsonObject
        {
            ["log"] = log,
            ["inbounds"] = new JsonArray
            {
                new JsonObject
                {
                    ["tag"] = TunInboundTag,
                    ["protocol"] = "tun",
                    ["settings"] = new JsonObject
                    {
                        ["name"] = "PandaWOW-Xray",
                        ["mtu"] = 1500,
                        ["gateway"] = new JsonArray { "10.253.0.1/30" },
                        ["autoSystemRoutingTable"] = new JsonArray { "0.0.0.0/0" },
                        ["autoOutboundsInterface"] = "auto"
                    }
                }
            },
            ["outbounds"] = new JsonArray
            {
                outbound,
                new JsonObject
                {
                    ["tag"] = DirectOutboundTag,
                    ["protocol"] = "freedom"
                }
            },
            ["routing"] = new JsonObject
            {
                ["domainStrategy"] = "AsIs",
                ["rules"] = routingRules
            }
        };

        return config.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static JsonArray BuildRoutingRules(JsonObject outbound)
    {
        var rules = new JsonArray();
        var bypassRule = BuildOutboundServerBypassRule(outbound);
        if (bypassRule is not null)
        {
            rules.Add(bypassRule);
        }

        rules.Add(new JsonObject
        {
            ["type"] = "field",
            ["network"] = "tcp,udp",
            ["outboundTag"] = VpnOutboundTag
        });

        return rules;
    }

    private static JsonObject? BuildOutboundServerBypassRule(JsonObject outbound)
    {
        var ips = new JsonArray();
        var domains = new JsonArray();
        foreach (var address in GetOutboundServerAddresses(outbound))
        {
            if (IPAddress.TryParse(address, out _))
            {
                ips.Add(address);
            }
            else
            {
                domains.Add($"full:{address}");
            }
        }

        if (ips.Count == 0 && domains.Count == 0)
        {
            return null;
        }

        var rule = new JsonObject
        {
            ["type"] = "field",
            ["network"] = "tcp,udp",
            ["outboundTag"] = DirectOutboundTag
        };
        if (ips.Count > 0)
        {
            rule["ip"] = ips;
        }

        if (domains.Count > 0)
        {
            rule["domain"] = domains;
        }

        return rule;
    }

    private static IEnumerable<string> GetOutboundServerAddresses(JsonObject outbound)
    {
        if (outbound["settings"] is not JsonObject settings)
        {
            yield break;
        }

        foreach (var address in GetAddresses(settings, "servers"))
        {
            yield return address;
        }

        foreach (var address in GetAddresses(settings, "vnext"))
        {
            yield return address;
        }
    }

    private static IEnumerable<string> GetAddresses(JsonObject settings, string propertyName)
    {
        if (settings[propertyName] is not JsonArray servers)
        {
            yield break;
        }

        foreach (var server in servers.OfType<JsonObject>())
        {
            if (server["address"]?.GetValue<string>() is { Length: > 0 } address)
            {
                yield return address;
            }
        }
    }

    private static JsonObject BuildOutboundFromShareLink(string shareLink)
    {
        if (!Uri.TryCreate(shareLink, UriKind.Absolute, out var uri))
        {
            throw new InvalidOperationException("Укажите корректную Xray-ссылку.");
        }

        return uri.Scheme.ToLowerInvariant() switch
        {
            "vless" => BuildVlessOutbound(uri),
            "vmess" => BuildVmessOutbound(shareLink),
            "trojan" => BuildTrojanOutbound(uri),
            "socks" or "socks5" => BuildSocksOutbound(uri),
            _ => throw new InvalidOperationException(
                $"Протокол {uri.Scheme} пока не поддерживается. Можно вставить полный JSON-конфиг Xray.")
        };
    }

    private static JsonObject BuildVlessOutbound(Uri uri)
    {
        var query = ParseQuery(uri.Query);
        var userId = Uri.UnescapeDataString(uri.UserInfo);
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new InvalidOperationException("VLESS-ссылка не содержит UUID.");
        }

        var user = new JsonObject
        {
            ["id"] = userId,
            ["encryption"] = Get(query, "encryption") ?? "none"
        };
        AddIfPresent(user, "flow", Get(query, "flow"));

        var outbound = BuildVnextOutbound("vless", uri, user);
        AddStreamSettings(outbound, query);
        return outbound;
    }

    private static JsonObject BuildTrojanOutbound(Uri uri)
    {
        var query = ParseQuery(uri.Query);
        var password = Uri.UnescapeDataString(uri.UserInfo);
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException("Trojan-ссылка не содержит пароль.");
        }

        var user = new JsonObject { ["password"] = password };
        var outbound = BuildServersOutbound("trojan", uri, user);
        AddStreamSettings(outbound, query);
        return outbound;
    }

    private static JsonObject BuildSocksOutbound(Uri uri)
    {
        var user = ParseUserInfo(uri.UserInfo);
        var server = new JsonObject
        {
            ["address"] = uri.Host,
            ["port"] = uri.Port > 0 ? uri.Port : 1080
        };
        if (user is not null)
        {
            server["users"] = new JsonArray
            {
                new JsonObject
                {
                    ["user"] = user.Value.User,
                    ["pass"] = user.Value.Password
                }
            };
        }

        return new JsonObject
        {
            ["protocol"] = "socks",
            ["settings"] = new JsonObject
            {
                ["servers"] = new JsonArray { server }
            }
        };
    }

    private static JsonObject BuildVmessOutbound(string shareLink)
    {
        var payload = shareLink["vmess://".Length..].Trim();
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(PadBase64(payload)));
        var vmess = JsonNode.Parse(json)?.AsObject()
                    ?? throw new InvalidOperationException("VMess-ссылка повреждена.");
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in vmess)
        {
            if (pair.Value is not null)
            {
                query[pair.Key] = pair.Value.ToString();
            }
        }

        var address = Required(query, "add", "VMess address");
        var port = int.Parse(Required(query, "port", "VMess port"));
        var user = new JsonObject
        {
            ["id"] = Required(query, "id", "VMess id"),
            ["alterId"] = int.TryParse(Get(query, "aid"), out var alterId) ? alterId : 0,
            ["security"] = Get(query, "scy") ?? Get(query, "security") ?? "auto"
        };
        var outbound = new JsonObject
        {
            ["protocol"] = "vmess",
            ["settings"] = new JsonObject
            {
                ["vnext"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["address"] = address,
                        ["port"] = port,
                        ["users"] = new JsonArray { user }
                    }
                }
            }
        };

        AddStreamSettings(outbound, query);
        return outbound;
    }

    private static JsonObject BuildVnextOutbound(
        string protocol,
        Uri uri,
        JsonObject user) =>
        new()
        {
            ["protocol"] = protocol,
            ["settings"] = new JsonObject
            {
                ["vnext"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["address"] = uri.Host,
                        ["port"] = uri.Port > 0 ? uri.Port : 443,
                        ["users"] = new JsonArray { user }
                    }
                }
            }
        };

    private static JsonObject BuildServersOutbound(
        string protocol,
        Uri uri,
        JsonObject user) =>
        new()
        {
            ["protocol"] = protocol,
            ["settings"] = new JsonObject
            {
                ["servers"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["address"] = uri.Host,
                        ["port"] = uri.Port > 0 ? uri.Port : 443,
                        ["users"] = new JsonArray { user }
                    }
                }
            }
        };

    private static void AddStreamSettings(
        JsonObject outbound,
        IReadOnlyDictionary<string, string> query)
    {
        var network = Get(query, "type") ?? Get(query, "net") ?? "tcp";
        var security = Get(query, "security") ?? Get(query, "tls") ?? "none";
        if (security.Equals("1", StringComparison.Ordinal))
        {
            security = "tls";
        }

        var stream = new JsonObject
        {
            ["network"] = network,
            ["security"] = security
        };
        if (network == "ws")
        {
            stream["wsSettings"] = new JsonObject
            {
                ["path"] = Get(query, "path") ?? "/"
            };
            if (Get(query, "host") is { Length: > 0 } host)
            {
                stream["wsSettings"]!["headers"] = new JsonObject
                {
                    ["Host"] = host
                };
            }
        }

        if (security == "tls")
        {
            stream["tlsSettings"] = new JsonObject
            {
                ["serverName"] = Get(query, "sni") ?? Get(query, "host") ?? string.Empty
            };
            AddIfPresent((JsonObject)stream["tlsSettings"]!, "fingerprint", Get(query, "fp"));
        }
        else if (security == "reality")
        {
            stream["realitySettings"] = new JsonObject
            {
                ["serverName"] = Get(query, "sni") ?? string.Empty,
                ["fingerprint"] = Get(query, "fp") ?? "chrome",
                ["publicKey"] = Get(query, "pbk") ?? string.Empty,
                ["shortId"] = Get(query, "sid") ?? string.Empty
            };
        }

        outbound["streamSettings"] = stream;
    }

    private async Task<string> ResolveXrayExecutableAsync(
        LauncherVpnConfiguration configuration,
        IProgress<LauncherProgress>? progress,
        CancellationToken cancellationToken)
    {
        var configuredPath = configuration.XrayExecutablePath;
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            await xrayInstallService.EnsureLatestAsync(progress, cancellationToken);
        }

        var executableName = OperatingSystem.IsWindows() ? "xray.exe" : "xray";
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            candidates.Add(configuredPath);
        }

        candidates.Add(XrayInstallService.XrayBinaryPath);
        candidates.Add(Path.Combine(AppContext.BaseDirectory, executableName));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "xray", executableName));

        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            candidates.Add(Path.Combine(directory, executableName));
        }

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(
            "Xray не найден. Положите xray.exe рядом с лаунчером, в папку xray или укажите путь в настройках.",
            executableName);
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = WebUtility.UrlDecode(parts[0]);
            var value = parts.Length == 2 ? WebUtility.UrlDecode(parts[1]) : string.Empty;
            if (!string.IsNullOrWhiteSpace(key))
            {
                result[key] = value;
            }
        }

        return result;
    }

    private static (string User, string Password)? ParseUserInfo(string userInfo)
    {
        if (string.IsNullOrWhiteSpace(userInfo))
        {
            return null;
        }

        var parts = userInfo.Split(':', 2);
        return (
            Uri.UnescapeDataString(parts[0]),
            parts.Length == 2 ? Uri.UnescapeDataString(parts[1]) : string.Empty);
    }

    private static string Required(
        IReadOnlyDictionary<string, string> query,
        string key,
        string name) =>
        Get(query, key) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"{name} is missing.");

    private static string? Get(IReadOnlyDictionary<string, string> query, string key) =>
        query.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : null;

    private static void AddIfPresent(JsonObject target, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            target[key] = value;
        }
    }

    private static string PadBase64(string value) =>
        value.Length % 4 == 0
            ? value
            : value.PadRight(value.Length + 4 - value.Length % 4, '=');

    private static void TryDelete(string path)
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
            LauncherLog.Warning("GameVpn", $"Could not delete {path}: {error.Message}");
        }
    }
}

public sealed class GameVpnSession : IDisposable
{
    private readonly Process _process;
    private readonly string _configPath;
    private readonly string _logPath;
    private bool _disposed;

    public GameVpnSession(Process process, string configPath, string logPath)
    {
        _process = process;
        _configPath = configPath;
        _logPath = logPath;
    }

    public async Task WaitForStartupAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(750, cancellationToken);
        if (_process.HasExited)
        {
            var logTail = ReadLogTail(_logPath);
            if (!string.IsNullOrWhiteSpace(logTail))
            {
                throw new InvalidOperationException(
                    $"Xray завершился сразу после запуска. Код: {_process.ExitCode}."
                    + Environment.NewLine
                    + logTail);
            }
        }
        if (_process.HasExited)
        {
            throw new InvalidOperationException(
                $"Xray завершился сразу после запуска. Код: {_process.ExitCode}.");
        }
    }

    private static string ReadLogTail(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return string.Empty;
            }

            var lines = File.ReadLines(path)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .TakeLast(12);
            return string.Join(Environment.NewLine, lines);
        }
        catch (Exception error)
        {
            LauncherLog.Warning("GameVpn", $"Could not read Xray log {path}: {error.Message}");
            return string.Empty;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(3000);
            }
        }
        catch (Exception error)
        {
            LauncherLog.Warning("GameVpn", $"Could not stop Xray: {error.Message}");
        }
        finally
        {
            _process.Dispose();
            TryDelete(_configPath);
            TryDelete(_logPath);
        }
    }

    private static void TryDelete(string path)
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
            LauncherLog.Warning("GameVpn", $"Could not delete {path}: {error.Message}");
        }
    }
}
