using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The customers of the counter: whoever came with you and as many neighbours as fit. They come in through the door, look at
/// the price and answer with their paddles; and all of them have something to say about it.
/// </summary>
internal sealed partial class PriceCounter
{
    private const int Crowd = 10, BackRow = 110, FrontRow = 127, DoorX = 160, Threshold = 98, FaceRow = 47;
    private const double RestMs = 4200, ThinkMs = 750, InMs = 170, PaddleDrop = 80;

    /// <summary>Where they stand: the first row, from its middle, and the one behind it.</summary>
    private static readonly Point[] Spots =
    {
        new(150, FrontRow), new(98, FrontRow), new(202, FrontRow), new(46, FrontRow), new(124, BackRow), new(176, BackRow), new(72, BackRow), new(228, BackRow), new(20, BackRow), new(280, BackRow),
    };

    private enum Answer { Nothing, Yes, Maybe, No }

    private sealed class Shopper
    {
        internal Shopper(NPC who, bool isFriend) => (Who, IsFriend, Sheet) = (who, isFriend, WardrobeModule.DayClothes(who));

        internal NPC Who { get; }

        /// <summary>Whether they came with you.</summary>
        internal bool IsFriend { get; }

        internal string? Sheet { get; }

        internal float X = DoorX, Y = Threshold;
        internal Point Goal;

        /// <summary>From 0, the first who would buy it, to the last one.</summary>
        internal int Rank;
        internal double ComesAt, HopAt = -9999, TurnsAt = double.MaxValue, FlipAt = -9999;
        internal bool IsLeaving, IsWalking;
        internal int Facing = 2;
        internal float Steps, Paddle, PaddleSpeed;
        internal Answer Says, Next, OnPaddle;
    }

    /// <summary>Who has already said hello today, and what was said last.</summary>
    private static string _lastLine = string.Empty;

    private readonly List<Shopper> _folk = new();
    private readonly List<NPC> _town = new();
    private int _called;
    private float _door, _bellSwing;
    private double _doorbellAt = -9999, _footstep, _commentAt = -1, _nextWord;
    private CloudNote? _note;
    private Shopper? _speaker;

    /// <summary>Whether somebody is on this side of the door, and not on their way out.</summary>
    private bool IsHere(Shopper who) => !who.IsLeaving && Age >= who.ComesAt;

    private Rectangle BoxOf(Shopper who)
    {
        int head = (int)who.Y - 2 * who.Who.Sprite.SpriteHeight + 6;
        return Box((int)who.X - 12, head, 24, Math.Max(8, 104 - head));
    }

    // ------------------------------------------------------------------ who comes
    private static bool FitsHere(NPC who) => who.Sprite?.Texture != null && who.Sprite.SpriteWidth == 16 && who.Sprite.SpriteHeight is 24 or 32;

    private void ComeIn()
    {
        foreach (NPC friend in LiveView.Near())
        {
            if (_folk.Count >= Crowd || !FitsHere(friend))
                continue;
            Point spot = Spots[_folk.Count];
            _folk.Add(new Shopper(friend, isFriend: true) { X = spot.X, Y = spot.Y, Goal = spot, HopAt = 500 + _folk.Count * 140 });
        }

        // those you know; and if you do not know so many, whoever lives here
        var strangers = new List<NPC>();
        Utility.ForEachVillager(who =>
        {
            if (!who.IsInvisible && FitsHere(who) && who.CanSocialize && !GrownChildRegistryService.Instance.IsPlayerChildNpcName(who.Name) && !_folk.Exists(one => one.Who.Name == who.Name))
                (Game1.player.friendshipData.ContainsKey(who.Name) ? _town : strangers).Add(who);
            return true;
        });
        Random dice = Utility.CreateRandom(Game1.uniqueIDForThisGame, Game1.stats.DaysPlayed, 77.0);
        Utility.Shuffle(dice, _town);
        if (_town.Count + _folk.Count < Crowd)
        {
            Utility.Shuffle(dice, strangers);
            _town.AddRange(strangers.GetRange(0, Math.Min(strangers.Count, Crowd - _town.Count - _folk.Count)));
        }
        Invite(420);
    }

    /// <summary>The next ones of the town take the places that are free.</summary>
    private void Invite(double from)
    {
        var free = new List<Point>(Spots);
        foreach (Shopper one in _folk)
        {
            if (!one.IsLeaving)
                free.Remove(one.Goal);
        }
        // the farthest places first, so nobody has to walk through anybody
        int many = Math.Min(free.Count, _town.Count);
        List<Point> places = free.GetRange(0, many);
        places.Sort(static (a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : Math.Abs(b.X - DoorX).CompareTo(Math.Abs(a.X - DoorX)));
        var guests = new List<NPC>(many);
        for (int i = 0; i < many; i++)
            guests.Add(_town[(_called + i) % _town.Count]);
        // whoever is short would not be seen behind what is on the scale
        int hidden = places.IndexOf(Spots[BehindTheScale]), taller = guests.FindIndex(static who => !IsShort(who));
        if (hidden >= 0 && taller >= 0 && IsShort(guests[hidden]))
            (guests[hidden], guests[taller]) = (guests[taller], guests[hidden]);
        for (int i = 0; i < many; i++)
            _folk.Add(new Shopper(guests[i], isFriend: false) { Goal = places[i], ComesAt = Age + from + i * InMs });
        _called = _town.Count == 0 ? 0 : (_called + many) % _town.Count;
    }

    private const int BehindTheScale = 1;

    private static bool IsShort(NPC who) => who.Sprite.SpriteHeight < 32 || who.Age == NPC.child;

    /// <summary>The little bell of the counter: these have seen enough, and others come in.</summary>
    private void Ring()
    {
        _bellAt = Age;
        if (Game1.soundBank?.Exists(DingCue) == true)
            HandWork.Say(DingCue, null, 0.8f);
        else
            Game1.playSound("machine_bell");
        Burst(Spot(BellAt.X + 8.5f, BellAt.Y + 2f), CloudBit.Note, 3, 11f, new Color(255, 226, 130), 700);
        // those who are still at the door are left alone
        if (_folk.Exists(static one => one.IsLeaving || one.IsWalking && !one.IsFriend) || _town.Count == 0)
            return;
        int gone = 0;
        foreach (Shopper one in _folk)
        {
            if (!one.IsFriend)
                (one.IsLeaving, one.ComesAt, one.Next, one.Says) = (true, Age + 60 * gone++, Answer.Nothing, Answer.Nothing);
        }
        Invite(1300);
        Consult(isNew: true);
        Connect();
    }

    // ------------------------------------------------------------------ what they think
    /// <summary>The same person thinks the same of the same piece all day long. Whoever dreams of one like it is the first.</summary>
    private void Sort(Good good)
    {
        var order = new List<(double Taste, Shopper Who)>();
        foreach (Shopper one in _folk)
        {
            if (one.IsLeaving)
                continue;
            double taste = (uint)Game1.hash.GetDeterministicHashCode($"{one.Who.Name}|{good.Item.ItemId}|{Game1.stats.DaysPlayed}") / (double)uint.MaxValue - (one.IsFriend ? 0.3 : 0);
            foreach (Wish wish in OrderWishes.All)
            {
                if (wish.Who == one.Who.Name && wish.Trade == good.Trade.Key)
                    taste -= 0.8;
            }
            order.Add((taste, one));
        }
        order.Sort(static (a, b) => a.Taste.CompareTo(b.Taste));
        for (int i = 0; i < order.Count; i++)
            order[i].Who.Rank = i;
    }

    /// <summary>Everybody looks at the price again. As many paddles go up as of every ten people would really buy it.</summary>
    private void Consult(bool isNew = false)
    {
        if (Shown is not { } good)
            return;
        if (isNew)
            Sort(good);
        double odds = good.OddsAt(good.Ask);
        int many = 0;
        foreach (Shopper one in _folk)
            many += one.IsLeaving ? 0 : 1;
        foreach (Shopper one in _folk)
        {
            if (one.IsLeaving)
                continue;
            double wish = odds * many - one.Rank;
            Answer next = wish >= 0.75 ? Answer.Yes : wish >= 0.25 ? Answer.Maybe : Answer.No;
            if (next == one.Next && !isNew)
                continue;
            // it goes from the scale outwards, like a wave
            (one.Next, one.TurnsAt) = (next, Age + (isNew ? 260 : 40) + Math.Abs(one.Goal.X - ScaleAt.X) * 1.7);
        }
        _commentAt = Age + ThinkMs;
    }

    /// <summary>How dear it is, in times its usual price.</summary>
    private float Dearness => Shown is { } good ? good.Ask / (float)good.Usual : 1f;

    /// <summary>Whoever would never pay that looks somewhere else, or even turns away.</summary>
    private int LookOf(Shopper who)
    {
        if (Shown == null || who.Says != Answer.No)
            return 2;
        float dear = Dearness;
        if (dear >= 1.9f && who.Rank >= _folk.Count / 2 && !who.IsFriend)
            return 0;
        return dear > 1.15f && who.Rank >= 3 || who.Rank >= 7 ? who.Goal.X < ScaleAt.X ? 3 : 1 : 2;
    }

    // ------------------------------------------------------------------ their life
    private void UpdateFolk(float past)
    {
        float time = past / 1000f;
        bool isAtDoor = false, isRunning = false, hasChanged = false;
        for (int i = _folk.Count - 1; i >= 0; i--)
        {
            Shopper who = _folk[i];
            // the door opens a little before
            isAtDoor |= Age > who.ComesAt - 240 && who.Y < BackRow - 1 || who.IsLeaving && Math.Abs(who.X - DoorX) < 40f;
            if (Age < who.ComesAt && !who.IsLeaving)
                continue;
            hasChanged |= !who.IsLeaving && who.Y <= Threshold && !who.IsWalking;
            if (Walk(who, time))
            {
                hasChanged = true;
                _folk.RemoveAt(i);
                continue;
            }
            isRunning |= who.IsWalking;
            Think(who, time);
        }
        if (hasChanged)
            Connect();

        // the door and its little bell
        if (isAtDoor && _door < 0.02f)
        {
            _doorbellAt = Age;
            HandWork.Say(Game1.soundBank?.Exists(DoorCue) == true ? DoorCue : "jingleBell", null, 0.7f);
        }
        _door = isAtDoor ? Math.Min(1f, _door + past / 190f) : Math.Max(0f, _door - past / 260f);
        _bellSwing = Age - _doorbellAt is var since and >= 0 and < 1900 ? MathF.Sin((float)since * 0.017f) * 0.5f * MathF.Pow(1f - (float)since / 1900f, 2f) : 0f;
        if (isRunning && Age > _footstep)
        {
            _footstep = Age + 110;
            HandWork.Say("woodyStep", 1400 + (int)(Age / 110 % 2) * 200, 0.12f);
        }

        if (_note?.IsGone(Now) == true)
            _note = null;
        if (_commentAt >= 0 && Age > _commentAt && _note == null && Age > _nextWord && Age > 3300)
            Comment();
    }

    /// <returns>Whether they have gone out of the door.</returns>
    private bool Walk(Shopper who, float time)
    {
        if (who.IsLeaving && Age < who.ComesAt)
        {
            who.Facing = who.X < DoorX ? 1 : 3;
            return false;
        }
        (float x, float y) = who.IsLeaving ? (DoorX, Threshold) : (who.Goal.X, who.Goal.Y);
        float dx = x - who.X, dy = y - who.Y, fast = 168f * time;
        bool isAcross = who.IsLeaving ? MathF.Abs(dx) > 0.5f : MathF.Abs(dy) <= 0.5f;
        who.IsWalking = MathF.Abs(dx) > 0.5f || MathF.Abs(dy) > 0.5f;
        if (!who.IsWalking)
        {
            (who.X, who.Y) = (x, y);
            if (who.IsLeaving)
                return true;
            who.Facing = LookOf(who);
            return false;
        }
        // in through the door and then along the row; and the other way around to go out
        if (isAcross)
        {
            who.X += Math.Clamp(dx, -fast, fast);
            who.Facing = dx > 0f ? 1 : 3;
        }
        else
        {
            who.Y += Math.Clamp(dy, -fast * 0.55f, fast * 0.55f);
            who.Facing = dy > 0f ? 2 : 0;
        }
        who.Steps += fast;
        if (MathF.Abs(x - who.X) <= 0.5f && MathF.Abs(y - who.Y) <= 0.5f && !who.IsLeaving)
            (who.X, who.Y, who.HopAt, who.IsWalking) = (x, y, Age, false);
        return false;
    }

    private void Think(Shopper who, float time)
    {
        if (Age >= who.TurnsAt && !who.IsWalking)
        {
            who.TurnsAt = double.MaxValue;
            (Answer before, who.Says) = (who.Says, who.Next);
            if (who.Says == Answer.Yes)
            {
                who.HopAt = Age;
                HandWork.Say("dwop", 1500 - who.Rank * 40, 0.12f);
            }
            if (who.Says is Answer.Yes or Answer.Maybe)
            {
                // a paddle that was already up is turned around
                if (before is Answer.Yes or Answer.Maybe && who.Paddle > 0.5f)
                    who.FlipAt = Age;
                else
                    who.OnPaddle = who.Says;
            }
        }
        if (who.OnPaddle != who.Says && who.Says is Answer.Yes or Answer.Maybe && Age - who.FlipAt > FlipMs / 2)
            who.OnPaddle = who.Says;
        float goal = who.Says is Answer.Yes or Answer.Maybe && !who.IsLeaving ? 1f : 0f;
        who.PaddleSpeed += ((goal - who.Paddle) * 260f - who.PaddleSpeed * 20f) * time;
        who.Paddle = Math.Clamp(who.Paddle + who.PaddleSpeed * time, 0f, 1.15f);
    }

    private const double FlipMs = 240;

    /// <summary>The tag is tied: whoever would take it is happy about it.</summary>
    private void Celebrate()
    {
        foreach (Shopper who in _folk)
        {
            if (who.IsLeaving || who.IsWalking || who.Says != Answer.Yes)
                continue;
            who.HopAt = Age + 420 + Math.Abs(who.X - TillAt.X) * 1.4;
            Burst(HeadOf(who), CloudBit.HeartSmall, 3, 12f, null, 1500);
        }
        _commentAt = -1;
        if (Pick(Answer.Yes) is { } glad)
            Say(glad, I18n.Get(Any("counter.sold", 4), new { name = NameFor(glad) }), CloudMood.Shiny);
    }

    // ------------------------------------------------------------------ what they say
    private string NameFor(Shopper who) => GrownChildRegistryService.ResolveFarmerAddressName(who.Who, Game1.player);

    /// <summary>One of so many, and never the same twice in a row.</summary>
    private static string Any(string key, int many)
    {
        int at = Game1.random.Next(many);
        if (_lastLine == $"{key}.{at + 1}")
            at = (at + 1) % many;
        return _lastLine = $"{key}.{at + 1}";
    }

    private void Say(Shopper who, string text, CloudMood mood)
    {
        _speaker = who;
        double lasts = CloudNote.TimeFor(text);
        _note = new CloudNote(who.Who, text, mood, 100 * Px, lasts, Px);
        _nextWord = Age + lasts + RestMs;
    }

    /// <summary>Somebody who thinks that, better if they came with you or have not just spoken.</summary>
    private Shopper? Pick(Answer answer)
    {
        Shopper? best = null;
        double most = -1;
        foreach (Shopper who in _folk)
        {
            if (!IsHere(who) || who.IsWalking || answer != Answer.Nothing && who.Says != answer)
                continue;
            double wish = Game1.random.NextDouble() + (who.IsFriend ? 0.35 : 0) - (who == _speaker ? 0.9 : 0);
            if (wish > most)
                (most, best) = (wish, who);
        }
        return best;
    }

    /// <summary>The price has been still for a moment, and somebody has an opinion.</summary>
    private void Comment()
    {
        _commentAt = -1;
        if (Shown == null)
        {
            Grumble();
            return;
        }
        float dear = Dearness;
        double dice = Game1.random.NextDouble();
        Answer wanted = dear > 1.08f ? dice < 0.7 ? Answer.No : Answer.Yes : dear < 0.8f || dice < 0.6 ? Answer.Yes : dice < 0.8 ? Answer.Maybe : Answer.No;
        if ((Pick(wanted) ?? Pick(Answer.Nothing)) is { } who)
            Speak(who);
    }

    private void Speak(Shopper who)
    {
        who.HopAt = Age;
        float dear = Dearness;
        string own = who.Says == Answer.Yes ? $"counter.yes.{who.Who.Name}" : $"counter.no.{who.Who.Name}";
        bool hasOwn = I18n.Has(own) && _lastLine != own && Game1.random.Next(5) > 0;
        (string key, CloudMood mood) = who.Says switch
        {
            Answer.Yes when dear < 0.76f && Game1.random.Next(2) == 0 => (Any("counter.cheap", 4), CloudMood.Love),
            Answer.Yes => (hasOwn ? own : Any("counter.yes", 6), CloudMood.Sunny),
            Answer.Maybe => (Any("counter.maybe", 5), CloudMood.Day),
            Answer.No when dear > 1.08f => (hasOwn ? own : Any("counter.no", 6), dear > 2f ? CloudMood.Storm : CloudMood.Rain),
            Answer.No => (Any("counter.look", 4), CloudMood.Day),
            _ => (Any("counter.none", 3), CloudMood.Day),
        };
        _lastLine = key;
        Say(who, I18n.Get(key, new { name = NameFor(who) }), mood);
    }

    /// <summary>Somebody is asked for their opinion.</summary>
    private void Ask(int i)
    {
        if (i < _folk.Count && IsHere(_folk[i]))
            Speak(_folk[i]);
    }

    /// <summary>There is nothing to sell, and there they are.</summary>
    private void Grumble()
    {
        if (_note == null && Pick(Answer.Nothing) is { } who)
            Say(who, I18n.Get(Any("counter.none", 3), new { name = NameFor(who) }), CloudMood.Day);
    }

    // ------------------------------------------------------------------ drawing them
    private Vector2 HeadOf(Shopper who) => Spot(who.X, who.Y - 2f * who.Who.Sprite.SpriteHeight + 8f);

    private readonly List<Shopper> _rows = new();

    /// <summary>From the farthest to the nearest, each with their paddle. The counter is painted over their feet afterwards.</summary>
    private void DrawFolk(SpriteBatch b, float age)
    {
        _rows.Clear();
        _rows.AddRange(_folk);
        _rows.Sort(static (a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        foreach (Shopper who in _rows)
        {
            if (Age < who.ComesAt && !who.IsLeaving)
                continue;
            float seen = Math.Clamp((who.Y - Threshold + (who.IsLeaving ? 0f : 1.5f)) / 4f, 0f, 1f), up = HopOf(who.HopAt) + MathF.Round(2f * SwellOf(Folk + _folk.IndexOf(who)));
            if (who.Paddle > 0.01f)
                DrawPaddle(b, who, age);
            Vector2 feet = Whole(Spot(who.X, who.Y - up));
            if (who.Y < 104f)
                DrawShade(b, Whole(Spot(who.X, who.Y)));
            DrawNeighbor(b, who.Who, who.Sheet, feet, who.Facing, who.IsWalking ? (int)(who.Steps / 11f) % 4 : 0, seen);
        }
    }

    private void DrawPaddle(SpriteBatch b, Shopper who, float age)
    {
        float row = who.Goal.Y - 90f + (1f - who.Paddle) * (float)PaddleDrop + MathF.Round(MathF.Sin(age * 0.0035f + who.Goal.X) * 0.8f) - HopOf(who.HopAt), x = who.X + 4f;
        Put(b, CounterArt.Bits, CounterArt.Stick, x + 8f, row + 16f);
        Rectangle face = who.OnPaddle == Answer.Maybe ? CounterArt.Maybe : CounterArt.Yes[Math.Abs(who.Goal.X / 26) % CounterArt.Yes.Length];
        // when they change their mind it turns around
        float flip = Age - who.FlipAt is var since and >= 0 and < FlipMs ? MathF.Abs(MathF.Cos((float)(since / FlipMs) * MathF.PI)) : 1f;
        b.Draw(CounterArt.Bits, Whole(Spot(x + 9.5f, row + 9.5f)), face, Color.White, 0f, new Vector2(9.5f), new Vector2(Math.Max(0.12f, flip) * Px, Px), SpriteEffects.None, 1f);
    }

    /// <summary>The words go to a side of the slate, where the numbers are, and come from the head of who says them.</summary>
    private void DrawNote(SpriteBatch b)
    {
        if (_note == null || _speaker == null)
            return;
        Vector2 head = HeadOf(_speaker);
        float wide = _note.Width / 2f, tall = _note.Height / 2f, air = 3f * Px;
        bool isLeft = _speaker.X < DoorX;
        float least = isLeft ? wide + air : Spot(193f, 0f).X + wide + air, most = isLeft ? Spot(127f, 0f).X - wide - air : width - wide - air;
        // over the faces of the row behind, whoever is speaking
        float x = least > most ? (isLeft ? least : most) : Math.Clamp(head.X, least, most), y = Math.Max(tall + air, Math.Min(head.Y - tall - 9f * Px, Spot(0f, FaceRow).Y - tall));
        _note.Draw(b, new Vector2(x, y), head - new Vector2(0f, 1f * Px), Now, IsLeaving ? 0.5f : 1f);
    }
}
