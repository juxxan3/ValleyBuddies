using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Monsters;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Duo;

/// <summary>
/// The strike itself, over the finished world: everything goes dark but the two of them and their enemies, and what they do
/// is drawn as a function of the time that has passed, so it looks the same on the computer of everybody who is there. Only
/// the one of whoever struck hurts the monsters.
/// </summary>
internal static partial class DuoShow
{
    /// <summary>What the other players of the farm are told.</summary>
    public sealed class Seen
    {
        public string Who { get; set; } = string.Empty;
        public string Place { get; set; } = string.Empty;
        public float X { get; set; }
        public float Y { get; set; }
        public float[] Spots { get; set; } = Array.Empty<float>();
        public int Seed { get; set; }
        public bool Full { get; set; }
        public string Weapon { get; set; } = string.Empty;
    }

    /// <summary>One of the things that fly in a strike.</summary>
    internal readonly record struct Thing(Texture2D Texture, Rectangle Source);

    internal sealed class Stage
    {
        public DuoArt Art = null!;
        public NPC Who = null!;
        public Farmer Owner = null!;
        public GameLocation Place = null!;
        public Vector2 Center;                                      // in pixels of the world, like the spots
        public Vector2[] Spots = Array.Empty<Vector2>();
        public double Start, Length, One, Two, Three;
        public int Seed, Landed, Power;
        public float Side = 1f;                                     // 1 when the enemies are at the right of the companion
        public bool Mine, Full, Poses, Greeted;
        public bool Dark;                                           // it was already dark when it began: the two faces have just left
        public string Weapon = string.Empty;                        // what the farmer fights with, if they carry anything
        public Vector2? CameFrom;                                   // where the companion was when they were called
        public int Hurt, Counted;                                   // what all the enemies have lost so far, and the number that is seen
        public Action? Over;
        internal List<Thing> Things = new();                        // what flies, falls or runs in it
        internal Thing Giant;                                       // what falls at the end, if anything does
        internal float GiantScale, GiantTurn, GiantSpin;
        internal Shining? Sky;                                      // the figure of a finished sky
        internal readonly Texture2D?[] Photos = new Texture2D?[3];

        internal double Beat(int blow) => blow == 0 ? One : blow == 1 ? Two : Three;
    }

    private static readonly PerScreen<Stage?> On = new();
    private static readonly PerScreen<bool> HudHidden = new();
    private static readonly PerScreen<List<HUDMessage>> Waiting = new(() => new List<HUDMessage>());
    private static readonly List<Character> People = new();

    private static double Clock => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static bool IsOn => On.Value != null;

    /// <summary>Whether this neighbor is striking right now: their small talk can wait.</summary>
    internal static bool Has(string who) => On.Value is { } stage && stage.Who.Name == who;

    internal static void Initialize() => TogetherPost.On<Seen>("DuoShow", (from, note) =>
    {
        if (Game1.currentLocation is not { } place || place.NameOrUniqueName != note.Place || IsOn)
            return;
        if (place.getCharacterFromName(note.Who) is not { } who || Game1.GetPlayer(from) is not { } owner)
            return;
        var spots = new Vector2[note.Spots.Length / 2];
        for (int i = 0; i < spots.Length; i++)
            spots[i] = new Vector2(note.Spots[i * 2], note.Spots[i * 2 + 1]);
        Begin(who, owner, DuoArts.Of(who), new Vector2(note.X, note.Y), spots, note.Seed, note.Full, mine: false, note.Weapon);
    });

    /// <summary>How long each shape lasts, and the three moments in which it hurts.</summary>
    private static (double Length, double One, double Two, double Three) TimesOf(DuoShape shape) => shape switch
    {
        DuoShape.Blades => (1750, 420, 780, 1210),
        DuoShape.Ball => (1850, 430, 800, 1250),
        DuoShape.Hammer => (1850, 390, 770, 1260),
        DuoShape.Bombs => (1900, 440, 830, 1300),
        DuoShape.Wave => (1950, 660, 900, 1160),
        DuoShape.Ride => (1950, 360, 800, 1340),
        DuoShape.Herd => (2000, 620, 930, 1350),
        DuoShape.Flock => (2000, 760, 1050, 1380),
        DuoShape.Pulse => (1900, 400, 820, 1270),
        DuoShape.Rain => (1950, 480, 860, 1340),
        DuoShape.Bloom => (2000, 480, 860, 1310),
        DuoShape.Storm => (1800, 340, 710, 1160),
        DuoShape.Runes => (2050, 560, 930, 1370),
        DuoShape.Void => (2050, 600, 950, 1420),
        DuoShape.Concert => (2050, 440, 890, 1370),
        DuoShape.Shout => (1850, 420, 790, 1210),
        DuoShape.Photo => (2050, 430, 820, 1260),
        _ => (2050, 600, 970, 1390)
    };

    /// <summary>Everything goes dark and it begins.</summary>
    internal static Stage Begin(NPC who, Farmer owner, DuoArt art, Vector2 center, Vector2[] spots, int seed, bool full, bool mine, string weapon)
    {
        if (On.Value is { } before)
            Finish(before);
        (double length, double one, double two, double three) = TimesOf(art.Shape);
        var stage = new Stage
        {
            Art = art,
            Who = who,
            Owner = owner,
            Place = who.currentLocation,
            Center = center,
            Spots = spots.Length > 0 ? spots : new[] { center },
            Start = Clock,
            Length = length,
            One = one,
            Two = two,
            Three = three,
            Seed = seed,
            Side = who.getStandingPosition().X <= center.X ? 1f : -1f,
            Full = full,
            Mine = mine,
            Weapon = weapon,
            Poses = CanPose(who, art.Pose)
        };
        Prepare(stage);
        On.Value = stage;
        if (mine)
            HideHud();
        Say(SoundsOf(art).Start, 1200, 0.9f);
        if (!mine)
            return stage;

        var note = new Seen { Who = who.Name, Place = stage.Place.NameOrUniqueName, X = center.X, Y = center.Y, Seed = seed, Full = full, Weapon = weapon, Spots = new float[stage.Spots.Length * 2] };
        for (int i = 0; i < stage.Spots.Length; i++)
        {
            note.Spots[i * 2] = stage.Spots[i].X;
            note.Spots[i * 2 + 1] = stage.Spots[i].Y;
        }
        TogetherPost.Send("DuoShow", note);
        return stage;
    }

    /// <summary>Their own pictures are used only when the sheet they wear today has them: the one for the beach is shorter.</summary>
    private static bool CanPose(NPC who, int[] pose)
    {
        if (pose.Length == 0 || who.Sprite?.Texture is not { } worn || who.Sprite.SpriteWidth != 16 || who.Sprite.SpriteHeight != 32)
            return false;
        string own = "Characters\\" + NPC.getTextureNameForCharacter(who.Name);
        if (who.Sprite.textureName.Value != own && Game1.content.DoesAssetExist<Texture2D>(own))
        {
            Texture2D usual = Game1.content.Load<Texture2D>(own);
            if (usual.Width != worn.Width || usual.Height != worn.Height)
                return false;
        }
        int pictures = worn.Width / 16 * (worn.Height / 32);
        foreach (int frame in pose)
        {
            if (frame >= pictures)
                return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ time
    internal static void Tick()
    {
        if (On.Value is not { } stage)
        {
            if (HudHidden.Value && Game1.activeClickableMenu is not DuoCutIn)
                ShowHud();
            return;
        }
        double age = Clock - stage.Start;
        if (age > stage.Length || Game1.eventUp || !ReferenceEquals(stage.Who.currentLocation, Game1.currentLocation))
        {
            Finish(stage);
            return;
        }

        Pose(stage, age);
        PoseFarmer(stage, age);
        while (stage.Landed < 3 && age >= stage.Beat(stage.Landed))
        {
            int blow = stage.Landed++;
            (string _, string hit, string last) = SoundsOf(stage.Art);
            // the last one of a frying pan is a bell
            Say(blow == 2 ? last : hit, blow == 1 ? 1350 : blow == 2 && stage.Art.With == "pan" ? 500 : 1200, 1f);
            if (blow == 2)
                Say("crit", 800, 0.8f);
            if (stage.Who.yJumpOffset == 0)
                stage.Who.jumpWithoutSound(blow == 2 ? 6f : 4f);
            if (stage.Owner.IsLocalPlayer)
                Rumble.rumbleAndFade(blow == 2 ? 1f : 0.5f, blow == 2 ? 480f : 200f);
            if (stage.Mine)
                DuoModule.Land(stage, blow);
        }
        if (!stage.Greeted && age > stage.Three + Rest)
        {
            stage.Greeted = true;
            if (!stage.Who.IsEmoting)
                stage.Who.doEmote(32);
            stage.Who.jumpWithoutSound(5f);
            if (stage.Owner.yJumpOffset == 0)
                stage.Owner.jump(5f);
        }
    }

    /// <summary>How long after the last blow they stop fighting and thank each other.</summary>
    private const double Rest = 400;

    // ------------------------------------------------------------------ the part of the farmer
    /// <summary>
    /// The farmer swings what they carry with each blow, and raises both arms when it is over. The pictures are the ones the
    /// game uses for a sword.
    /// </summary>
    private static void PoseFarmer(Stage s, double age)
    {
        if (s.Owner.isRidingHorse())
            return;
        if (age > s.Three + Rest || Smiles(s, age))
        {
            Games.SeasonGame.Show(s.Owner, 2, 57);
            return;
        }
        (int facing, int step) = SwingAt(s, age);
        if (step < 0)
            Games.SeasonGame.Show(s.Owner, facing, facing == 0 ? 12 : facing == 2 ? 0 : 6, false, facing == 3);
        else
            Games.SeasonGame.Show(s.Owner, facing, (facing == 0 ? 36 : facing == 2 ? 24 : 30) + step, true, facing == 3);
    }

    /// <summary>For the last photo of a strike of photos the farmer is one more in it.</summary>
    private static bool Smiles(Stage s, double age) => s.Art.Shape == DuoShape.Photo && age > s.Two + 230;

    private const double SwingMs = 210;

    /// <summary>Where the farmer looks, and in which of the six pictures of a swing they are: -1 between one and the next.</summary>
    private static (int Facing, int Step) SwingAt(Stage s, double age)
    {
        if (s.Art.Shape == DuoShape.Blades)
        {
            // there they go from enemy to enemy, and a cut is made at each stop
            (int stop, double since) = StopAt(s, age);
            int side = (stop + 1) % 2 == 0 ? 1 : 3;
            return stop < 0 ? (FacingTo(s, s.Owner), -1) : (side, since is > 60 and < 60 + SwingMs ? (int)((since - 60) / SwingMs * 6) : -1);
        }
        for (int blow = 0; blow < 3; blow++)
        {
            double since = age - (s.Beat(blow) - Throw - 40);
            if (since is >= 0 and < SwingMs + 60)
                return (FacingTo(s, s.Owner), Math.Min(5, (int)(since / SwingMs * 6)));
        }
        return (FacingTo(s, s.Owner), -1);
    }

    private static int FacingTo(Stage s, Character someone)
    {
        Vector2 way = s.Center - someone.getStandingPosition();
        return Math.Abs(way.X) > Math.Abs(way.Y) ? way.X > 0f ? 1 : 3 : way.Y > 0f ? 2 : 0;
    }

    /// <summary>The weapon in the hands of the farmer: behind them, or in front.</summary>
    private static void Weapon(SpriteBatch b, Stage s, double age, bool behind)
    {
        if (s.Weapon.Length == 0 || s.Owner.isRidingHorse() || Smiles(s, age))
            return;
        (int facing, int step) = SwingAt(s, age);
        if (step >= 0 && age < s.Three + Rest && (facing == 0 || facing != 2 && step < 2) == behind)
            StardewValley.Tools.MeleeWeapon.drawDuringUse(step, facing, b, s.Owner.getLocalPosition(Game1.viewport), s.Owner, s.Weapon, StardewValley.Tools.MeleeWeapon.defenseSword, false);
    }

    /// <summary>How long the cut of the farmer flies.</summary>
    private const double Throw = 150;

    private static readonly Color Gold = new(255, 216, 104);

    /// <summary>With each blow a golden cut leaves the hands of the farmer and arrives at the same time as whatever the companion does.</summary>
    private static void Throws(SpriteBatch b, Stage s, double age)
    {
        if (s.Art.Shape == DuoShape.Blades)
            return;
        Vector2 from = L(s.Owner.getStandingPosition()) - new Vector2(0f, 40f), to = L(s.Center), way = to - from;
        float turn = MathF.Atan2(way.Y, way.X), length = Math.Max(1f, way.Length());
        way /= length;
        for (int blow = 0; blow < 3; blow++)
        {
            double at = s.Beat(blow);
            if (age < at - Throw || age > at + 150 || blow == 2 && Smiles(s, age))
                continue;
            float t = Part(age, at - Throw, Throw), after = Part(age, at, 150), scale = (blow == 2 ? 3.4f : 2.2f) + (blow == 2 ? 2.6f : 1.4f) * t;
            Vector2 spot = from + way * (30f + (length - 30f) * t * t + 60f * after);
            // the crescent of the sheet looks up and to the right
            int picture = after > 0f ? 3 + (int)(after * 2.9f) : 2;
            DuoInk.Soft(b, spot - way * 40f * scale, 90f * scale, 46f * scale, Gold, 0.55f * (1f - after), turn);
            DuoInk.Draw(b, DuoInk.Sheet.Slash, picture, spot + new Vector2(0f, scale * 1.5f), new Color(110, 52, 24) * (1f - after), scale * 1.08f, turn + 0.75f);
            DuoInk.Draw(b, DuoInk.Sheet.Slash, picture, spot, Gold * (1f - after * 0.5f), scale, turn + 0.75f);
            DuoInk.Draw(b, DuoInk.Sheet.Slash, picture, spot, Color.White * (1f - after * 0.5f), scale, turn + 0.75f, row: 1);
        }
    }

    private static void Pose(Stage s, double age)
    {
        int facing = FacingTo(s, s.Who);
        bool resting = age > s.Three + Rest;
        if (s.Who.Sprite == null)
            return;
        if (s.Art.Shape == DuoShape.Blades && StopAt(s, age).Stop is >= 0 and var stop)
            facing = stop % 2 == 0 ? 1 : 3;
        s.Who.Sprite.CurrentAnimation = null;
        if (s.Poses && !resting)
        {
            s.Who.FacingDirection = 2;
            s.Who.Sprite.CurrentFrame = s.Art.Pose[(int)(age / s.Art.PoseMs) % s.Art.Pose.Length];
        }
        else
        {
            s.Who.faceDirection(resting ? 2 : facing);
            // with no pictures of their own, the arms go with the walk
            int row = resting ? 0 : facing == 0 ? 2 : facing == 1 ? 1 : facing == 2 ? 0 : 3;
            s.Who.Sprite.CurrentFrame = row * 4 + (resting ? 0 : (int)(age / 90) % 4);
        }
    }

    private static void Finish(Stage stage)
    {
        On.Value = null;
        CleanUp(stage);
        stage.Who.drawOffset = stage.Owner.drawOffset = Vector2.Zero;
        if (stage.Owner.FarmerSprite is { } sprite && !stage.Owner.isRidingHorse())
        {
            sprite.PauseForSingleAnimation = false;
            stage.Owner.faceDirection(2);
            sprite.setCurrentSingleFrame(0);
            sprite.StopAnimation();
        }
        if (stage.Who.Sprite != null)
        {
            stage.Who.Sprite.StopAnimation();
            stage.Who.faceDirection(2);
        }
        ShowHud();
        stage.Over?.Invoke();
    }

    private static void ShowHud()
    {
        if (HudHidden.Value)
            Game1.displayHUD = true;
        HudHidden.Value = false;
        if (Waiting.Value.Count == 0)
            return;
        // the messages that waited go on with the time they had left, before the new ones
        Game1.hudMessages.InsertRange(0, Waiting.Value);
        Waiting.Value.Clear();
    }

    /// <summary>
    /// The scene of the two faces hides the clock, the toolbar and the messages already, and the strike goes on without them.
    /// </summary>
    internal static void HideHud()
    {
        if (!Game1.displayHUD)
            return;
        Game1.displayHUD = false;
        HudHidden.Value = true;
        Waiting.Value.AddRange(Game1.hudMessages);
        Game1.hudMessages.Clear();
    }

    internal static void Forget()
    {
        if (On.Value is { } stage)
        {
            stage.Over = null;
            Finish(stage);
        }
        On.ResetAllScreens();
        HudHidden.ResetAllScreens();
        Waiting.ResetAllScreens();
        People.Clear();
    }

    private static void Say(string cue, int pitch, float volume)
    {
        if (cue.Length > 0 && Game1.soundBank?.Exists(cue) == true && Game1.playSound(cue, pitch, out ICue sound))
            sound.Volume = volume;
    }

    private static (string Start, string Hit, string Last) SoundsOf(DuoArt art) => art.Shape switch
    {
        DuoShape.Blades => ("swordswipe", "daggerswipe", "clubSmash"),
        DuoShape.Ball => ("throw", "clubhit", "explosion"),
        DuoShape.Hammer => ("toolSwap", art.With == "wood" ? "axchop" : "hammer", art.With == "pan" ? "hammer" : "boulderBreak"),
        DuoShape.Bombs => ("throw", "explosion", "explosion"),
        DuoShape.Wave => ("waterSlosh", "pullItemFromWater", "dropItemInWater"),
        DuoShape.Ride => (art.With == "bus" ? "busDriveOff" : art.With == "bear" ? "Duggy" : "bigDeSelect", "clubhit", "clubSmash"),
        DuoShape.Herd => art.Key == "Shane" ? ("rooster", "cluck", "clubSmash") : ("cow", "goat", "clubSmash"),
        DuoShape.Flock => art.With == "books" ? ("book_read", "shwip", "newRecord") : ("parrot_squawk", "parrot_flap", "reward"),
        DuoShape.Pulse => ("healSound", "drumkit6", "healSound"),
        DuoShape.Rain => ("shwip", art.Key == "Lewis" ? "moneyDial" : "dwop", "boulderBreak"),
        DuoShape.Bloom => ("leafrustle", "grassyStep", "yoba"),
        DuoShape.Storm => ("thunder_small", "flameSpellHit", "thunder"),
        DuoShape.Runes => ("wand", "crystal", "yoba"),
        DuoShape.Void => ("shadowpeep", "shadowHit", "explosion"),
        DuoShape.Concert => ("toyPiano", "crystal", "newRecord"),
        DuoShape.Shout => ("dogWhistle", "clubhit", "thunder_small"),
        DuoShape.Photo => ("smallSelect", "cameraNoise", "cameraNoise"),
        _ => ("wind", "leafrustle", "wind")
    };

    // ------------------------------------------------------------------ the stage
    /// <summary>Drawn over the finished world: first the dark, then the floor, the people, and what they do on top.</summary>
    internal static void Draw(SpriteBatch b)
    {
        if (On.Value is not { } s || !ReferenceEquals(s.Place, Game1.currentLocation) || Game1.eventUp)
            return;
        double age = Clock - s.Start;
        if (age < 0 || age > s.Length)
            return;

        float ending = 1f - Part(age, s.Length - 260, 260), shown = Math.Min(Part(age, 0, 150), ending);
        var view = new Rectangle(0, 0, Game1.viewport.Width, Game1.viewport.Height);
        // after the faces it goes on being dark: the world is not lit for an instant between the two
        b.Draw(Game1.staminaRect, view, SkyCanvas.Shade(s.Art.Deep, 0.5f) * (0.78f * (s.Dark ? ending : shown)));
        Rays(b, s, age, shown);

        Floor(b, s, age);
        if (s.Full)
            Constellation(b, s, age);
        Halo(b, s, s.Who, IsAway(s) ? 0f : shown);
        Halo(b, s, s.Owner, shown);
        Arrival(b, s, age);
        DrawPeople(b, s, age);
        Throws(b, s, age);
        Front(b, s, age);
        Impacts(b, s, age);
        Thanks(b, s, age);
        Numbers(b, s, age, shown);

        // the last blow lights everything for an instant
        float flash = age >= s.Three ? 1f - Part(age, s.Three, 230) : 0f;
        if (flash > 0f && DevicePieces.HasFlashes)
            b.Draw(Game1.staminaRect, view, Color.Lerp(s.Art.Light, Color.White, 0.7f) * (flash * flash * DuoInk.LastBreath));
    }

    /// <summary>The lines that point at the middle, like in a comic.</summary>
    private static void Rays(SpriteBatch b, Stage s, double age, float shown)
    {
        Vector2 middle = L(s.Center);
        int seed = (int)(age / 70);
        float reach = Game1.viewport.Width * 0.9f;
        for (int i = 0; i < 40; i++)
        {
            float way = (i + SkyCanvas.Dice(i, seed, 21)) / 40f * MathF.Tau, from = 250f + 190f * SkyCanvas.Dice(i, seed, 23);
            var dir = new Vector2(MathF.Cos(way), MathF.Sin(way) * 0.8f);
            b.Draw(Game1.staminaRect, middle + dir * from, null, s.Art.Light * (shown * (0.06f + 0.13f * SkyCanvas.Dice(i, seed, 27))), MathF.Atan2(dir.Y, dir.X), new Vector2(0f, 0.5f), new Vector2(reach, 3f + 9f * SkyCanvas.Dice(i, seed, 25)), SpriteEffects.None, 1f);
        }
    }

    /// <summary>The trail of light of a companion who was far and is already here.</summary>
    private static void Arrival(SpriteBatch b, Stage s, double age)
    {
        float t = Part(age, 0, 260);
        if (s.CameFrom is not { } was || t >= 1f)
            return;
        Vector2 here = L(s.Who.getStandingPosition()) - new Vector2(0f, 40f), from = Vector2.Lerp(L(was) - new Vector2(0f, 40f), here, t * t), way = here - from;
        float length = way.Length(), turn = MathF.Atan2(way.Y, way.X);
        for (int i = 0; i < 3; i++)
            b.Draw(Game1.staminaRect, from + new Vector2(0f, (i - 1) * 13f), null, (i == 1 ? Color.White : s.Art.Light) * (0.8f * (1f - t)), turn, new Vector2(0f, 0.5f), new Vector2(length, i == 1 ? 12f : 6f), SpriteEffects.None, 1f);
        DuoInk.Soft(b, here, 240f, 280f, Color.White, 0.9f * (1f - t));
    }

    /// <summary>The numbers of the game, that the dark would cover, and over everything the sum of them all.</summary>
    private static void Numbers(SpriteBatch b, Stage s, double age, float shown)
    {
        foreach (Debris debris in s.Place.debris)
        {
            if (debris.debrisType.Value != Debris.DebrisType.NUMBERS || debris.Chunks.Count == 0)
                continue;
            Chunk chunk = debris.Chunks[0];
            Vector2 at = chunk.GetVisualPosition();
            NumberSprite.draw(debris.chunkType.Value, b, L(at), debris.nonSpriteChunkColor.Value, chunk.scale * 0.75f, 1f, chunk.alpha * shown, -(int)(debris.chunkFinalYLevel - at.Y) / 2);
        }
        if (s.Hurt <= 0)
            return;

        // it runs up to its new value with each blow, and jumps
        int blow = Math.Max(0, s.Landed - 1);
        float since = Part(age, s.Beat(blow), 170), leap = 1f - Part(age, s.Beat(blow), 260), larger = (blow == 2 ? 2.3f : 1.6f) + 0.7f * leap * leap;
        s.Counted = since >= 1f ? s.Hurt : (int)MathHelper.Lerp(s.Counted, s.Hurt, 0.34f);
        string sum = Math.Max(1, s.Counted).ToString(System.Globalization.CultureInfo.InvariantCulture);
        int wide = DuoInk.Letters(null, sum, 0, 0, larger, Color.White, Color.Black), high = DuoInk.LettersHeight("0", larger);
        var middle = new Vector2(Game1.viewport.Width / 2f, Game1.viewport.Height * 0.13f);
        DuoInk.Soft(b, middle, wide + 260f, high * 2.4f, s.Art.Light, 0.5f * shown);
        DuoInk.Letters(b, sum, (int)(middle.X - wide / 2f), (int)(middle.Y - high / 2f), larger, Color.Lerp(s.Art.Light, Color.White, 0.55f + 0.45f * leap) * shown, SkyCanvas.Shade(s.Art.Deep, 0.4f) * shown);
        if (blow == 2)
        {
            for (int side = -1; side <= 1; side += 2)
                SkyInk.Star(b, middle + new Vector2(side * (wide / 2f + 38f), -4f), SkyInk.Large, false, shown, 4f + 2f * leap, age, side + 4);
        }
    }

    /// <summary>The light of the one it all goes about, so somebody dark is seen too.</summary>
    private static void Halo(SpriteBatch b, Stage s, Character someone, float shown)
    {
        if (shown <= 0f)
            return;
        Vector2 feet = L(someone.getStandingPosition() + someone.drawOffset);
        Color tone = Color.Lerp(s.Art.Light, Color.White, 0.25f);
        DuoInk.Soft(b, feet, 230f, 96f, tone, 0.42f * shown);
        DuoInk.Soft(b, feet - new Vector2(0f, 48f), 190f, 230f, tone, 0.34f * shown);
    }

    /// <summary>The two of them and the monsters again, so the dark does not cover them.</summary>
    private static void DrawPeople(SpriteBatch b, Stage s, double age)
    {
        People.Clear();
        foreach (NPC npc in s.Place.characters)
        {
            if ((npc is Monster || ReferenceEquals(npc, s.Who)) && !npc.IsInvisible && Utility.isOnScreen(npc.Position, 192))
                People.Add(npc);
        }
        foreach (Farmer farmer in s.Place.farmers)
            People.Add(farmer);
        People.Sort(static (x, y) => x.StandingPixel.Y.CompareTo(y.StandingPixel.Y));
        foreach (Character someone in People)
        {
            if (someone is Monster monster)
            {
                monster.draw(b);
                monster.drawAboveAllLayers(b);
            }
            else if (ReferenceEquals(someone, s.Owner))
            {
                Weapon(b, s, age, behind: true);
                someone.draw(b);
                Weapon(b, s, age, behind: false);
            }
            else if (!ReferenceEquals(someone, s.Who) || !IsAway(s))
                someone.draw(b);
        }
        People.Clear();
    }

    /// <summary>The stars of the blows: over each enemy, one after another.</summary>
    private static void Impacts(SpriteBatch b, Stage s, double age)
    {
        for (int blow = 0; blow < 3; blow++)
        {
            double at = s.Beat(blow);
            if (age < at || age > at + 480)
                continue;
            for (int i = 0; i < s.Spots.Length; i++)
            {
                float t = Part(age, at + i * 26, 240);
                if (t is <= 0f or >= 1f)
                    continue;
                Vector2 spot = L(s.Spots[i]);
                float scale = blow == 2 ? 4.6f : 3f, turn = D(s, i, blow + 60) * 0.8f;
                DuoInk.Draw(b, DuoInk.Sheet.Hit, (int)(t * 5), spot, SkyCanvas.Shade(s.Art.Deep, 0.6f), scale * 1.22f, turn);
                DuoInk.Draw(b, DuoInk.Sheet.Hit, (int)(t * 5), spot, Color.Lerp(Color.White, s.Art.Light, t), scale, turn);
            }
            float ring = Part(age, at, blow == 2 ? 460 : 340);
            if (ring is > 0f and < 1f)
                DuoInk.Draw(b, DuoInk.Sheet.Shock, (int)(ring * 8), L(s.Center) + new Vector2(0f, 20f), DuoInk.Glow(s.Art.Light, 0.85f), blow == 2 ? 8f : 4.4f);
        }
    }

    /// <summary>When it is over, a spark between the two of them; when they are far from each other, one for each.</summary>
    private static void Thanks(SpriteBatch b, Stage s, double age)
    {
        float t = Part(age, s.Three + Rest + 40, s.Length - s.Three - Rest - 60);
        if (t is <= 0f or >= 1f)
            return;
        Vector2 one = L(s.Owner.getStandingPosition()), other = L(s.Who.getStandingPosition());
        if (Vector2.Distance(one, other) < 170f)
        {
            Spark(b, (one + other) / 2f - new Vector2(0f, 104f), t, age);
            return;
        }
        Spark(b, one - new Vector2(0f, 132f), t, age);
        Spark(b, other - new Vector2(0f, 132f), t, age);
    }

    private static void Spark(SpriteBatch b, Vector2 at, float t, double age)
    {
        float open = 1f - (1f - t) * (1f - t);
        for (int i = 0; i < 8; i++)
        {
            float way = i * MathF.Tau / 8f + 0.3f;
            SkyInk.Star(b, at + new Vector2(MathF.Cos(way), MathF.Sin(way) * 0.8f) * (14f + 62f * open), SkyInk.Medium, false, 1f - t, 4f, age, i);
        }
        SkyInk.Star(b, at, SkyInk.Large, false, 1f - t * t, 5f + 3f * (1f - t), age, 3);
    }

    // ------------------------------------------------------------------ the constellation of a full sky
    private static void Constellation(SpriteBatch b, Stage s, double age)
    {
        double start = s.One - 160;
        float shown = Math.Min(Part(age, start, 300), 1f - Part(age, s.Three + 260, 340));
        if (shown <= 0f || s.Sky is not { Painting.IsDisposed: false } sky)
            return;

        // it rises over the two of them as large as half the screen, leans over the enemies with the last blow, and its
        // twelve stars fly away
        float pixel = Math.Clamp(Game1.viewport.Height * 0.62f / sky.Painting.Height, 5f, 14f);
        float rise = Back(Part(age, start, 480)), lean = Smooth(Part(age, s.Three - 260, 260)), burst = Out(Part(age, s.Three, 600));
        float size = pixel * (0.5f + 0.5f * rise) * (1f + 0.16f * lean);
        Vector2 middle = Vector2.Lerp(new Vector2(Game1.viewport.Width / 2f, Game1.viewport.Height * 0.44f), L(s.Center), 0.35f + 0.3f * lean) + new Vector2(0f, (1f - rise) * 90f);
        Vector2 half = new Vector2(sky.Painting.Width, sky.Painting.Height) / 2f, corner = middle - half * size;
        DuoInk.Soft(b, middle, half.X * size * 2.6f, half.Y * size * 2.6f, new Color(120, 140, 255), 0.5f * shown * (1f - burst));
        b.Draw(sky.Painting, corner, null, Color.White * (0.72f * shown * (1f - burst)), 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
        foreach ((int from, int to) in sky.Figure.Lines)
            SkyInk.Line(b, corner, sky.Figure.Stars[from] * Shining.Unit, sky.Figure.Stars[to] * Shining.Unit, size, new Color(206, 220, 255) * (0.85f * shown * (1f - burst)), Part(age, start + 120, 420), false);
        for (int i = 0; i < SkyFigure.Full; i++)
        {
            Vector2 star = (sky.Figure.Stars[i] * Shining.Unit + new Vector2(0.5f)) * size - half * size;
            SkyInk.Star(b, middle + star * (1f + 0.9f * burst) + new Vector2(0f, 40f * burst * burst), SkyInk.Large, i % 4 == 3, shown, size * 0.75f * (1f - 0.4f * burst), age, i, burst * (i % 2 == 0 ? 2f : -2f));
        }
    }

    /// <summary>The painted figure of a finished sky.</summary>
    internal sealed class Shining
    {
        internal const float Unit = 2.2f;
        internal SkyFigure Figure = null!;
        internal Texture2D Painting = null!;
    }

    // ------------------------------------------------------------------ small tools for the shapes
    private static float Part(double age, double from, double length) => (float)Math.Clamp((age - from) / length, 0, 1);
    private static float Smooth(float t) => t * t * (3f - 2f * t);
    private static float Out(float t) => 1f - (1f - t) * (1f - t) * (1f - t);
    private static float Hop(float t) => 4f * t * (1f - t);

    /// <summary>It goes a little too far and comes back.</summary>
    private static float Back(float t)
    {
        t -= 1f;
        return 1f + 2.7f * t * t * t + 1.7f * t * t;
    }

    private static Vector2 L(Vector2 world) => Game1.GlobalToLocal(Game1.viewport, world);
    private static float D(Stage s, int which, int salt) => SkyCanvas.Dice(which, salt, s.Seed);

    /// <summary>Where a piece that was thrown is after a while: which way, how hard, and how much the ground pulls.</summary>
    private static Vector2 Fly(Stage s, int which, int salt, double age, float push, float pull = 0.0012f, float from = -MathF.PI, float to = 0f)
    {
        float way = from + (to - from) * D(s, which, salt), fast = push * (0.5f + 0.8f * D(s, which, salt + 1)), t = (float)age;
        return new Vector2(MathF.Cos(way) * fast * t, MathF.Sin(way) * fast * t + pull * t * t);
    }

    /// <summary>What runs across the whole screen is a little in the dark too: many clear things in a row would be like a light that blinks.</summary>
    private static readonly Color Dusk = new(200, 200, 218);

    private static void Show(SpriteBatch b, Thing thing, Vector2 center, float scale, float turn = 0f, float strength = 1f, SpriteEffects flip = SpriteEffects.None, float squash = 1f, Color? tone = null)
    {
        b.Draw(thing.Texture, new Vector2(MathF.Round(center.X), MathF.Round(center.Y)), thing.Source, (tone ?? Color.White) * strength, turn, new Vector2(thing.Source.Width / 2f, thing.Source.Height / 2f), new Vector2(scale * (2f - squash), scale * squash), flip, 1f);
    }

    /// <summary>A shadow on the ground.</summary>
    private static void Shadow(SpriteBatch b, Vector2 at, float scale, float strength) =>
        b.Draw(Game1.shadowTexture, at, null, Color.White * strength, 0f, new Vector2(Game1.shadowTexture.Width / 2f, Game1.shadowTexture.Height / 2f), scale, SpriteEffects.None, 1f);

    private static Texture2D LittleSheet => Game1.content.Load<Texture2D>(LittleThings.TextureName);

    /// <summary>A puff of dust or smoke. The largest ones fade before they break in pieces.</summary>
    private static void Puff(SpriteBatch b, Vector2 at, float t, Color tone, float scale)
    {
        if (t is <= 0f or >= 1f)
            return;
        bool large = scale > 6f;
        b.Draw(LittleSheet, at, new Rectangle((large ? Math.Min(4, (int)(t * 7f)) : (int)(t * 8f)) * 16, 96, 16, 16), tone * (large ? 1f - t * t : 1f - t * 0.6f), 0f, new Vector2(8f), scale * (large ? 0.85f + 0.3f * t : 1f), SpriteEffects.None, 1f);
    }

    /// <summary>Pieces that jump out of a point and fall.</summary>
    private static void Pieces(SpriteBatch b, Stage s, IReadOnlyList<Thing> things, Vector2 from, double since, int count, float push, float scale, int salt, double lasts = 640)
    {
        if (since < 0 || since > lasts || things.Count == 0)
            return;
        float fade = 1f - Part(since, lasts - 200, 200);
        for (int i = 0; i < count; i++)
            Show(b, things[i % things.Count], from + Fly(s, i, salt, since, push), scale * (0.75f + 0.5f * D(s, i, salt + 2)), i + (float)since * 0.008f * (i % 2 == 0 ? 1f : -1f), fade);
    }

    /// <summary>The things of a strike, by the names its table gives them.</summary>
    private static List<Thing> Gather(string names)
    {
        var things = new List<Thing>();
        foreach (string name in names.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (name is "flasks" or "letters")
            {
                DuoInk.Sheet sheet = name == "flasks" ? DuoInk.Sheet.Flask : DuoInk.Sheet.Letter;
                for (int i = 0; i < DuoInk.Pictures(sheet); i++)
                    things.Add(Of(sheet, i));
                continue;
            }
            if (!name.StartsWith('('))
                continue;
            ParsedItemData data = ItemRegistry.GetDataOrErrorItem(name);
            things.Add(new Thing(data.GetTexture(), data.GetSourceRect()));
        }
        return things;
    }

    private static Thing Of(DuoInk.Sheet sheet, int picture)
    {
        (Texture2D texture, Rectangle source) = DuoInk.Piece(sheet, picture);
        return new Thing(texture, source);
    }
}
