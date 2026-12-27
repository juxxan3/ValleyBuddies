using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Keepsakes;

/// <summary>
/// Jealousy that grows slowly. The sudden episodes (a gift seen, a date with somebody else) belong to
/// <see cref="SpouseJealousyService"/>; this is the other half: what a partner notices over the days.
///
/// Every night each partner weighs the attention they got against the attention the most favoured other person got:
/// time walked together, gifts, a word. Being left behind fills a meter; the same rival several days in a row fills it
/// faster, because a pattern is harder to ignore. Time and gifts for the partner empty it, more quickly than it filled.
/// What the partner says follows the meter: first a hint that names nobody, then a remark that names who and why
/// (the time, the gifts, a photo), and at last they say it plainly, once, face to face. When it has passed, they say
/// that too.
///
/// It reads the game's own friendship data and the minutes the satchel already counts; it writes only the mod data and
/// the friendship of the player it belongs to, so it is the same alone and online. It obeys the mod's jealousy switch.
/// </summary>
public static class SlowJealousy
{
    private const string DataKey = "juxxan.valleybuddies/SlowJealousy";
    private const int Hinting = 20, Pointed = 45, Plain = 70, Full = 100;
    private const float HearReach = 6f;

    /// <summary>What one partner carries: how much, about whom, why, for how many days in a row, and what was last said.</summary>
    private sealed class Feeling
    {
        public int Points, Streak, LastSaidDay = -1, Peak;
        public string Rival = string.Empty, Reason = "time";
        public bool SaidPlainly, Easing;
    }

    private static readonly ValleyAgencyApi Api = new();
    private static IMonitor? _monitor;

    public static void Register(IModHelper helper, IMonitor monitor)
    {
        _monitor = monitor;
        helper.Events.GameLoop.DayEnding += (_, _) => WeighTheDay();
        helper.Events.GameLoop.TimeChanged += OnTimeChanged;
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => LastLine.Clear();
        helper.ConsoleCommands.Add("vb_slow_jealousy", "Slow jealousy (testing). Usage: vb_slow_jealousy | vb_slow_jealousy <partner> <points> [rival] [time|gift|photo]", OnCommand);
    }

    private static bool Enabled => ModEntry.Config is { EnableMod: true, EnableJealousySystem: true };

    private static float Intensity
    {
        get
        {
            string mode = ModEntry.Config?.JealousyIntensity ?? "Balanced";
            if (mode.Contains("Low", StringComparison.OrdinalIgnoreCase) || mode.Contains("Soft", StringComparison.OrdinalIgnoreCase) || mode.Contains("Gentle", StringComparison.OrdinalIgnoreCase) || mode.Contains("Mild", StringComparison.OrdinalIgnoreCase))
                return .6f;
            if (mode.Contains("High", StringComparison.OrdinalIgnoreCase) || mode.Contains("Intense", StringComparison.OrdinalIgnoreCase) || mode.Contains("Dramatic", StringComparison.OrdinalIgnoreCase) || mode.Contains("Strong", StringComparison.OrdinalIgnoreCase))
                return 1.5f;
            return 1f;
        }
    }

    // ------------------------------------------------------------------ data

    private static Dictionary<string, Feeling> Read(Farmer me)
    {
        var all = new Dictionary<string, Feeling>(StringComparer.OrdinalIgnoreCase);
        if (!me.modData.TryGetValue(DataKey, out string? raw) || string.IsNullOrWhiteSpace(raw))
            return all;
        foreach (string entry in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] p = entry.Split(':');
            if (p.Length < 8)
                continue;
            var f = new Feeling { Rival = p[2], Reason = p[3], SaidPlainly = p[7] == "1", Easing = p.Length > 8 && p[8] == "1" };
            int.TryParse(p[1], out f.Points);
            int.TryParse(p[4], out f.Streak);
            int.TryParse(p[5], out f.LastSaidDay);
            int.TryParse(p[6], out f.Peak);
            all[p[0]] = f;
        }

        return all;
    }

    private static void Write(Farmer me, Dictionary<string, Feeling> all)
    {
        me.modData[DataKey] = string.Join(";", all.Where(pair => pair.Value.Points > 0 || pair.Value.Peak > 0)
            .Select(pair => $"{pair.Key}:{pair.Value.Points}:{pair.Value.Rival}:{pair.Value.Reason}:{pair.Value.Streak}:{pair.Value.LastSaidDay}:{pair.Value.Peak}:{(pair.Value.SaidPlainly ? 1 : 0)}:{(pair.Value.Easing ? 1 : 0)}"));
    }

    private static bool SafeName(string name) => !name.Contains(':') && !name.Contains(';');

    private static bool IsPartner(Friendship bond) => (bond.IsDating() || bond.IsEngaged() || bond.IsMarried()) && !bond.IsRoommate();

    // ------------------------------------------------------------------ every night

    /// <summary>The attention one person got today: time walked together, gifts and a word.</summary>
    private static int Attention(Farmer me, string name, IReadOnlyDictionary<string, int> minutes, out string reason)
    {
        int time = Math.Min(8, minutes.GetValueOrDefault(name) / 30);
        int gifts = me.friendshipData.TryGetValue(name, out Friendship? bond) ? bond.GiftsToday * 4 : 0;
        int word = bond != null && bond.TalkedToToday ? 1 : 0;
        reason = gifts > time ? "gift" : "time";
        return time + gifts + word;
    }

    private static void WeighTheDay()
    {
        if (!Context.IsWorldReady || !Enabled || Game1.player == null)
            return;
        Farmer me = Game1.player;
        IReadOnlyDictionary<string, int> minutes = KeepsakesModule.MinutesToday;
        Dictionary<string, Feeling> all = Read(me);
        var partners = me.friendshipData.Pairs.Where(pair => IsPartner(pair.Value) && SafeName(pair.Key)).Select(pair => pair.Key).ToList();
        bool sharedHome = ModEntry.Config?.PolyamoryNoCoSpouseJealousy ?? true;

        foreach (string partner in partners)
        {
            if (!all.TryGetValue(partner, out Feeling? feeling))
                all[partner] = feeling = new Feeling();
            int mine = Attention(me, partner, minutes, out _);

            // The person who got the most of the player today, among those a partner could fear
            string rival = string.Empty, why = "time";
            int theirs = 0;
            foreach (string name in me.friendshipData.Keys)
            {
                if (string.Equals(name, partner, StringComparison.OrdinalIgnoreCase) || !SafeName(name) || sharedHome && partners.Contains(name))
                    continue;
                NPC? other = Game1.getCharacterFromName(name, mustBeVillager: false);
                if (other == null || !other.datable.Value)
                    continue;
                int got = Attention(me, name, minutes, out string reason);
                if (got > theirs)
                {
                    theirs = got;
                    rival = name;
                    why = reason;
                }
            }

            int before = feeling.Points;
            if (theirs >= 3 && theirs > mine)
            {
                feeling.Streak = string.Equals(feeling.Rival, rival, StringComparison.OrdinalIgnoreCase) ? Math.Min(3, feeling.Streak + 1) : 0;
                feeling.Rival = rival;
                feeling.Reason = why;
                // Slowly: a whole afternoon with somebody else is about eight points; a week of it is what it takes to hear it said.
                feeling.Points += Math.Max(1, (int)Math.Round(((theirs - mine) * .9f + feeling.Streak * 2) * Intensity));
            }
            else if (mine >= 3)
            {
                // A day that was theirs heals faster than a day apart hurt
                feeling.Points -= mine * 2 + 4;
                feeling.Streak = 0;
            }
            else
            {
                feeling.Points -= 2;
                feeling.Streak = Math.Max(0, feeling.Streak - 1);
            }

            feeling.Points = Math.Clamp(feeling.Points, 0, Full);
            feeling.Peak = Math.Max(feeling.Peak, feeling.Points);
            // A partner who sees the player trying holds their tongue: no remark on a day that made things better.
            feeling.Easing = feeling.Points < before;
            if (feeling.Points < Pointed)
                feeling.SaidPlainly = false;
            if (feeling.Points != before)
                _monitor?.Log($"[SlowJealousy] {partner}: {before} -> {feeling.Points} (partner {mine}, {(rival.Length > 0 ? rival : "nobody")} {theirs}, {why}, streak {feeling.Streak})", LogLevel.Trace);
        }

        foreach (string gone in all.Keys.Where(name => !partners.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList())
            all.Remove(gone);
        Write(me, all);
    }

    // ------------------------------------------------------------------ what happens in front of them

    /// <summary>Something that hurts at once, like being shown a photo with somebody else.</summary>
    public static void Sting(Farmer me, string partner, string rival, string reason, int points)
    {
        if (!Enabled || !SafeName(partner) || !SafeName(rival))
            return;
        Dictionary<string, Feeling> all = Read(me);
        if (!all.TryGetValue(partner, out Feeling? feeling))
            all[partner] = feeling = new Feeling();
        feeling.Points = Math.Clamp(feeling.Points + (int)Math.Round(points * Intensity), 0, Full);
        feeling.Peak = Math.Max(feeling.Peak, feeling.Points);
        feeling.Rival = rival;
        feeling.Reason = reason;
        feeling.Easing = false;
        Write(me, all);
    }

    /// <summary>Something that reassures at once, like a photo of the two of them.</summary>
    public static void Soothe(Farmer me, string partner, int points)
    {
        Dictionary<string, Feeling> all = Read(me);
        if (!all.TryGetValue(partner, out Feeling? feeling))
            return;
        feeling.Points = Math.Max(0, feeling.Points - points);
        if (feeling.Points < Pointed)
            feeling.SaidPlainly = false;
        Write(me, all);
    }

    /// <summary>How a partner feels right now, for other parts of the mod: 0 calm, 1 hinting, 2 pointed, 3 plain.</summary>
    public static int StageOf(Farmer me, string partner)
    {
        return Read(me).TryGetValue(partner, out Feeling? feeling) ? Stage(feeling.Points) : 0;
    }

    private static readonly Dictionary<string, int> LineCounts = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> LastLine = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How many numbered lines a key has (key.1, key.2...). The languages have the same keys, so it is counted once.</summary>
    private static int CountLines(string key)
    {
        if (!LineCounts.TryGetValue(key, out int count))
        {
            while (count < 400 && I18n.Has($"{key}.{count + 1}"))
                count++;
            LineCounts[key] = count;
        }

        return count;
    }

    /// <summary>
    /// One line for a moment ("hint", "pointed.time", "plain"...). A partner who has lines of their own
    /// (slow_jealousy.who.Name.moment.N) uses them most of the time; otherwise, and the rest of the time, the lines
    /// everybody shares. Adding lines to the language files is enough: nothing here counts them by hand.
    /// </summary>
    private static string Line(string moment, NPC who, object? tokens = null)
    {
        string own = $"slow_jealousy.who.{who.Name}.{moment}", shared = $"slow_jealousy.{moment}";
        int ownCount = CountLines(own), sharedCount = CountLines(shared);
        // A moment may also have one line without a number: it counts as one more of the shared ones
        int plainOne = I18n.Has(shared) ? 1 : 0;
        string key = string.Empty;
        // Nobody says the same thing two days running: try again a few times if the pick is the last one they used
        for (int attempt = 0; attempt < 6; attempt++)
        {
            if (ownCount > 0 && (sharedCount + plainOne == 0 || Game1.random.NextDouble() < .5))
            {
                key = $"{own}.{1 + Game1.random.Next(ownCount)}";
            }
            else
            {
                int pick = Game1.random.Next(sharedCount + plainOne);
                key = pick < sharedCount ? $"{shared}.{1 + pick}" : shared;
            }

            if (!LastLine.TryGetValue(who.Name, out string? last) || last != key)
                break;
        }

        LastLine[who.Name] = key;
        return tokens == null ? I18n.Get(key) : I18n.Get(key, tokens);
    }

    private static int Stage(int points) => points >= Plain ? 3 : points >= Pointed ? 2 : points >= Hinting ? 1 : 0;

    /// <summary>Once a day, when the partner is near and nothing else is going on, they say what the meter says.</summary>
    private static void OnTimeChanged(object? sender, TimeChangedEventArgs e)
    {
        if (!Context.IsWorldReady || !Enabled || !ValleyBuddies.Utilities.Moment.IsFree || Game1.eventUp || Game1.isFestival() || PhotoStudio.Busy)
            return;
        Farmer me = Game1.player;
        if (me?.currentLocation == null || !me.modData.ContainsKey(DataKey))
            return;
        Dictionary<string, Feeling> all = Read(me);
        int today = Game1.Date.TotalDays;
        foreach ((string partner, Feeling feeling) in all)
        {
            if (feeling.LastSaidDay == today)
                continue;
            NPC? npc = Game1.getCharacterFromName(partner, mustBeVillager: false);
            if (npc?.currentLocation == null || !ReferenceEquals(npc.currentLocation, me.currentLocation) || npc.isSleeping.Value || Vector2.Distance(npc.Tile, me.Tile) > HearReach)
                continue;
            if (!me.friendshipData.TryGetValue(partner, out Friendship? bond) || !IsPartner(bond))
                continue;

            int stage = Stage(feeling.Points);
            if (stage > 0 && feeling.Easing)
                continue;
            NPC? rival = feeling.Rival.Length > 0 ? Game1.getCharacterFromName(feeling.Rival, mustBeVillager: false) : null;
            string other = rival?.displayName ?? feeling.Rival;
            string? line = null;
            if (stage == 0)
            {
                // It has passed: said once, when it had got as far as naming somebody
                if (feeling.Peak < Pointed)
                    continue;
                feeling.Peak = 0;
                line = Line("relief", npc);
                npc.doEmote(20);
            }
            else if (stage == 1 || other.Length == 0)
            {
                line = Line("hint", npc);
            }
            else if (stage == 2)
            {
                string moment = feeling.Reason switch
                {
                    "gift" => "pointed.gift",
                    "photo" => "pointed.photo",
                    _ => "pointed.time",
                };
                line = Line(moment, npc, new { other });
                npc.doEmote(28);
            }
            else if (!feeling.SaidPlainly)
            {
                // Said plainly, once, to the face. It costs a little, and it stays said until things get better.
                feeling.SaidPlainly = true;
                feeling.LastSaidDay = today;
                Write(me, all);
                me.changeFriendship(-30, npc);
                npc.faceGeneralDirection(me.getStandingPosition(), 0, opposite: false, useTileCalculations: false);
                npc.doEmote(12);
                Game1.drawObjectDialogue(npc.displayName + ": " + Line("plain", npc, new { other }));
                _monitor?.Log($"[SlowJealousy] {partner} said it plainly about {feeling.Rival} ({feeling.Points})", LogLevel.Trace);
                return;
            }
            else
            {
                line = Line("hurt", npc, new { other });
                npc.doEmote(28);
            }

            feeling.LastSaidDay = today;
            Write(me, all);
            npc.faceGeneralDirection(me.getStandingPosition(), 0, opposite: false, useTileCalculations: false);
            Api.ShowCompanionBubble(npc, line, 5200);
            return;
        }
    }

    // ------------------------------------------------------------------ testing

    private static void OnCommand(string command, string[] args)
    {
        if (!Context.IsWorldReady)
        {
            _monitor?.Log("Load a save first.", LogLevel.Info);
            return;
        }

        Farmer me = Game1.player;
        Dictionary<string, Feeling> all = Read(me);
        if (args.Length >= 2 && int.TryParse(args[1], out int points))
        {
            all[args[0]] = new Feeling { Points = Math.Clamp(points, 0, Full), Peak = Math.Clamp(points, 0, Full), Rival = args.Length > 2 ? args[2] : string.Empty, Reason = args.Length > 3 ? args[3] : "time" };
            Write(me, all);
        }
        else if (args.Length == 1 && args[0] == "night")
        {
            WeighTheDay();
        }

        foreach ((string partner, Feeling feeling) in Read(me))
            _monitor?.Log($"{partner}: {feeling.Points}/100 stage {Stage(feeling.Points)} about '{feeling.Rival}' ({feeling.Reason}), streak {feeling.Streak}, said plainly: {feeling.SaidPlainly}", LogLevel.Info);
        if (!Read(me).Any())
            _monitor?.Log("Nobody is jealous.", LogLevel.Info);
    }
}
