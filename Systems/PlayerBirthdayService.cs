namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buffs;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

/// <summary>
/// Standalone (and Happy Birthday mod aware) celebration system for the farmer's birthday:
/// - Ambient birthday pass-by greetings across Pelican Town, SVE, and custom villages
/// - Surprise villager "Wait!" physical walk-up with personality-themed birthday gift
/// - Spouse birthday morning confetti, guaranteed Birthday Cake, and Surprise Birthday Picnic
/// </summary>
public sealed class PlayerBirthdayService
{
    public static PlayerBirthdayService Instance { get; } = new();

    private const float ApproachScanRadiusTiles = 9.0f;
    private const ulong ApproachCooldownTicks = 2100UL; // 35s between NPC birthday approaches per farmer

    private sealed class ActiveBirthdayWalk
    {
        public string NpcName { get; set; } = string.Empty;
        public long FarmerId { get; set; }
        public string LocationName { get; set; } = string.Empty;
        public ulong TimeoutTick { get; set; }
        public NpcJob ScratchJob { get; set; } = new();
    }

    private IModHelper? _helper;
    private bool _happyBirthdayChecked;
    private object? _happyBirthdayApiOrMod;

    private long? _simulatedBirthdayFarmerId;
    private readonly HashSet<string> _giftedPairsToday = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<long> _spousePicnicOfferedToday = new();
    private readonly Dictionary<long, ulong> _farmerNextApproachTick = new();
    private readonly Dictionary<string, ActiveBirthdayWalk> _activeWalks = new(StringComparer.OrdinalIgnoreCase);

    public void Initialize(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _happyBirthdayChecked = false;
        _happyBirthdayApiOrMod = null;
    }

    public void ResetDaily()
    {
        AbortActiveWalksAndResume();
        _giftedPairsToday.Clear();
        _spousePicnicOfferedToday.Clear();
        _farmerNextApproachTick.Clear();
    }

    public void ResetAll()
    {
        ResetDaily();
        _simulatedBirthdayFarmerId = null;
    }

    public void CancelIfDisabled(Config.ActionsConfig? cfg)
    {
        if (cfg != null && (!cfg.EnableMod || !cfg.EnablePlayerBirthdayCelebrations))
        {
            AbortActiveWalksAndResume();
        }
    }

    public bool IsNpcApproachingForBirthday(string? npcName)
        => !string.IsNullOrWhiteSpace(npcName) && _activeWalks.ContainsKey(npcName);

    public void AnnounceBirthdayMorningIfToday()
    {
        if (!Context.IsWorldReady || Game1.player == null) return;
        if (!IsPlayerBirthdayToday(Game1.player)) return;

        string pName = Game1.player.displayName ?? Game1.player.Name ?? "Farmer";
        string msg = I18n.Get("birthday.morning_banner", new { playerName = pName });
        Game1.addHUDMessage(new HudNotice(msg, HUDMessage.achievement_type));
    }

    public string GetBirthdayDiagnostics(Farmer? farmer)
    {
        bool isToday = farmer != null && IsPlayerBirthdayToday(farmer);
        string cfgSeason = ModEntry.Config?.PlayerBirthdaySeason ?? "spring";
        int cfgDay = ModEntry.Config?.PlayerBirthdayDay ?? 0;
        bool externalDetected = farmer != null && TryCheckExternalHappyBirthdayMod(farmer);
        bool modInstalled = _helper?.ModRegistry.IsLoaded("Omegasis.HappyBirthday") == true;

        return $"BirthdayToday={isToday} | CurrentDate={Game1.currentSeason} {Game1.dayOfMonth} | Config={cfgSeason} {cfgDay} | HappyBirthdayModInstalled={modInstalled} (ActiveToday={externalDetected}) | Simulated={_simulatedBirthdayFarmerId.HasValue}";
    }

    private void AbortActiveWalksAndResume()
    {
        foreach (var walk in _activeWalks.Values.ToList())
        {
            var npc = Game1.getCharacterFromName(walk.NpcName);
            if (npc != null)
            {
                npc.controller = null;
                npc.Halt();
                npc.farmerPassesThrough = false;
                NpcScheduleResumeService.Instance.QueueResumeAfterDialogue(npc, 15UL);
            }
        }
        _activeWalks.Clear();
    }

    public bool IsPlayerBirthdayToday(Farmer? farmer)
    {
        if (farmer == null || !Context.IsWorldReady)
            return false;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.EnablePlayerBirthdayCelebrations == false)
            return false;

        if (_simulatedBirthdayFarmerId.HasValue && _simulatedBirthdayFarmerId.Value == farmer.UniqueMultiplayerID)
            return true;

        if (farmer.UniqueMultiplayerID == Game1.MasterPlayer?.UniqueMultiplayerID)
        {
            int cfgDay = ModEntry.Config?.PlayerBirthdayDay ?? 0;
            string cfgSeason = ModEntry.Config?.PlayerBirthdaySeason ?? "spring";

            if (cfgDay >= 1 && cfgDay <= 28 && !string.IsNullOrWhiteSpace(cfgSeason) && !cfgSeason.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                return Game1.dayOfMonth == cfgDay
                    && string.Equals(Game1.currentSeason, cfgSeason.Trim(), StringComparison.OrdinalIgnoreCase);
            }
        }

        return TryCheckExternalHappyBirthdayMod(farmer);
    }

    private bool TryCheckExternalHappyBirthdayMod(Farmer farmer)
    {
        try
        {
            if (_helper == null) return false;
            if (!_happyBirthdayChecked)
            {
                _happyBirthdayChecked = true;
                if (_helper.ModRegistry.IsLoaded("Omegasis.HappyBirthday"))
                {
                    _happyBirthdayApiOrMod = _helper.ModRegistry.GetApi("Omegasis.HappyBirthday");
                }
            }

            if (_happyBirthdayApiOrMod != null)
            {
                var apiType = _happyBirthdayApiOrMod.GetType();
                MethodInfo? isBday = apiType.GetMethod("IsBirthday", BindingFlags.Public | BindingFlags.Instance)
                    ?? apiType.GetMethod("IsPlayerBirthday", BindingFlags.Public | BindingFlags.Instance);
                if (isBday != null && isBday.GetParameters().Length == 0 && farmer == Game1.player)
                {
                    if (isBday.Invoke(_happyBirthdayApiOrMod, null) is bool b && b) return true;
                }
            }
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        return false;
    }

    public string GetRandomBirthdayPassByGreeting(Farmer farmer, out int emote, NPC? speaker = null)
    {
        emote = Game1.random.NextDouble() < 0.65 ? 20 : 32;
        int variant = Game1.random.Next(1, 9);
        string pName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(speaker, farmer);
        return I18n.Get($"birthday.passby.v{variant}", new { playerName = pName });
    }

    public bool TryTestBirthday(out string report)
    {
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "You must be in-game to run vb_test_birthday.";
            return false;
        }
        if (!Context.IsMainPlayer)
        {
            report = "vb_test_birthday can only be run by the host player in multiplayer.";
            return false;
        }

        _simulatedBirthdayFarmerId = Game1.player.UniqueMultiplayerID;
        _giftedPairsToday.Clear();
        _spousePicnicOfferedToday.Clear();
        _farmerNextApproachTick.Remove(Game1.player.UniqueMultiplayerID);

        var loc = Game1.player.currentLocation;
        if (loc != null)
        {
            LivingVisualFxService.SpawnBirthdayConfetti(loc, Game1.player.Position, 16);
            LivingVisualFxService.PlaySafeSound(loc, "getNewSpecialItem");
        }

        string hudMsg = I18n.Get("birthday.test_activated", new { playerName = Game1.player.displayName ?? Game1.player.Name });
        Game1.addHUDMessage(new HudNotice(hudMsg, HUDMessage.newQuest_type));

        // Si está casado y el cónyuge está cerca, también ofrecer la sorpresa o saludarlo
        if (!string.IsNullOrWhiteSpace(Game1.player.spouse))
        {
            var spouse = Game1.getCharacterFromName(Game1.player.spouse);
            if (spouse != null && spouse.currentLocation == Game1.player.currentLocation)
            {
                OfferSpouseBirthdaySurprisePicnic(spouse, Game1.player);
            }
        }

        report = $"Simulated birthday activated for {Game1.player.Name}! Walk near NPCs (4+ hearts) or interact with your spouse.";
        return true;
    }

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer) return;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.EnablePlayerBirthdayCelebrations == false)
        {
            if (_activeWalks.Count > 0) AbortActiveWalksAndResume();
            return;
        }

        if (Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday || Game1.eventUp)
        {
            if (_activeWalks.Count > 0) AbortActiveWalksAndResume();
            return;
        }

        AdvanceActiveWalks(gameTick);

        if (gameTick % 60 != 0) return;

        foreach (var farmer in Game1.getOnlineFarmers())
        {
            if (farmer == null || farmer.currentLocation == null || Air.Flight.FlightHost.IsFlying(farmer)) continue;
            if (!IsPlayerBirthdayToday(farmer)) continue;

            if (_farmerNextApproachTick.TryGetValue(farmer.UniqueMultiplayerID, out ulong nextAllowed) && gameTick < nextAllowed)
                continue;

            if (_activeWalks.Values.Any(w => w.FarmerId == farmer.UniqueMultiplayerID))
                continue;

            int chance = Math.Clamp(ModEntry.Config?.BirthdayGiftApproachChancePercent ?? 45, 0, 100);
            if (chance <= 0) continue;

            NPC? candidate = FindEligibleBirthdayGifter(farmer);
            if (candidate == null) continue;

            if (Game1.random.Next(100) >= chance)
            {
                _farmerNextApproachTick[farmer.UniqueMultiplayerID] = gameTick + 600UL;
                continue;
            }

            StartSurpriseBirthdayApproach(candidate, farmer, gameTick);
            _farmerNextApproachTick[farmer.UniqueMultiplayerID] = gameTick + ApproachCooldownTicks;
        }
    }

    private NPC? FindEligibleBirthdayGifter(Farmer farmer)
    {
        var loc = farmer.currentLocation;
        if (loc?.characters == null || loc.currentEvent != null) return null;
        // v9.5.0 (S-06): Umbra maps stay silent until Eternal Dawn
        if (UmbraPreDawnGate.IsSuppressedLocation(loc)) return null;

        float maxSq = ApproachScanRadiusTiles * ApproachScanRadiusTiles;
        NPC? best = null;
        float bestSq = float.MaxValue;

        foreach (NPC npc in loc.characters)
        {
            if (npc == null || !npc.IsVillager || npc.isSleeping.Value || npc.IsInvisible) continue;
            if (string.IsNullOrWhiteSpace(npc.Name)) continue;
            if (_activeWalks.ContainsKey(npc.Name)) continue;
            if (UmbraPreDawnGate.IsSuppressedNpc(npc)) continue;

            string pairKey = $"{farmer.UniqueMultiplayerID}|{npc.Name}";
            if (_giftedPairsToday.Contains(pairKey)) continue;

            if (farmer.getFriendshipHeartLevelForNPC(npc.Name) < 4) continue;
            if (ShopDutyDetector.IsShopkeeperOnDuty(npc, loc)) continue;
            if (AmbientTownBanterService.Instance.IsNpcInActiveBanter(npc.Name)) continue;
            if (LivingTownVignetteService.Instance.IsNpcInActiveVignette(npc.Name)) continue;
            if (LivingEventManager.Instance.IsNpcWalkingInApproach(npc.Name)) continue;
            if (MissingMuseumGiftService.Instance.IsNpcWalkingForMuseumGift(npc.Name)) continue;
            if (LivingTownPerformancesService.Instance.IsNpcPerforming(npc.Name)) continue;
            if (NpcOutingInvitationService.Instance.HasActiveOutingForNpc(npc.Name)) continue;
            if (ValleyGossipService.Instance.IsNpcInActiveGossip(npc.Name)) continue;
            if (SharedHouseholdService.Instance.IsNpcInActiveHouseholdChat(npc.Name)) continue;
            if (NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(npc.Name, out bool isManaged) || isManaged) continue;
            if (NpcActionExecutor.Instance.IsSpouseInHomeRoutine(npc.Name)) continue;

            float dSq = Vector2.DistanceSquared(farmer.Tile, npc.Tile);
            if (dSq <= maxSq && dSq >= 2.25f && dSq < bestSq)
            {
                bestSq = dSq;
                best = npc;
            }
        }

        return best;
    }

    private void StartSurpriseBirthdayApproach(NPC npc, Farmer farmer, ulong gameTick)
    {
        _giftedPairsToday.Add($"{farmer.UniqueMultiplayerID}|{npc.Name}");
        NpcScheduleResumeService.Instance.CancelForNpc(npc.Name);

        npc.controller = null;
        npc.Halt();
        npc.farmerPassesThrough = true;
        npc.faceGeneralDirection(farmer.Position);
        npc.doEmote(16); // '!'

        string pName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, farmer);
        int waitVar = Game1.random.Next(1, 4);
        string waitText = I18n.Get($"birthday.wait.v{waitVar}", new { playerName = pName, npcName = npc.displayName });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, waitText, 3000);
        BubbleBreathingDirector.Instance.RecordSpeech(npc.currentLocation, npc, gameTick, 3000, isPrioritySpeech: true);

        _activeWalks[npc.Name] = new ActiveBirthdayWalk
        {
            NpcName = npc.Name,
            FarmerId = farmer.UniqueMultiplayerID,
            LocationName = npc.currentLocation.NameOrUniqueName,
            TimeoutTick = gameTick + 360UL, // 6s watchdog
            ScratchJob = new NpcJob
            {
                NpcName = npc.Name,
                Kind = JobKind.ComeHere,
                FarmerId = farmer.UniqueMultiplayerID,
                FarmerName = farmer.Name ?? "Farmer",
                CreatedTick = unchecked((int)gameTick)
            }
        };
    }

    private void AdvanceActiveWalks(ulong gameTick)
    {
        foreach (var kv in _activeWalks.ToList())
        {
            var walk = kv.Value;
            var npc = Game1.getCharacterFromName(walk.NpcName);
            var farmer = Game1.GetPlayer(walk.FarmerId, onlyOnline: true);

            // whoever has taken off is not there any more, though their place on the map is kept
            if (npc == null || farmer == null || npc.currentLocation == null || farmer.currentLocation == null || Air.Flight.FlightHost.IsFlying(farmer)
                || npc.currentLocation != farmer.currentLocation
                || !string.Equals(npc.currentLocation.NameOrUniqueName, walk.LocationName, StringComparison.OrdinalIgnoreCase))
            {
                if (npc != null)
                {
                    npc.controller = null;
                    npc.Halt();
                    npc.farmerPassesThrough = false;
                    NpcScheduleResumeService.Instance.QueueResumeAfterDialogue(npc, 15UL);
                }
                _activeWalks.Remove(kv.Key);
                continue;
            }

            if (npc.currentLocation.currentEvent != null)
            {
                npc.controller = null;
                npc.Halt();
                npc.farmerPassesThrough = false;
                NpcScheduleResumeService.Instance.QueueResumeAfterDialogue(npc, 20UL);
                _activeWalks.Remove(kv.Key);
                continue;
            }

            float dist = Vector2.Distance(npc.Tile, farmer.Tile);
            if (dist <= 2.3f)
            {
                npc.controller = null;
                npc.Halt();
                DeliverBirthdayGiftAndGreeting(npc, farmer);
                _activeWalks.Remove(kv.Key);
                continue;
            }

            if (gameTick >= walk.TimeoutTick)
            {
                npc.controller = null;
                npc.Halt();
                if (dist <= 4.5f)
                {
                    DeliverBirthdayGiftAndGreeting(npc, farmer);
                }
                else
                {
                    npc.farmerPassesThrough = false;
                    NpcScheduleResumeService.Instance.QueueResumeAfterDialogue(npc, 15UL);
                }
                _activeWalks.Remove(kv.Key);
                continue;
            }

            if (gameTick % 10 == 0)
            {
                Point standTile = NpcActionExecutor.GetAdjacentWalkableTile(npc.currentLocation, farmer.TilePoint, npc.TilePoint, npc);
                NpcActionExecutor.MoveTowardsInternal(walk.ScratchJob, npc, npc.currentLocation, standTile, gameTick);
            }
        }
    }

    private static void DeliverBirthdayGiftAndGreeting(NPC npc, Farmer farmer)
    {
        npc.faceGeneralDirection(farmer.Position);
        npc.doEmote(20); // Heart

        var loc = npc.currentLocation;
        LivingVisualFxService.SpawnBirthdayConfetti(loc, (npc.Position + farmer.Position) / 2f, 12);
        if (!LivingVisualFxService.PlaySafeSound(loc, "getNewSpecialItem"))
            LivingVisualFxService.PlaySafeSound(loc, "coin");

        string giftQid = ResolveBirthdayGiftQid(npc, farmer);
        var giftItem = SafeItemResolver.TryCreateValidItem(giftQid) ?? ItemRegistry.Create("(O)221", 1);
        string giftDisplay = giftItem?.DisplayName ?? "Pink Cake";

        if (giftItem != null)
        {
            if (farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
                NpcActionExecutor.GiveItemToFarmerDirectly(farmer, giftItem);
            else
                ModEntry.MultiplayerSync?.SendSpouseGift(farmer.UniqueMultiplayerID, giftItem.QualifiedItemId, giftItem.Stack, npc.Name);
        }

        try { farmer.changeFriendship(25, npc); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        ValleyGossipService.Instance.RecordRumor(farmer, "birthday", "", "");

        string lower = npc.Name.ToLowerInvariant();
        string lineKey = lower is "abigail" or "penny" or "gus" or "clint" or "willy" or "haley" or "sebastian" or "sophia"
            ? $"birthday.gift.dialogue.{lower}"
            : $"birthday.gift.dialogue.generic.v{Game1.random.Next(1, 4)}";

        string pName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, farmer);
        string text = I18n.Get(lineKey, new { playerName = pName, npcName = npc.displayName, itemName = giftDisplay });

        if (farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
        {
            try
            {
                if (npc.Portrait != null && !Game1.eventUp)
                {
                    string emotionTag = npc.Portrait.Height >= 128 ? "$h" : "$0";
                    LivingEvents.PortraitDialogueHelper.ShowPortraitDialogue(npc, text, emotionTag);
                }
                else
                {
                    ModEntry.ConversationBridge.ShowCompanionBubble(npc, text, 5000);
                }
            }
            catch
            {
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, text, 5000);
            }
        }
        else
        {
            ModEntry.ConversationBridge.ShowCompanionBubble(npc, text, 5000);
            ModEntry.MultiplayerSync?.SendPrivateNotice(farmer.UniqueMultiplayerID, $"{npc.displayName}: {text}", isError: false, hudType: HUDMessage.achievement_type);
        }

        NpcScheduleResumeService.Instance.QueueResumeAfterDialogue(npc);
    }

    private static string ResolveBirthdayGiftQid(NPC npc, Farmer farmer)
    {
        int hearts = farmer.getFriendshipHeartLevelForNPC(npc.Name);
        return npc.Name.ToLowerInvariant() switch
        {
            "abigail" => hearts >= 8 ? "(O)220" : "(O)66", // Chocolate Cake / Amethyst
            "penny" => Game1.random.NextDouble() < 0.5 ? "(O)199" : "(O)376", // Parsnip Soup / Poppy
            "gus" => "(O)221", // Pink Cake
            "clint" => Game1.random.NextDouble() < 0.5 ? "(O)335" : "(O)535", // Iron Bar / Geode
            "willy" => Game1.random.NextDouble() < 0.5 ? "(O)219" : "(O)155", // Trout Soup / Super Cucumber
            "haley" => "(O)421", // Sunflower
            "sebastian" => Game1.random.NextDouble() < 0.5 ? "(O)82" : "(O)395", // Fire Quartz / Coffee
            "sophia" => "(O)595", // Fairy Rose
            _ => hearts >= 8 ? "(O)72" : (Game1.random.NextDouble() < 0.5 ? "(O)221" : "(O)395")
        };
    }

    public bool OfferSpouseBirthdaySurprisePicnic(NPC spouse, Farmer owner)
    {
        if (spouse == null || owner == null) return false;
        if (_spousePicnicOfferedToday.Contains(owner.UniqueMultiplayerID)) return false;
        _spousePicnicOfferedToday.Add(owner.UniqueMultiplayerID);

        if (owner.UniqueMultiplayerID != Game1.player?.UniqueMultiplayerID)
        {
            string spouseGift = Game1.random.NextDouble() < 0.5 ? "(O)221" : "(O)72";
            ModEntry.MultiplayerSync?.SendSpouseGift(owner.UniqueMultiplayerID, spouseGift, 1, spouse.Name);
            ModEntry.MultiplayerSync?.SendLivingEventBuff(owner.UniqueMultiplayerID, "firefly_luck");
            return true;
        }

        var loc = Game1.currentLocation ?? spouse.currentLocation;
        if (loc == null) return false;

        string pName = owner.displayName ?? owner.Name ?? "Farmer";
        string promptText = I18n.Get("birthday.spouse.picnic_prompt", new { playerName = pName, npcName = spouse.displayName });

        var choices = new Response[]
        {
            new("celebrate", I18n.Get("birthday.spouse.picnic_opt_accept")),
            new("later", I18n.Get("birthday.spouse.picnic_opt_later"))
        };

        Clouds.CloudWheel.Ask(spouse, promptText, choices, delegate (Farmer who, string answer)
        {
            if (answer != "celebrate")
            {
                string laterTxt = I18n.Get("birthday.spouse.picnic_later", new { playerName = pName });
                ModEntry.ConversationBridge.ShowCompanionBubble(spouse, laterTxt, 3800);
                return;
            }

            PlaySpouseBirthdayCelebrationFinale(spouse, who ?? owner);
        }, spouse);

        return true;
    }

    private static void PlaySpouseBirthdayCelebrationFinale(NPC spouse, Farmer owner)
    {
        var loc = spouse.currentLocation ?? owner.currentLocation;
        if (loc != null)
        {
            LivingVisualFxService.SpawnBirthdayConfetti(loc, (spouse.Position + owner.Position) / 2f, 20);
            LivingVisualFxService.SpawnPetalShower(loc, spouse.Position, greenLeaves: false);
            LivingVisualFxService.PlaySafeSound(loc, "getNewSpecialItem");
            try
            {
                if (Game1.soundBank != null && Game1.soundBank.Exists("musicboxsong"))
                    Game1.changeMusicTrack("musicboxsong");
                else if (Game1.soundBank != null && Game1.soundBank.Exists("jaunty"))
                    Game1.changeMusicTrack("jaunty");
            }
            catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }

        spouse.doEmote(20);
        owner.Stamina = owner.MaxStamina;
        owner.health = owner.maxHealth;
        try { owner.changeFriendship(75, spouse); } catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        // Buff alegre de cumpleaños (+1 Velocidad / +1 Suerte)
        try
        {
            var birthdayBuff = new Buff(
                id: "ValleyBuddies_BirthdayJoy",
                displayName: I18n.Get("birthday.buff.name"),
                iconTexture: Game1.buffsIcons,
                iconSheetIndex: 4,
                duration: 180000,
                effects: new BuffEffects { Speed = { 1 }, LuckLevel = { 1 } }
            );
            owner.applyBuff(birthdayBuff);
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        // Regalo especial del cónyuge (Vino calidad Oro o Diamante)
        string specialQid = Game1.random.NextDouble() < 0.5 ? "(O)348" : "(O)72";
        var gift = SafeItemResolver.TryCreateValidItem(specialQid);
        if (gift != null)
        {
            if (specialQid == "(O)348") gift.Quality = 2; // Gold
            NpcActionExecutor.GiveItemToFarmerDirectly(owner, gift);
        }

        string pName = owner.displayName ?? owner.Name ?? "Farmer";
        int toastVar = Game1.random.Next(1, 4);
        string toast = I18n.Get($"birthday.spouse.picnic.v{toastVar}", new { playerName = pName, npcName = spouse.displayName });

        try
        {
            if (spouse.Portrait != null)
            {
                PostDialogueInviteMonitor.SuppressCurrentInteraction(spouse.Name);
                spouse.CurrentDialogue ??= new Stack<Dialogue>();
                spouse.CurrentDialogue.Push(new Dialogue(spouse, null, $"{toast}$l"));
                Game1.drawDialogue(spouse);
            }
            else
            {
                ModEntry.ConversationBridge.ShowCompanionBubble(spouse, toast, 6000);
            }
        }
        catch
        {
            ModEntry.ConversationBridge.ShowCompanionBubble(spouse, toast, 6000);
        }
    }
}
