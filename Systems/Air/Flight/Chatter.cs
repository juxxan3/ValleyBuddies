using System;
using System.Collections.Generic;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// What whoever goes along says in the air. One thing at a time, nothing twice until everything has been said, and with
/// silences: nobody wants to fly with somebody who does not stop talking.
/// </summary>
internal sealed class Chatter
{
    /// <summary>The kinds of lines, and how many there are of each.</summary>
    internal static readonly IReadOnlyDictionary<string, int> Kinds = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["lift"] = 4, ["sea"] = 4, ["over"] = 5, ["home"] = 3, ["veiled"] = 3, ["fast"] = 3, ["roll"] = 4, ["bump"] = 4, ["low"] = 3, ["leaves"] = 2, ["night"] = 3, ["rain"] = 3, ["snow"] = 2,
        ["high"] = 3, ["near"] = 3, ["touch"] = 4, ["moor"] = 3, ["mine"] = 3, ["yours"] = 3, ["late"] = 2, ["idle"] = 8, ["see"] = 4,
        ["pass"] = 4, ["trend"] = 1, ["birds"] = 3, ["stunt"] = 3, ["tour"] = 3, ["pose"] = 3, ["photo"] = 4, ["full"] = 1, ["back"] = 2,
        ["race"] = 3, ["rings"] = 3, ["ring_miss"] = 3, ["race_won"] = 3, ["race_lost"] = 3
    };

    /// <summary>How many things there are that whoever went along says once they are on the ground again.</summary>
    internal const int Downs = 4;

    private const double Gap = 6500;

    /// <summary>The voice of the cloud with the hat: high and small.</summary>
    internal static readonly CloudVoice.Voice CloudsVoice = new("HatCloud", NPC.child, Gender.Undefined);

    /// <summary>How many lines there are of what only some places or some neighbors have.</summary>
    private static readonly Dictionary<string, int> Counted = new(StringComparer.Ordinal);

    private readonly Farmer _me;
    private readonly NPC? _mate;
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _last = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _said = new(StringComparer.Ordinal);
    private readonly Random _dice = new();
    private double _now, _quietUntil;

    public CloudNote? Note { get; private set; }

    /// <summary>The face they are making.</summary>
    public int Face { get; private set; } = CloudIcons.Neutral;

    public Chatter(Farmer me, NPC? mate) => (_me, _mate) = (me, mate);

    public bool IsTalking => Note is { IsLeaving: false };

    /// <summary>Nothing has been said for this long.</summary>
    public double Silence => IsTalking ? 0 : _now - _quietUntil + Gap;

    public void Tick(double now)
    {
        _now = now;
        if (Note?.IsGone(now) != true)
            return;
        Note = null;
        Face = CloudIcons.Neutral;
    }

    /// <summary>Somebody else is talking: they listen.</summary>
    public void Listen(double milliseconds) => _quietUntil = Math.Max(_quietUntil, _now + milliseconds);

    /// <summary>They say something of this kind, if it is a good moment for it.</summary>
    /// <param name="every">Milliseconds before they speak about the same thing again.</param>
    /// <param name="now">It cannot wait: whatever they were saying is left for later.</param>
    /// <param name="own">The end of the key of some lines that are better than those of this kind, for whoever or wherever has them.</param>
    public bool Say(string kind, double every, bool now = false, string? place = null, string? who = null, CloudMood mood = CloudMood.Day, int face = CloudIcons.Happy, string? own = null)
    {
        if (!now && (IsTalking || _now < _quietUntil) || _said.TryGetValue(kind, out double before) && _now - before < every)
            return false;
        string voice = _mate == null ? "air.cloud." : "air.mate.", root = voice + kind;
        bool isOwn = own != null && (now || _dice.NextDouble() < 0.65) && HasNew(voice + own);
        if (isOwn)
            root = voice + own;
        if (Pick(root, !isOwn && Kinds.TryGetValue(kind, out int many) ? many : Many(root)) is not { } key)
            return false;
        string words = I18n.Get(key, new { playerName = _me.Name, npcName = _mate?.displayName ?? string.Empty, place = place ?? string.Empty, who = who ?? string.Empty });
        double lasts = CloudNote.TimeFor(words);
        int widest = Math.Clamp(Game1.uiViewport.Width / 3, 240, 460);
        Note = _mate != null ? new CloudNote(_mate, words, mood, widest, lasts) : new CloudNote(null, words, mood, widest, lasts) { Voice = CloudsVoice };
        Face = face;
        (_said[kind], _quietUntil) = (_now, _now + lasts + Gap);
        return true;
    }

    /// <summary>One line that has not been said in this flight; when all of them have been, they begin again with any but the last.</summary>
    private string? Pick(string root, int many)
    {
        if (many < 1)
            return null;
        int from = _dice.Next(many);
        string key = string.Empty;
        for (int turn = 0; turn < 2; turn++)
        {
            for (int k = 0; k < many; k++)
            {
                key = $"{root}.{(from + k) % many + 1}";
                if (_used.Contains(key))
                    continue;
                _used.Add(key);
                return _last[root] = key;
            }
            for (int k = 1; k <= many; k++)
            {
                if (many == 1 || $"{root}.{k}" != _last.GetValueOrDefault(root))
                    _used.Remove($"{root}.{k}");
            }
        }
        return key;
    }

    /// <summary>Whether some of these has not been said yet in this flight.</summary>
    private bool HasNew(string root)
    {
        for (int k = Many(root); k > 0; k--)
        {
            if (!_used.Contains($"{root}.{k}"))
                return true;
        }
        return false;
    }

    private static int Many(string root)
    {
        if (Counted.TryGetValue(root, out int many))
            return many;
        while (many < 12 && I18n.Has($"{root}.{many + 1}"))
            many++;
        return Counted[root] = many;
    }
}
