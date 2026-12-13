using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;
using ValleyBuddies.Systems;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Execution;

public sealed partial class NpcActionExecutor
{
    /// <summary>
    /// Evaluates organic tender companion moments during exploration and indoor time.
    /// Called per tick in TickFollow loop.
    /// </summary>
    public void TickCompanionTenderMoments(NpcJob job, NPC npc, CompanionState comp, Farmer player, ulong gameTick)
    {
        if (_config?.EnableCompanionTenderMoments == false) return;
        if (comp.IsRecoveringBreath || comp.IsFleeingBomb || comp.CurrentCaveCombatTarget != null) return;
        if (npc.isSleeping.Value) return;

        var loc = npc.currentLocation;
        if (loc == null || loc != player.currentLocation) return;

        // 1. "¡Vi esto y pensé en ti!" (Surprise gift in nature, 4+♥, 1/4 días + 10% diario)
        if (!comp.DidSurpriseGiftToday
            && !_receivedNatureSurpriseGiftToday.Contains(player.UniqueMultiplayerID)
            && Game1.timeOfDay >= 800
            && comp.Hearts >= 4
            && loc.IsOutdoors)
        {
            bool isWildMap = loc is Forest or Mountain or Beach || loc.NameOrUniqueName.Contains("Backwoods") || loc.NameOrUniqueName.Contains("Woods");
            if (isWildMap && gameTick % 1800 == 0
                && ValleyBuddies.Systems.LivingEvents.ValleyPacingDirector.Instance.TryRollDailyNatureSurpriseGift(player.UniqueMultiplayerID, Game1.Date.TotalDays))
            {
                TriggerSurpriseGift(npc, comp, player, loc);
                return;
            }
        }

        // 2. Cuidado cuando estás agotado (< 25% energía, 1/day)
        if (!comp.DidTiredCareToday && player.Stamina < player.MaxStamina * 0.25f && (loc.IsOutdoors || loc is Farm))
        {
            TriggerTiredCare(npc, comp, player, loc);
            return;
        }

        // 3. Contemplar el atardecer juntos (17:30 – 18:50 en Beach, Mountain, Forest, Woods o Isla despejada)
        if (!comp.DidSunsetMomentToday && Game1.timeOfDay >= 1730 && Game1.timeOfDay <= 1850
            && !LocationClimateHelper.IsRainingEffectively(loc) && !LocationClimateHelper.IsSnowingEffectively(loc))
        {
            bool isSunsetMap = loc is Beach or Mountain or Forest
                || LocationClimateHelper.IsTropicalOrIsland(loc)
                || loc.NameOrUniqueName.Contains("Woods");
            if (isSunsetMap && Vector2.Distance(npc.Tile, player.Tile) <= 5.5f)
            {
                // Track if player stood still for >= 240 ticks (4.0s)
                if (Vector2.Distance(player.Position, comp.LastSunsetStillPos) < 4f)
                {
                    comp.PlayerStillTicks++;
                    if (comp.PlayerStillTicks >= 240)
                    {
                        TriggerSunsetMoment(npc, comp, player, loc);
                        return;
                    }
                }
                else
                {
                    comp.LastSunsetStillPos = player.Position;
                    comp.PlayerStillTicks = 0;
                }
            }
        }

        // 4. Momento acogedor en lluvia o nieve (1/day; jamás comentarios de frío/nieve en clima cálido/tropical/desierto)
        if (!comp.DidWeatherCozyToday && !LocationClimateHelper.IsWarmClimate(loc)
            && (LocationClimateHelper.IsRainingEffectively(loc) || LocationClimateHelper.IsSnowingEffectively(loc)))
        {
            if (gameTick % 600 == 0 && Game1.random.NextDouble() < 0.25)
            {
                int v = Game1.random.Next(1, 3);
                string weatherLine = I18n.Get($"companion.weather.cozy.v{v}", new { playerName = Systems.GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, player), npcName = npc.displayName });
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, weatherLine, 3500);
                npc.doEmote(20);
                comp.DidWeatherCozyToday = true;
                return;
            }
        }

        // 5. Bebida calentita nocturna en casa (>= 20:00 en FarmHouse/Cabin, 1/noche)
        if (!comp.DidNightWarmDrinkTonight && Game1.timeOfDay >= 2000 && (loc is FarmHouse || loc.NameOrUniqueName.Contains("Cabin")))
        {
            Point kitchenSpot = loc is FarmHouse fh ? fh.getKitchenStandingSpot() : new Point(7, 24);
            float distToKitchen = Vector2.Distance(npc.TilePoint.ToVector2(), kitchenSpot.ToVector2());

            if (distToKitchen <= 4.0f && gameTick % 1200 == 0 && Game1.random.NextDouble() < 0.12)
            {
                TriggerNightWarmDrink(npc, comp, player, loc);
                return;
            }
        }

        // 6. Brillo nocturno con luciérnagas (19:30+, cielo despejado, exteriores, cónyuge/pareja o 6+♥, máx 1/noche)
        bool hasFs = player.friendshipData.TryGetValue(npc.Name, out var relFs);
        bool isSpouseOrDating = string.Equals(player.spouse, npc.Name, StringComparison.OrdinalIgnoreCase)
            || (hasFs && relFs != null && (relFs.IsMarried() || relFs.IsDating()));

        if (!comp.DidNightGlowTonight
            && Game1.timeOfDay >= 1930
            && loc.IsOutdoors
            && !LocationClimateHelper.IsRainingEffectively(loc)
            && !LocationClimateHelper.IsSnowingEffectively(loc)
            && (isSpouseOrDating || comp.Hearts >= 6))
        {
            if (Vector2.Distance(npc.Tile, player.Tile) <= 4.5f)
            {
                if (Vector2.Distance(player.Position, comp.LastNightGlowStillPos) < 4f)
                {
                    comp.NightGlowStillTicks++;
                    if (comp.NightGlowStillTicks >= 210
                        && ModEntry.Config?.QuietPhotoMode != true
                        && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
                    {
                        TriggerNightFireflyGlow(npc, comp, player, loc, gameTick);
                        return;
                    }
                }
                else
                {
                    comp.LastNightGlowStillPos = player.Position;
                    comp.NightGlowStillTicks = 0;
                }
            }
            else
            {
                comp.NightGlowStillTicks = 0;
            }
        }

        // 7. Reacción dulce a llevar una flor en la mano en paseos exteriores (cónyuge/pareja, máx 1/día)
        if (!comp.DidFlowerHeldToday
            && loc.IsOutdoors
            && isSpouseOrDating
            && gameTick % 120 == 0
            && player.ActiveItem != null
            && player.ActiveItem.Category == StardewValley.Object.flowersCategory
            && Vector2.Distance(npc.Tile, player.Tile) <= 4.5f
            && ModEntry.Config?.QuietPhotoMode != true
            && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick))
        {
            TriggerHeldFlowerReaction(npc, comp, player, loc, player.ActiveItem, gameTick);
            return;
        }

        // 8. v6.8.0 Frases naturales de paseo en pareja (casados o roommates en exteriores, máx 1 cada ~900 ticks)
        bool isMarriedOrRoommate = string.Equals(player.spouse, npc.Name, StringComparison.OrdinalIgnoreCase)
            || (hasFs && relFs != null && (relFs.IsMarried() || relFs.IsRoommate()));
        if (loc.IsOutdoors
            && isMarriedOrRoommate
            && comp.MarriedWalkLinesToday < 2
            && gameTick % 900 == 0
            && Vector2.Distance(npc.Tile, player.Tile) <= 5.5f
            && ModEntry.Config?.QuietPhotoMode != true
            && BubbleBreathingDirector.Instance.CanStartAmbientSpeech(loc, npc, gameTick)
            && Game1.random.NextDouble() < 0.22)
        {
            bool isRoommate = hasFs && relFs != null && relFs.IsRoommate();
            string? walkLine = SpouseDomesticDialogueBank.Instance.TryPickMarriedWalkLine(player, npc, loc, isRoommate);
            if (!string.IsNullOrWhiteSpace(walkLine))
            {
                npc.faceGeneralDirection(player.Position);
                npc.doEmote(isRoommate ? 32 : 20);
                ModEntry.ConversationBridge.ShowCompanionBubble(npc, walkLine, 4200);
                BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4200);
                comp.MarriedWalkLinesToday++;
            }
        }
    }

    private void TriggerSurpriseGift(NPC npc, CompanionState comp, Farmer player, GameLocation loc)
    {
        string name = npc.Name;
        string giftId = "(O)223"; // Cookie default

        if (name is "Abigail")
            giftId = Game1.random.NextDouble() < 0.5 ? "(O)80" : "(O)66"; // Quartz or Amethyst
        else if (name is "Elliott" or "Haley")
            giftId = Game1.random.NextDouble() < 0.5 ? "(O)393" : "(O)392"; // Coral or Nautilus Shell
        else if (name is "Penny" or "Leah")
            giftId = Game1.random.NextDouble() < 0.5 ? "(O)402" : "(O)22"; // Sweet Pea or Dandelion
        else if (name is "Harvey" or "Sebastian")
            giftId = "(O)395"; // Coffee
        else if (name is "Emily")
            giftId = "(O)428"; // Cloth or gemstone
        else if (name is "Maru")
            giftId = "(O)378"; // Copper ore
        else
            giftId = Game1.random.NextDouble() < 0.5 ? "(O)410" : "(O)223"; // Blackberry or Cookie

        var giftItem = ItemRegistry.Create(giftId, 1);
        if (giftItem == null) return;

        npc.Halt();
        npc.faceGeneralDirection(player.Position);
        npc.doEmote(16); // Exclamation mark

        if (player.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID)
        {
            player.addItemByMenuIfNecessaryElseHoldUp(giftItem);
            Game1.playSound("coin");
        }
        else
        {
            _multiplayerSync?.SendSpouseGift(player.UniqueMultiplayerID, giftItem.QualifiedItemId, 1, npc.Name);
        }

        int v = Game1.random.Next(1, 4);
        string line = I18n.Get($"companion.surprise.gift.v{v}", new { playerName = Systems.GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, player), npcName = npc.displayName, itemName = giftItem.DisplayName });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4000);

        _receivedNatureSurpriseGiftToday.Add(player.UniqueMultiplayerID);
        ValleyBuddies.Systems.LivingEvents.ValleyPacingDirector.Instance.RecordNatureSurpriseGiftGiven(player.UniqueMultiplayerID, Game1.Date.TotalDays);
        comp.DidSurpriseGiftToday = true;
    }

    private void TriggerTiredCare(NPC npc, CompanionState comp, Farmer player, GameLocation loc)
    {
        npc.Halt();
        npc.faceGeneralDirection(player.Position);
        npc.doEmote(20); // Heart

        float restoreAmount = 25f;
        if (player.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID)
        {
            player.Stamina = Math.Min(player.MaxStamina, player.Stamina + restoreAmount);
            loc.playSound("healSound");
        }
        else
        {
            _multiplayerSync?.SendSupportHeal(player.UniqueMultiplayerID, 0, restoreAmount, npc.Name);
        }

        int v = Game1.random.Next(1, 3);
        string line = I18n.Get($"companion.care.tired.v{v}", new { playerName = Systems.GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, player), npcName = npc.displayName });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4000);

        comp.DidTiredCareToday = true;
    }

    private static void TriggerSunsetMoment(NPC npc, CompanionState comp, Farmer player, GameLocation loc)
    {
        float dist = Vector2.Distance(npc.Tile, player.Tile);
        if (dist <= 4.5f)
        {
            npc.Halt();
            npc.controller = null;
            npc.faceDirection(player.FacingDirection);
        }
        else
        {
            npc.faceGeneralDirection(player.Position);
        }

        bool isFamilyChild = Systems.GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildOrNonRomanticDependent(npc)
            || npc.Age == NPC.child;

        npc.doEmote(isFamilyChild ? 32 : 20); // Happy for family / Heart

        string line = isFamilyChild
            ? I18n.Get($"child.sunset.v{Game1.random.Next(1, 3)}", new { playerName = Systems.GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, player), npcName = npc.displayName })
            : I18n.Get($"companion.sunset.moment.v{Game1.random.Next(1, 4)}", new { playerName = Systems.GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, player), npcName = npc.displayName });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4500);

        comp.DidSunsetMomentToday = true;
        comp.PlayerStillTicks = 0;
    }

    private void TriggerNightWarmDrink(NPC npc, CompanionState comp, Farmer player, GameLocation loc)
    {
        string drinkId = Game1.random.NextDouble() < 0.5 ? "(O)614" : "(O)395"; // Green tea or Coffee
        var drink = ItemRegistry.Create(drinkId, 1);
        if (drink == null) return;

        npc.Halt();
        npc.faceGeneralDirection(player.Position);
        npc.doEmote(20); // Heart

        if (player.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID)
        {
            player.addItemByMenuIfNecessaryElseHoldUp(drink);
            Game1.playSound("coin");
        }
        else
        {
            _multiplayerSync?.SendSpouseGift(player.UniqueMultiplayerID, drink.QualifiedItemId, 1, npc.Name);
        }

        int v = Game1.random.Next(1, 3);
        string line = I18n.Get($"companion.night.warm_drink.v{v}", new { playerName = Systems.GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, player), npcName = npc.displayName, itemName = drink.DisplayName });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4000);

        comp.DidNightWarmDrinkTonight = true;
    }

    private void TriggerNightFireflyGlow(NPC npc, CompanionState comp, Farmer player, GameLocation loc, ulong gameTick)
    {
        Vector2 midpoint = (npc.Position + player.Position) / 2f;
        LivingVisualFxService.SpawnFirefliesSwarm(loc, midpoint, 8);

        bool isFamilyChild = Systems.GrownChildren.GrownChildRegistryService.Instance.IsPlayerChildOrNonRomanticDependent(npc)
            || npc.Age == NPC.child;

        npc.faceGeneralDirection(player.Position);
        npc.doEmote(isFamilyChild ? 32 : 20);

        const float staminaBoost = 10f;
        if (player.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID)
        {
            player.Stamina = Math.Min(player.MaxStamina, player.Stamina + staminaBoost);
        }
        else
        {
            _multiplayerSync?.SendSupportHeal(player.UniqueMultiplayerID, 0, staminaBoost, npc.Name);
        }

        string line = isFamilyChild
            ? I18n.Get($"child.firefly.v{Game1.random.Next(1, 3)}", new
            {
                playerName = Systems.GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, player),
                npcName = npc.displayName ?? npc.Name
            })
            : I18n.Get($"companion.night.firefly_glow.v{Game1.random.Next(1, 4)}", new
            {
                playerName = Systems.GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, player),
                npcName = npc.displayName ?? npc.Name
            });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4500);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4500);

        comp.DidNightGlowTonight = true;
        comp.NightGlowStillTicks = 0;
    }

    private static void TriggerHeldFlowerReaction(NPC npc, CompanionState comp, Farmer player, GameLocation loc, Item flower, ulong gameTick)
    {
        npc.faceGeneralDirection(player.Position);
        npc.doEmote(20);

        int v = Game1.random.Next(1, 4);
        string line = I18n.Get($"companion.flower_held.v{v}", new
        {
            playerName = Systems.GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(npc, player),
            npcName = npc.displayName ?? npc.Name,
            itemName = flower.DisplayName
        });
        ModEntry.ConversationBridge.ShowCompanionBubble(npc, line, 4000);
        BubbleBreathingDirector.Instance.RecordSpeech(loc, npc, gameTick, 4000);

        comp.DidFlowerHeldToday = true;
    }
}
