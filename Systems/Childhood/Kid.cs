using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Locations;
using StardewValley.TerrainFeatures;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.GrownChildren.Legacy;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>A little one of the family: a child of the player, who exists for the game, or a grandchild, who only exists for this mod.</summary>
internal sealed class Kid
{
    internal Child? Own { get; }
    internal GrownChildProfile? Parent { get; }

    /// <summary>Whose child or grandchild they are.</summary>
    internal Farmer Elder { get; }
    internal Little Look { get; }

    /// <summary>For how many days they have been in the world.</summary>
    internal int Days { get; }

    internal string Id { get; }
    internal string Name => Look.Name;
    internal bool Walks => !Look.IsBaby;
    internal bool IsGrandchild => Parent != null;

    /// <summary>Whether they are from the family of whoever plays on this screen.</summary>
    internal bool IsMine => Elder.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID;

    internal ChildAlbum Album => Own != null ? ChildAlbum.Of(Own) : Parent != null ? GrownChildLegacyModule.AlbumOf(Elder, Parent) : ChildAlbum.Read(null);

    private Kid(Child? own, GrownChildProfile? parent, Farmer elder, Little look, int days, string? id = null) =>
        (Own, Parent, Elder, Look, Days, Id) = (own, parent, elder, look, days, id ?? own?.Name ?? "grand/" + parent!.ChildNpcId);

    internal static Kid Of(Child child) => new(child, null, Game1.player, Little.Of(child), child.daysOld.Value);

    /// <summary>The child of a grown child, if they have already been born.</summary>
    internal static Kid? Of(Farmer elder, GrownChildProfile parent) =>
        GrownChildLegacyModule.DaysOf(elder, parent).Birth is > 0 and var birth ? new Kid(null, parent, elder, GrownChildLegacyModule.LittleOf(elder, parent), Game1.Date.TotalDays - birth) : null;

    /// <summary>A child of another player, of whom only the looks are known here.</summary>
    internal static Kid Guest(string id, Farmer elder, Little look) => new(null, null, elder, look, 60, id);

    internal void Live(string moment, string what = "")
    {
        if (Own != null)
            ChildhoodModule.Live(Own, moment, what);
        else if (Parent != null)
            GrownChildLegacyModule.Live(Elder, Parent, moment, what);
    }

    /// <summary>How they call the player.</summary>
    internal string TitleOf(Farmer me) => Own == null && Parent == null ? me.Name : I18n.Get((IsGrandchild ? "child.title.grand." : "child.title.own.") + (me.IsMale ? "m" : "f"));

    /// <summary><c>title</c> to call them, <c>parent</c> inside of a sentence.</summary>
    internal object Words(Farmer me) => new { childName = Name, title = TitleOf(me), parent = Own == null && Parent == null ? me.Name : TitleOf(me).ToLower(), playerName = me.Name };
}

/// <summary>A little one of the family, who only exists on this screen.</summary>
internal sealed class KidPuppet : ScreenBody
{
    private const float Stride = 1.7f, Crawl = 0.8f;
    private static readonly Point[] Ways = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };

    internal Kid Kid { get; set; }

    /// <summary>Where they may walk. With nothing here they stay where they are.</summary>
    internal readonly HashSet<Point> Room = new();

    private bool _isInCrib;

    internal bool IsInCrib
    {
        get => _isInCrib;
        init
        {
            _isInCrib = value;
            if (value)
                Sprite.CurrentFrame = 4;
        }
    }
    /// <summary>By the side of whoever takes them for a walk, if there is room there.</summary>
    internal bool HasRoom { get; set; }
    internal Vector2 Side { get; set; }

    /// <summary>On a cushion, with the legs under them.</summary>
    internal bool IsSeated { get; set; }

    internal StardewValley.Objects.Hat? Hat { get; set; }

    private Point _to;

    internal KidPuppet(Kid kid, GameLocation place, Point at)
        : base(new AnimatedSprite("Characters\\" + (kid.Look.IsBaby ? "Baby" : "Toddler"), 0, kid.Look.IsBaby ? 22 : 16, kid.Look.IsBaby ? 16 : 32), place, at.ToVector2() * 64f, "vb_kid_" + kid.Id, kid.Name)
    {
        Kid = kid;
        _to = at;
        if (kid.Look.Sheet is { } sheet)
            Sprite.spriteTexture = sheet;
        // how the wheel shows them: sitting with their toys, or standing
        if (kid.Look.IsBaby)
            Sprite.CurrentFrame = 40;
    }

    /// <summary>They run a bit, stop, look around and go on, like all little ones.</summary>
    internal void Wander()
    {
        if (IsInCrib || Room.Count == 0)
            return;
        if (!Goes)
        {
            if (Now < StillUntil)
                return;
            Random dice = Game1.random;
            int roll = dice.Next(100);
            if (roll < 26)
            {
                StillUntil = Now + 700 + dice.Next(2200);
                FacingDirection = dice.Next(4) == 0 ? dice.Next(4) : 2;
                return;
            }
            int way = roll < 78 ? FacingDirection : dice.Next(4);
            for (int turn = 0; turn < 4; turn++)
            {
                int now = (way + turn) % 4;
                Point next = TilePoint + Ways[now];
                if (!Room.Contains(next))
                    continue;
                (_to, Goes, FacingDirection) = (next, true, now);
                break;
            }
            if (!Goes)
                StillUntil = Now + 1500;
            return;
        }
        Vector2 goal = _to.ToVector2() * 64f, rest = goal - Position;
        float step = Kid.Walks ? Stride : Crawl;
        if (rest.Length() <= step)
        {
            (Position, Goes) = (goal, false);
            return;
        }
        Position += Vector2.Normalize(rest) * step;
    }

    /// <summary>They follow somebody closely, over the same ground.</summary>
    internal void Behind(Vector2 feet, int facing, bool isStill)
    {
        Vector2 rest = feet - new Vector2(32f, 16f) - Position;
        float far = rest.Length();
        if (far > 400f)
            Position += rest;
        else if (far > 1.2f)
            Position += rest * Math.Min(1f, Math.Max(2f, far * 0.22f) / far);
        if (far > 3f)
            (MovedAt, FacingDirection) = (Now, Math.Abs(rest.X) > Math.Abs(rest.Y) ? rest.X > 0f ? 1 : 3 : rest.Y > 0f ? 2 : 0);
        Goes = Now - MovedAt < 90;
        if (!Goes && isStill)
            FacingDirection = facing;
    }

    // ------------------------------------------------------------------ where a little one can walk
    /// <summary>The free squares around a place, without leaving the house or stepping on what is planted.</summary>
    internal static HashSet<Point> Around(GameLocation place, Point from, int far = 6, int many = 64)
    {
        var free = new HashSet<Point>();
        Point? start = null;
        for (int ring = 0; ring < 5 && start == null; ring++)
        {
            for (int dy = ring; dy >= -ring && start == null; dy--)
            {
                for (int dx = -ring; dx <= ring && start == null; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == ring && IsFree(place, from + new Point(dx, dy)))
                        start = from + new Point(dx, dy);
                }
            }
        }
        if (start is not { } first)
            return free;
        var next = new Queue<Point>();
        free.Add(first);
        next.Enqueue(first);
        while (next.Count > 0 && free.Count < many)
        {
            Point at = next.Dequeue();
            foreach (Point way in Ways)
            {
                Point near = at + way;
                if (Math.Abs(near.X - first.X) <= far && Math.Abs(near.Y - first.Y) <= far && !free.Contains(near) && IsFree(place, near))
                {
                    free.Add(near);
                    next.Enqueue(near);
                }
            }
        }
        return free;
    }

    /// <summary>The farmhouse only answers when it knows who is asking, so somebody small always does.</summary>
    private static NPC? _asks;

    internal static bool IsFree(GameLocation place, Point at)
    {
        Vector2 tile = at.ToVector2();
        _asks ??= new NPC { Name = "Kid" };

        // the game lets everybody through whatever does something when it is touched, because doors are like that; but a stove is not a door
        if (place.doesTileHaveProperty(at.X, at.Y, "Action", "Buildings") is { } does && !does.Contains("Door", StringComparison.Ordinal))
            return false;
        return place.isTileOnMap(tile) && !(place.terrainFeatures.TryGetValue(tile, out TerrainFeature? ground) && ground is HoeDirt) && !place.warps.Any(warp => warp.X == at.X && warp.Y == at.Y)
            && !place.isCollidingPosition(new Rectangle(at.X * 64 + 8, at.Y * 64 + 8, 48, 48), Game1.viewport, false, 0, false, _asks, true);
    }
}

/// <summary>
/// While somebody carries a child or plays with them, the child of the game is not seen at home. Whoever runs the farm does it,
/// and before the day is saved they are always back.
/// </summary>
internal static class KidCurtain
{
    public sealed class Note
    {
        public string Who { get; set; } = string.Empty;
        public bool IsHidden { get; set; }
    }

    private static readonly HashSet<string> Hidden = new(StringComparer.Ordinal);

    internal static void Initialize() => TogetherPost.On<Note>("child.curtain", static (_, note) =>
    {
        if (Context.IsMainPlayer)
            Put(note.Who, note.IsHidden);
    });

    internal static void Hide(Child child, bool isHidden)
    {
        child.IsInvisible = isHidden;
        if (Context.IsMainPlayer)
            Put(child.Name, isHidden);
        else
            TogetherPost.Send("child.curtain", new Note { Who = child.Name, IsHidden = isHidden });
    }

    private static void Put(string who, bool isHidden)
    {
        if (ChildhoodModule.Find(who) is { } child)
            child.IsInvisible = isHidden;
        if (isHidden)
            Hidden.Add(who);
        else
            Hidden.Remove(who);
    }

    internal static void BringBack()
    {
        foreach (string who in Hidden.ToArray())
            Put(who, false);
        Hidden.Clear();
    }
}
