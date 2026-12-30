using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Config;

/// <summary>
/// What the options menu can also do: rows drawn by the mod, and word of every change before it is saved. It is asked for on
/// its own, so with a menu that does not have it the page is still there, only without its neighbors.
/// </summary>
public interface IConfigStageApi
{
    void AddComplexOption(IManifest mod, Func<string> name, Action<SpriteBatch, Vector2> draw, Func<string>? tooltip = null,
        Action? beforeMenuOpened = null, Action? beforeSave = null, Action? afterSave = null, Action? beforeReset = null, Action? afterReset = null,
        Action? beforeMenuClosed = null, Func<int>? height = null, string? fieldId = null);

    void OnFieldChanged(IManifest mod, Action<string, object> onChange);
}

/// <summary>
/// The options page of what version 11 brought. Over every group of options a neighbor leans out of a cloud, says hello, and
/// has something to say about whatever is turned on or off, with the clouds, the letters and the voice that are being chosen.
/// </summary>
internal static class TogetherPage
{
    private const string PageId = "page_together", FieldPrefix = "together.";
    private const int Angry = 5;
    private const int RowTall = CloudMedallion.Height + 8;
    private const double BirthMs = 460, NextMs = 170, SettleMs = 260;

    /// <summary>The name, among the neighbors, of the cloud with the straw hat.</summary>
    private const string Cloud = "HatCloud", FirstKey = "hatcloud";

    private static readonly string[] Scenes = { TogetherOptions.SceneWhole, TogetherOptions.SceneShort, TogetherOptions.SceneOff };
    private static readonly string[] Details = { TogetherOptions.DetailBig, TogetherOptions.DetailFine, TogetherOptions.DetailTiny };
    private static readonly string[] Companies = { TogetherOptions.CloudCorner, TogetherOptions.CloudOff }, Traffics = { TogetherOptions.SkyOff, TogetherOptions.SkyFew, TogetherOptions.SkyLots };
    private static readonly string[] Talks = { TogetherOptions.TalkLots, TogetherOptions.TalkNormal, TogetherOptions.TalkLittle, TogetherOptions.TalkOff };
    private static readonly string[] Gifts = { TogetherOptions.GiftsTwice, TogetherOptions.GiftsClick, TogetherOptions.GiftsKey, TogetherOptions.GiftsOff };
    private static readonly string[] Qualities = { TogetherOptions.QualityMine, TogetherOptions.QualityBest };

    /// <summary>The sky and the face somebody says something with.</summary>
    private readonly record struct Look(CloudMood Mood, int Face);

    /// <summary>One option: its picture, how the neighbor takes it when it is on and when it is off, and where it is written.</summary>
    private sealed record Choice(string Name, string Picture, Look Yes, Look No, Func<TogetherOptions, object> Get, Action<TogetherOptions, object> Set)
    {
        public string Key => "config.together." + Name;

        /// <summary>What can be chosen, when it is one of several things.</summary>
        public string[] Values { get; init; } = Scenes;
    }

    /// <summary>A neighbor who looks after some options, and what they are saying now.</summary>
    private sealed class Host
    {
        public readonly string Key, Name, Picture;
        public readonly CloudVoice.Voice Voice;
        public readonly Choice[] Choices;

        public Texture2D? Portrait;
        public CloudText? NameTag, Plain;
        public CloudNote? Note, Leaving;
        public string Words = string.Empty;
        public Look Look;
        public Choice? About, Waiting;
        public bool IsOn, IsHeard;
        public double Born, SaidAt, WaitsUntil;

        public Host(string key, string name, Gender gender, string picture, params Choice[] choices)
        {
            Key = key;
            Name = name;
            Picture = picture;
            Voice = new CloudVoice.Voice(name, name == Cloud ? NPC.child : NPC.adult, gender);
            Choices = choices;
            ComeIn();
        }

        /// <summary>As if they had just arrived.</summary>
        public void ComeIn()
        {
            Portrait = null;
            NameTag = Plain = null;
            Note = Leaving = null;
            Words = string.Empty;
            Look = new Look(CloudMood.Day, CloudIcons.Neutral);
            About = Waiting = null;
            Born = -1;
        }
    }

    private static Choice Flag(string name, string picture, Look yes, Look no, Func<TogetherOptions, bool> get, Action<TogetherOptions, bool> set)
        => new(name, picture, yes, no, options => get(options), (options, value) => set(options, (bool)value));

    private static readonly Host[] Hosts =
    {
        new("hatcloud", Cloud, Gender.Undefined, "own:hand",
            new Choice(nameof(TogetherOptions.CloudCompany), "own:hand", new(CloudMood.Sunny, CloudIcons.Love), new(CloudMood.Sad, CloudIcons.Sad),
                static o => o.CloudCompany, static (o, v) => o.CloudCompany = (string)v) { Values = Companies },
            new Choice(nameof(TogetherOptions.SkyTraffic), "own:plane", new(CloudMood.Sunny, CloudIcons.Happy), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.SkyTraffic, static (o, v) => o.SkyTraffic = (string)v) { Values = Traffics }),
        new("clouds", "Elliott", Gender.Male, "own:talk",
            new Choice(nameof(TogetherOptions.Chatter), "own:hand", new(CloudMood.Sunny, CloudIcons.Happy), new(CloudMood.Sleepy, CloudIcons.Sad),
                static o => o.Chatter, static (o, v) => o.Chatter = (string)v) { Values = Talks },
            Flag(nameof(TogetherOptions.LivingClouds), "own:talk", new(CloudMood.Shiny, CloudIcons.Happy), new(CloudMood.Day, CloudIcons.Sad),
                static o => o.LivingClouds, static (o, v) => o.LivingClouds = v),
            Flag(nameof(TogetherOptions.CloudSkies), "own:sunset", new(CloudMood.Sad, CloudIcons.Special), new(CloudMood.Day, CloudIcons.Sad),
                static o => o.CloudSkies, static (o, v) => o.CloudSkies = v),
            Flag(nameof(TogetherOptions.LettersOneByOne), "own:quill", new(CloudMood.Breeze, CloudIcons.Happy), new(CloudMood.Sunny, CloudIcons.Special),
                static o => o.LettersOneByOne, static (o, v) => o.LettersOneByOne = v),
            new Choice(nameof(TogetherOptions.CloudVoiceVolume), "cursors:516,1916,7,10", new(CloudMood.Music, CloudIcons.Happy), new(CloudMood.Sleepy, CloudIcons.Neutral),
                static o => o.CloudVoiceVolume, static (o, v) => o.CloudVoiceVolume = (int)v)),
        new("wheel", "Haley", Gender.Female, "own:camera",
            Flag(nameof(TogetherOptions.CloudWheel), "own:hand", new(CloudMood.Sunny, CloudIcons.Happy), new(CloudMood.Storm, Angry),
                static o => o.CloudWheel, static (o, v) => o.CloudWheel = v),
            Flag(nameof(TogetherOptions.LivingCard), "own:camera", new(CloudMood.Shiny, CloudIcons.Happy), new(CloudMood.Storm, Angry),
                static o => o.LivingCard, static (o, v) => o.LivingCard = v)),
        new("walks", "Leah", Gender.Female, "own:steps",
            Flag(nameof(TogetherOptions.NaturalWalking), "own:steps", new(CloudMood.Breeze, CloudIcons.Happy), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.NaturalWalking, static (o, v) => o.NaturalWalking = v),
            Flag(nameof(TogetherOptions.HoldHands), "own:heart", new(CloudMood.Love, CloudIcons.Love), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.HoldHands, static (o, v) => o.HoldHands = v),
            Flag(nameof(TogetherOptions.CuriousSteps), "(O)404", new(CloudMood.Sunny, CloudIcons.Happy), new(CloudMood.Sad, CloudIcons.Sad),
                static o => o.CuriousSteps, static (o, v) => o.CuriousSteps = v),
            Flag(nameof(TogetherOptions.Footprints), "(B)504", new(CloudMood.Snow, CloudIcons.Happy), new(CloudMood.Night, CloudIcons.Special),
                static o => o.Footprints, static (o, v) => o.Footprints = v)),
        new("gifts", "Evelyn", Gender.Female, "cursors:229,410,14,14",
            new Choice(nameof(TogetherOptions.CompanionGifts), "cursors:229,410,14,14", new(CloudMood.Love, CloudIcons.Happy), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.CompanionGifts, static (o, v) => o.CompanionGifts = (string)v) { Values = Gifts },
            new Choice(nameof(TogetherOptions.GiftKey), string.Empty, new(CloudMood.Sunny, CloudIcons.Happy), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.GiftKey, static (o, v) => o.GiftKey = (KeybindList)v)),
        new("harvest", "Pierre", Gender.Male, "(O)24",
            new Choice(nameof(TogetherOptions.HarvestQuality), "cursors:346,392,8,8", new(CloudMood.Shiny, CloudIcons.Happy), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.HarvestQuality, static (o, v) => o.HarvestQuality = (string)v) { Values = Qualities }),
        new("chests", "Robin", Gender.Female, "chest",
            Flag(nameof(TogetherOptions.TidyChests), "own:crate", new(CloudMood.Sunny, CloudIcons.Happy), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.TidyChests, static (o, v) => o.TidyChests = v),
            Flag(nameof(TogetherOptions.TidyOffers), "own:talk", new(CloudMood.Sunny, CloudIcons.Happy), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.TidyOffers, static (o, v) => o.TidyOffers = v),
            Flag(nameof(TogetherOptions.ChestLabels), "chest", new(CloudMood.Shiny, CloudIcons.Happy), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.ChestLabels, static (o, v) => o.ChestLabels = v)),
        new("evenings", "Penny", Gender.Female, "(O)224",
            Flag(nameof(TogetherOptions.HomeEvenings), "(O)224", new(CloudMood.Yummy, CloudIcons.Happy), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.HomeEvenings, static (o, v) => o.HomeEvenings = v),
            Flag(nameof(TogetherOptions.PillowTalk), "own:couple", new(CloudMood.Night, CloudIcons.Love), new(CloudMood.Sleepy, CloudIcons.Neutral),
                static o => o.PillowTalk, static (o, v) => o.PillowTalk = v),
            Flag(nameof(TogetherOptions.BedtimeStories), "(O)102", new(CloudMood.Night, CloudIcons.Happy), new(CloudMood.Sleepy, CloudIcons.Neutral),
                static o => o.BedtimeStories, static (o, v) => o.BedtimeStories = v),
            Flag(nameof(TogetherOptions.ChildMoments), "own:steps", new(CloudMood.Love, CloudIcons.Love), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.ChildMoments, static (o, v) => o.ChildMoments = v),
            Flag(nameof(TogetherOptions.FamilyMoments), "(O)336", new(CloudMood.Love, CloudIcons.Love), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.FamilyMoments, static (o, v) => o.FamilyMoments = v)),
        new("wishes", "Maru", Gender.Female, "keep:star_chart",
            Flag(nameof(TogetherOptions.Memories), "own:talk", new(CloudMood.Shiny, CloudIcons.Happy), new(CloudMood.Day, CloudIcons.Special),
                static o => o.Memories, static (o, v) => o.Memories = v),
            Flag(nameof(TogetherOptions.Wishes), "keep:star_chart", new(CloudMood.Night, CloudIcons.Happy), new(CloudMood.Sad, CloudIcons.Sad),
                static o => o.Wishes, static (o, v) => o.Wishes = v),
            Flag(nameof(TogetherOptions.StarPhotos), "own:camera", new(CloudMood.Shiny, CloudIcons.Happy), new(CloudMood.Day, CloudIcons.Special),
                static o => o.StarPhotos, static (o, v) => o.StarPhotos = v)),
        new("duo", "Abigail", Gender.Female, "(W)4",
            Flag(nameof(TogetherOptions.DuoStrikes), "(W)4", new(CloudMood.Shiny, CloudIcons.Special), new(CloudMood.Sad, CloudIcons.Sad),
                static o => o.DuoStrikes, static (o, v) => o.DuoStrikes = v),
            new Choice(nameof(TogetherOptions.DuoKey), string.Empty, new(CloudMood.Day, CloudIcons.Happy), new(CloudMood.Rain, CloudIcons.Neutral),
                static o => o.DuoKey, static (o, v) => o.DuoKey = (KeybindList)v),
            new Choice(nameof(TogetherOptions.DuoScene), "own:couple", new(CloudMood.Shiny, CloudIcons.Special), new(CloudMood.Storm, Angry),
                static o => o.DuoScene, static (o, v) => o.DuoScene = (string)v)),
        new("games", "Sam", Gender.Male, "own:kite",
            Flag(nameof(TogetherOptions.SeasonGames), "own:kite", new(CloudMood.Sunny, CloudIcons.Happy), new(CloudMood.Sad, CloudIcons.Sad),
                static o => o.SeasonGames, static (o, v) => o.SeasonGames = v)),
        new("workshop", "Emily", Gender.Female, "own:shirt",
            Flag(nameof(TogetherOptions.CompanionClothes), "own:shirt", new(CloudMood.Love, CloudIcons.Happy), new(CloudMood.Sleepy, CloudIcons.Neutral),
                static o => o.CompanionClothes, static (o, v) => o.CompanionClothes = v),
            Flag(nameof(TogetherOptions.Orders), "own:letter", new(CloudMood.Sunny, CloudIcons.Happy), new(CloudMood.Sad, CloudIcons.Neutral),
                static o => o.Orders, static (o, v) => o.Orders = v),
            Flag(nameof(TogetherOptions.NeighborsWearYours), "(H)1", new(CloudMood.Shiny, CloudIcons.Love), new(CloudMood.Sleepy, CloudIcons.Neutral),
                static o => o.NeighborsWearYours, static (o, v) => o.NeighborsWearYours = v)),
        new("air", Cloud, Gender.Undefined, "own:plane",
            Flag(nameof(TogetherOptions.Flights), "own:plane", new(CloudMood.Sunny, CloudIcons.Happy), new(CloudMood.Sad, CloudIcons.Sad),
                static o => o.Flights, static (o, v) => o.Flights = v),
            Flag(nameof(TogetherOptions.FlightInverted), "own:lever", new(CloudMood.Breeze, CloudIcons.Special), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.FlightInverted, static (o, v) => o.FlightInverted = v),
            Flag(nameof(TogetherOptions.FlightMusic), "cursors:516,1916,7,10", new(CloudMood.Music, CloudIcons.Love), new(CloudMood.Breeze, CloudIcons.Neutral),
                static o => o.FlightMusic, static (o, v) => o.FlightMusic = v),
            new Choice(nameof(TogetherOptions.FlightEngineVolume), "own:wind", new(CloudMood.Shiny, CloudIcons.Happy), new(CloudMood.Sleepy, CloudIcons.Neutral),
                static o => o.FlightEngineVolume, static (o, v) => o.FlightEngineVolume = (int)v),
            new Choice(nameof(TogetherOptions.FlightDetail), "own:sunset", new(CloudMood.Shiny, CloudIcons.Special), new(CloudMood.Day, CloudIcons.Neutral),
                static o => o.FlightDetail, static (o, v) => o.FlightDetail = (string)v) { Values = Details },
            new Choice(nameof(TogetherOptions.KartKey), string.Empty, new(CloudMood.Sunny, CloudIcons.Happy), new(CloudMood.Rain, CloudIcons.Neutral),
                static o => o.KartKey, static (o, v) => o.KartKey = (KeybindList)v))
    };

    // ------------------------------------------------------------------ telling the menu
    /// <summary>The way to the page, for the first one of the mod.</summary>
    internal static void AddLink(IGenericModConfigMenuApi menu, IManifest mod) =>
        menu.AddPageLink(mod, PageId, static () => I18n.Get("config.page.together.link"), static () => I18n.Get("config.page.together.tooltip"));

    internal static void Add(IGenericModConfigMenuApi menu, IConfigStageApi? stage, IManifest mod)
    {
        menu.AddPage(mod, PageId, static () => I18n.Get("config.page.together.title"));
        foreach (Host host in Hosts)
        {
            if (host.Key != FirstKey)
                AddSection(menu, stage, mod, host);
        }
        stage?.OnFieldChanged(mod, Changed);
    }

    /// <summary>What people look for the most, the cloud and the planes, is on the first page of the mod, where it can be found without looking for it.</summary>
    internal static void AddFirst(IGenericModConfigMenuApi menu, IConfigStageApi? stage, IManifest mod)
    {
        foreach (Host host in Hosts)
        {
            if (host.Key == FirstKey)
                AddSection(menu, stage, mod, host);
        }
    }

    private static void AddSection(IGenericModConfigMenuApi menu, IConfigStageApi? stage, IManifest mod, Host host)
    {
        menu.AddSectionTitle(mod, () => I18n.Get("config.section.together." + host.Key));
        stage?.AddComplexOption(mod, static () => string.Empty, (b, at) => Show(b, at, host), height: static () => RowTall * Times);
        foreach (Choice choice in host.Choices)
            AddChoice(menu, mod, choice);
    }

    private static void AddChoice(IGenericModConfigMenuApi menu, IManifest mod, Choice choice)
    {
        string key = choice.Key, field = FieldPrefix + choice.Name;
        Func<string> name = () => I18n.Get(key + ".label"), tip = () => I18n.Get(key + ".desc");
        switch (choice.Get(TogetherOptions.Current))
        {
            case bool:
                menu.AddBoolOption(mod, () => (bool)choice.Get(TogetherOptions.Current), value => choice.Set(TogetherOptions.Current, value), name, tip, field);
                break;
            case int:
                menu.AddNumberOption(mod, () => (int)choice.Get(TogetherOptions.Current), value => choice.Set(TogetherOptions.Current, value), name, tip,
                    0, 100, 5, static value => $"{value}%", field);
                break;
            case string:
                menu.AddTextOption(mod, () => (string)choice.Get(TogetherOptions.Current), value => choice.Set(TogetherOptions.Current, value), name, tip,
                    choice.Values, value => I18n.Get($"{key}.{value}"), field);
                break;
            case KeybindList:
                menu.AddKeybindList(mod, () => (KeybindList)choice.Get(TogetherOptions.Current), value => choice.Set(TogetherOptions.Current, value), name, tip, field);
                break;
        }
    }

    // ------------------------------------------------------------------ what is happening in the menu
    /// <summary>The options as they are in the menu right now, which are not saved yet.</summary>
    private static readonly TogetherOptions Draft = new();

    private static WeakReference<IClickableMenu>? _menu;
    private static double _frame = -1;
    private static int _arrived;
    private static bool _wasDown, _isClicked, _wasReset;

    /// <summary>In a tall window they are twice as large, like everything else there.</summary>
    private static int Times => Game1.uiViewport.Height >= 1200 ? 2 : 1;

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    /// <summary>Everything has gone back to how it was at the beginning, from the first page: somebody will mention it in this one.</summary>
    internal static void WasReset() => _wasReset = true;

    private static void Changed(string field, object value)
    {
        if (!field.StartsWith(FieldPrefix, StringComparison.Ordinal))
            return;
        string name = field[FieldPrefix.Length..];
        foreach (Host host in Hosts)
        {
            foreach (Choice choice in host.Choices)
            {
                if (choice.Name != name)
                    continue;
                choice.Set(Draft, value);
                if (value is int many)
                {
                    // a slider changes many times on its way: it is heard at once, and they say something when it stops
                    TogetherOptions.Pretend(Draft, () => CloudVoice.SpeakInMenu(host.Voice, many / 5 % 7 * 4 + 1));
                    host.Waiting = choice;
                    host.WaitsUntil = Now + SettleMs;
                }
                else
                {
                    Answer(host, choice);
                }
                return;
            }
        }
    }

    private static void Answer(Host host, Choice choice)
    {
        object value = choice.Get(Draft);
        bool isOn = value switch { bool flag => flag, int number => number > 0, string scene => scene != TogetherOptions.SceneOff, KeybindList keys => keys.IsBound, _ => true };
        string what = value is string named ? ".say." + named : isOn ? ".on" : ".off";
        Say(host, choice.Key + what, isOn ? choice.Yes : choice.No, choice, isOn, isHeard: true);
    }

    private static void Say(Host host, string key, Look look, Choice? about, bool isOn, bool isHeard)
    {
        host.Leaving = host.Note;
        host.Leaving?.Leave(Now);
        host.Note = null;
        host.Plain = null;
        host.Words = I18n.Get(key);
        host.Look = look;
        host.About = about;
        host.IsOn = isOn;
        host.IsHeard = isHeard;
        host.SaidAt = Now;
    }

    private static void Greet(Host host, bool isHeard)
    {
        bool isBack = _wasReset && host.Key == "clouds";                 // it is Elliott who says it
        _wasReset &= !isBack;
        Say(host, isBack ? "config.host.clouds.reset" : $"config.host.{host.Key}.hello", new Look(CloudMood.Day, CloudIcons.Neutral), null, isOn: true, isHeard);
    }

    /// <summary>Once in each drawing: whether the page has just been opened, and whether the mouse has been pressed.</summary>
    private static void LookAround(double now)
    {
        if (now == _frame)
            return;
        _frame = now;
        bool isDown = Game1.input.GetMouseState().LeftButton == ButtonState.Pressed;
        _isClicked = isDown && !_wasDown;
        _wasDown = isDown;

        IClickableMenu? menu = Game1.activeClickableMenu is TitleMenu ? TitleMenu.subMenu : Game1.activeClickableMenu;
        while (menu?.GetChildMenu() is { } child)
            menu = child;
        if (menu == null || _menu != null && _menu.TryGetTarget(out IClickableMenu? before) && ReferenceEquals(before, menu))
            return;
        _menu = new WeakReference<IClickableMenu>(menu);
        _arrived = 0;
        _isClicked = false;
        Draft.TakeFrom(TogetherOptions.Current);
        foreach (Host host in Hosts)
            host.ComeIn();
    }

    // ------------------------------------------------------------------ drawing them
    private static void Show(SpriteBatch b, Vector2 at, Host host)
    {
        double now = Now;
        LookAround(now);
        if (host.Born < 0)
            host.Born = now + _arrived++ * NextMs;          // those in sight come out one after another
        else if (host.Waiting is { } settled && now >= host.WaitsUntil)
        {
            host.Waiting = null;
            Answer(host, settled);
        }
        if (host.Words.Length == 0 && now > host.Born + BirthMs)
            Greet(host, isHeard: ReferenceEquals(host, Hosts[0]));
        TogetherOptions.Pretend(Draft, () => Draw(b, at, host, now));
    }

    private static void Draw(SpriteBatch b, Vector2 at, Host host, double now)
    {
        int times = Times, px = times == 1 ? 4 : 6;
        float wide = Math.Min(1200, Game1.uiViewport.Width - 200), left = at.X - wide / 2f;
        var middle = new Vector2(left + (CloudMedallion.CenterX + 4) * times, at.Y + (CloudMedallion.CenterY + 2) * times);
        float open = (float)Math.Clamp((now - host.Born) / BirthMs, 0, 1);
        double since = now - host.SaidAt;

        // who it is: they nod while they talk, and jump a little when something changes
        float hop = host.Note?.IsBeingSaid == true ? MathF.Abs(MathF.Sin((float)now * 0.0125f)) * 1.9f : 0f;
        if (host.About != null && since < 380)
            hop += MathF.Sin((float)since / 380f * MathF.PI) * 5f;
        SkyKind sky = SkyDisc.Over(Context.IsWorldReady ? Game1.currentLocation : null);
        CloudMood clouds = SkyDisc.CloudsOf(sky);
        host.Portrait ??= PortraitOf(host.Name);
        CloudMedallion.Draw(b, host.Portrait, null, host.Look.Face, sky, clouds, middle, times, open, 1f, now, hop);
        if (open >= 1f)
            DrawName(b, host, clouds, middle + new Vector2(0f, 41f * times), px, now);
        if (_isClicked && open >= 1f && Vector2.Distance(new Vector2(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true)), middle) < CloudMedallion.Reach * times)
        {
            _isClicked = false;
            Game1.playSound("dwop");
            Greet(host, isHeard: true);
            since = 0;
        }

        // what they say
        float start = left + (CloudMedallion.Width + 36) * times, y = middle.Y - 3f * times;
        int widest = Math.Min(150 * px, (int)(wide - (CloudMedallion.Width + 36 + 84) * times) - 30);
        host.Leaving?.Draw(b, new Vector2(start + host.Leaving.Width / 2f, y), null, now);
        if (host.Words.Length == 0 || since < (host.Leaving == null ? 0 : 150))
            return;
        float end;
        if (Draft.LivingClouds)
        {
            host.Note ??= new CloudNote(null, host.Words, Draft.CloudSkies ? host.Look.Mood : CloudMood.Day, widest, px: px)
            {
                Voice = host.IsHeard ? host.Voice : null,
                Frame = ValleyBuddies.Utilities.DevicePieces.Clipped
            };
            host.Note.Draw(b, new Vector2(start + host.Note.Width / 2f, y), middle + new Vector2(24f, 2f) * times, now);
            end = start + host.Note.Width;
        }
        else
        {
            end = DrawBox(b, host, start, y, widest, px);
        }
        DrawPicture(b, host, new Vector2(end + 44f * times, y), since, times);
    }

    private static Texture2D? PortraitOf(string name)
    {
        if (name == Cloud)
            return HatCloud.Portrait;
        string sheet = "Portraits\\" + NPC.getTextureNameForCharacter(name);
        return Game1.content.DoesAssetExist<Texture2D>(sheet) ? Game1.content.Load<Texture2D>(sheet) : null;
    }

    /// <summary>The name, on the bank of cloud they lean on, or on a cloud of its own when it does not fit there.</summary>
    private static void DrawName(SpriteBatch b, Host host, CloudMood clouds, Vector2 at, int px, double now)
    {
        CloudText name = host.NameTag ??= CloudText.InRoom(host.Name == Cloud ? I18n.Get("config.host.air.name") : NPC.GetDisplayName(host.Name), 2000, px);
        if (name.Width > CloudMedallion.Bank.Width * Times - 14)
        {
            float pixel = Times;
            CloudSheet plate = CloudSpeech.SheetFor(new Point(((int)(name.Width / pixel) + 14) / 4 * 4, Math.Max(18, (int)(name.Height / pixel) + 3) / 2 * 2), clouds, 1);
            Rectangle source = plate.Breath((int)(now / 230));
            var corner = new Vector2(MathF.Round(at.X - source.Width * pixel / 2f), MathF.Round(at.Y - source.Height * pixel / 2f));
            b.Draw(plate.Texture, corner, source, Color.White, 0f, Vector2.Zero, pixel, SpriteEffects.None, 1f);
        }
        name.Draw(b, at, CloudMoods.Ink(clouds).Text);
    }

    /// <summary>How they talked before there were clouds: a wooden frame with all the words at once.</summary>
    private static float DrawBox(SpriteBatch b, Host host, float start, float y, int widest, int px)
    {
        CloudText words = host.Plain ??= CloudText.InRoom(host.Words, widest, px);
        var box = new Rectangle((int)start, (int)(y - words.Height / 2f) - 24, (int)words.Width + 56, (int)words.Height + 48);
        IClickableMenu.drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), box.X, box.Y, box.Width, box.Height, Color.White, 1f, false);
        words.Draw(b, new Vector2(box.Center.X, box.Center.Y), Game1.textColor);
        return box.Right;
    }

    /// <summary>What it is about: it comes up with a few sparks when it is turned on, and falls to one side when it is turned off.</summary>
    private static void DrawPicture(SpriteBatch b, Host host, Vector2 at, double since, int times)
    {
        float grown = (float)Math.Clamp(since / 420, 0, 1), back = grown - 1f;
        float swell = 1f + 2.7f * back * back * back + 1.7f * back * back;
        if (swell <= 0f)
            return;
        if (host.About is not { } about)
        {
            CloudIcons.Draw(b, host.Picture, at, 48 * times, Color.White, swell);
            return;
        }
        if (about.Get(TogetherOptions.Current) is KeybindList keys)
        {
            DuoModule.DrawCap(b, KeyLabel.Of(keys), at, swell, 1f);
            return;
        }
        if (!host.IsOn)
        {
            float fallen = 1f - MathF.Abs(MathF.Cos(grown * MathF.PI * 1.5f)) * (1f - grown);
            CloudIcons.Draw(b, about.Picture, at + new Vector2(0f, 10f * times * fallen), 48 * times, new Color(126, 122, 146) * 0.8f, 1f, 0.34f * fallen);
            return;
        }
        CloudIcons.Draw(b, about.Picture, at, 48 * times, Color.White, swell);
        float spark = (float)(since / 620);
        for (int i = 0; i < 6 && spark < 1f; i++)
        {
            float way = i / 6f * MathF.Tau + 0.4f;
            CloudBits.Draw(b, CloudBit.Sparkle, at + new Vector2(MathF.Cos(way), MathF.Sin(way)) * ((18f + 24f * MathF.Sqrt(spark)) * times), Color.White * (1f - spark), 2f + times);
        }
    }
}
