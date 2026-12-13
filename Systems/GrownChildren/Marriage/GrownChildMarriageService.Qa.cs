using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.Characters;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.Pathfinding;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildMarriageService
{
    public bool HandleQaCommand(string[] args, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first.";
            return false;
        }

        string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "status";
        string? childId = sub == "setpartner"
            ? (args.Length > 2 ? args[2] : null)
            : (args.Length > 1 ? args[1] : null);
        var profile = GrownChildIndependenceService.ResolveTargetProfile(childId);
        if (profile == null)
        {
            report = "No promoted grown child found. Promote one first.";
            return false;
        }

        var reg = GrownChildRegistryService.Instance;
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);

        switch (sub)
        {
            case "status":
            {
                string stageLabel = profile.CourtshipStage switch
                {
                    0 => "Single",
                    1 => "CourtshipVisits",
                    2 => "ReadyToAnnounce",
                    3 => "Engaged",
                    _ => "Married"
                };
                var pNpc = !string.IsNullOrWhiteSpace(profile.PartnerNpcId)
                    ? Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false)
                    : null;
                string pLoc = pNpc?.currentLocation != null ? $"{pNpc.currentLocation.NameOrUniqueName}@({pNpc.TilePoint.X},{pNpc.TilePoint.Y})" : "n/a";
                report = $"'{profile.DisplayName}' ({profile.ChildNpcId}) | Stage={profile.CourtshipStage} ({stageLabel}) | Partner={(string.IsNullOrWhiteSpace(profile.PartnerNpcId) ? "NONE" : $"{pNpc?.displayName ?? profile.PartnerNpcId} [{pLoc}]")} | Visits={profile.CourtshipVisitsCompleted} | WeddingDay={profile.WeddingScheduledTotalDay} (Today={Game1.Date.TotalDays}) | Declined={profile.MarriageDeclined}";
                return true;
            }

            case "setpartner":
            {
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                string requestedNpc = args.Length > 1 ? args[1].Trim() : string.Empty;
                if (string.IsNullOrWhiteSpace(requestedNpc))
                {
                    return TrySelectSurprisePartner(profile, Game1.player, out report);
                }

                var cand = Game1.getCharacterFromName(requestedNpc, mustBeVillager: true)
                    ?? Utility.getAllCharacters().FirstOrDefault(n =>
                        string.Equals(n.Name, requestedNpc, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(n.displayName, requestedNpc, StringComparison.OrdinalIgnoreCase));
                if (cand == null)
                {
                    report = $"Villager '{requestedNpc}' not found in world.";
                    return false;
                }
                if (!IsEligibleSurprisePartnerCandidate(cand, profile))
                {
                    report = $"'{cand.displayName}' is not eligible (must be adult romanceable villager not dating/married to any farmer).";
                    return false;
                }
                string prevPartnerId = profile.PartnerNpcId ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(prevPartnerId)
                    && !string.Equals(prevPartnerId, cand.Name, StringComparison.OrdinalIgnoreCase))
                {
                    var oldP = Game1.getCharacterFromName(prevPartnerId, mustBeVillager: false);
                    if (oldP != null)
                        ReleasePartnerBackToValleySchedule(oldP);
                    reg.RefreshPartnerSocialMarriageState(prevPartnerId, isMarriedToChild: false);
                    ClearDailyMemoryForChild(profile.ChildNpcId);
                }
                profile.PartnerNpcId = cand.Name;
                if (profile.CourtshipStage < 1) profile.CourtshipStage = 1;
                profile.MarriageDeclined = false;
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                report = $"Assigned partner '{cand.displayName}' ({cand.Name}) to '{profile.DisplayName}' (CourtshipStage={profile.CourtshipStage}).";
                return true;
            }

            case "visit":
            {
                if (!Context.IsMainPlayer || terrLoc == null || childNpc == null) { report = "Host-only command on loaded territory."; return false; }
                if (!HasMarriageReadyHome(profile))
                {
                    string warn = I18n.Get("grown_child.marriage.needs_big_cottage", new { childName = profile.DisplayName });
                    Game1.addHUDMessage(new HUDMessage(warn, HUDMessage.error_type));
                    report = $"Blocked: '{profile.DisplayName}' must upgrade to the Big Cottage (or live in IslandFarmHouse) before courtship can start.";
                    return false;
                }
                if (string.IsNullOrWhiteSpace(profile.PartnerNpcId) && !TrySelectSurprisePartner(profile, Game1.player, out string selRep))
                {
                    report = selRep;
                    return false;
                }
                var partner = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
                if (partner == null) { report = $"Partner '{profile.PartnerNpcId}' not found."; return false; }
                if (profile.CourtshipStage < 1) profile.CourtshipStage = 1;
                _qaVisitKeepUntilTick[profile.ChildNpcId] = ModEntry.CurrentTick + 2400UL;
                BeginCourtshipVisitNow(terrLoc, childNpc, partner, profile, ModEntry.CurrentTick);
                AmbientTownBanterService.Instance.TryTriggerCourtshipOrMarriedBanter(profile, childNpc, partner, isMarried: false, ModEntry.CurrentTick);
                report = $"Started live courtship visit in '{terrLoc.NameOrUniqueName}': '{partner.displayName}' helping '{profile.DisplayName}'!";
                return true;
            }

            case "propose":
            {
                if (!HasMarriageReadyHome(profile))
                {
                    string warn = I18n.Get("grown_child.marriage.needs_big_cottage", new { childName = profile.DisplayName });
                    Game1.addHUDMessage(new HUDMessage(warn, HUDMessage.error_type));
                    report = $"Blocked: '{profile.DisplayName}' must upgrade to the Big Cottage (or live in IslandFarmHouse) before asking for a wedding blessing.";
                    return false;
                }
                if (!Context.IsMainPlayer
                    && (profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID || string.IsNullOrWhiteSpace(profile.PartnerNpcId)))
                {
                    report = "Farmhands can only propose for their own child once a partner is assigned.";
                    return false;
                }
                if (Context.IsMainPlayer)
                {
                    if (string.IsNullOrWhiteSpace(profile.PartnerNpcId) && !TrySelectSurprisePartner(profile, Game1.player, out string selRep))
                    {
                        report = selRep;
                        return false;
                    }
                    profile.CourtshipStage = 2;
                    profile.MarriageDeclined = false;
                    profile.MarriageDeferredUntilTotalDay = 0;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }
                ShowMarriageAnnouncementDialogue(profile, Game1.player);
                report = $"Triggered marriage announcement & blessing prompt for '{profile.DisplayName}' + '{profile.PartnerNpcId}'.";
                return true;
            }

            case "marry_now":
            case "wedding_event":
            {
                if (!HasMarriageReadyHome(profile))
                {
                    string warn = I18n.Get("grown_child.marriage.needs_big_cottage", new { childName = profile.DisplayName });
                    Game1.addHUDMessage(new HUDMessage(warn, HUDMessage.error_type));
                    report = $"Blocked: '{profile.DisplayName}' must upgrade to the Big Cottage (or live in IslandFarmHouse) before marrying.";
                    return false;
                }
                if (!Context.IsMainPlayer
                    && (profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID || string.IsNullOrWhiteSpace(profile.PartnerNpcId)))
                {
                    report = "Farmhands can only launch a wedding for their own child once a partner is assigned.";
                    return false;
                }
                if (Context.IsMainPlayer)
                {
                    if (string.IsNullOrWhiteSpace(profile.PartnerNpcId) && !TrySelectSurprisePartner(profile, Game1.player, out string selRep))
                    {
                        report = selRep;
                        return false;
                    }
                    profile.CourtshipStage = 3;
                    profile.WeddingCutscenePlayed = false;
                    profile.WeddingScheduledTotalDay = Game1.Date.TotalDays;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }
                OpenWeddingCutscene(profile, Game1.player);
                report = $"Launched Pelican Town Square wedding ceremony for '{profile.DisplayName}' & '{profile.PartnerNpcId}'!";
                return true;
            }

            case "help_now":
            {
                if (!Context.IsMainPlayer || terrLoc == null || childNpc == null) { report = "Host-only command."; return false; }
                if (string.IsNullOrWhiteSpace(profile.PartnerNpcId) && !TrySelectSurprisePartner(profile, Game1.player, out string selRep))
                {
                    report = selRep;
                    return false;
                }
                var partner = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
                if (partner == null) { report = "Partner NPC not found."; return false; }
                if (profile.CourtshipStage < 4)
                {
                    profile.CourtshipStage = 4;
                    profile.WeddingCutscenePlayed = true;
                    reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
                }
                _marriedHelpDoneToday.Remove(profile.ChildNpcId);
                _partnerWateredCountToday[profile.ChildNpcId] = 0;
                _partnerNextStepTick[profile.ChildNpcId] = 0UL;
                _qaVisitKeepUntilTick[profile.ChildNpcId] = ModEntry.CurrentTick + 2400UL;
                BeginCourtshipVisitNow(terrLoc, childNpc, partner, profile, ModEntry.CurrentTick);
                TickPartnerFarmHelpStep(terrLoc, partner, profile, isMarried: true, ModEntry.CurrentTick);
                report = $"Triggered married morning help by '{partner.displayName}' for '{profile.DisplayName}' in '{terrLoc.NameOrUniqueName}'.";
                return true;
            }

            case "banter":
            {
                if (!Context.IsMainPlayer || childNpc == null) { report = "Host-only command."; return false; }
                if (string.IsNullOrWhiteSpace(profile.PartnerNpcId) && !TrySelectSurprisePartner(profile, Game1.player, out string selRep))
                {
                    report = selRep;
                    return false;
                }
                var partner = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
                if (partner == null) { report = "Partner NPC not found."; return false; }
                var loc = Game1.player.currentLocation;
                Point pt = Game1.player.TilePoint;
                Point cTile = NpcActionExecutor.GetAdjacentWalkableTile(loc, new Point(pt.X - 1, pt.Y + 1), pt, childNpc);
                Point pTile = NpcActionExecutor.GetAdjacentWalkableTile(loc, new Point(cTile.X + 2, cTile.Y), pt, partner);
                Game1.warpCharacter(childNpc, loc.NameOrUniqueName, cTile.ToVector2());
                Game1.warpCharacter(partner, loc.NameOrUniqueName, pTile.ToVector2());
                bool ok = AmbientTownBanterService.Instance.TryTriggerCourtshipOrMarriedBanter(profile, childNpc, partner, isMarried: profile.IsMarried, ModEntry.CurrentTick);
                report = ok
                    ? $"Started {(profile.IsMarried ? "Married" : "Courtship")} banter: '{childNpc.displayName}' <-> '{partner.displayName}'."
                    : "Failed to start partner banter.";
                return ok;
            }

            case "reset":
            {
                if (!Context.IsMainPlayer) { report = "Host-only command."; return false; }
                string prevPartnerId = profile.PartnerNpcId ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(prevPartnerId))
                {
                    var oldP = Game1.getCharacterFromName(prevPartnerId, mustBeVillager: false);
                    if (oldP != null)
                    {
                        ReleasePartnerBackToValleySchedule(oldP);
                    }
                }
                profile.PartnerNpcId = string.Empty;
                profile.CourtshipStage = 0;
                profile.CourtshipVisitsCompleted = 0;
                profile.LastCourtshipVisitTotalDay = 0;
                profile.WeddingScheduledTotalDay = 0;
                profile.PartnerMarriedOnTotalDay = 0;
                profile.MarriageDeferredUntilTotalDay = 0;
                profile.WeddingCutscenePlayed = false;
                profile.MarriageDeclined = false;
                ClearDailyMemoryForChild(profile.ChildNpcId);
                reg.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: true);
                if (!string.IsNullOrWhiteSpace(prevPartnerId))
                {
                    reg.RefreshPartnerSocialMarriageState(prevPartnerId, isMarriedToChild: false);
                }
                report = $"Reset courtship & marriage state for '{profile.DisplayName}' back to Single.";
                return true;
            }

            default:
                report = "Usage: vb_gc_marriage <status|setpartner [npcName]|visit|propose|marry_now|wedding_event|help_now|banter|reset> [childNpcId]";
                return false;
        }
    }
}
