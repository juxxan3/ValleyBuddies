using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Bridge;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>
/// The cloud herself, on this screen only: the game never knows about her, so nobody bumps into her and nothing of her is saved.
/// She is over a point of the ground, as high as she likes.
/// </summary>
internal sealed class HatBody : ScreenBody
{
    internal const string Id = "HatCloud";

    internal readonly HatLook Look = new();

    /// <summary>The point of the ground that is under her, in pixels of the map.</summary>
    internal Vector2 Ground;
    internal float Height, Turn, Strength = 1f;
    internal Vector2 Press = Vector2.One;
    internal bool IsTurned, IsHidden;

    /// <summary>She sleeps; it rains under her; she is looking at herself in the water.</summary>
    internal bool IsAsleep, IsRaining, IsMirrored;

    /// <summary>Her hat, when the wind has taken it: how far it is from where it should be, and how much it has turned.</summary>
    internal Vector2? HatAway;
    internal float HatTurn;

    /// <summary>What she carries in front of her, and a butterfly that comes to her hat.</summary>
    internal Item? Gift;
    internal Vector2? Butterfly;
    internal bool HasSuitcase;

    /// <summary>Somebody who has come flying with her.</summary>
    internal NPC? Rider;

    /// <summary>Until when her mouth moves, in her own time.</summary>
    internal double TalksUntil;

    internal HatBody(GameLocation place, Vector2 ground, string shown)
        : base(new AnimatedSprite("Characters\\Toddler", 0, 16, 32), place, ground, Id, shown)
    {
        Age = NPC.child;
        Portrait = HatCloud.Portrait;
        Ground = ground;
        Settle();
    }

    /// <summary>The words over her head follow her there.</summary>
    internal void Settle()
    {
        Position = Ground - new Vector2(32f, 48f);
        yJumpOffset = -(int)Height;
        Sprite.SpriteHeight = (HatArt.TallOf(Look) + 10) / 4;
        FacingDirection = IsTurned ? 3 : 1;
    }

    /// <summary>What she says is only for whoever plays on this screen.</summary>
    internal new void Say(string words, int ms) => Whisper(this, words, ms);

    /// <summary>Somebody says something that the other players do not hear.</summary>
    internal static void Whisper(NPC who, string words, int ms)
    {
        bool before = TextAboveHeadPatches.IsApplyingRemoteSpeech;
        TextAboveHeadPatches.IsApplyingRemoteSpeech = true;
        try
        {
            TalkAmount.Say(who, words, ms);
        }
        finally
        {
            TextAboveHeadPatches.IsApplyingRemoteSpeech = before;
        }
    }

    internal bool IsTalking => textAboveHeadTimer > 0;

    /// <summary>Whatever she was saying is over in a moment.</summary>
    internal void Hush(int ms = 200) => textAboveHeadTimer = Math.Min(textAboveHeadTimer, ms);

    internal void LookAt(Vector2 where)
    {
        float aside = where.X - Ground.X;
        IsTurned = false;
        Look.Eyes = Math.Abs(aside) < 40f ? where.Y < Ground.Y - Height - 90f ? "up" : "open" : aside > 0f ? "right" : "left";
    }

    /// <summary>What is seen of her, in pixels of the map.</summary>
    internal Rectangle Area
    {
        get
        {
            int tall = HatArt.TallOf(Look);
            return new Rectangle((int)Ground.X - 66, (int)(Ground.Y - Height) - tall, 132, tall + 8);
        }
    }

    // ------------------------------------------------------------------ drawing
    private static readonly Rectangle ButterflyPicture = new(128, 96, 16, 16);

    internal void Draw(SpriteBatch b, double age)
    {
        if (IsHidden || !Utility.isOnScreen(Ground - new Vector2(0f, Height), 260))
            return;
        Vector2 ground = Game1.GlobalToLocal(Game1.viewport, Ground);
        float layer = Math.Max(0.0002f, (Ground.Y - 16f) / 10000f), far = Math.Clamp(Height / 640f, 0f, 1f);
        if (Height < 640f && !IsRoof)
            b.Draw(Game1.shadowTexture, ground, null, Color.White * (0.85f * (1f - far * 0.7f) * Strength), 0f, new Vector2(Game1.shadowTexture.Width / 2f, Game1.shadowTexture.Height / 2f), 7.4f * (1f - far * 0.55f), SpriteEffects.None, layer - 2E-05f);

        float sway = Height > 6f && !IsAsleep ? MathF.Sin((float)age / 430f) * 5f : 0f;
        Vector2 feet = ground - new Vector2(0f, Height + sway), press = Press;
        if (IsAsleep)
            press = new Vector2(1f + MathF.Sin((float)age / 900f) * 0.02f, 1f + MathF.Sin((float)age / 900f + 2f) * 0.03f);

        if (IsMirrored)
            HatArt.Draw(b, Look, ground + new Vector2(MathF.Sin((float)age / 260f) * 3f, 214f), 4f, age, layer - 1E-05f, 0.26f * Strength, MathF.PI, press, !IsTurned);
        string mouth = Look.Mouth;
        if (age < TalksUntil && Look.Mouth is not ("laugh" or "ah"))
            Look.Mouth = (int)(age / 105) % 2 == 0 ? "a" : mouth == "o" ? "oh" : mouth;
        bool hasHat = Look.HasHat;
        Look.HasHat = hasHat && HatAway == null;
        // whoever flies on her holds on with both hands and does not look down
        if (Rider?.Sprite?.Texture is { IsDisposed: false } rider)
            b.Draw(rider, feet - new Vector2(32f, 206f), new Rectangle(0, 0, 16, 32), Color.White * Strength, 0f, Vector2.Zero, 4f, SpriteEffects.None, layer - 1E-06f);
        HatArt.Draw(b, Look, feet, 4f, age, layer, Strength, Turn, press, IsTurned);
        (Look.Mouth, Look.HasHat) = (mouth, hasHat);

        if (HatAway is { } away)
            HatArt.DrawHat(b, Look.Hat, Look.Pin, feet - new Vector2(0f, HatArt.Under * 4f) + away, new Vector2(4f), layer + 3E-06f, Color.White * Strength, HatTurn, SpriteEffects.None, 0f);
        if (HasSuitcase)
            b.Draw(HatArt.Sheet, feet + new Vector2(IsTurned ? -86f : 86f, -38f), HatArt.Piece(IsSuitcaseOpen ? "suitcase_open" : "suitcase"), Color.White * Strength, MathF.Sin((float)age / 150f) * 0.05f, new Vector2(24f, 34f), 4f, SpriteEffects.None, layer + 4E-06f);
        if (Gift != null)
            Gift.drawInMenu(b, feet + new Vector2(-32f, -52f + MathF.Sin((float)age / 260f) * 3f), 1f, Strength, layer + 5E-06f, StackDrawType.Hide, Color.White, drawShadow: false);
        if (Butterfly is { } wing)
            b.Draw(Game1.content.Load<Texture2D>("TileSheets\\critters"), feet + new Vector2(0f, -130f) + wing, new Rectangle(ButterflyPicture.X + 16 * ((int)(age / (wing == Vector2.Zero ? 340 : 80)) % 4), ButterflyPicture.Y, 16, 16),
                Color.White, 0f, new Vector2(8f, 12f), 4f, SpriteEffects.None, layer + 6E-06f);
        if (IsRaining)
            DrawRain(b, feet, ground, age, layer);
    }

    /// <summary>On a roof there is no shadow on the ground.</summary>
    internal bool IsRoof;

    internal bool IsSuitcaseOpen;

    private void DrawRain(SpriteBatch b, Vector2 feet, Vector2 ground, double age, float layer)
    {
        float deep = Math.Max(24f, Height);
        for (int i = 0; i < 9; i++)
        {
            float t = (float)((age / 520 + i * 0.37) % 1), x = (i * 37 % 92) - 46f;
            CloudBits.Draw(b, CloudBit.Drop, new Vector2(feet.X + x, feet.Y - 26f + (deep + 26f) * t), Color.White * (Strength * Math.Min(1f, (1f - t) * 4f)), 2f, 0f, layer + 2E-06f);
        }
    }

    /// <summary>What the night does not darken: her words, and what she dreams.</summary>
    internal void DrawAbove(SpriteBatch b, double age)
    {
        if (IsAsleep && !IsTalking && !IsHidden)
        {
            Vector2 head = Game1.GlobalToLocal(Game1.viewport, Ground - new Vector2(-34f, Height + 104f));
            for (int i = 0; i < 2; i++)
            {
                float t = (float)((age / 2800 + i * 0.5) % 1);
                CloudBits.Draw(b, i == 0 ? CloudBit.Z : CloudBit.ZSmall, head + new Vector2(t * 30f + MathF.Sin(t * 7f) * 8f, -t * 62f), Color.White * Math.Min(1f, (1f - t) * 2.2f), 4f);
            }
        }
        drawAboveAlwaysFrontLayer(b);
    }
}
