using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems;

namespace ValleyBuddies.Multiplayer;

public sealed class ExecuteNpcActionDto
{
    public long OwnerPlayerId { get; set; }
    public string NpcName { get; set; } = string.Empty;
    public string ActionName { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public string LocationName { get; set; } = string.Empty;
    public int PlayerTileX { get; set; }
    public int PlayerTileY { get; set; }
}

public sealed class SyncCompanionBuffDto
{
    public string NpcName { get; set; } = string.Empty;
    public bool Apply { get; set; }
}

public sealed class SyncTextAboveHeadDto
{
    public string NpcName { get; set; } = string.Empty;
    public string LocationName { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public int DurationMs { get; set; } = 3500;
    /// <summary>v13.0.0 Where the words came from, so that everybody reads them in their own language.</summary>
    public Utilities.LineSeed? Line { get; set; }
}

public sealed class SyncDynamicMailDto
{
    public Dictionary<string, string> Entries { get; set; } = new();
    public Dictionary<string, Utilities.LineSeed>? Lines { get; set; }
}

public sealed class QueueMailForTomorrowDto
{
    public string MailId { get; set; } = string.Empty;
}

public sealed class OfflineInviteRequestMessage
{
    public string NpcName { get; set; } = string.Empty;
    public long RequesterFarmerId { get; set; }
}

public sealed class OfflineInviteResultMessage
{
    public string NpcName { get; set; } = string.Empty;
    public long RequesterFarmerId { get; set; }
    public bool Accepted { get; set; }
    public bool Success { get => Accepted; set => Accepted = value; }
    public string? RejectionReasonKey { get; set; }
    public string? ReasonKey { get => RejectionReasonKey; set => RejectionReasonKey = value; }
    public long OwnerFarmerId { get; set; }
    public string? CurrentOwnerName { get; set; }
    public string? OwnerFarmerName { get => CurrentOwnerName; set => CurrentOwnerName = value; }
}

public sealed class NightActionRequestMessage
{
    public string NpcName { get; set; } = string.Empty;
    public long RequesterFarmerId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? LocationName { get; set; }
}

public sealed class NightStateSyncMessage
{
    public string NpcName { get; set; } = string.Empty;
    public long OwnerFarmerId { get; set; }
    public string LocationName { get; set; } = string.Empty;
    public int NightState { get; set; }
    public int EveningResolution { get; set; }
    public bool IsRestingInPlace { get; set; }
    public bool IsSettledInsideHouseForNight { get; set; }
    public bool IsSleepingInBed { get; set; }
    public Vector2? TargetBedPosition { get; set; }
    public int BedTileX { get; set; }
    public int BedTileY { get; set; }
    public Vector2? FrozenHousePosition { get; set; }
    public bool HasActiveTempCamp { get; set; }
    public bool IsFishingTogether { get; set; }
    public int FishingWaterTileX { get; set; }
    public int FishingWaterTileY { get; set; }
    public string FishingLocationName { get; set; } = string.Empty;
    public bool FishingIsExpert { get; set; }
}

public sealed class CompanionSupportHealMessage
{
    public long TargetFarmerId { get; set; }
    public int HpHeal { get; set; }
    public float StaminaHeal { get; set; }
    public string NpcName { get; set; } = string.Empty;
}

public sealed class CaveStanceSyncMessage
{
    public string NpcName { get; set; } = string.Empty;
    public long RequesterFarmerId { get; set; }
    public int Stance { get; set; }
}

public sealed class PrivateNoticeDto
{
    public string Text { get; set; } = string.Empty;
    public Utilities.LineSeed? Line { get; set; }
    public bool IsError { get; set; } = true;
    public int HudType { get; set; } = HUDMessage.error_type;
    /// <summary>QA Fix B (Q14) Optional follow-up the Farmhand runs only after the Host confirmed real success ("" = none).</summary>
    public string FollowUpAction { get; set; } = string.Empty;
    public string FollowUpChildNpcId { get; set; } = string.Empty;
}

public sealed class SpouseGiftDeliveryMessage
{
    public long TargetFarmerId { get; set; }
    public string ItemQualifiedId { get; set; } = string.Empty;
    public int Quantity { get; set; } = 1;
    public int Quality { get; set; } = 0;
    public string NpcName { get; set; } = string.Empty;

    /// <summary>v11.0.0 What was gathered at work goes straight to the bag; a present is held up and announced.</summary>
    public bool Gathered { get; set; }
}

public sealed class ToolVisualEffectMessage
{
    public string LocationName { get; set; } = string.Empty;
    public string NpcName { get; set; } = string.Empty;
    public string EffectKind { get; set; } = string.Empty;
    public int TargetTileX { get; set; }
    public int TargetTileY { get; set; }
    public bool ExtraFlag { get; set; }
    public long TargetFarmerId { get; set; }
    public string? ToolItemId { get; set; }
}

public sealed class LivingEventPromptMessage
{
    public long TargetFarmerId { get; set; }
    public string NpcName { get; set; } = string.Empty;
    public string EventId { get; set; } = string.Empty;
    public string IntroKey { get; set; } = string.Empty;
    public string EmotionTag { get; set; } = string.Empty;
    public string PromptKey { get; set; } = string.Empty;
    public string OptionAId { get; set; } = string.Empty;
    public string OptionAKey { get; set; } = string.Empty;
    public string OptionBId { get; set; } = string.Empty;
    public string OptionBKey { get; set; } = string.Empty;
    public string ItemDisplayName { get; set; } = string.Empty;
    public Utilities.LineSeed? ItemLine { get; set; }
}

public sealed class LivingEventChoiceMessage
{
    public long RequesterFarmerId { get; set; }
    public string NpcName { get; set; } = string.Empty;
    public string EventId { get; set; } = string.Empty;
    public string ChoiceId { get; set; } = string.Empty;
}

public sealed class PortraitDialogueMessage
{
    public long TargetFarmerId { get; set; }
    public string NpcName { get; set; } = string.Empty;
    public string TextKey { get; set; } = string.Empty;
    public string EmotionTag { get; set; } = string.Empty;
    public string ItemDisplayName { get; set; } = string.Empty;
    public Utilities.LineSeed? ItemLine { get; set; }
    public int Years { get; set; } = 0;
}

public sealed class StartCinematicOutingMessage
{
    public long TargetFarmerId { get; set; }
    public string NpcName { get; set; } = string.Empty;
    public string SceneType { get; set; } = string.Empty;
    public bool FromOutingInvite { get; set; }
}

public sealed class CinematicCompletedMessage
{
    public long FarmerId { get; set; }
    public string NpcName { get; set; } = string.Empty;
    public string SceneType { get; set; } = string.Empty;
    public bool FromOutingInvite { get; set; }
}

public sealed class PicnicSceneSyncMessage
{
    public bool Active { get; set; }
    public string LocationName { get; set; } = string.Empty;
    public int OriginTileX { get; set; }
    public int OriginTileY { get; set; }
    public string NpcName { get; set; } = string.Empty;
    public long OwnerFarmerId { get; set; }
    public string[] PropItemIds { get; set; } = Array.Empty<string>();
}

public sealed class LivingEventBuffMessage
{
    public long TargetFarmerId { get; set; }
    public string BuffKind { get; set; } = string.Empty;
}

public sealed class BanterChatMessage
{
    public string SpeakerInternalName { get; set; } = string.Empty;
    public string SpeakerDisplayName { get; set; } = string.Empty;
    public string LocationName { get; set; } = string.Empty;
    public int TileX { get; set; }
    public int TileY { get; set; }
    public string FallbackText { get; set; } = string.Empty;
    public string EnText { get; set; } = string.Empty;
    public string EsText { get; set; } = string.Empty;
    public string EnTemplate { get; set; } = string.Empty;
    public string EsTemplate { get; set; } = string.Empty;
    public Dictionary<string, string>? ChatTokens { get; set; }
    public Utilities.LineSeed? Line { get; set; }
    public bool IsCompanionChat { get; set; }
    public bool IsPersonalChatter { get; set; }
    public float MaxDistanceTiles { get; set; } = 15.0f;
}

public sealed class BackpackGearSyncMessage
{
    public long OwnerFarmerId { get; set; }
    public string NpcName { get; set; } = string.Empty;
    public bool HasWeapon { get; set; }
    public string? WeaponItemId { get; set; }
    public int WeaponMinDamage { get; set; }
    public int WeaponMaxDamage { get; set; }
    public int WeaponSpeed { get; set; }
    public float WeaponCritChance { get; set; }
    public float WeaponKnockback { get; set; }
    public bool HasPickaxe { get; set; }
    public int PickaxeUpgradeLevel { get; set; }
    public string? PickaxeItemId { get; set; }
    public bool HasAxe { get; set; }
    public int AxeUpgradeLevel { get; set; }
    public string? AxeItemId { get; set; }
}

public sealed class ChildAppearanceSyncMessage
{
    public List<Systems.GrownChildren.GrownChildProfile> Profiles { get; set; } = new();
    public List<string> DeferredChildKeys { get; set; } = new();
    public Dictionary<string, int> DeferredUntilTotalDay { get; set; } = new();
}

public sealed class ChildProfileUpsertRequestMessage
{
    public bool IsNewPromotion { get; set; }
    public int SlotIndex { get; set; }
    public string SourceChildName { get; set; } = string.Empty;
    public Systems.GrownChildren.GrownChildProfile Profile { get; set; } = new();
}

public sealed class ChildGrowthDeferRequestMessage
{
    public string ChildName { get; set; } = string.Empty;
    public bool PermanentKeepToddler { get; set; }
    public int DeferDays { get; set; } = 7;
}

public sealed class ChildIndependenceDecisionMessage
{
    public string ChildNpcId { get; set; } = string.Empty;
    public string Decision { get; set; } = string.Empty;
}

public sealed class ChildMiniFarmZoneMessage
{
    public string ChildNpcId { get; set; } = string.Empty;
    public int X { get; set; } = -1;
    public int Y { get; set; } = -1;
    public int Width { get; set; } = 0;
    public int Height { get; set; } = 0;
    public bool Clear { get; set; } = false;
    public bool MarkPrompted { get; set; } = true;
    public bool IsTerritoryBounds { get; set; } = false;
    /// <summary>v8.4.0: optional unlocked expansion map to move the territory to (null/empty = keep current map).</summary>
    public string? TargetLocationName { get; set; }
    /// <summary>v9.2.0: optional colored activity zones (crops / ranch / buildings / artisan) inside the territory.</summary>
    public List<Systems.GrownChildren.TerritoryColoredZone>? ColoredZones { get; set; }
}

public sealed class ChildRanchPlacementMessage
{
    public string ChildNpcId { get; set; } = string.Empty;
    public string BuildingKind { get; set; } = "Coop";
    public int TileX { get; set; } = -1;
    public int TileY { get; set; } = -1;
    public bool UseAutoSpot { get; set; } = false;
    public bool IsMoveBuilding { get; set; } = false;
    public int OldTileX { get; set; } = -1;
    public int OldTileY { get; set; } = -1;
    public string BuildingIndoorsName { get; set; } = string.Empty;
    public int CopayGold { get; set; } = 0;
    public int CopayWood { get; set; } = 0;
    public int CopayStone { get; set; } = 0;
}

public sealed class ChildTerritoryActionMessage
{
    public string ChildNpcId { get; set; } = string.Empty;
    public string ActionKind { get; set; } = string.Empty; // "donate" | "set_task" | "ranch_strategy" | "branch_name" | "zone_buildings_move"
    public int WoodAmount { get; set; } = 0;
    public int StoneAmount { get; set; } = 0;
    public string TaskId { get; set; } = string.Empty;
    public bool TaskEnabled { get; set; } = true;
    public string TextPayload { get; set; } = string.Empty;
}

/// <summary>GC-01: devolucion autoritativa del host cuando rechaza un prestamo/donacion ya descontado en el cliente.</summary>
public sealed class ChildTransferRefundMessage
{
    public int Gold { get; set; } = 0;
    public int WoodAmount { get; set; } = 0;
    public int StoneAmount { get; set; } = 0;
}

public sealed class MultiplayerSyncService
{
    public const string MsgExecuteAction             = "ExecuteNpcAction";
    public const string MsgSyncBuff                  = "SyncCompanionBuff";
    public const string MsgSyncText                  = "SyncTextAboveHead";
    public const string MsgSyncMail                  = "SyncDynamicMail";
    public const string MsgQueueMail                 = "QueueMailForTomorrow";
    public const string MsgOfflineInviteRequest      = "OfflineInviteRequest";
    public const string MsgOfflineInviteResult       = "OfflineInviteResult";
    public const string MsgNightActionRequest        = "NightActionRequest";
    public const string MsgNightStateSync            = "NightStateSync";
    public const string MsgSupportHeal               = "CompanionSupportHeal";
    public const string MsgCaveStanceSync            = "CaveStanceSync";
    public const string MsgPrivateNotice             = "PrivateNotice";
    public const string MsgSpouseGiftDelivery        = "SpouseGiftDelivery";
    public const string MsgToolVisualEffect          = "ToolVisualEffect";
    public const string MsgLivingEventPrompt         = "LivingEventPrompt";
    public const string MsgLivingEventChoice         = "LivingEventChoice";
    public const string MsgPortraitDialogue          = "PortraitDialogue";
    public const string MsgStartCinematicOuting      = "StartCinematicOuting";
    public const string MsgCinematicCompleted        = "CinematicCompleted";
    public const string MsgPicnicSceneSync           = "PicnicSceneSync";
    public const string MsgLivingEventBuff           = "LivingEventBuff";
    public const string MsgSyncBackpackGear          = "SyncBackpackGear";
    public const string MsgSyncBanterChat            = "SyncBanterChat";
    public const string MsgSyncChildAppearance        = "SyncChildAppearance";
    public const string MsgRequestChildAppearanceSync = "RequestChildAppearanceSync";
    public const string MsgRequestUpsertChildProfile = "RequestUpsertChildProfile";
    public const string MsgRequestDeferChildGrowth   = "RequestDeferChildGrowth";
    public const string MsgRequestChildIndependence  = "RequestChildIndependenceDecision";
    public const string MsgSetChildMiniFarmZone      = "SetChildMiniFarmZone";
    public const string MsgSetChildRanchPlacement    = "SetChildRanchPlacement";
    public const string MsgChildTerritoryAction      = "ChildTerritoryAction";
    public const string MsgChildTransferRefund       = "ChildTransferRefund";

    private readonly IModHelper _helper;
    private readonly IManifest _manifest;
    private readonly CompanionSynergyManager _synergy;
    private readonly DynamicMailService _mailService;
    private readonly Action<ExecuteNpcActionDto> _onHostReceiveAction;

    public MultiplayerSyncService(
        IModHelper helper,
        IManifest manifest,
        CompanionSynergyManager synergy,
        DynamicMailService mailService,
        Action<ExecuteNpcActionDto> onHostReceiveAction)
    {
        _helper = helper;
        _manifest = manifest;
        _synergy = synergy;
        _mailService = mailService;
        _onHostReceiveAction = onHostReceiveAction;
    }

    public void SendActionRequestToHost(ExecuteNpcActionDto dto)
    {
        if (Context.IsMainPlayer)
        {
            _onHostReceiveAction(dto);
            return;
        }

        _helper.Multiplayer.SendMessage(
            dto,
            MsgExecuteAction,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void SendOfflineInviteRequest(string npcName, long requesterId)
    {
        if (Context.IsMainPlayer)
        {
            NpcActionExecutor.Instance.ProcessHostOfflineInvite(npcName, requesterId);
            return;
        }

        _helper.Multiplayer.SendMessage(
            new OfflineInviteRequestMessage
            {
                NpcName = npcName,
                RequesterFarmerId = requesterId
            },
            MsgOfflineInviteRequest,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void SendOfflineInviteResult(long targetPlayerId, OfflineInviteResultMessage result)
    {
        if (!Context.IsMainPlayer) return;

        if (targetPlayerId == Game1.player.UniqueMultiplayerID)
        {
            NpcActionExecutor.Instance.HandleOfflineInviteResultFromHost(result);
            return;
        }

        _helper.Multiplayer.SendMessage(
            result,
            MsgOfflineInviteResult,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { targetPlayerId }
        );
    }

    public void SendNightActionRequest(string npcName, long requesterId, string action, string? locName)
    {
        if (Context.IsMainPlayer)
        {
            NpcActionExecutor.Instance.ProcessHostNightActionRequest(npcName, requesterId, action, locName);
            return;
        }

        _helper.Multiplayer.SendMessage(
            new NightActionRequestMessage
            {
                NpcName = npcName,
                RequesterFarmerId = requesterId,
                Action = action,
                LocationName = locName
            },
            MsgNightActionRequest,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void BroadcastNightState(NightStateSyncMessage msg, long? specificPeerId = null)
    {
        if (!Context.IsMainPlayer || !Context.IsMultiplayer) return;

        _helper.Multiplayer.SendMessage(
            msg,
            MsgNightStateSync,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: specificPeerId.HasValue ? new[] { specificPeerId.Value } : null
        );
    }

    public void SendSupportHeal(long targetFarmerId, int hpHeal, float staminaHeal, string npcName)
    {
        if (!Context.IsMainPlayer || !Context.IsMultiplayer) return;

        _helper.Multiplayer.SendMessage(
            new CompanionSupportHealMessage
            {
                TargetFarmerId = targetFarmerId,
                HpHeal = hpHeal,
                StaminaHeal = staminaHeal,
                NpcName = npcName
            },
            MsgSupportHeal,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { targetFarmerId }
        );
    }

    public void SendCaveStanceSync(string npcName, long requesterId, int stance)
    {
        if (Context.IsMainPlayer)
        {
            NpcActionExecutor.Instance.ProcessHostCaveStanceSync(npcName, requesterId, stance);
            return;
        }

        _helper.Multiplayer.SendMessage(
            new CaveStanceSyncMessage
            {
                NpcName = npcName,
                RequesterFarmerId = requesterId,
                Stance = stance
            },
            MsgCaveStanceSync,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void SendPrivateNotice(long targetFarmerId, string text, bool isError = true, int hudType = HUDMessage.error_type,
        string followUpAction = "", string followUpChildNpcId = "")
    {
        if (!Context.IsMainPlayer) return;

        if (targetFarmerId == Game1.player.UniqueMultiplayerID)
        {
            if (isError)
                Utilities.HudNotice.ShowError(text);
            else
                Game1.addHUDMessage(new Utilities.HudNotice(text, hudType));
            return;
        }

        _helper.Multiplayer.SendMessage(
            new PrivateNoticeDto
            {
                Text = text,
                Line = Utilities.SpokenLine.SeedOf(text),
                IsError = isError,
                HudType = hudType,
                FollowUpAction = followUpAction ?? string.Empty,
                FollowUpChildNpcId = followUpChildNpcId ?? string.Empty
            },
            MsgPrivateNotice,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { targetFarmerId }
        );
    }

    /// <summary>
    /// v11.0.0 What a companion gathers at work for a player of another computer: it goes to their bag as it does for the host,
    /// without the pose and the box of a present, which stopped them with every single stone.
    /// </summary>
    public void SendGathered(long targetFarmerId, Item item, string npcName)
    {
        if (!Context.IsMultiplayer || item == null) return;

        _helper.Multiplayer.SendMessage(
            new SpouseGiftDeliveryMessage
            {
                TargetFarmerId = targetFarmerId,
                ItemQualifiedId = item.QualifiedItemId,
                Quantity = item.Stack,
                Quality = item.Quality,
                NpcName = npcName,
                Gathered = true
            },
            MsgSpouseGiftDelivery,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { targetFarmerId }
        );
    }

    public void SendSpouseGift(long targetFarmerId, string itemQualifiedId, int quantity, string npcName, int quality = 0)
    {
        if (!Context.IsMultiplayer) return;

        if (targetFarmerId == Game1.player.UniqueMultiplayerID)
        {
            var item = ItemRegistry.Create(itemQualifiedId, quantity);
            if (item != null)
            {
                if (quality > 0) item.Quality = quality;
                Game1.player.addItemByMenuIfNecessaryElseHoldUp(item);
                Game1.playSound("coin");
            }
            return;
        }

        _helper.Multiplayer.SendMessage(
            new SpouseGiftDeliveryMessage
            {
                TargetFarmerId = targetFarmerId,
                ItemQualifiedId = itemQualifiedId,
                Quantity = quantity,
                Quality = quality,
                NpcName = npcName
            },
            MsgSpouseGiftDelivery,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { targetFarmerId }
        );
    }

    public void BroadcastToolVisualEffect(string locationName, string npcName, string effectKind, int tileX, int tileY, bool extraFlag = false, long targetFarmerId = 0, string? toolItemId = null)
    {
        if (!Context.IsMultiplayer) return;

        _helper.Multiplayer.SendMessage(
            new ToolVisualEffectMessage
            {
                LocationName = locationName,
                NpcName = npcName,
                EffectKind = effectKind,
                TargetTileX = tileX,
                TargetTileY = tileY,
                ExtraFlag = extraFlag,
                TargetFarmerId = targetFarmerId,
                ToolItemId = toolItemId
            },
            MsgToolVisualEffect,
            modIDs: new[] { _manifest.UniqueID }
        );
    }

    public void SyncAuraToOwner(NPC npc, Farmer owner, bool enabled)
    {
        if (!Context.IsMainPlayer || npc == null || owner == null) return;
        if (owner.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID)
        {
            if (enabled) _synergy.RefreshCompanionAura(npc, owner, true);
            else _synergy.RemoveCompanionAura(npc.Name, owner);
            return;
        }

        _helper.Multiplayer.SendMessage(
            new SyncCompanionBuffDto { NpcName = npc.Name, Apply = enabled },
            MsgSyncBuff,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { owner.UniqueMultiplayerID }
        );
    }

    public void RelayNpcSpeechToPeers(NPC npc, string text, int durationMs = 3500)
    {
        if (npc == null || string.IsNullOrWhiteSpace(text) || !Context.IsMultiplayer || npc.currentLocation == null) return;

        _helper.Multiplayer.SendMessage(
            new SyncTextAboveHeadDto
            {
                NpcName = npc.Name,
                LocationName = npc.currentLocation.NameOrUniqueName,
                Text = text,
                Line = Utilities.SpokenLine.SeedOf(text),
                DurationMs = durationMs
            },
            MsgSyncText,
            modIDs: new[] { _manifest.UniqueID }
        );
    }

    public void SendBanterChatEcho(
        long targetFarmerId,
        NPC speaker,
        string fallbackText,
        string enText,
        string esText,
        bool isCompanionChat,
        bool isPersonalChatter = false,
        float maxDistanceTiles = 15.0f,
        string? enTemplate = null,
        string? esTemplate = null,
        Dictionary<string, string>? chatTokens = null)
    {
        if (!Context.IsMultiplayer || speaker?.currentLocation == null) return;

        _helper.Multiplayer.SendMessage(
            new BanterChatMessage
            {
                SpeakerInternalName = speaker.Name ?? string.Empty,
                SpeakerDisplayName = speaker.displayName ?? speaker.Name ?? string.Empty,
                LocationName = speaker.currentLocation.NameOrUniqueName ?? string.Empty,
                TileX = speaker.TilePoint.X,
                TileY = speaker.TilePoint.Y,
                FallbackText = fallbackText ?? string.Empty,
                Line = Utilities.SpokenLine.SeedOf(fallbackText),
                EnText = enText ?? string.Empty,
                EsText = esText ?? string.Empty,
                EnTemplate = enTemplate ?? string.Empty,
                EsTemplate = esTemplate ?? string.Empty,
                ChatTokens = chatTokens,
                IsCompanionChat = isCompanionChat,
                IsPersonalChatter = isPersonalChatter,
                MaxDistanceTiles = maxDistanceTiles
            },
            MsgSyncBanterChat,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { targetFarmerId }
        );
    }

    public void BroadcastMailEntries(Dictionary<string, string> entries, long? specificPeerId = null)
    {
        if (!Context.IsMainPlayer || !Context.IsMultiplayer || entries.Count == 0) return;

        _helper.Multiplayer.SendMessage(
            new SyncDynamicMailDto { Entries = new Dictionary<string, string>(entries), Lines = _mailService.LinesOf(entries.Keys) },
            MsgSyncMail,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: specificPeerId.HasValue ? new[] { specificPeerId.Value } : null
        );
    }

    public void QueueMailForSpecificPlayer(long targetPlayerId, string mailId)
    {
        if (string.IsNullOrWhiteSpace(mailId)) return;

        if (targetPlayerId == Game1.player?.UniqueMultiplayerID)
        {
            if (!Game1.player.mailForTomorrow.Contains(mailId))
                Game1.player.mailForTomorrow.Add(mailId);
            return;
        }

        // Use onlyOnline: false so offline Farmhands still receive mail persisted in their save data
        var targetFarmer = Game1.GetPlayer(targetPlayerId, onlyOnline: false);
        if (targetFarmer != null && !targetFarmer.mailForTomorrow.Contains(mailId))
        {
            targetFarmer.mailForTomorrow.Add(mailId);
        }

        if (Context.IsMultiplayer && Game1.GetPlayer(targetPlayerId, onlyOnline: true) != null)
        {
            _helper.Multiplayer.SendMessage(
                new QueueMailForTomorrowDto { MailId = mailId },
                MsgQueueMail,
                modIDs: new[] { _manifest.UniqueID },
                playerIDs: new[] { targetPlayerId }
            );
        }
    }

    public void SendLivingEventPrompt(LivingEventPromptMessage msg)
    {
        if (msg == null) return;
        _helper.Multiplayer.SendMessage(
            msg,
            MsgLivingEventPrompt,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { msg.TargetFarmerId }
        );
    }

    public void SendLivingEventChoice(LivingEventChoiceMessage msg)
    {
        if (msg == null) return;
        long hostId = Game1.MasterPlayer?.UniqueMultiplayerID ?? 0;
        _helper.Multiplayer.SendMessage(
            msg,
            MsgLivingEventChoice,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { hostId }
        );
    }

    public void SendPortraitDialogue(PortraitDialogueMessage msg)
    {
        if (msg == null) return;
        _helper.Multiplayer.SendMessage(
            msg,
            MsgPortraitDialogue,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { msg.TargetFarmerId }
        );
    }

    public void SendStartCinematicOuting(StartCinematicOutingMessage msg)
    {
        if (msg == null) return;
        _helper.Multiplayer.SendMessage(
            msg,
            MsgStartCinematicOuting,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { msg.TargetFarmerId }
        );
    }

    public void SendCinematicCompletedToHost(CinematicCompletedMessage msg)
    {
        if (msg == null) return;
        long hostId = Game1.MasterPlayer?.UniqueMultiplayerID ?? 0;
        _helper.Multiplayer.SendMessage(
            msg,
            MsgCinematicCompleted,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { hostId }
        );
    }

    public void BroadcastPicnicScene(PicnicSceneSyncMessage msg, long? specificPeerId = null)
    {
        if (msg == null) return;
        _helper.Multiplayer.SendMessage(
            msg,
            MsgPicnicSceneSync,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: specificPeerId.HasValue ? new[] { specificPeerId.Value } : null
        );
    }

    public void SendLivingEventBuff(long targetFarmerId, string buffKind)
    {
        if (string.IsNullOrWhiteSpace(buffKind)) return;

        if (targetFarmerId == Game1.player?.UniqueMultiplayerID)
        {
            Systems.LivingEvents.LivingEventManager.ApplyLocalLivingEventBuff(buffKind);
            return;
        }

        if (!Context.IsMultiplayer) return;

        _helper.Multiplayer.SendMessage(
            new LivingEventBuffMessage
            {
                TargetFarmerId = targetFarmerId,
                BuffKind = buffKind
            },
            MsgLivingEventBuff,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { targetFarmerId }
        );
    }

    public void OnPeerConnected(object? sender, PeerConnectedEventArgs e)
    {
        if (!Context.IsMainPlayer) return;

        // 1. Re-sincronizar entradas de correo pendientes
        var allEntries = _mailService.GetAllActiveMailEntries();
        if (allEntries.Count > 0)
            BroadcastMailEntries(allEntries, e.Peer.PlayerID);

        // 2. Re-sincronizar snapshot de estado nocturno, acompañantes, picnics y perfiles de hijos crecidos
        NpcActionExecutor.Instance.SendMultiplayerSnapshotToPeer(e.Peer.PlayerID);
        Systems.PicnicSceneService.Instance.SyncActivePicnicsToPeer(e.Peer.PlayerID);
        Systems.GrownChildren.GrownChildRegistryService.Instance.BroadcastAllProfilesToFarmhands(e.Peer.PlayerID);
    }

    public void SendChildAppearanceSync(
        IReadOnlyList<Systems.GrownChildren.GrownChildProfile> profiles,
        HashSet<string>? deferredKeys = null,
        Dictionary<string, int>? deferredUntil = null,
        long? specificPeerId = null)
    {
        if (!Context.IsMultiplayer || !Context.IsMainPlayer)
            return;

        var list = new List<Systems.GrownChildren.GrownChildProfile>();
        if (profiles != null)
        {
            foreach (var p in profiles)
            {
                if (p != null) list.Add(p.Clone());
            }
        }
        var payload = new ChildAppearanceSyncMessage
        {
            Profiles = list,
            DeferredChildKeys = deferredKeys != null ? new List<string>(deferredKeys) : new List<string>(),
            DeferredUntilTotalDay = deferredUntil != null ? new Dictionary<string, int>(deferredUntil) : new Dictionary<string, int>()
        };

        _helper.Multiplayer.SendMessage(
            payload,
            MsgSyncChildAppearance,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: specificPeerId.HasValue ? new[] { specificPeerId.Value } : null
        );
    }

    public void SendRequestChildAppearanceSync()
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Context.IsSplitScreen || Game1.MasterPlayer == null)
            return;

        _helper.Multiplayer.SendMessage(
            string.Empty,
            MsgRequestChildAppearanceSync,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void SendChildProfileUpsertRequest(Systems.GrownChildren.GrownChildProfile profile, bool isNewPromotion, int slotIndex, string sourceChildName)
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Game1.MasterPlayer == null || profile == null)
            return;

        _helper.Multiplayer.SendMessage(
            new ChildProfileUpsertRequestMessage
            {
                IsNewPromotion = isNewPromotion,
                SlotIndex = slotIndex,
                SourceChildName = sourceChildName ?? string.Empty,
                Profile = profile.Clone()
            },
            MsgRequestUpsertChildProfile,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void SendChildGrowthDeferRequest(long ownerFarmerId, string childName, bool permanentKeepToddler, int deferDays)
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Game1.MasterPlayer == null || string.IsNullOrWhiteSpace(childName))
            return;

        _helper.Multiplayer.SendMessage(
            new ChildGrowthDeferRequestMessage
            {
                ChildName = childName,
                PermanentKeepToddler = permanentKeepToddler,
                DeferDays = deferDays
            },
            MsgRequestDeferChildGrowth,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void SendChildIndependenceDecisionRequest(string childNpcId, string decision)
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Game1.MasterPlayer == null
            || string.IsNullOrWhiteSpace(childNpcId) || string.IsNullOrWhiteSpace(decision))
            return;

        _helper.Multiplayer.SendMessage(
            new ChildIndependenceDecisionMessage
            {
                ChildNpcId = childNpcId,
                Decision = decision
            },
            MsgRequestChildIndependence,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void SendChildMiniFarmZoneRequest(
        string childNpcId,
        int x,
        int y,
        int width,
        int height,
        bool clear,
        bool markPrompted = true,
        bool isTerritoryBounds = false,
        string? targetLocationName = null,
        List<Systems.GrownChildren.TerritoryColoredZone>? coloredZones = null)
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Game1.MasterPlayer == null
            || string.IsNullOrWhiteSpace(childNpcId))
            return;

        // v9.2.1 Defensive clone of coloredZones before sending over SMAPI Multiplayer
        List<Systems.GrownChildren.TerritoryColoredZone>? clonedZones = null;
        if (isTerritoryBounds && coloredZones != null)
        {
            clonedZones = new List<Systems.GrownChildren.TerritoryColoredZone>(coloredZones.Count);
            for (int i = 0; i < coloredZones.Count; i++)
            {
                var z = coloredZones[i];
                if (z == null)
                    continue;
                clonedZones.Add(new Systems.GrownChildren.TerritoryColoredZone
                {
                    Kind = Systems.GrownChildren.TerritoryColoredZone.NormalizeKind(z.Kind),
                    X = z.X,
                    Y = z.Y,
                    Width = z.Width,
                    Height = z.Height
                });
            }
        }

        _helper.Multiplayer.SendMessage(
            new ChildMiniFarmZoneMessage
            {
                ChildNpcId = childNpcId,
                X = x,
                Y = y,
                Width = width,
                Height = height,
                Clear = clear,
                MarkPrompted = markPrompted,
                IsTerritoryBounds = isTerritoryBounds,
                TargetLocationName = isTerritoryBounds ? targetLocationName : null,
                ColoredZones = clonedZones
            },
            MsgSetChildMiniFarmZone,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void SendChildRanchPlacementRequest(string childNpcId, string buildingKind, int tileX, int tileY, bool useAutoSpot, int copayGold = 0, int copayWood = 0, int copayStone = 0)
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Game1.MasterPlayer == null
            || string.IsNullOrWhiteSpace(childNpcId) || string.IsNullOrWhiteSpace(buildingKind))
            return;

        _helper.Multiplayer.SendMessage(
            new ChildRanchPlacementMessage
            {
                ChildNpcId = childNpcId,
                BuildingKind = buildingKind,
                TileX = tileX,
                TileY = tileY,
                UseAutoSpot = useAutoSpot,
                CopayGold = Math.Max(0, copayGold),
                CopayWood = Math.Max(0, copayWood),
                CopayStone = Math.Max(0, copayStone)
            },
            MsgSetChildRanchPlacement,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void SendChildMoveBuildingRequest(string childNpcId, int oldTileX, int oldTileY, string buildingIndoorsName, int newTileX, int newTileY)
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Game1.MasterPlayer == null
            || string.IsNullOrWhiteSpace(childNpcId))
            return;

        _helper.Multiplayer.SendMessage(
            new ChildRanchPlacementMessage
            {
                ChildNpcId = childNpcId,
                IsMoveBuilding = true,
                OldTileX = oldTileX,
                OldTileY = oldTileY,
                BuildingIndoorsName = buildingIndoorsName ?? string.Empty,
                TileX = newTileX,
                TileY = newTileY,
                UseAutoSpot = false
            },
            MsgSetChildRanchPlacement,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    /// <summary>GC-01 (solo host): devuelve oro/materiales a un farmhand cuyo envio fue rechazado.</summary>
    public void SendChildTransferRefund(long targetFarmerId, int gold, int woodAmount, int stoneAmount)
    {
        if (!Context.IsMainPlayer || !Context.IsMultiplayer) return;
        if (gold <= 0 && woodAmount <= 0 && stoneAmount <= 0) return;
        if (targetFarmerId == Game1.player.UniqueMultiplayerID) return;

        _helper.Multiplayer.SendMessage(
            new ChildTransferRefundMessage
            {
                Gold = Math.Clamp(gold, 0, 100000),
                WoodAmount = Math.Clamp(woodAmount, 0, 999),
                StoneAmount = Math.Clamp(stoneAmount, 0, 999)
            },
            MsgChildTransferRefund,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { targetFarmerId }
        );
    }

    public void SendChildTerritoryDonateRequest(string childNpcId, int woodAmount, int stoneAmount)
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Game1.MasterPlayer == null
            || string.IsNullOrWhiteSpace(childNpcId))
            return;

        _helper.Multiplayer.SendMessage(
            new ChildTerritoryActionMessage
            {
                ChildNpcId = childNpcId,
                ActionKind = "donate",
                WoodAmount = Math.Clamp(woodAmount, 0, 999),
                StoneAmount = Math.Clamp(stoneAmount, 0, 999)
            },
            MsgChildTerritoryAction,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void SendChildTerritoryTaskToggleRequest(string childNpcId, string taskId, bool enabled)
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Game1.MasterPlayer == null
            || string.IsNullOrWhiteSpace(childNpcId) || string.IsNullOrWhiteSpace(taskId))
            return;

        _helper.Multiplayer.SendMessage(
            new ChildTerritoryActionMessage
            {
                ChildNpcId = childNpcId,
                ActionKind = "set_task",
                TaskId = taskId.Trim(),
                TaskEnabled = enabled
            },
            MsgChildTerritoryAction,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void SendChildTerritoryClearMapToggleRequest(string childNpcId, bool clearEntireMap)
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Game1.MasterPlayer == null
            || string.IsNullOrWhiteSpace(childNpcId))
            return;

        _helper.Multiplayer.SendMessage(
            new ChildTerritoryActionMessage
            {
                ChildNpcId = childNpcId,
                ActionKind = "set_clear_entire_map",
                TaskEnabled = clearEntireMap
            },
            MsgChildTerritoryAction,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void SendChildRanchStrategyRequest(string childNpcId, string strategy)
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Game1.MasterPlayer == null
            || string.IsNullOrWhiteSpace(childNpcId) || string.IsNullOrWhiteSpace(strategy))
            return;

        _helper.Multiplayer.SendMessage(
            new ChildTerritoryActionMessage
            {
                ChildNpcId = childNpcId,
                ActionKind = "ranch_strategy",
                TextPayload = strategy.Trim()
            },
            MsgChildTerritoryAction,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    /// <summary>v9.2.2 Farmhand owner accepted moving the child's existing buildings into the new colored zones.</summary>
    public void SendChildZoneBuildingRelocationRequest(string childNpcId)
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Game1.MasterPlayer == null
            || string.IsNullOrWhiteSpace(childNpcId))
            return;

        _helper.Multiplayer.SendMessage(
            new ChildTerritoryActionMessage
            {
                ChildNpcId = childNpcId,
                ActionKind = "zone_buildings_move"
            },
            MsgChildTerritoryAction,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void SendChildBranchNameRequest(string childNpcId, string branchName, bool ensureSignPlaced)
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Game1.MasterPlayer == null
            || string.IsNullOrWhiteSpace(childNpcId))
            return;

        _helper.Multiplayer.SendMessage(
            new ChildTerritoryActionMessage
            {
                ChildNpcId = childNpcId,
                ActionKind = "branch_name",
                TextPayload = branchName ?? string.Empty,
                TaskEnabled = ensureSignPlaced
            },
            MsgChildTerritoryAction,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void OnPeerDisconnected(object? sender, PeerDisconnectedEventArgs e)
    {
        if (!Context.IsMainPlayer) return;

        // Limpieza y liberación ordenada de acompañantes, mochilas y picnics activos del jugador desconectado
        Systems.CompanionBackpackService.Instance.RescueAllBackpacksForFarmer(e.Peer.PlayerID);
        NpcActionExecutor.Instance.HandlePeerDisconnected(e.Peer.PlayerID);
        Systems.PicnicSceneService.Instance.EndPicnicsForFarmer(e.Peer.PlayerID);
        Systems.CompanionGearResolver.ClearForFarmer(e.Peer.PlayerID);
    }

    public void SendBackpackGearSync(BackpackGearSyncMessage msg)
    {
        if (!Context.IsMultiplayer || Context.IsMainPlayer || Game1.MasterPlayer == null || msg == null)
            return;

        _helper.Multiplayer.SendMessage(
            msg,
            MsgSyncBackpackGear,
            modIDs: new[] { _manifest.UniqueID },
            playerIDs: new[] { Game1.MasterPlayer.UniqueMultiplayerID }
        );
    }

    public void OnModMessageReceived(object? sender, ModMessageReceivedEventArgs e)
    {
        if (e.FromModID != _manifest.UniqueID) return;

        if (HandleCompanionMessage(e)) return;
        if (HandleNoticeAndMailMessage(e)) return;
        if (HandleSceneMessage(e)) return;
        HandleGrownChildMessage(e);
    }

    private bool HandleCompanionMessage(ModMessageReceivedEventArgs e)
    {
        switch (e.Type)
        {
            case MsgSyncBackpackGear when Context.IsMainPlayer:
                var gearMsg = e.ReadAs<BackpackGearSyncMessage>();
                if (gearMsg != null)
                {
                    gearMsg.OwnerFarmerId = e.FromPlayerID;
                    Systems.CompanionGearResolver.ApplyRemoteBackpackGear(gearMsg);
                }
                break;

            case MsgExecuteAction when Context.IsMainPlayer:
                var req = e.ReadAs<ExecuteNpcActionDto>();
                if (req == null) break;
                req.OwnerPlayerId = e.FromPlayerID;
                _onHostReceiveAction(req);
                break;

            case MsgOfflineInviteRequest when Context.IsMainPlayer:
                var inviteReq = e.ReadAs<OfflineInviteRequestMessage>();
                if (inviteReq != null)
                {
                    NpcActionExecutor.Instance.ProcessHostOfflineInvite(inviteReq.NpcName, e.FromPlayerID);
                }
                break;

            case MsgOfflineInviteResult when !Context.IsMainPlayer:
                var inviteRes = e.ReadAs<OfflineInviteResultMessage>();
                if (inviteRes != null && inviteRes.RequesterFarmerId == Game1.player.UniqueMultiplayerID)
                {
                    NpcActionExecutor.Instance.HandleOfflineInviteResultFromHost(inviteRes);
                }
                break;

            case MsgNightActionRequest when Context.IsMainPlayer:
                var nightReq = e.ReadAs<NightActionRequestMessage>();
                if (nightReq != null)
                {
                    NpcActionExecutor.Instance.ProcessHostNightActionRequest(nightReq.NpcName, e.FromPlayerID, nightReq.Action, nightReq.LocationName);
                }
                break;

            case MsgNightStateSync:
                if (e.FromPlayerID != Game1.MasterPlayer.UniqueMultiplayerID) break;
                var nightSync = e.ReadAs<NightStateSyncMessage>();
                if (nightSync != null)
                {
                    NpcActionExecutor.Instance.ApplyNightStateSync(nightSync);
                }
                break;

            case MsgSupportHeal:
                if (e.FromPlayerID != Game1.MasterPlayer.UniqueMultiplayerID) break;
                var healMsg = e.ReadAs<CompanionSupportHealMessage>();
                if (healMsg != null && Game1.player.UniqueMultiplayerID == healMsg.TargetFarmerId)
                {
                    if (healMsg.HpHeal > 0)
                    {
                        Game1.player.health = Math.Min(Game1.player.maxHealth, Game1.player.health + healMsg.HpHeal);
                        Game1.currentLocation?.debris.Add(new Debris(healMsg.HpHeal, new Vector2(Game1.player.getStandingPosition().X + 8, Game1.player.getStandingPosition().Y), Color.LimeGreen, 1f, Game1.player));
                    }
                    if (healMsg.StaminaHeal > 0)
                    {
                        Game1.player.Stamina = Math.Min(Game1.player.MaxStamina, Game1.player.Stamina + healMsg.StaminaHeal);
                    }
                    Game1.currentLocation?.playSound("healSound");
                }
                break;

            case MsgCaveStanceSync when Context.IsMainPlayer:
                var stanceMsg = e.ReadAs<CaveStanceSyncMessage>();
                if (stanceMsg != null)
                {
                    NpcActionExecutor.Instance.ProcessHostCaveStanceSync(stanceMsg.NpcName, e.FromPlayerID, stanceMsg.Stance);
                }
                break;

            default:
                return false;
        }
        return true;
    }

    private bool HandleNoticeAndMailMessage(ModMessageReceivedEventArgs e)
    {
        switch (e.Type)
        {
            case MsgPrivateNotice:
                var noticeDto = e.ReadAs<PrivateNoticeDto>();
                if (noticeDto != null && !string.IsNullOrWhiteSpace(noticeDto.Text))
                {
                    string words = Utilities.SpokenLine.InMyWords(noticeDto.Line, noticeDto.Text, orNothing: false) ?? noticeDto.Text;
                    if (noticeDto.IsError)
                        Utilities.HudNotice.ShowError(words);
                    else
                        Game1.addHUDMessage(new Utilities.HudNotice(words, noticeDto.HudType));
                }
                // QA Fix B (Q14) + v9.3.1 (P2-14): Host-confirmed follow-up (only accepted from the Host)
                if (noticeDto != null
                    && !Context.IsMainPlayer
                    && Game1.MasterPlayer != null
                    && e.FromPlayerID == Game1.MasterPlayer.UniqueMultiplayerID
                    && !string.IsNullOrWhiteSpace(noticeDto.FollowUpChildNpcId))
                {
                    if (string.Equals(noticeDto.FollowUpAction, Systems.GrownChildren.GrownChildRanchService.FollowUpSwitchFarmerPrompt, StringComparison.Ordinal))
                    {
                        Systems.GrownChildren.GrownChildRanchService.Instance.EnqueueSwitchToFarmerPromptAfterHostLiquidation(noticeDto.FollowUpChildNpcId);
                    }
                    else if (string.Equals(noticeDto.FollowUpAction, Systems.GrownChildren.GrownChildEstateBuilderService.FollowUpOfferZoneBuildingRelocation, StringComparison.Ordinal))
                    {
                        Systems.GrownChildren.GrownChildEstateBuilderService.OfferZoneBuildingRelocation(noticeDto.FollowUpChildNpcId, Game1.player);
                    }
                }
                break;

            case MsgChildTransferRefund:
                if (e.FromPlayerID != Game1.MasterPlayer.UniqueMultiplayerID) break;
                var refundMsg = e.ReadAs<ChildTransferRefundMessage>();
                if (refundMsg == null || Game1.player == null) break;
                if (refundMsg.Gold > 0)
                {
                    Game1.player.Money += Math.Clamp(refundMsg.Gold, 0, 100000);
                    Game1.playSound("coin");
                }
                if (refundMsg.WoodAmount > 0 || refundMsg.StoneAmount > 0)
                {
                    foreach (var (qid, qty) in new[] { ("(O)388", refundMsg.WoodAmount), ("(O)390", refundMsg.StoneAmount) })
                    {
                        if (qty <= 0) continue;
                        var refundItem = ItemRegistry.Create(qid, Math.Clamp(qty, 1, 999));
                        if (refundItem != null)
                            Game1.player.addItemByMenuIfNecessary(refundItem);
                    }
                    Game1.playSound("coin");
                }
                break;

            case MsgSyncBuff:
                if (e.FromPlayerID != Game1.MasterPlayer.UniqueMultiplayerID) break;
                var buffDto = e.ReadAs<SyncCompanionBuffDto>();
                if (buffDto == null || string.IsNullOrEmpty(buffDto.NpcName)) break;
                var npc = Game1.getCharacterFromName(buffDto.NpcName);
                if (buffDto.Apply && npc != null)
                    _synergy.RefreshCompanionAura(npc, Game1.player, true);
                else
                    _synergy.RemoveCompanionAura(buffDto.NpcName, Game1.player);
                break;

            case MsgSyncText:
                var txtDto = e.ReadAs<SyncTextAboveHeadDto>();
                if (txtDto != null)
                {
                    if (Game1.player?.currentLocation?.NameOrUniqueName == txtDto.LocationName)
                    {
                        var localNpc = Game1.getCharacterFromName(txtDto.NpcName);
                        if (localNpc != null && Utilities.SpokenLine.InMyWords(txtDto.Line, txtDto.Text, orNothing: true) is { } words)
                        {
                            Bridge.TextAboveHeadPatches.IsApplyingRemoteSpeech = true;
                            try
                            {
                                localNpc.showTextAboveHead(words, duration: txtDto.DurationMs);
                            }
                            finally
                            {
                                Bridge.TextAboveHeadPatches.IsApplyingRemoteSpeech = false;
                            }
                        }
                    }
                }
                break;

            case MsgSyncMail:
                if (e.FromPlayerID != Game1.MasterPlayer.UniqueMultiplayerID) break;
                var mailDto = e.ReadAs<SyncDynamicMailDto>();
                if (mailDto?.Entries == null) break;
                _mailService.MergeSyncedEntriesFromHost(mailDto.Entries, mailDto.Lines);
                break;

            case MsgQueueMail:
                if (e.FromPlayerID != Game1.MasterPlayer.UniqueMultiplayerID) break;
                var qDto = e.ReadAs<QueueMailForTomorrowDto>();
                if (qDto != null && !string.IsNullOrWhiteSpace(qDto.MailId) && !Game1.player.mailForTomorrow.Contains(qDto.MailId))
                    Game1.player.mailForTomorrow.Add(qDto.MailId);
                break;

            case MsgSpouseGiftDelivery:
                if (e.FromPlayerID != Game1.MasterPlayer.UniqueMultiplayerID) break;
                var giftMsg = e.ReadAs<SpouseGiftDeliveryMessage>();
                if (giftMsg != null && Game1.player.UniqueMultiplayerID == giftMsg.TargetFarmerId)
                {
                    var item = ItemRegistry.Create(giftMsg.ItemQualifiedId, giftMsg.Quantity);
                    if (item != null)
                    {
                        if (giftMsg.Quality > 0) item.Quality = giftMsg.Quality;
                        if (giftMsg.Gathered)
                        {
                            Execution.NpcActionExecutor.GiveItemToFarmerDirectly(Game1.player, item);
                            break;
                        }
                        Game1.player.addItemByMenuIfNecessaryElseHoldUp(item);
                        Game1.playSound("coin");
                    }
                }
                break;

            case MsgToolVisualEffect:
                var effectMsg = e.ReadAs<ToolVisualEffectMessage>();
                if (effectMsg != null)
                {
                    Systems.ToolAnimationService.HandleRemoteVisualEffect(effectMsg);
                }
                break;

            default:
                return false;
        }
        return true;
    }

    private bool HandleSceneMessage(ModMessageReceivedEventArgs e)
    {
        switch (e.Type)
        {
            case MsgLivingEventPrompt:
                var promptMsg = e.ReadAs<LivingEventPromptMessage>();
                if (promptMsg != null && Game1.player?.UniqueMultiplayerID == promptMsg.TargetFarmerId)
                {
                    Systems.LivingEvents.LivingEventManager.Instance.DisplayPromptOnClient(promptMsg);
                }
                break;

            case MsgLivingEventChoice:
                var choiceMsg = e.ReadAs<LivingEventChoiceMessage>();
                if (choiceMsg != null && Context.IsMainPlayer)
                {
                    choiceMsg.RequesterFarmerId = e.FromPlayerID;
                    Systems.LivingEvents.LivingEventManager.Instance.HandleChoiceFromRemote(choiceMsg);
                }
                break;

            case MsgPortraitDialogue:
                var portMsg = e.ReadAs<PortraitDialogueMessage>();
                if (portMsg != null && Game1.player?.UniqueMultiplayerID == portMsg.TargetFarmerId)
                {
                    Systems.LivingEvents.LivingEventManager.Instance.DisplayPortraitDialogueOnClient(portMsg);
                }
                break;

            case MsgStartCinematicOuting:
                var cineStart = e.ReadAs<StartCinematicOutingMessage>();
                if (cineStart != null && Game1.player?.UniqueMultiplayerID == cineStart.TargetFarmerId)
                {
                    void TryLaunchRemoteCinematic(bool allowRetry)
                    {
                        if (!Context.IsWorldReady || Game1.player == null)
                            return;

                        if (Game1.activeClickableMenu != null || Game1.dialogueUp || Game1.fadeToBlack)
                        {
                            if (allowRetry)
                            {
                                DelayedAction.functionAfterDelay(() => TryLaunchRemoteCinematic(allowRetry: false), 180);
                            }
                            return;
                        }

                        var cineNpc = Game1.getCharacterFromName(cineStart.NpcName);
                        var loc = Game1.player.currentLocation ?? Game1.currentLocation;
                        if (cineNpc != null && loc != null)
                        {
                            Systems.LivingEvents.CinematicDirectorService.Instance.TryStartCinematic(
                                loc, cineNpc, Game1.player, cineStart.SceneType, cineStart.FromOutingInvite, ignoreDailyCooldown: cineStart.FromOutingInvite);
                        }
                    }

                    if (Game1.activeClickableMenu != null || Game1.dialogueUp || Game1.fadeToBlack)
                    {
                        DelayedAction.functionAfterDelay(() => TryLaunchRemoteCinematic(allowRetry: true), 160);
                    }
                    else
                    {
                        TryLaunchRemoteCinematic(allowRetry: false);
                    }
                }
                break;

            case MsgCinematicCompleted:
                var cineDone = e.ReadAs<CinematicCompletedMessage>();
                if (cineDone != null && Context.IsMainPlayer)
                {
                    cineDone.FarmerId = e.FromPlayerID;
                    Systems.LivingEvents.CinematicDirectorService.Instance.HandleRemoteCinematicCompletedOnHost(cineDone);
                }
                break;

            case MsgPicnicSceneSync:
                if (e.FromPlayerID != Game1.MasterPlayer.UniqueMultiplayerID) break;
                var picnicMsg = e.ReadAs<PicnicSceneSyncMessage>();
                if (picnicMsg != null)
                {
                    Systems.PicnicSceneService.Instance.ApplyRemoteSync(picnicMsg);
                }
                break;

            case MsgLivingEventBuff:
                var evBuffMsg = e.ReadAs<LivingEventBuffMessage>();
                if (evBuffMsg != null && Game1.player?.UniqueMultiplayerID == evBuffMsg.TargetFarmerId)
                {
                    Systems.LivingEvents.LivingEventManager.ApplyLocalLivingEventBuff(evBuffMsg.BuffKind);
                }
                break;

            case MsgSyncBanterChat:
                var banterChat = e.ReadAs<BanterChatMessage>();
                if (banterChat != null && ModEntry.Config?.EchoNpcConversationsToChat != false && !string.Equals(ModEntry.Config?.BubbleDisplayMode, "OverheadOnly", StringComparison.OrdinalIgnoreCase) && Game1.player?.currentLocation != null)
                {
                    float maxDist = banterChat.MaxDistanceTiles > 0f ? banterChat.MaxDistanceTiles : 15.0f;
                    if (string.Equals(Game1.player.currentLocation.NameOrUniqueName, banterChat.LocationName, StringComparison.OrdinalIgnoreCase)
                        && Vector2.Distance(Game1.player.Tile, new Vector2(banterChat.TileX, banterChat.TileY)) <= maxDist)
                    {
                        string activeLang = Utilities.I18n.GetActiveLanguageCode();
                        string line;
                        if (banterChat.Line is { Pieces.Count: > 0 } && Utilities.SpokenLine.InMyWords(banterChat.Line, banterChat.FallbackText, orNothing: true) is { Length: > 0 } mine)
                        {
                            line = mine;
                        }
                        else if (activeLang == "es")
                        {
                            line = !string.IsNullOrWhiteSpace(banterChat.EsText) ? banterChat.EsText : banterChat.FallbackText;
                        }
                        else if (activeLang == "en")
                        {
                            line = !string.IsNullOrWhiteSpace(banterChat.EnText) ? banterChat.EnText : banterChat.FallbackText;
                        }
                        else if (!string.IsNullOrWhiteSpace(banterChat.EnTemplate))
                        {
                            string resolvedTemplate = Utilities.AssetLocalizationService.Resolve(banterChat.EnTemplate, banterChat.EsTemplate);
                            var localTokens = RelocalizeFarmToken(banterChat.ChatTokens, activeLang);
                            line = ApplyBanterTokens(resolvedTemplate, localTokens, banterChat.EnText, banterChat.FallbackText);
                        }
                        else
                        {
                            string resolved = Utilities.AssetLocalizationService.Resolve(banterChat.EnText, banterChat.EsText);
                            line = !string.IsNullOrWhiteSpace(resolved) && !string.Equals(resolved, banterChat.EnText, StringComparison.Ordinal)
                                ? resolved
                                : (!string.IsNullOrWhiteSpace(banterChat.FallbackText) ? banterChat.FallbackText : banterChat.EnText);
                        }

                        if (!string.IsNullOrWhiteSpace(line))
                        {
                            NPC? banterSpeaker = Game1.getCharacterFromName(banterChat.SpeakerInternalName);
                            string speakerName = banterSpeaker?.displayName ?? banterChat.SpeakerDisplayName;
                            Color chatColor = banterChat.IsPersonalChatter
                                ? new Color(220, 235, 215)
                                : (banterChat.IsCompanionChat ? new Color(195, 235, 255) : new Color(235, 225, 195));
                            Utilities.NpcChatEcho.Add(banterSpeaker, speakerName, line, chatColor);
                        }
                    }
                }
                break;

            default:
                return false;
        }
        return true;
    }

    private bool HandleGrownChildMessage(ModMessageReceivedEventArgs e)
    {
        switch (e.Type)
        {
            case MsgSyncChildAppearance:
                if (!Context.IsMainPlayer
                    && Game1.MasterPlayer != null
                    && e.FromPlayerID == Game1.MasterPlayer.UniqueMultiplayerID)
                {
                    var childSync = e.ReadAs<ChildAppearanceSyncMessage>();
                    if (childSync != null)
                    {
                        Systems.GrownChildren.GrownChildRegistryService.Instance.ApplySyncedProfilesFromHost(
                            childSync.Profiles,
                            childSync.DeferredChildKeys,
                            childSync.DeferredUntilTotalDay);
                    }
                }
                break;

            case MsgRequestChildAppearanceSync:
                if (Context.IsMainPlayer && Context.IsWorldReady)
                {
                    Systems.GrownChildren.GrownChildRegistryService.Instance.BroadcastAllProfilesToFarmhands(e.FromPlayerID);
                }
                break;

            case MsgRequestUpsertChildProfile:
                if (Context.IsMainPlayer)
                {
                    var upsertReq = e.ReadAs<ChildProfileUpsertRequestMessage>();
                    if (upsertReq != null && upsertReq.Profile != null)
                    {
                        Systems.GrownChildren.GrownChildRegistryService.Instance.HandleUpsertRequestFromFarmhand(
                            e.FromPlayerID,
                            upsertReq.Profile,
                            upsertReq.IsNewPromotion,
                            upsertReq.SlotIndex,
                            upsertReq.SourceChildName);
                    }
                }
                break;

            case MsgRequestDeferChildGrowth:
                if (Context.IsMainPlayer)
                {
                    var deferReq = e.ReadAs<ChildGrowthDeferRequestMessage>();
                    if (deferReq != null && !string.IsNullOrWhiteSpace(deferReq.ChildName)
                        && !deferReq.PermanentKeepToddler
                        && deferReq.DeferDays == Systems.GrownChildren.GrownChildRegistryService.ReactivateGrowthDeferDaysSentinel)
                    {
                        // v9.0.1 Family Hub "Reactivate growth" from a farmhand (owner = sender, never trusted from payload)
                        Systems.GrownChildren.GrownChildRegistryService.Instance.ReactivateChildGrowth(e.FromPlayerID, deferReq.ChildName);
                    }
                    else if (deferReq != null && !string.IsNullOrWhiteSpace(deferReq.ChildName))
                    {
                        Systems.GrownChildren.GrownChildRegistryService.Instance.DeferChildGrowth(
                            e.FromPlayerID,
                            deferReq.ChildName,
                            deferReq.PermanentKeepToddler,
                            deferReq.DeferDays);
                    }
                }
                break;

            case MsgRequestChildIndependence:
                if (Context.IsMainPlayer)
                {
                    var indReq = e.ReadAs<ChildIndependenceDecisionMessage>();
                    if (indReq != null
                        && !string.IsNullOrWhiteSpace(indReq.ChildNpcId)
                        && !string.IsNullOrWhiteSpace(indReq.Decision)
                        && Systems.GrownChildren.GrownChildRegistryService.Instance.TryGetProfile(indReq.ChildNpcId, out var targetProf)
                        && targetProf != null
                        && targetProf.OwnerFarmerId == e.FromPlayerID)
                    {
                        string dec = indReq.Decision.Trim();
                        if (string.Equals(dec, "mark_thank_you_played", StringComparison.OrdinalIgnoreCase))
                        {
                            targetProf.ThankYouScenePlayed = true;
                            Systems.GrownChildren.GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(targetProf, refreshAssetsAndNpc: false);
                        }
                        else if (string.Equals(dec, "mark_big_cottage_celebration_played", StringComparison.OrdinalIgnoreCase))
                        {
                            targetProf.BigCottageCelebrationPlayed = true;
                            Systems.GrownChildren.GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(targetProf, refreshAssetsAndNpc: false);
                        }
                        else if (dec is "approve_big_cottage" or "defer_big_cottage" or "keep_small_cottage")
                        {
                            Systems.GrownChildren.GrownChildEconomyService.Instance.ApplyBigCottageDecision(
                                indReq.ChildNpcId, dec, e.FromPlayerID, showFeedbackToLocalPlayer: false);
                        }
                        else if (dec is "approve_parent_loan_1000" or "defer_parent_loan" or "repay_parent_loan")
                        {
                            bool loanApplied = Systems.GrownChildren.GrownChildEconomyService.Instance.ApplyParentLoanDecision(
                                indReq.ChildNpcId, dec, e.FromPlayerID, showFeedbackToLocalPlayer: false);
                            // GC-01: el farmhand ya pago el prestamo localmente; si el host lo rechaza, se devuelve el oro.
                            if (!loanApplied && string.Equals(dec, "approve_parent_loan_1000", StringComparison.OrdinalIgnoreCase))
                                SendChildTransferRefund(e.FromPlayerID, Systems.GrownChildren.GrownChildEconomyService.ParentLoanAmountGold, 0, 0);
                        }
                        else if (dec is "approve_coop" or "approve_barn" or "approve_big_coop" or "approve_deluxe_coop"
                            or "approve_big_barn" or "approve_deluxe_barn" or "defer_ranch" or "not_now_ranch")
                        {
                            Systems.GrownChildren.GrownChildRanchService.Instance.ApplyRanchDecision(
                                indReq.ChildNpcId, dec, e.FromPlayerID, showFeedbackToLocalPlayer: false);
                        }
                        else if (dec is "approve_marriage" or "defer_marriage" or "decline_marriage" or "complete_wedding")
                        {
                            Systems.GrownChildren.GrownChildMarriageService.Instance.ApplyMarriageDecision(
                                indReq.ChildNpcId, dec, e.FromPlayerID, showFeedbackToLocalPlayer: false);
                        }
                        else if (dec is "accept_child_dinner" or "defer_child_dinner" or "complete_child_dinner"
                            or "complete_child_dinner_mail" or "complete_child_birthday" or "complete_child_birthday_mail"
                            or "send_child_birthday_cake_mail")
                        {
                            Systems.GrownChildren.GrownChildCelebrationsService.Instance.ApplyCelebrationDecisionFromCoop(
                                indReq.ChildNpcId, dec, e.FromPlayerID);
                        }
                        else if (string.Equals(dec, "sell_old_cottage", StringComparison.OrdinalIgnoreCase))
                        {
                            // v9.1.1 (Q04) Farmhand owner sells the parked old cottage from the Hub; same Host checks
                            Systems.GrownChildren.GrownChildIndependenceService.Instance.TrySellParkedOldCottage(
                                indReq.ChildNpcId, showLocalFeedback: false, notifyFarmhandId: e.FromPlayerID);
                        }
                        else if (dec is "accept_expansion" or "defer_expansion" or "decline_expansion")
                        {
                            Systems.GrownChildren.GrownChildExpansionService.Instance.ApplyExpansionDecision(
                                indReq.ChildNpcId, dec, e.FromPlayerID, showFeedbackToLocalPlayer: false);
                        }
                        else
                        {
                            Systems.GrownChildren.GrownChildIndependenceService.Instance.ApplyIndependenceDecision(
                                indReq.ChildNpcId, dec, e.FromPlayerID, showFeedbackToLocalPlayer: false);
                        }
                    }
                    else if (indReq != null && string.Equals(indReq.Decision?.Trim(), "approve_parent_loan_1000", StringComparison.OrdinalIgnoreCase))
                    {
                        // GC-01: perfil inexistente o dueno distinto: devolver el oro ya descontado en el cliente.
                        SendChildTransferRefund(e.FromPlayerID, Systems.GrownChildren.GrownChildEconomyService.ParentLoanAmountGold, 0, 0);
                    }
                }
                break;

            default:
                return HandleGrownChildZoneMessage(e);
        }
        return true;
    }

    private bool HandleGrownChildZoneMessage(ModMessageReceivedEventArgs e)
    {
        switch (e.Type)
        {
            case MsgSetChildMiniFarmZone:
                if (Context.IsMainPlayer)
                {
                    var zoneReq = e.ReadAs<ChildMiniFarmZoneMessage>();
                    if (zoneReq != null && !string.IsNullOrWhiteSpace(zoneReq.ChildNpcId)
                        && Systems.GrownChildren.GrownChildRegistryService.Instance.TryGetProfile(zoneReq.ChildNpcId, out var zProf)
                        && zProf != null)
                    {
                        if (zProf.OwnerFarmerId != e.FromPlayerID)
                        {
                            ModEntry.ModMonitor?.Log($"[GrownChildren][Sync] Rejected zone request for '{zProf.DisplayName}' from non-owner peer {e.FromPlayerID} (owner={zProf.OwnerFarmerId}).", LogLevel.Info);
                            SendPrivateNotice(e.FromPlayerID, Utilities.I18n.Get("grown_child.coop.not_owner_error"), isError: true);
                            Systems.GrownChildren.GrownChildRegistryService.Instance.BroadcastAllProfilesToFarmhands(e.FromPlayerID);
                            break;
                        }

                        void RejectZoneAndRollback(string noticeKeyOrText, bool isRawText = false)
                        {
                            string notice = isRawText ? noticeKeyOrText : Utilities.I18n.Get(noticeKeyOrText);
                            if (!string.IsNullOrWhiteSpace(notice))
                                SendPrivateNotice(e.FromPlayerID, notice, isError: true);
                            // v9.3.1 (P2-14): Roll back the Farmhand without unnecessary disk write or broadcast to other peers.
                            Systems.GrownChildren.GrownChildRegistryService.Instance.BroadcastAllProfilesToFarmhands(e.FromPlayerID);
                        }

                        const int minValidZoneTiles = 4;
                        Rectangle validatedRect = Rectangle.Empty;
                        List<Systems.GrownChildren.TerritoryColoredZone>? validatedColoredZones = null;
                        bool clearZone = zoneReq.Clear;
                        string? requestedTerritoryLoc = zoneReq.IsTerritoryBounds && !string.IsNullOrWhiteSpace(zoneReq.TargetLocationName)
                            ? zoneReq.TargetLocationName.Trim()
                            : null;
                        bool rejected = false;

                        if (!clearZone)
                        {
                            // Resolve the exact target location on the Host (reject if missing/unloaded)
                            var hostLoc = requestedTerritoryLoc != null
                                ? Game1.getLocationFromName(requestedTerritoryLoc)
                                : Systems.GrownChildren.GrownChildTerritoryHelper.ResolveTerritoryLocation(zProf);
                            if (hostLoc == null)
                            {
                                ModEntry.ModMonitor?.Log($"[GrownChildren][Sync] Rejected zone request for '{zProf.DisplayName}': location '{requestedTerritoryLoc ?? zProf.EffectiveTerritoryLocationName}' is not loaded on Host.", LogLevel.Info);
                                RejectZoneAndRollback("grown_child.territory.map_unavailable");
                                break;
                            }

                            int mapW = hostLoc.map?.Layers?.Count > 0 ? hostLoc.map.Layers[0].LayerWidth : 80;
                            int mapH = hostLoc.map?.Layers?.Count > 0 ? hostLoc.map.Layers[0].LayerHeight : 65;
                            bool hostLocBuildable = hostLoc.IsBuildableLocation();

                            if (zoneReq.IsTerritoryBounds && zoneReq.ColoredZones != null)
                            {
                                bool clientSentColoredZones = zoneReq.ColoredZones.Count > 0;
                                validatedColoredZones = new List<Systems.GrownChildren.TerritoryColoredZone>();
                                int maxZones = Systems.GrownChildren.ChildTerritoryData.MaxColoredZones;
                                for (int i = 0; i < zoneReq.ColoredZones.Count && validatedColoredZones.Count < maxZones; i++)
                                {
                                    var z = zoneReq.ColoredZones[i];
                                    if (z == null || z.Width <= 0 || z.Height <= 0)
                                        continue;

                                    string normKind = Systems.GrownChildren.TerritoryColoredZone.NormalizeKind(z.Kind);
                                    if (!hostLocBuildable
                                        && (normKind == Systems.GrownChildren.TerritoryColoredZone.KindRanch
                                            || normKind == Systems.GrownChildren.TerritoryColoredZone.KindBuildings))
                                    {
                                        continue;
                                    }

                                    int zx = Math.Clamp(z.X, 0, Math.Max(0, mapW - 1));
                                    int zy = Math.Clamp(z.Y, 0, Math.Max(0, mapH - 1));
                                    int zw = Math.Clamp(z.Width, 0, Math.Max(0, mapW - zx));
                                    int zh = Math.Clamp(z.Height, 0, Math.Max(0, mapH - zy));
                                    if (zw < 1 || zh < 1)
                                        continue;

                                    int assignableCount = 0;
                                    bool hitsWarpOrDoor = false;
                                    for (int ty = zy; ty < zy + zh && !hitsWarpOrDoor; ty++)
                                    {
                                        for (int tx = zx; tx < zx + zw; tx++)
                                        {
                                            if (Systems.GrownChildren.GrownChildTerritoryHelper.IsWarpOrDoorTile(hostLoc, tx, ty))
                                            {
                                                hitsWarpOrDoor = true;
                                                break;
                                            }
                                            if (!Systems.GrownChildren.GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(hostLoc, zProf, tx, ty)
                                                && Systems.GrownChildren.GrownChildTerritoryHelper.IsExpansionZoneTileAssignable(hostLoc, tx, ty))
                                                assignableCount++;
                                        }
                                    }

                                    if (hitsWarpOrDoor)
                                    {
                                        ModEntry.ModMonitor?.Log($"[GrownChildren][Sync] Rejected colored zone ({zx},{zy} {zw}x{zh}) for '{zProf.DisplayName}': covers warp/door.", LogLevel.Info);
                                        RejectZoneAndRollback("grown_child.territory.warp_blocked");
                                        rejected = true;
                                        break;
                                    }
                                    if (assignableCount < minValidZoneTiles)
                                    {
                                        ModEntry.ModMonitor?.Log($"[GrownChildren][Sync] Rejected colored zone ({zx},{zy} {zw}x{zh}) for '{zProf.DisplayName}': only {assignableCount}/{minValidZoneTiles} assignable tiles.", LogLevel.Info);
                                        RejectZoneAndRollback("grown_child.farm_zone.need_min_tiles");
                                        rejected = true;
                                        break;
                                    }

                                    validatedColoredZones.Add(new Systems.GrownChildren.TerritoryColoredZone
                                    {
                                        Kind = normKind,
                                        X = zx,
                                        Y = zy,
                                        Width = zw,
                                        Height = zh
                                    });
                                }

                                if (rejected)
                                    break;

                                if (clientSentColoredZones && validatedColoredZones.Count == 0)
                                {
                                    ModEntry.ModMonitor?.Log($"[GrownChildren][Sync] Rejected colored zones for '{zProf.DisplayName}' on '{hostLoc.NameOrUniqueName}': all zones filtered out (Buildable={hostLocBuildable}).", LogLevel.Info);
                                    RejectZoneAndRollback("grown_child.territory.zones.non_buildable_tip");
                                    break;
                                }

                                if (validatedColoredZones.Count > 0)
                                {
                                    // v9.2.1 Host ALWAYS derives Bounds from validatedColoredZones (never trusts client X/Y/W/H)
                                    validatedRect = Systems.GrownChildren.GrownChildTerritoryHelper.ComputeBoundingRect(validatedColoredZones);
                                }
                                else
                                {
                                    int cx = Math.Clamp(zoneReq.X, 0, Math.Max(0, mapW - 1));
                                    int cy = Math.Clamp(zoneReq.Y, 0, Math.Max(0, mapH - 1));
                                    int cw = Math.Clamp(zoneReq.Width, 0, Math.Max(0, mapW - cx));
                                    int ch = Math.Clamp(zoneReq.Height, 0, Math.Max(0, mapH - cy));
                                    if (cw >= 1 && ch >= 1)
                                        validatedRect = new Rectangle(cx, cy, cw, ch);
                                    else
                                        clearZone = true;
                                }
                            }
                            else
                            {
                                int cx = Math.Clamp(zoneReq.X, 0, Math.Max(0, mapW - 1));
                                int cy = Math.Clamp(zoneReq.Y, 0, Math.Max(0, mapH - 1));
                                int cw = Math.Clamp(zoneReq.Width, 0, Math.Max(0, mapW - cx));
                                int ch = Math.Clamp(zoneReq.Height, 0, Math.Max(0, mapH - cy));
                                if (cw >= 1 && ch >= 1)
                                    validatedRect = new Rectangle(cx, cy, cw, ch);
                                else
                                    clearZone = true;
                            }

                            // Legacy single-rect territory bounds validation (warp/door + MinValidTiles >= 4)
                            if (!clearZone && zoneReq.IsTerritoryBounds && (validatedColoredZones == null || validatedColoredZones.Count == 0))
                            {
                                int assignableCount = 0;
                                bool hitsWarpOrDoor = false;
                                for (int ty = validatedRect.Top; ty < validatedRect.Bottom && !hitsWarpOrDoor; ty++)
                                {
                                    for (int tx = validatedRect.Left; tx < validatedRect.Right; tx++)
                                    {
                                        if (Systems.GrownChildren.GrownChildTerritoryHelper.IsWarpOrDoorTile(hostLoc, tx, ty))
                                        {
                                            hitsWarpOrDoor = true;
                                            break;
                                        }
                                        if (!Systems.GrownChildren.GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(hostLoc, zProf, tx, ty)
                                            && Systems.GrownChildren.GrownChildTerritoryHelper.IsExpansionZoneTileAssignable(hostLoc, tx, ty))
                                            assignableCount++;
                                    }
                                }

                                if (hitsWarpOrDoor)
                                {
                                    ModEntry.ModMonitor?.Log($"[GrownChildren][Sync] Rejected territory rect {validatedRect} for '{zProf.DisplayName}': covers warp/door.", LogLevel.Info);
                                    RejectZoneAndRollback("grown_child.territory.warp_blocked");
                                    break;
                                }
                                if (assignableCount < minValidZoneTiles)
                                {
                                    ModEntry.ModMonitor?.Log($"[GrownChildren][Sync] Rejected territory rect {validatedRect} for '{zProf.DisplayName}': only {assignableCount}/{minValidZoneTiles} assignable tiles.", LogLevel.Info);
                                    RejectZoneAndRollback("grown_child.farm_zone.need_min_tiles");
                                    break;
                                }
                            }

                            // v9.3.1 (P1-3): Mini-Farm zone validation parity on Host (warps/doors + entrance margin + MinValidTiles >= 4)
                            if (!clearZone && !zoneReq.IsTerritoryBounds)
                            {
                                int validMiniFarmTiles = 0;
                                bool hitsWarpOrDoor = false;
                                bool hasOwnTerritoryBounds = zProf.Territory != null && zProf.Territory.HasBounds;
                                for (int ty = validatedRect.Top; ty < validatedRect.Bottom && !hitsWarpOrDoor; ty++)
                                {
                                    for (int tx = validatedRect.Left; tx < validatedRect.Right; tx++)
                                    {
                                        if (Systems.GrownChildren.GrownChildTerritoryHelper.IsWarpOrDoorTile(hostLoc, tx, ty))
                                        {
                                            hitsWarpOrDoor = true;
                                            break;
                                        }
                                        if (hasOwnTerritoryBounds && !Systems.GrownChildren.GrownChildTerritoryHelper.IsTileInsideTerritory(zProf, new Point(tx, ty)))
                                            continue;
                                        if (!Systems.GrownChildren.GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(hostLoc, zProf, tx, ty)
                                            && Systems.GrownChildren.GrownChildMiniFarmService.IsTileValidForMiniFarmZonePreview(hostLoc, new Vector2(tx, ty), zProf.ChildNpcId))
                                        {
                                            validMiniFarmTiles++;
                                        }
                                    }
                                }

                                if (hitsWarpOrDoor)
                                {
                                    ModEntry.ModMonitor?.Log($"[GrownChildren][Sync] Rejected mini-farm rect {validatedRect} for '{zProf.DisplayName}': covers warp/door.", LogLevel.Info);
                                    RejectZoneAndRollback("grown_child.territory.warp_blocked");
                                    break;
                                }
                                if (validMiniFarmTiles < minValidZoneTiles)
                                {
                                    ModEntry.ModMonitor?.Log($"[GrownChildren][Sync] Rejected mini-farm rect {validatedRect} for '{zProf.DisplayName}': only {validMiniFarmTiles}/{minValidZoneTiles} usable tiles.", LogLevel.Info);
                                    RejectZoneAndRollback("grown_child.farm_zone.need_min_tiles");
                                    break;
                                }
                            }
                        }

                        // v9.2.1 Host revalidation against every other child's territory/zones zone-by-zone
                        string overlapLoc = requestedTerritoryLoc ?? zProf.EffectiveTerritoryLocationName;
                        if (!clearZone)
                        {
                            string zoneConflictName = string.Empty;
                            bool overlapsOther = false;
                            if (validatedColoredZones != null && validatedColoredZones.Count > 0)
                            {
                                for (int i = 0; i < validatedColoredZones.Count; i++)
                                {
                                    if (Systems.GrownChildren.GrownChildTerritoryHelper.DoesRectOverlapAnyOtherChildZone(
                                        overlapLoc, validatedColoredZones[i].ToRectangle(), zProf.ChildNpcId, out zoneConflictName))
                                    {
                                        overlapsOther = true;
                                        break;
                                    }
                                }
                            }
                            else
                            {
                                overlapsOther = Systems.GrownChildren.GrownChildTerritoryHelper.DoesRectOverlapAnyOtherChildZone(
                                    overlapLoc, validatedRect, zProf.ChildNpcId, out zoneConflictName);
                            }

                            if (overlapsOther)
                            {
                                ModEntry.ModMonitor?.Log($"[GrownChildren][Sync] Rejected {(zoneReq.IsTerritoryBounds ? "territory" : "mini-farm")} rectangle {validatedRect} for '{zProf.DisplayName}' on '{overlapLoc}': overlaps '{zoneConflictName}'.", LogLevel.Info);
                                RejectZoneAndRollback(
                                    Utilities.I18n.Get("grown_child.territory.overlap_blocked", new { siblingName = zoneConflictName }),
                                    isRawText: true);
                                break;
                            }
                        }

                        if (zoneReq.IsTerritoryBounds)
                        {
                            bool ok = Systems.GrownChildren.GrownChildIndependenceService.Instance.ApplyTerritoryBoundsAssignment(
                                zProf,
                                clearZone ? Rectangle.Empty : validatedRect,
                                clear: clearZone,
                                actingFarmer: Game1.GetPlayer(e.FromPlayerID, onlyOnline: false),
                                showLocalFeedback: false,
                                targetLocationName: requestedTerritoryLoc,
                                coloredZones: clearZone ? null : validatedColoredZones);
                            if (!ok)
                            {
                                ModEntry.ModMonitor?.Log($"[GrownChildren][Sync] ApplyTerritoryBoundsAssignment rejected request from peer {e.FromPlayerID} for '{zProf.DisplayName}' on '{overlapLoc}'; rolling back Farmhand.", LogLevel.Info);
                                RejectZoneAndRollback("grown_child.territory.map_unavailable");
                            }
                        }
                        else
                        {
                            Systems.GrownChildren.GrownChildMiniFarmService.Instance.ApplyMiniFarmZoneAssignment(
                                zProf,
                                clearZone ? Rectangle.Empty : validatedRect,
                                clear: clearZone,
                                markPrompted: zoneReq.MarkPrompted,
                                actingFarmer: Game1.GetPlayer(e.FromPlayerID, onlyOnline: false),
                                showLocalFeedback: false);
                        }
                    }
                }
                break;
            default: return HandleGrownChildRanchAndTerritoryMessage(e);
        }
        return true;
    }

    /// <summary>Last part of <see cref="HandleGrownChildMessage"/>: ranch placement and territory actions.</summary>
    private bool HandleGrownChildRanchAndTerritoryMessage(ModMessageReceivedEventArgs e)
    {
        switch (e.Type)
        {
            case MsgSetChildRanchPlacement:
                if (Context.IsMainPlayer)
                {
                    var ranchReq = e.ReadAs<ChildRanchPlacementMessage>();
                    if (ranchReq != null && !string.IsNullOrWhiteSpace(ranchReq.ChildNpcId)
                        && Systems.GrownChildren.GrownChildRegistryService.Instance.TryGetProfile(ranchReq.ChildNpcId, out var rProf)
                        && rProf != null
                        && rProf.OwnerFarmerId == e.FromPlayerID)
                    {
                        var hostLoc = Systems.GrownChildren.GrownChildTerritoryHelper.ResolveTerritoryLocation(rProf);
                        int mapW = hostLoc?.map?.Layers?.Count > 0 ? hostLoc.map.Layers[0].LayerWidth : 80;
                        int mapH = hostLoc?.map?.Layers?.Count > 0 ? hostLoc.map.Layers[0].LayerHeight : 65;

                        if (ranchReq.IsMoveBuilding)
                        {
                            // Exact building host map & bounds are validated inside ApplyMoveOwnedBuildingFromCoop
                            Point newPos = new(Math.Max(0, ranchReq.TileX), Math.Max(0, ranchReq.TileY));
                            Systems.GrownChildren.GrownChildEstateBuilderService.Instance.ApplyMoveOwnedBuildingFromCoop(
                                rProf,
                                ranchReq.OldTileX,
                                ranchReq.OldTileY,
                                ranchReq.BuildingIndoorsName,
                                newPos,
                                e.FromPlayerID);
                            break;
                        }

                        string cleanKind = string.Equals(ranchReq.BuildingKind, "Barn", StringComparison.OrdinalIgnoreCase)
                            ? "Barn"
                            : "Coop";
                        Point chosen = new(-1, -1);
                        if (!ranchReq.UseAutoSpot)
                        {
                            chosen = new Point(
                                Math.Clamp(ranchReq.TileX, 0, Math.Max(0, mapW - 1)),
                                Math.Clamp(ranchReq.TileY, 0, Math.Max(0, mapH - 1)));
                        }

                        Systems.GrownChildren.GrownChildRanchService.Instance.ApplyRanchPlacementAndDispatchToRobin(
                            rProf,
                            cleanKind,
                            chosen,
                            useAutoSpot: ranchReq.UseAutoSpot,
                            actingFarmer: Game1.GetPlayer(e.FromPlayerID, onlyOnline: false),
                            showLocalFeedback: false,
                            prePaidCopayGold: Math.Max(0, ranchReq.CopayGold),
                            prePaidCopayWood: Math.Max(0, ranchReq.CopayWood),
                            prePaidCopayStone: Math.Max(0, ranchReq.CopayStone));
                    }
                    else if (ranchReq != null && !ranchReq.IsMoveBuilding
                        && (ranchReq.CopayGold > 0 || ranchReq.CopayWood > 0 || ranchReq.CopayStone > 0))
                    {
                        // GC-01 (symmetric to MsgChildTerritoryAction): missing profile or foreign owner -> refund the co-pay
                        // the Farmhand already paid on their client.
                        SendChildTransferRefund(e.FromPlayerID, Math.Max(0, ranchReq.CopayGold), Math.Max(0, ranchReq.CopayWood), Math.Max(0, ranchReq.CopayStone));
                    }
                }
                break;

            case MsgChildTerritoryAction:
                if (Context.IsMainPlayer)
                {
                    var actReq = e.ReadAs<ChildTerritoryActionMessage>();
                    if (actReq != null && !string.IsNullOrWhiteSpace(actReq.ChildNpcId)
                        && Systems.GrownChildren.GrownChildRegistryService.Instance.TryGetProfile(actReq.ChildNpcId, out var aProf)
                        && aProf != null
                        && aProf.OwnerFarmerId == e.FromPlayerID)
                    {
                        if (string.Equals(actReq.ActionKind, "donate", StringComparison.OrdinalIgnoreCase))
                        {
                            Systems.GrownChildren.GrownChildEstateBuilderService.Instance.ApplyMaterialDonationOnHost(
                                aProf, actReq.WoodAmount, actReq.StoneAmount, out int backWood, out int backStone);
                            // GC-01 + v9.3.11: el donante ya perdio los objetos; lo rechazado o lo que no cabe se le devuelve.
                            if (backWood > 0 || backStone > 0)
                                SendChildTransferRefund(e.FromPlayerID, 0, backWood, backStone);
                        }
                        else if (string.Equals(actReq.ActionKind, "set_task", StringComparison.OrdinalIgnoreCase))
                        {
                            Systems.GrownChildren.GrownChildEstateBuilderService.Instance.ApplySetTaskEnabledOnHost(
                                aProf, actReq.TaskId, actReq.TaskEnabled, e.FromPlayerID);
                        }
                        else if (string.Equals(actReq.ActionKind, "set_clear_entire_map", StringComparison.OrdinalIgnoreCase))
                        {
                            Systems.GrownChildren.GrownChildEstateBuilderService.Instance.ApplySetClearEntireMapOnHost(
                                aProf, actReq.TaskEnabled, e.FromPlayerID);
                        }
                        else if (string.Equals(actReq.ActionKind, "ranch_strategy", StringComparison.OrdinalIgnoreCase))
                        {
                            // QA Fix B (Q14): real success / error reported privately to the Farmhand by the Host method
                            var senderFarmer = Game1.GetPlayer(e.FromPlayerID, onlyOnline: false);
                            Systems.GrownChildren.GrownChildRanchService.Instance.ApplyNonBuildableRanchStrategyOnHost(
                                aProf, actReq.TextPayload, senderFarmer, showLocalFeedback: false, notifyFarmerId: e.FromPlayerID);
                        }
                        else if (string.Equals(actReq.ActionKind, "branch_name", StringComparison.OrdinalIgnoreCase))
                        {
                            Systems.GrownChildren.GrownChildBranchSignService.Instance.ApplyBranchNameOnHost(
                                aProf, actReq.TextPayload, actReq.TaskEnabled);
                        }
                        else if (string.Equals(actReq.ActionKind, "zone_buildings_move", StringComparison.OrdinalIgnoreCase))
                        {
                            // v9.2.2 Host revalidates candidates, zones and footprints; result reported privately
                            Systems.GrownChildren.GrownChildEstateBuilderService.ApplyZoneBuildingRelocationOnHost(
                                aProf.ChildNpcId, showLocalFeedback: false, notifyFarmerId: e.FromPlayerID);
                        }
                    }
                    else if (actReq != null && string.Equals(actReq.ActionKind, "donate", StringComparison.OrdinalIgnoreCase))
                    {
                        // GC-01: perfil inexistente o dueno distinto: devolver los materiales ya retirados del cliente.
                        SendChildTransferRefund(e.FromPlayerID, 0, actReq.WoodAmount, actReq.StoneAmount);
                    }
                    else if (actReq != null)
                    {
                        // QA Fix B (Q14): missing profile or foreign owner -> a real error instead of silence
                        ModEntry.ModMonitor?.Log($"[GrownChildren][Sync] Rejected '{actReq.ActionKind}' for '{actReq.ChildNpcId}' from {e.FromPlayerID}: profile missing or not the owner.", LogLevel.Info);
                        SendPrivateNotice(e.FromPlayerID, Utilities.I18n.Get("grown_child.coop.not_owner_error"), isError: true);
                    }
                }
                break;

            default:
                return false;
        }
        return true;
    }

    /// <summary>
    /// v9.0.2: the host builds chat tokens in ITS language, so a farmhand playing in another language
    /// received "{farm}" as "la granja X" / "X Farm". Rebuild that token in the receiver's language.
    /// Raw-name convention (vignettes/greetings send the bare farm name) is language-neutral and kept as-is.
    /// </summary>
    private static Dictionary<string, string>? RelocalizeFarmToken(Dictionary<string, string>? tokens, string activeLang)
    {
        if (tokens == null || tokens.Count == 0)
            return tokens;

        string? farmKey = null;
        foreach (var key in tokens.Keys)
        {
            if (string.Equals(key, "{farm}", StringComparison.OrdinalIgnoreCase))
            {
                farmKey = key;
                break;
            }
        }
        if (farmKey == null)
            return tokens;

        string hostValue = tokens[farmKey] ?? string.Empty;
        string rawFarm = (Game1.MasterPlayer?.farmName?.Value ?? Game1.player?.farmName?.Value ?? string.Empty).Trim();
        if (rawFarm.Length > 0 && string.Equals(hostValue.Trim(), rawFarm, StringComparison.Ordinal))
            return tokens;

        var copy = new Dictionary<string, string>(tokens, StringComparer.OrdinalIgnoreCase)
        {
            [farmKey] = Utilities.AssetLocalizationService.FormatFarmLabel(rawFarm, activeLang)
        };
        return copy;
    }

    private static string ApplyBanterTokens(
        string template,
        Dictionary<string, string>? tokens,
        string enFallback,
        string hostFallback)
    {
        if (string.IsNullOrWhiteSpace(template))
            return !string.IsNullOrWhiteSpace(hostFallback) ? hostFallback : enFallback;

        string rendered = template;
        if (tokens != null)
        {
            foreach (var (key, val) in tokens)
            {
                if (string.IsNullOrWhiteSpace(key)) continue;
                rendered = Utilities.AssetLocalizationService.PutToken(rendered, key, val);
            }
        }
        return rendered;
    }
}
