using System;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Town;

/// <summary>
/// The grown child who found the empty town buys it and rebuilds it with the savings of the business, one work at a time,
/// and writes home each time: "Look! Somebody wants to move to my town!". The parent helps by giving the child things to sell.
/// The town is another mod and it is optional: everything here goes through <see cref="IVientoclaroTownApi"/>.
/// The rest of the mod needs one line: <see cref="Register"/>.
/// </summary>
public static class GrownChildTownModule
{
    private const string TownModId = "Juxxan3.VientoclaroCore";
    private const string LedgerKind = "buy_town";
    private const string FounderKey = "Juxxan.ValleyBuddies/TownFounderChildId";

    /// <summary>What the child always keeps for seeds, hay and the business itself: the town never leaves them with nothing.</summary>
    private const int Reserve = 1500;

    /// <summary>Each Sunday the child pays the parent back this share (percent) of everything they have saved.</summary>
    private const int RepayPercent = 30;
    private const int RepayAtLeast = 100;

    private static IVientoclaroTownApi? _town;
    private static IVientoclaroLoanApi? _loans;
    private static IVientoclaroSceneApi? _scenes;
    private static IMonitor? _monitor;

    public static void Register(IModHelper helper, IMonitor monitor)
    {
        _monitor = monitor;
        helper.Events.GameLoop.GameLaunched += (_, _) =>
        {
            if (!helper.ModRegistry.IsLoaded(TownModId))
                return;
            try
            {
                _town = helper.ModRegistry.GetApi<IVientoclaroTownApi>(TownModId);
            }
            catch (Exception ex)
            {
                monitor.Log($"The town past the hills did not answer: {ex.Message}", LogLevel.Warn);
            }
            try
            {
                _loans = helper.ModRegistry.GetApi<IVientoclaroLoanApi>(TownModId);
            }
            catch (Exception ex)
            {
                // an older copy of the town has no notice-board loans: everything else still works
                monitor.Log($"The town past the hills takes no loans yet: {ex.Message}", LogLevel.Trace);
            }
            try
            {
                _scenes = helper.ModRegistry.GetApi<IVientoclaroSceneApi>(TownModId);
            }
            catch (Exception ex)
            {
                // an older copy of the town has no arrival scene: everything else still works
                monitor.Log($"The town past the hills has no arrival scene yet: {ex.Message}", LogLevel.Trace);
            }
        };
        helper.Events.GameLoop.DayStarted += (_, _) => OnDayStarted();
    }

    /// <summary>The parent's envelope, if one waits at the notice board: it joins the savings and becomes a debt.</summary>
    private static int CollectLoan(GrownChildProfile founder)
    {
        if (_loans == null)
            return 0;
        int lent = _loans.TakeLent();
        if (lent <= 0)
            return 0;
        founder.SavingsGold += lent;
        founder.TownLoanOwedGold += lent;
        GrownChildEconomyService.Instance.RecordLedgerTransaction(founder, lent, LedgerKind, I18n.Get("grown_child.ledger.kind.buy_town"));
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(founder);
        return lent;
    }

    /// <summary>Every Sunday, once the town is theirs, the child pays back 30% of what they have saved, never dipping under the reserve.</summary>
    private static void RepayLoan(GrownChildProfile founder)
    {
        if (founder.TownLoanOwedGold <= 0 || Game1.dayOfMonth % 7 != 0)
            return;
        int share = (int)Math.Min(int.MaxValue, (long)Math.Max(0, founder.SavingsGold) * RepayPercent / 100);
        int pay = Math.Min(founder.TownLoanOwedGold, Math.Min(share, Math.Max(0, founder.SavingsGold - Reserve)));
        if (pay < RepayAtLeast && pay < founder.TownLoanOwedGold)
            return;
        founder.SavingsGold -= pay;
        founder.TownLoanOwedGold -= pay;
        Game1.player.Money += pay;                                 // only the host lends at the board, and only the host runs this
        GrownChildEconomyService.Instance.RecordLedgerTransaction(founder, -pay, LedgerKind, I18n.Get("grown_child.ledger.kind.buy_town"));
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(founder);
        Game1.addHUDMessage(new HudNotice(I18n.Get("grown_child.town.repaid", new
        {
            childName = founder.DisplayName,
            amount = pay.ToString("N0"),
            left = founder.TownLoanOwedGold.ToString("N0"),
        })) { noIcon = true });
    }

    /// <summary>The town is installed, has an owner and still has works waiting: the story is not over yet.</summary>
    public static bool StillBuilding => Ask(town => town.Bought && town.NextWork().Length > 0);

    /// <summary>The town is installed, has an owner and nothing is left to rebuild.</summary>
    public static bool Finished => Ask(town => town.Bought && town.NextWork().Length == 0);

    private static bool Ask(Func<IVientoclaroTownApi, bool> question)
    {
        if (_town == null)
            return false;
        try
        {
            return question(_town);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"The town did not answer: {ex.Message}", LogLevel.Trace);
            return false;
        }
    }

    /// <summary>
    /// The town belongs to one child from start to finish: the one who found it on a trip, or else the one who bought it.
    /// The choice is kept with the farm, so a richer sibling never takes over the letters, the works or the loan.
    /// </summary>
    internal static void RememberFounder(string childNpcId)
    {
        if (!Context.IsMainPlayer || string.IsNullOrWhiteSpace(childNpcId))
            return;
        Farm? farm = Game1.getFarm();
        if (farm != null && !farm.modData.ContainsKey(FounderKey))
            farm.modData[FounderKey] = childNpcId;
    }

    private static GrownChildProfile? ResolveFounder()
    {
        var profiles = GrownChildRegistryService.Instance.GetAllProfiles()
            .Where(profile => profile != null && !string.IsNullOrWhiteSpace(profile.ChildNpcId))
            .ToList();
        if (profiles.Count == 0)
            return null;

        Farm? farm = Game1.getFarm();
        if (farm != null && farm.modData.TryGetValue(FounderKey, out string? id) && !string.IsNullOrWhiteSpace(id))
        {
            GrownChildProfile? kept = profiles.FirstOrDefault(profile => string.Equals(profile.ChildNpcId, id, StringComparison.OrdinalIgnoreCase));
            if (kept != null)
                return kept;
        }

        // Saves from before the founder was kept: whoever already owes the town loan is the owner
        GrownChildProfile? debtor = profiles.OrderByDescending(profile => profile.TownLoanOwedGold).First();
        if (debtor.TownLoanOwedGold > 0)
        {
            RememberFounder(debtor.ChildNpcId);
            return debtor;
        }

        // Nobody has found or bought it yet: the child with the most savings is the one saving for it
        return profiles.OrderByDescending(profile => profile.SavingsGold).First();
    }

    /// <summary>One step a day at most: buy the town, or pay for the next work, when the savings reach.</summary>
    private static void OnDayStarted()
    {
        if (_town == null || !Context.IsMainPlayer)
            return;
        try
        {
            if (!_town.Known)
                return;
            GrownChildProfile? founder = ResolveFounder();
            if (founder == null)
                return;
            if (_town.Bought)
                RememberFounder(founder.ChildNpcId);   // towns bought before the founder was kept: settle it once

            // The parent's loan covered what was missing when it was left at the board. Overnight the child may have
            // spent a little on seeds or feed, so on that morning they sign with everything they have: the deal is already made.
            // The same envelope can also wait at the works book, once the town is theirs.
            bool lentToday = CollectLoan(founder) > 0;
            _town.SetPatron(founder.DisplayName, founder.SavingsGold);
            _scenes?.SetPatronNpc(founder.ChildNpcId);
            _scenes?.SetFriendFarms(GrownChildTravelService.Instance.FriendFarmsForTown());
            if (!_town.Bought)
            {
                int price = _town.TownPrice;
                if (lentToday)
                    price = Math.Min(price, Math.Max(1, founder.SavingsGold));
                if (price > 0 && founder.SavingsGold >= price + (lentToday ? 0 : Reserve) && _town.BuyTown())
                {
                    RememberFounder(founder.ChildNpcId);
                    Charge(founder, price);
                    Write(founder, "bought", price, string.Empty);
                }
            }
            else
            {
                foreach (GrownChildProfile debtor in GrownChildRegistryService.Instance.GetAllProfiles())
                {
                    // not on the morning a new envelope arrives: that gold is for the work, not for paying back
                    if (!lentToday && debtor != null && debtor.TownLoanOwedGold > 0)
                        RepayLoan(debtor);
                }
                string work = _town.NextWork();
                int price = work.Length > 0 ? _town.WorkPrice(work) : 0;
                if (price > 0 && founder.SavingsGold >= price + (lentToday ? 0 : Reserve) && _town.FundWork(work))
                {
                    Charge(founder, price);
                    Write(founder, _town.BringsNeighbours(work) ? "neighbour" : "work", price, _town.WorkName(work));
                }
            }

            _town.SetPatron(founder.DisplayName, founder.SavingsGold);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"The town step failed today: {ex}", LogLevel.Warn);
        }
    }

    private static void Charge(GrownChildProfile founder, int price)
    {
        founder.SavingsGold -= price;
        GrownChildEconomyService.Instance.RecordLedgerTransaction(founder, -price, LedgerKind, I18n.Get("grown_child.ledger.kind.buy_town"));
        GrownChildRegistryService.Instance.SaveAndSyncProfileMutation(founder);
    }

    private static void Write(GrownChildProfile founder, string kind, int price, string work)
    {
        Farmer owner = Game1.GetPlayer(founder.OwnerFarmerId, onlyOnline: false) ?? Game1.player;
        var tokens = new
        {
            parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(founder, owner),
            childName = founder.DisplayName,
            price = price.ToString("N0"),
            work,
        };
        string body = I18n.Get($"grown_child.town.{kind}.text", tokens) + "^^   -" + founder.DisplayName + "[#]" + I18n.Get($"grown_child.town.{kind}.title", tokens);
        string mailId = $"ValleyBuddies_ChildTown_{Game1.Date.TotalDays}_{kind}";
        DynamicMailService.Instance?.RegisterAndScheduleLetter(mailId, body, owner.UniqueMultiplayerID, ModEntry.MultiplayerSync);
        if (owner.UniqueMultiplayerID == Game1.player.UniqueMultiplayerID)
        {
            owner.mailForTomorrow.Remove(mailId);
            if (!owner.mailbox.Contains(mailId))
                owner.mailbox.Add(mailId);
        }
    }
}
