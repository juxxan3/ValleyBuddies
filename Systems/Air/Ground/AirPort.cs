using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Drives;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Air.World;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Ground;

/// <summary>What happens on the ground: who comes to a strip, and how the planes that wait there look on the map.</summary>
internal static class AirPort
{
    /// <summary>Where a plane can stand in the place where somebody is: also inside the hangar, and in the map that a festival puts there.</summary>
    public static Strip? Here(GameLocation? place)
    {
        if (place == null)
            return null;
        if (Hangar.Around(place) is { } inside)
            return inside;
        if (Strips.At(place.NameOrUniqueName) is { } strip)
            return strip;
        foreach (Strip each in Strips.Built())
        {
            if (ReferenceEquals(Atlas.Today(each.Place), place))
                return each;
        }
        return null;
    }

    // ------------------------------------------------------------------ somebody comes
    /// <summary>Somebody touches a strip: the sky opens for whoever has a plane, and the others learn where one is bought.</summary>
    public static bool Greet(GameLocation place)
    {
        if (!FlightHost.Enabled || Here(place) is not { } strip)
            return false;
        if (Fleet.Current(Game1.player) == null)
        {
            Game1.playSound("dwop");
            Game1.drawObjectDialogue(I18n.Get(strip.Hangar != null ? "air.room.chart.noplane" : strip.IsPost ? "air.post.noplane" : "air.strip.noplane"));
            return true;
        }
        if (strip.IsPost)
            SeasonGame.Say("jingleBell", 1000, 0.6f);
        SkyChart.Open(strip);
        return true;
    }

    // ------------------------------------------------------------------ on the map
    /// <summary>Where a plane that waits is drawn: how large its picture is and where its middle is in it.</summary>
    /// <remarks>Most of them have a lot of air over them, but the whale lifts her tail very high.</remarks>
    private const int PageWide = 168, PageTall = 216;
    private static readonly Point PageMiddle = new(84, 160);

    private const int SockWide = 48, SockTall = 48;
    private static readonly Dictionary<(string Plane, Paint Paint, int Season), Texture2D> Waiting = new();
    private static readonly Dictionary<(string Plane, Paint Paint), Texture2D> Peeking = new();
    private static readonly Texture2D?[] Socks = new Texture2D?[4];

    private static Texture2D Bake(uint[] art, int wide, int tall)
    {
        var texture = new Texture2D(Game1.graphics.GraphicsDevice, wide, tall);
        texture.SetData(art);
        return texture;
    }

    /// <summary>Keeps a picture. When there are too many colors that nobody uses any more, it starts again.</summary>
    private static Texture2D Keep<T>(Dictionary<T, Texture2D> all, T key, Texture2D picture) where T : notnull
    {
        if (all.Count > 24)
        {
            foreach (Texture2D old in all.Values)
                old.Dispose();
            all.Clear();
        }
        return all[key] = picture;
    }

    /// <summary>A plane that waits on its wheels, as the game would draw it.</summary>
    internal static Texture2D Resting(Plane plane, Paint paint, int season)
    {
        if (Waiting.TryGetValue((plane.Id, paint, season), out Texture2D? known) && !known.IsDisposed)
            return known;
        var page = new Miniature(PageWide, PageTall, PageMiddle);
        page.Clear();
        VoxelModel model = Strips.Outdoors(plane.Model(paint), season);
        page.Add(model, Landmarks.Parked, new Vector3(0f, model.Legs, 0f), 0.5f);
        page.Outline();
        return Keep(Waiting, (plane.Id, paint, season), Bake(page.Page, PageWide, PageTall));
    }

    /// <summary>The nose of a plane, that looks out of the gate of the hangar.</summary>
    private static Texture2D Nose(Plane plane, Paint paint) =>
        Peeking.TryGetValue((plane.Id, paint), out Texture2D? known) && !known.IsDisposed ? known : Keep(Peeking, (plane.Id, paint), Bake(Hangar.Peek(plane.Model(paint)), Hangar.PeekSize.X, Hangar.PeekSize.Y));

    /// <summary>The middle of a plane in its picture.</summary>
    internal static Vector2 RestingMiddle => PageMiddle.ToVector2();

    /// <summary>What has to be in the middle when a plane is drawn in a book or on a chart: a little over the ground it stands on.</summary>
    internal static Vector2 RestingHeart => new(PageMiddle.X, PageMiddle.Y - 18f);

    private const int CushionWide = 80, CushionTall = 58;
    internal static readonly Point CushionMiddle = new(40, 26);
    private static Texture2D? _cloud, _cushion;

    /// <summary>The cloud on which a plane waits, with the outline that all the clouds of this mod have.</summary>
    internal static Texture2D Cushion
    {
        get
        {
            if (_cushion is { IsDisposed: false })
                return _cushion;
            var page = new Miniature(CushionWide, CushionTall, CushionMiddle);
            page.Clear();
            page.Add(Fieldworks.Cushion, 0f, new Vector3(0f, 1f, 0f), pitch: -0.42f);         // she leans a little, so her face is seen
            page.Outline(Dyes.Of(Dyes.Blue, 1));
            return _cushion = Bake(page.Page, CushionWide, CushionTall);
        }
    }

    /// <summary>The cloud with the hat, as somebody of the valley: its back, its right side, its face and its left side.</summary>
    internal static Texture2D CloudSheet
    {
        get
        {
            if (_cloud is { IsDisposed: false })
                return _cloud;
            (uint[] art, int wide, int tall) = Crew.CloudSheet();
            return _cloud = Bake(art, wide, tall);
        }
    }

    private static Texture2D Sock(int swing)
    {
        if (Socks[swing &= 3] is { IsDisposed: false } known)
            return known;
        var page = new Miniature(SockWide, SockTall, new Point(SockWide / 2, SockTall / 2));
        page.Clear();
        page.Add(Fieldworks.Sock(swing), 1.9f);
        page.Outline();
        return Socks[swing] = Bake(page.Page, SockWide, SockTall);
    }

    /// <summary>Among the people of the map: the planes that wait, the clouds that hold them and the windsocks.</summary>
    internal static void Draw(SpriteBatch b, GameLocation place)
    {
        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        foreach (Building building in place.buildings)
        {
            if (Strips.IsOne(building))
                DrawStrip(b, place, building, now);
            else if (building.buildingType.Value == Hangar.BuildingId && building.daysOfConstructionLeft.Value <= 0 && !building.isMoving)
                DrawHangar(b, building, now);
        }
        if (!Relay.HasNews)
            return;
        foreach (NPC who in place.characters)
        {
            if (!who.IsInvisible && Relay.IsAway(who))
                DrawPlaceholder(b, who, now);
        }
    }

    private static void DrawStrip(SpriteBatch b, GameLocation place, Building building, double now)
    {
        if (building.alpha <= 0f || Here(place) is not { Hangar: null } strip)
            return;                                         // a scene is being told here
        float line = (strip.Corner.Y + strip.Size.Y - (strip.IsPost ? 0 : 1)) * 64f / 10000f;
        if (!strip.IsPost)
            Wave(b, strip.Middle, Fieldworks.Pole, line + 0.00001f, building.alpha, now);
        if (strip.First.Floats)
            DrawCushion(b, strip, strip.First, line + 0.0002f, building.alpha, now);
        foreach (Farmer who in Berths.At(strip.Place))
        {
            if (Fleet.Current(who) is not { } own)
                continue;
            Berth berth = Berths.Of(who);
            float depth = line + 0.0003f + berth.Rise * 0.00002f, seen = building.alpha * SeenBehind(strip, berth);
            if (berth != strip.First)
                DrawCushion(b, strip, berth, depth - 0.00001f, building.alpha, now);
            Vector2 stand = berth.Floats ? FloatAt(strip, berth, now) : strip.Stand * 64f - new Vector2(0f, Fieldworks.Deck * 4f);
            b.Draw(Resting(own.Plane, own.Paint, (int)place.GetSeason()), Game1.GlobalToLocal(Game1.viewport, stand), null, Color.White * seen, 0f, PageMiddle.ToVector2(), 4f, SpriteEffects.None, depth);
        }
    }

    // ------------------------------------------------------------------ what floats
    private static readonly Color RopeLight = new(229, 196, 136), RopeDark = new(125, 82, 49);

    /// <summary>Where the top of a cloud is, in pixels of the map: it goes up and down as if it breathed.</summary>
    /// <remarks>On the map up and north are the same, so what floats has to be a little higher for its rope to be seen.</remarks>
    private static Vector2 FloatAt(Strip strip, Berth berth, double now) =>
        (strip.Stand + new Vector2(berth.Aside, -berth.Rise - 0.65f)) * 64f + new Vector2(0f, MathF.Sin((float)now * 0.0013f + berth.Rise) * 6f);

    /// <summary>What floats hides whoever walks behind it, so it lets them be seen.</summary>
    private static float SeenBehind(Strip strip, Berth berth)
    {
        if (!berth.Floats || Game1.player.TilePoint.Y > strip.Corner.Y)
            return 1f;
        Vector2 away = Game1.player.getStandingPosition() / 64f - new Vector2(0f, 0.7f) - (strip.Stand + new Vector2(berth.Aside, -berth.Rise - 0.4f));
        float deep = MathF.Min(3.4f - MathF.Abs(away.X), 2.6f - MathF.Abs(away.Y));
        return 1f - 0.6f * Math.Clamp(deep, 0f, 1f);
    }

    /// <summary>A cloud with its rope, and its shadow on the ground.</summary>
    private static void DrawCushion(SpriteBatch b, Strip strip, Berth berth, float depth, float strength, double now)
    {
        Vector2 at = FloatAt(strip, berth, now), ground = (strip.Stand + new Vector2(berth.Aside, 0f)) * 64f;
        Texture2D shade = Game1.shadowTexture;
        b.Draw(shade, Game1.GlobalToLocal(Game1.viewport, ground), null, Color.White * (strength * 0.55f), 0f, new Vector2(shade.Width / 2f, shade.Height / 2f), new Vector2(15f, 11f), SpriteEffects.None, 0.00002f);

        // the rope, in dots as large as those of everything else
        Vector3 knot = strip.IsPost ? Fieldworks.PostKnot : Fieldworks.StripKnot, tie = Fieldworks.CushionKnot;
        Vector2 from = strip.Middle * 64f + new Vector2(knot.X, -knot.Z - knot.Y) * 4f, to = at + new Vector2(tie.X, -tie.Z - tie.Y) * 4f;
        float far = Vector2.Distance(from, to);
        int many = Math.Max(2, (int)(far / 3f));
        Point last = new(int.MinValue, 0);
        for (int k = 0; k <= many; k++)
        {
            float t = k / (float)many;
            Vector2 on = Vector2.Lerp(from, to, t) + new Vector2(0f, far * 0.5f * t * (1f - t));
            var dot = new Point((int)MathF.Round(on.X / 4f), (int)MathF.Round(on.Y / 4f));
            if (dot == last)
                continue;
            last = dot;
            b.Draw(Game1.staminaRect, Game1.GlobalToLocal(Game1.viewport, dot.ToVector2() * 4f), new Rectangle(0, 0, 1, 1), ((dot.X + dot.Y & 1) == 0 ? RopeLight : RopeDark) * strength, 0f, Vector2.Zero, 4f, SpriteEffects.None, depth - 0.000005f);
        }
        b.Draw(Cushion, Game1.GlobalToLocal(Game1.viewport, at), null, Color.White * (strength * SeenBehind(strip, berth)), 0f, CushionMiddle.ToVector2(), 4f, SpriteEffects.None, depth);
    }

    /// <summary>A neighbor who is flying with another player has left a cloud where they were, that keeps their place.</summary>
    private static void DrawPlaceholder(SpriteBatch b, NPC who, double now)
    {
        var sheet = CloudSpeech.SheetFor(new Point(18, 24), CloudMood.Day, 1);
        Rectangle source = sheet.Breath((int)(now / 230));
        Vector2 middle = who.Position + new Vector2(32f, -4f + MathF.Sin((float)now * 0.002f) * 4f);
        b.Draw(sheet.Texture, Game1.GlobalToLocal(Game1.viewport, middle), source, Color.White, 0f, new Vector2(source.Width / 2f, source.Height / 2f), 4f, SpriteEffects.None, Math.Max(0f, who.StandingPixel.Y / 10000f) + 0.0002f);
    }

    private static void DrawHangar(SpriteBatch b, Building building, double now)
    {
        float line = (building.tileY.Value + building.tilesHigh.Value) * 64f / 10000f;
        Wave(b, new Vector2(building.tileX.Value + Fieldworks.HangarCols / 2f, building.tileY.Value + Fieldworks.HangarRows / 2f), Fieldworks.HangarPole, line + 0.0001f, building.alpha, now);
        foreach (Farmer who in Game1.getOnlineFarmers())
        {
            // the one that is at home looks out of the gate
            if (Berths.PlaneAt(who) != null || Fleet.Current(who) is not { } own || FlightHost.IsFlying(who))
                continue;
            b.Draw(Nose(own.Plane, own.Paint), Game1.GlobalToLocal(Game1.viewport, Hangar.CornerOf(building)), null, Color.White * building.alpha, 0f, Vector2.Zero, 4f, SpriteEffects.None, line + 0.0001f);
            break;
        }
    }

    private static void Wave(SpriteBatch b, Vector2 middle, Vector3 pole, float depth, float strength, double now)
    {
        Vector2 at = middle * 64f + new Vector2(pole.X, -pole.Z - pole.Y + 3f) * 4f;
        b.Draw(Sock((int)(now / 200)), Game1.GlobalToLocal(Game1.viewport, at), null, Color.White * strength, 0f, new Vector2(SockWide / 2f, SockTall / 2f), 4f, SpriteEffects.None, depth);
    }

    // ------------------------------------------------------------------ at night
    /// <summary>What a lamp takes away from the dark, how far it reaches in a strip and, one by one, in the hangar: the two of the gate, the one of the small door and the one inside.</summary>
    private static readonly Color Warm = new(14, 58, 118);
    private const float StripReach = 0.85f, GarageReach = 1.1f;
    private static readonly float[] HangarReach = { 1.3f, 1.3f, 1f, 2.6f };

    /// <summary>The lamps of the strips and of the hangar: they come on when it begins to get dark, and they go where their house goes.</summary>
    internal static void Shine(GameLocation place)
    {
        bool isDark = Game1.isStartingToGetDarkOut(place), isAside = Strips.IsAside;
        foreach (Building building in place.buildings)
        {
            string type = building.buildingType.Value;
            bool isStrip = Strips.IsOne(building);
            bool isGarage = type == Garage.BuildingId;
            if (!isStrip && (type != Hangar.BuildingId && !isGarage || building.daysOfConstructionLeft.Value > 0))
                continue;
            Vector3[] lamps = (type switch { Strips.PostId => Fieldworks.Post, Strips.BuildingId => Fieldworks.Strip, Garage.BuildingId => Fieldworks.Garage, _ => Fieldworks.Hangar }).Lamps;
            Vector2 middle = new Vector2(building.tileX.Value, building.tileY.Value) + (isStrip ? Strip.SizeOf(type == Strips.PostId).ToVector2() : isGarage ? new Vector2(Fieldworks.GarageCols, Fieldworks.GarageRows) : new Vector2(Fieldworks.HangarCols, Fieldworks.HangarRows)) / 2f;
            for (int i = 0; i < lamps.Length; i++)
            {
                string id = $"juxxan.valleybuddies_AirLamp_{building.id.Value}_{i}";
                Game1.currentLightSources.TryGetValue(id, out LightSource? lit);
                if (!isDark || isStrip && isAside)
                {
                    if (lit != null)
                        Game1.currentLightSources.Remove(id);
                    continue;
                }
                Vector2 at = middle * 64f + new Vector2(lamps[i].X, -lamps[i].Z - lamps[i].Y) * 4f;
                if (lit == null || lit.position.Value != at)
                    Game1.currentLightSources[id] = new LightSource(id, LightSource.sconceLight, at, isStrip ? StripReach : isGarage ? GarageReach : HangarReach[i], Warm);
            }
        }
    }

    internal static void Forget()
    {
        foreach (Texture2D each in Waiting.Values)
            each.Dispose();
        foreach (Texture2D each in Peeking.Values)
            each.Dispose();
        foreach (Texture2D? each in Socks)
            each?.Dispose();
        Waiting.Clear();
        Peeking.Clear();
        Array.Clear(Socks);
        _cloud?.Dispose();
        _cushion?.Dispose();
        _cloud = _cushion = null;
    }
}
