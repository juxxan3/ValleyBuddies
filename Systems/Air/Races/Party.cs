using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Drives;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>
/// Several players in the same race. Each computer drives the kart of its farmer and tells the others where it is; the one of whoever
/// calls the race, the captain, drives the neighbors too. What happens to a kart is decided only where it is driven, so nobody slips on
/// a puddle that they have not seen. When the captain leaves, the neighbors go on with another player.
/// </summary>
internal sealed class Party
{
    /// <summary>One of the karts of a race: of a player, by their number, or of a neighbor, by their name.</summary>
    public sealed class Seated
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Mate { get; set; }
        public int Coat { get; set; }
        public float Pace { get; set; } = 1f;
        public float Bold { get; set; } = 0.8f;
        public int[]? Paint { get; set; }
    }

    /// <summary>How a kart goes, for whoever only looks at it.</summary>
    public sealed class Mark
    {
        public int K { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Mx { get; set; }
        public float My { get; set; }
        public float Heading { get; set; }
        public float Slide { get; set; }
        public float Gone { get; set; }
        public int Lap { get; set; }
        public float? Done { get; set; }
        public float Push { get; set; }
        public float Dizzy { get; set; }
        public float Wet { get; set; }
        public float Shield { get; set; }
        public float Ride { get; set; }
    }

    public sealed class Note
    {
        /// <summary>One of these: call, yes, ready, start, step, use, bye.</summary>
        public string What { get; set; } = string.Empty;
        public string Place { get; set; } = string.Empty;
        public string Road { get; set; } = string.Empty;
        public string? Mate { get; set; }
        public int[]? Paint { get; set; }
        public List<Seated>? Line { get; set; }
        public List<Mark>? Marks { get; set; }

        /// <summary>Who has let something go, what it was, and to whom it goes.</summary>
        public int K { get; set; }
        public int Gift { get; set; }
        public int To { get; set; } = -1;
    }

    /// <summary>Somebody else in the race.</summary>
    private sealed class Member
    {
        public bool SaysYes, IsReady;
        public string? Mate;
        public int[]? Paint;
        public float Quiet;
    }

    /// <summary>A race to which this player has been called.</summary>
    public readonly record struct Invitation(long From, string Place, string Road, double At);

    private const string Kind = "KartParty";
    private const double Lasts = 25000;

    /// <summary>How often the karts are told, how long nobody waits for an answer, and after how long without news somebody is not there any more.</summary>
    private const float Every = 0.1f, Answer = 15f, Slowest = 40f, Lost = 6f;

    private static readonly PerScreen<Invitation?> Called = new();

    private readonly RaceHost.Seat _seat;
    private readonly Dictionary<long, Member> _others = new();
    private List<Seated> _line = new();
    private Racer?[] _racers = Array.Empty<Racer?>();
    private float _waited, _told;
    private long _captain;

    public Party(RaceHost.Seat seat, long captain) => (_seat, _captain) = (seat, captain);

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    private long MyId => _seat.Me.UniqueMultiplayerID;

    public bool IsCaptain => _captain == MyId;

    /// <summary>The race has begun: from now on it waits for nobody.</summary>
    public bool HasBegun => _racers.Length > 0;

    /// <summary>How many have been called and have not said no, and how many of them are already on the line.</summary>
    public int Many => _others.Count;
    public int Ready => _others.Values.Count(static each => each.IsReady);

    internal static void Initialize() => TogetherPost.On<Note>(Kind, Hear);

    internal static void Forget() => Called.ResetAllScreens();

    private static void Send(Note note, long to) => TogetherPost.Send(Kind, note, to);

    private void Send(Note note)
    {
        foreach (long id in _others.Keys)
            Send(note, id);
    }

    // ------------------------------------------------------------------ to call and to be called
    /// <summary>The race to which this player can still go.</summary>
    internal static Invitation? Open(GameLocation? here) => Called.Value is { } call && Now - call.At < Lasts && here != null && call.Place == here.NameOrUniqueName ? call : null;

    internal static void Close() => Called.Value = null;

    /// <summary>Whoever is in the same place is called to the race.</summary>
    /// <returns>Nothing when there is nobody to call.</returns>
    public static Party? Call(RaceHost.Seat seat, string road)
    {
        if (!Context.IsMultiplayer)
            return null;
        string place = seat.Where.NameOrUniqueName;
        var party = new Party(seat, seat.Me.UniqueMultiplayerID);
        foreach (Farmer other in Game1.getOnlineFarmers())
        {
            if (other.UniqueMultiplayerID != party.MyId && other.currentLocation?.NameOrUniqueName == place && !other.modData.ContainsKey(FlightHost.AwayKey))
                party._others[other.UniqueMultiplayerID] = new Member();
        }
        if (party._others.Count == 0)
            return null;
        party.Send(new Note { What = "call", Place = place, Road = road });
        return party;
    }

    /// <summary>This player says yes, before the curtain opens.</summary>
    public static Party Join(RaceHost.Seat seat, Invitation to)
    {
        var party = new Party(seat, to.From);
        party._others[to.From] = new Member { SaysYes = true };
        Send(new Note { What = "yes" }, to.From);
        return party;
    }

    /// <summary>The road is ready and there is nothing left but to wait for the start.</summary>
    public void Arrive() => Send(new Note { What = "ready", Mate = _seat.Mate?.Name, Paint = PaintOf(_seat.Me) }, _captain);

    private static int[]? PaintOf(Farmer who) => OwnKart.Of(who)?.Paint is { } paint ? new[] { paint.Main, paint.Trim, paint.Extra } : null;

    /// <summary>A moment on the line, before the start.</summary>
    /// <returns>Whether there is nobody left to wait for.</returns>
    public bool Wait(float dt)
    {
        _waited += dt;
        if (!IsCaptain)
            return _waited > Slowest;
        if (_waited > Answer)
        {
            foreach (long id in _others.Where(static each => !each.Value.SaysYes).Select(static each => each.Key).ToList())
                Dismiss(id);
        }
        return _waited > Slowest || _others.Values.All(static each => each.IsReady);
    }

    private void Dismiss(long id)
    {
        Send(new Note { What = "bye" }, id);
        _others.Remove(id);
    }

    // ------------------------------------------------------------------ the start
    /// <summary>The captain puts everybody on the line, and tells them so. False when nobody has come.</summary>
    public bool Begin(IReadOnlyList<Racer> neighbors)
    {
        foreach (long id in _others.Where(static each => !each.Value.IsReady).Select(static each => each.Key).ToList())
            Dismiss(id);
        if (_others.Count == 0)
            return false;
        var line = neighbors.Select(static each => new Seated { Name = each.Who!.Name, Coat = each.Coat, Pace = each.Pace, Bold = each.Bold }).ToList();
        line.AddRange(_others.Select(static each => new Seated { Id = each.Key, Mate = each.Value.Mate, Paint = each.Value.Paint }));
        line.Add(new Seated { Id = MyId, Mate = _seat.Mate?.Name, Paint = PaintOf(_seat.Me) });
        _line = line;
        Send(new Note { What = "start", Line = line });
        return true;
    }

    /// <summary>The karts of the line, on this computer.</summary>
    /// <param name="mine">The one of the farmer who plays here.</param>
    public List<Racer> Muster(IReadOnlyList<Racer> neighbors, Racer mine)
    {
        var all = new List<Racer>();
        _racers = new Racer?[_line.Count];
        for (int k = 0; k < _line.Count; k++)
        {
            Seated each = _line[k];
            Racer? racer;
            if (each.Id == MyId)
                racer = mine;
            else if (each.Id != 0)
                racer = Game1.GetPlayer(each.Id) is not { } other ? null
                    : new Racer(other.displayName, null, new Crew(other, each.Mate is { } mate ? PersonOf(mate) : null), 0, 1f, 0.8f) { Paint = each.Paint is { Length: >= 2 } paint ? new Paint(paint[0], paint[1], paint.Length > 2 ? Paint.Clean(paint[2]) : 0) : null, IsFar = true };
            else
                racer = neighbors.FirstOrDefault(known => known.Who?.Name == each.Name)
                    ?? (PersonOf(each.Name) is { } who ? new Racer(who.displayName, who, new Crew(who, null), Math.Clamp(each.Coat, 0, Karts.Count - 1), each.Pace, each.Bold) { IsFar = true } : null);
            _racers[k] = racer;
            if (racer != null)
                all.Add(racer);
        }
        foreach (Member member in _others.Values)
            member.Quiet = 0f;
        return all;
    }

    /// <summary>The neighbor, or somebody with their looks when this computer does not know where they are.</summary>
    private static NPC? PersonOf(string name) => Game1.getCharacterFromName(name) ?? Neighbors.Likeness(name);

    // ------------------------------------------------------------------ while they race
    public void Step(float dt, Race race)
    {
        foreach ((long id, Member member) in _others.ToList())
        {
            if ((member.Quiet += dt) > Lost)
                Leave(id);
        }
        if ((_told -= dt) > 0f || _others.Count == 0)
            return;
        _told = Every;
        var marks = new List<Mark>();
        for (int k = 0; k < _racers.Length; k++)
        {
            if (_racers[k] is { IsFar: false } each)
            {
                marks.Add(new Mark
                {
                    K = k, X = each.At.X, Y = each.At.Y, Mx = each.Move.X, My = each.Move.Y, Heading = each.Heading, Slide = each.Slide, Gone = each.Gone, Lap = each.Lap, Done = each.Done,
                    Push = each.Push, Dizzy = each.Dizzy, Wet = each.Wet, Shield = each.Shield, Ride = each.Ride
                });
            }
        }
        Send(new Note { What = "step", Marks = marks });
    }

    /// <summary>Somebody who is driven here has let something go: the others have to see it too.</summary>
    public void Tell(Racer from, Gift gift, Racer? to)
    {
        if (!from.IsFar && gift is Gift.Slime or Gift.Hen or Gift.Rain)
            Send(new Note { What = "use", K = Array.IndexOf(_racers, from), Gift = (int)gift, To = to == null ? -1 : Array.IndexOf(_racers, to) });
    }

    /// <summary>Another player is not there any more.</summary>
    private void Leave(long id)
    {
        if (!_others.Remove(id))
            return;
        if (_seat.Race is { } race)
        {
            int k = _line.FindIndex(each => each.Id == id);
            if (k >= 0 && _racers[k] is { Done: null } gone)
            {
                _racers[k] = null;
                race.Lose(gone);
                _seat.Say(I18n.Get("air.party.left", new { name = gone.Name }));
            }
        }
        if (id != _captain)
            return;
        // the one with the lowest number takes the neighbors, and everybody knows who that is without asking
        _captain = _others.Keys.Append(MyId).Min();
        for (int k = 0; IsCaptain && k < _racers.Length; k++)
        {
            if (_racers[k] is { Who: not null } neighbor)
                neighbor.IsFar = false;
        }
    }

    public void Goodbye()
    {
        Send(new Note { What = "bye" });
        _others.Clear();
    }

    // ------------------------------------------------------------------ what is heard
    private static void Hear(long from, Note note)
    {
        if (note.What == "call")
        {
            if (FlightHost.IsOn || Game1.currentLocation?.NameOrUniqueName != note.Place || !RaceHost.CanStart(Game1.currentLocation))
            {
                Send(new Note { What = "bye" }, from);
                return;
            }
            Called.Value = new Invitation(from, note.Place, note.Road, Now);
            Game1.addHUDMessage(HUDMessage.ForCornerTextbox(I18n.Get("air.party.call", new { name = Game1.GetPlayer(from)?.displayName ?? string.Empty, button = RaceHost.JoinKey })));
            Game1.playSound("jingleBell");
            return;
        }
        if (note.What == "bye" && Called.Value is { } call && call.From == from)
            Called.Value = null;
        if (RaceHost.Current is { Party: { } party } && (party._others.ContainsKey(from) || note.What is "step"))
            party.Read(from, note);
        else if (note.What == "yes")
            Send(new Note { What = "bye" }, from);              // that race does not wait any more
    }

    private void Read(long from, Note note)
    {
        if (_others.TryGetValue(from, out Member? member))
            member.Quiet = 0f;
        switch (note.What)
        {
            case "yes" when member != null:
                member.SaysYes = true;
                break;
            case "ready" when member != null:
                (member.SaysYes, member.IsReady, member.Mate, member.Paint) = (true, true, note.Mate, note.Paint);
                SkyTuneOfArrival();
                break;
            case "start" when !IsCaptain && !HasBegun && note.Line != null && _seat.Stage == RaceHost.Stage.Gather:
                _line = note.Line;
                foreach (Seated each in _line)
                {
                    if (each.Id != 0 && each.Id != MyId)
                        _others.TryAdd(each.Id, new Member { SaysYes = true, IsReady = true });
                }
                RaceHost.Begin(_seat);
                break;
            case "step" when HasBegun && note.Marks != null:
                foreach (Mark mark in note.Marks)
                {
                    if (mark.K >= 0 && mark.K < _racers.Length && _racers[mark.K] is { IsFar: true } racer && _seat.Race is { } race)
                        racer.Hear(mark, race);
                }
                break;
            case "use" when _seat.Race is { } now && note.K >= 0 && note.K < _racers.Length && _racers[note.K] is { } user:
                now.Gifts.Let(user, (Gift)note.Gift, note.To >= 0 && note.To < _racers.Length ? _racers[note.To] : null);
                break;
            case "bye":
                Leave(from);
                break;
        }
    }

    private static void SkyTuneOfArrival() => Systems.Sky.SkyTune.Sing(5, 0.7f);
}
