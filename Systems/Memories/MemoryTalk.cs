using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Memories;

/// <summary>
/// The neighbors bring up what they have lived with you, without being asked: the scenes of the game and of any other mod,
/// and the moments of your sky. You go by, they turn around, a photo of that day comes out of their head, and they say it.
/// It is a private talk: everybody only sees their own memories.
/// </summary>
internal static class MemoryTalk
{
    internal const int Every = 30;                                  // ticks between looks

    private const double FirstAfterMs = 45000, GapMs = 200000, NearForMs = 900, FriendForMs = 9000, WaitMs = 12000, AnswerMs = 14000;
    private const double WordsAfterMs = 720, GrowMs = 420, LeaveMs = 380;
    private const int MostADay = 3, DaysBetween = 3, OldAfter = 28, AYear = 112, ReplyFriendship = 15;
    private const float Reach = 4.3f;                               // tiles
    private const float ClockWide = 320f;                           // what the clock and the money take of the right side of the screen

    /// <summary>What is being said right now, and until when it can be answered.</summary>
    private sealed class Telling
    {
        public NPC Who = null!;
        public Past Thing = null!;
        public string Words = string.Empty, Place = string.Empty, Date = string.Empty;
        public Texture2D? Photo;
        public CloudNote? Note;
        public double Since, AnswerUntil;
        public double Left = -1;
        public bool IsAnswered;
        public Rectangle Box;                                       // on the screen
    }

    private sealed class Today
    {
        public double Since = -1, NextAt;
        public int Told;
        public readonly Dictionary<string, double> Near = new(StringComparer.Ordinal);
        public Telling? Now;
        public (NPC Who, Past Thing, Task<string?> Answer, double Until)? Waiting;
    }

    private static readonly PerScreen<Today> Days = new(() => new Today());

    /// <summary>What Alive NPCs is told of everybody. It is written here, at an easy moment, because it may be read at any other.</summary>
    private static readonly ConcurrentDictionary<string, string> ForAlive = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, (string Words, double Until)> JustSaid = new(StringComparer.OrdinalIgnoreCase);

    private static double Clock => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static void NewDay()
    {
        Let();
        Days.Value = new Today();
        ForAlive.Clear();
        JustSaid.Clear();
    }

    internal static void Forget()
    {
        Let();
        Days.ResetAllScreens();
        ForAlive.Clear();
        JustSaid.Clear();
        PastBook.Forget();
        SceneIndex.Forget();
        SceneWatch.Forget();
    }

    private static void Let()
    {
        if (Days.Value.Now is { } telling)
        {
            telling.Photo?.Dispose();
            Days.Value.Now = null;
        }
    }

    /// <summary>Whether the words of a memory are being read right now.</summary>
    internal static bool IsTelling => Days.Value.Now is { Left: < 0 };

    // ------------------------------------------------------------------ whether it is the moment
    internal static void Tick()
    {
        Today day = Days.Value;
        double now = Clock;
        if (day.Since < 0)
            (day.Since, day.NextAt) = (now, now + FirstAfterMs);
        if (!TogetherOptions.Current.Memories || Game1.eventUp || !ValleyBuddies.Utilities.Moment.IsFree || Game1.player is not { currentLocation: { } place } me)
            return;
        if (AliveVoice.IsHere)
            Prepare(me, place);
        if (day.Waiting is { } waiting)
        {
            Listen(day, waiting, me, now);
            return;
        }
        if (day.Now != null || TalkAmount.IsSilent || day.Told >= MostADay || now < day.NextAt || Game1.isFestival() || StarBirth.IsBusy || Game1.player.UsingTool)
            return;

        foreach (NPC who in place.characters)
        {
            bool isFriend = NpcActionExecutor.Instance.IsManagedCompanion(who.Name);
            if (!CanTell(who) || Vector2.Distance(who.Tile, me.Tile) > Reach)
            {
                day.Near.Remove(who.Name);
                continue;
            }
            double near = day.Near.GetValueOrDefault(who.Name) + Every * 1000.0 / 60.0;
            day.Near[who.Name] = near;
            if (near < (isFriend ? FriendForMs : NearForMs) || Choose(me, who) is not { } thing)
                continue;
            day.Near.Clear();
            if (AliveVoice.IsHere && AliveVoice.Ask(who.Name, Ask(me, who, thing)) is { } answer)
                day.Waiting = (who, thing, answer, now + WaitMs);
            else
                Tell(day, who, thing, Words(me, who, thing), now);
            return;
        }
    }

    private static bool CanTell(NPC who) =>
        who.IsVillager && !who.IsInvisible && !who.isSleeping.Value && !who.IsEmoting && Utility.isOnScreen(who.Position, 0)
        && !BubbleBreathingDirector.HasActiveBubble(who) && !CloudThought.IsThinking(who.Name) && !Offers(who) && !TogetherModule.Holds(who.Name) && !Evenings.EveningModule.IsAtSupper(who);

    private static bool Offers(NPC who) => Walking.Offering.IsOpen(who);

    /// <summary>Alive NPCs is looking for the words. If it takes too long, the written ones are said.</summary>
    private static void Listen(Today day, (NPC Who, Past Thing, Task<string?> Answer, double Until) waiting, Farmer me, double now)
    {
        if (!waiting.Answer.IsCompleted && now < waiting.Until)
            return;
        bool isHere = ReferenceEquals(waiting.Who.currentLocation, me.currentLocation) && Vector2.Distance(waiting.Who.Tile, me.Tile) < Reach * 2f && CanTell(waiting.Who);
        string? words = waiting.Answer.IsCompleted ? AliveVoice.Read(waiting.Answer) : null;
        if (!isHere && words != null && now < waiting.Until + 60000)
            return;                                 // the words are kept for a while, in case you come back
        day.Waiting = null;
        if (isHere)
            Tell(day, waiting.Who, waiting.Thing, words ?? Words(me, waiting.Who, waiting.Thing), now);
    }

    // ------------------------------------------------------------------ what they remember
    /// <summary>What a neighbor wants to talk about today, if they want to talk about anything.</summary>
    internal static Past? Choose(Farmer me, NPC who)
    {
        if (!me.friendshipData.TryGetValue(who.Name, out Friendship? bond) || bond.Points < NPC.friendshipPointsPerHeartLevel || bond.IsDivorced())
            return null;
        int today = Game1.Date.TotalDays;
        PastPage page = PastBook.Of(me, who.Name);
        if (page.LastTold >= 0 && today - page.LastTold < DaysBetween)
            return null;

        // first what is new, from the newest
        for (int i = page.Things.Count - 1; i >= 0; i--)
        {
            Past thing = page.Things[i];
            if (thing.Kind == Past.Scene && thing.Told == 0 && thing.Day < today)
                return thing;
        }
        // a year ago today
        foreach (Past thing in page.Things)
        {
            if (thing.Day >= 0 && today > thing.Day && (today - thing.Day) % AYear == 0)
                return thing;
        }

        Random dice = Utility.CreateDaySaveRandom(Game1.hash.GetDeterministicHashCode(who.Name + "past"));
        var all = new List<Past>();
        foreach (SkyStar star in SkyMemory.Of(me, who.Name).Stars)
        {
            Past? told = page.Find(Past.Star, star.Kind);
            if (today - star.Day >= 2 && (told == null || today - told.LastTold >= OldAfter * (told.Told + 1)))
                all.Add(told ?? new Past { Kind = Past.Star, Key = star.Kind, Place = star.Place, Day = star.Day, Time = star.Time });
        }
        foreach (Past thing in page.Things)
        {
            if (thing.Kind == Past.Scene && thing.Told > 0 && today - thing.LastTold >= OldAfter * (thing.Told + 1))
                all.Add(thing);
        }
        // what was lived before this mod was looking also counts
        if (SceneIndex.IsReady && dice.Next(2) == 0)
        {
            foreach (SceneOf scene in SceneIndex.SeenWith(me, who.Name))
            {
                if (page.Find(Past.Scene, scene.Id) == null)
                    all.Add(new Past { Kind = Past.Scene, Key = scene.Id, Place = scene.Place });
            }
        }
        return all.Count == 0 ? null : all[dice.Next(all.Count)];
    }

    /// <summary>The written words for a memory.</summary>
    internal static string Words(Farmer me, NPC who, Past thing)
    {
        var tokens = new { playerName = GrownChildRegistryService.ResolveFarmerAddressName(who, me), where = Where(me, who, thing.Place) };
        int days = thing.Day < 0 ? OldAfter : Game1.Date.TotalDays - thing.Day;
        if (days >= AYear && days % AYear == 0)
            return I18n.Get("past.year", tokens);
        if (thing.Kind == Past.Star)
            return I18n.Has("past.star." + thing.Key) ? I18n.Get("past.star." + thing.Key, tokens) : I18n.Get("past.old.v1", tokens);
        if (who.Age == NPC.child)
            return Any("past.kid.v", 4);

        // their own words of that day, the photo, what only a couple says, or how long ago it was
        int dice = Game1.random.Next(100);
        if (dice < 38 && SceneIndex.Find(thing.Key) is { } scene && SceneIndex.QuoteOf(scene) is { } quote)
            return I18n.Get("past.quote.v" + Game1.random.Next(1, 5), new { tokens.playerName, tokens.where, quote });
        if (dice < 60 && PhotoFor(me, who, thing) != null)
            return Any("past.photo.v", 4);
        if (dice < 84 && me.friendshipData.TryGetValue(who.Name, out Friendship? bond) && (bond.IsDating() || bond.IsEngaged() || bond.IsMarried() && !bond.RoommateMarriage))
            return Any("past.love.v", 5);
        return days >= OldAfter ? Any("past.old.v", 4) : Any("past.scene.v", 8);

        string Any(string stem, int many) => I18n.Get(stem + Game1.random.Next(1, many + 1), tokens);
    }

    /// <summary>Where it was, as somebody says it when they remember it: nobody calls their own room by its name.</summary>
    private static string Where(Farmer me, NPC who, string place)
    {
        if (who.GetData()?.Home is { } homes)
        {
            foreach (var home in homes)
            {
                if (home.Location == place || home.Location == "SebastianRoom" && place == "ScienceHouse")
                    return I18n.Get("past.at.mine");
            }
        }
        if (place == me.homeLocation.Value && me.spouse == who.Name)
            return I18n.Get("past.at.home");
        string key = "past.at." + place.ToLowerInvariant();
        if (I18n.Has(key))
            return I18n.Get(key);
        string at = PlaceNames.BeingAt(place);
        return at == I18n.Get("outing.at.scenic") ? I18n.Get("past.at.unknown") : at;
    }

    // ------------------------------------------------------------------ telling it
    private static void Tell(Today day, NPC who, Past thing, string words, double now)
    {
        Farmer me = Game1.player;
        day.Told++;
        day.NextAt = now + GapMs;
        Say(day, who, thing, words, now);

        PastPage page = PastBook.Of(me, who.Name);
        if (!page.Things.Contains(thing))
            page.Things.Add(thing);
        thing.Told++;
        thing.LastTold = page.LastTold = Game1.Date.TotalDays;
        PastBook.Keep(me, page);
        ModEntry.ModMonitor?.Log($"[Memories] {who.Name} brings up {thing.Kind} {thing.Key}: {words}", LogLevel.Trace);
    }

    private static void Say(Today day, NPC who, Past thing, string words, double now)
    {
        Farmer me = Game1.player;
        Let();
        TalkAmount.LeaveTheSkyTo(who);
        double lasts = CloudNote.TimeFor(words) + 1600;
        string? photo = PhotoFor(me, who, thing);
        day.Now = new Telling
        {
            Who = who,
            Thing = thing,
            Words = words,
            Place = PlaceNames.Name(thing.Place),
            Date = thing.Day < 0 ? string.Empty : WorldDate.ForDaysPlayed(thing.Day).Localize(),
            Photo = photo == null ? null : SkyShot.Develop(photo),
            Since = now,
            AnswerUntil = now + lasts + AnswerMs
        };
        who.faceTowardFarmerForPeriod((int)lasts, 5, false, me);
        BubbleBreathingDirector.Instance.RecordSpeech(who.currentLocation, who, ModEntry.CurrentTick, (int)lasts, isPrioritySpeech: true);
        JustSaid[who.Name] = (words, now + lasts + AnswerMs * 4);
        if (day.Now.Photo != null)
            Game1.playSound("cameraNoise");
    }

    private static string? PhotoFor(Farmer me, NPC who, Past thing)
    {
        if (thing.Kind == Past.Scene)
            return PastBook.PhotoOf(me, thing.Photo);
        List<SkyStar> stars = SkyMemory.Of(me, who.Name).Stars;
        for (int i = 0; i < stars.Count; i++)
        {
            if (stars[i].Kind == thing.Key)
                return SkyMemory.PhotoOf(me, who.Name, i);
        }
        return null;
    }

    /// <summary>Makes somebody bring up a memory at once, for the tests.</summary>
    internal static bool TellNow(NPC who)
    {
        if (Choose(Game1.player, who) is not { } thing)
            return false;
        Tell(Days.Value, who, thing, Words(Game1.player, who, thing), Clock);
        return true;
    }

    // ------------------------------------------------------------------ answering
    /// <summary>
    /// A click on whoever has just said something: they want to know if you remember it too. The doors and everything else go
    /// first here as well, so <paramref name="isFree"/> is whether there is nothing under the pointer.
    /// </summary>
    internal static bool Answer(ICursorPosition cursor, bool isFree)
    {
        if (Fresh() is not { } telling)
            return false;
        NPC who = telling.Who;
        Vector2 world = cursor.AbsolutePixels, tile = cursor.GrabTile;
        bool isOnThem;
        if (DevicePieces.WasMouseVisible)
        {
            var screen = new Point((int)world.X - Game1.viewport.X, (int)world.Y - Game1.viewport.Y);
            isOnThem = TogetherModule.IsOn(who.Position, world) ? Walking.MakeWay.IsFor(who, cursor) : isFree && telling.Left < 0 && telling.Box.Contains(screen);
        }
        else
        {
            isOnThem = who.GetBoundingBox().Intersects(new Rectangle((int)tile.X * 64, (int)tile.Y * 64, 64, 64)) && Walking.MakeWay.IsFor(who, cursor);
        }
        if (!isOnThem)
            return false;
        AskBack(telling);
        return true;
    }

    /// <summary>The same for whoever the farmer has walked up to on a phone, where there is no pointer to look at any more.</summary>
    internal static bool Meets(NPC who)
    {
        if (Fresh() is not { } telling || !ReferenceEquals(telling.Who, who))
            return false;
        AskBack(telling);
        return true;
    }

    /// <summary>What somebody near has just remembered, while it can still be answered.</summary>
    private static Telling? Fresh()
    {
        // with Alive NPCs the talk goes on in its own box, and it already knows what it is about
        if (Days.Value.Now is not { IsAnswered: false } telling || Clock > telling.AnswerUntil || Clock - telling.Since < WordsAfterMs || Game1.player.ActiveObject != null || AliveVoice.IsHere)
            return null;
        return ReferenceEquals(telling.Who.currentLocation, Game1.currentLocation) && Vector2.Distance(telling.Who.Tile, Game1.player.Tile) <= 3f ? telling : null;
    }

    private static void AskBack(Telling telling)
    {
        NPC who = telling.Who;
        telling.IsAnswered = true;
        Leave(telling);
        var answers = new[]
        {
            new Response("past_always", I18n.Get("past.answer.always")),
            new Response("past_good", I18n.Get("past.answer.good")),
            new Response("past_tell", I18n.Get("past.answer.tell"))
        };
        Game1.currentLocation.createQuestionDialogue(I18n.Get("past.ask.v" + Game1.random.Next(1, 4)), answers, (_, key) => Reply(who, key), who);
        CloudWheel.TakeOver(who, everyAnswer: true);
    }

    private static void Reply(NPC who, string key)
    {
        if (key is not ("past_always" or "past_good" or "past_tell"))
            return;
        Game1.player.changeFriendship(ReplyFriendship, who);
        who.doEmote(key == "past_always" ? 20 : 32);
        string line = I18n.Get($"past.reply.{key[5..]}.v{Game1.random.Next(1, 4)}", new { playerName = GrownChildRegistryService.ResolveFarmerAddressName(who, Game1.player) });
        DelayedAction.functionAfterDelay(() =>
        {
            if (Context.IsWorldReady && ReferenceEquals(who.currentLocation, Game1.currentLocation))
                ModEntry.ConversationBridge.ShowCompanionBubble(who, line, 4600);
        }, 900);
    }

    // ------------------------------------------------------------------ for Alive NPCs
    internal static void Refresh(string who) => ForAlive.TryRemove(who, out _);

    /// <summary>Writes, one at a time, what those around you remember, so it is ready when Alive NPCs asks.</summary>
    private static void Prepare(Farmer me, GameLocation place)
    {
        foreach (NPC who in place.characters)
        {
            if (!who.IsVillager || ForAlive.ContainsKey(who.Name) || Vector2.Distance(who.Tile, me.Tile) > 7f)
                continue;
            var block = new StringBuilder();
            int told = 0;
            PastPage page = PastBook.Of(me, who.Name);
            for (int i = page.Things.Count - 1; i >= 0 && told < 3; i--)
            {
                if (page.Things[i].Kind == Past.Scene && Describe(me, page.Things[i], 4, 420) is { Length: > 0 } scene)
                {
                    block.Append(scene);
                    told++;
                }
            }
            if (told == 0)
            {
                foreach (SceneOf scene in SceneIndex.SeenWith(me, who.Name))
                {
                    if (told++ >= 2)
                        break;
                    block.Append(Describe(me, new Past { Key = scene.Id, Place = scene.Place }, 4, 420));
                }
            }
            ForAlive[who.Name] = block.ToString();
            return;
        }
    }

    private static string Describe(Farmer me, Past thing, int lines, int letters)
    {
        if (SceneIndex.Find(thing.Key) is not { } scene)
            return string.Empty;
        string digest = SceneIndex.DigestOf(scene, lines, letters);
        return digest.Length == 0 ? string.Empty : $"- {When(thing)}, {PlaceNames.BeingAt(thing.Place)}, with {me.displayName}. Some of what was said:\n{digest}";
    }

    private static string When(Past thing)
    {
        if (thing.Day < 0)
            return "Some time ago";
        int days = Game1.Date.TotalDays - thing.Day;
        return days <= 0 ? "Today" : days == 1 ? "Yesterday" : days < OldAfter ? $"{days} days ago" : days < AYear ? "A season ago or more" : "More than a year ago";
    }

    /// <summary>What Alive NPCs reads first: what somebody has just said by themselves, so the talk goes on from there.</summary>
    internal static string JustSaidBy(string who) => TogetherOptions.Current.Memories && JustSaid.TryGetValue(who, out var said) && Clock < said.Until
        ? "[WHAT YOU HAVE JUST SAID] A moment ago you went up to the farmer and brought up a memory by yourself, saying: \"" + said.Words + "\" If they answer, go on talking about it.\n"
        : string.Empty;

    /// <summary>What Alive NPCs reads at the end: the scenes they have lived with this farmer, of the game or of any other mod.</summary>
    internal static string ScenesOf(string who) => TogetherOptions.Current.Memories && ForAlive.TryGetValue(who, out string? scenes) && scenes.Length > 0
        ? "[SCENES THAT YOU HAVE LIVED WITH THE FARMER]\nThey are true and you remember them. You may mention them when it fits:\n" + scenes
        : string.Empty;

    /// <summary>What Alive NPCs is asked for when somebody is about to bring up a memory.</summary>
    private static string Ask(Farmer me, NPC who, Past thing)
    {
        string memory = thing.Kind == Past.Scene
            ? Describe(me, thing, 9, 900)
            : $"- {When(thing)}, {PlaceNames.BeingAt(thing.Place)}, with {me.displayName}: {(SkyKinds.TryGet(thing.Key, out SkyMoment moment) ? moment.Text : thing.Key)}.\n";
        if (memory.Length == 0)
            memory = $"- {When(thing)}, {PlaceNames.BeingAt(thing.Place)}: a scene that you lived with {me.displayName}.\n";
        return "[A MEMORY OF YOURS]\n" + memory
            + $"You run into {me.displayName} now and, without being asked, YOU bring this memory up. Say only that: ONE or TWO short natural sentences, at most 30 words, in {I18n.EnglishNameOf(I18n.GetActiveLanguageCode())}, "
            + "in your own voice, mentioning something concrete from the memory and how you feel about it now. Do not greet, do not ask them to come with you, do not describe actions, and do not invent anything that did not happen.";
    }

    // ------------------------------------------------------------------ drawing
    private static void Leave(Telling telling)
    {
        if (telling.Left >= 0)
            return;
        telling.Left = Clock;
        telling.Note?.Leave(Clock);
    }

    internal static void Draw(SpriteBatch b)
    {
        Today day = Days.Value;
        if (day.Now is not { } telling)
            return;
        double now = Clock, age = now - telling.Since;
        NPC who = telling.Who;
        bool isHere = ReferenceEquals(who.currentLocation, Game1.currentLocation) && !who.IsInvisible && !Game1.eventUp;
        if (!isHere || telling.Left >= 0 && now - telling.Left > LeaveMs && now > telling.AnswerUntil)
        {
            Let();
            return;
        }
        if (telling.Left >= 0 && now - telling.Left > LeaveMs + 80)
            return;                                 // the words are gone, and there is still time to answer

        float wide = Game1.viewport.Width;
        Vector2 head = CloudSpeech.HeadOf(who);
        telling.Note ??= new CloudNote(who, telling.Words, MoodOf(telling.Thing), 420);
        CloudNote note = telling.Note;
        int px = telling.Photo == null ? 0 : Game1.viewport.Width >= 1700 ? 3 : 2;
        var frame = new Point(SkyShot.Wide * px + 20, SkyShot.Tall * px + 10 + 26 * px);
        float half = Math.Max(note.Width, px == 0 ? 0 : frame.X) / 2f;
        float x = Math.Clamp(head.X, half + 24f, Math.Max(half + 24f, wide - half - 24f)), y = head.Y - note.Height / 2f - 46f;
        bool isBeside = px > 0 && y - note.Height / 2f - frame.Y < 8f;
        var middle = new Vector2(x, Math.Max(note.Height / 2f + 30f, y));

        if (px > 0)
        {
            // over the words, or at their side when there is no room above: where the clock of the game does not cover it
            float aside = (note.Width + frame.X) / 2f + 16f, end = wide - ClockWide;
            bool isAfter = middle.X + aside + frame.X / 2f < end || middle.X - aside - frame.X / 2f < 12f;
            Vector2 place = isBeside
                ? new Vector2(isAfter ? middle.X + aside : middle.X - aside, Math.Max(frame.Y / 2f + 12f, middle.Y))
                : middle - new Vector2(0f, (note.Height + frame.Y) / 2f + 4f);
            float grown = (float)Math.Clamp(age / GrowMs, 0, 1) - 1f, swell = 1f + 2.4f * grown * grown * grown + 1.4f * grown * grown, gone = telling.Left < 0 ? 0f : (float)Math.Clamp((now - telling.Left) / LeaveMs, 0, 1);
            DrawPhoto(b, telling, Vector2.Lerp(head, place, Math.Clamp(swell, 0f, 1f)) + new Vector2(0f, MathF.Sin((float)now * 0.0017f) * 3f - gone * 14f), frame, px, swell, 1f - gone);
        }
        if (age >= (px > 0 ? WordsAfterMs : 0))
            note.Draw(b, middle, head + new Vector2(0f, 6f), now);
        telling.Box = new Rectangle((int)(middle.X - note.Width / 2f), (int)(middle.Y - note.Height / 2f), note.Width, note.Height);

        if (telling.Left < 0 && (age > CloudNote.TimeFor(telling.Words) + 1600 || Game1.activeClickableMenu != null && !Context.IsMultiplayer && age > WordsAfterMs || Vector2.Distance(who.Tile, Game1.player.Tile) > 11f))
            Leave(telling);
    }

    private static CloudMood MoodOf(Past thing) => thing.Kind == Past.Star && SkyKinds.TryGet(thing.Key, out SkyMoment moment) ? moment.Mood : CloudMood.Shiny;

    /// <summary>The photo of that day, on thick paper, with the place and the date under it.</summary>
    private static void DrawPhoto(SpriteBatch b, Telling telling, Vector2 middle, Point frame, int px, float scale, float seen)
    {
        if (scale <= 0.02f || telling.Photo is not { IsDisposed: false } photo)
            return;
        int width = (int)(frame.X * scale), height = (int)(frame.Y * scale), edge = Math.Max(2, (int)(4 * scale));
        var paper = new Rectangle((int)(middle.X - width / 2f), (int)(middle.Y - height / 2f), width, height);
        Fill(b, new Rectangle(paper.X - edge + 6, paper.Y - edge + 10, width + edge * 2, height + edge * 2), Color.Black * (0.22f * seen));
        Fill(b, new Rectangle(paper.X - edge, paper.Y - edge, width + edge * 2, height + edge * 2), new Color(98, 66, 48) * seen);
        Fill(b, paper, new Color(253, 247, 230) * seen);
        int room = (int)(10 * scale);
        var picture = new Rectangle(paper.X + room, paper.Y + room, (int)(SkyShot.Wide * px * scale), (int)(SkyShot.Tall * px * scale));
        b.Draw(photo, picture, Color.White * seen);

        // the place, and the date under it
        float under = (paper.Bottom - picture.Bottom) / 2f;
        bool isDated = telling.Date.Length > 0;
        Write(telling.Place, new Color(104, 72, 56), 0.95f, picture.Bottom + (isDated ? under * 0.62f : under));
        if (isDated)
            Write(telling.Date, new Color(150, 112, 88), 0.8f, picture.Bottom + under * 1.38f);

        void Write(string text, Color ink, float most, float y)
        {
            Vector2 size = Game1.smallFont.MeasureString(text);
            float letter = Math.Min(most, (frame.X - 20f) / Math.Max(1f, size.X)) * scale;
            b.DrawString(Game1.smallFont, text, new Vector2(paper.Center.X, y), ink * seen, 0f, size / 2f, letter, SpriteEffects.None, 1f);
        }
    }

    private static void Fill(SpriteBatch b, Rectangle area, Color color) => b.Draw(Game1.staminaRect, area, color);
}
