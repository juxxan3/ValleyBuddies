using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Ground;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// The signs of a flight, all of them made of cloud: which way each place is, the hour, the wind that is left, whoever goes along
/// and what they say, and the name of the place that is underneath.
/// </summary>
internal sealed class Cockpit
{
    private static readonly Color Gold = new(255, 216, 104), Edge = new(58, 34, 74), Red = new(226, 74, 66);

    private static int Wide => Game1.uiViewport.Width;

    private static int Tall => Game1.uiViewport.Height;

    /// <summary>How much of the sky, to each side, there is in the ribbon.</summary>
    private const float Arc = 1.35f;

    private readonly Dictionary<string, (string Name, float Width)> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(Haven Haven, float At, float Away, int Rank)> _seen = new();
    private readonly Dictionary<(string, int), CloudText> _fits = new();
    private float _wind = 0.6f, _near, _call, _race;
    private Strip? _strip;
    private NPC? _caller;

    private CloudText Fit(string text, int widest)
    {
        if (_fits.TryGetValue((text, widest), out CloudText? known))
            return known;
        if (_fits.Count > 40)
            _fits.Clear();
        return _fits[(text, widest)] = CloudText.Fit(Game1.smallFont, text, widest);
    }

    /// <summary>What the game calls a place.</summary>
    public static string NameOf(string place)
    {
        if (string.Equals(place, "Farm", StringComparison.OrdinalIgnoreCase))
            return I18n.Get("air.place.farm", new { farmName = Game1.player.farmName.Value });
        GameLocation? where = Atlas.Today(place) ?? Game1.getLocationFromName(place);
        string? name = where?.GetDisplayName();
        return string.IsNullOrWhiteSpace(name) || name.StartsWith("(no translation", StringComparison.Ordinal) ? I18n.Get("air.place.unnamed") : name;
    }

    private (string Name, float Width) Name(string place)
    {
        if (_names.TryGetValue(place, out var known))
            return known;
        string name = NameOf(place);
        return _names[place] = (name, Game1.smallFont.MeasureString(name).X);
    }

    // ------------------------------------------------------------------ behind the curtain
    /// <summary>With the curtain closed: who is going, and in what.</summary>
    public void Title(SpriteBatch b, Trip trip, CloudMood clouds, double since, double left, double now)
    {
        float open = (float)Math.Clamp(since / 320, 0, 1), shut = (float)Math.Clamp(left / 200, 0, 1), swell = GameBoard.Spring(open) * GameBoard.Ease(shut);
        string name = I18n.Get("air.plane." + trip.Plane.Plane.Id);
        float larger = DuoInk.Fitting(name, 2.1f, Math.Min(Wide - 60, 1100), 200);
        int wide = DuoInk.Letters(null, name, 0, 0, larger, Gold, Edge), high = DuoInk.LettersHeight(name, larger);
        if (open > 0.3f && shut > 0.5f)
            DuoInk.Letters(b, name, (Wide - wide) / 2, (int)(Tall * 0.66f - high / 2f + (1f - GameBoard.Ease(open)) * 40f), larger, Gold, Edge, (int)Math.Max(1, (since - 90) / 26));
        float hop = MathF.Abs(MathF.Sin((float)now * 0.006f)) * 5f, apart = 340f * swell;
        var middle = new Vector2(Wide / 2f, Tall * 0.4f);
        SkyKind sky = SkyDisc.Over(trip.Me.currentLocation);
        CloudMedallion.DrawSmall(b, trip.Me, sky, clouds, middle - new Vector2(apart, 0f), open, shut, now, hop, 2f);
        Mate(b, trip, CloudIcons.Happy, sky, clouds, middle + new Vector2(apart, 0f), open, shut, now, 5f - hop);
        Texture2D plane = AirPort.Resting(trip.Plane.Plane, trip.Paint, (int)Season.Summer);
        float sway = MathF.Sin((float)now * 0.0024f);
        // the large clouds of the signs are painted here, where nobody is waiting for them
        CloudSpeech.SheetFor(RibbonSheet, clouds, 1);
        foreach (Hint[] row in Keys())
            CloudSpeech.SheetFor(SheetOf(row), clouds, 1);
        b.Draw(plane, GameBoard.Snap(middle + new Vector2(sway * 6f, MathF.Cos((float)now * 0.0031f) * 10f + (1f - shut) * -120f)), null, Color.White * shut, sway * 0.05f, AirPort.RestingHeart, 4f * Math.Max(0.01f, swell), SpriteEffects.None, 1f);
    }

    private static void Mate(SpriteBatch b, Trip trip, int face, SkyKind sky, CloudMood clouds, Vector2 at, float open, float strength, double now, float hop)
    {
        if (trip.Mate != null)
            CloudMedallion.DrawSmall(b, trip.Mate, face, sky, clouds, at, open, strength, now, hop, scale: 2f);
        else
            CloudMedallion.DrawSmall(b, HatCloud.Portrait, null, face, sky, clouds, at, open, strength, now, hop, scale: 2f);
    }

    // ------------------------------------------------------------------ in the air
    /// <param name="open">How much of the signs there is: from 0 to 1 while they come and go.</param>
    /// <param name="near">Where one could land now.</param>
    /// <param name="hints">How strongly the keys are told, from 0 to 1.</param>
    public void Draw(SpriteBatch b, Trip trip, Chatter chatter, Strip? near, float open, float hints, float dt, double now)
    {
        SkyKind sky = SkyDisc.Over(Atlas.Today(trip.Under?.Plot.Name ?? trip.From.Place) ?? trip.Me.currentLocation);
        CloudMood clouds = SkyDisc.CloudsOf(sky);
        float down = (1f - GameBoard.Ease(open)) * 150f;
        // in a race nobody looks at where the places are: those signs go up and leave room for the other ones
        _race = Math.Clamp(_race + (trip.Rally != null ? dt : -dt) * 2.6f, 0f, 1f);
        if (open > 0f)
        {
            if (_race < 1f)
            {
                float up = MathF.Max(down, GameBoard.Ease(_race) * 190f);
                Ribbon(b, trip, clouds, up, now);
                Clock(b, clouds, up, now);
            }
            Wind(b, trip, down, dt, now);
        }
        Company(b, trip, chatter, sky, clouds, down, now);
        Call(b, trip, sky, clouds, dt, now);
        if (trip.Rally == null)
            Banner(b, trip, clouds, open, now);
        Landing(b, trip, near, open, dt, now);
        if (hints > 0f)
            Hints(b, clouds, hints * open * (1f - _near), now);         // to land only one key matters
    }

    /// <summary>Half of the ribbon with the winds, and the cloud that it is made of.</summary>
    private static float RibbonHalf => Math.Clamp(Wide * 0.21f, 210f, 400f);
    private static Point RibbonSheet => new((int)(RibbonHalf / 2f) + 6, 9);

    /// <summary>A ribbon of cloud with the way to each place.</summary>
    private void Ribbon(SpriteBatch b, Trip trip, CloudMood clouds, float down, double now)
    {
        float half = RibbonHalf, y = 44f - down;
        CloudInk ink = CloudMoods.Ink(clouds);
        GameBoard.Body(b, new Vector2(Wide / 2f, y), RibbonSheet, clouds, (int)(now / 240));
        float heading = trip.Plane.Heading;
        // the marks, and a letter for each of the four winds
        for (int k = 0; k < 24; k++)
        {
            float off = MathHelper.WrapAngle(k * MathHelper.TwoPi / 24f - heading);
            if (MathF.Abs(off) > Arc)
                continue;
            float x = Wide / 2f + off / Arc * half, seen = Math.Clamp((Arc - MathF.Abs(off)) * 5f, 0f, 1f);
            if (k % 6 == 0)
            {
                CloudText letter = Fit(I18n.Get("air.wind." + "nesw"[k / 6]), 60);
                letter.Draw(b, GameBoard.Snap(new Vector2(x, y - 1f)), ink.Text * seen);
            }
            else
            {
                int tall = k % 3 == 0 ? 12 : 8;
                b.Draw(Game1.staminaRect, new Rectangle((int)x - 2, (int)y - tall / 2, 4, tall), ink.Deep * (seen * 0.8f));
            }
        }
        for (int k = 0; k < 4; k++)
            b.Draw(Game1.staminaRect, new Rectangle(Wide / 2 - 8 + k * 2, (int)y - 34 + k * 4, 16 - k * 4, 4), Red);

        // where to go first, then where there is a strip, then whatever is near
        _seen.Clear();
        var me = new Vector2(trip.Plane.At.X, trip.Plane.At.Y);
        foreach (Haven haven in trip.Sky.All)
        {
            if (!haven.Known || haven.Failed)
                continue;
            float away = haven.Plot.Away(me.X, me.Y);
            bool isGoal = string.Equals(trip.Goal, haven.Plot.Name, StringComparison.OrdinalIgnoreCase);
            Strip? strip = Strips.At(haven.Plot.Name);
            if (ReferenceEquals(haven, trip.Under) && !isGoal || away > (strip != null || isGoal ? 2000f : 260f))
                continue;
            Vector2 to = (strip is { IsReady: true } ? new Vector2(haven.Plot.X, haven.Plot.Y) + strip.Stand : haven.Plot.Middle) - me;
            float off = MathHelper.WrapAngle(MathF.Atan2(to.X, -to.Y) - heading);
            if (MathF.Abs(off) > Arc)
            {
                if (!isGoal)
                    continue;
                off = MathF.Sign(off) * Arc;
            }
            _seen.Add((haven, off, away, isGoal ? 0 : strip is { IsReady: true } ? 1 : 2));
        }
        _seen.Sort(static (a, c) => a.Rank != c.Rank ? a.Rank.CompareTo(c.Rank) : a.Away.CompareTo(c.Away));
        Span<(float From, float To, int Row)> taken = stackalloc (float, float, int)[6];
        int used = 0;
        foreach ((Haven haven, float off, float away, int rank) in _seen)
        {
            if (used == taken.Length)
                break;
            (string name, float width) = Name(haven.Plot.Name);
            float x = Wide / 2f + off / Arc * half, seen = rank == 0 ? 1f : Math.Clamp((Arc - MathF.Abs(off)) * 4f, 0f, 1f) * Math.Clamp(1.25f - away / 900f, 0.55f, 1f);
            int row = 0;
            for (int k = 0; k < used; k++)
            {
                if (taken[k].Row == row && x - width / 2f - 14f < taken[k].To && x + width / 2f + 14f > taken[k].From)
                    (row, k) = (row + 1, -1);
            }
            if (row > 1)
                continue;
            taken[used++] = (x - width / 2f, x + width / 2f, row);
            float under = y + 80f + row * 32f;
            Sign(b, new Vector2(x, y + 47f), rank, haven, seen, now);
            SkyRoom.Write(b, Fit(name, 400), GameBoard.Snap(new Vector2(x, under)), rank == 0 ? Gold : Color.White, seen);
        }
    }

    /// <summary>What there is in a place: a little flag for a strip, a heart for home, and a dot for the others.</summary>
    private static void Sign(SpriteBatch b, Vector2 at, int rank, Haven haven, float seen, double now)
    {
        if (rank == 0)
            at.Y += MathF.Abs(MathF.Sin((float)now * 0.005f)) * -4f;
        if (haven.Plot.Name == "Farm")
        {
            CloudBits.Draw(b, CloudBit.HeartSmall, at, Color.White * seen, 3f);
            return;
        }
        if (rank == 2)
        {
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X - 5, (int)at.Y - 5, 10, 10), Edge * (seen * 0.7f));
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X - 3, (int)at.Y - 3, 6, 6), Color.White * seen);
            return;
        }
        CloudBits.Draw(b, rank == 0 ? CloudBit.FlagGold : CloudBit.Flag, GameBoard.Snap(at + new Vector2(8f, 0f)), Color.White * seen, 3f);
    }

    private void Clock(SpriteBatch b, CloudMood clouds, float down, double now)
    {
        CloudText time = Fit(Game1.getTimeOfDayString(Game1.timeOfDay), 300);
        var at = new Vector2(Wide - 40f - time.Width / 2f - 24f, 44f - down);
        GameBoard.Body(b, at, new Point((int)(time.Width / 4f) + 7, 9), clouds, (int)(now / 230) + 3);
        time.Draw(b, GameBoard.Snap(at), Game1.timeOfDay >= 2400 ? Red : CloudMoods.Ink(clouds).Text);
    }

    /// <summary>The wind that the plane keeps, in five little clouds that fill up and empty.</summary>
    private void Wind(SpriteBatch b, Trip trip, float down, float dt, double now)
    {
        const int px = CloudSheet.Pixel;
        _wind += (trip.Plane.Wind - _wind) * Flyer.Ease(dt, 8f);
        Rectangle puff = CloudBits.Source(CloudBit.Puff);
        for (int k = 0; k < 5; k++)
        {
            var at = new Vector2(Wide - 62f - (4 - k) * 54f, Tall - 50f + down + MathF.Sin((float)now * 0.003f + k * 1.3f) * 3f);
            if (trip.Plane.Blowing)
                at.X += MathF.Sin((float)now * 0.05f + k * 2f) * 3f;
            at = GameBoard.Snap(at);
            CloudBits.Draw(b, CloudBit.PuffHollow, at, Color.White * 0.55f);
            int rows = (int)MathF.Ceiling(Math.Clamp(_wind * 5f - k, 0f, 1f) * puff.Height - 0.2f);
            if (rows > 0)
                b.Draw(CloudBits.Sheet, at + new Vector2(-puff.Width / 2f, puff.Height / 2f - rows) * px, new Rectangle(puff.X, puff.Bottom - rows, puff.Width, rows), Color.White, 0f, Vector2.Zero, px, SpriteEffects.None, 1f);
        }
    }

    /// <summary>Where the face of whoever goes along is.</summary>
    public static Vector2 MateAt => new(104f, Tall - 100f);

    private static float Hop(CloudNote? note, double now) => note is { IsBeingSaid: true } ? MathF.Abs(MathF.Sin((float)now * 0.012f)) * 2.4f : 0f;

    private static void Company(SpriteBatch b, Trip trip, Chatter chatter, SkyKind sky, CloudMood clouds, float down, double now)
    {
        Vector2 head = MateAt + new Vector2(0f, down * 1.6f);
        Mate(b, trip, chatter.Face, sky, clouds, head, 1f, 1f, now, Hop(chatter.Note, now));
        if (chatter.Note is { } note)
            note.Draw(b, new Vector2(head.X + 104f + note.Width / 2f, Tall - 56f - note.Height / 2f), head + new Vector2(62f, 4f), now);
    }

    /// <summary>Somebody shouts from another plane: their face comes out at the other side of the screen, over the wind.</summary>
    private void Call(SpriteBatch b, Trip trip, SkyKind sky, CloudMood clouds, float dt, double now)
    {
        CloudNote? note = trip.Neighbors.Note;
        bool isHeard = note is { IsLeaving: false };
        if (isHeard)
            _caller = trip.Neighbors.Speaker;
        _call = Math.Clamp(_call + (isHeard ? dt : -dt) * 3.6f, 0f, 1f);
        if (_call <= 0f || _caller == null)
            return;
        var head = new Vector2(Wide - 112f, Tall - 206f);
        CloudMedallion.DrawSmall(b, _caller, CloudIcons.Happy, sky, clouds, head, _call, 1f, now, Hop(note, now), scale: 2f);
        note?.Draw(b, new Vector2(head.X - 104f - note.Width / 2f, head.Y - 6f), head + new Vector2(-62f, 4f), now);
    }

    /// <summary>The name of the place that has just been reached, and what whoever flies has to know about it.</summary>
    private void Banner(SpriteBatch b, Trip trip, CloudMood clouds, float signs, double now)
    {
        const float wait = 0.5f, stays = 3.4f;
        if (trip.Under is not { } under || trip.UnderFor < wait || trip.UnderFor > wait + stays || trip.Clock < 7f && under.Plot.Name == trip.From.Place)
            return;
        float since = trip.UnderFor - wait, open = GameBoard.Spring(Math.Clamp(since / 0.45f, 0f, 1f)), gone = GameBoard.Ease((since - stays + 0.6f) / 0.6f);
        string name = under.Known ? Name(under.Plot.Name).Name : "? ? ?";
        float larger = DuoInk.Fitting(name, 2.4f, Math.Min(Wide - 80, 1300), 200);
        int wide = DuoInk.Letters(null, name, 0, 0, larger, Gold, Edge), high = DuoInk.LettersHeight(name, larger);
        // under the names of the ribbon, however low the window is
        int y = (int)(Math.Max(Tall * 0.24f - high / 2f, 172f) - (1f - open) * 60f - gone * 20f);
        DuoInk.Letters(b, name, (Wide - wide) / 2, y, larger, Gold * (1f - gone), Edge * (1f - gone));
        // how to land is told to whoever pilots, and only until the plane goes down
        string? tell = !under.Known ? "air.under.veiled"
            : trip.IsDriven ? string.Equals(trip.Course?.Place, under.Plot.Name, StringComparison.OrdinalIgnoreCase) ? "air.under.near" : null
            : Strips.At(under.Plot.Name) is { IsReady: true } strip ? strip.IsPost ? "air.under.post" : "air.under.strip" : "air.under.none";
        float strength = Math.Min(1f, (since - 0.35f) * 4f) * (1f - gone) * signs;
        if (strength <= 0f || tell == null)
            return;
        CloudText line = Fit(I18n.Get(tell), Wide - 160);
        var at = new Vector2(Wide / 2f, y + high + 44f);
        GameBoard.Body(b, at, new Point((int)(line.Width / 4f) + 6, 9), clouds, (int)(now / 230) + 1, strength);
        line.Draw(b, GameBoard.Snap(at), CloudMoods.Ink(clouds).Text * strength);
    }

    /// <summary>When there is a strip near, the key with which one lands.</summary>
    private void Landing(SpriteBatch b, Trip trip, Strip? near, float open, float dt, double now)
    {
        if (near != null && !trip.IsDriven)
            _strip = near;
        _near = Math.Clamp(_near + (near != null && !trip.IsDriven && open > 0.9f ? dt : -dt) * 5f, 0f, 1f);
        if (_near <= 0f || _strip == null)
            return;
        // on a phone there is no key for it: the words are what is touched
        string? key = Game1.options.gamepadControls ? "A" : PhoneScreen.IsPhone ? null : ButtonOf(Game1.options.actionButton);
        _landing = Ask(b, key, I18n.Get(Strips.WhyClosed(_strip.Place) is { } why ? "air.closed." + why : _strip.IsPost ? "air.moor" : "air.land", new { place = Name(_strip.Place).Name }), _near, 0.8f, now);
    }

    /// <summary>Whether a finger is on the words that say one can land here.</summary>
    internal bool IsOnLanding(int x, int y) => _near > 0.5f && _landing.Contains(x, y);

    private Rectangle _landing;

    /// <summary>A key and what it does right now, on a cloud of their own; or only some words, when there is nothing to press.</summary>
    /// <param name="high">How far down it is: 1 is the bottom of the window.</param>
    /// <returns>Where it is on the screen, with room around it for a finger.</returns>
    public Rectangle Ask(SpriteBatch b, string? key, string text, float shown, float high, double now)
    {
        CloudText words = Fit(text, Wide - 160);
        float cap = key == null ? 0f : Math.Max(40f, Game1.smallFont.MeasureString(key).X + 22f), all = (key == null ? 0f : cap + 18f) + words.Width, hop = MathF.Abs(MathF.Sin((float)now * 0.005f)) * 5f, y = Tall * high + (1f - GameBoard.Ease(shown)) * 30f;
        GameBoard.Body(b, new Vector2(Wide / 2f, y), new Point((int)(all / 4f) + 9, 12), CloudMood.Sunny, (int)(now / 210), shown);
        if (key != null)
            DuoModule.DrawCap(b, key, new Vector2(Wide / 2f - all / 2f + cap / 2f, y - 3f - hop), 1f, shown);
        words.Draw(b, GameBoard.Snap(new Vector2(Wide / 2f + all / 2f - words.Width / 2f, y - 2f)), CloudMoods.Ink(CloudMood.Sunny).Text * shown);
        int half = (int)(all / 2f) + 40;
        return new Rectangle(Wide / 2 - half, (int)y - 44, half * 2, 88);
    }

    /// <summary>What a button of the game is called on this computer.</summary>
    internal static string ButtonOf(InputButton[] buttons)
    {
        foreach (InputButton button in buttons)
        {
            if (!button.mouseLeft && !button.mouseRight)
                return button.key.ToString();
        }
        return buttons.Length > 0 && buttons[0].mouseRight ? I18n.Get("air.key.right") : I18n.Get("air.key.left");
    }

    // ------------------------------------------------------------------ the keys
    /// <summary>A key, what it does and how wide it is.</summary>
    private readonly record struct Hint(string Key, CloudText Text, float Cap);

    private Hint[][] _hints = Array.Empty<Hint[]>();
    private (bool Pad, int Wide) _hintsFor = (false, -1);

    /// <summary>With what one flies: in one row or, in a narrow window, in two.</summary>
    private Hint[][] Keys()
    {
        bool pad = Game1.options.gamepadControls;
        if (_hintsFor == (pad, Wide))
            return _hints;
        _hintsFor = (pad, Wide);
        string steer = string.Concat(ButtonOf(Game1.options.moveUpButton), ButtonOf(Game1.options.moveLeftButton), ButtonOf(Game1.options.moveDownButton), ButtonOf(Game1.options.moveRightButton));
        Hint[] all =
        {
            Of(pad ? "L" : steer.Length > 6 ? I18n.Get("air.key.arrows") : steer, "steer"), Of(pad ? "RT" : I18n.Get("air.key.space"), "wind"), Of(pad ? "LT" : "Ctrl", "slow"),
            Of(pad ? "RB" : "Shift", "roll"), Of(pad ? "Y" : "V", "view"), Of(pad ? "R3" : "P", "photo"), Of(pad ? "B" : "Esc", "chart")
        };
        return _hints = WidthOf(all) > Wide - 140f ? new[] { all[..4], all[4..] } : new[] { all };

        Hint Of(string key, string what) => new(key, Fit(I18n.Get("air.hint." + what), 300), Math.Max(40f, Game1.smallFont.MeasureString(key).X + 22f));
    }

    private static float WidthOf(Hint[] row)
    {
        float width = -36f;
        foreach (Hint hint in row)
            width += hint.Cap + hint.Text.Width + 46f;
        return width;
    }

    private static Point SheetOf(Hint[] row) => new((int)(WidthOf(row) / 4f) + 9, 12);

    /// <summary>Only the first times: a ribbon of cloud with the keys.</summary>
    private void Hints(SpriteBatch b, CloudMood clouds, float strength, double now)
    {
        if (strength <= 0f)
            return;
        if (PhoneScreen.IsPhone)
        {
            Races.RaceBoard.Say(b, I18n.Get("touch.sky"), Wide / 2f, Game1.uiViewport.Height * 0.7f, 0.8f, Races.RaceBoard.Milk, strength);
            return;
        }
        Hint[][] rows = Keys();
        Color ink = CloudMoods.Ink(clouds).Text * strength;
        for (int row = 0; row < rows.Length; row++)
        {
            float x = Wide / 2f - WidthOf(rows[row]) / 2f, y = Tall - 216f - (rows.Length - 1 - row) * 78f;
            GameBoard.Body(b, new Vector2(Wide / 2f, y), SheetOf(rows[row]), clouds, (int)(now / 230) + row * 2, strength);
            foreach (Hint hint in rows[row])
            {
                DuoModule.DrawCap(b, hint.Key, new Vector2(x + hint.Cap / 2f, y - 3f), 1f, strength);
                hint.Text.Draw(b, GameBoard.Snap(new Vector2(x + hint.Cap + 10f + hint.Text.Width / 2f, y - 2f)), ink);
                x += hint.Cap + hint.Text.Width + 46f;
            }
        }
    }
}
