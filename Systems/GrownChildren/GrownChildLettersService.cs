using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v8.0.0 Expanded mailbox progress-letter and parent-help thank-you letter collection for grown children.
/// Host-authoritative, 0 Harmony, 0 Game1.ticks, 100% save-safe via DynamicMailService / Data/Mail.
/// Enforces a 4-day anti-spam cooldown per child for progress letters while allowing next-day delivery
/// for special parent-help thank-you letters.
/// </summary>
public sealed class GrownChildLettersService
{
    public static GrownChildLettersService Instance { get; } = new();

    private const int ProgressLetterCooldownDays = 4;

    private static readonly string[] AllSupportedLetterIds =
    {
        "year1_home",
        "first_week_cottage",
        "first_savings_milestone",
        "valley_walk_forage",
        "halfway_big_cottage",
        "season_greeting_spring",
        "season_greeting_summer",
        "season_greeting_fall",
        "season_greeting_winter",
        "rancher_animals_joy",
        "married_bliss_update",
        "parent_help_scarecrow",
        "parent_help_sprinkler",
        "parent_help_watering",
        "parent_help_decor",
        FamilyEnvelopeLetterId
    };

    /// <summary>
    /// v9.4.1 Late game: a child with the Big Cottage done and more savings than its plans can use sends part of them home,
    /// once per season. The money leaves the child's own savings; nothing is created.
    /// </summary>
    private const string FamilyEnvelopeLetterId = "family_envelope";
    private const int FamilyEnvelopeMinSavings = 40000;
    private const int FamilyEnvelopePercent = 5;
    private const int FamilyEnvelopeMaxGold = 5000;
    private const int FamilyEnvelopeFirstDay = 8;

    private GrownChildLettersService() { }

    public void OnReturnedToTitle()
    {
        // Stateless service (all state persisted cleanly on GrownChildProfile).
    }

    public void CancelIfDisabled(ActionsConfig? cfg)
    {
        _ = cfg;
    }

    /// <summary>
    /// Runs once each morning on Host to deliver any deferred parent-help letter or evaluate
    /// one eligible progress letter per grown child (max 1 every 4 days).
    /// </summary>
    public void OnDayStarted()
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;
        if (!GrownChildRegistryService.Instance.IsSystemActive)
            return;
        if (ModEntry.Config?.EnableMod == false)
            return;

        var mail = DynamicMailService.Instance;
        if (mail == null)
            return;

        int today = Game1.Date.TotalDays;
        string season = (Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        int bigGoal = GrownChildEconomyService.GetConfiguredBigCottageGoal();

        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
            if (owner == null)
                continue;

            profile.SentProgressLetterIds ??= new List<string>();

            // 1. Deferred parent-help thank-you letter (bypasses 4-day cooldown; delivers this very morning on Host and enforces once-per-season)
            if (!string.IsNullOrWhiteSpace(profile.PendingParentHelpLetterKind))
            {
                string kind = profile.PendingParentHelpLetterKind.Trim().ToLowerInvariant();
                profile.PendingParentHelpLetterKind = string.Empty;
                if (!HasSentParentHelpLetterThisSeason(profile, kind))
                {
                    bool deliverImmediately = owner.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
                    if (TrySendLetterInternal(profile, owner, $"parent_help_{kind}", deliverTodayNow: deliverImmediately, recordCooldown: false, out _))
                    {
                        string seasonStamp = BuildParentHelpSeasonStamp(kind);
                        if (!profile.SentProgressLetterIds.Contains(seasonStamp, StringComparer.OrdinalIgnoreCase))
                            profile.SentProgressLetterIds.Add(seasonStamp);
                    }
                }
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile);
                continue;
            }

            // 2. Anti-spam rule: max 1 progress letter every 4 days per child
            if (profile.LastProgressLetterTotalDay > 0 && today - profile.LastProgressLetterTotalDay < ProgressLetterCooldownDays)
                continue;

            string? chosenLetterId = PickNextEligibleProgressLetterId(profile, today, season, bigGoal);
            if (string.IsNullOrWhiteSpace(chosenLetterId))
                continue;

            if (TrySendLetterInternal(profile, owner, chosenLetterId, deliverTodayNow: false, recordCooldown: true, out _))
            {
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile);
            }
        }
    }

    private static string BuildParentHelpSeasonStamp(string cleanKind)
        => $"parent_help_{cleanKind}_{Game1.currentSeason}_y{Game1.year}";

    public bool HasSentParentHelpLetterThisSeason(GrownChildProfile? profile, string? helpKind)
    {
        if (profile?.SentProgressLetterIds == null || string.IsNullOrWhiteSpace(helpKind))
            return false;
        string cleanKind = helpKind.Trim().ToLowerInvariant();
        string seasonStamp = BuildParentHelpSeasonStamp(cleanKind);
        return profile.SentProgressLetterIds.Contains(seasonStamp, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Immediately queues a next-day parent-help thank-you letter (scarecrow, sprinkler, watering, decor)
    /// into DynamicMailService so the parent wakes up to the surprise letter the very next morning.
    /// Enforces once-per-season per kind to keep it special and spam-free.
    /// </summary>
    public bool QueueParentHelpThankYouLetterForTomorrow(GrownChildProfile? profile, Farmer? owner, string helpKind)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || profile == null || string.IsNullOrWhiteSpace(helpKind))
            return false;

        string cleanKind = helpKind.Trim().ToLowerInvariant();
        if (cleanKind is not ("scarecrow" or "sprinkler" or "watering" or "decor"))
            return false;

        var resolvedOwner = owner ?? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.MasterPlayer ?? Game1.player;
        if (resolvedOwner == null)
            return false;

        profile.SentProgressLetterIds ??= new List<string>();
        if (HasSentParentHelpLetterThisSeason(profile, cleanKind))
            return false;

        string seasonStamp = BuildParentHelpSeasonStamp(cleanKind);
        if (TrySendLetterInternal(profile, resolvedOwner, $"parent_help_{cleanKind}", deliverTodayNow: false, recordCooldown: false, out _))
        {
            profile.SentProgressLetterIds.Add(seasonStamp);
            profile.PendingParentHelpLetterKind = string.Empty;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile);
            return true;
        }

        return false;
    }

    private static string? PickNextEligibleProgressLetterId(GrownChildProfile profile, int today, string season, int bigGoal)
    {
        var sent = profile.SentProgressLetterIds ?? new List<string>();
        bool HasSent(string key) => sent.Any(s => string.Equals(s, key, StringComparison.OrdinalIgnoreCase));

        int daysGrown = Math.Max(0, today - profile.GrownOnTotalDay);
        int daysIndependent = profile.IsIndependent && profile.IndependentOnTotalDay > 0
            ? Math.Max(0, today - profile.IndependentOnTotalDay)
            : 0;

        // 1. Married bliss update (5+ days after wedding)
        if (profile.IsMarried && !string.IsNullOrWhiteSpace(profile.PartnerNpcId)
            && profile.PartnerMarriedOnTotalDay > 0 && today - profile.PartnerMarriedOnTotalDay >= 5
            && !HasSent("married_bliss_update"))
        {
            return "married_bliss_update";
        }

        // 2. Halfway to Big Cottage (>= 50% of big cottage goal)
        if (profile.IsIndependent && !profile.BigCottageUpgraded
            && profile.SavingsGold >= Math.Max(1000, bigGoal / 2)
            && !HasSent("halfway_big_cottage"))
        {
            return "halfway_big_cottage";
        }

        // 3. Rancher animal care joy (3+ animal products sold)
        if (profile.IsIndependent && profile.IsRancher
            && profile.TotalAnimalProductsSold >= 3
            && !HasSent("rancher_animals_joy"))
        {
            return "rancher_animals_joy";
        }

        // 4. First savings milestone (>= 2,500g total earned)
        if (profile.IsIndependent && profile.TotalGoldEarned >= 2500
            && !HasSent("first_savings_milestone"))
        {
            return "first_savings_milestone";
        }

        // 5. First week in own cottage
        if (profile.IsIndependent && profile.ThankYouScenePlayed && daysIndependent >= 5
            && !HasSent("first_week_cottage"))
        {
            return "first_week_cottage";
        }

        // 6. Valley walk & foraging letter
        if (profile.IsIndependent && daysIndependent >= 7 && profile.TotalGoldEarned >= 500
            && !HasSent("valley_walk_forage"))
        {
            return "valley_walk_forage";
        }

        // 7. Year 1 warm home letter (>= 5 days grown while living at home)
        if (!profile.IsIndependent && daysGrown >= 5
            && !HasSent("year1_home"))
        {
            return "year1_home";
        }

        // 8. Seasonal greeting (Days 1..5 of any season, repeatable once per year per season)
        if (Game1.dayOfMonth <= 5 && daysGrown >= 3)
        {
            string normSeason = season is "spring" or "summer" or "fall" or "winter" ? season : "spring";
            string yearlySeasonKey = $"season_greeting_{normSeason}_y{Game1.year}";
            if (!HasSent(yearlySeasonKey))
                return $"season_greeting_{normSeason}";
        }

        // 9. Family envelope (once per season, only from savings the child really has to spare)
        if (Game1.dayOfMonth >= FamilyEnvelopeFirstDay && GetFamilyEnvelopeGold(profile) > 0 && !HasSent(BuildFamilyEnvelopeStamp()))
            return FamilyEnvelopeLetterId;

        return null;
    }

    private static string BuildFamilyEnvelopeStamp()
        => $"{FamilyEnvelopeLetterId}_{Game1.currentSeason}_y{Game1.year}";

    private static int GetFamilyEnvelopeGold(GrownChildProfile profile)
    {
        if (!GrownChildEconomyService.IsEconomyEnabled() || !profile.IsIndependent || !profile.BigCottageUpgraded
            || profile.LoanOwedToParentGold > 0 || GrownChildEconomyService.GetSpendableGold(profile) < FamilyEnvelopeMinSavings)
        {
            return 0;
        }
        int gold = Math.Min(FamilyEnvelopeMaxGold, (int)((long)profile.SavingsGold * FamilyEnvelopePercent / 100L));
        return gold / 100 * 100;
    }

    private static bool TrySendLetterInternal(
        GrownChildProfile profile,
        Farmer owner,
        string letterId,
        bool deliverTodayNow,
        bool recordCooldown,
        out string report)
    {
        report = string.Empty;
        var mail = DynamicMailService.Instance;
        if (mail == null)
        {
            report = "DynamicMailService is not initialized.";
            return false;
        }

        string normId = (letterId ?? string.Empty).Trim().ToLowerInvariant();
        if (!AllSupportedLetterIds.Contains(normId, StringComparer.OrdinalIgnoreCase))
        {
            report = $"Unknown letter ID '{letterId}'. Use 'vb_gc_letter list' to view valid IDs.";
            return false;
        }

        int envelopeGold = normId == FamilyEnvelopeLetterId ? GetFamilyEnvelopeGold(profile) : 0;
        if (normId == FamilyEnvelopeLetterId && envelopeGold <= 0)
        {
            report = $"'{profile.DisplayName}' has no savings to spare for a family envelope ({profile.SavingsGold}g).";
            return false;
        }

        string g = GrownChildRegistryService.ResolveGenderSuffix(profile);
        string parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, owner);
        string spouseParentTitle = GrownChildRegistryService.ResolveEffectiveSpouseParentTitle(profile, owner, out _);
        bool hasSpouse = !string.IsNullOrWhiteSpace(spouseParentTitle);
        string partnerName = string.Empty;
        if (!string.IsNullOrWhiteSpace(profile.PartnerNpcId))
        {
            var pNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
            partnerName = pNpc?.displayName ?? profile.PartnerNpcId;
        }
        else
        {
            partnerName = I18n.Get("grown_child.letter.partner_fallback");
        }

        string season = (Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        string? giftQualifiedId = ResolveGiftItemIdForLetter(normId, profile, season);
        string giftName = string.Empty;
        if (!string.IsNullOrWhiteSpace(giftQualifiedId))
        {
            giftName = ItemRegistry.Create(giftQualifiedId, 1, allowNull: true)?.DisplayName ?? giftQualifiedId;
        }

        var tokens = new
        {
            parentTitle,
            spouseParentTitle = hasSpouse ? spouseParentTitle : parentTitle,
            childName = profile.DisplayName,
            partnerName,
            savings = profile.SavingsGold.ToString("N0"),
            amount = envelopeGold.ToString("N0"),
            giftName
        };

        string titleKey = $"grown_child.letter.{normId}.title";
        string bodyKey = $"grown_child.letter.{normId}.{g}";

        string title = I18n.Get(titleKey, tokens);
        string body = I18n.Get(bodyKey, tokens);

        if (hasSpouse && !normId.StartsWith("parent_help_", StringComparison.OrdinalIgnoreCase))
        {
            string spousePs = I18n.Get("grown_child.letter.spouse_ps", tokens);
            if (!string.IsNullOrWhiteSpace(spousePs))
                body = $"{body}^^{spousePs}";
        }

        string safeChild = new string(profile.ChildNpcId.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        string mailId = $"ValleyBuddies_ChildLetter_{safeChild}_{normId}_Y{Game1.year}_{season}_D{Game1.dayOfMonth}_{Game1.random.Next(100, 999)}";
        string attachment = !string.IsNullOrWhiteSpace(giftQualifiedId)
            ? $"%item id {giftQualifiedId} 1 %%"
            : envelopeGold > 0
                ? $"%item money {envelopeGold} %%"
                : string.Empty;
        string fullPayload = $"{body}{attachment}[#]{title}";

        mail.RegisterAndScheduleLetter(mailId, fullPayload, owner.UniqueMultiplayerID, ModEntry.MultiplayerSync);

        if (envelopeGold > 0)
        {
            profile.SavingsGold = Math.Max(0, profile.SavingsGold - envelopeGold);
            GrownChildEconomyService.Instance.RecordLedgerTransaction(profile, -envelopeGold, "buy_gift", LedgerWords.Of(titleKey), notifyParentIfSale: false);
        }

        bool deliveredDirect = deliverTodayNow && owner.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        if (deliveredDirect)
        {
            owner.mailForTomorrow.Remove(mailId);
            if (!owner.mailbox.Contains(mailId))
                owner.mailbox.Add(mailId);
        }

        if (recordCooldown)
        {
            profile.SentProgressLetterIds ??= new List<string>();
            string trackKey = normId.StartsWith("season_greeting_", StringComparison.OrdinalIgnoreCase)
                ? $"{normId}_y{Game1.year}"
                : normId == FamilyEnvelopeLetterId
                    ? BuildFamilyEnvelopeStamp()
                    : normId;
            if (!profile.SentProgressLetterIds.Contains(trackKey, StringComparer.OrdinalIgnoreCase))
                profile.SentProgressLetterIds.Add(trackKey);
            profile.LastProgressLetterTotalDay = Game1.Date.TotalDays;
        }

        report = deliveredDirect
            ? $"Delivered letter '{normId}' ({g}) from '{profile.DisplayName}' directly to mailbox (mailId={mailId}, gift={giftQualifiedId ?? "none"})."
            : $"Scheduled letter '{normId}' ({g}) from '{profile.DisplayName}' via synced mail queue (mailId={mailId}, gift={giftQualifiedId ?? "none"}).";
        return true;
    }

    private static string? ResolveGiftItemIdForLetter(string normId, GrownChildProfile profile, string season)
    {
        return normId switch
        {
            "first_savings_milestone" => "(O)253", // Triple Shot Espresso
            "valley_walk_forage" => season switch
            {
                "summer" => "(O)396", // Spice Berry
                "fall" => "(O)406",   // Wild Plum
                "winter" => "(O)414", // Crystal Fruit
                _ => "(O)18"          // Daffodil
            },
            "rancher_animals_joy" => !string.IsNullOrWhiteSpace(profile.AssignedBarnIndoorsName)
                ? "(O)186" // Large Milk
                : "(O)174", // Large Egg
            _ => null
        };
    }

    public bool HandleQaCommand(string[] args, out string report)
    {
        report = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null)
        {
            report = "Load a save first.";
            return false;
        }
        if (!Context.IsMainPlayer)
        {
            report = "vb_gc_letter runs on the Host.";
            return false;
        }

        string sub = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "list";
        if (sub == "list")
        {
            var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
            string ids = string.Join(", ", AllSupportedLetterIds);
            if (profiles.Count == 0)
            {
                report = $"Supported IDs ({AllSupportedLetterIds.Length}): {ids}. No grown children promoted yet.";
                return true;
            }

            var lines = new List<string> { $"Supported IDs ({AllSupportedLetterIds.Length}): {ids}" };
            foreach (var p in profiles)
            {
                string sentStr = p.SentProgressLetterIds != null && p.SentProgressLetterIds.Count > 0
                    ? string.Join(", ", p.SentProgressLetterIds)
                    : "(none)";
                lines.Add($"  - {p.DisplayName} ({p.ChildNpcId}, gender={GrownChildRegistryService.ResolveGenderSuffix(p)}): lastDay={p.LastProgressLetterTotalDay}, sent=[{sentStr}]");
            }
            report = string.Join("\n", lines);
            return true;
        }

        if (sub == "send")
        {
            if (args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
            {
                report = "Usage: vb_gc_letter send <letterId> [childNpcId]";
                return false;
            }
            string letterId = args[1].Trim().ToLowerInvariant();
            string? childArg = args.Length >= 3 ? args[2] : null;
            var profile = GrownChildIndependenceService.ResolveTargetProfile(childArg);
            if (profile == null)
            {
                report = "No promoted grown child found.";
                return false;
            }
            var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
            return TrySendLetterInternal(profile, owner, letterId, deliverTodayNow: true, recordCooldown: false, out report);
        }

        report = "Usage: vb_gc_letter <list|send <letterId>> [childNpcId]";
        return false;
    }
}
