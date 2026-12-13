namespace ValleyBuddies.Utilities;

using System;
using StardewValley;

/// <summary>
/// v7.0.0 Co-op Wallet Safety Helper:
/// Safely reads, spends, and adds gold across Singleplayer, Co-op Shared Wallets,
/// and Co-op Separate Wallets without ever triggering Stardew Valley's
/// "Cannot change another farmer's money. Use Game1.player.team.SetIndividualMoney" exception.
/// </summary>
public static class CoopWalletHelper
{
    public static int GetFarmerMoney(Farmer? farmer)
    {
        if (farmer == null)
            return 0;

        if (farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
            return farmer.Money;

        if (Game1.player?.useSeparateWallets == true)
            return Game1.player.team.GetIndividualMoney(farmer);

        return Game1.player?.Money ?? farmer.Money;
    }

    public static bool TrySpendFarmerMoney(Farmer? farmer, int amount)
    {
        if (farmer == null)
            return false;
        if (amount == 0)
            return true;
        if (amount < 0)
            return false;

        int current = GetFarmerMoney(farmer);
        if (current < amount)
            return false;

        if (farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
        {
            farmer.Money = Math.Max(0, farmer.Money - amount);
        }
        else if (Game1.player?.useSeparateWallets == true)
        {
            Game1.player.team.SetIndividualMoney(farmer, Math.Max(0, current - amount));
        }
        else if (Game1.player != null)
        {
            Game1.player.Money = Math.Max(0, Game1.player.Money - amount);
        }

        return true;
    }

    public static void AddFarmerMoney(Farmer? farmer, int amount)
    {
        if (farmer == null || amount <= 0)
            return;

        if (farmer.UniqueMultiplayerID == Game1.player?.UniqueMultiplayerID)
        {
            farmer.Money += amount;
        }
        else if (Game1.player?.useSeparateWallets == true)
        {
            int current = Game1.player.team.GetIndividualMoney(farmer);
            Game1.player.team.SetIndividualMoney(farmer, current + amount);
        }
        else if (Game1.player != null)
        {
            Game1.player.Money += amount;
        }
    }
}
