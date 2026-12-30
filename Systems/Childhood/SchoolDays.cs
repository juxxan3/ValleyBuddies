using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Evenings;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>
/// The little ones really go to school. On the days when Penny teaches they leave home, walk through the valley, sit down in the
/// library with Vincent and Jas, play by the river with them and come back with Penny. There is no scene: they are there, and
/// anybody can go by to say hello or take them home. Every screen moves its own by the clock, and nothing of it is saved.
/// </summary>
internal static class SchoolDays
{
    /// <summary>What another player has done with one of them.</summary>
    public sealed class Note
    {
        public string Who { get; set; } = string.Empty;
        public string What { get; set; } = string.Empty;
        public string Item { get; set; } = string.Empty;
        public int At { get; set; }
    }

    internal const string Gone = "gone", Here_ = "here", Lunch = "lunch", Told = "told", Special = "special";
    private const float Reach = 3.2f, Ear = 12f;

    /// <summary>The blue cushion of the library, in the sheet of the game.</summary>
    private static readonly Rectangle Cushion = new(508 % 32 * 16, 508 / 32 * 16, 16, 16);

    private sealed class Screen
    {
        public GameLocation? Place;
        public readonly List<KidPuppet> All = new();
        public readonly HashSet<string> Done = new(StringComparer.Ordinal);
        public int Date = -1;

        // the clock between one ten minutes and the next
        public int Time = -1;
        public double Since, Slot = 7000;

        /// <summary>What is going to be said, when and by whom.</summary>
        public readonly List<(double At, NPC Who, string Words, int Ms)> Lines = new();
        public int Talked = -1;

        /// <summary>Brothers and sisters take turns to say hello.</summary>
        public double QuietUntil;

        /// <summary>Who was out of home the last time it was looked at, and who is on the way to the door right now.</summary>
        public HashSet<string>? Away;
        public readonly Dictionary<KidPuppet, (Point[] Way, float Far)> Leaving = new();
    }

    private static readonly PerScreen<Screen> Screens = new(static () => new Screen());
    private static readonly HashSet<string> Hidden = new(StringComparer.Ordinal);
    private static string _read = string.Empty;
    private static SchoolRoll? _roll;

    internal static IReadOnlyList<KidPuppet> All => Screens.Value.All;

    /// <summary>The class of today, if there is one.</summary>
    internal static SchoolRoll? Roll
    {
        get
        {
            if (!Context.IsWorldReady || !ChildhoodModule.IsOn)
                return null;
            string text = Game1.getFarm().modData.TryGetValue(SchoolRoll.Key, out string? line) ? line : string.Empty;
            if (text != _read)
                (_read, _roll) = (text, text.Length == 0 ? null : SchoolRoll.Read(text));
            return _roll;
        }
    }

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    /// <summary>The time of the clock in minutes, with its fractions.</summary>
    internal static float Clock
    {
        get
        {
            Screen screen = Screens.Value;
            return screen.Time == Game1.timeOfDay ? SchoolHours.Minutes(screen.Time) + 10f * (float)Math.Min(1.0, screen.Since / screen.Slot) : SchoolHours.Minutes(Game1.timeOfDay);
        }
    }

    internal static void Initialize() => TogetherPost.On<Note>("child.school", static (_, note) =>
    {
        if (Context.IsMainPlayer)
            Keep(note);
    });

    internal static void Forget()
    {
        Screens.ResetAllScreens();
        Hidden.Clear();
        SchoolWay.Forget();
        (_read, _roll) = (string.Empty, null);
    }

    // ------------------------------------------------------------------ whoever runs the farm
    internal static void NewDay()
    {
        SchoolWay.Forget();
        Screens.Value = new Screen { Date = Game1.Date.TotalDays };
        SchoolTalk.NewDay();
        if (!Context.IsMainPlayer)
            return;
        Hidden.Clear();
        Game1.getFarm().modData.Remove(SchoolRoll.Key);
        if (!ChildhoodModule.IsOn || SchoolHours.Today() is not { } hours)
            return;
        var roll = new SchoolRoll(hours);
        foreach (Pupil one in SchoolRoll.Everybody())
        {
            one.Seat = roll.Pupils.Count;
            roll.Pupils.Add(one);
        }
        Write(roll);
        ModEntry.ModMonitor?.Log($"[School] Class today from {hours.Start} to {hours.End}: {string.Join(", ", roll.Pupils.Select(static one => one.Name))}.", LogLevel.Trace);
    }

    /// <summary>Everybody is at home again before the day is saved.</summary>
    internal static void EndDay()
    {
        SchoolTalk.EndDay();
        if (!Context.IsMainPlayer)
            return;
        Hidden.Clear();
        Game1.getFarm().modData.Remove(SchoolRoll.Key);
    }

    private static void Write(SchoolRoll roll) => Game1.getFarm().modData[SchoolRoll.Key] = roll.Line();

    /// <summary>Tells whoever runs the farm about something, or does it if that is this computer.</summary>
    internal static void Send(string who, string what, string item = "", int at = 0)
    {
        var note = new Note { Who = who, What = what, Item = item, At = at };
        if (Context.IsMainPlayer)
            Keep(note);
        else
            TogetherPost.Send("child.school", note);
    }

    private static void Keep(Note note)
    {
        Child? child = ChildhoodModule.Find(note.Who);
        if (child != null && note.What is Lunch or Told or Special)
        {
            SchoolBook book = SchoolBook.Of(child!);
            if (note.What == Lunch)
                book.Pack(note.Item);
            else if (note.What == Told)
                book.Told = SchoolBook.Today;
            else
                book.Special = SchoolBook.Today;
            book.Write(child!);
            return;
        }
        if (Roll is not { } roll)
            return;
        Pupil? pupil = roll.Pupils.FirstOrDefault(each => each.Id == note.Who);
        if (note.What == Gone && pupil != null)
        {
            // whoever has spent a good while in class has a lot to tell
            if (child != null && pupil.LegAt(roll.Hours, Clock) is { Step: SchoolStep.Class } leg && Clock - leg.From >= 50f)
                Attend(child);
            pupil.IsGone = true;
        }
        else if (note.What == Here_)
        {
            if (pupil == null && child != null && child.currentLocation is FarmHouse house)
            {
                pupil = SchoolRoll.Of(child, house, Game1.getFarm());
                pupil.Seat = roll.Pupils.Count;
                roll.Pupils.Add(pupil);
            }
            if (pupil == null)
                return;
            (pupil.IsGone, pupil.Since) = (false, note.At);
        }
        Write(roll);
    }

    private static void Attend(Child child)
    {
        SchoolBook book = SchoolBook.Of(child);
        if (book.Last == SchoolBook.Today)
            return;
        book.Last = SchoolBook.Today;
        book.Classes++;
        book.Write(child);
    }

    /// <summary>The child of the game waits at home without being seen while the one of the school is out.</summary>
    private static void Watch(SchoolRoll roll, float now)
    {
        foreach (Pupil one in roll.Pupils)
        {
            if (one.IsGrandchild || ChildhoodModule.Find(one.Id) is not { } child)
                continue;
            if (one.IsOut(roll.Hours, now))
            {
                Hidden.Add(one.Id);
                if (!child.IsInvisible)
                    KidCurtain.Hide(child, true);
                if (now >= SchoolHours.Minutes(roll.Hours.End) - 20f && one.LegAt(roll.Hours, now) is { Step: SchoolStep.Class })
                    Attend(child);
            }
            else if (Hidden.Remove(one.Id) && !one.IsGone)
            {
                // the clock may have jumped over the end of the class
                if (now >= SchoolHours.Minutes(roll.Hours.End))
                    Attend(child);
                if (child.currentLocation is FarmHouse house)
                {
                    child.setTilePosition(house.getEntryLocation() + new Point(0, -1));
                    child.Halt();
                }
                KidCurtain.Hide(child, false);
            }
        }
    }

    // ------------------------------------------------------------------ what others ask
    /// <summary>Whether this little one is somewhere in the valley because of the school.</summary>
    internal static bool IsAway(string id) => Roll is { } roll && roll.Pupils.FirstOrDefault(each => each.Id == id) is { } one && one.IsOut(roll.Hours, Clock);

    internal static Pupil? PupilOf(string id) => Roll?.Pupils.FirstOrDefault(each => each.Id == id);

    /// <summary>Whether there is still time to get to class.</summary>
    internal static bool IsOnTime => Roll is { } roll && Clock < SchoolHours.Minutes(roll.Hours.End) - 60f;

    internal static bool HasNotLeft => Roll is { } roll && Clock < roll.Hours.Leave;

    /// <summary>Somebody has taken them by the hand or on their shoulders.</summary>
    internal static void Take(Kid kid)
    {
        if (PupilOf(kid.Id) is not { IsGone: false })
            return;
        Send(kid.Id, Gone);
        // they were in front of Penny
        if (Game1.currentLocation?.NameOrUniqueName == SchoolHours.Library && Teacher(Game1.currentLocation) is { } penny)
            penny.showTextAboveHead(I18n.Get("child.school.penny.goes", kid.Words(Game1.player)), duration: 3400);
    }

    /// <summary>They have been put down.</summary>
    /// <returns>Whether they go to class, or home as always.</returns>
    internal static bool PutDown(Kid kid, bool isThere)
    {
        if (PupilOf(kid.Id) == null || !IsOnTime)
            return false;
        if (HasNotLeft && !isThere)
        {
            Send(kid.Id, Here_);
            return false;
        }
        int at = Utility.ModifyTime(Game1.timeOfDay, isThere ? 0 : 20);
        Send(kid.Id, Here_, at: at);
        return true;
    }

    // ------------------------------------------------------------------ every moment
    internal static void Tick(uint ticks)
    {
        Screen screen = Screens.Value;
        int time = Game1.timeOfDay;
        if (screen.Time != time)
        {
            // how long ten minutes last: other mods slow the clock down
            if (screen.Time >= 0 && screen.Since > 1500 && Math.Abs(SchoolHours.Minutes(time) - SchoolHours.Minutes(screen.Time) - 10f) < 0.1f)
                screen.Slot = Math.Clamp(screen.Since, 2500, 60000);
            (screen.Time, screen.Since) = (time, 0);
        }
        else if (Game1.shouldTimePass())
        {
            screen.Since += Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds;
        }
        GameLocation? place = Game1.currentLocation;
        if (Roll is not { } roll || place == null || Game1.eventUp || Game1.isFestival())
        {
            screen.All.Clear();
            screen.Lines.Clear();
            screen.Leaving.Clear();
            screen.Place = null;
            return;
        }
        float now = Clock;
        if (Context.IsMainPlayer && ticks % 20 == 0)
            Watch(roll, now);
        if (!ReferenceEquals(screen.Place, place))
        {
            screen.All.Clear();
            screen.Lines.Clear();
            screen.Leaving.Clear();
            screen.Place = place;
            Gather(screen, roll, place, now);
        }
        else if (ticks % 10 == 0)
        {
            Gather(screen, roll, place, now);
        }
        if (ticks % 10 == 5)
            Doorstep(screen, roll, place, now);
        for (int i = screen.All.Count - 1; i >= 0; i--)
            Move(screen, roll, screen.All[i], now);
        Speak(screen, place);
        if (!Moment.IsFree || GameHost.IsOn || ticks % 30 != 0)
            return;
        foreach (KidPuppet one in screen.All)
            Notice(screen, roll, one, now);
        Teach(screen, place);
        Play(screen, roll, place);
        SchoolTalk.Tick(roll, place, ticks);
    }

    private static void Gather(Screen screen, SchoolRoll roll, GameLocation place, float now)
    {
        string name = place.NameOrUniqueName;
        foreach (Pupil one in roll.Pupils)
        {
            KidPuppet? body = screen.All.FirstOrDefault(each => each.Kid.Id == one.Id);
            if (body != null && screen.Leaving.ContainsKey(body))
                continue;
            SchoolLeg? leg = Shoulders.IsCarried(one.Id) ? null : one.LegAt(roll.Hours, now);
            if (leg == null || leg.Place != name)
            {
                if (body != null)
                    screen.All.Remove(body);
                continue;
            }
            if (body == null)
            {
                (Vector2 at, int facing) = leg.Where(now);
                body = new KidPuppet(one.Kid, place, Point.Zero) { Position = at, FacingDirection = facing, Hat = one.Hat };
                screen.All.Add(body);
            }
            if (leg.Step != SchoolStep.Plays)
                body.Room.Clear();
            else if (body.Room.Count == 0)
                body.Room.UnionWith(Yard(place, roll.Hours, leg.Way[0]));
        }
        screen.All.RemoveAll(body => !screen.Leaving.ContainsKey(body) && roll.Pupils.All(each => each.Id != body.Kid.Id));
    }

    /// <summary>Where they play, without getting under the feet of the others.</summary>
    private static IEnumerable<Point> Yard(GameLocation place, SchoolHours hours, Point from)
    {
        HashSet<Point> room = KidPuppet.Around(place, from, 4, 40);
        room.RemoveWhere(at => Math.Abs(at.X - hours.Yard.X) + Math.Abs(at.Y - hours.Yard.Y) < 2);
        return room;
    }

    private static void Move(Screen screen, SchoolRoll roll, KidPuppet body, float now)
    {
        body.Breathe(Game1.currentGameTime);
        if (screen.Leaving.TryGetValue(body, out var leave))
        {
            float far = leave.Far + (body.IsStaying ? 0f : 0.034f);
            screen.Leaving[body] = (leave.Way, far);
            if (far >= leave.Way.Length - 1)
            {
                screen.Leaving.Remove(body);
                screen.All.Remove(body);
                Game1.playSound("doorClose");
                return;
            }
            Point from = leave.Way[(int)far], to = leave.Way[(int)far + 1];
            body.Toward(Vector2.Lerp(from.ToVector2(), to.ToVector2(), far - (int)far) * 64f, to.X > from.X ? 1 : to.X < from.X ? 3 : to.Y < from.Y ? 0 : 2);
            return;
        }
        if (PupilOf(body.Kid.Id) is not { } one || one.LegAt(roll.Hours, now) is not { } leg || body.IsStaying)
            return;
        if (leg.Step == SchoolStep.Plays && body.Room.Count > 0)
        {
            body.IsSeated = false;
            if (Game1.activeClickableMenu == null || Game1.IsMultiplayer)
                body.Wander();
            return;
        }
        (Vector2 at, int facing) = leg.Where(now);
        body.Toward(at, facing);
        if (body.IsWalking && body.currentLocation is Farm farm && farm.objects.TryGetValue(((body.Position + new Vector2(32f)) / 64f).ToPoint().ToVector2(), out StardewValley.Object? thing) && SchoolWay.IsSmall(thing))
            body.Skip();
        body.IsSeated = leg.Step == SchoolStep.Class && Vector2.Distance(body.Position, at) < 1f;
    }

    // ------------------------------------------------------------------ at the door of the house
    /// <summary>Whoever is at home sees them go out and come back.</summary>
    private static void Doorstep(Screen screen, SchoolRoll roll, GameLocation place, float now)
    {
        var away = new HashSet<string>(roll.Pupils.Where(one => one.IsOut(roll.Hours, now)).Select(static one => one.Id), StringComparer.Ordinal);
        HashSet<string>? before = screen.Away;
        screen.Away = away;
        if (before == null || place is not FarmHouse house)
            return;
        foreach (Child child in house.characters.OfType<Child>().ToArray())
        {
            if (PupilOf(child.Name) is not { IsGone: false } one || before.Contains(child.Name) == away.Contains(child.Name))
                continue;
            Kid kid = one.Kid;
            if (away.Contains(child.Name))
            {
                if (one.Since > 0 || SchoolWay.Through(house, child.TilePoint, house.getEntryLocation()) is not { Length: > 1 } way)
                    continue;
                var body = new KidPuppet(kid, place, child.TilePoint) { Hat = one.Hat };
                screen.All.Add(body);
                screen.Leaving[body] = (way, 0f);
                body.Say(I18n.Get("child.school.leaves.v" + (1 + SchoolBook.Today % 3), kid.Words(Game1.player)), 3400);
            }
            else
            {
                Game1.playSound("doorOpen");
                string words = I18n.Get("child.school.back.v" + (1 + SchoolBook.Today % 3), kid.Words(Game1.player));
                DelayedAction.functionAfterDelay(() =>
                {
                    if (ReferenceEquals(Game1.currentLocation, house) && !child.IsInvisible)
                        ModEntry.ConversationBridge.ShowCompanionBubble(child, words, 3400);
                }, 900);
            }
        }
    }

    // ------------------------------------------------------------------ what is heard
    private static void Speak(Screen screen, GameLocation place)
    {
        for (int i = screen.Lines.Count - 1; i >= 0; i--)
        {
            var (at, who, words, ms) = screen.Lines[i];
            if (Now < at)
                continue;
            screen.Lines.RemoveAt(i);
            if (ReferenceEquals(who.currentLocation, place) && !who.IsInvisible && Moment.IsFree)
                ModEntry.ConversationBridge.ShowCompanionBubble(who, words, ms);
        }
    }

    private static void Later(Screen screen, double wait, NPC? who, string words, int ms = 2700)
    {
        if (who != null)
            screen.Lines.Add((Now + wait, who, words, ms));
    }

    private static NPC? In(GameLocation place, string name) => place.characters.FirstOrDefault(each => each.Name == name && !each.IsInvisible);

    /// <summary>Penny, if she is at her place and not walking around.</summary>
    internal static NPC? Teacher(GameLocation place) => Roll is { } roll && In(place, "Penny") is { } penny && Vector2.Distance(penny.Tile, roll.Hours.Teacher.ToVector2()) < 2f ? penny : null;

    private static SchoolStep? StepOf(SchoolRoll roll, KidPuppet body, float now) => PupilOf(body.Kid.Id)?.LegAt(roll.Hours, now)?.Step;

    /// <summary>Once in every part of the day they say hello to whoever comes near.</summary>
    private static void Notice(Screen screen, SchoolRoll roll, KidPuppet one, float now)
    {
        if (Now < screen.QuietUntil || screen.Leaving.ContainsKey(one) || StepOf(roll, one, now) is not { } step || Vector2.Distance(one.Tile, Game1.player.Tile) > 4.6f)
            return;
        Farmer me = Game1.player;
        int turn = SchoolBook.Today + (PupilOf(one.Kid.Id)?.Seat ?? 0);
        if (step == SchoolStep.SaysBye)
        {
            if (!screen.Done.Add(one.Kid.Id + "bye"))
                return;
            screen.QuietUntil = Now + 1900;
            one.Say(I18n.Get("child.school.bye.v" + (1 + turn % 2), one.Kid.Words(me)));
            if (screen.Done.Add("pennybye"))
                Later(screen, 2500, In(one.currentLocation, "Penny"), I18n.Get("child.school.bye.penny.v" + (1 + SchoolBook.Today % 3), one.Kid.Words(me)), 3400);
            return;
        }
        bool isMorning = now < SchoolHours.Minutes(roll.Hours.End) - 1f;
        string part = step switch { SchoolStep.Class => "class", SchoolStep.Plays => "river", _ => isMorning ? "morning" : "home" };
        if (!screen.Done.Add(one.Kid.Id + part))
            return;
        screen.QuietUntil = Now + 2700;
        string words = I18n.Get((one.Kid.IsMine ? $"child.school.hello.{part}.v" : "child.hello.other.v") + (1 + turn % 3), one.Kid.Words(me));
        if (step == SchoolStep.Class)
        {
            // in class one turns around and whispers
            one.Stay(2600);
            one.FacingDirection = 2;
        }
        else
        {
            one.Cheer(1100);
            Game1.playSound("dwop");
        }
        one.Say(words);
        if (step == SchoolStep.Class && screen.Done.Add("penny") && Teacher(one.currentLocation) is { } penny)
            Later(screen, 3300, penny, I18n.Get("child.school.penny.welcome.v" + (1 + SchoolBook.Today % 3), new { childName = one.Kid.Name, playerName = me.Name, topic = SchoolLesson.Topic(SchoolLesson.Of(SchoolBook.Today)) }), 3600);
    }

    /// <summary>The class goes on: Penny asks and somebody answers. The same is heard on every screen.</summary>
    private static void Teach(Screen screen, GameLocation place)
    {
        if (screen.Talked == Game1.timeOfDay || place.NameOrUniqueName != SchoolHours.Library || screen.Lines.Count > 0)
            return;
        List<KidPuppet> sitting = screen.All.Where(static one => one.IsSeated).ToList();
        if (sitting.Count == 0 || Game1.timeOfDay / 10 % 2 != 0)
            return;
        screen.Talked = Game1.timeOfDay;
        Random dice = Utility.CreateDaySaveRandom(Game1.timeOfDay, 613);
        KidPuppet one = sitting[dice.Next(sitting.Count)];
        object words = one.Kid.Words(Game1.player);
        NPC? penny = Teacher(place), vincent = In(place, "Vincent"), jas = In(place, "Jas");
        int chance = dice.Next(10);
        if (penny != null && chance < 5 && Quiz.Some(1, dice).FirstOrDefault() is { } quiz)
        {
            Later(screen, 0, penny, quiz.Question, 3000);
            string right = quiz.Answers[quiz.Right].Words, wrong = quiz.Answers[(quiz.Right + 1) % quiz.Answers.Length].Words;
            bool isVincent = vincent != null && dice.Next(3) == 0;
            NPC who = isVincent ? vincent! : jas != null && dice.Next(4) == 0 ? jas : one;
            Later(screen, 3000, who, I18n.Get("child.school.answers", new { answer = isVincent ? wrong : right }), 2200);
            Later(screen, 5300, penny, isVincent ? I18n.Get("child.school.penny.almost", new { answer = right }) : I18n.Get("child.school.penny.right.v" + (1 + dice.Next(3)), new { childName = who.displayName }), 2600);
            return;
        }
        if (penny != null && chance < 7)
        {
            int lesson = SchoolLesson.Of(SchoolBook.Today);
            CloudThought.Show(one, SchoolLesson.PictureOf(lesson), 3600, CloudMood.Sunny);
            Later(screen, 0, penny, I18n.Get("child.school.penny.topic", new { topic = SchoolLesson.Topic(lesson) }), 3600);
            return;
        }
        // what is whispered while Penny writes
        int which = 1 + dice.Next(5);
        NPC? friend = which % 2 == 0 ? jas ?? vincent : vincent ?? jas;
        if (friend == null)
            return;
        Later(screen, 0, friend, I18n.Get($"child.school.whisper.{which}.a", words), 2800);
        Later(screen, 2900, one, I18n.Get($"child.school.whisper.{which}.b", words), 2800);
    }

    /// <summary>By the river the three of them talk about their own things.</summary>
    private static void Play(Screen screen, SchoolRoll roll, GameLocation place)
    {
        if (screen.Talked == Game1.timeOfDay || screen.Lines.Count > 0 || Game1.timeOfDay / 10 % 3 != 0 || !roll.Hours.HasYard || place.NameOrUniqueName != "Town")
            return;
        KidPuppet? one = screen.All.FirstOrDefault(each => each.Room.Count > 0 && Vector2.Distance(each.Tile, Game1.player.Tile) < Ear);
        if (one == null)
            return;
        screen.Talked = Game1.timeOfDay;
        Random dice = Utility.CreateDaySaveRandom(Game1.timeOfDay, 617);
        int which = 1 + dice.Next(6);
        NPC? vincent = In(place, "Vincent"), jas = In(place, "Jas"), friend = which % 2 == 0 ? jas ?? vincent : vincent ?? jas;
        if (friend == null || Vector2.Distance(friend.Tile, one.Tile) > Ear)
            return;
        object words = one.Kid.Words(Game1.player);
        one.Cheer(900);
        Later(screen, 0, one, I18n.Get($"child.school.river.{which}.a", words), 2900);
        Later(screen, 3000, friend, I18n.Get($"child.school.river.{which}.b", words), 2900);
    }

    // ------------------------------------------------------------------ a click
    private static KidPuppet? At(Vector2 world)
    {
        foreach (KidPuppet one in All)
        {
            if (!Screens.Value.Leaving.ContainsKey(one) && Vector2.Distance(one.Tile, Game1.player.Tile) < Reach + (one.IsSeated ? 1f : 0f) && new Rectangle((int)one.Position.X - 8, (int)one.Position.Y - 64, 80, 136).Contains(world))
                return one;
        }
        return null;
    }

    internal static bool IsUnder(Vector2 world) => All.Count > 0 && At(world) != null || SchoolTalk.IsUnder(world);

    internal static bool Press(Vector2 world, Vector2 tile, bool isMouse)
    {
        if (Roll is not { } roll)
            return false;
        if (SchoolTalk.PressPenny(world, tile, isMouse))
            return true;
        if (All.Count == 0 || ((isMouse ? At(world) : null) ?? At(tile * 64f + new Vector2(32f))) is not { } one || StepOf(roll, one, Clock) is not { } step)
            return false;
        one.Stay(1600);
        SchoolTalk.Open(one.Kid, one, step, Clock < SchoolHours.Minutes(roll.Hours.End) - 1f);
        return true;
    }

    // ------------------------------------------------------------------ drawing
    internal static void Draw(SpriteBatch b)
    {
        if (All.Count == 0)
            return;
        if (Game1.currentLocation?.NameOrUniqueName == SchoolHours.Library && Roll is { } roll)
        {
            foreach (KidPuppet one in All)
            {
                if (PupilOf(one.Kid.Id) is { } pupil && SchoolWay.NeedsCushion(pupil))
                    b.Draw(Game1.content.Load<Texture2D>("Maps\\townInterior"), Game1.GlobalToLocal(Game1.viewport, SchoolWay.SeatOf(pupil, roll.Hours).ToVector2() * 64f), Cushion, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 1E-05f);
            }
        }
        foreach (KidPuppet one in All)
            Grandchildren.Draw(b, one);
    }

    internal static void DrawAbove(SpriteBatch b)
    {
        foreach (KidPuppet one in All)
            one.drawAboveAlwaysFrontLayer(b);
    }
}
