using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Execution;

/// <summary>
/// When the player sits down, the companion who is following sits too: on the free place of the same sofa,
/// on another seat close by, or, when there is none, standing quietly at the end of the bench looking the same way.
/// When the player gets up, the companion goes back to where they stood and keeps following.
///
/// One rule of the game shapes all of this: a bench of the map throws the player off as soon as any villager
/// steps on it or on the strip in front of it (<c>MapSeat.IsBlocked</c>). So the companion stops walking the very
/// moment the player sits, never shares a map bench with them and never stands in front of it.
/// The state lives in the job itself, so nothing is saved and nothing survives the day.
/// </summary>
public sealed partial class NpcActionExecutor
{
    private const string SitSeatKey = "sit_together_seat";
    private const string SitReturnKey = "sit_together_return";
    private const string SitSinceKey = "sit_together_since";
    private const string SitSpokeKey = "sit_together_spoke_day";

    /// <summary>How long the player must stay seated before the companion joins, in ticks.</summary>
    private const ulong SitDelayTicks = 45;
    private const float SitReach = 4.5f;

    /// <summary>Returns true while the player is seated: the follow step must not move the companion.</summary>
    private bool TickSitWithOwner(NpcJob job, NPC npc, Farmer owner, ulong gameTick)
    {
        bool seated = job.Data.ContainsKey(SitSeatKey);
        bool ownerSits = owner.IsSitting() && owner.sittingFurniture != null && !Game1.eventUp
            && npc.currentLocation != null && ReferenceEquals(npc.currentLocation, owner.currentLocation);

        if (!ownerSits)
        {
            job.Data.Remove(SitSinceKey);
            if (seated)
                StandUpFromSeat(job, npc);
            return false;
        }

        if (seated)
        {
            HoldSeat(job, npc, owner);
            return true;
        }

        if (!Context.IsMainPlayer)
            return false;

        // From the first moment: no more steps towards the player, or the bench would throw them off.
        npc.Halt();
        npc.controller = null;
        npc.addedSpeed = 0;
        if (!job.Data.TryGetValue(SitSinceKey, out object? sinceObj) || sinceObj is not ulong since)
        {
            job.Data[SitSinceKey] = gameTick;
            return true;
        }

        if (gameTick < since + SitDelayTicks || Vector2.Distance(npc.Tile, owner.Tile) > SitReach + 3f)
            return true;

        Vector2? seat = FindSeatNear(npc, owner);
        if (seat == null)
        {
            job.Data[SitSinceKey] = gameTick + 600;           // nowhere to go: stay put and look again in a while
            return true;
        }

        job.Data[SitReturnKey] = npc.Tile;
        job.Data[SitSeatKey] = seat.Value;
        npc.Position = seat.Value * 64f;
        npc.faceDirection(owner.sittingFurniture?.GetSittingDirection() ?? owner.FacingDirection);
        npc.jumpWithoutSound(4f);
        npc.currentLocation?.playSound("woodyStep");
        SaySitLine(job, npc, owner);
        return true;
    }

    private static void HoldSeat(NpcJob job, NPC npc, Farmer owner)
    {
        if (job.Data[SitSeatKey] is not Vector2 seat)
            return;
        npc.Halt();
        npc.controller = null;
        if (Vector2.DistanceSquared(npc.Position, seat * 64f) > 1f)
            npc.Position = seat * 64f;
        int facing = owner.sittingFurniture?.GetSittingDirection() ?? npc.FacingDirection;
        if (npc.FacingDirection != facing && npc.Sprite?.CurrentAnimation == null)
            npc.faceDirection(facing);
    }

    private static void StandUpFromSeat(NpcJob job, NPC npc)
    {
        if (job.Data.TryGetValue(SitReturnKey, out object? back) && back is Vector2 tile && npc.currentLocation != null)
            npc.Position = tile * 64f;
        job.Data.Remove(SitSeatKey);
        job.Data.Remove(SitReturnKey);
    }

    /// <summary>
    /// Where the companion goes, as a tile. In order: a free place on the player's own piece of furniture (never on
    /// a map bench, see above); any other seat close by; the free tile at either end of the player's seat.
    /// A place counts as taken when a farmer or another villager is already on it.
    /// </summary>
    private static Vector2? FindSeatNear(NPC npc, Farmer owner)
    {
        GameLocation location = owner.currentLocation;
        ISittable own = owner.sittingFurniture;
        Vector2 mine = own.GetSittingPosition(owner, true) ?? owner.Tile;
        Rectangle keepOut = own is MapSeat bench ? BlockedZone(bench) : Rectangle.Empty;
        var places = new List<Vector2>();
        if (own is not MapSeat)
            places.AddRange(own.GetSeatPositions(true));
        foreach (StardewValley.Objects.Furniture furniture in location.furniture)
        {
            if (!ReferenceEquals(furniture, own))
                places.AddRange(furniture.GetSeatPositions(true));          // empty for anything that is not a seat
        }

        foreach (MapSeat seat in location.mapSeats)
        {
            if (!ReferenceEquals(seat, own))
                places.AddRange(seat.GetSeatPositions(true));
        }

        bool Taken(Vector2 place)
        {
            if (keepOut != Rectangle.Empty && BoxAt(npc, place).Intersects(keepOut))
                return true;
            foreach (Farmer farmer in location.farmers)
            {
                if (farmer.IsSitting() && Vector2.Distance(farmer.sittingFurniture?.GetSittingPosition(farmer, true) ?? farmer.Tile, place) < .6f)
                    return true;
            }

            foreach (NPC other in location.characters)
            {
                if (!ReferenceEquals(other, npc) && Vector2.Distance(other.Position / 64f, place) < .6f)
                    return true;
            }

            return false;
        }

        Vector2? best = null;
        float bestDistance = SitReach;
        foreach (Vector2 place in places)
        {
            float distance = Vector2.Distance(place, mine);
            if (distance < .6f || distance > bestDistance || Taken(place))
                continue;
            best = place;
            bestDistance = distance;
        }

        if (best != null)
            return best;

        // No seat: stand at one end of the player's seat, on the side the companion is already on.
        Rectangle bounds = own.GetSeatBounds();
        int direction = own.GetSittingDirection();
        var ends = new List<Vector2>();
        if (direction is 0 or 2)
        {
            ends.Add(new Vector2(bounds.Left - 1, bounds.Top));
            ends.Add(new Vector2(bounds.Right, bounds.Top));
        }
        else
        {
            ends.Add(new Vector2(bounds.Left, bounds.Top - 1));
            ends.Add(new Vector2(bounds.Left, bounds.Bottom));
        }

        foreach (Vector2 end in ends.OrderBy(end => Vector2.Distance(end, npc.Tile)))
        {
            if (location.isTilePassable(end) && !location.IsTileOccupiedBy(end) && !Taken(end))
                return end;
        }

        return null;
    }

    private static Rectangle BoxAt(NPC npc, Vector2 tile)
    {
        Rectangle box = npc.GetBoundingBox();
        box.Offset((int)(tile.X * 64f - npc.Position.X), (int)(tile.Y * 64f - npc.Position.Y));
        return box;
    }

    /// <summary>The bench and the strip in front of it, in pixels: what the game checks before throwing the player off.</summary>
    private static Rectangle BlockedZone(MapSeat seat)
    {
        Rectangle zone = seat.GetSeatBounds();
        zone = new Rectangle(zone.X * 64, zone.Y * 64, zone.Width * 64, zone.Height * 64);
        switch (seat.direction.Value)
        {
            case 0:
                zone.Y -= 32;
                zone.Height += 32;
                break;
            case 2:
                zone.Height += 32;
                break;
            case 3:
                zone.X -= 32;
                zone.Width += 32;
                break;
            case 1:
                zone.Width += 32;
                break;
        }

        return zone;
    }

    /// <summary>One short line, at most once a day for each companion, so it stays a nice surprise.</summary>
    private static void SaySitLine(NpcJob job, NPC npc, Farmer owner)
    {
        int today = Game1.Date.TotalDays;
        if (job.Data.TryGetValue(SitSpokeKey, out object? day) && day is int spoke && spoke == today)
            return;
        job.Data[SitSpokeKey] = today;
        int pick = 1 + Game1.random.Next(4);
        npc.showTextAboveHead(I18n.Get($"speech.sit_together.{pick}", new { playerName = GrownChildRegistryService.ResolveFarmerAddressName(npc, owner) }), duration: 3200);
    }
}
