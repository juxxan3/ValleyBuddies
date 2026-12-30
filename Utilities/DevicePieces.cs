using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Netcode;
using StardewModdingAPI;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;
using StardewValley.Objects;

namespace ValleyBuddies.Utilities;

/// <summary>
/// The pieces of the game that the phone has in another way, or may not have. SMAPI does not load a mod that names a piece that
/// is missing, even if it never uses it, so these are looked for by name. Where one is missing, its quiet answer is given.
/// </summary>
internal static class DevicePieces
{
    /// <summary>A field or property of the game, or nothing.</summary>
    private sealed class Piece<T>
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private readonly FieldInfo? _field;
        private readonly PropertyInfo? _property;
        private readonly T _otherwise;

        internal Piece(Type owner, string name, T otherwise)
        {
            _otherwise = otherwise;
            _field = owner.GetField(name, Any);
            if (_field == null)
                _property = owner.GetProperty(name, Any);
        }

        internal bool Exists => _field?.FieldType == typeof(T) || _property?.PropertyType == typeof(T);

        internal T Of(object? whose = null) =>
            (_field != null ? _field.GetValue(whose) : _property?.CanRead == true ? _property.GetValue(whose) : null) is T found ? found : _otherwise;

        internal void Put(object? whose, T value)
        {
            if (_field?.FieldType == typeof(T) && !_field.IsInitOnly)
                _field.SetValue(whose, value);
            else if (_property?.PropertyType == typeof(T) && _property.CanWrite)
                _property.SetValue(whose, value);
        }
    }

    /// <summary>A method of the game with exactly these parameters, or nothing.</summary>
    private static TDelegate? Method<TDelegate>(Type owner, string name, params Type[] parameters) where TDelegate : Delegate =>
        owner.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance, null, parameters, null) is { } method
            ? Delegate.CreateDelegate(typeof(TDelegate), method, throwOnBindFailure: false) as TDelegate
            : null;

    // ------------------------------------------------------------------ what the carpenter still has to do
    private static readonly Piece<NetInt?> HouseWork = new(typeof(Farmer), "daysUntilHouseUpgrade", null), TownWork = new(typeof(StardewValley.Locations.Town), "daysUntilCommunityUpgrade", null);

    /// <summary>Whether somebody waits for a larger house, or the town for something new.</summary>
    internal static bool HasHouseWork(Farmer who) => HouseWork.Of(who)?.Value > 0;

    internal static bool HasTownWork(GameLocation? town) => town is StardewValley.Locations.Town && TownWork.Of(town)?.Value > 0;

    // ------------------------------------------------------------------ the rooms the game remembers
    private static readonly Action? Rooms = Method<Action>(typeof(Game1), "flushLocationLookup");

    /// <summary>
    /// The game remembers every room it has looked for. When a building goes to another map, the players who are not the host
    /// get a new room, and the old one, whose door leads to the old map, must not be found any more.
    /// </summary>
    internal static void ForgetRooms() => Rooms?.Invoke();

    // ------------------------------------------------------------------ the pointer
    internal const int ArrowCursor = 0, GrabCursor = 2, TalkCursor = 4, LookCursor = 5;

    private static readonly Piece<bool> MouseSeen = new(typeof(Game1), "wasMouseVisibleThisFrame", true);
    private static readonly Piece<int> Cursor = new(typeof(Game1), "mouseCursor", 0);
    private static readonly Piece<float> CursorAlpha = new(typeof(Game1), "mouseCursorTransparency", 1f);
    private static readonly Piece<bool> OverAction = new(typeof(Game1), "isActionAtCurrentCursorTile", false);
    private static readonly Piece<bool> OverInspection = new(typeof(Game1), "isInspectionAtCurrentCursorTile", false);
    private static readonly Piece<bool> OverSpeech = new(typeof(Game1), "isSpeechAtCurrentCursorTile", false);
    private static readonly Func<bool, bool>? LeftClick = Method<Func<bool, bool>>(typeof(Game1), "didPlayerJustLeftClick", typeof(bool));
    private static readonly Func<Vector2, Farmer, bool>? CheckAt = Method<Func<Vector2, Farmer, bool>>(typeof(Game1), "tryToCheckAt", typeof(Vector2), typeof(Farmer));
    private static readonly Action<Farmer>? Fire = Method<Action<Farmer>>(typeof(Farmer), "FireTool");
    private static readonly Func<GameLocation, int, int, Farmer, bool>? Actionable =
        Method<Func<GameLocation, int, int, Farmer, bool>>(typeof(GameLocation), "isActionableTile", typeof(int), typeof(int), typeof(Farmer));

    /// <summary>Whether the player points with a mouse or a finger, and not with a gamepad.</summary>
    internal static bool WasMouseVisible => PhoneScreen.IsTouch || MouseSeen.Of();

    internal static bool IsCursorShown => CursorAlpha.Of() > 0f;

    internal static void ShowCursor(int cursor) => Cursor.Put(null, cursor);

    /// <summary>
    /// Whether the game has something of its own to press on in that tile. What it remembers about the pointer is a moment old, and it is
    /// about another place when a finger jumps or when somebody plays with a gamepad, so it is asked about this very tile.
    /// </summary>
    internal static bool IsGameThingAt(GameLocation place, Vector2 tile)
    {
        bool isInspection = OverInspection.Of(), isSpeech = OverSpeech.Of();
        if (Actionable == null)
            return OverAction.Of() || isInspection || isSpeech;
        float alpha = CursorAlpha.Of();
        bool isThing = Actionable(place, (int)tile.X, (int)tile.Y, Game1.player);
        // it was only a question: the pointer stays as it was
        OverInspection.Put(null, isInspection);
        OverSpeech.Put(null, isSpeech);
        CursorAlpha.Put(null, alpha);
        return isThing;
    }

    internal static bool JustLeftClicked() => LeftClick?.Invoke(true) ?? false;

    internal static bool TryToCheckAt(Vector2 tile, Farmer who) => CheckAt?.Invoke(tile, who) ?? false;

    internal static void FireTool(Farmer who) => Fire?.Invoke(who);

    // ------------------------------------------------------------------ the screen
    /// <summary>Draws only inside the rectangle that was set before.</summary>
    internal static readonly RasterizerState Clipped = new() { ScissorTestEnable = true };

    private static readonly Piece<bool> ActiveWindow = new(typeof(Game1), "IsActiveNoOverlay", true);
    private static readonly Piece<bool> PausesAway = new(typeof(Options), "pauseWhenOutOfFocus", false);
    private static readonly Piece<bool> Flashes = new(typeof(Options), "screenFlash", true);
    private static readonly Piece<bool> OtherFont = new(typeof(Options), "useAlternateFont", false);
    private static readonly Piece<bool> SmoothChinese = new(typeof(Options), "useChineseSmoothFont", false);
    private static readonly Piece<bool> QuietAnimals = new(typeof(Options), "muteAnimalSounds", false);
    private static readonly Piece<bool> Lighting = new(typeof(Game1), "drawLighting", false);
    private static readonly Piece<bool> HealthBar = new(typeof(Game1), "showingHealthBar", false);
    private static readonly Func<bool>? SmallMap = Method<Func<bool>>(typeof(Game1), "isOutdoorMapSmallerThanViewport");
    private static readonly Piece<object?> Currencies = new(typeof(Game1), "specialCurrencyDisplay", null);
    private static readonly Piece<object?> Buffs = new(typeof(Game1), "buffsDisplay", null);
    private static readonly Dictionary<Type, Piece<System.Collections.ICollection?>> CurrencyLists = new();
    private static readonly Dictionary<Type, MethodInfo?> BuffCounts = new();

    /// <summary>Whether the window lost the player's attention and they want the game to wait then.</summary>
    internal static bool IsAway => PausesAway.Of(Game1.options) && !ActiveWindow.Of(Game1.game1);

    internal static bool HasFlashes => Flashes.Of(Game1.options);
    internal static bool UsesOtherFont => OtherFont.Of(Game1.options);
    internal static bool UsesSmoothChinese => SmoothChinese.Of(Game1.options);
    internal static bool AreAnimalsQuiet => QuietAnimals.Of(Game1.options);
    internal static bool IsLit => Lighting.Of();
    internal static bool ShowsHealth => HealthBar.Of();
    internal static bool IsMapSmall => SmallMap?.Invoke() ?? false;

    /// <summary>How many special coins the game is showing in its corner.</summary>
    internal static int CurrenciesShown
    {
        get
        {
            if (Currencies.Of() is not { } display)
                return 0;
            if (!CurrencyLists.TryGetValue(display.GetType(), out Piece<System.Collections.ICollection?>? list))
                CurrencyLists[display.GetType()] = list = new(display.GetType(), "displayedCurrencies", null);
            return list.Of(display)?.Count ?? 0;
        }
    }

    internal static int BuffsShown
    {
        get
        {
            if (Buffs.Of() is not { } display)
                return 0;
            if (!BuffCounts.TryGetValue(display.GetType(), out MethodInfo? count))
                BuffCounts[display.GetType()] = count = display.GetType().GetMethod("getNumBuffs", Type.EmptyTypes);
            return count?.Invoke(display, null) is int many ? many : 0;
        }
    }

    // ------------------------------------------------------------------ the money
    private static readonly Action<DayTimeMoneyBox, SpriteBatch, int, int>? MoneyBox =
        Method<Action<DayTimeMoneyBox, SpriteBatch, int, int>>(typeof(DayTimeMoneyBox), "drawMoneyBox", typeof(SpriteBatch), typeof(int), typeof(int));

    /// <summary>The box with the player's money, in this place.</summary>
    internal static void DrawMoney(SpriteBatch b, int x, int y)
    {
        if (MoneyBox != null)
        {
            MoneyBox(Game1.dayTimeMoneyBox, b, x, y);
            return;
        }
        string money = Game1.player.Money.ToString("N0", System.Globalization.CultureInfo.CurrentCulture) + "g";
        Vector2 size = Game1.smallFont.MeasureString(money);
        IClickableMenu.drawTextureBox(b, Game1.mouseCursors, new Rectangle(384, 373, 18, 18), x, y, (int)size.X + 48, (int)size.Y + 32, Color.White, 4f, drawShadow: false);
        Utility.drawTextWithShadow(b, money, Game1.smallFont, new Vector2(x + 24, y + 18), Game1.textColor);
    }

    // ------------------------------------------------------------------ the large letters
    private static readonly Piece<float> Zoom = new(typeof(SpriteText), "fontPixelZoom", 3f);
    private static readonly Piece<float> RealZoom = new(typeof(SpriteText), "FontPixelZoom", 3f);
    private static readonly Piece<bool> EnglishOnly = new(typeof(SpriteText), "forceEnglishFont", false);

    internal static float LetterZoom
    {
        get => Zoom.Of();
        set => Zoom.Put(null, value);
    }

    internal static float RealLetterZoom => RealZoom.Exists ? RealZoom.Of() : LetterZoom;
    internal static bool UsesEnglishFont => EnglishOnly.Of();

    // ------------------------------------------------------------------ questions
    private static readonly Piece<Response[]?> Answers = new(typeof(DialogueBox), "responses", null);
    private static readonly Piece<List<Response>?> AnswerList = new(typeof(DialogueBox), "responses", null);
    private static readonly Func<DialogueBox, string>? Words = Method<Func<DialogueBox, string>>(typeof(DialogueBox), "getCurrentString");
    private static readonly Piece<bool> OptionsShown = new(typeof(DialogueBox), "_showedOptions", false);
    private static readonly Piece<bool> Moving = new(typeof(DialogueBox), "transitioning", false);
    private static readonly Piece<int> Letters = new(typeof(DialogueBox), "characterIndexInDialogue", 0);
    private static readonly Piece<List<ClickableComponent>?> Cells = new(typeof(DialogueBox), "responseCC", null);
    private static readonly Piece<int> TallQuestion = new(typeof(DialogueBox), "heightForQuestions", 0);
    private static readonly Piece<int> Selected = new(typeof(DialogueBox), "selectedResponse", -1);
    private static readonly Piece<int> BoxX = new(typeof(DialogueBox), "x", 0);
    private static readonly Piece<int> BoxY = new(typeof(DialogueBox), "y", 0);
    private static readonly Action<DialogueBox, SpriteBatch, int, int, int, int>? Wood =
        Method<Action<DialogueBox, SpriteBatch, int, int, int, int>>(typeof(DialogueBox), "drawBox", typeof(SpriteBatch), typeof(int), typeof(int), typeof(int), typeof(int));

    /// <summary>Whether the question box is made of the same pieces as on a computer.</summary>
    internal static bool HasSameQuestions { get; } = Constants.TargetPlatform != GamePlatform.Android && Answers.Exists && Words != null && OptionsShown.Exists && Moving.Exists
        && Cells.Exists && TallQuestion.Exists && Selected.Exists && BoxX.Exists && BoxY.Exists && Wood != null;

    internal static Response[]? AnswersOf(DialogueBox box) => Answers.Of(box) ?? AnswerList.Of(box)?.ToArray();
    internal static string WordsOf(DialogueBox box) => Words?.Invoke(box) ?? string.Empty;
    internal static bool ShowsAnswers(DialogueBox box) => OptionsShown.Of(box);
    internal static void ShowsAnswers(DialogueBox box, bool value) => OptionsShown.Put(box, value);
    internal static bool IsMoving(DialogueBox box) => Moving.Of(box);

    /// <summary>How many letters of the sentence are already written.</summary>
    internal static int LettersOf(DialogueBox box) => Letters.Of(box);
    internal static List<ClickableComponent>? CellsOf(DialogueBox box) => Cells.Of(box);
    internal static void CellsOf(DialogueBox box, List<ClickableComponent> value) => Cells.Put(box, value);
    internal static int HeightOf(DialogueBox box) => TallQuestion.Of(box);
    internal static int SelectedOf(DialogueBox box) => Selected.Of(box);
    internal static void SelectedOf(DialogueBox box, int value) => Selected.Put(box, value);
    internal static void DrawWood(DialogueBox box, SpriteBatch b, Rectangle place) => Wood?.Invoke(box, b, place.X, place.Y, place.Width, place.Height);

    internal static void Place(DialogueBox box, int x, int y, int height)
    {
        BoxX.Put(box, x);
        BoxY.Put(box, y);
        TallQuestion.Put(box, height);
    }

    // ------------------------------------------------------------------ the tools and the edge of a phone
    private static readonly Piece<int> GlassEdge = new(typeof(Game1), "xEdge", 0);
    private static readonly Piece<int> ToolsEdge = new(typeof(Game1), "toolbarPaddingX", 0);
    private static readonly Piece<bool> ToolsUpright = new(typeof(Options), "verticalToolbar", false);
    private static readonly Piece<bool> ToolsAbove = new(typeof(Toolbar), "alignTop", false);
    private static readonly Piece<int> ToolsTall = new(typeof(Toolbar), "toolbarHeight", 96);
    private static readonly Piece<int> ToolSide = new(typeof(Toolbar), "itemSlotSize", 64);
    private static readonly Piece<List<ClickableComponent>?> ToolCells = new(typeof(Toolbar), "buttons", null);

    /// <summary>What a phone keeps free at its sides, for the camera and the round corners of the glass.</summary>
    internal static int SideEdge => Math.Clamp(GlassEdge.Of(), 0, Math.Max(0, Game1.uiViewport.Width / 6));

    /// <summary>
    /// v12.1.3 Where the tools of a phone stand, in pixels of the interface. The player can have them as a row, at the top or at the
    /// bottom, or as a column at the left. Empty when they are not seen.
    /// </summary>
    internal static Rectangle PhoneTools()
    {
        Toolbar? toolbar = null;
        for (int i = 0; i < Game1.onScreenMenus.Count && toolbar == null; i++)
            toolbar = Game1.onScreenMenus[i] as Toolbar;
        if (toolbar == null || !Game1.displayHUD || Game1.eventUp)
            return Rectangle.Empty;

        int wide = Game1.uiViewport.Width, tall = Game1.uiViewport.Height;
        Rectangle all = Rectangle.Empty;
        foreach (ClickableComponent cell in ToolCells.Of(toolbar) ?? new List<ClickableComponent>())
        {
            Rectangle place = cell.bounds;
            if (place.Width > 0 && place.Height > 0 && place.Center.X > 0 && place.Center.Y > 0 && place.Center.X < wide && place.Center.Y < tall)
                all = all.IsEmpty ? place : Rectangle.Union(all, place);
        }
        // a row or a column: anything else is not where they are drawn
        if (!all.IsEmpty && (all.Width < wide / 3 || all.Height < tall / 3))
            return all;
        if (ToolsUpright.Of(Game1.options))
            return new Rectangle(0, 0, ToolsEdge.Of() + ToolSide.Of(toolbar) + 12, tall);
        return ToolsAbove.Of(toolbar) ? new Rectangle(0, 0, wide, ToolsTall.Of(toolbar) + 10) : Rectangle.Empty;
    }

    // ------------------------------------------------------------------ the evening at home
    private static readonly Piece<string> SkyTomorrow = new(typeof(Game1), "weatherForTomorrow", Game1.weather_sunny);
    private static readonly Func<WorldDate, string, string>? Forecast = Method<Func<WorldDate, string, string>>(typeof(Game1), "getWeatherModificationsForDate", typeof(WorldDate), typeof(string));
    private static readonly Piece<Item?> LastInHand = new(typeof(Farmer), "mostRecentlyGrabbedItem", null);
    private static readonly Action<Farmer>? Swallow = Method<Action<Farmer>>(typeof(Farmer), "doneEating");
    private static readonly Func<NPC, string, bool>? DayWritten = Method<Func<NPC, string, bool>>(typeof(NPC), "hasMasterScheduleEntry", typeof(string));
    private static readonly Func<GameLocation, string, string[]?, bool>? Reply = Method<Func<GameLocation, string, string[]?, bool>>(typeof(GameLocation), "answerDialogueAction", typeof(string), typeof(string[]));
    private static readonly Func<GameLocation, Response[]>? YesNo = Method<Func<GameLocation, Response[]>>(typeof(GameLocation), "createYesNoResponses");
    private static readonly MethodInfo? SitOn = typeof(Farmer).GetMethod("BeginSitting");
    private static readonly MethodInfo? Tokens = typeof(Game1).Assembly.GetType("StardewValley.TokenizableStrings.TokenParser")?.GetMethod("ParseText", BindingFlags.Public | BindingFlags.Static);

    private static readonly Func<string, bool, string>? KindOfAnimal = Method<Func<string, bool, string>>(typeof(FarmAnimal), "GetDisplayName", typeof(string), typeof(bool));

    private static readonly Piece<bool> RainBefore = new(typeof(Game1), "wasRainingYesterday", false);
    private static readonly Piece<Netcode.NetBool?> Grazing = new(typeof(FarmAnimal), "isEating", null);

    internal static bool RainedYesterday => RainBefore.Of();

    /// <summary>Whether a farm animal is eating grass at this moment.</summary>
    internal static bool IsGrazing(FarmAnimal animal) => Grazing.Of(animal)?.Value ?? false;

    /// <summary>How the game calls a kind of animal: "White Chicken".</summary>
    internal static string? AnimalName(string kind) => KindOfAnimal?.Invoke(kind, false) is { Length: > 0 } name ? name : null;

    /// <summary>What the television would say about a day: some days of the year have their weather decided.</summary>
    internal static string WeatherOf(WorldDate day) => Forecast?.Invoke(day, SkyTomorrow.Of()) ?? SkyTomorrow.Of();

    /// <summary>Swallows a dish, with everything that dish does.</summary>
    internal static void Eat(Farmer who, StardewValley.Object dish)
    {
        who.itemToEat = dish;
        LastInHand.Put(who, dish);
        Swallow?.Invoke(who);
    }

    internal static void Sit(Farmer who, Furniture chair) => SitOn?.Invoke(who, new object[] { chair });

    /// <summary>Whether a neighbor has something written for a day in their schedule.</summary>
    internal static bool HasDay(NPC who, string key) => DayWritten?.Invoke(who, key) ?? false;

    /// <summary>Answers a question of the game that has already been asked.</summary>
    internal static void Answer(GameLocation place, string answer) => Reply?.Invoke(place, answer, null);

    internal static Response[] YesOrNo(GameLocation place) => YesNo?.Invoke(place) ?? new Response[]
    {
        new("Yes", Game1.content.LoadString("Strings\\Lexicon:QuestionDialogue_Yes")), new("No", Game1.content.LoadString("Strings\\Lexicon:QuestionDialogue_No"))
    };

    /// <summary>The words of a text of the game's data, which may only say where they are.</summary>
    internal static string WordsOf(string text)
    {
        if (Tokens == null)
            return text;
        object?[] given = new object?[Tokens.GetParameters().Length];
        given[0] = text;
        return Tokens.Invoke(null, given) as string ?? string.Empty;
    }

    // ------------------------------------------------------------------ shops and names
    private static readonly Piece<ISalable?> Bought = new(typeof(ShopMenu), "heldItem", null);
    private static readonly Type? NameMenu = typeof(Game1).Assembly.GetType("StardewValley.Menus.NamingMenu");
    private static readonly Type? NameDone = NameMenu?.GetNestedType("doneNamingBehavior");
    private static readonly ConstructorInfo? NewNameMenu = NameDone == null ? null : NameMenu!.GetConstructor(new[] { NameDone, typeof(string), typeof(string) });

    /// <summary>Takes out of the pointer what has just been bought.</summary>
    internal static void DropBought(ShopMenu menu) => Bought.Put(menu, null);

    /// <summary>Opens the window of the game where a name is written. Without that window, the suggested name stays.</summary>
    internal static void AskName(Action<string> done, string title, string suggested, bool isLong = false)
    {
        if (NewNameMenu != null && Delegate.CreateDelegate(NameDone!, done.Target, done.Method, throwOnBindFailure: false) is { } answer
            && NewNameMenu.Invoke(new object[] { answer, title, suggested }) is IClickableMenu window)
        {
            Game1.activeClickableMenu = window;
            if (isLong)
                Widen(window);
        }
        else
        {
            done(suggested);
        }
    }

    /// <summary>A whole sentence needs more room than a name, and no dice.</summary>
    private static void Widen(IClickableMenu window)
    {
        object? Part(string name) => window.GetType().GetField(name)?.GetValue(window);
        if (Part("textBox") is not TextBox box)
            return;
        int wide = Math.Min(860, Game1.uiViewport.Width - 420);
        if (wide <= box.Width)
            return;
        (box.X, box.Width) = ((Game1.uiViewport.Width - wide) / 2 - 48, wide);
        typeof(TextBox).GetField("limitWidth")?.SetValue(box, false);
        typeof(TextBox).GetField("textLimit")?.SetValue(box, 90);
        if (Part("textBoxCC") is ClickableComponent place)
            place.bounds = new Rectangle(box.X, box.Y, wide, 48);
        if (Part("doneNamingButton") is ClickableComponent ready)
            ready.bounds.X = box.X + wide + 36;
        if (Part("randomButton") is ClickableComponent dice)
            dice.visible = false;
    }

    // ------------------------------------------------------------------ chests, letters and the chat
    private static readonly Piece<Item?> SourceItem = new(typeof(ItemGrabMenu), "sourceItem", null);
    private static readonly Piece<object?> Context = new(typeof(ItemGrabMenu), "context", null);
    private static readonly Piece<object?> SpecialObject = new(typeof(ItemGrabMenu), "specialObject", null);   // its name on the phone
    private static readonly Piece<bool> FromCollection = new(typeof(LetterViewerMenu), "isFromCollection", false);
    private static readonly Piece<string?> MailTitle = new(typeof(LetterViewerMenu), "mailTitle", null);
    private static readonly Piece<List<ClickableComponent>?> Gifts = new(typeof(LetterViewerMenu), "itemsToGrab", null);
    private static readonly Piece<int> ChatTime = new(typeof(ChatMessage), "timeLeftToDisplay", 0);
    private static readonly Piece<float> ChatAlpha = new(typeof(ChatMessage), "alpha", 1f);

    /// <summary>The chest whose page this is.</summary>
    internal static Chest? ChestOf(ItemGrabMenu page) => SourceItem.Of(page) as Chest ?? Context.Of(page) as Chest ?? SpecialObject.Of(page) as Chest;

    /// <summary>The name of a letter that has just arrived; nothing for one that is read again.</summary>
    internal static string? NameOf(LetterViewerMenu letter) => FromCollection.Of(letter) ? null : MailTitle.Of(letter);
    internal static IEnumerable<ClickableComponent> GiftsOf(LetterViewerMenu letter) => Gifts.Of(letter) ?? new List<ClickableComponent>();

    internal static int TimeLeft(ChatMessage line) => ChatTime.Of(line);
    internal static void TimeLeft(ChatMessage line, int value) => ChatTime.Put(line, value);
    internal static void Hide(ChatMessage line)
    {
        ChatTime.Put(line, 0);
        ChatAlpha.Put(line, 0f);
    }
}
