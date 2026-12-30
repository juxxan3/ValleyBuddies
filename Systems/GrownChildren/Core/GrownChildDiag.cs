using System;
using System.Runtime.CompilerServices;
using StardewModdingAPI;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// QA Fix B (v9.1.1): replaces the old silent <c>catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }</c> blocks of the grown-child systems. A failure of a
/// best-effort cosmetic call (sound, emote, jump, texture dispose) is still tolerated, but it is now written to the
/// SMAPI log at Trace level with the calling member and line. Uses only CallerMemberName / CallerLineNumber
/// (never CallerFilePath, which would embed local build paths into the binary).
/// </summary>
internal static class GrownChildDiag
{
    public static void Ignored(string area, Exception ex, [CallerMemberName] string member = "", [CallerLineNumber] int line = 0)
        => ModEntry.ModMonitor?.Log($"[GrownChildren][{area}] {member}:{line} ignored {ex.GetType().Name}: {ex.Message}", LogLevel.Trace);
}
