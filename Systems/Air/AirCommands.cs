using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Drives;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Air.Ground;
using ValleyBuddies.Systems.Air.World;

namespace ValleyBuddies.Systems.Air;

/// <summary>Console commands to fly without having saved for years.</summary>
internal static class AirCommands
{
    private const string Usage = "Usage: vb_air ready (the hangar, all the planes and two strips) | vb_air try [plane] | vb_air give <plane | all> | vb_air strip [place] [x y] | vb_air post [place] [x y] | vb_air hangar | vb_air chart | vb_air book | vb_air shop | vb_air pass [name] [low | high | pair | heart | visit] (a neighbor flies over) | vb_air race [watch] (karts, wherever you are) | vb_air rings [low | short | grand] [-1 to 2] [watch] (a race in the air, while you fly) | vb_air list | vb_air clear";

    internal static void Register(IModHelper helper, IMonitor monitor) =>
        helper.ConsoleCommands.Add("vb_air", "The valley from the air (testing). " + Usage, (_, args) => Run(args, monitor));

    private static void Run(string[] args, IMonitor monitor)
    {
        void Say(string text) => monitor.Log(text, LogLevel.Info);
        if (!Context.IsWorldReady || args.Length == 0)
        {
            Say(Usage);
            return;
        }
        Farmer me = Game1.player;
        switch (args[0])
        {
            case "ready":
                Raise(Say);
                Give(me, "all", Say);
                Fleet.Choose(me, Fleet.All[0].Id);
                foreach (string place in new[] { "Town", "Beach" })
                {
                    if (Strips.At(place) == null)
                        Build(new[] { "strip", place }, Say);
                }
                break;
            case "try":
                Try(args.Length > 1 ? args[1] : null, Say);
                break;
            case "give" when args.Length > 1:
                Give(me, args[1], Say);
                break;
            case "strip" or "post":
                Build(args, Say);
                break;
            case "hangar":
                Raise(Say);
                break;
            case "chart":
                if (AirPort.Here(me.currentLocation) is { IsReady: true } here)
                    SkyChart.Open(here);
                else
                    Say("There is nowhere here for a plane to stand. Try 'vb_air strip' or 'vb_air hangar' first.");
                break;
            case "book":
                PlaneBook.Open(null);
                break;
            case "shop":
                if (!Workbench.Open())
                    Say("There is nothing to work on. Try 'vb_air give stork' or 'vb_air kart' first.");
                break;
            case "pass":
                string? kind = args.Skip(1).FirstOrDefault(static each => each is "low" or "high" or "pair" or "heart" or "visit");
                Say(Overhead.Come(args.Skip(1).FirstOrDefault(each => each != kind), kind) ? "Look up." : "Nobody can fly over this place now: it has to be outdoors, by day and without rain, and you have to know somebody who is at home.");
                break;
            case "race":
                Races.RaceHost.DrivesItself = args.Length > 1 && args[1] == "watch";
                if (!Races.RaceHost.Start())
                    Say("A race has to start outdoors, on foot and with nothing else going on.");
                break;
            case "rings":
                if (!FlightHost.Race(args.Length > 1 ? args[1] : RingCourse.Short, args.Length > 2 && int.TryParse(args[2], out int level) ? level : 0))
                {
                    Say("That race cannot begin now. You have to be in the air, and to know the places around.");
                    break;
                }
                Rally.DrivesItself = args.Contains("watch");
                break;
            case "kart":
                OwnKart.Keep(me, OwnKart.Of(me) ?? new Cart(OwnKart.Fresh, 0));
                Say(Parking.Whistle() ? "Here it comes." : "The kart is yours, but it cannot come here now.");
                break;
            case "garage":
                RaiseGarage(Say);
                break;
            case "list":
                Say("Planes: " + string.Join(", ", Fleet.OwnedBy(me).Select(static each => each.Plane.Id)) + ". Strips: " + string.Join(", ", Strips.Built().Select(static each => $"{each.Place} {each.Corner.X} {each.Corner.Y}")) + ". Hangar: " + (Hangar.Home()?.Place ?? "none") + ".");
                break;
            case "clear":
                Fleet.Clear(me);
                OwnKart.Clear(me);
                foreach (string place in Strips.Built().Select(static each => each.Place).ToArray())
                    Strips.Remove(place);
                Strips.Raise();
                Say("No planes and no strips. A hangar is taken down by Robin, like any other building.");
                break;
            default:
                Say(Usage);
                break;
        }
    }

    private static void Give(Farmer me, string which, Action<string> say)
    {
        foreach (Plane plane in Fleet.All)
        {
            if (which != "all" && plane.Id != which)
                continue;
            if (!Fleet.Has(me, plane.Id))
                Fleet.Keep(me, plane, plane.Fresh);
            Fleet.Choose(me, plane.Id);
            say($"The {plane.Id} is in the hangar.");
        }
    }

    /// <summary>A flight from wherever there is room, in a plane that is only lent.</summary>
    private static void Try(string? which, Action<string> say)
    {
        GameLocation place = Game1.currentLocation;
        Strip? from = AirPort.Here(place);
        if (from is not { IsReady: true })
        {
            if (!place.IsOutdoors || Archipelago.Now.Of(place.NameOrUniqueName) is not { } haven || Scout.Look(place, haven.Shown, 1) is not { Count: > 0 } spots)
            {
                say("A plane cannot leave from here. Try outdoors.");
                return;
            }
            from = new Strip(place.NameOrUniqueName, spots[0]);
        }
        Plane plane = which != null ? Fleet.Of(which) : Fleet.Current(Game1.player)?.Plane ?? Fleet.All[0];
        Paint paint = Fleet.Current(Game1.player) is { } own && own.Plane.Id == plane.Id ? own.Paint : plane.Fresh;
        say(FlightHost.Start(from, plane, paint) ? "The curtain closes. Fly!" : "It is not a good moment to fly.");
    }

    private static void Build(string[] args, Action<string> say)
    {
        if (!Context.IsMainPlayer)
        {
            say("Only whoever keeps the farm can do this.");
            return;
        }
        string name = args.Length > 1 ? args[1] : Game1.currentLocation.NameOrUniqueName;
        if (Archipelago.Now.Of(name) is not { } haven || Atlas.Today(haven.Plot.Name) is not { } place)
        {
            say($"'{name}' is not in the sky.");
            return;
        }
        bool isPost = args[0] == "post";
        Point? corner = args.Length > 3 && int.TryParse(args[2], out int x) && int.TryParse(args[3], out int y) ? new Point(x, y) : null;
        List<Point> spots = corner == null ? Scout.Look(place, haven.Shown, isPost: isPost) : new List<Point>();
        if (corner == null && spots.Count == 0 && !isPost)
        {
            isPost = true;
            spots = Scout.Look(place, haven.Shown, isPost: true);
        }
        if (corner == null && spots.Count == 0)
        {
            say($"There is no good spot in {haven.Plot.Name}.");
            return;
        }
        Strips.Order(haven.Plot.Name, corner ?? spots[0], days: 0, isPost);
        Strips.Raise();
        say($"A {(isPost ? "post" : "strip")} in {haven.Plot.Name}, at {corner ?? spots[0]}." + (spots.Count > 1 ? " Other spots: " + string.Join(", ", spots.Skip(1).Select(static each => $"{each.X} {each.Y}")) : string.Empty));
    }

    /// <summary>The hangar in the first place of the farm where it fits.</summary>
    private static void Raise(Action<string> say)
    {
        if (!Context.IsMainPlayer || Hangar.Home() != null)
        {
            say(Hangar.Home() is { } home ? $"There is one already, in {home.Place}, at {home.Corner}." : "Only whoever keeps the farm can do this.");
            return;
        }
        if (PutUp(Hangar.BuildingId, Fieldworks.HangarCols, Fieldworks.HangarRows, say) is { } at)
            say($"The hangar is at {at}, with its small door at {Hangar.Home()?.Steps}.");
    }

    private static void RaiseGarage(Action<string> say)
    {
        if (!Context.IsMainPlayer || Garage.Home() != null)
            say("There is one already, or this is not your farm.");
        else if (PutUp(Garage.BuildingId, Fieldworks.GarageCols, Fieldworks.GarageRows, say) is { } at)
            say($"The garage is at {at}.");
        Garage.Look();
    }

    /// <summary>A building in the nearest place of the farm where it fits, already finished.</summary>
    private static Point? PutUp(string id, int wide, int tall, Action<string> say)
    {
        GameLocation farm = Game1.getFarm();
        int cols = farm.Map.Layers[0].LayerWidth, rows = farm.Map.Layers[0].LayerHeight;
        Point? best = null;
        float least = float.MaxValue;
        for (int y = 3; y < rows - tall - 6; y++)
        {
            for (int x = 3; x < cols - wide - 3; x++)
            {
                float away = Vector2.Distance(new Vector2(x + 5f, y + 4f), Game1.player.currentLocation == farm ? Game1.player.Tile : new Vector2(cols, rows) / 2f);
                if (away < least && away > 4f && Fits(farm, x, y, wide, tall))
                    (best, least) = (new Point(x, y), away);
            }
        }
        if (best is not { } at)
        {
            say("There is no room for it. Clear some land first.");
            return null;
        }
        if (!farm.buildStructure(id, at.ToVector2(), Game1.player, out Building? built, magicalConstruction: true, skipSafetyChecks: true) || built == null)
        {
            say("It could not be built.");
            return null;
        }
        built.daysOfConstructionLeft.Value = 0;
        built.load();
        return at;
    }

    private static bool Fits(GameLocation farm, int x, int y, int wide, int tall)
    {
        for (int j = 0; j < tall + 4; j++)
        {
            for (int i = 0; i < wide; i++)
            {
                var tile = new Vector2(x + i, y + j);
                if (!farm.isBuildable(tile) || farm.IsTileOccupiedBy(tile))
                    return false;
            }
        }
        return true;
    }
}
