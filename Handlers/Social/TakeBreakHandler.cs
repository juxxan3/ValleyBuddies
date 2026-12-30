namespace ValleyBuddies.Handlers.Social;

using StardewValley;
using ValleyBuddies.AgencyCore;
using ValleyBuddies.Execution;

public sealed class TakeBreakHandler : INpcJobHandler
{
    public JobKind Kind => JobKind.TakeBreak;

    public void Tick(JobExecutionContext ctx)
    {
        var player = ctx.Owner ?? Game1.player;
        if (player == null) { ctx.Job.Done = true; return; }

        ctx.Npc.controller = null;
        ctx.Npc.Halt();
        ctx.Npc.faceTowardFarmerForPeriod(4000, 3, false, player);

        ctx.Npc.currentLocation?.playSound("gulp");
        ctx.Npc.shake(250);
        ctx.Npc.doEmote(Game1.random.NextDouble() > 0.5 ? 32 : 20); // Laugh or Heart
        player.doEmote(32); // Smile

        try
        {
            NpcActionExecutor.TryAwardDailyActivityFriendship(player, ctx.Npc, "take_break", 15, 15);
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }

        if (Game1.timeOfDay >= 2300)
        {
            ctx.Npc.showTextAboveHead(Utilities.I18n.Get("bubble.night_coffee_late"), duration: 4200);
            ctx.RecordMemory(ctx.Npc.Name, "We shared a late-night cup of warm coffee past midnight under the stars, laughing about being night owls together.");
            ctx.Job.Done = true;
            return;
        }

        var loc = ctx.Npc.currentLocation;
        string breakPhrase = Utilities.PlaceAwarePhrases.Say("coffee", loc, "bubble.activity.coffee_day", new { farmerName = Systems.GrownChildren.GrownChildRegistryService.ResolveFarmerAddressName(ctx.Npc, player) });
        ctx.Npc.showTextAboveHead(breakPhrase, duration: 4000);
        ctx.RecordMemory(ctx.Npc.Name, $"We shared a relaxing coffee/tea break together{Utilities.PlaceAwarePhrases.OnTheFarm(loc)}, chatting and enjoying the peaceful atmosphere with {player.displayName}.");
        ctx.Job.Done = true;
    }
}
