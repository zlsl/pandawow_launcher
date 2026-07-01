using System.Text.Json.Serialization;

namespace PandaWOW.Launcher.Configuration;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(LauncherConfiguration))]
[JsonSerializable(typeof(LauncherAccountConfiguration))]
internal sealed partial class LauncherConfigurationJsonContext : JsonSerializerContext;
