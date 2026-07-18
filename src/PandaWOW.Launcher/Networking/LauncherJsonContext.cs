using System.Text.Json.Serialization;

namespace PandaWOW.Launcher.Networking;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(LauncherDataDto))]
[JsonSerializable(typeof(List<LauncherNewsDto>))]
[JsonSerializable(typeof(DxvkReleaseDto))]
[JsonSerializable(typeof(XrayReleaseDto))]
[JsonSerializable(typeof(AddonsCatalogDto))]
internal sealed partial class LauncherJsonContext : JsonSerializerContext;
