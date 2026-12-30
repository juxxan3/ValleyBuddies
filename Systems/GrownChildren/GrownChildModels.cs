using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Full appearance recipe for a Valley Buddies grown child NPC.
/// Serialized cleanly in SaveData and synced as lightweight JSON (~400 bytes) in Co-op.
/// </summary>
public sealed class GrownChildAppearance
{
    public bool IsMale { get; set; } = false;
    public string Pronouns { get; set; } = "Female"; // "Female" | "Male" | "Neutral"
    public int SkinIndex { get; set; } = 0;
    public int HairStyle { get; set; } = 0;
    public string HairColorHex { get; set; } = "#5A3825";
    public string EyeColorHex { get; set; } = "#3A7D44";
    public string ShirtId { get; set; } = GrownChildSpriteBaker.DefaultDyeableShirtId;
    public string ShirtTintHex { get; set; } = "#FFFFFF";
    public string PantsId { get; set; } = "0";
    public string PantsColorHex { get; set; } = "#2E4F7A";
    public int AccessoryIndex { get; set; } = -1;
    public int ShoeColorIndex { get; set; } = 0;
    public string PortraitId { get; set; } = string.Empty;

    public string ComputeCacheKey()
    {
        return $"{(IsMale ? "M" : "F")}|{SkinIndex}|{HairStyle}|{HairColorHex}|{EyeColorHex}|{ShirtId}|{ShirtTintHex}|{PantsId}|{PantsColorHex}|{AccessoryIndex}|{ShoeColorIndex}";
    }

    public GrownChildAppearance Clone()
    {
        return new GrownChildAppearance
        {
            IsMale = IsMale,
            Pronouns = Pronouns,
            SkinIndex = SkinIndex,
            HairStyle = HairStyle,
            HairColorHex = HairColorHex,
            EyeColorHex = EyeColorHex,
            ShirtId = ShirtId,
            ShirtTintHex = ShirtTintHex,
            PantsId = PantsId,
            PantsColorHex = PantsColorHex,
            AccessoryIndex = AccessoryIndex,
            ShoeColorIndex = ShoeColorIndex,
            PortraitId = PortraitId
        };
    }

    public static Color ParseHexColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return fallback;

        string clean = hex.Trim().TrimStart('#');
        if (clean.Length == 6
            && byte.TryParse(clean.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte r)
            && byte.TryParse(clean.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte g)
            && byte.TryParse(clean.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b))
        {
            return new Color(r, g, b, (byte)255);
        }

        if (clean.Length == 8
            && byte.TryParse(clean.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte r8)
            && byte.TryParse(clean.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte g8)
            && byte.TryParse(clean.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b8)
            && byte.TryParse(clean.Substring(6, 2), System.Globalization.NumberStyles.HexNumber, null, out byte a8))
        {
            return new Color(r8, g8, b8, a8);
        }

        return fallback;
    }

    public static string ToHexColor(Color color)
    {
        return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }
}

/// <summary>
/// Lightweight financial ledger entry recorded when a grown child earns gold (crop/ranch/forage/partner bonus)
/// or spends gold (seeds, decor, upgrades, gifts). Capped to the most recent 16 entries per child.
/// </summary>
public sealed class ChildLedgerEntry
{
    public int Year { get; set; } = 1;
    public string Season { get; set; } = "spring";
    public int Day { get; set; } = 1;
    public int DeltaGold { get; set; } = 0;
    public int BalanceAfter { get; set; } = 0;
    public string Kind { get; set; } = "sale_crop"; // sale_crop | sale_ranch | sale_fish | sale_forage | partner_bonus | buy_seeds | buy_gear | buy_decor | buy_upgrade | buy_gift
    public string DetailText { get; set; } = string.Empty;

    public ChildLedgerEntry Clone() => new()
    {
        Year = Year,
        Season = Season ?? "spring",
        Day = Day,
        DeltaGold = DeltaGold,
        BalanceAfter = BalanceAfter,
        Kind = Kind ?? "sale_crop",
        DetailText = DetailText ?? string.Empty
    };
}

/// <summary>
/// Persistent profile for one promoted vanilla Child living as a full dynamic NPC.
/// </summary>
public sealed class GrownChildProfile
{
    public string ChildNpcId { get; set; } = string.Empty;
    public long OwnerFarmerId { get; set; }
    public int SlotIndex { get; set; }
    public string SourceChildName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ParentTitle { get; set; } = string.Empty;
    public string SpouseParentTitle { get; set; } = string.Empty;
    public string HomeLocationName { get; set; } = "FarmHouse";
    public int OriginalChildTileX { get; set; } = 10;
    public int OriginalChildTileY { get; set; } = 6;
    public string BirthdaySeason { get; set; } = "spring";
    public int BirthdayDay { get; set; } = 15;
    public string PersonalityArchetype { get; set; } = "Adventurous"; // Adventurous | Cozy | Scholarly | Shy | Playful
    public string CaveArchetype { get; set; } = "MinerArtisan";       // Vanguard | MinerArtisan | SupportHealer | TechnicalArcane | CautiousFortune | ChildProtected
    public bool AllowCaveCombat { get; set; } = true;
    public int GrownOnTotalDay { get; set; }
    public int IndependentOnTotalDay { get; set; } = 0;
    public bool IsIndependent { get; set; } = false;
    public bool IndependenceRequested { get; set; } = false;
    public bool IndependenceApproved { get; set; } = false;
    public bool IndependenceDeclinedStayHome { get; set; } = false;
    public int IndependenceDeferredUntilTotalDay { get; set; } = 0;
    public string AssignedCottageIndoorsName { get; set; } = string.Empty;
    public int AssignedCottageTileX { get; set; } = -1;
    public int AssignedCottageTileY { get; set; } = -1;
    public bool ThankYouScenePlayed { get; set; } = false;
    public bool HasBoughtSeedsThisSeason { get; set; } = false;
    public string LastSeedPurchaseSeason { get; set; } = string.Empty;
    public int LastHarvestGiftTotalDay { get; set; } = 0;
    public int LastFarmHelpTotalDay { get; set; } = 0;
    /// <summary>v9.3.11 One-time stamp of the child crop marker on crops already growing in the child's soil before v9.3.11.</summary>
    public bool CropOwnerMarkersMigrated { get; set; } = false;
    public int SavingsGold { get; set; } = 0;
    public int TotalGoldEarned { get; set; } = 0;
    public int TotalCropsHarvested { get; set; } = 0;
    public int GrowthStage { get; set; } = 1; // 1=Home, 2=Starter Cottage (6 tiles), 3=Growing Farmer (12 tiles), 4=Big Cottage (18 tiles)
    public List<string> PurchasedItemIds { get; set; } = new();
    public int LastAutonomousPurchaseTotalDay { get; set; } = 0;
    public bool BigCottageUpgradeRequested { get; set; } = false;
    public bool BigCottageUpgraded { get; set; } = false;
    public bool BigCottageCelebrationPlayed { get; set; } = false;
    public int BigCottageDeferredUntilTotalDay { get; set; } = 0;
    public string CareerPath { get; set; } = "Farmer"; // "Farmer" | "Rancher" | "Fisher"
    public string AssignedCoopIndoorsName { get; set; } = string.Empty;
    public int AssignedCoopTileX { get; set; } = -1;
    public int AssignedCoopTileY { get; set; } = -1;
    public bool CoopRequested { get; set; } = false;
    public int CoopTier { get; set; } = 0; // 0=none, 1=Coop, 2=Big Coop, 3=Deluxe Coop
    public string AssignedBarnIndoorsName { get; set; } = string.Empty;
    public int AssignedBarnTileX { get; set; } = -1;
    public int AssignedBarnTileY { get; set; } = -1;
    public bool BarnRequested { get; set; } = false;
    public int BarnTier { get; set; } = 0; // 0=none, 1=Barn, 2=Big Barn, 3=Deluxe Barn
    public int PendingRanchTileX { get; set; } = -1;
    public int PendingRanchTileY { get; set; } = -1;
    public int RanchDeferredUntilTotalDay { get; set; } = 0;
    public int TotalAnimalProductsSold { get; set; } = 0;
    public int LastMarnieVisitTotalDay { get; set; } = 0;
    public string PendingMarnieAnimalPurchaseKind { get; set; } = string.Empty; // "" | "Coop" | "Barn"
    public string PendingRanchPlacementReviewKind { get; set; } = string.Empty; // "" | "Coop" | "Barn"
    public string PartnerNpcId { get; set; } = string.Empty;
    public int CourtshipStage { get; set; } = 0; // 0=None, 1=WeeklyVisits, 2=ReadyToAnnounce, 3=Engaged, 4=Married
    public int CourtshipVisitsCompleted { get; set; } = 0;
    public int LastCourtshipVisitTotalDay { get; set; } = 0;
    /// <summary>v13.1.2 The day they may meet somebody: some time after moving into the big house, or after losing somebody.</summary>
    public int CourtshipStartsOn { get; set; } = 0;
    public int WeddingScheduledTotalDay { get; set; } = 0;
    public int PartnerMarriedOnTotalDay { get; set; } = 0;
    public int MarriageDeferredUntilTotalDay { get; set; } = 0;
    public bool WeddingCutscenePlayed { get; set; } = false;
    public bool MarriageDeclined { get; set; } = false;
    public string DecorThemeId { get; set; } = string.Empty; // rustic_wood | botanical | scholar_cozy | coastal | modern_farm
    public List<string> InstalledDecorStepIds { get; set; } = new();
    public bool AppliedWallpaperAndFloor { get; set; } = false;
    /// <summary>v9.5.0 Dynamic layouts: persisted spatial plan ("A".."D"; empty = legacy plan A, not yet assigned).</summary>
    public string DecorLayoutPlanId { get; set; } = string.Empty;
    /// <summary>v9.5.0 Dynamic layouts: bumped on every theme change / relayout so the deterministic seed (and plan) changes.</summary>
    public int DecorLayoutGeneration { get; set; } = 0;
    /// <summary>v9.5.0 Season's End Family Portrait album: "year|seasonIndex|npc1,npc2|farmerId1,farmerId2" (max 12).</summary>
    public List<string> FamilyPortraitAlbum { get; set; } = new();
    public int TotalGoldSpent { get; set; } = 0;
    public List<ChildLedgerEntry> RecentLedger { get; set; } = new();
    public Dictionary<string, int> SeedInventory { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> ForageBasketIds { get; set; } = new();
    public List<string> HarvestBasketIds { get; set; } = new();
    public int LoanOwedToParentGold { get; set; } = 0;
    public int LoanDeferredUntilTotalDay { get; set; } = 0;
    /// <summary>Gold still owed to the parent for the town past the hills. It is paid back a little every Sunday.</summary>
    public int TownLoanOwedGold { get; set; } = 0;
    public int LowFundsSinceTotalDay { get; set; } = 0;
    public string PendingRobinErrandKind { get; set; } = string.Empty; // "" | "BigCottage" | "Coop" | "Barn" | "BigCoop" | "DeluxeCoop" | "BigBarn" | "DeluxeBarn"
    public bool HasCustomMiniFarmZone { get; set; } = false;
    public int MiniFarmZoneX { get; set; } = -1;
    public int MiniFarmZoneY { get; set; } = -1;
    public int MiniFarmZoneWidth { get; set; } = 0;
    public int MiniFarmZoneHeight { get; set; } = 0;
    public bool FarmZonePrompted { get; set; } = false;
    public List<string> SentProgressLetterIds { get; set; } = new();
    public int LastProgressLetterTotalDay { get; set; } = 0;
    public string PendingParentHelpLetterKind { get; set; } = string.Empty; // "" | "scarecrow" | "sprinkler" | "watering" | "decor"
    public int LastBirthdayCelebratedYear { get; set; } = 0;
    public int LastDinnerInviteTotalDay { get; set; } = 0;
    public int DinnerScheduledTotalDay { get; set; } = 0;
    public int LastAnniversaryLetterYear { get; set; } = 0;
    public int TotalFishCaught { get; set; } = 0;
    public int FishingRodTier { get; set; } = 1; // 1=Bamboo Pole, 2=Fiberglass Rod, 3=Iridium Rod
    public List<string> FishBasketIds { get; set; } = new();
    public Dictionary<string, int> BackpackItems { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>v9.0 One-time "Family Empire" 50,000g milestone letter already sent to the parent (retro-compatible, default false).</summary>
    public bool SentEmpire50kMilestoneLetter { get; set; } = false;
    /// <summary>v9.1.0 Strategy for a Rancher child on a non-buildable territory: "" | "artisan_workshop" | "liquidated".</summary>
    public string NonBuildableRanchStrategy { get; set; } = string.Empty;
    /// <summary>v9.1.0 Custom branch business name chosen by the parent (empty = localized default).</summary>
    public string BranchCustomName { get; set; } = string.Empty;

    /// <summary>What has been lived with them since they were born, one page for each thing: "night=12|word=40:hen|date=230:421".</summary>
    public string Album { get; set; } = string.Empty;

    /// <summary>From which day they can ask again for a shop of their own beside their home.</summary>
    public int ShopAsksOn { get; set; } = 0;

    /// <summary>v13.1.0 The day when the shop that Robin built was opened. Zero, never: somebody who sold at home still has that day ahead.</summary>
    public int ShopOpenedOn { get; set; } = 0;
    /// <summary>v9.1.0 In-game year the branch was founded / signboard first placed (0 = uninitialized).</summary>
    public int BranchFoundedYear { get; set; } = 0;
    public string BranchSignLocationName { get; set; } = string.Empty;
    public int BranchSignTileX { get; set; } = -1;
    public int BranchSignTileY { get; set; } = -1;
    public bool BranchSignRemovedByPlayer { get; set; } = false;
    /// <summary>v9.1.1 (Q10) Animal ids the child bought / owns, used to detect animals sold by the player outside a liquidation.</summary>
    public List<long> TrackedOwnedAnimalIds { get; set; } = new();
    /// <summary>v9.1.1 (Q10) Total day until which Marnie re-purchases stay paused after the player sold the child's animals (0 = none).</summary>
    public int AnimalRebuyPauseUntilTotalDay { get; set; } = 0;
    public ChildTerritoryData Territory { get; set; } = new();
    public GrownChildAppearance Appearance { get; set; } = new();

    public const string MaterialWood = "wood";
    public const string MaterialStone = "stone";
    public const string MaterialFiber = "fiber";
    public const int MaxBackpackStackPerItem = 9999;
    public const int MaxBackpackDistinctItems = 32;

    public bool IsFarmer => string.IsNullOrWhiteSpace(CareerPath) || string.Equals(CareerPath, "Farmer", StringComparison.OrdinalIgnoreCase);
    public bool IsRancher => string.Equals(CareerPath, "Rancher", StringComparison.OrdinalIgnoreCase);
    public bool IsFisher => string.Equals(CareerPath, "Fisher", StringComparison.OrdinalIgnoreCase);
    /// <summary>v9.1.1 (Q02) Rancher who sold the ranch on a non-buildable map but kept the career: works an orchard and saves.</summary>
    public bool IsLiquidatedRancher => IsRancher && string.Equals(NonBuildableRanchStrategy, "liquidated", StringComparison.OrdinalIgnoreCase);
    public bool IsMarried => CourtshipStage >= 4 && !string.IsNullOrWhiteSpace(PartnerNpcId);
    public string EffectiveTerritoryLocationName => string.IsNullOrWhiteSpace(Territory?.LocationName) ? "Farm" : Territory.LocationName.Trim();
    public bool IsExpansionActive => Territory != null && Territory.ExpansionUnlocked;

    public Rectangle GetCustomMiniFarmRect()
    {
        return HasCustomMiniFarmZone && MiniFarmZoneX >= 0 && MiniFarmZoneY >= 0 && MiniFarmZoneWidth > 0 && MiniFarmZoneHeight > 0
            ? new Rectangle(MiniFarmZoneX, MiniFarmZoneY, MiniFarmZoneWidth, MiniFarmZoneHeight)
            : Rectangle.Empty;
    }

    public int GetTotalSeedsCount()
    {
        if (SeedInventory == null || SeedInventory.Count == 0)
            return 0;
        int total = 0;
        foreach (var kv in SeedInventory)
        {
            if (kv.Value > 0)
                total += kv.Value;
        }
        return total;
    }

    public int GetSeasonalSeedsCount(string? season)
    {
        if (SeedInventory == null || SeedInventory.Count == 0)
            return 0;
        string s = (season ?? StardewValley.Game1.currentSeason ?? "spring").Trim().ToLowerInvariant();
        var allowed = GrownChildEconomyService.GetAllowedSeedIdsForSeason(s);
        int total = 0;
        foreach (var kv in SeedInventory)
        {
            if (kv.Value <= 0)
                continue;
            string clean = GrownChildMiniFarmService.UnqualifySeedId(kv.Key);
            if (allowed.Contains(clean))
                total += kv.Value;
        }
        return total;
    }

    public GrownChildBackpackSummary GetBackpackSummary()
    {
        Territory ??= new ChildTerritoryData();
        int extraCount = 0;
        if (BackpackItems != null && BackpackItems.Count > 0)
        {
            foreach (var kv in BackpackItems)
            {
                if (kv.Value > 0)
                    extraCount += kv.Value;
            }
        }

        return new GrownChildBackpackSummary(
            Wood: Math.Max(0, Territory.WoodCount),
            Stone: Math.Max(0, Territory.StoneCount),
            Fiber: Math.Max(0, Territory.FiberCount),
            Seeds: GetTotalSeedsCount(),
            Harvest: HarvestBasketIds?.Count ?? 0,
            Fish: FishBasketIds?.Count ?? 0,
            Forage: ForageBasketIds?.Count ?? 0,
            ExtraItems: extraCount);
    }

    public int GetMaterialCountInBackpack(string? materialOrItemId)
    {
        if (string.IsNullOrWhiteSpace(materialOrItemId))
            return 0;

        Territory ??= new ChildTerritoryData();
        string norm = NormalizeBackpackMaterialKey(materialOrItemId);
        return norm switch
        {
            MaterialWood => Math.Max(0, Territory.WoodCount),
            MaterialStone => Math.Max(0, Territory.StoneCount),
            MaterialFiber => Math.Max(0, Territory.FiberCount),
            _ => (BackpackItems != null && BackpackItems.TryGetValue(norm, out int qty) && qty > 0) ? qty : 0
        };
    }

    public int AddMaterialToBackpack(string? materialOrItemId, int amount)
    {
        if (string.IsNullOrWhiteSpace(materialOrItemId) || amount <= 0)
            return 0;

        Territory ??= new ChildTerritoryData();
        string norm = NormalizeBackpackMaterialKey(materialOrItemId);
        if (norm == MaterialWood)
        {
            int before = Math.Max(0, Territory.WoodCount);
            Territory.WoodCount = Math.Clamp(before + amount, 0, MaxBackpackStackPerItem);
            return Territory.WoodCount - before;
        }
        if (norm == MaterialStone)
        {
            int before = Math.Max(0, Territory.StoneCount);
            Territory.StoneCount = Math.Clamp(before + amount, 0, MaxBackpackStackPerItem);
            return Territory.StoneCount - before;
        }
        if (norm == MaterialFiber)
        {
            int before = Math.Max(0, Territory.FiberCount);
            Territory.FiberCount = Math.Clamp(before + amount, 0, MaxBackpackStackPerItem);
            return Territory.FiberCount - before;
        }

        BackpackItems ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (!BackpackItems.ContainsKey(norm) && BackpackItems.Count >= MaxBackpackDistinctItems)
            return 0;

        int prev = BackpackItems.TryGetValue(norm, out int cur) ? Math.Max(0, cur) : 0;
        int next = Math.Clamp(prev + amount, 0, MaxBackpackStackPerItem);
        BackpackItems[norm] = next;
        return next - prev;
    }

    public bool ConsumeMaterialFromBackpack(string? materialOrItemId, int amount)
    {
        if (string.IsNullOrWhiteSpace(materialOrItemId) || amount <= 0)
            return false;

        Territory ??= new ChildTerritoryData();
        string norm = NormalizeBackpackMaterialKey(materialOrItemId);
        if (norm == MaterialWood)
        {
            if (Territory.WoodCount < amount)
                return false;
            Territory.WoodCount = Math.Max(0, Territory.WoodCount - amount);
            return true;
        }
        if (norm == MaterialStone)
        {
            if (Territory.StoneCount < amount)
                return false;
            Territory.StoneCount = Math.Max(0, Territory.StoneCount - amount);
            return true;
        }
        if (norm == MaterialFiber)
        {
            if (Territory.FiberCount < amount)
                return false;
            Territory.FiberCount = Math.Max(0, Territory.FiberCount - amount);
            return true;
        }

        if (BackpackItems == null || !BackpackItems.TryGetValue(norm, out int cur) || cur < amount)
            return false;

        int rem = cur - amount;
        if (rem <= 0)
            BackpackItems.Remove(norm);
        else
            BackpackItems[norm] = rem;
        return true;
    }

    public void SanitizeBackpack()
    {
        Territory ??= new ChildTerritoryData();
        Territory.NormalizeAndSanitize();

        if (BackpackItems == null)
        {
            BackpackItems = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            return;
        }

        var clean = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in BackpackItems)
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value <= 0)
                continue;
            string norm = NormalizeBackpackMaterialKey(kv.Key);
            if (norm == MaterialWood)
            {
                Territory.WoodCount = Math.Clamp(Territory.WoodCount + kv.Value, 0, MaxBackpackStackPerItem);
                continue;
            }
            if (norm == MaterialStone)
            {
                Territory.StoneCount = Math.Clamp(Territory.StoneCount + kv.Value, 0, MaxBackpackStackPerItem);
                continue;
            }
            if (norm == MaterialFiber)
            {
                Territory.FiberCount = Math.Clamp(Territory.FiberCount + kv.Value, 0, MaxBackpackStackPerItem);
                continue;
            }
            if (!clean.ContainsKey(norm) && clean.Count >= MaxBackpackDistinctItems)
                continue;
            int prev = clean.TryGetValue(norm, out int ex) ? ex : 0;
            clean[norm] = Math.Clamp(prev + kv.Value, 0, MaxBackpackStackPerItem);
        }

        BackpackItems = clean;
    }

    public static string NormalizeBackpackMaterialKey(string raw)
    {
        string trimmed = raw.Trim();
        string lower = trimmed.ToLowerInvariant();
        return lower switch
        {
            "wood" or "388" or "(o)388" => MaterialWood,
            "stone" or "390" or "(o)390" => MaterialStone,
            "fiber" or "771" or "(o)771" => MaterialFiber,
            _ => trimmed
        };
    }

    public GrownChildProfile Clone()
    {
        return new GrownChildProfile
        {
            ChildNpcId = ChildNpcId,
            OwnerFarmerId = OwnerFarmerId,
            SlotIndex = SlotIndex,
            SourceChildName = SourceChildName,
            DisplayName = DisplayName,
            ParentTitle = ParentTitle,
            SpouseParentTitle = SpouseParentTitle,
            HomeLocationName = HomeLocationName,
            OriginalChildTileX = OriginalChildTileX,
            OriginalChildTileY = OriginalChildTileY,
            BirthdaySeason = BirthdaySeason,
            BirthdayDay = BirthdayDay,
            PersonalityArchetype = PersonalityArchetype,
            CaveArchetype = CaveArchetype,
            AllowCaveCombat = AllowCaveCombat,
            GrownOnTotalDay = GrownOnTotalDay,
            IndependentOnTotalDay = IndependentOnTotalDay,
            IsIndependent = IsIndependent,
            IndependenceRequested = IndependenceRequested,
            IndependenceApproved = IndependenceApproved,
            IndependenceDeclinedStayHome = IndependenceDeclinedStayHome,
            IndependenceDeferredUntilTotalDay = IndependenceDeferredUntilTotalDay,
            AssignedCottageIndoorsName = AssignedCottageIndoorsName,
            AssignedCottageTileX = AssignedCottageTileX,
            AssignedCottageTileY = AssignedCottageTileY,
            ThankYouScenePlayed = ThankYouScenePlayed,
            HasBoughtSeedsThisSeason = HasBoughtSeedsThisSeason,
            LastSeedPurchaseSeason = LastSeedPurchaseSeason,
            LastHarvestGiftTotalDay = LastHarvestGiftTotalDay,
            LastFarmHelpTotalDay = LastFarmHelpTotalDay,
            CropOwnerMarkersMigrated = CropOwnerMarkersMigrated,
            SavingsGold = SavingsGold,
            TotalGoldEarned = TotalGoldEarned,
            TotalCropsHarvested = TotalCropsHarvested,
            GrowthStage = GrowthStage,
            PurchasedItemIds = PurchasedItemIds != null ? new List<string>(PurchasedItemIds) : new List<string>(),
            LastAutonomousPurchaseTotalDay = LastAutonomousPurchaseTotalDay,
            BigCottageUpgradeRequested = BigCottageUpgradeRequested,
            BigCottageUpgraded = BigCottageUpgraded,
            BigCottageCelebrationPlayed = BigCottageCelebrationPlayed,
            BigCottageDeferredUntilTotalDay = BigCottageDeferredUntilTotalDay,
            CareerPath = string.IsNullOrWhiteSpace(CareerPath) ? "Farmer" : CareerPath,
            AssignedCoopIndoorsName = AssignedCoopIndoorsName,
            AssignedCoopTileX = AssignedCoopTileX,
            AssignedCoopTileY = AssignedCoopTileY,
            CoopRequested = CoopRequested,
            CoopTier = CoopTier,
            AssignedBarnIndoorsName = AssignedBarnIndoorsName,
            AssignedBarnTileX = AssignedBarnTileX,
            AssignedBarnTileY = AssignedBarnTileY,
            BarnRequested = BarnRequested,
            BarnTier = BarnTier,
            PendingRanchTileX = PendingRanchTileX,
            PendingRanchTileY = PendingRanchTileY,
            RanchDeferredUntilTotalDay = RanchDeferredUntilTotalDay,
            TotalAnimalProductsSold = TotalAnimalProductsSold,
            LastMarnieVisitTotalDay = LastMarnieVisitTotalDay,
            PendingMarnieAnimalPurchaseKind = PendingMarnieAnimalPurchaseKind ?? string.Empty,
            PendingRanchPlacementReviewKind = PendingRanchPlacementReviewKind ?? string.Empty,
            PartnerNpcId = PartnerNpcId ?? string.Empty,
            CourtshipStage = CourtshipStage,
            CourtshipVisitsCompleted = CourtshipVisitsCompleted,
            LastCourtshipVisitTotalDay = LastCourtshipVisitTotalDay,
            CourtshipStartsOn = CourtshipStartsOn,
            WeddingScheduledTotalDay = WeddingScheduledTotalDay,
            PartnerMarriedOnTotalDay = PartnerMarriedOnTotalDay,
            MarriageDeferredUntilTotalDay = MarriageDeferredUntilTotalDay,
            WeddingCutscenePlayed = WeddingCutscenePlayed,
            MarriageDeclined = MarriageDeclined,
            DecorThemeId = DecorThemeId ?? string.Empty,
            InstalledDecorStepIds = InstalledDecorStepIds != null ? new List<string>(InstalledDecorStepIds) : new List<string>(),
            AppliedWallpaperAndFloor = AppliedWallpaperAndFloor,
            DecorLayoutPlanId = DecorLayoutPlanId ?? string.Empty,
            DecorLayoutGeneration = DecorLayoutGeneration,
            FamilyPortraitAlbum = FamilyPortraitAlbum != null ? new List<string>(FamilyPortraitAlbum) : new List<string>(),
            TotalGoldSpent = TotalGoldSpent,
            RecentLedger = CloneLedgerEntries(RecentLedger),
            SeedInventory = SeedInventory != null
                ? new Dictionary<string, int>(SeedInventory, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            ForageBasketIds = ForageBasketIds != null ? new List<string>(ForageBasketIds) : new List<string>(),
            HarvestBasketIds = HarvestBasketIds != null ? new List<string>(HarvestBasketIds) : new List<string>(),
            LoanOwedToParentGold = LoanOwedToParentGold,
            LoanDeferredUntilTotalDay = LoanDeferredUntilTotalDay,
            LowFundsSinceTotalDay = LowFundsSinceTotalDay,
            PendingRobinErrandKind = PendingRobinErrandKind ?? string.Empty,
            HasCustomMiniFarmZone = HasCustomMiniFarmZone,
            MiniFarmZoneX = MiniFarmZoneX,
            MiniFarmZoneY = MiniFarmZoneY,
            MiniFarmZoneWidth = MiniFarmZoneWidth,
            MiniFarmZoneHeight = MiniFarmZoneHeight,
            FarmZonePrompted = FarmZonePrompted,
            SentProgressLetterIds = SentProgressLetterIds != null ? new List<string>(SentProgressLetterIds) : new List<string>(),
            LastProgressLetterTotalDay = LastProgressLetterTotalDay,
            PendingParentHelpLetterKind = PendingParentHelpLetterKind ?? string.Empty,
            LastBirthdayCelebratedYear = LastBirthdayCelebratedYear,
            LastDinnerInviteTotalDay = LastDinnerInviteTotalDay,
            DinnerScheduledTotalDay = DinnerScheduledTotalDay,
            LastAnniversaryLetterYear = LastAnniversaryLetterYear,
            TotalFishCaught = TotalFishCaught,
            FishingRodTier = FishingRodTier,
            FishBasketIds = FishBasketIds != null ? new List<string>(FishBasketIds) : new List<string>(),
            BackpackItems = BackpackItems != null
                ? new Dictionary<string, int>(BackpackItems, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            SentEmpire50kMilestoneLetter = SentEmpire50kMilestoneLetter,
            NonBuildableRanchStrategy = NonBuildableRanchStrategy ?? string.Empty,
            BranchCustomName = BranchCustomName ?? string.Empty,
            Album = Album ?? string.Empty,
            ShopAsksOn = ShopAsksOn,
            ShopOpenedOn = ShopOpenedOn,
            BranchFoundedYear = BranchFoundedYear,
            BranchSignLocationName = BranchSignLocationName ?? string.Empty,
            BranchSignTileX = BranchSignTileX,
            BranchSignTileY = BranchSignTileY,
            BranchSignRemovedByPlayer = BranchSignRemovedByPlayer,
            TrackedOwnedAnimalIds = TrackedOwnedAnimalIds != null ? new List<long>(TrackedOwnedAnimalIds) : new List<long>(),
            AnimalRebuyPauseUntilTotalDay = AnimalRebuyPauseUntilTotalDay,
            Territory = Territory?.Clone() ?? new ChildTerritoryData(),
            Appearance = Appearance?.Clone() ?? new GrownChildAppearance()
        };
    }

    private static List<ChildLedgerEntry> CloneLedgerEntries(List<ChildLedgerEntry>? source)
    {
        if (source == null || source.Count == 0)
            return new List<ChildLedgerEntry>();

        var result = new List<ChildLedgerEntry>(source.Count);
        for (int i = 0; i < source.Count; i++)
        {
            if (source[i] != null)
                result.Add(source[i].Clone());
        }
        return result;
    }
}

/// <summary>
/// Unified read-only snapshot of a grown child's modular backpack across all professions
/// (building materials, seeds, harvests, fish, forage, and generic future career items).
/// </summary>
public readonly record struct GrownChildBackpackSummary(
    int Wood,
    int Stone,
    int Fiber,
    int Seeds,
    int Harvest,
    int Fish,
    int Forage,
    int ExtraItems)
{
    public int TotalCount => Wood + Stone + Fiber + Seeds + Harvest + Fish + Forage + ExtraItems;
    public bool IsEmpty => TotalCount <= 0;
}

/// <summary>
/// v9.2.0 Colored functional zone inside a grown child's territory ("crops", "ranch", "buildings", "artisan").
/// Save-safe plain data serialized inside <see cref="ChildTerritoryData.ColoredZones"/>.
/// </summary>
public sealed class TerritoryColoredZone
{
    public const string KindCrops = "crops";
    public const string KindRanch = "ranch";
    public const string KindBuildings = "buildings";
    public const string KindArtisan = "artisan";

    public string Kind { get; set; } = KindCrops;
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    public Rectangle ToRectangle()
    {
        return X >= 0 && Y >= 0 && Width > 0 && Height > 0
            ? new Rectangle(X, Y, Width, Height)
            : Rectangle.Empty;
    }

    public TerritoryColoredZone Clone() => new()
    {
        Kind = NormalizeKind(Kind),
        X = X,
        Y = Y,
        Width = Width,
        Height = Height
    };

    public static string NormalizeKind(string? raw)
    {
        return (raw ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            KindRanch => KindRanch,
            KindBuildings => KindBuildings,
            KindArtisan => KindArtisan,
            _ => KindCrops
        };
    }
}

/// <summary>
/// Save-safe multi-farm territory and autonomous expansion state for an independent grown child (v8.4.0+).
/// </summary>
public sealed class ChildTerritoryData
{
    public const int MaxColoredZones = 16;
    public string LocationName { get; set; } = "Farm";
    public int BoundsX { get; set; } = 0;
    public int BoundsY { get; set; } = 0;
    public int BoundsWidth { get; set; } = 0;
    public int BoundsHeight { get; set; } = 0;
    public bool UsesExistingHouse { get; set; } = false;
    public bool ExpansionUnlocked { get; set; } = false;
    public bool ExpansionPrompted { get; set; } = false;
    public int ExpansionDeferredUntilTotalDay { get; set; } = 0;
    public int ExpansionUnlockedOnTotalDay { get; set; } = 0;
    public int ExpansionLevel { get; set; } = 1; // 1..4
    public int WoodCount { get; set; } = 0;
    public int StoneCount { get; set; } = 0;
    public int FiberCount { get; set; } = 0;
    public List<string> UnlockedTasks { get; set; } = new();
    public List<string> DisabledTasks { get; set; } = new();
    public List<string> OwnedEstateBuildingIds { get; set; } = new();
    public int LastAutonomousBuildTotalDay { get; set; } = 0;

    // v8.4.0 Real home relocation: where the child LIVES can differ from where they WORK (LocationName).
    /// <summary>Outdoor map holding the door of an existing (non-cottage) home, e.g. "IslandWest" for "IslandFarmHouse".</summary>
    public string HomeExteriorLocationName { get; set; } = string.Empty;
    /// <summary>Exterior door tile of the existing home on <see cref="HomeExteriorLocationName"/> (-1 = resolve from warps).</summary>
    public int HomeDoorX { get; set; } = -1;
    public int HomeDoorY { get; set; } = -1;
    /// <summary>Cottage interior kept intact (furniture, beds) while the child lives in an existing house elsewhere.</summary>
    public string ParkedCottageIndoorsName { get; set; } = string.Empty;

    // v9.0 Player-intent tombstones: estate kinds (e.g. "Shed", "FishPond", "Coop") the player demolished on purpose.
    // The autonomous builder never rebuilds them until the matching task is re-enabled by the parent.
    public List<string> PlayerRemovedEstateKinds { get; set; } = new();
    /// <summary>v9.0 Territory map that no longer exists (uninstalled map mod); kept so the Hub can explain it.</summary>
    public string OrphanedLocationName { get; set; } = string.Empty;
    /// <summary>v9.0 Game day of the last real home move to another map (Case A existing house / Case B cottage); 0 = never.</summary>
    public int LastRelocationTotalDay { get; set; } = 0;
    /// <summary>v9.2.0 Optional list of colored functional zones painted in the aerial territory view (max 16).</summary>
    public List<TerritoryColoredZone> ColoredZones { get; set; } = new();
    /// <summary>v9.3.4 Per-child toggle: when true, clears natural weeds/grass/twigs/stones/debris across the entire BFS-reachable territory map while keeping all player & sibling protections intact.</summary>
    public bool ClearEntireReachableMap { get; set; } = false;

    public bool IsEstateKindRemovedByPlayer(string? estateKind)
    {
        if (string.IsNullOrWhiteSpace(estateKind) || PlayerRemovedEstateKinds == null || PlayerRemovedEstateKinds.Count == 0)
            return false;

        string target = estateKind.Trim();
        for (int i = 0; i < PlayerRemovedEstateKinds.Count; i++)
        {
            if (string.Equals(PlayerRemovedEstateKinds[i], target, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public bool AddPlayerRemovedEstateKind(string? estateKind)
    {
        if (string.IsNullOrWhiteSpace(estateKind) || IsEstateKindRemovedByPlayer(estateKind))
            return false;

        PlayerRemovedEstateKinds ??= new List<string>();
        PlayerRemovedEstateKinds.Add(estateKind.Trim());
        return true;
    }

    public int ClearPlayerRemovedEstateKinds(IReadOnlyList<string> estateKinds)
    {
        if (estateKinds == null || PlayerRemovedEstateKinds == null || PlayerRemovedEstateKinds.Count == 0)
            return 0;

        int removed = 0;
        for (int i = PlayerRemovedEstateKinds.Count - 1; i >= 0; i--)
        {
            for (int k = 0; k < estateKinds.Count; k++)
            {
                if (string.Equals(PlayerRemovedEstateKinds[i], estateKinds[k], StringComparison.OrdinalIgnoreCase))
                {
                    PlayerRemovedEstateKinds.RemoveAt(i);
                    removed++;
                    break;
                }
            }
        }
        return removed;
    }

    public bool HasBounds => BoundsX >= 0 && BoundsY >= 0 && BoundsWidth > 0 && BoundsHeight > 0;

    public Rectangle GetBoundsRect()
    {
        return HasBounds
            ? new Rectangle(BoundsX, BoundsY, BoundsWidth, BoundsHeight)
            : Rectangle.Empty;
    }

    public void SetBoundsRect(Rectangle rect)
    {
        if (rect.X >= 0 && rect.Y >= 0 && rect.Width > 0 && rect.Height > 0)
        {
            BoundsX = rect.X;
            BoundsY = rect.Y;
            BoundsWidth = rect.Width;
            BoundsHeight = rect.Height;
        }
        else
        {
            BoundsX = 0;
            BoundsY = 0;
            BoundsWidth = 0;
            BoundsHeight = 0;
            ColoredZones?.Clear();
        }
    }

    public bool IsTaskUnlockedRaw(string? taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId) || UnlockedTasks == null || UnlockedTasks.Count == 0)
            return false;

        string target = taskId.Trim();
        for (int i = 0; i < UnlockedTasks.Count; i++)
        {
            if (string.Equals(UnlockedTasks[i], target, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public bool IsTaskDisabled(string? taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId) || DisabledTasks == null || DisabledTasks.Count == 0)
            return false;

        string target = taskId.Trim();
        for (int i = 0; i < DisabledTasks.Count; i++)
        {
            if (string.Equals(DisabledTasks[i], target, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public bool HasTask(string? taskId)
    {
        return IsTaskUnlockedRaw(taskId) && !IsTaskDisabled(taskId);
    }

    public bool UnlockTask(string? taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId))
            return false;

        UnlockedTasks ??= new List<string>();
        string clean = taskId.Trim();
        if (IsTaskUnlockedRaw(clean))
            return false;

        UnlockedTasks.Add(clean);
        return true;
    }

    public bool SetTaskEnabled(string? taskId, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(taskId) || !IsTaskUnlockedRaw(taskId))
            return false;

        string clean = taskId.Trim();
        DisabledTasks ??= new List<string>();
        if (enabled)
        {
            int removed = DisabledTasks.RemoveAll(t => string.Equals(t, clean, StringComparison.OrdinalIgnoreCase));
            return removed > 0;
        }

        if (IsTaskDisabled(clean))
            return false;

        DisabledTasks.Add(clean);
        return true;
    }

    public ChildTerritoryData Clone()
    {
        return new ChildTerritoryData
        {
            LocationName = string.IsNullOrWhiteSpace(LocationName) ? "Farm" : LocationName.Trim(),
            BoundsX = BoundsX,
            BoundsY = BoundsY,
            BoundsWidth = BoundsWidth,
            BoundsHeight = BoundsHeight,
            UsesExistingHouse = UsesExistingHouse,
            ExpansionUnlocked = ExpansionUnlocked,
            ExpansionPrompted = ExpansionPrompted,
            ExpansionDeferredUntilTotalDay = ExpansionDeferredUntilTotalDay,
            ExpansionUnlockedOnTotalDay = ExpansionUnlockedOnTotalDay,
            ExpansionLevel = ExpansionLevel,
            WoodCount = WoodCount,
            StoneCount = StoneCount,
            FiberCount = FiberCount,
            UnlockedTasks = UnlockedTasks != null ? new List<string>(UnlockedTasks) : new List<string>(),
            DisabledTasks = DisabledTasks != null ? new List<string>(DisabledTasks) : new List<string>(),
            OwnedEstateBuildingIds = OwnedEstateBuildingIds != null ? new List<string>(OwnedEstateBuildingIds) : new List<string>(),
            LastAutonomousBuildTotalDay = LastAutonomousBuildTotalDay,
            HomeExteriorLocationName = HomeExteriorLocationName ?? string.Empty,
            HomeDoorX = HomeDoorX,
            HomeDoorY = HomeDoorY,
            ParkedCottageIndoorsName = ParkedCottageIndoorsName ?? string.Empty,
            PlayerRemovedEstateKinds = PlayerRemovedEstateKinds != null ? new List<string>(PlayerRemovedEstateKinds) : new List<string>(),
            OrphanedLocationName = OrphanedLocationName ?? string.Empty,
            LastRelocationTotalDay = LastRelocationTotalDay,
            ColoredZones = CloneColoredZones(ColoredZones),
            ClearEntireReachableMap = ClearEntireReachableMap
        };
    }

    private static List<TerritoryColoredZone> CloneColoredZones(List<TerritoryColoredZone>? source)
    {
        var result = new List<TerritoryColoredZone>();
        if (source == null || source.Count == 0)
            return result;
        int cap = Math.Min(source.Count, MaxColoredZones);
        for (int i = 0; i < cap; i++)
        {
            if (source[i] != null)
                result.Add(source[i].Clone());
        }
        return result;
    }

    public void NormalizeAndSanitize()
    {
        LocationName = string.IsNullOrWhiteSpace(LocationName) ? "Farm" : LocationName.Trim();

        if (!HasBounds)
        {
            BoundsX = 0;
            BoundsY = 0;
            BoundsWidth = 0;
            BoundsHeight = 0;
        }

        if (ExpansionDeferredUntilTotalDay < 0) ExpansionDeferredUntilTotalDay = 0;
        if (ExpansionUnlockedOnTotalDay < 0) ExpansionUnlockedOnTotalDay = 0;
        ExpansionLevel = Math.Clamp(ExpansionLevel, 1, 4);
        if (WoodCount < 0) WoodCount = 0;
        if (StoneCount < 0) StoneCount = 0;
        if (FiberCount < 0) FiberCount = 0;
        if (LastAutonomousBuildTotalDay < 0) LastAutonomousBuildTotalDay = 0;
        if (LastRelocationTotalDay < 0) LastRelocationTotalDay = 0;
        HomeExteriorLocationName = (HomeExteriorLocationName ?? string.Empty).Trim();
        ParkedCottageIndoorsName = (ParkedCottageIndoorsName ?? string.Empty).Trim();
        if (HomeDoorX < 0 || HomeDoorY < 0) { HomeDoorX = -1; HomeDoorY = -1; }

        UnlockedTasks = DedupeCaseInsensitive(UnlockedTasks);
        DisabledTasks = DedupeCaseInsensitive(DisabledTasks);
        if (DisabledTasks.Count > 0)
        {
            var unlockedSet = new HashSet<string>(UnlockedTasks, StringComparer.OrdinalIgnoreCase);
            DisabledTasks.RemoveAll(t => !unlockedSet.Contains(t));
        }
        OwnedEstateBuildingIds = DedupeCaseInsensitive(OwnedEstateBuildingIds);
        PlayerRemovedEstateKinds = DedupeCaseInsensitive(PlayerRemovedEstateKinds);
        OrphanedLocationName = (OrphanedLocationName ?? string.Empty).Trim();

        if (ColoredZones == null)
        {
            ColoredZones = new List<TerritoryColoredZone>();
        }
        else
        {
            var cleanZones = new List<TerritoryColoredZone>(Math.Min(ColoredZones.Count, MaxColoredZones));
            for (int i = 0; i < ColoredZones.Count && cleanZones.Count < MaxColoredZones; i++)
            {
                var z = ColoredZones[i];
                if (z == null || z.X < 0 || z.Y < 0 || z.Width <= 0 || z.Height <= 0)
                    continue;
                cleanZones.Add(new TerritoryColoredZone
                {
                    Kind = TerritoryColoredZone.NormalizeKind(z.Kind),
                    X = z.X,
                    Y = z.Y,
                    Width = z.Width,
                    Height = z.Height
                });
            }
            ColoredZones = cleanZones;
        }

        // v9.2.1 Reconcile split state (!HasBounds && ColoredZones.Count > 0) so Bounds always wraps valid colored zones
        if (!HasBounds && ColoredZones.Count > 0)
        {
            int minX = int.MaxValue;
            int minY = int.MaxValue;
            int maxX = int.MinValue;
            int maxY = int.MinValue;
            for (int i = 0; i < ColoredZones.Count; i++)
            {
                var z = ColoredZones[i];
                if (z.X < minX) minX = z.X;
                if (z.Y < minY) minY = z.Y;
                if (z.X + z.Width > maxX) maxX = z.X + z.Width;
                if (z.Y + z.Height > maxY) maxY = z.Y + z.Height;
            }
            if (maxX > minX && maxY > minY)
            {
                BoundsX = minX;
                BoundsY = minY;
                BoundsWidth = maxX - minX;
                BoundsHeight = maxY - minY;
            }
        }
    }

    private static List<string> DedupeCaseInsensitive(List<string>? source)
    {
        var result = new List<string>();
        if (source == null || source.Count == 0)
            return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < source.Count; i++)
        {
            string? item = source[i];
            if (string.IsNullOrWhiteSpace(item))
                continue;
            string clean = item.Trim();
            if (seen.Add(clean))
                result.Add(clean);
        }
        return result;
    }
}

public sealed class LiveQaCampaignState
{
    public bool IsActive { get; set; } = false;
    public int CurrentDayStep { get; set; } = 0; // 1..12
    public int LastAppliedActionStep { get; set; } = 0; // Anti-skip sync between sleep and `vb_gc_live next`
    public string TargetChildName { get; set; } = string.Empty;
    public string TargetChildNpcId { get; set; } = string.Empty;
    public string PreferredCareer { get; set; } = "Farmer";
    public bool SpawnedTemporaryToddler { get; set; } = false;
    public int OriginalDaysAsToddler { get; set; } = 1;
    public int OriginalDaysBeforeIndependence { get; set; } = 56;
    public int OriginalBigCottageGoal { get; set; } = 10000;
}

/// <summary>
/// Root container persisted per save via SMAPI Helper.Data.WriteSaveData.
/// </summary>
public sealed class GrownChildrenSaveState
{
    public int SchemaVersion { get; set; } = 1;
    public List<GrownChildProfile> Profiles { get; set; } = new();
    public HashSet<string> DeferredChildKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> DeferredUntilTotalDay { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public LiveQaCampaignState LiveQa { get; set; } = new();
}

/// <summary>
/// Metadata entry for curated portraits (assets/grown_children/portraits_manifest.json)
/// and auto-discovered community files (assets/grown_children/custom_portraits/*.png).
/// </summary>
public sealed class ChildPortraitEntry
{
    public string Id { get; set; } = string.Empty;
    public string File { get; set; } = string.Empty;
    public string Gender { get; set; } = "Neutral";     // Male | Female | Neutral
    public string SkinTone { get; set; } = "Medium";    // Light | Warm | Medium | Tan | Deep
    public string HairColor { get; set; } = "Brown";    // Black | Brown | Blonde | Red | Silver | Fantasy
    public string HairLength { get; set; } = "Medium";  // Short | Medium | Long | Curly
    public string Vibe { get; set; } = "Cozy";          // Adventurous | Cozy | Scholarly | Shy | Playful
    public bool HasGlasses { get; set; } = false;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsCustomUserFile { get; set; } = false;
}

/// <summary>
/// External permanent household dependent record registered via IValleyAgencyHouseholdApi (e.g. Untold Stories).
/// </summary>
public sealed class ExternalHouseholdDependentRecord
{
    public string DependentNpcId { get; set; } = string.Empty;
    public long OwnerFarmerId { get; set; }
    public string GuardianNpcId { get; set; } = string.Empty;
    public string SourceEffectId { get; set; } = string.Empty;
}
