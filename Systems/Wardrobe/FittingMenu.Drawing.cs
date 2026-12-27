using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Objects;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Wardrobe;

/// <summary>How the fitting room is drawn: a painted room, and on it the things that move.</summary>
internal sealed partial class FittingMenu
{
    // the room is painted larger than what is always seen, for windows of any shape
    private const string RoomAsset = "assets/workshop/fitting.png";
    internal const string BitsAsset = "assets/workshop/fitting_bits.png";
    private const int RoomLeft = 80, RoomTop = 40;

    // where the painter left each loose piece
    private static readonly Rectangle CurtainPiece = new(0, 8, 16, 124), PelmetPiece = new(20, 0, 160, 24), HangerPiece = new(20, 28, 22, 14), TurnPiece = new(44, 28, 24, 18), EmptyPiece = new(72, 28, 20, 20);

    private static readonly Color Dark = new(20, 8, 22);

    private static Texture2D Room => WardrobeModule.Art(RoomAsset);

    private static Texture2D Bits => WardrobeModule.Art(BitsAsset);

    private static float Ease(float t) => t * t * (3f - 2f * t);

    /// <summary>One square of the body of who is on the stand: twice that of the room.</summary>
    private int Figure => _px * 2;

    public override void draw(SpriteBatch b)
    {
        double now = Now;
        Texture2D room = Room, bits = Bits;
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        b.Draw(room, new Vector2(_left - RoomLeft * _px, _top - RoomTop * _px), null, Color.White, 0f, Vector2.Zero, _px, SpriteEffects.None, 1f);

        DrawMirrors(b, room);
        DrawRail(b, bits);
        DrawBoard(b, bits);
        DrawBody(b);
        DrawCurtain(b, bits, now);
        DrawFlights(b);
        DrawSparks(b);
        DrawButtons(b, bits, now);
        DrawPaper(b);

        Vector2 head = Spot(160, _who.Sprite.SpriteHeight == 24 ? 98 : 82) - new Vector2(0f, _hop * 5f * _px), above = Spot(160, 57);
        _oldNote?.Draw(b, above, head, now);
        _note?.Draw(b, new Vector2(above.X, Math.Min(above.Y, head.Y - 26f - _note.Height / 2f)), head, now);

        if (_held != null && _hasMoved)
            DrawGarment(b, _held, _heldAt + new Vector2(0f, 4f), Figure, MathF.Sin((float)_age * 0.009f) * 0.09f, Color.White, shadow: true);

        float dark = _act == Act.Opening ? 1f - (float)Math.Clamp((_age - 40) / FirstDarkMs, 0, 1) : _act == Act.Leaving ? (float)Math.Clamp((_age - _actSince - CloseMs) / LastDarkMs, 0, 1) : 0f;
        if (dark > 0f)
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark * dark);
        drawMouse(b, false, _held != null || _over is >= 0 and < Slot + 4 && _act == Act.Waiting ? DevicePieces.GrabCursor : -1);
    }

    // ------------------------------------------------------------------ the person
    private Rectangle PictureOf(int facing, int step)
    {
        int tall = _who.Sprite.SpriteHeight == 24 ? 24 : 32;
        return new Rectangle(step * 16, facing * tall, 16, tall);
    }

    private int StepNow => _spin > 0 || _swell[Body] > 0.5f && _held != null ? (int)(_age / 140) % 4 : 0;

    private void DrawBody(SpriteBatch b)
    {
        Rectangle picture = PictureOf(_facing, StepNow);
        int size = Figure;
        Vector2 feet = Spot(160, 144);
        b.Draw(Game1.shadowTexture, feet - new Vector2(0f, 3f * _px), null, Color.White * (0.8f - _hop * 0.3f), 0f, new Vector2(Game1.shadowTexture.Bounds.Center.X, Game1.shadowTexture.Bounds.Center.Y), size * (1f - _hop * 0.2f), SpriteEffects.None, 1f);
        feet.Y -= MathF.Round(MathF.Sin(Math.Min(1f, _hop) * MathF.PI) * 6f) * _px;
        WardrobeModule.DrawInMenu(b, _who, picture, feet - new Vector2(8f, picture.Height) * size, size, Color.White, 1f, _sheet);
    }

    /// <summary>The mirrors at the sides show what cannot be seen from the front: one side and the back.</summary>
    private void DrawMirrors(SpriteBatch b, Texture2D room)
    {
        int size = Math.Max(_px, (int)MathF.Round(_px * 1.4f));
        Color glass = new(214, 230, 238);
        for (int side = 0; side < 2; side++)
        {
            Rectangle picture = PictureOf((_facing + 1 + side) % 4, StepNow);
            Vector2 feet = Spot(side == 0 ? 115.5f : 205.5f, 111f);
            WardrobeModule.DrawInMenu(b, _who, picture, feet - new Vector2(8f, picture.Height) * size, size, glass, 1f, _sheet);
            // the shine of the glass goes over it
            Rectangle inside = side == 0 ? new Rectangle(101, 39, 28, 73) : new Rectangle(191, 39, 28, 73);
            b.Draw(room, Box(inside.X, inside.Y, inside.Width, inside.Height), new Rectangle(inside.X + RoomLeft, inside.Y + RoomTop, inside.Width, inside.Height), Color.White * 0.3f);
        }
    }

    // ------------------------------------------------------------------ clothes
    /// <summary>
    /// A garment by its middle. <paramref name="square"/> is how large a square of a body is there, so a shirt in the hand is
    /// as large as it will be once on. With a <paramref name="pivot"/> it turns around that point: that is how it hangs.
    /// </summary>
    private static void DrawGarment(SpriteBatch b, Item item, Vector2 middle, float square, float turn, Color tint, bool shadow = false, Vector2? pivot = null)
    {
        ParsedItemData data = ItemRegistry.GetDataOrErrorItem(item.QualifiedItemId);
        Texture2D texture = data.GetTexture();
        Rectangle source = data.GetSourceRect();
        Color dye = Color.White;
        Rectangle? over = null;
        float size = MathF.Round(square * 0.75f);
        if (!data.IsErrorItem)
        {
            if (item is Clothing clothing)
            {
                Color own = clothing.isPrismatic.Value ? Utility.GetPrismaticColor() : clothing.clothesColor.Value;
                if (clothing.clothesType.Value == Clothing.ClothesType.SHIRT)
                {
                    size = square;
                    over = new Rectangle(source.X + texture.Width / 2, source.Y, source.Width, source.Height);
                    dye = own;
                }
                else
                {
                    size = square;                  // folded, they are small already
                    tint = Utility.MultiplyColor(own, tint);
                }
            }
            else if (item is Hat hat)
            {
                source = new Rectangle(data.SpriteIndex * 20 % texture.Width, data.SpriteIndex * 20 / texture.Width * 80, 20, 20);
                size = MathF.Round(square * 0.7f);
                if (hat.isPrismatic.Value)
                    tint = Utility.MultiplyColor(Utility.GetPrismaticColor(), tint);
            }
        }

        Vector2 at = pivot ?? middle, origin = new Vector2(source.Width / 2f, source.Height / 2f) + (at - middle) / size;
        if (shadow)
            b.Draw(texture, at + new Vector2(size, size * 2f), source, Color.Black * 0.28f, turn, origin, size, SpriteEffects.None, 1f);
        b.Draw(texture, at, source, tint, turn, origin, size, SpriteEffects.None, 1f);
        if (over is { } dyed)
            b.Draw(texture, at, dyed, Utility.MultiplyColor(dye, tint), turn, origin, size, SpriteEffects.None, 1f);
    }

    private bool IsFlying(Item item)
    {
        foreach (Flight flight in _flights)
        {
            if (ReferenceEquals(flight.Item, item))
                return true;
        }
        return false;
    }

    private void DrawRail(SpriteBatch b, Texture2D bits)
    {
        for (int hook = 0; hook < Hooks; hook++)
        {
            Vector2 at = HookAt(hook);
            Item? item = OnHook(hook);
            bool isHere = item != null && !IsFlying(item) && !(ReferenceEquals(item, _held) && _hasMoved);
            float turn = _tilt[hook] + MathF.Sin((float)_age * 0.0013f + hook * 1.7f) * 0.018f, grown = 1f + 0.14f * _swell[hook];
            b.Draw(bits, at + new Vector2(_px, _px * 2f), HangerPiece, Color.Black * 0.25f, turn, new Vector2(11f, 1f), _px * grown, SpriteEffects.None, 1f);
            b.Draw(bits, at, HangerPiece, Color.White, turn, new Vector2(11f, 1f), _px * grown, SpriteEffects.None, 1f);
            if (!isHere)
                continue;
            DrawGarment(b, item!, at + new Vector2(0f, HangsAt(item!) * _px * grown), Figure * grown, turn, Color.White, shadow: true, pivot: at);
            if (Closets.IsTheirs(item))
                DrawTheirs(b, at + new Vector2(7f, 5f) * _px, hook);
        }
        if (Pages < 2)
            return;
        Arrow(PageBefore, new Rectangle(352, 495, 12, 11));
        Arrow(PageAfter, new Rectangle(365, 495, 12, 11));
        if (_countOf != (_page, Pages, _px))
            (_countOf, _count) = ((_page, Pages, _px), CloudText.InRoom(_page + 1 + "/" + Pages, 1000, _px));
        var number = new Vector2(Spot(44.5f, 0f).X, Spot(0f, 143f).Y);
        _count!.Draw(b, number + new Vector2(-2f, 2f) * Grown, new Color(74, 40, 30) * 0.8f);
        _count.Draw(b, number, new Color(255, 236, 190));

        void Arrow(int id, Rectangle picture)
        {
            Rectangle box = BoxOf(id);
            b.Draw(Game1.mouseCursors, new Vector2(box.Center.X, box.Center.Y), picture, Color.White, 0f, new Vector2(6f, 5.5f), MathF.Round(_px * 0.8f) * (1f + 0.15f * _swell[id]), SpriteEffects.None, 1f);
        }
    }

    /// <summary>How far under its hook hangs the middle of each kind of garment, in squares of the room.</summary>
    private static float HangsAt(Item item) => Garments.SlotOf(item) switch { WearSlot.Shirt => 15f, WearSlot.Pants => 18f, WearSlot.Hat => 13f, _ => 19f };

    /// <summary>What they wear now, each thing in its place; the outline of a garment where they wear their own.</summary>
    private void DrawBoard(SpriteBatch b, Texture2D bits)
    {
        for (int slot = 0; slot < 4; slot++)
        {
            Rectangle box = SlotBox(slot);
            var middle = new Vector2(box.Center.X, box.Center.Y);
            float swell = _swell[Slot + slot], grown = 1f + 0.12f * swell;
            if (swell > 0.02f)
                b.Draw(Game1.staminaRect, new Rectangle(box.X + _px, box.Y + _px, box.Width - _px * 2, box.Height - _px * 2), new Color(255, 236, 170) * (0.42f * swell));
            Item? item = WardrobeModule.Wearing(_who.Name, (WearSlot)slot);
            if (item != null && !(ReferenceEquals(item, _held) && _hasMoved))
            {
                DrawGarment(b, item, middle, Figure * grown, 0f, Color.White, shadow: true);
                if (Closets.IsTheirs(item))
                    DrawTheirs(b, middle + new Vector2(8f, 9f) * _px, slot);
            }
            else
            {
                b.Draw(bits, middle, new Rectangle(EmptyPiece.X + slot * 20, EmptyPiece.Y, 20, 20), Color.White * (_onlyHats && slot > 0 ? 0.25f : 0.8f), 0f, new Vector2(10f, 10f), _px * grown, SpriteEffects.None, 1f);
            }
        }
    }

    /// <summary>A small heart that beats: this one belongs to them, somebody made it for them.</summary>
    private void DrawTheirs(SpriteBatch b, Vector2 at, int number)
        => CloudBits.Draw(b, CloudBit.HeartSmall, at, Color.White, _px * (1f + 0.10f * MathF.Sin((float)_age * 0.004f + number)));

    private void DrawFlights(SpriteBatch b)
    {
        foreach (Flight flight in _flights)
        {
            float t = (float)((_age - flight.Since) / flight.Lasts);
            if (t is < 0f or > 1f)
                continue;
            Vector2 at = Vector2.Lerp(flight.From, flight.To, Ease(t)) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 26f * _px * (flight.Spin != 0f ? 1f : 0.2f));
            DrawGarment(b, flight.Item, at, Figure, flight.Spin * (1f - t) * 5f, Color.White, shadow: true);
        }
    }

    private void DrawSparks(SpriteBatch b)
    {
        foreach (Spark spark in _sparks)
        {
            float t = (float)((_age - spark.Born) / 900);
            CloudBits.Draw(b, spark.Bit, spark.At + spark.Way * (1f - (1f - t) * (1f - t)) - new Vector2(0f, spark.Bit == CloudBit.Sparkle ? 0f : t * 9f * _px), Color.White * (1f - t * t), Math.Max(2f, _px * 0.9f), spark.Way.X * t * 0.006f);
        }
    }

    // ------------------------------------------------------------------ the curtain
    /// <summary>
    /// Two halves of nine folds: open, they are gathered at the sides; closed, they leave a pair of feet in sight. While
    /// somebody changes behind it, elbows and knees push the cloth.
    /// </summary>
    private void DrawCurtain(SpriteBatch b, Texture2D bits, double now)
    {
        const int folds = 9;
        float closed = Ease(_curtain), fold = MathHelper.Lerp(1.6f, 8f, closed) * _px, busy = _act == Act.Behind && _change?.Next == null ? 1f : 0f;
        float sway = MathF.Sin((float)now * 0.0012f) * 0.6f * _px * (1f - closed);
        int y = (int)Spot(0f, 10f).Y, left = (int)Spot(90f, 0f).X, right = (int)Spot(230f, 0f).X, tall = CurtainPiece.Height * _px, gone = 0, back = 0;
        for (int i = 1; i <= folds; i++)
        {
            // every fold starts where the one before ends, so nobody can peep between them
            var source = new Rectangle(CurtainPiece.X + (i % 2) * 8, CurtainPiece.Y, 8, CurtainPiece.Height);
            int until = Edge(i, 0.019f, 0.9f, 0f), backUntil = Edge(i, 0.017f, 1.1f, 2f);
            b.Draw(bits, new Rectangle(left + gone, y, until - gone, tall), source, Color.White);
            b.Draw(bits, new Rectangle(right - backUntil, y, backUntil - back, tall), source, Color.White, 0f, Vector2.Zero, SpriteEffects.FlipHorizontally, 1f);
            (gone, back) = (until, backUntil);
        }
        b.Draw(bits, Spot(80f, 8f), PelmetPiece, Color.White, 0f, Vector2.Zero, _px, SpriteEffects.None, 1f);

        int Edge(int i, float pace, float each, float start)
        {
            float along = i / (float)folds;
            return (int)MathF.Round(i * fold + along * (sway + busy * MathF.Max(0f, MathF.Sin((float)_age * pace + i * each + start)) * (i == folds ? 0f : 2.4f * _px)));
        }
    }

    // ------------------------------------------------------------------ buttons and words
    private void DrawButtons(SpriteBatch b, Texture2D bits, double now)
    {
        for (int side = 0; side < 2; side++)
        {
            int id = side == 0 ? TurnLeft : TurnRight;
            Rectangle box = BoxOf(id);
            var middle = new Vector2(box.Center.X, box.Center.Y);
            float size = _px * (0.86f + 0.16f * _swell[id]);
            SpriteEffects flip = side == 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
            b.Draw(bits, middle + new Vector2(0f, _px * 1.5f), TurnPiece, Color.Black * 0.3f, 0f, new Vector2(12f, 9f), size, flip, 1f);
            b.Draw(bits, middle, TurnPiece, Color.White, 0f, new Vector2(12f, 9f), size, flip, 1f);
        }

        Rectangle close = CloseBox;
        b.Draw(Game1.mouseCursors, new Vector2(close.Center.X, close.Center.Y + _px), new Rectangle(337, 494, 12, 12), Color.Black * 0.3f, 0f, new Vector2(6f, 6f), _px * (1f + 0.15f * _swell[Close]), SpriteEffects.None, 1f);
        b.Draw(Game1.mouseCursors, new Vector2(close.Center.X, close.Center.Y), new Rectangle(337, 494, 12, 12), Color.White, 0f, new Vector2(6f, 6f), _px * (1f + 0.15f * _swell[Close]), SpriteEffects.None, 1f);

        for (int i = 0; i < _friends.Count && i < 4; i++)
        {
            Rectangle box = FriendBox(i);
            CloudMedallion.DrawSmall(b, _friends[i], _over == Friend + i ? CloudIcons.Happy : CloudIcons.Neutral, SkyKind.Home, CloudMood.Day, new Vector2(box.Center.X, box.Center.Y), 1f, 1f, now, _swell[Friend + i] * 3f, -1f, Grown * (1f + 0.1f * _swell[Friend + i]));
        }
    }

    /// <summary>The sheet of paper at the foot of the room: whose room it is, or what is under the cursor.</summary>
    private void DrawPaper(SpriteBatch b)
    {
        // the words are only looked for again when there is something else to say
        Item? under = _over is >= 0 and < Hooks ? OnHook(_over) : _over is >= Slot and < Slot + 4 ? WardrobeModule.Wearing(_who.Name, (WearSlot)(_over - Slot)) : null;
        var about = (_who.Name, _over, _held, under, _rail.Count);
        if (about != _about)
        {
            _about = about;
            _words = Words();
        }
        _paper.Draw(b, _px, width, height, (int)((_friends.Count == 0 ? 24 : 24 + Math.Min(4, _friends.Count) * 78 + 8) * Grown), _words.First, _words.Second);
    }

    private (int, int, int) _countOf;
    private CloudText? _count;                                      // which page of the rail it is
    private readonly PaperSign _paper = new();
    private (string, int, Item?, Item?, int) _about = (string.Empty, -9, null, null, 0);
    private (string First, string Second) _words = (string.Empty, string.Empty);

    private (string First, string Second) Words()
    {
        if (_held == null && _over is >= 0 and < Hooks && OnHook(_over) is { } hanging)
            return (hanging.DisplayName, Closets.IsTheirs(hanging) ? I18n.Get("wear.theirs", Names()) : CraftOf(hanging) != null && MakerOf(hanging) is { Length: > 0 } maker ? I18n.Get("wear.by", new { maker }) : I18n.Get("wear.put", Names()));
        if (_held == null && _over is >= Slot and < Slot + 4)
        {
            var slot = (WearSlot)(_over - Slot);
            return WardrobeModule.Wearing(_who.Name, slot) is { } worn
                ? (worn.DisplayName, I18n.Get(Closets.IsTheirs(worn) ? "wear.theirs.take" : "wear.take"))
                : (I18n.Get("wear.slot." + slot.ToString().ToLowerInvariant()), I18n.Get("wear.their_own"));
        }
        if (_over is >= Friend and < Friend + 8 && _over - Friend < _friends.Count)
            return (_friends[_over - Friend].displayName, I18n.Get("wear.next"));
        if (_held != null)
            return (_held.DisplayName, I18n.Get(_heldFromBoard ? "wear.drop_rail" : "wear.drop", Names()));
        return (I18n.Get("wear.title", Names()), I18n.Get(_onlyHats && _rail.Count == 0 ? "wear.only_hats" : _rail.Count == 0 ? "wear.help.empty" : "wear.help", Names()));
    }
}
