using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Keepsakes;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;
using ValleyBuddies.Systems.Swim;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// The games of the seasons, from the first cloud of the curtain to the last word. It knows which one can be played where the
/// two of them are, keeps the time and the points, and remembers the best of each.
/// </summary>
internal static class GameHost
{
    private enum Stage { Closing, Title, Opening, Count, Playing, Finale, Result, Leaving, Shutting }

    private const double ClosingMs = 460, TitleMs = 1350, OpeningMs = 540, CountMs = 640, GoMs = 620, ResultGuardMs = 520, LeavingMs = 300;
    private const string DataKey = "juxxan.valleybuddies/Games";

    /// <summary>A game that is being played on this screen.</summary>
    private sealed class Table
    {
        public SeasonGame Game = null!;
        public GameCamera Camera = null!;
        public Stage Stage;
        public double Since, MineAt = -9999, TheirsAt = -9999;
        public int Mine, Theirs, Choice, ClockWas, Count;
        public bool Best, Again, Lived, Shot, Failed;
        public string Title = string.Empty, Mark = string.Empty, Said = string.Empty;
        public SkyKind Sky;
        public CloudMood Clouds;
    }

    /// <summary>The curtain that opens over the map when the game is over.</summary>
    private sealed class Veil
    {
        public CloudMood Clouds;
        public float From;
        public double Since;
    }

    private static readonly PerScreen<Table?> On = new();
    private static readonly PerScreen<Veil?> Parting = new();
    private static readonly PerScreen<bool> HudHidden = new();
    private static readonly PerScreen<List<HUDMessage>> Waiting = new(() => new List<HUDMessage>());
    private static readonly PerScreen<HashSet<string>> Rewarded = new(() => new HashSet<string>(StringComparer.Ordinal));

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static bool Enabled => TogetherOptions.Current.SeasonGames;

    /// <summary>Whether somebody is playing on this screen.</summary>
    internal static bool IsPlaying => On.Value != null;

    /// <summary>Whether the farmer is in the middle of a game or in the air, so nothing of the map is for them now.</summary>
    internal static bool IsOn => IsPlaying || Air.Flight.FlightHost.IsOn;

    /// <summary>Whether the map is behind a scene on this screen, so nothing that lives in it has to be drawn over it.</summary>
    internal static bool HidesMap => On.Value is { Stage: >= Stage.Title } table && table.Game.HasScene || Air.Flight.FlightHost.HidesMap;

    /// <summary>The top of the head of somebody who is in a scene and not on the map.</summary>
    internal static Vector2? HeadInScene(NPC who) => On.Value is { Stage: >= Stage.Title } table && ReferenceEquals(table.Game.Who, who) ? table.Game.HeadInScene : null;

    internal static void Initialize()
    {
        Puppet.Initialize();
        BoatShare.Initialize();
        GameFloor.Initialize();
    }

    // ------------------------------------------------------------------ which one can be played here
    /// <summary>The games that suit this place, this season and this weather.</summary>
    internal static IEnumerable<GameKind> KindsHere(NPC who, Farmer me)
    {
        GameLocation? place = me.currentLocation;
        if (!Enabled || place == null || !ReferenceEquals(who.currentLocation, place) || Game1.timeOfDay >= 2530)
            yield break;
        if (NpcActionExecutor.IsUndergroundDangerLocation(place) || place.IsTemporary)
            yield break;
        if (DanceGame.HasMusic(place, me))
            yield return GameKind.Dance;
        if (!place.IsOutdoors)
            yield break;
        if (BoatGame.HasWater(place, me))
            yield return GameKind.Boat;
        bool wet = place.IsRainingHere(), dark = Game1.isDarkOut(place);
        switch (place.GetSeason())
        {
            case Season.Spring when !wet && !dark:
                yield return GameKind.Kites;
                break;
            case Season.Summer when !wet:
                yield return GameKind.Water;
                break;
            case Season.Fall when !place.InDesertContext():
                yield return GameKind.Leaves;
                break;
            case Season.Winter when !place.InDesertContext():
                yield return GameKind.Snow;
                break;
        }
        if (!wet && GolfGame.HasGround(place))
            yield return GameKind.Golf;
        if (!dark && SwimPlace.IsSeaside(place) && SwimPlace.IsGoodWeather(place))
            yield return GameKind.Ball;
        if (GameRoom.HasShore(place, who, me.getStandingPosition()))
            yield return GameKind.Stones;
    }

    // ------------------------------------------------------------------ starting
    /// <summary>
    /// Whoever is asked to play, plays: the curtain waits until the question has gone away. False when this game does not suit
    /// this place, and then whoever asks can do something else.
    /// </summary>
    internal static bool Ask(GameKind kind, NPC who, int waitMs = 130)
    {
        if (IsOn || !Enabled || Game1.eventUp || Game1.CurrentEvent != null)
            return false;
        bool suits = false;
        foreach (GameKind here in KindsHere(who, Game1.player))
            suits |= here == kind;
        if (!suits)
            return false;
        DelayedAction.functionAfterDelay(() =>
        {
            if (Context.IsWorldReady)
                Start(kind, who);
        }, waitMs);
        return true;
    }

    /// <summary>Starts a game, if there is room for it. True when the curtain begins to close, or is already closed.</summary>
    internal static bool Start(GameKind kind, NPC who, bool isClosed = false)
    {
        Farmer me = Game1.player;
        if (IsOn || !Enabled || DuoModule.IsBusy || PhotoStudio.Busy || Game1.eventUp || Game1.activeClickableMenu != null || Game1.locationRequest != null || !ReferenceEquals(who.currentLocation, me.currentLocation))
            return false;
        if (me.isRidingHorse() || me.IsSitting() || me.UsingTool || me.isEating || me.swimming.Value || me.health <= 0)
        {
            Line(who, me, "busy", 1, 2600);
            return false;
        }
        var camera = new GameCamera();
        SeasonGame game = kind switch
        {
            GameKind.Stones => new StonesGame(who, me, camera),
            GameKind.Leaves => new LeavesGame(who, me, camera),
            GameKind.Kites => new KitesGame(who, me, camera),
            GameKind.Dance => new DanceGame(who, me, camera),
            GameKind.Boat => new BoatGame(who, me, camera),
            GameKind.Golf => new GolfGame(who, me, camera),
            GameKind.Ball => new BallGame(who, me, camera),
            _ => new DuelGame(kind, who, me, camera)
        };
        if (!game.FindRoom())
        {
            Line(who, me, kind switch { GameKind.Stones or GameKind.Boat => "noshore", GameKind.Dance => "dance.noroom", _ => "noroom" }, 1, 3000);
            return false;
        }
        Open(game, camera, isClosed);
        return true;
    }

    private static void Open(SeasonGame game, GameCamera camera, bool isClosed)
    {
        SkyKind sky = SkyDisc.Over(game.Place);
        var table = new Table { Game = game, Camera = camera, ClockWas = Game1.gameTimeInterval, Sky = sky, Clouds = SkyDisc.CloudsOf(sky), Count = 3 };
        On.Value = table;
        Parting.Value = null;
        game.Me.Halt();
        Puppet.Stay(game.Who, game.Who.FacingDirection);
        game.Who.clearTextAboveHead();
        CloudThought.Let(game.Who.Name);
        HideHud();
        GameFloor.Take(game);
        game.Prepare();
        if (isClosed)
            Set(table);
        else
            SeasonGame.Say("breathin", 1400, 0.8f);
    }

    /// <summary>The curtain is closed: everything goes to its place behind it.</summary>
    private static void Set(Table table)
    {
        Go(table, Stage.Title);
        if (GameFloor.HasToMove(table.Game) && table.Game.FindRoom())
            GameFloor.Take(table.Game);
        table.Game.Set();
        SkyTune.Sing(0);
    }

    // ------------------------------------------------------------------ time
    internal static void NewDay()
    {
        Rewarded.Value.Clear();
        BoatWater.Forget();
    }

    internal static void Tick()
    {
        Puppet.Tick();
        BoatShare.Tick();
        GameFloor.Tick();
        TickCamera();
        double ms = Math.Clamp(Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds, 0, 50);
        if (On.Value is not { } table)
        {
            if (HudHidden.Value)
                ShowHud();
            if (Parting.Value is { } veil && (veil.Since += ms) >= OpeningMs)
                Parting.Value = null;
            return;
        }
        SeasonGame game = table.Game;
        if (table.Failed || IsBroken(game))
        {
            Stop(table);
            return;
        }
        Puppet.Keep(game.Who);
        GameFloor.Take(game);
        // a menu waits for nobody, so the game waits for it; and nobody plays in a window that is behind another one
        bool away = !Context.IsMultiplayer && DevicePieces.IsAway;
        bool waits = Game1.paused || Game1.activeClickableMenu != null || away;
        game.Hold(waits);
        if (waits)
            return;

        table.Since += ms;
        if (!Context.IsMultiplayer)
            Game1.gameTimeInterval = table.ClockWas;        // the day waits too
        // on a phone the taps are for the game, so it is the game that walks after the finger
        bool isFree = game.IsFree && table.Stage == Stage.Playing, byFinger = isFree && PhoneScreen.IsPhone;
        if (!isFree || byFinger)
            Freeze(game.Me);
        if (byFinger)
            Stroll.AfterFinger(game, ms);
        table.Camera.Tick(ms);

        switch (table.Stage)
        {
            case Stage.Closing when table.Since >= ClosingMs:
                Set(table);
                break;
            case Stage.Title:
                for (int i = 1; i < 3; i++)
                {
                    if (table.Since >= i * 130 && table.Since - ms < i * 130)
                        SkyTune.Sing(i == 1 ? 4 : 7);
                }
                if (table.Since >= TitleMs)
                {
                    Go(table, Stage.Opening);
                    SeasonGame.Say("breathout", 1400, 0.8f);
                }
                break;
            case Stage.Opening:
                game.Rest(ms, over: false);
                if (table.Since < OpeningMs)
                    break;
                Go(table, game.HasCount ? Stage.Count : Stage.Playing);
                if (game.HasCount)
                    SkyTune.Sing(-5);
                else if (game.IsFree)
                    Release(game.Me);
                break;
            case Stage.Count:
                game.Rest(ms, over: false);
                if (table.Since < CountMs)
                    break;
                table.Since = 0;
                if (--table.Count > 0)
                {
                    SkyTune.Sing(-5);
                    break;
                }
                SkyTune.Sing(7);
                Go(table, Stage.Playing);
                if (game.IsFree)
                    Release(game.Me);
                break;
            case Stage.Playing:
                game.Age += ms;
                game.Play(ms);
                Notice(table);
                if (!game.IsOver)
                    break;
                Go(table, Stage.Finale);
                game.Me.Halt();
                Freeze(game.Me);
                game.End();
                break;
            case Stage.Finale:
                game.Rest(ms, over: true);
                if (!table.Shot && table.Since >= game.PhotoMs)
                {
                    table.Shot = true;
                    SkyMoments.Shoot(game.Me, game.Who, StarOf(game), game.PhotoAt);
                }
                if (table.Since >= game.Finale)
                {
                    Judge(table);
                    Go(table, Stage.Result);
                }
                break;
            case Stage.Result:
                game.Rest(ms, over: true);
                Hover(table);
                break;
            case Stage.Leaving:
                game.Rest(ms, over: true);
                if (table.Since < LeavingMs)
                    break;
                if (game.NeedsCurtain)
                    Shut(table, 0f);
                else
                    Finish(table);
                break;
            case Stage.Shutting:
                game.Rest(ms, game.IsOver);
                if (table.Since < ClosingMs)
                    break;
                Finish(table);
                if (!table.Again)
                    Part(table.Clouds, 1f);
                break;
        }
    }

    /// <summary>A game with a scene of its own, or that took them somewhere else, does not leave it without the curtain.</summary>
    private static void Shut(Table table, float closed)
    {
        Go(table, Stage.Shutting);
        table.Since = closed * ClosingMs;
        SeasonGame.Say("breathin", 1400, 0.8f);
    }

    /// <summary>The curtain opens again, and what is seen is the map.</summary>
    private static void Part(CloudMood clouds, float closed)
    {
        Parting.Value = new Veil { Clouds = clouds, From = closed };
        SeasonGame.Say("breathout", 1400, 0.8f);
    }

    private static void Finish(Table table)
    {
        if (table.Again)
            PlayAgain(table);
        else
            Stop(table, saysGoodbye: true);
    }

    private static void Go(Table table, Stage stage)
    {
        table.Stage = stage;
        table.Since = 0;
    }

    /// <summary>The farmer stays, but the world goes on around them.</summary>
    private static void Freeze(Farmer me)
    {
        me.freezePause = 120;
        me.forceTimePass = true;
    }

    private static void Release(Farmer me)
    {
        me.forceTimePass = false;
        if (me.freezePause > 0)
            me.freezePause = 1;
    }

    /// <summary>What ends a game without a winner: another place, a scene, the night, a faint.</summary>
    private static bool IsBroken(SeasonGame game) =>
        Game1.eventUp || Game1.newDay || Game1.locationRequest != null || !Enabled || game.Me.health <= 0
        || !ReferenceEquals(Game1.currentLocation, game.Place) || !ReferenceEquals(game.Who.currentLocation, game.Place);

    /// <summary>The heads of the board hop when a point is won.</summary>
    private static void Notice(Table table)
    {
        if (table.Game.Mine > table.Mine)
            table.MineAt = Now;
        if (table.Game.Theirs > table.Theirs)
            table.TheirsAt = Now;
        table.Mine = table.Game.Mine;
        table.Theirs = table.Game.Theirs;
    }

    private static void PlayAgain(Table table)
    {
        SeasonGame old = table.Game;
        old.Clear();
        SeasonGame.Stand(old.Me, 2);
        old.Who.rotation = 0f;
        old.Who.drawOffset = Vector2.Zero;
        On.Value = null;
        if (Start(old.Kind, old.Who, isClosed: old.NeedsCurtain) && On.Value is { } next)
        {
            next.Lived = table.Lived;
            return;
        }
        Stop(table);
        if (old.NeedsCurtain)
            Part(table.Clouds, 1f);
    }

    // ------------------------------------------------------------------ the end
    private static void Judge(Table table)
    {
        SeasonGame game = table.Game;
        (int played, int won, int best) = RecordOf(game.Me, game.Kind);
        bool mine = game.IsTogether ? game.Medal > 0 : game.Mine > game.Theirs, theirs = !game.IsTogether && game.Theirs > game.Mine;
        table.Best = game.Mark > best && game.Mark > 0;
        Keep(game.Me, game.Kind, played + 1, won + (mine ? 1 : 0), Math.Max(best, game.Mark));

        string name = game.Who.displayName ?? game.Who.Name;
        table.Title = I18n.Get(game.IsTogether ? game.TogetherKey : mine ? "game.you_win" : theirs ? "game.they_win" : "game.tie", new { npcName = name, playerName = game.Me.Name });
        table.Mark = I18n.Get((table.Best ? "game.record." : "game.best.") + game.Key, new { best = Math.Max(best, game.Mark), won = won + (mine ? 1 : 0) });
        SeasonGame.Say(table.Best ? "newRecord" : theirs ? "dwop" : "reward", 1200, 0.9f);
        // this one is read on the board, beside their head; the others hear it from them
        table.Said = game.IsTogether ? Words(game.Who, game.Me, game.ProudKind, 3) : Words(game.Who, game.Me, mine ? "lost" : theirs ? "won" : "even", mine || theirs ? 4 : 2);
        game.Who.clearTextAboveHead();
        if (Context.IsMultiplayer)
            ModEntry.MultiplayerSync?.RelayNpcSpeechToPeers(game.Who, table.Said, 4200);
        if (!game.Who.IsEmoting)
            game.Who.doEmote(theirs || game.IsTogether ? 32 : mine ? 60 : 20);

        if (Rewarded.Value.Add(game.Who.Name + "/" + game.Key))
        {
            if (game.Me.friendshipData.ContainsKey(game.Who.Name))
                game.Me.changeFriendship(25, game.Who);
            NpcActionExecutor.Instance.RecordMemory(game.Who.Name, MemoryOf(game));
        }
        table.Lived = true;
    }

    private static string MemoryOf(SeasonGame game) => game.Kind switch
    {
        GameKind.Stones => $"We skipped stones on the water together: {game.Mine} jumps against {game.Theirs}.",
        GameKind.Snow => $"We had a snowball fight together, {game.Mine} to {game.Theirs}, until one of us looked like a snowman.",
        GameKind.Water => $"We had a water balloon fight together in the sun, {game.Mine} to {game.Theirs}, and ended up soaking wet.",
        GameKind.Leaves => $"We caught falling leaves together, {game.Mine} to {game.Theirs}, and jumped into the pile.",
        GameKind.Dance => "We danced together until the song was over, and the whole room was looking at us.",
        GameKind.Boat => "We went out on the water in a small boat, looking for lights, and a song was waiting for us at the end.",
        GameKind.Golf => $"We played golf all over the place, {game.Mine} points to {game.Theirs}.",
        GameKind.Ball => $"We played with a beach ball by the sea and touched it {game.Mark} times in a row.",
        _ => "We flew our kites side by side over the valley."
    };

    // ------------------------------------------------------------------ what is remembered
    /// <summary>Times played, times won and the best of a game.</summary>
    internal static (int Played, int Won, int Best) RecordOf(Farmer me, GameKind kind)
    {
        if (me.modData.TryGetValue(DataKey, out string? all))
        {
            foreach (string one in all.Split(';'))
            {
                string[] part = one.Split(':', ',');
                if (part.Length == 4 && part[0] == SeasonGame.KeyOf(kind) && int.TryParse(part[1], out int played) && int.TryParse(part[2], out int won) && int.TryParse(part[3], out int best))
                    return (played, won, best);
            }
        }
        return (0, 0, 0);
    }

    private static void Keep(Farmer me, GameKind kind, int played, int won, int best)
    {
        var all = new List<string>();
        foreach (GameKind other in Enum.GetValues<GameKind>())
        {
            (int p, int w, int b) = other == kind ? (played, won, best) : RecordOf(me, other);
            if (p > 0)
                all.Add($"{SeasonGame.KeyOf(other)}:{p},{w},{b}");
        }
        me.modData[DataKey] = string.Join(";", all);
    }

    // ------------------------------------------------------------------ leaving
    /// <summary>Everything goes back to how it was.</summary>
    private static void Stop(Table table, bool saysGoodbye = false)
    {
        if (ReferenceEquals(On.Value, table) || On.Value == null)
            On.Value = null;
        SeasonGame game = table.Game;
        game.Clear();
        GameFloor.Leave(game.Me);
        SeasonGame.Stand(game.Me, game.Me.FacingDirection);
        Release(game.Me);
        game.Who.rotation = 0f;
        game.Who.drawOffset = Vector2.Zero;
        Puppet.Let(game.Who);
        if (!ReferenceEquals(Game1.currentLocation, game.Place) || Game1.eventUp || Game1.locationRequest != null)
            table.Camera.Drop();
        else if (game.NeedsCurtain && !game.HasScene)
        {
            // nobody sees how the camera gets there: when the curtain opens it is already over the farmer
            table.Camera.Look(game.Me.getStandingPosition(), atOnce: true);
            table.Camera.Drop();
        }
        else
            Fly(table.Camera);
        ShowHud();
        if (game.HasScene)
            KiteSky.Forget();
        // the star of having played waits until there is a sky to see it in, and until the hands are free
        bool isGift = saysGoodbye && table.Lived && GameKeepsakes.GiveFirst(game.Me, game.Who, game.Kind);
        string star = StarOf(game);
        if (isGift)
            DelayedAction.functionAfterDelay(() =>
            {
                if (Context.IsWorldReady)
                    SkyMoments.Tell(game.Me, game.Who.Name, star);
            }, 3000);
        else if (table.Lived)
            SkyMoments.Tell(game.Me, game.Who.Name, star);
        if (saysGoodbye && !isGift)
            Line(game.Who, game.Me, "bye", 3, 2800);
    }

    /// <summary>The star that a game can be: the wish that they had today, if it was this dance or this boat, or the one of playing.</summary>
    private static string StarOf(SeasonGame game)
    {
        string key = SeasonGame.KeyOf(game.Kind);
        bool isWished = game.Kind is GameKind.Dance or GameKind.Boat && SkyMoments.WishOf(game.Who.Name)?.Key == key && !SkyMoments.IsWishDone(game.Who.Name);
        return isWished ? key : "play";
    }

    // the camera needs a moment more than the game to go back to the farmer
    private static readonly PerScreen<GameCamera?> Flying = new();

    private static void Fly(GameCamera camera)
    {
        camera.GoBack();
        Flying.Value = camera.IsOn ? camera : null;
    }

    private static void TickCamera()
    {
        if (Flying.Value is not { } camera)
            return;
        if (Game1.locationRequest != null || Game1.eventUp || On.Value != null)
            camera.Drop();
        else
            camera.Tick(Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds);
        if (!camera.IsOn)
            Flying.Value = null;
    }

    internal static void Forget()
    {
        if (On.Value is { } table)
            Stop(table);
        Flying.Value?.Drop();
        On.ResetAllScreens();
        Parting.ResetAllScreens();
        KiteSky.Forget();
        Flying.ResetAllScreens();
        HudHidden.ResetAllScreens();
        Waiting.ResetAllScreens();
        Rewarded.ResetAllScreens();
        GameKeepsakes.Forget();
        BoatShare.Forget();
        GameFloor.Forget();
        BoatWater.Forget();
        Puppet.Forget();
        DanceInk.Forget();
        GameBoard.Forget();
        GameInk.Forget();
    }

    private static void HideHud()
    {
        if (!Game1.displayHUD)
            return;
        Game1.displayHUD = false;
        HudHidden.Value = true;
        Waiting.Value.AddRange(Game1.hudMessages);
        Game1.hudMessages.Clear();
    }

    private static void ShowHud()
    {
        if (HudHidden.Value)
            Game1.displayHUD = true;
        HudHidden.Value = false;
        if (Waiting.Value.Count == 0)
            return;
        Game1.hudMessages.InsertRange(0, Waiting.Value);
        Waiting.Value.Clear();
    }

    // ------------------------------------------------------------------ what they say
    private static bool _speaking;

    /// <summary>What has been said already, by kind: they go through all of it before they repeat themselves.</summary>
    private static readonly Dictionary<string, int> Heard = new(StringComparer.Ordinal);

    private static int Another(string kind, int many)
    {
        if (many < 2)
            return 1;
        int heard = Heard.GetValueOrDefault(kind), pick;
        do
            pick = Game1.random.Next(many);
        while ((heard >> pick & 1) != 0);
        heard |= 1 << pick;
        Heard[kind] = heard == (1 << many) - 1 ? 1 << pick : heard;
        return pick + 1;
    }

    private static string Words(NPC who, Farmer me, string kind, int many) =>
        I18n.Get($"game.{kind}.{Another(kind, many)}", new { playerName = me.Name, npcName = who.displayName ?? who.Name });

    /// <summary>One of the things they say, by the start of its key.</summary>
    internal static void Line(NPC who, Farmer me, string kind, int many, int ms) => Speak(who, Words(who, me, kind, many), ms);

    /// <summary>They say this, although they are playing.</summary>
    internal static void Speak(NPC who, string words, int ms)
    {
        _speaking = true;
        try
        {
            ModEntry.ConversationBridge.ShowCompanionBubble(who, words, ms);
        }
        finally
        {
            _speaking = false;
        }
    }

    /// <summary>Whoever is in the middle of a game does not talk about the weather: only what the game says is heard.</summary>
    internal static bool Silences(NPC who)
    {
        if (_speaking || !Puppet.Holds(who.Name))
            return false;
        if (!Bridge.TextAboveHeadPatches.IsApplyingRemoteSpeech)
            return true;
        // what comes from another computer is good, unless the game is here
        foreach (Table? table in On.GetActiveValues().Select(static pair => pair.Value))
        {
            if (table != null && string.Equals(table.Game.Who.Name, who.Name, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>In the middle of a game only whoever plays is heard: the talk of the others would cover the field. And nobody is, from the clouds.</summary>
    internal static bool Hears(NPC speaker) => !Air.Flight.FlightHost.HidesMap
        && (On.Value is not { Stage: >= Stage.Title } table || ReferenceEquals(table.Game.Who, speaker) && (!table.Game.HasScene || table.Game.HeadInScene != null));

    /// <summary>
    /// What the signs of a game cover, for the clouds of the world: the board, the rules while they are there, and what the
    /// game itself shows around somebody.
    /// </summary>
    internal static (Rectangle Board, Rectangle Help, Rectangle Busy) Areas(int viewWidth, int viewHeight, float scale)
    {
        if (On.Value is not { } table || table.Stage < Stage.Count || Game1.game1.takingMapScreenshot)
            return (Rectangle.Empty, Rectangle.Empty, Rectangle.Empty);
        Rectangle Middle(float half, float y, float tall) => new((int)(viewWidth / 2f - half * scale), (int)y, (int)(half * 2f * scale), (int)(tall * scale));
        bool rules = table.Stage == Stage.Count || table.Stage == Stage.Playing && table.Game.Age < 5600;
        Point board = table.Game.BoardSize;
        Rectangle busy = table.Stage == Stage.Playing ? table.Game.Busy : Rectangle.Empty;
        if (!busy.IsEmpty)
            busy.Offset(-Game1.viewport.X, -Game1.viewport.Y);
        return (Middle(board.X, 0f, board.Y), rules ? Middle(GameBoard.HelpHalf, viewHeight - GameBoard.HelpHeight * scale, GameBoard.HelpHeight) : Rectangle.Empty, busy);
    }

    // ------------------------------------------------------------------ the buttons
    /// <summary>A button while somebody plays. True when it was for the game, so the farmer does not use a tool with it.</summary>
    internal static bool Press(SButton button, Vector2 world, out bool keeps)
    {
        keeps = false;
        if (On.Value is not { } table || Game1.activeClickableMenu != null)
            return false;
        SeasonGame game = table.Game;
        bool pointing = DevicePieces.WasMouseVisible;
        if (Is(button, Game1.options.menuButton) || Is(button, Game1.options.cancelButton) && !Is(button, Game1.options.useToolButton) || button is SButton.ControllerB or SButton.ControllerStart or SButton.ControllerBack or SButton.Escape)
        {
            Leave(table);
            return true;
        }
        if (table.Stage == Stage.Result && table.Since > ResultGuardMs && (button is SButton.DPadLeft or SButton.DPadRight or SButton.LeftThumbstickLeft or SButton.LeftThumbstickRight or SButton.Left or SButton.Right || Is(button, Game1.options.moveLeftButton) || Is(button, Game1.options.moveRightButton)))
        {
            table.Choice = 1 - table.Choice;
            SeasonGame.Say("smallSelect");
            return true;
        }
        if (!button.IsUseToolButton() && !button.IsActionButton() && button != SButton.Space && button != SButton.Enter)
            return false;
        if (table.Stage == Stage.Playing)
        {
            if (PhoneScreen.IsTap(button) && game.Age > GameBoard.WayOutMs && GameBoard.WayOutBox.Contains(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true)))
            {
                Leave(table);
                return true;
            }
            game.Press(button, world, pointing);
            keeps = !game.IsFree || PhoneScreen.IsPhone;                           // a button that is held is still held for the game
            return true;
        }
        if (table.Stage == Stage.Result && table.Since > ResultGuardMs)
        {
            if (pointing && button is SButton.MouseLeft or SButton.MouseRight)
            {
                if (ChoiceUnderMouse() is not { } over)
                    return true;
                table.Choice = over;
            }
            table.Again = table.Choice == 0;
            Go(table, Stage.Leaving);
            SeasonGame.Say(table.Again ? "bigSelect" : "bigDeSelect");
        }
        return true;
    }

    private static bool Is(SButton button, InputButton[] ones)
    {
        foreach (InputButton one in ones)
        {
            if (one.ToSButton() == button)
                return true;
        }
        return false;
    }

    private static void Leave(Table table)
    {
        table.Again = false;
        if (table.Stage >= Stage.Leaving)
            return;
        if (table.Stage == Stage.Playing && table.Game.Skips())
            return;
        SeasonGame.Say("bigDeSelect");
        float closed = (float)Math.Clamp(table.Stage switch
        {
            Stage.Closing => table.Since / ClosingMs,
            Stage.Title => 1,
            Stage.Opening => 1 - table.Since / OpeningMs,
            _ => 0
        }, 0, 1);
        if (table.Game.NeedsCurtain && table.Stage > Stage.Title)
        {
            Shut(table, closed);
            return;
        }
        Stop(table, saysGoodbye: table.Stage > Stage.Title);
        if (closed > 0f)
            Part(table.Clouds, closed);
    }

    private static int? ChoiceUnderMouse()
    {
        for (int i = 0; i < 2; i++)
        {
            Rectangle box = GameBoard.ChoiceBox(i);
            box.Inflate(18, 14);
            if (box.Contains(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true)))
                return i;
        }
        return null;
    }

    private static void Hover(Table table)
    {
        if (!DevicePieces.WasMouseVisible || ChoiceUnderMouse() is not { } over || over == table.Choice)
            return;
        table.Choice = over;
        SeasonGame.Say("smallSelect", 1200, 0.6f);
    }

    // ------------------------------------------------------------------ drawing
    /// <summary>What stands among the people of the map.</summary>
    internal static void DrawWorld(SpriteBatch b)
    {
        BoatShare.Draw(b);
        if (On.Value is { } table && table.Stage >= Stage.Title)
            table.Game.DrawWorld(b, Now);
    }

    internal static void DrawAbove(SpriteBatch b)
    {
        if (On.Value is not { Stage: >= Stage.Title, Failed: false } table || table.Game.HasScene && Game1.game1.takingMapScreenshot)
            return;
        try
        {
            table.Game.DrawAbove(b, Now);
        }
        catch (Exception ex) when (table.Game.HasScene)
        {
            // a scene that cannot be painted ends the game once, and not every frame
            table.Failed = true;
            ModEntry.ModMonitor?.Log($"[Games] The scene of '{table.Game.Key}' could not be drawn, so the game ends here: {ex}", LogLevel.Warn);
        }
    }

    /// <summary>The board of the game, or the one that all of them share.</summary>
    private static void Board(SpriteBatch b, Table table, float open, float left, double now)
    {
        if (!table.Game.DrawBoard(b, table.Sky, table.Clouds, open, now - table.MineAt, now))
            GameBoard.Board(b, table.Game, table.Sky, table.Clouds, open, left, now - table.MineAt, now - table.TheirsAt, now);
    }

    internal static void DrawSigns(SpriteBatch b)
    {
        if (Game1.game1.takingMapScreenshot)
            return;
        double now = Now;
        if (On.Value is not { } table)
        {
            if (Parting.Value is { } veil)
                GameBoard.Curtain(b, veil.Clouds, veil.From * (1f - (float)(veil.Since / OpeningMs)), now);
            return;
        }
        SeasonGame game = table.Game;
        float left = game.Length > 0 ? (float)Math.Clamp(1 - game.Age / game.Length, 0, 1) : -1f;
        switch (table.Stage)
        {
            case Stage.Closing:
                GameBoard.Curtain(b, table.Clouds, (float)(table.Since / ClosingMs), now);
                break;
            case Stage.Title:
                game.Sketch(b);
                GameBoard.Curtain(b, table.Clouds, 1f, now);
                GameBoard.Title(b, game, table.Sky, table.Clouds, table.Since, TitleMs - table.Since, now);
                break;
            case Stage.Opening:
                GameBoard.Help(b, game, table.Clouds, (float)(table.Since / 300), now);
                GameBoard.Curtain(b, table.Clouds, 1f - (float)(table.Since / OpeningMs), now);
                break;
            case Stage.Count:
                Board(b, table, table.Count == 3 ? (float)(table.Since / 420) : 1f, left, now);
                GameBoard.Help(b, game, table.Clouds, 1f, now);
                GameBoard.Count(b, table.Count, table.Since, CountMs, table.Clouds, now);
                break;
            case Stage.Playing:
                game.DrawSigns(b, now);
                Board(b, table, game.HasCount ? 1f : (float)Math.Min(1, game.Age / 420), left, now);
                GameBoard.Help(b, game, table.Clouds, 1f - (float)Math.Clamp((game.Age - 5200) / 420, 0, 1), now);
                GameBoard.WayOut(b, (float)Math.Clamp((game.Age - GameBoard.WayOutMs) / 400, 0, 1));
                if (game.HasCount && game.Age < GoMs)
                    GameBoard.Count(b, 0, game.Age, GoMs, table.Clouds, now);
                if (game.ShowsPointer)
                    GameBoard.Pointer(b, DevicePieces.ArrowCursor);
                break;
            case Stage.Finale:
                game.DrawSigns(b, now);
                Board(b, table, 1f, left < 0f ? -1f : 0f, now);
                break;
            case Stage.Shutting:
                GameBoard.Curtain(b, table.Clouds, (float)(table.Since / ClosingMs), now);
                break;
            default:
                float gone = table.Stage == Stage.Leaving ? (float)(table.Since / LeavingMs) : 0f;
                GameBoard.Result(b, game, table.Sky, table.Clouds, table.Title, table.Mark, table.Said, table.Best, table.Stage == Stage.Leaving ? 99999 : table.Since, table.Choice, gone, now);
                GameBoard.Pointer(b, DevicePieces.ArrowCursor);
                break;
        }
    }
}
