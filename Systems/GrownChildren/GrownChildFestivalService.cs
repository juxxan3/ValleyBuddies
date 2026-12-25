using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// v9.4.1 Grown children attend the real festivals of the valley (Egg Festival, Flower Dance, Luau, Moonlight Jellies,
/// Fair, Spirit's Eve, Ice Festival, Winter Star) next to their partner, their other parent, a friend or their family.
/// - 0 Harmony patches and 0 hardcoded tiles: a free and open spot is searched on whatever festival map is loaded,
///   so the yearly vanilla variants and the maps of other mods work the same.
/// - Actors are local to the festival event of each player (like every vanilla festival actor): nothing is saved,
///   nothing is synced and the game discards them when the festival ends, so this is safe in Co-op for every player.
/// </summary>
public sealed class GrownChildFestivalService
{
    public static GrownChildFestivalService Instance { get; } = new();

    private const ulong ScanIntervalTicks = 20UL;
    private const int MinActorsOnStage = 3;
    private const int MaxSearchRadius = 6;
    private const int GreetDistanceTiles = 4;
    private const int EmoteHeart = 20;
    private const int EmoteHappy = 32;

    private sealed class SpotState
    {
        public string AnchorName = string.Empty;
        public int BaseFacing = 2;
        public bool Greeted;
        public ulong NextIdleTick;
    }

    // Weak keys: the state disappears together with the festival actor, there is nothing to purge by hand
    private readonly ConditionalWeakTable<NPC, SpotState> _stateByActor = new();

    private GrownChildFestivalService() { }

    /// <summary>True while the local player is inside a festival where grown children may appear.</summary>
    private static bool TryGetFestival(out Event festival)
    {
        festival = null!;
        if (!Context.IsWorldReady || Game1.currentLocation == null || Game1.CurrentEvent is not { isFestival: true } current)
            return false;
        if (ModEntry.Config?.EnableMod == false || ModEntry.Config?.EnableGrownChildren == false)
            return false;
        if (!GrownChildRegistryService.Instance.IsSystemActive || current.actors.Count < MinActorsOnStage)
            return false;
        festival = current;
        return true;
    }

    public void Update(ulong gameTick)
    {
        if (gameTick % ScanIntervalTicks != 0 || !TryGetFestival(out var festival))
            return;

        foreach (var profile in GrownChildRegistryService.Instance.GetAllProfiles())
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.ChildNpcId))
                continue;

            RemoveToddlerCopy(festival, profile);
            var actor = FindActor(festival, profile.ChildNpcId);
            if (actor == null)
                TryPlaceChild(festival, profile);
            else
                UpdateIdle(festival, profile, actor, gameTick);
        }
    }

    /// <summary>
    /// The game brings every toddler of the farmer to the festival next to their spouse, including the hidden source toddler of
    /// a child who already grew up. Only that temporary festival copy is removed; younger siblings stay.
    /// </summary>
    private static void RemoveToddlerCopy(Event festival, GrownChildProfile profile)
    {
        string sourceName = (profile.SourceChildName ?? string.Empty).Trim();
        if (sourceName.Length == 0)
            return;
        for (int i = festival.actors.Count - 1; i >= 0; i--)
        {
            if (festival.actors[i] is StardewValley.Characters.Child toddler
                && toddler.idOfParent.Value == profile.OwnerFarmerId
                && string.Equals(toddler.Name?.Trim(), sourceName, StringComparison.OrdinalIgnoreCase))
                festival.actors.RemoveAt(i);
        }
    }

    private static NPC? FindActor(Event festival, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        foreach (var actor in festival.actors)
        {
            if (string.Equals(actor.Name, name, StringComparison.OrdinalIgnoreCase))
                return actor;
        }
        return null;
    }

    private void TryPlaceChild(Event festival, GrownChildProfile profile)
    {
        // The real child must exist in the world (a profile without NPC is being repaired by the registry)
        if (Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false) == null)
            return;

        foreach (string anchorName in EnumerateAnchors(profile))
        {
            var anchor = FindActor(festival, anchorName);
            if (anchor == null || anchor.IsInvisible || !TryFindOpenSpot(festival, anchor.TilePoint, profile, out Point spot))
                continue;
            AddActor(festival, profile, spot, anchor);
            return;
        }
    }

    /// <summary>Whom this child likes to stand next to, first choice first. Siblings start from different people.</summary>
    private static IEnumerable<string> EnumerateAnchors(GrownChildProfile profile)
    {
        if (profile.IsMarried)
            yield return profile.PartnerNpcId;

        var owner = Game1.GetPlayer(profile.OwnerFarmerId, onlyOnline: false);
        string spouse = owner?.spouse ?? string.Empty;
        if (profile.SlotIndex % 2 == 0)
            yield return spouse;

        string[] friends = profile.PersonalityArchetype switch
        {
            "Adventurous" => new[] { "Abigail", "Alex", "Marlon" },
            "Scholarly" => new[] { "Penny", "Maru", "Harvey" },
            "Shy" => new[] { "Leah", "Emily", "Linus" },
            "Playful" => new[] { "Sam", "Vincent", "Jas" },
            _ => new[] { "Evelyn", "Marnie", "Gus" }
        };
        for (int i = 0; i < friends.Length; i++)
            yield return friends[(i + profile.SlotIndex) % friends.Length];

        yield return spouse;
        yield return "Lewis";
        yield return "Robin";
        yield return "Pierre";
    }

    /// <summary>
    /// Nearest open tile around the anchor: visible, walkable, dry and with its eight neighbours free,
    /// so a child can never block a path or hide behind a wall.
    /// </summary>
    private static bool TryFindOpenSpot(Event festival, Point anchor, GrownChildProfile profile, out Point spot)
    {
        var location = Game1.currentLocation;
        int start = Math.Abs((profile.SlotIndex * 5) + Game1.dayOfMonth);
        for (int radius = 2; radius <= MaxSearchRadius; radius++)
        {
            int steps = radius * 8;
            for (int i = 0; i < steps; i++)
            {
                double angle = Math.PI * 2d * ((i + start) % steps) / steps;
                var tile = new Point(anchor.X + (int)Math.Round(Math.Cos(angle) * radius), anchor.Y + (int)Math.Round(Math.Sin(angle) * radius));
                if (IsOpenSpot(festival, location, tile) && IsSameGround(location, anchor, tile))
                {
                    spot = tile;
                    return true;
                }
            }
        }
        spot = Point.Zero;
        return false;
    }

    private static bool IsOpenSpot(Event festival, GameLocation location, Point tile)
    {
        if (location.getTileIndexAt(tile.X, tile.Y, "Front") != -1 || location.getTileIndexAt(tile.X, tile.Y - 1, "Front") != -1
            || location.getTileIndexAt(tile.X, tile.Y, "AlwaysFront") != -1 || location.getTileIndexAt(tile.X, tile.Y - 1, "AlwaysFront") != -1)
            return false;

        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                if (!IsWalkable(location, new Point(tile.X + dx, tile.Y + dy)))
                    return false;
            }
        }

        var area = new Rectangle((tile.X - 1) * 64, (tile.Y - 1) * 64, 192, 192);
        foreach (var actor in festival.actors)
        {
            if (Math.Abs(actor.TilePoint.X - tile.X) <= 1 && Math.Abs(actor.TilePoint.Y - tile.Y) <= 1)
                return false;
        }
        foreach (var prop in festival.festivalProps)
        {
            if (prop.isColliding(area))
                return false;
        }
        foreach (var prop in festival.props)
        {
            if (prop.GetBoundingBox().Intersects(area))
                return false;
        }
        foreach (var farmer in location.farmers)
        {
            if (Math.Abs(farmer.TilePoint.X - tile.X) <= 1 && Math.Abs(farmer.TilePoint.Y - tile.Y) <= 1)
                return false;
        }
        return true;
    }

    private static bool IsWalkable(GameLocation location, Point tile)
    {
        return location.isTileOnMap(tile.X, tile.Y)
            && location.getTileIndexAt(tile.X, tile.Y, "Back") != -1
            && location.getTileIndexAt(tile.X, tile.Y, "Buildings") == -1
            && !location.isWaterTile(tile.X, tile.Y)
            && location.isTilePassable(new Vector2(tile.X, tile.Y));
    }

    /// <summary>The straight line to the anchor must be walkable: never across a fence, a river or a cliff.</summary>
    private static bool IsSameGround(GameLocation location, Point from, Point to)
    {
        int steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        for (int i = 1; i < steps; i++)
        {
            var tile = new Point(
                from.X + (int)Math.Round((to.X - from.X) * i / (double)steps),
                from.Y + (int)Math.Round((to.Y - from.Y) * i / (double)steps));
            if (!IsWalkable(location, tile))
                return false;
        }
        return true;
    }

    private void AddActor(Event festival, GrownChildProfile profile, Point spot, NPC anchor)
    {
        string id = profile.ChildNpcId;
        int facing = ResolveFacing(spot, anchor.TilePoint);
        // Moonlight Jellies: once everybody is on the docks, they all look at the sea
        bool isWatchingSea = festival.isSpecificFestival("summer28") && Game1.currentLocation.Name == "Beach";
        if (isWatchingSea)
            facing = 2;

        var actor = new NPC(
            new AnimatedSprite($"Characters\\{id}", 0, 16, 32),
            new Vector2(spot.X * 64, spot.Y * 64),
            Game1.currentLocation.Name,
            facing,
            id,
            Game1.content.Load<Microsoft.Xna.Framework.Graphics.Texture2D>($"Portraits\\{id}"),
            eventActor: true)
        {
            currentLocation = Game1.currentLocation
        };
        actor.faceDirection(facing);

        var lines = Game1.content.Load<Dictionary<string, string>>($"Characters\\Dialogue\\{id}");
        if (lines.TryGetValue($"{Game1.currentSeason}_{Game1.dayOfMonth}", out string? line) && !string.IsNullOrWhiteSpace(line))
            actor.setNewDialogue(new Dialogue(actor, null, line));

        festival.actors.Add(actor);
        _stateByActor.AddOrUpdate(actor, new SpotState
        {
            AnchorName = anchor.Name,
            BaseFacing = facing,
            // After the ceremony starts (no player control) they already said hello
            Greeted = !festival.playerControlSequence || isWatchingSea
        });
        ModEntry.ModMonitor?.Log($"[GrownChildren][Festival] {profile.DisplayName} joins the festival at ({spot.X},{spot.Y}) next to {anchor.Name}.", LogLevel.Trace);
    }

    private static int ResolveFacing(Point from, Point to)
    {
        int dx = to.X - from.X, dy = to.Y - from.Y;
        if (Math.Abs(dx) >= Math.Abs(dy))
            return dx >= 0 ? 1 : 3;
        return dy >= 0 ? 2 : 0;
    }

    /// <summary>Small signs of life: they notice their parent, look around and share a look with whoever they came with.</summary>
    private void UpdateIdle(Event festival, GrownChildProfile profile, NPC actor, ulong gameTick)
    {
        if (!_stateByActor.TryGetValue(actor, out var state) || !festival.playerControlSequence
            || Game1.activeClickableMenu != null || Game1.dialogueUp || festival.festivalTimer > 0)
            return;

        var player = Game1.player;
        int distance = Math.Max(Math.Abs(player.TilePoint.X - actor.TilePoint.X), Math.Abs(player.TilePoint.Y - actor.TilePoint.Y));
        if (distance <= GreetDistanceTiles && !state.Greeted && !Game1.fadeToBlack && !Game1.globalFade)
        {
            state.Greeted = true;
            state.NextIdleTick = gameTick + 420UL;
            actor.faceDirection(ResolveFacing(actor.TilePoint, player.TilePoint));
            if (player.UniqueMultiplayerID == profile.OwnerFarmerId)
            {
                actor.jump();
                string greeting = $"grown_child.greeting.pers.{(profile.PersonalityArchetype ?? "cozy").ToLowerInvariant()}.v2";
                actor.showTextAboveHead(I18n.Get(greeting, new { parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, player) }));
            }
            else
            {
                actor.doEmote(EmoteHappy);
            }
            return;
        }

        if (gameTick < state.NextIdleTick)
            return;
        state.NextIdleTick = gameTick + 260UL + (ulong)Game1.random.Next(220);

        if (distance <= 2)
        {
            actor.faceDirection(ResolveFacing(actor.TilePoint, player.TilePoint));
            return;
        }

        var anchor = FindActor(festival, state.AnchorName);
        int roll = Game1.random.Next(6);
        if (roll == 0 && anchor != null)
        {
            actor.faceDirection(ResolveFacing(actor.TilePoint, anchor.TilePoint));
            bool isCouple = profile.IsMarried && string.Equals(anchor.Name, profile.PartnerNpcId, StringComparison.OrdinalIgnoreCase);
            actor.doEmote(isCouple ? EmoteHeart : EmoteHappy);
            if (isCouple)
                anchor.doEmote(EmoteHeart);
            return;
        }
        actor.faceDirection(roll <= 3 ? state.BaseFacing : Game1.random.Next(4));
    }
}
