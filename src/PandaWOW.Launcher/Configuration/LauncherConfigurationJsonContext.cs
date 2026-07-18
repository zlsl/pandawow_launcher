using System.Text.Json.Serialization;

namespace PandaWOW.Launcher.Configuration;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(LauncherConfiguration))]
[JsonSerializable(typeof(LauncherAccountConfiguration))]
[JsonSerializable(typeof(LauncherVpnConfiguration))]
internal sealed partial class LauncherConfigurationJsonContext : JsonSerializerContext;
