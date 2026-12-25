using System.Collections.Generic;

namespace ValleyBuddies.Systems.Saloon;

/// <summary>
/// Supported social atmosphere venues for <see cref="SaloonAtmosphereService"/>.
/// </summary>
public enum SaloonVenueType
{
    None,
    StardropSaloon,
    SocialTavernHub,
    CustomOutdoorPlaza
}

/// <summary>
/// Modular JSON metadata models for Stardrop Saloon and generic third-party social venues.
/// All visible text lives in `01_Codigo_v4.0\i18n\*.json` (11 SMAPI languages) referenced via `TextKey`.
/// </summary>
public sealed class SaloonSoloPackFile
{
    public List<SaloonSoloEntry> Entries { get; set; } = new();
}

public sealed class SaloonArchetypePackFile
{
    public Dictionary<string, List<SaloonSoloEntry>> Archetypes { get; set; } = new();
}

public sealed class SaloonVenuePackFile
{
    public string Venue { get; set; } = string.Empty;
    public Dictionary<string, List<SaloonSoloEntry>> Archetypes { get; set; } = new();
}

public sealed class SaloonSoloEntry
{
    public string Id { get; set; } = string.Empty;
    public string Npc { get; set; } = string.Empty;
    public string TextKey { get; set; } = string.Empty;
    public string? TimeBand { get; set; }
    public string[]? Days { get; set; }
    public string[]? Weather { get; set; }
    public string[]? Seasons { get; set; }
    public int? MinHearts { get; set; }
    public int Weight { get; set; } = 10;
    public int? Emote { get; set; }
    public string? Sound { get; set; }
    public bool AllowOnDuty { get; set; } = true;
}

public sealed class SaloonTurnEntry
{
    public string Speaker { get; set; } = "A";
    public string TextKey { get; set; } = string.Empty;
    public int? Emote { get; set; }
    public string? Sound { get; set; }
    public int DelayTicks { get; set; } = 180;
}

public sealed class SaloonDuoPackFile
{
    public List<SaloonDuoConversation> Duos { get; set; } = new();
}

public sealed class SaloonDuoConversation
{
    public string Id { get; set; } = string.Empty;
    public string NpcA { get; set; } = string.Empty;
    public string NpcB { get; set; } = string.Empty;
    public string? TimeBand { get; set; }
    public string[]? Days { get; set; }
    public string[]? Weather { get; set; }
    public string[]? Seasons { get; set; }
    public int? MinHearts { get; set; }
    public int Weight { get; set; } = 10;
    public bool AllowOnDuty { get; set; } = true;
    public List<SaloonTurnEntry> Turns { get; set; } = new();
}

public sealed class SaloonTrioPackFile
{
    public List<SaloonTrioConversation> Trios { get; set; } = new();
}

public sealed class SaloonTrioConversation
{
    public string Id { get; set; } = string.Empty;
    public string NpcA { get; set; } = string.Empty;
    public string NpcB { get; set; } = string.Empty;
    public string NpcC { get; set; } = string.Empty;
    public string? TimeBand { get; set; }
    public string[]? Days { get; set; }
    public string[]? Weather { get; set; }
    public string[]? Seasons { get; set; }
    public int? MinHearts { get; set; }
    public int Weight { get; set; } = 10;
    public bool AllowOnDuty { get; set; } = true;
    public List<SaloonTurnEntry> Turns { get; set; } = new();
}
