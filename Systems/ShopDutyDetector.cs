using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.GameData.Characters;
using StardewValley.GameData.Shops;
using StardewValley.Locations;
using ValleyBuddies.Config;

namespace ValleyBuddies.Systems;

public static class ShopDutyDetector
{
    private static IMonitor? _monitor;
    private static Dictionary<string, ShopData>? _cachedShops;
    private static readonly HashSet<string> _knownShopOwners = new(StringComparer.OrdinalIgnoreCase);

    public static void Initialize(IModHelper helper, IMonitor monitor)
    {
        _monitor = monitor;
        LoadShops(helper);
    }

    public static void LoadShops(IModHelper helper)
    {
        try
        {
            _cachedShops = helper.GameContent.Load<Dictionary<string, ShopData>>("Data/Shops");
            _knownShopOwners.Clear();

            if (_cachedShops != null)
            {
                foreach (var shopKvp in _cachedShops)
                {
                    // v13.2.0 a stall at a festival is not a job: with it, almost everybody in the valley counted as a shopkeeper
                    var shop = shopKvp.Key.Contains("Festival", StringComparison.OrdinalIgnoreCase) ? null : shopKvp.Value;
                    if (shop?.Owners != null)
                    {
                        foreach (var owner in shop.Owners)
                        {
                            if (!string.IsNullOrWhiteSpace(owner?.Name))
                            {
                                _knownShopOwners.Add(owner.Name.Trim());
                            }
                        }
                    }
                }
            }
            _monitor?.Log($"[ShopDutyDetector] Data/Shops loaded: {_cachedShops?.Count ?? 0} shops and {_knownShopOwners.Count} owners.", LogLevel.Trace);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[ShopDutyDetector] Error al cargar Data/Shops: {ex.Message}", LogLevel.Warn);
            _cachedShops = null;
        }
    }

    public static void OnAssetsInvalidated(AssetsInvalidatedEventArgs e, IModHelper helper)
    {
        if (e.NamesWithoutLocale.Any(name => name.IsEquivalentTo("Data/Shops")))
        {
            _monitor?.Log("[ShopDutyDetector] Data/Shops changed. Reading the shops again.", LogLevel.Trace);
            LoadShops(helper);
        }
    }

    public static void ClearCache()
    {
        _cachedShops = null;
        _knownShopOwners.Clear();
        _monitor?.Log("[ShopDutyDetector] Shops forgotten.", LogLevel.Trace);
    }

    /// <summary>
    /// Returns true if an NPC owns/staffs a valley shop, clinic, saloon, or work shift
    /// (Vanilla or any modded Data/Shops owner) so married grown-child partners with town duties
    /// can attend their shift briefly on sunny weekdays without breaking shops.
    /// </summary>
    public static bool HasValleyShopOrWorkDuty(NPC? npc) => HasValleyShopOrWorkDuty(npc?.Name);

    /// <summary>v13.2.0 The same by name, which is all that the other players know about somebody who is far away.</summary>
    public static bool HasValleyShopOrWorkDuty(string? who)
    {
        if (string.IsNullOrWhiteSpace(who))
            return false;

        string name = who.Trim();
        if (_knownShopOwners.Contains(name))
            return true;

        return name.ToLowerInvariant() switch
        {
            "pierre" or "robin" or "clint" or "marnie" or "willy" or "gus"
                or "harvey" or "sandy" or "krobus" or "dwarf"
                or "maru" or "emily" or "shane" or "sam" or "penny" => true,
            _ => false
        };
    }

    /// <summary>
    /// v9.3.11: true only when the NPC's own valley shop really opens today (vanilla weekly closures and festivals):
    /// Pierre closed on Wednesday until the Community Center is restored, Robin closed on Tuesday, Marnie closed on
    /// Monday and Tuesday, Clint closed on Friday once the Community Center is restored; every shop is closed on
    /// festival days. Other or modded owners follow their own <c>Data/Shops</c> listing (treated as open).
    /// </summary>
    public static bool IsValleyShopOpenToday(NPC? npc) => IsValleyShopOpenToday(npc?.Name);

    public static bool IsValleyShopOpenToday(string? who)
    {
        if (string.IsNullOrWhiteSpace(who) || !HasValleyShopOrWorkDuty(who))
            return false;
        if (Utility.isFestivalDay(Game1.dayOfMonth, Game1.season))
            return false;

        int dow = Game1.dayOfMonth % 7; // 0=Sun, 1=Mon, 2=Tue, 3=Wed, 4=Thu, 5=Fri, 6=Sat
        bool ccDone = Game1.MasterPlayer?.mailReceived?.Contains("ccIsComplete") == true;
        return who.Trim().ToLowerInvariant() switch
        {
            "pierre" => dow != 3 || ccDone,
            "robin" => dow != 2,
            "marnie" => dow is not (1 or 2),
            "clint" => dow != 5 || !ccDone,
            _ => true
        };
    }

    public static bool IsShopkeeperOnDuty(NPC npc, GameLocation? location)
    {
        if (npc == null) return false;
        var loc = location ?? npc.currentLocation;
        int time = Game1.timeOfDay;
        string name = npc.Name;
        string locName = loc?.Name ?? string.Empty;

        // Specific vanilla shopkeeper schedule & location checks
        switch (name.ToLowerInvariant())
        {
            case "pierre":
                return locName.Equals("SeedShop", StringComparison.OrdinalIgnoreCase) && time >= 900 && time < 1700;
            case "robin":
                return locName.Equals("ScienceHouse", StringComparison.OrdinalIgnoreCase) && time >= 900 && time < 1700;
            case "clint":
                return locName.Contains("Blacksmith", StringComparison.OrdinalIgnoreCase) && time >= 900 && time < 1600;
            case "marnie":
                return locName.Equals("AnimalShop", StringComparison.OrdinalIgnoreCase) && time >= 900 && time < 1600;
            case "willy":
                return locName.Equals("FishShop", StringComparison.OrdinalIgnoreCase) && time >= 900 && time < 1700;
            case "gus":
                return locName.Equals("Saloon", StringComparison.OrdinalIgnoreCase) && time >= 1200 && time <= 2400;
            case "harvey":
                return locName.Equals("Hospital", StringComparison.OrdinalIgnoreCase) && time >= 900 && time < 1500;
            case "sandy":
                return locName.Contains("Sandy", StringComparison.OrdinalIgnoreCase) || locName.Contains("Oasis", StringComparison.OrdinalIgnoreCase);
            case "krobus":
                return locName.Equals("Sewer", StringComparison.OrdinalIgnoreCase);
            case "dwarf":
                return locName.Contains("Mine", StringComparison.OrdinalIgnoreCase) || locName.Contains("Volcano", StringComparison.OrdinalIgnoreCase);
        }

        // Generic / Modded shopkeepers via Data/Shops cache: only on duty indoors (not outdoors/FarmHouse/Cabin)
        if (loc == null || loc.IsOutdoors || loc is FarmHouse || locName.Contains("Cabin", StringComparison.OrdinalIgnoreCase))
            return false;

        if (_cachedShops != null && _knownShopOwners.Contains(name))
        {
            foreach (var shop in _cachedShops.Values)
            {
                if (shop?.Owners == null) continue;
                foreach (var owner in shop.Owners)
                {
                    if (owner == null || !string.Equals(owner.Name, name, StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool condOk = string.IsNullOrWhiteSpace(owner.Condition)
                        || GameStateQuery.CheckConditions(owner.Condition, loc, player: Game1.player);
                    if (!condOk)
                        continue;

                    if (!string.IsNullOrWhiteSpace(owner.ClosedMessage))
                        break;

                    return true;
                }
            }
        }

        return false;
    }

    public static bool IsDirectClickShopkeeperOnDuty(NPC npc, GameLocation? location)
    {
        if (npc == null) return false;
        var loc = location ?? npc.currentLocation;
        string locName = loc?.Name ?? string.Empty;
        string name = npc.Name;

        if (string.Equals(name, "krobus", StringComparison.OrdinalIgnoreCase))
        {
            if (locName.Equals("Sewer", StringComparison.OrdinalIgnoreCase)) return true;
        }

        if (string.Equals(name, "dwarf", StringComparison.OrdinalIgnoreCase))
        {
            if (locName.Contains("Mine", StringComparison.OrdinalIgnoreCase) || locName.Contains("Volcano", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static bool IsNpcEligibleForOfflineRecruitment(NPC? npc, ActionsConfig config)
    {
        if (npc == null) return false;

        // Discard custom creatures / companions inheriting from NPC (e.g. CustomCompanions)
        if (npc.GetType() != typeof(NPC))
            return false;

        // Villager must be social
        if (!npc.IsVillager || !npc.CanSocialize)
            return false;

        // Safe CharacterData inspection
        var data = npc.GetData();
        if (data != null)
        {
            if (data.Age == NpcAge.Child && !config.AllowRecruitingChildren)
                return false;
        }

        // Excluded NPC names check (comma-separated, OrdinalIgnoreCase, Trimmed)
        if (!string.IsNullOrWhiteSpace(config.ExcludedNpcNames))
        {
            string[] excluded = config.ExcludedNpcNames.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string ex in excluded)
            {
                if (string.Equals(ex.Trim(), npc.Name, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
        }

        // Hard global context blocks
        if (Game1.eventUp || Game1.CurrentEvent != null)
            return false;

        if (Game1.isFestival())
            return false;

        if (npc.currentLocation is MovieTheater)
            return false;

        if (npc.isSleeping.Value)
            return false;

        return true;
    }

    public static void CheckCoexistenceWarnings(IModHelper helper, IMonitor monitor)
    {
        try
        {
            var loadedMods = helper.ModRegistry.GetAll().ToList();
            var conflictingModIds = new[]
            {
                "aedenthorn.FollowMe",
                "PurrplingCat.NPCAdventures"
            };

            foreach (var modId in conflictingModIds)
            {
                if (loadedMods.Any(m => string.Equals(m.Manifest.UniqueID, modId, StringComparison.OrdinalIgnoreCase)))
                {
                    monitor.Log(
                        $"[Valley Buddies] The mod '{modId}' is also installed. Please don't ask the same villager to come with you in both mods at once, or they may not know whom to follow.",
                        LogLevel.Warn);
                }
            }

            if (GrownChildren.GrownChildRegistryService.Instance.HasHardChildModConflict)
            {
                string conflictName = GrownChildren.GrownChildRegistryService.Instance.HardConflictModName ?? "Child NPC Mod";
                monitor.Log(
                    Utilities.I18n.Get("grown_child.conflict.hard_warn", new { modName = conflictName }),
                    LogLevel.Warn);
            }
        }
        catch (Exception ex)
        {
            monitor.Log($"Error checking coexistence warnings: {ex.Message}", LogLevel.Trace);
        }
    }
}
