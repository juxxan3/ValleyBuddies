using System;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Monsters;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems;

/// <summary>
/// "Not today." Once a day, when the player would fall underground and the companion who follows them is close,
/// the companion pulls them back: some health, a moment of safety and the monsters pushed away.
/// It only acts on the local player, in the instant between the blow and the game noticing it, so the game's own
/// death scene and item loss never start. It needs no patch. The rest of the mod needs one line: <see cref="Register"/>.
/// </summary>
public static class CaveRescueModule
{
    private const string DayKey = "ValleyBuddies/CaveRescueDay";
    private const float Reach = 12f;
    private const float PushReach = 3.2f;
    private const int SafeMilliseconds = 3000;

    private static IMonitor? _monitor;

    public static void Register(IModHelper helper, IMonitor monitor)
    {
        _monitor = monitor;
        helper.Events.GameLoop.UpdateTicking += OnUpdateTicking;
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => ForgetFloor();
    }

    // ───────────── Smaller kindnesses: a shared lunch and a cheer when the floor is finally quiet ─────────────

    private const string SnackDayKey = "ValleyBuddies/CaveSnackDay";
    private const string SnackItem = "(O)196";                 // a salad: the lunch they had packed for themselves
    private const float SnackReach = 8f;

    private static string _floor = string.Empty;
    private static bool _floorHadMonsters;
    private static bool _floorCheered;

    private static void ForgetFloor()
    {
        _floor = string.Empty;
        _floorHadMonsters = false;
        _floorCheered = false;
        _momentFloor = string.Empty;
        _momentChecks = 0;
        _momentDone = false;
    }

    private static void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (!e.IsMultipleOf(30) || !Context.IsWorldReady || Game1.eventUp || Game1.killScreen)
            return;
        Farmer me = Game1.player;
        GameLocation? cave = me.currentLocation;
        if (cave == null || !NpcActionExecutor.IsUndergroundDangerLocation(cave))
        {
            if (_floor.Length > 0)
                ForgetFloor();
            return;
        }
        try
        {
            NPC? friend = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(me.UniqueMultiplayerID);
            if (friend == null || !ReferenceEquals(friend.currentLocation, cave) || CavePersonalityRegistry.ResolveProfile(friend).IsChildProtected)
                return;
            TryShareLunch(me, cave, friend);
            TryCheerQuietFloor(me, cave, friend);
            TryFloorMoment(me, cave, friend);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[CaveRescue] {ex}", LogLevel.Warn);
        }
    }

    /// <summary>Once a day, when the player is badly hurt, the companion hands over the lunch they had packed.</summary>
    private static void TryShareLunch(Farmer me, GameLocation cave, NPC friend)
    {
        if (me.health <= 0 || me.health >= me.maxHealth * .3f || !ValleyBuddies.Utilities.Moment.IsFree
            || Vector2.Distance(friend.Tile, me.Tile) > SnackReach)
            return;
        string today = Game1.Date.TotalDays.ToString();
        if (me.modData.TryGetValue(SnackDayKey, out string? day) && day == today)
            return;
        me.modData[SnackDayKey] = today;

        Item lunch = ItemRegistry.Create(SnackItem);
        if (!me.addItemToInventoryBool(lunch))
            Game1.createItemDebris(lunch, me.getStandingPosition(), me.FacingDirection, cave);
        friend.faceGeneralDirection(me.getStandingPosition());
        friend.doEmote(20);
        string name = GrownChildRegistryService.ResolveFarmerAddressName(friend, me);
        NpcActionExecutor.ShowSafeBubble(friend, $"cave.lunch.v{1 + Game1.random.Next(3)}", new { playerName = name, npcName = friend.displayName }, duration: 3600);
    }

    /// <summary>On a floor that only opens when every monster is gone, the companion cheers the moment it falls quiet.</summary>
    private static void TryCheerQuietFloor(Farmer me, GameLocation cave, NPC friend)
    {
        if (cave is not StardewValley.Locations.MineShaft shaft || !shaft.mustKillAllMonstersToAdvance())
            return;
        string floor = cave.NameOrUniqueName ?? string.Empty;
        if (floor != _floor)
        {
            _floor = floor;
            _floorHadMonsters = false;
            _floorCheered = false;
        }
        if (_floorCheered)
            return;

        bool anyMonster = false;
        for (int i = 0; i < cave.characters.Count; i++)
        {
            if (cave.characters[i] is Monster monster && monster.Health > 0)
            {
                anyMonster = true;
                break;
            }
        }
        if (anyMonster)
        {
            _floorHadMonsters = true;
            return;
        }
        if (!_floorHadMonsters)
            return;

        _floorCheered = true;
        friend.doEmote(32);
        friend.jump();
        string name = GrownChildRegistryService.ResolveFarmerAddressName(friend, me);
        NpcActionExecutor.ShowSafeBubble(friend, $"cave.quiet.v{1 + Game1.random.Next(3)}", new { playerName = name, npcName = friend.displayName }, duration: 3600);
    }

    // ───────────── One remark per floor: a chest, a new depth reached together, or something big ahead ─────────────

    private const string DepthKey = "ValleyBuddies/CaveDepthCheered";
    private const int MomentDelayChecks = 8;                   // about four seconds after arriving, once the first lines are said
    private const int MineBottom = 120;

    private static string _momentFloor = string.Empty;
    private static int _momentChecks;
    private static bool _momentDone;

    /// <summary>A few seconds after arriving on a floor, the companion notices the one thing worth saying about it.</summary>
    private static void TryFloorMoment(Farmer me, GameLocation cave, NPC friend)
    {
        if (cave is not StardewValley.Locations.MineShaft shaft)
            return;
        string floor = cave.NameOrUniqueName ?? string.Empty;
        if (floor != _momentFloor)
        {
            _momentFloor = floor;
            _momentChecks = 0;
            _momentDone = false;
        }
        if (_momentDone || ++_momentChecks < MomentDelayChecks || !ValleyBuddies.Utilities.Moment.IsFree)
            return;
        _momentDone = true;

        string name = GrownChildRegistryService.ResolveFarmerAddressName(friend, me);
        int level = shaft.mineLevel;
        int shown = level > MineBottom ? level - MineBottom : level;
        int step = level > MineBottom ? 25 : 10;

        foreach (StardewValley.Object thing in cave.objects.Values)
        {
            if (thing is StardewValley.Objects.Chest)
            {
                friend.doEmote(16);
                NpcActionExecutor.ShowSafeBubble(friend, $"cave.treasure.v{1 + Game1.random.Next(3)}", new { playerName = name, npcName = friend.displayName }, duration: 3600);
                return;
            }
        }

        int cheered = me.modData.TryGetValue(DepthKey, out string? text) && int.TryParse(text, out int best) ? best : 0;
        if (shown > 0 && shown % step == 0 && level > cheered)
        {
            me.modData[DepthKey] = level.ToString();
            friend.doEmote(32);
            friend.jump();
            NpcActionExecutor.ShowSafeBubble(friend, $"cave.milestone.v{1 + Game1.random.Next(3)}", new { playerName = name, npcName = friend.displayName, floor = shown }, duration: 3600);
            return;
        }

        int big = Math.Max(250, me.maxHealth * 2);
        for (int i = 0; i < cave.characters.Count; i++)
        {
            if (cave.characters[i] is Monster monster && monster.Health > 0 && monster.MaxHealth >= big)
            {
                friend.faceGeneralDirection(monster.getStandingPosition());
                friend.doEmote(8);
                NpcActionExecutor.ShowSafeBubble(friend, $"cave.bigfoe.v{1 + Game1.random.Next(3)}", new { playerName = name, npcName = friend.displayName }, duration: 3600);
                return;
            }
        }
    }

    private static void OnUpdateTicking(object? sender, UpdateTickingEventArgs e)
    {
        if (!Context.IsWorldReady)
            return;
        Farmer me = Game1.player;
        if (me.health > 0 || Game1.killScreen || Game1.eventUp)
            return;
        try
        {
            TryRescue(me);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[CaveRescue] {ex}", LogLevel.Warn);
        }
    }

    private static void TryRescue(Farmer me)
    {
        GameLocation? cave = me.currentLocation;
        if (cave == null || !NpcActionExecutor.IsUndergroundDangerLocation(cave))
            return;
        string today = Game1.Date.TotalDays.ToString();
        if (me.modData.TryGetValue(DayKey, out string? day) && day == today)
            return;
        NPC? friend = NpcActionExecutor.Instance.GetActiveFollowerForPlayer(me.UniqueMultiplayerID);
        if (friend == null || !ReferenceEquals(friend.currentLocation, cave) || Vector2.Distance(friend.Tile, me.Tile) > Reach)
            return;
        if (CavePersonalityRegistry.ResolveProfile(friend).IsChildProtected)
            return;

        me.modData[DayKey] = today;
        me.health = Math.Max(1, (int)(me.maxHealth * .35f));
        me.temporarilyInvincible = true;
        me.temporaryInvincibilityTimer = 0;
        me.currentTemporaryInvincibilityDuration = SafeMilliseconds;
        me.flashDuringThisTemporaryInvincibility = true;

        if (Context.IsMainPlayer)                              // monsters belong to the host
        {
            foreach (NPC character in cave.characters)
            {
                if (character is not Monster monster || Vector2.Distance(monster.Tile, me.Tile) > PushReach)
                    continue;
                Vector2 away = monster.Position - me.Position;
                if (away == Vector2.Zero)
                    away = new Vector2(0f, -1f);
                away.Normalize();
                monster.setTrajectory((int)(away.X * 14f), (int)(-away.Y * 14f));
                monster.stunTime.Value = Math.Max(monster.stunTime.Value, 1500);
            }
        }

        cave.playSound("healSound");
        cave.playSound("parry");
        friend.doEmote(16);
        string name = GrownChildRegistryService.ResolveFarmerAddressName(friend, me);
        NpcActionExecutor.ShowSafeBubble(friend, $"cave.rescue.v{1 + Game1.random.Next(3)}", new { playerName = name, npcName = friend.displayName }, duration: 3600);
        Game1.addHUDMessage(new HudNotice(I18n.Get("cave.rescue.hud", new { npcName = friend.displayName })) { noIcon = true });
    }
}
