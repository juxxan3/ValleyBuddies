using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Tools;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.HatFriend.Feasts;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend;

/// <summary>
/// The cloud with the straw hat knocks on the door one morning and asks whether she can stay. Whoever says yes has her on the farm:
/// she flies around, does silly things, says something kind now and then and listens when it has been a bad day. She lives on the
/// screen of each player, and all that is saved is what she remembers.
/// </summary>
internal static partial class HatFriendModule
{
    private const float Reach = 3.6f;
    private const double GapMs = 34000;                 // between two things that she says without being asked

    private enum Where { Nowhere, Door, Farm, Out, Along }

    private sealed class Here
    {
        public HatHome Home = new();
        public int Date = -1;

        /// <summary>Her own time, that stops when the game does.</summary>
        public double Clock;
        public HatBody? Body;
        public GameLocation? Place;
        public Where Role;
        public readonly HatShow Show = new();
        public string Doing = string.Empty;
        public bool CanMuse, Follows;

        /// <summary>When she last waved at somebody who was passing by.</summary>
        public double WavedAt = -90000;
        public double SpokeAt = -60000, MuseAt = 9000, HoverFrom = -1;
        public readonly HashSet<string> Done = new(StringComparer.Ordinal);

        /// <summary>The parties that were only to be seen, with an order. They are never saved.</summary>
        public readonly HashSet<string> Tried = new(StringComparer.Ordinal);
        public readonly Queue<string> Lately = new();

        /// <summary>How many times she has done each thing today, how many of her silly things those are, and when the last one was.</summary>
        public readonly Dictionary<string, int> Times = new(StringComparer.Ordinal);
        public int Tricks;
        public double TrickAt = -60000;

        /// <summary>What she has turned into, while somebody can guess it.</summary>
        public string? Guess;
        public string? Answer;
        public bool IsArriving, IsWaiting;

        // what the player is doing, or not doing
        public Vector2 Spot;
        public double StillFrom, LeftAt;
        public bool WasAway;
        public DateTime LastRun = DateTime.MaxValue;
        public int PausedFor;

        // where she goes today
        public string? OutPlace;
        public bool IsPartyDay, IsYourDay;
        public int OutFrom, OutUntil;

        /// <summary>Around what she flies at this time of the day, when she does not look for the player.</summary>
        public Vector2? Corner;
        public int CornerPart = -1;
        public string? CornerPlace;

        /// <summary>Somebody has told her at the door that they want no company.</summary>
        public bool IsUnwanted;

        /// <summary>What there is to celebrate on the other side of the screen.</summary>
        public RealDay Real = new();
    }

    private static readonly PerScreen<Here> Screens = new(static () => new Here());

    internal static bool IsOn => TogetherOptions.Current.CloudCompany != TogetherOptions.CloudOff;

    /// <summary>She has knocked on the door, or she is in the middle of a talk: nothing else begins until the farmer has answered.</summary>
    internal static bool HasTheFloor => Screens.Value.Doing is "door" or "talk" or "guess" or "feast";

    /// <summary>For the tests: what she is doing now.</summary>
    internal static string Doing => $"{Screens.Value.Role}:{Screens.Value.Doing}";

    private static Vector2 Feet(Character who) => who.Position + new Vector2(32f, 52f);

    private static float Any(float from, float to) => from + (float)Game1.random.NextDouble() * (to - from);

    // ------------------------------------------------------------------ day by day
    internal static void Initialize(IModHelper helper, IMonitor monitor)
    {
        HatWords.Mods = helper.ModRegistry.GetAll().Count();
        RealDays.Initialize(helper);
        helper.Events.Player.InventoryChanged += static (_, e) =>
        {
            if (Context.IsWorldReady && IsOn)
                Parts.Do("HatFriend", static change => Got(change), e);
        };
        helper.ConsoleCommands.Add("vb_hatcloud", "Tells the cloud with the hat what to do: vb_hatcloud <what>.", (_, args) =>
        {
            if (Context.IsWorldReady)
                monitor.Log(Order(args), LogLevel.Info);
        });
    }

    internal static void Forget()
    {
        Screens.ResetAllScreens();
        GoodDays.Forget();
        HatShapes.Forget();
        Heads.Forget();
    }

    internal static void NewDay()
    {
        Here here = Screens.Value;
        Drop(here);
        HatHome home = HatHome.Read(Game1.player);
        bool isYours = PlayerBirthdayService.Instance.IsPlayerBirthdayToday(Game1.player);
        here = Screens.Value = new Here { Home = home, Date = HatHome.Today, IsYourDay = isYours, IsPartyDay = isYours || Utility.isFestivalDay() };
        GoodDays.NewDay();
        PlanToday(here);
    }

    internal static void EndDay()
    {
        Here here = Screens.Value;
        if (here.Date < 0)
            return;
        Farmer me = Game1.player;
        if (Game1.timeOfDay >= 2600 || me.stamina <= 0f || me.passedOut || me.health <= 0)
            here.Home.HardOn = HatHome.Today;
        else if (Game1.timeOfDay >= 2430)
            here.Home.LateOn = HatHome.Today;
        if (here.Home.AskedOn >= 0 || here.Home.Lives || here.Home.Tries > 0)
            here.Home.Write(me);
        Drop(here);
    }

    /// <summary>On some days she goes for a walk, somewhere in the valley and for a few hours.</summary>
    private static void PlanToday(Here here)
    {
        HatHome home = here.Home;
        if (!home.Lives && home.AskedOn < 0 || home.Since == HatHome.Today || Utility.isFestivalDay() || Game1.isLightning)
            return;
        var dice = new Random((int)(Game1.uniqueIDForThisGame % 1000003) + HatHome.Today * 7919 + (int)(Game1.player.UniqueMultiplayerID % 9973));
        if (dice.Next(100) >= (home.Lives ? 42 : 25))
            return;
        string[] places = { "Town", "Town", "Town", "Beach", "Forest", "Mountain" };
        here.OutPlace = places[dice.Next(places.Length)];
        here.OutFrom = 900 + dice.Next(5) * 100;
        here.OutUntil = here.OutFrom + 300 + dice.Next(3) * 100;
    }

    private static bool IsOutNow(Here here) => here.OutPlace != null && Game1.timeOfDay >= here.OutFrom && Game1.timeOfDay < here.OutUntil;

    private static Where RoleIn(Here here, GameLocation place)
    {
        HatHome home = here.Home;
        bool isHome = place is Farm || ReferenceEquals(place, Utility.getHomeOfFarmer(Game1.player));
        if (here.IsArriving && isHome)
            return Where.Door;
        if (!home.Lives)
        {
            if (home.AskedOn < 0)
                return isHome && HatHome.Today >= 1 && Game1.timeOfDay < 1200 && !here.Done.Contains("door") && !Mishaps.MishapModule.IsOn ? Where.Door : Where.Nowhere;
            if (isHome && Game1.timeOfDay < 2400 && ComesForToday(here))
                return Where.Door;
            return IsOutNow(here) && place.Name == here.OutPlace ? Where.Out : Where.Nowhere;
        }
        if (home.AloneOn == HatHome.Today)
            return Where.Nowhere;
        if (here.Follows)
            return Where.Along;
        // she said that she would come tonight, and whoever is already at home hears her at the door
        if (isHome && place is not Farm && KeepsHerWord(here))
            return Where.Door;
        if (IsOutNow(here))
            return place.Name == here.OutPlace ? Where.Out : Where.Nowhere;
        return place is Farm ? Where.Farm : Where.Nowhere;
    }

    // ------------------------------------------------------------------ every moment
    internal static void Tick(uint ticks)
    {
        Here here = Screens.Value;
        GameLocation? place = Game1.currentLocation;
        if (!IsOn || place == null || Game1.player == null)
        {
            Drop(here);
            return;
        }
        if (here.Date != HatHome.Today)
        {
            NewDay();
            here = Screens.Value;
        }
        if (Context.ScreenId == 0)
            HatWords.Watch(Game1.player);
        here.Body?.Breathe(Game1.currentGameTime);
        here.Real.Friend?.Breathe(Game1.currentGameTime);
        if (Game1.eventUp || GameHost.IsOn || Keepsakes.PhotoStudio.Busy)
        {
            Drop(here);
            here.Place = null;
            return;
        }
        if (Game1.paused || Moment.IsChangingPlace || Game1.activeClickableMenu != null && !Game1.IsMultiplayer)
            return;

        // whoever leaves the game open for a while finds out that she noticed
        DateTime now = DateTime.UtcNow;
        if (here.LastRun < now)
        {
            int minutes = (int)(now - here.LastRun).TotalMinutes;
            if (minutes >= 3)
                here.PausedFor = minutes;
        }
        here.LastRun = now;
        here.Clock += Math.Min(100d, Game1.currentGameTime.ElapsedGameTime.TotalMilliseconds);
        if (ticks % 30 == 0)
        {
            GoodDays.Watch();
            WatchPlayer(here);
        }
        TickReal(here);
        // in the middle of a talk she does not go anywhere
        if (!ReferenceEquals(here.Place, place) || here.Doing is not ("talk" or "guess" or "feast") && RoleIn(here, place) != here.Role)
            Enter(here, place, RoleIn(here, place));
        if (here.Body is not { } one)
            return;
        if (here.Show.IsOver)
            Next(here);
        else if (ticks % 60 == 0 && here.Role is Where.Along or Where.Farm && here.CanMuse && (place is Farm || KeepsHerWord(here) && ReferenceEquals(place, Utility.getHomeOfFarmer(Game1.player))) && News(here) is { } news)
            Begin(here, "feast", news);
        here.Show.Tick(here.Clock);
        if (here.Body == null)
            return;
        one.Settle();
        StepBack(one);
        if (ticks % 20 == 0)
            Remark(here, one);
    }

    private static void WatchPlayer(Here here)
    {
        Farmer me = Game1.player;
        if (me.Position == here.Spot && !me.UsingTool)
            return;
        if (here.WasAway)
            here.Done.Add("back?");
        (here.Spot, here.StillFrom, here.WasAway) = (me.Position, here.Clock, false);
    }

    /// <summary>In front of the farmer she turns see-through, so that she is never in the way.</summary>
    private static void StepBack(HatBody one)
    {
        Rectangle me = new((int)Game1.player.Position.X + 14, (int)Game1.player.Position.Y - 46, 36, 96), her = one.Area;
        her.Inflate(-20, -12);
        bool isOver = one.Ground.Y >= Game1.player.Position.Y + 20f && her.Intersects(me);
        one.Strength += Math.Clamp((isOver ? 0.42f : 1f) - one.Strength, -0.06f, 0.06f);
    }

    private static void Drop(Here here)
    {
        here.Show.Stop();
        here.Body = null;
        (here.CanMuse, here.Guess, here.IsWaiting, here.Doing, here.Role) = (false, null, false, string.Empty, Where.Nowhere);
    }

    private static void Enter(Here here, GameLocation place, Where role)
    {
        bool isSame = ReferenceEquals(here.Place, place) && here.Body != null;
        if (here.Role == Where.Farm && !isSame)
            here.LeftAt = here.Clock;
        if (!isSame)
            Drop(here);
        Where before = here.Role;
        (here.Place, here.Role) = (place, role);
        if (role == Where.Nowhere)
        {
            if (!isSame)
                return;
            here.Role = Where.Nowhere;
            Begin(here, "goes", GoAway(here, before == Where.Farm && IsOutNow(here) ? "leave" : null));
            return;
        }
        if (!isSame)
        {
            here.Body = new HatBody(place, FirstSpot(here, place, role), here.Home.ShownName);
            Dress(here);
        }
        switch (role)
        {
            case Where.Door:
                Begin(here, "door", place is Farm ? ArriveOutside(here) : ArriveInside(here));
                break;
            case Where.Along:
                Begin(here, "along", GoAlong(here));
                break;
            case Where.Out:
                Begin(here, "out", ShowUp(here));
                break;
            default:
                Begin(here, "home", ComeOut(here));
                break;
        }
    }

    private static void Begin(Here here, string what, IEnumerator show)
    {
        here.Doing = what;
        here.CanMuse = false;
        here.Guess = null;
        if (here.Body is { } one)
            Tidy(here, one);
        here.Show.Start(show);
    }

    /// <summary>Whatever she had in her hands is put away.</summary>
    private static void Tidy(Here here, HatBody one)
    {
        one.Look.Calm();
        (one.IsAsleep, one.IsRaining, one.IsMirrored, one.IsHidden, one.IsRoof, one.Turn, one.Press, one.HatAway, one.HatTurn, one.Butterfly, one.Gift) = (false, false, false, false, false, 0f, Vector2.One, null, 0f, null, null);
        one.HasSuitcase = one.IsSuitcaseOpen = false;
        Dress(here);
    }

    /// <summary>A flower in spring, a leaf in fall, a scarf when it is cold, and the hat that somebody gave her.</summary>
    private static void Dress(Here here)
    {
        if (here.Body is not { } one)
            return;
        HatLook look = one.Look;
        GameLocation place = one.currentLocation;
        bool isCold = place.IsOutdoors && (place.GetSeason() == Season.Winter || place.IsSnowingHere());
        look.HasScarf = isCold;
        look.Hat = here.Real.What == Feast.Halloween ? "(H)48" : here.Home.Hat.Length > 0 ? here.Home.Hat : here.Real.What == Feast.Christmas ? "(H)25"
            : here.IsPartyDay || here.Real.What is Feast.NewYear or Feast.Birthday ? "party" : place.IsOutdoors && place.IsSnowingHere() ? "straw_snow" : HatArt.Straw;
        look.Pin = place.GetSeason() switch { Season.Spring => "flower", Season.Fall => "leaf", _ => null };
    }

    // ------------------------------------------------------------------ where she can be
    private static bool IsOnMap(GameLocation place, Vector2 at) => at.X > 40f && at.Y > 40f && at.X < place.Map.DisplayWidth - 40f && at.Y < place.Map.DisplayHeight - 20f;

    private static Vector2 Inside(GameLocation place, Vector2 at) =>
        new(Math.Clamp(at.X, 70f, Math.Max(71f, place.Map.DisplayWidth - 70f)), Math.Clamp(at.Y, 90f, Math.Max(91f, place.Map.DisplayHeight - 30f)));

    private static Vector2 GroundOf(Point tile) => new(tile.X * 64f + 32f, tile.Y * 64f + 52f);

    private static bool IsSeen(Vector2 ground, int margin = -40) => Utility.isOnScreen(ground, margin);

    /// <summary>All of her, and not under the tools or the clock.</summary>
    private static bool IsWellSeen(Vector2 ground) => IsSeen(ground, -84) && ground.Y < Game1.viewport.Y + Game1.viewport.Height - 128f && IsSeen(ground - new Vector2(0f, 190f), -10);

    /// <summary>A free square around a point, as far from it as asked for, and better one where she can be seen well.</summary>
    private static Vector2 SpotNear(GameLocation place, Vector2 center, float least, float most, bool isSeen = true)
    {
        Vector2 best = Inside(place, center + new Vector2(Any(-1f, 1f) < 0f ? -least : least, 0f) * 64f);
        int bestIs = -1;
        for (int i = 0; i < 40; i++)
        {
            // whoever finds nothing near looks a little farther away
            float way = Any(0f, MathF.Tau), far = (Any(least, most) + (i > 24 ? 2f : 0f)) * 64f;
            Vector2 at = center + new Vector2(MathF.Cos(way), MathF.Sin(way) * 0.75f) * far;
            var tile = new Point((int)(at.X / 64f), (int)(at.Y / 64f));
            if (!IsOnMap(place, at) || !KidPuppet.IsFree(place, tile))
                continue;
            Vector2 ground = GroundOf(tile);
            int how = (!isSeen || IsWellSeen(ground) ? 2 : 0) + (IsCovered(place, tile) || IsInFrontOfYou(ground) ? 0 : 1);
            if (how <= bestIs)
                continue;
            (best, bestIs) = (ground, how);
            if (how == 3)
                break;
        }
        return best;
    }

    private static bool IsInFrontOfYou(Vector2 ground) => ground - Feet(Game1.player) is { Y: > 12f and < 170f } aside && Math.Abs(aside.X) < 100f;

    /// <summary>Under a tree, in tall grass or behind a building nobody would see her.</summary>
    private static bool IsCovered(GameLocation place, Point tile)
    {
        if (place.terrainFeatures.TryGetValue(new Vector2(tile.X, tile.Y), out var here) && here is not (StardewValley.TerrainFeatures.HoeDirt or StardewValley.TerrainFeatures.Flooring))
            return true;
        for (int y = 1; y <= 5; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                if (!place.terrainFeatures.TryGetValue(new Vector2(tile.X + x, tile.Y + y), out var thing))
                    continue;
                if (thing is StardewValley.TerrainFeatures.Tree { growthStage.Value: >= 5, stump.Value: false } || thing is StardewValley.TerrainFeatures.FruitTree { growthStage.Value: >= 4 } || y == 1 && x == 0 && thing is StardewValley.TerrainFeatures.Grass)
                    return true;
            }
        }
        // in a room she needs some space around her: neither against the wall nor behind a bed
        if (!place.IsOutdoors)
        {
            var room = new Rectangle(tile.X * 64 - 40, tile.Y * 64 - 8, 144, 136);
            if (!KidPuppet.IsFree(place, new Point(tile.X - 1, tile.Y)) || !KidPuppet.IsFree(place, new Point(tile.X + 1, tile.Y)) || place.furniture.Any(thing => !thing.isPassable() && thing.boundingBox.Value.Intersects(room)))
                return true;
        }
        foreach (Building building in place.buildings)
        {
            if (tile.X >= building.tileX.Value - 1 && tile.X <= building.tileX.Value + building.tilesWide.Value && tile.Y < building.tileY.Value && tile.Y > building.tileY.Value - 4)
                return true;
        }
        return place.isTileOnMap(tile.X, tile.Y) && (place.hasTileAt(tile.X, tile.Y, "Front") || place.hasTileAt(tile.X, tile.Y, "AlwaysFront") || place.hasTileAt(tile.X, tile.Y - 1, "AlwaysFront"));
    }

    /// <summary>The house of whoever plays here, and how high its roof is.</summary>
    private static (Vector2 Ground, float Height)? RoofOf(GameLocation place)
    {
        if (place is not Farm farm)
            return null;
        GameLocation home = Utility.getHomeOfFarmer(Game1.player);
        Building? house = home is Cabin ? farm.buildings.FirstOrDefault(each => ReferenceEquals(each.GetIndoors(), home)) : farm.GetMainFarmHouse();
        if (house == null)
            return null;
        // on the highest point of the front: each of the houses has it somewhere else
        float bottom = (house.tileY.Value + house.tilesHigh.Value) * 64f, tall = house.getSourceRect().Height * 4f;
        float along = home is Cabin ? 0.5f : Game1.MasterPlayer.HouseUpgradeLevel == 0 ? 0.608f : 0.538f;
        return (new Vector2((house.tileX.Value + house.tilesWide.Value * along) * 64f, bottom + 18f), Math.Clamp(tall * (home is Cabin ? 0.68f : 0.725f), 180f, 440f));
    }

    private static Vector2 FirstSpot(Here here, GameLocation place, Where role)
    {
        Farmer me = Game1.player;
        switch (role)
        {
            case Where.Door:
                Point door = place is Farm farm ? DoorOutside(farm) : (Utility.getHomeOfFarmer(me)).getEntryLocation();
                return GroundOf(door);
            case Where.Along:
                return SpotNear(place, Feet(me), 1.6f, 3f);
            case Where.Out:
                return here.Corner is { } known && here.CornerPlace == place.NameOrUniqueName ? known : SpotNear(place, Feet(me), 5f, 9f);
            default:
                return RoofOf(place)?.Ground ?? SpotNear(place, Feet(me), 5f, 9f);
        }
    }

    // ------------------------------------------------------------------ her own corners
    /// <summary>How far from the middle of her corner she gets, in tiles.</summary>
    private const float CornerWide = 4.6f;

    /// <summary>
    /// What she does happens around here. When the player asked her to come along, around them; otherwise in the part of the farm where
    /// she is at this time of the day: in front of the house in the morning and in the evening, and in between next to some other building.
    /// </summary>
    private static Vector2 Middle(Here here)
    {
        if (here.Role is not (Where.Farm or Where.Out) || here.Body is not { } one)
            return Feet(Game1.player);
        GameLocation place = one.currentLocation;
        int part = here.Role == Where.Out ? 9 : Game1.timeOfDay switch { < 1000 => 0, < 1400 => 1, < 1800 => 2, _ => 3 };
        if (here.Corner is { } known && here.CornerPart == part && here.CornerPlace == place.NameOrUniqueName)
            return known;
        (here.CornerPart, here.CornerPlace) = (part, place.NameOrUniqueName);
        here.Corner = part == 9 ? one.Ground : CornerOf(place, part);
        return here.Corner.Value;
    }

    private static Vector2 CornerOf(GameLocation place, int part)
    {
        Vector2 home = place is Farm farm ? GroundOf(DoorOutside(farm)) + new Vector2(0f, 96f) : Feet(Game1.player);
        if (part is not (1 or 2))
            return home;
        List<Building> others = place.buildings.Where(static each => each.daysOfConstructionLeft.Value <= 0 && each.tilesWide.Value > 1 && each.GetIndoors() is not (FarmHouse or Cabin)).ToList();
        if (others.Count == 0)
            return home;
        Building chosen = others[new Random(HatHome.Today * 31 + part * 7 + (int)(Game1.player.UniqueMultiplayerID % 9973)).Next(others.Count)];
        return new Vector2((chosen.tileX.Value + chosen.tilesWide.Value / 2f) * 64f, (chosen.tileY.Value + chosen.tilesHigh.Value + 1.6f) * 64f);
    }

    /// <summary>A free spot for her next idea: as far from the player as asked for, or somewhere in her corner, wherever they are.</summary>
    private static Vector2 SpotFor(Here here, float least, float most)
    {
        GameLocation place = here.Body!.currentLocation;
        return here.Role is not (Where.Farm or Where.Out) ? SpotNear(place, Feet(Game1.player), least, most) : SpotNear(place, Middle(here), 0.5f, CornerWide, isSeen: false);
    }

    /// <summary>Whether somebody would see what she does.</summary>
    private static bool HasAudience(HatBody one) => IsSeen(one.Ground - new Vector2(0f, one.Height + 40f), 24);

    private static string GreetingMark(Here here) => "greets." + here.OutPlace;

    private static bool MayGreet(Here here, HatBody one) => here.Role == Where.Out && !here.Done.Contains(GreetingMark(here)) && Moment.IsFree && Vector2.Distance(one.Ground, Feet(Game1.player)) < 470f;

    /// <summary>She is not in the game any more, until somebody calls her back from the options.</summary>
    private static void Leave(Here here)
    {
        (here.Home.AskedOn, here.Home.Tries) = (-1, 0);
        here.Home.Write(Game1.player);
        TogetherOptions.Current.CloudCompany = TogetherOptions.CloudOff;
        TogetherOptions.Save();
        Drop(here);
    }

    private static Point DoorOutside(Farm farm)
    {
        GameLocation home = Utility.getHomeOfFarmer(Game1.player);
        return home is Cabin && farm.buildings.FirstOrDefault(each => ReferenceEquals(each.GetIndoors(), home)) is { } cabin ? cabin.getPointForHumanDoor() + new Point(0, 1) : farm.GetMainFarmHouseEntry();
    }

    // ------------------------------------------------------------------ talking by herself
    private static bool IsBusy(Farmer me) =>
        me.CurrentTool is FishingRod { isFishing: true } or FishingRod { isReeling: true } or FishingRod { isCasting: true } || me.isEating || me.IsSitting() && Game1.activeClickableMenu != null;

    private static bool HasEnemies(GameLocation place) => place.characters.Any(static who => who.IsMonster && Vector2.Distance(who.Position, Game1.player.Position) < 640f);

    private static bool MaySpeak(Here here, double gap = GapMs) =>
        here.Clock - here.SpokeAt >= gap * TalkAmount.GapFactor && Moment.IsFree && here.Body is { IsTalking: false } one && Utility.isOnScreen(one.Ground - new Vector2(0f, one.Height), 30)
        && !IsBusy(Game1.player) && TalkAmount.IsCalm(one.currentLocation) && !HasEnemies(one.currentLocation);

    /// <returns>How long it takes to read it.</returns>
    private static double Speak(Here here, string words)
    {
        if (here.Body is not { } one)
            return 0;
        int lasts = HatWords.TimeFor(words);
        one.Say(words, lasts);
        one.TalksUntil = here.Clock + Math.Min(3400, words.Length * 40);
        here.SpokeAt = here.Clock;
        return lasts;
    }

    private static double SpeakOf(Here here, string group, object? tokens = null) => Speak(here, I18n.Get(HatWords.Pick(here.Home, group), tokens));

    /// <summary>A line that goes with what she is doing, if it is a good moment for it.</summary>
    private static double Tell(Here here, string group, object? tokens = null) => MaySpeak(here) ? SpeakOf(here, group, tokens) : 1200;

    /// <summary>What she says out of nowhere: first what this moment asks for, and then whatever comes to her mind.</summary>
    private static void Remark(Here here, HatBody one)
    {
        if (Tickled(here, one))
            return;
        if (!here.CanMuse || !MaySpeak(here, 22000))
            return;
        if (OfThisMoment(here) is { } words)
        {
            Speak(here, words);
            return;
        }
        if (here.Clock < here.MuseAt || !MaySpeak(here))
            return;
        here.MuseAt = here.Clock + Any(80000f, 150000f) * TalkAmount.GapFactor * (TogetherOptions.Current.Chatter == TogetherOptions.TalkLots ? 0.6 : 1.0);
        if (here.Role == Where.Along && WhereWeAre(here) is { } line)
            Speak(here, line);
        else
            Speak(here, HatWords.Muse(here.Home, one.currentLocation.IsOutdoors));
        one.LookAt(Feet(Game1.player) - new Vector2(0f, 60f));
    }

    /// <summary>The pointer stays on her for a while.</summary>
    private static bool Tickled(Here here, HatBody one)
    {
        bool isOver = !one.IsHidden && !one.IsAsleep && DevicePieces.WasMouseVisible && Moment.IsFree
            && one.Area.Contains(Game1.getMouseX(ui_scale: false) + Game1.viewport.X, Game1.getMouseY(ui_scale: false) + Game1.viewport.Y);
        if (!isOver)
        {
            here.HoverFrom = -1;
            return false;
        }
        if (here.HoverFrom < 0)
            here.HoverFrom = here.Clock;
        if (here.Clock - here.HoverFrom < 3000 || !here.CanMuse || !MaySpeak(here, 12000) || !HatWords.IsNew("cursor" + HatHome.Today / 3))
            return false;
        one.Look.Wear("tight", "laugh");
        Speak(here, I18n.Get("hatcloud.wall.cursor"));
        return true;
    }

    private static string? OfThisMoment(Here here)
    {
        Farmer me = Game1.player;
        if (here.PausedFor > 0)
        {
            int minutes = here.PausedFor;
            here.PausedFor = 0;
            return I18n.Get("hatcloud.wall.pause", new { minutes });
        }
        if (here.Done.Remove("back?"))
            return I18n.Get("hatcloud.wall.idle.back");
        if (!here.WasAway && here.Clock - here.StillFrom > 105000 && !here.Done.Contains("idle" + Game1.timeOfDay / 600))
        {
            here.WasAway = true;
            here.Done.Add("idle" + Game1.timeOfDay / 600);
            return I18n.Get("hatcloud.wall.idle");
        }
        string? group = me.health < me.maxHealth * 0.35f ? "hurt" : me.stamina < me.MaxStamina * 0.14f ? "tired" : Game1.timeOfDay >= 2400 ? "late"
            : Game1.timeOfDay is >= 1900 and < 2200 && HatHome.Today > 2 && !GoodDays.HasTalkedToday ? "lonely" : null;
        if (group != null && here.Done.Add(group))
            return I18n.Get(HatWords.Pick(here.Home, group));
        if (!here.Done.Contains("cheer") && here.Place is { } place && place.terrainFeatures.Values.Any(thing => thing is StardewValley.TerrainFeatures.Tree { falling.Value: true } tree && Vector2.Distance(tree.Tile * 64f, me.Position) < 500f))
            here.Done.Add("cheer?");
        foreach (string news in new[] { "cheer", "trash", "harvest" })
        {
            if (here.Done.Remove(news + "?") && here.Done.Add(news))
                return I18n.Get(HatWords.Pick(here.Home, news));
        }
        return null;
    }

    /// <summary>Something has just gone into the bag.</summary>
    private static void Got(InventoryChangedEventArgs e)
    {
        Here here = Screens.Value;
        string? what = GoodDays.Got(e) switch { "trash" => "trash", GoodDays.Crop => "harvest", _ => null };
        if (what != null && !here.Done.Contains(what))
            here.Done.Add(what + "?");
    }

    /// <summary>The first time that they are together in a place on a day.</summary>
    private static string? WhereWeAre(Here here)
    {
        string? group = here.Place switch
        {
            MineShaft => "mine",
            { Name: "Mine" or "SkullCave" } => "mine",
            { Name: "Beach" or "IslandSouth" or "BeachNightMarket" } => "beach",
            { Name: "Forest" or "Woods" } => "forest",
            { Name: "Mountain" or "Railroad" } => "mountain",
            { Name: "Desert" } => "desert",
            { Name: "Town" } => "town",
            _ => null
        };
        return group != null && here.Done.Add("with." + group) ? I18n.Get(HatWords.Pick(here.Home, "with." + group)) : null;
    }

    // ------------------------------------------------------------------ drawing
    internal static void Draw(SpriteBatch b)
    {
        Here here = Screens.Value;
        if (here.Body is { } one && ReferenceEquals(one.currentLocation, Game1.currentLocation))
            one.Draw(b, here.Clock);
        DrawDays(b, here);
    }

    internal static void DrawAbove(SpriteBatch b)
    {
        Here here = Screens.Value;
        if (here.Body is { } one && ReferenceEquals(one.currentLocation, Game1.currentLocation))
            one.DrawAbove(b, here.Clock);
        DrawDaysAbove(b, here);
    }

    /// <summary>What floats around her is only seen here: the other players do not see her.</summary>
    private static void Scatter(GameLocation place, Action things)
    {
        List<TemporaryAnimatedSprite>? before = LittleThings.Stage;
        var mine = new List<TemporaryAnimatedSprite>();
        LittleThings.Stage = mine;
        try
        {
            things();
        }
        finally
        {
            LittleThings.Stage = before;
        }
        foreach (TemporaryAnimatedSprite one in mine)
            place.temporarySprites.Add(one);
    }

    private static void Sound(string cue, HatBody one, float loud = 1f)
    {
        float far = Vector2.Distance(one.Ground, Feet(Game1.player));
        if (far < 1100f)
            LiveSound.Once(cue, Math.Clamp(loud * (1f - far / 1300f), 0f, 1f), 1200);
    }
}
