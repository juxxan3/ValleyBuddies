using System;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Utilities;

/// <summary>
/// Minimal proxy contract for optional Juxxan3.UmbraCore tone state (100% standalone, zero DLL dependency).
/// </summary>
public interface IUmbraCoreToneApi
{
    bool IsEternalDawnActive();
}

/// <summary>
/// Standalone O(1) gate that suppresses cheerful Valley Buddies ambient chatter, banter, pass-by greetings,
/// micro-events, world reactions, and hub cinematics inside Umbra_* maps or involving Juxxan3.UmbraRealm_* NPCs
/// prior to Eternal Dawn. Physical companion following, backpack, combat, and UmbraCore's CompanionFearService remain untouched.
/// </summary>
public static class UmbraPreDawnGate
{
    private const string UmbraCoreModId = "Juxxan3.UmbraCore";
    private const string UmbraMapPrefix = "Umbra_";
    private const string UmbraNpcPrefix = "Juxxan3.UmbraRealm_";
    private const string EternalDawnMailFlag = "Juxxan3.UmbraRealm_EternalDawn";

    private static IUmbraCoreToneApi? _umbraToneApi;

    public static void Initialize(IModRegistry? modRegistry)
    {
        _umbraToneApi = null;
        if (modRegistry == null || !modRegistry.IsLoaded(UmbraCoreModId))
            return;

        try
        {
            _umbraToneApi = modRegistry.GetApi<IUmbraCoreToneApi>(UmbraCoreModId);
        }
        catch (Exception ex)
        {
            _umbraToneApi = null;
            ModEntry.ModMonitor?.Log($"[UmbraGate] UmbraCore tone API unavailable ({ex.GetType().Name}: {ex.Message}); using the mail-flag fallback.", LogLevel.Trace);
        }
    }

    private static bool _loggedToneApiFailure;

    public static bool IsEternalDawnActive()
    {
        if (_umbraToneApi != null)
        {
            try
            {
                if (_umbraToneApi.IsEternalDawnActive())
                    return true;
            }
            catch (Exception ex)
            {
                // S-18: logged once per session (hot path), then the MasterPlayer mail flag below decides
                if (!_loggedToneApiFailure)
                {
                    _loggedToneApiFailure = true;
                    ModEntry.ModMonitor?.Log($"[UmbraGate] UmbraCore IsEternalDawnActive failed ({ex.GetType().Name}: {ex.Message}); using the mail-flag fallback.", LogLevel.Trace);
                }
            }
        }

        return Game1.MasterPlayer?.mailReceived?.Contains(EternalDawnMailFlag) == true;
    }

    public static bool IsUmbraMap(GameLocation? loc)
    {
        if (loc == null)
            return false;

        string? mapName = !string.IsNullOrEmpty(loc.NameOrUniqueName) ? loc.NameOrUniqueName : loc.Name;
        return !string.IsNullOrEmpty(mapName)
            && mapName.StartsWith(UmbraMapPrefix, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsUmbraNpc(NPC? npc)
        => npc != null
           && !string.IsNullOrEmpty(npc.Name)
           && npc.Name.StartsWith(UmbraNpcPrefix, StringComparison.OrdinalIgnoreCase);

    public static bool IsSuppressedLocation(GameLocation? loc)
        => IsUmbraMap(loc) && !IsEternalDawnActive();

    public static bool IsSuppressedNpc(NPC? npc)
        => IsUmbraNpc(npc) && !IsEternalDawnActive();

    public static bool IsSuppressedContext(GameLocation? loc, NPC? npc)
        => (IsUmbraMap(loc) || IsUmbraNpc(npc)) && !IsEternalDawnActive();

    public static bool IsSuppressedContext(GameLocation? loc, params NPC?[] npcs)
    {
        bool isUmbra = IsUmbraMap(loc);
        if (!isUmbra && npcs != null)
        {
            for (int i = 0; i < npcs.Length; i++)
            {
                if (IsUmbraNpc(npcs[i]))
                {
                    isUmbra = true;
                    break;
                }
            }
        }

        return isUmbra && !IsEternalDawnActive();
    }
}
