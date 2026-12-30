using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.GameData.Objects;
using StardewValley.GameData.Shops;
using StardewValley.Locations;
using StardewValley.Menus;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.Keepsakes;

/// <summary>
/// The companion's satchel. Whoever spends the day with the player carries a few things:
/// - a snack to share on the way (three treats with a real, modest bonus);
/// - a keepsake to give after a long day together, chosen by where the day was spent (twelve of them);
/// and the player can carry a few things of their own, bought at the general store:
/// - a whistle that calls the companions back to their side;
/// - five kits that start an activity together when used next to a companion;
/// - a memory tin that shows the keepsakes found so far, who gave each one and when.
///
/// Everything runs on the computer of the player who owns the companion and only touches that player's own inventory
/// and their own mod data, so it is the same alone, in split screen and online. No Harmony patch.
/// What happened today lives in memory only and is thrown away every morning and on the way back to the title.
/// </summary>
public static class KeepsakesModule
{
    private const string CollectionKey = "juxxan.valleybuddies/Keepsakes.Found";
    private const string MedalKey = "juxxan.valleybuddies/Keepsakes.Medal";
    public const string GiverKey = "juxxan.valleybuddies/Keepsakes.Giver";
    public const string MailId = "juxxan.valleybuddies_SatchelLetter";

    private const int MinutesForTreat = 60, MinutesForNightTreat = 120, MinutesForKeepsake = 180;
    private const float TogetherReach = 14f, HandReach = 6f, KitReach = 10f;
    private const double RepeatChance = .3, UseCooldownMs = 1200;

    /// <summary>What happened today between this player and each companion.</summary>
    private sealed class Outing
    {
        public readonly Dictionary<string, int> Minutes = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Dictionary<string, int>> Places = new(StringComparer.OrdinalIgnoreCase);
        public bool TreatShared, NightTreatShared, KeepsakeGiven, RepeatRolled, IsHintGiven;
        public double LastUseMs;
    }

    /// <summary>One line of the memory tin: who gave the keepsake and on which day of the save.</summary>
    public readonly record struct Found(string Giver, int Day);

    private static readonly PerScreen<Outing> Today = new(() => new Outing());
    private static readonly ValleyAgencyApi Api = new();
    private static IModHelper? _helper;
    private static IMonitor? _monitor;

    /// <summary>The minutes this player has walked with each companion today.</summary>
    internal static IReadOnlyDictionary<string, int> MinutesToday => Today.Value.Minutes;

    public static void Register(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
        helper.Events.Content.AssetRequested += OnAssetRequested;
        helper.Events.Content.LocaleChanged += (_, _) => helper.GameContent.InvalidateCache("Data/Mail");
        helper.Events.GameLoop.TimeChanged += OnTimeChanged;
        helper.Events.GameLoop.DayStarted += (_, _) => Today.Value = new Outing();
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => Today.ResetAllScreens();
        helper.Events.Input.ButtonPressed += OnButtonPressed;
        PhotoStudio.Register(helper, monitor);
        SlowJealousy.Register(helper, monitor);
        helper.ConsoleCommands.Add("vb_keepsake","Companion's satchel (testing). Usage: vb_keepsake give <key> | all | outing | tin | list", OnCommand);
    }

    // ------------------------------------------------------------------ data

    private static void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo("Data/Objects"))
        {
            e.Edit(asset => KeepsakeCatalog.AddObjects(asset.AsDictionary<string, ObjectData>().Data));
        }
        else if (e.NameWithoutLocale.IsEquivalentTo(KeepsakeCatalog.TextureName))
        {
            e.LoadFromModFile<Texture2D>(KeepsakeCatalog.TextureFile, AssetLoadPriority.Exclusive);
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Mail"))
        {
            // The shopkeeper's letter: what the satchel is, where the kits are sold, and a whistle as a present
            e.Edit(asset => asset.AsDictionary<string, string>().Data[MailId] =
                $"{I18n.Get("keepsake.mail.body")}%item id {KeepsakeCatalog.Whistle.QualifiedId} 1 %%[#]{I18n.Get("keepsake.mail.title")}");
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Shops"))
        {
            e.Edit(asset =>
            {
                if (!asset.AsDictionary<string, ShopData>().Data.TryGetValue(KeepsakeCatalog.ShopId, out ShopData? shop) || shop.Items == null)
                    return;
                foreach (KeepsakeEntry entry in KeepsakeCatalog.All)
                {
                    if (entry.ShopPrice > 0 && shop.Items.All(item => item.Id != entry.ItemId))
                        shop.Items.Add(new ShopItemData { Id = entry.ItemId, ItemId = entry.QualifiedId, Price = entry.ShopPrice, IgnoreShopPriceModifiers = true });
                }
            });
        }
    }

    // ------------------------------------------------------------------ the day together

    /// <summary>Every ten minutes of the game: count the time with each companion and, when the moment is right, share or give.</summary>
    private static void OnTimeChanged(object? sender, TimeChangedEventArgs e)
    {
        if (!Context.IsWorldReady || Game1.eventUp || Game1.player?.currentLocation == null)
            return;

        Farmer me = Game1.player;
        GameLocation place = me.currentLocation;
        Outing day = Today.Value;
        string tag = PlaceTag(place);
        NPC? nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (NPC npc in MyCompanionsHere(me, TogetherReach))
        {
            day.Minutes[npc.Name] = day.Minutes.GetValueOrDefault(npc.Name) + 10;
            if (!day.Places.TryGetValue(npc.Name, out Dictionary<string, int>? places))
                day.Places[npc.Name] = places = new Dictionary<string, int>(StringComparer.Ordinal);
            places[tag] = places.GetValueOrDefault(tag) + 10;

            float distance = Vector2.Distance(npc.Tile, me.Tile);
            if (distance < nearestDistance)
            {
                nearest = npc;
                nearestDistance = distance;
            }
        }

        AwardMedalIfDue(me);
        // After the first hour ever spent with a companion, the letter about the satchel arrives the next morning.
        if (nearest != null && day.Minutes.GetValueOrDefault(nearest.Name) >= MinutesForTreat && !me.hasOrWillReceiveMail(MailId))
            Game1.addMailForTomorrow(MailId);
        if (nearest == null || nearestDistance > HandReach || !ValleyBuddies.Utilities.Moment.IsFree || nearest.isMoving() && nearestDistance > 3f)
            return;
        // in the middle of a game, or with the last laugh still in the air, a gift can wait ten minutes
        if (Games.GameHost.IsOn || Games.Puppet.Rests(nearest.Name))
            return;

        int together = day.Minutes.GetValueOrDefault(nearest.Name);
        int time = Game1.timeOfDay;
        if (!day.TreatShared && together >= MinutesForTreat && time is >= 1100 and <= 1600)
        {
            day.TreatShared = true;
            bool cold = place.IsOutdoors && (place.IsWinterHere() || place.IsRainingHere());
            ShareTreat(me, nearest, KeepsakeCatalog.Get(cold ? "cocoa_flask" : "trail_mix"));
        }
        else if (!day.NightTreatShared && together >= MinutesForNightTreat && time >= 1900 && place.IsOutdoors)
        {
            day.NightTreatShared = true;
            ShareTreat(me, nearest, KeepsakeCatalog.Get("marshmallow"));
        }
        else if (!day.KeepsakeGiven && together >= MinutesForKeepsake && time >= 1400)
        {
            // One new keepsake a day at most. A day that brings nothing new stays open, so staying out after dark can
            // still leave the lantern; the repeat is rolled once and does not close the day.
            KeepsakeEntry? pick = PickKeepsake(me, day.Places[nearest.Name], out bool isNew, allowRepeat: !day.RepeatRolled);
            if (!isNew)
                day.RepeatRolled = true;
            else
                day.KeepsakeGiven = true;
            if (pick != null)
                GiveKeepsake(me, nearest, pick);
        }
    }

    /// <summary>The companions of this player who are here and within reach, nearest or not.</summary>
    internal static IEnumerable<NPC> MyCompanionsHere(Farmer me, float reach)
    {
        foreach (string name in Api.GetActiveCompanionNames())
        {
            if (Api.GetCompanionOwnerId(name) != me.UniqueMultiplayerID)
                continue;
            NPC? npc = Game1.getCharacterFromName(name, mustBeVillager: false);
            if (npc?.currentLocation != null && ReferenceEquals(npc.currentLocation, me.currentLocation) && Vector2.Distance(npc.Tile, me.Tile) <= reach)
                yield return npc;
        }
    }

    /// <summary>Which keepsake a place leaves. Places of other mods leave a postcard, whatever they are like.</summary>
    public static string PlaceTag(GameLocation place)
    {
        string name = place.Name ?? string.Empty;
        if (place is MineShaft or VolcanoDungeon)
            return "crystal_chip";
        if (name.Contains('_') || name.Contains('.'))
            return "postcard";
        if (place is Beach || name.StartsWith("Island", StringComparison.Ordinal))
            return "shell_necklace";
        if (place.IsOutdoors && place.IsWinterHere())
            return "pine_cone";
        if (place.IsOutdoors && Game1.timeOfDay >= 2000)
            return "firefly_jar";
        if (place.IsFarm || place.IsGreenhouse)
            return "clover_charm";
        return name switch
        {
            "Forest" or "Woods" => "pressed_flower",
            "Mountain" => "river_stone",
            "Railroad" or "Summit" => "feather",
            "BusStop" or "Backwoods" or "Desert" or "Tunnel" => "hand_map",
            "Town" => "bracelet",
            _ => place.IsOutdoors ? "bracelet" : "cap_medal",
        };
    }

    /// <summary>The keepsake of the place where most of the day went, if the tin does not have it yet; now and then, one it already has.</summary>
    private static KeepsakeEntry? PickKeepsake(Farmer me, Dictionary<string, int> places, out bool isNew, bool allowRepeat)
    {
        Dictionary<string, Found> found = ReadCollection(me);
        string? favourite = null;
        isNew = false;
        foreach (KeyValuePair<string, int> spent in places.OrderByDescending(pair => pair.Value))
        {
            favourite ??= spent.Key;
            if (!found.ContainsKey(spent.Key))
            {
                isNew = true;
                return KeepsakeCatalog.Get(spent.Key);
            }
        }

        return allowRepeat && favourite != null && Game1.random.NextDouble() < RepeatChance ? KeepsakeCatalog.Get(favourite) : null;
    }

    private static void ShareTreat(Farmer me, NPC npc, KeepsakeEntry treat)
    {
        Hand(me, npc, treat, I18n.Get($"keepsake.{treat.Key}.give.{1 + Game1.random.Next(2)}"));
        _monitor?.Log($"[Keepsakes] {npc.Name} shared {treat.Key} with {me.Name}", LogLevel.Trace);
    }

    private static void GiveKeepsake(Farmer me, NPC npc, KeepsakeEntry keepsake)
    {
        Dictionary<string, Found> found = ReadCollection(me);
        bool first = found.Count == 0;
        bool isNew = !found.ContainsKey(keepsake.Key);
        Hand(me, npc, keepsake, I18n.Get($"keepsake.{keepsake.Key}.give"));
        npc.doEmote(20);
        me.changeFriendship(15, npc);
        if (isNew)
        {
            found[keepsake.Key] = new Found(npc.Name, Game1.Date.TotalDays);
            WriteCollection(me, found);
        }

        if (first && !me.Items.ContainsId(KeepsakeCatalog.Tin.QualifiedId))
        {
            PutInInventory(me, ItemRegistry.Create(KeepsakeCatalog.Tin.QualifiedId));
            Game1.addHUDMessage(new HudNotice(I18n.Get("keepsake.hud.tin")) { noIcon = true });
        }

        _monitor?.Log($"[Keepsakes] {npc.Name} gave {keepsake.Key} to {me.Name} (new={isNew}, found={found.Count}/12)", LogLevel.Trace);
    }

    /// <summary>The companion turns to the player, says the line and the thing goes to the inventory, with the giver written on it.</summary>
    private static void Hand(Farmer me, NPC npc, KeepsakeEntry entry, string line)
    {
        Item item = ItemRegistry.Create(entry.QualifiedId);
        if (entry.Kind == KeepsakeKind.Keepsake && item is SObject thing)
        {
            thing.modData[GiverKey] = npc.Name;
            // The game writes the giver's name in the language of whoever looks at it. Names with spaces stay off the label.
            if (!npc.Name.Contains(' ') && !npc.Name.Contains(']'))
                thing.displayNameFormat = $"%DISPLAY_NAME - [CharacterName {npc.Name}]";
        }

        npc.faceGeneralDirection(me.getStandingPosition(), 0, opposite: false, useTileCalculations: false);
        Api.ShowCompanionBubble(npc, line, 4600);
        PutInInventory(me, item);
        Game1.playSound("give_gift");
        Game1.addHUDMessage(new HudNotice(I18n.Get("keepsake.hud.got", new { name = npc.displayName, item = KeepsakeCatalog.NameOf(entry) })) { noIcon = true });
    }

    private static void PutInInventory(Farmer me, Item item)
    {
        if (!me.addItemToInventoryBool(item))
            Game1.createItemDebris(item, me.getStandingPosition(), me.FacingDirection, me.currentLocation);
    }

    /// <summary>The twelfth keepsake brings a medal, once in a save.</summary>
    private static void AwardMedalIfDue(Farmer me)
    {
        if (me.modData.ContainsKey(MedalKey) || !ValleyBuddies.Utilities.Moment.IsFree || ReadCollection(me).Count < KeepsakeCatalog.Keepsakes().Count())
            return;
        me.modData[MedalKey] = "1";
        PutInInventory(me, ItemRegistry.Create(KeepsakeCatalog.Medal.QualifiedId));
        Game1.playSound("achievement");
        Game1.addHUDMessage(new HudNotice(I18n.Get("keepsake.hud.complete")) { noIcon = true });
    }

    // ------------------------------------------------------------------ the memory tin

    /// <summary>What the tin of this player holds: keepsake key -> who gave it and when. Kept in the player's own mod data.</summary>
    public static Dictionary<string, Found> ReadCollection(Farmer me)
    {
        var found = new Dictionary<string, Found>(StringComparer.Ordinal);
        if (!me.modData.TryGetValue(CollectionKey, out string? raw) || string.IsNullOrWhiteSpace(raw))
            return found;
        foreach (string part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = part.IndexOf('='), at = part.LastIndexOf('@');
            if (equals <= 0 || at <= equals)
                continue;
            int.TryParse(part[(at + 1)..], out int day);
            found[part[..equals]] = new Found(part[(equals + 1)..at], day);
        }

        return found;
    }

    private static void WriteCollection(Farmer me, Dictionary<string, Found> found)
    {
        me.modData[CollectionKey] = string.Join(";", found.Select(pair => $"{pair.Key}={pair.Value.Giver}@{pair.Value.Day}"));
    }

    // ------------------------------------------------------------------ things the player uses

    /// <summary>The whistle, the tin and the kits are used with the tool button while held. No patch: the button is read here.</summary>
    private static void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
    {
        if (!ValleyBuddies.Utilities.Moment.IsFree || !e.Button.IsUseToolButton() || _helper == null || PhotoStudio.Busy)
            return;
        Farmer me = Game1.player;
        KeepsakeEntry? held = KeepsakeCatalog.Of(me.ActiveObject);
        if (held == null || held.Kind is not (KeepsakeKind.Tool or KeepsakeKind.Kit) || ClickIsOnTheHud(e.Button))
            return;

        Outing day = Today.Value;
        if (PhoneScreen.IsTap(e.Button) && !PhoneScreen.IsOnFarmer(e))
        {
            // on a phone every tap to walk is also the tool button: with this in the hand nobody could take a step
            if (!day.IsHintGiven)
                Game1.addHUDMessage(new HudNotice(I18n.Get("keepsake.phone.hint"), HUDMessage.newQuest_type));
            day.IsHintGiven = true;
            return;
        }
        _helper.Input.Suppress(e.Button);
        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        if (now - day.LastUseMs < UseCooldownMs)
            return;
        day.LastUseMs = now;

        if (held.Key == "memory_tin")
            Game1.activeClickableMenu = new KeepsakeTinMenu(me);
        else if (held.Key == "whistle")
            BlowWhistle(me);
        else if (held.Starts is JobKind activity)
            UseKit(me, held, activity);
    }

    /// <summary>A click on the toolbar or on another button of the screen is not a use of the thing in hand.</summary>
    private static bool ClickIsOnTheHud(SButton button)
    {
        if (button != SButton.MouseLeft)
            return false;
        int x = Game1.getMouseX(ui_scale: true), y = Game1.getMouseY(ui_scale: true);
        foreach (IClickableMenu menu in Game1.onScreenMenus)
        {
            if (menu != null && menu.isWithinBounds(x, y))
                return true;
        }

        return false;
    }

    private static void BlowWhistle(Farmer me)
    {
        Game1.playSound("whistle");
        me.doEmote(56);
        int called = 0;
        foreach (string name in Api.GetActiveCompanionNames())
        {
            if (Api.GetCompanionOwnerId(name) == me.UniqueMultiplayerID && Api.TryEnqueueBuiltInJob(name, nameof(JobKind.ComeHere), me))
                called++;
        }

        if (called == 0)
            Game1.addHUDMessage(new HudNotice(I18n.Get("keepsake.hud.alone")) { noIcon = true });
    }

    private static void UseKit(Farmer me, KeepsakeEntry kit, JobKind activity)
    {
        NPC? nearest = MyCompanionsHere(me, KitReach).OrderBy(npc => Vector2.Distance(npc.Tile, me.Tile)).FirstOrDefault();
        // The camera alone opens the album; with company it is a posed photo that leaves a frame for the wall.
        if (activity == JobKind.TakePhoto && (nearest == null ? PhotoStudio.OpenAlbum() : PhotoStudio.Shoot(me, nearest)))
            return;

        if (nearest == null)
        {
            Game1.playSound("cancel");
            Game1.addHUDMessage(new HudNotice(I18n.Get("keepsake.hud.alone")) { noIcon = true });
            return;
        }

        if (activity == JobKind.Stargaze && (Game1.timeOfDay < 1800 || !me.currentLocation.IsOutdoors))
        {
            Game1.playSound("cancel");
            Game1.addHUDMessage(new HudNotice(I18n.Get("keepsake.hud.stars")) { noIcon = true });
            return;
        }

        if (Api.TryEnqueueBuiltInJob(nearest.Name, activity.ToString(), me))
        {
            Game1.playSound("shwip");
            _monitor?.Log($"[Keepsakes] {me.Name} used {kit.Key} with {nearest.Name}", LogLevel.Trace);
        }
        else
        {
            Game1.playSound("cancel");
        }
    }

    // ------------------------------------------------------------------ testing

    private static void OnCommand(string command, string[] args)
    {
        if (!Context.IsWorldReady)
        {
            _monitor?.Log("Load a save first.", LogLevel.Info);
            return;
        }

        Farmer me = Game1.player;
        switch (args.Length > 0 ? args[0].ToLowerInvariant() : "list")
        {
            case "give" when args.Length > 1 && KeepsakeCatalog.All.Any(entry => entry.Key == args[1]):
                PutInInventory(me, ItemRegistry.Create(KeepsakeCatalog.Get(args[1]).QualifiedId));
                break;
            case "all":
                foreach (KeepsakeEntry entry in KeepsakeCatalog.All)
                    PutInInventory(me, ItemRegistry.Create(entry.QualifiedId));
                break;
            case "outing":
                // As if the whole day had gone by here with whoever is at the player's side: the next ten minutes give the keepsake.
                foreach (NPC npc in MyCompanionsHere(me, TogetherReach))
                {
                    Today.Value.Minutes[npc.Name] = MinutesForKeepsake;
                    Today.Value.Places[npc.Name] = new Dictionary<string, int>(StringComparer.Ordinal) { [PlaceTag(me.currentLocation)] = MinutesForKeepsake };
                    _monitor?.Log($"{npc.Name}: a full day together in '{PlaceTag(me.currentLocation)}'.", LogLevel.Info);
                }
                Today.Value.KeepsakeGiven = false;
                Today.Value.RepeatRolled = false;
                break;
            case "tin":
                Game1.activeClickableMenu = new KeepsakeTinMenu(me);
                break;
            default:
                Dictionary<string, Found> found = ReadCollection(me);
                foreach (KeepsakeEntry entry in KeepsakeCatalog.All)
                    _monitor?.Log($"{entry.Key,-16} {entry.Kind,-9} {(found.TryGetValue(entry.Key, out Found from) ? $"from {from.Giver}, day {from.Day}" : "")}", LogLevel.Info);
                break;
        }
    }
}
