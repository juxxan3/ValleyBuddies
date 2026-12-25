using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Sky;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// Who lives in the water. In each ride there are five of them at most, some in their places and some that come by; who comes
/// depends on the season, on the hour and on whether the water is salty. The bell of the boat says hello to all of them.
/// </summary>
internal sealed partial class BoatGame
{
    private enum Folk { Ducks, Frog, Turtle, Bottle, Snowman, Present, Captain, Crab, Jellies, Fish, Butterfly, Gull, Monster, Comet, Owl }

    private sealed class Wonder
    {
        public Folk Folk;
        public Vector2 Home, At, Way;
        public Vector2[] Each = Array.Empty<Vector2>(), To = Array.Empty<Vector2>();
        public int[] Sides = Array.Empty<int>();
        public float High;
        public int Step, Side = 2, Look;
        public double StepAt, MetAt = -99999, CheerAt = -99999, Due = double.MaxValue;
        public bool IsHere, IsMet;
    }

    private const double LeapMs = 880, LeapEvery = 360;

    private readonly List<Wonder> _wonders = new();
    private int _found;

    /// <summary>Until when the farmer holds something over their head.</summary>
    private double _holdsUntil = -1;

    /// <summary>Whether somebody has sat down on the bow.</summary>
    private bool _hasGuest
    {
        get
        {
            foreach (Wonder one in _wonders)
            {
                if (one.IsHere && (one.Folk == Folk.Frog && one.Step == 2 || one.Folk == Folk.Gull && one.Step > 0))
                    return true;
            }
            return false;
        }
    }

    // ------------------------------------------------------------------ who comes today
    private void Invite(int[] fromStart, List<Point> spots)
    {
        Season season = Place.GetSeason();
        bool salty = BoatWater.IsSalty(Place), winter = season == Season.Winter;
        List<Folk> waiting = new() { Folk.Bottle }, passing = new() { Folk.Fish };
        if (winter)
            waiting.Add(Folk.Present);
        else
            waiting.AddRange(salty ? new[] { Folk.Turtle, Folk.Crab } : _isDark ? new[] { Folk.Turtle, Folk.Frog } : new[] { Folk.Turtle, Folk.Frog, Folk.Ducks });
        if (!winter && !_isDark)
            passing.Add(Folk.Butterfly);
        if (salty)
            passing.Add(Folk.Monster);
        if (salty != _isDark)
            passing.Add(salty ? Folk.Gull : Folk.Owl);
        Shuffle(waiting);
        Shuffle(passing);
        // who can only be seen here and now does not miss it
        if (salty && _isDark && !winter)
            waiting.Insert(0, Folk.Jellies);
        if (season == Season.Fall)
            waiting.Insert(0, Folk.Captain);
        if (winter)
            waiting.Insert(0, Folk.Snowman);
        if (_isDark)
            passing.Insert(0, Folk.Comet);

        List<Point> all = _chart.Between(fromStart, 4, 40);
        var taken = new List<Point>(spots);
        for (int i = 0; i < 3 && i < waiting.Count && all.Count > 0; i++)
        {
            // on the way from one flower to the next, a little to one side
            Point one = spots[1 + i * 2], other = spots[2 + i * 2];
            var middle = new Vector2((one.X + other.X) / 2f, (one.Y + other.Y) / 2f);
            Point? best = null;
            for (float apart = 3.2f; best == null && apart > 0.4f; apart *= 0.6f)
            {
                float least = float.MaxValue;
                foreach (Point there in all)
                {
                    float miss = MathF.Abs(Vector2.Distance(middle, new Vector2(there.X, there.Y)) - 2.2f) + Any(0f, 1.6f);
                    if (miss < least && IsApart(there, taken, apart))
                        (best, least) = (there, miss);
                }
            }
            Point spot = best ?? all[Dice.Next(all.Count)];
            taken.Add(spot);
            Settle(waiting[i], BoatWater.Middle(spot));
        }
        for (int i = 0; _wonders.Count < 5 && i < 3 && i < passing.Count; i++)
            _wonders.Add(new Wonder { Folk = passing[i], Look = Dice.Next(9000), Due = 9000 + i * 15500 + Dice.Next(2400) });
    }

    private void Shuffle(List<Folk> all)
    {
        for (int i = all.Count - 1; i > 0; i--)
        {
            int other = Dice.Next(i + 1);
            (all[i], all[other]) = (all[other], all[i]);
        }
    }

    private void Settle(Folk folk, Vector2 home)
    {
        var one = new Wonder { Folk = folk, Home = home, At = home, Look = Dice.Next(9000), Way = new Vector2(Chance(0.5f) ? 1f : -1f, 0f), IsHere = true };
        int many = folk switch { Folk.Ducks => 3, Folk.Jellies => 9, _ => 0 };
        one.Each = new Vector2[many];
        one.Sides = new int[many];
        for (int i = 0; i < many; i++)
        {
            one.Each[i] = home + Around(i * 2.4f, 18f + i * 7f, 12f + i * 4f);
            one.Sides[i] = 1;
        }
        _wonders.Add(one);
    }

    private static Vector2 Around(float turn, float wide, float tall) => new(MathF.Cos(turn) * wide, MathF.Sin(turn) * tall);

    /// <summary>Somebody who comes by looks for the way in. False when there is no room now.</summary>
    private bool Arrive(Wonder one)
    {
        float half = Game1.viewport.Width / 2f + 80f, tall = Game1.viewport.Height / 2f + 80f;
        int hand = Chance(0.5f) ? 1 : -1;
        switch (one.Folk)
        {
            case Folk.Fish:
                // out of the water in front of the boat, over the two of them, and into the water behind it
                one.Each = new Vector2[3];
                one.To = new Vector2[3];
                foreach (int way in new[] { hand, -hand })
                {
                    bool fits = true;
                    for (int i = 0; i < 3; i++)
                    {
                        one.Each[i] = _at + _speed * (0.4f + i * 0.36f) + new Vector2(way * (i * 74f - 170f), 112f);
                        one.To[i] = one.Each[i] + new Vector2(way * 172f, -258f) + _speed * 0.5f;
                        fits &= _chart.IsSea(one.Each[i]) && _chart.IsSea(one.To[i]);
                    }
                    if (fits)
                        return true;
                }
                return false;
            case Folk.Monster:
                for (int i = 0; i < 24; i++)
                {
                    Vector2 there = _at + Around(Any(0f, MathF.Tau), Any(270f, half - 170f), Any(140f, Math.Max(150f, tall - 230f)));
                    if (!_chart.IsSea(there) || !_chart.IsSea(there + new Vector2(90f, 0f)) || !_chart.IsSea(there - new Vector2(90f, 0f)) || !_chart.IsSea(there - new Vector2(0f, 60f)) || !IsInView(there, 90f))
                        continue;
                    one.At = one.Home = there;
                    one.Way = new Vector2(there.X > _at.X ? -1f : 1f, 0f);
                    return true;
                }
                return false;
            case Folk.Comet:
                one.Home = _at + new Vector2(hand * -430f, -290f);
                one.Way = _at + new Vector2(hand * 250f, 170f);
                return true;
            case Folk.Owl:
                // it is drawn as it is seen from over it: it comes down the screen
                one.Home = one.At = _at + new Vector2(hand * 176f, -tall);
                return true;
            default:
                one.Home = one.At = _at + new Vector2(hand * half, -190f);
                one.Side = hand > 0 ? 3 : 1;
                return true;
        }
    }

    private static bool IsInView(Vector2 world, float margin) =>
        world.X > Game1.viewport.X + margin && world.X < Game1.viewport.X + Game1.viewport.Width - margin && world.Y > Game1.viewport.Y + margin + 120f && world.Y < Game1.viewport.Y + Game1.viewport.Height - margin;

    // ------------------------------------------------------------------ their lives
    private void Next(Wonder one, int step)
    {
        one.Step = step;
        one.StepAt = _life;
    }

    /// <summary>How much of this step has passed, from 0 to 1.</summary>
    private float Part(Wonder one, double lasts) => (float)Math.Clamp((_life - one.StepAt) / lasts, 0, 1);

    private bool IsNear(Wonder one, float reach) => Age > 600 && _mood == Mood.Rowing && Vector2.Distance(one.At, _at) < reach;

    /// <summary>Whether this moment is the one in which something that happens again and again happens.</summary>
    private bool Every(Wonder one, double period, double ms) => Math.Floor((_life + one.Look) / period) != Math.Floor((_life + one.Look - ms) / period);

    private static string NameOf(Folk folk) => folk.ToString().ToLowerInvariant();

    /// <summary>They see each other for the first time: it counts, and the companion has something to say about it.</summary>
    private void Meet(Wonder one, int lines, int ms = 2600)
    {
        if (one.IsMet)
            return;
        one.IsMet = true;
        one.MetAt = _life;
        _found++;
        Count();
        SkyTune.Sing(12, 0.4f);
        Speak(NameOf(one.Folk), lines, ms, 9000);
    }

    /// <summary>One step on the water towards a place, around whatever is not water.</summary>
    private Vector2 Swim(Vector2 from, Vector2 to, float step)
    {
        Vector2 way = to - from;
        float far = way.Length();
        if (far < 1f || step <= 0f)
            return from;
        way /= far;
        step = Math.Min(step, far);
        for (int i = 0; i < 7; i++)
        {
            float turn = (i + 1) / 2 * 0.62f * (i % 2 == 0 ? 1f : -1f), cos = MathF.Cos(turn), sin = MathF.Sin(turn);
            var one = new Vector2(way.X * cos - way.Y * sin, way.X * sin + way.Y * cos);
            if (_chart.IsSea(from + one * (step + 20f)))
                return from + one * step;
        }
        return from;
    }

    private static int SideOf(Vector2 way, int was)
    {
        float x = MathF.Abs(way.X), y = MathF.Abs(way.Y);
        return x > y * 1.25f ? way.X > 0f ? 1 : 3 : y > x * 1.25f ? way.Y > 0f ? 2 : 0 : was;
    }

    private void Live(double ms)
    {
        float s = (float)ms / 1000f;
        foreach (Wonder one in _wonders)
        {
            if (!one.IsHere)
            {
                if (_life < one.Due || _mood != Mood.Rowing || Age <= 0)
                    continue;
                if (!Arrive(one))
                {
                    one.Due = _life + 900;
                    continue;
                }
                one.IsHere = true;
                one.Due = double.MaxValue;
                Next(one, 0);
            }
            switch (one.Folk)
            {
                case Folk.Ducks:
                    Paddle(one, s);
                    break;
                case Folk.Jellies:
                    Glow(one, s);
                    break;
                case Folk.Frog:
                    Leap(one, ms);
                    break;
                case Folk.Turtle:
                    Race(one, s);
                    break;
                case Folk.Bottle:
                case Folk.Present:
                    Catch(one);
                    break;
                case Folk.Snowman:
                    one.At = one.Home + new Vector2(MathF.Sin((float)(_life + one.Look) * 0.00024f) * 74f, MathF.Cos((float)_life * 0.0003f) * 12f);
                    if (one.Step == 0 && IsNear(one, 300f))
                    {
                        Next(one, 1);
                        Meet(one, 2);
                    }
                    break;
                case Folk.Crab:
                    one.At = one.Home + new Vector2(MathF.Sin((float)(_life + one.Look) * 0.0005f) * 26f, MathF.Cos((float)_life * 0.0007f) * 8f);
                    if (one.Step == 0 && IsNear(one, 270f))
                    {
                        Next(one, 1);
                        one.CheerAt = _life;
                        Say("clank", 1700, 0.35f);
                        Meet(one, 1);
                    }
                    break;
                case Folk.Captain:
                    Sail(one, s);
                    break;
                case Folk.Fish:
                    Jump(one, ms);
                    break;
                case Folk.Butterfly:
                    Flutter(one, s);
                    break;
                case Folk.Gull:
                    Land(one);
                    break;
                case Folk.Monster:
                    Rise(one, s);
                    break;
                case Folk.Comet:
                    if (Part(one, 1250) > 0.5f)
                        Meet(one, 1, 3200);
                    if (Part(one, 1250) >= 1f)
                        one.IsHere = false;
                    break;
                case Folk.Owl:
                    float t = Part(one, 5600), slow = t + 0.1f * MathF.Sin(t * MathF.Tau);
                    float tall = Game1.viewport.Height + 220f;
                    one.At = new Vector2(one.Home.X + MathF.Sin(t * 9f) * 22f, one.Home.Y + slow * tall);
                    if (t > 0.18f && one.Step == 0)
                    {
                        one.Step = 1;
                        Say("owl", 1200, 0.7f);
                    }
                    if (t > 0.46f)
                        Meet(one, 1);
                    if (t >= 1f)
                        one.IsHere = false;
                    break;
            }
        }
    }

    /// <summary>The ducks go round and round, until there is somebody to follow.</summary>
    private void Paddle(Wonder one, float s)
    {
        if (one.Step == 0 && IsNear(one, 290f))
        {
            Next(one, 1);
            Meet(one, 2);
            for (int i = 0; i < one.Each.Length; i++)
                DelayedAction.playSoundAfterDelay("Duck", 60 + i * 190);
        }
        for (int i = 0; i < one.Each.Length; i++)
        {
            Vector2 was = one.Each[i], to;
            if (one.Step == 0)
                to = one.Home + Around((float)_life * 0.0005f + i * 2.09f, 60f, 34f);
            else if (_mood != Mood.Rowing)
                to = RingSpot(0.60f + i * 0.055f, 336f, 214f);
            else if (Behind(126f + i * 56f) is { } spot && Behind(156f + i * 56f) is { } before)
            {
                // beside the flowers, not over them
                Vector2 way = spot - before, aside = way.LengthSquared() > 1f ? Vector2.Normalize(new Vector2(-way.Y, way.X)) * 72f : Vector2.Zero;
                to = _chart.IsSea(spot + aside) ? spot + aside : _chart.IsSea(spot - aside) ? spot - aside : spot;
            }
            else
                continue;
            float far = Vector2.Distance(was, to), pace = one.Step == 0 ? 36f : Math.Min(340f, far * 1.7f);
            if (far < 5f)
                continue;
            one.Each[i] = Swim(was, to, pace * s);
            if (pace > 16f)
                one.Sides[i] = SideOf(one.Each[i] - was, one.Sides[i]);
        }
        one.At = one.Each[0];
    }

    /// <summary>The jellies of the moon wake up when the boat comes, and go along with it for a while.</summary>
    private void Glow(Wonder one, float s)
    {
        if (one.Step == 0 && IsNear(one, 360f))
        {
            Next(one, 1);
            Meet(one, 1, 3400);
        }
        for (int i = 0; i < one.Each.Length; i++)
        {
            Vector2 to = one.Step == 0 ? one.Home + Around(i * 2.4f + (float)_life * 0.00012f, 40f + i * 17f, 24f + i * 10f)
                : _mood != Mood.Rowing ? RingSpot(i / 9f + 0.06f, 372f, 232f)
                : _at + Around(i * 2.4f + (float)_life * 0.0002f, 214f + i % 3 * 46f, 132f + i % 3 * 30f);
            // they swim with a push and a rest
            float beat = MathF.Max(0f, MathF.Sin((float)_life * 0.0038f + i * 1.3f));
            one.Each[i] = Swim(one.Each[i], to, (one.Step == 0 ? 24f : Math.Min(190f, 30f + Vector2.Distance(one.Each[i], to) * 0.7f)) * (0.35f + beat) * s);
        }
        if (one.Step == 0)
            one.At = one.Home;
        else
            one.At = one.Each[0];
    }

    /// <summary>The frog has never had a boat.</summary>
    private void Leap(Wonder one, double ms)
    {
        if (one.Step == 0)
        {
            if (Every(one, 4300, ms) && Vector2.Distance(one.At, _at) < 760f)
                Say("croak", 1200, 0.5f);
            if (!IsNear(one, 226f))
                return;
            Next(one, 1);
            one.Way = one.At;
            Say("croak", 1500, 0.9f);
        }
        else if (one.Step == 1)
        {
            float t = Part(one, 760);
            if (t < 0.28f)
                return;                                     // it thinks about it for a moment
            t = (t - 0.28f) / 0.72f;
            one.At = Vector2.Lerp(one.Way, _at + BoatInk.Bow(_side), t);
            one.High = MathF.Sin(t * MathF.PI) * 118f;
            if (t < 1f)
                return;
            Next(one, 2);
            one.High = 0f;
            Say("woodyStep", 1500, 0.8f);
            LittleThings.Let(Place, LittleThings.Make(Little.Ring, _at, Color.White * 0.8f, 1.3f, depth: 0.0001f));
            Meet(one, 2);
        }
        else
        {
            one.At = _at + BoatInk.Bow(_side) + new Vector2(0f, Bob);
            if (Every(one, 9100, ms))
                Say("croak", 1300, 0.35f);
        }
    }

    /// <summary>The turtle swims ahead, as if somebody had said that this was a race. When it has won, it goes home.</summary>
    private void Race(Wonder one, float s)
    {
        Vector2 was = one.At, to;
        float pace;
        if (one.Step == 0)
        {
            to = one.Home + Around((float)(_life + one.Look) * 0.0004f, 78f, 40f);
            pace = 32f;
            if (IsNear(one, 280f))
            {
                Next(one, 1);
                Meet(one, 2);
            }
        }
        else
        {
            Vector2 way = _speed.Length() > 30f ? Vector2.Normalize(_speed) : _side switch { 0 => new Vector2(0f, -1f), 1 => new Vector2(1f, 0f), 2 => new Vector2(0f, 1f), _ => new Vector2(-1f, 0f) };
            to = _at + way * new Vector2(330f, 236f);
            pace = Math.Clamp(Vector2.Distance(was, to) * 1.5f, 50f, 400f);
            if (one.Step == 1 && (_life - one.StepAt > 12000 || _mood != Mood.Rowing))
            {
                Next(one, 2);
                Say("quickSlosh", 1300, 0.5f);
                LittleThings.Let(Place, LittleThings.Make(Little.Ring, one.At, Color.White, 1.3f, depth: 0.0001f));
            }
            if (one.Step == 2 && Part(one, 900) >= 1f)
                one.IsHere = false;
        }
        one.At = Swim(was, to, pace * s);
        one.Side = SideOf(one.At - was, one.Side);
    }

    /// <summary>What floats and can be picked up: the farmer holds it over their head, as the farmers do.</summary>
    private void Catch(Wonder one)
    {
        Vector2 over = MyHead - new Vector2(0f, one.Folk == Folk.Present ? 34f : 28f);
        if (one.Step == 0)
        {
            one.At = one.Home + new Vector2(MathF.Sin((float)(_life + one.Look) * 0.0008f) * 14f, MathF.Cos((float)_life * 0.0011f) * 6f);
            if (!IsNear(one, 196f))
                return;
            Next(one, 1);
            one.Way = one.At;
            Say("pullItemFromWater", 1200, 0.8f);
            LittleThings.Let(Place, LittleThings.Make(Little.Ring, one.At, Color.White, 1.2f, depth: 0.0001f));
        }
        else if (one.Step == 1)
        {
            float t = Part(one, 560);
            one.At = Vector2.Lerp(one.Way, over, t);
            one.High = MathF.Sin(t * MathF.PI) * 84f;
            if (t < 1f)
                return;
            Next(one, 2);
            one.High = 0f;
            _holdsUntil = _life + 1700;
            LittleThings.Sparkles(Place, over, 8, new Color(255, 236, 160), 44f);
            if (one.Folk == Folk.Present)
            {
                Say("give_gift", 1200, 0.9f);
                NpcActionExecutor.GiveItemToFarmerDirectly(Me, ItemRegistry.Create("(O)395"));
                Meet(one, 1, 3600);
            }
            else
            {
                Say("dwop", 1500, 0.8f);
                Meet(one, 3, 4000);
            }
        }
        else
        {
            one.At = over;
            if (Part(one, 1900) >= 1f)
                one.IsHere = false;
        }
    }

    /// <summary>The captain goes from one shore to the other, and salutes whoever they pass.</summary>
    private void Sail(Wonder one, float s)
    {
        if (one.Step == 1)
        {
            if (Part(one, 2100) >= 1f)
                Next(one, 2);
            return;
        }
        if (!_chart.IsSea(one.At + new Vector2(one.Way.X * 76f, 0f)) || (one.At.X - one.Home.X) * one.Way.X > 400f)
            one.Way.X = -one.Way.X;
        if (_chart.IsSea(one.At + new Vector2(one.Way.X * 60f, 0f)))
            one.At.X += one.Way.X * 34f * s;
        if (one.Step != 0 || !IsNear(one, 300f))
            return;
        Next(one, 1);
        Meet(one, 2);
        Answer();
    }

    /// <summary>A bell that is much smaller answers the one of the boat.</summary>
    private static void Answer() => DelayedAction.functionAfterDelay(static () => Say(PriceCounter.DingCue, 2100, 0.4f), 420);

    private void Jump(Wonder one, double ms)
    {
        double since = _life - one.StepAt;
        for (int i = 0; i < one.Each.Length; i++)
        {
            double from = i * LeapEvery, to = from + LeapMs;
            if (since >= from && since - ms < from)
            {
                LittleThings.Splash(Place, one.Each[i], 3f);
                Say("dropItemInWater", 1500 + i * 120, 0.6f);
            }
            if (since >= to && since - ms < to)
            {
                LittleThings.Splash(Place, one.To[i], 3f);
                Say("dropItemInWater", 1100 + i * 120, 0.5f);
            }
        }
        if (since >= LeapEvery + LeapMs * 0.6)
            Meet(one, 2);
        if (since >= LeapEvery * 2 + LeapMs + 100)
            one.IsHere = false;
    }

    /// <summary>The butterfly is tired, and there is nothing else to land on in the middle of the water.</summary>
    private void Flutter(Wonder one, float s)
    {
        Vector2 head = MyHead + new Vector2(0f, 2f);
        var wander = new Vector2(MathF.Sin((float)_life * 0.0052f) * 48f, MathF.Cos((float)_life * 0.0079f) * 34f);
        if (one.Step == 0)
        {
            float t = Part(one, 3900), smooth = t * t * (3f - 2f * t);
            one.At = Vector2.Lerp(one.Home, head, smooth) + wander * MathF.Min(1f, (1f - t) * 3f);
            if (t < 1f)
                return;
            Next(one, 1);
            Meet(one, 1, 3000);
        }
        else if (one.Step == 1)
        {
            one.At = head;
            if (Part(one, 11000) < 1f && _mood == Mood.Rowing && _life > _holdsUntil && one.CheerAt < one.StepAt)
                return;
            Next(one, 2);
            one.Way = one.At;
        }
        else
        {
            float t = Part(one, 4600);
            one.At = one.Way + new Vector2(one.Side == 1 ? 520f : -520f, -430f) * (t * t) + wander * MathF.Min(1f, t * 3f);
            if (t >= 1f)
                one.IsHere = false;
        }
        _ = s;
    }

    /// <summary>The gull looks for a place to rest, and the bow is the best seat.</summary>
    private void Land(Wonder one)
    {
        Vector2 bow = _at + BoatInk.Bow(_side) + new Vector2(0f, Bob);
        if (one.Step > 0)
        {
            one.At = bow;
            return;
        }
        float t = Part(one, 2800), smooth = 1f - (1f - t) * (1f - t);
        one.At = Vector2.Lerp(one.Home, bow, smooth);
        one.High = 210f * (1f - smooth);
        if (t < 1f)
            return;
        Next(one, 1);
        one.High = 0f;
        Say("woodyStep", 1400, 0.6f);
        Say("seagulls", 1200, 0.45f);
        Meet(one, 1);
    }

    /// <summary>First some foam, then something green, and then two eyes. It is very shy.</summary>
    private void Rise(Wonder one, float s)
    {
        double since = _life - one.StepAt;
        if (one.Step == 0)
        {
            if (since > 900 && since - s * 1000 <= 900)
                Say("pullItemFromWater", 700, 0.9f);
            if (since > 1500 && !one.IsMet)
            {
                Meet(one, 2, 3000);
                Who.doEmote(16);
            }
            if (since > 1400 && _chart.IsSea(one.At + new Vector2(one.Way.X * 60f, 0f)))
                one.At.X += one.Way.X * 26f * s;
            if (since > 6200 || since > 1700 && Vector2.Distance(one.At, _at) < 190f || one.CheerAt > one.StepAt + 1500)
            {
                Next(one, 1);
                Say("dropItemInWater", 700, 0.8f);
            }
        }
        else if (since > 760)
        {
            LittleThings.Let(Place, LittleThings.Make(Little.Ring, one.At, Color.White, 1.6f, depth: 0.0001f));
            one.IsHere = false;
        }
    }

    // ------------------------------------------------------------------ saying hello
    private void Cheer(Wonder one)
    {
        if (!one.IsHere || _life - one.CheerAt < 700)
            return;
        one.CheerAt = _life;
        switch (one.Folk)
        {
            case Folk.Ducks:
                DelayedAction.playSoundAfterDelay("Duck", 320);
                break;
            case Folk.Frog:
                DelayedAction.playSoundAfterDelay("croak", 380);
                break;
            case Folk.Gull:
                DelayedAction.functionAfterDelay(static () => Say("seagulls", 1300, 0.4f), 300);
                break;
            case Folk.Captain:
                Answer();
                break;
        }
    }

    private float HopOf(Wonder one)
    {
        double since = _life - one.CheerAt - 300;
        return since is >= 0 and < 480 ? MathF.Abs(MathF.Sin((float)since * 0.0131f)) * 14f * (1f - (float)since / 480f) : 0f;
    }

    // ------------------------------------------------------------------ how they are seen
    private const string Critters = "TileSheets\\critters", Fair = "Maps\\Festivals";

    private static Texture2D Of(string asset) => Game1.content.Load<Texture2D>(asset);

    private static readonly Rectangle[] Snowmen = { new(64, 400, 16, 32), new(80, 400, 16, 32), new(112, 400, 16, 32) };

    /// <summary>Their heads: whole, they would not fit on the board.</summary>
    private static readonly Rectangle[] SnowHeads = { new(64, 400, 16, 19), new(80, 403, 16, 18), new(112, 407, 16, 18) };
    private static readonly Point[] Butterflies = { new(128, 96), new(192, 96), new(256, 96), new(128, 112), new(192, 112), new(256, 112) };

    /// <summary>The fish that jump: where they are in the sheet of the aquarium.</summary>
    private static readonly int[] River = { 7, 2, 9 }, Sea = { 85, 15, 97 };

    /// <summary>One picture of the game by the middle of its lower edge.</summary>
    private static void Stand(SpriteBatch b, Texture2D sheet, Rectangle piece, Vector2 foot, float depth, bool flip = false, float strength = 1f) =>
        b.Draw(sheet, GameBoard.Snap(foot - new Vector2(piece.Width * 2f, piece.Height * 4f)), piece, Color.White * strength, 0f, Vector2.Zero, 4f, flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, depth);

    /// <summary>Two short lines of foam where something comes out of the water.</summary>
    private void Lap(SpriteBatch b, Vector2 foot, float half, float depth)
    {
        int beat = (int)(_life / 340 + foot.X) & 1;
        Color tone = Color.White * 0.5f;
        b.Draw(Game1.staminaRect, new Rectangle((int)(foot.X - half) / 2 * 2 - beat * 4, (int)foot.Y / 2 * 2, 16, 4), null, tone, 0f, Vector2.Zero, SpriteEffects.None, depth);
        b.Draw(Game1.staminaRect, new Rectangle((int)(foot.X + half) / 2 * 2 - 16 + beat * 4, (int)foot.Y / 2 * 2, 16, 4), null, tone, 0f, Vector2.Zero, SpriteEffects.None, depth);
    }

    private void DrawFolk(SpriteBatch b)
    {
        foreach (Wonder one in _wonders)
        {
            Vector2 at = Local(one.At);
            float depth = DepthOf(one.At.Y), hop = HopOf(one), bob = MathF.Round(MathF.Sin((float)(_life + one.Look) * 0.0024f) * 3f);
            if (one.Folk == Folk.Frog)
                BoatInk.Piece(b, BoatInk.Pad, Local(one.Home) + new Vector2(0f, 4f), Color.White, 4f, 0f, 0.0000036f);
            if (!one.IsHere)
                continue;
            switch (one.Folk)
            {
                case Folk.Ducks:
                    for (int i = 0; i < one.Each.Length; i++)
                    {
                        int row = one.Sides[i] switch { 0 => 144, 1 => 128, 2 => 112, _ => 160 };
                        Vector2 foot = Local(one.Each[i]) + new Vector2(0f, 10f + MathF.Round(MathF.Sin((float)_life * 0.004f + i * 2f) * 2f) - (i == 0 ? hop : HopOf(one) * 0.8f));
                        Stand(b, Of("Animals\\Duck"), new Rectangle((int)(_life / 190 + i) % 4 * 16, row, 16, 16), foot, DepthOf(one.Each[i].Y));
                        Lap(b, foot - new Vector2(0f, 2f), 36f, DepthOf(one.Each[i].Y, 0.2f));
                    }
                    break;
                case Folk.Jellies:
                    for (int i = 0; i < one.Each.Length; i++)
                    {
                        int step = (int)(_life / 210 + i * 1.7f) % 4, frame = step == 3 ? 1 : step;
                        b.Draw(Of(Fair), GameBoard.Snap(Local(one.Each[i]) - new Vector2(32f, 32f)), new Rectangle(256 + frame * 16, i % 3 == 2 ? 32 : 16, 16, 16), Color.White * 0.9f, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.0000036f + i * 0.00000002f);
                    }
                    break;
                case Folk.Frog:
                {
                    double own = _life + one.Look;
                    bool croaks = own % (one.Step == 2 ? 9100 : 4300) < 620 || _life - one.CheerAt is > 300 and < 900, flies = one.Step == 1 && Part(one, 760) >= 0.28f;
                    Rectangle piece = flies ? BoatInk.FrogLeaps : BoatInk.Frog(croaks ? 2 : own % 3700 < 150 ? 1 : 0);
                    // before the leap it makes itself small
                    float low = one.Step == 1 && !flies ? 4f : 0f, sits = one.Step == 2 ? _side == 2 ? -2f : 2f : 6f;
                    float over = one.Step == 2 ? BoatInk.BowDepth(_at.Y, _side) : one.Step == 1 ? DepthOf(Math.Max(one.At.Y, _at.Y) + 130f) : depth;
                    Stand(b, BoatInk.Sheet, piece, at + new Vector2(0f, sits + low - one.High - hop), over, flies && _at.X < one.Way.X);
                    break;
                }
                case Folk.Turtle:
                {
                    int row = one.Side switch { 0 => 64, 1 => 32, 2 => 0, _ => 96 };
                    float gone = one.Step == 2 ? Part(one, 900) : 0f;
                    Stand(b, Of("Animals\\turtle"), new Rectangle((int)(_life / (one.Step == 0 ? 260 : 130)) % 4 * 32, row, 32, 32), at + new Vector2(0f, 34f + gone * 18f), depth, false, 1f - gone);
                    break;
                }
                case Folk.Bottle:
                    BoatInk.Piece(b, BoatInk.Bottle, at + new Vector2(0f, (one.Step == 0 ? bob : 0f) - one.High), Color.White, 4f, one.Step == 0 ? MathF.Sin((float)_life * 0.0019f) * 0.22f : one.Step == 1 ? Part(one, 560) * MathF.Tau : 0f, one.Step == 0 ? depth : 0.98f);
                    if (one.Step == 0)
                        Lap(b, at + new Vector2(0f, 16f), 40f, DepthOf(one.At.Y, 0.2f));
                    break;
                case Folk.Present:
                    b.Draw(Game1.mouseCursors, GameBoard.Snap(at + new Vector2(0f, (one.Step == 0 ? bob : 0f) - one.High)), new Rectangle(229, 410, 14, 14), Color.White, one.Step == 0 ? MathF.Sin((float)_life * 0.0017f) * 0.12f : 0f, new Vector2(7f), 4f, SpriteEffects.None, one.Step == 0 ? depth : 0.98f);
                    if (one.Step == 0)
                        Lap(b, at + new Vector2(0f, 22f), 40f, DepthOf(one.At.Y, 0.2f));
                    break;
                case Folk.Snowman:
                    BoatInk.Piece(b, BoatInk.Floe, at + new Vector2(0f, bob), Color.White, 4f, 0f, DepthOf(one.At.Y, -2f));
                    Stand(b, Of(Fair), Snowmen[one.Look % Snowmen.Length], at + new Vector2(0f, 10f + bob - hop), depth);
                    Lap(b, at + new Vector2(0f, 30f + bob), 66f, DepthOf(one.At.Y, 0.2f));
                    break;
                case Folk.Captain:
                    BoatInk.Piece(b, BoatInk.Mouse(one.Step == 1 || _life - one.CheerAt < 1500), at + new Vector2(0f, bob - 30f), Color.White, 4f, MathF.Sin((float)_life * 0.0016f) * 0.05f, depth, one.Way.X > 0f);
                    Lap(b, at + new Vector2(0f, 12f + bob), 44f, DepthOf(one.At.Y, 0.2f));
                    break;
                case Folk.Crab:
                {
                    bool raised = _life - one.CheerAt < 2600 || (_life + one.Look) % 5200 < 900;
                    BoatInk.Piece(b, BoatInk.Plank, at + new Vector2(0f, bob), Color.White, 4f, 0f, DepthOf(one.At.Y, -2f));
                    Stand(b, Of(Critters), new Rectangle((int)(_life / 170) % 3 * 18, raised ? 272 : 290, 18, 18), at + new Vector2(0f, 4f + bob - hop), depth);
                    Lap(b, at + new Vector2(0f, 20f + bob), 66f, DepthOf(one.At.Y, 0.2f));
                    break;
                }
                case Folk.Fish:
                    DrawLeap(b, one);
                    break;
                case Folk.Butterfly:
                {
                    bool rests = one.Step == 1;
                    int beat = rests ? (int)(_life / 240) % 12 : (int)(_life / 80) % 6, frame = beat < 4 ? beat : beat < 6 ? 6 - beat : 3;
                    Point first = Butterflies[one.Look % Butterflies.Length];
                    b.Draw(Of(Critters), GameBoard.Snap(at), new Rectangle(first.X + frame * 16, first.Y, 16, 16), Color.White, 0f, new Vector2(8f), 4f, SpriteEffects.None, 0.99f);
                    break;
                }
                case Folk.Gull:
                {
                    bool flies = one.Step == 0;
                    int look = (int)(_life / 420) % 26, frame = flies || _life - one.CheerAt < 800 ? -1 : look switch { 3 => 1, 9 => 2, 10 => 3, 11 => 2, 17 => 7, 18 => 8, _ => 0 };
                    Rectangle piece = frame < 0 ? new Rectangle((int)(_life / 105) % 4 * 32, 32, 32, 32) : new Rectangle(frame * 32, 0, 32, 32);
                    if (flies)
                        Shadow(b, one.At + new Vector2(0f, 60f), 3f, 0.4f);
                    // it looks to the left in its pictures
                    Stand(b, Of(Critters), piece, at + new Vector2(0f, 14f - one.High - hop), flies ? 0.99f : BoatInk.BowDepth(_at.Y, _side), flies ? one.Side == 1 : _side is 1 or 0);
                    break;
                }
                case Folk.Monster:
                {
                    double since = _life - one.StepAt;
                    int picture = one.Step == 0 ? since < 520 ? 0 : since < 960 ? 1 : (int)(since / 420) % 2 + 2 : since < 260 ? 2 : since < 500 ? 1 : 0;
                    Stand(b, Of("LooseSprites\\SeaMonster"), new Rectangle(picture * 16, 0, 16, 16), at + new Vector2(0f, 24f), depth, one.Way.X < 0f);
                    break;
                }
                case Folk.Owl:
                    Shadow(b, one.At + new Vector2(0f, 150f), 4f, 0.35f);
                    b.Draw(Of(Critters), GameBoard.Snap(at), new Rectangle(96 + (int)(_life / 130) % 4 * 32, 256, 32, 32), Color.White, 0f, new Vector2(16f), 4f, SpriteEffects.None, 0.995f);
                    break;
            }
        }
    }

    private void DrawLeap(SpriteBatch b, Wonder one)
    {
        int[] school = BoatWater.IsSalty(Place) ? Sea : River;
        for (int i = 0; i < one.Each.Length; i++)
        {
            float t = (float)((_life - one.StepAt - i * LeapEvery) / LeapMs);
            if (t is <= 0f or >= 1f)
                continue;
            const float height = 168f;
            Vector2 way = one.To[i] - one.Each[i], ground = one.Each[i] + way * t, at = Local(ground) - new Vector2(0f, MathF.Sin(t * MathF.PI) * height);
            float x = way.X, y = way.Y - MathF.Cos(t * MathF.PI) * MathF.PI * height;
            bool left = x < 0f;
            float turn = left ? MathF.Atan2(-y, -x) : MathF.Atan2(y, x);
            int cell = school[i % school.Length];
            Shadow(b, ground, 2.4f, 0.35f);
            b.Draw(Of("LooseSprites\\AquariumFish"), GameBoard.Snap(at), new Rectangle(cell % 20 * 24, cell / 20 * 24, 24, 24), Color.White, turn, new Vector2(12f), 4f, left ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0.98f);
        }
    }

    /// <summary>What each of them leaves on the board once they have been met. Before that, only its shadow is there.</summary>
    private static (Texture2D Sheet, Rectangle Piece) StickerOf(Wonder one) => one.Folk switch
    {
        Folk.Ducks => (Of("Animals\\Duck"), new Rectangle(0, 129, 16, 15)),
        Folk.Frog => (BoatInk.Sheet, BoatInk.Frog(0)),
        Folk.Turtle => (Of("Animals\\turtle"), new Rectangle(5, 47, 23, 16)),
        Folk.Bottle => (BoatInk.Sheet, BoatInk.Bottle),
        Folk.Snowman => (Of(Fair), SnowHeads[one.Look % SnowHeads.Length]),
        Folk.Present => (Game1.mouseCursors, new Rectangle(229, 410, 14, 14)),
        Folk.Captain => (BoatInk.Sheet, BoatInk.Mouse(false)),
        Folk.Crab => (Of(Critters), new Rectangle(0, 273, 18, 17)),
        Folk.Jellies => (Of(Fair), new Rectangle(256, 16, 16, 16)),
        Folk.Fish => (Of("LooseSprites\\AquariumFish"), new Rectangle(218, 8, 19, 10)),
        Folk.Butterfly => (Of(Critters), new Rectangle(Butterflies[one.Look % Butterflies.Length].X + 2, Butterflies[one.Look % Butterflies.Length].Y + 5, 13, 8)),
        Folk.Gull => (Of(Critters), new Rectangle(5, 14, 22, 17)),
        Folk.Monster => (Of("LooseSprites\\SeaMonster"), new Rectangle(32, 1, 16, 14)),
        Folk.Owl => (Of(Critters), new Rectangle(128, 263, 32, 21)),
        _ => (Game1.mouseCursors, new Rectangle(346, 392, 8, 8))
    };
}
