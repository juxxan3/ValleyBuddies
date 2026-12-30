using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Buildings;
using ValleyBuddies.Systems.Childhood;

namespace ValleyBuddies.Systems.GrownChildren.Storefront;

/// <summary>What a customer is doing.</summary>
internal enum ShopStep { Comes, Enters, Looks, GoesToPay, Pays, GoesToSit, Sits, Leaves, GoesHome, Moves, Works }

/// <summary>A part of a visit: where, until when, and over which squares. The time is in minutes since midnight.</summary>
internal sealed record ShopLeg(string Place, ShopStep Step, float From, float To, Point[] Way, int Facing)
{
    internal (Vector2 At, int Facing) Where(float now) => SchoolLeg.Along(Way, now - From, Facing);
}

/// <summary>The ways of the customers: over the farm to the shop, along the shelf, to the counter, to the table and back.</summary>
internal static class ShopWalk
{
    internal static readonly Point Entry = new(7, 12), Behind = new(11, 6);

    /// <summary>In front of the jars.</summary>
    internal static readonly Point Workshop = new(16, 9);
    private const float Paying = 7f, Sitting = 55f;

    /// <summary>The square in front of a place of the shelf, of the counter and behind the table.</summary>
    private static Point LookSpot(int turn) => new(3 + turn * 2 % 5, 5);

    private static Point PaySpot(int turn) => new(10 + turn % 2, 8);

    internal static Point SeatSpot(int seat) => new(2 + seat, 8);

    /// <summary>The whole visit, from the gate of the farm and back to it.</summary>
    internal static List<ShopLeg> For(Visit visit, int turn, Building house, GameLocation place, GameLocation inside, Point[]? road)
    {
        var day = new List<ShopLeg>();
        Point look = LookSpot(turn), pay = PaySpot(turn), last = pay;
        string room = inside.NameOrUniqueName;
        float clock = visit.At;
        if (visit.Errand == Errand.Works)
        {
            // first the jars and then a barrel, and out before the shop closes
            float part = Math.Clamp((ShopWeek.Closes - 25 - clock) / 3f, 8f, 35f);
            Point from = Entry;
            foreach (Point spot in new[] { Workshop, new Point(17, 9), new Point(16 + turn % 2, 5) })
            {
                Walk(from == Entry ? ShopStep.Enters : ShopStep.Moves, Way(inside, from, spot));
                Wait(ShopStep.Works, clock + part, spot, 0);
                from = spot;
            }
            Walk(ShopStep.Leaves, Way(inside, from, Entry));
            return day;
        }
        Point[] toShelf = Way(inside, Entry, look), toPay = Way(inside, look, pay);
        if (road is { Length: > 1 })
            day.Add(new ShopLeg(place.NameOrUniqueName, ShopStep.Comes, clock - Minutes(road), clock, road, 0));
        Walk(ShopStep.Enters, toShelf);
        float pays = Math.Max(clock + 4f + Minutes(toPay), visit.At + visit.Pays);
        Wait(ShopStep.Looks, pays - Minutes(toPay), look, 0);
        if (visit.Item != Visit.Nothing || visit.Errand != Errand.Buys)
        {
            Walk(ShopStep.GoesToPay, toPay);
            Wait(ShopStep.Pays, clock + Paying, pay, 0);
        }
        else
        {
            last = look;
        }
        if (visit.Seat >= 0)
        {
            Point seat = SeatSpot(visit.Seat);
            Walk(ShopStep.GoesToSit, Way(inside, last, seat));
            Wait(ShopStep.Sits, clock + Sitting, seat, 2);
            last = seat;
        }
        Walk(ShopStep.Leaves, Way(inside, last, Entry));
        if (road is { Length: > 1 })
        {
            Point[] back = road.Reverse().ToArray();
            day.Add(new ShopLeg(place.NameOrUniqueName, ShopStep.GoesHome, clock, clock + Minutes(back), back, 2));
        }
        return day;

        void Walk(ShopStep step, Point[] way)
        {
            day.Add(new ShopLeg(room, step, clock, clock + Minutes(way), way, 2));
            clock += Minutes(way);
        }

        void Wait(ShopStep step, float until, Point at, int facing)
        {
            day.Add(new ShopLeg(room, step, clock, Math.Max(clock, until), new[] { at }, facing));
            clock = Math.Max(clock, until);
        }
    }

    private static float Minutes(Point[] way) => (way.Length - 1) / SchoolLeg.Pace;

    internal static Point[] Way(GameLocation inside, Point from, Point to) => SchoolWay.Through(inside, from, to, 600) ?? new[] { to };

    /// <summary>From the gate of the farm to the door of the shop. On other maps nobody is seen on the way.</summary>
    internal static Point[]? Road(GameLocation place, Building house)
    {
        Point door = ShopHouse.Step(house);
        Warp? gate = place is not Farm ? null : place.warps.Where(static warp => warp.TargetName == "BusStop").OrderBy(warp => Math.Abs(warp.X - door.X) + Math.Abs(warp.Y - door.Y)).FirstOrDefault();
        return gate == null ? null : SchoolWay.Through(place, new Point(gate.X, gate.Y), door);
    }
}
