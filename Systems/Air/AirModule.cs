using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Drives;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Air.Ground;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Air;

/// <summary>The door to the valley from the air: what the rest of the mod has to know of the planes, the strips and the flights.</summary>
internal static class AirModule
{
    internal static void Initialize(IModHelper helper, IMonitor monitor)
    {
        Strips.Initialize(helper);
        Hangar.Initialize(helper);
        HangarRoom.Initialize(helper);
        Garage.Initialize(helper);
        Relay.Initialize();
        RallyDesk.Initialize();
        Races.Party.Initialize();
        AirCommands.Register(helper, monitor);
        helper.Events.GameLoop.UpdateTicking += static (_, _) =>
        {
            if (Context.IsWorldReady && ModEntry.Config.EnableMod)
                Strips.StepAside();
        };
    }

    internal static void NewDay()
    {
        Berths.TakeHome(Game1.player);
        FlightHost.NewDay();
        RaceHost.NewDay();
        DriveHost.NewDay();
        Parking.NewDay();
        Hangar.NewDay();
        Garage.NewDay();
        Strips.Raise();
    }

    internal static void Tick(uint tick)
    {
        FlightHost.Tick();
        RaceHost.Tick();
        DriveHost.Tick();
        Parking.Tick();
        Overhead.Tick(tick);
        if (tick % 10 == 0 && Game1.currentLocation is { } place)
            AirPort.Shine(place);
        if (tick % 30 != 0)
            return;
        Strips.Raise();
        HangarRoom.Tick();
        Garage.Look();
    }

    /// <summary>Over the map and over the signs of the game.</summary>
    internal static void DrawSigns(SpriteBatch b)
    {
        HangarRoom.DrawSigns(b);
        Overhead.DrawSigns(b);
        FlightHost.DrawSigns(b);
    }

    /// <summary>Among the people of the map.</summary>
    internal static void Draw(SpriteBatch b, GameLocation place)
    {
        Overhead.DrawShade(b);
        AirPort.Draw(b, place);
        Parking.Draw(b, place);
        HangarRoom.Draw(b, place);
    }

    /// <summary>Over the roofs and the trees.</summary>
    internal static void DrawAbove(SpriteBatch b) => Overhead.DrawAbove(b);

    internal static void Forget()
    {
        Overhead.Forget();
        RaceHost.Forget();
        DriveHost.Forget();
        Parking.Forget();
        Garage.Forget();
        FlightHost.Forget();
        Relay.Forget();
        Owners.Forget();
        HangarRoom.Forget();
        AirPort.Forget();
        Strips.Forget();
        Archipelago.Forget();
        Fieldworks.Forget();
        HatCloud.Forget();
    }
}
