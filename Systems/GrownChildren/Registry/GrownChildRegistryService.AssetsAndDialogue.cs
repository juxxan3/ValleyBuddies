using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.GameData.Characters;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

public sealed partial class GrownChildRegistryService
{
    public static string ResolveEffectiveParentTitle(GrownChildProfile? profile, Farmer? owner)
    {
        if (profile != null && !string.IsNullOrWhiteSpace(profile.ParentTitle))
            return profile.ParentTitle.Trim();

        Farmer? resolvedOwner = owner
            ?? (profile != null && profile.OwnerFarmerId != 0 ? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) : null)
            ?? Game1.player;

        if (resolvedOwner == null)
            return I18n.Get("grown_child.parent_title.mom");

        return resolvedOwner.IsMale
            ? I18n.Get("grown_child.parent_title.dad")
            : I18n.Get("grown_child.parent_title.mom");
    }

    /// <summary>
    /// v8.6.0 Global speaker-aware farmer addressing helper:
    /// If <paramref name="speaker"/> is a promoted grown child of the player, ALWAYS returns their parent title
    /// ("Papá" / "Mamá" / custom parent title) instead of the raw farmer username (zero "oh juxxan3...").
    /// For any other villager, returns the farmer's normal displayName/Name.
    /// </summary>
    public static string ResolveFarmerAddressName(NPC? speaker, Farmer? farmer)
    {
        if (speaker != null && Instance.TryGetProfile(speaker.Name, out var profile) && profile != null)
        {
            if (farmer == null || profile.OwnerFarmerId == 0L || farmer.UniqueMultiplayerID == profile.OwnerFarmerId)
            {
                return ResolveEffectiveParentTitle(profile, farmer);
            }

            // Co-op safety: if this farmhand is married to the child's owner player, use their own Mom/Dad title;
            // otherwise they are NOT the child's parent — address them by their normal display name!
            try
            {
                long? ownerPlayerSpouseId = farmer.team?.GetSpouse(profile.OwnerFarmerId);
                if (ownerPlayerSpouseId.HasValue && ownerPlayerSpouseId.Value == farmer.UniqueMultiplayerID)
                {
                    if (!string.IsNullOrWhiteSpace(profile.SpouseParentTitle))
                        return profile.SpouseParentTitle.Trim();
                    return farmer.IsMale
                        ? I18n.Get("grown_child.parent_title.dad")
                        : I18n.Get("grown_child.parent_title.mom");
                }
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChild] Spouse parent-title lookup failed for {profile.ChildNpcId}: {ex.Message}", LogLevel.Trace);
            }

            return farmer.displayName ?? farmer.Name ?? "Farmer";
        }

        return farmer?.displayName ?? farmer?.Name ?? "Farmer";
    }

    public static string? ResolveSpouseDisplayName(Farmer? owner)
    {
        if (owner == null || !owner.isMarriedOrRoommates() || string.IsNullOrWhiteSpace(owner.spouse))
            return null;

        var sp = Game1.getCharacterFromName(owner.spouse);
        return sp?.displayName ?? owner.spouse;
    }

    /// <summary>
    /// Resolves how the grown child calls their parent's spouse ("Mamá" / "Papá" / custom override / roommate displayName).
    /// Works identically for vanilla spouses, SVE spouses (e.g. Sophia), and custom NPC mods.
    /// </summary>
    public static string ResolveEffectiveSpouseParentTitle(GrownChildProfile? profile, Farmer? owner, out NPC? spouseNpc)
    {
        spouseNpc = null;
        Farmer? resolvedOwner = owner
            ?? (profile != null && profile.OwnerFarmerId != 0 ? Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) : null)
            ?? Game1.player;

        if (resolvedOwner == null || !resolvedOwner.isMarriedOrRoommates() || string.IsNullOrWhiteSpace(resolvedOwner.spouse))
            return string.Empty;

        spouseNpc = Game1.getCharacterFromName(resolvedOwner.spouse);
        if (spouseNpc == null)
            return string.Empty;

        if (profile != null && !string.IsNullOrWhiteSpace(profile.SpouseParentTitle))
            return profile.SpouseParentTitle.Trim();

        if (resolvedOwner.friendshipData.TryGetValue(spouseNpc.Name, out var fs) && fs != null && fs.IsRoommate())
            return spouseNpc.displayName ?? spouseNpc.Name;

        if (spouseNpc.Gender == Gender.Female)
            return I18n.Get("grown_child.parent_title.mom");

        if (spouseNpc.Gender == Gender.Male)
            return I18n.Get("grown_child.parent_title.dad");

        return spouseNpc.displayName ?? spouseNpc.Name;
    }

    public void OnAssetRequested(AssetRequestedEventArgs e)
    {
        if (!IsSystemActive)
            return;

        if (_profilesById.Count > 0)
        {
            if (e.NameWithoutLocale.IsEquivalentTo("Data/Characters"))
            {
                e.Edit(asset =>
                {
                    var dict = asset.AsDictionary<string, CharacterData>().Data;
                    foreach (var profile in _profilesById.Values)
                    {
                        dict[profile.ChildNpcId] = BuildCharacterData(profile);

                        // v8.8.0 Save-safe runtime SocialPage update: remove "(Single)" from villagers married to a grown child
                        if (GrownChildMarriageService.IsMarriageEnabled()
                            && profile.IsMarried
                            && !string.IsNullOrWhiteSpace(profile.PartnerNpcId)
                            && dict.TryGetValue(profile.PartnerNpcId, out var partnerData)
                            && partnerData != null)
                        {
                            var partnerNpc = Context.IsWorldReady
                                ? Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false)
                                : null;
                            if (partnerNpc == null || !GrownChildMarriageService.IsInRelationshipWithAnyFarmer(partnerNpc))
                            {
                                if (!_originalPartnerDatableById.ContainsKey(profile.PartnerNpcId))
                                    _originalPartnerDatableById[profile.PartnerNpcId] = partnerData.CanBeRomanced;
                                partnerData.CanBeRomanced = false;
                            }
                        }
                    }
                });
                return;
            }

            if (e.NameWithoutLocale.IsEquivalentTo("Data/NPCGiftTastes"))
            {
                e.Edit(asset =>
                {
                    var dict = asset.AsDictionary<string, string>().Data;
                    foreach (var profile in _profilesById.Values)
                    {
                        dict[profile.ChildNpcId] = BuildGiftTastesEntry(profile);
                    }
                });
                return;
            }

            foreach (var profile in _profilesById.Values)
            {
                if (string.IsNullOrEmpty(e.Name.LocaleCode) && e.NameWithoutLocale.IsEquivalentTo($"Characters/{profile.ChildNpcId}"))
                {
                    var captured = profile;
                    e.LoadFrom(() => GrownChildSpriteBaker.Instance.BakeOrGetSprite(captured), AssetLoadPriority.Medium);
                    return;
                }

                if (string.IsNullOrEmpty(e.Name.LocaleCode) && e.NameWithoutLocale.IsEquivalentTo($"Portraits/{profile.ChildNpcId}"))
                {
                    var captured = profile;
                    e.LoadFrom(() => GrownChildPortraitBankService.Instance.LoadOrFallbackPortrait(captured), AssetLoadPriority.Medium);
                    return;
                }

                if (e.NameWithoutLocale.IsEquivalentTo($"Characters/Dialogue/{profile.ChildNpcId}"))
                {
                    var captured = profile;
                    e.LoadFrom(() => BuildDialogueDictionary(captured), AssetLoadPriority.Medium);
                    return;
                }

                if (string.IsNullOrEmpty(e.Name.LocaleCode) && e.NameWithoutLocale.IsEquivalentTo($"Characters/schedules/{profile.ChildNpcId}"))
                {
                    // Return empty schedule dictionary so SDV/SpaceCore WarpPathfindingCache never attempts
                    // cross-map routing from FarmHouse/ChildCottage/Farm (GrownChildHouseholdRoutineService drives schedules directly)
                    e.LoadFrom(() => new Dictionary<string, string>(), AssetLoadPriority.Medium);
                    return;
                }

                // v8.8.1 Newlywed partner dialogue inside Big Cottage ("FarmHouse1" = GameLocation.Name) + Sunday heart keys (Edit ONLY!)
                if (GrownChildMarriageService.IsMarriageEnabled()
                    && profile.IsMarried
                    && !string.IsNullOrWhiteSpace(profile.PartnerNpcId)
                    && e.NameWithoutLocale.IsEquivalentTo($"Characters/Dialogue/{profile.PartnerNpcId}"))
                {
                    var captured = profile;
                    e.Edit(asset =>
                    {
                        var dict = asset.AsDictionary<string, string>().Data;
                        var owner = Game1.GetPlayer(captured.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
                        string parentTitle = ResolveEffectiveParentTitle(captured, owner);
                        var tokens = new
                        {
                            childName = !string.IsNullOrWhiteSpace(captured.DisplayName) ? captured.DisplayName.Trim() : captured.ChildNpcId,
                            parentTitle
                        };
                        string cottageLine = I18n.Get("grown_child.partner_cottage_dialogue.v1", tokens);
                        string sunLine = I18n.Get("grown_child.partner_married_sun", tokens);
                        dict["FarmHouse1"] = cottageLine;
                        dict["Sun"] = sunLine;
                        dict["Sun2"] = sunLine;
                        dict["Sun4"] = sunLine;
                        dict["Sun6"] = sunLine;
                        dict["Sun8"] = sunLine;
                        dict["Sun10"] = sunLine;
                    });
                    return;
                }
            }
        }

        // v9.3.14 Co-op farmhand pre-sync window (loadingMode -> playingGameMode, or Host with 2+ children
        // where a child profile has not been synced to this client yet): provide a fresh CPU transparent
        // placeholder texture so SDV does not log FileNotFoundException before ApplySyncedProfilesFromHost
        // invalidates and replaces it with the real sprite/portrait.
        if (!Context.IsMainPlayer
            && !Context.IsSplitScreen
            && Game1.IsMultiplayer
            && string.IsNullOrEmpty(e.Name.LocaleCode)
            && Game1.graphics?.GraphicsDevice != null)
        {
            string baseName = e.NameWithoutLocale.Name.Replace('\\', '/');
            if (baseName.StartsWith("Portraits/", StringComparison.OrdinalIgnoreCase))
            {
                string childKey = baseName.Substring("Portraits/".Length);
                if (ShouldServePreSyncFarmhandPlaceholder(childKey))
                {
                    e.LoadFrom(
                        () => CreateTransparentPlaceholderTexture(
                            GrownChildPortraitBankService.PortraitSheetWidth,
                            GrownChildPortraitBankService.PortraitSheetHeight),
                        AssetLoadPriority.Low);
                    return;
                }
            }
            else if (baseName.StartsWith("Characters/", StringComparison.OrdinalIgnoreCase))
            {
                string childKey = baseName.Substring("Characters/".Length);
                if (ShouldServePreSyncFarmhandPlaceholder(childKey))
                {
                    e.LoadFrom(
                        () => CreateTransparentPlaceholderTexture(
                            GrownChildSpriteBaker.SheetWidth,
                            GrownChildSpriteBaker.SheetHeight),
                        AssetLoadPriority.Low);
                    return;
                }
            }
        }
    }

    private bool ShouldServePreSyncFarmhandPlaceholder(string assetChildKey)
    {
        if (string.IsNullOrWhiteSpace(assetChildKey)
            || !assetChildKey.StartsWith("VB_Child_", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Never hijack seasonal/beach variant probes (e.g. VB_Child_B61EF6_0_Beach, _Winter):
        // real VB_Child_* NPC IDs end with "_<slotDigits>" and never extend an already-known ID.
        int lastUnderscore = assetChildKey.LastIndexOf('_');
        if (lastUnderscore <= "VB_Child_".Length - 1 || lastUnderscore >= assetChildKey.Length - 1)
            return false;
        for (int i = lastUnderscore + 1; i < assetChildKey.Length; i++)
        {
            if (!char.IsDigit(assetChildKey[i]))
                return false;
        }

        foreach (string knownId in _profilesById.Keys)
        {
            if (assetChildKey.StartsWith(knownId + "_", StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    private static Texture2D CreateTransparentPlaceholderTexture(int width, int height)
    {
        GraphicsDevice? gd = Game1.graphics?.GraphicsDevice;
        if (gd == null)
            throw new InvalidOperationException("GraphicsDevice is unavailable while creating temporary child asset placeholder.");

        int safeW = Math.Max(1, width);
        int safeH = Math.Max(1, height);
        var tex = new Texture2D(gd, safeW, safeH);
        tex.SetData(new Color[safeW * safeH]);
        return tex;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Internals: SaveData, Hibernation, Spawning, Asset Builders
    // ─────────────────────────────────────────────────────────────────────────

    private void RegisterDynamicCaveProfile(GrownChildProfile profile)
    {
        bool combatAllowed = (ModEntry.Config?.AllowGrownChildCaveCombat != false) && profile.AllowCaveCombat;
        CaveArchetype archetype = combatAllowed
            ? ParseCaveArchetype(profile.CaveArchetype)
            : CaveArchetype.ChildProtected;
        CavePersonalityRegistry.RegisterDynamicProfile(profile.ChildNpcId, archetype);
    }

    public static CaveArchetype ParseCaveArchetype(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name) && Enum.TryParse<CaveArchetype>(name, ignoreCase: true, out var parsed))
            return parsed;
        return CaveArchetype.MinerArtisan;
    }

    /// <summary>
    /// v8.9.7 Single source of truth for parsing gender arguments across all QA commands (EN & ES).
    /// </summary>
    public static bool TryParseGenderArg(string? raw, out bool isMale)
    {
        isMale = true;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        switch (raw.Trim().ToLowerInvariant())
        {
            case "female":
            case "f":
            case "girl":
            case "woman":
            case "mujer":
            case "chica":
            case "nina":
            case "niña":
            case "femenino":
            case "femenina":
            case "hembra":
                isMale = false;
                return true;

            case "male":
            case "m":
            case "boy":
            case "man":
            case "hombre":
            case "chico":
            case "nino":
            case "niño":
            case "masculino":
            case "masculina":
            case "varon":
            case "varón":
                isMale = true;
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// v8.0.0 Returns the gender suffix ("f" for female/girl, "m" for male/boy) for gendered i18n banks.
    /// </summary>
    public static string ResolveGenderSuffix(GrownChildProfile? profile)
        => profile?.Appearance?.IsMale == false ? "f" : "m";

    /// <summary>
    /// v8.9.7 Keeps Pronouns ("Female" | "Male" | "Neutral") and IsMale strictly synchronized
    /// so choosing Female NEVER leaves IsMale=true or loads farmer_base instead of farmer_girl_base.
    /// </summary>
    public static void NormalizeAppearanceGender(GrownChildAppearance? appearance)
    {
        if (appearance == null)
            return;

        string p = (appearance.Pronouns ?? string.Empty).Trim();
        if (p.Equals("Female", StringComparison.OrdinalIgnoreCase))
        {
            appearance.Pronouns = "Female";
            appearance.IsMale = false;
        }
        else if (p.Equals("Male", StringComparison.OrdinalIgnoreCase))
        {
            appearance.Pronouns = "Male";
            appearance.IsMale = true;
        }
        else if (p.Equals("Neutral", StringComparison.OrdinalIgnoreCase))
        {
            appearance.Pronouns = "Neutral";
            appearance.IsMale = false;
        }
        else
        {
            appearance.Pronouns = appearance.IsMale ? "Male" : "Female";
        }
    }

    private CharacterData BuildCharacterData(GrownChildProfile profile)
    {
        profile.Appearance ??= new GrownChildAppearance();
        NormalizeAppearanceGender(profile.Appearance);

        Gender gender = (profile.Appearance.Pronouns ?? string.Empty).ToLowerInvariant() switch
        {
            "male" => Gender.Male,
            "female" => Gender.Female,
            _ => Gender.Undefined
        };

        (NpcManner manner, NpcSocialAnxiety anxiety, NpcOptimism optimism) = profile.PersonalityArchetype switch
        {
            "Adventurous" => (NpcManner.Neutral, NpcSocialAnxiety.Outgoing, NpcOptimism.Positive),
            "Scholarly" => (NpcManner.Polite, NpcSocialAnxiety.Shy, NpcOptimism.Neutral),
            "Shy" => (NpcManner.Polite, NpcSocialAnxiety.Shy, NpcOptimism.Positive),
            "Playful" => (NpcManner.Neutral, NpcSocialAnxiety.Outgoing, NpcOptimism.Positive),
            _ => (NpcManner.Polite, NpcSocialAnxiety.Neutral, NpcOptimism.Positive)
        };

        Season birthSeason = profile.BirthdaySeason?.ToLowerInvariant() switch
        {
            "summer" => Season.Summer,
            "fall" => Season.Fall,
            "winter" => Season.Winter,
            _ => Season.Spring
        };

        bool combatAllowed = (ModEntry.Config?.AllowGrownChildCaveCombat != false) && profile.AllowCaveCombat;
        string effectiveCaveArchetype = combatAllowed ? profile.CaveArchetype : nameof(CaveArchetype.ChildProtected);

        string realHomeLocation = profile.IsIndependent && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName)
            ? profile.AssignedCottageIndoorsName
            : (string.IsNullOrWhiteSpace(profile.HomeLocationName) ? "FarmHouse" : profile.HomeLocationName);
        if (string.Equals(realHomeLocation, GrownChildBuildingCatalogService.ChildCottageBuildingId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(realHomeLocation, GrownChildBuildingCatalogService.BigChildCottageBuildingId, StringComparison.OrdinalIgnoreCase))
        {
            realHomeLocation = "FarmHouse";
        }

        string safeDisplayName = !string.IsNullOrWhiteSpace(profile.DisplayName)
            ? profile.DisplayName.Trim()
            : (!string.IsNullOrWhiteSpace(profile.SourceChildName) ? profile.SourceChildName.Trim() : profile.ChildNpcId);

        return new CharacterData
        {
            DisplayName = safeDisplayName,
            BirthSeason = birthSeason,
            BirthDay = Math.Clamp(profile.BirthdayDay, 1, 28),
            HomeRegion = "Other",
            Gender = gender,
            Age = NpcAge.Teen,
            Manner = manner,
            SocialAnxiety = anxiety,
            Optimism = optimism,
            CanBeRomanced = false,
            PerfectionScore = false,
            IntroductionsQuest = false,
            SpawnIfMissing = false,
            CanReceiveGifts = true,
            CanGreetNearbyCharacters = true,
            Calendar = CalendarBehavior.AlwaysShown,
            SocialTab = SocialTabBehavior.AlwaysShown,
            Home = new List<CharacterHomeData>
            {
                new()
                {
                    Id = "Default",
                    Location = realHomeLocation,
                    Tile = profile.IsIndependent
                        ? (profile.BigCottageUpgraded
                            ? new Point(9 + (profile.SlotIndex % 2), 7)
                            : new Point(6 + (profile.SlotIndex % 2), 7))
                        : new Point(Math.Max(2, profile.OriginalChildTileX), Math.Max(4, profile.OriginalChildTileY)),
                    Direction = "down"
                }
            },
            CustomFields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [CustomFieldIsPlayerChild] = "true",
                [CustomFieldOwnerFarmerId] = profile.OwnerFarmerId.ToString(),
                [CustomFieldCaveArchetype] = effectiveCaveArchetype,
                [CustomFieldPersonality] = profile.PersonalityArchetype
            }
        };
    }

    private static string BuildGiftTastesEntry(GrownChildProfile profile)
    {
        string loved = profile.PersonalityArchetype switch
        {
            "Adventurous" => "72 226 253 60",     // Diamond, Spicy Eel, Triple Shot Espresso, Emerald
            "Scholarly" => "64 253 395 614",      // Ruby, Espresso, Coffee, Green Tea
            "Shy" => "221 614 421 591",           // Pink Cake, Green Tea, Sunflower, Tulip
            "Playful" => "233 221 220 398",       // Ice Cream, Pink Cake, Chocolate Cake, Grape
            _ => "220 221 614 340"                // Chocolate Cake, Pink Cake, Green Tea, Honey
        };

        string g = ResolveGenderSuffix(profile);
        string loveMsg = I18n.Get($"grown_child.gift.love.{g}");
        string likeMsg = I18n.Get($"grown_child.gift.like.{g}");
        string dislikeMsg = I18n.Get($"grown_child.gift.dislike.{g}");
        string hateMsg = I18n.Get($"grown_child.gift.hate.{g}");
        string neutralMsg = I18n.Get($"grown_child.gift.neutral.{g}");

        return $"{loveMsg}/{loved}/{likeMsg}/-79 -80 -26/{dislikeMsg}/-20 -16/{hateMsg}/168 169 170 171 172/{neutralMsg}/ /";
    }

    private static Dictionary<string, string> BuildDialogueDictionary(GrownChildProfile profile)
    {
        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
        string parentTitle = ResolveEffectiveParentTitle(profile, owner);
        string spouseParentTitle = ResolveEffectiveSpouseParentTitle(profile, owner, out var spouseNpc);
        string spouseName = spouseNpc?.displayName ?? ResolveSpouseDisplayName(owner) ?? string.Empty;
        bool hasSpouse = !string.IsNullOrWhiteSpace(spouseParentTitle);

        string safeChildName = !string.IsNullOrWhiteSpace(profile.DisplayName)
            ? profile.DisplayName.Trim()
            : (!string.IsNullOrWhiteSpace(profile.SourceChildName) ? profile.SourceChildName.Trim() : profile.ChildNpcId);

        var tokens = new
        {
            parentTitle,
            spouseParentTitle = hasSpouse ? spouseParentTitle : parentTitle,
            childName = safeChildName,
            spouseName,
            savings = profile.SavingsGold.ToString()
        };

        string bdayKey = $"{(profile.BirthdaySeason ?? "spring").ToLowerInvariant()}_{Math.Clamp(profile.BirthdayDay, 1, 28)}";
        string g = ResolveGenderSuffix(profile);

        var dict = new Dictionary<string, string>
        {
            ["Introduction"] = I18n.Get("grown_child.dialogue.intro_parent", tokens),
            ["Mon"] = I18n.Get($"grown_child.dialogue.{g}.mon", tokens),
            ["Tue"] = hasSpouse
                ? I18n.Get("grown_child.dialogue.stage1.spouse", tokens)
                : I18n.Get($"grown_child.dialogue.{g}.tue", tokens),
            ["Wed"] = I18n.Get($"grown_child.dialogue.{g}.wed", tokens),
            ["Thu"] = I18n.Get($"grown_child.dialogue.{g}.thu", tokens),
            ["Fri"] = hasSpouse
                ? I18n.Get("grown_child.dialogue.spouse_mention.v2", tokens)
                : I18n.Get($"grown_child.dialogue.{g}.fri", tokens),
            ["Sat"] = I18n.Get($"grown_child.dialogue.{g}.sat", tokens),
            ["Sun"] = I18n.Get($"grown_child.dialogue.{g}.sun", tokens),
            ["Mon4"] = I18n.Get($"grown_child.dialogue.{g}.mon4", tokens),
            ["Tue4"] = I18n.Get($"grown_child.dialogue.{g}.tue4", tokens),
            ["Wed6"] = I18n.Get($"grown_child.dialogue.{g}.wed6", tokens),
            ["Thu6"] = I18n.Get($"grown_child.dialogue.{g}.thu6", tokens),
            ["Fri8"] = I18n.Get($"grown_child.dialogue.{g}.fri8", tokens),
            ["Sat8"] = I18n.Get($"grown_child.dialogue.{g}.sat8", tokens),
            ["Sun10"] = I18n.Get($"grown_child.dialogue.{g}.sun10", tokens),
            ["spring_Mon"] = I18n.Get($"grown_child.dialogue.{g}.spring_mon", tokens),
            ["spring_Wed"] = I18n.Get($"grown_child.dialogue.{g}.spring_wed", tokens),
            ["spring_Thu"] = I18n.Get($"grown_child.dialogue.{g}.spring_thu", tokens),
            ["spring_Sat"] = I18n.Get($"grown_child.dialogue.{g}.spring_sat", tokens),
            ["summer_Mon"] = I18n.Get($"grown_child.dialogue.{g}.summer_mon", tokens),
            ["summer_Tue"] = I18n.Get($"grown_child.dialogue.{g}.summer_tue", tokens),
            ["summer_Thu"] = I18n.Get($"grown_child.dialogue.{g}.summer_thu", tokens),
            ["summer_Fri"] = I18n.Get($"grown_child.dialogue.{g}.summer_fri", tokens),
            ["fall_Mon"] = I18n.Get($"grown_child.dialogue.{g}.fall_mon", tokens),
            ["fall_Tue"] = I18n.Get($"grown_child.dialogue.{g}.fall_tue", tokens),
            ["fall_Thu"] = I18n.Get($"grown_child.dialogue.{g}.fall_thu", tokens),
            ["fall_Fri"] = I18n.Get($"grown_child.dialogue.{g}.fall_fri", tokens),
            ["winter_Mon"] = I18n.Get($"grown_child.dialogue.{g}.winter_mon", tokens),
            ["winter_Tue"] = I18n.Get($"grown_child.dialogue.{g}.winter_tue", tokens),
            ["winter_Thu"] = I18n.Get($"grown_child.dialogue.{g}.winter_thu", tokens),
            ["winter_Sat"] = I18n.Get($"grown_child.dialogue.{g}.winter_sat", tokens),
            ["rain"] = I18n.Get("grown_child.dialogue.rain_parent", tokens),
            ["spring_1"] = I18n.Get("grown_child.dialogue.spring", tokens),
            ["summer_1"] = I18n.Get("grown_child.dialogue.summer", tokens),
            ["fall_1"] = I18n.Get("grown_child.dialogue.fall", tokens),
            ["winter_1"] = I18n.Get("grown_child.dialogue.winter", tokens),
            ["spring_13"] = I18n.Get($"grown_child.festival.egg.{g}", tokens),
            ["spring_24"] = I18n.Get($"grown_child.festival.flower_dance.{g}", tokens),
            ["summer_11"] = I18n.Get($"grown_child.festival.luau.{g}", tokens),
            ["summer_28"] = I18n.Get($"grown_child.festival.moonlight_jellies.{g}", tokens),
            ["fall_16"] = I18n.Get($"grown_child.festival.fair.{g}", tokens),
            ["fall_27"] = I18n.Get($"grown_child.festival.spirits_eve.{g}", tokens),
            ["winter_8"] = I18n.Get($"grown_child.festival.ice.{g}", tokens),
            ["winter_25"] = I18n.Get($"grown_child.festival.winter_star.{g}", tokens)
        };

        dict[bdayKey] = I18n.Get($"grown_child.celebration.birthday_dialogue.{g}", tokens);

        if (profile.IsIndependent && !string.IsNullOrWhiteSpace(profile.AssignedCottageIndoorsName))
        {
            string cottageMapKey = profile.BigCottageUpgraded ? "FarmHouse1" : "Shed";
            int stage = Math.Clamp(profile.GrowthStage, 2, 4);
            string stageMonLine;
            string stageThuLine;
            string stageHomeLine;
            if (stage >= 4 || profile.BigCottageUpgraded)
            {
                stageMonLine = I18n.Get(hasSpouse ? "grown_child.dialogue.stage4.spouse" : $"grown_child.dialogue.{g}.stage4", tokens);
                stageThuLine = I18n.Get("grown_child.dialogue.stage4.savings", tokens);
                stageHomeLine = I18n.Get($"grown_child.dialogue.{g}.stage4", tokens);
            }
            else if (stage == 3)
            {
                stageMonLine = I18n.Get(hasSpouse ? "grown_child.dialogue.stage3.spouse" : $"grown_child.dialogue.{g}.stage3", tokens);
                stageThuLine = I18n.Get("grown_child.dialogue.stage3.savings", tokens);
                stageHomeLine = I18n.Get($"grown_child.dialogue.{g}.stage3", tokens);
            }
            else
            {
                stageMonLine = I18n.Get(hasSpouse ? "grown_child.dialogue.stage2.spouse" : $"grown_child.dialogue.{g}.stage2", tokens);
                stageThuLine = I18n.Get("grown_child.dialogue.cottage.v2", tokens);
                stageHomeLine = I18n.Get($"grown_child.dialogue.{g}.stage2", tokens);
            }

            // Override higher-priority heart/seasonal keys on Mon & Thu so stage progression is never eclipsed at 4-10 hearts
            dict["Mon"] = stageMonLine;
            dict["Mon4"] = stageMonLine;
            dict.Remove("spring_Mon");
            dict.Remove("summer_Mon");
            dict.Remove("fall_Mon");
            dict.Remove("winter_Mon");
            dict["Thu"] = stageThuLine;
            dict["Thu6"] = stageThuLine;
            dict.Remove("spring_Thu");
            dict.Remove("summer_Thu");
            dict.Remove("fall_Thu");
            dict.Remove("winter_Thu");
            dict["Sun"] = stageHomeLine;
            dict[cottageMapKey] = stageHomeLine;

            // v8.2.0/v8.3.0/v8.4.0 Career-flavored dialogues on Tue4/Fri8 (and Tue/Fri when solo parent so spouse mention is never eclipsed)
            // Rancher children without a completed Coop yet use warm pre-Coop lines instead of talking about animals they don't own yet.
            string careerLine1;
            string careerLine2;
            if (profile.IsRancher && !GrownChildRanchService.HasCompletedCoop(profile))
            {
                careerLine1 = I18n.Get("grown_child.dialogue.rancher_pre_coop.v1", tokens);
                careerLine2 = I18n.Get("grown_child.dialogue.rancher_pre_coop.v2", tokens);
            }
            else
            {
                string careerKey = GrownChildCareerRegistry.Resolve(profile).CareerI18nSlug;
                careerLine1 = I18n.Get($"grown_child.dialogue.career.{careerKey}.{g}.v1", tokens);
                careerLine2 = I18n.Get($"grown_child.dialogue.career.{careerKey}.{g}.v2", tokens);
            }
            dict["Tue4"] = careerLine1;
            dict["Fri8"] = careerLine2;
            if (!hasSpouse)
            {
                dict["Tue"] = careerLine1;
                dict["Fri"] = careerLine2;
            }
        }

        if (profile.IsMarried && !string.IsNullOrWhiteSpace(profile.PartnerNpcId))
        {
            var partnerNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
            string partnerName = partnerNpc?.displayName ?? profile.PartnerNpcId;
            var marriedTokens = new
            {
                parentTitle,
                spouseParentTitle = hasSpouse ? spouseParentTitle : parentTitle,
                childName = safeChildName,
                partnerName,
                savings = profile.SavingsGold.ToString()
            };
            string marriedMain = I18n.Get($"grown_child.dialogue.{g}.married", marriedTokens);
            string marriedSat = I18n.Get("grown_child.dialogue.married.v2", marriedTokens);
            dict["Wed"] = marriedMain;
            dict["Wed6"] = marriedMain;
            dict.Remove("spring_Wed");
            dict["Sat"] = marriedSat;
            dict["Sat8"] = marriedSat;
            dict.Remove("spring_Sat");
            dict.Remove("winter_Sat");
            dict["FarmHouse1"] = marriedMain;

            if (GrownChildCelebrationsService.IsWeddingAnniversaryToday(profile, out int annivYears))
            {
                string todayKey = $"{(Game1.currentSeason ?? "spring").Trim().ToLowerInvariant()}_{Math.Clamp(Game1.dayOfMonth, 1, 28)}";
                var annivTokens = new
                {
                    parentTitle,
                    spouseParentTitle = hasSpouse ? spouseParentTitle : parentTitle,
                    childName = safeChildName,
                    partnerName,
                    years = annivYears.ToString()
                };
                dict[todayKey] = I18n.Get($"grown_child.celebration.anniversary_dialogue.{g}", annivTokens);
            }
        }

        if (profile.IsIndependent)
        {
            var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
            string terrName = profile.EffectiveTerritoryLocationName;
            string locLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, terrName);
            var empireTokens = new
            {
                parentTitle,
                spouseParentTitle = hasSpouse ? spouseParentTitle : parentTitle,
                childName = safeChildName,
                location = locLabel,
                savings = profile.SavingsGold.ToString()
            };

            bool isIslandHome = string.Equals(terrName, "IslandWest", StringComparison.OrdinalIgnoreCase);
            bool isEmpireOrExternal = profile.IsExpansionActive
                || !string.Equals(terrName, "Farm", StringComparison.OrdinalIgnoreCase);

            if (isIslandHome)
            {
                dict["IslandWest"] = I18n.Get($"grown_child.dialogue.island.{g}.v1", empireTokens);
                dict["IslandFarmHouse"] = I18n.Get($"grown_child.dialogue.island.{g}.v2", empireTokens);
                dict["Sun10"] = I18n.Get($"grown_child.dialogue.island.{g}.v3", empireTokens);
                dict["Tue6"] = I18n.Get($"grown_child.dialogue.island.{g}.v4", empireTokens);
            }

            if (isEmpireOrExternal)
            {
                bool hasMovableBuildings = profile.Territory?.UsesExistingHouse != true && terrLoc?.IsBuildableLocation() == true;
                dict["Mon6"] = I18n.Get($"grown_child.dialogue.empire.{g}.v1", empireTokens);
                dict["Thu8"] = I18n.Get($"grown_child.dialogue.empire.{g}.v2", empireTokens);
                if (hasMovableBuildings)
                    dict["Fri10"] = I18n.Get($"grown_child.dialogue.empire.{g}.v3", empireTokens);
                dict["Sat10"] = I18n.Get($"grown_child.dialogue.empire.{g}.v4", empireTokens);
                if (!isIslandHome && !string.IsNullOrWhiteSpace(terrName))
                    dict[terrName] = I18n.Get($"grown_child.dialogue.empire.{g}.v1", empireTokens);
            }

            // v9.0 Family pride: a warm word about how the family business keeps growing (Thursday at 10 hearts,
            // rotated daily across 3 variants; assets are rebuilt every morning so the line never repeats 2 days in a row)
            if (profile.IsExpansionActive)
            {
                int prideVariant = (Math.Max(0, Game1.Date.TotalDays) % 3) + 1;
                dict["Thu10"] = I18n.Get($"grown_child.empire.family_pride.v{prideVariant}", empireTokens);
            }

            // v9.0 New home: on the day of a real move to another map and the next day, the child's first line
            // of the day welcomes the parent to the new address (birthday / anniversary lines keep priority).
            int relocDay = profile.Territory?.LastRelocationTotalDay ?? 0;
            int sinceReloc = Game1.Date.TotalDays - relocDay;
            if (relocDay > 0 && sinceReloc >= 0 && sinceReloc <= 1)
            {
                string todayDateKey = $"{(Game1.currentSeason ?? "spring").Trim().ToLowerInvariant()}_{Math.Clamp(Game1.dayOfMonth, 1, 28)}";
                if (!dict.ContainsKey(todayDateKey))
                {
                    string newHomeLine;
                    if (profile.IsMarried && !string.IsNullOrWhiteSpace(profile.PartnerNpcId))
                    {
                        var homePartnerNpc = Game1.getCharacterFromName(profile.PartnerNpcId, mustBeVillager: false);
                        newHomeLine = I18n.Get("grown_child.empire.new_home.married", new
                        {
                            parentTitle,
                            childName = safeChildName,
                            location = locLabel,
                            partnerName = homePartnerNpc?.displayName ?? profile.PartnerNpcId
                        });
                    }
                    else
                    {
                        newHomeLine = I18n.Get("grown_child.empire.new_home.solo", new
                        {
                            parentTitle,
                            childName = safeChildName,
                            location = locLabel
                        });
                    }
                    dict[todayDateKey] = newHomeLine;
                }
            }
        }

        return dict;
    }

    private void InvalidateChildAssetKeys(
        IEnumerable<string>? childNpcIds,
        IEnumerable<string>? partnerIds = null,
        bool clearBakerCache = true)
    {
        if (clearBakerCache)
        {
            GrownChildSpriteBaker.Instance.ClearCache();
        }

        if (_helper == null)
            return;

        try
        {
            var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Data/Characters",
                "Data/NPCGiftTastes"
            };

            if (IsSystemActive && childNpcIds != null)
            {
                foreach (string rawId in childNpcIds)
                {
                    if (string.IsNullOrWhiteSpace(rawId))
                        continue;
                    string id = rawId.Trim();
                    // v9.3.14 Only invalidate virtual VB_Child_* assets while OnAssetRequested can actively
                    // serve them (avoids SMAPI "Skipped reload ... because the underlying asset no longer exists"
                    // during ReturnToTitle, RevertPromotedChild, CancelIfDisabled, and removed-ID syncs).
                    if (!_profilesById.ContainsKey(id))
                        continue;
                    targets.Add($"Characters/{id}");
                    targets.Add($"Portraits/{id}");
                    targets.Add($"Characters/Dialogue/{id}");
                    targets.Add($"Characters/schedules/{id}");
                }
            }

            if (partnerIds != null)
            {
                foreach (string rawPid in partnerIds)
                {
                    if (string.IsNullOrWhiteSpace(rawPid))
                        continue;
                    targets.Add($"Characters/Dialogue/{rawPid.Trim()}");
                }
            }

            // Use predicate matching NameWithoutLocale so BOTH locale-neutral AND localized cache entries
            // (e.g. Characters/VB_Child_X.es-ES, Portraits/VB_Child_X.es-ES, Characters/Dialogue/VB_Child_X.es-ES)
            // are guaranteed to be evicted and propagated to live textures!
            _helper.GameContent.InvalidateCache(asset =>
            {
                if (asset == null)
                    return false;
                foreach (string key in targets)
                {
                    if (asset.NameWithoutLocale.IsEquivalentTo(key))
                        return true;
                }
                return false;
            });
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChild] Localized asset invalidation failed: {ex.Message}", LogLevel.Trace);
        }
    }

    public void InvalidateAssetsForProfile(GrownChildProfile profile)
    {
        if (profile == null) return;
        InvalidateChildAssetKeys(
            new[] { profile.ChildNpcId },
            string.IsNullOrWhiteSpace(profile.PartnerNpcId) ? null : new[] { profile.PartnerNpcId },
            clearBakerCache: true);
    }

    public void InvalidateAllGrownChildAssets()
    {
        var childIds = new List<string>(_profilesById.Count);
        var partnerIds = new List<string>();
        foreach (var p in _profilesById.Values)
        {
            if (p == null)
                continue;
            if (!string.IsNullOrWhiteSpace(p.ChildNpcId))
                childIds.Add(p.ChildNpcId);
            if (!string.IsNullOrWhiteSpace(p.PartnerNpcId))
                partnerIds.Add(p.PartnerNpcId);
        }
        InvalidateChildAssetKeys(childIds, partnerIds, clearBakerCache: true);
    }
}
