using System;
using System.Text.Json.Nodes;
using StardewModdingAPI;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>The part of the Valley Dreams mod that Valley Buddies uses (same names as its public API).</summary>
public interface IValleyDreamsTravelApi
{
    bool IsTravelOnlineAvailable { get; }
    bool PostTravel(string route, string farmKey, string jsonBody, Action<string> onAnswer);
}

/// <summary>
/// v9.5.0 Valley Buddies never talks to the internet. Trips to real farms are handed to the optional Valley Dreams mod,
/// which owns the connection and the player's online switch. Without it, every trip goes to a made-up farm.
/// </summary>
internal sealed class GrownChildTravelClient
{
    private const string ValleyDreamsId = "Juxxan3.ValleyDreams";

    private IValleyDreamsTravelApi? _api;
    private bool _looked;
    private int _session;

    /// <summary>Answers that belong to a closed save are discarded.</summary>
    public void StartNewSession() => _session++;

    /// <summary>True when Valley Dreams is installed and its own online option is on.</summary>
    public bool IsAvailable(IModHelper? helper)
    {
        if (!_looked && helper != null)
        {
            _looked = true;
            try
            {
                _api = helper.ModRegistry.GetApi<IValleyDreamsTravelApi>(ValleyDreamsId);
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Travel] Valley Dreams could not be reached: {ex.Message}", LogLevel.Trace);
            }
        }
        return _api?.IsTravelOnlineAvailable == true;
    }

    /// <summary><paramref name="done"/> receives null when there is no relay, no connection or the request was not accepted.</summary>
    public void Post(IModHelper? helper, string route, string token, object body, Action<JsonObject?> done)
    {
        if (!IsAvailable(helper))
        {
            done(null);
            return;
        }

        int session = _session;
        string json = System.Text.Json.JsonSerializer.Serialize(body);
        bool sent = _api!.PostTravel(route, token, json, text =>
        {
            if (session != _session)
                return;
            JsonObject? result = null;
            try
            {
                if (!string.IsNullOrEmpty(text))
                    result = JsonNode.Parse(text) as JsonObject;
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildren][Travel] Unreadable answer for '{route}': {ex.Message}", LogLevel.Trace);
            }
            done(result);
        });
        if (!sent)
            done(null);
    }
}
