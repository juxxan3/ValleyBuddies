using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using StardewValley;
using StardewValley.Tools;
using ValleyBuddies.Multiplayer;

namespace ValleyBuddies.Systems;

/// <summary>
/// Resolved combat and tool gear for a companion (Priority 1: Backpack -> Priority 2: Owner Mirror -> Priority 3: Archetype Defaults).
/// </summary>
public struct ResolvedCompanionGear
{
    public bool HasWeapon;
    public string? WeaponItemId;
    public int WeaponMinDamage;
    public int WeaponMaxDamage;
    public int WeaponSpeed;
    public float WeaponCritChance;
    public float WeaponKnockback;

    public bool HasPickaxe;
    public int PickaxeUpgradeLevel;
    public string? PickaxeItemId;

    public bool HasAxe;
    public int AxeUpgradeLevel;
    public string? AxeItemId;
}

/// <summary>
/// v7.2.0: Resolves companion weapon, pickaxe, and axe scaling from CompanionBackpackService (with lightweight
/// Farmhand->Host stat sync in Co-op) or mirrored automatically from the owner's inventory.
/// Never duplicates Item instances and never writes to save XML.
/// </summary>
public static class CompanionGearResolver
{
    private static readonly ConcurrentDictionary<string, BackpackGearSyncMessage> _remoteBackpackGearByKey = new(StringComparer.OrdinalIgnoreCase);

    private static string MakeKey(long farmerId, string npcName) => $"{farmerId}|{npcName}";

    public static void Reset()
    {
        _remoteBackpackGearByKey.Clear();
    }

    public static void ClearForFarmer(long farmerId)
    {
        if (farmerId == 0) return;
        string prefix = farmerId + "|";
        foreach (var k in _remoteBackpackGearByKey.Keys)
        {
            if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                _remoteBackpackGearByKey.TryRemove(k, out _);
        }
    }

    public static void ApplyRemoteBackpackGear(BackpackGearSyncMessage msg)
    {
        if (msg == null || msg.OwnerFarmerId == 0 || string.IsNullOrWhiteSpace(msg.NpcName))
            return;

        string key = MakeKey(msg.OwnerFarmerId, msg.NpcName);
        if (!msg.HasWeapon && !msg.HasPickaxe && !msg.HasAxe)
        {
            _remoteBackpackGearByKey.TryRemove(key, out _);
            return;
        }

        _remoteBackpackGearByKey[key] = msg;
    }

    public static BackpackGearSyncMessage BuildBackpackGearMessage(long ownerFarmerId, string npcName, IEnumerable<Item?>? items)
    {
        var msg = new BackpackGearSyncMessage
        {
            OwnerFarmerId = ownerFarmerId,
            NpcName = npcName
        };

        if (items == null) return msg;

        float bestWeaponAvg = -1f;
        int bestPickaxeLvl = -1;
        int bestAxeLvl = -1;

        foreach (var item in items)
        {
            if (item == null) continue;

            if (item is MeleeWeapon mw && !mw.isScythe())
            {
                float avg = (mw.minDamage.Value + mw.maxDamage.Value) * 0.5f;
                if (avg > bestWeaponAvg)
                {
                    bestWeaponAvg = avg;
                    msg.HasWeapon = true;
                    msg.WeaponItemId = mw.QualifiedItemId;
                    msg.WeaponMinDamage = Math.Max(1, mw.minDamage.Value);
                    msg.WeaponMaxDamage = Math.Max(msg.WeaponMinDamage, mw.maxDamage.Value);
                    msg.WeaponSpeed = mw.speed.Value;
                    msg.WeaponCritChance = mw.critChance.Value;
                    msg.WeaponKnockback = mw.knockback.Value;
                }
            }
            else if (item is Pickaxe pick)
            {
                int lvl = Math.Clamp(pick.UpgradeLevel, 0, 4);
                if (lvl > bestPickaxeLvl)
                {
                    bestPickaxeLvl = lvl;
                    msg.HasPickaxe = true;
                    msg.PickaxeUpgradeLevel = lvl;
                    msg.PickaxeItemId = !string.IsNullOrWhiteSpace(pick.QualifiedItemId)
                        ? pick.QualifiedItemId
                        : ResolvePickaxeQualifiedId(lvl);
                }
            }
            else if (item is Axe axe)
            {
                int lvl = Math.Clamp(axe.UpgradeLevel, 0, 4);
                if (lvl > bestAxeLvl)
                {
                    bestAxeLvl = lvl;
                    msg.HasAxe = true;
                    msg.AxeUpgradeLevel = lvl;
                    msg.AxeItemId = !string.IsNullOrWhiteSpace(axe.QualifiedItemId)
                        ? axe.QualifiedItemId
                        : ResolveAxeQualifiedId(lvl);
                }
            }
        }

        return msg;
    }

    public static ResolvedCompanionGear Resolve(string? npcName, Farmer? owner)
    {
        var gear = new ResolvedCompanionGear();
        if (string.IsNullOrWhiteSpace(npcName))
            return gear;

        // Priority 1: Companion Backpack (local RAM for local player, synced stats for remote Farmhands)
        bool isLocalOwner = owner == null || owner.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID;
        if (isLocalOwner)
        {
            var localItems = CompanionBackpackService.Instance.GetReadOnlyItemsSnapshot(npcName);
            if (localItems.Count > 0)
            {
                var snap = BuildBackpackGearMessage(owner?.UniqueMultiplayerID ?? 0, npcName, localItems);
                ApplyMessageToGear(ref gear, snap);
            }
        }
        else if (_remoteBackpackGearByKey.TryGetValue(MakeKey(owner!.UniqueMultiplayerID, npcName), out var remoteSnap))
        {
            ApplyMessageToGear(ref gear, remoteSnap);
        }

        // Priority 2: Auto-mirror from owner's inventory (NetInventory-replicated in Co-op!)
        if (owner != null && ModEntry.Config?.ScaleCompanionGearFromOwner != false)
        {
            float bestWeaponAvg = -1f;
            int bestPickaxeLvl = -1;
            int bestAxeLvl = -1;

            void InspectItem(Item? item)
            {
                if (item == null) return;

                if (!gear.HasWeapon && item is MeleeWeapon mw && !mw.isScythe())
                {
                    float avg = (mw.minDamage.Value + mw.maxDamage.Value) * 0.5f;
                    if (avg > bestWeaponAvg)
                    {
                        bestWeaponAvg = avg;
                        gear.WeaponItemId = mw.QualifiedItemId;
                        gear.WeaponMinDamage = Math.Max(1, mw.minDamage.Value);
                        gear.WeaponMaxDamage = Math.Max(gear.WeaponMinDamage, mw.maxDamage.Value);
                        gear.WeaponSpeed = mw.speed.Value;
                        gear.WeaponCritChance = mw.critChance.Value;
                        gear.WeaponKnockback = mw.knockback.Value;
                    }
                }
                else if (!gear.HasPickaxe && item is Pickaxe pick)
                {
                    int lvl = Math.Clamp(pick.UpgradeLevel, 0, 4);
                    if (lvl > bestPickaxeLvl)
                    {
                        bestPickaxeLvl = lvl;
                        gear.PickaxeUpgradeLevel = lvl;
                        gear.PickaxeItemId = !string.IsNullOrWhiteSpace(pick.QualifiedItemId)
                            ? pick.QualifiedItemId
                            : ResolvePickaxeQualifiedId(lvl);
                    }
                }
                else if (!gear.HasAxe && item is Axe axe)
                {
                    int lvl = Math.Clamp(axe.UpgradeLevel, 0, 4);
                    if (lvl > bestAxeLvl)
                    {
                        bestAxeLvl = lvl;
                        gear.AxeUpgradeLevel = lvl;
                        gear.AxeItemId = !string.IsNullOrWhiteSpace(axe.QualifiedItemId)
                            ? axe.QualifiedItemId
                            : ResolveAxeQualifiedId(lvl);
                    }
                }
            }

            InspectItem(owner.CurrentTool);
            if (owner.Items != null)
            {
                for (int i = 0; i < owner.Items.Count; i++)
                {
                    InspectItem(owner.Items[i]);
                }
            }

            if (bestWeaponAvg >= 0f) gear.HasWeapon = true;
            if (bestPickaxeLvl >= 0) gear.HasPickaxe = true;
            if (bestAxeLvl >= 0) gear.HasAxe = true;
        }

        return gear;
    }

    private static void ApplyMessageToGear(ref ResolvedCompanionGear gear, BackpackGearSyncMessage msg)
    {
        if (msg.HasWeapon)
        {
            gear.HasWeapon = true;
            gear.WeaponItemId = msg.WeaponItemId;
            gear.WeaponMinDamage = msg.WeaponMinDamage;
            gear.WeaponMaxDamage = msg.WeaponMaxDamage;
            gear.WeaponSpeed = msg.WeaponSpeed;
            gear.WeaponCritChance = msg.WeaponCritChance;
            gear.WeaponKnockback = msg.WeaponKnockback;
        }
        if (msg.HasPickaxe)
        {
            gear.HasPickaxe = true;
            gear.PickaxeUpgradeLevel = msg.PickaxeUpgradeLevel;
            gear.PickaxeItemId = msg.PickaxeItemId;
        }
        if (msg.HasAxe)
        {
            gear.HasAxe = true;
            gear.AxeUpgradeLevel = msg.AxeUpgradeLevel;
            gear.AxeItemId = msg.AxeItemId;
        }
    }

    public static string ResolvePickaxeQualifiedId(int upgradeLevel) => upgradeLevel switch
    {
        4 => "(T)IridiumPickaxe",
        3 => "(T)GoldPickaxe",
        2 => "(T)SteelPickaxe",
        1 => "(T)CopperPickaxe",
        _ => "(T)Pickaxe"
    };

    public static string ResolveAxeQualifiedId(int upgradeLevel) => upgradeLevel switch
    {
        4 => "(T)IridiumAxe",
        3 => "(T)GoldAxe",
        2 => "(T)SteelAxe",
        1 => "(T)CopperAxe",
        _ => "(T)Axe"
    };
}
