using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>A day that was worth keeping: which one, what happened and with what or with whom.</summary>
public sealed class GoodDay
{
    [JsonPropertyName("d")] public int Date { get; set; }
    [JsonPropertyName("k")] public string Kind { get; set; } = string.Empty;
    [JsonPropertyName("w")] public string What { get; set; } = string.Empty;
}

/// <summary>Everything that is remembered of the cloud: one line written on the player whose friend she is.</summary>
public sealed class HatHome
{
    private const string Key = "juxxan3.ValleyBuddies/hatcloud";
    internal const int MostDays = 240;

    /// <summary>She has her suitcase on the roof.</summary>
    [JsonPropertyName("lives")] public bool Lives { get; set; }

    /// <summary>The day she asked at the door, or -1.</summary>
    [JsonPropertyName("asked")] public int AskedOn { get; set; } = -1;

    /// <summary>On how many mornings she has waited at the door without anybody stopping for her.</summary>
    [JsonPropertyName("tries")] public int Tries { get; set; }
    [JsonPropertyName("since")] public int Since { get; set; } = -1;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    /// <summary>A hat of the game that somebody gave her.</summary>
    [JsonPropertyName("hat")] public string Hat { get; set; } = string.Empty;

    [JsonPropertyName("alone")] public int AloneOn { get; set; } = -1;
    [JsonPropertyName("hard")] public int HardOn { get; set; } = -1;
    [JsonPropertyName("late")] public int LateOn { get; set; } = -1;
    [JsonPropertyName("gift")] public int GiftOn { get; set; } = -1;
    [JsonPropertyName("grandpa")] public bool Grandpa { get; set; }

    /// <summary>The days on which somebody told her that they were not well.</summary>
    [JsonPropertyName("sad")] public List<int> SadDays { get; set; } = new();

    /// <summary>What she has said lately, so that she does not say it again.</summary>
    [JsonPropertyName("said")] public Dictionary<string, List<int>> Said { get; set; } = new();

    /// <summary>The last day on which she did each of her things, so that tomorrow there are others.</summary>
    [JsonPropertyName("did")] public Dictionary<string, int> Did { get; set; } = new();
    [JsonPropertyName("jar")] public List<GoodDay> Jar { get; set; } = new();

    /// <summary>The days of the real calendar that the two of them have already celebrated here, and the ones that had to be left for another year.</summary>
    [JsonPropertyName("feasts")] public List<string> Feasts { get; set; } = new();

    internal static int Today => Game1.Date.TotalDays;

    internal string ShownName => string.IsNullOrWhiteSpace(Name) ? I18n.Get("hatcloud.name.default") : Name;

    internal static HatHome Read(Farmer who)
    {
        if (!who.modData.TryGetValue(Key, out string? text) || string.IsNullOrWhiteSpace(text))
            return new HatHome();
        try
        {
            HatHome home = JsonSerializer.Deserialize<HatHome>(text) ?? new HatHome();
            home.SadDays ??= new();
            home.Said ??= new();
            home.Did ??= new();
            home.Jar ??= new();
            home.Feasts ??= new();
            home.Name ??= string.Empty;
            home.Hat ??= string.Empty;
            home.Jar.RemoveAll(static day => day == null || string.IsNullOrEmpty(day.Kind));
            return home;
        }
        catch (JsonException ex)
        {
            Quiet.Note(ex);
            return new HatHome();
        }
    }

    internal void Write(Farmer who)
    {
        SadDays = SadDays.Where(static day => Today - day < 14).Distinct().ToList();
        Did = Did.Where(static pair => Today - pair.Value is >= 0 and < 28).ToDictionary(static pair => pair.Key, static pair => pair.Value);
        if (Jar.Count > MostDays)
            Jar.RemoveRange(0, Jar.Count - MostDays);
        who.modData[Key] = JsonSerializer.Serialize(this);
    }
}
