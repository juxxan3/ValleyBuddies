using System;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Execution;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>The child with the backpack on, the morning of the trip. Not a neighbor: nobody recruits or gifts this figure.</summary>
internal sealed class TravelFarewellNpc : NPC
{
    public TravelFarewellNpc(AnimatedSprite sprite, Vector2 position, string map, string name)
        : base(sprite, position, map, 2, name, null, eventActor: false)
    {
    }

    public override bool IsVillager => false;

    public override bool checkAction(Farmer who, GameLocation l)
    {
        if (!who.IsLocalPlayer || !who.CanMove || Game1.activeClickableMenu != null)
            return false;
        Halt();
        controller = null;
        faceGeneralDirection(who.Position);
        GrownChildTravelService.Instance.TalkAtFarewell(this);
        return true;
    }
}

/// <summary>
/// v10.0.0 The walk to the stop. On the morning of the trip the child waits by the door of their home on the farm, says
/// goodbye when the farmer steps out and walks to the road instead of simply not being there.
/// Single player only (like the guest), nothing is saved: a farmer who sleeps in or leaves by another door misses it.
/// </summary>
public sealed partial class GrownChildTravelService
{
    public const string FarewellNpcId = "VB_Child_TravelFarewell";
    private const int FarewellLines = 6;
    private const int FarewellTalkLines = 4;
    private const int FarewellLastTime = 900;
    private const float FarewellSeenTiles = 14f;
    private const ulong FarewellPauseTicks = 210UL;

    private TravelFarewellNpc? _farewellNpc;
    private string _farewellChildId = string.Empty;
    private ulong _farewellWalkTick;
    private bool _farewellWalking;
    private bool _farewellTalked;

    private void ResetFarewellRuntime()
    {
        _farewellChildId = string.Empty;
        _farewellWalkTick = 0UL;
        _farewellWalking = false;
        _farewellTalked = false;
    }

    /// <summary>Called at dawn for a trip that starts today.</summary>
    private bool PlanFarewell(TravelTrip trip)
    {
        if (Game1.IsMultiplayer || _farewellChildId.Length > 0 || !IsQuietDay())
            return false;
        _farewellChildId = trip.ChildNpcId;
        return true;
    }

    private void RemoveFarewellNpc()
    {
        var npc = _farewellNpc;
        _farewellNpc = null;
        if (npc == null)
            return;
        npc.controller = null;
        GrownChildNavigationService.Instance.ClearWatch(FarewellNpcId, npc);
        npc.currentLocation?.characters.Remove(npc);
        if (Context.IsWorldReady)
            Game1.getFarm()?.characters.Remove(npc);
    }

    /// <param name="announce">The child is on the road now (walked away, or was not seen off in time): the notice held back at dawn is shown.</param>
    private void EndFarewell(bool announce = false)
    {
        if (announce && TryGetChild(_farewellChildId, out var profile))
            Notify("grown_child.travel.hud.left", new { childName = profile.DisplayName });
        RemoveFarewellNpc();
        ResetFarewellRuntime();
    }

    /// <summary>The door of the child's own cottage when it stands on the farm; otherwise the porch of the family house.</summary>
    private static Point FindFarewellTile(Farm farm, GrownChildProfile profile)
    {
        string cottage = profile.AssignedCottageIndoorsName ?? string.Empty;
        if (cottage.Length > 0)
        {
            foreach (var b in farm.buildings)
            {
                if (b == null || !string.Equals(b.GetIndoorsName(), cottage, StringComparison.OrdinalIgnoreCase))
                    continue;
                Point door = b.getPointForHumanDoor();
                foreach (var (dx, dy) in new[] { (0, 1), (1, 1), (-1, 1), (0, 2), (1, 2), (-1, 2) })
                {
                    var p = new Point(door.X + dx, door.Y + dy);
                    if (CanStand(farm, p))
                        return p;
                }
            }
        }
        return FindPorchTile(farm);
    }

    private void TickFarewell(ulong ticks)
    {
        if (_farewellChildId.Length == 0)
            return;
        if (!IsEnabled || Game1.IsMultiplayer || Game1.timeOfDay >= FarewellLastTime || !TryGetChild(_farewellChildId, out var profile))
        {
            EndFarewell(announce: true);
            return;
        }
        var farm = Game1.getFarm();
        if (Game1.eventUp || farm == null)
            return;

        var npc = _farewellNpc;
        if (npc == null)
        {
            if (Game1.currentLocation != farm || Game1.activeClickableMenu != null)
                return;
            Point exit = FindExitTile(farm);
            Point start = FindFarewellTile(farm, profile);
            if (exit == Point.Zero || !CanStand(farm, start))
            {
                EndFarewell(announce: true);
                return;
            }
            npc = new TravelFarewellNpc(new AnimatedSprite($"Characters/{profile.ChildNpcId}", 0, 16, 32),
                new Vector2(start.X * 64f, start.Y * 64f), farm.NameOrUniqueName, FarewellNpcId)
            {
                displayName = profile.DisplayName,
                SimpleNonVillagerNPC = true,
                Portrait = GrownChildPortraitBankService.Instance.LoadOrFallbackPortrait(profile),
                farmerPassesThrough = true
            };
            farm.addCharacter(npc);
            npc.faceDirection(2);
            _farewellNpc = npc;
            return;
        }

        if (Game1.currentLocation != farm)
        {
            EndFarewell(announce: true); // nobody is watching: the child is simply on the road
            return;
        }
        if (Game1.activeClickableMenu != null || Game1.dialogueUp)
            return;

        if (!_farewellWalking)
        {
            // Waits until the farmer is close enough to see the goodbye, then lingers a moment before turning away
            if (_farewellWalkTick == 0UL)
            {
                if (Vector2.Distance(Game1.player.Tile, npc.Tile) > FarewellSeenTiles)
                    return;
                npc.faceGeneralDirection(Game1.player.Position);
                npc.showTextAboveHead(T($"farewell.{1 + _strollRng.Next(FarewellLines)}", new
                {
                    parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, Game1.player)
                }), duration: 3200);
                npc.jump(4f);
                _farewellWalkTick = ticks + FarewellPauseTicks;
                return;
            }
            if (ticks < _farewellWalkTick)
            {
                npc.faceGeneralDirection(Game1.player.Position);
                return;
            }
            _farewellWalking = true;
        }

        Point goal = FindExitTile(farm);
        bool arrived = Math.Abs(npc.TilePoint.X - goal.X) + Math.Abs(npc.TilePoint.Y - goal.Y) <= 2;
        if (arrived)
        {
            Game1.playSound("leafrustle");
            EndFarewell(announce: true);
            return;
        }
        if (npc.controller == null && !GrownChildNavigationService.Instance.TryAssignPath(npc, farm, goal, maxExpansions: 12000))
            EndFarewell(announce: true);
    }

    /// <summary>The farmer caught up for one more word: a line with the portrait, and the walk goes on afterwards.</summary>
    internal void TalkAtFarewell(NPC npc)
    {
        if (!TryGetChild(_farewellChildId, out var profile))
            return;
        string key = _farewellTalked ? "farewell.talk.again" : $"farewell.talk.{1 + _strollRng.Next(FarewellTalkLines)}";
        _farewellTalked = true;
        NpcActionExecutor.MarkVbDialogueOpened();
        Game1.DrawDialogue(new Dialogue(npc, null, T(key, new
        {
            parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(profile, Game1.player)
        })));
    }
}
