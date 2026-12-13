using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.8.0 Multi-Child & Sibling Living Moments Service:
/// - Winter Snowball Fights (arcing TemporaryAnimatedSprite snowballs, impact sound, emotes, jumps & funny bubbles).
/// - Spring/Summer/Fall Playful Sibling Challenges & Games (friendly races, high-fives, jumps & teasing bubbles).
/// - Host-authoritative, unified ModEntry.CurrentTick clock (0 Game1.ticks), 0 Harmony patches, 0 RenderTarget2D.
/// - Max 1 spontaneous sibling moment per day when 2+ free siblings are outdoors (Farm or Town) within 10 tiles
///   and the player is watching on the same map.
/// - Includes `vb_gc_siblings <status|spawn_second|banter|snowball|play>` QA helper.
/// </summary>
public sealed class GrownChildSiblingService
{
    public static GrownChildSiblingService Instance { get; } = new();

    private enum SiblingPlayKind
    {
        Snowball,
        PlayfulGame,
        FamilyPride // v9.0 anti-repetition slot for the "family business keeps growing" closing line
    }

    private const int FamilyPrideVariantCount = 3;
    private const double FamilyPrideChance = 0.5;

    private sealed class ActiveSiblingPlaySession
    {
        public SiblingPlayKind Kind { get; init; }
        public string LocationName { get; init; } = string.Empty;
        public string ChildAId { get; init; } = string.Empty;
        public string ChildBId { get; init; } = string.Empty;
        public int Variant { get; init; }
        public int Phase { get; set; } // 0 = throw/challenge A->B, 1 = impact B, 2 = counter B->A, 3 = impact A & laugh
        public ulong NextPhaseTick { get; set; }
    }

    private ActiveSiblingPlaySession? _activeSession;
    private readonly Dictionary<SiblingPlayKind, int> _lastVariantByKind = new();
    private bool _didSpontaneousPlayToday;
    private ulong _nextAmbientCheckTick;

    private GrownChildSiblingService() { }

    public static bool IsSiblingLifeEnabled()
    {
        return GrownChildRegistryService.Instance.IsSystemActive
            && ModEntry.Config?.EnableGrownChildSiblingLife != false;
    }

    public bool IsNpcInActiveSiblingPlay(string? npcName)
    {
        if (_activeSession == null || string.IsNullOrWhiteSpace(npcName))
            return false;
        return string.Equals(_activeSession.ChildAId, npcName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(_activeSession.ChildBId, npcName, StringComparison.OrdinalIgnoreCase);
    }

    public void OnDayStarted()
    {
        _activeSession = null;
        _didSpontaneousPlayToday = false;
        _nextAmbientCheckTick = 0UL;
    }

    public void OnReturnedToTitle()
    {
        _activeSession = null;
        _lastVariantByKind.Clear();
        _didSpontaneousPlayToday = false;
        _nextAmbientCheckTick = 0UL;
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableGrownChildren || !cfg.EnableGrownChildSiblingLife)
        {
            _activeSession = null;
        }
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;
        if (Game1.eventUp)
        {
            _activeSession = null;
            return;
        }

        if (_activeSession != null)
        {
            if (gameTick % 5 == 0)
                TickActivePlaySession(gameTick);
            return;
        }

        if (_didSpontaneousPlayToday || !IsSiblingLifeEnabled())
            return;
        if (gameTick < _nextAmbientCheckTick || gameTick % 90 != 0)
            return;

        _nextAmbientCheckTick = gameTick + 180UL;

        if (Game1.timeOfDay < 800 || Game1.timeOfDay > 1930)
            return;

        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        if (profiles.Count < 2)
            return;

        TryStartSpontaneousSiblingPlay(profiles, gameTick);
    }

    private void TryStartSpontaneousSiblingPlay(IReadOnlyList<GrownChildProfile> profiles, ulong gameTick)
    {
        for (int i = 0; i < profiles.Count; i++)
        {
            var profA = profiles[i];
            if (profA == null) continue;
            var npcA = GetFreeOutdoorSiblingNpc(profA);
            if (npcA?.currentLocation == null) continue;

            for (int j = i + 1; j < profiles.Count; j++)
            {
                var profB = profiles[j];
                if (profB == null) continue;
                var npcB = GetFreeOutdoorSiblingNpc(profB);
                if (npcB?.currentLocation != npcA.currentLocation) continue;

                if (Vector2.Distance(npcA.Tile, npcB.Tile) > 10f)
                    continue;

                var loc = npcA.currentLocation;
                bool playerWatching = Game1.getOnlineFarmers().Any(f =>
                    f?.currentLocation == loc && Vector2.Distance(f.Tile, npcA.Tile) <= 18f);
                if (!playerWatching)
                    continue;

                if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npcA, gameTick)
                    || BubbleBreathingDirector.HasActiveBubble(npcB))
                {
                    continue;
                }

                // Gentle organic trigger chance (~35% per check window) so it feels natural
                if (Game1.random.NextDouble() > 0.35)
                    return;

                bool isWinter = !GrownChildTerritoryHelper.IsAllSeasonTerritory(loc)
                    && string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase);
                _didSpontaneousPlayToday = true;
                StartSiblingPlaySession(
                    loc,
                    npcA,
                    npcB,
                    isWinter ? SiblingPlayKind.Snowball : SiblingPlayKind.PlayfulGame,
                    gameTick);
                return;
            }
        }
    }

    private static NPC? GetFreeOutdoorSiblingNpc(GrownChildProfile profile)
    {
        if (GrownChildControlArbiter.IsBusyForWarpOrRespawn(profile.ChildNpcId))
        {
            return null;
        }

        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (npc == null || npc.IsInvisible || npc.isSleeping.Value || npc.currentLocation == null)
            return null;

        string locName = npc.currentLocation.NameOrUniqueName ?? string.Empty;
        bool isAllowedOutdoorMap = locName is "Farm" or "Town"
            || (npc.currentLocation.IsOutdoors
                && string.Equals(locName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase));
        if (!isAllowedOutdoorMap)
            return null;

        return npc;
    }

    private void StartSiblingPlaySession(GameLocation loc, NPC npcA, NPC npcB, SiblingPlayKind kind, ulong gameTick)
    {
        npcA.controller = null;
        npcA.temporaryController = null;
        npcA.Halt();
        npcB.controller = null;
        npcB.temporaryController = null;
        npcB.Halt();

        npcA.faceGeneralDirection(npcB.Position);
        npcB.faceGeneralDirection(npcA.Position);

        int variant = Game1.random.Next(1, 6);
        if (_lastVariantByKind.TryGetValue(kind, out int lastVar) && variant == lastVar)
            variant = (variant % 5) + 1;
        _lastVariantByKind[kind] = variant;

        _activeSession = new ActiveSiblingPlaySession
        {
            Kind = kind,
            LocationName = loc.NameOrUniqueName ?? string.Empty,
            ChildAId = npcA.Name,
            ChildBId = npcB.Name,
            Variant = variant,
            Phase = 0,
            NextPhaseTick = gameTick
        };

        TickActivePlaySession(gameTick);
    }

    private void TickActivePlaySession(ulong gameTick)
    {
        var s = _activeSession;
        if (s == null || gameTick < s.NextPhaseTick)
            return;

        var npcA = Game1.getCharacterFromName(s.ChildAId, mustBeVillager: false);
        var npcB = Game1.getCharacterFromName(s.ChildBId, mustBeVillager: false);
        var loc = Game1.getLocationFromName(s.LocationName);

        if (npcA == null || npcB == null || loc == null
            || npcA.IsInvisible || npcB.IsInvisible
            || npcA.isSleeping.Value || npcB.isSleeping.Value
            || npcA.currentLocation != loc || npcB.currentLocation != loc
            || GrownChildControlArbiter.IsYieldedToHigherPriority(s.ChildAId, ChildControlOwner.SiblingPlay)
            || GrownChildControlArbiter.IsYieldedToHigherPriority(s.ChildBId, ChildControlOwner.SiblingPlay))
        {
            _activeSession = null;
            return;
        }

        var tokens = new
        {
            childA = npcA.displayName ?? npcA.Name,
            childB = npcB.displayName ?? npcB.Name
        };

        if (s.Kind == SiblingPlayKind.Snowball)
        {
            switch (s.Phase)
            {
                case 0:
                    // Sibling A throws snowball -> Sibling B!
                    npcA.faceGeneralDirection(npcB.Position);
                    npcB.faceGeneralDirection(npcA.Position);
                    npcA.doEmote(32);
                    npcA.jump();
                    PlaySiblingCue(loc, "throw");
                    SpawnSnowballArcSprite(loc, npcA.Position, npcB.Position, flightTicks: 26);
                    s.Phase = 1;
                    s.NextPhaseTick = gameTick + 26UL;
                    break;

                case 1:
                    // Snowball hits Sibling B!
                    PlaySiblingCue(loc, "snowyStep");
                    SpawnSnowballImpactPuff(loc, npcB.Position);
                    npcB.doEmote(16);
                    npcB.jump();
                    string line1 = I18n.Get($"grown_child.sibling.snowball.v{s.Variant}.t1", tokens);
                    ModEntry.ConversationBridge.ShowCompanionBubble(npcB, line1, 3400);
                    BubbleBreathingDirector.Instance.RecordSpeech(loc, npcB, gameTick, 3400, isPrioritySpeech: false);
                    s.Phase = 2;
                    s.NextPhaseTick = gameTick + 85UL;
                    break;

                case 2:
                    // Sibling B counter-throws snowball -> Sibling A!
                    npcB.faceGeneralDirection(npcA.Position);
                    npcA.faceGeneralDirection(npcB.Position);
                    npcB.doEmote(32);
                    npcB.jump();
                    PlaySiblingCue(loc, "throw");
                    SpawnSnowballArcSprite(loc, npcB.Position, npcA.Position, flightTicks: 26);
                    s.Phase = 3;
                    s.NextPhaseTick = gameTick + 26UL;
                    break;

                case 3:
                    // Snowball hits Sibling A -> both laugh!
                    PlaySiblingCue(loc, "snowyStep");
                    SpawnSnowballImpactPuff(loc, npcA.Position);
                    npcA.doEmote(20);
                    npcA.jump();
                    npcB.doEmote(32);
                    string line2 = I18n.Get($"grown_child.sibling.snowball.v{s.Variant}.t2", tokens);
                    ModEntry.ConversationBridge.ShowCompanionBubble(npcA, line2, 3600);
                    BubbleBreathingDirector.Instance.RecordSpeech(loc, npcA, gameTick, 3600, isPrioritySpeech: false);
                    _activeSession = null;
                    break;
            }
        }
        else // Warm-season Playful Sibling Game / Challenge
        {
            switch (s.Phase)
            {
                case 0:
                    npcA.faceGeneralDirection(npcB.Position);
                    npcB.faceGeneralDirection(npcA.Position);
                    npcA.doEmote(32);
                    npcA.jump();
                    PlaySiblingCue(loc, "dwop");
                    string challenge = I18n.Get($"grown_child.sibling.playful.v{s.Variant}.t1", tokens);
                    ModEntry.ConversationBridge.ShowCompanionBubble(npcA, challenge, 3600);
                    BubbleBreathingDirector.Instance.RecordSpeech(loc, npcA, gameTick, 3600, isPrioritySpeech: false);
                    s.Phase = 1;
                    s.NextPhaseTick = gameTick + 85UL;
                    break;

                case 1:
                    npcB.faceGeneralDirection(npcA.Position);
                    npcB.doEmote(56);
                    npcB.jump();
                    npcA.doEmote(20);
                    PlaySiblingCue(loc, "coin");
                    string reply = I18n.Get($"grown_child.sibling.playful.v{s.Variant}.t2", tokens);
                    ModEntry.ConversationBridge.ShowCompanionBubble(npcB, reply, 3600);
                    BubbleBreathingDirector.Instance.RecordSpeech(loc, npcB, gameTick, 3600, isPrioritySpeech: false);
                    // v9.0 Family pride: when the family runs an Act 3 business, sometimes the chat closes with a proud word
                    if (IsAnyFamilyBusinessActive(s.ChildAId, s.ChildBId) && Game1.random.NextDouble() < FamilyPrideChance)
                    {
                        s.Phase = 2;
                        s.NextPhaseTick = gameTick + 95UL;
                    }
                    else
                    {
                        _activeSession = null;
                    }
                    break;

                case 2:
                    npcA.faceGeneralDirection(npcB.Position);
                    npcA.doEmote(20);
                    npcB.doEmote(32);
                    int prideVariant = Game1.random.Next(1, FamilyPrideVariantCount + 1);
                    if (_lastVariantByKind.TryGetValue(SiblingPlayKind.FamilyPride, out int lastPride) && prideVariant == lastPride)
                        prideVariant = (prideVariant % FamilyPrideVariantCount) + 1;
                    _lastVariantByKind[SiblingPlayKind.FamilyPride] = prideVariant;
                    string prideLine = I18n.Get($"grown_child.empire.family_pride.v{prideVariant}", new
                    {
                        parentTitle = ResolveSiblingParentTitle(s.ChildAId)
                    });
                    ModEntry.ConversationBridge.ShowCompanionBubble(npcA, prideLine, 3800);
                    BubbleBreathingDirector.Instance.RecordSpeech(loc, npcA, gameTick, 3800, isPrioritySpeech: false);
                    _activeSession = null;
                    break;
            }
        }
    }

    private static void SpawnSnowballArcSprite(GameLocation loc, Vector2 fromPixel, Vector2 toPixel, int flightTicks)
    {
        try
        {
            Vector2 start = fromPixel + new Vector2(16f, -36f);
            Vector2 end = toPixel + new Vector2(16f, -36f);
            float t = Math.Max(10f, flightTicks);
            float gravity = 0.24f;
            float vx = (end.X - start.X) / t;
            float vy = (end.Y - start.Y - 0.5f * gravity * t * t) / t;

            // Pure white snowball visual from Game1.mouseCursors (0 RenderTarget2D, 100% Android/PC safe)
            var snowball = new TemporaryAnimatedSprite(
                textureName: "LooseSprites\\Cursors",
                sourceRect: new Rectangle(372, 1956, 10, 10),
                animationInterval: t * 16.67f,
                animationLength: 1,
                numberOfLoops: 1,
                position: start,
                flicker: false,
                flipped: false,
                layerDepth: 1f,
                alphaFade: 0f,
                color: Color.White,
                scale: 2.4f,
                scaleChange: 0f,
                rotation: 0f,
                rotationChange: 0.18f)
            {
                motion = new Vector2(vx, vy),
                acceleration = new Vector2(0f, gravity)
            };

            Game1.Multiplayer.broadcastSprites(loc, snowball);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Siblings] Snowball sprite skipped: {ex.Message}", LogLevel.Trace);
        }
    }

    private static void SpawnSnowballImpactPuff(GameLocation loc, Vector2 hitPixel)
    {
        try
        {
            Vector2 center = hitPixel + new Vector2(8f, -32f);
            var puff = new TemporaryAnimatedSprite(
                textureName: "TileSheets\\animations",
                sourceRect: new Rectangle(0, 1856, 64, 64),
                animationInterval: 55f,
                animationLength: 6,
                numberOfLoops: 1,
                position: center - new Vector2(16f, 16f),
                flicker: false,
                flipped: false,
                layerDepth: 1f,
                alphaFade: 0.02f,
                color: Color.White * 0.9f,
                scale: 0.75f,
                scaleChange: 0.02f,
                rotation: 0f,
                rotationChange: 0f);

            Game1.Multiplayer.broadcastSprites(loc, puff);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][Siblings] Snowball impact sprite skipped: {ex.Message}", LogLevel.Trace);
        }
    }

    private static void PlaySiblingCue(GameLocation loc, string cue)
    {
        try { loc.playSound(cue); }
        catch (Exception ex) { ModEntry.ModMonitor?.Log($"[GrownChildren][Siblings] Sound '{cue}' skipped: {ex.Message}", LogLevel.Trace); }
    }

    /// <summary>v9.0 True when either sibling runs an Act 3 family business (expansion active).</summary>
    private static bool IsAnyFamilyBusinessActive(string childAId, string childBId)
    {
        return (GrownChildRegistryService.Instance.TryGetProfile(childAId, out var profA) && profA?.IsExpansionActive == true)
            || (GrownChildRegistryService.Instance.TryGetProfile(childBId, out var profB) && profB?.IsExpansionActive == true);
    }

    private static string ResolveSiblingParentTitle(string childNpcId)
    {
        if (!GrownChildRegistryService.Instance.TryGetProfile(childNpcId, out var prof) || prof == null)
            return GrownChildRegistryService.ResolveEffectiveParentTitle(null, Game1.player);
        var owner = Game1.GetPlayer(prof.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer;
        return GrownChildRegistryService.ResolveEffectiveParentTitle(prof, owner);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // QA Console Command (`vb_gc_siblings`)
    // ─────────────────────────────────────────────────────────────────────────

    public bool HandleQaCommand(string[] args, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first.";
            return false;
        }

        string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "status";
        var reg = GrownChildRegistryService.Instance;
        var profiles = reg.GetAllProfiles();

        switch (sub)
        {
            case "status":
            {
                var lines = new List<string>
                {
                    $"Grown Children Sibling Life: Enabled={IsSiblingLifeEnabled()} | TotalGrownChildren={profiles.Count} | SpontaneousPlayDoneToday={_didSpontaneousPlayToday} | ActivePlay={_activeSession?.Kind.ToString() ?? "None"}"
                };
                foreach (var p in profiles.OrderBy(x => x.SlotIndex))
                {
                    var npc = Game1.getCharacterFromName(p.ChildNpcId, mustBeVillager: false);
                    string locStr = npc?.currentLocation != null ? $"{npc.currentLocation.NameOrUniqueName}@({npc.TilePoint.X},{npc.TilePoint.Y})" : "n/a";
                    string theme = GrownChildHomeDecorService.EnsureThemeAssigned(p, persist: false);
                    string genderLabel = p.Appearance?.IsMale == true ? "Male" : "Female";
                    lines.Add($"  [Slot {p.SlotIndex}] {p.DisplayName} ({p.ChildNpcId}) | Gender={genderLabel} | Pers={p.PersonalityArchetype} | Career={p.CareerPath} | Theme={theme} | Indep={p.IsIndependent} | Married={p.IsMarried} | Pos={locStr}");
                }
                report = string.Join(Environment.NewLine, lines);
                return true;
            }

            case "spawn_second":
            case "spawn_extra":
            {
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                string rawName = args.Length > 1 ? args[1] : string.Empty;
                string genderArg = args.Length > 2 ? args[2] : string.Empty;
                string careerArg = args.Length > 3 ? args[3] : string.Empty;
                return SpawnSiblingForQaInternal(rawName, genderArg, careerArg, out report);
            }

            case "spawn_trio":
            {
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                return SpawnCareerTrioForQa(out report);
            }

            case "banter":
            {
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                return AmbientTownBanterService.Instance.TryTriggerSiblingBanterForQa(out report);
            }

            case "snowball":
            case "play":
            {
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                if (profiles.Count < 2)
                {
                    report = "Need at least 2 grown children. Run `vb_gc_siblings spawn_second [Name] [male|female] [farmer|rancher]` first!";
                    return false;
                }

                var ordered = profiles.OrderBy(p => p.SlotIndex).ToList();
                var npcA = Game1.getCharacterFromName(ordered[0].ChildNpcId, mustBeVillager: false);
                var npcB = Game1.getCharacterFromName(ordered[1].ChildNpcId, mustBeVillager: false);
                var loc = Game1.player.currentLocation;
                if (npcA == null || npcB == null || loc == null)
                {
                    report = "Could not resolve both sibling NPCs in world.";
                    return false;
                }

                Point pt = Game1.player.TilePoint;
                Point tileA = NpcActionExecutor.GetAdjacentWalkableTile(loc, new Point(pt.X - 2, pt.Y + 1), pt, npcA);
                Point tileB = NpcActionExecutor.GetAdjacentWalkableTile(loc, new Point(pt.X + 2, pt.Y + 1), pt, npcB);
                if (tileA == Point.Zero) tileA = new Point(Math.Max(1, pt.X - 2), pt.Y);
                if (tileB == Point.Zero || tileB == tileA) tileB = new Point(pt.X + 2, pt.Y);

                Game1.warpCharacter(npcA, loc.NameOrUniqueName, tileA.ToVector2());
                Game1.warpCharacter(npcB, loc.NameOrUniqueName, tileB.ToVector2());

                var kind = sub == "snowball" ? SiblingPlayKind.Snowball : SiblingPlayKind.PlayfulGame;
                StartSiblingPlaySession(loc, npcA, npcB, kind, ModEntry.CurrentTick);
                report = $"Started sibling {(kind == SiblingPlayKind.Snowball ? "Snowball Fight" : "Playful Challenge")} between '{npcA.displayName}' and '{npcB.displayName}' on '{loc.NameOrUniqueName}'!";
                return true;
            }

            default:
                report = "Usage: vb_gc_siblings <status|spawn_second [Name] [male|female] [farmer|rancher|fisher]|spawn_extra [Name] [male|female] [farmer|rancher|fisher]|spawn_trio|banter|snowball|play>";
                return false;
        }
    }

    private const int MaxQaSimultaneousChildren = 3;

    private static bool SpawnCareerTrioForQa(out string report)
    {
        report = string.Empty;
        var reg = GrownChildRegistryService.Instance;
        var owner = Game1.player;
        if (owner == null)
        {
            report = "No active Host player.";
            return false;
        }

        string[] targetCareers = { "Farmer", "Rancher", "Fisher" };
        var spawnedNotes = new List<string>();

        var ownerProfiles = reg.GetAllProfiles()
            .Where(p => p != null && (p.OwnerFarmerId == owner.UniqueMultiplayerID || !Game1.IsMultiplayer))
            .ToList();

        foreach (string career in targetCareers)
        {
            if (ownerProfiles.Count >= MaxQaSimultaneousChildren)
                break;
            if (ownerProfiles.Any(p => string.Equals(p.CareerPath, career, StringComparison.OrdinalIgnoreCase)))
                continue;

            string defaultGender = career switch
            {
                "Farmer" => "male",
                "Rancher" => "female",
                _ => "male"
            };
            if (!SpawnSiblingForQaInternal(string.Empty, defaultGender, career, out string singleRep))
            {
                report = $"Stopped spawning trio while adding {career}: {singleRep}";
                return false;
            }
            spawnedNotes.Add(singleRep);
            ownerProfiles = reg.GetAllProfiles()
                .Where(p => p != null && (p.OwnerFarmerId == owner.UniqueMultiplayerID || !Game1.IsMultiplayer))
                .ToList();
        }

        var summary = ownerProfiles
            .OrderBy(p => p.SlotIndex)
            .Select(p => $"[Slot {p.SlotIndex}] {p.DisplayName} ({p.CareerPath}, Pers={p.PersonalityArchetype})")
            .ToList();

        GrownChildFamilyStatusService.Instance.InvalidateChildCache();

        report = spawnedNotes.Count > 0
            ? $"QA Trio ready ({ownerProfiles.Count} active children: Farmer + Rancher + Fisher): {string.Join(" | ", summary)}. Clean up anytime with 'vb_gc_live revert' or 'vb_gc_live revert all'."
            : $"QA Trio already active ({ownerProfiles.Count} children): {string.Join(" | ", summary)}.";
        return true;
    }

    private static bool SpawnSiblingForQaInternal(string? rawNameInput, string? genderArgInput, string? careerArgInput, out string report)
    {
        report = string.Empty;
        var reg = GrownChildRegistryService.Instance;
        var owner = Game1.player;
        var existing = reg.GetAllProfiles();

        var ownerExisting = existing
            .Where(p => p != null && (p.OwnerFarmerId == owner.UniqueMultiplayerID || !Game1.IsMultiplayer))
            .ToList();
        if (ownerExisting.Count >= MaxQaSimultaneousChildren)
        {
            report = $"QA limit reached ({ownerExisting.Count}/{MaxQaSimultaneousChildren} active grown children). Run 'vb_gc_live revert' or 'vb_gc_revert_test all' to clean up first.";
            return false;
        }

        string rawName = !string.IsNullOrWhiteSpace(rawNameInput) ? rawNameInput.Trim() : string.Empty;
        string genderArg = (genderArgInput ?? string.Empty).Trim().ToLowerInvariant();
        string careerArg = (careerArgInput ?? string.Empty).Trim().ToLowerInvariant();

        bool isFemale;
        if (GrownChildRegistryService.TryParseGenderArg(genderArg, out bool parsedMale))
            isFemale = !parsedMale;
        else
            isFemale = (ownerExisting.Count % 2 == 1) || (ownerExisting.Count > 0 && ownerExisting[0].Appearance?.IsMale == true && ownerExisting.Count == 1);

        // Pick a free SlotIndex (0, 1, 2)
        int nextSlot = 0;
        var usedSlots = new HashSet<int>(existing.Select(p => p.SlotIndex));
        while (usedSlots.Contains(nextSlot))
            nextSlot++;

        // Spawn a real vanilla toddler inside owner's FarmHouse (preserving 100% save-safety hibernation model!)
        var house = Utility.getHomeOfFarmer(owner) ?? Game1.getLocationFromName("FarmHouse") as FarmHouse;
        if (house == null)
        {
            report = "Could not locate owner's FarmHouse.";
            return false;
        }

        bool IsNameTaken(string candidate) =>
            existing.Any(p => string.Equals(p.DisplayName, candidate, StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.SourceChildName, candidate, StringComparison.OrdinalIgnoreCase))
            || house.characters.OfType<Child>().Any(c => c != null && string.Equals(c.Name, candidate, StringComparison.OrdinalIgnoreCase));

        if (string.IsNullOrWhiteSpace(rawName))
        {
            string[] femaleDefaults = { "Luna", "Maya", "Iris" };
            string[] maleDefaults = { "Leo", "Noah", "Milo" };
            string[] namePool = isFemale ? femaleDefaults : maleDefaults;
            rawName = namePool.FirstOrDefault(n => !IsNameTaken(n))
                ?? namePool[nextSlot % namePool.Length];
            int suffix = 2;
            while (IsNameTaken(rawName))
                rawName = namePool[nextSlot % namePool.Length] + suffix++;
        }

        string career;
        if (careerArg == "rancher") career = "Rancher";
        else if (careerArg == "fisher") career = "Fisher";
        else if (careerArg == "farmer") career = "Farmer";
        else
        {
            // Automatically pick the first missing career from Farmer / Rancher / Fisher
            string[] preferredOrder = { "Farmer", "Rancher", "Fisher" };
            career = preferredOrder.FirstOrDefault(c => !ownerExisting.Any(p => string.Equals(p.CareerPath, c, StringComparison.OrdinalIgnoreCase)))
                ?? preferredOrder[nextSlot % preferredOrder.Length];
        }

        // Pick a personality guaranteed different from existing siblings
        string[] allPersonalities = { "Adventurous", "Scholarly", "Playful", "Cozy", "Shy" };
        var usedPers = new HashSet<string>(existing.Select(p => p.PersonalityArchetype ?? string.Empty), StringComparer.OrdinalIgnoreCase);
        string chosenPers = allPersonalities.FirstOrDefault(p => !usedPers.Contains(p)) ?? allPersonalities[nextSlot % allPersonalities.Length];

        Point spawnTile = GrownChildRegistryService.ResolveSafeGrownChildSpawnTile(house, nextSlot);
        var toddler = new Child(rawName, isMale: !isFemale, isDarkSkinned: false, owner)
        {
            Age = Child.toddler,
            daysOld = { Value = 56 },
            Gender = isFemale ? Gender.Female : Gender.Male
        };
        toddler.modData[GrownChildLiveQaService.QaTempChildModDataKey] = "true";
        toddler.setTileLocation(spawnTile.ToVector2());
        house.characters.Add(toddler);

        string cleanIdName = new string(rawName.Where(char.IsLetterOrDigit).ToArray());
        if (string.IsNullOrWhiteSpace(cleanIdName))
            cleanIdName = $"Child{nextSlot + 1}";
        string childNpcId = $"VB_Child_{cleanIdName}_{nextSlot}";

        int[] femaleHairs = { 18, 17, 25 };
        int[] maleHairs = { 4, 7, 11 };
        string[] hairColors = { "#5A3825", "#B85C38", "#2B3A4A" };
        string[] shirtTints = { "#7A9E7E", "#3B6E8C", "#C87D55" };

        var profile = new GrownChildProfile
        {
            ChildNpcId = childNpcId,
            DisplayName = rawName,
            SourceChildName = rawName,
            OwnerFarmerId = owner.UniqueMultiplayerID,
            SlotIndex = nextSlot,
            PersonalityArchetype = chosenPers,
            CareerPath = career,
            CaveArchetype = chosenPers == "Adventurous" ? "Vanguard" : (chosenPers == "Scholarly" ? "TechnicalArcane" : "SupportHealer"),
            Appearance = new GrownChildAppearance
            {
                IsMale = !isFemale,
                Pronouns = isFemale ? "Female" : "Male",
                SkinIndex = 0,
                HairStyle = isFemale ? femaleHairs[nextSlot % femaleHairs.Length] : maleHairs[nextSlot % maleHairs.Length],
                HairColorHex = hairColors[nextSlot % hairColors.Length],
                ShirtId = GrownChildSpriteBaker.ResolveDefaultDyeableShirtId(isMale: !isFemale),
                ShirtTintHex = shirtTints[nextSlot % shirtTints.Length],
                PantsColorHex = "#2F3E46"
            },
            HomeLocationName = house.NameOrUniqueName ?? "FarmHouse",
            OriginalChildTileX = spawnTile.X,
            OriginalChildTileY = spawnTile.Y,
            GrowthStage = 1,
            ThankYouScenePlayed = true
        };
        GrownChildRegistryService.ComputeDeterministicBirthday(56 + nextSlot * 9, out string bSeason, out int bDay);
        profile.BirthdaySeason = bSeason;
        profile.BirthdayDay = bDay;

        if (!reg.PromoteVanillaChild(owner, toddler, nextSlot, profile, out string promMsg))
        {
            house.characters.Remove(toddler);
            report = $"Failed to promote QA sibling '{rawName}': {promMsg}";
            return false;
        }

        string assignedTheme = GrownChildHomeDecorService.EnsureThemeAssigned(profile, persist: true);
        GrownChildFamilyStatusService.Instance.InvalidateChildCache();

        // Bring the new sibling right beside the player on their current map with distinct SlotIndex offset!
        var curLoc = owner.currentLocation;
        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        if (curLoc != null && npc != null)
        {
            int offsetX = nextSlot switch { 0 => -2, 1 => 2, _ => 0 };
            int offsetY = nextSlot == 2 ? 2 : 1;
            Point near = NpcActionExecutor.GetAdjacentWalkableTile(curLoc, new Point(owner.TilePoint.X + offsetX, owner.TilePoint.Y + offsetY), owner.TilePoint, npc);
            if (near != Point.Zero)
                Game1.warpCharacter(npc, curLoc.NameOrUniqueName, near.ToVector2());
        }

        report = $"Spawned & promoted QA child #{nextSlot + 1}: '{profile.DisplayName}' ({profile.ChildNpcId}) | Gender={(isFemale ? "Female" : "Male")} | Personality={profile.PersonalityArchetype} | Career={profile.CareerPath} | DecorTheme={assignedTheme}.";
        return true;
    }
}
