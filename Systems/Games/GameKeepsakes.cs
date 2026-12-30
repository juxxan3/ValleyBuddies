using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Objects;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// What is kept of each game: the first time one is finished, whoever played gives a small thing for the house. It stands on
/// the floor or on a table, and when it is touched it plays for a moment and remembers with whom it was.
/// </summary>
internal static class GameKeepsakes
{
    /// <summary>What the other players are told: one of them has been touched there.</summary>
    public sealed class Note
    {
        public string Place { get; set; } = string.Empty;
        public int X { get; set; }
        public int Y { get; set; }
    }

    private const string Prefix = "juxxan.valleybuddies_Game_", TextureName = "Mods/juxxan.valleybuddies/GameKeepsakes";
    private const string WhoKey = "juxxan.valleybuddies/PlayedWith", DayKey = "juxxan.valleybuddies/PlayedOn", GivenKey = "juxxan.valleybuddies/GameKeepsakes";
    private const int Wide = 16, Tall = 32, FlightTicks = 44;
    private const float Reach = 330f, FlightMs = 660f;

    private static readonly Rectangle Pebble = new(0, 32, 5, 4), Throat = new(6, 32, 9, 5), MyKite = new(73, 32, 9, 11), TheirKite = new(83, 32, 9, 11);
    private static readonly Rectangle[] Balloons = { new(16, 32, 8, 8), new(25, 32, 9, 7), new(35, 32, 8, 8), new(44, 32, 9, 7), new(54, 32, 8, 8), new(63, 32, 9, 7) };
    private static readonly Rectangle[] Bows = { new(0, 48, 7, 3), new(8, 48, 7, 3) }, Leaves = { new(16, 48, 4, 3), new(21, 48, 4, 3), new(26, 48, 4, 3) };

    /// <summary>The couple of the music box, one picture for each sixth of a turn; the empty bottle, and the boat that is in it.</summary>
    private static readonly Rectangle[] Couple = { new(40, 48, 10, 10), new(51, 48, 10, 10), new(62, 48, 10, 10), new(73, 48, 10, 10), new(84, 48, 10, 10), new(95, 48, 10, 10) };
    private static readonly Rectangle EmptyBottle = new(112, 32, 16, 32), SmallBoat = new(0, 54, 8, 6);

    internal const string MusicBoxCue = "juxxan.valleybuddies_music_box";
    private const float MusicBoxMs = 10600f, BottleMs = 6400f;

    /// <summary>The first seven notes of the song of the boat, in semitones from the bell, and when each one sounds.</summary>
    internal static readonly int[] BoatNotes = { 0, 5, 9, 7, 5, 2, -2 };
    private static readonly float[] BoatTimes = { 300f, 900f, 1500f, 2300f, 2700f, 3300f, 3900f };

    /// <summary>From where each balloon of the bucket jumps, in squares of the picture.</summary>
    private static readonly Vector2[] Nests = { new(8f, 14f), new(3.5f, 16f), new(12.5f, 16f) };

    private static readonly int[] Waltz = { 0, 4, 7, 12, 11, 7, 4, 0 };

    /// <summary>One of them that has been touched on this screen.</summary>
    private sealed class Show
    {
        public GameKind Kind;
        public GameLocation Place = null!;
        public Furniture Thing = null!, Under = null!;
        public CloudNote? Note;
        public ICue? Sound;
        public double From;
        public int Beat, Many, Seed;
        public bool HasAnswered;
    }

    private static readonly PerScreen<List<Show>> On = new(() => new List<Show>());

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    // ------------------------------------------------------------------ the furniture
    internal static void Register(IModHelper helper)
    {
        helper.Events.Content.AssetRequested += OnAssetRequested;
        TogetherPost.On<Note>("Keepsake", static (_, note) =>
        {
            if (Game1.currentLocation is not { } place || place.NameOrUniqueName != note.Place)
                return;
            foreach (Furniture one in place.furniture)
            {
                if ((int)one.TileLocation.X == note.X && (int)one.TileLocation.Y == note.Y && In(one) is { } thing)
                {
                    Begin(place, thing, one, isMine: false);
                    return;
                }
            }
        });
    }

    private static void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo(TextureName))
        {
            e.LoadFromModFile<Texture2D>("assets/games/keepsakes.png", AssetLoadPriority.Exclusive);
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Furniture"))
        {
            e.Edit(static asset =>
            {
                IDictionary<string, string> data = asset.AsDictionary<string, string>().Data;
                foreach (GameKind kind in Enum.GetValues<GameKind>())
                {
                    // one tile, for a house or a farm, and never sold
                    string key = SeasonGame.KeyOf(kind), name = I18n.Get("game.keep.name." + key).Replace('/', ' ');
                    data[Prefix + key] = $"Game Keepsake {key}/decor/1 2/1 1/1/0/2/{name}/{(int)kind}/{TextureName.Replace('/', '\\')}/true";
                }
            });
        }
    }

    /// <summary>The one of this game, with the name of whoever was playing and the day.</summary>
    internal static Item Of(GameKind kind, string who)
    {
        Item thing = ItemRegistry.Create("(F)" + Prefix + SeasonGame.KeyOf(kind));
        thing.modData[WhoKey] = who;
        thing.modData[DayKey] = WorldDate.Now().TotalDays.ToString();
        return thing;
    }

    // ------------------------------------------------------------------ given
    /// <summary>The first time this game is finished. False when there already is one of it.</summary>
    internal static bool GiveFirst(Farmer me, NPC who, GameKind kind)
    {
        string key = SeasonGame.KeyOf(kind);
        me.modData.TryGetValue(GivenKey, out string? given);
        if (Array.IndexOf((given ?? string.Empty).Split(';'), key) >= 0)
            return false;

        // from hand to hand, under the cloud of what is being said
        GameHost.Line(who, me, "keep.give." + key, 1, 4600);
        Vector2 hands = new(0f, -52f), from = who.getStandingPosition() + hands, to = me.getStandingPosition() + hands;
        LittleThings.Toss(me.currentLocation, TextureName, new Rectangle((int)kind * Wide, 8, Wide, Tall - 8), from, to, FlightTicks, 58f, 3f, new Color(255, 224, 130));
        SeasonGame.Say("throw", 1100, 0.7f);
        Item thing = Of(kind, who.Name);
        DelayedAction.functionAfterDelay(() =>
        {
            if (!Context.IsWorldReady)
                return;
            me.modData[GivenKey] = string.IsNullOrEmpty(given) ? key : given + ";" + key;
            Receive(me, thing);
        }, FlightTicks * 17);
        return true;
    }

    /// <summary>To the bag, or to the floor when there is no room.</summary>
    internal static void Receive(Farmer me, Item thing)
    {
        string name = thing.DisplayName;
        LittleThings.Sparkles(me.currentLocation, me.getStandingPosition() - new Vector2(0f, 52f), 6, new Color(255, 236, 160));
        if (!me.addItemToInventoryBool(thing))
            Game1.createItemDebris(thing, me.getStandingPosition(), me.FacingDirection, me.currentLocation);
        Game1.playSound("give_gift");
        Game1.addHUDMessage(new HudNotice(I18n.Get("game.keep.got", new { item = name })) { noIcon = true });
    }

    // ------------------------------------------------------------------ touched
    private static bool IsOne(Item item) => item.ItemId.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>It, or what is on it.</summary>
    private static Furniture? In(Furniture one) => IsOne(one) ? one : one.heldObject.Value is Furniture held && IsOne(held) ? held : null;

    private static GameKind KindOf(Furniture thing)
    {
        foreach (GameKind kind in Enum.GetValues<GameKind>())
        {
            if (thing.ItemId.AsSpan(Prefix.Length).SequenceEqual(SeasonGame.KeyOf(kind)))
                return kind;
        }
        return GameKind.Stones;
    }

    /// <summary>The corner of the picture in the world: the same place where the game draws it, on the floor or on a table.</summary>
    private static Vector2 CornerOf(Furniture thing, Furniture under)
    {
        Rectangle box = under.GetBoundingBox();
        return ReferenceEquals(thing, under)
            ? new Vector2(box.X, box.Bottom - Tall * 4)
            : new Vector2(box.Center.X - 32, box.Center.Y - Tall * 4 - (under.drawHeldObjectLow.Value ? -16 : 16));
    }

    private static (Furniture Thing, Furniture Under)? Find(GameLocation place, Vector2 world, Farmer me, bool isTile)
    {
        foreach (Furniture one in place.furniture)
        {
            if (In(one) is not { } thing)
                continue;
            Vector2 corner = CornerOf(thing, one);
            if (!new Rectangle((int)corner.X, (int)corner.Y + 40, 64, 88).Contains(world) && !(isTile && one.GetBoundingBox().Contains(world)))
                continue;
            if (Vector2.Distance(me.getStandingPosition(), corner + new Vector2(32f, 112f)) > Reach)
                continue;
            foreach (NPC somebody in place.characters)
            {
                if (!somebody.IsInvisible && TogetherModule.IsOn(somebody.Position, world))
                    return null;                                    // who stands in front of it comes first
            }
            return (thing, one);
        }
        return null;
    }

    internal static bool IsUnder(GameLocation place, Vector2 world, Farmer me) => Find(place, world, me, isTile: false) != null;

    /// <summary>Touches the one at this point of the world, if there is one.</summary>
    internal static bool Touch(GameLocation place, Vector2 world, Farmer me, bool isTile)
    {
        if (me.CurrentItem is Furniture || Find(place, world, me, isTile) is not { } found)
            return false;
        foreach (Show other in On.Value)
        {
            if (ReferenceEquals(other.Thing, found.Thing))
                return true;                                        // it has not finished yet
        }
        Begin(place, found.Thing, found.Under, isMine: true);
        TogetherPost.Send("Keepsake", new Note { Place = place.NameOrUniqueName, X = (int)found.Under.TileLocation.X, Y = (int)found.Under.TileLocation.Y });
        return true;
    }

    private static void Begin(GameLocation place, Furniture thing, Furniture under, bool isMine)
    {
        GameKind kind = KindOf(thing);
        var show = new Show { Kind = kind, Place = place, Thing = thing, Under = under, From = Now, Seed = Game1.random.Next(3000), Many = Math.Clamp(GameHost.RecordOf(Game1.player, GameKind.Stones).Best, 3, 7) };
        if (isMine)
        {
            string words = WordsOf(thing, kind);
            show.Note = new CloudNote(null, words, MoodOf(kind), 330, Math.Max(3600, CloudNote.TimeFor(words)));
            if (WhoOf(show) is { } who)
                who.clearTextAboveHead();                           // they stop talking, and look at it too
        }
        if (kind == GameKind.Snow && ReferenceEquals(thing, under))
            thing.shakeTimer = 380;
        if (kind == GameKind.Dance && Game1.soundBank?.Exists(MusicBoxCue) == true)
            Game1.playSound(MusicBoxCue, out show.Sound);           // a whole melody: it ends with its box
        else
            SeasonGame.Say(kind switch { GameKind.Snow => "shwip", GameKind.Leaves => "leafrustle", GameKind.Kites => "breathout", GameKind.Boat => "slosh", _ => "dwop" }, 1300, 0.7f);
        On.Value.Add(show);
    }

    private static string WordsOf(Furniture thing, GameKind kind)
    {
        (_, int won, int best) = GameHost.RecordOf(Game1.player, kind);
        string mark = I18n.Get("game.best." + SeasonGame.KeyOf(kind), new { best, won });
        if (!thing.modData.TryGetValue(WhoKey, out string? who) || !thing.modData.TryGetValue(DayKey, out string? day) || !int.TryParse(day, out int days))
            return mark;
        return I18n.Get("game.keep.with", new { npcName = NPC.GetDisplayName(who), date = WorldDate.ForDaysPlayed(days).Localize(), mark });
    }

    private static CloudMood MoodOf(GameKind kind) => kind switch { GameKind.Snow => CloudMood.Snow, GameKind.Water => CloudMood.Sunny, GameKind.Leaves => CloudMood.Breeze, GameKind.Kites => CloudMood.Shiny, GameKind.Dance => CloudMood.Music, GameKind.Boat => CloudMood.Night, _ => CloudMood.Day };

    // ------------------------------------------------------------------ while it plays
    private static float HopMs(int hop) => 380f - 26f * hop;

    private static float HopAt(int hop)
    {
        float at = 120f;
        for (int i = 0; i < hop; i++)
            at += HopMs(i);
        return at;
    }

    private static float LengthOf(Show show) => show.Kind switch { GameKind.Golf => 1700f, GameKind.Ball => 2300f, GameKind.Stones => HopAt(show.Many) + 900f, GameKind.Snow => 5600f, GameKind.Water => FlightMs + 2100f, GameKind.Leaves => 4300f, GameKind.Dance => MusicBoxMs, GameKind.Boat => BottleMs, _ => 6700f };

    /// <summary>Whether something is being remembered on this screen: the talk of the street waits.</summary>
    internal static bool IsTelling => On.Value.Count > 0;

    internal static void Tick()
    {
        List<Show> all = On.Value;
        double now = Now;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            Show show = all[i];
            float age = (float)(now - show.From);
            bool isThere = ReferenceEquals(show.Place, Game1.currentLocation) && show.Place.furniture.Contains(show.Under) && ReferenceEquals(In(show.Under), show.Thing);
            if (!isThere || age > LengthOf(show) && (show.Note == null || show.Note.IsGone(now)))
            {
                if (!isThere)
                    show.Sound?.Stop(AudioStopOptions.Immediate);
                all.RemoveAt(i);
                continue;
            }
            Beat(show, age);
            if (show.Note is { IsLeaving: true } && !show.HasAnswered)
                Answer(show);                                       // one cloud after the other
        }
    }

    internal static void Forget()
    {
        foreach ((_, List<Show> all) in On.GetActiveValues())
        {
            foreach (Show show in all)
                show.Sound?.Stop(AudioStopOptions.Immediate);
        }
        On.ResetAllScreens();
    }

    /// <summary>What is heard and what jumps out of it, each thing in its moment.</summary>
    private static void Beat(Show show, float age)
    {
        switch (show.Kind)
        {
            case GameKind.Stones when show.Beat < show.Many && age >= HopAt(show.Beat + 1):
                show.Beat++;
                SeasonGame.Say("dropItemInWater", 1100 + show.Beat * 90, 0.45f);
                SkyTune.Sing(Waltz[show.Beat % 4], 0.5f);
                break;
            case GameKind.Stones when show.Beat == show.Many && age >= HopAt(show.Many) + 260f:
                show.Beat++;
                SeasonGame.Say("croak");
                break;
            case GameKind.Snow when show.Beat < Waltz.Length && age >= 260f + show.Beat * (show.Beat < 4 ? 430f : 470f):
                SkyTune.Sing(Waltz[show.Beat++], 0.55f);
                break;
            case GameKind.Water when show.Beat == 0 && age >= FlightMs:
                show.Beat++;
                SeasonGame.Say("slosh", 1300, 0.8f);
                break;
            case GameKind.Leaves when show.Beat < 3 && age >= 300f + show.Beat * 620f:
                SeasonGame.Say("leafrustle", 1300 + show.Beat++ * 100, 0.5f);
                break;
            case GameKind.Kites when show.Beat < 4 && age >= 1000f + show.Beat * 1300f:
                SkyTune.Sing(Waltz[show.Beat++], 0.5f);
                break;
            case GameKind.Kites when show.Beat == 4 && age >= 6500f:
                show.Beat++;
                SeasonGame.Say("woodyStep", 1400, 0.7f);
                break;
            case GameKind.Dance when show.Beat < 6 && age >= 700f + show.Beat * 1450f:
                LittleThings.Notes(show.Place, CornerOf(show.Thing, show.Under) + new Vector2(show.Beat % 2 == 0 ? 6f : 58f, 34f), show.Beat++, new Color(255, 206, 222));
                break;
            case GameKind.Golf when show.Beat == 0 && age >= StrokeMs:
                show.Beat++;
                SeasonGame.Say("coin", 1100, 0.6f);
                LittleThings.Sparkles(show.Place, CornerOf(show.Thing, show.Under) + new Vector2(24f, 92f), 6, new Color(255, 232, 140));
                break;
            case GameKind.Ball when show.Beat < 3 && age >= (show.Beat + 1) * BounceMs:
                SkyTune.Sing(Waltz[show.Beat++], 0.55f);
                break;
            case GameKind.Boat when show.Beat < BoatNotes.Length && age >= BoatTimes[show.Beat]:
                SkyTune.Sing(BoatNotes[show.Beat++], 0.6f);
                break;
        }
    }

    /// <summary>Whoever played, if they are near and awake.</summary>
    private static NPC? WhoOf(Show show) =>
        show.Thing.modData.TryGetValue(WhoKey, out string? name) && show.Place.getCharacterFromName(name) is { IsInvisible: false } who && !who.isSleeping.Value
        && Vector2.Distance(who.getStandingPosition(), Game1.player.getStandingPosition()) <= 640f ? who : null;

    /// <summary>They remember it too.</summary>
    private static void Answer(Show show)
    {
        show.HasAnswered = true;
        if (WhoOf(show) is not { } who)
            return;
        who.faceTowardFarmerForPeriod(2600, 10, faceAway: false, Game1.player);
        GameHost.Line(who, Game1.player, "keep.again." + SeasonGame.KeyOf(show.Kind), 1, 3600);
    }

    /// <summary>The two sides of the bowl between which the pebble jumps, in squares of the picture.</summary>
    private static Vector2 PondSide(int hop) => hop % 2 == 0 ? new Vector2(4.6f, 21.2f) : new Vector2(10.4f, 21.8f);

    /// <summary>Where the balloon bursts: on the floor, at one side.</summary>
    private static Vector2 LandingOf(Show show)
    {
        Rectangle box = show.Under.GetBoundingBox();
        float x = CornerOf(show.Thing, show.Under).X + 32f + (show.Seed % 2 == 0 ? -58f : 58f);
        return new Vector2(x, box.Bottom + (ReferenceEquals(show.Thing, show.Under) ? -14f : 14f));
    }

    // ------------------------------------------------------------------ drawing
    private static float Ease(float t) => t <= 0f ? 0f : t >= 1f ? 1f : t * t * (3f - 2f * t);

    private static void Put(SpriteBatch b, Texture2D sheet, Rectangle piece, Vector2 world, float depth, float turn = 0f, float strength = 1f, bool isFlipped = false) =>
        b.Draw(sheet, new Vector2(MathF.Round(world.X - Game1.viewport.X), MathF.Round(world.Y - Game1.viewport.Y)), piece, Color.White * strength, turn, new Vector2(piece.Width / 2f, piece.Height / 2f), 4f, isFlipped ? SpriteEffects.FlipHorizontally : SpriteEffects.None, depth);

    private static void Dot(SpriteBatch b, Vector2 world, int side, Color tone, float depth) =>
        b.Draw(Game1.staminaRect, new Rectangle((int)MathF.Round(world.X) - Game1.viewport.X, (int)MathF.Round(world.Y) - Game1.viewport.Y, side, side), null, tone, 0f, Vector2.Zero, SpriteEffects.None, depth);

    /// <summary>What moves, sorted with the people of the place.</summary>
    internal static void Draw(SpriteBatch b, GameLocation place)
    {
        List<Show> all = On.Value;
        if (all.Count == 0)
            return;
        Texture2D sheet = Game1.content.Load<Texture2D>(TextureName);
        double now = Now;
        foreach (Show show in all)
        {
            float age = (float)(now - show.From);
            if (!ReferenceEquals(show.Place, place) || age > LengthOf(show))
                continue;
            Vector2 corner = CornerOf(show.Thing, show.Under);
            float depth = (show.Under.GetBoundingBox().Bottom - 4) / 10000f;
            switch (show.Kind)
            {
                case GameKind.Stones:
                    DrawPebble(b, sheet, show, age, corner, depth);
                    break;
                case GameKind.Snow:
                    DrawSnow(b, show, age, corner, depth);
                    break;
                case GameKind.Water:
                    DrawBalloon(b, sheet, show, age, corner, depth);
                    break;
                case GameKind.Leaves:
                    DrawLeaves(b, sheet, show, age, corner, depth);
                    break;
                case GameKind.Dance:
                    DrawCouple(b, sheet, age, corner, depth);
                    break;
                case GameKind.Golf:
                    DrawStroke(b, age, corner, depth);
                    break;
                case GameKind.Ball:
                    DrawBounce(b, age, corner, depth);
                    break;
                case GameKind.Boat:
                    DrawBottle(b, sheet, age, corner, depth);
                    break;
                default:
                    DrawKites(b, sheet, age, corner, depth);
                    break;
            }
        }
    }

    private const float StrokeMs = 760f, BounceMs = 580f;

    /// <summary>A ball comes flying from the floor and goes in, right beside the flag.</summary>
    private static void DrawStroke(SpriteBatch b, float age, Vector2 corner, float depth)
    {
        if (age >= StrokeMs)
            return;
        float t = age / StrokeMs;
        Vector2 at = Vector2.Lerp(new Vector2(-84f, 124f), new Vector2(24f, 104f), t) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 104f);
        Put(b, WardrobeModule.Art("assets/games/golf.png"), new Rectangle(16, 32, 6, 6), corner + at, depth + 0.0002f, age * 0.018f);
    }

    /// <summary>Another ball comes, jumps on the one that is kept and goes on its way.</summary>
    private static void DrawBounce(SpriteBatch b, float age, Vector2 corner, float depth)
    {
        int leg = (int)(age / BounceMs);
        if (leg > 2)
            return;
        float t = age / BounceMs - leg;
        (Vector2 from, Vector2 to, float high) = leg switch
        {
            0 => (new Vector2(-92f, 108f), new Vector2(34f, 34f), 60f),
            1 => (new Vector2(34f, 34f), new Vector2(150f, 108f), 88f),
            _ => (new Vector2(150f, 108f), new Vector2(222f, 108f), 34f)
        };
        Vector2 at = Vector2.Lerp(from, to, t) - new Vector2(0f, MathF.Sin(t * MathF.PI) * high);
        Put(b, WardrobeModule.Art("assets/games/beach_ball.png"), new Rectangle((int)(age / 90f) % 8 * 16, 0, 16, 16), corner + at, depth + 0.0002f, 0f, leg < 2 ? 1f : 1f - t * t);
    }

    /// <summary>What is left in the air where something touches the water: a few drops up and down again.</summary>
    private static void Drops(SpriteBatch b, Vector2 from, float age, float lasts, int many, float far, float high, int seed, int side, float depth)
    {
        if (age < 0f || age >= lasts)
            return;
        float t = age / lasts;
        for (int i = 0; i < many; i++)
        {
            float way = many == 1 ? 0f : i / (many - 1f) * 2f - 1f, own = 0.6f + (seed * 7 + i * 13) % 10 * 0.055f;
            Vector2 at = from + new Vector2(way * far * t, -MathF.Sin(t * MathF.PI) * high * own * (1.25f - 0.6f * way * way) + t * t * 8f);
            Dot(b, at, side, (i % 3 == 0 ? new Color(236, 250, 250) : i % 3 == 1 ? new Color(150, 214, 242) : new Color(92, 164, 220)) * (1f - t * t * t), depth);
        }
    }

    /// <summary>A flat round thing on the floor or on the water, row by row; empty inside if it is only a wave.</summary>
    private static void Oval(SpriteBatch b, Vector2 middle, float wide, float tall, Color tone, float depth, bool isWave)
    {
        int rows = Math.Max(1, (int)MathF.Round(tall / 4f));
        for (int j = -rows; j <= rows; j++)
        {
            float half = wide * MathF.Sqrt(Math.Max(0f, 1f - j * j / ((rows + 0.4f) * (rows + 0.4f))));
            var row = new Rectangle((int)MathF.Round((middle.X - half) / 4f) * 4 - Game1.viewport.X, (int)MathF.Round(middle.Y / 4f + j) * 4 - Game1.viewport.Y, Math.Max(4, (int)MathF.Round(half / 2f) * 4), 4);
            if (!isWave || Math.Abs(j) == rows)
            {
                b.Draw(Game1.staminaRect, row, null, tone, 0f, Vector2.Zero, SpriteEffects.None, depth);
                continue;
            }
            b.Draw(Game1.staminaRect, new Rectangle(row.X, row.Y, 4, 4), null, tone, 0f, Vector2.Zero, SpriteEffects.None, depth);
            b.Draw(Game1.staminaRect, new Rectangle(row.Right - 4, row.Y, 4, 4), null, tone, 0f, Vector2.Zero, SpriteEffects.None, depth);
        }
    }

    private static void DrawPebble(SpriteBatch b, Texture2D sheet, Show show, float age, Vector2 corner, float depth)
    {
        for (int hop = 0; hop < show.Many; hop++)
        {
            float past = age - HopAt(hop + 1);
            if (past is >= 0f and < 520f)
            {
                Vector2 wet = corner + PondSide(hop + 1) * 4f;
                Oval(b, wet, 4f + past * 0.022f, 2f + past * 0.011f, new Color(236, 250, 250) * (0.9f * (1f - past / 520f)), depth, isWave: true);
                Drops(b, wet, past, 300f, 4, 18f, 18f, show.Seed + hop, 4, depth + 0.0001f);
            }
            float t = (age - HopAt(hop)) / HopMs(hop);
            if (t is < 0f or >= 1f)
                continue;
            Vector2 at = Vector2.Lerp(PondSide(hop), PondSide(hop + 1), t) * 4f;
            Put(b, sheet, Pebble, corner + at - new Vector2(0f, MathF.Sin(t * MathF.PI) * (72f - 6f * hop)), depth + 0.0002f, t * MathF.Tau * (hop % 2 == 0 ? 1f : -1f));
        }
        // the frog has something to say about it
        float croak = age - HopAt(show.Many) - 260f;
        if (croak is >= 0f and < 560f && croak % 280f < 170f)
            Put(b, sheet, Throat, corner + new Vector2(11f, 19f) * 4f, depth);
    }

    private static void DrawSnow(SpriteBatch b, Show show, float age, Vector2 corner, float depth)
    {
        const float centerX = 7.5f, centerY = 17.5f, reach = 6.2f, ground = 21f;
        float whirl = MathF.Exp(-age / 1100f), seen = 1f - Ease((age - 4700f) / 800f);
        for (int i = 0; i < 26; i++)
        {
            float turn = i * 2.399f + show.Seed + (1f - whirl) * (7f + i % 4), out_ = reach * MathF.Sqrt((i + 0.6f) / 26f);
            float fall = Math.Max(0f, age - 900f - i * 46f) * (0.0021f + i % 3 * 0.0006f);
            float x = centerX + MathF.Cos(turn) * out_ + MathF.Sin(age * 0.002f + i) * 0.5f, y = centerY + MathF.Sin(turn) * out_ * (0.55f + 0.45f * whirl) + fall;
            // round and round: what reaches the ground comes back from above while it lasts
            float room = ground - (centerY - reach);
            y = centerY - reach + (y - (centerY - reach)) % room;
            if ((x - centerX) * (x - centerX) + (y - centerY) * (y - centerY) > reach * reach)
                continue;
            Dot(b, corner + new Vector2(MathF.Floor(x), MathF.Floor(y)) * 4f, 4, Color.White * (seen * (i % 3 == 0 ? 0.7f : 0.98f)), depth);
        }
    }

    private static void DrawBalloon(SpriteBatch b, Texture2D sheet, Show show, float age, Vector2 corner, float depth)
    {
        Vector2 floor = LandingOf(show);
        float front = Math.Max(depth, (floor.Y + 2f) / 10000f), past = age - FlightMs;
        if (past >= 0f)
        {
            // it bursts, and leaves the floor wet for a while
            float dry = 1f - Ease((past - 900f) / 1150f), open = Ease(past / 170f);
            Oval(b, floor, (13f + 25f * open) * (0.35f + 0.65f * dry), (4f + 9f * open) * (0.35f + 0.65f * dry), new Color(84, 158, 222) * (0.5f * dry), 0.00001f, isWave: false);
            Oval(b, floor - new Vector2(4f, 2f), (6f + 13f * open) * dry, (2f + 4f * open) * dry, new Color(196, 234, 250) * (0.55f * dry), 0.00002f, isWave: false);
            Drops(b, floor - new Vector2(0f, 6f), past, 420f, 9, 58f, 62f, show.Seed, 8, front);
            Drops(b, floor - new Vector2(0f, 6f), past - 50f, 400f, 7, 40f, 38f, show.Seed + 5, 4, front + 0.0001f);
            return;
        }
        int which = show.Seed / 2 % 3;
        float t = age / FlightMs;
        Vector2 at = Vector2.Lerp(corner + Nests[which] * 4f, floor - new Vector2(0f, 14f), t) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 58f);
        Put(b, sheet, Balloons[which * 2 + (int)(age / 90f) % 2], at, front, MathF.Sin(age * 0.012f) * 0.25f);
    }

    private static void DrawLeaves(SpriteBatch b, Texture2D sheet, Show show, float age, Vector2 corner, float depth)
    {
        // they turn inside...
        float calm = 1f - Ease((age - 2000f) / 1200f);
        for (int i = 0; i < 9; i++)
        {
            float turn = i * MathF.Tau / 9f + age * 0.0075f * (0.35f + 0.65f * calm), wide = 4.4f - i % 3 * 1.1f;
            Vector2 at = corner + new Vector2(8f + MathF.Cos(turn) * wide, 24f + MathF.Sin(turn * 1.3f + i) * 3.8f) * 4f;
            Put(b, sheet, Leaves[(i + show.Seed) % 3], at, depth, 0f, calm, MathF.Sin(turn) > 0f);
        }
        // ...and some of them find the way out, go round the jar and come down to the floor
        float mouth = corner.Y + 13f * 4f, floor = show.Under.GetBoundingBox().Bottom + 4f;
        for (int i = 0; i < 16; i++)
        {
            float own = age - 120f - i * 105f;
            if (own is < 0f or >= 2500f)
                continue;
            float rise = Ease(own / 620f), fall = Math.Max(0f, own - 520f) / 1980f, side = i % 2 == 0 ? 1f : -1f, spread = 20f + (i * 37 + show.Seed) % 34;
            float turn = own * 0.0042f * side + i, x = corner.X + 32f + MathF.Sin(turn) * spread * (0.25f + 0.75f * rise) + side * fall * 22f;
            float y = mouth - rise * (30f + (i * 23 + show.Seed) % 44) + fall * fall * (floor - mouth + 40f);
            y = Math.Min(y, floor + i % 5 * 5f);
            Put(b, sheet, Leaves[(i * 2 + show.Seed) % 3], new Vector2(x, y), MathF.Cos(turn) * side > 0f ? depth + 0.0003f : depth - 0.0003f, MathF.Sin(own * 0.006f + i) * 0.7f, 1f - Ease((own - 2000f) / 500f), MathF.Cos(turn) > 0f);
        }
    }

    private static void DrawKites(SpriteBatch b, Texture2D sheet, float age, Vector2 corner, float depth)
    {
        // up they go, they change places in the air, and down again before the wind ends
        float up = Ease(age / 1000f) * (1f - Ease((age - 5600f) / 900f)), cross = Ease((age - 2100f) / 900f) - Ease((age - 3900f) / 900f);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f, sway = MathF.Sin(age * 0.0031f + i * 2.1f);
            Vector2 reel = corner + new Vector2(i == 0 ? 6f : 10.5f, 19f) * 4f;
            var far = new Vector2(side * MathHelper.Lerp(52f, -52f, cross) + sway * 9f, -128f - i * 10f + MathF.Cos(age * 0.0043f + i) * 7f - MathF.Sin(cross * MathF.PI) * (i == 0 ? 26f : -8f));
            Vector2 at = reel + far * up;
            if (up < 0.04f)
                continue;
            float front = depth + 0.0002f + i * 0.0002f;
            Color thread = i == 0 ? new Color(255, 214, 190) : new Color(214, 232, 255);
            int dots = Math.Max(4, (int)(Vector2.Distance(reel, at) / 5f));
            for (int d = 0; d <= dots; d++)
            {
                float t = d / (float)dots;
                Dot(b, Vector2.Lerp(reel, at, t) + new Vector2(0f, MathF.Sin(t * MathF.PI) * 15f * up), 2, thread * 0.9f, front - 0.0001f);
            }
            for (int bow = 0; bow < 2; bow++)
            {
                float late = MathF.Sin(age * 0.0031f + i * 2.1f - 0.6f - bow * 0.5f);
                Put(b, sheet, Bows[i], at + new Vector2(late * (7f + bow * 5f), 29f + bow * 15f) * (0.55f + 0.45f * up), front, late * 0.5f, up);
            }
            Put(b, sheet, i == 0 ? MyKite : TheirKite, at, front + 0.0001f, sway * 0.16f);
        }
    }

    private static void DrawCouple(SpriteBatch b, Texture2D sheet, float age, Vector2 corner, float depth)
    {
        // the spring gives all it has at first and less and less at the end, until the two of them are as they were
        const int turns = 5;
        float run = Math.Clamp((age - 420f) / (MusicBoxMs - 1300f), 0f, 1f), turned = turns * Couple.Length * (1f - MathF.Pow(1f - run, 1.35f));
        Put(b, sheet, Couple[(int)turned % Couple.Length], corner + new Vector2(8f, 15f) * 4f, depth);

        // the light of the mirror goes around with them
        float at = turned / Couple.Length * MathF.Tau, seen = Ease(age / 500f) * (1f - Ease((age - MusicBoxMs + 1200f) / 900f));
        for (int i = 0; i < 5; i++)
        {
            float way = at + i * MathF.Tau / 5f;
            if (MathF.Sin(way) < -0.2f)
                continue;
            Vector2 spot = corner + new Vector2(32f + MathF.Cos(way) * 58f, 78f + MathF.Sin(way) * 20f);
            Dot(b, new Vector2(MathF.Round(spot.X / 4f) * 4f, MathF.Round(spot.Y / 4f) * 4f), 4, new Color(255, 240, 200) * (seen * (0.4f + 0.6f * MathF.Max(0f, MathF.Sin(way)))), depth + 0.0002f);
        }
    }

    private static void DrawBottle(SpriteBatch b, Texture2D sheet, float age, Vector2 corner, float depth)
    {
        // a small storm at first, a calm sea at the end
        float calm = MathF.Exp(-age / 2600f), swell = MathF.Sin(age * 0.0042f), rise = MathF.Round(MathF.Sin(age * 0.0036f) * (0.7f + 1.4f * calm));
        Put(b, sheet, EmptyBottle, corner + new Vector2(32f, 64f), depth);
        Put(b, sheet, SmallBoat, corner + new Vector2(7f, 24f + rise) * 4f, depth + 0.0001f, swell * (0.05f + 0.2f * calm));
        for (int i = 0; i < 4; i++)
        {
            // the water goes from side to side with it
            float x = 3f + ((i * 3f + age * 0.0024f) % 9f);
            Dot(b, corner + new Vector2(MathF.Floor(x), 26f + i % 2) * 4f, 4, (i % 2 == 0 ? new Color(178, 228, 242) : new Color(82, 158, 212)) * 0.95f, depth + 0.0002f);
        }
        if ((int)(age / 340f) % 3 != 0)
            Dot(b, corner + new Vector2(4f, (int)(age / 340f) % 2 == 0 ? 17f : 21f) * 4f, 4, Color.White, depth + 0.0002f);
    }

    /// <summary>What is said about it, and its light, over everything else.</summary>
    internal static void DrawAbove(SpriteBatch b, GameLocation place)
    {
        double now = Now;
        foreach (Show show in On.Value)
        {
            if (!ReferenceEquals(show.Place, place))
                continue;
            Vector2 corner = CornerOf(show.Thing, show.Under) - new Vector2(Game1.viewport.X, Game1.viewport.Y);
            float age = (float)(now - show.From);
            if (show.Kind == GameKind.Snow && age < LengthOf(show))
                DuoInk.Soft(b, corner + new Vector2(32f, 70f), 190f, 190f, new Color(150, 200, 255), 0.3f * Ease(age / 500f) * (1f - Ease((age - 4600f) / 900f)));
            if (show.Note is not { } note)
                continue;
            // over it, unless the bar of the tools or something of its own is there: then at the side with more room
            float wide = note.Width / 2f + 26f, tall = note.Height / 2f, x = corner.X + 32f, roof = 108f * Game1.options.uiScale / Game1.options.zoomLevel;
            if (show.Kind is GameKind.Dance or GameKind.Boat && age < LengthOf(show))
                DuoInk.Soft(b, corner + new Vector2(32f, 78f), 210f, 190f, show.Kind == GameKind.Dance ? new Color(255, 196, 214) : new Color(255, 226, 150), 0.3f * Ease(age / 500f) * (1f - Ease((age - LengthOf(show) + 900f) / 900f)));
            float lift = show.Kind switch { GameKind.Leaves => 46f, GameKind.Stones => 34f, GameKind.Water => 26f, GameKind.Dance => 6f, _ => -8f }, y = corner.Y - lift - tall - 30f;
            if (show.Kind != GameKind.Kites && y - tall > roof)
            {
                note.Draw(b, new Vector2(Math.Clamp(x, wide, Math.Max(wide, Game1.viewport.Width - wide)), y), new Vector2(x, corner.Y + 30f - lift), now);
                continue;
            }
            float side = x < Game1.viewport.Width / 2f ? 1f : -1f;
            note.Draw(b, new Vector2(x + side * (wide + 62f), Math.Clamp(corner.Y + 40f, tall + 30f, Math.Max(tall + 30f, Game1.viewport.Height - tall - 30f))), new Vector2(x + side * 42f, corner.Y + 78f), now);
        }
    }
}
