using System;
using System.Collections.Concurrent;
using StardewValley;
using StardewValley.Buffs;

namespace ValleyBuddies.Systems;

public sealed class CompanionSynergyManager
{
    public static readonly CompanionSynergyManager Instance = new();
    private CompanionSynergyManager() { }

    private const string Prefix = "ValleyBuddies_Aura_";
    private readonly ConcurrentDictionary<string, int> _dailyWorkUnits = new(StringComparer.OrdinalIgnoreCase);

    public void RefreshCompanionAura(NPC npc, Farmer player, bool enabled)
    {
        if (!enabled || npc == null || player == null) return;
        string buffId = Prefix + npc.Name;

        BuffEffects effects = npc.Name switch
        {
            "Willy" => new BuffEffects { FishingLevel = { 2 } },
            "Robin" or "Clint" or "Dwarf" => new BuffEffects { MiningLevel = { 2 } },
            "Leah" or "Linus" => new BuffEffects { ForagingLevel = { 2 } },
            "Abigail" or "Krobus" => new BuffEffects { CombatLevel = { 1 }, Attack = { 1 } },
            "Harvey" => new BuffEffects { Defense = { 1 }, MaxStamina = { 20 } },
            "Emily" or "Haley" or "Gus" or "Evelyn" => new BuffEffects { LuckLevel = { 1 } },
            "Sam" or "Alex" or "Sebastian" => new BuffEffects { Speed = { 1 } },
            "Shane" or "Marnie" => new BuffEffects { FarmingLevel = { 1 } },
            "Maru" or "Demetrius" => new BuffEffects { MiningLevel = { 1 }, MagneticRadius = { 32 } },
            _ => new BuffEffects { LuckLevel = { 1 } }
        };

        var buff = new Buff(
            id: buffId,
            displayName: Utilities.I18n.Get("buff.companion_title", new { npcName = npc.displayName }),
            description: Utilities.I18n.Get("buff.companion_desc", new { npcName = npc.displayName }),
            duration: 15_000,
            effects: effects
        );
        player.applyBuff(buff);
    }

    public void RemoveCompanionAura(string npcName, Farmer player)
    {
        if (player?.buffs == null) return;
        player.buffs.Remove(Prefix + npcName);
    }

    public void ClearAllAuras(Farmer player)
    {
        if (player?.buffs == null) return;
        var toRemove = new System.Collections.Generic.List<string>();
        foreach (var b in player.buffs.AppliedBuffs.Keys)
        {
            if (b.StartsWith(Prefix))
                toRemove.Add(b);
        }
        foreach (var id in toRemove)
            player.buffs.Remove(id);
    }

    public void ResetDaily()
    {
        _dailyWorkUnits.Clear();
    }

    public void CancelIfDisabled(Config.ActionsConfig? cfg)
    {
        if (cfg != null && cfg.EnableMod && cfg.EnableCompanionBuffs)
            return;
        try
        {
            foreach (var f in Game1.getOnlineFarmers())
            {
                if (f != null) ClearAllAuras(f);
            }
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
    }
}
