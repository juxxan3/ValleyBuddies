using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.GameData.Characters;
using StardewValley.ItemTypeDefinitions;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// How a finished piece reaches whoever asked for it. By post, their letter comes the next morning with the gold and
/// something of theirs; in person they pay on the spot and put it on, and the letter comes all the same. Some days later,
/// when you meet, they tell you how it went.
/// </summary>
internal static class OrderPost
{
    private const string MailKey = "juxxan.valleybuddies/OrdersMail", TalkKey = "juxxan.valleybuddies/OrdersTalk", IdStart = "VBO.";
    private const string LetterAsset = "Mods/juxxan.valleybuddies/OrderLetter", LetterFile = "assets/workshop/orders_letter.png";

    /// <summary>Letters that can still be read again in the collection.</summary>
    private const int MostLetters = 12;

    /// <summary>The last of the papers has no stamp.</summary>
    private const int PlainPaper = 3;

    /// <summary>What it does for a friendship, in the hand and by post. A masterpiece counts half as much again.</summary>
    private const int InHand = 150, ByMail = 80;

    private const int Every = 60, LookEvery = 120;
    private const float Arm = 2.3f, Sight = 6.5f, Earshot = 5f;
    private const double ThinkAgainMs = 25000, InsistMs = 4500;

    /// <summary>A little note with a heart: there is something new on the board.</summary>
    internal static readonly Rectangle AlertPiece = new(1, 343, 14, 15);

    private sealed class Around
    {
        internal readonly List<Vector2> Benches = new();
        internal bool HasNews;
        internal readonly Dictionary<string, Item> Ready = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, double> Thought = new(StringComparer.Ordinal);
        internal (string Who, Item Piece, double When)? Told;
        internal ulong ClickedAt = ulong.MaxValue;
    }

    private static readonly PerScreen<Around> Here = new(static () => new Around());
    private static IModHelper _helper = null!;

    /// <summary>Whether the click of this very moment has already been used to hand something over.</summary>
    internal static bool HasTakenClick => Here.Value.ClickedAt == ModEntry.CurrentTick;

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static void Initialize(IModHelper helper)
    {
        _helper = helper;
        helper.Events.Content.AssetRequested += OnAssetRequested;
        // the letters of another farm may still be in memory
        helper.Events.GameLoop.SaveLoaded += static (_, _) => Renew();
    }

    /// <summary>The game asks for its letters again. In every language but English they are kept under a name of their own, which the plain name does not reach.</summary>
    private static void Renew() => _helper.GameContent.InvalidateCache(static asset => asset.NameWithoutLocale.IsEquivalentTo("Data/mail"));

    // ------------------------------------------------------------------ giving it
    /// <summary>One of them, even if there are several together.</summary>
    private static Item? TakeOne(Item piece)
    {
        if (!Game1.player.Items.Contains(piece))
            return null;
        if (piece.Stack <= 1)
        {
            Game1.player.removeItemFromInventory(piece);
            return piece;
        }
        Item one = piece.getOne();
        piece.Stack--;
        return one;
    }

    /// <summary>In a parcel, to the letterbox. Everything is settled now; what is seen afterwards is only seen.</summary>
    internal static bool Send(Order order, Item piece)
    {
        if (!OrderBook.TryJudge(order, piece, out CraftDesign design, out Fitness fit) || !fit.IsGood || TakeOne(piece) is not { } gone)
            return false;
        bool isMaster = design.Quality == CraftDesign.MasterQuality;
        int tomorrow = OrderBook.Today + 1;
        OrderBook.Close(order, gone.ItemId);
        if (CanWear(order.Who, gone))
            Closets.Give(order.Who, gone, tomorrow);
        Befriend(order.Who, isMaster ? ByMail * 3 / 2 : ByMail);
        Write(order, OrderBook.PayFor(order, design), isMaster, hasGift: true);
        RememberToTalk(order, tomorrow);
        return true;
    }

    /// <summary>
    /// The piece is in the hand, and whoever asked for it is right there. Returns whether the click was for that. If it is not
    /// what they wanted they say why, and a second click in a row is an ordinary gift, as always.
    /// </summary>
    internal static bool TryHandOver(Vector2 world, Vector2 grabTile)
    {
        Farmer me = Game1.player;
        if (OrderBook.Notes.Count == 0 || me.CurrentItem is not { } piece || !piece.ItemId.StartsWith(CraftRegistry.IdPrefix, StringComparison.Ordinal) || WhoIsAt(world, grabTile) is not { } who)
            return false;
        Order? order = OrderBook.Notes.FirstOrDefault(order => order.Who == who.Name && OrderBook.TryJudge(order, piece, out _, out _));
        if (order == null || !OrderBook.TryJudge(order, piece, out CraftDesign design, out Fitness fit))
            return false;

        Around here = Here.Value;
        if (!fit.IsGood)
        {
            if (here.Told is { } told && told.Who == who.Name && ReferenceEquals(told.Piece, piece) && Now - told.When < InsistMs)
                return false;
            here.Told = (who.Name, piece, Now);
            here.ClickedAt = ModEntry.CurrentTick;
            who.faceTowardFarmerForPeriod(3000, 4, faceAway: false, me);
            ModEntry.ConversationBridge.ShowCompanionBubble(who, order.Missing(fit), 4200);
            return true;
        }

        if (TakeOne(piece) is not { } gone)
            return false;
        here.ClickedAt = ModEntry.CurrentTick;
        int gold = OrderBook.PayFor(order, design);
        bool isMaster = design.Quality == CraftDesign.MasterQuality, isWorn = CanWear(who.Name, gone);
        OrderBook.Close(order, gone.ItemId);
        me.Money += gold;
        Item? gift = GiftOf(who.Name);
        string giftName = gift == null ? string.Empty : gift.Stack > 1 ? gift.DisplayName + " x" + gift.Stack.ToString(CultureInfo.InvariantCulture) : gift.DisplayName;
        if (gift != null)
            NpcActionExecutor.GiveItemToFarmerDirectly(me, gift);
        Befriend(who.Name, isMaster ? InHand * 3 / 2 : InHand);
        if (isWorn)
            Closets.Give(who.Name, gone, OrderBook.Today);
        Write(order, 0, isMaster, hasGift: false);
        RememberToTalk(order, OrderBook.Today);
        here.Ready.Remove(who.Name);
        CloudThought.Let(who.Name);
        Celebrate(who, gone, isWorn, gold, giftName);
        return true;
    }

    /// <summary>It flies from your hands to theirs, they put it on, and they say what they feel.</summary>
    private static void Celebrate(NPC who, Item piece, bool isWorn, int gold, string gift)
    {
        Farmer me = Game1.player;
        GameLocation place = me.currentLocation;
        PostDialogueInviteMonitor.SuppressCurrentInteraction(who.Name);
        me.faceGeneralDirection(who.getStandingPosition());
        me.freezePause = Math.Max(me.freezePause, 900);
        who.faceTowardFarmerForPeriod(5000, 4, faceAway: false, me);
        ParsedItemData data = ItemRegistry.GetDataOrErrorItem(piece.QualifiedItemId);
        Vector2 hands = me.getStandingPosition() + new Vector2(0f, -72f), to = who.getStandingPosition() + new Vector2(0f, -44f);
        LittleThings.Toss(place, data.TextureName, data.GetSourceRect(), hands, to, 26, 56f, 4f, new Color(255, 226, 130));
        Game1.playSound("throw");
        DelayedAction.functionAfterDelay(() =>
        {
            if (isWorn)
                Closets.WearNow(who.Name, piece);
            LittleThings.Sparkles(place, to, 9, new Color(255, 232, 150));
            LittleThings.Hearts(place, to + new Vector2(0f, -40f), 5);
            who.jumpWithoutSound(5f);
            Game1.playSound("give_gift");
        }, 440);
        DelayedAction.functionAfterDelay(() =>
        {
            string own = "order.hand." + who.Name, words = I18n.Has(own) ? I18n.Get(own) : I18n.Get("order.hand." + (1 + Game1.random.Next(3)));
            PortraitDialogueHelper.ShowPortraitDialogue(who, words, "$h", () =>
            {
                Notice(I18n.Get("order.gold", new { name = who.displayName, gold }));
                if (gift.Length > 0)
                    Notice(I18n.Get("order.gift", new { item = gift }));
            });
        }, 1050);

        static void Notice(string text) => Game1.addHUDMessage(new HudNotice(text) { noIcon = true });
    }

    private static Item? GiftOf(string who) => OrderWishes.Gifts.TryGetValue(who, out (string Id, int Count) gift) ? ItemRegistry.Create(gift.Id, gift.Count) : null;

    private static bool CanWear(string who, Item piece)
        => Garments.SlotOf(piece) is { } slot && WardrobeModule.CanWear(who, out bool onlyHats) && (!onlyHats || slot == WearSlot.Hat);

    /// <summary>A guest does not always have the neighbour at hand, but their friendship is always written on themselves.</summary>
    private static void Befriend(string who, int points)
    {
        Farmer me = Game1.player;
        if (Game1.getCharacterFromName(who) is { } person)
        {
            me.changeFriendship(points, person);
            return;
        }
        if (!me.friendshipData.TryGetValue(who, out Friendship friendship))
            return;
        bool isFriendOnly = NPC.TryGetData(who, out CharacterData data) && data.CanBeRomanced && !friendship.IsDating() && !friendship.IsMarried() && !friendship.IsEngaged();
        friendship.Points = Math.Max(friendship.Points, Math.Min(friendship.Points + points, isFriendOnly ? 2249 : 2749));
    }

    /// <summary>The neighbour under the cursor or right in front, near enough to put something in their hands.</summary>
    private static NPC? WhoIsAt(Vector2 world, Vector2 grabTile)
    {
        Farmer me = Game1.player;
        NPC? ahead = null;
        foreach (NPC who in me.currentLocation.characters)
        {
            if (!who.IsVillager || who.IsInvisible || who.isSleeping.Value || Vector2.Distance(who.Tile, me.Tile) > Arm)
                continue;
            if (DevicePieces.WasMouseVisible && TogetherModule.IsOn(who.Position, world))
                return who;
            if (who.Tile == grabTile || who.Tile + new Vector2(0f, -1f) == grabTile)
                ahead = who;
        }
        return ahead;
    }

    // ------------------------------------------------------------------ their letters
    private static string ReadMail(Farmer farmer) => farmer.modData.TryGetValue(MailKey, out string? text) ? text : string.Empty;

    /// <summary>The letter of tomorrow. It is written again in the language of the moment every time the game asks for it.</summary>
    private static void Write(Order order, int gold, bool isMaster, bool hasGift)
    {
        Farmer me = Game1.player;
        List<string> letters = ReadMail(me).Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
        string start = $"{IdStart}{OrderBook.Today.ToString(CultureInfo.InvariantCulture)}.", end = "." + me.UniqueMultiplayerID.ToString(CultureInfo.InvariantCulture);
        int number = 1;
        while (letters.Exists(letter => letter.StartsWith(start + number + end + "~", StringComparison.Ordinal)))
            number++;
        string id = start + number + end;
        letters.Add(string.Join('~', id, gold.ToString(CultureInfo.InvariantCulture), (isMaster ? 1 : 0) + (hasGift && OrderWishes.Gifts.ContainsKey(order.Who) ? 2 : 0), order.Write()));
        for (int i = 0; letters.Count > MostLetters && i < letters.Count - 1;)
        {
            // what has not been read yet is never thrown away
            string old = letters[i][..letters[i].IndexOf('~')];
            if (me.mailbox.Contains(old) || me.mailForTomorrow.Contains(old))
                i++;
            else
                letters.RemoveAt(i);
        }
        me.modData[MailKey] = string.Join(';', letters);
        me.mailForTomorrow.Add(id);
        Renew();
    }

    private static void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo(LetterAsset))
        {
            e.LoadFromModFile<Texture2D>(LetterFile, AssetLoadPriority.Exclusive);
            return;
        }
        if (!e.NameWithoutLocale.IsEquivalentTo("Data/mail") || Game1.player == null || !Context.IsWorldReady && Game1.gameMode != Game1.loadingMode)
            return;
        e.Edit(static asset =>
        {
            IDictionary<string, string> mail = asset.AsDictionary<string, string>().Data;
            foreach (Farmer farmer in Game1.getAllFarmers())
            {
                foreach (string letter in ReadMail(farmer).Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] parts = letter.Split('~', 4);
                    if (parts.Length == 4 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int gold) && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int what) && Order.Read(parts[3]) is { } order)
                        mail[parts[0]] = Compose(order, gold, (what & 1) != 0, (what & 2) != 0);
                }
            }
        });
    }

    /// <summary>
    /// Your name, their words, theirs and, inside, what they send. The first lines are short on purpose: the paper has its
    /// stamp at their right. The game writes the name of whoever reads it where the sign is.
    /// </summary>
    private static string Compose(Order order, int gold, bool isMaster, bool hasGift)
    {
        string gap = LocalizedContentManager.CurrentLanguageLatin ? "^^" : "^^^";       // the lines of the other alphabets are lower
        string text = I18n.Get("order.mail.to", new { name = "@" }) + gap + order.Thanks;
        if (isMaster)
            text += " " + order.MasterLine;
        text += $"^^   - {order.Name}";
        if (gold > 0)
            text += "^^" + I18n.Get(hasGift ? "order.mail.gift" : "order.mail.gold", new { gold });
        // one that goes on overleaf is written on the paper without a stamp, which would be in the way there
        int room = 720 - 128 - (hasGift ? 32 : 0);
        bool goesOn = SpriteText.getStringBrokenIntoSectionsOfHeight(text.Replace("@", Game1.player.Name), 1280 - 64, room).Count > 1;
        int paper = goesOn ? PlainPaper : order.Paper;
        if (gold > 0)
            text += $"%action AddMoney {gold.ToString(CultureInfo.InvariantCulture)}%%";
        if (hasGift && OrderWishes.Gifts.TryGetValue(order.Who, out (string Id, int Count) gift))
            text += $"%item id {gift.Id} {gift.Count.ToString(CultureInfo.InvariantCulture)} %%";
        return $"[letterbg {LetterAsset} {paper}]{text}[#]{I18n.Get("order.mail.title", new { name = order.Name })}";
    }

    // ------------------------------------------------------------------ some days later
    /// <summary>They will have something to tell, three to five days after it has been with them.</summary>
    private static void RememberToTalk(Order order, int from)
    {
        string entry = (from + 3 + order.Look % 3).ToString(CultureInfo.InvariantCulture) + "~" + order.Write(), all = OrderBook.Read(TalkKey);
        OrderBook.Write(TalkKey, all.Length > 0 ? all + ";" + entry : entry);
    }

    private static void TellHowItWent(GameLocation place)
    {
        string all = OrderBook.Read(TalkKey);
        if (all.Length == 0)
            return;
        string[] entries = all.Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (string entry in entries)
        {
            int at = entry.IndexOf('~');
            if (at <= 0 || !int.TryParse(entry[..at], NumberStyles.Integer, CultureInfo.InvariantCulture, out int day) || Order.Read(entry[(at + 1)..]) is not { } order)
            {
                Drop(entry);
                return;
            }
            if (day > OrderBook.Today)
                continue;
            if (FindNear(place, order.Who, Earshot) is not { } who || who.IsEmoting || BubbleBreathingDirector.HasActiveBubble(who))
                continue;
            Drop(entry);
            who.faceTowardFarmerForPeriod(3600, 5, faceAway: false, Game1.player);
            ModEntry.ConversationBridge.ShowCompanionBubble(who, order.Later, 6200);
            return;
        }

        void Drop(string entry) => OrderBook.Write(TalkKey, string.Join(';', entries.Where(other => other != entry)));
    }

    private static NPC? FindNear(GameLocation place, string name, float far)
    {
        foreach (NPC who in place.characters)
        {
            if (who.Name == name && !who.IsInvisible && !who.isSleeping.Value && Vector2.Distance(who.Tile, Game1.player.Tile) <= far)
                return who;
        }
        return null;
    }

    // ------------------------------------------------------------------ around the player
    internal static void Tick(uint ticks)
    {
        if (ticks % Every != 0 || Game1.currentLocation is not { } place)
            return;
        Around here = Here.Value;
        IReadOnlyList<Order> notes = OrderBook.Notes;
        here.HasNews = OrderBook.HasNews;
        here.Benches.Clear();
        if (here.HasNews)
        {
            foreach (KeyValuePair<Vector2, StardewValley.Object> thing in place.objects.Pairs)
            {
                if (thing.Value.QualifiedItemId == "(BC)" + CraftsModule.BenchId)
                    here.Benches.Add(thing.Key);
            }
        }
        if (!ValleyBuddies.Utilities.Moment.IsFree || Game1.eventUp || Game1.isFestival())
            return;
        if (ticks % LookEvery == 0)
        {
            here.Ready.Clear();
            foreach (Order order in notes)
            {
                if (OrderBook.Fitting(order) is { Count: > 0 } pieces)
                    here.Ready[order.Who] = pieces[0];
            }
        }
        foreach ((string name, Item piece) in here.Ready)
        {
            // they see that you bring it
            if (here.Thought.TryGetValue(name, out double last) && Now - last < ThinkAgainMs || FindNear(place, name, Sight) is not { } who || CloudThought.IsThinking(name) || BubbleBreathingDirector.HasActiveBubble(who))
                continue;
            here.Thought[name] = Now;
            CloudThought.Show(who, piece.QualifiedItemId, 4200, CloudMood.Love);
        }
        TellHowItWent(place);
    }

    /// <summary>A note with a heart floats over the bench of the workshop while there is something new on the board.</summary>
    internal static void DrawAlert(SpriteBatch b)
    {
        Around here = Here.Value;
        if (!here.HasNews || here.Benches.Count == 0 || Game1.eventUp)
            return;
        double now = Now;
        foreach (Vector2 bench in here.Benches)
        {
            if (!Utility.isOnScreen(bench * 64f, 128))
                continue;
            Vector2 at = Game1.GlobalToLocal(Game1.viewport, bench * 64f + new Vector2(32f, -104f + MathF.Round(MathF.Sin((float)now * 0.0032f) * 5f)));
            float turn = MathF.Sin((float)now * 0.0021f) * 0.09f;
            b.Draw(WardrobeModule.Art(OrderBoard.BitsAsset), at + new Vector2(4f, 6f), AlertPiece, Color.Black * 0.22f, turn, new Vector2(7f, 7.5f), 4f, SpriteEffects.None, 1f);
            b.Draw(WardrobeModule.Art(OrderBoard.BitsAsset), at, AlertPiece, Color.White, turn, new Vector2(7f, 7.5f), 4f, SpriteEffects.None, 1f);
        }
    }

    internal static void Forget() => Here.ResetAllScreens();

    /// <summary>For whoever tests it: nobody has written or has anything to tell.</summary>
    internal static void Wipe()
    {
        Game1.player.modData.Remove(MailKey);
        Game1.player.modData.Remove(TalkKey);
        Forget();
        Renew();
    }
}
