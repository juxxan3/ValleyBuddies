using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Walking;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// What two friends do together: stones all the year round, one game for each season, a dance wherever there is a jukebox and
/// a boat on every quiet water. New ones go at the end: the number is their place in the sheet of the keepsakes.
/// </summary>
internal enum GameKind { Stones, Snow, Water, Leaves, Kites, Dance, Boat, Golf, Ball }

/// <summary>
/// One of the games, on the map itself and with the two of them in it. The host of the games opens and closes the curtain,
/// counts to three and keeps the board; each game only says how it is played.
/// </summary>
internal abstract class SeasonGame
{
    internal readonly GameKind Kind;
    internal readonly NPC Who;
    internal readonly Farmer Me;
    internal readonly GameLocation Place;

    /// <summary>The points of the farmer and of the companion. When they play together, all of them are in the first.</summary>
    internal int Mine, Theirs;

    /// <summary>For how long it has been played, in milliseconds.</summary>
    internal double Age;

    protected readonly Random Dice = new();
    protected readonly GameCamera Camera;

    protected SeasonGame(GameKind kind, NPC who, Farmer me, GameCamera camera)
    {
        Kind = kind;
        Who = who;
        Me = me;
        Place = me.currentLocation;
        Camera = camera;
    }

    /// <summary>How the texts call it.</summary>
    internal string Key => KeyOf(Kind);

    internal static string KeyOf(GameKind kind) => kind switch { GameKind.Golf => "golf", GameKind.Ball => "ball", GameKind.Stones => "stones", GameKind.Snow => "snow", GameKind.Water => "water", GameKind.Leaves => "leaves", GameKind.Kites => "kites", GameKind.Dance => "dance", _ => "boat" };

    // ------------------------------------------------------------------ the rules
    /// <summary>How long it lasts; none when it is not the clock that ends it.</summary>
    internal virtual double Length => 0;

    /// <summary>Whether they play on the same side.</summary>
    internal virtual bool IsTogether => false;

    /// <summary>Whether the farmer walks around while it is played.</summary>
    internal virtual bool IsFree => false;

    /// <summary>Whether the farmer can take a step now. On a phone it is the game that moves them.</summary>
    internal virtual bool CanWalk => true;

    /// <summary>Whether a finger on this place of the world is to walk there, and not to play.</summary>
    internal virtual bool WalksTo(Vector2 world) => true;

    /// <summary>Whether it begins with three, two, one. A ride is not a race.</summary>
    internal virtual bool HasCount => true;

    internal abstract bool IsOver { get; }

    /// <summary>What is remembered as the best of this game.</summary>
    internal virtual int Mark => Mine;

    /// <summary>One, two or three stars, for the games that are played together.</summary>
    internal virtual int Medal => 0;

    /// <summary>What is read at the end of a game that is played together, and which lines the companion has for it.</summary>
    internal virtual string TogetherKey => "game.together";

    internal virtual string ProudKind => "proud";

    // ------------------------------------------------------------------ its life
    /// <summary>Looks for a place to play. Without one there is no game.</summary>
    internal abstract bool FindRoom();

    /// <summary>The piece of the map that it takes, in tiles, so that nobody else plays on top; empty when it takes none.</summary>
    internal virtual Rectangle Floor => Rectangle.Empty;

    /// <summary>The curtain begins to close: the moment for what takes a little while.</summary>
    internal virtual void Prepare()
    {
    }

    /// <summary>Behind the curtain everything is put in its place.</summary>
    internal abstract void Set();

    /// <summary>Behind the curtain too, but while the screen is being drawn: for the pictures that have to be made only once.</summary>
    internal virtual void Sketch(SpriteBatch b)
    {
    }

    internal abstract void Play(double ms);

    /// <summary>While it is not being played: before the count, and once it is over.</summary>
    internal virtual void Rest(double ms, bool over)
    {
    }

    /// <summary>It has just ended.</summary>
    internal virtual void End()
    {
    }

    /// <summary>How long the last scene takes, before the board says who won.</summary>
    internal virtual double Finale => 1500;

    /// <summary>The button was pressed, pointing at this place of the world.</summary>
    internal virtual void Press(Vector2 world, bool pointing)
    {
    }

    /// <summary>The same, for a game where each button does something else.</summary>
    internal virtual void Press(SButton button, Vector2 world, bool pointing) => Press(world, pointing);

    /// <summary>The player wants to leave. True when the game was already won, and it only goes straight to its end.</summary>
    internal virtual bool Skips() => false;

    /// <summary>A menu is open, or the window is behind another one: what sounds stops too, and goes on afterwards.</summary>
    internal virtual void Hold(bool waits)
    {
    }

    /// <summary>Takes away what the game brought.</summary>
    internal virtual void Clear()
    {
    }

    // ------------------------------------------------------------------ a scene of its own
    /// <summary>Whether it is played in front of a scene that hides the map.</summary>
    internal virtual bool HasScene => false;

    /// <summary>Whether the curtain has to close before leaving it, because the two of them are not where they were.</summary>
    internal virtual bool NeedsCurtain => HasScene;

    /// <summary>The top of the head of the companion on the screen, when they are in a scene and not on the map.</summary>
    internal virtual Vector2? HeadInScene => null;

    // ------------------------------------------------------------------ the photo that is kept of it
    /// <summary>In which moment of the last scene it is taken.</summary>
    internal virtual double PhotoMs => 420;

    /// <summary>What is in the middle of it, in pixels of the world.</summary>
    internal virtual Vector2 PhotoAt => (MyFeet + TheirFeet) / 2f - new Vector2(0f, 56f);

    // ------------------------------------------------------------------ how it is seen
    /// <summary>What stands among the people: sorted with them, and dark when it is night.</summary>
    internal virtual void DrawWorld(SpriteBatch b, double now)
    {
    }

    /// <summary>What floats over the world.</summary>
    internal virtual void DrawAbove(SpriteBatch b, double now)
    {
    }

    /// <summary>What belongs to the screen.</summary>
    internal virtual void DrawSigns(SpriteBatch b, double now)
    {
    }

    /// <summary>Whether the game draws a pointer of its own.</summary>
    internal virtual bool HasPointer => false;

    /// <summary>Whether the pointer of the game is of any use now.</summary>
    internal virtual bool ShowsPointer => !HasPointer && Kind != GameKind.Kites;

    /// <summary>The part of the world that has to be seen to play, so that no cloud of words stands on it.</summary>
    internal virtual Rectangle Busy => Rectangle.Empty;

    /// <summary>What the board takes: to each side of the middle, and from the top.</summary>
    internal virtual Point BoardSize => new(GameBoard.BoardHalf, GameBoard.BoardHeight);

    /// <summary>Draws a board of its own in the place of the one that all of them share. False when the game has none.</summary>
    internal virtual bool DrawBoard(SpriteBatch b, SkyKind sky, CloudMood clouds, float open, double sinceMine, double now) => false;

    // ------------------------------------------------------------------ small things all of them need
    protected static Vector2 Local(Vector2 world) => new(world.X - Game1.viewport.X, world.Y - Game1.viewport.Y);

    protected static float DepthOf(float y, float over = 0f) => Math.Clamp((y + over) / 10000f, 0.000002f, 0.9999f);

    protected Vector2 MyFeet => Trail.FeetOf(Me);

    protected Vector2 TheirFeet => Trail.FeetOf(Who);

    protected float Any(float from, float to) => from + (float)Dice.NextDouble() * (to - from);

    protected bool Chance(float of) => Dice.NextDouble() < of;

    /// <summary>A place for the feet of the farmer, at once.</summary>
    protected void PutMe(Vector2 feet, int facing)
    {
        Me.Position += feet - Trail.FeetOf(Me);
        Me.faceDirection(facing);
    }

    /// <summary>A soft shadow on the ground under something that flies.</summary>
    protected static void Shadow(SpriteBatch b, Vector2 ground, float scale, float strength)
    {
        Texture2D shadow = Game1.shadowTexture;
        b.Draw(shadow, Local(ground), shadow.Bounds, Color.White * strength, 0f, new Vector2(shadow.Width / 2f, shadow.Height / 2f), scale, SpriteEffects.None, 0.000004f);
    }

    /// <summary>A ring on the ground, seen from above and a little from the side.</summary>
    protected static void Ring(SpriteBatch b, Vector2 world, float reach, Color tone, int dot = 4, float depth = 0.000006f, int many = 0)
    {
        Vector2 at = Local(world);
        int dots = many > 0 ? many : Math.Clamp((int)(reach * 0.62f), 10, 44);
        for (int i = 0; i < dots; i++)
        {
            float way = i * MathF.Tau / dots;
            int x = (int)MathF.Round((at.X + MathF.Cos(way) * reach) / 2f) * 2 - dot / 2, y = (int)MathF.Round((at.Y + MathF.Sin(way) * reach * 0.56f) / 2f) * 2 - dot / 2;
            b.Draw(Game1.staminaRect, new Rectangle(x, y, dot, dot), null, tone, 0f, Vector2.Zero, SpriteEffects.None, depth);
        }
    }

    /// <summary>A sound, if this game has it.</summary>
    internal static void Say(string cue, int pitch = 1200, float volume = 1f) => LiveSound.Once(cue, volume, pitch);

    /// <summary>The companion says one of the lines of this kind.</summary>
    protected void Line(string kind, int many, int ms = 2200) => GameHost.Line(Who, Me, kind, many, ms);

    /// <summary>The middle of the head of the companion, in pixels of the world.</summary>
    protected Vector2 TheirHead
    {
        get
        {
            Vector2 head = CloudSpeech.HeadOf(Who);
            return new Vector2(head.X + Game1.viewport.X, head.Y + Game1.viewport.Y);
        }
    }

    /// <summary>The top of the head of the farmer, in pixels of the world.</summary>
    protected Vector2 MyHead => new(Me.Position.X + 32f, Me.Position.Y - 62f + Me.yJumpOffset);

    /// <summary>The companion leans while they throw something: nobody else has pictures for that.</summary>
    protected void Lean(float turn) => Who.rotation = turn;

    /// <summary>Whether the button of playing is still down.</summary>
    protected static bool IsHeld
    {
        get
        {
            foreach (InputButton one in Game1.options.useToolButton)
            {
                if (Down(one))
                    return true;
            }
            foreach (InputButton one in Game1.options.actionButton)
            {
                if (Down(one))
                    return true;
            }
            var pad = Game1.input.GetGamePadState();
            return pad.IsButtonDown(Microsoft.Xna.Framework.Input.Buttons.X) || pad.IsButtonDown(Microsoft.Xna.Framework.Input.Buttons.A) || Game1.input.GetKeyboardState().IsKeyDown(Microsoft.Xna.Framework.Input.Keys.Space);
        }
    }

    private static bool Down(InputButton one)
    {
        var mouse = Game1.input.GetMouseState();
        return one.mouseLeft ? mouse.LeftButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed
            : one.mouseRight ? mouse.RightButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed
            : Game1.input.GetKeyboardState().IsKeyDown(one.key);
    }

    // ------------------------------------------------------------------ the arm of the farmer
    /// <summary>The farmer throws: the pictures of the game for a swing, from 0 to 5, without anything in the hand.</summary>
    protected static void Arm(Farmer me, int facing, int step) =>
        Show(me, facing, (facing == 0 ? 36 : facing == 2 ? 24 : 30) + Math.Clamp(step, 0, 5), true, facing == 3);

    /// <summary>Both arms up.</summary>
    protected static void Cheer(Farmer me) => Show(me, 2, 57);

    /// <summary>
    /// The farmer keeps this picture until they are asked for another one. With only the picture, the game would give them
    /// back the one of standing still as soon as the time of their last animation is over.
    /// </summary>
    internal static void Show(Farmer me, int facing, int picture, bool bothArms = false, bool flip = false)
    {
        if (me.FarmerSprite is not { } sprite)
            return;
        sprite.PauseForSingleAnimation = true;
        me.faceDirection(facing);
        sprite.setCurrentSingleFrame(picture, 32000, bothArms, flip);
        sprite.interval = 32000f;
        sprite.timer = 0f;
    }

    /// <summary>The farmer stands as always.</summary>
    internal static void Stand(Farmer me, int facing)
    {
        if (me.FarmerSprite is not { } sprite)
            return;
        sprite.PauseForSingleAnimation = false;
        me.faceDirection(facing);
        sprite.StopAnimation();
    }

    /// <summary>Snow, water or leaves that jump where something lands.</summary>
    protected void Burst(Vector2 at)
    {
        if (Kind == GameKind.Snow)
            LittleThings.SnowBurst(Place, at);
    }
}
