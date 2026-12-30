using System;
using System.Collections.Generic;
using StardewValley;
using ValleyBuddies.Utilities;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Games;

/// <summary>v13.4.0 Everything that can be played here and now with somebody. When there is a lot, it has a wheel of its own.</summary>
internal static class PlayWheel
{
    internal static List<(string Key, string Whole, Action Do)> Games(NPC who, GameKind? but = null)
    {
        var games = new List<(string, string, Action)>();
        foreach (GameKind kind in GameHost.KindsHere(who, Game1.player))
        {
            GameKind game = kind;
            if (game != but)
                games.Add(("game_" + SeasonGame.KeyOf(game), I18n.Get("game.menu." + SeasonGame.KeyOf(game)), () => GameHost.Ask(game, who)));
        }
        if (RaceHost.CanStart(Game1.currentLocation))
            games.Add(("race", I18n.Get("air.race.menu"), static () => DelayedAction.functionAfterDelay(static () => RaceHost.Start(), 90)));
        return games;
    }

    internal static void Open(NPC who)
    {
        List<(string Key, string Whole, Action Do)> games = Games(who);
        if (games.Count == 0 || Game1.activeClickableMenu != null || Game1.eventUp)
            return;
        var answers = new List<Response>();
        foreach ((string key, string whole, _) in games)
            answers.Add(new Response(key, whole));
        answers.Add(new Response("games_no", I18n.Get("games.no")));
        CloudWheel.Ask(who, I18n.Get("games.ask"), answers.ToArray(), (player, chosen) =>
        {
            foreach ((string key, _, Action play) in games)
            {
                if (key != chosen)
                    continue;
                play();
                return;
            }
        });
    }
}
