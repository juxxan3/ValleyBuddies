using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Objects;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Tidy;

/// <summary>
/// What is seen of somebody who tidies up: the crate in their arms with the real things peeking out, the open lid, what flies
/// from one side to the other, and the small tag of each chest. The host writes on the neighbor what they are carrying, so
/// everybody on the farm sees the same without a single message.
/// </summary>
internal static class TidyShow
{
    private const string Prefix = "juxxan.valleybuddies/Tidy";
    private const string HandsKey = Prefix + "Hands", LidKey = Prefix + "Lid", CountKey = Prefix + "Count";

    private const int CrateWide = 14, CrateTall = 9, TagSide = 11, Px = 4;
    private const float Flight = 20f, Fall = 0.62f;                 // ticks, and pixels per tick
    private const int LookEvery = 45;                               // ticks between looks at the chests of a place

    private static Texture2D? _sheet;

    // ------------------------------------------------------------------ what the host writes
    internal static bool IsWorking(NPC who) => who.modData.ContainsKey(HandsKey);

    /// <summary>How many things they have moved and how many are left, more or less.</summary>
    internal static (int Moved, int Left) CountOf(NPC who)
    {
        if (!who.modData.TryGetValue(CountKey, out string? written))
            return (0, 0);
        int cut = written.IndexOf('/');
        return cut > 0 && int.TryParse(written.AsSpan(0, cut), out int moved) && int.TryParse(written.AsSpan(cut + 1), out int left) ? (moved, left) : (0, 0);
    }

    internal static void SetHands(NPC who, IReadOnlyList<(Item Thing, int From)> hands, int moved = 0, int left = 0)
    {
        var ids = new string[hands.Count];
        for (int i = 0; i < ids.Length; i++)
            ids[i] = hands[i].Thing.QualifiedItemId;
        Write(who, HandsKey, string.Join('|', ids));
        Write(who, CountKey, moved.ToString(CultureInfo.InvariantCulture) + "/" + left.ToString(CultureInfo.InvariantCulture));
    }

    internal static void SetLid(NPC who, Vector2? tile)
    {
        if (tile is not { } at)
            who.modData.Remove(LidKey);
        else
            Write(who, LidKey, ((int)at.X).ToString(CultureInfo.InvariantCulture) + "/" + ((int)at.Y).ToString(CultureInfo.InvariantCulture));
    }

    internal static void Clear(NPC who)
    {
        who.modData.Remove(HandsKey);
        who.modData.Remove(LidKey);
        who.modData.Remove(CountKey);
    }

    private static void Write(NPC who, string key, string text)
    {
        if (!who.modData.TryGetValue(key, out string? before) || before != text)
            who.modData[key] = text;
    }

    /// <summary>Something goes through the air from a chest to the crate, or the other way around.</summary>
    internal static void Fly(GameLocation place, NPC who, Vector2 chest, Item thing, bool isTaken)
    {
        Vector2 box = new(chest.X * 64f + 8f, chest.Y * 64f - 30f), arms = new(who.Position.X + 8f, who.Position.Y - 34f);
        (Vector2 from, Vector2 to) = isTaken ? (box, arms) : (arms, box);
        var sprite = new TemporaryAnimatedSprite(0, Flight * 1000f / 60f, 1, 0, from, flicker: false, flipped: false)
        {
            motion = new Vector2((to.X - from.X) / Flight, (to.Y - from.Y) / Flight - Fall * Flight / 2f),
            acceleration = new Vector2(0f, Fall),
            scale = 0.75f,
            layerDepth = Math.Max(who.StandingPixel.Y, (chest.Y + 1f) * 64f) / 10000f + 0.002f
        };
        sprite.CopyAppearanceFromItemId(thing.QualifiedItemId);
        LittleThings.Let(place, sprite);
    }

    // ------------------------------------------------------------------ the crate and the lid
    private static readonly Dictionary<string, (string Written, ParsedItemData[] Things)> Seen = new(StringComparer.Ordinal);

    internal static void DrawWorld(SpriteBatch b, GameLocation place)
    {
        foreach (NPC who in place.characters)
        {
            if (!who.modData.TryGetValue(HandsKey, out string? hands) || who.IsInvisible)
                continue;
            if (who.modData.TryGetValue(LidKey, out string? lid))
                DrawLid(b, place, lid);
            DrawCrate(b, who, Things(who.Name, hands));
        }
        if (TogetherOptions.Current.ChestLabels && !Game1.eventUp)
            DrawTags(b, place);
    }

    private static ParsedItemData[] Things(string who, string written)
    {
        if (Seen.TryGetValue(who, out var seen) && seen.Written == written)
            return seen.Things;
        string[] ids = written.Length == 0 ? Array.Empty<string>() : written.Split('|');
        ParsedItemData[] things = Array.ConvertAll(ids, static id => ItemRegistry.GetDataOrErrorItem(id));
        Seen[who] = (written, things);
        return things;
    }

    private static void DrawCrate(SpriteBatch b, NPC who, ParsedItemData[] things)
    {
        int facing = who.FacingDirection;
        float depth = Math.Max(0f, who.StandingPixel.Y / 10000f) + (facing == 0 ? -0.0004f : 0.0002f);
        float aside = facing switch { 1 => 14f, 3 => -14f, _ => 0f }, step = who.isMoving() && who.Sprite.currentFrame % 2 == 1 ? -4f : 0f;
        Vector2 middle = Game1.GlobalToLocal(new Vector2(who.StandingPixel.X + aside, who.StandingPixel.Y - 34f + who.yJumpOffset + step));
        if (who.shouldShadowBeOffset)
            middle += who.drawOffset;

        // what is inside, the first ones at the back
        for (int i = 0; i < things.Length && i < 6; i++)
        {
            bool isBack = i % 2 == 1;
            Rectangle source = things[i].GetSourceRect();
            float scale = source.Height > 16 ? 1.4f : 2f;
            var at = new Vector2(middle.X + (i / 2 - 1) * 16f + (isBack ? 7f : -1f), middle.Y - (isBack ? 26f : 17f));
            b.Draw(things[i].GetTexture(), at, source, Color.White, (i * 0.37f % 0.5f) - 0.2f, new Vector2(source.Width / 2f, source.Height / 2f), scale, SpriteEffects.None, depth + (isBack ? 0f : 0.00001f));
        }
        b.Draw(Sheet, middle, new Rectangle(0, 0, CrateWide, CrateTall), Color.White, 0f, new Vector2(CrateWide / 2f, CrateTall / 2f), Px, SpriteEffects.None, depth + 0.00002f);
    }

    /// <summary>The lid stays up while somebody has their hands in the chest, as when a farmer opens it.</summary>
    private static void DrawLid(SpriteBatch b, GameLocation place, string written)
    {
        int cut = written.IndexOf('/');
        if (cut <= 0 || !int.TryParse(written.AsSpan(0, cut), out int x) || !int.TryParse(written.AsSpan(cut + 1), out int y))
            return;
        Vector2 at = Game1.GlobalToLocal(new Vector2(x * 64f, (y - 1f) * 64f));
        if (place.GetFridgePosition() is { } kitchen && kitchen.X == x && kitchen.Y == y)
        {
            if (place is FarmHouse)
                b.Draw(Game1.mouseCursors2, at, new Rectangle(0, 192, 16, 32), Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, ((y + 1) * 64 + 1) / 10000f);
            return;
        }
        if (!place.objects.TryGetValue(new Vector2(x, y), out StardewValley.Object? thing) || thing is not Chest chest)
            return;

        ParsedItemData data = ItemRegistry.GetDataOrErrorItem(chest.QualifiedItemId);
        Texture2D sheet = data.GetTexture();
        float depth = Math.Max(0f, ((y + 1f) * 64f - 24f) / 10000f) + x * 1E-05f + 4E-05f;
        int open = chest.getLastLidFrame();
        if (chest.playerChoiceColor.Value == Color.Black || chest.QualifiedItemId is not ("(BC)130" or "(BC)232" or "(BC)BigChest" or "(BC)BigStoneChest"))
        {
            b.Draw(sheet, at, data.GetSourceRect(0, open), Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, depth);
            return;
        }
        (int metal, int painted) = chest.QualifiedItemId switch
        {
            "(BC)130" => (open + 46, open + 38),
            "(BC)BigChest" => (open + 16, open + 8),
            _ => (open + 8, open)
        };
        b.Draw(sheet, at, data.GetSourceRect(0, painted), chest.playerChoiceColor.Value, 0f, Vector2.Zero, Px, SpriteEffects.None, depth);
        b.Draw(sheet, at, data.GetSourceRect(0, metal), Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, depth + 1E-05f);
    }

    // ------------------------------------------------------------------ the tags
    private sealed class Tag
    {
        internal Vector2 Tile;
        internal Chest Chest = null!;
        internal List<TidyKind> Kinds = new();
        internal ParsedItemData Picture = null!;
    }

    private sealed class Tags
    {
        internal string Place = string.Empty;
        internal ulong LookAt;
        internal readonly List<Tag> All = new();
    }

    private static readonly PerScreen<Tags> Mine = new(() => new Tags());

    /// <summary>The next frame looks at the chests again.</summary>
    internal static void LookAgain() => Mine.Value.LookAt = 0;

    private static List<Tag> TagsOf(GameLocation place)
    {
        Tags mine = Mine.Value;
        ulong tick = ModEntry.CurrentTick;
        if (mine.Place == place.NameOrUniqueName && tick < mine.LookAt)
            return mine.All;
        mine.Place = place.NameOrUniqueName;
        mine.LookAt = tick + LookEvery;
        mine.All.Clear();
        foreach (var (tile, thing) in place.objects.Pairs)
        {
            if (thing is not Chest chest || chest.modData.Length == 0 || !chest.playerChest.Value)
                continue;
            List<TidyKind> kinds = KindsOn(chest);
            if (kinds.Count > 0)
                mine.All.Add(new Tag { Tile = tile, Chest = chest, Kinds = kinds, Picture = ItemRegistry.GetDataOrErrorItem(TidyWords.PictureOf(Main(chest, kinds))) });
        }
        return mine.All;
    }

    private static List<TidyKind> KindsOn(Chest chest)
    {
        List<TidyKind> kinds = TidyMarks.UsedFor(chest);
        foreach (TidyKind kind in TidyMarks.SaidFor(chest))
        {
            if (!kinds.Contains(kind))
                kinds.Add(kind);
        }
        kinds.Sort();
        return kinds;
    }

    /// <summary>Of all the groups of a chest, the one that fills it the most.</summary>
    private static TidyKind Main(Chest chest, List<TidyKind> kinds)
    {
        var slots = new int[TidyKinds.Count];
        foreach (Item? thing in chest.Items)
        {
            if (thing != null)
                slots[(int)TidySorter.KindOf(thing)]++;
        }
        TidyKind most = kinds[0];
        foreach (TidyKind kind in kinds)
        {
            if (slots[(int)kind] > slots[(int)most])
                most = kind;
        }
        return most;
    }

    private static void DrawTags(SpriteBatch b, GameLocation place)
    {
        foreach (Tag tag in TagsOf(place))
        {
            if (!Utility.isOnScreen(tag.Tile * 64f, 128))
                continue;
            float depth = Math.Max(0f, ((tag.Tile.Y + 1f) * 64f - 24f) / 10000f) + tag.Tile.X * 1E-05f + 6E-05f;
            Vector2 middle = Game1.GlobalToLocal(new Vector2(tag.Tile.X * 64f + 32f, tag.Tile.Y * 64f + 34f));
            b.Draw(Sheet, middle, new Rectangle(CrateWide + 1, 0, TagSide, TagSide), Color.White, 0f, new Vector2(TagSide / 2f, TagSide / 2f), 3f, SpriteEffects.None, depth);
            Rectangle source = tag.Picture.GetSourceRect();
            float scale = 24f / Math.Max(16, Math.Max(source.Width, source.Height));
            b.Draw(tag.Picture.GetTexture(), middle, source, Color.White, 0f, new Vector2(source.Width / 2f, source.Height / 2f), scale, SpriteEffects.None, depth + 1E-05f);
        }
    }

    /// <summary>With the pointer on a chest, what it is for.</summary>
    internal static void DrawNames(SpriteBatch b)
    {
        if (!TogetherOptions.Current.ChestLabels || Game1.activeClickableMenu != null || Game1.eventUp || !DevicePieces.WasMouseVisible || Game1.currentLocation is not { } place)
            return;
        Vector2 at = Game1.currentCursorTile;
        foreach (Tag tag in TagsOf(place))
        {
            if (tag.Tile != at && tag.Tile != at + Vector2.UnitY || Vector2.Distance(tag.Tile, Game1.player.Tile) > 9f)
                continue;
            string words = I18n.Get("tidy.label", new { kinds = TidyWords.List(tag.Kinds) });
            if (TidyMarks.IsKept(tag.Chest))
                words += Environment.NewLine + I18n.Get("tidy.label.kept");
            IClickableMenu.drawHoverText(b, Game1.parseText(words, Game1.smallFont, 420), Game1.smallFont);
            return;
        }
    }

    internal static void Forget()
    {
        Seen.Clear();
        Mine.ResetAllScreens();
    }

    // ------------------------------------------------------------------ painted here
    /// <summary>The front of a crate made of boards, and a paper tag with its string.</summary>
    private static Texture2D Sheet
    {
        get
        {
            if (_sheet is { IsDisposed: false })
                return _sheet;
            _sheet = new Texture2D(Game1.graphics.GraphicsDevice, CrateWide + 1 + TagSide, TagSide);
            _sheet.SetData(new Color[_sheet.Width * _sheet.Height]);
            Put(0, CrateWide, CrateTall, "k5A2B18 lE0A866 mBE7A3E n8A4A26 sA0602E",
                ".kkkkkkkkkkkk.",
                "kllllllllllllk",
                "kmmmmmmmmmmmsk",
                "kkkkkkkkkkkkkk",
                "klnkllllllknlk",
                "kmskmmmmmmksmk",
                "kkkkkkkkkkkkkk",
                "kmmmmmmmmmmssk",
                ".kkkkkkkkkkkk.");
            Put(CrateWide + 1, TagSide, TagSide, "k6B3A22 pFFF1CF sE6C48C",
                ".kkkkkkkkk.",
                "kpppppppppk",
                "kpppppppppk",
                "kpppppppppk",
                "kpppppppppk",
                "kpppppppppk",
                "kpppppppppk",
                "kpppppppppk",
                "kpppppppppk",
                "ksssssssssk",
                ".kkkkkkkkk.");
            return _sheet;
        }
    }

    private static void Put(int x, int width, int height, string palette, params string[] rows)
    {
        Color[] pixels = CraftArt.FromRows(width, height, palette, rows);
        _sheet!.SetData(0, new Rectangle(x, 0, width, height), pixels, 0, pixels.Length);
    }

    /// <summary>The same crate, for a page of ours.</summary>
    internal static void DrawCrate(SpriteBatch b, Vector2 middle, float scale) =>
        b.Draw(Sheet, middle, new Rectangle(0, 0, CrateWide, CrateTall), Color.White, 0f, new Vector2(CrateWide / 2f, CrateTall / 2f), scale, SpriteEffects.None, 1f);
}
