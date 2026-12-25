using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// The words of the workshop: the board with your name that comes down from the ceiling, the paper that unrolls beside what
/// is pointed at, with the stars of its trade and what it needs, and the clouds of whoever came with you.
/// </summary>
internal sealed partial class ShopRoom
{
    private const double UnrollMs = 170;

    /// <summary>What each thing is called in the texts of the mod.</summary>
    private static readonly string[] Names = { "fitting", "shirt", "pants", "kite", "hat", "glass", "boots", "rug", "toy", "ring", "orders", "treat", "cook", "book", "price", "clock" };

    /// <summary>What the paper beside a thing says.</summary>
    private sealed class Label
    {
        internal int Of = Nothing, Size, Level, Have;
        internal CloudText Title = null!;
        internal CloudText? Line, Count;
        internal ParsedItemData? Material;
        internal int Wide, Tall;
    }

    private Label _label = new();

    /// <summary>The words are only looked for when something else is pointed at.</summary>
    private Label Read(int id)
    {
        if (_label.Of == id && _label.Size == Px)
            return _label;
        Farmer me = Game1.player;
        var label = new Label { Of = id, Size = Px };
        string title, line;
        switch (id)
        {
            case Arch:
                Walker? friend = _friends.Find(static friend => WardrobeModule.CanWear(friend.Who, out _));
                (title, line) = (I18n.Get("shop.fitting"), friend == null ? I18n.Get("shop.fitting.alone") : I18n.Get("shop.fitting.tip", new { name = friend.Who!.displayName }));
                break;
            case Orders:
                (title, line) = (I18n.Get("shop.orders"), I18n.Get(_notes == 0 ? "shop.orders.none" : _hasReady ? "order.ready" : "order.about"));
                break;
            case Lectern:
                (title, line) = (I18n.Get("crafts.book.title"), I18n.Get("shop.book.tip"));
                break;
            case Counter:
                (title, line) = (I18n.Get("counter.shop"), _toSell == 0 ? I18n.Get("counter.none.tip") : I18n.Get("counter.shop.tip", new { count = _toSell }));
                break;
            case Clock:
                (title, line) = (Game1.getTimeOfDayString(Game1.timeOfDay), string.Empty);
                break;
            case Pet:
                (title, line) = (_pet?.displayName ?? string.Empty, I18n.Get("shop.pet.tip"));
                break;
            case >= Friend and < Friend + MostFriends:
                NPC? who = id - Friend < _friends.Count ? _friends[id - Friend].Who : null;
                (title, line) = (who?.displayName ?? string.Empty, I18n.Get(WardrobeModule.CanWear(who, out _) ? "shop.friend.tip" : "shop.friend.shy"));
                break;
            default:
                bool isKitchen = id == Stove;
                string trade = Stations[id].Trade;
                int made = isKitchen ? CraftCooking.Made(me) : CraftsModule.MadeByKey(me, trade), left = CraftsModule.LeftToNext(made);
                label.Level = _levels[id];
                title = I18n.Get(isKitchen ? "crafts.cook.title" : "table.name." + trade);
                line = made == 0 ? I18n.Get("shop.new") : left > 0 ? I18n.Get("crafts.book.next", new { left }) : I18n.Get("crafts.book.master");
                if (CraftsModule.Registry?.FindTrade(trade) is { } known)
                {
                    label.Material = ItemRegistry.GetDataOrErrorItem(known.MaterialId);
                    label.Have = me.Items.CountId(known.MaterialId);
                    label.Count = CloudText.InRoom("x" + label.Have, 1000, Px);
                }
                break;
        }

        int widest = Math.Min(width - 34 * Px, 150 * Px);
        label.Title = CloudText.InRoom(title, widest, Px);
        if (line.Length > 0)
            label.Line = CloudText.InRoom(line, widest, Px);
        float wide = Math.Max(label.Title.Width, label.Line?.Width ?? 0f), tall = label.Title.Height + (label.Line != null ? label.Line.Height + 3f * Px : 0f);
        if (label.Level > 0)
            (wide, tall) = (Math.Max(wide, RowWidth(label)), tall + 9 * StarSize + 3f * Px);
        label.Wide = (int)MathF.Ceiling(wide / Px) + 20;
        label.Tall = Math.Max(17, (int)MathF.Ceiling(tall / Px) + 9);
        return _label = label;
    }

    private int StarSize => Math.Max(2, Px * 3 / 4);

    private int IconSize => Math.Max(1, (Px + 1) / 2);

    private float RowWidth(Label label) => 5 * 9 * StarSize + 4 * StarSize + (label.Material != null ? 6 * Px + 16 * IconSize + Px + label.Count!.Width : 0f);

    /// <summary>The paper beside what is pointed at: over it if there is room, and always inside the window.</summary>
    /// <returns>What it covers.</returns>
    private Rectangle DrawLabel(SpriteBatch b)
    {
        if (Over is Nothing or Close || IsLeaving)
            return Rectangle.Empty;
        Label label = Read(Over);
        Rectangle thing = BoxOf(Over);
        int wide = label.Wide * Px, tall = label.Tall * Px, edge = 2 * Px;
        int x = Math.Clamp(thing.Center.X - wide / 2, edge, Math.Max(edge, width - wide - edge)), y = thing.Y - tall - 2 * Px;
        // under what hangs high, but never over the faces
        if (y < edge)
            y = Math.Min(thing.Bottom + 2 * Px, (int)Spot(0f, FeetRow - 66f).Y - tall);
        float open = Ease((float)Math.Clamp((Age - _overSince) / UnrollMs, 0, 1)), seen = Math.Clamp(open * 3f - 2f, 0f, 1f);
        int now = Math.Max(16 * Px, (int)(wide * open) / (2 * Px) * 2 * Px);
        PaperSign.DrawCard(b, Px, new Rectangle(x + (wide - now) / 2, y, now, tall));
        if (seen <= 0f)
            return new Rectangle(x, y, wide, tall);

        float middle = x + wide / 2f, row = y + 4f * Px + label.Title.Height / 2f;
        label.Title.Draw(b, new Vector2(middle, row), PaperSign.Ink * seen);
        row += label.Title.Height / 2f + 3f * Px;
        if (label.Level > 0)
        {
            int star = StarSize, icon = IconSize;
            float at = middle - RowWidth(label) / 2f, high = 9f * star;
            for (int i = 0; i < CraftsModule.MaxLevel; i++)
            {
                // one after another, and the last one won still beats
                float pop = (float)Math.Clamp((Age - _overSince - UnrollMs - i * 45) / 150, 0, 1), beat = i == label.Level - 1 ? 1f + 0.07f * MathF.Sin((float)Age * 0.006f) : 1f;
                Rectangle piece = i < label.Level ? ShopArt.StarOn : ShopArt.StarOff;
                b.Draw(ShopArt.Bits, Whole(new Vector2(at + 4.5f * star, row + high / 2f)), piece, Color.White * Math.Min(seen, pop * 2f), 0f, new Vector2(4.5f), star * beat * (1f + 0.4f * MathF.Sin(pop * MathF.PI)), SpriteEffects.None, 1f);
                at += 10f * star;
            }
            if (label.Material is { } material)
            {
                at += 6f * Px - star;
                Rectangle source = material.GetSourceRect();
                b.Draw(material.GetTexture(), Whole(new Vector2(at, row + high / 2f - 8f * icon)), source, Color.White * (seen * (label.Have > 0 ? 1f : 0.5f)), 0f, Vector2.Zero, icon * 16f / Math.Max(source.Width, source.Height), SpriteEffects.None, 1f);
                label.Count!.Draw(b, new Vector2(at + 16f * icon + Px + label.Count.Width / 2f, row + high / 2f), (label.Have > 0 ? PaperSign.Ink : Missing) * seen);
            }
            row += high + 3f * Px;
        }
        label.Line?.Draw(b, new Vector2(middle, row + label.Line.Height / 2f), PaperSign.Pale * seen);
        return new Rectangle(x, y, wide, tall);
    }

    private static readonly Color Missing = new(176, 48, 40);

    // ------------------------------------------------------------------ what they say
    /// <summary>The clouds, over the head of who speaks and never under the paper.</summary>
    private void DrawNotes(SpriteBatch b, Rectangle label)
    {
        if (_speaker == null)
            return;
        Vector2 head = Spot(_speaker.X, FeetRow - 62f);
        _oldNote?.Draw(b, Place(_oldNote), null, Now);
        _note?.Draw(b, Place(_note), head + new Vector2(0f, -2f * Px), Now, IsLeaving ? 0.5f : 1f);

        Vector2 Place(CloudNote note)
        {
            float halfWide = note.Width / 2f, halfTall = note.Height / 2f, air = 5f * Px;
            float x = Math.Clamp(head.X + _aside * Math.Max(0f, halfWide - 14f * Px), halfWide + air, Math.Max(halfWide + air, width - halfWide - air)), y = Math.Max(halfTall + air, head.Y - halfTall - 8f * Px);
            if (label.IsEmpty || !new Rectangle((int)(x - halfWide - 2 * Px), (int)(y - halfTall - 2 * Px), note.Width + 4 * Px, note.Height + 4 * Px).Intersects(label))
                return new Vector2(x, y);
            // under the paper, if there is room over the head
            float under = label.Bottom + 2f * Px + halfTall;
            if (under <= head.Y - halfTall - 2f * Px)
                return new Vector2(x, under);
            // beside it, or over it: wherever it is nearer to who speaks
            Vector2 best = new(x, label.Y - halfTall - air);
            float least = best.Y >= halfTall + air ? 120f * Px : float.MaxValue;
            foreach (float side in new[] { label.X - halfWide - 2f * Px, label.Right + halfWide + 2f * Px })
            {
                float inside = Math.Clamp(side, halfWide + 2f * Px, Math.Max(halfWide + 2f * Px, width - halfWide - 2f * Px)), cost = MathF.Abs(inside - head.X) + 6f * MathF.Abs(inside - side);
                if (cost < least)
                    (least, best) = (cost, new Vector2(inside, y));
            }
            return best;
        }
    }
}
