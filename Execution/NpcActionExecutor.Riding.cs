using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Execution;

/// <summary>
/// When the player gets on a mount, the companion who is following rides too.
///
/// Two ways of riding:
/// - A steed of their own: a second mount, drawn with the very same sheet as the player's (so a horse gives a horse
///   and a bicycle of another mod gives a bicycle), carries the companion, who now keeps up with a rider.
/// - The second seat: if the player's mount carries the tag <see cref="SecondSeatKey"/> in its mod data (a tandem,
///   a cart, a sidecar), the companion sits on that same mount, behind the player, and is simply carried along.
///
/// In both the companion sits like a rider (see <c>NpcActionExecutor.RidingPose.cs</c>), is drawn in front of the
/// mount as the game draws the player, and rises and falls with the stride.
///
/// The steed is only a picture that follows the companion: it is never a character of the map, nobody can get on it,
/// it is not saved and it is not sent to other players. Everything is undone the moment the player gets off,
/// and again before the day ends, before saving and when going back to the title.
/// </summary>
public sealed partial class NpcActionExecutor
{
    /// <summary>
    /// Mod data key another mod can put on its mount to offer a seat to the companion.
    /// The value is "back,lift" in pixels: how far behind the player the seat is and how much higher or lower than
    /// a usual rider the companion sits. An empty value means 44 behind and the usual height.
    /// </summary>
    public const string SecondSeatKey = "Juxxan.ValleyBuddies/SecondSeat";

    /// <summary>
    /// Mod data key another mod can put on its mount when its saddle is not where a horse's is (a bicycle, a scooter).
    /// The value is "back,side,up,down" in pixels: how far back the companion sits when seen from the side, and how much
    /// higher than on a horse when seen from the side, from behind and from the front.
    /// </summary>
    public const string SaddleKey = "Juxxan.ValleyBuddies/Saddle";

    /// <summary>
    /// Mod data key another mod can put on its mount when part of it goes in front of a rider who looks at the camera
    /// (handlebars, a basket). The value is "top,rows": the rows of the facing-down cell that are drawn again over the rider.
    /// </summary>
    public const string SteedFrontKey = "Juxxan.ValleyBuddies/SteedFront";

    private const string RideSpokeKey = "ride_together_spoke_day";
    private const float RideReach = 12f;
    private const ulong RideJoinDelayTicks = 24;
    private const float SteedTicksPerFrame = 4.2f;
    /// <summary>Pixels between two steeds standing side by side so that neither covers the other.</summary>
    private const float SteedRoom = 104f;

    /// <summary>How high the seated companion is drawn, by the way they look: up, right, down, left.</summary>
    private static readonly int[] RideLift = { 30, 28, 32, 28 };
    /// <summary>The rise and fall of a rider through the six frames of the stride, as the game does with the player.</summary>
    private static readonly int[] RideBob = { 0, -4, -4, 0, 4, 4 };
    /// <summary>The piece of the mount sheet the game draws over a rider who looks at the camera: the head of the horse.</summary>
    private static readonly Rectangle SteedHeadSource = new(160, 96, 9, 15);

    private sealed class RideState
    {
        public bool Joined;
        public bool Pillion;
        public bool PassedThrough;
        public bool Sidling;
        public ulong Since;
        public ulong LastTick;
        public float Stride;
        public TemporaryAnimatedSprite? Steed;
        public TemporaryAnimatedSprite? SteedHead;
        public GameLocation? Place;
        public Texture2D? Pose;
        // What the mount says about its saddle, read once when the companion gets on
        public int SeatBack;
        public int SeatLiftSide;
        public int SeatLiftUp;
        public int SeatLiftDown;
        public int FrontTop;
        public int FrontRows;

        public int SeatLift(int facing) => facing switch { 0 => SeatLiftUp, 2 => SeatLiftDown, _ => SeatLiftSide };
    }

    private readonly Dictionary<string, RideState> _rides = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _ridesToEnd = new();

    private bool IsRidingOwnSteed(string npcName) => _rides.TryGetValue(npcName, out RideState? ride) && ride.Joined && !ride.Pillion;

    /// <summary>
    /// One step of riding together. Returns true when the companion is being carried on the player's mount,
    /// so the caller must not move them this tick.
    /// </summary>
    private bool TickRideWithOwner(NpcJob job, NPC npc, Farmer owner, ulong gameTick)
    {
        if (!Context.IsMainPlayer)
            return false;

        Horse? mount = owner.mount;
        bool together = npc.currentLocation != null && ReferenceEquals(npc.currentLocation, owner.currentLocation);
        bool wants = mount != null && together && !Game1.eventUp && !mount.dismounting.Value && mount.Sprite?.Texture != null
            && !job.Data.ContainsKey(SitSeatKey);

        if (!_rides.TryGetValue(npc.Name, out RideState? ride))
        {
            if (!wants)
                return false;
            ride = new RideState { Since = gameTick };
            _rides[npc.Name] = ride;
            _monitor?.Log($"[Ride] {npc.Name}: {owner.Name} got on a mount (tick {gameTick})", LogLevel.Trace);
        }

        ride.LastTick = gameTick;
        if (!wants)
        {
            _monitor?.Log($"[Ride] {npc.Name}: ride over (mount={mount != null}, together={together}, joined={ride.Joined}, tick {gameTick})", LogLevel.Trace);
            EndRide(npc.Name, npc, owner);
            return false;
        }

        if (!ride.Joined)
        {
            // Let the player settle on the saddle first, and only join from close by: no steed appears out of sight.
            if (gameTick < ride.Since + RideJoinDelayTicks || mount!.mounting.Value || Vector2.Distance(npc.Tile, owner.Tile) > RideReach)
                return false;
            ride.Joined = true;
            ride.Pillion = mount.modData.ContainsKey(SecondSeatKey) && !AnyoneElseOnSecondSeat(npc.Name, owner);
            ride.PassedThrough = npc.farmerPassesThrough;
            ReadSaddle(ride, mount);
            npc.farmerPassesThrough = true;
            npc.jumpWithoutSound(6f);
            npc.currentLocation?.playSound("dwop");
            SayRideLine(job, npc, owner, ride.Pillion);
            _monitor?.Log($"[Ride] {npc.Name}: riding too ({(ride.Pillion ? "second seat" : "own steed")}, tick {gameTick})", LogLevel.Trace);
        }

        if (ride.Pillion)
        {
            HoldSecondSeat(ride, npc, owner, mount!);
            return true;
        }

        ride.Sidling = SettleBesideOwner(npc, owner);
        DrawOwnSteed(ride, npc, mount!);
        return false;
    }

    /// <summary>
    /// Two riders at rest: the companion looks the same way as the player and, if the two steeds are drawn on top of each
    /// other, sidles away a few pixels per tick until there is room for both. Returns true while it is still sidling.
    /// </summary>
    private static bool SettleBesideOwner(NPC npc, Farmer owner)
    {
        if (owner.isMoving() || npc.isMoving() || npc.controller != null || npc.currentLocation == null)
            return false;

        npc.faceTowardFarmerTimer = 0;
        npc.faceTowardFarmer = false;
        float dx = npc.Position.X - owner.Position.X;
        float dy = npc.Position.Y - owner.Position.Y;
        if (Math.Abs(dx) >= SteedRoom || Math.Abs(dy) >= 44f)
        {
            if (npc.FacingDirection != owner.FacingDirection)
                npc.faceDirection(owner.FacingDirection);
            return false;
        }

        // Away from the player; when exactly on top, to the side the player is not looking at.
        int side = dx > 0.5f ? 1 : dx < -0.5f ? -1 : owner.FacingDirection == 1 ? -1 : 1;
        if (!TrySidle(npc, side) && !TrySidle(npc, -side))
            return false;
        return true;
    }

    private static bool TrySidle(NPC npc, int side)
    {
        const float step = 3f;
        float nextX = npc.Position.X + side * step;
        var ahead = new Point((int)((nextX + 32f + side * 30f) / 64f), npc.StandingPixel.Y / 64);
        if (!IsTileWalkable(npc.currentLocation!, ahead, npc))
            return false;
        npc.Position = new Vector2(nextX, npc.Position.Y);
        int facing = side > 0 ? 1 : 3;
        if (npc.FacingDirection != facing)
            npc.faceDirection(facing);
        return true;
    }

    private bool AnyoneElseOnSecondSeat(string npcName, Farmer owner)
    {
        foreach (KeyValuePair<string, RideState> other in _rides)
        {
            if (other.Value.Joined && other.Value.Pillion && !string.Equals(other.Key, npcName, StringComparison.OrdinalIgnoreCase)
                && _companions.TryGetValue(other.Key, out CompanionState? state) && state.FarmerId == owner.UniqueMultiplayerID)
                return true;
        }

        return false;
    }

    /// <summary>Carried on the player's mount: one seat behind, looking the same way, moving with the same stride.</summary>
    private static void HoldSecondSeat(RideState ride, NPC npc, Farmer owner, Horse mount)
    {
        (int back, int extraLift, int west) = ReadSecondSeat(mount);
        int facing = owner.FacingDirection;
        // Sideways the seat is behind along the mount; seen from the front or from behind the two riders overlap,
        // and the one further from the camera shows head and shoulders above the other.
        Vector2 seat = facing switch
        {
            1 => new Vector2(-back, 2f),
            3 => new Vector2(back + west, 2f),
            // The game draws a rider 16 pixels to the right of where a villager on the same spot is drawn.
            0 => new Vector2(16f, 20f),
            _ => new Vector2(16f, -20f),
        };
        // On a saddle that is higher than a horse's the passenger rises too, a little less than a rider alone would.
        int seatLift = facing is 0 or 2 ? Math.Max(0, ride.SeatLift(facing) - 4) : 0;
        npc.Halt();
        npc.controller = null;
        npc.addedSpeed = 0;
        npc.Position = owner.Position + seat;
        // A passenger looks where the mount goes: never turned towards the player, as a resting follower would be.
        npc.faceTowardFarmerTimer = 0;
        npc.faceTowardFarmer = false;
        if (npc.FacingDirection != facing)
            npc.faceDirection(facing);
        WearSeatedPose(ride, npc);
        int bob = owner.isMoving() && mount.Sprite != null ? RideBob[Math.Abs(mount.Sprite.currentAnimationIndex) % RideBob.Length] : 0;
        npc.drawOffset = new Vector2(0f, -(RideLift[facing % 4] + extraLift + seatLift) + bob);
        StillFrame(npc);
    }

    /// <summary>Reads <see cref="SaddleKey"/> and <see cref="SteedFrontKey"/> into the ride. A mount without them is a horse: all zero.</summary>
    private static void ReadSaddle(RideState ride, Horse mount)
    {
        ride.SeatBack = ride.SeatLiftSide = ride.SeatLiftUp = ride.SeatLiftDown = ride.FrontTop = ride.FrontRows = 0;
        if (mount.modData.TryGetValue(SaddleKey, out string? saddle) && !string.IsNullOrWhiteSpace(saddle))
        {
            string[] parts = saddle.Split(',');
            ride.SeatBack = ReadSeatNumber(parts, 0, -32, 32);
            ride.SeatLiftSide = ReadSeatNumber(parts, 1, -32, 32);
            ride.SeatLiftUp = ReadSeatNumber(parts, 2, -32, 32);
            ride.SeatLiftDown = ReadSeatNumber(parts, 3, -32, 32);
        }

        if (mount.modData.TryGetValue(SteedFrontKey, out string? front) && !string.IsNullOrWhiteSpace(front))
        {
            string[] parts = front.Split(',');
            ride.FrontTop = ReadSeatNumber(parts, 0, 0, 31);
            ride.FrontRows = ReadSeatNumber(parts, 1, 0, 32 - ride.FrontTop);
        }
    }

    private static int ReadSeatNumber(string[] parts, int index, int min, int max)
    {
        return index < parts.Length && int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? Math.Clamp(value, min, max)
            : 0;
    }

    /// <summary>
    /// "back,lift,west": pixels behind the rider, extra height, and how much further back the seat is when the mount
    /// looks west (the game draws a mount that looks west a little to the right of one that looks east).
    /// </summary>
    private static (int Back, int Lift, int West) ReadSecondSeat(Horse mount)
    {
        int back = 44, lift = 0, west = 0;
        if (mount.modData.TryGetValue(SecondSeatKey, out string? raw) && !string.IsNullOrWhiteSpace(raw))
        {
            string[] parts = raw.Split(',');
            if (parts.Length > 0 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int b))
                back = Math.Clamp(b, 16, 96);
            if (parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int l))
                lift = Math.Clamp(l, -32, 32);
            if (parts.Length > 2 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int w))
                west = Math.Clamp(w, -64, 64);
        }

        return (back, lift, west);
    }

    /// <summary>
    /// The companion's own steed: one picture, moved every tick under the companion, with the frames of the game's
    /// mount sheet (rows: facing down, sideways, facing up; first frame still, the next six in motion).
    /// It is drawn just behind the companion, as the game does with the player, and a horse that looks at the camera
    /// gets its head drawn over the rider.
    /// </summary>
    private static void DrawOwnSteed(RideState ride, NPC npc, Horse mount)
    {
        GameLocation? place = npc.currentLocation;
        Texture2D? sheet = mount.Sprite?.Texture;
        if (place == null || sheet == null)
            return;

        if (ride.Steed == null || ride.SteedHead == null || !ReferenceEquals(ride.Place, place) || !place.temporarySprites.Contains(ride.Steed))
        {
            RemoveSteed(ride);
            ride.Steed = NewSteedPiece();
            ride.SteedHead = NewSteedPiece();
            ride.Place = place;
            place.temporarySprites.Add(ride.Steed);
            place.temporarySprites.Add(ride.SteedHead);
        }

        int facing = npc.FacingDirection;
        bool moving = npc.isMoving() || ride.Sidling;
        ride.Stride = moving ? ride.Stride + (1f / SteedTicksPerFrame) : 0f;
        int step = (int)ride.Stride % 6;
        int row = facing switch { 2 => 0, 0 => 2, _ => 1 };
        int column = moving ? 1 + step : 0;
        int bob = moving ? RideBob[step] : 0;
        float depth = npc.StandingPixel.Y / 10000f;

        TemporaryAnimatedSprite steed = ride.Steed;
        steed.texture = sheet;
        steed.sourceRect = new Rectangle(column * 32, row * 32, 32, 32);
        steed.sourceRectStartingPos = new Vector2(steed.sourceRect.X, steed.sourceRect.Y);
        steed.flipped = facing == 3;
        // A saddle further back than a horse's: the steed is drawn that much ahead, so the companion stays where they stand.
        float ahead = facing == 1 ? ride.SeatBack : facing == 3 ? -ride.SeatBack : 0f;
        steed.position = npc.Position + new Vector2(-32f + ahead, -80f);
        steed.layerDepth = depth - 0.0002f;
        steed.timer = 0f;
        steed.currentNumberOfLoops = 0;

        TemporaryAnimatedSprite head = ride.SteedHead;
        // What goes over a rider who looks at the camera: the rows the mount asks for (handlebars), or else the horse's head.
        bool ownFront = facing == 2 && ride.FrontRows > 0;
        bool showHead = ownFront || (facing == 2 && sheet.Width >= SteedHeadSource.Right && sheet.Height >= SteedHeadSource.Bottom);
        head.texture = sheet;
        head.sourceRect = ownFront
            ? new Rectangle(steed.sourceRect.X, steed.sourceRect.Y + ride.FrontTop, 32, ride.FrontRows)
            : showHead ? SteedHeadSource : Rectangle.Empty;
        head.sourceRectStartingPos = new Vector2(head.sourceRect.X, head.sourceRect.Y);
        head.position = ownFront
            ? steed.position + new Vector2(0f, ride.FrontTop * 4f)
            : npc.Position + new Vector2(-32f + 48f, -24f);
        head.layerDepth = depth + 0.0002f;
        head.alpha = showHead ? 1f : 0f;
        head.timer = 0f;
        head.currentNumberOfLoops = 0;

        WearSeatedPose(ride, npc);
        npc.drawOffset = new Vector2(0f, -(RideLift[facing % 4] + ride.SeatLift(facing)) + bob);
        StillFrame(npc);
    }

    private static TemporaryAnimatedSprite NewSteedPiece() => new()
    {
        interval = 999999f,
        animationLength = 1,
        totalNumberOfLoops = 999999,
        scale = 4f,
        alpha = 1f,
        color = Color.White,
    };

    private static void RemoveSteed(RideState ride)
    {
        if (ride.Place != null)
        {
            if (ride.Steed != null)
                ride.Place.temporarySprites.Remove(ride.Steed);
            if (ride.SteedHead != null)
                ride.Place.temporarySprites.Remove(ride.SteedHead);
        }

        ride.Steed = null;
        ride.SteedHead = null;
        ride.Place = null;
    }

    /// <summary>
    /// The frame always belongs to the way the rider looks. A companion who stops keeps the last frame they walked with,
    /// which can be from another direction: on a mount that showed them sideways while the mount went north.
    /// </summary>
    private static void StillFrame(NPC npc)
    {
        if (npc.Sprite == null)
            return;
        if (npc.Sprite.CurrentAnimation != null)
            npc.Sprite.StopAnimation();
        int frame = npc.FacingDirection switch { 2 => 0, 1 => 4, 0 => 8, _ => 12 };
        if (npc.Sprite.currentFrame != frame)
        {
            npc.Sprite.currentFrame = frame;
            npc.Sprite.UpdateSourceRect();
        }
    }

    /// <summary>On a steed the companion keeps up with a rider: called after the usual follow speed is set.</summary>
    private void ApplyRidingSpeed(NPC npc, float dist)
    {
        if (!IsRidingOwnSteed(npc.Name))
            return;
        if (dist <= 2.5f)
        {
            npc.addedSpeed = 0;
            return;
        }

        int desired = dist > 8f ? 12 : dist > 4f ? 10 : 7;
        if (npc.controller?.pathToEndPoint != null && npc.controller.pathToEndPoint.Count <= 2)
            desired = Math.Min(desired, 4);
        npc.addedSpeed = Math.Clamp(desired - npc.speed, 0, 9);
    }

    private void EndRide(string npcName, NPC? npc, Farmer? owner)
    {
        if (!_rides.Remove(npcName, out RideState? ride))
            return;
        RemoveSteed(ride);
        DropSeatedPose(ride, npc);
        if (npc == null)
            return;
        npc.drawOffset = Vector2.Zero;
        if (!ride.Joined)
            return;
        npc.farmerPassesThrough = ride.PassedThrough;
        npc.addedSpeed = 0;
        if (ride.Pillion && owner?.currentLocation != null && ReferenceEquals(npc.currentLocation, owner.currentLocation))
        {
            Point free = FindPillionLanding(owner.currentLocation, owner, npc);
            npc.Position = new Vector2(free.X, free.Y) * 64f;
        }

        if (Context.IsWorldReady && npc.currentLocation != null)
            npc.jumpWithoutSound(4f);
    }

    /// <summary>
    /// Where the passenger steps down: two tiles from the mount, behind it first. The player lands on a tile next to
    /// the mount, so two tiles away the two never end up standing on the same spot.
    /// </summary>
    private static Point FindPillionLanding(GameLocation place, Farmer owner, NPC npc)
    {
        Point at = owner.TilePoint;
        Point back = owner.FacingDirection switch { 0 => new Point(0, 1), 1 => new Point(-1, 0), 2 => new Point(0, -1), _ => new Point(1, 0) };
        var side = new Point(back.Y, back.X);
        Point[] tries =
        {
            new(at.X + back.X * 2, at.Y + back.Y * 2),
            new(at.X + back.X * 2 + side.X, at.Y + back.Y * 2 + side.Y),
            new(at.X + back.X * 2 - side.X, at.Y + back.Y * 2 - side.Y),
            new(at.X + side.X * 2, at.Y + side.Y * 2),
            new(at.X - side.X * 2, at.Y - side.Y * 2),
            new(at.X - back.X * 2, at.Y - back.Y * 2),
        };
        foreach (Point tile in tries)
        {
            if (IsTileWalkable(place, tile, npc))
                return tile;
        }

        return GetAdjacentWalkableTile(place, at, at, npc);
    }

    /// <summary>Rides whose follow step stopped running (the companion went to do something else) are undone here.</summary>
    private void SweepStaleRides(ulong gameTick)
    {
        if (_rides.Count == 0)
            return;
        _ridesToEnd.Clear();
        foreach (KeyValuePair<string, RideState> ride in _rides)
        {
            if (gameTick > ride.Value.LastTick + 3 || gameTick < ride.Value.LastTick)
                _ridesToEnd.Add(ride.Key);
        }

        foreach (string name in _ridesToEnd)
        {
            _monitor?.Log($"[Ride] {name}: follow step stopped, ride undone (tick {gameTick}, last {_rides[name].LastTick})", LogLevel.Trace);
            NPC? npc = Game1.getCharacterFromName(name);
            Farmer? owner = _companions.TryGetValue(name, out CompanionState? state) ? Game1.GetPlayer(state.FarmerId) : null;
            EndRide(name, npc, owner);
        }
    }

    /// <summary>Before the day ends, before saving and at the title screen: no steed and no raised companion is left.</summary>
    public void ClearAllRides()
    {
        if (_rides.Count == 0)
            return;
        _ridesToEnd.Clear();
        _ridesToEnd.AddRange(_rides.Keys);
        foreach (string name in _ridesToEnd)
        {
            NPC? npc = Context.IsWorldReady ? Game1.getCharacterFromName(name) : null;
            EndRide(name, npc, null);
        }

        _rides.Clear();
    }

    /// <summary>One short line, at most once a day for each companion.</summary>
    private static void SayRideLine(NpcJob job, NPC npc, Farmer owner, bool secondSeat)
    {
        int today = Game1.Date.TotalDays;
        if (job.Data.TryGetValue(RideSpokeKey, out object? day) && day is int spoke && spoke == today)
            return;
        job.Data[RideSpokeKey] = today;
        int pick = 1 + Game1.random.Next(3);
        string key = secondSeat ? $"speech.ride_together.seat.{pick}" : $"speech.ride_together.steed.{pick}";
        npc.showTextAboveHead(I18n.Get(key, new { playerName = GrownChildRegistryService.ResolveFarmerAddressName(npc, owner) }), duration: 3200);
    }
}
