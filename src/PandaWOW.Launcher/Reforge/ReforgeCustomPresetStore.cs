using System.Text.Json;
using System.Text.Json.Serialization;
using PandaWOW.Launcher.Diagnostics;

namespace PandaWOW.Launcher.Reforge;

public sealed class ReforgeCustomPresetStore(string filePath)
{
  private readonly string _filePath = filePath;
  private ReforgeCustomPresetFile _data = new();

  public void Load()
  {
    try
    {
      if (!File.Exists(_filePath))
      {
        _data = new ReforgeCustomPresetFile();
        return;
      }

      var json = File.ReadAllText(_filePath);
      _data = JsonSerializer.Deserialize(json, ReforgeCustomPresetJsonContext.Default.ReforgeCustomPresetFile)
        ?? new ReforgeCustomPresetFile();
    }
    catch (Exception error)
    {
      LauncherLog.Warning("Reforge", $"Could not load custom presets: {error.Message}");
      _data = new ReforgeCustomPresetFile();
    }
  }

  public void Save()
  {
    try
    {
      var directory = Path.GetDirectoryName(_filePath);
      if (!string.IsNullOrWhiteSpace(directory))
      {
        Directory.CreateDirectory(directory);
      }

      var json = JsonSerializer.Serialize(
        _data,
        ReforgeCustomPresetJsonContext.Default.ReforgeCustomPresetFile);
      var temporaryPath = _filePath + ".tmp";
      File.WriteAllText(temporaryPath, json);
      File.Move(temporaryPath, _filePath, true);
    }
    catch (Exception error)
    {
      LauncherLog.Error("Reforge", "Could not save custom presets.", error);
      throw;
    }
  }

  public IReadOnlyList<string> GetNames(string? classToken)
  {
    if (string.IsNullOrWhiteSpace(classToken)
        || !_data.Classes.TryGetValue(classToken, out var presets))
    {
      return [];
    }

    return presets.Keys.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
  }

  public bool Exists(string? classToken, string presetName) =>
    !string.IsNullOrWhiteSpace(classToken)
    && _data.Classes.TryGetValue(classToken, out var presets)
    && presets.ContainsKey(presetName);

  public List<ReforgePriorityEntry>? TryGet(string? classToken, string presetName)
  {
    if (!Exists(classToken, presetName)
        || classToken is null
        || !_data.Classes.TryGetValue(classToken, out var presets)
        || !presets.TryGetValue(presetName, out var entries))
    {
      return null;
    }

    return entries.Select(entry => entry.ToEntry()).ToList();
  }

  public void Set(string? classToken, string presetName, IReadOnlyList<ReforgePriorityEntry> priority)
  {
    if (string.IsNullOrWhiteSpace(classToken)
        || string.IsNullOrWhiteSpace(presetName))
    {
      return;
    }

    if (!_data.Classes.TryGetValue(classToken, out var presets))
    {
      presets = new Dictionary<string, List<ReforgePriorityEntryDto>>(StringComparer.OrdinalIgnoreCase);
      _data.Classes[classToken] = presets;
    }

    presets[presetName.Trim()] = priority.Select(ReforgePriorityEntryDto.From).ToList();
    Save();
  }

  public void Delete(string? classToken, string presetName)
  {
    if (string.IsNullOrWhiteSpace(classToken)
        || !_data.Classes.TryGetValue(classToken, out var presets)
        || !presets.Remove(presetName))
    {
      return;
    }

    if (presets.Count == 0)
    {
      _data.Classes.Remove(classToken);
    }

    Save();
  }

  public void Rename(string? classToken, string oldName, string newName)
  {
    if (string.IsNullOrWhiteSpace(classToken)
        || string.IsNullOrWhiteSpace(oldName)
        || string.IsNullOrWhiteSpace(newName)
        || oldName.Equals(newName, StringComparison.OrdinalIgnoreCase)
        || !_data.Classes.TryGetValue(classToken, out var presets)
        || !presets.TryGetValue(oldName, out var priority))
    {
      return;
    }

    presets.Remove(oldName);
    presets[newName.Trim()] = priority;
    Save();
  }
}

public sealed class ReforgeCustomPresetFile
{
  public Dictionary<string, Dictionary<string, List<ReforgePriorityEntryDto>>> Classes { get; set; } =
    new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ReforgePriorityEntryDto
{
  public int Stat { get; set; }
  public bool Capped { get; set; }
  public int? Preset { get; set; }
  public int? Value { get; set; }

  public static ReforgePriorityEntryDto From(ReforgePriorityEntry entry) => new()
  {
    Stat = entry.Stat,
    Capped = entry.Capped,
    Preset = entry.Preset,
    Value = entry.Value
  };

  public ReforgePriorityEntry ToEntry() => new()
  {
    Stat = Stat,
    Capped = Capped,
    Preset = Preset,
    Value = Value
  };
}

[JsonSerializable(typeof(ReforgeCustomPresetFile))]
internal sealed partial class ReforgeCustomPresetJsonContext : JsonSerializerContext;
