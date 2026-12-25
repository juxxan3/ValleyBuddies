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

    // the wishes and the sky they fill with stars
    public bool Wishes { get; set; } = true;
    public bool StarPhotos { get; set; } = true;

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

    public const string SceneWhole = "Whole", SceneShort = "Short", SceneOff = "Off";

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
        Current.CloudVoiceVolume = Math.Clamp(Current.CloudVoiceVolume, 0, 100);
        Current.DuoKey ??= new TogetherOptions().DuoKey;
        if (Current.DuoScene is not (SceneWhole or SceneShort or SceneOff))
            Current.DuoScene = SceneWhole;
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
