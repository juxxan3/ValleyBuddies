using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Execution;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Registers all Grown Children QA and diagnostic SMAPI console commands (vb_gc_*).
/// Extracted verbatim from ModEntry.RegisterConsoleCommands with zero behavioral changes.
/// </summary>
internal static class GrownChildConsoleCommands
{
    public static void Register(IModHelper helper, IMonitor monitor)
    {
        RegisterCoreCommands(helper, monitor);
        RegisterCreatorCommands(helper, monitor);
        RegisterMovementCommands(helper, monitor);
        RegisterIndependenceCommands(helper, monitor);
        RegisterRanchCommands(helper, monitor);
        RegisterFamilyCommands(helper, monitor);
        RegisterTerritoryCommands(helper, monitor);
        RegisterEstateCommands(helper, monitor);
    }

    private static void RegisterCoreCommands(IModHelper helper, IMonitor monitor)
    {
        // ── v8.0.0 Fase 1A: Grown Children QA Console Commands ──
        helper.ConsoleCommands.Add("vb_gc_help",
            "Displays the full Grown Children (Phase 1A + 1B + 2) QA command guide with examples. Usage: vb_gc_help",
            (_, _) =>
            {
                monitor.Log("================= VALLEY BUDDIES — GROWN CHILDREN QA COMMANDS =================", LogLevel.Info);
                monitor.Log("  [Status & Radar]", LogLevel.Info);
                monitor.Log("    vb_gc_help                              -> Shows this command guide.", LogLevel.Info);
                monitor.Log("    vb_gc_status                            -> Full report: children, independence, cottage, mini-farm, shop.", LogLevel.Info);
                monitor.Log("    vb_gc_where [childNpcId]                -> Live position, current activity, cottage & mini-farm tiles.", LogLevel.Info);
                monitor.Log("    vb_gc_debug_move                        -> Prints live Farmer.CanMove flags & overlapping NPC collision state.", LogLevel.Info);
                monitor.Log("    vb_gc_warp <child|cottage|home|shop> [id] -> Warps you instantly to child, cottage door, interior, or shop.", LogLevel.Info);
                monitor.Log("  [Phase 1A & 1B — Growth, Creator & Portraits]", LogLevel.Info);
                monitor.Log("    vb_gc_spawn_toddler_test [name] [m|f]   -> QA Host: Spawns a vanilla Age=3 toddler in FarmHouse.", LogLevel.Info);
                monitor.Log("    vb_gc_remove_toddler_test [name]        -> QA Host: Reverts promotion if any & removes test toddler.", LogLevel.Info);
                monitor.Log("    vb_gc_promote_test [slotIndex]          -> Promotes toddler with test recipe (alias: vb_gc_test_promote).", LogLevel.Info);
                monitor.Log("    vb_gc_revert_test [childNpcId]          -> Reverts grown child & restores vanilla toddler safely.", LogLevel.Info);
                monitor.Log("    vb_gc_open_creator [slotIndex|childId]  -> Opens Creator Menu (Edit / Create / QA Preview).", LogLevel.Info);
                monitor.Log("    vb_gc_open_portraits [childNpcId]       -> Opens Portrait Picker (5 filters, 6 expressions, custom_portraits).", LogLevel.Info);
                monitor.Log("    vb_gc_trigger_morning_prompt            -> Triggers natural morning toddler growth dialogue.", LogLevel.Info);
                monitor.Log("    vb_gc_test_growth_cutscene              -> Plays the atmospheric 4-act black-screen growth cutscene.", LogLevel.Info);
                monitor.Log("  [Phase 2 & v8.2.0–v8.4.0 — Independence, Vocations, Ranch, Marriage & Live QA]", LogLevel.Info);
                monitor.Log("    vb_gc_ask_independence [childNpcId]     -> Triggers cottage request dialogue (3 choices).", LogLevel.Info);
                monitor.Log("    vb_gc_unlock_robin [childNpcId]         -> Unlocks Child Cottage blueprint + 6 skins at Robin's shop.", LogLevel.Info);
                monitor.Log("    vb_gc_build_cottage [skin 0-5] [id]     -> Instant QA build on Farm, furnishes interior & plays Thank-You.", LogLevel.Info);
                monitor.Log("    vb_gc_minifarm <status|zone|shop|plant|water|grow|harvest|letter|help|routine|clear> [args]", LogLevel.Info);
                monitor.Log("    vb_gc_economy <status|addgold <n>|sell|buy|stage3|ask_upgrade|upgrade_now|ask_loan|repay_loan|banter> [id]", LogLevel.Info);
                monitor.Log("    vb_gc_gold <amount> [childNpcId]        -> Adjusts child SavingsGold directly (e.g. vb_gc_gold 15000).", LogLevel.Info);
                monitor.Log("    vb_gc_family [childKey]                 -> Opens the interactive Family & Children Hub (babies, toddlers & grown).", LogLevel.Info);
                monitor.Log("    vb_gc_ledger [childNpcId]               -> Opens the Savings Ledger tab in the Family Hub.", LogLevel.Info);
                monitor.Log("    vb_gc_decor <status|list|preview <1..10|id> [id] [--force-walls]|refresh [id]|theme <1..10|id>|step|all|clear_auto> [id] -> Tests 10-theme cottage decoration, instant theme preview & clean V2 refresh.", LogLevel.Info);
                monitor.Log("    vb_gc_ranch <status|setcareer <farmer|rancher>|marnie|ask_coop|place_coop|build_coop|ask_barn|place_barn|build_barn|upgrade_coop|upgrade_barn|tend|collect|villager_banter|villager_praise> [id]", LogLevel.Info);
                monitor.Log("    vb_gc_fisher <status|setcareer|fish_now|willy|sell|upgrade_rod> [childNpcId] -> Tests Fisher vocation, catches, Willy rod upgrades & bin sales.", LogLevel.Info);
                monitor.Log("    vb_gc_territory <list|setloc <locationName>|bounds|clearbounds|route <from> <to>> [childNpcId] -> Lists/assigns multi-farm territories, opens TerritoryBounds picker & inspects DynamicWarpGraph BFS routes.", LogLevel.Info);
                monitor.Log("    vb_gc_estate <status|prompt_expansion|unlock_expansion|add_materials <wood> <stone> [fiber]|sim_tick|build_next [instant]|move_building|pond_collect> [childNpcId] -> Tests Act 3 Expansion, autonomous builds, relocation & 60 FPS sim.", LogLevel.Info);
                monitor.Log("    vb_gc_marriage <status|setpartner [npc]|visit|propose|marry_now|wedding_event|help_now|banter|reset> [id]", LogLevel.Info);
                monitor.Log("    vb_gc_siblings <status|spawn_second|spawn_extra [Name] [m|f] [farmer|rancher|fisher]|spawn_trio|banter|snowball|play>", LogLevel.Info);
                monitor.Log("    vb_gc_debug_hud                         -> Prints live Family HUD button eligibility, rect, and UI mouse diagnostics.", LogLevel.Info);
                monitor.Log("    vb_gc_travel <status|menu|guest|sync> -> Travelling children: trips and local test guest.", LogLevel.Info);
                monitor.Log("    vb_gc_letter <list|send <id>> [childNpcId] -> Lists or delivers grown-child progress/parent-help mailbox letters.", LogLevel.Info);
                monitor.Log("    vb_gc_celebrate <status|birthday|dinner|dinner_now|anniversary> [id] -> Tests birthdays, Big Cottage dinners & anniversaries.", LogLevel.Info);
                monitor.Log("    vb_gc_live <start <Name> <male|female> <farmer|rancher|fisher> | next | finish_build | sibling [Name2] | status | off | revert [all]>", LogLevel.Info);
                monitor.Log("      End-to-End 12-Step Manual Campaign (incl. Act 3): vb_gc_live start <Name> male farmer|rancher|fisher -> advance 1-by-1 with 'vb_gc_live next' (sleep never skips steps or Robin's 2-day builds; use optional 'vb_gc_live finish_build' to finish builds manually).", LogLevel.Info);
                monitor.Log("===============================================================================", LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_gc_status",
            "Shows Grown Children status, independence progress, cottage coords, mini-farm stats, seed shop, and live NPC locations. Usage: vb_gc_status",
            (_, _) =>
            {
                if (!Context.IsWorldReady)
                {
                    monitor.Log("[GrownChildren] Load a save first.", LogLevel.Warn);
                    return;
                }
                var reg = ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.Instance;
                var bank = ValleyBuddies.Systems.GrownChildren.GrownChildPortraitBankService.Instance;
                bank.ReloadCatalog();
                var farm = Game1.getFarm();
                int reqIndepDays = ValleyBuddies.Systems.GrownChildren.GrownChildIndependenceService.GetConfiguredDaysBeforeIndependence();

                monitor.Log($"[GrownChildren] Active={reg.IsSystemActive} | EnableGrownChildren={ModEntry.Config.EnableGrownChildren} | DaysAsToddler={ModEntry.Config.DaysAsToddlerBeforeGrowth} | DaysBeforeIndependence={reqIndepDays} | MiniFarm={ModEntry.Config.EnableIndependentChildMiniFarm} | FarmHelp={ModEntry.Config.EnableIndependentChildFarmHelp} | CaveCombat={ModEntry.Config.AllowGrownChildCaveCombat}", LogLevel.Info);
                monitor.Log($"[GrownChildren] HardConflict={reg.HasHardChildModConflict} ({reg.HardConflictModName ?? "none"}) | SoftWarning={reg.HasSoftFamilyModWarning} ({reg.SoftFamilyModName ?? "none"})", LogLevel.Info);
                monitor.Log($"[GrownChildren] Portraits Bank: curated={bank.CuratedCount}, custom_portraits={bank.CustomCount} | SeedShopToday={ValleyBuddies.Systems.GrownChildren.GrownChildMiniFarmService.ResolveSeedShopLocation(Game1.player)}", LogLevel.Info);

                var vanillaKids = reg.InspectAllVanillaChildren();
                monitor.Log($"[GrownChildren] Vanilla Children detected: {vanillaKids.Count}", LogLevel.Info);
                foreach (var (ch, owner, houseName, slot, promoted) in vanillaKids)
                {
                    int daysAsToddler = Math.Max(0, ch.daysOld.Value - 55);
                    monitor.Log($"  - Slot {slot}: Name='{ch.Name}' Age={ch.Age} DaysOld={ch.daysOld.Value} (ToddlerDays={daysAsToddler}) House='{houseName}' Owner='{owner?.Name ?? "?"}' Invisible={ch.IsInvisible} Promoted={promoted}", LogLevel.Info);
                }

                var profiles = reg.GetAllProfiles();
                monitor.Log($"[GrownChildren] Promoted Grown Child Profiles: {profiles.Count}", LogLevel.Info);
                foreach (var p in profiles)
                {
                    var liveNpc = Game1.getCharacterFromName(p.ChildNpcId, mustBeVillager: false);
                    int daysGrown = Math.Max(0, Game1.Date.TotalDays - p.GrownOnTotalDay);
                    string indepState = p.IsIndependent
                        ? "Independent"
                        : (p.IndependenceApproved ? "Approved-WaitingRobin" : (p.IndependenceDeclinedStayHome ? "StayHome" : "Home"));
                    string cottageInfo = p.IsIndependent
                        ? $"{p.AssignedCottageIndoorsName}@({p.AssignedCottageTileX},{p.AssignedCottageTileY})"
                        : "none";
                    var childTerrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(p);
                    var mf = ValleyBuddies.Systems.GrownChildren.GrownChildMiniFarmService.GetMiniFarmCounts(childTerrLoc, p);
                    var schedStop = ValleyBuddies.Systems.GrownChildren.GrownChildHouseholdRoutineService.Instance.ResolveScheduledStop(p, Game1.timeOfDay);
                    var ownerP = Game1.GetPlayer(p.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
                    string spTitle = ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(p, ownerP, out var spNpc);
                    string spInfo = spNpc != null ? $"'{spTitle}' ({spNpc.displayName})" : "none";
                    int purchCnt = ValleyBuddies.Systems.GrownChildren.GrownChildEconomyService.CountActiveCatalogPurchases(p);
                    int purchTotal = ValleyBuddies.Systems.GrownChildren.GrownChildEconomyService.GetCatalogForProfile(p).Length;
                    int maxGarden = ValleyBuddies.Systems.GrownChildren.GrownChildMiniFarmService.GetMaxMiniFarmTilesForProfile(p);
                    var ownedAnimals = ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.GetOwnedAnimals(p);
                    string coopInfo = !string.IsNullOrWhiteSpace(p.AssignedCoopIndoorsName) ? $"{p.AssignedCoopIndoorsName}@({p.AssignedCoopTileX},{p.AssignedCoopTileY})" : "none";
                    string barnInfo = !string.IsNullOrWhiteSpace(p.AssignedBarnIndoorsName) ? $"{p.AssignedBarnIndoorsName}@({p.AssignedBarnTileX},{p.AssignedBarnTileY})" : "none";
                    monitor.Log($"  - {p.ChildNpcId} ('{p.DisplayName}') Career={p.CareerPath} Stage={p.GrowthStage}/4 AgeGrown={daysGrown}/{reqIndepDays} State={indepState} BigCottage={p.BigCottageUpgraded} Cottage={cottageInfo}", LogLevel.Info);
                    monitor.Log($"    Economy: Savings={p.SavingsGold}g TotalEarned={p.TotalGoldEarned}g Crops={p.TotalCropsHarvested} AnimalProducts={p.TotalAnimalProductsSold} FishCaught={p.TotalFishCaught} RodTier={p.FishingRodTier}/3 FishBasket={p.FishBasketIds?.Count ?? 0} Purchased={purchCnt}/{purchTotal} | SpouseTitle={spInfo}", LogLevel.Info);
                    monitor.Log($"    Ranch: Coop={coopInfo} | Barn={barnInfo} | OwnedAnimals={ownedAnimals.Count}", LogLevel.Info);
                    monitor.Log($"    Romance: Partner={(string.IsNullOrWhiteSpace(p.PartnerNpcId) ? "none" : p.PartnerNpcId)} | CourtshipStage={p.CourtshipStage}/4 | Visits={p.CourtshipVisitsCompleted} | WeddingDay={p.WeddingScheduledTotalDay}", LogLevel.Info);
                    monitor.Log($"    Pers={p.PersonalityArchetype} Cave={p.CaveArchetype} Portrait='{p.Appearance?.PortraitId ?? string.Empty}' MiniFarm=[safe={mf.SafeTiles}/{maxGarden}, planted={mf.Planted}, watered={mf.Watered}, ready={mf.ReadyToHarvest}]", LogLevel.Info);
                    var terr = p.Territory;
                    string terrBounds = terr != null && terr.HasBounds
                        ? $"({terr.BoundsX},{terr.BoundsY},{terr.BoundsWidth}x{terr.BoundsHeight})"
                        : "full";
                    int terrLv = terr != null ? Math.Clamp(terr.ExpansionLevel, 1, 4) : 1;
                    bool terrUnlocked = terr?.ExpansionUnlocked == true;
                    bool terrExistingHouse = terr?.UsesExistingHouse == true;
                    int terrWood = terr?.WoodCount ?? 0;
                    int terrStone = terr?.StoneCount ?? 0;
                    int terrFiber = terr?.FiberCount ?? 0;
                    monitor.Log($"    Territory=[Loc={p.EffectiveTerritoryLocationName}, Bounds={terrBounds}, ExistingHouse={terrExistingHouse}, Exp=Lv{terrLv}/Unlocked={terrUnlocked}, Mat=W{terrWood}/S{terrStone}/F{terrFiber}]", LogLevel.Info);
                    Point homeDoor = p.IsIndependent ? ValleyBuddies.Systems.GrownChildren.GrownChildIndependenceService.GetCottageDoorExteriorTile(p) : Point.Zero;
                    string parkedInfo = string.IsNullOrWhiteSpace(terr?.ParkedCottageIndoorsName) ? "none" : terr!.ParkedCottageIndoorsName;
                    monitor.Log($"    Home=[Sleeps='{p.HomeLocationName}', DoorMap={GrownChildTerritoryHelper.ResolveHomeExteriorLocationName(p)}@({homeDoor.X},{homeDoor.Y}), ParkedCottage={parkedInfo}] | Works=[{p.EffectiveTerritoryLocationName}] | Commute={(GrownChildTerritoryHelper.IsHomeExteriorOnTerritory(p) ? "no" : "yes")}", LogLevel.Info);
                    monitor.Log($"    Live={(liveNpc != null ? $"{liveNpc.currentLocation?.NameOrUniqueName}@({liveNpc.TilePoint.X},{liveNpc.TilePoint.Y})" : "NONE")} | HostSchedule={schedStop.LocationName}({schedStop.TargetTile.X},{schedStop.TargetTile.Y})[{schedStop.ActivityTag}]", LogLevel.Info);
                }
            });

        Action<string, string[]> promoteTestHandler = (_, args) =>
        {
            if (!Context.IsWorldReady || !Context.IsMainPlayer)
            {
                monitor.Log("[GrownChildren] Host-only command; load a save first.", LogLevel.Warn);
                return;
            }
            int requestedSlot = (args.Length > 0 && int.TryParse(args[0], out int s)) ? s : 0;
            var reg = ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.Instance;
            var vanillaKids = reg.InspectAllVanillaChildren()
                .Where(x => !x.IsPromoted && x.Child.Age >= 3)
                .ToList();

            if (vanillaKids.Count == 0)
            {
                monitor.Log("[GrownChildren] No unpromoted vanilla toddler (Age >= 3) found in FarmHouse/Cabins.", LogLevel.Warn);
                return;
            }

            var chosen = vanillaKids.FirstOrDefault(x => x.SlotIndex == requestedSlot);
            if (chosen.Child == null)
                chosen = vanillaKids[0];

            bool isMale = chosen.Child.Gender == Gender.Male;
            var testProfile = new ValleyBuddies.Systems.GrownChildren.GrownChildProfile
            {
                DisplayName = string.IsNullOrWhiteSpace(chosen.Child.displayName) ? chosen.Child.Name : chosen.Child.displayName,
                PersonalityArchetype = "Adventurous",
                CaveArchetype = "Vanguard",
                AllowCaveCombat = ModEntry.Config.AllowGrownChildCaveCombat,
                Appearance = new ValleyBuddies.Systems.GrownChildren.GrownChildAppearance
                {
                    IsMale = isMale,
                    Pronouns = isMale ? "Male" : "Female",
                    SkinIndex = chosen.Child.darkSkinned.Value ? 12 : 1,
                    HairStyle = isMale ? 4 : 18,
                    HairColorHex = "#5A3825",
                    EyeColorHex = "#3A7D44",
                    ShirtId = ValleyBuddies.Systems.GrownChildren.GrownChildSpriteBaker.ResolveDefaultDyeableShirtId(isMale),
                    ShirtTintHex = isMale ? "#4A78B5" : "#C95D79",
                    PantsId = "0",
                    PantsColorHex = "#2E4F7A",
                    AccessoryIndex = -1,
                    ShoeColorIndex = 0,
                    PortraitId = string.Empty
                }
            };

            if (reg.PromoteVanillaChild(chosen.Owner, chosen.Child, chosen.SlotIndex, testProfile, out string msg))
                monitor.Log($"[GrownChildren] SUCCESS: {msg}", LogLevel.Info);
            else
                monitor.Log($"[GrownChildren] FAILED: {msg}", LogLevel.Warn);
        };

        helper.ConsoleCommands.Add("vb_gc_test_promote",
            "QA: Promotes an eligible vanilla toddler Child (Age >= 3) with a test recipe. Alias: vb_gc_promote_test. Usage: vb_gc_test_promote [slotIndex]",
            promoteTestHandler);

        helper.ConsoleCommands.Add("vb_gc_promote_test",
            "QA: Promotes an eligible vanilla toddler Child (Age >= 3) with a test recipe. Alias of vb_gc_test_promote. Usage: vb_gc_promote_test [slotIndex]",
            promoteTestHandler);

        helper.ConsoleCommands.Add("vb_gc_revert_test",
            "QA: Reverts a promoted grown child profile (or 'all' for all profiles), removes the dynamic NPC, restores real vanilla children, and deletes temporary QA toddlers. Usage: vb_gc_revert_test [childNpcId|all]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || !Context.IsMainPlayer)
                {
                    monitor.Log("[GrownChildren] Host-only command; load a save first.", LogLevel.Warn);
                    return;
                }
                var reg = ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.Instance;
                var ownerHouse = Utility.getHomeOfFarmer(Game1.player);

                if (args.Length > 0 && string.Equals(args[0], "all", StringComparison.OrdinalIgnoreCase))
                {
                    if (ValleyBuddies.Systems.GrownChildren.GrownChildLiveQaService.Instance.HandleCommand(new[] { "revert", "all" }, out string allRep))
                        monitor.Log($"[GrownChildren] SUCCESS: {allRep}", LogLevel.Info);
                    else
                        monitor.Log($"[GrownChildren] FAILED: {allRep}", LogLevel.Warn);
                    return;
                }

                string? targetId = args.Length > 0 ? args[0] : reg.GetAllProfiles().FirstOrDefault()?.ChildNpcId;
                if (string.IsNullOrWhiteSpace(targetId))
                {
                    monitor.Log("[GrownChildren] No promoted grown child profiles to revert.", LogLevel.Warn);
                    return;
                }
                string? sourceName = reg.TryGetProfile(targetId, out var profBefore) ? profBefore?.SourceChildName : null;
                if (reg.RevertPromotedChild(targetId, out string msg))
                {
                    if (ownerHouse != null && !string.IsNullOrWhiteSpace(sourceName))
                    {
                        var qaToddler = ownerHouse.characters.OfType<StardewValley.Characters.Child>()
                            .FirstOrDefault(c => c != null
                                && string.Equals(c.Name, sourceName, StringComparison.OrdinalIgnoreCase)
                                && c.modData != null
                                && c.modData.ContainsKey(ValleyBuddies.Systems.GrownChildren.GrownChildLiveQaService.QaTempChildModDataKey));
                        if (qaToddler != null)
                        {
                            ownerHouse.characters.Remove(qaToddler);
                            msg += $" (Also removed temporary QA toddler '{qaToddler.Name}'.)";
                        }
                    }
                    ValleyBuddies.Systems.GrownChildren.GrownChildFamilyStatusService.Instance.InvalidateChildCache();
                    monitor.Log($"[GrownChildren] SUCCESS: {msg}", LogLevel.Info);
                }
                else
                {
                    monitor.Log($"[GrownChildren] FAILED: {msg}", LogLevel.Warn);
                }
            });

    }

    private static void RegisterCreatorCommands(IModHelper helper, IMonitor monitor)
    {
        helper.ConsoleCommands.Add("vb_gc_open_creator",
            "QA: Opens GrownChildCreatorMenu in Edit mode (existing childNpcId), Create mode (eligible toddler), or Preview mode (if no children exist). Usage: vb_gc_open_creator [slotIndex|childNpcId]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    monitor.Log("[GrownChildren] Load a save first.", LogLevel.Warn);
                    return;
                }
                var reg = ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.Instance;
                string? arg = args.Length > 0 ? args[0] : null;

                // 1. Edit existing promoted child by ID
                if (!string.IsNullOrWhiteSpace(arg) && reg.TryGetProfile(arg, out var existingProf) && existingProf != null)
                {
                    if (!Context.IsMainPlayer && existingProf.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                    {
                        monitor.Log($"[GrownChildren] Only the Host or the child's owner can edit '{existingProf.ChildNpcId}'.", LogLevel.Warn);
                        return;
                    }
                    Game1.activeClickableMenu = ValleyBuddies.Systems.GrownChildren.GrownChildCreatorMenu.CreateForEditing(
                        Game1.player, existingProf, updated =>
                        {
                            if (Context.IsMainPlayer)
                                reg.UpdatePromotedChild(updated, out _);
                            else
                                ModEntry.MultiplayerSync?.SendChildProfileUpsertRequest(updated, isNewPromotion: false, slotIndex: updated.SlotIndex, sourceChildName: updated.SourceChildName);
                        });
                    monitor.Log($"[GrownChildren] Opened Creator in EDIT mode for '{existingProf.ChildNpcId}'.", LogLevel.Info);
                    return;
                }

                // 2. Create mode if an unpromoted toddler exists
                int reqSlot = (!string.IsNullOrWhiteSpace(arg) && int.TryParse(arg, out int parsedSlot)) ? parsedSlot : 0;
                var vanillaKids = reg.InspectAllVanillaChildren().Where(x => !x.IsPromoted && x.Child.Age >= 3).ToList();
                if (vanillaKids.Count > 0)
                {
                    var chosen = vanillaKids.FirstOrDefault(x => x.SlotIndex == reqSlot);
                    if (chosen.Child == null) chosen = vanillaKids[0];
                    ValleyBuddies.Systems.GrownChildren.GrownChildGrowthTriggerService.OpenCreatorForPromotion(chosen.Owner, chosen.Child, chosen.SlotIndex);
                    monitor.Log($"[GrownChildren] Opened Creator in CREATE mode for vanilla Child '{chosen.Child.Name}' (slot {chosen.SlotIndex}).", LogLevel.Info);
                    return;
                }

                // 3. Fallback: QA Preview mode (works on any save!)
                Game1.activeClickableMenu = ValleyBuddies.Systems.GrownChildren.GrownChildCreatorMenu.CreateForQaPreview(Game1.player);
                monitor.Log("[GrownChildren] Opened in QA Preview mode (no toddler in FarmHouse). Run 'vb_gc_spawn_toddler_test <Name> <male|female>' first to test full creation & Phase 2!", LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_gc_spawn_toddler_test",
            "QA Host: Spawns a vanilla Age=3 toddler (daysOld=90) in your FarmHouse so you can test the full Growth Creator and Phase 2 flow on any save. Usage: vb_gc_spawn_toddler_test <Name> [male|female]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.player == null)
                {
                    monitor.Log("[GrownChildren] Host-only command; load a save first.", LogLevel.Warn);
                    return;
                }

                var house = Utility.getHomeOfFarmer(Game1.player);
                if (house == null)
                {
                    monitor.Log("[GrownChildren] Could not resolve FarmHouse for the Host player.", LogLevel.Warn);
                    return;
                }

                string childName = (args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]))
                    ? args[0].Trim()
                    : Utilities.I18n.Get("grown_child.creator.default_name");
                if (childName.Length > 24)
                    childName = childName.Substring(0, 24);

                bool isMale = true;
                if (args.Length > 1 && ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.TryParseGenderArg(args[1], out bool parsedMale))
                {
                    isMale = parsedMale;
                }
                else if (args.Length == 1 && ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.TryParseGenderArg(args[0], out bool onlyArgMale))
                {
                    isMale = onlyArgMale;
                    childName = Utilities.I18n.Get("grown_child.creator.default_name");
                }

                var existing = house.characters
                    .OfType<StardewValley.Characters.Child>()
                    .FirstOrDefault(c => string.Equals(c.Name, childName, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    monitor.Log($"[GrownChildren] A vanilla Child named '{existing.Name}' already exists in '{house.NameOrUniqueName}' (Age={existing.Age}, DaysOld={existing.daysOld.Value}).", LogLevel.Warn);
                    return;
                }

                Point spawnTile = Point.Zero;
                try { spawnTile = house.getRandomOpenPointInHouse(Game1.random); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Console", swallowedEx); }
                if (spawnTile == Point.Zero)
                {
                    Point entry = house.getEntryLocation();
                    spawnTile = new Point(entry.X, Math.Max(1, entry.Y - 2));
                }

                var child = new StardewValley.Characters.Child(childName, isMale, isDarkSkinned: false, Game1.player)
                {
                    Age = 3,
                    Gender = isMale ? Gender.Male : Gender.Female
                };
                child.daysOld.Value = 90;
                child.modData[ValleyBuddies.Systems.GrownChildren.GrownChildLiveQaService.QaTempChildModDataKey] = "true";
                child.currentLocation = house;
                child.setTileLocation(spawnTile.ToVector2());
                try { child.reloadSprite(); } catch (Exception swallowedEx) { GrownChildDiag.Ignored("Console", swallowedEx); }
                house.characters.Add(child);

                monitor.Log(
                    $"[GrownChildren] Spawned test toddler '{child.Name}' ({(isMale ? "Male" : "Female")}, Age=3, DaysOld=90) in '{house.NameOrUniqueName}' @ ({spawnTile.X},{spawnTile.Y}). " +
                    "Run 'vb_gc_open_creator' or 'vb_gc_trigger_morning_prompt' now to test full promotion & Phase 2! (Use 'vb_gc_remove_toddler_test " + child.Name + "' to clean up.)",
                    LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_gc_remove_toddler_test",
            "QA Host: Reverts any promoted grown child matching [name] and removes the vanilla Child from your FarmHouse. Usage: vb_gc_remove_toddler_test [name]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.player == null)
                {
                    monitor.Log("[GrownChildren] Host-only command; load a save first.", LogLevel.Warn);
                    return;
                }

                var house = Utility.getHomeOfFarmer(Game1.player);
                if (house == null)
                {
                    monitor.Log("[GrownChildren] Could not resolve FarmHouse for the Host player.", LogLevel.Warn);
                    return;
                }

                string? targetName = (args.Length > 0 && !string.IsNullOrWhiteSpace(args[0])) ? args[0].Trim() : null;
                var reg = ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.Instance;

                // If a promoted profile matches the child's source name (or ChildNpcId/DisplayName), revert it first cleanly.
                var matchingProfile = reg.GetAllProfiles().FirstOrDefault(p =>
                    !string.IsNullOrWhiteSpace(targetName)
                        ? (string.Equals(p.SourceChildName, targetName, StringComparison.OrdinalIgnoreCase)
                           || string.Equals(p.ChildNpcId, targetName, StringComparison.OrdinalIgnoreCase)
                           || string.Equals(p.DisplayName, targetName, StringComparison.OrdinalIgnoreCase))
                        : false);

                if (matchingProfile != null)
                {
                    reg.RevertPromotedChild(matchingProfile.ChildNpcId, out string revMsg);
                    monitor.Log($"[GrownChildren] Reverted promoted child before removal: {revMsg}", LogLevel.Info);
                    targetName = matchingProfile.SourceChildName;
                }

                var childrenInHouse = house.characters.OfType<StardewValley.Characters.Child>().ToList();
                StardewValley.Characters.Child? childToRemove = !string.IsNullOrWhiteSpace(targetName)
                    ? childrenInHouse.FirstOrDefault(c => string.Equals(c.Name, targetName, StringComparison.OrdinalIgnoreCase))
                    : childrenInHouse.LastOrDefault();

                if (childToRemove == null)
                {
                    monitor.Log($"[GrownChildren] No vanilla Child matching '{targetName ?? "(any)"}' found in '{house.NameOrUniqueName}'.", LogLevel.Warn);
                    return;
                }

                // Also check if an unnamed removal targets a promoted child whose toddler was hidden
                if (matchingProfile == null)
                {
                    var hiddenProf = reg.GetAllProfiles().FirstOrDefault(p =>
                        string.Equals(p.SourceChildName, childToRemove.Name, StringComparison.OrdinalIgnoreCase));
                    if (hiddenProf != null)
                    {
                        reg.RevertPromotedChild(hiddenProf.ChildNpcId, out string revMsg);
                        monitor.Log($"[GrownChildren] Reverted promoted child before removal: {revMsg}", LogLevel.Info);
                    }
                }

                house.characters.Remove(childToRemove);
                monitor.Log($"[GrownChildren] Removed vanilla Child '{childToRemove.Name}' from '{house.NameOrUniqueName}'.", LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_gc_open_portraits",
            "QA: Opens GrownChildPortraitPickerMenu directly to test filters, suggestions, 6 expressions, and custom_portraits/. Usage: vb_gc_open_portraits [childNpcId]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    monitor.Log("[GrownChildren] Load a save first.", LogLevel.Warn);
                    return;
                }
                var reg = ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.Instance;
                string? targetId = args.Length > 0 ? args[0] : reg.GetAllProfiles().FirstOrDefault()?.ChildNpcId;
                ValleyBuddies.Systems.GrownChildren.GrownChildProfile? profile = null;
                if (!string.IsNullOrWhiteSpace(targetId))
                    reg.TryGetProfile(targetId, out profile);

                bool isRealProfile = profile != null;
                if (isRealProfile && profile != null && !Context.IsMainPlayer && profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                {
                    monitor.Log($"[GrownChildren] Only the Host or the child's owner can edit portraits for '{profile.ChildNpcId}'.", LogLevel.Warn);
                    return;
                }
                var working = profile?.Clone() ?? new ValleyBuddies.Systems.GrownChildren.GrownChildProfile
                {
                    ChildNpcId = "VB_Child_QA_Portrait",
                    DisplayName = Utilities.I18n.Get("grown_child.creator.default_name"),
                    ParentTitle = ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.ResolveEffectiveParentTitle(null, Game1.player)
                };

                Game1.activeClickableMenu = new ValleyBuddies.Systems.GrownChildren.GrownChildPortraitPickerMenu(
                    Game1.player,
                    working,
                    onPortraitChosen: chosenId =>
                    {
                        monitor.Log($"[GrownChildren] Portrait selected in QA picker: '{(string.IsNullOrEmpty(chosenId) ? "AUTO" : chosenId)}'.", LogLevel.Info);
                        if (isRealProfile && profile != null)
                        {
                            var updated = profile.Clone();
                            updated.Appearance.PortraitId = chosenId;
                            if (Context.IsMainPlayer)
                                reg.UpdatePromotedChild(updated, out _);
                            else
                                ModEntry.MultiplayerSync?.SendChildProfileUpsertRequest(updated, isNewPromotion: false, slotIndex: updated.SlotIndex, sourceChildName: updated.SourceChildName);
                        }
                    },
                    onCancel: () => { });
                monitor.Log($"[GrownChildren] Opened Portrait Picker ({(isRealProfile ? working.ChildNpcId : "QA Preview")}).", LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_gc_trigger_morning_prompt",
            "QA: Immediately triggers the natural morning growth prompt if an unpromoted toddler (Age >= 3) exists in your FarmHouse/Cabin. Usage: vb_gc_trigger_morning_prompt",
            (_, _) =>
            {
                if (ValleyBuddies.Systems.GrownChildren.GrownChildGrowthTriggerService.Instance.TryTriggerNowForQa(out string report))
                    monitor.Log($"[GrownChildren] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_test_growth_cutscene",
            "QA: Immediately plays the atmospheric 4-act black-screen growth cutscene (promotes toddler if present, or opens QA Preview). Usage: vb_gc_test_growth_cutscene",
            (_, _) =>
            {
                if (ValleyBuddies.Systems.GrownChildren.GrownChildGrowthTriggerService.Instance.TryTriggerGrowthCutsceneForQa(out string report))
                    monitor.Log($"[GrownChildren] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren] {report}", LogLevel.Warn);
            });

    }

    private static void RegisterMovementCommands(IModHelper helper, IMonitor monitor)
    {
        helper.ConsoleCommands.Add("vb_gc_where",
            "QA: Compact radar showing each grown child's live map/tile, current activity, cottage location, and mini-farm status. Usage: vb_gc_where [childNpcId]",
            (_, args) =>
            {
                if (!Context.IsWorldReady)
                {
                    monitor.Log("[GrownChildren] Load a save first.", LogLevel.Warn);
                    return;
                }
                var reg = ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.Instance;
                var list = reg.GetAllProfiles();
                if (args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]))
                {
                    var single = ValleyBuddies.Systems.GrownChildren.GrownChildIndependenceService.ResolveTargetProfile(args[0]);
                    list = single != null ? new List<ValleyBuddies.Systems.GrownChildren.GrownChildProfile> { single } : new List<ValleyBuddies.Systems.GrownChildren.GrownChildProfile>();
                }
                if (list.Count == 0)
                {
                    monitor.Log("[GrownChildren] No promoted grown children found.", LogLevel.Warn);
                    return;
                }
                var farm = Game1.getFarm();
                foreach (var p in list)
                {
                    var npc = Game1.getCharacterFromName(p.ChildNpcId, mustBeVillager: false);
                    string locStr = npc?.currentLocation != null ? $"{npc.currentLocation.NameOrUniqueName} @ ({npc.TilePoint.X},{npc.TilePoint.Y})" : "NOT_IN_WORLD";
                    string activity;
                    if (NpcActionExecutor.Instance.IsManagedCompanion(p.ChildNpcId))
                        activity = "Accompanying player";
                    else if (npc?.currentLocation?.NameOrUniqueName is "SeedShop" or "JojaMart")
                        activity = $"Buying seeds ({npc.currentLocation.NameOrUniqueName})";
                    else if (npc?.currentLocation?.NameOrUniqueName == "FishShop")
                        activity = "Visiting Willy's FishShop";
                    else if (GrownChildFisherService.Instance.HasActivePhysicalOrder(p.ChildNpcId))
                        activity = $"Fishing / shipping catch ({npc?.currentLocation?.NameOrUniqueName ?? "?"})";
                    else if (npc?.currentLocation is Farm && p.IsIndependent)
                    {
                        Point porch = ValleyBuddies.Systems.GrownChildren.GrownChildIndependenceService.GetCottageDoorExteriorTile(p);
                        activity = (porch != Point.Zero && Vector2.Distance(npc.Tile, porch.ToVector2()) <= 9f)
                            ? "Tending mini-garden"
                            : "Helping / walking on Farm";
                    }
                    else if (npc?.currentLocation != null && string.Equals(npc.currentLocation.NameOrUniqueName, p.HomeLocationName, StringComparison.OrdinalIgnoreCase))
                        activity = Game1.timeOfDay >= 2130 ? "Resting / bedtime at home" : "Relaxing at home";
                    else
                        activity = "Out in the valley";

                    string cottageStr = p.IsIndependent
                        ? $"Home={p.HomeLocationName} (door map {GrownChildTerritoryHelper.ResolveHomeExteriorLocationName(p)}{(p.Territory?.UsesExistingHouse == true ? ", existing house" : $", cottage @({p.AssignedCottageTileX},{p.AssignedCottageTileY})")}) | Territory={p.EffectiveTerritoryLocationName}"
                        : $"Home={p.HomeLocationName} | Territory={p.EffectiveTerritoryLocationName}";
                    var childTerrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(p);
                    var mf = ValleyBuddies.Systems.GrownChildren.GrownChildMiniFarmService.GetMiniFarmCounts(childTerrLoc, p);
                    var schedStop = ValleyBuddies.Systems.GrownChildren.GrownChildHouseholdRoutineService.Instance.ResolveScheduledStop(p, Game1.timeOfDay);
                    int purchCnt = ValleyBuddies.Systems.GrownChildren.GrownChildEconomyService.CountActiveCatalogPurchases(p);
                    int purchTotal = ValleyBuddies.Systems.GrownChildren.GrownChildEconomyService.GetCatalogForProfile(p).Length;
                    int ownAnimalCnt = ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.GetOwnedAnimals(p).Count;
                    string workStr = p.IsRancher
                        ? $"Ranch=(Coop={(string.IsNullOrWhiteSpace(p.AssignedCoopIndoorsName) ? "none" : $"({p.AssignedCoopTileX},{p.AssignedCoopTileY})")}, Barn={(string.IsNullOrWhiteSpace(p.AssignedBarnIndoorsName) ? "none" : $"({p.AssignedBarnTileX},{p.AssignedBarnTileY})")}, Animals={ownAnimalCnt}, Sold={p.TotalAnimalProductsSold})"
                        : (p.IsFisher
                            ? $"Fisher=(RodTier={p.FishingRodTier}/3, Caught={p.TotalFishCaught}, Basket={p.FishBasketIds?.Count ?? 0}/{GrownChildFisherService.MaxFishBasket})"
                            : (p.IsIndependent
                                ? $"MiniFarm=({mf.Planted}/{mf.SafeTiles} planted, {mf.Watered} watered, {mf.ReadyToHarvest} ready)"
                                : "MiniFarm=n/a"));
                    string romStr = string.IsNullOrWhiteSpace(p.PartnerNpcId)
                        ? "Romance=Single"
                        : $"Romance={p.PartnerNpcId}(Stage={p.CourtshipStage}/4)";
                    var jDbg = ValleyBuddies.Systems.GrownChildren.GrownChildHouseholdRoutineService.Instance.GetActiveJourneyDebugInfo(p.ChildNpcId);
                    string journeySuffix = !jDbg.Active ? string.Empty : $" | Journey: {jDbg.RemainingMapsSummary}{(jDbg.WaitingAtClosedDoor ? " [WaitingAtDoor<09:00]" : string.Empty)}";
                    int npcSpeed = npc?.speed ?? 0;
                    bool hasCtrl = npc?.controller != null;
                    int ctrlSteps = npc?.controller?.pathToEndPoint?.Count ?? 0;
                    string walkDiag = $"Walk=(Speed={npcSpeed}, HasController={hasCtrl}, ControllerSteps={ctrlSteps}, CurrentMapWaypoints={jDbg.WaypointsCount}, RemainingMaps=[{jDbg.RemainingMapsSummary}])";
                    monitor.Log($"[Where] {p.DisplayName} ({p.ChildNpcId}) Career={p.CareerPath} Stage={p.GrowthStage}/4 Savings={p.SavingsGold}g Seeds={p.GetTotalSeedsCount()} Loan={p.LoanOwedToParentGold}g (Bought={purchCnt}/{purchTotal} Big={p.BigCottageUpgraded}) -> {locStr} | Activity: {activity}{journeySuffix} | {walkDiag} | HostSched={schedStop.LocationName}({schedStop.TargetTile.X},{schedStop.TargetTile.Y})[{schedStop.ActivityTag}] | {cottageStr} | {workStr} | {romStr}", LogLevel.Info);
                    if (p.IsIndependent)
                        monitor.Log($"[Where]   {GrownChildTerritoryWorkDirector.Instance.GetZoneClearingDebugLine(p)}", LogLevel.Info);
                }
            });

        helper.ConsoleCommands.Add("vb_gc_debug_move",
            "Prints live Farmer.CanMove flags, active menu/dialogue locks, and nearby NPC bounding-box overlaps. Usage: vb_gc_debug_move",
            (_, _) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    monitor.Log("[MoveDebug] Load a save first.", LogLevel.Warn);
                    return;
                }
                var p = Game1.player;
                var loc = Game1.currentLocation;
                Rectangle pBox = p.GetBoundingBox();
                var overlaps = new List<string>();
                if (loc?.characters != null)
                {
                    foreach (var ch in loc.characters)
                    {
                        if (ch == null) continue;
                        if (ch.GetBoundingBox().Intersects(pBox))
                        {
                            overlaps.Add($"{ch.Name}(passThrough={ch.farmerPassesThrough}, tile={ch.TilePoint.X},{ch.TilePoint.Y})");
                        }
                    }
                }
                string overlapStr = overlaps.Count > 0 ? string.Join(", ", overlaps) : "none";
                monitor.Log(
                    $"[MoveDebug] CanMove={p.CanMove} | canMove={p.canMove} | dialogueUp={Game1.dialogueUp} | eventUp={Game1.eventUp} | freezeControls={Game1.freezeControls} | activeClickableMenu={(Game1.activeClickableMenu?.GetType().Name ?? "null")} | currentSpeaker={(Game1.currentSpeaker?.Name ?? "null")} | lastQuestionKey={(loc?.lastQuestionKey ?? "null")} | afterQuestion!=null={(loc?.afterQuestion != null)} | freezePause={p.freezePause} | UsingTool={p.UsingTool} | isEating={p.isEating} | PauseForSingleAnim={p.FarmerSprite?.PauseForSingleAnimation ?? false} | objDlgQueue={Game1.currentObjectDialogue.Count} | overlappingNpcs=[{overlapStr}]",
                    LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_gc_warp",
            "QA: Instantly warps you to <child|cottage|home|shop> for a grown child. Usage: vb_gc_warp <child|cottage|home|shop> [childNpcId]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    monitor.Log("[GrownChildren] Load a save first.", LogLevel.Warn);
                    return;
                }
                string target = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "child";
                string? childId = args.Length > 1 ? args[1] : null;
                var profile = ValleyBuddies.Systems.GrownChildren.GrownChildIndependenceService.ResolveTargetProfile(childId);

                switch (target)
                {
                    case "child":
                    {
                        if (profile == null) { monitor.Log("[GrownChildren] No promoted grown child found.", LogLevel.Warn); return; }
                        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                        if (npc?.currentLocation == null) { monitor.Log($"[GrownChildren] '{profile.DisplayName}' is not currently placed in a location.", LogLevel.Warn); return; }
                        Point stand = NpcActionExecutor.GetAdjacentWalkableTile(npc.currentLocation, npc.TilePoint, npc.TilePoint, npc);
                        if (stand == Point.Zero)
                            stand = npc.TilePoint;
                        Game1.warpFarmer(npc.currentLocation.NameOrUniqueName, stand.X, stand.Y, Game1.player.FacingDirection, isStructure: npc.currentLocation.isStructure.Value);
                        monitor.Log($"[GrownChildren] Warped to '{profile.DisplayName}' at {npc.currentLocation.NameOrUniqueName} ({stand.X},{stand.Y}).", LogLevel.Info);
                        break;
                    }
                    case "cottage":
                    {
                        if (profile == null || !profile.IsIndependent) { monitor.Log("[GrownChildren] Child does not have a cottage yet. Use vb_gc_build_cottage first.", LogLevel.Warn); return; }
                        Point porch = ValleyBuddies.Systems.GrownChildren.GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
                        if (porch == Point.Zero) { monitor.Log("[GrownChildren] Cottage coordinates unavailable.", LogLevel.Warn); return; }
                        Game1.warpFarmer("Farm", porch.X, porch.Y, flip: false);
                        monitor.Log($"[GrownChildren] Warped to '{profile.DisplayName}'s cottage porch & mini-garden at Farm ({porch.X},{porch.Y}).", LogLevel.Info);
                        break;
                    }
                    case "home":
                    {
                        if (profile == null) { monitor.Log("[GrownChildren] No promoted grown child found.", LogLevel.Warn); return; }
                        string homeLocName = string.IsNullOrWhiteSpace(profile.HomeLocationName) ? "FarmHouse" : profile.HomeLocationName;
                        var loc = Game1.getLocationFromName(homeLocName);
                        if (loc == null) { monitor.Log($"[GrownChildren] Home location '{homeLocName}' not found.", LogLevel.Warn); return; }
                        int wx = loc is StardewValley.Locations.FarmHouse fh ? fh.getEntryLocation().X : 6;
                        int wy = loc is StardewValley.Locations.FarmHouse fh2 ? Math.Max(4, fh2.getEntryLocation().Y - 1) : 8;
                        Game1.warpFarmer(homeLocName, wx, wy, Game1.player.FacingDirection, isStructure: loc.isStructure.Value);
                        monitor.Log($"[GrownChildren] Warped inside '{profile.DisplayName}'s home '{homeLocName}' ({wx},{wy}).", LogLevel.Info);
                        break;
                    }
                    case "shop":
                    {
                        string shopName = GrownChildCareerRegistry.Resolve(profile).ResolvePreferredShopLocationName(Game1.player);
                        if (string.IsNullOrWhiteSpace(shopName))
                            shopName = "SeedShop";
                        (int sx, int sy) = shopName.ToLowerInvariant() switch
                        {
                            "fishshop" => (4, 7),
                            "animalshop" => (12, 16),
                            "jojamart" => (11, 24),
                            "seedshop" => (7, 21),
                            _ => (6, 8)
                        };
                        Game1.warpFarmer(shopName, sx, sy, flip: false);
                        monitor.Log($"[GrownChildren] Warped to preferred shop '{shopName}' ({sx},{sy}).", LogLevel.Info);
                        break;
                    }
                    default:
                        monitor.Log("[GrownChildren] Usage: vb_gc_warp <child|cottage|home|shop> [childNpcId]", LogLevel.Warn);
                        break;
                }
            });

    }

    private static void RegisterIndependenceCommands(IModHelper helper, IMonitor monitor)
    {
        helper.ConsoleCommands.Add("vb_gc_ask_independence",
            "QA: Simulates reaching Year 1 (112 days) and immediately triggers the full cottage independence request dialogue (3 choices). Usage: vb_gc_ask_independence [childNpcId]",
            (_, args) =>
            {
                string? childId = args.Length > 0 ? args[0] : null;
                if (ValleyBuddies.Systems.GrownChildren.GrownChildIndependenceService.Instance.TriggerIndependencePromptForQa(childId, out string report))
                    monitor.Log($"[GrownChildren] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_unlock_robin",
            "QA: Approves child independence immediately and invalidates Data/Buildings so Robin's Carpenter Shop offers the Child Cottage + 6 skins right away. Usage: vb_gc_unlock_robin [childNpcId]",
            (_, args) =>
            {
                string? childId = args.Length > 0 ? args[0] : null;
                if (ValleyBuddies.Systems.GrownChildren.GrownChildIndependenceService.Instance.UnlockRobinForQa(childId, out string report))
                    monitor.Log($"[GrownChildren] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_build_cottage",
            "QA: Finds a clear 5x5 patch on Farm, builds & finishes a Child Cottage with skinIndex (0-5), furnishes it, links child, and triggers Thank-You scene. Usage: vb_gc_build_cottage [skinIndex] [childNpcId]",
            (_, args) =>
            {
                int skinIdx = (args.Length > 0 && int.TryParse(args[0], out int parsedSkin)) ? parsedSkin : 0;
                string? childId = args.Length > 1 ? args[1] : null;
                if (ValleyBuddies.Systems.GrownChildren.GrownChildIndependenceService.Instance.BuildAndLinkCottageForQa(skinIdx, childId, out string report))
                    monitor.Log($"[GrownChildren] SUCCESS: {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren] FAILED: {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_minifarm",
            "QA: Tests every independent child mini-farm & farm-help feature instantly. Usage: vb_gc_minifarm <status|zone [clear|x y w h]|shop|plant|water|grow|harvest|letter|help|routine|clear> [childNpcId]",
            (_, args) =>
            {
                if (ValleyBuddies.Systems.GrownChildren.GrownChildMiniFarmService.Instance.RunQaMiniFarmSubcommand(args, out string report))
                    monitor.Log($"[GrownChildren] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_economy",
            "QA: Tests grown child autonomous economy, 6 purchases, Stage 3/4, BigChildCottage upgrade, parent loan, and Child<->Spouse family banter. Usage: vb_gc_economy <status|addgold <amount>|sell|buy|stage3|ask_upgrade|upgrade_now|ask_loan|repay_loan|banter> [childNpcId]",
            (_, args) =>
            {
                if (ValleyBuddies.Systems.GrownChildren.GrownChildEconomyService.Instance.HandleQaCommand(args, out string report))
                    monitor.Log($"[GrownChildren] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_gold",
            "QA Host: Adds or subtracts gold directly from a grown child's SavingsGold, logs [QA] in RecentLedger, evaluates stage progression, and prints ready milestones. Usage: vb_gc_gold <amount> [childNpcId]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.player == null)
                {
                    monitor.Log("[GrownChildren] Host-only command; load a save first.", LogLevel.Warn);
                    return;
                }
                string rawNum = args.Length > 0 ? args[0].Trim().Replace(",", string.Empty).Replace("_", string.Empty) : string.Empty;
                if (string.IsNullOrWhiteSpace(rawNum) || !int.TryParse(rawNum, out int delta) || delta == 0)
                {
                    monitor.Log("[GrownChildren] Usage: vb_gc_gold <amount> [childNpcId]  (e.g. vb_gc_gold 15000 or vb_gc_gold -500)", LogLevel.Warn);
                    return;
                }

                string? childId = args.Length > 1 ? args[1] : null;
                var profile = ValleyBuddies.Systems.GrownChildren.GrownChildIndependenceService.ResolveTargetProfile(childId);
                if (profile == null)
                {
                    monitor.Log("[GrownChildren] No promoted grown child found. Promote one first with vb_gc_promote_test.", LogLevel.Warn);
                    return;
                }

                int before = profile.SavingsGold;
                int after = (int)Math.Clamp((long)before + delta, 0L, int.MaxValue);
                int appliedDelta = after - before;
                profile.SavingsGold = after;
                if (appliedDelta > 0)
                    profile.TotalGoldEarned += appliedDelta;

                ValleyBuddies.Systems.GrownChildren.GrownChildEconomyService.Instance.EvaluateGrowthStageProgression(profile, announce: true);
                if (appliedDelta != 0)
                {
                    ValleyBuddies.Systems.GrownChildren.GrownChildEconomyService.Instance.RecordLedgerTransaction(
                        profile,
                        appliedDelta,
                        "qa_gold",
                        $"[QA] {Utilities.I18n.Get("grown_child.ledger.kind.qa_gold")}",
                        notifyParentIfSale: false);
                }
                else
                {
                    ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }

                var readyList = new List<string>();
                if (ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.IsEligibleForCoopRequest(profile))
                    readyList.Add("Coop");
                if (ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.IsEligibleForBarnRequest(profile))
                    readyList.Add("Barn");
                if (ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.IsEligibleForRanchUpgrade(profile, out string readyUpg))
                    readyList.Add(readyUpg);
                if (ValleyBuddies.Systems.GrownChildren.GrownChildEconomyService.CanOfferBigCottageInHub(profile, Game1.player))
                    readyList.Add("BigCottage");

                string readySummary = readyList.Count > 0 ? string.Join(", ", readyList) : "none";
                monitor.Log($"[GrownChildren][Gold] '{profile.DisplayName}' ({profile.ChildNpcId}): {before:N0}g -> {after:N0}g (delta={(appliedDelta >= 0 ? "+" : "")}{appliedDelta:N0}g) | Stage={profile.GrowthStage}/4 | ReadyMilestones=[{readySummary}].", LogLevel.Info);
            });

    }

    private static void RegisterRanchCommands(IModHelper helper, IMonitor monitor)
    {
        helper.ConsoleCommands.Add("vb_gc_ranch",
            "QA: Tests Rancher vocation, aerial Coop/Barn placement, Big/Deluxe upgrades, Marnie visits, physical animal care, produce sales, and valley villager recognition. Usage: vb_gc_ranch <status|setcareer <farmer|rancher>|marnie|ask_coop|place_coop|build_coop|ask_barn|place_barn|build_barn|upgrade_coop [instant]|upgrade_barn [instant]|tend|collect|villager_banter|villager_praise> [childNpcId]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    monitor.Log("[GrownChildren] Load a save first.", LogLevel.Warn);
                    return;
                }

                string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "status";
                bool instantUpgrade = (sub is "upgrade_coop" or "upgrade_barn")
                    && args.Length > 1
                    && string.Equals(args[1], "instant", StringComparison.OrdinalIgnoreCase);
                string? childId = sub == "setcareer"
                    ? (args.Length > 2 ? args[2] : null)
                    : (instantUpgrade ? (args.Length > 2 ? args[2] : null) : (args.Length > 1 ? args[1] : null));
                var profile = ValleyBuddies.Systems.GrownChildren.GrownChildIndependenceService.ResolveTargetProfile(childId);
                if (profile == null)
                {
                    monitor.Log("[GrownChildren] No promoted grown child found. Promote one first with vb_gc_promote_test.", LogLevel.Warn);
                    return;
                }

                var ranch = ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.Instance;
                var reg = ValleyBuddies.Systems.GrownChildren.GrownChildRegistryService.Instance;

                switch (sub)
                {
                    case "status":
                    {
                        var coop = ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.FindOwnedCoop(profile);
                        var barn = ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.FindOwnedBarn(profile);
                        var animals = ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.GetOwnedAnimals(profile);
                        string coopStr = coop != null
                            ? $"{coop.buildingType.Value} (Lv.{ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.GetBuildingTier(coop, false)}) [{coop.GetIndoorsName()}] @ ({coop.tileX.Value},{coop.tileY.Value}) buildLeft={coop.daysOfConstructionLeft.Value} upgLeft={coop.daysUntilUpgrade.Value} doorOpen={coop.animalDoorOpen.Value}"
                            : "NONE";
                        string barnStr = barn != null
                            ? $"{barn.buildingType.Value} (Lv.{ValleyBuddies.Systems.GrownChildren.GrownChildRanchService.GetBuildingTier(barn, true)}) [{barn.GetIndoorsName()}] @ ({barn.tileX.Value},{barn.tileY.Value}) buildLeft={barn.daysOfConstructionLeft.Value} upgLeft={barn.daysUntilUpgrade.Value} doorOpen={barn.animalDoorOpen.Value}"
                            : "NONE";
                        monitor.Log($"[GrownChildren][Ranch] '{profile.DisplayName}' ({profile.ChildNpcId}) | Career={profile.CareerPath} | Stage={profile.GrowthStage}/4 | Savings={profile.SavingsGold}g | PendingRobin='{profile.PendingRobinErrandKind}' | PendingTile=({profile.PendingRanchTileX},{profile.PendingRanchTileY}) | ProductsSold={profile.TotalAnimalProductsSold}", LogLevel.Info);
                        monitor.Log($"  Coop: {coopStr}", LogLevel.Info);
                        monitor.Log($"  Barn: {barnStr}", LogLevel.Info);
                        monitor.Log($"  Owned Animals ({animals.Count}):", LogLevel.Info);
                        foreach (var (a, aLoc) in animals)
                        {
                            monitor.Log($"    - '{a.displayName ?? a.Name}' ({a.type.Value}) @ {aLoc.NameOrUniqueName}({a.TilePoint.X},{a.TilePoint.Y}) | Happiness={a.happiness.Value} | WasPet={a.wasPet.Value} | Produce='{a.currentProduce.Value ?? ""}'", LogLevel.Info);
                        }
                        break;
                    }

                    case "setcareer":
                    {
                        if (!Context.IsMainPlayer) { monitor.Log("[GrownChildren] Host-only command.", LogLevel.Warn); return; }
                        string rawCareer = args.Length > 1 ? args[1].Trim() : string.Empty;
                        if (!GrownChildCareerRegistry.IsValidCareerId(rawCareer))
                        {
                            string allowed = string.Join("|", GrownChildCareerRegistry.GetRegisteredCareerIds()).ToLowerInvariant();
                            monitor.Log($"[GrownChildren] Usage: vb_gc_ranch setcareer <{allowed}> [childNpcId]", LogLevel.Warn);
                            return;
                        }
                        string normalizedCareer = GrownChildCareerRegistry.NormalizeCareerId(rawCareer);
                        if (profile.IsIndependent
                            && !string.Equals(profile.CareerPath, normalizedCareer, StringComparison.OrdinalIgnoreCase)
                            && !GrownChildCareerRegistry.Resolve(profile).CanSwitchAwayFromCareer(profile))
                        {
                            monitor.Log($"[GrownChildren] Cannot switch '{profile.DisplayName}' away from {profile.CareerPath} while they still own a Coop or Barn.", LogLevel.Warn);
                            return;
                        }
                        profile.CareerPath = normalizedCareer;
                        GrownChildCareerRegistry.Resolve(profile).OnCareerAssigned(profile);
                        GrownChildCareerRegistry.ClearAllActiveWorkForChild(profile.ChildNpcId);
                        reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
                        ValleyBuddies.Systems.GrownChildren.GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                        monitor.Log($"[GrownChildren][Ranch] Updated '{profile.DisplayName}' CareerPath -> {profile.CareerPath}.", LogLevel.Info);
                        break;
                    }

                    case "marnie":
                    {
                        if (!Context.IsMainPlayer) { monitor.Log("[GrownChildren] Host-only command.", LogLevel.Warn); return; }
                        var npc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
                        var marnieLoc = Game1.getLocationFromName("AnimalShop");
                        if (npc == null || marnieLoc == null)
                        {
                            monitor.Log("[GrownChildren][Ranch] Child NPC or AnimalShop not found.", LogLevel.Warn);
                            return;
                        }
                        npc.controller = null;
                        npc.temporaryController = null;
                        npc.Halt();
                        Game1.warpCharacter(npc, "AnimalShop", new Vector2(12, 16));
                        npc.faceDirection(0);
                        ranch.TickMarnieShopBubble(npc, profile, ModEntry.CurrentTick, forceBubble: true);
                        monitor.Log($"[GrownChildren][Ranch] Sent '{profile.DisplayName}' to Marnie's Ranch (AnimalShop @ 12,16) and triggered shopping bubble. Savings={profile.SavingsGold}g.", LogLevel.Info);
                        break;
                    }

                    case "ask_coop":
                    {
                        if (!Context.IsMainPlayer && profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                        {
                            monitor.Log("[GrownChildren] Only the Host or the child's owner can run this command.", LogLevel.Warn);
                            return;
                        }
                        if (Context.IsMainPlayer)
                        {
                            profile.CareerPath = "Rancher";
                            profile.RanchDeferredUntilTotalDay = 0;
                            profile.CoopRequested = false;
                            reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                        }
                        ranch.ShowRanchBuildRequestDialogue(profile, Game1.player, "Coop");
                        monitor.Log($"[GrownChildren][Ranch] Triggered Coop permission dialogue for '{profile.DisplayName}'.", LogLevel.Info);
                        break;
                    }

                    case "build_coop":
                    {
                        if (!Context.IsMainPlayer) { monitor.Log("[GrownChildren] Host-only command.", LogLevel.Warn); return; }
                        profile.CareerPath = "Rancher";
                        if (ranch.TryBuildRanchBuilding(profile, "Coop", instantComplete: true, out string rep))
                            monitor.Log($"[GrownChildren][Ranch] SUCCESS: {rep}", LogLevel.Info);
                        else
                            monitor.Log($"[GrownChildren][Ranch] FAILED: {rep}", LogLevel.Warn);
                        break;
                    }

                    case "ask_barn":
                    {
                        if (!Context.IsMainPlayer && profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                        {
                            monitor.Log("[GrownChildren] Only the Host or the child's owner can run this command.", LogLevel.Warn);
                            return;
                        }
                        if (Context.IsMainPlayer)
                        {
                            profile.CareerPath = "Rancher";
                            profile.RanchDeferredUntilTotalDay = 0;
                            profile.BarnRequested = false;
                            reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                        }
                        ranch.ShowRanchBuildRequestDialogue(profile, Game1.player, "Barn");
                        monitor.Log($"[GrownChildren][Ranch] Triggered Barn permission dialogue for '{profile.DisplayName}'.", LogLevel.Info);
                        break;
                    }

                    case "place_coop":
                    {
                        if (!Context.IsMainPlayer && profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                        {
                            monitor.Log("[GrownChildren] Only the Host or the child's owner can run this command.", LogLevel.Warn);
                            return;
                        }
                        if (Context.IsMainPlayer)
                        {
                            profile.CareerPath = "Rancher";
                            profile.RanchDeferredUntilTotalDay = 0;
                            profile.CoopRequested = false;
                            reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                        }
                        Game1.activeClickableMenu = new ValleyBuddies.Systems.GrownChildren.GrownChildRanchPlacementMenu(Game1.player, profile, "Coop");
                        monitor.Log($"[GrownChildren][Ranch] Opened aerial Coop Placement Menu for '{profile.DisplayName}'.", LogLevel.Info);
                        break;
                    }

                    case "place_barn":
                    {
                        if (!Context.IsMainPlayer && profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                        {
                            monitor.Log("[GrownChildren] Only the Host or the child's owner can run this command.", LogLevel.Warn);
                            return;
                        }
                        if (Context.IsMainPlayer)
                        {
                            profile.CareerPath = "Rancher";
                            profile.RanchDeferredUntilTotalDay = 0;
                            profile.BarnRequested = false;
                            reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                        }
                        Game1.activeClickableMenu = new ValleyBuddies.Systems.GrownChildren.GrownChildRanchPlacementMenu(Game1.player, profile, "Barn");
                        monitor.Log($"[GrownChildren][Ranch] Opened aerial Barn Placement Menu for '{profile.DisplayName}'.", LogLevel.Info);
                        break;
                    }

                    case "upgrade_coop":
                    {
                        if (!Context.IsMainPlayer) { monitor.Log("[GrownChildren] Host-only command.", LogLevel.Warn); return; }
                        if (ranch.TryStartRanchUpgradeForQa(profile, isBarn: false, instantComplete: instantUpgrade, out string rep))
                            monitor.Log($"[GrownChildren][Ranch] SUCCESS: {rep}", LogLevel.Info);
                        else
                            monitor.Log($"[GrownChildren][Ranch] FAILED: {rep}", LogLevel.Warn);
                        break;
                    }

                    case "upgrade_barn":
                    {
                        if (!Context.IsMainPlayer) { monitor.Log("[GrownChildren] Host-only command.", LogLevel.Warn); return; }
                        if (ranch.TryStartRanchUpgradeForQa(profile, isBarn: true, instantComplete: instantUpgrade, out string rep))
                            monitor.Log($"[GrownChildren][Ranch] SUCCESS: {rep}", LogLevel.Info);
                        else
                            monitor.Log($"[GrownChildren][Ranch] FAILED: {rep}", LogLevel.Warn);
                        break;
                    }

                    case "build_barn":
                    {
                        if (!Context.IsMainPlayer) { monitor.Log("[GrownChildren] Host-only command.", LogLevel.Warn); return; }
                        profile.CareerPath = "Rancher";
                        if (ranch.TryBuildRanchBuilding(profile, "Barn", instantComplete: true, out string rep))
                            monitor.Log($"[GrownChildren][Ranch] SUCCESS: {rep}", LogLevel.Info);
                        else
                            monitor.Log($"[GrownChildren][Ranch] FAILED: {rep}", LogLevel.Warn);
                        break;
                    }

                    case "tend":
                    {
                        if (ranch.StartPhysicalRanchRoutineForQa(profile, includeCollect: false, out string rep))
                            monitor.Log($"[GrownChildren][Ranch] {rep}", LogLevel.Info);
                        else
                            monitor.Log($"[GrownChildren][Ranch] {rep}", LogLevel.Warn);
                        break;
                    }

                    case "collect":
                    {
                        ranch.CollectAndSellNowForQa(profile, out string rep);
                        monitor.Log($"[GrownChildren][Ranch] {rep}", LogLevel.Info);
                        break;
                    }

                    case "villager_banter":
                    {
                        if (ValleyBuddies.Systems.AmbientTownBanterService.Instance.TryTriggerVillagerChildBanterForQa(profile, out string rep))
                            monitor.Log($"[GrownChildren][TownRecognition] {rep}", LogLevel.Info);
                        else
                            monitor.Log($"[GrownChildren][TownRecognition] {rep}", LogLevel.Warn);
                        break;
                    }

                    case "villager_praise":
                    {
                        if (ValleyBuddies.Systems.PassByGreetingService.Instance.TryTriggerVillagerChildPraiseForQa(profile, out string rep))
                            monitor.Log($"[GrownChildren][TownRecognition] {rep}", LogLevel.Info);
                        else
                            monitor.Log($"[GrownChildren][TownRecognition] {rep}", LogLevel.Warn);
                        break;
                    }

                    default:
                        monitor.Log("[GrownChildren] Usage: vb_gc_ranch <status|setcareer <farmer|rancher>|marnie|ask_coop|place_coop|build_coop|ask_barn|place_barn|build_barn|upgrade_coop [instant]|upgrade_barn [instant]|tend|collect|villager_banter|villager_praise> [childNpcId]", LogLevel.Warn);
                        break;
                }
            });

    }

    private static void RegisterFamilyCommands(IModHelper helper, IMonitor monitor)
    {
        helper.ConsoleCommands.Add("vb_gc_marriage",
            "QA: Tests grown child surprise courtship, weekly visits, blessing prompt, live Pelican Town Square wedding ceremony, and married life. Usage: vb_gc_marriage <status|setpartner [npcName]|visit|propose|marry_now|wedding_event|help_now|banter|reset> [childNpcId]",
            (_, args) =>
            {
                if (ValleyBuddies.Systems.GrownChildren.GrownChildMarriageService.Instance.HandleQaCommand(args, out string report))
                    monitor.Log($"[GrownChildren][Marriage] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren][Marriage] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_live",
            "QA: Runs the end-to-end 12-step manual Grown Children Live Campaign (Farmer/Rancher/Fisher + Act 3 Empire). Sleep preserves real days & Robin's 2-day builds. Usage: vb_gc_live <start <Name> <male|female> <farmer|rancher|fisher> | next | finish_build | sibling [Name2] | status | off | revert [all]>",
            (_, args) =>
            {
                if (ValleyBuddies.Systems.GrownChildren.GrownChildLiveQaService.Instance.HandleCommand(args, out string report))
                    monitor.Log($"[GrownChildren][LiveQA] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren][LiveQA] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_reset_all",
            "QA Host: Cleanly reverts all Grown Children QA profiles, temporary buildings, crops, animals, partners, and temporary toddlers. Usage: vb_gc_reset_all",
            (_, _) =>
            {
                if (ValleyBuddies.Systems.GrownChildren.GrownChildLiveQaService.Instance.HandleCommand(new[] { "revert", "all" }, out string report))
                    monitor.Log($"[GrownChildren][LiveQA] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren][LiveQA] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_family",
            "QA: Opens the interactive Family & Children Hub (babies/toddlers growth countdown, live radar, savings, and schedule). Usage: vb_gc_family [childKey]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    monitor.Log("[GrownChildren] Load a save first.", LogLevel.Warn);
                    return;
                }
                string? focusKey = args.Length > 0 ? args[0] : null;
                Game1.activeClickableMenu = new ValleyBuddies.Systems.GrownChildren.GrownChildFamilyHubMenu(Game1.player, focusKey, ValleyBuddies.Systems.GrownChildren.FamilyHubTab.Overview);
                var snaps = ValleyBuddies.Systems.GrownChildren.GrownChildFamilyStatusService.Instance.GetFamilySnapshots(Game1.player);
                monitor.Log($"[GrownChildren][FamilyHub] Opened Family Hub ({snaps.Count} child/children tracked).", LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_gc_ledger",
            "QA: Opens the Savings & Ledger tab in the Family Hub for a grown child. Usage: vb_gc_ledger [childNpcId]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    monitor.Log("[GrownChildren] Load a save first.", LogLevel.Warn);
                    return;
                }
                string? childId = args.Length > 0 ? args[0] : null;
                var profile = ValleyBuddies.Systems.GrownChildren.GrownChildIndependenceService.ResolveTargetProfile(childId);
                if (profile == null)
                {
                    monitor.Log("[GrownChildren] No promoted grown child found. Promote one first.", LogLevel.Warn);
                    return;
                }
                Game1.activeClickableMenu = new ValleyBuddies.Systems.GrownChildren.GrownChildFamilyHubMenu(Game1.player, profile.ChildNpcId, ValleyBuddies.Systems.GrownChildren.FamilyHubTab.Savings);
                monitor.Log($"[GrownChildren][Ledger] Opened Savings & Ledger tab for '{profile.DisplayName}' (Savings={profile.SavingsGold}g, Entries={profile.RecentLedger?.Count ?? 0}).", LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_gc_decor",
            "QA: Inspects or runs autonomous 10-theme cottage decoration (wallpaper, floor & 14 ordered steps for Shed / FarmHouse1). Usage: vb_gc_decor <status|list|preview <1..10|themeId> [childNpcId] [--force-walls]|refresh [childNpcId]|theme <1..10|themeId>|step|all|clear_auto> [childNpcId]",
            (_, args) =>
            {
                if (ValleyBuddies.Systems.GrownChildren.GrownChildHomeDecorService.Instance.HandleQaCommand(args, out string report))
                    monitor.Log($"[GrownChildren][Decor] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren][Decor] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_siblings",
            "QA: Inspects multi-child life, spawns up to 3 QA siblings (Farmer/Rancher/Fisher via spawn_second, spawn_extra, or spawn_trio), and tests sibling banter, snowball fights, and games. Usage: vb_gc_siblings <status|spawn_second|spawn_extra [Name] [male|female] [farmer|rancher|fisher]|spawn_trio|banter|snowball|play>",
            (_, args) =>
            {
                if (ValleyBuddies.Systems.GrownChildren.GrownChildSiblingService.Instance.HandleQaCommand(args, out string report))
                    monitor.Log($"[GrownChildren][Siblings] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren][Siblings] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_portrait",
            "Season's End Family Portrait: your grown children (and their partners) walk over, line up beside you and pose for a family photo. Usage: vb_gc_portrait [now|album|show|cancel] (now = take one right here, on the map where your child is)",
            (_, args) =>
            {
                if (ValleyBuddies.Systems.GrownChildren.GrownChildFamilyPortraitService.Instance.HandleQaCommand(args, out string report))
                    monitor.Log($"[GrownChildren][Portrait] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren][Portrait] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_debug_hud",
            "QA: Prints 3-line diagnostics for the Family button in the GameMenu inventory tab (Eligible/Reason, Rect, Compact, Layout slot, Blockers, GameMenu bounds, tab, MouseUI, uiViewport, uiScale, zoomLevel, held item). Open the inventory first.",
            (_, _) =>
            {
                string diag = ValleyBuddies.Systems.GrownChildren.GrownChildFamilyStatusService.Instance.GetFamilyHudDebugReport();
                monitor.Log(Environment.NewLine + diag, LogLevel.Info);
            });

        helper.ConsoleCommands.Add("vb_gc_letter",
            "QA: Lists or immediately delivers any grown-child progress or parent-help mailbox letter. Usage: vb_gc_letter <list|send <id>> [childNpcId]",
            (_, args) =>
            {
                if (ValleyBuddies.Systems.GrownChildren.GrownChildLettersService.Instance.HandleQaCommand(args, out string report))
                    monitor.Log($"[GrownChildren][Letters] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren][Letters] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_travel",
            "QA: Travelling children. Usage: vb_gc_travel <status|menu [child]|guest|sync>",
            (_, args) => monitor.Log($"[GrownChildren][Travel] {GrownChildTravelService.Instance.RunQaCommand(args)}", LogLevel.Info));

        helper.ConsoleCommands.Add("vb_gc_celebrate",
            "QA: Inspects or triggers grown-child birthdays, Big Cottage (FarmHouse1) dinner invitations/scenes, and annual wedding anniversary letters. Usage: vb_gc_celebrate <status|birthday|dinner|dinner_now|anniversary> [childNpcId]",
            (_, args) =>
            {
                if (ValleyBuddies.Systems.GrownChildren.GrownChildCelebrationsService.Instance.HandleQaCommand(args, out string report))
                    monitor.Log($"[GrownChildren][Celebrations] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren][Celebrations] {report}", LogLevel.Warn);
            });

        helper.ConsoleCommands.Add("vb_gc_fisher",
            "QA: Inspects or tests the Fisher vocation (status, setcareer, live fish catch, Willy's shop visit, basket bin sale, rod upgrade). Usage: vb_gc_fisher <status|setcareer|fish_now|willy|sell|upgrade_rod> [childNpcId]",
            (_, args) =>
            {
                if (ValleyBuddies.Systems.GrownChildren.GrownChildFisherService.Instance.HandleQaCommand(args, out string report))
                    monitor.Log($"[GrownChildren][Fisher] {report}", LogLevel.Info);
                else
                    monitor.Log($"[GrownChildren][Fisher] {report}", LogLevel.Warn);
            });

    }

    private static void RegisterTerritoryCommands(IModHelper helper, IMonitor monitor)
    {
        helper.ConsoleCommands.Add("vb_gc_territory",
            "QA: Lists available multi-farm territories (list all = modpack map diagnostics), assigns a child's territory location, opens/clears TerritoryBounds picker, or prints DynamicWarpGraph BFS route. Usage: vb_gc_territory <list [all]|setloc <locationName>|bounds|clearbounds|route <fromMap> <toMap>> [childNpcId]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    monitor.Log("[GrownChildren][Territory] Load a save first.", LogLevel.Warn);
                    return;
                }

                string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "list";
                switch (sub)
                {
                    case "list":
                    {
                        if (args.Length > 1 && string.Equals(args[1].Trim(), "all", StringComparison.OrdinalIgnoreCase))
                        {
                            // v8.4.0 modpack diagnostics: every buildable / IsFarm / farm-like outdoor map and why it is (not) an expansion map
                            var diag = GrownChildTerritoryHelper.BuildExpansionMapDiagnostics();
                            monitor.Log($"[GrownChildren][Territory] Outdoor buildable / farm-type maps ({diag.Count}):", LogLevel.Info);
                            foreach (var line in diag)
                                monitor.Log($"  - {line}", LogLevel.Info);
                            break;
                        }

                        var candidates = GrownChildTerritoryHelper.GetUnlockedExpansionLocations(Game1.player);
                        monitor.Log($"[GrownChildren][Territory] Unlocked territory locations ({candidates.Count}):", LogLevel.Info);
                        foreach (var c in candidates)
                        {
                            var liveLoc = Game1.getLocationFromName(c.LocationName);
                            bool isFarm = liveLoc != null && (liveLoc is Farm || liveLoc.IsFarm);
                            monitor.Log($"  - {c.LocationName} ('{c.DisplayLabel}') | Buildable={c.IsBuildable} | IsFarm={isFarm} | UsesExistingHouse={c.UsesExistingHouse} | Island={c.IsGingerIsland} | MainFarm={c.IsMainFarm}", LogLevel.Info);
                        }
                        break;
                    }

                    case "setloc":
                    {
                        if (!Context.IsMainPlayer)
                        {
                            monitor.Log("[GrownChildren][Territory] Host-only command.", LogLevel.Warn);
                            return;
                        }
                        if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
                        {
                            monitor.Log("[GrownChildren][Territory] Usage: vb_gc_territory setloc <locationName> [childNpcId]", LogLevel.Warn);
                            return;
                        }
                        string reqLoc = args[1].Trim();
                        string? childId = args.Length >= 3 ? args[2] : null;
                        var profile = GrownChildIndependenceService.ResolveTargetProfile(childId);
                        if (profile == null)
                        {
                            monitor.Log("[GrownChildren][Territory] No promoted grown child found.", LogLevel.Warn);
                            return;
                        }
                        var candidates = GrownChildTerritoryHelper.GetUnlockedExpansionLocations(Game1.player);
                        var match = candidates.FirstOrDefault(c => string.Equals(c.LocationName, reqLoc, StringComparison.OrdinalIgnoreCase));
                        var liveLoc = Game1.getLocationFromName(match?.LocationName ?? reqLoc);
                        if (liveLoc == null || !liveLoc.IsOutdoors)
                        {
                            monitor.Log($"[GrownChildren][Territory] Outdoor location '{reqLoc}' not found or not available. Run 'vb_gc_territory list'.", LogLevel.Warn);
                            return;
                        }

                        bool isIslandExisting = match != null && match.UsesExistingHouse
                            && string.Equals(match.LocationName, "IslandWest", StringComparison.OrdinalIgnoreCase);
                        profile.Territory ??= new ChildTerritoryData();
                        if (profile.Territory.UsesExistingHouse && !isIslandExisting
                            && !string.IsNullOrWhiteSpace(profile.Territory.ParkedCottageIndoorsName))
                        {
                            // Leaving an existing house: move back into the parked cottage (furniture preserved)
                            profile.AssignedCottageIndoorsName = profile.Territory.ParkedCottageIndoorsName;
                            profile.HomeLocationName = profile.Territory.ParkedCottageIndoorsName;
                            profile.Territory.ParkedCottageIndoorsName = string.Empty;
                        }
                        else if (isIslandExisting && !profile.Territory.UsesExistingHouse
                            && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
                            && !string.Equals(profile.AssignedCottageIndoorsName, "IslandFarmHouse", StringComparison.OrdinalIgnoreCase))
                        {
                            profile.Territory.ParkedCottageIndoorsName = profile.AssignedCottageIndoorsName;
                        }
                        profile.Territory.HomeExteriorLocationName = isIslandExisting ? "IslandWest" : string.Empty;
                        profile.Territory.HomeDoorX = -1;
                        profile.Territory.HomeDoorY = -1;
                        profile.Territory.LocationName = liveLoc.NameOrUniqueName;
                        profile.Territory.UsesExistingHouse = isIslandExisting;
                        profile.Territory.SetBoundsRect(Rectangle.Empty);
                        profile.Territory.ColoredZones?.Clear();
                        profile.HasCustomMiniFarmZone = false;
                        profile.Territory.NormalizeAndSanitize();
                        if (isIslandExisting)
                        {
                            profile.IsIndependent = true;
                            profile.IndependenceApproved = true;
                            profile.IndependenceRequested = true;
                            if (profile.IndependentOnTotalDay <= 0) profile.IndependentOnTotalDay = Game1.Date.TotalDays;
                            if (profile.GrowthStage < 2) profile.GrowthStage = 2;
                            profile.AssignedCottageIndoorsName = "IslandFarmHouse";
                            profile.HomeLocationName = "IslandFarmHouse";
                            profile.ThankYouScenePlayed = true;
                        }

                        GrownChildCareerRegistry.ClearAllActiveWorkForChild(profile.ChildNpcId);
                        GrownChildHouseholdRoutineService.Instance.ClearScheduleBlockForChild(profile.ChildNpcId);
                        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
                        monitor.Log($"[GrownChildren][Territory] Set '{profile.DisplayName}' territory -> {profile.EffectiveTerritoryLocationName} (UsesExistingHouse={profile.Territory.UsesExistingHouse}, Home='{profile.HomeLocationName}').", LogLevel.Info);
                        break;
                    }

                    case "bounds":
                    {
                        string? childId = args.Length >= 2 ? args[1] : null;
                        var profile = GrownChildIndependenceService.ResolveTargetProfile(childId);
                        if (profile == null)
                        {
                            monitor.Log("[GrownChildren][Territory] No promoted grown child found.", LogLevel.Warn);
                            return;
                        }
                        if (!Context.IsMainPlayer && profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                        {
                            monitor.Log("[GrownChildren][Territory] Only the child's parent or Host can edit territory bounds.", LogLevel.Warn);
                            return;
                        }
                        Game1.activeClickableMenu = new GrownChildFarmZoneMenu(Game1.player, profile, isTerritoryBoundsMode: true);
                        monitor.Log($"[GrownChildren][Territory] Opened aerial TerritoryBounds picker for '{profile.DisplayName}' on '{profile.EffectiveTerritoryLocationName}'.", LogLevel.Info);
                        break;
                    }

                    case "clearbounds":
                    {
                        string? childId = args.Length >= 2 ? args[1] : null;
                        var profile = GrownChildIndependenceService.ResolveTargetProfile(childId);
                        if (profile == null)
                        {
                            monitor.Log("[GrownChildren][Territory] No promoted grown child found.", LogLevel.Warn);
                            return;
                        }
                        if (GrownChildIndependenceService.Instance.ApplyTerritoryBoundsAssignment(profile, Rectangle.Empty, clear: true, actingFarmer: Game1.player, showLocalFeedback: true))
                            monitor.Log($"[GrownChildren][Territory] Cleared TerritoryBounds for '{profile.DisplayName}' on '{profile.EffectiveTerritoryLocationName}'.", LogLevel.Info);
                        break;
                    }

                    case "route":
                    {
                        if (args.Length < 3 || string.IsNullOrWhiteSpace(args[1]) || string.IsNullOrWhiteSpace(args[2]))
                        {
                            monitor.Log("[GrownChildren][Territory] Usage: vb_gc_territory route <fromMap> <toMap> [childNpcId]", LogLevel.Warn);
                            return;
                        }
                        string fromMap = args[1].Trim();
                        string toMap = args[2].Trim();
                        GrownChildProfile? prof = args.Length >= 4
                            ? GrownChildIndependenceService.ResolveTargetProfile(args[3])
                            : GrownChildIndependenceService.ResolveTargetProfile(null);
                        var route = GrownChildHouseholdRoutineService.ComputeDynamicMapRouteForQa(fromMap, toMap, prof);
                        bool boatUnlocked = GrownChildHouseholdRoutineService.IsGingerIslandBoatUnlocked();
                        if (route == null)
                        {
                            monitor.Log(
                                $"[GrownChildren][Territory] No DynamicWarpGraph route found: '{fromMap}' -> '{toMap}' (BoatUnlocked={boatUnlocked}).",
                                LogLevel.Warn);
                        }
                        else if (route.Count == 0)
                        {
                            monitor.Log($"[GrownChildren][Territory] Route: '{fromMap}' (same map).", LogLevel.Info);
                        }
                        else
                        {
                            string pathStr = $"{fromMap} -> {string.Join(" -> ", route)}";
                            monitor.Log(
                                $"[GrownChildren][Territory] Route ({route.Count} hop(s), BoatUnlocked={boatUnlocked}): {pathStr}",
                                LogLevel.Info);
                        }
                        break;
                    }

                    default:
                        monitor.Log("[GrownChildren][Territory] Usage: vb_gc_territory <list|setloc <locationName>|bounds|clearbounds|route <fromMap> <toMap>> [childNpcId]", LogLevel.Warn);
                        break;
                }
            });

    }

    private static void RegisterEstateCommands(IModHelper helper, IMonitor monitor)
    {
        helper.ConsoleCommands.Add("vb_gc_estate",
            "QA: Inspects/triggers Act 3 Expansion, autonomous building construction, aerial relocation, Fish Pond collection, or 60 FPS offscreen sim. Usage: vb_gc_estate <status|prompt_expansion|unlock_expansion|add_materials <wood> <stone> [fiber]|sim_tick|build_next [instant]|move_building|pond_collect> [childNpcId]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || Game1.player == null)
                {
                    monitor.Log("[GrownChildren][Estate] Load a save first.", LogLevel.Warn);
                    return;
                }

                string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "status";
                switch (sub)
                {
                    case "status":
                    {
                        string? targetId = args.Length >= 2 ? args[1] : null;
                        var profiles = new List<GrownChildProfile>();
                        if (!string.IsNullOrWhiteSpace(targetId))
                        {
                            var single = GrownChildIndependenceService.ResolveTargetProfile(targetId);
                            if (single != null)
                                profiles.Add(single);
                        }
                        else
                        {
                            profiles.AddRange(GrownChildRegistryService.Instance.GetAllProfiles());
                        }
                        if (profiles.Count == 0)
                        {
                            monitor.Log("[GrownChildren][Estate] No promoted grown children found.", LogLevel.Info);
                            return;
                        }
                        foreach (var p in profiles)
                        {
                            if (p == null) continue;
                            var terr = p.Territory ?? new ChildTerritoryData();
                            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(p);
                            int daysInd = p.IsIndependent && p.IndependentOnTotalDay > 0
                                ? Math.Max(0, Game1.Date.TotalDays - p.IndependentOnTotalDay)
                                : 0;
                            string tasks = terr.UnlockedTasks != null && terr.UnlockedTasks.Count > 0
                                ? string.Join(",", terr.UnlockedTasks)
                                : "none";
                            bool physicalMode = GrownChildTerritoryHelper.HasAnyOnlineFarmerInTerritoryOrHome(p, terrLoc);
                            int forestryToday = GrownChildTerritoryWorkDirector.Instance.GetDailyForestryCount(p.ChildNpcId);
                            var ownedBldgs = GrownChildEstateBuilderService.GetAllOwnedBuildingsForChild(p, out GameLocation? _);
                            int pondCount = ownedBldgs.OfType<StardewValley.Buildings.FishPond>().Count();
                            int shedCount = ownedBldgs.Count(b =>
                                string.Equals(b.buildingType.Value, "Shed", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(b.buildingType.Value, "Big Shed", StringComparison.OrdinalIgnoreCase));
                            monitor.Log(
                                $"[GrownChildren][Estate] {p.DisplayName} ({p.ChildNpcId}) | Loc={p.EffectiveTerritoryLocationName} | " +
                                $"Exp=Lv{terr.ExpansionLevel} (Unlocked={terr.ExpansionUnlocked}, Prompted={terr.ExpansionPrompted}) | " +
                                $"DaysInd={daysInd}/{GrownChildExpansionService.RequiredDaysIndependentForExpansion} | " +
                                $"Tasks=[{tasks}] | Mat=W{terr.WoodCount}/S{terr.StoneCount}/F{terr.FiberCount} | " +
                                $"Buildings={ownedBldgs.Count} (FishPond={pondCount}, Shed={shedCount}) | " +
                                $"ForestryToday={forestryToday}/{GrownChildTerritoryWorkDirector.MaxDailyForestryGathers} | " +
                                $"Engine={(physicalMode ? "Physical-Realtime" : "Offscreen-Batch-60FPS")}",
                                LogLevel.Info);
                        }
                        break;
                    }

                    case "prompt_expansion":
                    {
                        string? childId = args.Length >= 2 ? args[1] : null;
                        var profile = GrownChildIndependenceService.ResolveTargetProfile(childId);
                        if (profile == null)
                        {
                            monitor.Log("[GrownChildren][Estate] No promoted grown child found.", LogLevel.Warn);
                            return;
                        }
                        GrownChildExpansionService.Instance.ShowExpansionProposalDialogue(profile, Game1.player);
                        monitor.Log($"[GrownChildren][Estate] Opened Grand Expansion proposal dialogue for '{profile.DisplayName}'.", LogLevel.Info);
                        break;
                    }

                    case "unlock_expansion":
                    {
                        if (!Context.IsMainPlayer)
                        {
                            monitor.Log("[GrownChildren][Estate] Host only.", LogLevel.Warn);
                            return;
                        }
                        string? childId = args.Length >= 2 ? args[1] : null;
                        var profile = GrownChildIndependenceService.ResolveTargetProfile(childId);
                        if (profile == null)
                        {
                            monitor.Log("[GrownChildren][Estate] No promoted grown child found.", LogLevel.Warn);
                            return;
                        }
                        if (GrownChildExpansionService.Instance.UnlockExpansionForQa(profile))
                        {
                            string tasks = profile.Territory?.UnlockedTasks != null
                                ? string.Join(",", profile.Territory.UnlockedTasks)
                                : "none";
                            monitor.Log(
                                $"[GrownChildren][Estate] Unlocked Act 3 Grand Expansion (Lv{profile.Territory?.ExpansionLevel ?? 2}) for '{profile.DisplayName}' on '{profile.EffectiveTerritoryLocationName}'. Tasks=[{tasks}].",
                                LogLevel.Info);
                        }
                        break;
                    }

                    case "add_materials":
                    {
                        if (!Context.IsMainPlayer)
                        {
                            monitor.Log("[GrownChildren][Estate] Host only.", LogLevel.Warn);
                            return;
                        }
                        if (args.Length < 3 || !int.TryParse(args[1], out int addWood) || !int.TryParse(args[2], out int addStone))
                        {
                            monitor.Log("[GrownChildren][Estate] Usage: vb_gc_estate add_materials <wood> <stone> [fiber] [childNpcId]", LogLevel.Warn);
                            return;
                        }
                        int addFiber = 0;
                        string? childId = null;
                        if (args.Length >= 4)
                        {
                            if (int.TryParse(args[3], out int parsedFiber))
                            {
                                addFiber = parsedFiber;
                                if (args.Length >= 5)
                                    childId = args[4];
                            }
                            else
                            {
                                childId = args[3];
                            }
                        }

                        var profile = GrownChildIndependenceService.ResolveTargetProfile(childId);
                        if (profile == null)
                        {
                            monitor.Log("[GrownChildren][Estate] No promoted grown child found.", LogLevel.Warn);
                            return;
                        }
                        profile.Territory ??= new ChildTerritoryData();
                        profile.Territory.WoodCount = Math.Max(0, profile.Territory.WoodCount + addWood);
                        profile.Territory.StoneCount = Math.Max(0, profile.Territory.StoneCount + addStone);
                        profile.Territory.FiberCount = Math.Max(0, profile.Territory.FiberCount + addFiber);
                        profile.Territory.NormalizeAndSanitize();
                        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                        monitor.Log(
                            $"[GrownChildren][Estate] Updated materials for '{profile.DisplayName}': W={profile.Territory.WoodCount}, S={profile.Territory.StoneCount}, F={profile.Territory.FiberCount}.",
                            LogLevel.Info);
                        break;
                    }

                    case "sim_tick":
                    {
                        if (!Context.IsMainPlayer)
                        {
                            monitor.Log("[GrownChildren][Estate] Host only.", LogLevel.Warn);
                            return;
                        }
                        string? childId = args.Length >= 2 ? args[1] : null;
                        var profile = GrownChildIndependenceService.ResolveTargetProfile(childId);
                        if (profile == null || !profile.IsIndependent)
                        {
                            monitor.Log("[GrownChildren][Estate] No independent grown child found.", LogLevel.Warn);
                            return;
                        }
                        var res = GrownChildOffscreenSimService.Instance.RunImmediateSimTickForQa(profile);
                        monitor.Log(
                            $"[GrownChildren][Estate] Offscreen sim_tick for '{profile.DisplayName}' ({profile.EffectiveTerritoryLocationName}): " +
                            $"Crops(Watered={res.CropsWatered}, Harvested={res.CropsHarvested}, Planted={res.CropsPlanted}), " +
                            $"Fish={res.FishCaught}, Forestry={res.ForestryGathered} (+W{res.WoodAdded}/+S{res.StoneAdded}/+F{res.FiberAdded}), " +
                            $"Artisan(Harvested={res.ArtisanHarvested}, Reloaded={res.ArtisanReloaded}), FishPonds={res.FishPondsHarvested}, GoldEarned={res.GoldEarned:N0}g.",
                            LogLevel.Info);
                        break;
                    }

                    case "build_next":
                    {
                        if (!Context.IsMainPlayer)
                        {
                            monitor.Log("[GrownChildren][Estate] Host only.", LogLevel.Warn);
                            return;
                        }
                        bool instant = false;
                        string? childId = null;
                        if (args.Length >= 2)
                        {
                            if (string.Equals(args[1], "instant", StringComparison.OrdinalIgnoreCase))
                            {
                                instant = true;
                                if (args.Length >= 3)
                                    childId = args[2];
                            }
                            else
                            {
                                childId = args[1];
                            }
                        }
                        var profile = GrownChildIndependenceService.ResolveTargetProfile(childId);
                        if (profile == null)
                        {
                            monitor.Log("[GrownChildren][Estate] No promoted grown child found.", LogLevel.Warn);
                            return;
                        }
                        bool ok = GrownChildEstateBuilderService.Instance.TryBuildNextStepForChild(
                            profile, bypassCooldown: true, instantComplete: instant, out string buildReport);
                        monitor.Log($"[GrownChildren][Estate] build_next -> {(ok ? "OK" : "SKIP")}: {buildReport}", ok ? LogLevel.Info : LogLevel.Warn);
                        break;
                    }

                    case "move_building":
                    {
                        string? childId = args.Length >= 2 ? args[1] : null;
                        var profile = GrownChildIndependenceService.ResolveTargetProfile(childId);
                        if (profile == null)
                        {
                            monitor.Log("[GrownChildren][Estate] No promoted grown child found.", LogLevel.Warn);
                            return;
                        }
                        if (GrownChildEstateBuilderService.Instance.OpenMoveBuildingPicker(profile, Game1.player))
                            monitor.Log($"[GrownChildren][Estate] Opened building relocation picker for '{profile.DisplayName}'.", LogLevel.Info);
                        else
                            monitor.Log($"[GrownChildren][Estate] '{profile.DisplayName}' has no movable buildings on a buildable map.", LogLevel.Warn);
                        break;
                    }

                    case "pond_collect":
                    {
                        if (!Context.IsMainPlayer)
                        {
                            monitor.Log("[GrownChildren][Estate] Host only.", LogLevel.Warn);
                            return;
                        }
                        string? childId = args.Length >= 2 ? args[1] : null;
                        var profile = GrownChildIndependenceService.ResolveTargetProfile(childId);
                        if (profile == null)
                        {
                            monitor.Log("[GrownChildren][Estate] No promoted grown child found.", LogLevel.Warn);
                            return;
                        }
                        bool ok = GrownChildEstateBuilderService.Instance.CollectOrGeneratePondOutputForQa(profile, out string pondReport);
                        monitor.Log($"[GrownChildren][Estate] pond_collect -> {(ok ? "OK" : "FAIL")}: {pondReport}", ok ? LogLevel.Info : LogLevel.Warn);
                        break;
                    }

                    default:
                        monitor.Log("[GrownChildren][Estate] Usage: vb_gc_estate <status|prompt_expansion|unlock_expansion|add_materials <wood> <stone> [fiber]|sim_tick|build_next [instant]|move_building|pond_collect> [childNpcId]", LogLevel.Warn);
                        break;
                }
            });

        helper.ConsoleCommands.Add(
            "vb_gc_clear_debug",
            "Prints live clearing diagnostic info for a grown child (positions, arbiter, 8 nearest obstacles + ACCEPTED/REJECTED reason, wavefront BFS pick). Usage: vb_gc_clear_debug [childNameOrId]",
            (_, args) =>
            {
                if (!Context.IsWorldReady)
                {
                    monitor.Log("[GrownChildren][ClearDebug] Load a save first.", LogLevel.Warn);
                    return;
                }
                string? query = args.Length >= 1 ? string.Join(" ", args).Trim() : null;
                GrownChildProfile? profile = null;
                if (!string.IsNullOrWhiteSpace(query))
                {
                    var all = GrownChildRegistryService.Instance.GetAllProfiles();
                    for (int i = 0; i < all.Count; i++)
                    {
                        var p = all[i];
                        if (p == null) continue;
                        if (string.Equals(p.DisplayName, query, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(p.ChildNpcId, query, StringComparison.OrdinalIgnoreCase))
                        {
                            profile = p;
                            break;
                        }
                    }
                }
                profile ??= GrownChildIndependenceService.ResolveTargetProfile(query);
                if (profile == null)
                {
                    monitor.Log($"[GrownChildren][ClearDebug] No grown child found matching '{query ?? "(default)"}'.", LogLevel.Warn);
                    return;
                }

                string report = GrownChildTerritoryWorkDirector.Instance.BuildClearingDiagnosticReport(profile);
                monitor.Log(report, LogLevel.Info);
            });
    }
}
