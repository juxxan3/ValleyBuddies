namespace ValleyBuddies.Systems;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

/// <summary>
/// Musical villagers (6-12 note pitch-modulated melodies synced with floating musical note TAS)
/// and safe Data/animationDescriptions town performances with clean end teardown.
/// </summary>
public sealed class LivingTownPerformancesService
{
    public static LivingTownPerformancesService Instance { get; } = new();

    private const ulong ScanIntervalTicks = 90UL;
    private const ulong GlobalCooldownTicks = 5400UL; // 90s
    private const ulong PerNpcCooldownTicks = 9000UL; // ~2.5 min

    private sealed class ActivePerformance
    {
        public string NpcName { get; set; } = string.Empty;
        public string LocationName { get; set; } = string.Empty;
        public ulong EndTick { get; set; }
        public bool IsMusical { get; set; }
        public string InstrumentCue { get; set; } = "flute";
        public int[] NotesPitch { get; set; } = Array.Empty<int>();
        public int NextNoteIndex { get; set; }
        public ulong NextNoteTick { get; set; }
        public ulong NoteStepTicks { get; set; } = 18UL;
    }

    private static readonly int[] AbigailFluteNotes = { 200, 400, 700, 900, 700, 500, 400, 200 };
    private static readonly int[] SamGuitarNotes = { 300, 300, 700, 900, 700, 1000, 900, 700, 500, 300 };
    private static readonly int[] WaltzNotes = { 400, 700, 900, 1100, 900, 700, 500, 400 };
    private static readonly int[] SebastianBeatNotes = { 100, 300, 100, 600, 100, 300, 800, 500 };
    private static readonly int[] GentleHumNotes = { 300, 500, 700, 900, 700, 500 };

    private ulong _globalCooldownUntilTick;
    private readonly Dictionary<string, ulong> _npcCooldownUntilTick = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ActivePerformance> _activePerformances = new(StringComparer.OrdinalIgnoreCase);

    public void ResetDaily()
    {
        StopAllActivePerformances();
        _npcCooldownUntilTick.Clear();
        _globalCooldownUntilTick = 0UL;
    }

    public void ResetAll() => ResetDaily();

    public void CancelIfDisabled(Config.ActionsConfig? cfg)
    {
        if (cfg != null && (!cfg.EnableMod || !cfg.EnableTownMusicalPerformances || cfg.QuietPhotoMode))
        {
            StopAllActivePerformances();
        }
    }

    private void StopAllActivePerformances()
    {
        foreach (var kv in _activePerformances.ToList())
        {
            var npc = Game1.getCharacterFromName(kv.Key);
            if (npc != null)
            {
                NpcAnimationService.StopAnimationCleanly(npc);
            }
        }
        _activePerformances.Clear();
    }

    public bool IsNpcPerforming(string? npcName)
        => !string.IsNullOrWhiteSpace(npcName) && _activePerformances.ContainsKey(npcName);

    public void Update(ulong gameTick)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Game1.paused) return;
        if (!Context.IsMultiplayer && Game1.activeClickableMenu != null) return;

        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.EnableTownMusicalPerformances == false || ModEntry.Config?.QuietPhotoMode == true)
        {
            if (_activePerformances.Count > 0) StopAllActivePerformances();
            return;
        }

        if (Utility.isFestivalDay() || Game1.isFestival() || Game1.weddingToday || Game1.eventUp)
        {
            if (_activePerformances.Count > 0) StopAllActivePerformances();
            return;
        }

        AdvancePerformances(gameTick);

        if (gameTick % ScanIntervalTicks != 0) return;
        if (gameTick < _globalCooldownUntilTick || _activePerformances.Count >= 2) return;

        double pace = Math.Clamp(ValleyPacingDirector.Instance.ProbabilityFactor, 0.35, 1.8);
        if (Game1.random.NextDouble() > 0.12 * pace)
            return;

        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            var loc = farmer?.currentLocation;
            if (loc == null || !loc.IsOutdoors || loc.currentEvent != null) continue;
            if (UmbraPreDawnGate.IsSuppressedLocation(loc)) continue;

            var candidate = FindEligibleIdleVillager(loc, farmer!, gameTick);
            if (candidate == null) continue;
            if (!BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, candidate, gameTick))
                continue;

            bool musical = Game1.random.NextDouble() < 0.50 || candidate.Name is "Abigail" or "Sam" or "Elliott" or "Emily" or "Sebastian" or "Gus";
            if (StartPerformance(candidate, farmer!, loc, gameTick, musical))
            {
                _globalCooldownUntilTick = gameTick + (ulong)Math.Round(GlobalCooldownTicks / pace);
                _npcCooldownUntilTick[candidate.Name] = gameTick + PerNpcCooldownTicks;
                return;
            }
        }
    }

    public bool TryTriggerTestMusic(string? npcName, out string report)
    {
        if (!Context.IsWorldReady || Game1.player?.currentLocation == null)
        {
            report = "You must be in-game to test vb_test_music.";
            return false;
        }

        var loc = Game1.player.currentLocation;
        NPC? target = !string.IsNullOrWhiteSpace(npcName) ? Game1.getCharacterFromName(npcName) : null;
        if (target == null)
        {
            target = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(Game1.player.UniqueMultiplayerID)
                ?? loc.characters
                    .Where(c => c != null && c.IsVillager && !c.IsInvisible)
                    .OrderBy(c => Vector2.DistanceSquared(c.Tile, Game1.player.Tile))
                    .FirstOrDefault();
        }

        if (target == null)
        {
            report = $"No villager found in '{loc.NameOrUniqueName}'. Pass an NPC name.";
            return false;
        }

        StartPerformance(target, Game1.player, target.currentLocation ?? loc, ModEntry.CurrentTick, musical: true);
        report = $"Started musical performance for {target.Name} at {(target.currentLocation ?? loc).NameOrUniqueName}.";
        return true;
    }

    private NPC? FindEligibleIdleVillager(GameLocation loc, Farmer farmer, ulong gameTick)
    {
        return loc.characters
            .Where(npc => npc != null && npc.IsVillager && !npc.IsInvisible && !npc.isSleeping.Value
                && !UmbraPreDawnGate.IsSuppressedContext(loc, npc)
                && npc.controller == null && !npc.isMoving()
                && Vector2.DistanceSquared(npc.Tile, farmer.Tile) <= 144f
                && !_activePerformances.ContainsKey(npc.Name)
                && (!_npcCooldownUntilTick.TryGetValue(npc.Name, out ulong until) || gameTick >= until)
                && !ShopDutyDetector.IsShopkeeperOnDuty(npc, loc)
                && !AmbientTownBanterService.Instance.IsNpcInActiveBanter(npc.Name)
                && !LivingTownVignetteService.Instance.IsNpcInActiveVignette(npc.Name)
                && !NpcActionExecutor.Instance.IsNpcBusyForAmbientBanter(npc.Name, out _))
            .OrderBy(_ => Game1.random.Next())
            .FirstOrDefault();
    }

    private bool StartPerformance(NPC npc, Farmer viewer, GameLocation loc, ulong gameTick, bool musical)
    {
        if (UmbraPreDawnGate.IsSuppressedContext(loc, npc))
            return false;

        npc.controller = null;
        npc.Halt();

        string lower = npc.Name.ToLowerInvariant();
        if (musical)
        {
            (string requestedCue, int[] notes, string? animKey, string i18nKey) = lower switch
            {
                "abigail" => ("flute", AbigailFluteNotes, "abigail_flute", "perf.music.abigail"),
                "sam" => ("harp", SamGuitarNotes, "sam_guitar", "perf.music.sam"),
                "elliott" or "olivia" or "victor" => ("musicBox", WaltzNotes, "elliott_read", "perf.music.classical"),
                "emily" => ("harp", SamGuitarNotes, "emily_dance", "perf.music.emily"),
                "sebastian" => ("drum", SebastianBeatNotes, "sebastian_smoke", "perf.music.sebastian"),
                _ => ("flute", GentleHumNotes, null, "perf.music.hum")
            };

            string cue = ResolveAudibleInstrumentCue(requestedCue, preferPercussion: requestedCue == "drum");

            if (!string.IsNullOrEmpty(animKey))
                NpcAnimationService.TryPlayNamedAnimation(npc, animKey, loop: true, frameDurationMs: 160);

            npc.doEmote(56); // Musical note
            bool isOutdoorMusicLine = i18nKey is "perf.music.abigail" or "perf.music.classical" or "perf.music.hum";
            if ((loc.IsOutdoors || !isOutdoorMusicLine) && Vector2.DistanceSquared(npc.Tile, viewer.Tile) <= 64f)
            {
                string line = I18n.Get(i18nKey, new { npcName = npc.displayName, playerName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, viewer) });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4000);
                BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4000);
            }

            // Vecinos cercanos se giran y disfrutan la música
            foreach (NPC other in loc.characters)
            {
                if (other != null && other != npc && other.IsVillager && !other.isMoving()
                    && Vector2.Distance(other.Tile, npc.Tile) <= 4.5f)
                {
                    other.faceGeneralDirection(npc.Position);
                    other.doEmote(Game1.random.NextDouble() < 0.5 ? 20 : 56);
                }
            }

            ulong stepTicks = 18UL;
            ulong totalDur = (ulong)(notes.Length * (int)stepTicks + 45);
            _activePerformances[npc.Name] = new ActivePerformance
            {
                NpcName = npc.Name,
                LocationName = loc.NameOrUniqueName,
                EndTick = gameTick + totalDur,
                IsMusical = true,
                InstrumentCue = cue,
                NotesPitch = notes,
                NextNoteIndex = 0,
                NextNoteTick = gameTick + 5UL,
                NoteStepTicks = stepTicks
            };
            return true;
        }
        else
        {
            // Micro-actuación animada validada con Data/animationDescriptions
            bool playedSpecial = false;
            string actKey = "perf.action.stretch";
            switch (lower)
            {
                case "haley":
                    playedSpecial = NpcAnimationService.TryPlayNamedAnimation(npc, "haley_photo", loop: true, frameDurationMs: 180);
                    LivingVisualFxService.PlaySafeSound(loc, "cameraNoise");
                    LivingVisualFxService.SpawnBirthdayConfetti(loc, npc.Position, count: 4);
                    actKey = "perf.action.photo";
                    break;
                case "leah":
                    playedSpecial = NpcAnimationService.TryPlayNamedAnimation(npc, "leah_sculpt", loop: true, frameDurationMs: 180);
                    LivingVisualFxService.SpawnDustPuff(loc, npc.Position + new Vector2(16f, -16f));
                    actKey = "perf.action.sketch";
                    break;
                case "alex":
                    playedSpecial = NpcAnimationService.TryPlayNamedAnimation(npc, "alex_lift_weights", loop: true, frameDurationMs: 180);
                    npc.jumpWithoutSound(2.5f);
                    actKey = "perf.action.workout";
                    break;
                case "penny":
                case "harvey":
                case "gunther":
                    playedSpecial = NpcAnimationService.TryPlayNamedAnimation(npc, $"{lower}_read", loop: true, frameDurationMs: 220);
                    actKey = "perf.action.read";
                    break;
                case "maru":
                case "demetrius":
                    playedSpecial = NpcAnimationService.TryPlayNamedAnimation(npc, $"{lower}_tinker", loop: true, frameDurationMs: 180);
                    LivingVisualFxService.SpawnPetalShower(loc, npc.Position, greenLeaves: true);
                    actKey = "perf.action.tinker";
                    break;
                case "jas":
                    playedSpecial = NpcAnimationService.TryPlayNamedAnimation(npc, "jas_jump_rope", loop: true, frameDurationMs: 140);
                    npc.jumpWithoutSound(2.8f);
                    actKey = "perf.action.play";
                    break;
                case "vincent":
                    playedSpecial = NpcAnimationService.TryPlayNamedAnimation(npc, "vincent_play", loop: true, frameDurationMs: 160);
                    npc.jumpWithoutSound(2.8f);
                    actKey = "perf.action.play";
                    break;
                default:
                    playedSpecial = NpcAnimationService.TryPlayCharacterHobbyAnimation(npc);
                    if (!playedSpecial)
                        LivingVisualFxService.SpawnWarmSteam(loc, npc.Position);
                    break;
            }

            npc.doEmote(32);
            bool isOutdoorActionLine = actKey is "perf.action.stretch" or "perf.action.photo";
            if ((loc.IsOutdoors || !isOutdoorActionLine) && Vector2.DistanceSquared(npc.Tile, viewer.Tile) <= 64f)
            {
                string line = I18n.Get(actKey, new { npcName = npc.displayName, playerName = GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, viewer) });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 3600);
                BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 3600);
            }

            _activePerformances[npc.Name] = new ActivePerformance
            {
                NpcName = npc.Name,
                LocationName = loc.NameOrUniqueName,
                EndTick = gameTick + 320UL, // ~5.3s
                IsMusical = false
            };
            return true;
        }
    }

    private void AdvancePerformances(ulong gameTick)
    {
        if (_activePerformances.Count == 0)
            return;

        foreach (var kv in _activePerformances.ToList())
        {
            var perf = kv.Value;
            var npc = Game1.getCharacterFromName(perf.NpcName);
            var loc = npc?.currentLocation;

            bool interrupted = npc == null || loc == null
                || !string.Equals(loc.NameOrUniqueName, perf.LocationName, StringComparison.OrdinalIgnoreCase)
                || UmbraPreDawnGate.IsSuppressedContext(loc, npc)
                || Game1.dialogueUp || Game1.currentSpeaker == npc || npc.isSleeping.Value || loc.currentEvent != null;

            if (interrupted || gameTick >= perf.EndTick)
            {
                if (npc != null)
                {
                    NpcAnimationService.StopAnimationCleanly(npc);
                }
                _activePerformances.Remove(kv.Key);
                continue;
            }

            if (perf.IsMusical && perf.NextNoteIndex < perf.NotesPitch.Length && gameTick >= perf.NextNoteTick)
            {
                int pitch = perf.NotesPitch[perf.NextNoteIndex];
                if (!LivingVisualFxService.PlayPitchedNoteCue(loc, perf.InstrumentCue, pitch))
                {
                    string fallbackCue = ResolveAudibleInstrumentCue(perf.InstrumentCue, preferPercussion: perf.InstrumentCue == "drum");
                    if (!string.Equals(fallbackCue, perf.InstrumentCue, StringComparison.OrdinalIgnoreCase))
                    {
                        perf.InstrumentCue = fallbackCue;
                        LivingVisualFxService.PlayPitchedNoteCue(loc, fallbackCue, pitch);
                    }
                }
                LivingVisualFxService.SpawnMusicalNote(loc, npc!.Position, perf.NextNoteIndex);
                perf.NextNoteIndex++;
                perf.NextNoteTick = gameTick + perf.NoteStepTicks;
            }
        }
    }

    private static string ResolveAudibleInstrumentCue(string requestedCue, bool preferPercussion = false)
    {
        try
        {
            if (Game1.soundBank == null) return "flute";
            if (!string.IsNullOrWhiteSpace(requestedCue) && Game1.soundBank.Exists(requestedCue))
                return requestedCue;

            if (preferPercussion && Game1.soundBank.Exists("drum"))
                return "drum";
            if (Game1.soundBank.Exists("flute"))
                return "flute";
            if (Game1.soundBank.Exists("drum"))
                return "drum";
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        return "flute";
    }
}
