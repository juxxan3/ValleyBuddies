using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.9.9 Rich, affectionate Mom/Spouse <-> Grown Child spontaneous moments (Host-only, 0 Harmony, 0 Game1.ticks):
/// - Moment A (spouse_child_snack): Spouse walks over to child in FarmHouse / Farm / Town with a warm treat & heart emote.
/// - Moment B (spouse_visit_child_farm): On sunny mornings on Farm, Spouse visits the independent child by their cottage/garden with pride.
/// - Moment C (passby): Non-disruptive warm greeting exchange when passing within 5 tiles on Farm or Town.
/// </summary>
public sealed class GrownChildFamilyBondService
{
    public static GrownChildFamilyBondService Instance { get; } = new();

    private const ulong ScanIntervalTicks = 45UL;
    private const ulong PairCooldownTicks = 1500UL; // 25s real-time spacing between bond moments
    private const int MaxMomentsPerPairPerDay = 2;

    private sealed class ActiveBondWalk
    {
        public string PairKey { get; init; } = string.Empty;
        public string SpouseName { get; init; } = string.Empty;
        public string ChildNpcId { get; init; } = string.Empty;
        public string LocationName { get; init; } = string.Empty;
        public string Mode { get; init; } = "snack"; // "snack" | "visit_pride"
        public ulong WatchdogTick { get; init; }
    }

    private readonly Dictionary<string, int> _momentsTodayByPair = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _lastMomentTickByPair = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _passByTodayByPair = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ActiveBondWalk> _activeWalks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _lastVariantByMode = new(StringComparer.OrdinalIgnoreCase);
    private ulong _lastScanTick;

    private GrownChildFamilyBondService() { }

    public void OnDayStarted()
    {
        _momentsTodayByPair.Clear();
        _lastMomentTickByPair.Clear();
        _passByTodayByPair.Clear();
        _activeWalks.Clear();
        _lastVariantByMode.Clear();
        _lastScanTick = 0UL;
    }

    public void OnReturnedToTitle() => OnDayStarted();

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableGrownChildren || !cfg.EnableSpouseLivingHome)
        {
            if (Context.IsWorldReady && Context.IsMainPlayer && _activeWalks.Count > 0)
            {
                foreach (var walk in _activeWalks.Values)
                {
                    if (GrownChildControlArbiter.GetActiveOwner(walk.SpouseName) == ChildControlOwner.CompanionOrJob)
                        continue;
                    var sp = Game1.getCharacterFromName(walk.SpouseName);
                    if (sp != null)
                    {
                        sp.controller = null;
                        sp.Halt();
                    }
                }
            }
            _activeWalks.Clear();
        }
    }

    public bool IsNpcInActiveBondWalk(string? npcName)
    {
        if (string.IsNullOrWhiteSpace(npcName) || _activeWalks.Count == 0)
            return false;
        foreach (var w in _activeWalks.Values)
        {
            if (string.Equals(w.SpouseName, npcName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(w.ChildNpcId, npcName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;
        if (Game1.eventUp || Game1.fadeToBlack || Game1.globalFade || Game1.paused)
            return;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.EnableGrownChildren == false
            || ModEntry.Config?.EnableSpouseLivingHome == false || ModEntry.Config?.QuietPhotoMode == true)
            return;
        if (!GrownChildRegistryService.Instance.IsSystemActive)
            return;

        UpdateActiveWalks(gameTick);

        if (gameTick < _lastScanTick + ScanIntervalTicks)
            return;
        _lastScanTick = gameTick;

        if (Game1.timeOfDay >= 2110)
            return;

        var reg = GrownChildRegistryService.Instance;
        var profiles = reg.GetAllProfiles();
        if (profiles.Count == 0)
            return;

        foreach (var profile in profiles)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
            if (owner == null)
                continue;

            string spouseTitle = GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(profile, owner, out NPC? spouse);
            if (spouse == null || spouse.IsInvisible || spouse.isSleeping.Value || spouse.currentLocation == null)
                continue;

            var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
            if (childNpc == null || childNpc.IsInvisible || childNpc.isSleeping.Value || childNpc.currentLocation == null)
                continue;

            if (!ReferenceEquals(spouse.currentLocation, childNpc.currentLocation))
                continue;

            var loc = childNpc.currentLocation;
            bool isFarmHouse = loc is FarmHouse;
            bool isFarm = loc is Farm;
            bool isTown = string.Equals(loc.NameOrUniqueName, "Town", StringComparison.OrdinalIgnoreCase);
            bool isChildCottage = !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                && string.Equals(loc.NameOrUniqueName, profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase);
            if (!isFarmHouse && !isFarm && !isTown && !isChildCottage)
                continue;

            // Require at least one online farmer witnessing in the same map
            bool playerPresent = Game1.getOnlineFarmers().Any(f => f != null && ReferenceEquals(f.currentLocation, loc));
            if (!playerPresent)
                continue;

            if (GrownChildControlArbiter.GetActiveOwner(spouse.Name) == ChildControlOwner.CompanionOrJob)
                continue;
            if (GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.FamilyBondWalk))
                continue;

            string pairKey = $"{spouse.Name}|{profile.ChildNpcId}";
            if (_activeWalks.ContainsKey(pairKey))
                continue;

            float dist = Vector2.Distance(spouse.Tile, childNpc.Tile);

            // Moment C — Non-disruptive warm pass-by greeting when crossing paths on Farm or Town (<= 5 tiles)
            if ((isFarm || isTown) && dist <= 5.0f && !_passByTodayByPair.Contains(pairKey)
                && (spouse.controller != null || childNpc.controller != null))
            {
                if (BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, spouse, gameTick))
                {
                    TriggerPassByMoment(loc, spouse, childNpc, profile, owner, spouseTitle, pairKey, gameTick);
                }
                continue;
            }

            // Moments A & B — Walk-up affectionate snack or proud farm visit (max 2/day, 25s cooldown)
            int countToday = _momentsTodayByPair.TryGetValue(pairKey, out int c) ? c : 0;
            if (countToday >= MaxMomentsPerPairPerDay)
                continue;
            if (_lastMomentTickByPair.TryGetValue(pairKey, out ulong lastT) && gameTick < lastT + PairCooldownTicks)
                continue;

            if (spouse.controller != null)
                continue;
            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, spouse, gameTick))
                continue;

            // Moment B: Sunny morning visit by Mom/Spouse to independent child's garden/cottage on Farm
            bool isSunny = !(Game1.IsRainingHere(loc) || Game1.isLightning);
            bool canVisitPride = isFarm && isSunny && profile.IsIndependent
                && Game1.timeOfDay >= 930 && Game1.timeOfDay <= 1400
                && dist <= 18.0f;

            // Moment A: Warm snack & encouragement when within 12 tiles in FarmHouse, Farm, Town, or Cottage
            bool canSnack = dist <= 12.0f && childNpc.controller == null;

            if (!canVisitPride && !canSnack)
                continue;

            string mode = (canVisitPride && (!canSnack || Game1.random.NextDouble() < 0.55)) ? "visit_pride" : "snack";
            StartBondWalk(loc, spouse, childNpc, profile, owner, spouseTitle, pairKey, mode, gameTick);
        }
    }

    private void StartBondWalk(
        GameLocation loc,
        NPC spouse,
        NPC childNpc,
        GrownChildProfile profile,
        Farmer owner,
        string spouseTitle,
        string pairKey,
        string mode,
        ulong gameTick)
    {
        float dist = Vector2.Distance(spouse.Tile, childNpc.Tile);
        if (dist <= 2.6f)
        {
            _momentsTodayByPair[pairKey] = (_momentsTodayByPair.TryGetValue(pairKey, out int prevNow) ? prevNow : 0) + 1;
            _lastMomentTickByPair[pairKey] = gameTick;
            CompleteBondMoment(loc, spouse, childNpc, profile, owner, spouseTitle, mode, gameTick);
            return;
        }

        Point standTile = loc is FarmHouse fh
            ? NpcActionExecutor.FindBestWalkableIndoorStandTile(fh, childNpc.TilePoint, maxRadius: 2)
            : NpcActionExecutor.GetAdjacentWalkableTile(loc, childNpc.TilePoint, spouse.TilePoint, spouse);

        if (standTile == Point.Zero || !NpcActionExecutor.TryStartPathTo(spouse, loc, standTile, allowWarpExit: false))
        {
            if (dist <= 5.5f)
            {
                _momentsTodayByPair[pairKey] = (_momentsTodayByPair.TryGetValue(pairKey, out int prevNear) ? prevNear : 0) + 1;
                _lastMomentTickByPair[pairKey] = gameTick;
                CompleteBondMoment(loc, spouse, childNpc, profile, owner, spouseTitle, mode, gameTick);
            }
            return;
        }

        _momentsTodayByPair[pairKey] = (_momentsTodayByPair.TryGetValue(pairKey, out int prevWalk) ? prevWalk : 0) + 1;
        _lastMomentTickByPair[pairKey] = gameTick;

        _activeWalks[pairKey] = new ActiveBondWalk
        {
            PairKey = pairKey,
            SpouseName = spouse.Name,
            ChildNpcId = profile.ChildNpcId,
            LocationName = loc.NameOrUniqueName,
            Mode = mode,
            WatchdogTick = gameTick + 360UL
        };
    }

    private void UpdateActiveWalks(ulong gameTick)
    {
        foreach (var kv in _activeWalks.ToList())
        {
            var walk = kv.Value;
            var spouse = Game1.getCharacterFromName(walk.SpouseName);
            var childNpc = Game1.getCharacterFromName(walk.ChildNpcId, mustBeVillager: false);
            if (spouse == null || childNpc == null || spouse.currentLocation == null || childNpc.currentLocation == null
                || spouse.IsInvisible || childNpc.IsInvisible || spouse.isSleeping.Value || childNpc.isSleeping.Value
                || !ReferenceEquals(spouse.currentLocation, childNpc.currentLocation)
                || !string.Equals(spouse.currentLocation.NameOrUniqueName, walk.LocationName, StringComparison.OrdinalIgnoreCase)
                || GrownChildControlArbiter.GetActiveOwner(walk.SpouseName) == ChildControlOwner.CompanionOrJob
                || GrownChildControlArbiter.IsYieldedToHigherPriority(walk.ChildNpcId, ChildControlOwner.FamilyBondWalk))
            {
                _activeWalks.Remove(kv.Key);
                continue;
            }

            float dist = Vector2.Distance(spouse.Tile, childNpc.Tile);
            if (dist <= 2.8f || spouse.controller == null || gameTick >= walk.WatchdogTick)
            {
                spouse.controller = null;
                spouse.Halt();
                _activeWalks.Remove(kv.Key);

                if (dist <= 6.5f && GrownChildRegistryService.Instance.TryGetProfile(walk.ChildNpcId, out var prof) && prof != null)
                {
                    var owner = Game1.GetPlayer(prof.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
                    string spTitle = GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(prof, owner, out _);
                    CompleteBondMoment(spouse.currentLocation, spouse, childNpc, prof, owner, spTitle, walk.Mode, gameTick);
                }
            }
        }
    }

    private void CompleteBondMoment(
        GameLocation loc,
        NPC spouse,
        NPC childNpc,
        GrownChildProfile profile,
        Farmer? owner,
        string spouseTitle,
        string mode,
        ulong gameTick)
    {
        if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, spouse, gameTick))
            return;

        spouse.faceGeneralDirection(childNpc.Position);
        childNpc.faceGeneralDirection(spouse.Position);
        spouse.doEmote(20);
        try { loc.playSound("dwop"); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("FamilyBond", swallowedEx); }

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        if (string.IsNullOrWhiteSpace(spouseTitle))
            spouseTitle = spouse.displayName ?? spouse.Name;

        var tokens = new
        {
            childName = profile.DisplayName,
            parentTitle,
            spouseParentTitle = spouseTitle,
            spouseName = spouse.displayName ?? spouse.Name
        };

        int maxVariants = mode == "visit_pride" ? 5 : 6;
        int variant = PickNonRepeatingVariant(mode, maxVariants);
        string momKey = mode == "visit_pride"
            ? $"grown_child.mom_bond.visit_pride.v{variant}"
            : $"grown_child.mom_bond.snack.v{variant}";
        string replyKey = mode == "visit_pride"
            ? $"grown_child.mom_bond.visit_reply.v{variant}"
            : $"grown_child.mom_bond.snack_reply.v{variant}";

        string momLine = I18n.Get(momKey, tokens);
        ModEntry.ConversationBridge.ShowCompanionBubble(spouse, momLine, 4200);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, spouse, gameTick, 4200, isPrioritySpeech: false);

        string replyLine = I18n.Get(replyKey, tokens);
        DelayedAction.functionAfterDelay(() =>
        {
            if (!Context.IsWorldReady || Game1.eventUp || childNpc == null || childNpc.IsInvisible || childNpc.isSleeping.Value || childNpc.currentLocation == null)
                return;
            if (spouse == null || spouse.IsInvisible || !ReferenceEquals(childNpc.currentLocation, spouse.currentLocation))
                return;
            childNpc.faceGeneralDirection(spouse.Position);
            childNpc.doEmote(20);
            if (mode == "snack")
            {
                try { childNpc.jump(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("FamilyBond", swallowedEx); }
            }
            ModEntry.ConversationBridge.ShowCompanionBubble(childNpc, replyLine, 4000);
            BubbleBreathingDirector.Instance.RecordSpeech(childNpc.currentLocation, childNpc, ModEntry.CurrentTick, 4000, isPrioritySpeech: false);
        }, 1200);
    }

    private void TriggerPassByMoment(
        GameLocation loc,
        NPC spouse,
        NPC childNpc,
        GrownChildProfile profile,
        Farmer owner,
        string spouseTitle,
        string pairKey,
        ulong gameTick)
    {
        _passByTodayByPair.Add(pairKey);

        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        if (string.IsNullOrWhiteSpace(spouseTitle))
            spouseTitle = spouse.displayName ?? spouse.Name;

        var tokens = new
        {
            childName = profile.DisplayName,
            parentTitle,
            spouseParentTitle = spouseTitle,
            spouseName = spouse.displayName ?? spouse.Name
        };

        int variant = PickNonRepeatingVariant("passby", 5);
        string momLine = I18n.Get($"grown_child.mom_bond.passby_mom.v{variant}", tokens);
        string childLine = I18n.Get($"grown_child.mom_bond.passby_child.v{variant}", tokens);

        // Non-disruptive: NEVER halt either NPC's path!
        spouse.doEmote(Game1.random.Next(2) == 0 ? 20 : 32);
        ModEntry.ConversationBridge.ShowCompanionBubble(spouse, momLine, 3600);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, spouse, gameTick, 3600, isPrioritySpeech: false);

        DelayedAction.functionAfterDelay(() =>
        {
            if (!Context.IsWorldReady || Game1.eventUp || childNpc == null || childNpc.IsInvisible || childNpc.isSleeping.Value || childNpc.currentLocation == null)
                return;
            if (!ReferenceEquals(childNpc.currentLocation, loc))
                return;
            childNpc.doEmote(20);
            ModEntry.ConversationBridge.ShowCompanionBubble(childNpc, childLine, 3500);
            BubbleBreathingDirector.Instance.RecordSpeech(loc, childNpc, ModEntry.CurrentTick, 3500, isPrioritySpeech: false);
        }, 1050);
    }

    private int PickNonRepeatingVariant(string modeKey, int maxVariants)
    {
        if (maxVariants <= 1)
            return 1;
        int last = _lastVariantByMode.TryGetValue(modeKey, out int prev) ? prev : -1;
        int chosen = Game1.random.Next(1, maxVariants + 1);
        if (chosen == last)
            chosen = (chosen % maxVariants) + 1;
        _lastVariantByMode[modeKey] = chosen;
        return chosen;
    }
}
