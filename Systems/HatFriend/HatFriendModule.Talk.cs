using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Objects;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.HatFriend.Feasts;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>The knock on the door, everything that can be talked about with her, and what is pressed on the screen.</summary>
internal static partial class HatFriendModule
{
    private const int Plain = 0, Glad = 1, Sorry = 2, Fond = 4, Amazed = HatCloud.Surprised, Calm = HatCloud.Calm, Winks = HatCloud.Wink, Thinks = HatCloud.Thinking;
    private const int Tales = 14, HardDays = 4;

    private static string T(string key, object? tokens = null) => I18n.Get("hatcloud." + key, tokens);

    // ------------------------------------------------------------------ boxes and questions
    /// <summary>The next thing waits until the player has read this one. Alone, the world is stopped meanwhile.</summary>
    private static IEnumerator Boxed(Here here, params (string Words, int Face)[] lines)
    {
        while (!Moment.IsFree)
            yield return null;
        OpenBox(here, lines);
        yield return null;
        while (Game1.activeClickableMenu != null || Game1.dialogueUp)
            yield return null;
    }

    private static void OpenBox(Here here, (string Words, int Face)[] lines)
    {
        if (here.Body is not { } one || lines.Length == 0)
            return;
        CloudThought.Let(one.Name);
        one.Hush();
        here.SpokeAt = here.Clock;
        Game1.player.Halt();
        Game1.DrawDialogue(new Dialogue(one, null, string.Join("#$b#", lines.Select(static line => $"{line.Words}${line.Face}"))));
    }

    /// <summary>A question with the wheel of clouds. The answer stays in <see cref="Here.Answer"/>, empty when nobody chose anything.</summary>
    private static IEnumerator Asked(Here here, string title, IEnumerable<(string Key, string Words)> answers)
    {
        while (!Moment.IsFree)
            yield return null;
        if (here.Body is not { } one)
            yield break;
        here.Answer = null;
        here.SpokeAt = here.Clock;
        one.Hush();
        CloudThought.Let(one.Name);
        Game1.player.Halt();
        Game1.currentLocation.createQuestionDialogue(title, answers.Select(static answer => new Response(answer.Key, answer.Words)).ToArray(), (_, key) => here.Answer = key, one);
        CloudWheel.TakeOver(one, everyAnswer: true);
        yield return null;
        for (double free = 0; here.Answer == null;)
        {
            free = Moment.IsFree ? free + 16.7 : 0;
            if (free > 700)
                here.Answer = string.Empty;
            yield return null;
        }
        yield return 90.0;
    }

    private static (string, string) Option(string key) => ("cloud_" + key, T("talk." + key));

    // ------------------------------------------------------------------ knock, knock
    private static IEnumerator Quietly(double ms)
    {
        for (double calm = 0; calm < ms;)
        {
            calm = Moment.IsFree ? calm + Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds : calm;
            yield return null;
        }
    }

    /// <summary>She stays in the wall of the door, unseen, and only her voice comes in.</summary>
    private static IEnumerator ArriveInside(Here here)
    {
        HatBody one = here.Body!;
        Farmer me = Game1.player;
        Vector2 door = one.Ground;
        bool isNew = !here.Home.Lives;
        (one.IsHidden, one.IsRoof, one.HasSuitcase) = (true, true, isNew && here.Home.AskedOn < 0);
        yield return Quietly(here.IsArriving ? 600 : 4200);
        here.IsArriving = true;
        Game1.playSound(SkyTune.KnockCue);
        one.Say(T("door.knock"), 3000);
        bool IsNear() => Vector2.Distance(Feet(me), door) < 210f;
        double born = here.Clock;
        while (here.Clock - born < 4300 && !(here.Clock - born > 1500 && IsNear()))
            yield return null;
        if (!IsNear())
        {
            Game1.playSound(SkyTune.KnockCue);
            one.Say(T("door.who"), 3200);
            born = here.Clock;
            while (here.Clock - born < 5200 && !(here.Clock - born > 700 && IsNear()))
                yield return null;
        }

        // the door opens a little, and in she comes
        while (!Moment.IsFree)
            yield return null;
        Game1.playSound("doorOpen");
        one.Hush(0);
        one.Ground = door + new Vector2(0f, 8f);
        one.IsHidden = one.IsRoof = false;
        one.Look.Wear("happy", "laugh", "wave0");
        yield return Hop(here, 2, 26f, door - new Vector2(0f, 92f));
        Speak(here, T("hello"));
        yield return Waves(here, 1500);
        yield return Fly(here, SpotNear(one.currentLocation, Feet(me), 1.7f, 2.6f), 18f, 4.6f);
        yield return Introduce(here);
        if (here.Home.Lives)
            yield return Waves(here, 900);
        yield return Fly(here, door, 14f, 5f);
        Game1.playSound("doorClose");
        here.IsArriving = false;
        if (here.IsUnwanted)
        {
            Leave(here);
            yield break;
        }
        if (here.Home.Lives && isNew)
            Game1.addHUDMessage(new HUDMessage(T("hud.home", new { cloudName = here.Home.ShownName }), HUDMessage.newQuest_type) { timeLeft = 7000f });
        Drop(here);
    }

    /// <summary>Whoever goes out first finds her at the door, about to knock.</summary>
    private static IEnumerator ArriveOutside(Here here)
    {
        HatBody one = here.Body!;
        Farmer me = Game1.player;
        bool wasKnocking = here.IsArriving, isNew = !here.Home.Lives;
        one.Ground += new Vector2(104f, 0f);
        one.HasSuitcase = isNew && here.Home.AskedOn < 0;       // whoever only comes for a party does not bring her things
        one.Look.Wear("left", "smile");
        yield return Quietly(wasKnocking ? 500 : 1100);
        here.IsArriving = true;
        one.Look.Wear("big", "oh");
        yield return Hop(here, 1, 40f);
        one.Look.Wear("happy", "laugh", "wave0");
        Speak(here, T(wasKnocking ? "hello.outside" : "hello"));
        yield return Waves(here, 1700);
        // somebody in a hurry is not chased all over the farm: she waits at the door, and tries again on another morning
        double born = here.Clock;
        while (Vector2.Distance(one.Ground, Feet(me)) > 260f)
        {
            if (here.Clock - born > 45000)
            {
                here.IsArriving = false;
                here.Done.Add("door");
                if (isNew && here.Home.AskedOn < 0 && ++here.Home.Tries >= 3)
                    here.Home.AskedOn = HatHome.Today;          // three mornings without an answer are an answer
                yield return OffScreen(here);
                Drop(here);
                yield break;
            }
            yield return null;
        }
        yield return Fly(here, SpotNear(one.currentLocation, Feet(me), 1.7f, 2.4f), 18f, 4.6f);
        yield return Introduce(here);
        here.IsArriving = false;
        if (here.IsUnwanted)
        {
            yield return OffScreen(here);
            Leave(here);
            yield break;
        }
        if (here.Home.Lives)
        {
            if (isNew)
                Game1.addHUDMessage(new HUDMessage(T("hud.home", new { cloudName = here.Home.ShownName }), HUDMessage.newQuest_type) { timeLeft = 7000f });
            here.Done.Add("morning");
            here.Role = Where.Farm;
            Begin(here, "home", ComeOut(here));
            yield break;
        }
        yield return OffScreen(here);
        Drop(here);
    }

    private static IEnumerator Waves(Here here, double ms)
    {
        HatBody one = here.Body!;
        for (double until = here.Clock + ms; here.Clock < until;)
        {
            one.Look.Arms = (int)(here.Clock / 170) % 2 == 0 ? "wave0" : "wave1";
            yield return null;
        }
        one.Look.Arms = null;
    }

    private static IEnumerator Introduce(Here here)
    {
        HatBody one = here.Body!;
        one.LookAt(Feet(Game1.player) - new Vector2(0f, 60f));
        one.Look.Mouth = "smile";
        if (here.Home.AskedOn >= 0 || here.Home.Lives)
        {
            // she once heard "no" at this door and comes only for today, or she lives here and had promised to come tonight
            here.Done.Add("door");
            if (!here.Home.Lives)
                yield return Boxed(here, (F("visit"), Glad));
            yield return OfferParty(here);
            yield break;
        }
        yield return Boxed(here, (T("hello.1"), Glad), (T("hello.2"), Fond));
        one.Look.Wear("big", "smile");
        yield return Asked(here, T("hello.3"), new[] { ("cloud_yes", T("ask.yes")), ("cloud_no", T("ask.no")), ("cloud_never", T("ask.never")) });
        here.Done.Add("door");
        if (here.Answer == "cloud_yes")
        {
            yield return MoveIn(here);
            yield break;
        }
        if (here.Answer == "cloud_never")
        {
            here.IsUnwanted = true;
            one.Look.Wear("open", "smile");
            yield return Boxed(here, (T("never.1"), Plain), (T("never.2"), Glad));
            yield break;
        }
        here.Home.AskedOn = HatHome.Today;
        here.Home.Write(Game1.player);
        one.Look.Wear("open", "smile");
        yield return Boxed(here, (T("no.1"), Plain), (T("no.2"), Glad));
    }

    /// <summary>Somebody has said yes.</summary>
    private static IEnumerator MoveIn(Here here)
    {
        HatBody one = here.Body!;
        HatHome home = here.Home;
        GameLocation place = one.currentLocation;
        (home.Lives, home.AskedOn, home.Since) = (true, HatHome.Today, HatHome.Today);
        here.OutPlace = null;
        home.Write(Game1.player);
        one.Look.Wear("happy", "laugh", "raised");
        Game1.playSound("yoba");
        Vector2 head = one.Ground - new Vector2(0f, one.Height + 110f);
        Scatter(place, () =>
        {
            LittleThings.Confetti(place, head, 26);
            LittleThings.Hearts(place, head, 5);
        });
        Speak(here, T("yes"));
        yield return Hop(here, 3, 44f);
        yield return 1100.0;
        yield return Boxed(here, (T("yes.1"), Glad), (T("yes.2"), Winks));
        yield return AskName(here);
        yield return AskBirthday(here);
        one.Look.Wear("happy", "laugh");
        yield return Boxed(here, (T("yes.3", new { cloudName = home.ShownName }), Fond));
    }

    private static IEnumerator AskName(Here here)
    {
        while (!Moment.IsFree)
            yield return null;
        bool isWritten = false;
        void Written(string name)
        {
            here.Home.Name = Clean(name);
            if (here.Body is { } one)
                one.displayName = here.Home.ShownName;
            isWritten = true;
            Game1.exitActiveMenu();
        }
        DevicePieces.AskName(Written, T("name.title"), here.Home.ShownName);
        yield return null;
        for (double free = 0; !isWritten && free < 500;)
        {
            free = Moment.IsFree ? free + 16.7 : 0;     // the window may also be closed without writing anything
            yield return null;
        }
        here.Home.Write(Game1.player);
    }

    /// <summary>The boxes of the game give a meaning to some signs, and a name cannot have them.</summary>
    private static string Clean(string name, int most = 18)
    {
        string clean = new string(name.Where(static letter => !char.IsControl(letter) && "#$%^@|*=[]{}<>\\/\"".IndexOf(letter) < 0).ToArray()).Trim();
        return clean.Length > most ? clean[..most].Trim() : clean;
    }

    // ------------------------------------------------------------------ talking with her
    /// <summary>Called from far away she comes, and waits a moment for what you want to tell her.</summary>
    private static IEnumerator ComeWhenCalled(Here here)
    {
        HatBody one = here.Body!;
        Farmer me = Game1.player;
        Vector2 from = me.Position;
        one.Look.Wear("happy", "laugh");
        yield return Hop(here, 1, 24f);
        yield return Fly(here, SpotNear(one.currentLocation, Feet(me), 1.7f, 2.4f), 24f, 7.5f);
        // whoever is still waiting there wants to talk
        if (Vector2.Distance(me.Position, from) < 48f && Moment.IsFree)
        {
            here.Doing = "talk";
            yield return Talk(here);
            yield break;
        }
        for (double until = here.Clock + 9000; here.Clock < until;)
        {
            one.LookAt(Feet(me) - new Vector2(0f, 60f));
            yield return null;
        }
    }

    private static IEnumerator Talk(Here here)
    {
        HatBody one = here.Body!;
        HatHome home = here.Home;
        Farmer me = Game1.player;
        one.LookAt(Feet(me) - new Vector2(0f, 60f));
        one.Look.Mouth = "laugh";
        me.faceGeneralDirection(one.Ground - new Vector2(0f, 32f));
        if (!home.Lives)
        {
            yield return Invite(here);
            yield break;
        }

        var answers = new List<(string, string)> { Option("tell"), Option("bad"), Option("jar"), Option("puff") };
        LookAtCalendar(here);
        if (HasOpenParty(here) && one.currentLocation is Farm)
            answers.Insert(0, Option("party"));
        answers.Add(Option(here.Follows ? "stay" : "come"));
        if (me.CurrentItem is Hat held && held.QualifiedItemId != home.Hat)
            answers.Add((CloudIcons.Pick + held.QualifiedItemId, T("talk.hat")));
        answers.Add(Option("more"));
        answers.Add(Option("leave"));
        yield return Asked(here, T(HatWords.Pick(home, "talk").Replace("hatcloud.", string.Empty)), answers);
        if (here.Answer == "cloud_more")
        {
            answers = new List<(string, string)> { Option("name") };
            if (StardewModdingAPI.Context.ScreenId == 0)
                answers.Add(Option("calendar"));
            if (home.Hat.Length > 0)
                answers.Add(Option("hatback"));
            answers.Add(Option("alone"));
            answers.Add(Option("leave"));
            yield return Asked(here, T(HatWords.Pick(home, "talk").Replace("hatcloud.", string.Empty)), answers);
        }
        one.Look.Mouth = "smile";
        switch (here.Answer)
        {
            case "cloud_tell":
                yield return TellTale(here);
                break;
            case "cloud_bad":
                yield return BadDay(here);
                break;
            case "cloud_jar":
                yield return OpenJar(here, isReading: false);
                break;
            case "cloud_puff":
                yield return Inflate(here);
                break;
            case "cloud_party":
                here.Doing = "feast";
                OpenAgain(here);
                yield return OfferParty(here);
                break;
            case "cloud_calendar":
                yield return ShowCalendar(here);
                break;
            case "cloud_come":
                here.Follows = true;
                one.Look.Wear("happy", "laugh", "raised");
                Speak(here, T("come"));
                yield return Hop(here, 2, 30f);
                break;
            case "cloud_stay":
                here.Follows = false;
                one.Look.Wear("happy", "smile");
                Speak(here, T("stay"));
                yield return Waves(here, 2200);
                break;
            case "cloud_name":
                yield return AskName(here);
                one.Look.Wear("happy", "laugh");
                yield return Boxed(here, (T("name.done", new { cloudName = home.ShownName }), Fond));
                break;
            case "cloud_hatback":
                yield return GiveHatBack(here);
                break;
            case "cloud_alone":
                yield return Boxed(here, (T("alone"), Calm), (T("alone.2"), Plain));
                home.AloneOn = HatHome.Today;
                here.Follows = false;
                break;
            case { } hat when hat.StartsWith(CloudIcons.Pick, StringComparison.Ordinal):
                yield return TryHat(here, hat[CloudIcons.Pick.Length..]);
                break;
        }
    }

    /// <summary>Whoever said no at the door can still change their mind.</summary>
    private static IEnumerator Invite(Here here)
    {
        yield return Asked(here, T("town.ask"), new[] { ("cloud_yes", T("ask.yes")), ("cloud_no", T("ask.no")) });
        if (here.Answer == "cloud_yes")
        {
            yield return MoveIn(here);
            Game1.addHUDMessage(new HUDMessage(T("hud.home", new { cloudName = here.Home.ShownName }), HUDMessage.newQuest_type) { timeLeft = 7000f });
        }
        else
        {
            yield return Boxed(here, (T("no.1"), Plain));
        }
    }

    private static IEnumerator TellTale(Here here)
    {
        HatHome home = here.Home;
        if (!home.Grandpa && HatHome.Today - home.Since >= 14)
        {
            home.Grandpa = true;
            yield return Boxed(here, (T("grandpa.1"), Plain), (T("grandpa.2"), Glad), (T("grandpa.3"), Fond));
            yield break;
        }
        int which = HatWords.Pick(home, "tell", Tales);
        (int first, int last) = which switch
        {
            2 or 13 => (Plain, Fond), 3 => (Amazed, Fond), 4 => (Glad, Thinks), 5 => (Thinks, Calm), 7 => (Sorry, Winks), 9 => (Winks, Sorry), 10 => (Plain, Sorry), 11 => (Thinks, Fond), 12 => (Glad, Calm), 14 => (Winks, Fond),
            _ => (Plain, Glad)
        };
        yield return Boxed(here, (T($"tell.{which}.1"), first), (T($"tell.{which}.2"), last));
    }

    // ------------------------------------------------------------------ a bad day
    private static readonly string[] Reasons = { "tired", "alone", "miss", "wrong", "dunno" };

    /// <summary>She listens first. Then she says little, and offers something that can be done right now.</summary>
    private static IEnumerator BadDay(Here here)
    {
        HatBody one = here.Body!;
        HatHome home = here.Home;
        if (!home.SadDays.Contains(HatHome.Today))
            home.SadDays.Add(HatHome.Today);
        one.Look.Wear("sad", "side");
        yield return Fly(here, Feet(Game1.player) + new Vector2(one.Ground.X < Feet(Game1.player).X ? -92f : 92f, 4f), 12f, 3f, keepsFace: true);
        yield return Asked(here, T("bad.ask"), Reasons.Select(static why => ("cloud_why_" + why, T("bad." + why))));
        string reason = here.Answer is { } answer && answer.StartsWith("cloud_why_", StringComparison.Ordinal) ? answer["cloud_why_".Length..] : "dunno";
        string group = HatWords.Pick(home, "bad." + reason).Replace("hatcloud.", string.Empty);
        yield return Boxed(here, (T(group + ".1"), reason is "miss" or "alone" ? Calm : Sorry), (T(group + ".2"), reason == "tired" ? Calm : Fond));
        // a cloud can keep somebody company, but some things need a person
        if (home.SadDays.Count(static day => HatHome.Today - day < 7) >= HardDays && here.Done.Add("often"))
            yield return Boxed(here, (T("bad.often.1"), Fond), (T("bad.often.2"), Plain));

        var answers = new List<(string, string)>();
        if (home.Jar.Count > 0)
            answers.Add(("cloud_then_jar", T("bad.then.jar")));
        answers.Add(("cloud_then_laugh", T("bad.then.laugh")));
        answers.Add(("cloud_puff", T("talk.puff")));
        if (!here.Follows)
            answers.Add(("cloud_then_near", T("bad.then.near")));
        answers.Add(("cloud_then_leave", T("bad.then.leave")));
        yield return Asked(here, T("bad.then"), answers);
        switch (here.Answer)
        {
            case "cloud_then_jar":
                yield return OpenJar(here, isReading: true);
                break;
            case "cloud_then_laugh":
                yield return Clown(here);
                break;
            case "cloud_puff":
                yield return Inflate(here);
                break;
            case "cloud_then_near":
                here.Follows = true;
                one.Look.Wear("happy", "smile");
                yield return Speak(here, T("bad.beside"));
                break;
            default:
                one.Look.Wear("happy", "smile");
                yield return Speak(here, T("bad.bye"));
                break;
        }
    }

    /// <summary>Three silly things, one after another.</summary>
    private static IEnumerator Clown(Here here)
    {
        HatBody one = here.Body!;
        bool isOutside = one.currentLocation.IsOutdoors;
        List<Func<IEnumerator>> tricks = new() { () => Flip(here), () => Hiccup(here), () => Dance(here) };
        if (isOutside)
            tricks.AddRange(new Func<IEnumerator>[] { () => ChaseHat(here), () => Sneeze(here), () => Glide(here) });
        foreach (Func<IEnumerator> trick in tricks.OrderBy(static _ => Game1.random.Next()).Take(2).ToList())
        {
            here.SpokeAt = here.Clock - 60000;          // here she was asked to
            yield return trick();
            Tidy(here, one);
        }
        yield return Fly(here, SpotNear(one.currentLocation, Feet(Game1.player), 1.7f, 2.4f), 24f, 6f);
        one.Look.Wear("happy", "laugh", "raised");
        yield return Speak(here, T(HatWords.Pick(here.Home, "rand").Replace("hatcloud.", string.Empty)));
    }

    // ------------------------------------------------------------------ the jar, and a deep breath
    private static IEnumerator OpenJar(Here here, bool isReading)
    {
        while (!Moment.IsFree)
            yield return null;
        Game1.player.Halt();
        Game1.activeClickableMenu = new JarRoom(here.Home, isReading, here.Body);
        yield return null;
        while (Game1.activeClickableMenu != null)
            yield return null;
        here.Home.Write(Game1.player);
        here.Body?.Look.Wear("happy", "smile");
        yield return 1200.0;
    }

    private static IEnumerator Inflate(Here here)
    {
        while (!Moment.IsFree)
            yield return null;
        HatBody one = here.Body!;
        Game1.player.Halt();
        var room = new PuffRoom(one.Look.Hat, one.Look.Pin, one.Look.HasScarf, one);
        Game1.activeClickableMenu = room;
        one.IsHidden = true;                        // she is already there, and very big
        yield return null;
        while (Game1.activeClickableMenu != null)
            yield return null;
        one.IsHidden = false;
        if (!room.IsDone)
            yield break;
        one.Look.Wear("happy", "laugh", "raised");
        SpeakOf(here, "puff.end");
        for (double born = here.Clock; Along(here, born, 3800) is var t and < 1f;)
        {
            float size = 1f + 0.24f * MathF.Min(1f, (1f - t) * 3f);
            one.Press = new Vector2(size, size);
            one.Height = 26f + MathF.Sin(t * MathF.PI) * 44f;
            yield return null;
        }
        one.Press = Vector2.One;
        yield return 1500.0;
    }

    // ------------------------------------------------------------------ hats
    private static IEnumerator TryHat(Here here, string id)
    {
        HatBody one = here.Body!;
        HatHome home = here.Home;
        Farmer me = Game1.player;
        if (me.CurrentItem is not Hat held || held.QualifiedItemId != id)
            yield break;
        string before = home.Hat;
        me.removeItemFromInventory(held);
        if (before.Length > 0 && me.addItemToInventory(ItemRegistry.Create(before)) is { } rest)
            Game1.createItemDebris(rest, me.getStandingPosition(), me.FacingDirection);
        home.Hat = id;
        home.Write(me);
        Dress(here);
        Game1.playSound("dwop");
        PuffOut(one);
        one.Look.Wear("big", "smile", "raised");
        yield return Hop(here, 2, 24f);
        one.Look.Arms = null;
        yield return Boxed(here, (T("hat.on"), Amazed));
    }

    private static IEnumerator GiveHatBack(Here here)
    {
        HatHome home = here.Home;
        Farmer me = Game1.player;
        Item hat = ItemRegistry.Create(home.Hat);
        if (!me.couldInventoryAcceptThisItem(hat))
        {
            yield return Boxed(here, (T("hat.full"), Plain));
            yield break;
        }
        me.addItemToInventory(hat);
        home.Hat = string.Empty;
        home.Write(me);
        Dress(here);
        Game1.playSound("dwop");
        PuffOut(here.Body!);
        yield return Boxed(here, (T("hat.off"), Glad));
    }

    // ------------------------------------------------------------------ guessing what she is
    private static IEnumerator Guessing(Here here, string what)
    {
        HatBody one = here.Body!;
        one.Look.Shape = what;
        List<string> names = HatShapes.All.Concat(HatShapes.Others).Where(name => name != what).OrderBy(static _ => Game1.random.Next()).Take(3).Append(what).OrderBy(static _ => Game1.random.Next()).ToList();
        yield return Asked(here, T(HatWords.Pick(here.Home, "shape.ask").Replace("hatcloud.", string.Empty)), names.Select(static name => ("cloud_shape_" + name, T("shape.name." + name))));
        if (here.Answer == "cloud_shape_" + what)
        {
            Game1.playSound("yoba");
            Scatter(one.currentLocation, () => LittleThings.Confetti(one.currentLocation, one.Ground - new Vector2(0f, one.Height + 90f), 18));
            yield return Speak(here, T("shape.right"));
        }
        yield return BackAgain(here, what);
    }

    // ------------------------------------------------------------------ pressing on her
    private static bool IsAt(HatBody one, Vector2 world) => !one.IsHidden && one.Area.Contains(world);

    internal static bool IsUnder(Vector2 world)
    {
        Here here = Screens.Value;
        return here.Body is { } one && (here.Role is not (Where.Nowhere or Where.Door) || one.Gift != null) && IsAt(one, world) && TogetherModule.IsFree(world, isTreeFine: true);
    }

    /// <param name="tile">What is in front of the player, for whoever plays without a mouse.</param>
    internal static bool Press(Vector2 world, Vector2 tile, bool isMouse)
    {
        Here here = Screens.Value;
        // at the door she is on her way to say something: only what she is giving can be taken
        if (here.Body is not { IsHidden: false } one || here.Role is Where.Nowhere or Where.Door && one.Gift == null || !ReferenceEquals(one.currentLocation, Game1.currentLocation))
            return false;
        Vector2 front = tile * 64f + new Vector2(32f, 40f);
        bool isIt = isMouse && IsAt(one, world) && TogetherModule.IsFree(world, isTreeFine: true)
            || !isMouse && Vector2.Distance(front, one.Ground) < 88f && TogetherModule.IsFree(front, isTreeFine: true);
        if (!isIt)
            return false;
        float far = Vector2.Distance(one.Ground, Feet(Game1.player)) / 64f;
        if (one.Gift is { } gift && far < Reach)
        {
            if (Game1.player.addItemToInventoryBool(gift))
            {
                one.Gift = null;
                Game1.playSound("coin");
            }
            else
            {
                Game1.addHUDMessage(new HUDMessage(Game1.content.LoadString("Strings\\StringsFromCSFiles:Crop.cs.588"), HUDMessage.error_type));
            }
            return true;
        }
        if (one.Gift != null)
            return true;
        if (here.IsWaiting)
        {
            here.IsWaiting = false;
            return true;
        }
        if (here.Doing is "talk" or "guess" or "feast")
            return true;
        if (here.Guess is { } shape && far < 8f)
        {
            Begin(here, "guess", Guessing(here, shape));
            return true;
        }
        if (one.IsRoof && far < 9f || far < Reach)
            Begin(here, "talk", Talk(here));
        else
            Begin(here, "called", ComeWhenCalled(here));
        return true;
    }

    // ------------------------------------------------------------------ the console
    private static string Order(string[] args)
    {
        Here here = Screens.Value;
        HatHome home = here.Home;
        string what = args.Length > 0 ? args[0] : "state";
        switch (what)
        {
            case "state":
                return $"{Doing}, lives: {home.Lives}, asked on day {home.AskedOn}, papers in the jar: {home.Jar.Count}, today she goes out to: {here.OutPlace ?? "nowhere"} {here.OutFrom}-{here.OutUntil}, at {here.Body?.Ground / 64f}";
            case "reset":
                here.Home = new HatHome();
                here.Home.Write(Game1.player);
                here.Done.Clear();
                here.Place = null;
                Drop(here);
                return "She has never knocked on your door.";
            case "live":
                (home.Lives, home.AskedOn, home.Since) = (true, HatHome.Today - 3, HatHome.Today - 3);
                home.Write(Game1.player);
                here.IsArriving = false;
                here.Place = null;
                Drop(here);
                return "She lives here.";
            case "town":
                (here.OutPlace, here.OutFrom, here.OutUntil) = (args.Length > 1 ? args[1] : "Town", 600, 2600);
                here.Place = null;
                return $"Today she is at {here.OutPlace}.";
            case "date" or "party" or "day" or "calendar":
                return OrderDate(here, args);
        }
        if (here.Body == null)
            return "She is not here.";
        if (what == "say")
        {
            Speak(here, args.Length > 1 ? I18n.Get(HatWords.Pick(home, args[1])) : HatWords.Muse(home, true));
            return "Said.";
        }
        here.SpokeAt = here.Clock - 200000;
        IEnumerator? show = what switch { "talk" => Talk(here), "bad" => BadDay(here), "jar" => OpenJar(here, isReading: args.Length > 1), "puff" => Inflate(here), "tell" => TellTale(here), _ => Named(here, what) };
        if (show == null)
            return $"There is nothing here for '{what}'.";
        Begin(here, what, show);
        return $"Doing: {what}.";
    }
}
