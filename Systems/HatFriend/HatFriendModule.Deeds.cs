using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.HatFriend.Feasts;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>What she does all day long. Each thing is written from beginning to end, as if it were a very small play.</summary>
internal static partial class HatFriendModule
{
    // ------------------------------------------------------------------ moving
    private static float Soft(float t) => t * t * (3f - 2f * t);

    private static float Along(Here here, double born, double lasts) => (float)Math.Clamp((here.Clock - born) / lasts, 0, 1);

    /// <summary>She flies to a point, slowly at the beginning and at the end, and leans to where she goes.</summary>
    private static IEnumerator Fly(Here here, Vector2 to, float height = 26f, float pace = 3.6f, bool keepsFace = false)
    {
        HatBody one = here.Body!;
        Vector2 from = one.Ground;
        to = Inside(one.currentLocation, to);
        float low = one.Height, far = Vector2.Distance(from, to) + Math.Abs(height - low);
        if (far < 3f)
            yield break;
        double born = here.Clock, lasts = Math.Max(300, far / pace * 16.7);
        float lean = Math.Clamp((to.X - from.X) / 420f, -1f, 1f) * 0.2f;
        if (!keepsFace)
            one.Look.Eyes = Math.Abs(to.X - from.X) < 30f ? "open" : to.X > from.X ? "right" : "left";
        while (true)
        {
            float t = Along(here, born, lasts), soft = Soft(t);
            one.Ground = Vector2.Lerp(from, to, soft);
            one.Height = MathHelper.Lerp(low, height, soft) + MathF.Sin(t * MathF.PI) * Math.Min(46f, far * 0.08f);
            one.Turn = MathF.Sin(t * MathF.PI) * lean;
            if (t >= 1f)
                break;
            yield return null;
        }
        one.Turn = 0f;
        if (!keepsFace)
            one.Look.Eyes = "open";
    }

    /// <summary>Down to the ground, with a little bounce.</summary>
    private static IEnumerator Land(Here here)
    {
        HatBody one = here.Body!;
        while (one.Height > 0.5f)
        {
            one.Height = Math.Max(0f, one.Height - Math.Max(1.2f, one.Height * 0.09f));
            yield return null;
        }
        one.Height = 0f;
        yield return Squeeze(here, 1.12f, 0.86f);
    }

    /// <summary>She is squashed for a moment and goes back to how she was, like a cushion.</summary>
    private static IEnumerator Squeeze(Here here, float wide, float tall, double ms = 260)
    {
        HatBody one = here.Body!;
        double born = here.Clock;
        for (float t = 0f; t < 1f; t = Along(here, born, ms))
        {
            float how = MathF.Cos(t * MathF.PI * 1.5f) * (1f - t);
            one.Press = new Vector2(1f + (wide - 1f) * how, 1f + (tall - 1f) * how);
            yield return null;
        }
        one.Press = Vector2.One;
    }

    private static IEnumerator Hop(Here here, int times = 1, float high = 34f, Vector2? to = null)
    {
        HatBody one = here.Body!;
        float low = one.Height;
        Vector2 from = one.Ground, goal = to ?? from;
        for (int i = 0; i < times; i++)
        {
            double born = here.Clock;
            for (float t = 0f; t < 1f; t = Along(here, born, 300))
            {
                one.Height = low + MathF.Sin(t * MathF.PI) * high;
                one.Ground = Vector2.Lerp(from, goal, (i + t) / times);
                one.Look.Boots = t is > 0.15f and < 0.85f ? 3 : 0;
                yield return null;
            }
            (one.Height, one.Look.Boots) = (low, 0);
            Sound("dwop", one, 0.35f);
            yield return Squeeze(here, 1.1f, 0.88f, 150);
        }
        one.Ground = goal;
    }

    /// <summary>One step towards a point, on foot; where there is something in the way she goes over it.</summary>
    /// <returns>Whether she is moving.</returns>
    private static bool Step(Here here, Vector2 goal, float most)
    {
        HatBody one = here.Body!;
        Vector2 rest = goal - one.Ground;
        float far = rest.Length();
        bool goes = far > 14f;
        if (goes)
            one.Ground += rest / far * Math.Min(most, Math.Max(1f, far * 0.05f));
        bool isFree = Childhood.KidPuppet.IsFree(one.currentLocation, new Point((int)(one.Ground.X / 64f), (int)((one.Ground.Y - 8f) / 64f)));
        float wanted = isFree ? goes ? MathF.Abs(MathF.Sin((float)here.Clock / 95f)) * 7f : 0f : 58f;
        one.Height += Math.Clamp(wanted - one.Height, -3.4f, 3.4f);
        one.Look.Boots = goes && isFree ? 1 + (int)(here.Clock / 120) % 2 : 0;
        if (goes && Math.Abs(rest.X) > 24f)
            one.Look.Eyes = rest.X > 0f ? "right" : "left";
        else if (!goes)
            one.Look.Eyes = "open";
        return goes;
    }

    // ------------------------------------------------------------------ what comes next
    private static void Next(Here here)
    {
        HatBody one = here.Body!;
        switch (here.Role)
        {
            case Where.Nowhere:
                Drop(here);
                return;
            case Where.Along:
                Begin(here, "along", GoAlong(here));
                return;
            case Where.Door:
                return;
        }
        // the great days of the real calendar go first
        if (here.Role == Where.Farm && News(here) is { } news)
        {
            Begin(here, "feast", news);
            return;
        }
        // between two ideas she only floats around for a while
        if (here.Doing is not ("rest" or "home" or "out" or "morning") && !IsBedtime(here))
        {
            Begin(here, "rest", Rest(here, Any(9000f, 22000f)));
            return;
        }
        if (IsBedtime(here) && RoofOf(one.currentLocation) != null)
        {
            Begin(here, "sleep", SleepOnRoof(here));
            return;
        }
        // in town she says hello to whoever comes close; and when nobody is around to see her, her ideas can wait
        if (MayGreet(here, one))
        {
            Begin(here, "out", ShowUp(here));
            return;
        }
        if (!HasAudience(one))
        {
            Begin(here, "rest", Rest(here, Any(4000f, 8000f)));
            return;
        }
        (string what, IEnumerator show)? chosen = Choose(here, one);
        if (chosen is not { } idea)
        {
            Begin(here, "rest", Rest(here, Any(14000f, 34000f)));
            return;
        }
        here.Lately.Enqueue(idea.what);
        while (here.Lately.Count > 2)
            here.Lately.Dequeue();
        here.Times[idea.what] = here.Times.GetValueOrDefault(idea.what) + 1;
        Begin(here, idea.what, idea.show);
    }

    // ------------------------------------------------------------------ a few things a day
    /// <summary>How many of her silly things fit in one day. She has more than twenty, and there is always another day.</summary>
    private static int MostTricks => Config.TogetherOptions.Current.Chatter switch { Config.TogetherOptions.TalkLots => 7, Config.TogetherOptions.TalkLittle or Config.TogetherOptions.TalkOff => 3, _ => 5 };

    /// <summary>They are spread from the morning to the night, with some calm between one and the next.</summary>
    private static bool MayPlay(Here here)
    {
        int soFar = 1 + Math.Max(0, Game1.timeOfDay - 700) * MostTricks / 1700;
        return here.Tricks < Math.Min(MostTricks, soFar) && here.Clock - here.TrickAt > 70000 * TalkAmount.GapFactor;
    }

    /// <summary>What she has not done for a long time comes first, and what was seen yesterday has to wait.</summary>
    private static int Freshness(Here here, string what)
    {
        int days = here.Home.Did.TryGetValue(what, out int last) ? HatHome.Today - last : 99;
        // the rain does not come often, so the umbrella does not have to wait for so long
        return days < (what == "umbrella" ? 1 : 3) ? 0 : days < 7 ? 1 : 3;
    }

    private static void Played(Here here, string what)
    {
        here.Tricks++;
        here.TrickAt = here.Clock;
        here.Home.Did[what] = HatHome.Today;
    }

    private static bool IsBedtime(Here here) => here.Role == Where.Farm && Game1.timeOfDay >= 2200;

    /// <summary>All that she could do now and here, and how much she feels like it.</summary>
    private static (string, IEnumerator)? Choose(Here here, HatBody one)
    {
        GameLocation place = one.currentLocation;
        Farmer me = Game1.player;
        Vector2 near = Feet(me);
        bool isHome = here.Role == Where.Farm, isOutside = place.IsOutdoors, isWet = isOutside && place.IsRainingHere(), isWhite = isOutside && (place.IsSnowingHere() || place.GetSeason() == Season.Winter);
        bool isNight = Game1.timeOfDay >= 1930, isSunny = isOutside && !isWet && !isWhite && !isNight, isStill = here.Clock - here.StillFrom > 26000;
        bool talks = here.Clock - here.SpokeAt > 26000 * TalkAmount.GapFactor && !TalkAmount.IsSilent && !HasEnemies(place);
        bool plays = MayPlay(here);
        var ideas = new List<(string What, int Weight, Func<IEnumerator?> Show)>();
        var tricks = new HashSet<string>(StringComparer.Ordinal);
        // the quiet things of any day
        void Calm(string what, int weight, int most, Func<IEnumerator?> show, bool isPossible = true)
        {
            if (isPossible && !here.Lately.Contains(what) && here.Times.GetValueOrDefault(what) < most)
                ideas.Add((what, weight, show));
        }
        // the silly ones, that are few and different every day
        void Add(string what, int weight, Func<IEnumerator?> show, bool isPossible = true)
        {
            int fresh = isPossible && plays ? Freshness(here, what) : 0;
            if (fresh > 0 && tricks.Add(what))
                ideas.Add((what, weight * fresh, show));
        }

        Calm("sit", 90, 4, () => SitTogether(here), isStill && !IsBusy(me) && Vector2.Distance(one.Ground, near) < 460f);
        Calm("glide", 12, 2, () => Glide(here), !isWet);
        Calm("rest", 26, 99, () => Rest(here, Any(14000f, 34000f)));
        Add("nap", 5, () => Nap(here), isSunny);
        Add("visit", 10, () => Visit(here), !isWet && !isNight);
        Add("water", 10, () => Water(here), isHome && !isWet && !isNight && !isWhite);
        Add("shape", 11, () => Change(here), talks && !isWet);
        Add("mirror", 6, () => Mirror(here), !isWet);
        Add("butterfly", 6, () => WithButterfly(here), isSunny && place.GetSeason() is Season.Spring or Season.Summer);
        Add("sneeze", 6, () => Sneeze(here), talks && isOutside);
        Add("dance", 7, () => Dance(here));
        Add("hat", 8, () => ChaseHat(here), talks && isOutside);
        Add("umbrella", 26, () => UnderUmbrella(here), isWet);
        Add("snow", 16, () => Snowball(here), isWhite && !isWet);
        Add("stars", 22, () => CountStars(here), isNight && isOutside && !isWet);
        Add("scarecrow", 6, () => WithScarecrow(here), isHome && !isNight);
        Add("mailbox", 5, () => AtMailbox(here), isHome);
        Add("hide", 8, () => Hide(here), talks && isOutside && !isNight);
        Add("shadow", 5, () => ChaseShadow(here), isSunny);
        Add("book", 7, () => Read(here), !isWet && !isNight);
        Add("flip", 7, () => Flip(here), !isWet);
        Add("hiccup", 6, () => Hiccup(here), talks);
        Add("sun", 10, () => Sunbathe(here), isSunny && place.GetSeason() == Season.Summer && Game1.timeOfDay is >= 1000 and < 1700);
        Add("gift", 9, () => BringGift(here), isHome && talks && !isNight && here.Home.GiftOn < HatHome.Today - 4 && HatHome.Today > here.Home.Since + 1);
        Calm("chat", 70, 2, () => ChatWithSomebody(here), here.Role == Where.Out && talks);
        // she also has things of her own to do, and the player some peace
        Calm("away", TogetherOptionsQuiet ? 60 : 9, 2, () => FlyOff(here), isHome && !isStill);

        while (ideas.Count > 0)
        {
            int roll = Game1.random.Next(ideas.Sum(static idea => idea.Weight)), which = 0;
            while (roll >= ideas[which].Weight)
                roll -= ideas[which++].Weight;
            if (ideas[which].Show() is { } show)
            {
                if (tricks.Contains(ideas[which].What))
                    Played(here, ideas[which].What);
                return (ideas[which].What, show);
            }
            ideas.RemoveAt(which);
        }
        return null;
    }

    private static bool TogetherOptionsQuiet => Config.TogetherOptions.Current.Chatter is Config.TogetherOptions.TalkLittle or Config.TogetherOptions.TalkOff;

    /// <summary>For the tests, and for whoever wants to see something in particular.</summary>
    private static IEnumerator? Named(Here here, string what) => what switch
    {
        "sit" => SitTogether(here), "glide" => Glide(here), "nap" => Nap(here), "visit" => Visit(here), "water" => Water(here), "shape" => Change(here), "mirror" => Mirror(here),
        "butterfly" => WithButterfly(here), "sneeze" => Sneeze(here), "dance" => Dance(here), "hat" => ChaseHat(here), "umbrella" => UnderUmbrella(here), "snow" => Snowball(here), "stars" => CountStars(here),
        "scarecrow" => WithScarecrow(here), "mailbox" => AtMailbox(here), "hide" => Hide(here), "shadow" => ChaseShadow(here), "book" => Read(here), "flip" => Flip(here), "hiccup" => Hiccup(here), "sun" => Sunbathe(here),
        "gift" => BringGift(here), "chat" => ChatWithSomebody(here), "away" => FlyOff(here), "sleep" => SleepOnRoof(here), "rest" => Rest(here, 20000), "morning" => ComeOut(here), _ => null
    };

    // ------------------------------------------------------------------ between two ideas
    private static IEnumerator Rest(Here here, double ms)
    {
        HatBody one = here.Body!;
        Vector2 me = Feet(Game1.player);
        float far = Vector2.Distance(one.Ground, Middle(here));
        if (far > (CornerWide + 1.6f) * 64f)
            yield return Fly(here, SpotFor(here, 3.4f, 6.5f), 26f, far > 900f ? 7f : 3.8f);
        else if (Math.Abs(one.Height - 26f) > 2f)
            yield return Fly(here, one.Ground, 26f, 2.4f);
        here.CanMuse = true;
        double until = here.Clock + ms, looks = 0;
        while (here.Clock < until)
        {
            me = Feet(Game1.player);
            Vector2 aside = one.Ground - me;
            if (IsBedtime(here) || MayGreet(here, one))
                break;
            // whoever comes too close pushes her away a little, like a balloon
            if (aside.Length() < 96f)
                one.Ground = Inside(one.currentLocation, one.Ground + (aside.LengthSquared() < 1f ? new Vector2(2f, 0f) : Vector2.Normalize(aside) * 2.6f));
            if (here.Clock > looks && !one.IsTalking)
            {
                looks = here.Clock + Any(1300f, 3200f);
                one.Look.Mouth = Game1.random.Next(6) == 0 ? "side" : "smile";
                LookAround(one, me);
            }
            Wave(here, one, aside.Length());
            yield return null;
        }
        here.CanMuse = false;
        one.Look.Arms = null;
        one.Look.Wear("open", "smile");
    }

    /// <summary>She looks at whoever is close by, and at her own things when nobody is.</summary>
    private static void LookAround(HatBody one, Vector2 me)
    {
        if (Vector2.Distance(one.Ground, me) > 420f || Game1.random.Next(3) == 0)
            one.Look.Eyes = new[] { "left", "right", "up", "down", "happy" }[Game1.random.Next(5)];
        else
            one.LookAt(me - new Vector2(0f, 60f));
    }

    /// <summary>Whoever passes by after a while gets a wave of her hand: no words and no sound.</summary>
    private static void Wave(Here here, HatBody one, float far)
    {
        const double Lasts = 1500, Rests = 90000;
        double since = here.Clock - here.WavedAt;
        if (since < Lasts)
        {
            one.Look.Arms = (int)(since / 190) % 2 == 0 ? "wave0" : "wave1";
            return;
        }
        if (one.Look.Arms is "wave0" or "wave1")
            one.Look.Arms = null;
        if (since > Rests && far < 300f && !one.IsTalking)
        {
            here.WavedAt = here.Clock;
            one.Look.Wear("happy", "smile", "wave0");
        }
    }

    /// <summary>
    /// In good company, but never on the heels of anybody: she stays a few steps from where the farmer is busy and does her own things.
    /// She only moves on, and calmly, when they have gone far and have already stopped somewhere else.
    /// </summary>
    private static IEnumerator GoAlong(Here here)
    {
        HatBody one = here.Body!;
        Farmer me = Game1.player;
        here.CanMuse = true;
        double looks = 0;
        while (true)
        {
            Vector2 feet = Feet(me), aside = one.Ground - feet;
            float far = aside.Length();
            if (far > 860f && here.Clock - here.StillFrom > 2600)
            {
                // the part of the way that nobody sees is short
                if (far > 1900f)
                    one.Ground = Inside(one.currentLocation, feet + aside / far * 1700f);
                one.Look.Arms = null;
                yield return Fly(here, SpotNear(one.currentLocation, feet, 2.6f, 4.6f), 30f, 6f);
                continue;
            }
            // whoever comes too close pushes her away a little, like a balloon
            if (far < 96f)
                one.Ground = Inside(one.currentLocation, one.Ground + (far < 1f ? new Vector2(2f, 0f) : aside / far * 2.6f));
            one.Turn *= 0.86f;
            one.Height += Math.Clamp(30f - one.Height, -2.4f, 2.4f);
            bool isScared = HasEnemies(one.currentLocation);
            if (here.Clock > looks && !one.IsTalking)
            {
                looks = here.Clock + Any(1100f, 2600f);
                if (isScared)
                    one.Look.Wear("tight", "wavy");
                else
                    one.Look.Wear(Game1.random.Next(4) == 0 ? "happy" : "open", "smile");
                if (!isScared)
                    LookAround(one, feet);
            }
            if (!isScared)
                Wave(here, one, far);
            // whoever stops for a while gets some entertainment
            if (here.Clock - here.StillFrom > 9000 && !isScared && far < 640f && MayPlay(here) && SmallTrick(here) is { } trick)
            {
                here.CanMuse = false;
                yield return trick;
                Tidy(here, one);
                here.CanMuse = true;
            }
            yield return null;
        }
    }

    /// <summary>What she can do next to somebody who is on their way: something small that has not been seen lately.</summary>
    private static IEnumerator? SmallTrick(Here here)
    {
        bool isOutside = here.Body!.currentLocation.IsOutdoors;
        List<string> free = new[] { "hiccup", "flip", "dance", "book", "sneeze" }.Where(each => (isOutside || each != "sneeze") && Freshness(here, each) > 0).ToList();
        if (free.Count == 0)
        {
            here.TrickAt = here.Clock;                  // nothing new for now: she thinks about it again later
            return null;
        }
        string what = free[Game1.random.Next(free.Count)];
        Played(here, what);
        return Named(here, what);
    }

    private static IEnumerator GoAway(Here here, string? words)
    {
        HatBody one = here.Body!;
        if (words != null && !TalkAmount.IsSilent && Moment.IsFree)
        {
            one.Look.Wear("happy", "smile", "wave0");
            double ms = Speak(here, I18n.Get("hatcloud." + words));
            double until = here.Clock + Math.Min(ms, 3600);
            while (here.Clock < until)
            {
                one.Look.Arms = (int)(here.Clock / 180) % 2 == 0 ? "wave0" : "wave1";
                yield return null;
            }
        }
        one.Look.Arms = null;
        yield return OffScreen(here);
        Drop(here);
    }

    private static IEnumerator OffScreen(Here here)
    {
        HatBody one = here.Body!;
        int way = one.Ground.X < Feet(Game1.player).X ? -1 : 1;
        for (double born = here.Clock; IsSeen(one.Ground - new Vector2(0f, one.Height), 170) && here.Clock - born < 9000;)
        {
            one.Ground += new Vector2(way * 3.4f, -0.4f);
            one.Height += 4.2f;
            one.Turn = way * 0.14f;
            one.Look.Eyes = way > 0 ? "right" : "left";
            yield return null;
        }
        one.Turn = 0f;
    }

    /// <summary>She has things of her own to do somewhere else, and comes back later from any side.</summary>
    private static IEnumerator FlyOff(Here here)
    {
        HatBody one = here.Body!;
        yield return OffScreen(here);
        one.IsHidden = true;
        // she comes back sooner when it is time for something that she promised
        for (double until = here.Clock + Any(40000f, 110000f); here.Clock < until && !HasNews(here);)
            yield return 500.0;
        Vector2 me = Middle(here);
        int way = Game1.random.Next(2) == 0 ? -1 : 1;
        one.Ground = Inside(one.currentLocation, me + new Vector2(way * (Game1.viewport.Width / 2f + 150f), Any(-160f, 160f)));
        one.Height = 220f;
        one.IsHidden = false;
        yield return Fly(here, SpotFor(here, 3f, 6f), 26f, 5f);
    }

    // ------------------------------------------------------------------ silly things
    /// <summary>Across the whole view, up and down, with a loop in the middle.</summary>
    private static IEnumerator Glide(Here here)
    {
        HatBody one = here.Body!;
        Vector2 me = Middle(here);
        int way = one.Ground.X < me.X ? 1 : -1;
        float wide = Math.Min(560f, Game1.viewport.Width * 0.36f);
        yield return Fly(here, new Vector2(me.X - way * wide, me.Y + Any(-120f, 90f)), 170f, 6f);
        Vector2 from = one.Ground, to = Inside(one.currentLocation, new Vector2(me.X + way * wide, me.Y + Any(-150f, 120f)));
        double born = here.Clock, lasts = 6200;
        bool hasSpoken = false;
        one.Look.Wear("happy", "laugh", "raised");
        Sound("dwoop", one, 0.4f);
        while (true)
        {
            float t = Along(here, born, lasts), wave = MathF.Sin(t * MathF.PI * 4f) * 40f;
            float loop = Math.Clamp((t - 0.4f) / 0.22f, 0f, 1f), angle = loop * MathF.Tau;
            one.Ground = Vector2.Lerp(from, to, Soft(t)) + new Vector2(MathF.Sin(angle) * 84f * way, 0f);
            one.Height = 170f + wave * (1f - (loop is > 0f and < 1f ? 1f : 0f)) + (1f - MathF.Cos(angle)) * 84f;
            one.Turn = loop is > 0f and < 1f ? -angle * way : MathF.Cos(t * MathF.PI * 4f) * -0.16f * way;
            if (t > 0.63f && !hasSpoken)
            {
                hasSpoken = true;
                Tell(here, "glide");
            }
            if (t >= 1f)
                break;
            yield return null;
        }
        one.Turn = 0f;
        one.Look.Arms = null;
        yield return 900.0;
    }

    private static IEnumerator Nap(Here here)
    {
        HatBody one = here.Body!;
        Farmer me = Game1.player;
        yield return Fly(here, SpotFor(here, 3f, 6f), 14f);
        yield return Land(here);
        one.Look.Wear("half", "flat");
        yield return 900.0;
        one.Look.Wear("closed", "o");
        one.Look.HasBoots = false;
        (one.IsAsleep, one.Height) = (true, -18f);
        double until = here.Clock + 26000, dreams = here.Clock + Any(4000f, 8000f);
        while (here.Clock < until && Vector2.Distance(one.Ground, Feet(me)) > 118f)
        {
            if (here.Clock > dreams)
            {
                Tell(here, "nap.dream");
                dreams = double.MaxValue;
            }
            yield return null;
        }
        one.IsAsleep = false;
        one.Look.HasBoots = true;
        one.Height = 0f;
        one.Look.Wear("big", "oh");
        Sound("dwop", one, 0.7f);
        yield return Hop(here, 1, 56f);
        yield return Tell(here, "nap.wake");
    }

    /// <summary>A hen, a cow or whoever is outside: she sits next to them.</summary>
    private static IEnumerator? Visit(Here here)
    {
        HatBody one = here.Body!;
        GameLocation place = one.currentLocation;
        Vector2 me = Middle(here);
        List<Character> all = place.animals.Values.Where(animal => Vector2.Distance(animal.Position, me) < 900f).Cast<Character>().ToList();
        all.AddRange(place.characters.Where(who => who is Pet && Vector2.Distance(who.Position, me) < 900f));
        return all.Count == 0 ? null : Visiting(here, one, all[Game1.random.Next(all.Count)]);
    }

    private static IEnumerator Visiting(Here here, HatBody one, Character animal)
    {
        static Vector2 Beside(Character who, int side)
        {
            Rectangle box = who.GetBoundingBox();
            return new Vector2(box.Center.X + side * (box.Width / 2f + 72f), box.Bottom + 6f);
        }
        int way = one.Ground.X < animal.Position.X ? -1 : 1;
        yield return Fly(here, Beside(animal, way), 18f, 4.4f);
        yield return Land(here);
        double until = here.Clock + 11000, speaks = here.Clock + 1300;
        while (here.Clock < until && ReferenceEquals(animal.currentLocation ?? one.currentLocation, one.currentLocation))
        {
            bool goes = Step(here, Beside(animal, way), 3f);
            if (!goes)
                one.Look.Eyes = way < 0 ? "right" : "left";
            if (here.Clock > speaks)
            {
                speaks = double.MaxValue;
                if (animal is FarmAnimal { type.Value: var kind } && kind.Contains("Chicken") && Game1.random.Next(4) > 0)
                    Tell(here, "hen");
                else
                    Tell(here, "animal", new { animalName = animal.displayName });
            }
            yield return null;
        }
        one.Look.Boots = 0;
    }

    /// <summary>It rains only on one plant. For whoever runs the farm the water is real.</summary>
    private static IEnumerator? Water(Here here)
    {
        HatBody one = here.Body!;
        Vector2 me = Middle(here);
        List<HoeDirt> dry = one.currentLocation.terrainFeatures.Values.OfType<HoeDirt>()
            .Where(dirt => dirt.crop != null && dirt.state.Value == HoeDirt.dry && Vector2.Distance(dirt.Tile * 64f, me) is > 110f and < 760f && IsSeen(dirt.Tile * 64f)).ToList();
        if (dry.Count == 0)
            return null;
        HoeDirt first = dry[Game1.random.Next(dry.Count)];
        return Watering(here, one, dry.OrderBy(dirt => Vector2.Distance(dirt.Tile, first.Tile)).Take(3).ToList());
    }

    private static IEnumerator Watering(Here here, HatBody one, List<HoeDirt> dry)
    {
        bool hasSpoken = false;
        foreach (HoeDirt dirt in dry)
        {
            yield return Fly(here, dirt.Tile * 64f + new Vector2(32f, 44f), 118f, 4f);
            one.Look.IsGray = true;
            one.Look.Wear("tight", "flat");
            yield return 420.0;
            one.IsRaining = true;
            Sound("wateringCan", one, 0.5f);
            if (!hasSpoken)
                Tell(here, "water");
            hasSpoken = true;
            yield return 1900.0;
            if (Context.IsMainPlayer && dirt.state.Value == HoeDirt.dry)
                dirt.state.Value = HoeDirt.watered;
            one.IsRaining = one.Look.IsGray = false;
            one.Look.Wear("happy", "smile");
            yield return 500.0;
        }
        yield return 1400.0;
    }

    /// <summary>She turns into something, and somebody can guess it.</summary>
    private static IEnumerator Change(Here here)
    {
        HatBody one = here.Body!;
        GameLocation place = one.currentLocation;
        yield return Fly(here, SpotFor(here, 2.4f, 4f), 12f, 4.4f);
        yield return Land(here);
        one.Look.Wear("sly", "side");
        yield return 700.0;
        string what = HatShapes.All[Game1.random.Next(HatShapes.All.Length)];
        yield return Squeeze(here, 0.8f, 1.2f, 240);
        PuffOut(one);
        one.Look.Shape = what;
        here.Guess = what;
        SpeakOf(here, "shape.ask");
        double until = here.Clock + 12000;
        while (here.Clock < until && here.Guess != null)
        {
            one.Press = new Vector2(1f + MathF.Sin((float)here.Clock / 240f) * 0.03f, 1f + MathF.Cos((float)here.Clock / 240f) * 0.03f);
            yield return null;
        }
        here.Guess = null;
        yield return BackAgain(here, what);
    }

    private static IEnumerator BackAgain(Here here, string what)
    {
        HatBody one = here.Body!;
        one.Press = Vector2.One;
        PuffOut(one);
        one.Look.Shape = null;
        one.Look.Wear("happy", "laugh", "raised");
        double ms = Speak(here, I18n.Get("hatcloud.shape.tell." + what));
        yield return Hop(here, 2, 26f);
        yield return Math.Max(400, ms - 900);
        one.Look.Arms = null;
    }

    private static void PuffOut(HatBody one)
    {
        Sound("dwoop", one, 0.6f);
        Vector2 middle = one.Ground - new Vector2(0f, one.Height + 60f);
        Scatter(one.currentLocation, () =>
        {
            for (int i = 0; i < 5; i++)
                LittleThings.Puffs(one.currentLocation, middle + new Vector2(Any(-54f, 54f), Any(-34f, 34f)), Color.White, 1, 4f, 0.5f, 0.6f);
        });
    }

    /// <summary>At the edge of the water, looking at whoever is down there.</summary>
    private static IEnumerator? Mirror(Here here)
    {
        HatBody one = here.Body!;
        GameLocation place = one.currentLocation;
        Point me = (Middle(here) / 64f).ToPoint();
        for (int i = 0; i < 60; i++)
        {
            var at = new Point(me.X + Game1.random.Next(-11, 12), me.Y + Game1.random.Next(-7, 8));
            if (place.isWaterTile(at.X, at.Y + 1) && place.isWaterTile(at.X, at.Y + 2) && place.isWaterTile(at.X, at.Y + 3) && !place.isWaterTile(at.X, at.Y) && Childhood.KidPuppet.IsFree(place, at))
                return Mirroring(here, GroundOf(at));
        }
        return null;
    }

    private static IEnumerator Mirroring(Here here, Vector2 edge)
    {
        HatBody one = here.Body!;
        yield return Fly(here, edge, 10f, 4f);
        one.IsMirrored = true;
        one.Look.Wear("down", "o");
        yield return 1300.0;
        Tell(here, "mirror");
        for (double until = here.Clock + 7600; here.Clock < until;)
        {
            one.Look.Arms = (int)(here.Clock / 1700) % 2 == 0 ? null : (int)(here.Clock / 180) % 2 == 0 ? "wave0" : "wave1";
            if (!one.IsTalking)
                one.Look.Wear("down", "smile", one.Look.Arms);
            yield return null;
        }
        one.IsMirrored = false;
        one.Look.Arms = null;
    }

    private static IEnumerator WithButterfly(Here here)
    {
        HatBody one = here.Body!;
        yield return Fly(here, one.Ground, 20f, 2f);
        Vector2 from = new(Any(-1f, 1f) < 0f ? -360f : 360f, -150f);
        for (double born = here.Clock; Along(here, born, 3200) is var t and < 1f;)
        {
            one.Butterfly = Vector2.Lerp(from, Vector2.Zero, Soft(t)) + new Vector2(MathF.Sin(t * 17f) * 30f, MathF.Cos(t * 13f) * 26f) * (1f - t);
            one.Look.Eyes = t > 0.55f ? "up" : from.X < 0f ? "left" : "right";
            yield return null;
        }
        one.Butterfly = Vector2.Zero;
        one.Look.Wear("up", "flat");
        yield return 500.0;
        yield return Tell(here, "butterfly");
        one.Look.Wear("up", "smile");
        yield return 2200.0;
        for (double born = here.Clock; Along(here, born, 2600) is var t and < 1f;)
        {
            one.Butterfly = Vector2.Lerp(Vector2.Zero, new Vector2(-from.X, -260f), t * t) + new Vector2(MathF.Sin(t * 19f) * 24f * t, 0f);
            yield return null;
        }
        one.Butterfly = null;
        one.Look.Wear("open", "smile");
        yield return Tell(here, "butterfly.gone");
    }

    private static IEnumerator Sneeze(Here here)
    {
        HatBody one = here.Body!;
        GameLocation place = one.currentLocation;
        one.Look.Wear("tight", "o");
        Speak(here, I18n.Get("hatcloud.sneeze.1"));
        for (double born = here.Clock; Along(here, born, 1700) is var t and < 1f;)
        {
            one.Press = new Vector2(1f + t * 0.14f, 1f + t * 0.1f + MathF.Sin(t * 30f) * 0.02f);
            one.Turn = -t * 0.16f;
            yield return null;
        }
        (one.Turn, one.Press) = (0f, Vector2.One);
        one.Hush(120);
        yield return 130.0;
        one.Look.Wear("tight", "oh", "raised");
        Speak(here, I18n.Get("hatcloud.sneeze.2"));
        Sound("wind", one, 0.8f);
        Vector2 middle = one.Ground - new Vector2(0f, one.Height + 50f);
        Scatter(place, () =>
        {
            LittleThings.LeafBurst(place, middle, 12);
            LittleThings.Puffs(place, middle, Color.White, 3, 4f, 0.4f, 1.6f);
        });
        Vector2 from = one.Ground, to = Inside(place, from + new Vector2(from.X < Feet(Game1.player).X ? -190f : 190f, -10f));
        for (double born = here.Clock; Along(here, born, 620) is var t and < 1f;)
        {
            one.Ground = Vector2.Lerp(from, to, 1f - (1f - t) * (1f - t));
            one.Turn = (to.X < from.X ? -1f : 1f) * MathF.Tau * t;
            yield return null;
        }
        one.Turn = 0f;
        one.Look.Wear("dizzy", "wavy");
        yield return 1500.0;
        one.Look.Wear("open", "smile");
        yield return SpeakOf(here, "sneeze.after");
    }

    private static IEnumerator Dance(Here here)
    {
        HatBody one = here.Body!;
        yield return Fly(here, one.Ground, 14f, 2f);
        yield return Land(here);
        one.Look.Wear("happy", "laugh");
        double born = here.Clock, notes = 0;
        bool hasSpoken = false;
        Vector2 middle = one.Ground;
        while (here.Clock - born < 9000)
        {
            float beat = (float)((here.Clock - born) / 420);
            int step = (int)beat % 4;
            one.Turn = MathF.Sin(beat * MathF.PI) * 0.12f;
            one.Ground = middle + new Vector2(MathF.Sin(beat * MathF.PI / 2f) * 34f, 0f);
            one.Height = MathF.Abs(MathF.Sin(beat * MathF.PI)) * 14f;
            one.Look.Boots = step is 0 or 2 ? 1 : 2;
            one.Look.Arms = step < 2 ? "raised" : null;
            if (here.Clock > notes)
            {
                notes = here.Clock + 840;
                int which = Game1.random.Next(4);
                Scatter(one.currentLocation, () => LittleThings.Notes(one.currentLocation, one.Ground + new Vector2(which % 2 == 0 ? -70f : 70f, -110f), which, new[] { new Color(255, 150, 190), new Color(150, 210, 255), new Color(255, 220, 120), new Color(170, 230, 150) }[which]));
            }
            if (!hasSpoken && here.Clock - born > 1500)
            {
                hasSpoken = true;
                Tell(here, "dance");
            }
            yield return null;
        }
        (one.Turn, one.Height, one.Look.Boots, one.Look.Arms) = (0f, 0f, 0, null);
    }

    /// <summary>The wind takes her hat, and she goes after it.</summary>
    private static IEnumerator ChaseHat(Here here)
    {
        HatBody one = here.Body!;
        GameLocation place = one.currentLocation;
        Sound("wind", one, 0.5f);
        int way = one.Ground.X < Feet(Game1.player).X ? 1 : -1;
        Vector2 home = one.Ground;
        one.Look.Wear("up", "oh");
        double born = here.Clock;
        bool hasSpoken = false;
        while (true)
        {
            float t = Along(here, born, 6200);
            // the hat goes first, in waves; she is always a little late
            Vector2 hat = home + new Vector2(way * 470f * Soft(Math.Min(1f, t * 1.15f)), MathF.Sin(t * 9f) * 26f), after = home + new Vector2(way * 470f * Soft(Math.Clamp(t * 1.3f - 0.3f, 0f, 1f)), 0f);
            one.Ground = Inside(place, after);
            one.Height = 26f + MathF.Abs(MathF.Sin(t * 14f)) * 16f;
            one.HatAway = new Vector2(hat.X - one.Ground.X, (hat.Y - home.Y) - 46f * MathF.Sin(Math.Min(1f, t * 1.15f) * MathF.PI) * 2.2f);
            one.HatTurn = way * t * 15f * (1f - t);
            if (t > 0.1f)
                one.Look.Wear(way > 0 ? "right" : "left", "ah", "raised");
            if (t > 0.12f && !hasSpoken)
            {
                hasSpoken = true;
                SpeakOf(here, "hat.away");
            }
            if (t >= 1f || t > 0.7f && one.HatAway.Value.Length() < 12f)
                break;
            yield return null;
        }
        (one.HatAway, one.HatTurn) = (null, 0f);
        Sound("coin", one, 0.3f);
        one.Look.Wear("happy", "laugh");
        yield return Hop(here, 1, 30f);
        yield return SpeakOf(here, "hat.caught");
    }

    private static IEnumerator UnderUmbrella(Here here)
    {
        HatBody one = here.Body!;
        GameLocation place = one.currentLocation;
        yield return Fly(here, SpotFor(here, 2.6f, 5f), 14f);
        yield return Land(here);
        bool hasUmbrella = Game1.random.Next(5) < 3;
        if (hasUmbrella)
            one.Look.Front = "umbrella";
        else
            one.Look.Wet = "sweat";
        double speaks = here.Clock + 1500;
        for (int i = 0; i < 5; i++)
        {
            Vector2 at = one.Ground;
            yield return Hop(here, 1, 40f, SpotNear(place, at, 0.8f, 1.4f));
            Sound("waterSlosh", one, 0.4f);
            Scatter(place, () => LittleThings.Splash(place, one.Ground, 3f));
            one.Look.Eyes = i % 2 == 0 ? "happy" : "up";
            if (here.Clock > speaks)
            {
                Tell(here, hasUmbrella ? "umbrella" : "wet");
                speaks = double.MaxValue;
            }
            yield return (double)Any(1100f, 2200f);
        }
        (one.Look.Front, one.Look.Wet) = (null, null);
    }

    private static IEnumerator Snowball(Here here)
    {
        HatBody one = here.Body!;
        GameLocation place = one.currentLocation;
        yield return Fly(here, SpotFor(here, 3.4f, 5.6f), 12f);
        yield return Land(here);
        if (Game1.random.Next(3) == 0)
        {
            one.Look.Wear("happy", "smile");
            yield return Tell(here, "snow");
            yield return 4000.0;
            yield break;
        }
        one.Look.Wear("sly", "side", "carry");
        one.Look.Front = "snowball";
        yield return Math.Max(2200, Tell(here, "snow.throw"));
        one.Look.Front = null;
        one.Look.Wear("tight", "laugh", "raised");
        Vector2 from = one.Ground - new Vector2(0f, 74f), me = Feet(Game1.player);
        bool isGood = Game1.random.Next(3) == 0;
        Vector2 to = isGood ? me - new Vector2(0f, 60f) : me + new Vector2(from.X < me.X ? 130f : -130f, 10f);
        Sound("throw", one, 0.7f);
        Scatter(place, () => LittleThings.Throw(place, Little.Snowball, from, to, 30, 90f, 3f));
        yield return 500.0;
        Scatter(place, () => LittleThings.SnowBurst(place, to));
        Sound("snowyStep", one, 1f);
        one.Look.Wear(isGood ? "big" : "sad", isGood ? "oh" : "wavy");
        yield return 700.0;
        if (!isGood)
            yield return SpeakOf(here, "snow.miss");
        one.Look.Wear("happy", "laugh");
        yield return 1500.0;
    }

    private static IEnumerator CountStars(Here here)
    {
        HatBody one = here.Body!;
        bool isUp = false;
        if (RoofOf(one.currentLocation) is { } roof && IsSeen(roof.Ground - new Vector2(0f, roof.Height + 150f), 0))
        {
            yield return Fly(here, roof.Ground, roof.Height, 4.4f);
            isUp = one.IsRoof = true;
        }
        else
        {
            yield return Fly(here, one.Ground, 96f, 2.4f);
        }
        one.Look.Wear("up", "o");
        for (int i = 0; i < 6; i++)
        {
            Vector2 at = one.Ground - new Vector2(Any(-150f, 150f), one.Height + Any(190f, 290f));
            Scatter(one.currentLocation, () => LittleThings.Sparkles(one.currentLocation, at, 1, new Color(255, 244, 190), 4f));
            if (i == 2)
                Tell(here, "stars");
            yield return 1900.0;
        }
        one.IsRoof = false;
        if (isUp)
            yield return Fly(here, SpotFor(here, 3f, 6f), 26f, 4.4f);
    }

    private static IEnumerator? WithScarecrow(Here here)
    {
        HatBody one = here.Body!;
        Vector2 me = Middle(here);
        SObject? doll = one.currentLocation.objects.Values.Where(thing => thing.IsScarecrow() && Vector2.Distance(thing.TileLocation * 64f, me) < 900f && IsSeen(thing.TileLocation * 64f, -96)).OrderBy(static _ => Game1.random.Next()).FirstOrDefault();
        return doll == null ? null : Beside(here, doll.TileLocation * 64f + new Vector2(32f, 52f), "scarecrow", 10000);
    }

    private static IEnumerator? AtMailbox(Here here)
    {
        HatBody one = here.Body!;
        Point box = Game1.player.getMailboxPosition();
        Vector2 at = GroundOf(box);
        return Vector2.Distance(at, Feet(Game1.player)) > 1100f || !IsSeen(at - new Vector2(0f, 60f), -96) ? null : Beside(here, at, "mailbox", 7000);
    }

    /// <summary>She stops next to something, looks at it and tells what she thinks.</summary>
    private static IEnumerator Beside(Here here, Vector2 what, string group, double ms)
    {
        HatBody one = here.Body!;
        int way = one.Ground.X < what.X ? -1 : 1;
        yield return Fly(here, what + new Vector2(way * 92f, 6f), 16f, 4.2f);
        one.Look.Wear(way < 0 ? "right" : "left", "smile");
        yield return 900.0;
        one.Look.Mouth = "o";
        yield return Tell(here, group);
        for (double until = here.Clock + ms / 2; here.Clock < until;)
        {
            if (!one.IsTalking)
                one.Look.Wear((int)(here.Clock / 1500) % 3 == 2 ? "open" : way < 0 ? "right" : "left", "smile");
            yield return null;
        }
    }

    /// <summary>Behind a bush or a tree, with the hat in plain sight.</summary>
    private static IEnumerator? Hide(Here here)
    {
        HatBody one = here.Body!;
        GameLocation place = one.currentLocation;
        Vector2 me = Middle(here);
        var spots = new List<Vector2>();
        foreach (LargeTerrainFeature feature in place.largeTerrainFeatures)
        {
            if (feature is Bush { size.Value: 1 or 2 } bush)
                spots.Add(new Vector2((bush.Tile.X + (bush.size.Value == 1 ? 1f : 1.5f)) * 64f, bush.Tile.Y * 64f + 14f));
        }
        foreach (TerrainFeature feature in place.terrainFeatures.Values)
        {
            if (feature is Tree { growthStage.Value: >= 5, stump.Value: false } tree)
                spots.Add(tree.Tile * 64f + new Vector2(32f, 20f));
        }
        spots = spots.Where(spot => Vector2.Distance(spot, me) is > 230f and < 640f && IsSeen(spot, -90) && IsOnMap(place, spot)).ToList();
        return spots.Count == 0 ? null : Hiding(here, spots[Game1.random.Next(spots.Count)]);
    }

    private static IEnumerator Hiding(Here here, Vector2 spot)
    {
        HatBody one = here.Body!;
        yield return Fly(here, spot, 4f, 4.8f);
        one.Height = 0f;
        one.Look.Wear("left", "flat");
        yield return 700.0;
        SpeakOf(here, "hide");
        here.IsWaiting = true;
        for (double until = here.Clock + 20000; here.Clock < until && here.IsWaiting && Vector2.Distance(one.Ground, Feet(Game1.player)) > 130f;)
        {
            if (!one.IsTalking)
                one.Look.Eyes = (int)(here.Clock / 900) % 2 == 0 ? "left" : "right";
            yield return null;
        }
        here.IsWaiting = false;
        one.Look.Wear("big", "oh");
        yield return Hop(here, 1, 60f);
        one.Look.Wear("happy", "laugh");
        yield return SpeakOf(here, "hide.found");
    }

    private static IEnumerator ChaseShadow(Here here)
    {
        HatBody one = here.Body!;
        one.Look.Wear("down", "flat");
        Vector2 home = one.Ground;
        for (int i = 0; i < 6; i++)
        {
            yield return Fly(here, home + new Vector2(i % 2 == 0 ? 150f : -150f, Any(-40f, 40f)), 64f, 7.4f, keepsFace: true);
            one.Look.Wear("down", i % 2 == 0 ? "flat" : "o");
            yield return 320.0;
        }
        one.Look.Wear("serious", "flat");
        yield return Tell(here, "shadow");
    }

    /// <summary>Whoever has been still for a while gets some quiet company.</summary>
    private static IEnumerator SitTogether(Here here)
    {
        HatBody one = here.Body!;
        Farmer me = Game1.player;
        Vector2 at = Feet(me);
        int side = one.Ground.X < at.X ? -1 : 1;
        yield return Fly(here, at + new Vector2(side * 96f, 4f), 14f);
        yield return Land(here);
        one.Look.HasBoots = false;
        one.Height = -14f;
        one.Look.Wear("open", "smile");
        if (Game1.timeOfDay is < 900 or >= 2000 || one.currentLocation.GetSeason() == Season.Winter)
            one.Look.Front = "mug";
        yield return 1400.0;
        if (here.Times.GetValueOrDefault("sit") <= 1)
            Tell(here, "sit");
        here.CanMuse = true;
        for (double until = here.Clock + 170000; here.Clock < until && Vector2.Distance(Feet(me), at) < 40f;)
        {
            if (!one.IsTalking)
                one.Look.Eyes = ((int)(here.Clock / 2600) % 5) switch { 1 => "closed", 3 => side < 0 ? "right" : "left", _ => "open" };
            yield return null;
        }
        here.CanMuse = false;
        (one.Look.Front, one.Look.HasBoots) = (null, true);
        one.Height = 0f;
        yield return Hop(here, 1, 20f);
    }

    private static IEnumerator Read(Here here)
    {
        HatBody one = here.Body!;
        yield return Fly(here, one.Ground, 14f, 2f);
        yield return Land(here);
        one.Look.Front = "book";
        one.Look.HasBoots = false;
        one.Height = -14f;
        one.Look.Wear("down", "flat");
        yield return 1600.0;
        Tell(here, "book");
        for (double until = here.Clock + 9000; here.Clock < until;)
        {
            if (!one.IsTalking)
                one.Look.Eyes = ((int)(here.Clock / 1100) % 6) switch { 4 => "big", 5 => "happy", _ => "down" };
            yield return null;
        }
        (one.Look.Front, one.Look.HasBoots, one.Height) = (null, true, 0f);
    }

    private static IEnumerator Flip(Here here)
    {
        HatBody one = here.Body!;
        yield return Fly(here, one.Ground, 116f, 2.6f);
        for (double born = here.Clock; Along(here, born, 700) is var t and < 1f;)
        {
            one.Turn = Soft(t) * MathF.PI;
            yield return null;
        }
        one.Turn = MathF.PI;
        one.Look.Wear("happy", "laugh", "raised");
        Tell(here, "flip");
        for (double until = here.Clock + 5600; here.Clock < until;)
        {
            one.Turn = MathF.PI + MathF.Sin((float)here.Clock / 420f) * 0.12f;
            yield return null;
        }
        for (double born = here.Clock; Along(here, born, 700) is var t and < 1f;)
        {
            one.Turn = MathF.PI * (1f + Soft(t));
            yield return null;
        }
        (one.Turn, one.Look.Arms) = (0f, null);
        one.Look.Wear("dizzy", "smile");
        yield return 1300.0;
    }

    private static IEnumerator Hiccup(Here here)
    {
        HatBody one = here.Body!;
        GameLocation place = one.currentLocation;
        yield return Fly(here, one.Ground, 14f, 2f);
        yield return Land(here);
        for (int i = 0; i < 4; i++)
        {
            one.Look.Wear("big", "o");
            Speak(here, I18n.Get("hatcloud.hiccup"));
            Sound("dwop", one, 0.8f);
            Scatter(place, () => LittleThings.Splash(place, one.Ground + new Vector2(0f, 4f), 2f));
            yield return Hop(here, 1, 46f);
            one.Look.Wear("side", "flat");
            one.Look.Eyes = i % 2 == 0 ? "left" : "right";
            yield return (double)Any(900f, 1700f);
        }
        one.Look.Wear("sad", "wavy");
        yield return SpeakOf(here, "hiccup.after");
    }

    private static IEnumerator Sunbathe(Here here)
    {
        HatBody one = here.Body!;
        yield return Fly(here, SpotFor(here, 3f, 6f), 14f);
        yield return Land(here);
        one.Look.Front = "glasses";
        one.Look.HasBoots = false;
        one.Height = -16f;
        one.Look.Mouth = "side";
        yield return 1800.0;
        Tell(here, "sun");
        yield return 11000.0;
        (one.Look.Front, one.Look.HasBoots, one.Height) = (null, true, 0f);
    }

    // ------------------------------------------------------------------ something for you
    private static readonly Dictionary<Season, string[]> Found = new()
    {
        [Season.Spring] = new[] { "18", "16", "20", "22", "296" },
        [Season.Summer] = new[] { "396", "398", "402", "259", "393" },
        [Season.Fall] = new[] { "404", "406", "408", "410", "281" },
        [Season.Winter] = new[] { "412", "414", "416", "418", "283" }
    };

    private static IEnumerator BringGift(Here here)
    {
        string[] all = Found[Game1.season];
        return Present(here, ItemRegistry.Create("(O)" + all[Game1.random.Next(all.Length)]), I18n.Get(HatWords.Pick(here.Home, "gift")));
    }

    /// <summary>She holds something in front of the player until it is taken, or gives up after a while.</summary>
    private static IEnumerator Present(Here here, Item item, string words, string after = "hatcloud.gift.done")
    {
        HatBody one = here.Body!;
        Farmer me = Game1.player;
        here.Home.GiftOn = HatHome.Today;
        yield return Fly(here, SpotFor(here, 1.6f, 2.4f), 18f, 5f);
        one.Gift = item;
        one.Look.Wear("happy", "laugh", "carry");
        Speak(here, words);
        for (double until = here.Clock + 45000; here.Clock < until && one.Gift != null;)
        {
            one.Height += Math.Clamp(24f - one.Height, -2f, 2f);
            if (!one.IsTalking)
                one.LookAt(Feet(me) - new Vector2(0f, 60f));
            yield return null;
        }
        if (one.Gift is { } left)
        {
            // nobody took it: it stays on the ground
            one.Gift = null;
            Game1.createItemDebris(left, one.Ground - new Vector2(0f, 20f), 2, one.currentLocation);
            one.Look.Wear("half", "smile");
            yield break;
        }
        one.Look.Wear("happy", "laugh", "raised");
        Scatter(one.currentLocation, () => LittleThings.Hearts(one.currentLocation, one.Ground - new Vector2(0f, one.Height + 120f), 4));
        yield return Speak(here, I18n.Get(after));
    }

    // ------------------------------------------------------------------ the morning and the night
    /// <summary>The first time that the farm is seen today she comes down from the roof to say good morning.</summary>
    private static IEnumerator ComeOut(Here here)
    {
        HatBody one = here.Body!;
        GameLocation place = one.currentLocation;
        if (here.Home.Since == HatHome.Today && here.Done.Add("unpack") && RoofOf(place) is { } roof)
        {
            (one.Ground, one.Height, one.IsRoof, one.HasSuitcase) = (roof.Ground, roof.Height, true, true);
            one.Look.Wear("happy", "smile");
            yield return 900.0;
            one.IsSuitcaseOpen = true;
            Sound("openChest", one, 0.6f);
            yield return 1900.0;
            bool isInView = IsSeen(one.Ground - new Vector2(0f, one.Height + 60f), 10);
            if (isInView)
                yield return Hop(here, 2, 22f);
            one.HasSuitcase = one.IsSuitcaseOpen = false;
            if (!isInView)
            {
                // from here the roof cannot be seen: she comes down to tell it
                one.IsRoof = false;
                yield return Fly(here, SpotNear(place, Feet(Game1.player), 2f, 3.4f), 26f, 5.4f);
            }
            one.Look.Wear("happy", "laugh", "raised");
            yield return Speak(here, I18n.Get("hatcloud.unpack"));
            one.Look.Arms = null;
            if (!one.IsRoof)
                yield break;
            one.IsRoof = false;
            yield return Fly(here, SpotFor(here, 3f, 5f), 26f, 4.6f);
            yield break;
        }
        int now = Game1.timeOfDay;
        if (now >= 2200 && !HasNews(here))
        {
            yield return SleepOnRoof(here);
            yield break;
        }
        bool isMorning = now < 1200 && here.Done.Add("morning");
        if (isMorning && RoofOf(place) is { } top && Vector2.Distance(top.Ground, Feet(Game1.player)) < 1000f)
        {
            (one.Ground, one.Height, one.IsRoof) = (top.Ground, top.Height, true);
            one.Look.Wear("half", "o");
            yield return 700.0;
            one.IsRoof = false;
            one.Look.Wear("happy", "laugh");
            yield return Fly(here, SpotFor(here, 2.2f, 3.6f), 26f, 5.4f, keepsFace: true);
            // when there is something to celebrate, that is how she says good morning
            if (HasNews(here))
                yield break;
            yield return Greet(here);
            if (Context.ScreenId == 0 && !RealDays.HasBirthday && !RealDays.Book.WasAsked && !RealDays.IsMidnightNear && here.Home.Since < HatHome.Today)
                yield return AskBirthday(here);
            yield break;
        }
        // later in the day she may be anywhere
        one.Ground = SpotFor(here, 1f, CornerWide);
        one.Height = 26f;
        double away = here.Clock - here.LeftAt;
        if (now >= 1300 && !isMorning && away > 150000 && HasAudience(one) && here.Done.Add("back") && Game1.random.Next(3) > 0)
        {
            one.Look.Wear("happy", "laugh", "raised");
            yield return Tell(here, "back");
            one.Look.Arms = null;
        }
    }

    private static IEnumerator Greet(Here here)
    {
        HatBody one = here.Body!;
        HatHome home = here.Home;
        int today = HatHome.Today, days = today - home.Since;
        one.LookAt(Feet(Game1.player) - new Vector2(0f, 60f));
        one.Look.Wear("happy", "laugh", "wave0");
        bool isHard = home.HardOn == today - 1;
        string words = here.IsYourDay ? I18n.Get("hatcloud.morning.birthday") : today > 0 && today % 112 == 0 ? today == 112 ? I18n.Get("hatcloud.morning.year.one") : I18n.Get("hatcloud.morning.year.more", new { years = today / 112 })
            : isHard ? I18n.Get(HatWords.Pick(home, "morning.hard"))
            : days == 7 ? I18n.Get("hatcloud.morning.week")
            : days == 28 ? I18n.Get("hatcloud.morning.month")
            : home.SadDays.Contains(today - 1) ? I18n.Get(HatWords.Pick(home, "tomorrow"))
            : home.LateOn == today - 1 ? I18n.Get(HatWords.Pick(home, "morning.late"))
            : Utility.isFestivalDay() ? I18n.Get(HatWords.Pick(home, "morning.party"))
            : Game1.isRaining ? I18n.Get(HatWords.Pick(home, "morning.rain"))
            : Game1.isSnowing ? I18n.Get(HatWords.Pick(home, "morning.snow"))
            : I18n.Get(HatWords.Pick(home, "morning"));
        while (!Moment.IsFree)
            yield return null;
        double ms = TalkAmount.IsSilent ? 0 : Speak(here, words);
        for (double until = here.Clock + Math.Max(1500, ms); here.Clock < until;)
        {
            one.Look.Arms = here.Clock < until - ms + 1800 ? (int)(here.Clock / 170) % 2 == 0 ? "wave0" : "wave1" : null;
            yield return null;
        }
        if (here.IsYourDay)
            yield return Present(here, ItemRegistry.Create("(O)220"), I18n.Get("hatcloud.morning.birthday.gift"));
        else if (isHard)
            yield return Present(here, ItemRegistry.Create("(O)395"), I18n.Get("hatcloud.morning.hard.gift"));
    }

    /// <summary>Up there until the morning, or until somebody wakes her.</summary>
    private static IEnumerator SleepOnRoof(Here here)
    {
        HatBody one = here.Body!;
        if (RoofOf(one.currentLocation) is not { } roof)
            yield break;
        if (!one.IsRoof)
            yield return Fly(here, roof.Ground, roof.Height, 4.4f);
        one.IsRoof = true;
        one.Look.Hat = "nightcap";
        one.Look.Pin = null;
        one.Look.Wear("half", "smile");
        while (true)
        {
            bool isNear = Vector2.Distance(roof.Ground, Feet(Game1.player)) < 420f;
            if (isNear && Moment.IsFree && here.Done.Add("goodnight"))
            {
                one.IsAsleep = false;
                one.Look.HasBoots = true;
                one.Look.Wear("half", "smile", "wave0");
                one.Height = roof.Height;
                yield return TalkAmount.IsSilent ? 400 : SpeakOf(here, "goodnight");
                one.Look.Arms = null;
            }
            one.IsAsleep = true;
            one.Look.HasBoots = false;
            one.Look.Wear("closed", (int)(here.Clock / 1300) % 2 == 0 ? "o" : "flat");
            one.Height = roof.Height - 16f;
            yield return null;
        }
    }

    // ------------------------------------------------------------------ in town
    private static IEnumerator ShowUp(Here here)
    {
        HatBody one = here.Body!;
        // this is her place for today, and whoever wants to say hello comes closer
        Middle(here);
        yield return 700.0;
        if (!MayGreet(here, one))
            yield break;
        if (!here.Done.Add(GreetingMark(here)))
            yield break;
        while (!Moment.IsFree || Vector2.Distance(one.Ground, Feet(Game1.player)) > 520f)
            yield return null;
        one.LookAt(Feet(Game1.player) - new Vector2(0f, 60f));
        one.Look.Wear("happy", "laugh", "raised");
        if (here.Home.Lives)
            yield return Tell(here, "town");
        else if (here.Home.Did.TryAdd("ask", HatHome.Today))
            yield return Speak(here, I18n.Get("hatcloud.town.ask"));
        else
            yield return Waves(here, 1800);                     // she has already asked once, and knows how to wait
        one.Look.Arms = null;
    }

    /// <summary>Who begins with each neighbor: her or them, and who answers.</summary>
    private static readonly Dictionary<string, string> Chats = new(StringComparer.Ordinal)
    {
        ["Vincent"] = "nc", ["Jas"] = "nc", ["Evelyn"] = "cn", ["George"] = "cnc", ["Linus"] = "nc", ["Pierre"] = "nc", ["Lewis"] = "nc", ["Gus"] = "nc", ["Willy"] = "nc", ["Demetrius"] = "nc", ["Haley"] = "nc",
        ["Abigail"] = "nc", ["Sam"] = "nc", ["Penny"] = "nc", ["Marnie"] = "nc", ["Harvey"] = "nc", ["Robin"] = "nc", ["Emily"] = "nc", ["Clint"] = "nc", ["Wizard"] = "nc"
    };

    private static IEnumerator? ChatWithSomebody(Here here)
    {
        HatBody one = here.Body!;
        NPC? who = one.currentLocation.characters.Where(who => Chats.ContainsKey(who.Name) && !who.IsInvisible && !here.Done.Contains("chat." + who.Name) && IsSeen(who.Position) && Vector2.Distance(who.Position, Game1.player.Position) < 640f)
            .OrderBy(static _ => Game1.random.Next()).FirstOrDefault();
        return who == null || !TalkAmount.IsCalm(one.currentLocation) ? null : Chatting(here, who);
    }

    private static IEnumerator Chatting(Here here, NPC who)
    {
        HatBody one = here.Body!;
        here.Done.Add("chat." + who.Name);
        int way = one.Ground.X < who.Position.X ? -1 : 1;
        Vector2 Side() => Feet(who) + new Vector2(way * 112f, 4f);
        yield return Fly(here, Side(), 26f, 5f);
        if (!ReferenceEquals(who.currentLocation, one.currentLocation) || who.IsInvisible)
            yield break;
        string turns = Chats[who.Name];
        for (int i = 0; i < turns.Length; i++)
        {
            string words = I18n.Get($"hatcloud.chat.{who.Name}.{i + 1}.{turns[i]}", new { playerName = Game1.player.Name });
            double lasts = HatWords.TimeFor(words) * 0.86, until = here.Clock + lasts;
            if (turns[i] == 'c')
            {
                one.Look.Wear(way < 0 ? "right" : "left", "smile");
                Speak(here, words);
            }
            else
            {
                one.Look.Wear(way < 0 ? "right" : "left", "flat");
                HatBody.Whisper(who, words, (int)lasts);
            }
            // she goes along with whoever does not stop to talk
            while (here.Clock < until)
            {
                Vector2 rest = Side() - one.Ground;
                if (rest.Length() > 8f)
                    one.Ground += rest * Math.Min(1f, Math.Clamp(rest.Length() * 0.05f, 0.4f, 4f) / rest.Length());
                yield return null;
            }
        }
        one.Look.Wear("happy", "laugh");
        yield return 1200.0;
    }
}
