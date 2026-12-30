using System;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Evenings;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>From a little one to a grown child: the morning by the board, choosing what they are like, and seeing them for the first time.</summary>
internal static class GrownChildPromotion
{
    /// <param name="child">Null only when it is being looked at without any little one in the save.</param>
    internal static void Begin(Farmer owner, Child? child, int slotIndex) => Game1.activeClickableMenu = new GrowthRoom(owner, child, room =>
    {
        try
        {
            Game1.activeClickableMenu = child != null
                ? GrownChildCreatorMenu.CreateForPromotion(owner, child, slotIndex, profile => Complete(owner, child, slotIndex, profile), room)
                : GrownChildCreatorMenu.CreateForQaPreview(owner, null, room);
        }
        catch (Exception ex)
        {
            ModEntry.ModMonitor?.Log($"[GrownChildren] What a little one will be like could not be chosen: {ex}", LogLevel.Error);
            Game1.activeClickableMenu = null;
        }
    });

    /// <summary>The host makes the change, or it is asked for to the host; and then whoever has been chosen is seen by the board.</summary>
    internal static void Complete(Farmer owner, Child child, int slotIndex, GrownChildProfile profile)
    {
        // the little one is about to leave the save, and their stories with them
        string? tale = StoryMemory.Of(child).Favorite;
        if (Context.IsMainPlayer)
        {
            if (!GrownChildRegistryService.Instance.PromoteVanillaChild(owner, child, slotIndex, profile, out _))
                return;
            if (Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false) is { } grown)
                PutBeside(owner, grown);
        }
        else
        {
            ModEntry.MultiplayerSync?.SendChildProfileUpsertRequest(profile, isNewPromotion: true, slotIndex: slotIndex, sourceChildName: child.Name);
        }
        if (Game1.eventUp || Game1.activeClickableMenu != null)
            GoOn(profile);
        else
            Game1.activeClickableMenu = new GrowthRoom(owner, profile, tale, () => GoOn(profile));
    }

    /// <summary>Only when the player is really in their own home: growing up can also begin at the family panel, or on the island.</summary>
    private static void PutBeside(Farmer owner, NPC grown)
    {
        if (Utility.getHomeOfFarmer(owner) is not { } home || owner.currentLocation == null || !string.Equals(owner.currentLocation.NameOrUniqueName, home.NameOrUniqueName, StringComparison.OrdinalIgnoreCase))
            return;
        Point tile = NpcActionExecutor.GetAdjacentWalkableTile(home, owner.TilePoint, owner.TilePoint, grown);
        if (tile == Point.Zero)
            return;
        grown.controller = null;
        grown.temporaryController = null;
        grown.Halt();
        Game1.warpCharacter(grown, home.NameOrUniqueName, tile.ToVector2());
        grown.faceGeneralDirection(owner.Position);
    }

    private static void GoOn(GrownChildProfile profile)
    {
        if (!Context.IsWorldReady || !Context.IsMainPlayer)
            return;
        Game1.getCharacterFromName(profile.ChildNpcId, mustBeVillager: false)?.doEmote(Character.heartEmote);
        GrownChildHouseholdRoutineService.Instance.TriggerImmediateLivingMotionAfterPromotion(profile);
    }
}
