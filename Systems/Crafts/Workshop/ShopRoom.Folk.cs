using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// Who is in the workshop: you, whoever came with you, and your pet, asleep by the oven. They walk to what is pointed at
/// and look at it from both sides, and now and then somebody has something to say about it.
/// </summary>
internal sealed partial class ShopRoom
{
    private const int MostFriends = 4, FeetRow = 176, Hellos = 5;
    private const double GoAfterMs = 150, SayAfterMs = 700, RestAfterMs = 4200, SayEveryMs = 7000, LookEveryMs = 1000;

    /// <summary>How long a stride is, in squares: four of them are a step of each foot.</summary>
    private const float Stride = 10.5f;

    private static readonly Point PetSpot = new(447, 154);

    /// <summary>
    /// Where one stands to look at each thing: never behind the counter or the lectern, that are nearer to us, nor over the
    /// pet. The first two are for you and your first friend: you take the nearer one, but by the fires, that are at the end
    /// of the room, you always take the first, so that there is room for what they say.
    /// </summary>
    private static readonly int[][] Spots =
    {
        new[] { 76, 100, 123, 190, 213 }, new[] { 100, 123, 190, 213, 236 }, new[] { 94, 190, 213, 236, 259 }, new[] { 100, 123, 190, 213, 236 },
        new[] { 209, 124, 232, 101, 255 }, new[] { 197, 283, 306, 124, 329 }, new[] { 203, 279, 302, 325, 124 }, new[] { 273, 353, 250, 376, 227 },
        new[] { 273, 353, 250, 376, 227 }, new[] { 343, 417, 320, 297, 274 }, new[] { 343, 417, 320, 297, 274 }, new[] { 489, 405, 382, 512, 359 },
        new[] { 477, 417, 394, 371, 348 }, new[] { 124, 188, 101, 211, 234 }, new[] { 76, 99, 122, 190, 213 }, new[] { 209, 124, 232, 101, 255 },
    };

    /// <summary>The floor under each companion, a little farther than under the player, and who is the farthest.</summary>
    private static readonly int[] FriendRows = { 173, 171, 174, 170 }, FromTheBack = { 3, 1, 0, 2 };

    private sealed class Walker
    {
        internal Walker(NPC? who, float x)
        {
            Who = who;
            X = Goal = x;
        }

        /// <summary>Nobody, for the player.</summary>
        internal NPC? Who { get; }

        internal float X, Goal, Steps;

        /// <summary>As the game counts them: 0 away from us, 1 right, 2 towards us, 3 left.</summary>
        internal int Facing = 2, Look = 2;
        internal bool IsWalking;
        internal double WaitsUntil, HopAt = -9999;
        internal string? Sheet;
    }

    private readonly List<Walker> _friends = new();
    private Walker _me = null!;
    private Pet? _pet;
    private CloudNote? _note, _oldNote;
    private Walker? _speaker;
    private ICue? _hum;
    private int _humOf = Nothing, _wentTo = Nothing, _spokeOf = Nothing;
    private double _nextWord = 2600, _nextLook = LookEveryMs, _cuckooAt = -99999;
    private float _footfall, _aside;

    private void ComeIn(int from)
    {
        // around the middle of the large rug
        _me = new Walker(null, 226f);
        foreach (NPC friend in LiveView.Near())
        {
            if (_friends.Count < MostFriends && friend.Sprite?.Texture != null)
                _friends.Add(new Walker(friend, _friends.Count switch { 0 => 252f, 1 => 200f, 2 => 278f, _ => 304f }) { Sheet = WardrobeModule.DayClothes(friend) });
        }
        _pet = Game1.player.getPet();
        if (_pet?.Sprite?.Texture == null)
            _pet = null;
        if (from is < 0 or >= Things)
            return;

        // they are still where they were
        Send(from);
        Settle(_me);
        foreach (Walker friend in _friends)
            Settle(friend);

        static void Settle(Walker who) => (who.X, who.Facing, who.WaitsUntil) = (who.Goal, who.Look, 0);
    }

    // ------------------------------------------------------------------ walking
    /// <summary>To see a thing from near: each one goes to a side of it, the player to the nearest.</summary>
    private void Send(int id)
    {
        _wentTo = id;
        int[] spots = Spots[id];
        int mine = id is not (Oven or Stove) && MathF.Abs(_me.X - spots[1]) < MathF.Abs(_me.X - spots[0]) ? 1 : 0;
        Put(_me, spots[mine]);
        for (int i = 0; i < _friends.Count; i++)
        {
            Put(_friends[i], spots[i == 0 ? 1 - mine : i + 1]);
            _friends[i].WaitsUntil = Age + 130 * (i + 1);
        }

        void Put(Walker who, int spot) => (who.Goal, who.Look) = (spot, spot < Stations[id].Place.Center.X ? 1 : 3);
    }

    private void Walk(Walker who, float past)
    {
        float left = who.Goal - who.X;
        who.IsWalking = Age >= who.WaitsUntil && MathF.Abs(left) > 0.4f;
        if (!who.IsWalking)
        {
            who.Facing = who.Look;
            return;
        }
        // whoever is far away hurries
        float step = Math.Min(MathF.Abs(left), Math.Clamp(44f + MathF.Abs(left) * 1.5f, 44f, 250f) * past / 1000f);
        who.X += MathF.Sign(left) * step;
        who.Steps += step;
        who.Facing = left > 0f ? 1 : 3;
    }

    private void UpdateFolk(GameTime time)
    {
        float past = (float)time.ElapsedGameTime.TotalMilliseconds;
        bool isThing = Over is >= 0 and < Things;
        double since = Age - _overSince;
        if (isThing && Over != _wentTo && since > GoAfterMs)
            Send(Over);

        float before = _me.X;
        Walk(_me, past);
        foreach (Walker friend in _friends)
            Walk(friend, past);
        _footfall += MathF.Abs(_me.X - before);
        if (_footfall > Stride * 2f)
        {
            _footfall = 0f;
            HandWork.Say("woodyStep", null, 0.22f);
        }

        // with nothing to look at they look at you, and whoever is pointed at does it at once
        if (!isThing && since > RestAfterMs && !_me.IsWalking)
        {
            _me.Look = 2;
            foreach (Walker friend in _friends)
                friend.Look = 2;
        }
        if (Over >= Friend && Over - Friend < _friends.Count)
            _friends[Over - Friend].Look = 2;

        if (isThing && since > SayAfterMs && _spokeOf != Over)
        {
            _spokeOf = Over;
            if (_friends.Count > 0 && Age > _nextWord && Over != Clock && Game1.random.NextDouble() < 0.6)
                Say(_friends[Game1.random.Next(_friends.Count)], I18n.Get("shop.say." + Names[Over]), Over is Oven or Stove ? CloudMood.Yummy : Over is Jeweller or Window ? CloudMood.Shiny : CloudMood.Day);
        }
        if (_note?.IsGone(Now) == true)
            _note = null;
        if (_oldNote?.IsGone(Now) == true)
            _oldNote = null;
        // their words lean away from what is looked at, not to cover it
        float lean = isThing && _speaker != null ? MathF.Sign(_speaker.X - Stations[Over].Place.Center.X) : 0f;
        _aside += (lean - _aside) * (1f - MathF.Exp(-past * 0.006f));

        // with more players the hours go by in here as well
        if (Age > _nextLook)
        {
            _nextLook = Age + LookEveryMs;
            LookOutside();
        }
        Hum(IsLeaving ? Nothing : Over);
    }

    // ------------------------------------------------------------------ sounds and words
    /// <summary>The machine purrs and the fire crackles while they are looked at.</summary>
    private void Hum(int id)
    {
        int wanted = id is Sewing or Oven or Stove ? id : Nothing;
        if (wanted == _humOf)
            return;
        HandWork.Hush(ref _hum);
        _humOf = wanted;
        if (wanted == Nothing)
            return;
        _hum = HandWork.Hum(wanted == Sewing ? "sewing_loop" : "cracklingFire");
        if (_hum != null)
            _hum.Volume = wanted == Sewing ? 0.35f : 0.6f;
    }

    /// <summary>Each thing has a sound of its own, very low: it is only being looked at.</summary>
    private void Greets(int id)
    {
        (string cue, int pitch, float volume) = id switch
        {
            Arch => ("shwip", 800, 0.6f),
            Form => ("dwop", 1000, 0.5f),
            Kite => ("leafrustle", 1500, 0.7f),
            Block => ("dwop", 1500, 0.5f),
            Window => ("crystal", 1700, 0.35f),
            Cobbler => ("thudStep", 1500, 0.6f),
            Loom => ("miniharp_note", 1200, 0.5f),
            Toys => ("junimoMeep1", 1300, 0.5f),
            Jeweller => ("shiny4", 1200, 0.45f),
            Orders => ("shwip", 1700, 0.5f),
            Stove => ("metal_tap", 1400, 0.4f),
            Lectern => ("shwip", 1300, 0.6f),
            Counter => ("moneyDial", 1200, 0.6f),
            Sewing or Oven => (string.Empty, 0, 0f),
            _ => ("smallSelect", 1200, 1f),
        };
        if (cue.Length > 0)
            HandWork.Say(cue, pitch, volume);
        if (id >= Friend && id - Friend < _friends.Count)
            _friends[id - Friend].HopAt = Age;
    }

    private void Greet()
    {
        if (_friends.Count == 0)
            return;
        bool isLate = _night > 0.9f, isWet = _isRaining || _isSnowing;
        string key = isLate && Game1.random.Next(2) == 0 ? "shop.hello.night" : isWet && Game1.random.Next(2) == 0 ? "shop.hello.rain" : $"shop.hello.{1 + Game1.random.Next(Hellos)}";
        Say(_friends[0], I18n.Get(key, new { name = Game1.player.displayName }), isLate ? CloudMood.Night : isWet ? CloudMood.Rain : CloudMood.Sunny);
        _friends[0].HopAt = 0;
    }

    private void Say(Walker who, string text, CloudMood mood)
    {
        _note?.Leave(Now);
        (_oldNote, _speaker) = (_note, who);
        double lasts = CloudNote.TimeFor(text);
        _note = new CloudNote(who.Who, text, mood, Math.Min(width - 40 * Px, 92 * Px), lasts, Px);
        _nextWord = Age + lasts + SayEveryMs;
    }

    /// <summary>It does not wake up, but it knows who it is.</summary>
    private void Purr()
    {
        if (_pet == null)
            return;
        if (_pet.GetPetData()?.ContentSound is { Length: > 0 } sound && !Game1.options.muteAnimalSounds)
            HandWork.Say(sound, null, 0.8f);
        Burst(Spot(PetSpot.X, PetSpot.Y - 20f), CloudBit.Heart, 5, 13f);
    }

    /// <summary>The bird of the clock comes out, says it twice and goes in.</summary>
    private void Sing()
    {
        if (Age - _cuckooAt < CuckooMs)
            return;
        _cuckooAt = Age;
        _songs = 0;
    }

    // ------------------------------------------------------------------ drawing them
    private static float Hop(Walker who, double age) => age - who.HopAt is var since and >= 0 and < 320 ? MathF.Sin((float)since / 320f * MathF.PI) * 5f : 0f;

    private void DrawPeople(SpriteBatch b)
    {
        foreach (int i in FromTheBack)
        {
            if (i < _friends.Count)
                DrawFriend(b, _friends[i], FriendRows[i]);
        }
        DrawMe(b);
    }

    private static int StepOf(Walker who) => who.IsWalking ? (int)(who.Steps / Stride) % 4 : 0;

    private void DrawFriend(SpriteBatch b, Walker friend, int row)
    {
        Vector2 feet = Whole(Spot(friend.X, row));
        DrawShade(b, feet);
        DrawNeighbor(b, friend.Who!, friend.Sheet, feet - new Vector2(0f, MathF.Round(Hop(friend, Age)) * Px), friend.Facing, StepOf(friend));
    }

    private void DrawMe(SpriteBatch b)
    {
        Vector2 feet = Whole(Spot(_me.X, FeetRow));
        DrawShade(b, feet);
        DrawFarmer(b, Game1.player, feet, _me.Facing, StepOf(_me), _view);
    }
}
