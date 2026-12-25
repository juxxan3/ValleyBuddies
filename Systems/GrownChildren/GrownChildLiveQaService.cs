using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.4.0 End-to-End 12-Step Linear Live QA Campaign Service (`vb_gc_live`):
/// Guides the player step-by-step from Step 1 (toddler) through Step 12 covering all 3 careers
/// (Farmer, Rancher, Fisher), synced sleep + `vb_gc_live next` progression without skipped steps,
/// Act 3 "Grand Expansion" multitask &amp; autonomous estate construction (Fish Pond / Shed / patio),
/// and multi-farm acceleration + unambiguous QA cleanup (`vb_gc_live revert [all]`).
/// </summary>
public sealed class GrownChildLiveQaService
{
    public static GrownChildLiveQaService Instance { get; } = new();

    public const string QaTempChildModDataKey = "Juxxan.ValleyBuddies/QaTemporaryChild";
    public const string QaTempBuildingModDataKey = "Juxxan.ValleyBuddies/QaTemporaryBuilding";

    private const int TotalSteps = 12;

    private GrownChildLiveQaService() { }

    public bool IsActive => Context.IsWorldReady && GrownChildRegistryService.Instance.GetLiveQaState().IsActive;

    public int GetCurrentDayStep() => Context.IsWorldReady ? GrownChildRegistryService.Instance.GetLiveQaState().CurrentDayStep : 0;

    private static readonly string[] StepDescriptions =
    {
        "Paso 1/12: Infante listo en casa -> 'vb_gc_live next' para abrir la Cinemática de Crecimiento y el Creador.",
        "Paso 2/12: Crecimiento y Año 1 en casa cuidando la granja -> 'vb_gc_live next' para que pida su Casita Inicial.",
        "Paso 3/12: Petición de Casita Inicial con Robin (o Isla Jengibre) -> acepta y construye o ejecuta 'vb_gc_live next'.",
        "Paso 4/12: Casita lista + Escena de Agradecimiento + arranque físico de vocación (Huerto, Gallinero o Pesca).",
        "Paso 5/12: Crecimiento a Etapa 3, cosecha/ventas/compras, decoración inicial y progreso de vocación (Establo o Caña Fibra).",
        "Paso 6/12: Meta de ahorros alcanzada -> el hijo camina hacia ti para pedir su Casita Grande con Cocina.",
        "Paso 7/12: Ampliación real a Casita Grande (FarmHouse1) con cocina funcional y decoración completa de las 4 zonas.",
        "Paso 8/12: Visita sorpresa de cortejo ayudando y siguiendo a tu hijo en su territorio.",
        "Paso 9/12: Anuncio de amor y petición de bendición para casarse.",
        "Paso 10/12: Boda Real en la Plaza de Pueblo Pelícano con Lewis y vida de casados.",
        "Paso 11/12: Acto 3 'La Gran Expansión' (112 días) -> propuesta de multitarea y selector aéreo de TerritoryBounds.",
        "Paso 12/12: Obras Autónomas (Estanque de peces / Cobertizo / Patio artesanal), carta al buzón y motor dual 60 FPS."
    };

    /// <summary>
    /// Runs BEFORE Independence/Registry/GrowthTrigger/Economy/Ranch/Marriage/Estate OnDayStarted:
    /// strictly manual step control — NEVER auto-advances CurrentDayStep on sleep and NEVER auto-accelerates
    /// Robin's real 2-day vanilla construction times (use 'vb_gc_live next' to advance steps and optional
    /// 'vb_gc_live finish_build' to accelerate constructions manually).
    /// </summary>
    public void PrepareMorningBeforeServices()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;
        var state = GrownChildRegistryService.Instance.GetLiveQaState();
        if (!state.IsActive)
            return;

        var profile = ResolveLiveProfile(state);
        if (profile != null)
        {
            string normalizedCareer = GrownChildCareerRegistry.NormalizeCareerId(profile.CareerPath);
            bool changed = !string.Equals(state.TargetChildNpcId, profile.ChildNpcId, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(state.PreferredCareer, normalizedCareer, StringComparison.OrdinalIgnoreCase);
            if (changed)
            {
                state.TargetChildNpcId = profile.ChildNpcId;
                // Always respect the career the player chose in the Creator!
                state.PreferredCareer = normalizedCareer;
                GrownChildRegistryService.Instance.SaveLiveQaState();
            }
        }
    }

    /// <summary>
    /// Runs AFTER morning services initialize: keeps current step untouched across sleep so each day plays naturally.
    /// </summary>
    public void OnDayStartedAfterServices()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        var state = GrownChildRegistryService.Instance.GetLiveQaState();
        if (!state.IsActive)
            return;

        var profile = ResolveLiveProfile(state);
        if (profile != null)
        {
            state.TargetChildNpcId = profile.ChildNpcId;
            state.PreferredCareer = GrownChildCareerRegistry.NormalizeCareerId(profile.CareerPath);
            if (profile.IsIndependent && profile.IsRancher)
                GrownChildRanchService.Instance.EnsureStarterAnimalsAndGrowth(profile);
        }

        AnnounceDayStep(state.CurrentDayStep, profile, state);
    }

    private static int AccelerateChildConstructions()
    {
        var buildableLocs = GrownChildIndependenceService.GetAllBuildableOutdoorLocations();
        int acceleratedCount = 0;

        for (int li = 0; li < buildableLocs.Count; li++)
        {
            var loc = buildableLocs[li];
            if (loc?.buildings == null)
                continue;

            for (int bi = 0; bi < loc.buildings.Count; bi++)
            {
                var b = loc.buildings[bi];
                if (b == null)
                    continue;

                bool isChildBuilding = GrownChildBuildingCatalogService.IsChildCottage(b)
                    || (b.modData != null && (b.modData.ContainsKey(GrownChildRanchService.RanchOwnerModDataKey)
                        || b.modData.ContainsKey(GrownChildEstateBuilderService.EstateOwnerModDataKey)));
                if (!isChildBuilding)
                    continue;

                if (b.daysOfConstructionLeft.Value > 0)
                {
                    try
                    {
                        b.daysOfConstructionLeft.Value = 1;
                        b.FinishConstruction();
                    }
                    catch (Exception swallowedEx) { GrownChildDiag.Ignored("LiveQa", swallowedEx); }
                    if (b.daysOfConstructionLeft.Value > 0)
                        b.daysOfConstructionLeft.Value = 0;
                    acceleratedCount++;
                }

                if (b.daysUntilUpgrade.Value > 0 && !string.IsNullOrWhiteSpace(b.upgradeName.Value))
                {
                    try
                    {
                        b.daysUntilUpgrade.Value = 1;
                        b.FinishConstruction();
                    }
                    catch (Exception swallowedEx) { GrownChildDiag.Ignored("LiveQa", swallowedEx); }
                    if (b.daysUntilUpgrade.Value > 0)
                        b.daysUntilUpgrade.Value = 0;
                    acceleratedCount++;
                }
            }
        }

        if (acceleratedCount > 0)
        {
            try { Game1.netWorldState.Value?.UpdateUnderConstruction(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("LiveQa", swallowedEx); }
            GrownChildIndependenceService.Instance.ReconcileCottagesOnFarm();
            GrownChildRanchService.Instance.ReconcileRanchBuildingsOnFarm();
            GrownChildEstateBuilderService.Instance.ReconcileAllCompletedEstateBuildings();
            foreach (var p in GrownChildRegistryService.Instance.GetAllProfiles())
            {
                if (p != null && p.IsIndependent && p.IsRancher)
                    GrownChildRanchService.Instance.EnsureStarterAnimalsAndGrowth(p);
            }
        }

        return acceleratedCount;
    }

    private static bool FinishChildConstructionsManually(out string report)
    {
        if (!Context.IsMainPlayer)
        {
            report = "Host-only command.";
            return false;
        }

        int finished = AccelerateChildConstructions();
        if (finished <= 0)
        {
            report = "No hay obras ni mejoras de hijos en construcción actualmente.";
            return true;
        }

        report = $"Se finalizaron manualmente {finished} obra(s)/mejora(s) de hijos y se reconciliaron edificios y animales.";
        return true;
    }

    public bool HandleCommand(string[] args, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first.";
            return false;
        }

        string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "status";
        return sub switch
        {
            "start" => StartCampaign(args, out report),
            "next" => AdvanceStepNow(out report),
            "finish_build" => FinishChildConstructionsManually(out report),
            "sibling" => SpawnAndPlaySibling(args, out report),
            "status" => GetStatusReport(out report),
            "off" => StopCampaignKeepProgress(out report),
            "revert" => RevertCampaignCleanly(
                wipeAllOwnerChildren: args.Length > 1 && string.Equals(args[1].Trim(), "all", StringComparison.OrdinalIgnoreCase),
                out report),
            _ => FailUsage(out report)
        };
    }

    private static bool FailUsage(out string report)
    {
        report = "Usage: vb_gc_live <start <Name> <male|female> <farmer|rancher|fisher> | next | finish_build | sibling [Name2] | status | off | revert [all]>";
        return false;
    }

    private static string ParseCareerToken(string? tok)
    {
        if (string.IsNullOrWhiteSpace(tok))
            return string.Empty;

        string low = tok.Trim().ToLowerInvariant();
        if (low is "rancher" or "ranchero" or "ranchera" or "ganadero" or "ganadera")
            return "Rancher";
        if (low is "fisher" or "pescador" or "pescadora" or "fishing" or "angler")
            return "Fisher";
        if (low is "farmer" or "granjero" or "granjera" or "agricultor" or "agricultora")
            return "Farmer";
        if (GrownChildCareerRegistry.IsValidCareerId(tok))
            return GrownChildCareerRegistry.NormalizeCareerId(tok);
        return string.Empty;
    }

    private bool StartCampaign(string[] args, out string report)
    {
        if (!Context.IsMainPlayer)
        {
            report = "Host-only command.";
            return false;
        }

        // Automatically wipe any prior active QA campaign or leftover QA-tagged entities before starting clean!
        var existingState = GrownChildRegistryService.Instance.GetLiveQaState();
        bool hasLeftoverQa = existingState.IsActive
            || HasAnyQaTaggedEntitiesInWorld();
        if (hasLeftoverQa)
        {
            RevertCampaignCleanly(wipeAllOwnerChildren: false, out _);
        }

        string name = (args.Length > 1 && !string.IsNullOrWhiteSpace(args[1]))
            ? args[1].Trim()
            : I18n.Get("grown_child.creator.default_name");
        if (name.Length > 24) name = name.Substring(0, 24);

        bool isMale = true;
        string career = "Farmer";
        for (int i = 2; i < args.Length; i++)
        {
            string tok = (args[i] ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(tok))
                continue;
            if (GrownChildRegistryService.TryParseGenderArg(tok, out bool parsedMale))
            {
                isMale = parsedMale;
                continue;
            }
            string parsedCareer = ParseCareerToken(tok);
            if (!string.IsNullOrWhiteSpace(parsedCareer))
                career = parsedCareer;
        }

        var house = Utility.getHomeOfFarmer(Game1.player);
        if (house == null)
        {
            report = "FarmHouse not found.";
            return false;
        }

        var state = GrownChildRegistryService.Instance.GetLiveQaState();
        state.OriginalDaysAsToddler = ModEntry.Config?.DaysAsToddlerBeforeGrowth ?? 56;
        state.OriginalDaysBeforeIndependence = ModEntry.Config?.DaysBeforeIndependenceRequest ?? 56;
        state.OriginalBigCottageGoal = ModEntry.Config?.ChildBigCottageSavingsGoal ?? 10000;

        // Spawn 1 clean temporary toddler (Age=3, daysOld=90, tagged QaTempChildModDataKey) without promoting yet!
        Point spawnTile = Point.Zero;
        try { spawnTile = house.getRandomOpenPointInHouse(Game1.random); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("LiveQa", swallowedEx); }
        if (spawnTile == Point.Zero)
        {
            Point entry = house.getEntryLocation();
            spawnTile = new Point(entry.X, Math.Max(1, entry.Y - 2));
        }

        var child = new Child(name, isMale: isMale, isDarkSkinned: false, Game1.player)
        {
            Age = 3,
            Gender = isMale ? Gender.Male : Gender.Female
        };
        child.daysOld.Value = 90;
        child.modData[QaTempChildModDataKey] = "true";
        child.currentLocation = house;
        child.setTileLocation(spawnTile.ToVector2());
        try { child.reloadSprite(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("LiveQa", swallowedEx); }
        house.characters.Add(child);

        state.IsActive = true;
        state.CurrentDayStep = 1;
        state.LastAppliedActionStep = 1;
        state.TargetChildName = name;
        state.TargetChildNpcId = string.Empty;
        state.PreferredCareer = GrownChildCareerRegistry.NormalizeCareerId(career);
        state.SpawnedTemporaryToddler = true;
        GrownChildRegistryService.Instance.SaveLiveQaState();

        AnnounceDayStep(1, null, state);
        report = $"[LiveQA Paso 1/{TotalSteps}] Infante temporal '{name}' creado en FarmHouse ({(isMale ? "Male" : "Female")}, {state.PreferredCareer}). Verás al pequeño en casa -> escribe 'vb_gc_live next' para el Paso 2 (Cinemática de Crecimiento y Creador).";
        return true;
    }

    private bool AdvanceStepNow(out string report)
    {
        if (!Context.IsMainPlayer)
        {
            report = "Host-only command.";
            return false;
        }

        var state = GrownChildRegistryService.Instance.GetLiveQaState();
        if (!state.IsActive)
        {
            report = "La campaña LiveQA no está activa. Iníciala con: vb_gc_live start <Nombre> <male|female> <farmer|rancher|fisher>";
            return false;
        }

        var reg = GrownChildRegistryService.Instance;
        var profile = ResolveLiveProfile(state);
        if (profile != null)
        {
            state.TargetChildNpcId = profile.ChildNpcId;
            // NEVER overwrite the career chosen by the player in the Creator; sync PreferredCareer from profile!
            state.PreferredCareer = GrownChildCareerRegistry.NormalizeCareerId(profile.CareerPath);
        }

        int curStep = Math.Clamp(state.CurrentDayStep, 1, TotalSteps);

        // ── PASO 1 -> 2: Crecimiento (Cinemática en Pantalla Negra -> Creador) ──
        if (profile == null)
        {
            if (GrownChildGrowthTriggerService.Instance.TryTriggerGrowthCutsceneForQa(out string cutRep))
            {
                report = $"[LiveQA Paso 1/{TotalSteps}] {cutRep} Personaliza apariencia y vocación en el Creador y confirma; después escribe 'vb_gc_live next' para entrar al Paso 2 (Año 1 en casa).";
                return true;
            }
            report = $"[LiveQA Paso 1/{TotalSteps}] No se pudo abrir la cinemática de crecimiento: {cutRep}";
            return false;
        }

        // Anti-skip rule:
        // 1) If Step 4 still has a pending Thank-You Scene, run Step 4 actions & trigger Thank-You instead of skipping to Step 5!
        if (curStep == 4 && profile.IsIndependent && !profile.ThankYouScenePlayed)
        {
            return ExecuteStepLiveActions(4, state, profile, fromMorningSleep: false, out report);
        }

        // 2) If current step was entered automatically via sleep and its actions have NOT been executed yet, run it FIRST!
        int targetStep;
        if (state.LastAppliedActionStep < curStep && curStep >= 3)
        {
            targetStep = curStep;
        }
        else
        {
            targetStep = Math.Min(TotalSteps, curStep + 1);
            if (curStep == 2 && !profile.IsIndependent)
                targetStep = 3;
            else if (!profile.IsIndependent && targetStep > 4)
                targetStep = 4;
        }

        return ExecuteStepLiveActions(targetStep, state, profile, fromMorningSleep: false, out report);
    }

    private bool ExecuteStepLiveActions(
        int targetStep,
        LiveQaCampaignState state,
        GrownChildProfile profile,
        bool fromMorningSleep,
        out string report)
    {
        report = string.Empty;
        var reg = GrownChildRegistryService.Instance;
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile) ?? Game1.getFarm();
        string careerLabel = ResolveLocalizedCareerLabel(profile.CareerPath);

        switch (targetStep)
        {
            // ── PASO 2: Año 1 en casa cuidando la granja junto a Papá/Mamá ──
            case 2:
            {
                state.CurrentDayStep = 2;
                state.LastAppliedActionStep = 2;
                reg.SaveLiveQaState();
                GrownChildMiniFarmService.Instance.ArmYear1PostPromotionHelpSession(profile.ChildNpcId);
                if (!fromMorningSleep)
                    AnnounceDayStep(2, profile, state);
                report = $"[LiveQA Paso 2/{TotalSteps}] ({careerLabel}) '{profile.DisplayName}' activo en Año 1 en casa ayudando en la granja. Escribe 'vb_gc_live next' cuando quieras pasar al Paso 3 (Casita Inicial).";
                return true;
            }

            // ── PASO 3: Pedir Casita Inicial con Robin (o selección de territorio) ──
            case 3:
            {
                state.CurrentDayStep = 3;
                state.LastAppliedActionStep = 3;
                reg.SaveLiveQaState();
                string indRep = "Independencia ya aprobada.";
                if (!profile.IsIndependent)
                {
                    GrownChildIndependenceService.Instance.TriggerIndependencePromptForQa(profile.ChildNpcId, out indRep);
                }
                if (!fromMorningSleep)
                    AnnounceDayStep(3, profile, state);
                report = $"[LiveQA Paso 3/{TotalSteps}] ({careerLabel}) {indRep} Acepta su petición (Robin o Isla Jengibre) -> escribe 'vb_gc_live next' para el Paso 4.";
                return true;
            }

            // ── PASO 4: Casita lista + Escena de Agradecimiento + arranque físico de vocación ──
            case 4:
            {
                string buildRep = string.Empty;
                if (!profile.IsIndependent)
                {
                    GrownChildIndependenceService.Instance.BuildAndLinkCottageForQa(0, profile.ChildNpcId, out buildRep);
                    terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile) ?? Game1.getFarm();
                }

                if (profile.SavingsGold < 2000)
                {
                    profile.SavingsGold = 2000;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }

                string liveWorkRep;
                if (profile.IsRancher)
                {
                    if (!string.IsNullOrWhiteSpace(profile.AssignedCoopIndoorsName))
                    {
                        GrownChildRanchService.Instance.StartPhysicalRanchRoutineForQa(profile, includeCollect: false, out string ranchRep);
                        liveWorkRep = ranchRep;
                    }
                    else
                    {
                        profile.RanchDeferredUntilTotalDay = 0;
                        profile.CoopRequested = false;
                        reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                        liveWorkRep = "Al cerrar el Agradecimiento te preguntará dónde ubicar su Gallinero en el mapa aéreo (y caminará con Robin a encargarlo).";
                    }
                }
                else if (profile.IsFisher)
                {
                    if (profile.FishingRodTier <= 0)
                    {
                        profile.FishingRodTier = 1;
                        reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    }
                    string fishSummary = string.Empty;
                    if (!fromMorningSleep && profile.ThankYouScenePlayed)
                    {
                        GrownChildFisherService.Instance.HandleQaCommand(new[] { "fish_now", profile.ChildNpcId }, out fishSummary);
                    }
                    liveWorkRep = string.IsNullOrWhiteSpace(fishSummary)
                        ? "Caña Nivel 1 lista para pescar en vivo y entregar en la Caja de Envíos tras el Agradecimiento."
                        : $"Pesca en vivo activada: {fishSummary}";
                }
                else
                {
                    var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                    string seedBuyInfo = string.Empty;
                    if (childNpc != null && profile.GetSeasonalSeedsCount(Game1.currentSeason) == 0)
                    {
                        if (GrownChildEconomyService.Instance.TryPurchaseRealSeasonalSeeds(
                            childNpc, profile, Game1.player, terrLoc, ModEntry.CurrentTick,
                            out _, out int spent, out string summary, forceForQa: true))
                        {
                            seedBuyInfo = $" Compra inicial real: {summary} (-{spent}g, Saldo={profile.SavingsGold}g).";
                        }
                    }
                    if (profile.FarmZonePrompted)
                    {
                        GrownChildMiniFarmService.Instance.KickstartImmediateGardenRoutine(profile);
                        liveWorkRep = $"Mini-huerto activado al instante (arar -> sembrar -> regar).{seedBuyInfo}";
                    }
                    else
                    {
                        liveWorkRep = $"Al cerrar el Agradecimiento te preguntará dónde hacer su mini-huerto (cámara aérea o frente a la casita).{seedBuyInfo}";
                    }
                }

                // If triggered interactively via `vb_gc_live next` and Thank-You hasn't played yet, launch it right away!
                string thankYouNote = string.Empty;
                if (!fromMorningSleep && !profile.ThankYouScenePlayed)
                {
                    GrownChildIndependenceService.Instance.PlayThankYouScene(profile, Game1.player);
                    thankYouNote = " Escena de Agradecimiento lanzada ahora.";
                }

                state.CurrentDayStep = 4;
                state.LastAppliedActionStep = 4;
                reg.SaveLiveQaState();
                if (!fromMorningSleep)
                    AnnounceDayStep(4, profile, state);
                report = $"[LiveQA Paso 4/{TotalSteps}] ({careerLabel}) {buildRep} {liveWorkRep}{thankYouNote} Completa el Agradecimiento y mira a '{profile.DisplayName}' trabajar -> luego ejecuta 'vb_gc_live next' para el Paso 5.".Trim();
                return true;
            }

            // ── PASO 5: Etapa 3, Cosecha/Ventas/Compras, Decoración + Establo / Caña Fibra ──
            case 5:
            {
                if (profile.GrowthStage < 3) profile.GrowthStage = 3;
                var details = new List<string>();

                if (profile.IsRancher)
                {
                    profile.SavingsGold += 3800;
                    profile.TotalGoldEarned += 3800;
                    profile.Territory ??= new ChildTerritoryData();
                    GrownChildEconomyService.Instance.RecordLedgerTransaction(
                        profile, 3800, "sale_ranch", I18n.Get("grown_child.ledger.kind.sale_ranch"), notifyParentIfSale: false);

                    if (terrLoc != null && terrLoc.IsBuildableLocation())
                    {
                        if (string.IsNullOrWhiteSpace(profile.AssignedCoopIndoorsName))
                        {
                            GrownChildRanchService.Instance.TryBuildRanchBuilding(profile, "Coop", instantComplete: true, out string coopRep5);
                            details.Add(coopRep5);
                        }
                        GrownChildRanchService.Instance.EnsureStarterAnimalsAndGrowth(profile);
                        GrownChildRanchService.Instance.StartPhysicalRanchRoutineForQa(profile, includeCollect: true, out string collectRep);
                        details.Add(collectRep);

                        // Before Act 3, NEVER silently build the Barn without parent permission:
                        // open the real Barn permission dialogue + aerial placement camera suggested beside the Coop!
                        if (string.IsNullOrWhiteSpace(profile.AssignedBarnIndoorsName) && GrownChildRanchService.FindOwnedBarn(profile) == null)
                        {
                            profile.BarnRequested = false;
                            profile.RanchDeferredUntilTotalDay = 0;
                            reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                            var localFarmer5 = Game1.player;
                            if (localFarmer5 != null)
                            {
                                GrownChildMenuLauncher.Enqueue(
                                    tag: $"LiveQaPaso5Barn:{profile.ChildNpcId}",
                                    owner: localFarmer5,
                                    openAction: () =>
                                    {
                                        if (Context.IsWorldReady && GrownChildRanchService.FindOwnedBarn(profile) == null)
                                            GrownChildRanchService.Instance.ShowRanchBuildRequestDialogue(profile, localFarmer5, "Barn");
                                    },
                                    fromQuestionDialogue: false);
                            }
                            details.Add("Petición real de Establo lanzada (elige o confirma la ubicación ordenada junto al Gallinero).");
                        }
                    }
                }
                else if (profile.IsFisher)
                {
                    profile.SavingsGold += 2600;
                    profile.TotalGoldEarned += 2600;
                    GrownChildEconomyService.Instance.RecordLedgerTransaction(
                        profile, 2600, "sale_fish", I18n.Get("grown_child.ledger.kind.sale_fish"), notifyParentIfSale: false);

                    GrownChildFisherService.Instance.HandleQaCommand(new[] { "fish_now", profile.ChildNpcId }, out string fishRep5);
                    if (!string.IsNullOrWhiteSpace(fishRep5))
                        details.Add(fishRep5);

                    if (profile.FishingRodTier < 2)
                    {
                        var fishShop = Game1.getLocationFromName("FishShop") ?? terrLoc;
                        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                        if (GrownChildFisherService.Instance.TryUpgradeFishingRodAtWilly(
                            fishShop, npc, profile, Game1.player, ModEntry.CurrentTick, forceForQa: false, out string rodRep))
                        {
                            details.Add(rodRep);
                        }
                    }
                }
                else
                {
                    if (terrLoc != null && GrownChildMiniFarmService.GetOwnedMiniFarmPlots(terrLoc, profile.ChildNpcId).Count == 0)
                    {
                        GrownChildMiniFarmService.Instance.RunQaMiniFarmSubcommand("plant", profile.ChildNpcId, out _);
                    }
                    GrownChildMiniFarmService.Instance.RunQaMiniFarmSubcommand("grow", profile.ChildNpcId, out string growRep);
                    GrownChildMiniFarmService.Instance.RunQaMiniFarmSubcommand("routine", profile.ChildNpcId, out string harvRep);
                    details.Add($"{growRep} | {harvRep}");

                    profile.SavingsGold += 4000;
                    profile.TotalGoldEarned += 4000;
                    GrownChildEconomyService.Instance.RecordLedgerTransaction(
                        profile, 4000, "sale_crop", I18n.Get("grown_child.ledger.kind.sale_crop"), notifyParentIfSale: false);
                }

                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                GrownChildEconomyService.Instance.TryPerformAutonomousPurchase(profile, bypassCooldown: true, out string buyRep);
                if (!GrownChildHomeDecorService.UsesExistingPlayerHouse(profile))
                {
                    GrownChildHomeDecorService.Instance.TryApplyWallpaperAndFloor(profile, chargeSavings: false, out string wallRep);
                    GrownChildHomeDecorService.Instance.InstallMultipleDecorSteps(profile, 3, freeForQa: false, out string decRep);
                    details.Add($"{buyRep} | {wallRep} | {decRep}");
                }
                else
                {
                    details.Add($"{buyRep} | IslandFarmHouse intacta.");
                }

                state.CurrentDayStep = 5;
                state.LastAppliedActionStep = 5;
                reg.SaveLiveQaState();
                if (!fromMorningSleep)
                    AnnounceDayStep(5, profile, state);
                report = $"[LiveQA Paso 5/{TotalSteps}] ({careerLabel}) {string.Join(" | ", details)} -> escribe 'vb_gc_live next' para el Paso 6 (Casita Grande).";
                return true;
            }

            default:
                return ExecuteLateStepLiveActions(targetStep, state, profile, fromMorningSleep, ref report, reg, terrLoc, careerLabel);
        }
    }

    /// <summary>Second half of <see cref="ExecuteStepLiveActions"/>: steps 6 to 12.</summary>
    private bool ExecuteLateStepLiveActions(int targetStep, LiveQaCampaignState state, GrownChildProfile profile, bool fromMorningSleep, ref string report, GrownChildRegistryService reg, GameLocation terrLoc, string careerLabel)
    {
        switch (targetStep)
        {
            // ── PASO 6: Pedir Casita Grande con Cocina ──
            case 6:
            {
                int goal = GrownChildEconomyService.GetConfiguredBigCottageGoal();
                int qaGrant = Math.Max(0, goal - profile.SavingsGold);
                profile.BigCottageDeferredUntilTotalDay = 0;
                if (qaGrant > 0)
                {
                    profile.SavingsGold += qaGrant;
                    profile.TotalGoldEarned += qaGrant;
                    GrownChildEconomyService.Instance.RecordLedgerTransaction(
                        profile,
                        qaGrant,
                        "qa_grant",
                        I18n.Get("grown_child.ledger.kind.qa_grant"),
                        notifyParentIfSale: false);
                }
                else
                {
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }

                state.CurrentDayStep = 6;
                state.LastAppliedActionStep = 6;
                reg.SaveLiveQaState();
                if (!fromMorningSleep)
                    AnnounceDayStep(6, profile, state);

                if (profile.Territory?.UsesExistingHouse == true)
                {
                    GrownChildEconomyService.Instance.EvaluateGrowthStageProgression(profile, announce: false);
                    report = $"[LiveQA Paso 6/{TotalSteps}] ({careerLabel}) '{profile.DisplayName}' vive en IslandFarmHouse (no requiere Casita Grande; saldo={profile.SavingsGold:N0}g) -> escribe 'vb_gc_live next' para el Paso 7.";
                    return true;
                }

                var localFarmer = Game1.player;
                GrownChildApproachService.Instance.RequestApproachAndSpeak(
                    profile,
                    localFarmer,
                    onArrived: () =>
                    {
                        if (Context.IsWorldReady)
                            GrownChildEconomyService.Instance.ShowBigCottageUpgradeRequestDialogue(profile, localFarmer);
                    });

                report = $"[LiveQA Paso 6/{TotalSteps}] ({careerLabel}) Ahorros al día ({profile.SavingsGold:N0}g >= {goal:N0}g). '{profile.DisplayName}' camina hacia ti para pedir permiso de ampliar a la Casita Grande con Cocina -> aprueba y escribe 'vb_gc_live next' para el Paso 7.";
                return true;
            }

            // ── PASO 7: Completar Casita Grande (FarmHouse1) + Decoración 4 Zonas ──
            case 7:
            {
                string upRep = "Hogar listo.";
                string fullDecRep = "IslandFarmHouse respetada intacta.";
                if (profile.Territory?.UsesExistingHouse != true)
                {
                    upRep = "Casita Grande ya ampliada.";
                    if (!profile.BigCottageUpgraded)
                    {
                        GrownChildEconomyService.Instance.HandleQaCommand(new[] { "upgrade_now", profile.ChildNpcId }, out upRep);
                    }
                    GrownChildHomeDecorService.Instance.TryApplyWallpaperAndFloor(profile, chargeSavings: false, out _);
                    GrownChildHomeDecorService.Instance.InstallMultipleDecorSteps(profile, GrownChildHomeDecorService.TotalDecorSteps, freeForQa: true, out fullDecRep);
                }

                state.CurrentDayStep = 7;
                state.LastAppliedActionStep = 7;
                reg.SaveLiveQaState();
                if (!fromMorningSleep)
                    AnnounceDayStep(7, profile, state);
                report = $"[LiveQA Paso 7/{TotalSteps}] ({careerLabel}) {upRep} | {fullDecRep} Entra a ver el interior decorado -> escribe 'vb_gc_live next' para el Paso 8 (Visita de Cortejo).";
                return true;
            }

            // ── PASO 8: Visita Sorpresa de Cortejo ──
            case 8:
            {
                if (profile.Territory?.UsesExistingHouse != true && !profile.BigCottageUpgraded)
                {
                    GrownChildEconomyService.Instance.HandleQaCommand(new[] { "upgrade_now", profile.ChildNpcId }, out _);
                }

                string visRep;
                if (fromMorningSleep)
                {
                    if (string.IsNullOrWhiteSpace(profile.PartnerNpcId))
                        GrownChildMarriageService.Instance.TrySelectSurprisePartner(profile, Game1.player, out _);

                    visRep = "Cortejo preparado.";
                    if (profile.CourtshipStage == 1 && !string.IsNullOrWhiteSpace(profile.PartnerNpcId))
                    {
                        var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                        var partnerNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
                        if (terrLoc != null && childNpc != null && partnerNpc != null)
                        {
                            GrownChildMarriageService.Instance.BeginCourtshipVisitNow(terrLoc, childNpc, partnerNpc, profile, ModEntry.CurrentTick);
                            visRep = $"Visita de cortejo iniciada con '{profile.PartnerNpcId}'.";
                        }
                    }
                }
                else
                {
                    GrownChildMarriageService.Instance.HandleQaCommand(new[] { "visit", profile.ChildNpcId }, out visRep);
                }

                state.CurrentDayStep = 8;
                state.LastAppliedActionStep = 8;
                reg.SaveLiveQaState();
                if (!fromMorningSleep)
                    AnnounceDayStep(8, profile, state);
                report = $"[LiveQA Paso 8/{TotalSteps}] ({careerLabel}) {visRep} Verás a la pareja sorpresa visitando y ayudando -> escribe 'vb_gc_live next' para el Paso 9 (Bendición de Boda).";
                return true;
            }

            // ── PASO 9: Anuncio de Amor y Bendición de Boda ──
            case 9:
            {
                GrownChildMarriageService.Instance.HandleQaCommand(new[] { "propose", profile.ChildNpcId }, out string propRep);
                state.CurrentDayStep = 9;
                state.LastAppliedActionStep = 9;
                reg.SaveLiveQaState();
                if (!fromMorningSleep)
                    AnnounceDayStep(9, profile, state);
                report = $"[LiveQA Paso 9/{TotalSteps}] ({careerLabel}) {propRep} Concede tu bendición -> escribe 'vb_gc_live next' para el Paso 10 (Boda Real en la Plaza).";
                return true;
            }

            // ── PASO 10: Boda Real en la Plaza + Vida de Casados ──
            case 10:
            {
                if (!profile.IsMarried)
                {
                    if (profile.CourtshipStage < 3)
                    {
                        profile.CourtshipStage = 3;
                        reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                    }
                    GrownChildMarriageService.Instance.HandleQaCommand(new[] { "marry_now", profile.ChildNpcId }, out string wedRep);
                    state.CurrentDayStep = 10;
                    state.LastAppliedActionStep = 10;
                    reg.SaveLiveQaState();
                    if (!fromMorningSleep)
                        AnnounceDayStep(10, profile, state);
                    report = $"[LiveQA Paso 10/{TotalSteps}] ({careerLabel}) {wedRep} ¡Disfruta la Boda Real y la vida de casados! -> escribe 'vb_gc_live next' para el Paso 11 (Acto 3: La Gran Expansión).";
                    return true;
                }

                GrownChildMarriageService.Instance.HandleQaCommand(new[] { "help_now", profile.ChildNpcId }, out string helpRep);
                state.CurrentDayStep = 10;
                state.LastAppliedActionStep = 10;
                reg.SaveLiveQaState();
                if (!fromMorningSleep)
                    AnnounceDayStep(10, profile, state);
                report = $"[LiveQA Paso 10/{TotalSteps}] ({careerLabel}) Vida de casados activa con '{profile.PartnerNpcId}'. {helpRep} -> escribe 'vb_gc_live next' para el Paso 11 (Acto 3: La Gran Expansión).";
                return true;
            }

            // ── PASO 11: Acto 3 ("La Gran Expansión" — 112 días y Multitarea) ──
            case 11:
            {
                profile.Territory ??= new ChildTerritoryData();
                int reqIndep = GrownChildExpansionService.RequiredDaysIndependentForExpansion;
                int targetIndepDay = Math.Max(1, Game1.Date.TotalDays - reqIndep);
                if (profile.IndependentOnTotalDay <= 0 || profile.IndependentOnTotalDay > targetIndepDay)
                    profile.IndependentOnTotalDay = targetIndepDay;
                profile.Territory.ExpansionDeferredUntilTotalDay = 0;
                if (!profile.Territory.ExpansionUnlocked)
                    profile.Territory.ExpansionPrompted = false;
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

                state.CurrentDayStep = 11;
                state.LastAppliedActionStep = 11;
                reg.SaveLiveQaState();
                if (!fromMorningSleep)
                {
                    AnnounceDayStep(11, profile, state);
                    var localFarmer = Game1.player;
                    if (!profile.IsExpansionActive)
                    {
                        GrownChildApproachService.Instance.RequestApproachAndSpeak(
                            profile,
                            localFarmer,
                            onArrived: () =>
                            {
                                if (Context.IsWorldReady && !profile.IsExpansionActive)
                                    GrownChildExpansionService.Instance.ShowExpansionProposalDialogue(profile, localFarmer);
                            });
                    }
                }

                report = $"[LiveQA Paso 11/{TotalSteps}] ({careerLabel}) Acto 3 listo (112 días independientes simulados). Acepta 'La Gran Expansión' para desbloquear Multitarea y definir TerritoryBounds -> luego ejecuta 'vb_gc_live next' para el Paso 12 (Obras Autónomas + 60 FPS).";
                return true;
            }

            // ── PASO 12: Obras Autónomas (Fish Pond / Shed / Patio), Cartas y Motor 60 FPS ──
            case 12:
            default:
            {
                profile.Territory ??= new ChildTerritoryData();
                if (!profile.IsExpansionActive)
                {
                    GrownChildExpansionService.Instance.ApplyExpansionDecision(
                        profile.ChildNpcId, "accept_expansion", Game1.player.UniqueMultiplayerID, showFeedbackToLocalPlayer: false);
                }

                // Ensure gold + materials up to the estate-build threshold (idempotent if user repeats `vb_gc_live next`)
                int neededGold = Math.Max(0, 25000 - profile.SavingsGold);
                if (profile.Territory.WoodCount < 900)
                    profile.Territory.WoodCount = 900;
                if (profile.Territory.StoneCount < 600)
                    profile.Territory.StoneCount = 600;
                profile.Territory.NormalizeAndSanitize();
                if (neededGold > 0)
                {
                    profile.SavingsGold += neededGold;
                    profile.TotalGoldEarned += neededGold;
                    GrownChildEconomyService.Instance.RecordLedgerTransaction(
                        profile,
                        neededGold,
                        "qa_grant",
                        I18n.Get("grown_child.ledger.kind.qa_grant"),
                        notifyParentIfSale: false);
                }
                else
                {
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }

                GrownChildEstateBuilderService.Instance.TryBuildNextStepForChild(
                    profile, bypassCooldown: true, instantComplete: true, out string estateBuildRep);

                // Tag any estate buildings built during LiveQA so `vb_gc_live revert` removes them cleanly
                var ownedAfter = GrownChildEstateBuilderService.GetAllOwnedBuildingsForChild(profile, out _);
                for (int i = 0; i < ownedAfter.Count; i++)
                {
                    var b = ownedAfter[i];
                    if (b?.modData != null && GrownChildEstateBuilderService.IsOwnedEstateBuilding(b, profile.ChildNpcId))
                        b.modData[QaTempBuildingModDataKey] = "true";
                }

                var simRes = GrownChildOffscreenSimService.Instance.RunImmediateSimTickForQa(profile);
                string simSummary = $"Sim60FPS(Cultivos W{simRes.CropsWatered}/H{simRes.CropsHarvested}, Pesca={simRes.FishCaught}, Madera+={simRes.WoodAdded}, Piedra+={simRes.StoneAdded}, Artesanal={simRes.ArtisanHarvested}, Estanque={simRes.FishPondsHarvested}, Oro={simRes.GoldEarned:N0}g)";

                state.CurrentDayStep = 12;
                state.LastAppliedActionStep = 12;
                reg.SaveLiveQaState();
                if (!fromMorningSleep)
                    AnnounceDayStep(12, profile, state);

                report = $"[LiveQA Paso 12/{TotalSteps} Completo] ({careerLabel}) {estateBuildRep} | {simSummary}. Revisa la carta en el buzón, abre el Hub Familiar -> Negocio (Ver finca, Tareas, Donar, Mover edificio) y limpia al terminar con 'vb_gc_live revert all' (o 'vb_gc_live sibling [Nombre2]').";
                return true;
            }
        }
    }

    private bool SpawnAndPlaySibling(string[] args, out string report)
    {
        if (!Context.IsMainPlayer)
        {
            report = "Host-only command.";
            return false;
        }

        var state = GrownChildRegistryService.Instance.GetLiveQaState();
        var primary = ResolveLiveProfile(state);
        if (primary == null)
        {
            report = "Promueve primero al hijo principal (Paso 2) antes de usar 'vb_gc_live sibling'.";
            return false;
        }

        string sibName = args.Length > 1 && !string.IsNullOrWhiteSpace(args[1]) ? args[1].Trim() : "Luna";
        string genderArg = primary.Appearance.IsMale ? "female" : "male";
        string careerArg = GrownChildCareerRegistry.GetNextCareerId(primary.CareerPath).ToLowerInvariant();

        var sb = new StringBuilder();
        var existingCount = GrownChildRegistryService.Instance.GetAllProfiles().Count;
        if (existingCount < 2)
        {
            if (!GrownChildSiblingService.Instance.HandleQaCommand(new[] { "spawn_second", sibName, genderArg, careerArg }, out string spawnRep))
            {
                report = spawnRep;
                return false;
            }
            sb.Append(spawnRep).Append(" | ");
        }

        string playCmd = string.Equals(Game1.currentSeason, "winter", StringComparison.OrdinalIgnoreCase) ? "snowball" : "banter";
        GrownChildSiblingService.Instance.HandleQaCommand(new[] { playCmd }, out string playRep);
        sb.Append(playRep);

        report = $"[LiveQA Sibling] {sb} (Vocación='{careerArg}', etiquetado QA para que 'vb_gc_live revert' también lo limpie.)";
        return true;
    }

    private bool GetStatusReport(out string report)
    {
        var state = GrownChildRegistryService.Instance.GetLiveQaState();
        var profile = ResolveLiveProfile(state);
        string effCareer = profile != null
            ? GrownChildCareerRegistry.NormalizeCareerId(profile.CareerPath)
            : GrownChildCareerRegistry.NormalizeCareerId(state.PreferredCareer);

        var sb = new StringBuilder();
        sb.AppendLine($"=== Grown Children Live QA Campaign (Active={state.IsActive}, Paso={state.CurrentDayStep}/{TotalSteps}, LastApplied={state.LastAppliedActionStep}) ===");
        sb.AppendLine($"  Target: '{profile?.DisplayName ?? state.TargetChildName}' (Id={profile?.ChildNpcId ?? "pending"}, Career={effCareer})");
        if (profile != null)
        {
            sb.AppendLine($"  Progress: Stage={profile.GrowthStage}/4 | Savings={profile.SavingsGold:N0}g | ThankYou={profile.ThankYouScenePlayed} | Cottage={(profile.IsIndependent ? profile.AssignedCottageIndoorsName : "none")} | Big={profile.BigCottageUpgraded}");
            sb.AppendLine($"  Territory: Loc={profile.EffectiveTerritoryLocationName} | ExistingHouse={profile.Territory?.UsesExistingHouse == true} | Act3={profile.IsExpansionActive} (Lv{profile.Territory?.ExpansionLevel ?? 1}) | W={profile.Territory?.WoodCount ?? 0}/S={profile.Territory?.StoneCount ?? 0}");
            sb.AppendLine($"  Careers: Coop={(string.IsNullOrWhiteSpace(profile.AssignedCoopIndoorsName) ? "none" : profile.AssignedCoopIndoorsName)} | Barn={(string.IsNullOrWhiteSpace(profile.AssignedBarnIndoorsName) ? "none" : profile.AssignedBarnIndoorsName)} | RodTier={profile.FishingRodTier}/3");
            sb.AppendLine($"  Romance: Partner={(string.IsNullOrWhiteSpace(profile.PartnerNpcId) ? "none" : profile.PartnerNpcId)} | CourtshipStage={profile.CourtshipStage}/4 | Visits={profile.CourtshipVisitsCompleted}");
        }
        for (int i = 1; i <= TotalSteps; i++)
        {
            string tag = !state.IsActive ? "[OFF]" : (i < state.CurrentDayStep ? "[DONE]" : (i == state.CurrentDayStep ? "[CURRENT]" : "[PENDING]"));
            sb.AppendLine($"  {tag} {StepDescriptions[i - 1]}");
        }
        report = sb.ToString().TrimEnd();
        return true;
    }

    private bool StopCampaignKeepProgress(out string report)
    {
        if (!Context.IsMainPlayer)
        {
            report = "Host-only command.";
            return false;
        }
        var state = GrownChildRegistryService.Instance.GetLiveQaState();
        state.IsActive = false;
        GrownChildRegistryService.Instance.SaveLiveQaState();
        report = "Live QA mode turned OFF. All child progress, buildings, and marriage state were preserved.";
        return true;
    }

    private static bool HasAnyQaTaggedEntitiesInWorld()
    {
        var buildableLocs = GrownChildIndependenceService.GetAllBuildableOutdoorLocations();
        for (int i = 0; i < buildableLocs.Count; i++)
        {
            var loc = buildableLocs[i];
            if (loc?.buildings != null && loc.buildings.Any(b => b?.modData != null && b.modData.ContainsKey(QaTempBuildingModDataKey)))
                return true;
        }

        var house = Utility.getHomeOfFarmer(Game1.player);
        if (house?.characters != null && house.characters.OfType<Child>().Any(c => c?.modData != null && c.modData.ContainsKey(QaTempChildModDataKey)))
            return true;

        return false;
    }

    private static bool IsProfileQaOriginated(GrownChildProfile profile, LiveQaCampaignState state, FarmHouse? ownerHouse)
    {
        if (profile == null)
            return false;

        if (state.SpawnedTemporaryToddler
            && ((!string.IsNullOrWhiteSpace(state.TargetChildNpcId) && string.Equals(profile.ChildNpcId, state.TargetChildNpcId, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(state.TargetChildName) && string.Equals(profile.SourceChildName, state.TargetChildName, StringComparison.OrdinalIgnoreCase))))
        {
            return true;
        }

        if (ownerHouse?.characters != null)
        {
            var srcChild = ownerHouse.characters.OfType<Child>()
                .FirstOrDefault(c => c != null && string.Equals(c.Name, profile.SourceChildName, StringComparison.OrdinalIgnoreCase));
            if (srcChild?.modData != null && srcChild.modData.ContainsKey(QaTempChildModDataKey))
                return true;
        }

        var cottage = GrownChildIndependenceService.FindAssignedCottageBuilding(profile);
        if (cottage?.modData != null && cottage.modData.ContainsKey(QaTempBuildingModDataKey))
            return true;

        return false;
    }

    private bool RevertCampaignCleanly(bool wipeAllOwnerChildren, out string report)
    {
        if (!Context.IsMainPlayer)
        {
            report = "Host-only command.";
            return false;
        }

        var reg = GrownChildRegistryService.Instance;
        var state = reg.GetLiveQaState();
        var ownerHouse = Utility.getHomeOfFarmer(Game1.player);
        long localOwnerId = Game1.player?.UniqueMultiplayerID ?? 0L;
        var cleaned = new List<string>();

        // Gather all buildable outdoor locations + IslandWest if loaded
        var outdoorLocs = GrownChildIndependenceService.GetAllBuildableOutdoorLocations();
        var islandWest = Game1.getLocationFromName("IslandWest");
        if (islandWest != null && !outdoorLocs.Any(l => ReferenceEquals(l, islandWest)))
            outdoorLocs.Add(islandWest);

        // 1. Collect all profiles to revert:
        //    - Normal revert: every QA-originated profile + active LiveQA target profile
        //    - revert all / vb_gc_reset_all: every promoted profile belonging to local owner
        var allProfiles = reg.GetAllProfiles().ToList();
        var liveTarget = ResolveLiveProfile(state);
        var toRevert = new List<GrownChildProfile>();
        foreach (var p in allProfiles)
        {
            if (p == null) continue;
            bool isTarget = liveTarget != null && string.Equals(p.ChildNpcId, liveTarget.ChildNpcId, StringComparison.OrdinalIgnoreCase);
            bool isOwnerProfile = p.OwnerFarmerId == localOwnerId || !Game1.IsMultiplayer;
            if (wipeAllOwnerChildren && isOwnerProfile)
                toRevert.Add(p);
            else if (isTarget || IsProfileQaOriginated(p, state, ownerHouse))
                toRevert.Add(p);
        }

        int totalPlots = 0, totalObjs = 0, totalPots = 0, totalAnimals = 0, totalBuildings = 0;

        foreach (var profile in toRevert)
        {
            bool removeBuildingsForProfile = wipeAllOwnerChildren || state.SpawnedTemporaryToddler || IsProfileQaOriginated(profile, state, ownerHouse);

            GrownChildCareerRegistry.ClearAllActiveWorkForChild(profile.ChildNpcId);
            GrownChildResourceGatheringService.Instance.ClearActiveOrderForChild(profile.ChildNpcId);
            GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);

            // Release married/courting partner cleanly back to valley schedule & datable state
            if (!string.IsNullOrWhiteSpace(profile.PartnerNpcId))
            {
                string oldPartner = profile.PartnerNpcId;
                var oldPartnerNpc = Game1.getCharacterFromName(oldPartner, mustBeVillager: false);
                if (oldPartnerNpc != null)
                    GrownChildMarriageService.ReleasePartnerBackToValleySchedule(oldPartnerNpc);
                reg.RefreshPartnerSocialMarriageState(oldPartner, isMarriedToChild: false);
                cleaned.Add($"released partner '{oldPartner}'");
            }

            // Include child's active territory if not already in outdoorLocs
            var profileTerr = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            var scanLocs = new List<GameLocation>(outdoorLocs);
            if (profileTerr != null && !scanLocs.Any(l => ReferenceEquals(l, profileTerr)))
                scanLocs.Add(profileTerr);

            // Clean indoor pots in cottage (never alter IslandFarmHouse!)
            if (!string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                && profile.Territory?.UsesExistingHouse != true)
            {
                var cottageIndoors = Game1.getLocationFromName(profile.AssignedCottageIndoorsName);
                if (cottageIndoors != null)
                {
                    var ownedPots = GrownChildMiniFarmService.GetOwnedIndoorPots(cottageIndoors, profile.ChildNpcId);
                    foreach (var (ptile, _) in ownedPots)
                        cottageIndoors.objects.Remove(ptile);
                    totalPots += ownedPots.Count;
                }
            }

            for (int li = 0; li < scanLocs.Count; li++)
            {
                var loc = scanLocs[li];
                if (loc == null)
                    continue;

                var ownedDirt = loc.terrainFeatures.Pairs
                    .Where(kv => kv.Value is HoeDirt hd && GrownChildMiniFarmService.IsOwnedMiniFarmDirt(hd, profile.ChildNpcId))
                    .Select(kv => kv.Key)
                    .ToList();
                foreach (var tile in ownedDirt)
                    loc.terrainFeatures.Remove(tile);
                totalPlots += ownedDirt.Count;

                var ownedOutdoorObjects = loc.objects.Pairs
                    .Where(kv => kv.Value != null
                        && (GrownChildTerritoryHelper.IsChildOwnedMachine(kv.Value, profile.ChildNpcId)
                            || (kv.Value.modData != null && kv.Value.modData.TryGetValue(GrownChildEstateBuilderService.EstateOwnerModDataKey, out string? eoid)
                                && string.Equals(eoid, profile.ChildNpcId, StringComparison.OrdinalIgnoreCase))))
                    .Select(kv => kv.Key)
                    .ToList();
                foreach (var tile in ownedOutdoorObjects)
                    loc.objects.Remove(tile);
                totalObjs += ownedOutdoorObjects.Count;

                if (loc.animals != null)
                {
                    var ownedOutdoorAnimals = loc.animals.Pairs
                        .Where(kv => GrownChildRanchService.IsOwnedChildAnimal(kv.Value, profile.ChildNpcId))
                        .Select(kv => kv.Key)
                        .ToList();
                    foreach (long aid in ownedOutdoorAnimals)
                        loc.animals.Remove(aid);
                    totalAnimals += ownedOutdoorAnimals.Count;
                }

                if (loc.buildings != null)
                {
                    var ownedRanchBuildings = loc.buildings
                        .Where(b => GrownChildRanchService.IsOwnedRanchBuilding(b, profile.ChildNpcId))
                        .ToList();
                    foreach (var rb in ownedRanchBuildings)
                    {
                        if (rb.GetIndoors() is AnimalHouse ah)
                        {
                            var indoorAnimals = ah.animals.Pairs
                                .Where(kv => GrownChildRanchService.IsOwnedChildAnimal(kv.Value, profile.ChildNpcId))
                                .Select(kv => kv.Key)
                                .ToList();
                            foreach (long aid in indoorAnimals)
                                ah.animals.Remove(aid);
                            totalAnimals += indoorAnimals.Count;
                        }
                    }

                    var ownedEstateBuildings = loc.buildings
                        .Where(b => GrownChildEstateBuilderService.IsOwnedEstateBuilding(b, profile.ChildNpcId))
                        .ToList();
                    foreach (var eb in ownedEstateBuildings)
                    {
                        var ebIndoors = eb.GetIndoors();
                        if (ebIndoors?.objects != null)
                        {
                            var innerMachines = ebIndoors.objects.Pairs
                                .Where(kv => kv.Value != null && GrownChildTerritoryHelper.IsChildOwnedMachine(kv.Value, profile.ChildNpcId))
                                .Select(kv => kv.Key)
                                .ToList();
                            foreach (var mtile in innerMachines)
                                ebIndoors.objects.Remove(mtile);
                            totalObjs += innerMachines.Count;
                        }
                    }

                    if (removeBuildingsForProfile)
                    {
                        foreach (var rb in ownedRanchBuildings)
                        {
                            EvacuateBuildingBeforeRemoval(loc, rb);
                            loc.buildings.Remove(rb);
                            totalBuildings++;
                        }

                        foreach (var eb in ownedEstateBuildings)
                        {
                            EvacuateBuildingBeforeRemoval(loc, eb);
                            loc.buildings.Remove(eb);
                            totalBuildings++;
                        }

                        if (profile.Territory?.UsesExistingHouse != true)
                        {
                            var cottage = loc.buildings.FirstOrDefault(b =>
                                b != null
                                && GrownChildBuildingCatalogService.IsChildCottage(b)
                                && string.Equals(b.GetIndoorsName(), profile.AssignedCottageIndoorsName, StringComparison.OrdinalIgnoreCase));
                            if (cottage != null)
                            {
                                EvacuateBuildingBeforeRemoval(loc, cottage);
                                loc.buildings.Remove(cottage);
                                totalBuildings++;
                            }
                        }
                    }
                }
            }

            reg.RevertPromotedChild(profile.ChildNpcId, out _);
            cleaned.Add($"reverted '{profile.DisplayName}'");
        }

        // 2. Sweep any stray QA-tagged buildings still standing on ANY buildable outdoor location
        for (int li = 0; li < outdoorLocs.Count; li++)
        {
            var loc = outdoorLocs[li];
            if (loc?.buildings == null)
                continue;

            var strayQaBuildings = loc.buildings
                .Where(b => b?.modData != null && b.modData.ContainsKey(QaTempBuildingModDataKey))
                .ToList();
            foreach (var b in strayQaBuildings)
            {
                EvacuateBuildingBeforeRemoval(loc, b);
                loc.buildings.Remove(b);
                totalBuildings++;
            }
        }

        // 3. Remove ALL QA-tagged vanilla Children (and with 'revert all', ALL children in owner's FarmHouse/Cabin)
        int removedToddlers = 0;
        var housesToCheck = new List<FarmHouse>();
        if (ownerHouse != null) housesToCheck.Add(ownerHouse);
        if (Game1.getLocationFromName("FarmHouse") is FarmHouse mainFh && !housesToCheck.Contains(mainFh))
            housesToCheck.Add(mainFh);

        foreach (var fh in housesToCheck)
        {
            var toRemove = fh.characters.OfType<Child>().Where(c =>
            {
                if (c == null) return false;
                if (wipeAllOwnerChildren) return true;
                if (c.modData != null && c.modData.ContainsKey(QaTempChildModDataKey)) return true;
                if (state.SpawnedTemporaryToddler
                    && !string.IsNullOrWhiteSpace(state.TargetChildName)
                    && string.Equals(c.Name, state.TargetChildName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                return false;
            }).ToList();

            foreach (var toddler in toRemove)
            {
                fh.characters.Remove(toddler);
                removedToddlers++;
            }
        }

        if (totalPlots > 0) cleaned.Add($"{totalPlots} mini-farm plots");
        if (totalObjs > 0) cleaned.Add($"{totalObjs} child machine/object(s)");
        if (totalPots > 0) cleaned.Add($"{totalPots} indoor pot(s)");
        if (totalAnimals > 0) cleaned.Add($"{totalAnimals} ranch animal(s)");
        if (totalBuildings > 0) cleaned.Add($"{totalBuildings} QA building(s)");
        if (removedToddlers > 0) cleaned.Add($"{removedToddlers} temporary toddler(s)");

        state.IsActive = false;
        state.CurrentDayStep = 0;
        state.LastAppliedActionStep = 0;
        state.TargetChildName = string.Empty;
        state.TargetChildNpcId = string.Empty;
        state.SpawnedTemporaryToddler = false;
        reg.SaveLiveQaState();

        GrownChildSpriteBaker.Instance.ClearCache();
        GrownChildIndependenceService.Instance.ReconcileCottagesOnFarm();
        GrownChildRanchService.Instance.ReconcileRanchBuildingsOnFarm();
        GrownChildEstateBuilderService.Instance.ReconcileAllCompletedEstateBuildings();
        GrownChildFamilyStatusService.Instance.InvalidateChildCache();

        report = $"Live QA revert{(wipeAllOwnerChildren ? " ALL" : "")} completed cleanly ({(cleaned.Count > 0 ? string.Join(", ", cleaned) : "nothing to remove")}).";
        return true;
    }

    private static void EvacuateBuildingBeforeRemoval(GameLocation hostLoc, Building? building)
    {
        if (hostLoc == null || building == null)
            return;
        var indoors = building.GetIndoors();
        if (indoors == null)
            return;

        string targetMapName = string.IsNullOrWhiteSpace(hostLoc.NameOrUniqueName) ? "Farm" : hostLoc.NameOrUniqueName;
        Point exitTile = new Point(
            building.tileX.Value + Math.Max(0, building.humanDoor.X),
            building.tileY.Value + Math.Max(0, building.humanDoor.Y) + 1);

        try
        {
            if (Game1.player != null && ReferenceEquals(Game1.currentLocation, indoors))
            {
                Game1.warpFarmer(targetMapName, exitTile.X, exitTile.Y, flip: false);
            }
        }
        catch (Exception swallowedEx) { GrownChildDiag.Ignored("LiveQa", swallowedEx); }

        try
        {
            var npcs = indoors.characters?.ToList();
            if (npcs != null)
            {
                foreach (var npc in npcs)
                {
                    if (npc == null) continue;
                    Game1.warpCharacter(npc, targetMapName, exitTile.ToVector2());
                }
            }
        }
        catch (Exception swallowedEx) { GrownChildDiag.Ignored("LiveQa", swallowedEx); }
    }

    private static GrownChildProfile? ResolveLiveProfile(LiveQaCampaignState state)
    {
        var reg = GrownChildRegistryService.Instance;
        if (!string.IsNullOrWhiteSpace(state.TargetChildNpcId)
            && reg.TryGetProfile(state.TargetChildNpcId, out var byId) && byId != null)
            return byId;

        if (!string.IsNullOrWhiteSpace(state.TargetChildName))
        {
            var byName = reg.GetAllProfiles().FirstOrDefault(p =>
                string.Equals(p.SourceChildName, state.TargetChildName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.DisplayName, state.TargetChildName, StringComparison.OrdinalIgnoreCase));
            if (byName != null)
                return byName;
        }

        // Only fall back to FirstOrDefault when no specific QA target was configured (never hijack a real child while waiting for a temporary QA toddler to be promoted!)
        if (!state.SpawnedTemporaryToddler
            && string.IsNullOrWhiteSpace(state.TargetChildNpcId)
            && string.IsNullOrWhiteSpace(state.TargetChildName))
        {
            return reg.GetAllProfiles().FirstOrDefault();
        }

        return null;
    }

    private static string ResolveLocalizedCareerLabel(string? careerId)
    {
        string normalized = GrownChildCareerRegistry.NormalizeCareerId(careerId);
        return I18n.Get(GrownChildCareerRegistry.ResolveById(normalized).DisplayNameI18nKey);
    }

    private static string BuildStepSummaryLine(int step, GrownChildProfile? profile, LiveQaCampaignState state)
    {
        int clamped = Math.Clamp(step, 1, TotalSteps);
        string childName = profile?.DisplayName ?? state.TargetChildName;
        if (string.IsNullOrWhiteSpace(childName))
            childName = I18n.Get("grown_child.creator.default_name");

        string rawCareer = profile != null ? profile.CareerPath : state.PreferredCareer;
        string careerLabel = ResolveLocalizedCareerLabel(rawCareer);
        bool isRancher = string.Equals(rawCareer, "Rancher", StringComparison.OrdinalIgnoreCase);
        bool isFisher = string.Equals(rawCareer, "Fisher", StringComparison.OrdinalIgnoreCase);

        return clamped switch
        {
            1 => $"Modo en vivo (Paso 1/{TotalSteps}): ¡{childName} ({careerLabel}) ya está en casa! Usa 'vb_gc_live next' para la Cinemática y el Creador.",
            2 => $"Modo en vivo (Paso 2/{TotalSteps}): Cinemática y Creador para {childName} ({careerLabel}). Confirma para iniciar Año 1 y usa 'vb_gc_live next'.",
            3 => $"Modo en vivo (Paso 3/{TotalSteps}): {childName} ({careerLabel}) pide su Casita Inicial (o Isla Jengibre). Acepta y construye o usa 'vb_gc_live next'.",
            4 => profile != null && !profile.ThankYouScenePlayed
                ? $"Modo en vivo (Paso 4/{TotalSteps}): Casita lista para {childName} ({careerLabel}) — Escena de Agradecimiento pendiente (sal a su mapa, háblale o usa 'vb_gc_live next')."
                : isRancher
                    ? $"Modo en vivo (Paso 4/{TotalSteps}): Casita lista para {childName} ({careerLabel}). Disfruta el Gallinero en vivo y luego usa 'vb_gc_live next'."
                    : isFisher
                        ? $"Modo en vivo (Paso 4/{TotalSteps}): Casita lista para {childName} ({careerLabel}). Míralo pescar y vender en la Caja de Envíos; luego usa 'vb_gc_live next'."
                        : $"Modo en vivo (Paso 4/{TotalSteps}): Casita lista para {childName} ({careerLabel}). Míralo trabajar su Mini-Huerto en vivo; luego usa 'vb_gc_live next'.",
            5 => isRancher
                ? $"Modo en vivo (Paso 5/{TotalSteps}): Etapa 3, Gallinero + Establo, ventas y decoración inicial listos para {childName} ({careerLabel}). Usa 'vb_gc_live next' para el Paso 6."
                : isFisher
                    ? $"Modo en vivo (Paso 5/{TotalSteps}): Etapa 3, pesca, mejora de Caña de Fibra con Willy y decoración inicial listos para {childName} ({careerLabel}). Usa 'vb_gc_live next' para el Paso 6."
                    : $"Modo en vivo (Paso 5/{TotalSteps}): Etapa 3, cosecha, ventas, compras y decoración inicial listos para {childName} ({careerLabel}). Usa 'vb_gc_live next' para el Paso 6.",
            6 => $"Modo en vivo (Paso 6/{TotalSteps}): {childName} ({careerLabel}) alcanzó su meta de ahorros para la Casita Grande con Cocina. Aprueba y usa 'vb_gc_live next'.",
            7 => $"Modo en vivo (Paso 7/{TotalSteps}): Casita Grande con cocina y 4 zonas decoradas lista para {childName} ({careerLabel}). Usa 'vb_gc_live next' para el Paso 8.",
            8 => $"Modo en vivo (Paso 8/{TotalSteps}): Visita sorpresa de cortejo junto a {childName} ({careerLabel}). Usa 'vb_gc_live next' para el Paso 9.",
            9 => $"Modo en vivo (Paso 9/{TotalSteps}): {childName} ({careerLabel}) pide tu bendición para casarse. Aprueba y usa 'vb_gc_live next' para el Paso 10.",
            10 => $"Modo en vivo (Paso 10/{TotalSteps}): ¡Boda Real en la Plaza y vida de casados para {childName} ({careerLabel})! Usa 'vb_gc_live next' para Acto 3 (Paso 11).",
            11 => $"Modo en vivo (Paso 11/{TotalSteps}): Acto 3 'La Gran Expansión' (112 días) listo para {childName} ({careerLabel}). Acepta multitarea y TerritoryBounds; luego usa 'vb_gc_live next'.",
            _ => $"Modo en vivo (Paso 12/{TotalSteps}): ¡Imperio Familiar completo para {childName} ({careerLabel})! Revisa carta, Hub -> Negocio y limpia con 'vb_gc_live revert all'."
        };
    }

    private static void AnnounceDayStep(int step, GrownChildProfile? profile, LiveQaCampaignState state)
    {
        int clamped = Math.Clamp(step, 1, TotalSteps);
        string hudText = BuildStepSummaryLine(clamped, profile, state);
        ModEntry.ModMonitor?.Log($"[LiveQA Paso {clamped}/{TotalSteps}] {hudText}", LogLevel.Info);
        if (Context.IsWorldReady && Game1.player != null)
        {
            Game1.addHUDMessage(new HudNotice(hudText, HUDMessage.newQuest_type));
        }
    }
}
