namespace ValleyBuddies.Systems.LivingEvents;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

/// <summary>
/// 20 dynamic outdoor seasonal visual activities (5 per season: spring, summer, fall, winter)
/// executed organically by active companions or wandering outdoor villagers.
/// Zero permanent map/save impact; uses only TemporaryAnimatedSprites & verified cues.
/// </summary>
public sealed class SeasonalActivitiesService
{
    public static SeasonalActivitiesService Instance { get; } = new();

    private const ulong ScanIntervalTicks = 120UL;
    private const ulong GlobalCooldownTicks = 4800UL; // 80s base (scaled by pacing)
    private const ulong PerNpcCooldownTicks = 7200UL; // ~2 min per NPC

    private ulong _globalCooldownUntilTick;
    private readonly Dictionary<string, ulong> _npcCooldownUntilTick = new(StringComparer.OrdinalIgnoreCase);

    public void ResetDaily()
    {
        _globalCooldownUntilTick = 0UL;
        _npcCooldownUntilTick.Clear();
    }

    public void ResetAll() => ResetDaily();

    public void CancelIfDisabled(Config.ActionsConfig? cfg)
    {
        if (cfg != null && (!cfg.EnableMod || !cfg.EnableSeasonalActivities || cfg.QuietPhotoMode))
        {
            _globalCooldownUntilTick = 0UL;
        }
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.paused) return;
        if (!Context.IsMultiplayer && Game1.activeClickableMenu != null) return;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.EnableSeasonalActivities == false || ModEntry.Config?.QuietPhotoMode == true) return;
        if (gameTick % ScanIntervalTicks != 0) return;
        if (gameTick < _globalCooldownUntilTick) return;

        if (Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday || Game1.eventUp) return;
        if (Game1.CurrentEvent != null && !Game1.CurrentEvent.isWedding) return;

        double paceFactor = Math.Clamp(ValleyPacingDirector.Instance.ProbabilityFactor, 0.35, 1.8);
        if (Game1.random.NextDouble() > 0.13 * paceFactor)
            return;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            var loc = farmer?.currentLocation;
            if (loc == null || !loc.IsOutdoors || loc.currentEvent != null) continue;
            // v9.5.0 (S-06): Umbra maps / NPCs stay silent until Eternal Dawn
            if (UmbraPreDawnGate.IsSuppressedLocation(loc)) continue;

            var candidate = FindEligibleOutdoorNpc(loc, farmer!, gameTick);
            if (candidate == null || UmbraPreDawnGate.IsSuppressedNpc(candidate)) continue;
            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, candidate, gameTick))
                continue;

            string season = LocationClimateHelper.GetEffectiveSeasonKey(loc);
            if (season is not ("spring" or "summer" or "fall" or "winter"))
                season = Game1.currentSeason?.ToLowerInvariant() ?? "spring";

            // only what goes with this hour and this weather: no butterflies in the rain and no fireflies at noon
            var possible = Enumerable.Range(1, 5).Where(each => LineMoment.Fits($"seasonal.{season}.action{each}", candidate, loc) && !LineMoment.WasSaidToday("town", $"seasonal.{season}.action{each}")).ToList();
            if (possible.Count == 0)
                continue;
            int actionIndex = possible[Game1.random.Next(possible.Count)];
            if (ExecuteSeasonalAction(candidate, farmer!, loc, season, actionIndex))
            {
                ulong cooldown = (ulong)Math.Round(GlobalCooldownTicks / paceFactor);
                _globalCooldownUntilTick = gameTick + cooldown;
                _npcCooldownUntilTick[candidate.Name] = gameTick + PerNpcCooldownTicks;
                return;
            }
        }
    }

    public bool TryTriggerTestSeasonal(string? seasonArg, int? actionNum, string? npcName, out string report)
    {
        if (!Context.IsWorldReady || Game1.player?.currentLocation == null)
        {
            report = "You must be in a loaded world to run vb_test_seasonal.";
            return false;
        }

        var loc = Game1.player.currentLocation;
        string season = !string.IsNullOrWhiteSpace(seasonArg)
            ? seasonArg.Trim().ToLowerInvariant()
            : LocationClimateHelper.GetEffectiveSeasonKey(loc);

        if (season is not ("spring" or "summer" or "fall" or "winter"))
        {
            report = $"Invalid season '{season}'. Expected spring, summer, fall, or winter.";
            return false;
        }

        int idx = actionNum.HasValue ? Math.Clamp(actionNum.Value, 1, 5) : Game1.random.Next(1, 6);

        NPC? target = !string.IsNullOrWhiteSpace(npcName) ? Game1.getCharacterFromName(npcName) : null;
        if (target == null)
        {
            target = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(Game1.player.UniqueMultiplayerID)
                ?? loc.characters
                    .Where(c => c != null && c.IsVillager && !c.IsInvisible)
                    .OrderBy(c => Vector2.DistanceSquared(c.Tile, Game1.player.Tile))
                    .FirstOrDefault();
        }

        if (target == null)
        {
            report = $"No villager found in '{loc.NameOrUniqueName}'. Pass an NPC name or walk near someone.";
            return false;
        }

        ExecuteSeasonalAction(target, Game1.player, target.currentLocation ?? loc, season, idx);
        report = $"Executed seasonal action [{season} #{idx}] for {target.Name} at {(target.currentLocation ?? loc).NameOrUniqueName}.";
        return true;
    }

    private NPC? FindEligibleOutdoorNpc(GameLocation loc, Farmer farmer, ulong gameTick)
    {
        var follower = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(farmer.UniqueMultiplayerID);
        if (follower != null && follower.currentLocation == loc && Vector2.DistanceSquared(follower.Tile, farmer.Tile) <= 64f
            && (!(_npcCooldownUntilTick.TryGetValue(follower.Name, out ulong fu) && gameTick < fu))
            && Game1.random.NextDouble() < 0.55)
        {
            return follower;
        }

        return loc.characters
            .Where(npc => npc != null && npc.IsVillager && !npc.IsInvisible && !npc.isSleeping.Value
                && Vector2.DistanceSquared(npc.Tile, farmer.Tile) <= 144f
                && (!_npcCooldownUntilTick.TryGetValue(npc.Name, out ulong until) || gameTick >= until)
                && !ShopDutyDetector.IsShopkeeperOnDuty(npc, loc)
                && !AmbientTownBanterService.Instance.IsNpcInActiveBanter(npc.Name)
                && !LivingTownVignetteService.Instance.IsNpcInActiveVignette(npc.Name)
                && !NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(npc.Name, out _))
            .OrderBy(_ => Game1.random.Next())
            .FirstOrDefault();
    }

    private static bool ExecuteSeasonalAction(NPC npc, Farmer viewer, GameLocation loc, string season, int actionIndex)
    {
        if (season == "winter" && !LocationClimateHelper.IsColdOrWinterAllowed(loc))
            season = "summer";

        if (LocationClimateHelper.IsDesertOrArid(loc))
        {
            // En el desierto evitar hojas otoñales, lanzar piedras al agua, nieve o luciérnagas; usar solo sombra/limonada (2) o mirar nubes (4).
            season = "summer";
            if (actionIndex is not (2 or 4))
                actionIndex = Game1.random.Next(2) == 0 ? 2 : 4;
        }

        // v9.3.12 The skipping-pebble line (spring #4) needs water nearby: otherwise re-pick a dry spring action (1-3)
        if (season == "spring" && actionIndex == 4 && !TryFindNearbyWaterPixel(loc, npc.TilePoint, out _))
        {
            if (!LineMoment.Fits("seasonal.spring.action1", npc, loc))
                return false;
            actionIndex = Game1.random.Next(1, 3);
        }

        string pName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, viewer);
        string key = $"seasonal.{season}.action{actionIndex}";
        LineMoment.IsNewToday("town", key);

        switch (season)
        {
            case "spring":
                ExecuteSpringAction(npc, loc, actionIndex);
                break;
            case "summer":
                ExecuteSummerAction(npc, loc, actionIndex);
                break;
            case "fall":
                ExecuteFallAction(npc, loc, actionIndex);
                break;
            case "winter":
                ExecuteWinterAction(npc, viewer, loc, actionIndex);
                break;
            default:
                return false;
        }

        string line = I18n.Get(key, new { playerName = pName, npcName = npc.displayName });
        if (!string.IsNullOrWhiteSpace(line) && line != key)
        {
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3600);
            BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, ModEntry.CurrentTick, 3600);
        }

        return true;
    }

    private static void ExecuteSpringAction(NPC npc, GameLocation loc, int idx)
    {
        switch (idx)
        {
            case 1: // Soplar dientes de león
                LivingVisualFxService.SpawnDandelionPuffs(loc, npc.Position);
                npc.doEmote(32);
                break;
            case 2: // Tejer corona de flores
                LivingVisualFxService.SpawnPetalShower(loc, npc.Position, greenLeaves: false);
                npc.doEmote(20);
                break;
            case 3: // Seguir una mariposa
                LivingVisualFxService.SpawnButterflyFlutter(loc, npc.Position);
                npc.jumpWithoutSound(3f);
                npc.doEmote(32);
                break;
            case 4: // Lanzar piedritas al agua o oler flores
                if (TryFindNearbyWaterPixel(loc, npc.TilePoint, out Vector2 waterPixel))
                    LivingVisualFxService.LaunchSkippingPebble(loc, npc.getStandingPosition(), waterPixel);
                else
                    LivingVisualFxService.SpawnPetalShower(loc, npc.Position, greenLeaves: false);
                npc.doEmote(20);
                break;
            default: // Atrapar pétalos en el viento
                LivingVisualFxService.SpawnPetalShower(loc, npc.Position, greenLeaves: false);
                npc.faceDirection((npc.FacingDirection + 1) % 4);
                npc.jumpWithoutSound(2.5f);
                npc.doEmote(32);
                break;
        }
    }

    private static void ExecuteSummerAction(NPC npc, GameLocation loc, int idx)
    {
        switch (idx)
        {
            case 1: // Pompas de jabón al sol
                LivingVisualFxService.SpawnSoapBubbles(loc, npc.Position, count: 5);
                npc.doEmote(32);
                break;
            case 2: // Abanicarse / beber limonada fría
                LivingVisualFxService.PlaySafeSound(loc, "gulp");
                npc.doEmote(28);
                LivingVisualFxService.ScheduleAfterTicks(40, () =>
                {
                    if (npc.currentLocation == loc) npc.doEmote(32);
                });
                break;
            case 3: // Rebotar pelota / concha en arco
                LivingVisualFxService.LaunchParabolicSnowball(loc, npc.getStandingPosition(), npc.getStandingPosition() + new Vector2(40f, -8f), null);
                LivingVisualFxService.PlaySafeSound(loc, "thudStep");
                npc.jumpWithoutSound(2.8f);
                npc.doEmote(32);
                break;
            case 4: // Mirar formas en las nubes
                npc.faceDirection(0);
                npc.doEmote(8);
                LivingVisualFxService.ScheduleAfterTicks(35, () =>
                {
                    if (npc.currentLocation == loc) npc.doEmote(32);
                });
                break;
            default: // Luciérnagas de tarde cálida
                LivingVisualFxService.SpawnFirefliesSwarm(loc, npc.Position, count: 6);
                npc.doEmote(20);
                break;
        }
    }

    private static void ExecuteFallAction(NPC npc, GameLocation loc, int idx)
    {
        switch (idx)
        {
            case 1: // Lanzar hojas secas al aire
                npc.jumpWithoutSound(3.2f);
                LivingVisualFxService.SpawnAutumnLeafExplosion(loc, npc.Position);
                npc.doEmote(32);
                break;
            case 2: // Castañas calientes / bebida especiada
                LivingVisualFxService.SpawnWarmSteam(loc, npc.Position);
                LivingVisualFxService.PlaySafeSound(loc, "gulp");
                npc.doEmote(20);
                break;
            case 3: // Atrapar una hoja cayendo
                LivingVisualFxService.SpawnAutumnLeafExplosion(loc, npc.Position + new Vector2(0f, -48f));
                LivingVisualFxService.PlaySafeSound(loc, "shiny4");
                npc.doEmote(32);
                break;
            case 4: // Recoger bellotas / piñas
                LivingVisualFxService.SpawnDustPuff(loc, npc.Position);
                LivingVisualFxService.PlaySafeSound(loc, "dirtyHit");
                npc.doEmote(20);
                break;
            default: // Escalofrío de brisa fresca
                npc.shake(320);
                LivingVisualFxService.SpawnColdBreathPuff(loc, npc.Position);
                npc.doEmote(32);
                break;
        }
    }

    private static void ExecuteWinterAction(NPC npc, Farmer viewer, GameLocation loc, int idx)
    {
        if (!LocationClimateHelper.IsColdOrWinterAllowed(loc))
        {
            ExecuteSummerAction(npc, loc, idx);
            return;
        }

        switch (idx)
        {
            case 1: // Lanzar bola de nieve voladora real hacia jugador o vecino
                Character target = (viewer.currentLocation == loc && Vector2.Distance(npc.Tile, viewer.Tile) <= 7.5f)
                    ? viewer
                    : (Character?)loc.characters.FirstOrDefault(c => c != null && c != npc && c.IsVillager && Vector2.Distance(npc.Tile, c.Tile) <= 7.5f) ?? viewer;
                npc.faceGeneralDirection(target.Position);
                LivingVisualFxService.LaunchParabolicSnowball(loc, npc.getStandingPosition(), target.getStandingPosition(), target, spawnHeartLaugh: true);
                break;
            case 2: // Construir mini muñeco de nieve temporal (TAS efímero 20s, 0 save)
                Vector2 sideTile = npc.Tile + new Vector2(npc.FacingDirection == 3 ? -1f : 1f, 0f);
                LivingVisualFxService.SpawnTemporarySnowmanSprite(loc, sideTile);
                npc.doEmote(32);
                break;
            case 3: // Atrapar copos de nieve mirando al cielo
                npc.faceDirection(2);
                LivingVisualFxService.SpawnSnowballExplosion(loc, npc.Position + new Vector2(0f, -72f));
                npc.doEmote(20);
                break;
            case 4: // Vaho helado + chocolate caliente
                LivingVisualFxService.SpawnColdBreathPuff(loc, npc.Position);
                LivingVisualFxService.ScheduleAfterTicks(35, () =>
                {
                    if (npc.currentLocation != loc) return;
                    LivingVisualFxService.SpawnWarmSteam(loc, npc.Position);
                    LivingVisualFxService.PlaySafeSound(loc, "gulp");
                    npc.doEmote(20);
                });
                break;
            default: // Saltitos de ángel de nieve
                npc.jumpWithoutSound(3.0f);
                LivingVisualFxService.SpawnSnowAngelSparks(loc, npc.Position);
                npc.doEmote(32);
                break;
        }
    }

    private static bool TryFindNearbyWaterPixel(GameLocation loc, Point origin, out Vector2 waterPixel)
    {
        for (int dy = -3; dy <= 3; dy++)
        {
            for (int dx = -3; dx <= 3; dx++)
            {
                int tx = origin.X + dx;
                int ty = origin.Y + dy;
                if (loc.isWaterTile(tx, ty))
                {
                    waterPixel = new Vector2(tx * 64f + 32f, ty * 64f + 32f);
                    return true;
                }
            }
        }
        waterPixel = Vector2.Zero;
        return false;
    }
}
