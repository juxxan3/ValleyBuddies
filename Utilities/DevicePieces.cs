using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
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

    /// <summary>Whether the player points with a mouse or a finger, and not with a gamepad.</summary>
    internal static bool WasMouseVisible => MouseSeen.Of();

    internal static bool IsCursorShown => CursorAlpha.Of() > 0f;

    internal static void ShowCursor(int cursor) => Cursor.Put(null, cursor);

    internal static bool IsGameThingUnderCursor => OverAction.Of() || OverInspection.Of() || OverSpeech.Of();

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
