namespace ValleyBuddies.Handlers.Social;

using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.TerrainFeatures;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

public sealed class AdmireFarmHandler : INpcJobHandler
{
    /// <summary>How far the companion looks around for the water or a tree when they are away from the farm.</summary>
    private const int ViewRadius = 7;

    public JobKind Kind => JobKind.AdmireFarm;

    public void Tick(JobExecutionContext ctx)
    {
        var loc = ctx.Npc.currentLocation;
        if (loc == null) { ctx.Job.Done = true; return; }

        var state = ctx.Job.GetOrCreateState<AdmireFarmState>();
        Vector2 scenicTile = state.ScenicTile ??= FindView(ctx, loc);

        if (Vector2.Distance(ctx.Npc.Tile, scenicTile) > 2.0f)
        {
            if (!ctx.Job.Data.TryGetValue("admire_start_tick", out var stObj) || stObj is not ulong startTick)
            {
                startTick = ctx.GameTick;
                ctx.Job.Data["admire_start_tick"] = startTick;
            }
            if (ctx.GameTick < startTick + 480)
            {
                Point walkTile = ctx.Navigator.GetAdjacentWalkableTile(loc, scenicTile.ToPoint(), ctx.Npc.TilePoint);
                ctx.Navigator.MoveTowards(ctx.Job, ctx.Npc, loc, walkTile, ctx.GameTick);
                return;
            }

            // Too far or no way through: the view is just as good from here.
            ctx.Navigator.StopCleanly(ctx.Npc);
        }

        var player = ctx.Owner ?? Game1.player;
        ctx.Npc.controller = null;
        ctx.Npc.Halt();
        if (scenicTile == ctx.Npc.Tile && player != null)
            ctx.Npc.faceTowardFarmerForPeriod(4000, 3, false, player);
        else
            ctx.Npc.faceGeneralDirection(scenicTile * 64f);

        loc.playSound("healSound");
        ctx.Npc.shake(250);
        ctx.Npc.doEmote(Game1.random.NextDouble() > 0.5 ? 24 : 20); // Music or Heart
        player?.doEmote(32); // Smile

        try
        {
            NpcActionExecutor.TryAwardDailyActivityFriendship(player, ctx.Npc, "admire_farm", 15, 15);
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        ctx.Npc.showTextAboveHead(PlaceAwarePhrases.SayOneOf("admire", loc, "bubble.activity.admire_", 3, 1, 2), duration: 4000);
        ctx.RecordMemory(ctx.Npc.Name, PlaceAwarePhrases.IsOnFarm(loc)
            ? "We took a peaceful stroll admiring the beautiful flowers, crops, and lovely scenery on the farm."
            : "We stopped to take in the view together, in no hurry at all.");
        state.Admired = true;
        ctx.Job.Done = true;
    }

    /// <summary>What to stop and look at: the nearest crop, or the garden by the porch; away from the farm, the water or a tree close by.</summary>
    private static Vector2 FindView(JobExecutionContext ctx, GameLocation loc)
    {
        Vector2 here = ctx.Npc.Tile;
        var crop = loc.terrainFeatures.Pairs
            .Where(p => ctx.World.IsSafePlayableFarmTile(loc, p.Key) && p.Value is HoeDirt { crop: not null })
            .OrderBy(p => Vector2.Distance(here, p.Key))
            .FirstOrDefault();
        if (crop.Value != null)
            return crop.Key;

        if (loc is Farm farm)
        {
            Point porch = ctx.Navigator.GetSafePorchTile(farm);
            return new Vector2(porch.X + 3, porch.Y + 2);
        }

        Vector2 view = here;
        float nearest = float.MaxValue;
        for (int dx = -ViewRadius; dx <= ViewRadius; dx++)
        {
            for (int dy = -ViewRadius; dy <= ViewRadius; dy++)
            {
                Vector2 tile = here + new Vector2(dx, dy);
                float distance = Vector2.Distance(here, tile);
                if (distance < 1.5f || distance >= nearest)
                    continue;
                if (loc.isWaterTile((int)tile.X, (int)tile.Y)
                    || (loc.terrainFeatures.TryGetValue(tile, out TerrainFeature? feature) && feature is Tree or FruitTree))
                {
                    view = tile;
                    nearest = distance;
                }
            }
        }
        return view;
    }
}
