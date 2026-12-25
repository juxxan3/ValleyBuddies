using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Monsters;
using StardewValley.Tools;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.LivingEvents;

namespace ValleyBuddies.Systems;

/// <summary>
/// v9.3.0 Fourth-Wall + Life Easter Eggs (9 eggs, 10 IDs: egg #5 is split into pocket_scroll / air_swing).
/// Layer A (fourth wall) needs EnableEasterEggs AND EnableFourthWallEasterEggs; Layer B (life details) needs only
/// EnableEasterEggs. Everything here is local and cosmetic (emote, overhead bubble, local sound, facing/jump):
/// 0 save XML writes, 0 friendship/inventory changes, 0 Harmony. The only persisted state is the deja vu file in the
/// mod folder (Helper.Data.WriteJsonFile), so uninstalling leaves the save untouched.
/// Anti-spam: global gap of 14,400 ticks between these eggs, max 3 per in-game day, every key once per day, the two
/// rare eggs once per real game session, and every bubble goes through BubbleBreathingDirector.
/// </summary>
public static partial class EasterEggEngine
{
    public const string EggAfkCameraStare = "afk_camera_stare";
    public const string EggDayReloadDejaVu = "day_reload_dejavu";
    public const string EggLongMenuTimeFreeze = "long_menu_time_freeze";
    public const string EggRealWorldLateNight = "real_world_late_night";
    public const string EggPocketScroll = "pocket_scroll";
    public const string EggAirSwing = "air_swing";
    public const string EggBigModpackAwareness = "big_modpack_awareness";
    public const string EggCaughtRedHandedHome = "caught_red_handed_home";
    public const string EggWeirdHeldItemReaction = "weird_held_item_reaction";
    public const string EggTwoAmPanic = "two_am_panic";

    public static readonly IReadOnlyList<string> FourthWallEasterEggIds = new[]
    {
        EggAfkCameraStare,
        EggDayReloadDejaVu,
        EggLongMenuTimeFreeze,
        EggRealWorldLateNight,
        EggPocketScroll,
        EggAirSwing,
        EggBigModpackAwareness,
        EggCaughtRedHandedHome,
        EggWeirdHeldItemReaction,
        EggTwoAmPanic
    };

    private static readonly HashSet<string> LayerAEggIds = new(StringComparer.OrdinalIgnoreCase)
    {
        EggAfkCameraStare, EggDayReloadDejaVu, EggLongMenuTimeFreeze, EggRealWorldLateNight,
        EggPocketScroll, EggAirSwing, EggBigModpackAwareness
    };

    private static readonly HashSet<string> SessionRareEggIds = new(StringComparer.OrdinalIgnoreCase)
    {
        EggRealWorldLateNight, EggBigModpackAwareness
    };

    private static readonly string[] HeldItemCategories = { "purple_shorts", "trash", "void_mayo", "prismatic" };

    private const string DedupHeldPurpleShorts = "weird_held_item_reaction:purple_shorts";
    private const string DedupHeldTrash = "weird_held_item_reaction:trash";
    private const string DedupHeldVoidMayo = "weird_held_item_reaction:void_mayo";
    private const string DedupHeldPrismatic = "weird_held_item_reaction:prismatic";
    private const ulong ModpackEmptyRetryTicks = 180UL;      // 3 s backoff when no eligible NPC is near

    // ── Tuning ───────────────────────────────────────────────────────────────
    private const ulong GlobalGapTicks = 14_400UL;          // ~4 real minutes between any two of these eggs
    private const int MaxFiresPerDay = 3;
    private const ulong ScanIntervalTicks = 30UL;            // proximity scans twice per second
    private const float CompanionRadiusTiles = 6f;
    private const float HeldItemRadiusTiles = 4f;
    private const float CombatRadiusTiles = 10f;
    private const ulong AfkThresholdTicks = 3_600UL;        // ~60 s idle
    private const ulong ScrollWindowTicks = 150UL;
    private const int ScrollThreshold = 7;
    private const ulong SwingWindowTicks = 210UL;
    private const int SwingThreshold = 4;
    private const ulong PendingReactionTicks = 180UL;        // a pocket/swing burst can be commented for ~3 s
    private const double LongMenuSeconds = 90.0;
    private const ulong MenuFreezeReactionTicks = 600UL;     // ~10 s after closing the long menu
    private const ulong CaughtSettleTicks = 30UL;
    private const ulong CaughtExpireTicks = 300UL;
    private const int CaughtCooldownDays = 3;
    private const ulong LateNightRetryTicks = 600UL;
    private const ulong ModpackRetryTicks = 7_200UL;
    private const int BigModpackThreshold = 50;
    private const int DejaVuPlayedTime = 630;                // a day counts as "lived" after 06:30 in game
    private const int DejaVuMaxSaves = 32;
    private const string DejaVuDataPath = "data/easter-egg-dejavu-state.json";

    // ── Session (process-wide) state ────────────────────────────────────────────
    private static IModHelper? _fwHelper;
    private static int _loadedModCount = -1;
    private static readonly HashSet<string> _sessionFiredRare = new(StringComparer.OrdinalIgnoreCase);

    // ── Global budget ───────────────────────────────────────────────────────────
    private static bool _hasFiredAny;
    private static ulong _lastFireTick;
    private static int _firesToday;
    private static readonly HashSet<string> _firedKeysToday = new(StringComparer.OrdinalIgnoreCase);

    // ── Per-egg transient state ─────────────────────────────────────────────────
    private static Vector2 _afkLastPosition = new(float.NaN, float.NaN);
    private static ulong _afkSinceTick;
    private static bool _afkEpisodeRolled;

    private static int _lastToolIndex = -1;
    private static readonly Queue<ulong> _toolSwitchTicks = new();
    private static ulong _pocketBurstTick;
    private static bool _wasSwinging;
    private static readonly Queue<ulong> _airSwingTicks = new();
    private static ulong _airSwingBurstTick;

    private static DateTime? _menuOpenedUtc;
    private static ulong _menuFreezePendingUntilTick;

    private static bool _pendingLoadEvaluation;
    private static bool _dejaVuArmed;
    private static bool _dejaVuDetectedToday;
    private static int _dejaVuLoadCount;
    private static bool _dejaVuDayRecorded;

    private static string? _caughtPendingLocation;
    private static ulong _caughtPendingTick;
    private static int _lastCaughtTotalDay = int.MinValue / 2;

    private static bool _twoAmRolledToday;
    private static ulong _nextLateNightCheckTick;
    private static ulong _nextModpackRollTick;

    // ════════════════════════════════════════════════════════════════════════
    // Lifecycle
    // ════════════════════════════════════════════════════════════════════════

    public static void InitializeFourthWall(IModHelper helper)
    {
        _fwHelper = helper;
    }

    private static int GetLoadedModCount()
    {
        if (_loadedModCount < 0 && _fwHelper != null)
            _loadedModCount = _fwHelper.ModRegistry.GetAll().Count(); // generic count only, never names
        return Math.Max(0, _loadedModCount);
    }

    private static void ResetFourthWallDaily()
    {
        _firesToday = 0;
        _firedKeysToday.Clear();
        ClearLayerATransientState();
        _caughtPendingLocation = null;
        _caughtPendingTick = 0;
        _twoAmRolledToday = false;
        _dejaVuDayRecorded = false;
    }

    /// <summary>Clears every pending fourth-wall trigger (also used by CancelIfDisabled).</summary>
    private static void ClearLayerATransientState()
    {
        _afkLastPosition = new Vector2(float.NaN, float.NaN);
        _afkSinceTick = ModEntry.CurrentTick;
        _afkEpisodeRolled = false;
        _lastToolIndex = -1;
        _toolSwitchTicks.Clear();
        _pocketBurstTick = 0;
        _wasSwinging = false;
        _airSwingTicks.Clear();
        _airSwingBurstTick = 0;
        _menuOpenedUtc = null;
        _menuFreezePendingUntilTick = 0;
        _dejaVuArmed = false;
        _nextLateNightCheckTick = 0;
        _nextModpackRollTick = 0;
    }

    /// <summary>Return to title: every save-bound flag goes away (the once-per-session rare flags stay by design).</summary>
    public static void ResetFourthWallAll()
    {
        ResetFourthWallDaily();
        _pendingLoadEvaluation = false;
        _dejaVuDetectedToday = false;
        _dejaVuLoadCount = 0;
        _lastCaughtTotalDay = int.MinValue / 2;
        _hasFiredAny = false;
        _lastFireTick = 0;
    }

    /// <summary>Live GMCM cut: Layer A off clears fourth-wall triggers; Easter Eggs off clears both layers.</summary>
    public static void CancelIfDisabled(Config.ActionsConfig? cfg)
    {
        bool eggsOn = cfg != null && cfg.EnableMod && cfg.EnableEasterEggs;
        if (eggsOn && cfg!.EnableFourthWallEasterEggs)
            return;

        ClearLayerATransientState();
        if (!eggsOn)
        {
            _caughtPendingLocation = null;
            _caughtPendingTick = 0;
        }
    }

    public static void OnSaveLoadedFourthWall()
    {
        if (Context.ScreenId != 0)
            return;
        _pendingLoadEvaluation = true;
    }

    /// <summary>Called from ModEntry.OnDayStarted after ResetDaily. Detects a reload of an already played day.</summary>
    public static void OnDayStartedFourthWall()
    {
        if (Context.ScreenId != 0)
            return;
        bool fromLoad = _pendingLoadEvaluation;
        _pendingLoadEvaluation = false;
        _dejaVuArmed = false;
        _dejaVuDetectedToday = false;
        _dejaVuLoadCount = 0;
        _dejaVuDayRecorded = false;

        // v9.3.1 (P2-8): Host-only so Co-op Farmhand reconnects on the same day never trigger a false deja vu.
        if (!fromLoad || !Context.IsMainPlayer || _fwHelper == null || !Context.IsWorldReady)
            return;
        string saveKey = GetSaveKey();
        if (string.IsNullOrEmpty(saveKey))
            return;

        var state = ReadDejaVuState();
        if (state.Saves.TryGetValue(saveKey, out var entry) && entry != null && IsSameGameDay(entry) && entry.LoadCountToday >= 1)
        {
            // This load is at least the 2nd time this exact day is being lived (LoadCountToday + 1 >= 2).
            _dejaVuDetectedToday = true;
            _dejaVuLoadCount = entry.LoadCountToday + 1;
            var cfg = ModEntry.Config;
            _dejaVuArmed = cfg.EnableMod && cfg.EnableEasterEggs && cfg.EnableFourthWallEasterEggs;
            ModEntry.ModMonitor?.Log($"[EasterEgg] Deja vu detected: day loaded {_dejaVuLoadCount} times (armed={_dejaVuArmed}).", LogLevel.Trace);
        }
    }

    // ════════════════════════════════════════════════════════════════════════
    // Input hooks
    // ════════════════════════════════════════════════════════════════════════

    /// <summary>Any button press counts as activity for the AFK stare.</summary>
    public static void NotifyPlayerInput()
    {
        if (Context.ScreenId != 0)
            return;
        _afkSinceTick = ModEntry.CurrentTick;
        _afkEpisodeRolled = false;
    }

    /// <summary>v9.3.1 (P3-16): Keeps AFK timer reset during SP pause / active event before ModEntry's early return.</summary>
    public static void NotifyWorldPausedOrEvent(ulong tick)
    {
        if (Context.ScreenId != 0)
            return;
        _afkSinceTick = tick;
        _wasSwinging = false;
        if (Game1.player != null)
            _afkLastPosition = Game1.player.Position;
    }

    /// <summary>Must run for every menu change (before ModEntry's own early returns).</summary>
    public static void OnMenuChangedFourthWall(StardewValley.Menus.IClickableMenu? oldMenu, StardewValley.Menus.IClickableMenu? newMenu)
    {
        if (Context.ScreenId != 0)
            return;
        NotifyPlayerInput();
        if (!Context.IsWorldReady)
        {
            _menuOpenedUtc = null;
            return;
        }

        if (oldMenu == null && newMenu != null)
        {
            // Only single-player menus actually pause the clock, and only track while Layer A is enabled.
            _menuOpenedUtc = !Context.IsMultiplayer && IsLayerAEnabled() ? DateTime.UtcNow : null;
            return;
        }

        if (newMenu == null && _menuOpenedUtc.HasValue)
        {
            double seconds = (DateTime.UtcNow - _menuOpenedUtc.Value).TotalSeconds;
            _menuOpenedUtc = null;
            if (seconds >= LongMenuSeconds && IsLayerAEnabled())
                _menuFreezePendingUntilTick = ModEntry.CurrentTick + MenuFreezeReactionTicks;
        }
    }

    public static void OnLocalPlayerWarped(GameLocation? newLocation)
    {
        if (Context.ScreenId != 0)
            return;
        _caughtPendingLocation = null;
        NotifyPlayerInput();
        var player = Game1.player;
        if (newLocation == null || player == null || !IsLayerBEnabled())
            return;
        if (FindCaughtTarget(player, newLocation) == null)
            return;
        _caughtPendingLocation = newLocation.NameOrUniqueName;
        _caughtPendingTick = ModEntry.CurrentTick;
    }

    // ════════════════════════════════════════════════════════════════════════
    // Tick
    // ════════════════════════════════════════════════════════════════════════

    public static void UpdateFourthWall(ulong tick)
    {
        if (Context.ScreenId != 0 || !IsLayerBEnabled() || !Context.IsWorldReady)
            return;
        var player = Game1.player;
        var loc = player?.currentLocation;
        if (player == null || loc == null)
            return;
        // v9.5.0 (S-06): no fourth-wall / life bubbles on Umbra maps until Eternal Dawn
        if (Utilities.UmbraPreDawnGate.IsSuppressedLocation(loc))
            return;

        bool layerA = IsLayerAEnabled();
        if (layerA && !_dejaVuDayRecorded && Game1.timeOfDay >= DejaVuPlayedTime)
            RecordDejaVuPlayedDay();

        if (Game1.activeClickableMenu != null || Game1.paused || Game1.eventUp || !player.CanMove && !player.UsingTool)
        {
            _afkSinceTick = tick;
            _afkLastPosition = player.Position;
            _wasSwinging = false;
            return;
        }

        if (layerA)
            TrackInputPatterns(player, loc, tick);

        if (tick % ScanIntervalTicks != 0)
            return;
        if (!IsWorldContextCalm(player, loc) || !HasGlobalBudget(tick))
            return;

        if (TryCaughtRedHanded(player, loc, tick, test: false)) return;
        if (TryWeirdHeldItem(player, loc, tick, null, test: false)) return;
        if (TryTwoAmPanic(player, loc, tick, test: false)) return;
        if (!layerA) return;
        if (TryDayReloadDejaVu(player, loc, tick, test: false)) return;
        if (TryLongMenuTimeFreeze(player, loc, tick, test: false)) return;
        if (TryPocketScroll(player, loc, tick, test: false)) return;
        if (TryAirSwing(player, loc, tick, test: false)) return;
        if (TryAfkCameraStare(player, loc, tick, test: false)) return;
        if (TryRealWorldLateNight(player, loc, tick, test: false)) return;
        TryBigModpackAwareness(player, loc, tick, test: false);
    }

    private static void TrackInputPatterns(Farmer player, GameLocation loc, ulong tick)
    {
        // AFK: any pixel movement or tool use restarts the idle episode.
        if (player.Position != _afkLastPosition || player.UsingTool)
        {
            _afkLastPosition = player.Position;
            _afkSinceTick = tick;
            _afkEpisodeRolled = false;
        }

        // Pocket scroll: CurrentToolIndex changes inside a short window.
        int toolIndex = player.CurrentToolIndex;
        if (_lastToolIndex >= 0 && toolIndex != _lastToolIndex)
        {
            _toolSwitchTicks.Enqueue(tick);
            TrimWindow(_toolSwitchTicks, tick, ScrollWindowTicks);
            if (_toolSwitchTicks.Count >= ScrollThreshold)
            {
                _pocketBurstTick = tick;
                _toolSwitchTicks.Clear();
            }
        }
        _lastToolIndex = toolIndex;

        // Air swing: rising edge of a real weapon swing (scythe excluded).
        bool swinging = player.CurrentTool is MeleeWeapon weapon && !weapon.isScythe()
            && (player.UsingTool || player.FarmerSprite?.isUsingWeapon() == true);
        if (swinging && !_wasSwinging)
        {
            _airSwingTicks.Enqueue(tick);
            TrimWindow(_airSwingTicks, tick, SwingWindowTicks);
            if (_airSwingTicks.Count >= SwingThreshold)
            {
                _airSwingBurstTick = HasAnyMonsterInLocation(loc) ? 0 : tick;
                _airSwingTicks.Clear();
            }
        }
        _wasSwinging = swinging;
    }

    private static void TrimWindow(Queue<ulong> queue, ulong tick, ulong window)
    {
        while (queue.Count > 0 && tick - queue.Peek() > window)
            queue.Dequeue();
    }

    // ════════════════════════════════════════════════════════════════════════
    // Gating helpers
    // ════════════════════════════════════════════════════════════════════════

    private static bool IsLayerBEnabled()
    {
        var cfg = ModEntry.Config;
        return cfg.EnableMod && cfg.EnableEasterEggs;
    }

    private static bool IsLayerAEnabled()
    {
        var cfg = ModEntry.Config;
        return cfg.EnableMod && cfg.EnableEasterEggs && cfg.EnableFourthWallEasterEggs;
    }

    private static bool IsWorldContextCalm(Farmer player, GameLocation loc)
    {
        // v9.3.1 (P2-7): Exclude dungeons, MovieTheater and active location events from fourth-wall/life chatter.
        if (loc is MineShaft || loc is VolcanoDungeon || loc is MovieTheater || loc.currentEvent != null)
            return false;
        if (Game1.eventUp || Game1.isFestival() || Game1.weddingToday || Game1.activeClickableMenu != null || Game1.paused)
            return false;
        if (Game1.CurrentEvent != null || player.isEating || player.passedOut || Game1.fadeToBlack)
            return false;
        return !IsMonsterNearPlayer(player, loc, CombatRadiusTiles);
    }

    private static bool HasGlobalBudget(ulong tick)
    {
        if (_firesToday >= MaxFiresPerDay)
            return false;
        return !_hasFiredAny || tick - _lastFireTick >= GlobalGapTicks;
    }

    private static bool IsKeyAvailable(string eggId, string dedupKey)
    {
        if (_firedKeysToday.Contains(dedupKey))
            return false;
        return !SessionRareEggIds.Contains(eggId) || !_sessionFiredRare.Contains(eggId);
    }

    private static void MarkFired(string eggId, string dedupKey, ulong tick)
    {
        _hasFiredAny = true;
        _lastFireTick = tick;
        _firesToday++;
        _firedKeysToday.Add(dedupKey);
        if (SessionRareEggIds.Contains(eggId))
            _sessionFiredRare.Add(eggId);
        ModEntry.ModMonitor?.Log($"[EasterEgg] Fired '{dedupKey}' ({_firesToday}/{MaxFiresPerDay} today).", LogLevel.Trace);
    }

    private static bool Roll(double chance) => Game1.random.NextDouble() < chance;

    public static bool HasAnyMonsterInLocation(GameLocation? loc)
    {
        if (loc?.characters == null)
            return false;
        foreach (var c in loc.characters)
        {
            if (c is Monster m && !m.IsInvisible && m.Health > 0)
                return true;
        }
        return false;
    }

    private static bool IsMonsterNearPlayer(Farmer player, GameLocation loc, float radiusTiles)
    {
        if (loc.characters == null)
            return false;
        foreach (var c in loc.characters)
        {
            if (c is Monster m && !m.IsInvisible && m.Health > 0 && Vector2.Distance(m.Tile, player.Tile) <= radiusTiles)
                return true;
        }
        return false;
    }

    private static bool CanSpeakNow(GameLocation loc, NPC npc, ulong tick, bool test)
    {
        if (test)
            return true;
        if (npc.IsEmoting || BubbleBreathingDirector.HasActiveBubble(npc))
            return false;
        return BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, tick);
    }

    private static bool IsNpcNear(NPC? npc, GameLocation loc, Farmer player, float radius)
    {
        return npc != null
            && ReferenceEquals(npc.currentLocation, loc)
            && !npc.isSleeping.Value
            && !npc.IsInvisible
            && (radius <= 0f || Vector2.Distance(npc.Tile, player.Tile) <= radius);
    }

    private static bool IsOwnGrownChild(NPC npc, Farmer player)
    {
        return GrownChildRegistryService.Instance.TryGetProfile(npc.Name, out var profile)
            && profile != null
            && profile.OwnerFarmerId == player.UniqueMultiplayerID;
    }

    /// <summary>
    /// Priority: (1) active companion, (2) spouse, (3) own grown child, (4) optional villager (Wizard first).
    /// A radius of 0 means "anywhere on this map" (QA test command). Busy speakers are skipped unless test.
    /// </summary>
    private static NPC? FindEligibleNpc(
        Farmer player, GameLocation loc, float radius, ulong tick, bool test,
        bool companion, bool spouse, bool child, bool wizard = false, bool anyVillager = false)
    {
        if (companion)
        {
            var follower = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(player.UniqueMultiplayerID);
            if (IsNpcNear(follower, loc, player, radius) && CanSpeakNow(loc, follower!, tick, test))
                return follower;
        }

        if (loc.characters == null)
            return null;

        NPC? bestSpouse = null, bestChild = null, bestWizard = null, bestVillager = null;
        float bestVillagerDist = float.MaxValue;
        string? spouseName = player.spouse;
        foreach (var c in loc.characters)
        {
            if (c is not NPC npc || c is Monster || !IsNpcNear(npc, loc, player, radius) || !CanSpeakNow(loc, npc, tick, test))
                continue;
            if (spouse && bestSpouse == null && !string.IsNullOrEmpty(spouseName) && npc.Name.Equals(spouseName, StringComparison.OrdinalIgnoreCase))
            {
                bestSpouse = npc;
                continue;
            }
            if (child && bestChild == null && IsOwnGrownChild(npc, player))
            {
                bestChild = npc;
                continue;
            }
            if (wizard && bestWizard == null && npc.Name.Equals("Wizard", StringComparison.OrdinalIgnoreCase))
            {
                bestWizard = npc;
                continue;
            }
            // QA test: falls back to the nearest villager of this map when no family member is present.
            if ((anyVillager || test) && npc.IsVillager && !npc.IsMonster)
            {
                float dist = Vector2.Distance(npc.Tile, player.Tile);
                if (dist < bestVillagerDist)
                {
                    bestVillagerDist = dist;
                    bestVillager = npc;
                }
            }
        }

        return bestSpouse ?? bestChild ?? bestWizard ?? bestVillager;
    }

    private static bool IsOwnCottageLocation(Farmer player, GameLocation loc)
    {
        string name = loc.NameOrUniqueName ?? string.Empty;
        if (name.Length == 0)
            return false;
        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < profiles.Count; i++)
        {
            var p = profiles[i];
            if (p != null
                && p.OwnerFarmerId == player.UniqueMultiplayerID
                && !string.IsNullOrWhiteSpace(p.AssignedCottageIndoorsName)
                && p.AssignedCottageIndoorsName.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsFamilyHomeLocation(Farmer player, GameLocation loc, bool includeFarm)
    {
        if (includeFarm && loc is Farm)
            return true;
        if (loc is FarmHouse && ReferenceEquals(Utility.getHomeOfFarmer(player), loc))
            return true;
        return IsOwnCottageLocation(player, loc);
    }

    /// <summary>Speaks one variant with emote, records the bubble in the director and returns the key used.</summary>
    private static void SpeakFourthWall(NPC npc, GameLocation loc, Farmer player, string keyBase, int variants, int emote, ulong tick, bool useParentTitle = false)
    {
        // v9.5.0 (S-06): an Umbra NPC never speaks before Eternal Dawn, even off an Umbra map
        if (Utilities.UmbraPreDawnGate.IsSuppressedContext(loc, npc))
            return;
        int variant = Game1.random.Next(1, Math.Max(1, variants) + 1);
        string key = $"{keyBase}.v{variant}";
        string text = useParentTitle
            ? Utilities.I18n.Get(key, new { parentTitle = GrownChildRegistryService.ResolveFarmerAddressName(npc, player) })
            : Utilities.I18n.Get(key);
        if (emote > 0)
            npc.doEmote(emote);
        if (!string.IsNullOrWhiteSpace(text))
        {
            // v9.3.1 (P2-6): Keep fourth-wall / life bubbles strictly local so Co-op peers' toggles and languages are respected.
            bool prevRemote = ValleyBuddies.Bridge.TextAboveHeadPatches.IsApplyingRemoteSpeech;
            try
            {
                ValleyBuddies.Bridge.TextAboveHeadPatches.IsApplyingRemoteSpeech = true;
                npc.showTextAboveHead(text, duration: 4000);
            }
            finally
            {
                ValleyBuddies.Bridge.TextAboveHeadPatches.IsApplyingRemoteSpeech = prevRemote;
            }
        }
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, tick, 4000, isPrioritySpeech: false);
    }

    // ════════════════════════════════════════════════════════════════════════
    // Layer B - life micro details
    // ════════════════════════════════════════════════════════════════════════

    private static NPC? FindCaughtTarget(Farmer player, GameLocation loc)
    {
        if (loc.characters == null)
            return null;
        bool isOwnHouse = loc is FarmHouse && ReferenceEquals(Utility.getHomeOfFarmer(player), loc);
        bool isOwnCottage = !isOwnHouse && IsOwnCottageLocation(player, loc);
        if (!isOwnHouse && !isOwnCottage)
            return null;

        NPC? child = null;
        foreach (var c in loc.characters)
        {
            if (c is not NPC npc || c is Monster || npc.isSleeping.Value || npc.IsInvisible)
                continue;
            if (isOwnHouse && !string.IsNullOrEmpty(player.spouse) && npc.Name.Equals(player.spouse, StringComparison.OrdinalIgnoreCase))
                return npc;
            if (child == null && IsOwnGrownChild(npc, player))
                child = npc;
        }
        return child;
    }

    private static bool TryCaughtRedHanded(Farmer player, GameLocation loc, ulong tick, bool test)
    {
        if (!test)
        {
            if (_caughtPendingLocation == null)
                return false;
            if (!string.Equals(_caughtPendingLocation, loc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase)
                || tick - _caughtPendingTick > CaughtExpireTicks)
            {
                _caughtPendingLocation = null;
                return false;
            }
            if (tick - _caughtPendingTick < CaughtSettleTicks)
                return false;
        }

        NPC? npc = FindCaughtTarget(player, loc);
        if (test && npc == null)
            npc = FindEligibleNpc(player, loc, 0f, tick, true, companion: false, spouse: true, child: true);
        if (npc == null || !CanSpeakNow(loc, npc, tick, test))
            return false;

        int today = Game1.Date?.TotalDays ?? 0;
        if (!test)
        {
            _caughtPendingLocation = null; // one roll per entry
            if (today - _lastCaughtTotalDay < CaughtCooldownDays || !IsKeyAvailable(EggCaughtRedHandedHome, EggCaughtRedHandedHome) || !Roll(0.18))
                return false;
            MarkFired(EggCaughtRedHandedHome, EggCaughtRedHandedHome, tick);
            _lastCaughtTotalDay = today;
        }

        bool isChild = IsOwnGrownChild(npc, player);
        npc.jump();
        Game1.playSound("dwop");
        SpeakFourthWall(npc, loc, player,
            isChild ? "easter_egg.life.caught_red_handed.child" : "easter_egg.life.caught_red_handed.spouse",
            3, 16, tick, useParentTitle: isChild);
        return true;
    }

    private static string? GetHeldItemCategory(Farmer player)
    {
        return player.ActiveObject?.QualifiedItemId switch
        {
            "(O)789" => "purple_shorts",
            "(O)167" or "(O)168" or "(O)169" or "(O)170" or "(O)171" or "(O)172" => "trash",
            "(O)308" => "void_mayo",
            "(O)74" => "prismatic",
            _ => null
        };
    }

    private static string GetHeldItemDedupKey(string category) => category switch
    {
        "purple_shorts" => DedupHeldPurpleShorts,
        "trash" => DedupHeldTrash,
        "void_mayo" => DedupHeldVoidMayo,
        _ => DedupHeldPrismatic
    };

    private static bool TryWeirdHeldItem(Farmer player, GameLocation loc, ulong tick, string? forcedCategory, bool test)
    {
        string? category = forcedCategory ?? GetHeldItemCategory(player);
        if (category == null)
            return false;
        string dedupKey = GetHeldItemDedupKey(category);
        if (!test && !IsKeyAvailable(EggWeirdHeldItemReaction, dedupKey))
            return false;

        NPC? npc = FindEligibleNpc(player, loc, test ? 0f : HeldItemRadiusTiles, tick, test, companion: true, spouse: true, child: true);
        if (npc == null)
            return false;
        // v9.3.1 (P3-17): Lore accuracy - Krobus loves Void Mayonnaise in vanilla SDV.
        if (!test && string.Equals(category, "void_mayo", StringComparison.Ordinal)
            && npc.Name.Equals("Krobus", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (!test)
            MarkFired(EggWeirdHeldItemReaction, dedupKey, tick);

        int emote = category switch
        {
            "purple_shorts" => 16,
            "trash" => 28,
            "void_mayo" => 8,
            _ => 32
        };
        npc.faceGeneralDirection(player.Position);
        SpeakFourthWall(npc, loc, player, $"easter_egg.life.held_item.{category}", 2, emote, tick);
        return true;
    }

    private static bool TryTwoAmPanic(Farmer player, GameLocation loc, ulong tick, bool test)
    {
        if (!test)
        {
            if (_twoAmRolledToday || Game1.timeOfDay < 2530 || Game1.timeOfDay > 2550)
                return false;
            if (!loc.IsOutdoors || IsFamilyHomeLocation(player, loc, includeFarm: true))
                return false;
            if (!IsKeyAvailable(EggTwoAmPanic, EggTwoAmPanic))
                return false;
        }

        NPC? npc = FindEligibleNpc(player, loc, test ? 0f : CompanionRadiusTiles, tick, test, companion: true, spouse: true, child: false);
        if (npc == null)
            return false;
        if (!test)
        {
            _twoAmRolledToday = true; // one roll per night
            if (!Roll(0.65))
                return false;
            MarkFired(EggTwoAmPanic, EggTwoAmPanic, tick);
        }

        npc.faceGeneralDirection(player.Position);
        SpeakFourthWall(npc, loc, player, "easter_egg.life.two_am_panic", 2, 28, tick);
        return true;
    }

    // ════════════════════════════════════════════════════════════════════════
    // Layer A - fourth wall
    // ════════════════════════════════════════════════════════════════════════

    private static bool TryAfkCameraStare(Farmer player, GameLocation loc, ulong tick, bool test)
    {
        if (!test)
        {
            if (_afkEpisodeRolled || tick - _afkSinceTick < AfkThresholdTicks || !IsKeyAvailable(EggAfkCameraStare, EggAfkCameraStare))
                return false;
        }

        NPC? npc = FindEligibleNpc(player, loc, test ? 0f : CompanionRadiusTiles, tick, test, companion: true, spouse: true, child: true);
        if (npc == null)
            return false;
        if (!test)
        {
            _afkEpisodeRolled = true; // one roll per idle episode
            if (!Roll(0.45))
                return false;
            MarkFired(EggAfkCameraStare, EggAfkCameraStare, tick);
        }

        npc.faceDirection(2); // straight down: at the screen
        SpeakFourthWall(npc, loc, player, "easter_egg.fourth_wall.afk_camera_stare", 3, Game1.random.NextDouble() < 0.5 ? 8 : 28, tick);
        return true;
    }

    private static bool TryDayReloadDejaVu(Farmer player, GameLocation loc, ulong tick, bool test)
    {
        if (!test && (!_dejaVuArmed || !IsKeyAvailable(EggDayReloadDejaVu, EggDayReloadDejaVu)))
            return false;

        NPC? npc = FindEligibleNpc(player, loc, test ? 0f : CompanionRadiusTiles, tick, test, companion: true, spouse: true, child: true, wizard: true);
        if (npc == null)
            return false;
        if (!test)
        {
            _dejaVuArmed = false; // one roll per reload
            if (!Roll(0.65))
                return false;
            MarkFired(EggDayReloadDejaVu, EggDayReloadDejaVu, tick);
        }

        npc.faceGeneralDirection(player.Position);
        SpeakFourthWall(npc, loc, player, "easter_egg.fourth_wall.day_reload_dejavu", 3, 8, tick);
        return true;
    }

    private static bool TryLongMenuTimeFreeze(Farmer player, GameLocation loc, ulong tick, bool test)
    {
        if (!test)
        {
            if (_menuFreezePendingUntilTick == 0)
                return false;
            if (tick > _menuFreezePendingUntilTick || !IsKeyAvailable(EggLongMenuTimeFreeze, EggLongMenuTimeFreeze))
            {
                _menuFreezePendingUntilTick = 0;
                return false;
            }
        }

        NPC? npc = FindEligibleNpc(player, loc, test ? 0f : CompanionRadiusTiles, tick, test, companion: true, spouse: true, child: true);
        if (npc == null)
            return false;
        if (!test)
        {
            _menuFreezePendingUntilTick = 0; // one roll per long menu
            if (!Roll(0.50))
                return false;
            MarkFired(EggLongMenuTimeFreeze, EggLongMenuTimeFreeze, tick);
        }

        npc.faceGeneralDirection(player.Position);
        SpeakFourthWall(npc, loc, player, "easter_egg.fourth_wall.long_menu_time_freeze", 2, 16, tick);
        return true;
    }

    private static bool TryRealWorldLateNight(Farmer player, GameLocation loc, ulong tick, bool test)
    {
        if (!test)
        {
            if (tick < _nextLateNightCheckTick)
                return false;
            _nextLateNightCheckTick = tick + LateNightRetryTicks;
            int realHour = DateTime.Now.Hour;
            if (realHour < 1 || realHour > 3 || !IsKeyAvailable(EggRealWorldLateNight, EggRealWorldLateNight))
                return false;
            if (!IsFamilyHomeLocation(player, loc, includeFarm: true))
                return false;
        }

        NPC? npc = FindEligibleNpc(player, loc, test ? 0f : CompanionRadiusTiles, tick, test, companion: false, spouse: true, child: true);
        if (npc == null)
            return false;
        if (!test)
            MarkFired(EggRealWorldLateNight, EggRealWorldLateNight, tick);

        npc.faceGeneralDirection(player.Position);
        SpeakFourthWall(npc, loc, player, "easter_egg.fourth_wall.real_world_late_night", 2, 20, tick);
        return true;
    }

    private static bool TryPocketScroll(Farmer player, GameLocation loc, ulong tick, bool test)
    {
        if (!test)
        {
            if (_pocketBurstTick == 0)
                return false;
            if (tick - _pocketBurstTick > PendingReactionTicks || !IsKeyAvailable(EggPocketScroll, EggPocketScroll))
            {
                _pocketBurstTick = 0;
                return false;
            }
        }

        NPC? npc = FindEligibleNpc(player, loc, test ? 0f : CompanionRadiusTiles, tick, test, companion: true, spouse: true, child: true);
        if (npc == null)
            return false;
        if (!test)
        {
            _pocketBurstTick = 0;
            if (!Roll(0.55))
                return false;
            MarkFired(EggPocketScroll, EggPocketScroll, tick);
        }

        npc.faceGeneralDirection(player.Position);
        SpeakFourthWall(npc, loc, player, "easter_egg.fourth_wall.pocket_scroll", 2, 8, tick);
        return true;
    }

    private static bool TryAirSwing(Farmer player, GameLocation loc, ulong tick, bool test)
    {
        if (!test)
        {
            if (_airSwingBurstTick == 0)
                return false;
            if (tick - _airSwingBurstTick > PendingReactionTicks || HasAnyMonsterInLocation(loc) || !IsKeyAvailable(EggAirSwing, EggAirSwing))
            {
                _airSwingBurstTick = 0;
                return false;
            }
        }

        NPC? npc = FindEligibleNpc(player, loc, test ? 0f : CompanionRadiusTiles, tick, test, companion: true, spouse: true, child: true);
        if (npc == null)
            return false;
        if (!test)
        {
            _airSwingBurstTick = 0;
            if (!Roll(0.55))
                return false;
            MarkFired(EggAirSwing, EggAirSwing, tick);
        }

        npc.faceGeneralDirection(player.Position);
        SpeakFourthWall(npc, loc, player, "easter_egg.fourth_wall.air_swing", 2, 8, tick);
        return true;
    }

    private static bool TryBigModpackAwareness(Farmer player, GameLocation loc, ulong tick, bool test)
    {
        if (!test)
        {
            if (tick < _nextModpackRollTick)
                return false;
            if (GetLoadedModCount() < BigModpackThreshold || !IsKeyAvailable(EggBigModpackAwareness, EggBigModpackAwareness))
                return false;
            bool townOrFarm = loc.IsOutdoors && (loc is Farm || loc is Town || "Town".Equals(loc.Name, StringComparison.OrdinalIgnoreCase));
            if (!townOrFarm)
                return false;
        }

        NPC? npc = FindEligibleNpc(player, loc, test ? 0f : CompanionRadiusTiles, tick, test, companion: true, spouse: false, child: true, anyVillager: true);
        if (npc == null)
        {
            if (!test)
                _nextModpackRollTick = tick + ModpackEmptyRetryTicks;
            return false;
        }
        if (!test)
        {
            _nextModpackRollTick = tick + ModpackRetryTicks; // low chance, re-rolled every ~2 min while eligible
            if (!Roll(0.20))
                return false;
            MarkFired(EggBigModpackAwareness, EggBigModpackAwareness, tick);
        }

        npc.faceGeneralDirection(player.Position);
        SpeakFourthWall(npc, loc, player, "easter_egg.fourth_wall.big_modpack_awareness", 2, 32, tick);
        return true;
    }

    // ════════════════════════════════════════════════════════════════════════
    // Deja vu persistence (mod-local JSON, never the save)
    // ════════════════════════════════════════════════════════════════════════

    private sealed class DejaVuEntry
    {
        public int Year { get; set; }
        public string Season { get; set; } = string.Empty;
        public int DayOfMonth { get; set; }
        public int LoadCountToday { get; set; }
        public long LastSeenUtcTicks { get; set; }
    }

    private sealed class DejaVuState
    {
        public Dictionary<string, DejaVuEntry> Saves { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static string GetSaveKey()
    {
        string? folder = Constants.SaveFolderName;
        if (!string.IsNullOrWhiteSpace(folder))
            return folder;
        return Game1.uniqueIDForThisGame != 0 ? Game1.uniqueIDForThisGame.ToString() : string.Empty;
    }

    private static bool IsSameGameDay(DejaVuEntry entry)
    {
        return entry.Year == Game1.year
            && entry.DayOfMonth == Game1.dayOfMonth
            && string.Equals(entry.Season, Game1.currentSeason, StringComparison.OrdinalIgnoreCase);
    }

    private static DejaVuState ReadDejaVuState()
    {
        if (_fwHelper == null)
            return new DejaVuState();
        try
        {
            var state = _fwHelper.Data.ReadJsonFile<DejaVuState>(DejaVuDataPath) ?? new DejaVuState();
            var clean = new DejaVuState();
            if (state.Saves != null)
            {
                foreach (var kv in state.Saves)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value != null)
                        clean.Saves[kv.Key] = kv.Value;
                }
            }
            return clean;
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[EasterEgg] Deja vu state unreadable, starting fresh: {ex.Message}", LogLevel.Trace);
            return new DejaVuState();
        }
    }

    /// <summary>Marks today as "lived" once the clock passes 06:30 (one small write per in-game day).</summary>
    private static void RecordDejaVuPlayedDay()
    {
        _dejaVuDayRecorded = true;
        if (!Context.IsMainPlayer || _fwHelper == null)
            return;
        string saveKey = GetSaveKey();
        if (string.IsNullOrEmpty(saveKey))
            return;

        var state = ReadDejaVuState();
        if (!state.Saves.TryGetValue(saveKey, out var entry) || entry == null || !IsSameGameDay(entry))
        {
            entry = new DejaVuEntry
            {
                Year = Game1.year,
                Season = Game1.currentSeason ?? string.Empty,
                DayOfMonth = Game1.dayOfMonth,
                LoadCountToday = 0
            };
        }
        entry.LoadCountToday++;
        entry.LastSeenUtcTicks = DateTime.UtcNow.Ticks;
        state.Saves[saveKey] = entry;

        if (state.Saves.Count > DejaVuMaxSaves)
        {
            var keep = state.Saves
                .OrderByDescending(kv => kv.Value.LastSeenUtcTicks)
                .Take(DejaVuMaxSaves)
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            state.Saves = keep;
        }

        try
        {
            _fwHelper.Data.WriteJsonFile(DejaVuDataPath, state);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[EasterEgg] Could not write deja vu state: {ex.Message}", LogLevel.Trace);
        }
    }

    // ════════════════════════════════════════════════════════════════════════
    // QA console: vb_easter_egg list | status | test <id> [category]
    // ════════════════════════════════════════════════════════════════════════

    public static string BuildFourthWallList()
    {
        var cfg = ModEntry.Config;
        var sb = new StringBuilder();
        sb.AppendLine($"EnableEasterEggs={cfg.EnableEasterEggs} | EnableFourthWallEasterEggs={cfg.EnableFourthWallEasterEggs}");
        foreach (string id in FourthWallEasterEggIds)
        {
            string layer = LayerAEggIds.Contains(id) ? "A fourth wall" : "B life";
            string rare = SessionRareEggIds.Contains(id) ? ", 1 per session" : string.Empty;
            sb.AppendLine($"  - {id} (layer {layer}{rare})");
        }
        sb.Append($"  weird_held_item_reaction categories: {string.Join(", ", HeldItemCategories)}");
        return sb.ToString();
    }

    public static string BuildFourthWallStatus()
    {
        ulong tick = ModEntry.CurrentTick;
        ulong remaining = _hasFiredAny && tick - _lastFireTick < GlobalGapTicks ? GlobalGapTicks - (tick - _lastFireTick) : 0UL;
        ulong afkIdle = Context.IsWorldReady && tick >= _afkSinceTick ? tick - _afkSinceTick : 0UL;
        var sb = new StringBuilder();
        sb.AppendLine($"World ready={Context.IsWorldReady} | layer A={IsLayerAEnabled()} | layer B={IsLayerBEnabled()}");
        sb.AppendLine($"Fired today: {_firesToday}/{MaxFiresPerDay} [{string.Join(", ", _firedKeysToday)}]");
        sb.AppendLine($"Global cooldown remaining: {remaining} ticks (~{remaining / 60} s)");
        sb.AppendLine($"Session rare fired: [{string.Join(", ", _sessionFiredRare)}]");
        sb.AppendLine($"Loaded mod count: {GetLoadedModCount()} (threshold {BigModpackThreshold})");
        sb.AppendLine($"Deja vu detected today: {_dejaVuDetectedToday} (loads of this day: {_dejaVuLoadCount}, armed: {_dejaVuArmed})");
        sb.Append($"AFK idle: {afkIdle} ticks | menu freeze pending: {_menuFreezePendingUntilTick > 0} | caught pending: {_caughtPendingLocation ?? "-"}");
        return sb.ToString();
    }

    /// <summary>Fires an egg immediately (skips cooldown, chance, hour and budget) on the best NPC of this map.</summary>
    public static bool TestFourthWallEasterEgg(string? eggId, string? category, out string report)
    {
        if (!Context.IsWorldReady || Game1.player?.currentLocation == null)
        {
            report = "No save loaded: load a save before testing Easter Eggs.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(eggId))
        {
            report = $"Usage: vb_easter_egg test <id> [category]. IDs: {string.Join(", ", FourthWallEasterEggIds)}";
            return false;
        }

        var player = Game1.player;
        var loc = player.currentLocation;
        ulong tick = ModEntry.CurrentTick;
        string id = eggId.Trim().ToLowerInvariant();
        bool fired;
        switch (id)
        {
            case EggAfkCameraStare: fired = TryAfkCameraStare(player, loc, tick, test: true); break;
            case EggDayReloadDejaVu: fired = TryDayReloadDejaVu(player, loc, tick, test: true); break;
            case EggLongMenuTimeFreeze: fired = TryLongMenuTimeFreeze(player, loc, tick, test: true); break;
            case EggRealWorldLateNight: fired = TryRealWorldLateNight(player, loc, tick, test: true); break;
            case EggPocketScroll: fired = TryPocketScroll(player, loc, tick, test: true); break;
            case EggAirSwing: fired = TryAirSwing(player, loc, tick, test: true); break;
            case EggBigModpackAwareness: fired = TryBigModpackAwareness(player, loc, tick, test: true); break;
            case EggCaughtRedHandedHome: fired = TryCaughtRedHanded(player, loc, tick, test: true); break;
            case EggTwoAmPanic: fired = TryTwoAmPanic(player, loc, tick, test: true); break;
            case EggWeirdHeldItemReaction:
            {
                string? cat = !string.IsNullOrWhiteSpace(category) ? category.Trim().ToLowerInvariant() : GetHeldItemCategory(player) ?? "prismatic";
                if (!HeldItemCategories.Contains(cat))
                {
                    report = $"Unknown category '{cat}'. Valid: {string.Join(", ", HeldItemCategories)}";
                    return false;
                }
                fired = TryWeirdHeldItem(player, loc, tick, cat, test: true);
                break;
            }
            default:
                report = $"Unknown Easter Egg '{eggId}'. Valid: {string.Join(", ", FourthWallEasterEggIds)}";
                return false;
        }

        string toggleNote = string.Empty;
        if (fired)
        {
            var cfg = ModEntry.Config;
            if (!cfg.EnableEasterEggs)
                toggleNote = " (note: EnableEasterEggs is OFF in GMCM)";
            else if (LayerAEggIds.Contains(id) && !cfg.EnableFourthWallEasterEggs)
                toggleNote = " (note: EnableFourthWallEasterEggs is OFF in GMCM)";
        }

        report = fired
            ? $"Triggered '{id}' on '{loc.NameOrUniqueName}'.{toggleNote}"
            : $"No eligible NPC on '{loc.NameOrUniqueName}' for '{id}': no companion, spouse, own grown child or villager free to talk on this map.";
        return fired;
    }
}
