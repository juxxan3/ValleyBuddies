using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.HatFriend;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Mishaps;

/// <summary>
/// The little disasters of a house: who runs the farm says when, and the computer of the farmer they happen to shows them,
/// waits for their hands and tells how it ended.
/// </summary>
internal static class MishapModule
{
    /// <summary>For the computer of another player: this begins in their house.</summary>
    public sealed class Note
    {
        public string Id { get; set; } = string.Empty;
        public string Who { get; set; } = string.Empty;
    }

    /// <param name="Make">A new one.</param>
    /// <param name="Fits">When it may come by itself; nothing for the ones that another part of the mod begins.</param>
    /// <param name="Out">Where it can happen on a walk; nothing for the ones of the house.</param>
    private sealed record Kind(Func<Mishap> Make, Func<FarmHouse, Farmer, NPC, int, bool>? Fits = null, Func<GameLocation, bool>? Out = null)
    {
        internal bool CanBeIn(GameLocation place) => Out?.Invoke(place) ?? place is FarmHouse;
    }

    private static readonly Dictionary<string, Kind> Kinds = new(StringComparer.Ordinal)
    {
        // the ones that were only words before
        ["burned_breakfast"] = new(static () => new BurnedPan()),
        ["kitchen_taste_test"] = new(static () => new SoupTaste()),
        ["house_bug_scare"] = new(static () => new BugHunt(), static (house, _, _, _) => true),
        ["home_snack_craving"] = new(static () => new SnackTime(), static (_, _, _, time) => time is >= 1500 and <= 2130),

        // the new ones
        ["roof_leak"] = new(static () => new RoofLeak(), static (house, _, _, _) => Game1.IsRainingHere(Game1.getFarm())),
        ["too_much_soap"] = new(static () => new TooMuchSoap(), static (_, _, _, _) => true),
        ["hiccups"] = new(static () => new Hiccups(), static (_, _, _, _) => true),
        ["stuck_jar"] = new(static () => new StuckJar(), static (_, _, _, _) => true),
        ["lost_keys"] = new(static () => new LostKeys(), static (house, _, _, _) => LostKeys.Places(house).Count >= 3),
        ["tv_antenna"] = new(static () => new Antenna(), static (house, _, _, _) => Antenna.SetIn(house) != null),
        ["hen_inside"] = new(static () => new HenInside(), static (_, _, _, time) => time < 1900 && HenInside.Pick() != null),
        ["flour_cloud"] = new(static () => new FlourCloud(), static (_, _, _, time) => time < 2100),
        ["sleepwalk"] = new(static () => new Sleepwalk()),

        // on a walk
        ["shiny_farm_find"] = new(static () => new ShinyFind(), Out: static place => place.IsOutdoors),
        ["mischievous_animal"] = new(static () => new PocketThief(), Out: static place => place is Farm or AnimalHouse),
        ["trail_stumble"] = new(static () => new Stumble(), Out: static place => place.IsOutdoors),
        ["wildflower_crown"] = new(static () => new FlowerCrown(), Out: static place => place.IsOutdoors),
        ["dropped_keepsake"] = new(static () => new LuckyClover(), Out: static place => place.IsOutdoors),
        ["spontaneous_view"] = new(static () => new SunsetPhoto(), Out: static place => place.IsOutdoors),
        ["kind_umbrella_share"] = new(static () => new SharedUmbrella(), Out: static place => place.IsOutdoors)
    };

    private sealed class Stage
    {
        public Mishap? Now;
        public readonly HatShow Show = new();
        public bool IsTold;

        /// <summary>What the farm asked for while this farmer had a menu open or was still coming in: it waits a little.</summary>
        public (string Id, string Who, ulong Until)? Asked;

        /// <summary>The farmer has a crown of flowers on until tomorrow.</summary>
        public bool HasCrown;

        /// <summary>What somebody wears until tomorrow because of what happened, by their name.</summary>
        public readonly Dictionary<string, string> Worn = new(StringComparer.Ordinal);
    }

    private static readonly PerScreen<Stage> Stages = new(static () => new Stage());

    private static IMonitor _monitor = null!;

    /// <summary>Whether something is going on right now on this screen.</summary>
    internal static bool IsOn => Stages.Value.Now != null;

    internal static Mishap? Now => Stages.Value.Now;

    internal static IEnumerable<string> Ids => Kinds.Keys;

    internal static void Initialize(IModHelper helper, IMonitor monitor)
    {
        _monitor = monitor;
        TogetherPost.On<Note>("Mishap", static (_, note) =>
        {
            if (Game1.getCharacterFromName(note.Who, mustBeVillager: false) is { } who && !Open(note.Id, who))
                Stages.Value.Asked = (note.Id, note.Who, ModEntry.CurrentTick + 900);
        });
        helper.ConsoleCommands.Add("vb_mishap", "Something goes wrong at home. Usage: vb_mishap <id> [who] | list | stop | book", (_, args) =>
        {
            if (!Context.IsWorldReady)
                return;
            string what = args.Length > 0 ? args[0] : "list";
            NPC? who = args.Length > 1 ? Game1.getCharacterFromName(args[1]) : Game1.player.getSpouse();
            switch (what)
            {
                case "list":
                    monitor.Log(string.Join(", ", Kinds.Keys), LogLevel.Info);
                    break;
                case "stop":
                    Stop();
                    break;
                case "book":
                    MishapBook book = MishapBook.Read(Game1.player);
                    monitor.Log($"last: {book.Last} ({book.How}), day {book.Day}; {string.Join(", ", book.Times.Select(static pair => $"{pair.Key} x{pair.Value}"))}; guests: {string.Join(", ", book.Guests)}", LogLevel.Info);
                    break;
                default:
                    monitor.Log(who == null ? "There is nobody at home." : Open(what, who) ? $"{what} begins." : $"{what} cannot begin here.", LogLevel.Info);
                    break;
            }
        });
    }

    // ------------------------------------------------------------------ when
    /// <summary>Whether this one is told in the room and not only with words.</summary>
    internal static bool Has(string id) => Kinds.ContainsKey(id);

    /// <summary>
    /// Whoever runs the farm asks for one, for a farmer who is with them. False when it cannot be, and then it is as if nothing
    /// had been said.
    /// </summary>
    internal static bool Begin(string id, NPC who, Farmer owner)
    {
        if (!Kinds.TryGetValue(id, out Kind? kind) || who.currentLocation is not { } place || !kind.CanBeIn(place) || !ReferenceEquals(place, owner.currentLocation) || Puppet.Holds(who.Name))
            return false;
        if (owner.IsLocalPlayer)
        {
            if (!Open(id, who))
                return false;
            LivingEventManager.Instance.RecordEventTriggered(id, owner.UniqueMultiplayerID);
            return true;
        }
        LivingEventManager.Instance.RecordEventTriggered(id, owner.UniqueMultiplayerID);
        NpcAnimationService.StopAnimationCleanly(who);
        if (who.isSleeping.Value)
            who.isSleeping.Value = false;
        Puppet.Keep(who);                           // until their computer says where to go
        TogetherPost.Send("Mishap", new Note { Id = id, Who = who.Name }, owner.UniqueMultiplayerID);
        return true;
    }

    /// <summary>Between two things that go wrong at home there are at least two days when nothing does.</summary>
    private const int Rest = 3;

    /// <summary>The days since something last went wrong at home. What happens on a walk does not count: a house has its own calm.</summary>
    private static int CalmAtHome(MishapBook book)
    {
        int last = book.Days.Where(static pair => Kinds.TryGetValue(pair.Key, out Kind? kind) && kind.Out == null).Select(static pair => pair.Value).DefaultIfEmpty(-1).Max();
        return last < 0 ? 5 : MishapBook.Today - last;
    }

    /// <summary>
    /// Whether it has been long enough for this one: nine days since the last time, and two calm days at home. Everybody who
    /// starts one has to ask, also those who throw their own dice, like breakfast.
    /// </summary>
    internal static bool IsTime(string id, Farmer owner)
    {
        if (!Kinds.TryGetValue(id, out Kind? kind))
            return true;
        MishapBook book = MishapBook.Read(owner);
        return book.DaysSince(id) >= 9 && (kind.Out != null || CalmAtHome(book) >= Rest);
    }

    /// <summary>
    /// They are at home with nothing to do, and the farmer is there too: now and then something goes wrong. The longer the calm
    /// has lasted the easier it is, and what has been seen the least comes first.
    /// </summary>
    internal static bool Chance(Farmer owner, NPC who, FarmHouse house)
    {
        MishapBook book = MishapBook.Read(owner);
        int calm = CalmAtHome(book), time = Game1.timeOfDay;
        if (calm < Rest || Game1.random.NextDouble() > 0.012 * Math.Min(calm, 8) * ValleyPacingDirector.Instance.MicroEventProbabilityFactor)
            return false;
        foreach ((string id, _) in Kinds.Where(pair => pair.Value.Fits?.Invoke(house, owner, who, time) == true && book.DaysSince(pair.Key) >= 9)
                     .OrderBy(pair => book.TimesOf(pair.Key)).ThenBy(static _ => Game1.random.Next()).ToList())
        {
            if (LivingEventManager.Instance.CanTriggerNow(id, owner, who))
                return Begin(id, who, owner);
        }
        return false;
    }

    /// <summary>Once in a long while, whoever sleeps gets up without waking.</summary>
    internal static bool WalksAsleep(Farmer owner, NPC who)
    {
        MishapBook book = MishapBook.Read(owner);
        return Game1.timeOfDay is >= 2230 and < 2500 && (book.Day < 0 || MishapBook.Today - book.Day >= Rest) && book.DaysSince("sleepwalk") >= 20
            && Game1.random.NextDouble() < 0.02 * ValleyPacingDirector.Instance.MicroEventProbabilityFactor
            && LivingEventManager.Instance.CanTriggerNow("sleepwalk", owner, who) && Begin("sleepwalk", who, owner);
    }

    /// <summary>
    /// What they say about it later: that night, before going to sleep, or the next morning if nothing was said. Nothing when
    /// there is nothing to remember, or when it was left in the middle.
    /// </summary>
    internal static string? Memory(Farmer me, NPC who, bool isMorning)
    {
        MishapBook book = MishapBook.Read(me);
        if (book.IsTold || book.With != who.Name || book.How is "left" or "" || book.Day != MishapBook.Today - (isMorning ? 1 : 0) || !isMorning && book.Last == "sleepwalk")
            return null;
        string key = "mishap.after." + book.Last;
        if (I18n.Has($"{key}.{book.How}"))
            key += "." + book.How;
        if (!I18n.Has(key))
            return null;
        if (!isMorning)
        {
            book.IsTold = true;
            book.Write(me);
        }
        return I18n.Get(key, new { playerName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(who, me), npcName = who.displayName });
    }

    // ------------------------------------------------------------------ on the computer of the farmer
    internal static bool Open(string id, NPC who)
    {
        Stage stage = Stages.Value;
        if (stage.Now != null || !Kinds.TryGetValue(id, out Kind? kind) || Game1.currentLocation is not { } place || !ReferenceEquals(who.currentLocation, place)
            || !Moment.IsFree || GameHost.IsOn || Childhood.HideAndSeek.IsOn || HatFriendModule.HasTheFloor)
            return false;
        Mishap scene = kind.Make();
        (scene.Id, scene.Who, scene.Me, scene.Place) = (id, who, Game1.player, place);
        scene.Look();
        NpcAnimationService.StopAnimationCleanly(who);
        if (who.isSleeping.Value)
            who.isSleeping.Value = false;
        CloudThought.Let(who.Name);
        Puppet.Stay(who, who.FacingDirection);
        (stage.Now, stage.IsTold) = (scene, false);
        stage.Show.Start(Life(stage, scene));
        return true;
    }

    private static IEnumerator Life(Stage stage, Mishap scene)
    {
        yield return scene.Tale();
        stage.IsTold = true;
    }

    /// <summary>It ends here, in the middle or because it was over.</summary>
    internal static void Stop()
    {
        Stage stage = Stages.Value;
        if (stage.Now is not { } scene)
            return;
        stage.Now = null;
        stage.Show.Stop();
        Parts.Do("Mishap", static each => each.End(), scene);
        Puppet.Let(scene.Who);
        if (!Context.IsWorldReady)
            return;
        MishapBook book = MishapBook.Read(scene.Me);
        book.Lived(scene.Id, scene.Outcome.Length > 0 ? scene.Outcome : stage.IsTold ? "done" : "left", scene.Who.Name);
        book.Write(scene.Me);
    }

    internal static void Tick()
    {
        Stage stage = Stages.Value;
        if (stage.Now == null && stage.Asked is { } asked && ModEntry.CurrentTick % 20 == 0
            && (ModEntry.CurrentTick > asked.Until || Game1.getCharacterFromName(asked.Who, mustBeVillager: false) is not { } late || Open(asked.Id, late)))
            stage.Asked = null;
        if (stage.Now is not { } scene)
            return;
        if (!ReferenceEquals(Game1.currentLocation, scene.Place) || !ReferenceEquals(scene.Who.currentLocation, scene.Place) || Game1.eventUp || Game1.newDay
            || Game1.timeOfDay >= 2550 || GameHost.IsOn || stage.Show.IsOver || scene is WalkMishap && Vector2.Distance(scene.Who.Position, scene.Me.Position) > 1500f)
        {
            Stop();
            return;
        }
        if (Game1.paused || !Context.IsMultiplayer && Game1.activeClickableMenu != null)
            return;
        double ms = Math.Min(50.0, Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds);
        scene.Clock += ms;
        scene.Tick(ms);
        Puppet.Keep(scene.Who);
        try
        {
            stage.Show.Tick(scene.Clock);
        }
        catch (Exception ex)
        {
            // whatever it was, nobody stays frozen in the kitchen
            _monitor.Log($"What was happening at home ({scene.Id}) had to stop: {ex}", LogLevel.Warn);
            Stop();
        }
    }

    // ------------------------------------------------------------------ hands
    internal static bool IsUnder(Vector2 world) => Stages.Value.Now?.IsUnder(world) == true;

    internal static bool Press(Vector2 world, Vector2 tile, bool isMouse) =>
        Stages.Value.Now is { } scene && scene.Press(isMouse ? world : tile * 64f + new Vector2(32f), isMouse);

    // ------------------------------------------------------------------ what stays until tomorrow
    internal static void Wear(NPC who, string piece) => Stages.Value.Worn[who.Name] = piece;

    internal static void WearCrown() => Stages.Value.HasCrown = true;

    internal static void NewDay()
    {
        Stages.Value.Worn.Clear();
        Stages.Value.HasCrown = false;
    }

    internal static void Forget()
    {
        Stage stage = Stages.Value;
        stage.Now = null;
        stage.Show.Stop();
        Stages.ResetAllScreens();
    }

    // ------------------------------------------------------------------ drawing
    internal static void Draw(SpriteBatch b, GameLocation place)
    {
        Stage stage = Stages.Value;
        if (stage.Worn.Count > 0)
        {
            foreach (NPC somebody in place.characters)
            {
                if (stage.Worn.TryGetValue(somebody.Name, out string? piece))
                    DrawBandage(b, somebody, piece);
            }
        }
        if (stage.HasCrown)
            DrawCrown(b, Game1.player);
        if (stage.Now is not { } scene)
            return;
        foreach (Thing thing in scene.Things)
            thing.Draw(b, scene.Clock);
        scene.Draw(b);
    }

    internal static void DrawAbove(SpriteBatch b)
    {
        if (Stages.Value.Now is not { } scene)
            return;
        if (Moment.IsFree)
        {
            foreach (Thing thing in scene.Things)
                thing.DrawArrow(b, scene.Clock);
        }
        scene.DrawAbove(b);
    }

    /// <summary>On the hair of the farmer, or on the hat.</summary>
    private static void DrawCrown(SpriteBatch b, Farmer me)
    {
        if (Game1.eventUp || me.swimming.Value || me.isRidingHorse() || me.isInBed.Value || me.hidden.Value)
            return;
        MishapArt.Piece piece = MishapArt.Pieces["crown"];
        int frame = me.FarmerSprite.CurrentFrame, bob = frame >= 0 && frame < FarmerRenderer.featureYOffsetPerFrame.Length ? FarmerRenderer.featureYOffsetPerFrame[frame] * 4 : 0;
        float aside = me.FacingDirection switch { 1 => 2f, 3 => -2f, _ => 0f }, thin = me.FacingDirection is 1 or 3 ? 2.9f : 3.2f;
        Vector2 at = me.getLocalPosition(Game1.viewport) + new Vector2(32f + aside, -69f + bob);
        b.Draw(MishapArt.Sheet, at, piece.Frame(0), Color.White, 0f, new Vector2(piece.Width, piece.Height) / 2f, new Vector2(thin, 3.2f), SpriteEffects.None, me.getDrawLayer() + 6E-05f);
    }

    /// <summary>On the hand that they burned, for the rest of the day.</summary>
    private static void DrawBandage(SpriteBatch b, NPC who, string name)
    {
        if (who.IsInvisible || who.Sprite is not { SpriteWidth: 16, SpriteHeight: 32 } || who.isSleeping.Value || !Utility.isOnScreen(who.Position, 128) || who.FacingDirection == 0)
            return;
        MishapArt.Piece piece = MishapArt.Pieces[name];
        // the arms swing one pixel up and down at each step
        int step = who.isMoving() ? who.Sprite.CurrentFrame % 4 % 2 : 0;
        float x = who.FacingDirection switch { 2 => 12f, 1 => 34f, _ => 30f };
        Vector2 at = Game1.GlobalToLocal(Game1.viewport, who.Position + new Vector2(x, 26f - step * 4f + who.yJumpOffset));
        b.Draw(MishapArt.Sheet, at, piece.Frame(0), Color.White, 0f, new Vector2(piece.Width, piece.Height) / 2f, name == "on_big" ? 3.2f : 2.6f, SpriteEffects.None, (who.StandingPixel.Y + 1) / 10000f);
    }
}
