using StardewValley;

namespace ValleyBuddies.AgencyCore;

/// <summary>
/// Optional Pintail-compatible bridge for permanent household dependent outcomes (e.g. adopting a dependent into the farmhouse
/// or recognizing Valley Buddies grown children). Kept strictly separate from IValleyAgencyApi to preserve 100% binary compatibility.
/// </summary>
public interface IValleyAgencyHouseholdApi
{
    bool TryRegisterPermanentHouseholdDependent(string dependentNpcId, Farmer owner, string guardianNpcId, string sourceEffectId);
    bool IsPermanentHouseholdDependent(string dependentNpcId, long ownerFarmerId);
}
