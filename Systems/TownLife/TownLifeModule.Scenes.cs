using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.Shops;
using StardewValley.ItemTypeDefinitions;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.GrownChildren;

namespace ValleyBuddies.Systems.TownLife;

/// <summary>The scenes of the living town: the week out loud, the counter, the table, birthdays and noticing the farmer.</summary>
internal static partial class TownLifeModule
{
    private const int ActHold = 0, ActTake = 1, ActClear = 2, ActSound = 3, ActGift = 4, ActSweep = 5;

    private sealed class Patron
    {
        public string ItemId = string.Empty;
        public bool Drink;
        public int Left;
        public ulong NextTick;
        public Point Tile;
        public int Still;
        public bool Holding;
        public bool Seated;
        public bool SeatTried;
        public Vector2 Home;
        public int HomeFacing;
    }

    private static int SpriteIdOf(string npcName) => SpriteIdBase + (StableHash(npcName) % 90000);

    // ------------------------------------------------------------------ 1. the week, out loud

    private static bool TryWeekTalk(GameLocation here)
    {
        if (here is StardewValley.Locations.FarmHouse)
            return false;
        bool lastWeek = Game1.dayOfMonth % 7 is >= 1 and <= 3;   // Monday to Wednesday people still talk about last week
        WeekFacts facts = lastWeek ? _state.LastWeek : _state.ThisWeek;
        List<string> topics = NewsNow(facts, here);
        if (topics.Count == 0 && lastWeek)
        {
            facts = _state.ThisWeek;
            topics = NewsNow(facts, here);
        }
        if (topics.Count == 0 && facts.Shipped.Count == 0)
            return false;

        Farmer player = Game1.player;
        Near.Clear();
        foreach (NPC npc in here.characters)
        {
            // whoever lives on the farm does not hear about it from others
            if (CanAct(npc) && !npc.isMarried() && !IsOfTheFamily(npc) && !SaidToday.Contains("week:" + npc.Name) && Vector2.Distance(npc.Tile, player.Tile) <= 7f)
                Near.Add(npc);
        }
        if (Near.Count == 0)
            return false;

        NPC speaker = Near[Game1.random.Next(Near.Count)];
        TownLine? line = null;
        string? loved = LovedAmong(speaker, facts.Shipped.Keys);    // somebody who loves what the farm sent says so first
        if (loved != null && !SaidToday.Contains("sold:" + speaker.Name) && (topics.Count == 0 || Game1.random.NextDouble() < 0.6)
            && Fresh("townlife.sold", 3, loved) is { } praise)
        {
            SaidToday.Add("sold:" + speaker.Name);
            line = NewLine(here, speaker, praise, 5200);
            line.Item = loved;
        }
        else if (topics.Count > 0)
        {
            string topic = topics[Game1.random.Next(Math.Min(4, topics.Count))];
            string about = SubjectOf(topic, facts);
            if (about == speaker.Name)                            // nobody gossips about their own birthday
                return false;
            if (Fresh($"townlife.week.{topic}", 3, about) is { } news)
                line = About(NewLine(here, speaker, news, 5200), facts, topic);
        }
        if (line == null)
            return false;

        Emit(line);
        SaidToday.Add("week:" + speaker.Name);
        _weekTalks++;

        NPC? listener = Near.Where(other => other != speaker && Vector2.Distance(other.Tile, speaker.Tile) <= 4f).OrderBy(other => Vector2.Distance(other.Tile, speaker.Tile)).FirstOrDefault();
        Near.Clear();
        if (listener != null)
        {
            if (!speaker.isMoving())
                speaker.faceGeneralDirection(listener.getStandingPosition());
            bool gruff = listener.Manners == NPC.rude;
            SaidToday.Add("week:" + listener.Name);
            Emit(NewLine(here, listener, Pick(gruff ? "townlife.week.reply.gruff" : "townlife.week.reply", gruff ? 4 : 8), 4200, ReplyDelayMs + 1200, speaker));
        }
        return true;
    }

    private static string? LovedAmong(NPC npc, IEnumerable<string> itemIds)
    {
        foreach (string id in itemIds)
        {
            try
            {
                if (ItemName(id).Length > 0 && npc.getGiftTasteForThisItem(ItemRegistry.Create(id)) == NPC.gift_taste_love)
                    return id;
            }
            catch (Exception)
            {
                // an item some mod defines oddly: nobody is asked to love it
            }
        }
        return null;
    }

    // ------------------------------------------------------------------ 2. the counter

    /// <summary>What a keeper's own shops sell, as item ids. Read once a day from Data/Shops, so any mod's shop counts.</summary>
    private static List<string> MenuOf(NPC keeper)
    {
        if (MenuByKeeper.TryGetValue(keeper.Name, out List<string>? known))
            return known;
        var menu = new List<string>();
        try
        {
            foreach ((string shopId, ShopData shop) in DataLoader.Shops(Game1.content))
            {
                if (shopId.StartsWith("Festival_", StringComparison.OrdinalIgnoreCase))
                    continue;                                    // a festival stall is not what this keeper sells every day
                if (shop?.Owners == null || shop.Items == null || !shop.Owners.Any(owner => string.Equals(owner?.Name, keeper.Name, StringComparison.OrdinalIgnoreCase)))
                    continue;
                foreach (ShopItemData entry in shop.Items)
                {
                    string? id = entry?.ItemId;
                    if (string.IsNullOrWhiteSpace(id) || id.Contains(' ') || menu.Count >= 80)
                        continue;
                    ParsedItemData? data = ItemRegistry.GetData(id);
                    if (data != null && !string.IsNullOrWhiteSpace(data.DisplayName) && !menu.Contains(data.QualifiedItemId))
                        menu.Add(data.QualifiedItemId);
                }
            }
        }
        catch (Exception ex)
        {
            _monitor?.LogOnce($"[TownLife] Could not read the shop of '{keeper.Name}': {ex.Message}", LogLevel.Trace);
        }
        MenuByKeeper[keeper.Name] = menu;
        return menu;
    }

    /// <summary>This customer's usual at this keeper's shop: something they love or like if the shop has it, always the same.</summary>
    private static string? UsualOf(NPC customer, NPC keeper, Func<string, bool>? only = null)
    {
        List<string> menu = MenuOf(keeper);
        if (only != null)
            menu = menu.Where(only).ToList();
        if (menu.Count == 0)
            return null;
        var liked = new List<string>();
        var plain = new List<string>();
        foreach (string id in menu)
        {
            try
            {
                Item item = ItemRegistry.Create(id);
                int taste = customer.getGiftTasteForThisItem(item);
                if (taste is NPC.gift_taste_love or NPC.gift_taste_like)
                    liked.Add(id);
                else if (taste == NPC.gift_taste_neutral && (item.Category == StardewValley.Object.SeedsCategory || (item is StardewValley.Object thing && thing.Edibility > 0)))
                    plain.Add(id);                               // nobody's "usual" is fertilizer or wallpaper: food, drink or seeds
            }
            catch (Exception)
            {
                // an item some mod defines oddly: it simply cannot be anybody's usual
            }
        }
        List<string> from = liked.Count > 0 ? liked : plain;
        return from.Count == 0 ? null : from[StableHash(customer.Name + "|" + keeper.Name) % from.Count];
    }

    /// <summary>
    /// Who really runs this place right now: of everybody the duty detector accepts here, the one with a real stock
    /// (the detector is generous indoors with anyone who owns some small shop elsewhere). Everybody else is a customer.
    /// </summary>
    private static NPC? KeeperOf(GameLocation here, bool mustServeFood)
    {
        NPC? best = null;
        int most = MinStock - 1;
        foreach (NPC npc in here.characters)
        {
            if (npc == null || !npc.IsVillager || string.IsNullOrEmpty(npc.Name) || npc.IsInvisible || !ShopDutyDetector.IsShopkeeperOnDuty(npc, here))
                continue;
            List<string> menu = MenuOf(npc);
            if (menu.Count > most && (!mustServeFood || menu.Any(IsFoodOrDrink)))
            {
                best = npc;
                most = menu.Count;
            }
        }
        return best;
    }

    /// <summary>v13.0.0 Whoever lives or works in a place is not a customer there.</summary>
    private static bool IsOfTheHouse(NPC npc, GameLocation here) =>
        npc.DefaultMap == here.NameOrUniqueName || (npc.Name, here.Name) is ("Emily", "Saloon") or ("Maru", "Hospital") or ("Sebastian", "ScienceHouse") or ("Sam" or "Shane", "JojaMart");

    private static bool TryCounter(GameLocation here)
    {
        Farmer player = Game1.player;
        NPC? keeper = KeeperOf(here, mustServeFood: false);
        if (keeper == null || !CanAct(keeper) || Vector2.Distance(keeper.Tile, player.Tile) > HearingTiles || !Clouds.TalkAmount.IsCalm(here))
            return false;
        NPC? customer = null;
        foreach (NPC npc in here.characters)
        {
            if (npc != keeper && CanAct(npc) && !npc.isMoving() && !IsOfTheHouse(npc, here) && !SaidToday.Contains($"counter:{npc.Name}|{keeper.Name}")
                && Vector2.Distance(npc.Tile, keeper.Tile) <= 3.3f)
            {
                customer = npc;
                break;
            }
        }
        if (customer == null)
            return false;

        string usual = UsualOf(customer, keeper) ?? string.Empty;
        if (ItemName(usual).Length == 0)
            usual = string.Empty;
        bool soldOut = usual.Length > 0 && Game1.random.NextDouble() < 0.12;
        string ask = usual.Length == 0 ? Pick("townlife.shop.visit", 4) : Pick("townlife.shop.order", 10);
        string reply = usual.Length == 0 ? Pick("townlife.shop.visit_reply", 4) : soldOut ? Pick("townlife.shop.sold_out", 3) : Pick("townlife.shop.reply", 8);

        TownLine asks = NewLine(here, customer, ask, 4200, 0, keeper);
        TownLine answers = NewLine(here, keeper, reply, 4200, ReplyDelayMs, customer);
        asks.Keeper = answers.Keeper = keeper.Name;
        asks.Customer = answers.Customer = customer.Name;
        asks.Item = answers.Item = usual;
        Emit(asks);
        Emit(answers);
        SaidToday.Add($"counter:{customer.Name}|{keeper.Name}");
        _counters++;
        return true;
    }

    // ------------------------------------------------------------------ 3. the table

    private static bool IsFoodOrDrink(string id)
    {
        ParsedItemData? data = ItemRegistry.GetData(id);
        return data != null && data.ItemType?.Identifier == "(O)" && Game1.objectData.TryGetValue(data.ItemId, out var info) && info != null
            && (info.IsDrink || (info.Edibility > 0 && data.Category == StardewValley.Object.CookingCategory));
    }

    private static void TickTable(GameLocation here, ulong ticks)
    {
        NPC? keeper = KeeperOf(here, mustServeFood: true);
        if (keeper == null)
        {
            if (Patrons.Count > 0)
                ClearTable(here);
            return;
        }

        foreach (NPC npc in here.characters)
        {
            if (npc == keeper || npc == null || !npc.IsVillager || string.IsNullOrEmpty(npc.Name) || npc is TravelGuestNpc || IsOfTheHouse(npc, here)
                || NpcActionExecutor.Instance.IsManagedCompanion(npc.Name))
                continue;
            if (!Patrons.TryGetValue(npc.Name, out Patron? patron))
            {
                if (Patrons.Count >= 10)
                    continue;
                patron = new Patron { Tile = npc.TilePoint, NextTick = ticks + (ulong)Game1.random.Next(240, 900) };
                Patrons[npc.Name] = patron;
            }

            if (patron.Seated && Context.IsMainPlayer)
            {
                if (npc.isMoving() || npc.controller != null)
                    patron.Seated = false;                       // they got up by themselves: their schedule knows the way
                else if (LeavesSoon(npc))
                    StandUp(npc, patron);
            }

            bool moved = npc.isMoving() || npc.TilePoint != patron.Tile || npc.isSleeping.Value || npc.IsInvisible;
            if (moved)
            {
                if (patron.Holding)
                {
                    patron.Holding = false;
                    Emit(new TownAct { Where = here.NameOrUniqueName, Npc = npc.Name, Kind = ActClear });
                }
                patron.Tile = npc.TilePoint;
                patron.Still = 0;
                continue;
            }
            patron.Still++;

            if (Context.IsMainPlayer && !patron.Seated && !patron.SeatTried && patron.Still >= 6 && npc.controller == null && !LeavesSoon(npc))
            {
                patron.SeatTried = true;
                if (TrySit(here, npc, patron) && patron.Holding)
                    Emit(new TownAct { Where = here.NameOrUniqueName, Npc = npc.Name, ItemId = patron.ItemId, Kind = ActHold });
            }
            if (patron.Still < 4 || ticks < patron.NextTick)
                continue;

            if (patron.Left <= 0)                                // a new order
            {
                string? order = UsualOf(npc, keeper, IsFoodOrDrink);
                ParsedItemData? data = order == null ? null : ItemRegistry.GetData(order);
                if (data == null)
                {
                    patron.NextTick = ticks + 36000UL;
                    continue;
                }
                patron.ItemId = data.QualifiedItemId;
                patron.Drink = Game1.objectData.TryGetValue(data.ItemId, out var info) && info != null && info.IsDrink;
                patron.Left = Game1.random.Next(4, 8);
                patron.NextTick = ticks + (ulong)Game1.random.Next(360, 780);
                patron.Holding = true;
                OrdersToday[patron.ItemId] = (OrdersToday.TryGetValue(patron.ItemId, out int had) ? had : 0) + 1;
                Emit(new TownAct { Where = here.NameOrUniqueName, Npc = npc.Name, ItemId = patron.ItemId, Kind = ActHold });
                if (_ordersSpoken < OrdersSpokenPerDay && !LivingEvents.BubbleBreathingDirector.HasActiveBubble(npc) && Clouds.TalkAmount.IsCalm(here)
                    && Vector2.Distance(npc.Tile, Game1.player.Tile) <= HearingTiles && Game1.random.NextDouble() < 0.5)
                {
                    _ordersSpoken++;
                    TownLine says = NewLine(here, npc, Pick("townlife.table.order", 6), 3800);
                    says.Keeper = keeper.Name;
                    says.Item = patron.ItemId;
                    Emit(says);
                }
                continue;
            }

            if (patron.Drink && ticks >= _nextToast && _toasts < ToastsPerDay && TryToast(here, npc, patron, ticks))
                continue;
            Take(here, npc, patron, ticks);
        }
    }

    /// <summary>One bite or one sip. The last one leaves a happy face and, sometimes, a word.</summary>
    private static void Take(GameLocation here, NPC npc, Patron patron, ulong ticks)
    {
        patron.Left--;
        bool last = patron.Left <= 0;
        Emit(new TownAct { Where = here.NameOrUniqueName, Npc = npc.Name, ItemId = patron.ItemId, Kind = ActTake, Drink = patron.Drink, Last = last });
        patron.Holding = !last;
        patron.NextTick = ticks + (ulong)(last ? Game1.random.Next(7200, 14400) : Game1.random.Next(480, 960));
        if (last && _ordersSpoken < OrdersSpokenPerDay && Clouds.TalkAmount.IsCalm(here) && Game1.random.NextDouble() < 0.4 && Vector2.Distance(npc.Tile, Game1.player.Tile) <= HearingTiles)
        {
            _ordersSpoken++;
            TownLine says = NewLine(here, npc, Pick("townlife.table.done", 4), 3400, 900);
            says.Item = patron.ItemId;
            Emit(says);
        }
    }

    private static bool TryToast(GameLocation here, NPC npc, Patron patron, ulong ticks)
    {
        if (!Clouds.TalkAmount.IsCalm(here))
            return false;
        foreach (NPC other in here.characters)
        {
            if (other == npc || !Patrons.TryGetValue(other.Name, out Patron? theirs) || theirs.Left <= 0 || !theirs.Holding
                || other.isMoving() || Vector2.Distance(other.Tile, npc.Tile) > 2.6f || SaidToday.Contains($"toast:{npc.Name}|{other.Name}")
                || !CanAct(npc) || !CanAct(other))
                continue;
            SaidToday.Add($"toast:{npc.Name}|{other.Name}");
            SaidToday.Add($"toast:{other.Name}|{npc.Name}");
            _toasts++;
            _nextToast = ticks + (ulong)Game1.random.Next(3600, 7200);
            if (!patron.Seated)
                npc.faceGeneralDirection(other.getStandingPosition());
            if (!theirs.Seated)
                other.faceGeneralDirection(npc.getStandingPosition());
            TownLine says = NewLine(here, npc, Pick("townlife.table.toast", 6), 3200);
            says.Npc = other.Name;
            Emit(says);
            Emit(new TownAct { Where = here.NameOrUniqueName, Npc = npc.Name, Kind = ActSound, Sound = "clank", Delay = 700 });
            string first = npc.Name, second = other.Name;
            DelayedAction.functionAfterDelay(() =>
            {
                if (Game1.currentLocation != here || !IsDriver(here))
                    return;
                foreach (string who in new[] { first, second })
                {
                    if (Patrons.TryGetValue(who, out Patron? glass) && glass.Left > 0 && here.getCharacterFromName(who) is { } drinker && drinker.TilePoint == glass.Tile)
                        Take(here, drinker, glass, ModEntry.CurrentTick);
                }
            }, 1100);
            return true;
        }
        return false;
    }

    // ---- seats (the host moves people; everybody sees it because positions are the game's own)

    private static bool LeavesSoon(NPC npc)
    {
        var schedule = npc.Schedule;
        if (schedule == null)
            return false;
        int now = Game1.timeOfDay, soon = Utility.ModifyTime(now, 30);
        foreach (int time in schedule.Keys)
        {
            if (time > now && time <= soon)
                return true;
        }
        return false;
    }

    private static bool TrySit(GameLocation here, NPC npc, Patron patron)
    {
        MapSeat? best = null;
        float nearest = 1.7f;
        foreach (MapSeat seat in here.mapSeats)
        {
            if (seat == null || seat.size.Value.X > 1f || seat.size.Value.Y > 1f)
                continue;
            Vector2 tile = seat.tilePosition.Value;
            float distance = Vector2.Distance(tile, npc.Tile);
            if (distance >= nearest || distance < 0.1f)
                continue;
            bool taken = false;
            foreach (NPC other in here.characters)
            {
                if (other != npc && Vector2.Distance(other.Tile, tile) < 0.6f)
                {
                    taken = true;
                    break;
                }
            }
            foreach (Farmer farmer in here.farmers)
            {
                if (Vector2.Distance(farmer.Tile, tile) < 1.1f)
                    taken = true;
            }
            if (taken)
                continue;
            best = seat;
            nearest = distance;
        }
        if (best == null)
            return false;

        patron.Home = npc.Position;
        patron.HomeFacing = npc.FacingDirection;
        npc.Halt();
        npc.Position = best.tilePosition.Value * 64f;
        int facing = best.direction.Value;
        npc.faceDirection(facing is >= 0 and <= 3 ? facing : patron.HomeFacing);
        patron.Tile = npc.TilePoint;
        patron.Seated = true;
        return true;
    }

    private static void StandUp(NPC npc, Patron patron)
    {
        patron.Seated = false;
        if (npc.isMoving() || npc.controller != null || npc.TilePoint != patron.Tile)
            return;
        npc.Position = patron.Home;
        npc.faceDirection(patron.HomeFacing);
        patron.Tile = npc.TilePoint;
        patron.Still = 0;
    }

    /// <summary>Before saving, sleeping or leaving: nobody is left on a stool away from where their day expects them.</summary>
    private static void StandEverybodyUp(GameLocation? where)
    {
        if (!Context.IsMainPlayer || where == null)
            return;
        foreach ((string name, Patron patron) in Patrons)
        {
            if (patron.Seated && where.getCharacterFromName(name) is { } npc)
                StandUp(npc, patron);
        }
    }

    private static void ClearTable(GameLocation? where)
    {
        StandEverybodyUp(where);
        if (where != null && Patrons.Count > 0)
        {
            SweepHands(where);
            if (Game1.currentLocation == where)
                Send(new TownAct { Where = where.NameOrUniqueName, Kind = ActSweep }, ActMessage);
        }
        Patrons.Clear();
        _patronsMap = string.Empty;
    }

    private static void SweepHands(GameLocation here)
    {
        foreach (NPC npc in here.characters)
        {
            if (npc != null && !string.IsNullOrEmpty(npc.Name))
                here.removeTemporarySpritesWithIDLocal(SpriteIdOf(npc.Name));
        }
    }

    // ---- what everybody sees

    private static Vector2 HandOf(NPC npc)
    {
        Vector2 at = npc.Position;
        return npc.FacingDirection switch
        {
            0 => at + new Vector2(18f, -34f),
            1 => at + new Vector2(38f, -26f),
            3 => at + new Vector2(-6f, -26f),
            _ => at + new Vector2(16f, -18f),
        };
    }

    private static TemporaryAnimatedSprite? ItemSprite(string itemId, NPC npc, Vector2 at, float milliseconds, int id)
    {
        ParsedItemData? data = ItemRegistry.GetData(itemId);
        if (data == null)
            return null;
        float depth = (npc.StandingPixel.Y + (npc.FacingDirection == 0 ? -4 : 6)) / 10000f;
        return new TemporaryAnimatedSprite(data.GetTextureName(), data.GetSourceRect(), milliseconds, 1, 1, at, false, false, depth, 0f, Color.White, 2.25f, 0f, 0f, 0f)
        {
            id = id,
        };
    }

    private static void Play(TownAct? act)
    {
        if (act == null)
            return;
        if (act.Delay > 0)
            DelayedAction.functionAfterDelay(() => Do(act), act.Delay);
        else
            Do(act);
    }

    private static void Do(TownAct act)
    {
        if (!Context.IsWorldReady || Game1.currentLocation is not { } here || here.NameOrUniqueName != act.Where)
            return;
        if (act.Kind == ActSweep)
        {
            SweepHands(here);
            return;
        }
        NPC? npc = here.getCharacterFromName(act.Npc);
        if (npc == null)
            return;
        bool near = Vector2.Distance(npc.Tile, Game1.player.Tile) <= HearingTiles;
        int id = SpriteIdOf(npc.Name);
        switch (act.Kind)
        {
            case ActHold:
                here.removeTemporarySpritesWithIDLocal(id);
                if (ItemSprite(act.ItemId, npc, HandOf(npc), 3_600_000f, id) is { } held)
                    here.temporarySprites.Add(held);
                break;

            case ActClear:
                here.removeTemporarySpritesWithIDLocal(id);
                break;

            case ActSound:
                if (near && act.Sound.Length > 0)
                    here.localSound(act.Sound);
                break;

            case ActTake:
                here.removeTemporarySpritesWithIDLocal(id);
                Vector2 from = HandOf(npc), to = npc.Position + new Vector2(16f, -58f);
                if (ItemSprite(act.ItemId, npc, from, 520f, id) is { } rising)
                {
                    rising.motion = (to - from) / 20f;
                    rising.acceleration = -rising.motion / 28f;
                    here.temporarySprites.Add(rising);
                }
                Point tile = npc.TilePoint;
                string name = npc.Name;
                DelayedAction.functionAfterDelay(() =>
                {
                    if (Game1.currentLocation != here || here.getCharacterFromName(name) is not { } who)
                        return;
                    if (Vector2.Distance(who.Tile, Game1.player.Tile) <= HearingTiles)
                        here.localSound(act.Drink ? "gulp" : "eat");
                    if (who.TilePoint != tile || who.isMoving())
                        return;
                    if (act.Last)
                        who.doEmote(32);
                    else if (ItemSprite(act.ItemId, who, HandOf(who), 3_600_000f, id) is { } back)
                    {
                        here.removeTemporarySpritesWithIDLocal(id);
                        here.temporarySprites.Add(back);
                    }
                }, 540);
                break;

            case ActGift:
                if (here.getCharacterFromName(act.Toward) is not { } receiver)
                    break;
                Vector2 start = HandOf(npc), end = receiver.Position + new Vector2(16f, -40f);
                if (ItemSprite(act.ItemId, receiver, start, 900f, id + 1) is { } present)
                {
                    present.motion = (end - start) / 54f;
                    present.yPeriodic = true;
                    present.yPeriodicRange = 10f;
                    present.yPeriodicLoopTime = 1800f;
                    present.layerDepth = 0.99f;
                    present.scale = 3f;
                    here.temporarySprites.Add(present);
                }
                if (near)
                    DelayedAction.playSoundAfterDelay("give_gift", 850, here);
                break;
        }
    }

    // ------------------------------------------------------------------ 4. birthdays among neighbours

    private static string GiftFor(NPC birthday, NPC giver)
    {
        var loved = new List<string>();
        try
        {
            if (Game1.NPCGiftTastes.TryGetValue(birthday.Name, out string? raw) && raw != null)
            {
                string[] fields = raw.Split('/');
                if (fields.Length > 1)
                {
                    foreach (string id in fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (!id.StartsWith('-') && ItemRegistry.GetData("(O)" + id) is { } data && !string.IsNullOrWhiteSpace(data.DisplayName))
                            loved.Add(data.QualifiedItemId);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _monitor?.LogOnce($"[TownLife] Could not read what '{birthday.Name}' loves: {ex.Message}", LogLevel.Trace);
        }
        return loved.Count == 0 ? "(O)220" : loved[StableHash(giver.Name) % loved.Count];
    }

    private static bool TryBirthday(GameLocation here)
    {
        NPC? today = ValleyBuddies.Utilities.Birthday.Today();
        if (today == null || here.getCharacterFromName(today.Name) is not { } birthday || !CanAct(birthday) || birthday.isMoving()
            || Vector2.Distance(birthday.Tile, Game1.player.Tile) > HearingTiles + 3f)
            return false;
        NPC? giver = null;
        foreach (NPC npc in here.characters)
        {
            if (npc != birthday && CanAct(npc) && !npc.isMoving() && !SaidToday.Contains("bday:" + npc.Name)
                && Vector2.Distance(npc.Tile, birthday.Tile) <= 4f && Vector2.Distance(npc.Tile, birthday.Tile) >= 0.9f)
            {
                giver = npc;
                break;
            }
        }
        if (giver == null)
            return false;

        SaidToday.Add("bday:" + giver.Name);
        _birthdays++;
        string gift = GiftFor(birthday, giver);
        TownLine wish = NewLine(here, giver, Pick("townlife.bday.wish", 4), 4200, 0, birthday);
        wish.Npc = birthday.Name;
        Emit(wish);
        Emit(new TownAct { Where = here.NameOrUniqueName, Npc = giver.Name, Toward = birthday.Name, ItemId = gift, Kind = ActGift, Delay = 900 });
        TownLine thanks = NewLine(here, birthday, Pick("townlife.bday.thanks", 4), 4200, 2700, giver);
        thanks.Npc = giver.Name;
        thanks.Item = gift;
        thanks.Emote = 20;
        Emit(thanks);
        return true;
    }

    // ------------------------------------------------------------------ 5. people notice the farmer (each player, about themselves)

    private static bool TryNotice(GameLocation here)
    {
        Farmer player = Game1.player;
        var kinds = new List<string>();
        if (player.Stamina < player.MaxStamina * 0.2f)
            kinds.Add("tired");
        if (player.health < player.maxHealth * 0.35f)
            kinds.Add("hurt");
        if (Game1.timeOfDay >= 2400)
            kinds.Add("late");
        if (here.IsOutdoors && Game1.IsRainingHere(here))
            kinds.Add("rain");
        if (player.ActiveObject != null)
            kinds.Add("item");
        kinds.RemoveAll(static kind => SaidToday.Contains("notice:" + kind));
        if (kinds.Count == 0)
            return false;

        string chosen = kinds[Game1.random.Next(kinds.Count)];
        foreach (NPC npc in here.characters)
        {
            if (!CanAct(npc) || npc.isMoving() || Vector2.Distance(npc.Tile, player.Tile) > 4.5f || player.getFriendshipHeartLevelForNPC(npc.Name) < 2
                || GrownChildRegistryService.Instance.TryGetProfile(npc.Name, out _))
                continue;
            var line = new TownLine { Where = here.NameOrUniqueName, Speaker = npc.Name, Farmer = player.Name, Duration = 4600 };
            if (chosen == "item")
            {
                if (player.ActiveObject is not { } held)
                    continue;
                int taste;
                try
                {
                    taste = npc.getGiftTasteForThisItem(held);
                }
                catch (Exception)
                {
                    continue;
                }
                if (taste != NPC.gift_taste_love)
                    continue;
                line.Item = held.QualifiedItemId;
            }
            line.Key = Pick($"townlife.notice.{chosen}", 3);
            npc.faceGeneralDirection(player.getStandingPosition());
            Show(line);
            SaidToday.Add("notice:" + chosen);
            _notices++;
            return true;
        }
        return false;
    }
}
