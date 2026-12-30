namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

/// <summary>
/// v6.4.0 Companion Gift Reactions:
/// When the player gifts an item to another villager, an active companion or spouse within <= 6.5 tiles
/// reacts with playful affectionate jealousy (if partner/spouse) or a relationship/personality-aware comment.
/// Zero new Harmony patches (hooked into existing DialogueBypassPatches.CheckAction_Postfix).
/// </summary>
public sealed class CompanionGiftReactionService
{
    public static CompanionGiftReactionService Instance { get; } = new();

    private const float MaxReactionDistanceTiles = 6.5f;

    private readonly HashSet<string> _reactedToday = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> NamedPartnerKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Abigail", "Sebastian", "Haley", "Penny", "Shane", "Elliott", "Leah",
        "Harvey", "Maru", "Sam", "Alex", "Emily", "Krobus", "Sophia",
        "Claire", "Lance", "Victor", "Olivia"
    };

    private static readonly Dictionary<string, string> NamedFriendPairKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Abigail|Pierre"] = "gift_react.friend.abigail_pierre",
        ["Abigail|Sebastian"] = "gift_react.friend.abigail_sebastian",
        ["Shane|Jas"] = "gift_react.friend.shane_jas",
        ["Shane|Marnie"] = "gift_react.friend.shane_marnie",
        ["Haley|Emily"] = "gift_react.friend.haley_emily",
        ["Emily|Haley"] = "gift_react.friend.emily_haley",
        ["Robin|Demetrius"] = "gift_react.friend.robin_demetrius",
        ["Robin|Maru"] = "gift_react.friend.robin_maru",
        ["Robin|Sebastian"] = "gift_react.friend.robin_sebastian",
        ["Maru|Robin"] = "gift_react.friend.maru_robin",
        ["Maru|Demetrius"] = "gift_react.friend.maru_demetrius",
        ["Maru|Penny"] = "gift_react.friend.maru_penny",
        ["Sebastian|Sam"] = "gift_react.friend.sebastian_sam",
        ["Sebastian|Abigail"] = "gift_react.friend.sebastian_abigail",
        ["Sam|Sebastian"] = "gift_react.friend.sam_sebastian",
        ["Sam|Vincent"] = "gift_react.friend.sam_vincent",
        ["Penny|Pam"] = "gift_react.friend.penny_pam",
        ["Penny|Jas"] = "gift_react.friend.penny_jas",
        ["Leah|Elliott"] = "gift_react.friend.leah_elliott",
        ["Elliott|Leah"] = "gift_react.friend.elliott_leah",
        ["Alex|George"] = "gift_react.friend.alex_george",
        ["Alex|Evelyn"] = "gift_react.friend.alex_evelyn",
        ["Harvey|Maru"] = "gift_react.friend.harvey_maru",
        ["Marnie|Jas"] = "gift_react.friend.marnie_jas",
        ["Marnie|Shane"] = "gift_react.friend.marnie_shane",
        ["Caroline|Abigail"] = "gift_react.friend.caroline_abigail",
        ["Sophia|Victor"] = "gift_react.friend.sophia_victor",
        ["Victor|Olivia"] = "gift_react.friend.victor_olivia",
        ["Olivia|Victor"] = "gift_react.friend.olivia_victor"
    };

    private CompanionGiftReactionService() { }

    public void ResetDaily()
    {
        _reactedToday.Clear();
    }

    public void ResetAll()
    {
        _reactedToday.Clear();
    }

    public void CancelIfDisabled(ActionsConfig cfg)
    {
        if (cfg == null) return;
        if (!cfg.EnableMod || !cfg.EnableOtherNpcGiftReactions)
        {
            _reactedToday.Clear();
        }
    }

    /// <summary>
    /// Called from DialogueBypassPatches.CheckAction_Postfix when the player gives a gift to a villager.
    /// </summary>
    public bool TryReactToGiftGiven(Farmer giver, NPC recipient, string? itemDisplayName = null, bool isTestOverride = false, StardewValley.Object? giftedItem = null)
    {
        if (!isTestOverride)
        {
            SpouseJealousyService.Instance.NotifyGiftGivenToVillager(giver, recipient, giftedItem, itemDisplayName);
        }

        var cfg = ModEntry.Config;
        if (!isTestOverride)
        {
            if (cfg == null || !cfg.EnableMod || !cfg.EnableOtherNpcGiftReactions || cfg.QuietPhotoMode)
                return false;
        }

        if (!Context.IsWorldReady || giver == null || recipient == null || recipient.currentLocation == null)
            return false;
        if (Game1.eventUp || Game1.isFestival())
            return false;

        GameLocation loc = recipient.currentLocation;
        // v9.5.0 (S-06): no witness reactions on Umbra maps / to Umbra recipients until Eternal Dawn
        if (UmbraPreDawnGate.IsSuppressedContext(loc, recipient))
            return false;
        NPC? companion = FindEligibleWitnessCompanion(giver, recipient, loc, isTestOverride);
        if (companion == null || UmbraPreDawnGate.IsSuppressedNpc(companion))
            return false;

        return DispatchReaction(giver, companion, recipient, itemDisplayName, isTestOverride);
    }

    /// <summary>
    /// QA command entry point: vb_test_gift_react [companionName] [recipientName]
    /// </summary>
    public bool TryTriggerTestGiftReaction(string? companionName, string? recipientName, out string report)
    {
        if (!Context.IsWorldReady || Game1.player?.currentLocation == null)
        {
            report = "You must be in a loaded game world to test companion gift reactions.";
            return false;
        }

        Farmer giver = Game1.player;
        GameLocation loc = giver.currentLocation;

        NPC? companion = null;
        if (!string.IsNullOrWhiteSpace(companionName))
        {
            companion = Game1.getCharacterFromName(companionName.Trim());
            if (companion == null)
            {
                report = $"Companion '{companionName}' not found.";
                return false;
            }
        }
        else
        {
            companion = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(giver.UniqueMultiplayerID);
            if (companion == null && !string.IsNullOrWhiteSpace(giver.spouse))
                companion = Game1.getCharacterFromName(giver.spouse);
            if (companion == null && loc.characters != null)
            {
                foreach (var ch in loc.characters)
                {
                    if (ch != null && ch.IsVillager && !ch.IsInvisible && !ch.isSleeping.Value)
                    {
                        companion = ch;
                        break;
                    }
                }
            }
        }

        if (companion == null)
        {
            report = "No active companion, spouse, or villager found on this map. Pass names: vb_test_gift_react Abigail Pierre";
            return false;
        }

        NPC? recipient = null;
        if (!string.IsNullOrWhiteSpace(recipientName))
        {
            recipient = Game1.getCharacterFromName(recipientName.Trim());
            if (recipient == null)
            {
                report = $"Recipient '{recipientName}' not found.";
                return false;
            }
        }
        else if (loc.characters != null)
        {
            foreach (var ch in loc.characters)
            {
                if (ch != null && ch.IsVillager && !string.Equals(ch.Name, companion.Name, StringComparison.OrdinalIgnoreCase))
                {
                    recipient = ch;
                    break;
                }
            }
        }

        recipient ??= Game1.getCharacterFromName(
            string.Equals(companion.Name, "Pierre", StringComparison.OrdinalIgnoreCase) ? "Robin" : "Pierre");

        if (recipient == null)
        {
            report = "Could not find a recipient villager to simulate gifting.";
            return false;
        }

        bool isPartner = IsPartnerOrSpouse(giver, companion);
        string text = ResolveReactionLine(giver, companion, recipient, isPartner, itemDisplayName: null);
        DispatchReaction(giver, companion, recipient, itemDisplayName: null, isTestOverride: true);
        report = $"Triggered {(isPartner ? "partner" : "friend")} gift reaction: {companion.Name} -> {recipient.Name}: \"{text}\"";
        return true;
    }

    private NPC? FindEligibleWitnessCompanion(Farmer giver, NPC recipient, GameLocation loc, bool isTestOverride)
    {
        if (loc.characters == null || loc.characters.Count == 0)
            return null;

        NPC? bestCompanion = null;
        float bestDist = float.MaxValue;
        bool bestIsManaged = false;

        for (int i = 0; i < loc.characters.Count; i++)
        {
            NPC? ch = loc.characters[i];
            if (ch == null || !ch.IsVillager || ch.IsInvisible || ch.isSleeping.Value)
                continue;
            if (string.Equals(ch.Name, recipient.Name, StringComparison.OrdinalIgnoreCase))
                continue;

            bool isManaged = NpcActionExecutor.Instance.IsManagedCompanion(ch.Name);
            bool isSpouse = IsPartnerOrSpouse(giver, ch);
            if (!isManaged && !isSpouse)
                continue;

            if (!isTestOverride && _reactedToday.Contains(ch.Name))
                continue;

            float distToGiver = Vector2.Distance(ch.Tile, giver.Tile);
            float distToRecipient = Vector2.Distance(ch.Tile, recipient.Tile);
            float minDist = Math.Min(distToGiver, distToRecipient);
            if (minDist > MaxReactionDistanceTiles)
                continue;

            // Prioritize active managed companion over non-following spouse, then nearest
            if (bestCompanion == null || (isManaged && !bestIsManaged) || (isManaged == bestIsManaged && minDist < bestDist))
            {
                bestCompanion = ch;
                bestDist = minDist;
                bestIsManaged = isManaged;
            }
        }

        return bestCompanion;
    }

    private bool DispatchReaction(Farmer giver, NPC companion, NPC recipient, string? itemDisplayName, bool isTestOverride)
    {
        GameLocation? loc = companion.currentLocation ?? recipient.currentLocation ?? giver.currentLocation;
        if (loc == null) return false;

        if (!isTestOverride)
        {
            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, companion, ModEntry.CurrentTick, isTestOverride: false))
                return false;
            _reactedToday.Add(companion.Name);
        }

        bool isPartner = IsPartnerOrSpouse(giver, companion);
        bool isChildRecipient = recipient.Age == NPC.child
            || GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildOrNonRomanticDependent(recipient);
        if (isPartner && isChildRecipient)
            return false;

        string text = ResolveReactionLine(giver, companion, recipient, isPartner, itemDisplayName);
        if (string.IsNullOrWhiteSpace(text))
            return false;

        ModEntry.Memory?.RecordGiftWitnessed(companion.Name, loc.NameOrUniqueName);

        int delayMs = isTestOverride ? 50 : 650;
        DelayedAction.functionAfterDelay(() =>
        {
            try
            {
                if (!Context.IsWorldReady || companion == null) return;
                if (!isTestOverride && ModEntry.Config?.QuietPhotoMode == true) return;

                companion.faceGeneralDirection(recipient.Position);
                companion.doEmote(isPartner ? 12 : 32); // Playful blush/grumble or happy emote
                ModEntry.ConversationBridge.ShowCompanionBubble(companion, text, 4200);
                BubbleBreathingDirector.Instance.RecordSpeech(
                    companion.currentLocation,
                    companion,
                    ModEntry.CurrentTick,
                    4200,
                    isPrioritySpeech: true);
            }
            catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        }, delayMs);

        return true;
    }

    private static bool IsPartnerOrSpouse(Farmer farmer, NPC npc)
    {
        if (farmer == null || npc == null) return false;
        if (!string.IsNullOrWhiteSpace(farmer.spouse)
            && farmer.isMarriedOrRoommates()
            && string.Equals(farmer.spouse, npc.Name, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (farmer.friendshipData.TryGetValue(npc.Name, out var fd) && fd != null)
        {
            return fd.IsMarried() || fd.IsRoommate() || fd.IsDating();
        }
        return false;
    }

    private static string ResolveReactionLine(Farmer giver, NPC companion, NPC recipient, bool isPartner, string? itemDisplayName)
    {
        var tokens = new
        {
            playerName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(companion, giver),
            npcName = companion.displayName ?? companion.Name,
            recipientName = recipient.displayName ?? recipient.Name,
            itemName = string.IsNullOrWhiteSpace(itemDisplayName) ? I18n.Get("common.gift_item") : itemDisplayName
        };

        if (isPartner
            && recipient.Age != NPC.child
            && !GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildOrNonRomanticDependent(recipient))
        {
            if (NamedPartnerKeys.Contains(companion.Name))
            {
                string key = $"gift_react.partner.{companion.Name.ToLowerInvariant()}";
                if (I18n.Has(key))
                    return I18n.Get(key, tokens);
            }

            string fbKey = Game1.random.Next(2) == 0
                ? "gift_react.partner.fallback.v1"
                : "gift_react.partner.fallback.v2";
            return I18n.Get(fbKey, tokens);
        }

        string pairKey = $"{companion.Name}|{recipient.Name}";
        if (NamedFriendPairKeys.TryGetValue(pairKey, out string? specificKey) && I18n.Has(specificKey))
        {
            return I18n.Get(specificKey, tokens);
        }

        string arch = NpcPersonalityDialogueService.GetPersonalityArchetype(companion);
        string archKey = $"gift_react.friend.arch.{arch}";
        if (I18n.Has(archKey))
            return I18n.Get(archKey, tokens);

        return I18n.Get("gift_react.friend.arch.general", tokens);
    }
}
