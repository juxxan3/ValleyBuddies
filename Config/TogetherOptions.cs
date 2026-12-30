using System;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;

namespace ValleyBuddies.Config;

/// <summary>
/// The options of version 11 (clouds, wheel, walking together, wishes, duo strikes). They live in their own small file next
/// to config.json, so the options people already had keep working exactly as they were.
/// </summary>
public sealed class TogetherOptions
{
    private const string FileName = "together.json";

    // clouds
    public bool LivingClouds { get; set; } = true;
    public bool CloudSkies { get; set; } = true;
    public bool LettersOneByOne { get; set; } = true;
    public int CloudVoiceVolume { get; set; } = 25;

    // the wheel, and the companions in the corner of the screen
    public bool CloudWheel { get; set; } = true;
    public bool LivingCard { get; set; } = true;

    // walking together
    public bool NaturalWalking { get; set; } = true;
    public bool HoldHands { get; set; } = true;
    public bool CuriousSteps { get; set; } = true;
    public bool Footprints { get; set; } = true;

    // how much everybody talks by themselves, and whether they remember what they lived with you
    public string Chatter { get; set; } = TalkNormal;
    public bool Memories { get; set; } = true;

    // the wishes and the sky they fill with stars
    public bool Wishes { get; set; } = true;
    public bool StarPhotos { get; set; } = true;

    /// <summary>What a click on a companion does with the thing that you have in your hand.</summary>
    public string CompanionGifts { get; set; } = GiftsTwice;

    /// <summary>With this one the thing in your hand is given, when a click does not give it.</summary>
    public KeybindList GiftKey { get; set; } = KeybindList.Parse("G");

    /// <summary>How good is what the family and the companions pick for you.</summary>
    public string HarvestQuality { get; set; } = QualityMine;

    // somebody who puts your chests in order, whether they offer it by themselves, and the tag that says what each chest is for
    public bool TidyChests { get; set; } = true;
    public bool TidyOffers { get; set; } = true;
    public bool ChestLabels { get; set; } = true;

    // the evening at home: dinner, the fire and something to do afterwards, and the talk before going to sleep
    public bool HomeEvenings { get; set; } = true;
    public bool PillowTalk { get; set; } = true;

    // the little ones ask for a story in bed, and run to the door when you come home
    public bool BedtimeStories { get; set; } = true;

    // what is lived with them while they are little, and that they grow a little every week
    public bool ChildMoments { get; set; } = true;

    // the great days of the ones who already have a home: love, their own children, their shop
    public bool FamilyMoments { get; set; } = true;

    /// <summary>The cloud with the straw hat knocks on the door and asks whether she can stay: she lives in her own corner of the farm, looks for the player, or is not in the game.</summary>
    public string CloudCompany { get; set; } = CloudCorner;

    // striking together
    public bool DuoStrikes { get; set; } = true;
    public KeybindList DuoKey { get; set; } = KeybindList.Parse("R, LeftStick + RightStick");

    /// <summary>The scene of the two faces: whole the first time of each day and short afterwards, always short, or never.</summary>
    public string DuoScene { get; set; } = SceneWhole;

    // playing together
    public bool SeasonGames { get; set; } = true;

    // the clothes you give them: they are worn, or they wait folded
    public bool CompanionClothes { get; set; } = true;

    // what the neighbors order from your workshop, and whether they go around in it
    public bool Orders { get; set; } = true;
    public bool NeighborsWearYours { get; set; } = true;

    // the valley from the air
    public bool Flights { get; set; } = true;

    /// <summary>How often the neighbors go by up there in their planes.</summary>
    public string SkyTraffic { get; set; } = SkyFew;
    public bool FlightInverted { get; set; }
    public bool FlightMusic { get; set; } = true;
    public int FlightEngineVolume { get; set; } = 70;

    /// <summary>How small the dots of the sky are: fine for almost everybody, big for a slow computer, tiny for a very fast one.</summary>
    public string FlightDetail { get; set; } = DetailFine;

    /// <summary>With this one whistles for the kart.</summary>
    public KeybindList KartKey { get; set; } = KeybindList.Parse("J");

    // until version 13.0.0 these two could only be on or off: they are still read, so that whoever had turned them off does not have to do it again
    public bool CloudFriend { get; set; } = true;
    public bool SkyNeighbors { get; set; } = true;

    public const string CloudCorner = "Corner", CloudOff = "Off";
    public const string SkyFew = "Few", SkyLots = "Lots", SkyOff = "Off";
    public const string SceneWhole = "Whole", SceneShort = "Short", SceneOff = "Off";
    public const string DetailBig = "Big", DetailFine = "Fine", DetailTiny = "Tiny";
    public const string TalkLots = "Lots", TalkNormal = "Normal", TalkLittle = "Little", TalkOff = "Off";
    public const string GiftsTwice = "Twice", GiftsClick = "Click", GiftsKey = "Key", GiftsOff = "Off";
    public const string QualityMine = "Mine", QualityBest = "Best";

    private static IModHelper? _helper;
    private static IMonitor? _monitor;

    /// <summary>The options in use. They are the defaults until <see cref="Load"/> has run.</summary>
    public static TogetherOptions Current { get; private set; } = new();

    public static void Load(IModHelper helper, IMonitor monitor)
    {
        _helper = helper;
        _monitor = monitor;
        try
        {
            // whoever had already chosen the parchment frame for the bubbles keeps it until they say otherwise
            Current = helper.Data.ReadJsonFile<TogetherOptions>(FileName) ?? new TogetherOptions
            {
                LivingClouds = !string.Equals(ModEntry.Config?.BubbleStyle, "Parchment", StringComparison.OrdinalIgnoreCase)
            };
        }
        catch (Exception ex)
        {
            Current = new TogetherOptions();
            monitor.Log($"{FileName} could not be read, so its options are the default ones for now: {ex.Message}", LogLevel.Warn);
        }
        if (!Current.CloudFriend)
            (Current.CloudCompany, Current.CloudFriend) = (CloudOff, true);
        if (!Current.SkyNeighbors)
            (Current.SkyTraffic, Current.SkyNeighbors) = (SkyOff, true);
        if (Current.CloudCompany is not (CloudCorner or CloudOff))
            Current.CloudCompany = CloudCorner;
        if (Current.SkyTraffic is not (SkyFew or SkyLots or SkyOff))
            Current.SkyTraffic = SkyFew;
        Current.CloudVoiceVolume = Math.Clamp(Current.CloudVoiceVolume, 0, 100);
        Current.DuoKey ??= new TogetherOptions().DuoKey;
        Current.KartKey ??= new TogetherOptions().KartKey;
        Current.GiftKey ??= new TogetherOptions().GiftKey;
        if (Current.DuoScene is not (SceneWhole or SceneShort or SceneOff))
            Current.DuoScene = SceneWhole;
        if (Current.Chatter is not (TalkLots or TalkNormal or TalkLittle or TalkOff))
            Current.Chatter = TalkNormal;
        if (Current.CompanionGifts is not (GiftsTwice or GiftsClick or GiftsKey or GiftsOff))
            Current.CompanionGifts = GiftsTwice;
        if (Current.HarvestQuality is not (QualityMine or QualityBest))
            Current.HarvestQuality = QualityMine;
        Current.FlightEngineVolume = Math.Clamp(Current.FlightEngineVolume, 0, 100);
        if (Current.FlightDetail is not (DetailBig or DetailFine or DetailTiny))
            Current.FlightDetail = DetailFine;
    }

    public static void Save()
    {
        try
        {
            _helper?.Data.WriteJsonFile(FileName, Current);
        }
        catch (Exception ex)
        {
            _monitor?.Log($"{FileName} could not be written: {ex.Message}", LogLevel.Warn);
        }
    }

    public static void ResetToDefaults() => Current.TakeFrom(new TogetherOptions());

    /// <summary>Makes these options the same as others.</summary>
    internal void TakeFrom(TogetherOptions other)
    {
        foreach (var property in typeof(TogetherOptions).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (property.CanRead && property.CanWrite)
                property.SetValue(this, property.GetValue(other));
        }
    }

    /// <summary>For as long as <paramref name="show"/> runs, everybody believes that the options are these: it is how the options page shows a change before it is saved.</summary>
    internal static void Pretend(TogetherOptions these, Action show)
    {
        TogetherOptions real = Current;
        Current = these;
        try
        {
            show();
        }
        finally
        {
            Current = real;
        }
    }
}
