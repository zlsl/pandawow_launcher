using System.Text.Json.Serialization;

namespace PandaWOW.Launcher.Networking;

public sealed class RaidLogsResponse<T>
{
    public T? Data { get; init; }
    public int Status { get; init; }
    public int Total { get; init; }
}

public sealed class RaidLogSummaryDto
{
    public int LogId { get; init; }
    public int RealmId { get; init; }
    public int DifficultyId { get; init; }
    public string GuildName { get; init; } = string.Empty;
    public int FightDuration { get; init; }
    public long LogDate { get; init; }
    public RaidEncounterDto Encounter { get; init; } = new();
}

public sealed class RaidEncounterDto
{
    public int Id { get; init; }
    public int MapId { get; init; }
    public string IconName { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string NameRu { get; init; } = string.Empty;
}

public sealed class RaidRankingEntryDto
{
    public int LogId { get; init; }
    public int RealmId { get; init; }
    public int DifficultyId { get; init; }
    public int PlayerGuid { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public int PlayerClass { get; init; }
    public int SpecId { get; init; }
    public int Race { get; init; }
    public int Role { get; init; }
    public int Gender { get; init; }
    public long Dps { get; init; }
    public long Hps { get; init; }
    public int ItemLevel { get; init; }
    public string Talents { get; init; } = string.Empty;
    public int FightDuration { get; init; }
    public List<RaidItemDto> Trinkets { get; init; } = [];
}

public sealed class RaidItemDto
{
    public int Id { get; init; }
    public string Icon { get; init; } = string.Empty;
    public int Got { get; init; }
    public int Total { get; init; }
}

public sealed class RaidFightResponseDto
{
    public RaidFightDto Fight { get; init; } = new();
    public List<RaidFightPlayerDto> Players { get; init; } = [];
}

public sealed class RaidFightDto
{
    public int LogId { get; init; }
    public int RealmId { get; init; }
    public int MapId { get; init; }
    public int DifficultyId { get; init; }
    public int EncounterId { get; init; }
    public int Deaths { get; init; }
    public int Resurrects { get; init; }
    public int Wipes { get; init; }
    public int GuildId { get; init; }
    public string GuildName { get; init; } = string.Empty;
    public int Leader { get; init; }
    public List<RaidItemDto> Loot { get; init; } = [];
    public int FightDuration { get; init; }
    public long LogDate { get; init; }
}

public sealed class RaidFightPlayerDto
{
    public int PlayerGuid { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public int PlayerClass { get; init; }
    public int SpecId { get; init; }
    public int Gender { get; init; }
    public int Race { get; init; }
    public int Role { get; init; }
    public long DamageDone { get; init; }
    public long DamageTaken { get; init; }
    public long AbsorbDone { get; init; }
    public long HealingDone { get; init; }
    public long Dps { get; init; }
    public long Hps { get; init; }
    public int ItemLevel { get; init; }
    public int RankDPS { get; init; }
    public int RankHPS { get; init; }
    public string Talents { get; init; } = string.Empty;
    public List<RaidItemDto> Trinkets { get; init; } = [];
}

public sealed class RaidPlayerSearchDto
{
    public int PlayerClass { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public int PlayerGuid { get; init; }
    public int RealmId { get; init; }
}

public sealed class RaidPlayerDto
{
    public int LogId { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public int PlayerClass { get; init; }
    public int Faction { get; init; }
    public int Gender { get; init; }
    public int Race { get; init; }
}

public sealed class RaidPlayerStatDto
{
    public int LogId { get; init; }
    public int SpecId { get; init; }
    public int EncounterId { get; init; }
    public long Highest { get; init; }
    public int Rank { get; init; }
    public int Kills { get; init; }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(RaidLogsResponse<List<RaidLogSummaryDto>>))]
[JsonSerializable(typeof(RaidLogsResponse<List<RaidRankingEntryDto>>))]
[JsonSerializable(typeof(RaidLogsResponse<RaidFightResponseDto>))]
[JsonSerializable(typeof(RaidLogsResponse<List<RaidPlayerSearchDto>>))]
[JsonSerializable(typeof(RaidLogsResponse<RaidPlayerDto>))]
[JsonSerializable(typeof(RaidLogsResponse<List<RaidPlayerStatDto>>))]
internal sealed partial class RaidLogsJsonContext : JsonSerializerContext;
