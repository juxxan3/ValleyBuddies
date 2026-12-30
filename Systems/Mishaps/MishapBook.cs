using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Mishaps;

/// <summary>
/// What has already gone wrong in the house of a farmer, so that it does not happen again too soon and so that they remember it:
/// at night in bed, or when the same beetle comes back.
/// </summary>
public sealed class MishapBook
{
    private const string Key = "juxxan3.ValleyBuddies/mishaps";

    [JsonPropertyName("times")] public Dictionary<string, int> Times { get; set; } = new();
    [JsonPropertyName("days")] public Dictionary<string, int> Days { get; set; } = new();

    /// <summary>The day of the last one, which one it was and how it ended.</summary>
    [JsonPropertyName("day")] public int Day { get; set; } = -1;
    [JsonPropertyName("last")] public string Last { get; set; } = string.Empty;
    [JsonPropertyName("how")] public string How { get; set; } = string.Empty;

    /// <summary>With whom it was, and whether it has been talked about afterwards.</summary>
    [JsonPropertyName("with")] public string With { get; set; } = string.Empty;
    [JsonPropertyName("told")] public bool IsTold { get; set; }

    /// <summary>The little animals that were given a name and may come back.</summary>
    [JsonPropertyName("guests")] public List<string> Guests { get; set; } = new();

    internal static int Today => Game1.Date.TotalDays;

    internal int TimesOf(string id) => Times.GetValueOrDefault(id);

    /// <summary>How many days ago it happened; many, if it never did.</summary>
    internal int DaysSince(string id) => Days.TryGetValue(id, out int day) ? Math.Max(0, Today - day) : 999;

    internal static MishapBook Read(Farmer who)
    {
        if (!who.modData.TryGetValue(Key, out string? text) || string.IsNullOrWhiteSpace(text))
            return new MishapBook();
        try
        {
            MishapBook book = JsonSerializer.Deserialize<MishapBook>(text) ?? new MishapBook();
            book.Times ??= new();
            book.Days ??= new();
            book.Guests ??= new();
            book.Last ??= string.Empty;
            book.How ??= string.Empty;
            book.With ??= string.Empty;
            return book;
        }
        catch (JsonException ex)
        {
            Quiet.Note(ex);
            return new MishapBook();
        }
    }

    internal void Write(Farmer who) => who.modData[Key] = JsonSerializer.Serialize(this);

    internal void Lived(string id, string how, string with)
    {
        (With, IsTold) = (with, false);
        Times[id] = TimesOf(id) + 1;
        Days[id] = Day = Today;
        (Last, How) = (id, how);
    }
}
