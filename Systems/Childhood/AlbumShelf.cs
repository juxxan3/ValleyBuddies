using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.GrownChildren.Stage;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>One part of the family album: everything that has been lived with one child or grandchild, and what is still to come.</summary>
internal sealed class AlbumBook
{
    private static readonly string[] AsBaby = { ChildAlbum.Night, ChildAlbum.Word, ChildAlbum.Steps },
        AsChild = { ChildAlbum.Story, ChildAlbum.Drawing, ChildAlbum.Ride, ChildAlbum.Hide, ChildAlbum.School, ChildAlbum.Tooth, ChildAlbum.Storm, ChildAlbum.Friends, ChildAlbum.Essay, ChildAlbum.Diploma },
        AsGrandchild = { ChildAlbum.Ride, ChildAlbum.Hide },
        InLove = { ChildAlbum.Date, ChildAlbum.Supper, ChildAlbum.Ring, ChildAlbum.Quarrel, ChildAlbum.News, ChildAlbum.Birth },
        AtWork = { ChildAlbum.Shop, ChildAlbum.Market, ChildAlbum.Rain, ChildAlbum.ShopYear };

    internal string Name { get; init; } = string.Empty;
    internal ChildAlbum Album { get; init; } = null!;
    internal Kid? Kid { get; init; }
    internal GrownChildProfile? Grown { get; init; }
    internal string Id => Kid?.Id ?? Grown!.ChildNpcId;

    /// <summary>What can still be lived with them, the closest things first.</summary>
    internal IEnumerable<string> ToCome()
    {
        IEnumerable<string> all = Grown != null ? InLove.Concat(AtWork) : Kid!.Walks ? Kid.IsGrandchild ? AsGrandchild : AsChild : AsBaby.Concat(Kid.IsGrandchild ? AsGrandchild : AsChild);
        return all.Where(moment => !Album.Has(moment));
    }

    /// <summary>The whole family, from the eldest to the youngest.</summary>
    internal static List<AlbumBook> Of(Farmer me)
    {
        var books = new List<AlbumBook>();
        List<GrownChildProfile> grown = GrownChildRegistryService.Instance.GetAllProfiles().Where(child => child != null && child.OwnerFarmerId == me.UniqueMultiplayerID).ToList();
        foreach (GrownChildProfile child in grown)
            books.Add(new AlbumBook { Name = child.DisplayName, Album = FamilyLife.AlbumOf(child), Grown = child });
        if (Utility.getHomeOfFarmer(me) is { } house)
        {
            foreach (Child child in house.characters.OfType<Child>().Where(child => child.idOfParent.Value == me.UniqueMultiplayerID || house.OwnerId == me.UniqueMultiplayerID).OrderByDescending(static child => child.daysOld.Value))
            {
                if (!grown.Any(each => string.Equals(each.SourceChildName, child.Name, StringComparison.Ordinal)))
                    books.Add(new AlbumBook { Name = child.displayName, Album = ChildAlbum.Of(child), Kid = Kid.Of(child) });
            }
        }
        foreach (GrownChildProfile child in grown)
        {
            if (Kid.Of(me, child) is { } little)
                books.Add(new AlbumBook { Name = little.Name, Album = little.Album, Kid = little });
        }
        return books;
    }
}
