using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Objects;
using StardewValley.Pathfinding;
using ValleyBuddies.Execution;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.5.0 (M-05): walked bed entry for grown children and their partners (ZERO teleports, ZERO Bridge edits).
/// The NPC first walks with the normal A* to a free "entry" tile touching the chosen side of the bed (left / right /
/// foot), then <see cref="Bridge.PathfindingSafetyPatches.EnableBedExitNoClip"/> lets a short 1-2 tile
/// <see cref="PathFindController"/> carry it onto the mattress row. A double bed gives the child the LEFT column and the
/// partner the RIGHT column so they never collide. The entry tile stays free, so the morning A* always has a way out.
/// If anything fails the caller keeps the old safe behaviour (rest standing beside the bed).
/// </summary>
internal static class GrownChildBedEntryHelper
{
    public const int SideLeft = -1;
    public const int SideAuto = 0;
    public const int SideRight = 1;
    private const int NoClipTicks = 300;
    private const ulong MaxEntryWalkTicks = 240UL;

    public enum BedEntryStatus
    {
        None,
        InProgress,
        Arrived,
        Failed
    }

    private sealed class BedEntryState
    {
        public string LocationName = string.Empty;
        public Point InBedTile;
        public ulong StartedTick;
    }

    private static readonly Dictionary<string, BedEntryState> ActiveEntries = new(StringComparer.OrdinalIgnoreCase);

    private static void GetBedTileRect(BedFurniture bed, out int bx, out int by, out int bw, out int bh)
    {
        bx = (int)bed.TileLocation.X;
        by = (int)bed.TileLocation.Y;
        bw = Math.Max(1, Math.Max(bed.getTilesWide(), bed.boundingBox.Width / 64));
        bh = Math.Max(3, Math.Max(bed.getTilesHigh(), bed.boundingBox.Height / 64));
    }

    /// <summary>
    /// Resolves the free tile beside the requested side of <paramref name="bed"/> and the mattress tile it leads to.
    /// <paramref name="side"/>: <see cref="SideLeft"/>, <see cref="SideRight"/> or <see cref="SideAuto"/> (left, right, then foot).
    /// </summary>
    public static bool TryResolveBedEntry(
        GameLocation loc,
        BedFurniture bed,
        int side,
        IReadOnlySet<Point>? reach,
        NPC npc,
        out Point entryTile,
        out Point inBedTile)
    {
        entryTile = Point.Zero;
        inBedTile = Point.Zero;
        if (loc == null || bed == null || npc == null)
            return false;

        GetBedTileRect(bed, out int bx, out int by, out int bw, out int bh);
        int mattressY = by + 1;
        int leftCol = bx;
        int rightCol = bx + bw - 1;

        var options = new List<(Point Entry, Point InBed)>(4);
        if (side == SideLeft || side == SideAuto)
            options.Add((new Point(bx - 1, mattressY), new Point(leftCol, mattressY)));
        if (side == SideRight || side == SideAuto)
            options.Add((new Point(bx + bw, mattressY), new Point(rightCol, mattressY)));
        int footCol = side == SideRight ? rightCol : leftCol;
        options.Add((new Point(footCol, by + bh), new Point(footCol, mattressY)));

        for (int i = 0; i < options.Count; i++)
        {
            Point entry = options[i].Entry;
            if (entry.X < 0 || entry.Y < 0)
                continue;
            if (IsMattressTileClaimedByOther(loc, options[i].InBed, npc))
                continue;
            if (reach != null && reach.Count > 0 && !reach.Contains(entry))
                continue;
            if (!GrownChildHouseholdRoutineService.IsStaticPassable(loc, entry, npc)
                || !NpcActionExecutor.IsTileWalkable(loc, entry, npc, ignoreDynamicCharacters: true))
                continue;
            entryTile = entry;
            inBedTile = options[i].InBed;
            return true;
        }
        return false;
    }

    /// <summary>True when another character already stands on, or is walking onto, that mattress tile (siblings sharing a bed).</summary>
    private static bool IsMattressTileClaimedByOther(GameLocation loc, Point inBedTile, NPC npc)
    {
        if (loc.characters != null)
        {
            for (int i = 0; i < loc.characters.Count; i++)
            {
                var c = loc.characters[i];
                if (c != null && !ReferenceEquals(c, npc) && c.TilePoint == inBedTile)
                    return true;
            }
        }

        string locName = loc.NameOrUniqueName ?? string.Empty;
        foreach (var kv in ActiveEntries)
        {
            if (!string.Equals(kv.Key, npc.Name, StringComparison.OrdinalIgnoreCase)
                && kv.Value.InBedTile == inBedTile
                && string.Equals(kv.Value.LocationName, locName, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>Starts the 1-2 tile walk from the entry tile onto the mattress (the NPC must stand on the entry tile).</summary>
    public static bool TryBeginWalkIntoBed(NPC npc, GameLocation loc, Point entryTile, Point inBedTile, ulong gameTick)
    {
        if (!Context.IsMainPlayer || npc == null || loc == null || string.IsNullOrWhiteSpace(npc.Name))
            return false;
        if (npc.TilePoint != entryTile)
            return false;

        var path = new List<Point>(4) { entryTile };
        Point cur = entryTile;
        int guard = 0;
        while (cur != inBedTile && guard++ < 6)
        {
            if (cur.X != inBedTile.X)
                cur = new Point(cur.X + Math.Sign(inBedTile.X - cur.X), cur.Y);
            else
                cur = new Point(cur.X, cur.Y + Math.Sign(inBedTile.Y - cur.Y));
            path.Add(cur);
        }
        if (cur != inBedTile || path.Count < 2)
            return false;

        Bridge.PathfindingSafetyPatches.EnableBedExitNoClip(npc.Name, NoClipTicks);
        GrownChildNavigationService.Instance.ClearWatch(npc.Name, npc);

        var stack = new Stack<Point>(path.Count);
        for (int i = path.Count - 1; i >= 1; i--)
            stack.Push(path[i]);

        npc.Halt();
        npc.speed = 2;
        npc.addedSpeed = 0;
        npc.temporaryController = null;
        npc.controller = new PathFindController(stack, loc, npc, inBedTile)
        {
            nonDestructivePathing = true
        };

        ActiveEntries[npc.Name] = new BedEntryState
        {
            LocationName = loc.NameOrUniqueName ?? string.Empty,
            InBedTile = inBedTile,
            StartedTick = gameTick
        };
        return true;
    }

    /// <summary>Progress of an entry started with <see cref="TryBeginWalkIntoBed"/> (None when no entry is active).</summary>
    public static BedEntryStatus Tick(NPC npc, ulong gameTick)
    {
        if (npc == null || string.IsNullOrWhiteSpace(npc.Name) || !ActiveEntries.TryGetValue(npc.Name, out var state))
            return BedEntryStatus.None;

        if (npc.currentLocation == null
            || !string.Equals(npc.currentLocation.NameOrUniqueName, state.LocationName, StringComparison.OrdinalIgnoreCase))
        {
            ActiveEntries.Remove(npc.Name);
            return BedEntryStatus.Failed;
        }

        if (npc.TilePoint == state.InBedTile || Vector2.Distance(npc.Tile, state.InBedTile.ToVector2()) <= 0.35f)
        {
            ActiveEntries.Remove(npc.Name);
            return BedEntryStatus.Arrived;
        }

        if (npc.controller == null || gameTick > state.StartedTick + MaxEntryWalkTicks)
        {
            ActiveEntries.Remove(npc.Name);
            ModEntry.ModMonitor?.Log(
                $"[GrownChildren][BedEntry] '{npc.Name}' could not finish the walk onto the bed at ({state.InBedTile.X},{state.InBedTile.Y}); resting where it stands.",
                LogLevel.Trace);
            return BedEntryStatus.Failed;
        }

        return BedEntryStatus.InProgress;
    }

    public static void Clear(string? npcName)
    {
        if (!string.IsNullOrWhiteSpace(npcName))
            ActiveEntries.Remove(npcName);
    }

    public static void ClearAll()
    {
        ActiveEntries.Clear();
    }
}
