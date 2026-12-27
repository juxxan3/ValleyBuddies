using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Objects;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.1.0 Branch Name &amp; Signboard Service for Independent Grown Children:
/// - Places and maintains a 100% vanilla Wood Sign <c>(BC)37</c> tagged with <see cref="BranchSignOwnerModDataKey"/>
///   at a safe walkable entrance tile of the child's territory, displaying an iconic vanilla star product.
/// - Protects the sign against accidental icon overwrite via <c>Input.ButtonPressed</c> suppression (0 Harmony)
///   and opens a localized branch plaque dialogue when interacted with.
/// - Respects manual player demolition (<see cref="GrownChildProfile.BranchSignRemovedByPlayer"/>) and supports
///   re-placing / renaming from the Family Hub Business tab (Host-authoritative with Co-op sync).
/// </summary>
public sealed class GrownChildBranchSignService
{
    public static GrownChildBranchSignService Instance { get; } = new();

    public const string BranchSignOwnerModDataKey = "Juxxan3.ValleyBuddies/BranchSignOwner";
    public const int MaxBranchNameLength = 28;

    /// <summary>
    /// v9.1.1 (Q10): removals performed by the mod itself. SMAPI raises <c>World.ObjectListChanged</c> later in the
    /// update loop (not synchronously around <c>loc.objects.Remove</c>), so a synchronous flag cannot suppress it.
    /// Each expected (location, tile) is consumed once by <see cref="OnLocationObjectsRemoved"/>.
    /// </summary>
    private readonly HashSet<(string LocationName, Vector2 Tile)> _expectedInternalSignRemovals = new();

    private GrownChildBranchSignService() { }

    private static string NormalizeLocationKey(GameLocation? loc)
        => (loc?.NameOrUniqueName ?? string.Empty).ToLowerInvariant();

    public void OnDayStarted()
    {
        _expectedInternalSignRemovals.Clear();
        if (!Context.IsWorldReady || !Context.IsMainPlayer || !GrownChildRegistryService.Instance.IsSystemActive)
            return;

        var profiles = GrownChildRegistryService.Instance.GetAllProfiles();
        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            if (ShouldAutoMaintainSign(profile))
                EnsureOrRefreshSignForChild(profile, forceReplaceIfRemovedByPlayer: false);
        }
    }

    public void OnSaveLoaded()
    {
        _expectedInternalSignRemovals.Clear();
    }

    public void OnReturnedToTitle()
    {
        _expectedInternalSignRemovals.Clear();
    }

    public void OnDayEnding()
    {
        _expectedInternalSignRemovals.Clear();
    }

    public static bool ShouldAutoMaintainSign(GrownChildProfile? profile)
    {
        if (profile == null || !profile.IsIndependent || profile.BranchSignRemovedByPlayer)
            return false;

        return profile.IsExpansionActive
            || !string.IsNullOrWhiteSpace(profile.BranchCustomName)
            || !string.Equals(profile.EffectiveTerritoryLocationName, "Farm", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrWhiteSpace(profile.NonBuildableRanchStrategy);
    }

    /// <summary>
    /// QA Fix B (Q11): characters never allowed in a branch name. Letters of every script (accents, Cyrillic, CJK,
    /// Hangul, kana) are kept; only control chars, the bitmap-unsafe punctuation, emoji / pictographs (surrogate pairs,
    /// U+2600-U+27BF, variation selectors) and lone surrogates are removed, so a cut never splits a character.
    /// </summary>
    private static bool IsForbiddenBranchNameChar(char c)
    {
        return char.IsControl(c) || char.IsSurrogate(c)
            || c == '@' || c == '<' || c == '>'
            || c == '\u2014' || c == '\u2013' || c == '\u2026' || c == '\u00B7'
            || c == '\u201C' || c == '\u201D' || c == '\u2018' || c == '\u2019'
            || (c >= '\u2600' && c <= '\u27BF')
            || (c >= '\uFE00' && c <= '\uFE0F')
            || c == '\u200D';
    }

    public static string StripForbiddenBranchNameCharsLive(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return string.Empty;

        // Fast path (called whenever the TextBox text changes): nothing to strip -> same instance, 0 allocations
        bool clean = raw.Length <= MaxBranchNameLength;
        for (int i = 0; clean && i < raw.Length; i++)
        {
            if (IsForbiddenBranchNameChar(raw[i]))
                clean = false;
        }
        if (clean)
            return raw;

        var sb = new StringBuilder(Math.Min(raw.Length, MaxBranchNameLength));
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (IsForbiddenBranchNameChar(c))
                continue;
            sb.Append(c);
            if (sb.Length >= MaxBranchNameLength)
                break;
        }
        return sb.ToString();
    }

    public static string SanitizeBranchName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var sb = new StringBuilder(Math.Min(raw.Length, MaxBranchNameLength));
        bool lastWasSpace = false;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (IsForbiddenBranchNameChar(c))
                continue;

            if (char.IsWhiteSpace(c))
            {
                if (sb.Length == 0 || lastWasSpace)
                    continue;
                sb.Append(' ');
                lastWasSpace = true;
            }
            else
            {
                sb.Append(c);
                lastWasSpace = false;
            }

            if (sb.Length >= MaxBranchNameLength)
                break;
        }

        return sb.ToString().Trim();
    }

    public static string ResolveEffectiveBranchName(GrownChildProfile? profile)
    {
        if (profile == null)
            return string.Empty;

        string custom = SanitizeBranchName(profile.BranchCustomName);
        if (!string.IsNullOrWhiteSpace(custom))
            return custom;

        string key;
        if (GrownChildRanchService.IsArtisanWorkshopMode(profile))
            key = "grown_child.branch_sign.default_artisan_workshop";
        else if (profile.IsRancher && !string.Equals(profile.NonBuildableRanchStrategy, "liquidated", StringComparison.OrdinalIgnoreCase))
            key = "grown_child.branch_sign.default_ranch";
        else if (profile.IsFisher)
            key = "grown_child.branch_sign.default_fishery";
        else
            key = "grown_child.branch_sign.default_orchard";

        return I18n.Get(key, new { childName = profile.DisplayName });
    }

    public static string ResolveSpecialtyLabel(GrownChildProfile? profile)
    {
        if (profile == null)
            return string.Empty;

        if (GrownChildRanchService.IsArtisanWorkshopMode(profile))
            return I18n.Get("grown_child.branch_sign.specialty_artisan_workshop");

        return I18n.Get(GrownChildCareerRegistry.Resolve(profile).DisplayNameI18nKey);
    }

    public static Item? ResolveStarProductItem(GrownChildProfile? profile)
    {
        if (profile == null)
            return null;

        bool isWorkshop = GrownChildRanchService.IsArtisanWorkshopMode(profile);
        bool isLiquidated = string.Equals(profile.NonBuildableRanchStrategy, "liquidated", StringComparison.OrdinalIgnoreCase);

        if (isWorkshop)
            return CreateFirstValidItem("(O)424", "(O)306");

        if (profile.IsRancher && !isLiquidated)
            return CreateFirstValidItem("(O)174", "(O)184");

        if (profile.IsFisher)
        {
            if (ItemRegistry.Exists("(O)SmokedFish"))
            {
                var smoked = ItemRegistry.Create<StardewValley.Object>("(O)SmokedFish", 1, 0, allowNull: true);
                if (smoked != null)
                {
                    smoked.preservedParentSheetIndex.Value = "139";
                    return smoked;
                }
            }
            return CreateFirstValidItem("(O)139", "(O)136", "(O)152");
        }

        // Farmer or liquidated ranch reinvested into crops & preserves
        if (ItemRegistry.Exists("(O)344"))
        {
            var jelly = ItemRegistry.Create<StardewValley.Object>("(O)344", 1, 0, allowNull: true);
            if (jelly != null)
            {
                jelly.preservedParentSheetIndex.Value = "400";
                return jelly;
            }
        }
        return CreateFirstValidItem("(O)400", "(O)254");
    }

    private static Item? CreateFirstValidItem(params string[] qualifiedIds)
    {
        for (int i = 0; i < qualifiedIds.Length; i++)
        {
            string qid = qualifiedIds[i];
            if (string.IsNullOrWhiteSpace(qid) || !ItemRegistry.Exists(qid))
                continue;
            var item = ItemRegistry.Create(qid, 1, 0, allowNull: true);
            if (item != null)
                return item;
        }
        return null;
    }

    /// <summary>
    /// Host-only: places, relocates (on map change), or refreshes the display icon of the child's vanilla
    /// Wood Sign <c>(BC)37</c>. Never deletes player objects and never blocks doors or warps.
    /// </summary>
    public bool EnsureOrRefreshSignForChild(GrownChildProfile? profile, bool forceReplaceIfRemovedByPlayer = false)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || profile == null || !profile.IsIndependent)
            return false;
        if (string.IsNullOrWhiteSpace(profile.ChildNpcId))
            return false;

        if (forceReplaceIfRemovedByPlayer)
            profile.BranchSignRemovedByPlayer = false;
        else if (profile.BranchSignRemovedByPlayer)
            return false;

        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        if (terrLoc == null || !terrLoc.IsOutdoors)
            return false;

        bool profileDirty = false;
        if (profile.BranchFoundedYear <= 0)
        {
            profile.BranchFoundedYear = Math.Max(1, Game1.year);
            profileDirty = true;
        }

        Item? starItem = ResolveStarProductItem(profile);
        Sign? existingOnTarget = null;
        Vector2 existingTargetTile = Vector2.Zero;

        // Scan outdoor locations for any existing signs owned by this child; remove duplicates or old-map signs cleanly
        if (Game1.locations != null)
        {
            // v9.1.1 (Q10): no try/finally flag; removals are registered in _expectedInternalSignRemovals.
            {
                for (int i = 0; i < Game1.locations.Count; i++)
                {
                    var loc = Game1.locations[i];
                    if (loc == null || !loc.IsOutdoors || loc.objects == null || loc.objects.Length == 0)
                        continue;

                    bool isTargetLoc = ReferenceEquals(loc, terrLoc)
                        || string.Equals(loc.NameOrUniqueName, terrLoc.NameOrUniqueName, StringComparison.OrdinalIgnoreCase);

                    List<Vector2>? toRemove = null;
                    foreach (var kv in loc.objects.Pairs)
                    {
                        if (kv.Value is not Sign sign || !IsBranchSignForChild(sign, profile.ChildNpcId))
                            continue;

                        if (isTargetLoc && existingOnTarget == null)
                        {
                            existingOnTarget = sign;
                            existingTargetTile = kv.Key;
                        }
                        else
                        {
                            toRemove ??= new List<Vector2>();
                            toRemove.Add(kv.Key);
                        }
                    }

                    if (toRemove != null)
                    {
                        string locKey = NormalizeLocationKey(loc);
                        for (int r = 0; r < toRemove.Count; r++)
                        {
                            _expectedInternalSignRemovals.Add((locKey, toRemove[r]));
                            loc.objects.Remove(toRemove[r]);
                            NpcActionExecutor.InvalidateWalkabilityTile(loc, toRemove[r].ToPoint());
                        }
                    }
                }
            }
        }

        if (existingOnTarget != null)
        {
            if (starItem != null)
                existingOnTarget.displayItem.Value = starItem;

            // v9.2.2 Clean zone migration: a sign left inside a newly painted zone (or at the house door) moves to a safe
            // zone edge. Internal removal registered first so it never counts as "removed by the player".
            if (IsSignTileInsideZoneOrEntrance(terrLoc, profile, existingTargetTile)
                && TryFindSafeBranchSignTile(terrLoc, profile, out Vector2 relocatedTile)
                && relocatedTile != existingTargetTile
                && !IsSignTileInsideZoneOrEntrance(terrLoc, profile, relocatedTile))
            {
                Vector2 oldSignTile = existingTargetTile;
                _expectedInternalSignRemovals.Add((NormalizeLocationKey(terrLoc), oldSignTile));
                terrLoc.objects.Remove(oldSignTile);
                existingOnTarget.TileLocation = relocatedTile;
                terrLoc.objects[relocatedTile] = existingOnTarget;
                NpcActionExecutor.InvalidateWalkabilityTile(terrLoc, oldSignTile.ToPoint());
                NpcActionExecutor.InvalidateWalkabilityTile(terrLoc, relocatedTile.ToPoint());
                existingTargetTile = relocatedTile;
                ModEntry.ModMonitor?.Log(
                    $"[GrownChildren][BranchSign] Moved signboard of '{profile.DisplayName}' out of a painted zone / door margin: {terrLoc.NameOrUniqueName}({(int)oldSignTile.X},{(int)oldSignTile.Y}) -> ({(int)relocatedTile.X},{(int)relocatedTile.Y}).",
                    LogLevel.Info);
            }

            int sx = (int)existingTargetTile.X;
            int sy = (int)existingTargetTile.Y;
            string locName = terrLoc.NameOrUniqueName ?? string.Empty;
            if (!string.Equals(profile.BranchSignLocationName, locName, StringComparison.OrdinalIgnoreCase)
                || profile.BranchSignTileX != sx
                || profile.BranchSignTileY != sy)
            {
                profile.BranchSignLocationName = locName;
                profile.BranchSignTileX = sx;
                profile.BranchSignTileY = sy;
                profileDirty = true;
            }

            if (profileDirty)
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            return true;
        }

        if (!TryFindSafeBranchSignTile(terrLoc, profile, out Vector2 chosenTile))
        {
            if (profileDirty)
                GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][BranchSign] Could not find a safe entrance tile for '{profile.DisplayName}' in '{terrLoc.NameOrUniqueName}'.",
                LogLevel.Trace);
            return false;
        }

        var newSign = new Sign(chosenTile, "37");
        newSign.TileLocation = chosenTile;
        newSign.modData[BranchSignOwnerModDataKey] = profile.ChildNpcId;
        if (starItem != null)
            newSign.displayItem.Value = starItem;

        terrLoc.objects[chosenTile] = newSign;
        NpcActionExecutor.InvalidateWalkabilityTile(terrLoc, chosenTile.ToPoint());

        profile.BranchSignLocationName = terrLoc.NameOrUniqueName ?? string.Empty;
        profile.BranchSignTileX = (int)chosenTile.X;
        profile.BranchSignTileY = (int)chosenTile.Y;
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);

        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][BranchSign] Placed vanilla Wood Sign (BC)37 for '{profile.DisplayName}' at {terrLoc.NameOrUniqueName}({profile.BranchSignTileX},{profile.BranchSignTileY}) [item={starItem?.QualifiedItemId ?? "none"}].",
            LogLevel.Info);
        return true;
    }

    /// <summary>
    /// v9.2.2 True when the sign tile lies in the house-entrance / mailbox margin, or strictly inside (not on the 1-tile
    /// edge of) one of the child's colored zones on its territory map. Edge tiles are the placer's own spots.
    /// </summary>
    private static bool IsSignTileInsideZoneOrEntrance(GameLocation loc, GrownChildProfile profile, Vector2 tile)
    {
        int tx = (int)tile.X;
        int ty = (int)tile.Y;
        if (GrownChildTerritoryHelper.IsTileInHouseEntranceSafetyMargin(loc, profile, tx, ty))
            return true;
        if (!string.Equals(loc.NameOrUniqueName, profile.EffectiveTerritoryLocationName, StringComparison.OrdinalIgnoreCase))
            return false;

        var zones = GrownChildTerritoryHelper.GetColoredZones(profile);
        for (int i = 0; i < zones.Count; i++)
        {
            var z = zones[i];
            if (tx > z.X && ty > z.Y && tx < z.X + z.Width - 1 && ty < z.Y + z.Height - 1)
                return true;
        }
        return false;
    }

    public static bool IsBranchSignForChild(StardewValley.Object? obj, string? childNpcId)
    {
        return obj is Sign sign
            && !string.IsNullOrWhiteSpace(childNpcId)
            && sign.modData != null
            && sign.modData.TryGetValue(BranchSignOwnerModDataKey, out string? ownerId)
            && string.Equals(ownerId, childNpcId, StringComparison.OrdinalIgnoreCase);
    }

    public void OnLocationObjectsRemoved(GameLocation? loc, IEnumerable<KeyValuePair<Vector2, StardewValley.Object>>? removed)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || loc == null || removed == null)
            return;

        string locKey = NormalizeLocationKey(loc);
        foreach (var kv in removed)
        {
            if (kv.Value is not Sign sign || sign.modData == null)
                continue;
            if (!sign.modData.TryGetValue(BranchSignOwnerModDataKey, out string? childId) || string.IsNullOrWhiteSpace(childId))
                continue;

            // Internal relocation/dedup done by the mod itself: consume the expectation and skip.
            if (_expectedInternalSignRemovals.Remove((locKey, kv.Key)))
                continue;

            if (!GrownChildRegistryService.Instance.TryGetProfile(childId, out var profile) || profile == null)
                continue;

            profile.BranchSignRemovedByPlayer = true;
            profile.BranchSignLocationName = string.Empty;
            profile.BranchSignTileX = -1;
            profile.BranchSignTileY = -1;
            GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][BranchSign] Player removed signboard of '{profile.DisplayName}' in '{loc.NameOrUniqueName}': auto-placement paused until re-enabled in Family Hub.",
                LogLevel.Info);
        }
    }

    /// <summary>
    /// Protected world interaction via <c>Input.ButtonPressed</c> (0 Harmony):
    /// returns <c>true</c> if the player interacted with a child's branch signboard, opening its localized plaque
    /// so the caller suppresses the input BEFORE vanilla overwrites the sign's displayed item.
    /// </summary>
    public bool TryHandleSignInteraction(Vector2 grabTile, Vector2 cursorTile)
    {
        if (!Context.IsWorldReady || !ValleyBuddies.Utilities.Moment.IsFree || Game1.player == null || Game1.currentLocation == null)
            return false;

        var loc = Game1.currentLocation;
        if (loc.objects == null || loc.objects.Length == 0)
            return false;

        Sign? hitSign = null;
        bool cursorOnOtherThing = false;
        if (IsTileWithinInteractRange(cursorTile) && loc.objects.TryGetValue(cursorTile, out var cursorObj))
        {
            if (cursorObj is Sign cs && cs.modData != null && cs.modData.ContainsKey(BranchSignOwnerModDataKey))
                hitSign = cs;
            else if (cursorObj != null)
                cursorOnOtherThing = true;
        }
        // QA Fix B (Q11): the grab-tile fallback (gamepad / keyboard facing) never steals a click the player aimed at a
        // neighbouring object, furniture, building or character under the cursor.
        if (hitSign == null && !cursorOnOtherThing)
        {
            Rectangle cursorRect = new((int)cursorTile.X * 64, (int)cursorTile.Y * 64, 64, 64);
            bool cursorOnFurniture = false;
            if (loc.furniture != null)
            {
                for (int i = 0; i < loc.furniture.Count; i++)
                {
                    if (loc.furniture[i] != null && loc.furniture[i].GetBoundingBox().Intersects(cursorRect))
                    {
                        cursorOnFurniture = true;
                        break;
                    }
                }
            }
            bool cursorOnOther = cursorOnFurniture
                || loc.getBuildingAt(cursorTile) != null
                || loc.isCharacterAtTile(cursorTile) != null;
            if (!cursorOnOther
                && IsTileWithinInteractRange(grabTile) && loc.objects.TryGetValue(grabTile, out var grabObj) && grabObj is Sign gs
                && gs.modData != null && gs.modData.ContainsKey(BranchSignOwnerModDataKey))
            {
                hitSign = gs;
            }
        }

        if (hitSign == null)
            return false;

        if (!hitSign.modData.TryGetValue(BranchSignOwnerModDataKey, out string? childId) || string.IsNullOrWhiteSpace(childId))
            return false;

        if (!GrownChildRegistryService.Instance.TryGetProfile(childId, out var profile) || profile == null)
            return false;

        string branchName = ResolveEffectiveBranchName(profile);
        string specialty = ResolveSpecialtyLabel(profile);
        int year = profile.BranchFoundedYear > 0 ? profile.BranchFoundedYear : Math.Max(1, Game1.year);
        var terrLoc = GrownChildTerritoryHelper.ResolveTerritoryLocation(profile);
        string locLabel = GrownChildTerritoryHelper.ResolveLocationDisplayLabel(terrLoc, profile.EffectiveTerritoryLocationName);

        string plaque = I18n.Get("grown_child.branch_sign.plaque", new
        {
            branchName,
            childName = profile.DisplayName,
            specialty,
            year = year.ToString(),
            location = locLabel,
            earned = profile.TotalGoldEarned.ToString("N0"),
            savings = profile.SavingsGold.ToString("N0")
        });

        Game1.playSound("shwip");
        NpcActionExecutor.MarkVbDialogueOpened();
        Game1.drawObjectDialogue(plaque);
        return true;
    }

    private static bool IsTileWithinInteractRange(Vector2 tile)
    {
        if (Game1.player == null)
            return false;
        // QA Fix B (Q11): vanilla reach (adjacent tiles only), so signs two tiles away never capture the action button
        Point playerTile = Game1.player.TilePoint;
        int dx = Math.Abs((int)tile.X - playerTile.X);
        int dy = Math.Abs((int)tile.Y - playerTile.Y);
        return dx <= 1 && dy <= 1;
    }

    public bool ApplyBranchName(
        GrownChildProfile? profile,
        string? rawName,
        bool ensureSignPlaced,
        Farmer? actingFarmer,
        bool showLocalFeedback)
    {
        if (!Context.IsWorldReady || profile == null || !profile.IsIndependent)
            return false;

        string clean = SanitizeBranchName(rawName);
        if (Game1.IsMultiplayer && !Context.IsMainPlayer)
        {
            if (Game1.player == null || profile.OwnerFarmerId != Game1.player.UniqueMultiplayerID)
                return false;

            profile.BranchCustomName = clean;
            if (ensureSignPlaced)
                profile.BranchSignRemovedByPlayer = false;
            ModEntry.MultiplayerSync?.SendChildBranchNameRequest(profile.ChildNpcId, clean, ensureSignPlaced);
            if (showLocalFeedback)
            {
                Game1.playSound("coin");
                string effective = ResolveEffectiveBranchName(profile);
                Game1.addHUDMessage(new HudNotice(
                    I18n.Get("grown_child.branch_sign.hud_renamed", new { branchName = effective }),
                    HUDMessage.achievement_type));
            }
            return true;
        }

        bool ok = ApplyBranchNameOnHost(profile, clean, ensureSignPlaced);
        if (ok && showLocalFeedback)
        {
            Game1.playSound("coin");
            string effective = ResolveEffectiveBranchName(profile);
            Game1.addHUDMessage(new HudNotice(
                I18n.Get("grown_child.branch_sign.hud_renamed", new { branchName = effective }),
                HUDMessage.achievement_type));
        }
        return ok;
    }

    internal bool ApplyBranchNameOnHost(GrownChildProfile profile, string? rawName, bool ensureSignPlaced)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || profile == null || !profile.IsIndependent)
            return false;

        profile.BranchCustomName = SanitizeBranchName(rawName);
        if (profile.BranchFoundedYear <= 0)
            profile.BranchFoundedYear = Math.Max(1, Game1.year);
        if (ensureSignPlaced)
            profile.BranchSignRemovedByPlayer = false;

        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(profile, refreshAssetsAndNpc: false);
        EnsureOrRefreshSignForChild(profile, forceReplaceIfRemovedByPlayer: ensureSignPlaced);
        ModEntry.ModMonitor?.Log(
            $"[GrownChildren][BranchSign] Updated branch name for '{profile.DisplayName}' -> '{ResolveEffectiveBranchName(profile)}' (ensureSign={ensureSignPlaced}).",
            LogLevel.Info);
        return true;
    }

    private static bool TryFindSafeBranchSignTile(GameLocation loc, GrownChildProfile profile, out Vector2 chosenTile)
    {
        chosenTile = Vector2.Zero;
        if (loc == null || loc.map?.Layers == null || loc.map.Layers.Count == 0)
            return false;

        int mapW = loc.map.Layers[0].LayerWidth;
        int mapH = loc.map.Layers[0].LayerHeight;
        Point anchor = GrownChildEstateBuilderService.ResolveTerritoryAnchor(loc, profile);
        var reachable = GrownChildTerritoryHelper.GetReachableTilesForTerritory(loc, profile);

        // v9.2.1 0. If colored zones exist, test the border of ALL colored zones sorted by proximity to anchor,
        // and NEVER fall into the empty center gap of terr.Bounds!
        bool hasColored = GrownChildTerritoryHelper.HasColoredZones(profile);
        if (hasColored)
        {
            var zones = GrownChildTerritoryHelper.GetColoredZones(profile, null);
            var orderedZones = new List<(TerritoryColoredZone Zone, float DistSq)>(zones.Count);
            for (int i = 0; i < zones.Count; i++)
            {
                Rectangle zr = zones[i].ToRectangle();
                float cx = zr.X + zr.Width * 0.5f;
                float cy = zr.Y + zr.Height * 0.5f;
                float dSq = Vector2.DistanceSquared(new Vector2(anchor.X, anchor.Y), new Vector2(cx, cy));
                orderedZones.Add((zones[i], dSq));
            }
            orderedZones.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));

            for (int zi = 0; zi < orderedZones.Count; zi++)
            {
                var z = orderedZones[zi].Zone;
                int centerX = z.X + z.Width / 2;
                int frontY = z.Y + z.Height;
                int[] zRows = { frontY, frontY - 1, z.Y - 1, z.Y };
                for (int r = 0; r < zRows.Length; r++)
                {
                    int ty = zRows[r];
                    int maxSpan = Math.Max(2, z.Width / 2 + 1);
                    for (int d = 0; d <= maxSpan; d++)
                    {
                        if (TryAcceptCandidateTile(loc, profile, reachable, mapW, mapH, centerX + d, ty, out chosenTile))
                            return true;
                        if (d > 0 && TryAcceptCandidateTile(loc, profile, reachable, mapW, mapH, centerX - d, ty, out chosenTile))
                            return true;
                    }
                }
            }
        }

        // 1. If the child has legacy territory bounds (no colored zones), try the front-bottom entrance edge first
        var terr = profile.Territory;
        if (!hasColored && terr != null && terr.HasBounds)
        {
            int centerX = terr.BoundsX + terr.BoundsWidth / 2;
            int frontY = terr.BoundsY + terr.BoundsHeight;
            int[] candidateRows = { frontY, frontY - 1, terr.BoundsY - 1, terr.BoundsY };

            for (int r = 0; r < candidateRows.Length; r++)
            {
                int ty = candidateRows[r];
                int maxSpan = Math.Max(2, terr.BoundsWidth / 2 + 1);
                for (int d = 0; d <= maxSpan; d++)
                {
                    if (TryAcceptCandidateTile(loc, profile, reachable, mapW, mapH, centerX + d, ty, out chosenTile))
                        return true;
                    if (d > 0 && TryAcceptCandidateTile(loc, profile, reachable, mapW, mapH, centerX - d, ty, out chosenTile))
                        return true;
                }
            }
        }

        // 2. Otherwise spiral outward from the territory anchor (porch or estate center), skipping door tiles
        for (int radius = 1; radius <= 14; radius++)
        {
            for (int dy = radius; dy >= -radius; dy--)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (Math.Abs(dx) != radius && Math.Abs(dy) != radius)
                        continue;

                    if (TryAcceptCandidateTile(loc, profile, reachable, mapW, mapH, anchor.X + dx, anchor.Y + dy, out chosenTile))
                        return true;
                }
            }
        }

        return false;
    }

    private static bool TryAcceptCandidateTile(
        GameLocation loc,
        GrownChildProfile profile,
        HashSet<Point> reachable,
        int mapW,
        int mapH,
        int tx,
        int ty,
        out Vector2 tile)
    {
        tile = Vector2.Zero;
        if (tx < 2 || ty < 2 || tx >= mapW - 2 || ty >= mapH - 2)
            return false;
        // v9.2.0/v9.2.1 + v9.3.1 (P3-20): Never place signboard inside house entrance/mailbox safety margin,
        // the interior of a colored zone, a sibling's territory, or off BFS walkable area
        if (IsSignTileInsideZoneOrEntrance(loc, profile, new Vector2(tx, ty)))
            return false;
        if (GrownChildTerritoryHelper.DoesRectOverlapAnySiblingTerritory(loc.NameOrUniqueName, new Rectangle(tx, ty, 1, 1), profile.ChildNpcId, out _))
            return false;
        if (reachable.Count > 0 && !GrownChildTerritoryHelper.HasReachableAdjacentTile(reachable, new Point(tx, ty)))
            return false;

        Vector2 v = new(tx, ty);
        if (loc.isWaterTile(tx, ty))
            return false;
        if (loc.objects.ContainsKey(v) || loc.terrainFeatures.ContainsKey(v) || loc.getBuildingAt(v) != null)
            return false;
        if (!GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, tx, ty))
            return false;
        if (!loc.CanItemBePlacedHere(v, itemIsPassable: false, CollisionMask.All, CollisionMask.None))
            return false;

        // Never block warps
        if (loc.warps != null)
        {
            for (int i = 0; i < loc.warps.Count; i++)
            {
                var w = loc.warps[i];
                if (Math.Abs(w.X - tx) + Math.Abs(w.Y - ty) <= 2)
                    return false;
            }
        }

        // Never block building human doors or animal doors
        if (loc.buildings != null)
        {
            for (int i = 0; i < loc.buildings.Count; i++)
            {
                var b = loc.buildings[i];
                if (b == null)
                    continue;

                Point hDoor = b.getPointForHumanDoor();
                if (Math.Abs(hDoor.X - tx) <= 1 && Math.Abs(hDoor.Y - ty) <= 1)
                    return false;
                if (hDoor.X == tx && (ty == hDoor.Y + 1 || ty == hDoor.Y + 2))
                    return false;

                Rectangle aDoor = b.getRectForAnimalDoor();
                if (aDoor.Width > 0 && aDoor.Height > 0)
                {
                    int ax = aDoor.X / 64;
                    int ay = aDoor.Y / 64;
                    if (Math.Abs(ax - tx) <= 1 && Math.Abs(ay - ty) <= 2)
                        return false;
                }
            }
        }

        // Never block resource clumps or large terrain features
        if (loc.resourceClumps != null)
        {
            for (int i = 0; i < loc.resourceClumps.Count; i++)
            {
                if (loc.resourceClumps[i]?.occupiesTile(tx, ty) == true)
                    return false;
            }
        }
        Rectangle tileRect = new(tx * 64, ty * 64, 64, 64);
        if (loc.largeTerrainFeatures != null)
        {
            for (int i = 0; i < loc.largeTerrainFeatures.Count; i++)
            {
                if (loc.largeTerrainFeatures[i]?.getBoundingBox().Intersects(tileRect) == true)
                    return false;
            }
        }

        // Require at least 2 passable orthogonal neighbors so the sign never blocks a 1-tile corridor
        int passableNeighbors = 0;
        if (GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, tx + 1, ty)) passableNeighbors++;
        if (GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, tx - 1, ty)) passableNeighbors++;
        if (GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, tx, ty + 1)) passableNeighbors++;
        if (GrownChildMiniFarmService.IsTileLayersPassableViewportFree(loc, tx, ty - 1)) passableNeighbors++;
        if (passableNeighbors < 2)
            return false;

        tile = v;
        return true;
    }
}
