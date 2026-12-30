using System;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Air.Races;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>What is written over a race in the air: the place, the ring, the time, to where the next one is, and who has arrived.</summary>
internal static class RallyBoard
{
    private static int Wide => Game1.uiViewport.Width;

    private static int Tall => Game1.uiViewport.Height;

    /// <summary>The cloud with the names of whoever has arrived, for as many of them as there are, in painted pixels.</summary>
    private static Point SheetFor(int many) => new(164, 22 + many * 14);

    public static void Draw(SpriteBatch b, Trip trip, Rally rally, FlightView view, CloudMood clouds, float seen, string again, double now)
    {
        if (seen <= 0f)
            return;
        if (rally.Now == Rally.Stage.Over)
        {
            Over(b, trip, rally, clouds, seen * Math.Clamp(rally.Since * 2.4f, 0f, 1f) * Math.Clamp((Rally.BoardTime - rally.Since) * 2f, 0f, 1f), again, now);
            return;
        }
        float x = Wide / 2f;
        Map(b, rally, seen);
        if (rally.Now == Rally.Stage.Line)
        {
            RaceBoard.Say(b, rally.To != null ? I18n.Get("air.dare.title", new { place = Cockpit.NameOf(rally.To) }) : I18n.Get("air.rally.course." + rally.Course.Kind), x, 40f, 1.7f, RaceBoard.Gold, seen);
            bool waits = rally.Friend != 0 && rally.IsInPlace;
            RaceBoard.Say(b, I18n.Get(waits ? "air.dare.line" : "air.rally.how"), x, 144f, 0.9f, RaceBoard.Milk, seen);
            return;
        }
        if (rally.All.Count > 1)
        {
            int place = rally.PlaceOf(rally.Me);
            GameBoard.Number(b, place, new Vector2(98f, 104f), 14f * seen, place == 1 ? RaceBoard.Gold : RaceBoard.Milk);
            RaceBoard.Say(b, "/ " + rally.All.Count.ToString(CultureInfo.InvariantCulture), 166f, 96f, 1.1f, RaceBoard.Milk, seen, 0f);
        }
        else if (rally.Best is { } best)
        {
            RaceBoard.Say(b, I18n.Get("air.race.best", new { time = RaceBoard.TimeOf(best.Time) }), 40f, 26f, 0.8f, RaceBoard.Gold, seen, 0f);
        }
        RaceBoard.Say(b, I18n.Get("air.rally.ring", new { ring = Math.Min(rally.Me.Next + 1, rally.Course.Total), rings = rally.Course.Total }), x, 22f, 1.1f, RaceBoard.Milk, seen);
        RaceBoard.Say(b, RaceBoard.TimeOf(rally.Time), x, 82f, 0.9f, RaceBoard.Gold, seen);
        if (rally.FriendHasLeft)
            RaceBoard.Say(b, I18n.Get("air.dare.left"), x, 132f, 0.8f, RaceBoard.Milk, seen);
        if (rally.Told < 1.1f && (rally.Missed || rally.Row >= 3))
        {
            float gone = Math.Clamp((1.1f - rally.Told) * 3f, 0f, 1f), rise = rally.Told * 26f;
            RaceBoard.Say(b, rally.Missed ? I18n.Get("air.rally.missed") : I18n.Get("air.rally.row", new { rings = rally.Row }), x, Tall * 0.24f - rise, 1.3f, rally.Missed ? RaceBoard.Alarm : RaceBoard.Gold, seen * gone);
        }
        if (rally.Now == Rally.Stage.Count)
        {
            double since = rally.Since * 1000;
            GameBoard.Count(b, Math.Max(1, 3 - (int)(since / RaceTune.TwoBeats)), since % RaceTune.TwoBeats, RaceTune.TwoBeats, clouds, now);
            return;
        }
        if (rally.Time < 0.8f)
            GameBoard.Count(b, 0, rally.Time * 1000, 800, clouds, now);
        Guide(b, trip, rally, view, seen, now);
    }

    /// <summary>When the next ring is out of sight, an arrow at the edge of the picture tells where it is.</summary>
    private static void Guide(SpriteBatch b, Trip trip, Rally rally, FlightView view, float seen, double now)
    {
        if (rally.Me.Next >= rally.Course.Total)
            return;
        Vector3 at = rally.Course.At(rally.Me.Next).At, off = at - trip.Plane.At;
        float side = MathHelper.WrapAngle(MathF.Atan2(off.X, -off.Y) - trip.Plane.Heading);
        if (MathF.Abs(side) < 1.2f && view.ToScreen(at) is { } spot && spot.X > 40f && spot.X < Wide - 40f && spot.Y > 40f && spot.Y < Tall - 40f)
            return;
        // to the side comes first: whoever has it behind has to turn, however high it is
        float climb = MathF.Atan2(off.Z, MathF.Sqrt(off.X * off.X + off.Y * off.Y));
        var way = new Vector2(MathF.Sin(MathHelper.Clamp(side, -1.57f, 1.57f)), -MathF.Sin(climb) * (MathF.Abs(side) > 1.2f ? 0.3f : 1f));
        way = way.LengthSquared() < 0.001f ? Vector2.UnitX : Vector2.Normalize(way);
        Vector2 middle = new(Wide / 2f, Tall / 2f), edge = middle + way * new Vector2(Wide * 0.4f, Tall * 0.36f);
        float beat = MathF.Sin((float)now * 0.008f) * 8f;
        for (int k = 0; k < 4; k++)
        {
            Vector2 dot = GameBoard.Snap(edge + way * (k * 26f + beat));
            CloudBits.Draw(b, CloudBit.Dot, dot, RaceBoard.Edge * seen, 8.5f - k * 1.4f);
            CloudBits.Draw(b, CloudBit.Dot, dot, RaceBoard.Gold * seen, 6f - k * 1.1f);
        }
    }

    /// <summary>The way, small, in a corner, with everybody on it.</summary>
    private static void Map(SpriteBatch b, Rally rally, float seen)
    {
        RingCourse course = rally.Course;
        float side = Math.Clamp(Tall * 0.2f, 140f, 300f);
        const float margin = 44f;
        Vector2 low = new(course.Start.X, course.Start.Y), top = low;
        foreach (Ring ring in course.Rings)
            (low, top) = (Vector2.Min(low, new Vector2(ring.At.X, ring.At.Y)), Vector2.Max(top, new Vector2(ring.At.X, ring.At.Y)));
        float scale = side / MathF.Max(1f, MathF.Max(top.X - low.X, top.Y - low.Y));
        Vector2 corner = new(Wide - margin - (top.X - low.X) * scale, margin);
        void Dot(Vector3 at, int wide, Color tone)
        {
            // whoever goes a little out of the map stays at its edge
            Vector2 spot = Vector2.Clamp(new Vector2(at.X, at.Y), low - new Vector2(12f / scale), top + new Vector2(12f / scale));
            b.Draw(Game1.staminaRect, new Rectangle((int)(corner.X + (spot.X - low.X) * scale) - wide / 2, (int)(corner.Y + (spot.Y - low.Y) * scale) - wide / 2, wide, wide), tone * seen);
        }
        for (int k = 0; k < course.Rings.Count; k++)
        {
            Ring ring = course.Rings[k], next = course.Rings[course.IsLoop ? (k + 1) % course.Rings.Count : Math.Min(k + 1, course.Rings.Count - 1)];
            for (int n = 1; n < 6; n++)
                Dot(Vector3.Lerp(ring.At, next.At, n / 6f), 6, RaceBoard.Milk * 0.7f);
        }
        for (int k = 0; k < course.Rings.Count; k++)
        {
            bool isNext = rally.Me.Next < course.Total && ReferenceEquals(course.At(rally.Me.Next), course.Rings[k]);
            Dot(course.Rings[k].At, isNext ? 20 : 14, RaceBoard.Edge);
            Dot(course.Rings[k].At, isNext ? 14 : 8, isNext || course.Rings[k].IsGold ? RaceBoard.Gold : RaceBoard.Milk);
        }
        foreach (Pilot pilot in rally.All)
        {
            if (ReferenceEquals(pilot, rally.Me) || pilot.Friend != 0)
                continue;
            Dot(pilot.At, 18, RaceBoard.Edge);
            Dot(pilot.At, 12, RaceBoard.Alarm);
        }
        Dot(rally.Me.At, 26, RaceBoard.Edge);
        Dot(rally.Me.At, 20, RaceBoard.Milk);
        Dot(rally.Me.At, 12, new Color(86, 150, 236));
    }

    private static void Over(SpriteBatch b, Trip trip, Rally rally, CloudMood clouds, float seen, string again, double now)
    {
        if (seen <= 0.02f)
            return;
        int place = rally.PlaceOf(rally.Me);
        bool isAlone = rally.All.Count == 1, isDuel = !rally.Course.IsLoop;
        float x = Wide / 2f;
        RaceBoard.Say(b, I18n.Get(isAlone ? "air.race.done" : isDuel ? place == 1 ? "air.dare.victory" : "air.dare.defeat" : place == 1 ? "air.race.won" : place <= 3 ? "air.race.podium" : "air.race.done"), x, 28f, 1.8f, RaceBoard.Gold, seen);
        const float step = 58f;
        Point sheet = SheetFor(rally.Order.Count);
        float middle = 144f + sheet.Y * CloudSheet.Pixel / 2f, y = middle - rally.Order.Count * step / 2f - 4f;
        GameBoard.Body(b, new Vector2(x, middle), sheet, clouds, (int)(now / 190), seen);
        for (int k = 0; k < rally.Order.Count; k++, y += step)
        {
            Pilot pilot = rally.Order[k];
            bool isMe = ReferenceEquals(pilot, rally.Me), isGone = pilot.Friend != 0 && rally.FriendHasLeft && pilot.Done == null;
            // whoever is still on the way is about to arrive: what they will take is known by how they go
            float time = pilot.Done ?? rally.Time + MathF.Max(0f, rally.Course.Length - pilot.Gone) / (trip.Plane.Plane.Pace * MathF.Max(0.9f, pilot.Pace));
            Color tone = isMe ? RaceBoard.Ember : RaceBoard.Edge;
            RaceBoard.Say(b, (k + 1).ToString(CultureInfo.InvariantCulture), x - 270f, y, 0.9f, tone, seen, 0f, RaceBoard.Foam);
            RaceBoard.Say(b, pilot.Name, x - 214f, y, 0.9f, tone, seen, 0f, RaceBoard.Foam);
            RaceBoard.Say(b, isGone ? "-" : RaceBoard.TimeOf(time), x + 280f, y, 0.9f, tone, seen, 1f, RaceBoard.Foam);
        }
        string said = string.Empty;
        if (rally.IsRecord)
            said = I18n.Get("air.race.record");
        else if (isDuel && rally.All.Find(static each => each.Who != null)?.Who is { } rival && Rally.DuelsWith(trip.Me, rival.Name) is var (won, lost))
            said = I18n.Get("air.dare.score", new { won, lost });
        if (rally.Gold > 0)
            said += (said.Length > 0 ? "   " : string.Empty) + I18n.Get("air.race.prize", new { gold = rally.Gold });
        float under = middle + sheet.Y * CloudSheet.Pixel / 2f + 26f;
        if (said.Length > 0)
        {
            RaceBoard.Say(b, said, x, under, 1f, RaceBoard.Gold, seen);
            under += 58f;
        }
        RaceBoard.Say(b, I18n.Get("air.rally.rings", new { rings = rally.Crossed, all = rally.Course.Total }), x, under, 0.8f, RaceBoard.Milk, seen);
        if (!rally.FriendHasLeft)
            RaceBoard.Say(b, again.Length == 0 ? I18n.Get("touch.again") : I18n.Get(isDuel ? "air.dare.again" : "air.rally.again", new { button = again }), x, Tall - 96f, 0.9f, RaceBoard.Milk, seen);
    }
}
