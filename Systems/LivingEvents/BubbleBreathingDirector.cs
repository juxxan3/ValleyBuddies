namespace ValleyBuddies.Systems.LivingEvents;

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using StardewValley;

/// <summary>
/// Global breathing-room coordinator for ambient speech bubbles across all town/living systems
/// (AmbientTownBanter, CharacterAmbientChatter, PassByGreeting, LivingTownVignettes, SeasonalActivities,
/// LivingTownPerformances, and spontaneous companion remarks).
/// Prevents overlapping speech bubbles, enforces configurable inter-bubble quiet gaps per map and per NPC,
/// and yields to active multi-turn banters/vignettes or priority story/gift callouts.
/// </summary>
public sealed class BubbleBreathingDirector
{
    public static BubbleBreathingDirector Instance { get; } = new();

    private const ulong MinPerNpcGapTicks = 1500UL; // Minimum 25s cooldown per individual NPC
    private static readonly FieldInfo? TextAboveHeadTimerField = AccessTools.Field(typeof(NPC), "textAboveHeadTimer");

    private readonly Dictionary<string, ulong> _mapNextAmbientTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> _npcNextAmbientTick = new(StringComparer.OrdinalIgnoreCase);

    public static bool HasActiveBubble(NPC? npc)
    {
        if (npc == null || TextAboveHeadTimerField == null) return false;
        try
        {
            return TextAboveHeadTimerField.GetValue(npc) is int timer && timer > 0;
        }
        catch
        {
            return false;
        }
    }

    public void ResetDaily()
    {
        _mapNextAmbientTick.Clear();
        _npcNextAmbientTick.Clear();
    }

    public void ResetAll() => ResetDaily();

    public ulong GetEffectiveGapTicks()
    {
        int baseSeconds = Math.Clamp(ModEntry.Config?.AmbientBubbleMinGapSeconds ?? 16, 5, 45);
        string preset = (ModEntry.Config?.LivingPacingPreset ?? "Balanced").Trim();
        double mult = preset.ToLowerInvariant() switch
        {
            "relaxed" => 1.45,
            "lively" => 0.70,
            _ => 1.00
        };

        double effectiveSeconds = Math.Max(5.0, baseSeconds * mult);
        return (ulong)Math.Round(effectiveSeconds * 60.0);
    }

    public bool CanStartAmbientSpeech(
        GameLocation? loc,
        NPC? npc,
        ulong gameTick,
        bool ignoreMapGapForMultiTurnContinuation = false,
        bool isTestOverride = false)
    {
        if (isTestOverride)
            return true;

        if (ModEntry.Config?.QuietPhotoMode == true)
            return false;

        if (loc == null || npc == null || string.IsNullOrWhiteSpace(npc.Name))
            return false;

        // Hard anti-overlap check: never stamp over a currently visible overhead bubble
        if (HasActiveBubble(npc))
            return false;

        if (!ignoreMapGapForMultiTurnContinuation)
        {
            string mapKey = loc.NameOrUniqueName ?? loc.Name ?? string.Empty;
            if (!string.IsNullOrEmpty(mapKey))
            {
                if (AmbientTownBanterService.Instance.HasActiveSessionInLocation(mapKey)
                    || LivingTownVignetteService.Instance.HasActiveSessionInLocation(mapKey))
                {
                    return false;
                }

                if (_mapNextAmbientTick.TryGetValue(mapKey, out ulong mapReadyTick) && gameTick < mapReadyTick)
                    return false;
            }

            if (_npcNextAmbientTick.TryGetValue(npc.Name, out ulong npcReadyTick) && gameTick < npcReadyTick)
                return false;
        }

        return true;
    }

    public void RecordSpeech(
        GameLocation? loc,
        NPC? npc,
        ulong gameTick,
        int bubbleDurationMs = 3600,
        bool isPrioritySpeech = false)
    {
        ulong now = gameTick > 0 ? gameTick : ModEntry.CurrentTick;
        ulong bubbleTicks = (ulong)Math.Max(120, bubbleDurationMs * 60 / 1000);
        ulong gapTicks = GetEffectiveGapTicks();
        if (isPrioritySpeech && gapTicks < 900UL)
            gapTicks = 900UL;

        ulong mapReadyTick = now + bubbleTicks + gapTicks;
        ulong npcReadyTick = now + bubbleTicks + Math.Max(MinPerNpcGapTicks, gapTicks);

        string mapKey = loc?.NameOrUniqueName ?? loc?.Name ?? string.Empty;
        if (!string.IsNullOrEmpty(mapKey))
        {
            _mapNextAmbientTick[mapKey] = _mapNextAmbientTick.TryGetValue(mapKey, out ulong prevMap)
                ? Math.Max(prevMap, mapReadyTick)
                : mapReadyTick;
        }

        if (npc != null && !string.IsNullOrWhiteSpace(npc.Name))
        {
            _npcNextAmbientTick[npc.Name] = _npcNextAmbientTick.TryGetValue(npc.Name, out ulong prevNpc)
                ? Math.Max(prevNpc, npcReadyTick)
                : npcReadyTick;
        }
    }
}
