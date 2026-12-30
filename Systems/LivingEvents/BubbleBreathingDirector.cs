namespace ValleyBuddies.Systems.LivingEvents;

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using StardewModdingAPI;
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
    private static bool _loggedBubbleTimerReadFailure;

    public static bool HasActiveBubble(NPC? npc) => TimeLeft(npc) > 0;

    /// <summary>How long the words over a head are still going to be there, in milliseconds.</summary>
    internal static int TimeLeft(NPC? npc)
    {
        if (npc == null || TextAboveHeadTimerField == null) return 0;
        try
        {
            return TextAboveHeadTimerField.GetValue(npc) is int timer ? Math.Max(0, timer) : 0;
        }
        catch (Exception ex)
        {
            // S-18: logged once per session (this runs on every ambient check), then the overlap guard assumes no bubble
            if (!_loggedBubbleTimerReadFailure)
            {
                _loggedBubbleTimerReadFailure = true;
                ModEntry.ModMonitor?.Log(
                    $"[BubbleBreathing] Could not read NPC.textAboveHeadTimer for '{npc.Name}' ({ex.GetType().Name}: {ex.Message}); the overlap guard treats it as 'no visible bubble'.",
                    LogLevel.Trace);
            }
            return 0;
        }
    }

    /// <summary>Those words come to their end now, as they do by themselves.</summary>
    internal static bool LetGo(NPC npc)
    {
        if (TextAboveHeadTimerField == null)
            return false;
        TextAboveHeadTimerField.SetValue(npc, Clouds.CloudSpeech.FarewellMs);
        return true;
    }

    /// <summary>Read-only probe for `vb_saloon_status`: tick at which this map accepts a new ambient bubble.</summary>
    public bool TryGetMapReadyTick(string? mapKey, out ulong readyTick)
    {
        readyTick = 0;
        return !string.IsNullOrEmpty(mapKey) && _mapNextAmbientTick.TryGetValue(mapKey, out readyTick);
    }

    /// <summary>Read-only probe for `vb_saloon_status`: tick at which this NPC may start a new ambient bubble.</summary>
    public bool TryGetNpcReadyTick(string? npcName, out ulong readyTick)
    {
        readyTick = 0;
        return !string.IsNullOrWhiteSpace(npcName) && _npcNextAmbientTick.TryGetValue(npcName, out readyTick);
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

        double effectiveSeconds = Math.Max(5.0, baseSeconds * mult) * Clouds.TalkAmount.GapFactor;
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

        if (!Clouds.TalkAmount.LetsStart(loc, isGoingOn: ignoreMapGapForMultiTurnContinuation) || !ignoreMapGapForMultiTurnContinuation && !Clouds.TalkAmount.IsCalm(loc))
            return false;

        // Whoever is playing (v11.0.0) only talks about the game, also right after it, and nobody interrupts a keepsake
        if (Games.Puppet.Holds(npc.Name) || Games.Puppet.Rests(npc.Name) || Games.GameKeepsakes.IsTelling || Evenings.EveningModule.IsAtSupper(npc))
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
                    || LivingTownVignetteService.Instance.HasActiveSessionInLocation(mapKey)
                    || ValleyBuddies.Systems.Saloon.SaloonAtmosphereService.Instance.HasActiveSessionInLocation(mapKey))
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
