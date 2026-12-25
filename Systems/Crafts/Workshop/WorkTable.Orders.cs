using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.GameData.Characters;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The card of whoever waits for a piece of this table, over the pots of dye: it tells at every moment how the drawing does
/// with what they want, and unrolls their own drawing when it is looked at. When the piece is what they wanted, it can go
/// from the table straight to the board.
/// </summary>
internal sealed partial class WorkTable
{
    private const int OrderCard = 95, SendIt = 117, MostGoals = 3;

    private static readonly Rectangle CardPiece = new(34, 343, 79, 13), DonePiece = new(180, 343, 11, 9), BlotPiece = new(17, 343, 15, 14), BlotEdgePiece = new(382, 309, 17, 16),
        SheetPiece = new(1, 225, 82, 82), PinPiece = new(115, 343, 9, 11), ParcelIcon = new(457, 309, 16, 16);

    private readonly List<Order> _orders = new();
    private readonly double[] _metAt = new double[MostGoals];
    private int _order;
    private Fitness _fit;
    private Order? _ready;
    private OrderSketch? _wish;
    private Texture2D? _head;
    private Rectangle _headPart;
    private double _cardPush = -9999;

    private Order? Wanted => _orders.Count > 0 ? _orders[_order] : null;

    // ------------------------------------------------------------------ who waits for something of this table
    /// <param name="first">The note one comes from, if any: its color is already in the hand.</param>
    private void ReadOrders(Order? first)
    {
        _orders.AddRange(OrderBook.Notes.Where(order => order.Trade == _trade.Key));
        _order = Math.Max(0, _orders.FindIndex(order => order.Is(first)));
        TurnToOrder();
        if (first is not { Tones.Length: > 0 })
            return;
        for (byte dye = 1; dye <= Pots; dye++)
        {
            if (OrderTones.Of(_board.Design.Dyes[dye]) != first.Tones[0])
                continue;
            _dye = dye;
            (_second, _third) = (FirstFree(_dye, 0), 0);
            _third = FirstFree(_dye, _second);
            return;
        }
    }

    private void TurnToOrder()
    {
        _wish?.Dispose();
        (_wish, _head, _fit) = (null, null, default);
        Array.Fill(_metAt, -1);
        if (Wanted is not { } order)
            return;
        // their head, as it walks about the town
        string sheet = "Characters\\" + NPC.getTextureNameForCharacter(order.Who);
        if (!Game1.content.DoesAssetExist<Texture2D>(sheet))
            return;
        _head = Game1.content.Load<Texture2D>(sheet);
        Rectangle body = NPC.TryGetData(order.Who, out CharacterData data) && data.MugShotSourceRect is { } mug ? mug : new Rectangle(0, data?.Age == NpcAge.Child ? 4 : 0, 16, 24);
        _headPart = Rectangle.Intersect(new Rectangle(body.X, body.Y + 3, body.Width, 14), _head.Bounds);
    }

    /// <summary>How the drawing does with what is wanted, looked at again every time it changes.</summary>
    private void Compare(CraftDesign shown)
    {
        if (Wanted is not { } order)
            return;
        bool wasGood = _fit.IsGood;
        _fit = order.Judge(_trade, shown);
        int place = 0;
        foreach (OrderGoal goal in order.Goals)
        {
            _metAt[place] = !_fit.Has(goal) ? -1 : _metAt[place] < 0 ? Age : _metAt[place];
            place++;
        }
        if (!_fit.IsGood || wasGood || _peek != null || Age < 500)
            return;
        Game1.playSound("objectiveComplete");
        Burst(BoxOf(OrderCard).Center.ToVector2(), CloudBit.Heart, 5, 22f, null, 900);
    }

    /// <summary>Another note that asks for something of the same trade, if there is more than one.</summary>
    private void NextOrder()
    {
        _cardPush = Age;
        if (_orders.Count < 2)
        {
            HandWork.Say("dwop", 1300, 0.8f);
            return;
        }
        _order = (_order + 1) % _orders.Count;
        TurnToOrder();
        Compare(Shown);
        _about = (-99, 0, 0, 0, 0, 0);
        Game1.playSound("shwip");
    }

    private (string First, string Second) OrderWords(Order order)
    {
        if (_fit.IsGood)
            return (I18n.Get("order.card", new { name = order.Name }), I18n.Get("order.card.done"));
        // what is still missing, in the words of the note
        return (I18n.Get("order.card", new { name = order.Name }), string.Join(" / ", order.Goals.Where(goal => !_fit.Has(goal)).Select(order.Say)));
    }

    // ------------------------------------------------------------------ from the table to the board
    /// <summary>Whether the finished piece is what somebody was waiting for.</summary>
    private void FindReady(Item piece)
    {
        bool Fits(Order order) => OrderBook.TryJudge(order, piece, out _, out Fitness fit) && fit.IsGood;
        _ready = Wanted is { } wanted && Fits(wanted) ? wanted : _orders.Find(Fits);
    }

    /// <summary>To the board with it: there it is decided whether it goes by post or in person.</summary>
    private void Deliver()
    {
        ToTheBag(TakePiece());
        Game1.playSound("bigSelect");
        if (_ready is not { } order || OrderBook.Fitting(order).Count == 0)
        {
            Return();
            return;
        }
        Leave(() =>
        {
            OrderBoard.OpenAt(order);
            if (ReferenceEquals(Game1.activeClickableMenu, this))
                exitThisMenuNoSound();
        });
    }

    // ------------------------------------------------------------------ drawing
    private void DrawOrder(SpriteBatch b, Texture2D tools)
    {
        if (Wanted is not { } order)
            return;
        Texture2D bits = WardrobeModule.Art(OrderBoard.BitsAsset);
        double push = Age - _cardPush;
        float swell = SwellOf(OrderCard), shake = push < 420 ? MathF.Sin((float)push * 0.05f) * (1f - (float)push / 420f) * Px : 0f;
        Rectangle box = BoxOf(OrderCard);
        if (swell > 0.02f && !IsBusy)
            DrawWish(b, bits, order, swell, box);

        Vector2 corner = new(MathF.Round(box.X + shake), MathF.Round(box.Y + swell * Px));
        b.Draw(bits, corner + new Vector2(Px, (1f + swell) * Px), CardPiece, Color.Black * 0.3f, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(bits, corner, CardPiece, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        int fine = Math.Max(1, Px * 3 / 4);
        if (_head is { IsDisposed: false } head)
        {
            float hop = _fit.IsGood ? MathF.Abs(MathF.Sin((float)Age * 0.006f)) * Px : 0f;
            b.Draw(head, new Vector2(corner.X + 10f * Px - _headPart.Width * fine / 2f, corner.Y + 12f * Px - _headPart.Height * fine - hop), _headPart, Color.White, 0f, Vector2.Zero, fine, SpriteEffects.None, 1f);
        }

        int place = 0;
        foreach (OrderGoal goal in order.Goals)
        {
            Vector2 middle = corner + new Vector2(27.5f + place * 18f, 6.5f) * Px;
            float much = _fit.Of(goal);
            switch (goal)
            {
                case OrderGoal.Cut:
                    b.Draw(WardrobeModule.Art(TradesBook.BitsAsset), middle, TradesBook.IconOf(_trade.Key), Color.White * (much >= 1f ? 1f : 0.42f), 0f, new Vector2(4.5f, 4.5f), Px, SpriteEffects.None, 1f);
                    break;
                case OrderGoal.Tone:
                    DrawBlot(b, bits, order, middle, fine, much);
                    break;
                default:
                    b.Draw(tools, middle, ToolPiece(0), Color.White * (0.35f + 0.65f * much), 0f, new Vector2(8f, 8f), fine, SpriteEffects.None, 1f);
                    break;
            }
            if (_metAt[place] >= 0)
            {
                float since = (float)(Age - _metAt[place]), pop = since < 260f ? 1f + 0.9f * (1f - since / 260f) : 1f;
                DrawPiece(b, bits, DonePiece, middle + new Vector2(5f, 2.5f) * Px, fine * pop);
            }
            place++;
        }
        // a dot for each note of this trade
        for (int i = 0; i < _orders.Count && _orders.Count > 1; i++)
            b.Draw(Game1.staminaRect, new Rectangle((int)corner.X + 75 * Px, (int)corner.Y + (3 + i * 3) * Px, Px, Px), i == _order ? new Color(176, 52, 60) : new Color(196, 164, 124));
    }

    /// <summary>The color they want fills its blot as there is more of it on the piece.</summary>
    private static void DrawBlot(SpriteBatch b, Texture2D bits, Order order, Vector2 middle, int size, float much)
    {
        int stripes = order.Tones[0] == OrderTone.Many ? 5 : order.Tones[0] == OrderTone.Few ? 2 : order.Tones.Length, wide = BlotPiece.Width / stripes, full = (int)MathF.Round(BlotPiece.Height * Math.Clamp(much, 0f, 1f));
        Vector2 corner = middle - new Vector2(BlotPiece.Width / 2f, BlotPiece.Height / 2f) * size;
        for (int i = 0; i < stripes; i++)
        {
            Color tone = order.Tones[0] switch
            {
                OrderTone.Many => OrderTones.Crayon(OrderTone.Many, i),
                OrderTone.Few => OrderTones.Crayon(i == 0 ? OrderTone.Blue : OrderTone.Yellow),
                _ => OrderTones.Crayon(order.Tones[i]),
            };
            int x = i * wide, w = i == stripes - 1 ? BlotPiece.Width - x : wide;
            // five colors are counted from side to side, one is filled from the bottom
            int rows = order.Tones[0] == OrderTone.Many ? i < MathF.Round(much * stripes) ? BlotPiece.Height : 0 : full;
            Strip(0, BlotPiece.Height - rows, tone * 0.24f);
            Strip(BlotPiece.Height - rows, rows, tone);

            void Strip(int y, int h, Color tint)
            {
                if (h > 0)
                    b.Draw(bits, corner + new Vector2(x, y) * size, new Rectangle(BlotPiece.X + x, BlotPiece.Y + y, w, h), tint, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
            }
        }
        b.Draw(bits, middle, BlotEdgePiece, Color.White, 0f, new Vector2(BlotEdgePiece.Width / 2f, BlotEdgePiece.Height / 2f), size, SpriteEffects.None, 1f);
    }

    /// <summary>Their drawing hangs from the card and unrolls over the drawer.</summary>
    private void DrawWish(SpriteBatch b, Texture2D bits, Order order, float open, Rectangle card)
    {
        if (_wish == null)
        {
            _wish = OrderSketch.Of(order, _trade, order.Drawn(_open), 64);
            _wish.Go(1f);
        }
        var top = new Vector2(card.Center.X, card.Y + 11f * Px);
        Bend(b, top, 0f, new Vector2(0.92f + 0.08f * open, open), top);
        Vector2 corner = new(card.Center.X - 41 * Px, top.Y);
        b.Draw(bits, corner + new Vector2(2f, 2.5f) * Px, SheetPiece, Color.Black * (0.36f * open), 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(bits, corner, SheetPiece, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        _wish.Draw(b, corner + new Vector2(9f, 10f) * Px, Px);
        Unbend(b);
    }
}
