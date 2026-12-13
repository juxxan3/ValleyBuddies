using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.8.0 Live Pelican Town Square Wedding Ceremony for Grown Children:
/// - Stages a real Stardew Valley Event in Pelican Town Square using verified SDV 1.6.15 Data/Weddings coordinates
///   (Altar at 27,63 & 28,63; Lewis at 27,64; specificTemporarySprite wedding/heart/wed; music "sweet").
/// - Dynamic 100% universal cast across Vanilla, SVE, and third-party expansion mods:
///   Player + Player's Spouse + Siblings in the front row of honor, Partner's closest family across the aisle,
///   plus up to 18 real valley guests arranged cleanly without overlaps.
/// - Mayor Lewis delivers an original 5-part heartfelt speech (with Married Parents & Solo Parent variants).
/// - Strictly ends with clean `end` (NEVER `end wedding`) + `onEventFinished` callback that runs
///   CompleteWeddingForProfile and returns the player gently to Farm without altering the player's own spouse or day.
/// - 0 Harmony patches, 0 Game1.ticks, 0 RenderTarget2D.
/// </summary>
public sealed class GrownChildTownWeddingService
{
    public static GrownChildTownWeddingService Instance { get; } = new();

    private const int MaxTownGuests = 18;

    // Verified vanilla SDV 1.6.15 Pelican Town Square wedding seats (from Content/Data/Weddings.xnb)
    private static readonly Point[] SiblingHonorSeats =
    {
        new(24, 65),
        new(23, 65),
        new(22, 65)
    };

    private static readonly Point[] GuestSeats =
    {
        // Front row right (partner's closest family!)
        new(29, 65), new(30, 65), new(31, 65), new(32, 65), new(33, 65),
        // Row 2 (left & right)
        new(26, 66), new(25, 66), new(24, 66), new(23, 66),
        new(29, 66), new(30, 66), new(31, 66), new(32, 66),
        // Row 3 (left & right)
        new(26, 67), new(25, 67), new(24, 67), new(23, 67),
        new(29, 67), new(30, 67), new(31, 67), new(32, 67),
        // Row 4 overflow
        new(26, 68), new(25, 68), new(29, 68), new(30, 68)
    };

    private static readonly Dictionary<string, string[]> KnownFamilyByPartner = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Maru"] = new[] { "Demetrius", "Robin", "Sebastian" },
        ["Sebastian"] = new[] { "Robin", "Demetrius", "Maru" },
        ["Sam"] = new[] { "Jodi", "Kent", "Vincent" },
        ["Abigail"] = new[] { "Pierre", "Caroline" },
        ["Haley"] = new[] { "Emily" },
        ["Emily"] = new[] { "Haley" },
        ["Alex"] = new[] { "Evelyn", "George" },
        ["Penny"] = new[] { "Pam", "Jas", "Vincent" },
        ["Shane"] = new[] { "Marnie", "Jas" },
        ["Harvey"] = new[] { "Maru", "Gus", "George", "Evelyn" },
        ["Elliott"] = new[] { "Willy", "Leah", "Gus" },
        ["Leah"] = new[] { "Elliott", "Robin", "Marnie" }
    };

    private GrownChildTownWeddingService() { }

    /// <summary>
    /// Attempts to launch the live Pelican Town Square Wedding Ceremony Event for <paramref name="profile"/>.
    /// Returns false if Town is unavailable, a festival/event is already running, or actors cannot be resolved,
    /// allowing the caller to fall back cleanly to GrownChildWeddingCutsceneMenu.
    /// </summary>
    public bool TryStartTownWeddingCeremony(
        GrownChildProfile profile,
        Farmer owner,
        Action onCompleted,
        out string detail)
    {
        detail = string.Empty;

        if (!Context.IsWorldReady || profile == null || owner == null)
        {
            detail = "World or profile not ready.";
            return false;
        }
        if (Game1.eventUp || Game1.CurrentEvent != null || Utility.isFestivalDay() || Game1.weddingToday)
        {
            detail = "Festival or another event is active; using fallback cutscene menu.";
            return false;
        }

        var town = Game1.getLocationFromName("Town");
        if (town == null)
        {
            detail = "Town location not found.";
            return false;
        }

        var childNpc = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
        var partnerNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
        var lewisNpc = Game1.getCharacterFromName("Lewis", mustBeVillager: false);

        if (childNpc == null || partnerNpc == null || lewisNpc == null)
        {
            detail = "Missing required actor (child, partner, or Lewis); using fallback cutscene menu.";
            return false;
        }
        if (!IsSafeEventActorName(profile.ChildNpcId) || !IsSafeEventActorName(partnerNpc.Name))
        {
            detail = "Actor name contains unsafe script characters; using fallback cutscene menu.";
            return false;
        }
        if (string.Equals(partnerNpc.Name, "Lewis", StringComparison.OrdinalIgnoreCase)
            || !NPC.TryGetData(partnerNpc.Name, out _))
        {
            detail = "Partner actor conflicts with officiant Lewis or lacks CharacterData; using fallback cutscene menu.";
            return false;
        }

        // Ensure CharacterData for the grown child is guaranteed present before Event.addActor runs
        GrownChildRegistryService.Instance.EnsureCharacterDataLoadedImmediately(profile);

        // Resolve & validate return tile in child's real territory (100% viewport-independent even when launching from FarmHouse/Cottage!)
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile) ?? Game1.getFarm();
        string exitLocName = !string.IsNullOrWhiteSpace(terrLoc?.NameOrUniqueName) ? terrLoc.NameOrUniqueName : "Farm";
        Point porch = GrownChildIndependenceService.GetCottageDoorExteriorTile(profile);
        Point rawReturn = porch != Point.Zero
            ? new Point(porch.X, porch.Y + 2)
            : (terrLoc is Farm mainFarm
                ? GrownChildHouseholdRoutineService.GetSafeFarmHouseFrontGroundTile(mainFarm, owner, null)
                : new Point(
                    Math.Max(2, (terrLoc?.map?.Layers?.Count > 0 ? terrLoc.map.Layers[0].LayerWidth : 80) / 2),
                    Math.Max(2, (terrLoc?.map?.Layers?.Count > 0 ? terrLoc.map.Layers[0].LayerHeight : 65) / 2)));
        Point returnTile = terrLoc != null
            ? GrownChildMarriageService.FindViewportFreeStandTile(terrLoc, rawReturn, rawReturn, null, maxRadius: 4)
            : rawReturn;
        if (returnTile == Point.Zero)
            returnTile = rawReturn != Point.Zero ? rawReturn : new Point(64, 17);

        string script = BuildTownWeddingEventScript(profile, owner, childNpc, partnerNpc, out int guestCount, out int siblingCount);

        Event weddingEvent;
        try
        {
            // Strictly pass "-1" and markEventSeen=false so nothing is written into player.eventsSeen XML!
            weddingEvent = new Event(script, null, "-1", owner);
            weddingEvent.isWedding = false;
            weddingEvent.markEventSeen = false;
            weddingEvent.setExitLocation(exitLocName, returnTile.X, returnTile.Y);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][TownWedding] Event constructor failed: {ex.Message}", LogLevel.Warn);
            detail = $"Event construction error: {ex.Message}";
            return false;
        }

        bool finishedOnce = false;
        weddingEvent.onEventFinished += () =>
        {
            if (!Context.IsWorldReady || finishedOnce)
                return;
            finishedOnce = true;

            try
            {
                onCompleted?.Invoke();
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][TownWedding] onCompleted error: {ex.Message}", LogLevel.Warn);
            }
        };

        void RecoverFromFailedStart(string contextLabel, Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren][TownWedding] {contextLabel} failed: {ex.Message}", LogLevel.Warn);
            try
            {
                if (Game1.currentLocation != null)
                    Game1.currentLocation.currentEvent = null;
                Game1.eventUp = false;
                Game1.displayHUD = true;
                Game1.globalFade = false;
                Game1.fadeToBlack = false;
                if (Game1.player != null)
                    Game1.player.CanMove = true;
            }
            catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Wedding] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }

            if (Context.IsWorldReady && !finishedOnce)
            {
                finishedOnce = true;
                try { onCompleted?.Invoke(); } catch (Exception vbEx) { ModEntry.ModMonitor?.Log($"[GrownChildren][Wedding] Non-critical step skipped: {vbEx.Message}", LogLevel.Trace); }
            }
        }

        // Close any open menu before launching the live Town event
        if (Game1.activeClickableMenu != null)
            Game1.exitActiveMenu();

        if (string.Equals(Game1.currentLocation?.NameOrUniqueName, "Town", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                town.startEvent(weddingEvent);
            }
            catch (Exception ex)
            {
                RecoverFromFailedStart("startEvent in Town", ex);
            }
        }
        else
        {
            LocationRequest req = Game1.getLocationRequest("Town");
            req.OnWarp += () =>
            {
                try
                {
                    if (Context.IsWorldReady && Game1.currentLocation != null && !Game1.eventUp)
                    {
                        Game1.currentLocation.startEvent(weddingEvent);
                    }
                    else if (Context.IsWorldReady && !finishedOnce)
                    {
                        // If a vanilla/mod Town event preempted the warp, wait for THAT event to finish instead of a 300ms race!
                        Action launchFallbackMenu = () =>
                        {
                            if (!Context.IsWorldReady || finishedOnce)
                                return;
                            finishedOnce = true;
                            Game1.activeClickableMenu = new GrownChildWeddingCutsceneMenu(
                                owner,
                                profile,
                                childNpc,
                                partnerNpc,
                                onCompleted: () => onCompleted?.Invoke());
                        };

                        if (Game1.CurrentEvent != null)
                        {
                            Game1.CurrentEvent.onEventFinished += () =>
                                DelayedAction.functionAfterDelay(launchFallbackMenu, 250);
                        }
                        else
                        {
                            DelayedAction.functionAfterDelay(launchFallbackMenu, 300);
                        }
                    }
                }
                catch (Exception ex)
                {
                    RecoverFromFailedStart("startEvent on Town warp", ex);
                }
            };
            Game1.warpFarmer(req, 26, 65, 0);
        }

        detail = $"Started live Pelican Town Square Wedding Ceremony for '{profile.DisplayName}' & '{partnerNpc.displayName}' (Siblings={siblingCount}, Guests={guestCount}).";
        ModEntry.ModMonitor?.Log($"[GrownChildren][TownWedding] {detail}", LogLevel.Info);
        return true;
    }

    private static string BuildTownWeddingEventScript(
        GrownChildProfile profile,
        Farmer owner,
        NPC childNpc,
        NPC partnerNpc,
        out int guestCount,
        out int siblingCount)
    {
        string childId = profile.ChildNpcId;
        string partnerId = partnerNpc.Name;
        string farmerName = SanitizeDialogue(owner.displayName ?? owner.Name ?? "Farmer");
        string childName = SanitizeDialogue(profile.DisplayName);
        string partnerName = SanitizeDialogue(partnerNpc.displayName ?? partnerNpc.Name);

        // Detect player's spouse (if married to an NPC villager with safe actor name)
        string? playerSpouseId = null;
        string playerSpouseName = string.Empty;
        if (!string.IsNullOrWhiteSpace(owner.spouse))
        {
            var spNpc = Game1.getCharacterFromName(owner.spouse, mustBeVillager: false);
            if (spNpc != null
                && !string.Equals(spNpc.Name, partnerId, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(spNpc.Name, "Lewis", StringComparison.OrdinalIgnoreCase)
                && IsSafeEventActorName(spNpc.Name)
                && NPC.TryGetData(spNpc.Name, out _))
            {
                playerSpouseId = spNpc.Name;
                playerSpouseName = SanitizeDialogue(spNpc.displayName ?? spNpc.Name);
            }
        }

        var usedActors = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Lewis",
            childId,
            partnerId
        };
        if (!string.IsNullOrWhiteSpace(playerSpouseId))
            usedActors.Add(playerSpouseId);

        // 1. Altar & Front Row of Honor (Zero vertical sprite overlap: Lewis stands centered behind/above at 27,62; couple flanks cleanly at 26,63 & 28,63!)
        var actorSetup = new List<string>
        {
            "farmer 26 65 0",
            "Lewis 27 62 2",
            $"{childId} 26 63 2",
            $"{partnerId} 28 63 2"
        };

        var cheeringActors = new List<string>();
        var familyHonorActors = new List<string>();

        if (!string.IsNullOrWhiteSpace(playerSpouseId))
        {
            actorSetup.Add($"{playerSpouseId} 25 65 0");
            familyHonorActors.Add(playerSpouseId);
            cheeringActors.Add(playerSpouseId);
        }

        // Add grown siblings right beside their parents!
        var siblingIds = new List<string>();
        int sibIdx = 0;
        foreach (var other in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (sibIdx >= SiblingHonorSeats.Length)
                break;
            if (other == null || string.Equals(other.ChildNpcId, childId, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!IsSafeEventActorName(other.ChildNpcId))
                continue;
            if (Game1.getCharacterFromName(other.ChildNpcId, mustBeVillager: false) == null)
                continue;

            GrownChildRegistryService.Instance.EnsureCharacterDataLoadedImmediately(other);
            Point seat = SiblingHonorSeats[sibIdx++];
            actorSetup.Add($"{other.ChildNpcId} {seat.X} {seat.Y} 0");
            usedActors.Add(other.ChildNpcId);
            siblingIds.Add(other.ChildNpcId);
            familyHonorActors.Add(other.ChildNpcId);
            cheeringActors.Add(other.ChildNpcId);
        }
        siblingCount = siblingIds.Count;

        // 2. Dynamic Town & Mod Guests (up to 18 real villagers, prioritizing partner's family!)
        var selectedGuests = SelectWeddingGuests(partnerId, usedActors, MaxTownGuests);
        guestCount = selectedGuests.Count;
        for (int i = 0; i < selectedGuests.Count && i < GuestSeats.Length; i++)
        {
            string gId = selectedGuests[i];
            Point seat = GuestSeats[i];
            actorSetup.Add($"{gId} {seat.X} {seat.Y} 0");
            cheeringActors.Add(gId);
        }

        // 3. Localized 5-part original Mayor Lewis speech
        // Modular career identity: any registered career (Farmer, Rancher, Fisher and future modules) introduces itself correctly
        string careerWord = SanitizeDialogue(I18n.Get(GrownChildCareerRegistry.Resolve(profile).DisplayNameI18nKey));
        var tokens = new
        {
            farmerName,
            spouseName = playerSpouseName,
            childName,
            partnerName,
            career = careerWord
        };

        string lewis1 = SanitizeDialogue(I18n.Get("grown_child.town_wedding.lewis1", tokens));
        string lewis2 = SanitizeDialogue(I18n.Get(
            !string.IsNullOrWhiteSpace(playerSpouseName)
                ? "grown_child.town_wedding.lewis2_spouse"
                : "grown_child.town_wedding.lewis2_solo",
            tokens));
        string lewis3 = SanitizeDialogue(I18n.Get("grown_child.town_wedding.lewis3", tokens));
        string lewis4 = SanitizeDialogue(I18n.Get("grown_child.town_wedding.lewis4", tokens));
        string lewis5 = SanitizeDialogue(I18n.Get("grown_child.town_wedding.lewis5", tokens));

        // 4. Assemble complete Stardew Valley 1.6 Event script
        var sb = new StringBuilder(2048);
        sb.Append("sweet/-1000 -100/");
        sb.Append(string.Join(" ", actorSetup));
        sb.Append("/specificTemporarySprite wedding");
        sb.Append("/viewport 27 64 true");
        sb.Append("/pause 2000");

        // Act 1: Welcome Pelican Town
        sb.Append($"/speak Lewis \"{lewis1}\"");
        sb.Append("/pause 500");

        // Act 2: Remembering the player's arrival (Lewis looks warmly toward farmer & spouse)
        sb.Append("/faceDirection Lewis 2");
        sb.Append("/pause 250");
        sb.Append($"/speak Lewis \"{lewis2}\"");
        sb.Append("/emote farmer 20 true");
        if (!string.IsNullOrWhiteSpace(playerSpouseId))
            sb.Append($"/emote {playerSpouseId} 20 true");
        sb.Append("/pause 1100");

        // Act 3: Watching the child grow up & build their own cottage
        sb.Append("/faceDirection Lewis 3");
        sb.Append("/pause 300");
        sb.Append($"/speak Lewis \"{lewis3}\"");
        sb.Append($"/emote {childId} 20 true");
        foreach (string fam in familyHonorActors)
            sb.Append($"/emote {fam} 20 true");
        sb.Append("/pause 1200");

        // Act 4: Celebrating the couple's love — couple turns face to face!
        sb.Append("/faceDirection Lewis 2");
        sb.Append($"/faceDirection {childId} 1");
        sb.Append($"/faceDirection {partnerId} 3");
        sb.Append("/pause 350");
        sb.Append($"/speak Lewis \"{lewis4}\"");
        sb.Append($"/emote {childId} 20 true");
        sb.Append($"/emote {partnerId} 20 true");
        sb.Append("/pause 1100");

        // Act 5: Pronouncement, vows, music fanfare, petals & whole crowd jumps/cheers simultaneously!
        sb.Append($"/speak Lewis \"{lewis5}\"");
        sb.Append("/pause 350");
        sb.Append("/playSound getNewSpecialItem");
        sb.Append("/specificTemporarySprite heart 27 62");
        sb.Append("/playSound dwop");
        sb.Append("/pause 1300");
        sb.Append("/specificTemporarySprite wed");
        sb.Append("/playSound yoba");
        sb.Append($"/faceDirection {childId} 2");
        sb.Append($"/faceDirection {partnerId} 2");
        sb.Append("/jump farmer");
        sb.Append("/emote farmer 20 true");

        int cheerIdx = 0;
        foreach (string actor in cheeringActors)
        {
            sb.Append($"/jump {actor}");
            if (cheerIdx < 12)
            {
                sb.Append($"/emote {actor} {(cheerIdx % 2 == 0 ? 20 : 56)} true");
            }
            cheerIdx++;
        }

        sb.Append("/pause 2400");
        sb.Append($"/faceDirection {childId} 1");
        sb.Append($"/faceDirection {partnerId} 3");
        sb.Append($"/emote {childId} 20 true");
        sb.Append($"/emote {partnerId} 20 true");
        sb.Append("/pause 1500");
        sb.Append("/globalFade");
        sb.Append("/viewport -1000 -1000");
        sb.Append("/pause 700");
        sb.Append("/end"); // Strictly clean `end` — NEVER `end wedding`!

        return sb.ToString();
    }

    private static List<string> SelectWeddingGuests(string partnerId, HashSet<string> excluded, int maxCount)
    {
        var result = new List<string>(maxCount);
        var seen = new HashSet<string>(excluded, StringComparer.OrdinalIgnoreCase);

        bool TryAddByName(string name)
        {
            if (result.Count >= maxCount || string.IsNullOrWhiteSpace(name) || seen.Contains(name))
                return false;
            if (!IsSafeEventActorName(name))
                return false;
            var npc = Game1.getCharacterFromName(name, mustBeVillager: true);
            if (npc == null || !npc.IsVillager || npc.IsInvisible || npc.Sprite == null)
                return false;
            if (!NPC.TryGetData(npc.Name, out _))
                return false;

            seen.Add(npc.Name);
            result.Add(npc.Name);
            return true;
        }

        // 1. Prioritize partner's close family right at the front-right row!
        if (KnownFamilyByPartner.TryGetValue(partnerId, out var familyNames))
        {
            foreach (string fam in familyNames)
                TryAddByName(fam);
        }

        // 2. Gather all valid real villagers in the loaded world (Vanilla + SVE + third-party expansion mods)
        var allVillagers = Utility.getAllCharacters()
            .Where(n => n != null
                && n.IsVillager
                && !n.IsInvisible
                && n.Sprite != null
                && !string.IsNullOrWhiteSpace(n.Name)
                && !seen.Contains(n.Name)
                && IsSafeEventActorName(n.Name)
                && !GrownChildRegistryService.Instance.IsPlayerChildNpc(n)
                && NPC.TryGetData(n.Name, out _))
            .OrderByDescending(n => Game1.player?.getFriendshipHeartLevelForNPC(n.Name) ?? 0)
            .ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var v in allVillagers)
        {
            if (result.Count >= maxCount)
                break;
            if (seen.Add(v.Name))
                result.Add(v.Name);
        }

        return result;
    }

    private static bool IsSafeEventActorName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        foreach (char c in name)
        {
            if (char.IsWhiteSpace(c) || c == '/' || c == '"' || c == '\\' || c == '#')
                return false;
        }
        return true;
    }

    private static string SanitizeDialogue(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;
        return raw
            .Replace("\"", "'")
            .Replace("/", " - ")
            .Replace("\r", " ")
            .Replace("\n", " ")
            .Trim();
    }
}
