using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>
/// The inside of the shop of a grown child: the shelf with what is on sale today, the counter, the board with the offer, the
/// table where customers rest, and the box where the player leaves what they want to sell. Everything there can be touched.
/// </summary>
internal static class ShopInside
{
    private const string Action = "juxxan.valleybuddies_Shop";

    internal static readonly Rectangle Bag = new(132, 116, 14, 16);
    private static readonly Rectangle Counter = new(0, 0, 66, 40), Table = new(70, 0, 38, 32), Stool = new(110, 0, 16, 16), Box = new(130, 0, 20, 28), OpenBox = new(152, 0, 20, 28), Plant = new(176, 0, 24, 40),
        Coin = new(110, 94, 14, 16), Photo = new(126, 94, 20, 16), Award = new(148, 94, 12, 18), Cup = new(122, 118, 7, 7), Jar = new(150, 116, 13, 12), Slip = new(166, 118, 16, 12), Broom = new(184, 112, 12, 34),
        BlueFish = new(198, 112, 9, 6), RedFish = new(198, 120, 9, 6), Hen = new(198, 128, 18, 15), Bench = new(222, 0, 64, 34), Corner = new(222, 38, 48, 34);

    /// <summary>The boards of the shelf and the middle of each of their places, in squares of the painting.</summary>
    private static readonly float[] Boards = { 31f, 50f, 69f }, Places = { 56.8f, 72.4f, 88f, 103.6f, 119.2f };

    /// <summary>How many customers they have to serve for the last frame of the wall.</summary>
    private const int ManyForAward = 100;

    private static bool HasAward(GrownChildProfile child) => ShopBook.Of(child) is { Total: >= ManyForAward };

    internal static readonly Color Chalk = new(238, 240, 226);

    internal static Texture2D Bits => WardrobeModule.Art("assets/shop/bits.png");

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    private static string T(string key, object? tokens = null) => tokens == null ? I18n.Get("shop.child." + key) : I18n.Get("shop.child." + key, tokens);

    internal static void Initialize() => GameLocation.RegisterTileAction(Action, static (place, args, who, tile) => who.IsLocalPlayer && args.Length > 1 && ShopHouse.ChildOf(place) is { } child && Touch(child, args[1], tile));

    // ------------------------------------------------------------------ what can be touched
    private static Vector2 Pointer => new(Game1.getMouseX(ui_scale: false) + Game1.viewport.X, Game1.getMouseY(ui_scale: false) + Game1.viewport.Y);

    /// <summary>Which place of the shelf is there, from the first of the upper board to the last of the lower one.</summary>
    private static int PlaceAt(Vector2 world)
    {
        for (int row = 0; row < Boards.Length; row++)
        {
            for (int i = 0; i < Places.Length; i++)
            {
                if (new Rectangle((int)((Places[i] - 7.5f) * 4f), (int)((Boards[row] - 16f) * 4f), 60, 68).Contains(world))
                    return row * Places.Length + i;
            }
        }
        return -1;
    }

    private static bool Touch(GrownChildProfile child, string what, Point tile)
    {
        Farmer me = Game1.player;
        bool isMine = child.OwnerFarmerId == me.UniqueMultiplayerID;
        Dictionary<string, object> tokens = ShopTalk.Tokens(child, null);
        ChildAlbum album = FamilyLife.AlbumOf(child);
        if (!ShopHouse.IsOpen(child) && what is "shelf" or "counter" or "box")
        {
            Game1.drawObjectDialogue(T("closed", tokens));
            return true;
        }
        switch (what)
        {
            case "shelf":
                int at = DevicePieces.WasMouseVisible ? PlaceAt(Pointer) : -1;
                if (at >= ShopShelf.Kinds)
                    ShopChest.Open(child, isGift: false);
                else
                    ShopShelf.Open(child, at >= 0 && ShopShelf.Of(child) is var wares && at < wares.Count ? wares[at].Item : null);
                return true;
            case "counter":
                ShopTalk.AtCounter(child);
                return true;
            case "box":
                ShopChest.Ask(child);
                return true;
            case "work" or "workboard" or "corner":
                int which = DevicePieces.WasMouseVisible ? ShopWork.At(child, Pointer) : -1;
                if (which < 0)
                    which = ShopWork.Nearest(child, tile);
                Game1.playSound(which >= 0 && ShopWork.IsBusy(child, which) ? "bubbles" : "dwop");
                Game1.drawObjectDialogue(which >= 0 ? ShopWork.Words(child, which).Text : T("look.corner", tokens));
                return true;
            case "board":
                ReadBoard(child, tokens);
                return true;
            case "frames":
                LookAtWall(child, album, tile, tokens);
                return true;
            case "table":
                Tea(child, tokens);
                return true;
            case "broom":
                Sweep(child, isMine, tokens);
                return true;
            case "plant":
                Game1.playSound("leafrustle");
                Game1.drawObjectDialogue(T("look.plant", tokens));
                return true;
            case "window":
                Game1.drawObjectDialogue(T(Game1.isRaining ? "look.window.rain" : Game1.timeOfDay >= 1900 ? "look.window.night" : "look.window", tokens));
                return true;
            case "left" or "right":
                Game1.playSound("dwop");
                string career = ShopHouse.CareerOf(child);
                Game1.drawObjectDialogue(T($"look.{(what == "right" && career == "fisher" && tile.X == 13 ? "ice" : what)}.{career}", tokens));
                return true;
        }
        return false;
    }

    /// <summary>The three frames, and the candy jars under them. Without a mouse everything that is in front is told.</summary>
    private static void LookAtWall(GrownChildProfile child, ChildAlbum album, Point tile, Dictionary<string, object> tokens)
    {
        var lines = new List<string>();
        Vector2 at = Pointer / 4f;
        bool isPointed = DevicePieces.WasMouseVisible && at.X is >= 170f and < 228f && at.Y is >= 10f and < 66f;
        if (!isPointed || at.Y < 40f)
        {
            int first = isPointed ? at.X < 189f ? 0 : at.X < 211f ? 1 : 2 : Math.Clamp(tile.X - 11, 0, 2), last = isPointed || first < 1 ? first : 2;
            for (int i = first; i <= last; i++)
            {
                string moment = i == 1 ? ChildAlbum.ShopYear : ChildAlbum.Shop;
                bool isThere = i == 2 ? HasAward(child) : album.Has(moment);
                (tokens["date"], tokens["many"]) = (isThere ? FamilyLife.DateOf(album.DayOf(moment)) : string.Empty, ManyForAward);
                if (isThere || isPointed)
                    lines.Add(T(!isThere ? "look.frame.empty" : i switch { 0 => "look.coin", 1 => "look.photo", _ => "look.award" }, tokens));
            }
        }
        if (!isPointed || lines.Count == 0)
            lines.Add(T("look.candy", tokens));
        Game1.playSound("shwip");
        Game1.multipleDialogues(lines.ToArray());
    }

    /// <summary>The offer of today and how the shop is doing.</summary>
    private static void ReadBoard(GrownChildProfile child, Dictionary<string, object> tokens)
    {
        var lines = new List<string>();
        if (ShopShelf.Of(child).FirstOrDefault(static each => each.IsOffer) is { } offer && ShopHouse.IsOpen(child))
        {
            (tokens["item"], tokens["gold"]) = (offer.Item.DisplayName, offer.Price);
            lines.Add(T(offer.Left > 0 ? "look.board.offer" : "look.board.gone", tokens));
        }
        if (ShopBook.Of(child) is { Total: > 0 } book)
        {
            (tokens["today"], tokens["total"]) = (book.Day == Game1.Date.TotalDays ? book.Today : 0, book.Total);
            lines.Add(T("look.board.count", tokens));
        }
        if (FamilyLife.AlbumOf(child).WhatOf(ChildAlbum.Rain) is { } what && what.StartsWith("board.", StringComparison.Ordinal))
        {
            tokens["phrase"] = I18n.Get("grown_child.scene.life.rain." + what);
            lines.Add(T("look.board.rain", tokens));
        }
        if (lines.Count == 0)
            lines.Add(T("look.board.empty", tokens));
        Game1.playSound("shwip");
        Game1.multipleDialogues(lines.ToArray());
    }

    /// <summary>There is tea for whoever wants to rest for a while.</summary>
    private static void Tea(GrownChildProfile child, Dictionary<string, object> tokens)
    {
        Farmer me = Game1.player;
        if (!ShopHouse.IsOpen(child) || ShopFolk.IsDone("tea"))
        {
            Game1.drawObjectDialogue(T(ShopFolk.IsDone("tea") ? "look.table.again" : "look.table", tokens));
            return;
        }
        ShopFolk.Do("tea");
        me.Stamina = Math.Min(me.MaxStamina, me.Stamina + 30f);
        me.health = Math.Min(me.maxHealth, me.health + 10);
        Game1.playSound("gulp");
        Game1.drawObjectDialogue(T("look.table.tea", tokens));
    }

    /// <summary>Whoever sweeps the floor for them gets a thank you.</summary>
    private static void Sweep(GrownChildProfile child, bool isMine, Dictionary<string, object> tokens)
    {
        if (!ShopFolk.Do("broom"))
        {
            Game1.drawObjectDialogue(T("look.broom.again", tokens));
            return;
        }
        Farmer me = Game1.player;
        for (int i = 0; i < 4; i++)
            DelayedAction.playSoundAfterDelay("sandyStep", i * 260);
        me.jitterStrength = 0f;
        for (int i = 0; i < 7; i++)
        {
            Game1.currentLocation.temporarySprites.Add(new TemporaryAnimatedSprite(5, me.Position + new Vector2(Game1.random.Next(-90, 60), 34f + Game1.random.Next(-10, 12)), Color.BurlyWood * 0.55f) { delayBeforeAnimationStart = i * 130, scale = 0.45f });
        }
        Game1.addHUDMessage(new HUDMessage(T("look.broom", tokens), HUDMessage.newQuest_type) { timeLeft = 4200f });
        if (ShopFolk.Keeper(child) is { } keeper)
            ShopFolk.Later(1500, keeper, T("thanks.broom.v" + (1 + Game1.Date.TotalDays % 2), tokens), 3400);
        if (isMine && FamilyLife.NpcOf(child) is { } who && me.friendshipData.ContainsKey(who.Name))
            me.changeFriendship(10, who);
    }

    // ------------------------------------------------------------------ what it looks like
    internal static void Draw(SpriteBatch b, GameLocation place)
    {
        if (!ShopHouse.Is(place) || ShopHouse.ChildOf(place) is not { } child)
            return;
        string career = ShopHouse.CareerOf(child);
        int look = career switch { "rancher" => 1, "fisher" => 2, _ => 0 };
        ChildAlbum album = FamilyLife.AlbumOf(child);

        // on the wall
        if (album.Has(ChildAlbum.Shop))
            Piece(b, Coin, 174f, 18f, 1f);
        if (album.Has(ChildAlbum.ShopYear))
            Piece(b, Photo, 190f, 18f, 1f);
        if (HasAward(child))
            Piece(b, Award, 212f, 16f, 1f);
        if (ShopHouse.IsOpen(child))
        {
            DrawShelf(b, child);
            DrawOffer(b, child);
        }

        // on the floor
        Piece(b, Plant, 14f, 46f, 74f);
        Piece(b, Broom, 211f, 46f, 72f);
        Piece(b, ShopChest.IsOpen ? OpenBox : Box, 142f, 54f, 74f);
        Piece(b, Counter, 143f, 88f, 120f);
        Piece(b, Bench, 241f, 109f, 142f);
        ShopWork.Draw(b, child);
        if (career == "farmer")
            Piece(b, Corner, 255f, 158f, 190f);
        Piece(b, Table, 29f, 129f, 154f);
        Piece(b, Stool, 16f, 142f, 146f);
        Piece(b, Stool, 64f, 142f, 146f);
        Piece(b, Plant, 78f, 150f, 188f);
        Piece(b, Plant, 138f, 150f, 188f);
        Piece(b, new Rectangle(look * 54, 46, 52, 44), 173f, 149f, 188f);
        Piece(b, new Rectangle(look * 36, 94, 34, 36), 15f, 156f, 188f);
        if (career == "fisher")
        {
            Swim(b, BlueFish, 178f, 163f, 17f, 5200.0, 0f);
            Swim(b, RedFish, 180f, 171f, 14f, 7300.0, 0.4f);
        }
        else if (career == "rancher")
        {
            (Vector2 at, bool isLeft, bool isPecking) = HenNow();
            Piece(b, Hen, at.X, at.Y + (isPecking ? 1f : 0f), at.Y + 14f, isLeft);
        }
        if (ShopFolk.Keeper(child) == null && ShopHouse.IsOpen(child))
        {
            // nobody is there: the money goes into the jar
            Piece(b, Slip, 164f, 91f, 120.5f);
            Piece(b, Jar, 181f, 90f, 120.5f);
        }
        foreach (Passerby one in ShopFolk.All)
        {
            if (one.IsSeated && one.Visit is { Seat: >= 0 } visit)
                DrawCup(b, 36f + visit.Seat * 17f, 132f);
            // what they have found is on the counter while they talk about it
            if (one.Visit?.Errand == Errand.BringsFind && one.Leg?.Step == ShopStep.Pays && !one.IsWalking && ShopBook.Of(child)?.Found is { } found)
                ShopShelf.DrawIcon(b, ShopFind.ItemOf(found), Game1.GlobalToLocal(Game1.viewport, new Vector2(176f, 100f) * 4f), 4f, 120.6f * 4f / 10000f);
        }
    }

    private static void Piece(SpriteBatch b, Rectangle what, float x, float y, float foot, bool isTurned = false) =>
        b.Draw(Bits, Game1.GlobalToLocal(Game1.viewport, new Vector2(x, y) * 4f), what, Color.White, 0f, Vector2.Zero, 4f, isTurned ? SpriteEffects.FlipHorizontally : SpriteEffects.None, foot * 4f / 10000f);

    /// <summary>From one side of the tank to the other and back. Painted, they look to the left.</summary>
    private static void Swim(SpriteBatch b, Rectangle fish, float x, float y, float far, double lasts, float start)
    {
        float turn = (float)((Now / lasts + start) % 1.0) * MathF.PI * 2f;
        Piece(b, fish, MathF.Round((x + (1f - MathF.Cos(turn)) / 2f * far) * 2f) / 2f, MathF.Round(y + MathF.Sin(turn * 2f) * 1.6f), 188.5f, MathF.Sin(turn) > 0f);
    }

    // ------------------------------------------------------------------ the hen of whoever has animals
    private static double _petted = -10000;

    /// <summary>Some steps, a look at the floor, and back to its hay.</summary>
    private static (Vector2 At, bool IsLeft, bool IsPecking) HenNow()
    {
        double turn = Now / 1000.0 % 16.0;
        float far = (float)(turn < 2 ? turn / 2.0 : turn < 8 ? 1.0 : turn < 10 ? 1.0 - (turn - 8.0) / 2.0 : 0.0);
        bool isWalking = turn < 2 || turn is >= 8 and < 10;
        float hop = Now - _petted < 500 ? -MathF.Abs(MathF.Sin((float)(Now - _petted) / 500f * MathF.PI)) * 5f : isWalking && (int)(Now / 130.0) % 2 == 0 ? -1f : 0f;
        return (new Vector2(50f + MathF.Round(far * 13f), 172f + hop), turn >= 8, !isWalking && (int)(Now / 260.0) % 5 == 0);
    }

    /// <summary>The hen likes to be petted.</summary>
    internal static bool Press(Vector2 world)
    {
        if (!ShopHouse.Is(Game1.currentLocation) || ShopHouse.ChildOf(Game1.currentLocation) is not { } child || ShopHouse.CareerOf(child) != "rancher")
            return false;
        Vector2 at = HenNow().At * 4f;
        if (!new Rectangle((int)at.X, (int)at.Y, 72, 60).Contains(world) || Vector2.Distance(at + new Vector2(36f), Game1.player.StandingPixel.ToVector2()) > 190f)
            return false;
        _petted = Now;
        Game1.playSound("cluck");
        Game1.currentLocation.temporarySprites.Add(new TemporaryAnimatedSprite("LooseSprites\\Cursors", new Rectangle(211, 428, 7, 6), 1200f, 1, 0, at + new Vector2(22f, -26f), false, false, 1f, 0.02f, Color.White, 4f, 0f, 0f, 0f) { motion = new Vector2(0f, -0.6f) });
        return true;
    }

    private static void DrawCup(SpriteBatch b, float x, float y)
    {
        Piece(b, Cup, x, y, 154.5f);
        for (int i = 0; i < 2; i++)
        {
            // a little steam
            float way = (float)((Now / 1700.0 + i * 0.5) % 1.0);
            Vector2 at = Game1.GlobalToLocal(Game1.viewport, new Vector2(x + 2.5f + MathF.Sin(way * 6f + i * 2f) * 1.4f, y - 1f - way * 7f) * 4f);
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X / 4 * 4, (int)at.Y / 4 * 4, 4, 4), null, Color.White * (0.5f * MathF.Sin(way * MathF.PI)), 0f, Vector2.Zero, SpriteEffects.None, 154.6f * 4f / 10000f);
        }
    }

    private static void DrawShelf(SpriteBatch b, GrownChildProfile child)
    {
        List<Ware> wares = ShopShelf.Of(child);
        for (int i = 0; i < wares.Count; i++)
        {
            if (wares[i].Left > 0)
                Thing(b, wares[i].Item, i, wares[i].Left > 3);
        }
        List<Item> yours = ShopShelf.Yours(child);
        for (int i = 0; i < yours.Count; i++)
            Thing(b, yours[i], ShopShelf.Kinds + i, yours[i].Stack > 3);
    }

    private static void Thing(SpriteBatch b, Item item, int place, bool isMany)
    {
        Vector2 middle = Game1.GlobalToLocal(Game1.viewport, new Vector2(Places[place % Places.Length], Boards[place / Places.Length] - 7.5f) * 4f);
        if (isMany)
        {
            ShopShelf.DrawIcon(b, item, middle + new Vector2(-10f, -5f), 3f, 0.00020f);
            ShopShelf.DrawIcon(b, item, middle + new Vector2(11f, -4f), 3f, 0.00021f);
        }
        ShopShelf.DrawIcon(b, item, middle + new Vector2(0f, 1f), isMany ? 3.4f : 4f, 0.00022f);
    }

    /// <summary>The offer, drawn on the blackboard.</summary>
    private static void DrawOffer(SpriteBatch b, GrownChildProfile child)
    {
        if (ShopShelf.Of(child).FirstOrDefault(static each => each.IsOffer) is not { } offer)
            return;
        Vector2 middle = Game1.GlobalToLocal(Game1.viewport, new Vector2(153f, 28f) * 4f);
        ShopShelf.DrawIcon(b, offer.Item, middle + new Vector2(0f, -6f), 3.4f, 0.0002f, offer.Left > 0 ? 0.92f : 0.35f);
        string price = offer.Price.ToString();
        Vector2 size = Game1.smallFont.MeasureString(price);
        b.DrawString(Game1.smallFont, price, new Vector2(MathF.Round(middle.X - size.X / 2f), MathF.Round(middle.Y + 22f)), Chalk * (offer.Left > 0 ? 0.95f : 0.4f), 0f, Vector2.Zero, 1f, SpriteEffects.None, 0.0003f);
        // rays of chalk around it
        for (int i = 0; i < 7; i++)
        {
            float turn = MathF.PI * (1.08f + i * 0.14f);
            b.Draw(Game1.staminaRect, middle + new Vector2(MathF.Cos(turn) * 40f, -4f + MathF.Sin(turn) * 34f), null, Chalk * 0.5f, turn, new Vector2(0f, 0.5f), new Vector2(8f, 4f), SpriteEffects.None, 0.0002f);
        }
    }

    // ------------------------------------------------------------------ what the cursor points at
    /// <summary>What it is and what it costs, before anything is bought.</summary>
    internal static void DrawSigns(SpriteBatch b)
    {
        if (!ShopHouse.Is(Game1.currentLocation) || !Moment.IsFree || GameHost.IsOn || !DevicePieces.WasMouseVisible || ShopHouse.ChildOf(Game1.currentLocation) is not { } child || !ShopHouse.IsOpen(child))
            return;
        int at = PlaceAt(Pointer);
        if (at < 0)
        {
            if (ShopWork.At(child, Pointer) is >= 0 and var machine)
            {
                (string name, string inside) = ShopWork.Words(child, machine);
                IClickableMenu.drawHoverText(b, Game1.parseText(inside, Game1.smallFont, 380), Game1.smallFont, boldTitleText: name);
            }
            return;
        }
        List<Ware> wares = ShopShelf.Of(child);
        List<Item> yours = ShopShelf.Yours(child);
        string title, text;
        if (at < ShopShelf.Kinds)
        {
            if (at >= wares.Count)
                return;
            Ware ware = wares[at];
            (title, text) = (ware.Item.DisplayName, T(ware.Left <= 0 ? "tip.gone" : ware.IsOffer ? "tip.offer" : "tip.ware", new { gold = ware.Price, many = ware.Left }));
            string? story = ShopBook.Of(child)?.FromOf(ware.Key) switch { ShopBook.Handmade => "tip.made", ShopBook.Brought => "tip.found", ShopBook.Gift => "tip.gift", _ => null };
            if (story != null && (story != "tip.found" || child.IsMarried))
                text += "\n" + T(story, ShopTalk.Tokens(child, null));
        }
        else if (at - ShopShelf.Kinds < yours.Count)
        {
            Item one = yours[at - ShopShelf.Kinds];
            (title, text) = (one.DisplayName, T(child.OwnerFarmerId == Game1.player.UniqueMultiplayerID ? "tip.yours" : "tip.theirs", new { gold = ShopBook.PriceOfYours(one, child.OwnerFarmerId), many = one.Stack, playerName = Game1.GetPlayer(child.OwnerFarmerId)?.Name ?? string.Empty }));
        }
        else
        {
            if (child.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                return;
            (title, text) = (T("tip.free.title"), T("tip.free"));
        }
        IClickableMenu.drawHoverText(b, string.Join("\n", text.Split('\n').Select(static line => Game1.parseText(line, Game1.smallFont, 380))), Game1.smallFont, boldTitleText: title);
    }

    /// <summary>Whether the cursor is on something of the shelf.</summary>
    internal static bool IsUnder(Vector2 world) => ShopHouse.Is(Game1.currentLocation) && PlaceAt(world) >= 0 && Game1.player.Tile.Y < 8f;
}
