using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Quests;
using StardewValley.SpecialOrders;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.LivingEvents;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Walking;

/// <summary>
/// Nobody who walks at your side keeps the hay or the fish that you were only carrying. With the first click they ask whether
/// it is for them, and with the second one it is theirs. It can also be as it always was, with a key of its own, or never.
/// </summary>
internal static class Offering
{
    private const double LastsMs = 5600;
    private const float Far = 260f;                                 // pixels between the two of them
    private const int PictureSide = 48;

    private sealed class Offer
    {
        public NPC Who = null!;
        public string Thing = string.Empty;
        public CloudNote Words = null!;
        public double Since, Until;
        public bool IsOver;
    }

    private static readonly PerScreen<Offer?> Mine = new();

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    /// <summary>Whether they are waiting for the second click.</summary>
    internal static bool IsOpen(NPC who) => Mine.Value is { IsOver: false } offer && ReferenceEquals(offer.Who, who);

    /// <summary>
    /// The companion has been touched with something in the hand of the farmer. True when it has not been given, and there is
    /// nothing else to do with that click; false when the game has to go on as always.
    /// </summary>
    internal static bool Takes(NPC friend, Farmer me)
    {
        string how = TogetherOptions.Current.CompanionGifts;
        if (how == TogetherOptions.GiftsClick || me.ActiveObject is not { } held || !IsPlainGift(held, friend, me))
            return false;
        if (how != TogetherOptions.GiftsTwice || !CanTake(held, friend, me))
        {
            Close();
            MakeWay.Talk(friend, me);
            return true;
        }
        if (IsOpen(friend) && Mine.Value!.Thing == held.QualifiedItemId && Now < Mine.Value.Until)
        {
            Close();
            return false;
        }
        Ask(friend, held);
        return true;
    }

    /// <summary>The key of the presents: what you carry goes to the companion you are pointing at, or to the closest one.</summary>
    internal static bool Give()
    {
        Farmer me = Game1.player;
        if (TogetherOptions.Current.CompanionGifts != TogetherOptions.GiftsKey || me.ActiveObject == null || !me.CanMove || MakeWay.Choose() is not { } friend)
            return false;
        me.faceGeneralDirection(friend.getStandingPosition());
        friend.checkAction(me, me.currentLocation);
        return true;
    }

    // ------------------------------------------------------------------ what would happen with it
    /// <summary>Something that would be given without having meant to. What somebody asked for, a bouquet or a ticket is not carried by chance.</summary>
    private static bool IsPlainGift(StardewValley.Object held, NPC friend, Farmer me)
    {
        if (!held.canBeGivenAsGift() || held.questItem.Value || !friend.CanReceiveGifts())
            return false;
        if (held.QualifiedItemId is "(O)458" or "(O)460" or "(O)277" or "(O)809" or "(O)808" or "(O)897" or "(O)StardropTea")
            return false;
        if (held.HasContextTag("propose_roommate_" + friend.Name.ToLowerInvariant()))
            return false;
        foreach (SpecialOrder order in me.team.specialOrders)
        {
            if (order.onItemDelivered == null)
                continue;
            foreach (Delegate asks in order.onItemDelivered.GetInvocationList())
            {
                if (asks is Func<Farmer, NPC, Item, bool, int> wants && wants(me, friend, held, true) > 0)
                    return false;
            }
        }
        foreach (Quest quest in me.questLog)
        {
            if (!quest.completed.Value && quest.OnItemOfferedToNpc(friend, held, probe: true))
                return false;
        }
        return true;
    }

    /// <summary>Whether they still take presents today and this week.</summary>
    private static bool CanTake(StardewValley.Object held, NPC friend, Farmer me)
    {
        if (!me.friendshipData.TryGetValue(friend.Name, out Friendship? bond))
            return true;
        if (bond.IsDivorced() || bond.GiftsToday > 0)
            return false;
        return bond.GiftsThisWeek < 2 || me.spouse == friend.Name || friend.isBirthday();
    }

    // ------------------------------------------------------------------ asking
    private static void Ask(NPC friend, StardewValley.Object held)
    {
        double now = Now;
        string how = Game1.options.gamepadControls || !DevicePieces.WasMouseVisible
            ? I18n.Get("gift.offer.key", new { key = KeyLabel.ForAction() })
            : I18n.Get("gift.offer.mouse");
        string words = I18n.Get("gift.offer.ask.v" + Game1.random.Next(1, 4)) + " " + how;
        friend.clearTextAboveHead();
        BubbleBreathingDirector.Instance.RecordSpeech(friend.currentLocation, friend, ModEntry.CurrentTick, (int)LastsMs, isPrioritySpeech: true);
        friend.faceTowardFarmerForPeriod((int)LastsMs, 4, false, Game1.player);
        Mine.Value = new Offer
        {
            Who = friend,
            Thing = held.QualifiedItemId,
            Words = new CloudNote(friend, words, CloudMood.Sunny, 380),
            Since = now,
            Until = now + LastsMs
        };
        Game1.playSound("smallSelect");
    }

    private static void Close()
    {
        if (Mine.Value is not { IsOver: false } offer)
            return;
        offer.IsOver = true;
        offer.Words.Leave(Now);
    }

    internal static void Forget() => Mine.ResetAllScreens();

    /// <summary>The question floats over their hair, with a picture of what it is about.</summary>
    internal static void Draw(SpriteBatch b)
    {
        if (Mine.Value is not { } offer)
            return;
        double now = Now;
        Farmer me = Game1.player;
        bool isGone = !ReferenceEquals(offer.Who.currentLocation, me.currentLocation) || offer.Who.IsInvisible;
        if (isGone || offer.Words.IsGone(now))
        {
            Mine.Value = null;
            return;
        }
        if (!offer.IsOver && (now > offer.Until || me.ActiveObject?.QualifiedItemId != offer.Thing || Game1.activeClickableMenu != null || Game1.eventUp
            || Vector2.DistanceSquared(offer.Who.Position, me.Position) > Far * Far))
        {
            Close();
        }

        Vector2 head = CloudSpeech.HeadOf(offer.Who);
        float half = offer.Words.Width / 2f, wide = Game1.viewport.Width;
        var middle = new Vector2(Math.Clamp(head.X, half + 40f, Math.Max(half + 40f, wide - half - 16f)), Math.Max(offer.Words.Height / 2f + 40f, head.Y - offer.Words.Height / 2f - 44f));
        offer.Words.Draw(b, middle, head + new Vector2(0f, 6f), now);

        float grown = (float)Math.Clamp((now - offer.Since - 160) / 240, 0, 1), back = grown - 1f, swell = 1f + 2.7f * back * back * back + 1.7f * back * back;
        if (offer.IsOver || swell <= 0f)
            return;
        // over the corner of the cloud, where there are no letters
        Vector2 corner = middle + new Vector2(-half - 8f, -offer.Words.Height / 2f - 8f + MathF.Sin((float)now * 0.004f) * 3f);
        CloudIcons.Draw(b, offer.Thing, corner, PictureSide, Color.White, swell, MathF.Sin((float)now * 0.003f) * 0.12f);
    }
}
