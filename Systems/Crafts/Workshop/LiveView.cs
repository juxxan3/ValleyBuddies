using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The framed picture beside the table: the piece as it will be in life, while it is still being painted. Clothes walk
/// about on you or on a companion, a rug lies by the fire, a ring rests in its case, a kite pulls at its string.
/// </summary>
internal sealed class LiveView : IDisposable
{
    private const double TurnEveryMs = 2900, StepMs = 190;

    private static readonly Color Line = new(250, 246, 232), Ribbon = new(214, 72, 72), Fire = new(255, 170, 80);

    private readonly ICraftTrade _trade;
    private readonly string _asset;
    private readonly CraftDoll? _doll;
    private readonly Item? _piece;
    private readonly List<NPC> _friends = new();
    private BodyModel? _friend;
    private int _model, _facing;
    private double _age, _turnedAt;
    private float _hop;
    private bool _isBehind;

    internal LiveView(ICraftTrade trade, CraftDesign design)
    {
        _trade = trade;
        _asset = "Mods/juxxan.valleybuddies/Craft/" + CraftRegistry.LiveId(trade);
        _doll = CraftDoll.For(trade, design);
        if (_doll == null)
            return;
        _piece = ItemRegistry.Create(trade.Qualifier + CraftRegistry.LiveId(trade));
        foreach (NPC friend in Near())
        {
            if (WardrobeModule.CanWear(friend, out bool onlyHats) && (!onlyHats || trade.Key == "hat"))
                _friends.Add(friend);
        }
    }

    /// <summary>Those who are with this player.</summary>
    internal static List<NPC> Near()
    {
        var near = new List<NPC>();
        if (!Context.IsWorldReady)
            return near;
        foreach (CompanionHudSnapshot snapshot in NpcActionExecutor.Instance.GetCompanionHudSnapshots(Game1.player.UniqueMultiplayerID))
        {
            if (snapshot.PrimaryNpc is { } who && !near.Contains(who) && near.Count < 6)
                near.Add(who);
        }
        return near;
    }

    /// <summary>Whether there is a body in the frame, that can be turned around.</summary>
    internal bool HasBody => _doll != null;

    /// <summary>Whether somebody else can try it on.</summary>
    internal bool HasFriends => _friends.Count > 0;

    /// <summary>Who has it on, or nobody when it is the player.</summary>
    internal NPC? Wearer => _model == 0 ? null : _friends[_model - 1];

    /// <summary>Who would be next.</summary>
    internal NPC? NextWearer => _model < _friends.Count ? _friends[_model] : null;

    /// <summary>The texture the game itself is using for the piece on the table, when there is one.</summary>
    internal Texture2D? Texture => _doll == null ? null : Game1.content.Load<Texture2D>(_asset);

    internal void Turn()
    {
        _doll?.Turn();
        _facing = (_facing + 1) % 4;
        (_turnedAt, _hop) = (_age, 1f);
    }

    internal void PassOn(CraftDesign design)
    {
        _model = (_model + 1) % (_friends.Count + 1);
        _friend?.Dispose();
        _friend = Wearer is { } who ? BodyModel.Of(who) : null;
        (_facing, _turnedAt, _hop) = (0, _age, 1f);
        Show(design, isSettled: true);
    }

    /// <summary>The piece has changed. A companion only changes when the brush leaves the cloth: that is more work.</summary>
    internal void Show(CraftDesign design, bool isSettled)
    {
        _doll?.Repaint(design);
        _isBehind |= _friend != null;
        if (isSettled)
            Settle();
    }

    internal void Settle()
    {
        if (!_isBehind || _friend == null || _piece == null)
            return;
        _isBehind = false;
        _friend.Wear(_piece);
    }

    internal void Update(GameTime time)
    {
        float past = (float)time.ElapsedGameTime.TotalMilliseconds;
        _age += past;
        _hop *= MathF.Exp(-past * 0.0085f);
        _doll?.Update(time);
        if (_friend != null && _age - _turnedAt > TurnEveryMs)
        {
            _facing = (_facing + 1) % 4;
            _turnedAt = _age;
        }
    }

    // ------------------------------------------------------------------ drawing
    /// <param name="texture">The finished texture of the piece.</param>
    /// <param name="spot">Where a square of the painting is on the screen.</param>
    internal void Draw(SpriteBatch b, Texture2D texture, Func<float, float, Vector2> spot, int px)
    {
        Rectangle view = _trade.PreviewViews[0];
        var half = new Vector2(view.Width / 2f, view.Height / 2f);
        float age = (float)_age;
        if (_doll != null)
        {
            DrawBody(b, spot(35f, 83f), px);
            return;
        }

        switch (_trade.Key)
        {
            case "rug":
                b.Draw(Game1.staminaRect, Box(spot(12f, 55f), 48f * px, 32f * px), Color.Black * 0.22f);
                b.Draw(texture, spot(11f, 54f), view, Color.White, 0f, Vector2.Zero, px, SpriteEffects.None, 1f);
                // the fire moves on the wool
                float glow = 0.07f + 0.05f * MathF.Sin(age * 0.007f) * MathF.Sin(age * 0.0031f + 1f);
                b.Draw(Game1.staminaRect, Box(spot(20f, 54f), 30f * px, 6f * px), Lit(Fire, glow));
                b.Draw(Game1.staminaRect, Box(spot(16f, 60f), 38f * px, 7f * px), Lit(Fire, glow * 0.5f));
                break;

            case "ring":
                Piece(spot(35.5f, 55f), 2f * px, 0f, Vector2.One);
                float blink = age % 1700f / 1700f;
                if (blink < 0.45f)
                {
                    int which = (int)(age / 1700f) % 5;
                    CloudBits.Draw(b, CloudBit.Sparkle, spot(35.5f + (which * 7 % 11 - 5) * 2f, 48f + which * 5 % 9), Color.White * MathF.Sin(blink / 0.45f * MathF.PI), Math.Max(2f, px * 0.8f));
                }
                break;

            case "treat":
                Piece(spot(35.5f, 57f), 2f * px, 0f, Vector2.One);
                for (int i = 0; i < 3; i++)
                {
                    float rise = (age / 2600f + i / 3f) % 1f;
                    CloudBits.Draw(b, i == 1 ? CloudBit.SteamB : CloudBit.SteamA, spot(28f + i * 8f + MathF.Sin(age * 0.002f + i) * 1.5f, 42f - rise * 16f), Color.White * (0.75f * MathF.Sin(rise * MathF.PI)), Math.Max(2f, px * 0.8f));
                }
                break;

            case "toy":
                // it sleeps on your pillow, and breathes
                float breath = MathF.Sin(age * 0.0022f) * 0.025f;
                Piece(spot(35.5f, 49f), 2f * px, 0f, new Vector2(1f - breath * 0.5f, 1f + breath));
                float dream = age % 3400f / 3400f;
                CloudBits.Draw(b, dream < 0.5f ? CloudBit.ZSmall : CloudBit.Z, spot(49f + dream * 4f, 36f - dream * 14f), Color.White * MathF.Sin(dream * MathF.PI), Math.Max(2f, px * 0.75f));
                break;

            case "kite":
                DrawKite();
                break;

            case "glass":
                b.Draw(texture, spot(19f, 16f), view, Color.White, 0f, Vector2.Zero, 2f * px, SpriteEffects.None, 1f);
                // the light comes through and spreads
                float sun = 0.16f + 0.05f * MathF.Sin(age * 0.0011f);
                b.Draw(texture, spot(35f, 48f), view, Lit(Color.White, sun), 0f, half, 2.35f * px, SpriteEffects.None, 1f);
                b.Draw(texture, spot(35f, 50f), view, Lit(Color.White, sun * 0.5f), 0f, half, 2.8f * px, SpriteEffects.None, 1f);
                break;

            default:
                Piece(spot(35.5f, 50f), 2f * px, 0f, Vector2.One);
                break;
        }

        void Piece(Vector2 middle, float size, float turn, Vector2 stretch)
        {
            // what grows, grows from its foot
            Vector2 foot = middle + new Vector2(0f, half.Y * size);
            var origin = new Vector2(half.X, view.Height);
            b.Draw(texture, foot + new Vector2(px, px), view, Color.Black * 0.28f, turn, origin, stretch * size, SpriteEffects.None, 1f);
            b.Draw(texture, foot, view, Color.White, turn, origin, stretch * size, SpriteEffects.None, 1f);
        }

        void DrawKite()
        {
            float turn = MathF.Sin(age * 0.0014f) * 0.16f;
            Vector2 middle = spot(37f + MathF.Sin(age * 0.0009f) * 5f, 35f + MathF.Sin(age * 0.0013f + 1f) * 4f), hand = spot(13f, 87f);
            Vector2 knot = middle + Turned(new Vector2(0f, 7f * 2f * px), turn), pull = (knot + hand) / 2f + new Vector2(-9f, 9f + MathF.Sin(age * 0.002f) * 3f) * px;
            const int beads = 46;
            for (int i = 0; i <= beads; i++)
            {
                float t = i / (float)beads;
                Vector2 at = Curve(knot, pull, hand, t);
                b.Draw(Game1.staminaRect, new Rectangle((int)at.X, (int)at.Y, Math.Max(1, px / 2), Math.Max(1, px / 2)), Line * 0.9f);
            }
            // its tail, with three bows
            for (int i = 1; i <= 12; i++)
            {
                float t = i / 12f;
                Vector2 at = knot + new Vector2((MathF.Sin(age * 0.004f - t * 4f) * 4f * t + 7f * t) * px, 15f * t * px);
                b.Draw(Game1.staminaRect, new Rectangle((int)at.X, (int)at.Y, px, px), i % 4 == 0 ? Ribbon : Line);
                if (i % 4 != 0)
                    continue;
                b.Draw(Game1.staminaRect, new Rectangle((int)at.X - 2 * px, (int)at.Y - px, px * 2, px * 2), Ribbon);
                b.Draw(Game1.staminaRect, new Rectangle((int)at.X + px, (int)at.Y - px, px * 2, px * 2), Ribbon);
            }
            b.Draw(texture, middle, view, Color.White, turn, half, 2f * px, SpriteEffects.None, 1f);
        }
    }

    private static Rectangle Box(Vector2 at, float wide, float tall) => new((int)at.X, (int)at.Y, (int)wide, (int)tall);

    /// <summary>A color that adds light instead of covering.</summary>
    private static Color Lit(Color color, float strength) => new((int)(color.R * strength), (int)(color.G * strength), (int)(color.B * strength), 0);

    private static Vector2 Turned(Vector2 v, float turn) => new(v.X * MathF.Cos(turn) - v.Y * MathF.Sin(turn), v.X * MathF.Sin(turn) + v.Y * MathF.Cos(turn));

    private static Vector2 Curve(Vector2 a, Vector2 b, Vector2 c, float t) => a * ((1f - t) * (1f - t)) + b * (2f * t * (1f - t)) + c * (t * t);

    /// <summary>A body twice as large as this, by the point between its feet.</summary>
    internal void DrawBody(SpriteBatch b, Vector2 feet, float px)
    {
        if (px <= 0.01f || _doll == null)
            return;
        float hop = MathF.Round(MathF.Sin(Math.Min(1f, _hop) * MathF.PI) * 4f) * px;
        b.Draw(Game1.shadowTexture, feet - new Vector2(0f, 2f * px), null, Color.White * 0.8f, 0f, new Vector2(Game1.shadowTexture.Bounds.Center.X, Game1.shadowTexture.Bounds.Center.Y), 2f * px, SpriteEffects.None, 1f);
        if (_friend != null)
        {
            _friend.Draw(b, _facing, (int)(_age / StepMs) % 4, feet - new Vector2(0f, hop), 2f * px, Color.White);
            return;
        }

        // the game only knows how to draw a farmer at one size: the whole sheet is enlarged under the pencil
        float size = 2f * px / Game1.pixelZoom;
        Vector2 corner = feet - new Vector2(16f, 32f) * (2f * px) * new Vector2(0.5f, 1f) - new Vector2(0f, hop);
        b.End();
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, null, null, null, Matrix.CreateScale(size, size, 1f) * Matrix.CreateTranslation(corner.X, corner.Y, 0f));
        _doll.Draw(b, Vector2.Zero);
        b.End();
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
    }

    public void Dispose()
    {
        _friend?.Dispose();
        _friend = null;
        _doll?.Close();
    }
}
