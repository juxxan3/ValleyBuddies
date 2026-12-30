using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Menus;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.5.0 "Season's End Family Portrait": on the last day of each season (16:00-18:50, outdoors, no rain) the eldest
/// free grown child calls the family together around the parent for a photo.
///
/// Sequence:
/// 1. Children and their married partners WALK (real A*, ZERO teleports) to a lineup beside the farmer.
/// 2. Everyone turns to the camera for a 3-2-1 countdown.
/// 3. A shutter sound and a flash fire; nearby pets and the spouse react.
/// 4. A framed "Family Portrait" card is shown to every farmer on that map (Co-op mod message).
/// 5. The portrait is saved in each participating child's album (save-safe JSON profile).
///
/// Host-authoritative, 0 Harmony, <c>ModEntry.CurrentTick</c> clock, 0 RenderTarget2D (the card is drawn live from the
/// current sprites), 0 new GMCM options: gated by EnableMod + EnableGrownChildren + !QuietPhotoMode.
/// QA: <c>vb_gc_portrait [now|album|show]</c>.
/// </summary>
public sealed class GrownChildFamilyPortraitService
{
    public static GrownChildFamilyPortraitService Instance { get; } = new();

    public const string CardMessageType = "VbFamilyPortraitCard";

    private const ulong NaturalCheckIntervalTicks = 120UL;
    private const ulong GatherStepTicks = 10UL;
    private const ulong GatherTimeoutTicks = 1500UL;   // 25 s: whoever has not arrived poses where they stand
    private const ulong BeatTicks = 50UL;
    private const ulong CardDurationTicks = 540UL;     // 9 s on screen
    private const ulong CardFadeTicks = 40UL;
    private const int MaxMembers = 6;
    private const float NaturalGatherRadiusTiles = 28f;
    private const float AnchorDriftTiles = 2.5f;
    private const int MaxReanchors = 3;
    private const int AlbumCap = 12;
    private const int NaturalStartTime = 1600;
    private const int NaturalEndTime = 1850;

    /// <summary>Co-op payload: farmhands flash (if on that map) and show the card locally.</summary>
    public sealed class PortraitCardMessage
    {
        public string LocationName { get; set; } = string.Empty;
        public int SeasonIndex { get; set; }
        public int Year { get; set; }
        public List<string> NpcNames { get; set; } = new();
        public List<long> FarmerIds { get; set; } = new();
    }

    private enum PortraitPhase
    {
        Gathering,
        Countdown,
        Celebrate
    }

    private sealed class PortraitMember
    {
        public string NpcName = string.Empty;
        public GrownChildProfile? Profile;
        public bool IsChild;
        public Point Slot;
        public bool Arrived;
        public int PathFailures;
    }

    private sealed class PortraitSession
    {
        public string LocationName = string.Empty;
        public long FarmerId;
        public Point Anchor;
        public int Reanchors;
        public bool IsQa;
        public PortraitPhase Phase;
        public ulong PhaseStartTick;
        public ulong NextStepTick;
        public int Beat;
        public readonly List<PortraitMember> Members = new();
    }

    private const int MaxNaturalStartsPerDay = 2;

    private PortraitSession? _session;
    private ulong _nextNaturalCheckTick;
    private int _naturalStartsToday;
    private int _naturalRetryAfterTime;

    // Local (per-client) card state; the lineup and texts are resolved once in ShowCard (0 allocations per frame)
    private PortraitCardMessage? _card;
    private ulong _cardStartTick;
    private readonly List<object> _cardLineup = new();
    private string _cardTitle = string.Empty;
    private string _cardCaption = string.Empty;

    private GrownChildFamilyPortraitService() { }

    // ─────────────────────────────────────────────────────────────────────────
    // Lifecycle
    // ─────────────────────────────────────────────────────────────────────────

    public static bool IsPortraitEnabled()
    {
        var cfg = ModEntry.Config;
        return GrownChildRegistryService.Instance.IsSystemActive
            && cfg != null && cfg.EnableMod && cfg.EnableGrownChildren && !cfg.QuietPhotoMode;
    }

    public bool IsNpcInPortrait(string? npcName)
    {
        if (_session == null || string.IsNullOrWhiteSpace(npcName))
            return false;
        for (int i = 0; i < _session.Members.Count; i++)
        {
            if (string.Equals(_session.Members[i].NpcName, npcName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public void OnDayStarted()
    {
        EndSession(releaseMembers: false);
        ResetDailyState();
        HideCard();
    }

    public void OnDayEnding()
    {
        EndSession(releaseMembers: true);
        HideCard();
    }

    public void OnReturnedToTitle()
    {
        _session = null;
        ResetDailyState();
        HideCard();
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        if (cfg == null || !cfg.EnableMod || !cfg.EnableGrownChildren || cfg.QuietPhotoMode)
        {
            EndSession(releaseMembers: true);
            HideCard();
        }
    }

    private void ResetDailyState()
    {
        _nextNaturalCheckTick = 0UL;
        _naturalStartsToday = 0;
        _naturalRetryAfterTime = 0;
    }

    private void HideCard()
    {
        _card = null;
        _cardLineup.Clear();
        _cardTitle = string.Empty;
        _cardCaption = string.Empty;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Update
    // ─────────────────────────────────────────────────────────────────────────

    public void Update(ulong gameTick)
    {
        if (_card != null && gameTick > _cardStartTick + CardDurationTicks)
            HideCard();

        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;

        if (_session != null)
        {
            if (!IsPortraitEnabled() || Game1.eventUp || Game1.isFestival() || Game1.weddingToday)
            {
                EndSession(releaseMembers: true);
                return;
            }
            if (Game1.paused || (!Context.IsMultiplayer && Game1.activeClickableMenu != null))
                return;
            TickSession(_session, gameTick);
            return;
        }

        if (gameTick < _nextNaturalCheckTick)
            return;
        _nextNaturalCheckTick = gameTick + NaturalCheckIntervalTicks;
        TryStartNaturalPortrait(gameTick);
    }

    private void TryStartNaturalPortrait(ulong gameTick)
    {
        if (!IsPortraitEnabled() || Game1.dayOfMonth != 28)
            return;
        if (Game1.timeOfDay < NaturalStartTime || Game1.timeOfDay > NaturalEndTime)
            return;
        if (Game1.eventUp || Game1.isFestival() || Utility.isFestivalDay() || Game1.weddingToday || Game1.activeClickableMenu != null)
            return;
        // A cancelled portrait (parent walked away) is retried at most once more, an in-game hour later
        if (_naturalStartsToday >= MaxNaturalStartsPerDay || Game1.timeOfDay < _naturalRetryAfterTime)
            return;
        if (HasPortraitForSeason(Game1.year, Game1.seasonIndex))
            return;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            var loc = farmer?.currentLocation;
            if (farmer == null || loc == null || !loc.IsOutdoors || loc.currentEvent != null)
                continue;
            if (Game1.IsRainingHere(loc) || UmbraPreDawnGate.IsSuppressedLocation(loc))
                continue;

            if (TryStartSession(farmer, isQa: false, gameTick, out _))
            {
                _naturalStartsToday++;
                return;
            }
        }
    }

    /// <summary>Starts a portrait around <paramref name="farmer"/> with the free grown children on the same map.</summary>
    private bool TryStartSession(Farmer farmer, bool isQa, ulong gameTick, out string report)
    {
        report = string.Empty;
        var loc = farmer.currentLocation;
        if (loc == null)
        {
            report = "Farmer has no location.";
            return false;
        }

        var session = new PortraitSession
        {
            LocationName = loc.NameOrUniqueName ?? string.Empty,
            FarmerId = farmer.UniqueMultiplayerID,
            Anchor = farmer.TilePoint,
            IsQa = isQa,
            Phase = PortraitPhase.Gathering,
            PhaseStartTick = gameTick,
            NextStepTick = gameTick + 45UL
        };

        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (session.Members.Count >= MaxMembers)
                break;
            if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            var child = Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false);
            if (!IsEligibleMemberNpc(child, loc, farmer, isQa))
                continue;
            var owner = GrownChildControlArbiter.GetActiveOwner(profile.ChildNpcId);
            // Only low-priority daily life may be interrupted (chores / routine); never a companion job,
            // a milestone approach, a journey, sibling play or a family bond walk already in progress.
            if (owner != ChildControlOwner.None
                && owner != ChildControlOwner.MiniFarmOrRanchWork
                && owner != ChildControlOwner.HouseholdRoutine)
                continue;
            if (GrownChildControlArbiter.IsYieldedToHigherPriority(profile.ChildNpcId, ChildControlOwner.FamilyPortrait))
                continue;

            session.Members.Add(new PortraitMember { NpcName = child!.Name, Profile = profile, IsChild = true });

            // Married partner joins beside their grown child (courtship visitors too, if they are already here)
            if (session.Members.Count < MaxMembers
                && !string.IsNullOrWhiteSpace(profile.PartnerNpcId)
                && (profile.CourtshipStage >= 4 || profile.CourtshipStage == 1 && GrownChildMarriageService.AreInLove(profile)))
            {
                var partner = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
                if (IsEligibleMemberNpc(partner, loc, farmer, isQa)
                    && GrownChildControlArbiter.GetActiveOwner(partner!.Name) != ChildControlOwner.CompanionOrJob
                    && !IsNpcInPortraitList(session, partner.Name))
                {
                    session.Members.Add(new PortraitMember { NpcName = partner.Name, Profile = profile, IsChild = false });
                }
            }
        }

        if (!session.Members.Any(m => m.IsChild))
        {
            report = $"No free grown child on '{loc.NameOrUniqueName}' (they must be on the same map, not travelling or with a companion job).";
            return false;
        }

        AssignSlots(session, loc);
        _session = session;

        // The organizer (eldest free child) calls everyone in
        var organizer = session.Members.First(m => m.IsChild);
        var organizerNpc = Game1.getCharacterFromName(organizer.NpcName, mustBeVillager: false);
        if (organizerNpc != null && organizer.Profile != null)
        {
            string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(organizer.Profile, farmer);
            bool firstEver = !HasAnyPortrait();
            string key = isQa
                ? "grown_child.portrait.call_qa"
                : (firstEver ? "grown_child.portrait.call_first" : "grown_child.portrait.call_again");
            organizerNpc.faceGeneralDirection(farmer.Position);
            organizerNpc.doEmote(16);
            Say(organizerNpc, loc, I18n.Get(key, new { parentTitle }), 4200, gameTick);
        }

        LivingVisualFxService.PlaySafeSound(loc, "dwop");
        report = $"Family portrait started on '{session.LocationName}' with {session.Members.Count} member(s): {string.Join(", ", session.Members.Select(m => m.NpcName))}.";
        ModEntry.ModMonitor?.Log($"[GrownChildren][Portrait] {report}", LogLevel.Trace);
        return true;
    }

    private static bool IsEligibleMemberNpc(NPC? npc, GameLocation loc, Farmer farmer, bool isQa)
    {
        if (npc == null || npc.IsInvisible || npc.isSleeping.Value || !ReferenceEquals(npc.currentLocation, loc))
            return false;
        if (UmbraPreDawnGate.IsSuppressedNpc(npc))
            return false;
        return isQa || Vector2.Distance(npc.Tile, farmer.Tile) <= NaturalGatherRadiusTiles;
    }

    private static bool IsNpcInPortraitList(PortraitSession session, string npcName)
        => session.Members.Any(m => string.Equals(m.NpcName, npcName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Lineup beside the farmer (right/left alternating), then a back row; only walkable, free tiles.</summary>
    private static void AssignSlots(PortraitSession session, GameLocation loc)
    {
        Point a = session.Anchor;
        Point[] offsets =
        {
            new(1, 0), new(-1, 0), new(2, 0), new(-2, 0), new(3, 0), new(-3, 0),
            new(0, -1), new(1, -1), new(-1, -1), new(2, -1), new(-2, -1),
            new(4, 0), new(-4, 0)
        };

        var taken = new HashSet<Point> { a };
        int next = 0;
        for (int m = 0; m < session.Members.Count; m++)
        {
            var member = session.Members[m];
            member.Arrived = false;
            member.PathFailures = 0;
            member.Slot = Point.Zero;
            var npc = Game1.getCharacterFromName(member.NpcName, mustBeVillager: false);

            for (; next < offsets.Length; next++)
            {
                Point p = new(a.X + offsets[next].X, a.Y + offsets[next].Y);
                if (taken.Contains(p) || !IsFreeStandTile(loc, p, npc))
                    continue;
                member.Slot = p;
                taken.Add(p);
                next++;
                break;
            }

            // No free lineup tile left: this member poses where they already stand
            if (member.Slot == Point.Zero && npc != null)
            {
                member.Slot = npc.TilePoint;
                member.Arrived = true;
            }
        }
    }

    private static bool IsFreeStandTile(GameLocation loc, Point p, NPC? npc)
    {
        if (!loc.isTileOnMap(p.ToVector2()))
            return false;
        if (!GrownChildHouseholdRoutineService.IsStaticPassable(loc, p, npc)
            || !NpcActionExecutor.IsTileWalkable(loc, p, npc, ignoreDynamicCharacters: true))
            return false;
        if (loc.characters != null)
        {
            for (int i = 0; i < loc.characters.Count; i++)
            {
                var c = loc.characters[i];
                if (c != null && !ReferenceEquals(c, npc) && c.TilePoint == p && !IsAnyMemberName(c.Name))
                    return false;
            }
        }
        return true;
    }

    private static bool IsAnyMemberName(string? name)
        => Instance._session != null && !string.IsNullOrWhiteSpace(name) && IsNpcInPortraitList(Instance._session, name);

    // ─────────────────────────────────────────────────────────────────────────
    // Session state machine
    // ─────────────────────────────────────────────────────────────────────────

    private void TickSession(PortraitSession session, ulong gameTick)
    {
        var loc = Game1.getLocationFromName(session.LocationName);
        var farmer = Game1.GetPlayer(session.FarmerId, onlyOnline: true);
        if (loc == null || farmer == null || !ReferenceEquals(farmer.currentLocation, loc) || loc.currentEvent != null)
        {
            CancelWithLine(session, loc, gameTick);
            return;
        }

        if (gameTick < session.NextStepTick)
            return;

        switch (session.Phase)
        {
            case PortraitPhase.Gathering:
                TickGathering(session, loc, farmer, gameTick);
                break;
            case PortraitPhase.Countdown:
                TickCountdown(session, loc, farmer, gameTick);
                break;
            case PortraitPhase.Celebrate:
                EndSession(releaseMembers: true);
                break;
        }
    }

    private void TickGathering(PortraitSession session, GameLocation loc, Farmer farmer, ulong gameTick)
    {
        session.NextStepTick = gameTick + GatherStepTicks;

        // The parent wandered a little: re-form the lineup around the new spot (bounded)
        if (Vector2.Distance(farmer.Tile, session.Anchor.ToVector2()) > AnchorDriftTiles)
        {
            if (session.Reanchors >= MaxReanchors)
            {
                CancelWithLine(session, loc, gameTick);
                return;
            }
            session.Reanchors++;
            session.Anchor = farmer.TilePoint;
            AssignSlots(session, loc);
        }

        for (int i = session.Members.Count - 1; i >= 0; i--)
        {
            var member = session.Members[i];
            var npc = Game1.getCharacterFromName(member.NpcName, mustBeVillager: false);
            bool lost = npc == null || !ReferenceEquals(npc.currentLocation, loc) || npc.IsInvisible
                || (member.IsChild && GrownChildControlArbiter.IsYieldedToHigherPriority(member.NpcName, ChildControlOwner.FamilyPortrait))
                || (!member.IsChild && GrownChildControlArbiter.GetActiveOwner(member.NpcName) == ChildControlOwner.CompanionOrJob);
            if (lost)
            {
                session.Members.RemoveAt(i);
                continue;
            }

            if (member.Arrived)
            {
                HoldPose(npc!);
                continue;
            }

            if (npc!.TilePoint == member.Slot || Vector2.Distance(npc.Tile, member.Slot.ToVector2()) <= 0.55f)
            {
                member.Arrived = true;
                HoldPose(npc);
                continue;
            }

            if (npc.controller == null)
            {
                bool started = GrownChildNavigationService.Instance.TryAssignPath(
                    npc, loc, member.Slot, avoidOccupiedTiles: false, maxExpansions: 4000, requireExactGoal: true);
                if (!started && ++member.PathFailures >= 2)
                {
                    // Unreachable slot: pose from where they stand (still in the photo, never teleported)
                    member.Slot = npc.TilePoint;
                    member.Arrived = true;
                    HoldPose(npc);
                }
            }
        }

        if (!session.Members.Any(m => m.IsChild))
        {
            EndSession(releaseMembers: true);
            return;
        }

        bool allArrived = session.Members.All(m => m.Arrived);
        if (allArrived || gameTick >= session.PhaseStartTick + GatherTimeoutTicks)
        {
            foreach (var member in session.Members)
            {
                var npc = Game1.getCharacterFromName(member.NpcName, mustBeVillager: false);
                if (npc == null)
                    continue;
                member.Arrived = true;
                HoldPose(npc);
            }

            session.Phase = PortraitPhase.Countdown;
            session.PhaseStartTick = gameTick;
            session.Beat = 0;
            session.NextStepTick = gameTick + 30UL;
        }
        else if (gameTick >= session.PhaseStartTick + 360UL && (gameTick - session.PhaseStartTick) % 600UL < GatherStepTicks)
        {
            // Gentle nudge while the family is still walking over
            var organizer = Game1.getCharacterFromName(session.Members.First(m => m.IsChild).NpcName, mustBeVillager: false);
            if (organizer != null)
                Say(organizer, loc, I18n.Get($"grown_child.portrait.gather.v{Game1.random.Next(1, 3)}"), 2600, gameTick);
        }
    }

    private static void HoldPose(NPC npc)
    {
        if (npc.controller != null)
            npc.controller = null;
        GrownChildNavigationService.Instance.ClearWatch(npc.Name, npc);
        npc.Halt();
        npc.faceDirection(2);
    }

    private void TickCountdown(PortraitSession session, GameLocation loc, Farmer farmer, ulong gameTick)
    {
        var organizerMember = session.Members.FirstOrDefault(m => m.IsChild);
        var organizer = organizerMember != null ? Game1.getCharacterFromName(organizerMember.NpcName, mustBeVillager: false) : null;

        foreach (var member in session.Members)
        {
            var npc = Game1.getCharacterFromName(member.NpcName, mustBeVillager: false);
            if (npc != null && ReferenceEquals(npc.currentLocation, loc))
                HoldPose(npc);
        }
        if (ReferenceEquals(farmer, Game1.player) && Game1.player.CanMove && !Game1.player.UsingTool && !Game1.player.isMoving())
            Game1.player.faceDirection(2);

        if (session.Beat == 0)
        {
            if (organizer != null)
                Say(organizer, loc, I18n.Get("grown_child.portrait.countdown"), 2400, gameTick);
            session.Beat = 1;
            session.NextStepTick = gameTick + BeatTicks + 20UL;
            return;
        }

        if (session.Beat <= 3)
        {
            int count = 4 - session.Beat; // 3, 2, 1
            if (organizer != null)
                Say(organizer, loc, I18n.Get("grown_child.portrait.beat", new { count }), 800, gameTick);
            LivingVisualFxService.PlaySafeSound(loc, count == 1 ? "dwop" : "smallSelect");
            session.Beat++;
            session.NextStepTick = gameTick + BeatTicks;
            return;
        }

        TakePortrait(session, loc, farmer, gameTick);
    }

    private void TakePortrait(PortraitSession session, GameLocation loc, Farmer farmer, ulong gameTick)
    {
        if (!LivingVisualFxService.PlaySafeSound(loc, "cameraNoise"))
            LivingVisualFxService.PlaySafeSound(loc, "shwip");

        var npcNames = session.Members.Select(m => m.NpcName).ToList();

        // Spouse and pets close to the lineup join the shot (no pathing: they simply turn and react)
        Vector2 anchorPx = session.Anchor.ToVector2() * 64f + new Vector2(32f, 32f);
        if (loc.characters != null)
        {
            for (int i = 0; i < loc.characters.Count; i++)
            {
                var c = loc.characters[i];
                if (c == null || c.IsInvisible || npcNames.Contains(c.Name, StringComparer.OrdinalIgnoreCase))
                    continue;
                if (Vector2.Distance(c.Tile, session.Anchor.ToVector2()) > 6.5f)
                    continue;
                bool isPet = c is Pet;
                bool isSpouse = !isPet && Game1.getOnlineFarmers().Any(f => f?.spouse != null && string.Equals(f.spouse, c.Name, StringComparison.OrdinalIgnoreCase));
                if (!isPet && !isSpouse)
                    continue;
                if (npcNames.Count < MaxMembers + 2)
                    npcNames.Add(c.Name);
                int delay = 20 + i * 7;
                var reactor = c;
                LivingVisualFxService.ScheduleAfterTicks(delay, () =>
                {
                    if (!ReferenceEquals(reactor.currentLocation, loc))
                        return;
                    reactor.doEmote(20);
                    if (reactor is Pet pet)
                        LivingVisualFxService.PlaySafeSound(loc, IsDogLike(pet) ? "dog_bark" : "cat");
                });
            }
        }

        var farmerIds = Game1.getOnlineFarmers()
            .Where(f => f != null && ReferenceEquals(f.currentLocation, loc) && Vector2.Distance(f.Tile, session.Anchor.ToVector2()) <= 4.5f)
            .Select(f => f.UniqueMultiplayerID)
            .ToList();
        if (!farmerIds.Contains(farmer.UniqueMultiplayerID))
            farmerIds.Insert(0, farmer.UniqueMultiplayerID);

        var card = new PortraitCardMessage
        {
            LocationName = session.LocationName,
            SeasonIndex = Game1.seasonIndex,
            Year = Game1.year,
            NpcNames = npcNames,
            FarmerIds = farmerIds
        };

        // Flash + card on the host, and on every farmhand through the mod message
        ShowCard(card, flashIfOnMap: true);
        ModEntry.BroadcastModMessage(card, CardMessageType);

        LivingVisualFxService.SpawnBirthdayConfetti(loc, anchorPx + new Vector2(0f, -48f), count: 10);

        // Everyone lights up, one after another
        int idx = 0;
        foreach (var member in session.Members)
        {
            var npc = Game1.getCharacterFromName(member.NpcName, mustBeVillager: false);
            if (npc == null)
                continue;
            int delay = 12 + idx * 9;
            bool hop = member.IsChild;
            LivingVisualFxService.ScheduleAfterTicks(delay, () =>
            {
                if (!ReferenceEquals(npc.currentLocation, loc))
                    return;
                npc.doEmote(20);
                if (hop)
                    npc.jump();
            });
            idx++;
        }

        // A warm closing line from one of the children
        var children = session.Members.Where(m => m.IsChild && m.Profile != null).ToList();
        if (children.Count > 0)
        {
            var speakerMember = children[Game1.random.Next(children.Count)];
            var speaker = Game1.getCharacterFromName(speakerMember.NpcName, mustBeVillager: false);
            if (speaker != null)
            {
                string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(speakerMember.Profile, farmer);
                string line = I18n.Get($"grown_child.portrait.after.v{Game1.random.Next(1, 5)}", new { parentTitle });
                LivingVisualFxService.ScheduleAfterTicks(70, () =>
                {
                    if (ReferenceEquals(speaker.currentLocation, loc))
                        Say(speaker, loc, line, 4200, ModEntry.CurrentTick);
                });
            }
        }

        RecordInAlbum(session, card);

        session.Phase = PortraitPhase.Celebrate;
        session.PhaseStartTick = gameTick;
        session.NextStepTick = gameTick + 150UL;
        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][Portrait] Portrait taken on '{session.LocationName}' (Year {card.Year}, season {card.SeasonIndex}): {string.Join(", ", npcNames)} + {farmerIds.Count} farmer(s).",
            LogLevel.Info);
    }

    private static bool IsDogLike(Pet pet)
    {
        string type = pet.petType?.Value ?? string.Empty;
        return type.IndexOf("dog", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void CancelWithLine(PortraitSession session, GameLocation? loc, ulong gameTick)
    {
        if (!session.IsQa)
            _naturalRetryAfterTime = Utility.ModifyTime(Game1.timeOfDay, 60);
        if (loc != null && session.Phase == PortraitPhase.Gathering)
        {
            var organizerMember = session.Members.FirstOrDefault(m => m.IsChild);
            var organizer = organizerMember != null ? Game1.getCharacterFromName(organizerMember.NpcName, mustBeVillager: false) : null;
            if (organizer != null && ReferenceEquals(organizer.currentLocation, loc))
            {
                organizer.doEmote(28);
                Say(organizer, loc, I18n.Get("grown_child.portrait.cancel"), 3000, gameTick);
            }
        }
        EndSession(releaseMembers: true);
    }

    private void EndSession(bool releaseMembers)
    {
        var session = _session;
        _session = null;
        if (session == null || !releaseMembers)
            return;

        foreach (var member in session.Members)
        {
            var npc = Game1.getCharacterFromName(member.NpcName, mustBeVillager: false);
            if (npc == null)
                continue;
            GrownChildNavigationService.Instance.ClearWatch(npc.Name, npc);
            if (!member.Arrived && npc.controller != null)
            {
                npc.controller = null;
                npc.Halt();
            }
        }
    }

    private static void Say(NPC npc, GameLocation loc, string text, int durationMs, ulong gameTick)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, text, durationMs);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, durationMs, isPrioritySpeech: true);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Album (save-safe: plain strings in each participating child's JSON profile)
    // Entry format: "year|seasonIndex|npc1,npc2,...|farmerId1,farmerId2"
    // ─────────────────────────────────────────────────────────────────────────

    private static void RecordInAlbum(PortraitSession session, PortraitCardMessage card)
    {
        string entry = $"{card.Year}|{card.SeasonIndex}|{string.Join(",", card.NpcNames)}|{string.Join(",", card.FarmerIds)}";
        foreach (var member in session.Members.Where(m => m.IsChild && m.Profile != null))
        {
            var profile = member.Profile!;
            profile.FamilyPortraitAlbum ??= new List<string>();
            profile.FamilyPortraitAlbum.RemoveAll(e => e.StartsWith($"{card.Year}|{card.SeasonIndex}|", StringComparison.Ordinal));
            profile.FamilyPortraitAlbum.Add(entry);
            while (profile.FamilyPortraitAlbum.Count > AlbumCap)
                profile.FamilyPortraitAlbum.RemoveAt(0);
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        }
    }

    private static bool HasPortraitForSeason(int year, int seasonIndex)
    {
        string prefix = $"{year}|{seasonIndex}|";
        return GrownChildRegistryService.Instance.GetAllProfiles()
            .Any(p => p?.FamilyPortraitAlbum != null && p.FamilyPortraitAlbum.Any(e => e.StartsWith(prefix, StringComparison.Ordinal)));
    }

    private static bool HasAnyPortrait()
        => GrownChildRegistryService.Instance.GetAllProfiles().Any(p => p?.FamilyPortraitAlbum != null && p.FamilyPortraitAlbum.Count > 0);

    private static List<PortraitCardMessage> ReadAlbum()
    {
        var byKey = new SortedDictionary<int, PortraitCardMessage>();
        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile?.FamilyPortraitAlbum == null)
                continue;
            foreach (string raw in profile.FamilyPortraitAlbum)
            {
                string[] parts = (raw ?? string.Empty).Split('|');
                if (parts.Length < 3 || !int.TryParse(parts[0], out int year) || !int.TryParse(parts[1], out int season))
                    continue;
                int key = year * 4 + Math.Clamp(season, 0, 3);
                if (byKey.ContainsKey(key))
                    continue;
                var msg = new PortraitCardMessage
                {
                    Year = year,
                    SeasonIndex = Math.Clamp(season, 0, 3),
                    NpcNames = parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries).ToList()
                };
                if (parts.Length >= 4)
                {
                    foreach (string id in parts[3].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (long.TryParse(id, out long fid))
                            msg.FarmerIds.Add(fid);
                    }
                }
                byKey[key] = msg;
            }
        }
        return byKey.Values.ToList();
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Card (local UI, every client)
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>Co-op: a farmhand received the host's portrait (flash if standing on that map, then show the card).</summary>
    public void OnRemoteCard(PortraitCardMessage? msg)
    {
        if (msg == null || Context.IsMainPlayer)
            return;
        ShowCard(msg, flashIfOnMap: true);
    }

    private void ShowCard(PortraitCardMessage msg, bool flashIfOnMap)
    {
        if (ModEntry.Config?.QuietPhotoMode == true)
            return;
        if (flashIfOnMap && Game1.currentLocation != null
            && string.Equals(Game1.currentLocation.NameOrUniqueName, msg.LocationName, StringComparison.OrdinalIgnoreCase))
        {
            Game1.flashAlpha = 1f;
        }
        HideCard();

        // Resolve who appears once (live sprites; anyone no longer loaded is simply skipped)
        var npcs = new List<NPC>();
        foreach (string name in msg.NpcNames ?? new List<string>())
        {
            var npc = Game1.getCharacterFromName(name, mustBeVillager: false);
            if (npc?.Sprite?.Texture != null && !npcs.Contains(npc))
                npcs.Add(npc);
        }
        var farmers = new List<Farmer>();
        foreach (long id in msg.FarmerIds ?? new List<long>())
        {
            var f = Game1.GetPlayer(id, onlyOnline: false);
            if (f?.FarmerRenderer != null && !farmers.Contains(f))
                farmers.Add(f);
        }
        if (npcs.Count == 0 && farmers.Count == 0)
            return;

        // Parents in the middle, the family around them
        int half = (npcs.Count + 1) / 2;
        for (int i = 0; i < half; i++)
            _cardLineup.Add(npcs[i]);
        _cardLineup.AddRange(farmers);
        for (int i = half; i < npcs.Count; i++)
            _cardLineup.Add(npcs[i]);

        _cardTitle = I18n.Get("grown_child.portrait.card_title");
        _cardCaption = I18n.Get("grown_child.portrait.card_caption", new
        {
            season = Utility.getSeasonNameFromNumber(Math.Clamp(msg.SeasonIndex, 0, 3)),
            year = msg.Year
        });
        _card = msg;
        _cardStartTick = ModEntry.CurrentTick + 30UL; // appears just after the flash fades
    }

    public void DrawHud(SpriteBatch b)
    {
        var card = _card;
        if (card == null || !Context.IsWorldReady || b == null)
            return;
        ulong now = ModEntry.CurrentTick;
        if (now < _cardStartTick)
            return;
        ulong elapsed = now - _cardStartTick;
        if (elapsed > CardDurationTicks)
            return;

        float alpha = 1f;
        if (elapsed < CardFadeTicks)
            alpha = elapsed / (float)CardFadeTicks;
        else if (elapsed > CardDurationTicks - CardFadeTicks)
            alpha = (CardDurationTicks - elapsed) / (float)CardFadeTicks;
        alpha = Math.Clamp(alpha, 0f, 1f);

        try
        {
            DrawCard(b, card.SeasonIndex, _cardLineup, _cardTitle, _cardCaption, alpha);
        }
        catch (Exception ex)
        {
            HideCard();
            ModEntry.ModMonitor?.Log($"[GrownChildren][Portrait] Card hidden after a draw error: {ex.Message}", LogLevel.Trace);
        }
    }

    private static void DrawCard(SpriteBatch b, int seasonIndex, List<object> lineup, string title, string caption, float alpha)
    {
        const int slotW = 60;
        int count = Math.Max(1, lineup.Count);
        int w = Math.Max(440, count * slotW + 96);
        int h = 272;
        int x = (Game1.uiViewport.Width - w) / 2;
        int y = Math.Max(24, Game1.uiViewport.Height / 10);

        IClickableMenu.drawTextureBox(b, Game1.mouseCursors, new Rectangle(384, 373, 18, 18), x, y, w, h, Color.White * alpha, 4f, drawShadow: true);

        // The "photo": a soft seasonal sky over a strip of ground
        var photo = new Rectangle(x + 28, y + 64, w - 56, h - 120);
        b.Draw(Game1.staminaRect, photo, SeasonSkyTint(seasonIndex) * alpha);
        var ground = new Rectangle(photo.X, photo.Bottom - 26, photo.Width, 26);
        b.Draw(Game1.staminaRect, ground, SeasonGroundTint(seasonIndex) * alpha);

        Vector2 titleSize = Game1.dialogueFont.MeasureString(title);
        Utility.drawTextWithShadow(b, title, Game1.dialogueFont, new Vector2(x + (w - titleSize.X) / 2f, y + 18), Game1.textColor * alpha);

        int baseY = photo.Bottom - 10;
        int startX = photo.X + (photo.Width - lineup.Count * slotW) / 2;
        for (int i = 0; i < lineup.Count; i++)
        {
            int cx = startX + i * slotW + slotW / 2;
            if (lineup[i] is NPC npc && npc.Sprite?.Texture != null)
            {
                int sw = Math.Max(16, npc.Sprite.SpriteWidth);
                int sh = Math.Max(16, npc.Sprite.SpriteHeight);
                float scale = npc is Pet ? 2f : 3f;
                var src = new Rectangle(0, 0, sw, sh);
                b.Draw(npc.Sprite.Texture, new Vector2(cx - sw * scale / 2f, baseY - sh * scale), src, Color.White * alpha, 0f, Vector2.Zero, scale, SpriteEffects.None, 1f);
            }
            else if (lineup[i] is Farmer f)
            {
                f.FarmerRenderer.draw(
                    b,
                    new FarmerSprite.AnimationFrame(0, 0, secondaryArm: false, flip: false),
                    0,
                    new Rectangle(0, 0, 16, 32),
                    new Vector2(cx - 24f, baseY - 96f),
                    Vector2.Zero,
                    0.8f,
                    Color.White * alpha,
                    0f,
                    0.75f,   // FarmerRenderer multiplies by 4: 3x, same scale as the NPCs
                    f);
            }
        }

        Vector2 capSize = Game1.smallFont.MeasureString(caption);
        Utility.drawTextWithShadow(b, caption, Game1.smallFont, new Vector2(x + (w - capSize.X) / 2f, photo.Bottom + 14), Game1.textColor * alpha);
    }

    private static Color SeasonSkyTint(int seasonIndex) => seasonIndex switch
    {
        0 => new Color(214, 236, 205),
        1 => new Color(252, 232, 178),
        2 => new Color(246, 207, 160),
        _ => new Color(214, 228, 244)
    };

    private static Color SeasonGroundTint(int seasonIndex) => seasonIndex switch
    {
        0 => new Color(126, 178, 96),
        1 => new Color(150, 176, 74),
        2 => new Color(178, 120, 66),
        _ => new Color(236, 240, 248)
    };

    // ─────────────────────────────────────────────────────────────────────────
    // QA
    // ─────────────────────────────────────────────────────────────────────────

    public bool HandleQaCommand(string[] args, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first.";
            return false;
        }

        string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "now";
        switch (sub)
        {
            case "now":
            {
                if (!Context.IsMainPlayer)
                {
                    report = "Only the host can start the family portrait.";
                    return false;
                }
                if (!IsPortraitEnabled())
                {
                    report = "Disabled: needs EnableMod + EnableGrownChildren and Quiet/Photo Mode OFF.";
                    return false;
                }
                if (_session != null)
                {
                    report = "A family portrait is already in progress.";
                    return false;
                }
                return TryStartSession(Game1.player, isQa: true, ModEntry.CurrentTick, out report);
            }

            case "album":
            {
                var album = ReadAlbum();
                if (album.Count == 0)
                {
                    report = "The family album is empty (portraits happen on day 28 of each season, 16:00-18:50, outdoors, no rain).";
                    return true;
                }
                report = $"Family album ({album.Count}): " + string.Join(" | ", album.Select(a =>
                    $"{Utility.getSeasonNameFromNumber(a.SeasonIndex)} Y{a.Year}: {string.Join(", ", a.NpcNames)}"));
                return true;
            }

            case "show":
            {
                var album = ReadAlbum();
                if (album.Count == 0)
                {
                    report = "No portrait to show yet. Try: vb_gc_portrait now";
                    return false;
                }
                ShowCard(album[^1], flashIfOnMap: false);
                report = $"Showing the latest portrait ({Utility.getSeasonNameFromNumber(album[^1].SeasonIndex)} Y{album[^1].Year}).";
                return true;
            }

            case "cancel":
                EndSession(releaseMembers: true);
                _card = null;
                report = "Family portrait cancelled.";
                return true;

            default:
                report = "Usage: vb_gc_portrait [now|album|show|cancel]";
                return false;
        }
    }
}
