using System;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Races;

/// <summary>What is written over a race: the road that one chooses, the place, the lap, the small map and who has arrived.</summary>
internal static class RaceBoard
{
    internal static readonly Color Gold = new(255, 216, 104), Milk = new(255, 248, 232), Alarm = new(255, 150, 118), Edge = new(58, 34, 74);

    /// <summary>For what is written on a white cloud.</summary>
    internal static readonly Color Ember =new(196, 78, 40), Foam = new(226, 234, 250);

    /// <summary>The cloud with the names of whoever has arrived, and the small one with what came out of the last cloud, in painted pixels.</summary>
    private static readonly Point Sheet = new(168, 104), Pocket = new(27, 24);

    private static int Wide => Game1.uiViewport.Width;

    private static int Tall => Game1.uiViewport.Height;

    internal static string TimeOf(float seconds) => string.Create(CultureInfo.InvariantCulture, $"{(int)seconds / 60}:{seconds % 60f:00.00}");

    /// <param name="side">Where <paramref name="x"/> is in the text: 0 is its beginning, 1 its end.</param>
    internal static void Say(SpriteBatch b, string text, float x, float y, float size, Color tone, float seen = 1f, float side = 0.5f, Color? rim = null)
    {
        if (seen < 0.03f)
            return;
        Color edge = rim ?? Edge;
        int wide = DuoInk.Letters(null, text, 0, 0, size, tone, edge);
        if (wide > Wide - 48)
        {
            size *= (Wide - 48f) / wide;
            wide = DuoInk.Letters(null, text, 0, 0, size, tone, edge);
        }
        DuoInk.Letters(b, text, (int)(x - wide * side), (int)y, size, tone * seen, edge * seen);
    }

    /// <summary>The arrow over the kart of the farmer: from so high, all of them look alike.</summary>
    internal static void Arrow(SpriteBatch b, float x, float y, float seen)
    {
        const int dot = 5;
        TouchReins.Middle = new Vector2(x, y + 50f);
        void Row(int wide, int row, Color tone) => b.Draw(Game1.staminaRect, new Rectangle((int)x - wide * dot / 2, (int)y - (row + 1) * dot, wide * dot, dot), tone * seen);
        for (int k = 0; k < 6; k++)
            Row(Math.Min(k * 2 + 1, 9), k, Edge);
        for (int k = 1; k < 5; k++)
            Row(k * 2 - 1, k, Gold);
    }

    internal static void Title(SpriteBatch b, RaceHost.Seat seat, double left, double now)
    {
        float open = (float)Math.Clamp(seat.Since / 320, 0, 1), shut = (float)Math.Clamp(left / 200, 0, 1), swell = GameBoard.Spring(open) * GameBoard.Ease(shut);
        var middle = new Vector2(Wide / 2f, Tall * 0.4f);
        float hop = MathF.Abs(MathF.Sin((float)now * 0.006f)) * 5f, apart = 150f * swell;
        SkyKind sky = SkyDisc.Over(seat.Where);
        CloudMedallion.DrawSmall(b, seat.Me, sky, seat.Clouds, middle - new Vector2(apart, 0f), open, shut, now, hop, 2f);
        if (seat.Mate != null)
            CloudMedallion.DrawSmall(b, seat.Mate, CloudIcons.Happy, sky, seat.Clouds, middle + new Vector2(apart, 0f), open, shut, now, 5f - hop, scale: 2f);
        else
            CloudMedallion.DrawSmall(b, HatCloud.Portrait, null, CloudIcons.Happy, sky, seat.Clouds, middle + new Vector2(apart, 0f), open, shut, now, 5f - hop, scale: 2f);
        CloudSpeech.SheetFor(Sheet, seat.Clouds, 1);            // they are painted now, that nobody is waiting for them
        CloudSpeech.SheetFor(Pocket, seat.Clouds, 1);
        if (open <= 0.3f)
            return;
        Say(b, I18n.Get("air.race.title"), middle.X, Tall * 0.61f + (1f - GameBoard.Ease(open)) * 40f, 2f, Gold, shut);
        Say(b, Cockpit.NameOf(seat.Where.NameOrUniqueName), middle.X, Tall * 0.61f + 116f, 1f, Milk, shut);
    }

    internal static void Draw(SpriteBatch b, RaceHost.Seat seat, double now)
    {
        float seen = 1f - Math.Clamp(seat.Closed * 1.6f, 0f, 1f);
        if (seat.Stage == RaceHost.Stage.Choose)
        {
            Choose(b, seat, seen, now);
            return;
        }
        if (seat.Stage == RaceHost.Stage.Gather && seat.Party is { } party)
        {
            float hop = MathF.Sin((float)now * 0.004f) * 3f;
            Say(b, Cockpit.NameOf(seat.Where.NameOrUniqueName), Wide / 2f, 28f, 1.7f, Gold, seen);
            Say(b, party.IsCaptain ? I18n.Get("air.party.waits", new { ready = party.Ready + 1, many = party.Many + 1 }) : I18n.Get("air.party.soon"), Wide / 2f, Tall - 230f + hop, 1.4f, Gold, seen);
            if (party.IsCaptain)
                Say(b, I18n.Get("air.party.go", new { button = Cockpit.ButtonOf(Game1.options.actionButton) }), Wide / 2f, Tall - 120f, 1f, Milk, seen);
            return;
        }
        if (seat.Race is not { } race)
            return;
        if (seat.Stage is RaceHost.Stage.Count or RaceHost.Stage.Run)
            Run(b, seat, race, seen, now);
        else if (seat.Stage is RaceHost.Stage.Over or RaceHost.Stage.Shutting && race.Me.Done != null)
            Over(b, seat, race, seat.Stage == RaceHost.Stage.Over ? seen * (float)Math.Clamp(seat.Since / 420, 0, 1) : seen, now);
    }

    private static void Choose(SpriteBatch b, RaceHost.Seat seat, float seen, double now)
    {
        Course course = seat.Course;
        float x = Wide / 2f, tiles = MathF.Round(course.Track.Length);
        Say(b, Cockpit.NameOf(seat.Where.NameOrUniqueName), x, 28f, 1.7f, Gold, seen);
        string which = seat.Courses.Count > 1 ? I18n.Get("air.race.course", new { number = seat.Pick + 1, many = seat.Courses.Count }) + "   " : string.Empty;
        Say(b, which + I18n.Get(course.Track.Closed ? "air.race.length" : "air.race.dash", new { tiles, laps = course.Laps }), x, 126f, 0.9f, Milk, seen);
        if (seat.Level == RaceHost.Solo)
        {
            if (course.Record is { Time: > 0f } record)
                Say(b, I18n.Get("air.race.record.lap", new { name = record.Who, time = TimeOf(record.Time) }), x, 184f, 0.9f, Milk, seen);
            if (seat.Best.TryGetValue(course, out LapTape? mine))
                Say(b, I18n.Get("air.race.lap.best", new { time = TimeOf(mine.Time) }), x, 242f, 0.9f, Gold, seen);
        }
        else if (RaceHost.BestOf(seat) is { } best)
        {
            Say(b, I18n.Get("air.race.best", new { time = TimeOf(best) }), x, 184f, 0.9f, Gold, seen);
        }
        Say(b, I18n.Get(seat.Level == RaceHost.Solo ? "air.race.level.solo" : "air.race.level." + seat.Level), x, Tall - 262f + MathF.Sin((float)now * 0.004f) * 3f, 1.5f, Gold, seen);
        TouchReins.DrawPicking(b, seen, seat.Courses.Count > 1);
        Say(b, PhoneScreen.IsPhone ? I18n.Get("touch.pick") : I18n.Get("air.race.pick", new { button = Cockpit.ButtonOf(Game1.options.actionButton) }), x, Tall - 158f, 1f, Milk, seen);
        Say(b, I18n.Get(PhoneScreen.IsPhone ? "touch.hint" : "air.race.keys"), x, Tall - 88f, 1f, Milk, seen);
    }

    private static void Run(SpriteBatch b, RaceHost.Seat seat, Race race, float seen, double now)
    {
        Racer me = race.Me;
        TouchReins.Draw(b, seen, me.Gift != Gift.None ? I18n.Get("touch.use") : null, I18n.Get("touch.quit"), isRace: true);
        if (race.Flat > 0.5f && seat.View.ToScreen(race.Head) is { } head)
            Arrow(b, head.X, head.Y + MathF.Sin((float)now * 0.008f) * 5f, seen * Math.Clamp(race.Flat * 4f - 2f, 0f, 1f));
        bool isAlone = race.Racers.Count == 1;
        if (!isAlone)
        {
            int place = race.PlaceOf(me);
            GameBoard.Number(b, place, new Vector2(98f, 104f), 14f * seen, place == 1 ? Gold : Milk);
            Say(b, "/ " + race.Racers.Count.ToString(CultureInfo.InvariantCulture), 166f, 96f, 1.1f, Milk, seen, 0f);
            Held(b, seat, me, seen, now);
        }
        else
        {
            if (race.Course.Record is { Time: > 0f } record)
                Say(b, I18n.Get("air.race.record.lap", new { name = record.Who, time = TimeOf(record.Time) }), 40f, 26f, 0.8f, Milk, seen, 0f);
            if (seat.Best.TryGetValue(race.Course, out LapTape? mine))
                Say(b, I18n.Get("air.race.lap.best", new { time = TimeOf(mine.Time) }), 40f, 78f, 0.8f, Gold, seen, 0f);
            Vector2? last = null;
            foreach (LapTape ghost in race.Ghosts)
            {
                if (race.GhostOf(ghost) is not { } spot || seat.View.ToScreen(race.SpotOf(spot.At, 1.75f)) is not { Z: > 3f } over)
                    continue;
                // two that go together do not write one over the other
                var sign = new Vector2(over.X, over.Y - 34f);
                if (last is { } other && MathF.Abs(other.X - sign.X) < 260f && MathF.Abs(other.Y - sign.Y) < 40f)
                    sign.Y = other.Y - 40f;
                Say(b, ghost.Who.Length > 0 ? ghost.Who : I18n.Get("air.race.ghost"), sign.X, sign.Y, 0.7f, Milk, seen * 0.85f);
                last = sign;
            }
        }
        float x = Wide / 2f;
        bool isLast = me.Lap >= race.Course.Laps;
        if (race.Course.Track.Closed)
            Say(b, I18n.Get("air.race.lap", new { lap = Math.Min(me.Lap, race.Course.Laps), laps = race.Course.Laps }), x, 22f, 1.1f, Milk, seen);
        Say(b, TimeOf(isAlone ? race.LapTime : race.Time), x, 82f, 0.9f, Gold, seen);
        Map(b, race, seen);
        Said(b, seat, x, 156f, seen);
        if (race.Wrong > 0.9f)
            Say(b, I18n.Get("air.race.wrong"), x, Tall * 0.3f, 1.7f, Alarm, seen);
        else if (isLast && race.Course.Laps > 1 && me.Gone - (me.Lap - 1) * race.Course.Track.Length < 14f)
            Say(b, I18n.Get("air.race.last"), x, Tall * 0.24f, 1.5f, Gold, seen);
        if (seat.Stage == RaceHost.Stage.Count)
            GameBoard.Count(b, 3 - (int)(seat.Since / RaceHost.CountMs), seat.Since % RaceHost.CountMs, RaceHost.CountMs, seat.Clouds, now);
        else if (race.Time < 0.8f)
            GameBoard.Count(b, 0, race.Time * 1000, 800, seat.Clouds, now);
    }

    /// <summary>What the farmer has got from a cloud of the road, on a small cloud, and the button that lets it go.</summary>
    private static void Held(SpriteBatch b, RaceHost.Seat seat, Racer me, float seen, double now)
    {
        if (me.Gift == Gift.None)
            return;
        // it pops when it comes
        float since = (float)Math.Clamp((seat.Clock - seat.SaidAt) / 260, 0, 1), swell = GameBoard.Spring(since);
        var at = new Vector2(122f, 268f);
        GameBoard.Body(b, at, Pocket, seat.Clouds, (int)(now / 190), seen);
        (Texture2D picture, Rectangle source) = Toys.PictureOf(me.Gift);
        float scale = (source.Width <= 16 ? 5f : 4f) * swell;
        b.Draw(picture, at - new Vector2(0f, MathF.Abs(MathF.Sin((float)now * 0.005f)) * 6f), source, Color.White * seen, 0f, new Vector2(source.Width / 2f, source.Height / 2f), scale, SpriteEffects.None, 1f);
        if (!PhoneScreen.IsPhone)
            Say(b, I18n.Get("air.race.use", new { button = Cockpit.ButtonOf(Game1.options.useToolButton) }), 40f, at.Y + 84f, 0.8f, Gold, seen, 0f);
    }

    /// <summary>What has just happened, for a moment.</summary>
    private static void Said(SpriteBatch b, RaceHost.Seat seat, float x, float y, float seen)
    {
        double since = seat.Clock - seat.SaidAt;
        if (seat.Said.Length > 0 && since is >= 0 and < RaceHost.SaidMs)
            Say(b, seat.Said, x, y, 1.2f, Gold, seen * (float)Math.Clamp((RaceHost.SaidMs - since) / 400, 0, 1));
    }

    /// <summary>The road, small, in a corner, with everybody on it.</summary>
    private static void Map(SpriteBatch b, Race race, float seen)
    {
        float side = Math.Clamp(Tall * 0.22f, 150f, 330f);
        const float margin = 44f;
        Vector2 low = new(float.MaxValue), top = new(float.MinValue);
        foreach (Vector2 at in race.Course.Track.Line)
            (low, top) = (Vector2.Min(low, at), Vector2.Max(top, at));
        Vector2 size = top - low;
        float scale = side / MathF.Max(size.X, size.Y);
        Vector2 corner = new(Wide - margin - size.X * scale, Tall - margin - size.Y * scale);
        void Dot(Vector2 at, int wide, Color tone) => b.Draw(Game1.staminaRect, new Rectangle((int)(corner.X + (at.X - low.X) * scale) - wide / 2, (int)(corner.Y + (at.Y - low.Y) * scale) - wide / 2, wide, wide), tone * seen);
        foreach (Vector2 at in race.Course.Track.Line)
            Dot(at, 14, Edge);
        foreach (Vector2 at in race.Course.Track.Line)
            Dot(at, 6, Milk);
        for (int k = race.Order.Count - 1; k >= 0; k--)
        {
            Racer racer = race.Order[k];
            if (ReferenceEquals(racer, race.Me))
                continue;
            Dot(racer.At, 18, Edge);
            Dot(racer.At, 12, Karts.ToneOf(racer.Coat));
        }
        Dot(race.Me.At, 26, Edge);
        Dot(race.Me.At, 20, Milk);
        Dot(race.Me.At, 14, Karts.ToneOf(race.Me.Coat));
    }

    private static void Over(SpriteBatch b, RaceHost.Seat seat, Race race, float seen, double now)
    {
        TouchReins.DrawLeave(b, seen);
        int place = race.PlaceOf(race.Me);
        var middle = new Vector2(Wide / 2f, Tall * 0.52f);
        bool isAlone = race.Racers.Count == 1;
        Say(b, I18n.Get(isAlone ? "air.race.done" : place == 1 ? "air.race.won" : place <= 3 ? "air.race.podium" : "air.race.done"), middle.X, 40f, 2f, Gold, seen);
        GameBoard.Body(b, middle, Sheet, seat.Clouds, (int)(now / 190), seen);
        float step = 58f, y = middle.Y - (isAlone ? race.Laps.Count : race.Order.Count) * step / 2f - 6f;
        for (int k = 0; isAlone && k < race.Laps.Count; k++, y += step)
        {
            // whoever races against the clock sees each of their laps, and which one was the best
            Color tone = race.Laps[k] <= race.Laps.Min() ? Ember : Edge;
            Say(b, race.Course.Track.Closed ? I18n.Get("air.race.lap", new { lap = k + 1, laps = race.Course.Laps }) : race.Me.Name, middle.X - 270f, y, 0.9f, tone, seen, 0f, Foam);
            Say(b, TimeOf(race.Laps[k]), middle.X + 280f, y, 0.9f, tone, seen, 1f, Foam);
        }
        for (int k = 0; !isAlone && k < race.Order.Count; k++, y += step)
        {
            Racer racer = race.Order[k];
            bool isMe = ReferenceEquals(racer, race.Me);
            // whoever is still on the road is about to arrive: what they will take is known by how they go
            float time = racer.Done ?? race.Time + MathF.Max(0f, race.Course.Goal - racer.Gone) / (Racer.Top * 0.82f);
            Color tone = isMe ? Ember : Edge;
            Say(b, (k + 1).ToString(CultureInfo.InvariantCulture), middle.X - 270f, y, 0.9f, tone, seen, 0f, Foam);
            Say(b, racer.Name, middle.X - 214f, y, 0.9f, tone, seen, 0f, Foam);
            Say(b, TimeOf(time), middle.X + 280f, y, 0.9f, tone, seen, 1f, Foam);
        }
        string said = seat.IsRecord && !isAlone ? I18n.Get("air.race.record") : isAlone ? seat.Said : string.Empty;
        if (seat.Gold > 0)
            said += (said.Length > 0 ? "   " : string.Empty) + I18n.Get("air.race.prize", new { gold = seat.Gold });
        if (said.Length > 0)
            Say(b, said, middle.X, Tall - 176f, 1.1f, Gold, seen);
        Say(b, (PhoneScreen.IsPhone && seat.Call == null ? I18n.Get("touch.again") : I18n.Get(seat.Call != null ? "air.party.back" : "air.race.again", new { button = Cockpit.ButtonOf(Game1.options.actionButton), menu = Cockpit.ButtonOf(Game1.options.menuButton) })), middle.X, Tall - 96f, 0.8f, Milk, seen);
    }
}
