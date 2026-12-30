using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>
/// A film at home: a sheet hung on the wall, the sofa, a bowl of popcorn and one of the films that are not at the theater now.
/// The pictures, the words and the music are the ones of the game, or of whichever mod adds films to it.
/// </summary>
internal sealed class HomeFilm : PaintedRoom
{
    private const int Popcorn = 1, Mate = 2, Page = 60;
    private const int ScreenX = 70, ScreenY = 12, FrameWide = 90, FrameTall = 61, SofaX = 58, SofaY = 128, Handfuls = 12;
    private const float MeX = 142f, MateX = 178f, Seated = 162f;
    private const string SeenKey = "juxxan3.ValleyBuddies/films";

    private static readonly Rectangle PopcornPiece = new(76, 0, 26, 24);
    private static readonly Color Veil = new(10, 8, 40), Cream = new(255, 246, 226);
    private static readonly Color[] Bulbs = { new(255, 196, 96), new(255, 128, 120), new(140, 220, 150), new(130, 180, 255) };

    private enum Part { Frame, Music, Sound, Wait, Text, Flash }

    /// <param name="Value">A tune, a sound or some words.</param>
    /// <param name="Number">Which picture of the film.</param>
    private readonly record struct Shot(Part What, string Value, int Number, double Ms);

    /// <summary>A film, ready to be shown.</summary>
    private sealed record Reel(string Id, string Title, Texture2D Sheet, int Index, string Mood, List<Shot> Shots);

    private readonly NPC _mate;
    private readonly Farmer _me = Game1.player;
    private readonly string _name;
    private readonly Reel _reel;
    private readonly List<int> _remarks = new();
    private int _at = -1, _frame = -1, _flash = -1, _handfuls = Handfuls, _texts;
    private double _until, _textAt, _leanAt = -1, _biteAt = -10000, _frameAt;
    private string _words = string.Empty;
    private CloudNote? _note;
    private bool _isOver, _isLeaning, _hasMusic;

    protected override double DarkMs => 620;

    // ------------------------------------------------------------------ which film
    internal static bool Open(NPC mate)
    {
        try
        {
            if (Choose(Game1.player) is not { } reel)
                return false;
            Game1.activeClickableMenu = new HomeFilm(mate, reel);
            return true;
        }
        catch (Exception ex) when (ex is ContentLoadException or TargetInvocationException or InvalidOperationException)
        {
            ModEntry.ModMonitor?.Log($"[Evening] The film could not be shown: {ex.Message}", LogLevel.Warn);
            return false;
        }
    }

    /// <summary>One that is not on at the theater this season, and that these two have not seen at home lately.</summary>
    private static Reel? Choose(Farmer me)
    {
        // the classes of the films are read by their names, so the mod does not need them to be the same on a phone
        if (typeof(Game1).Assembly.GetType("StardewValley.Locations.MovieTheater")?.GetMethod("GetMovieData", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)?.Invoke(null, null) is not IEnumerable all)
            return null;
        string season = Game1.season.ToString();
        List<object> films = all.Cast<object>().Where(film => !(Read(film, "Seasons") is IEnumerable on && on.Cast<object>().Any(each => string.Equals(each?.ToString(), season, StringComparison.OrdinalIgnoreCase)))).ToList();
        if (films.Count == 0)
            films = all.Cast<object>().ToList();
        List<string> seen = me.modData.TryGetValue(SeenKey, out string? kept) ? kept.Split('|', StringSplitOptions.RemoveEmptyEntries).ToList() : new List<string>();
        var dice = Utility.CreateDaySaveRandom(1313);
        // the longer ago it was seen, the better
        foreach (object film in films.OrderBy(film => seen.IndexOf(IdOf(film))).ThenBy(_ => dice.Next()))
        {
            if (Thread(film) is not { Shots.Count: > 0 } reel)
                continue;
            seen.Remove(reel.Id);
            seen.Add(reel.Id);
            me.modData[SeenKey] = string.Join('|', seen.TakeLast(12));
            return reel;
        }
        return null;
    }

    private static string IdOf(object film) => Read(film, "Id")?.ToString() ?? string.Empty;

    private static object? Read(object from, string name)
    {
        Type type = from.GetType();
        return type.GetField(name)?.GetValue(from) ?? type.GetProperty(name)?.GetValue(from);
    }

    /// <summary>Puts a film on the projector.</summary>
    private static Reel? Thread(object film)
    {
        string sheet = Read(film, "Texture")?.ToString() is { Length: > 0 } own ? own : "LooseSprites\\Movies";
        if (Read(film, "Scenes") is not IEnumerable scenes || !Game1.content.DoesAssetExist<Texture2D>(sheet))
            return null;
        var steps = new List<Shot>();
        foreach (object scene in scenes)
        {
            if (Read(scene, "Sound")?.ToString() is { Length: > 0 } sound)
                steps.Add(new Shot(Part.Sound, sound, 0, 0));
            if (Read(scene, "Music")?.ToString() is { Length: > 0 } music)
                steps.Add(new Shot(Part.Music, music, 0, 0));
            if (Read(scene, "Image") is int image and >= 0)
                steps.Add(new Shot(Part.Frame, string.Empty, image, 0));
            steps.Add(new Shot(Part.Wait, string.Empty, 0, 700));
            Follow(Read(scene, "Script")?.ToString(), steps);
            if (Read(scene, "Text")?.ToString() is { Length: > 0 } text)
                steps.Add(new Shot(Part.Text, Plain(text), 0, 0));
        }
        var tags = Read(film, "Tags") is IEnumerable all ? all.Cast<object>().Select(static each => each.ToString()!.ToLowerInvariant()).ToList() : new List<string>();
        string mood = new[] { "horror", "romance", "comedy", "documentary", "action", "family" }.FirstOrDefault(tags.Contains) ?? "family";
        return new Reel(IdOf(film), Plain(Read(film, "Title")?.ToString() ?? string.Empty), Game1.content.Load<Texture2D>(sheet), Read(film, "SheetIndex") is int index ? index : 0, mood, steps);
    }

    private static string Plain(string text) => DevicePieces.WordsOf(text);

    /// <summary>What a scene does besides being seen: its sounds, its pauses and its words.</summary>
    private static void Follow(string? script, List<Shot> steps)
    {
        foreach (List<string> words in Commands(script))
        {
            switch (words[0].ToLowerInvariant())
            {
                case "pause" when words.Count > 1 && int.TryParse(words[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms):
                    steps.Add(new Shot(Part.Wait, string.Empty, 0, Math.Clamp(ms, 60, 1800)));
                    break;
                case "playsound" when words.Count > 1:
                    steps.Add(new Shot(Part.Sound, words[1], 0, 0));
                    break;
                case "playmusic" when words.Count > 1:
                    steps.Add(new Shot(Part.Music, words[1], 0, 0));
                    break;
                case "message" when words.Count > 1:
                    steps.Add(new Shot(Part.Text, Plain(words[1]), 0, 0));
                    break;
                case "spritetext" when words.Count > 2:
                    steps.Add(new Shot(Part.Text, Plain(words[2]), 0, 0));
                    break;
                case "specifictemporarysprite" when words.Count > 3 && words[1] == "movieFrame" && int.TryParse(words[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int frame):
                    // at the theater some go by in the blink of an eye; at home nothing flashes
                    if (steps.Count == 0 || steps[^1].What != Part.Flash)
                        steps.Add(new Shot(Part.Flash, string.Empty, frame, 900));
                    break;
            }
        }
    }

    /// <summary>The commands of a scene, each with its words: a slash or a space inside quotes belongs to the text.</summary>
    private static IEnumerable<List<string>> Commands(string? script)
    {
        if (string.IsNullOrWhiteSpace(script))
            yield break;
        var command = new List<string>();
        var word = new StringBuilder();
        bool isQuoted = false;
        foreach (char letter in script + "/")
        {
            if (letter == '"')
                isQuoted = !isQuoted;
            else if (!isQuoted && letter is '/' or ' ' && !isQuoted)
            {
                if (word.Length > 0)
                    command.Add(word.ToString());
                word.Clear();
                if (letter != '/' || command.Count == 0)
                    continue;
                yield return command;
                command = new List<string>();
            }
            else
                word.Append(letter);
        }
    }

    // ------------------------------------------------------------------ the show
    private HomeFilm(NPC mate, Reel reel)
    {
        (_mate, _reel) = (mate, reel);
        _name = EveningModule.NameFor(mate, _me);
        // they say something twice, and never over the first words nor over the last
        int all = reel.Shots.Count(static shot => shot.What == Part.Text);
        if (all >= 5)
            _remarks.AddRange(new[] { Math.Max(2, all / 3), Math.Max(4, all * 2 / 3) });
        Title = reel.Title;
        Arrange();
        _until = 1500;
        Say("film.start", CloudMood.Day);
        Music("none");
    }

    private object Tokens => new { playerName = _name, npcName = _mate.displayName, film = _reel.Title };

    private void Say(string key, CloudMood mood, int many = 2)
    {
        string words = EveningModule.Line(_mate, key, Tokens, many);
        _note = new CloudNote(_mate, words, mood, 96 * Px, CloudNote.TimeFor(words) + 900, Px);
    }

    private void Music(string cue)
    {
        bool isKnown = cue == "none" || Game1.soundBank?.Exists(cue) == true, knew = _me.songsHeard.Contains(cue);
        Game1.changeMusicTrack(isKnown ? cue : "none", track_interruptable: false, StardewValley.GameData.MusicContext.MiniGame);
        if (!knew)
            _me.songsHeard.Remove(cue);
        _hasMusic = true;
    }

    protected override void Finish()
    {
        if (_hasMusic)
            Game1.stopMusicTrack(StardewValley.GameData.MusicContext.MiniGame);
        _hasMusic = false;
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (IsLeaving)
            return;
        for (int guard = 0; guard < 12 && Age >= _until; guard++)
            GoOn();
    }

    /// <summary>The next thing of the film.</summary>
    private void GoOn()
    {
        _flash = -1;
        if (_at + 1 >= _reel.Shots.Count)
        {
            End();
            return;
        }
        Shot shot = _reel.Shots[++_at];
        switch (shot.What)
        {
            case Part.Frame:
                if (_frame != shot.Number)
                    _frameAt = Age;
                (_frame, _words) = (shot.Number, string.Empty);
                break;
            case Part.Flash:
                _flash = shot.Number;
                _until = Age + shot.Ms;
                break;
            case Part.Music:
                Music(shot.Value);
                break;
            case Part.Sound:
                if (Game1.soundBank?.Exists(shot.Value) == true)
                    Game1.playSound(shot.Value);
                break;
            case Part.Wait:
                _until = Age + shot.Ms;
                break;
            case Part.Text:
                (_words, _textAt) = (shot.Value, Age);
                _until = Age + 1500 + Math.Clamp(shot.Value.Length * 46, 900, 8200);
                if (_remarks.Contains(++_texts))
                    Say("film.say." + _reel.Mood, _reel.Mood switch { "horror" => CloudMood.Storm, "romance" => CloudMood.Love, "comedy" => CloudMood.Sunny, _ => CloudMood.Day });
                break;
        }
    }

    private void End()
    {
        if (_isOver)
        {
            Leave();
            return;
        }
        _isOver = true;
        _words = string.Empty;
        _frame = -1;
        _until = Age + 5200;
        _isLeaning = true;
        _leanAt = _leanAt < 0 ? Age : _leanAt;
        Music("none");
        Game1.playSound("reward");
        _me.changeFriendship(20, _mate);
        Tomorrow.SleepWell(_me, wasFun: true);
        Say("film.end", CloudMood.Love);
        Burst(Spot((MeX + MateX) / 2f, 96f), CloudBit.HeartSmall, 7, 26f);
        Connect();
    }

    // ------------------------------------------------------------------ what can be touched
    protected override void Tell(List<int> things)
    {
        if (_handfuls > 0)
            things.Add(Popcorn);
        things.Add(Mate);
    }

    protected override Rectangle BoxOf(int id) => id switch
    {
        Popcorn => Box(211, 108, 28, 25),
        Mate => Box((int)MateX - 14, 98, 30, 34),
        _ => Rectangle.Empty
    };

    protected override int Behind(int x, int y) => Page;

    protected override int Natural => Page;

    protected override void Do(int id)
    {
        switch (id)
        {
            case Page:
                // the words can be read faster than they stay
                if (_isOver ? Age > _until - 3800 : _words.Length > 0 && Age - _textAt > 260)
                {
                    Game1.playSound("smallSelect");
                    _until = Age;
                }
                break;
            case Popcorn:
                _handfuls--;
                _biteAt = Age;
                Game1.playSound("eat");
                Burst(Spot(224f, 112f), CloudBit.Dot, 5, 12f, new Color(255, 236, 170), 520);
                if (_handfuls == 0)
                {
                    Say("film.popcorn", CloudMood.Yummy);
                    Connect();
                }
                break;
            case Mate:
                if (!_isLeaning)
                {
                    _isLeaning = true;
                    _leanAt = Age;
                }
                Game1.playSound("dwop");
                Burst(Spot(MateX - 10f, 96f), CloudBit.HeartSmall, 4, 16f);
                break;
        }
    }

    protected override void GoBack()
    {
        Game1.playSound("bigDeSelect");
        Leave();
    }

    public override void receiveRightClick(int x, int y, bool playSound = true) => GoBack();

    // ------------------------------------------------------------------ how it is seen
    public override void draw(SpriteBatch b)
    {
        DrawPainting(b, WardrobeModule.Art("assets/evening/cinema.png"));
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Veil * 0.34f);
        int frame = _flash >= 0 ? _flash : _frame;
        if (frame >= 0)
        {
            var from = new Rectangle(16 + frame % 5 * 96, _reel.Index * 128 + frame / 5 * 64, FrameWide, FrameTall);
            if (_reel.Sheet.Bounds.Contains(from))
                b.Draw(_reel.Sheet, Spot(ScreenX, ScreenY), from, Color.White, 0f, Vector2.Zero, 2f * Px, SpriteEffects.None, 1f);
            // the light of the projector is never quite still
            float beam = 0.93f + 0.03f * MathF.Sin((float)Age * 0.011f) + 0.02f * MathF.Sin((float)Age * 0.023f + 1f);
            Fill(b, ScreenX, ScreenY, 180f, 122f, Color.Black * (1f - beam));
            float fresh = 1f - Math.Clamp((float)(Age - _frameAt) / 420f, 0f, 1f);
            if (fresh > 0f && _flash < 0)
                Fill(b, ScreenX, ScreenY, 180f, 122f, Dark * (fresh * 0.8f));
            DuoInk.Soft(b, Spot(160f, 76f), 330f * Px, 240f * Px, new Color(170, 190, 255), 0.20f * beam);
        }
        DrawBulbs(b);
        DrawTwo(b);
        if (_isOver)
            DrawLarge(b, I18n.Get("film.the.end"), Spot(160f, 62f), 6f, 150, 30, new Color(72, 44, 74), Color.Transparent);
        DrawWords(b);
        _note?.Draw(b, Spot(268f, 92f - _note.Height / (4f * Px)), Spot(MateX + 12f, 112f), Now);
        DrawSparks(b);
        if (Age < 1700)
            DrawTitle(b);
        DrawDark(b);
        drawMouse(b, false, Over is Popcorn or Mate ? DevicePieces.GrabCursor : -1);
    }

    /// <summary>The little lights at both sides of the sheet: they are put out for the film, and lit again when it ends.</summary>
    private void DrawBulbs(SpriteBatch b)
    {
        float lit = _isOver ? Ease(Math.Clamp((float)(Age - (_until - 5200)) / 900f, 0f, 1f)) : 1f - 0.72f * Math.Clamp((float)(Age - 900) / 900f, 0f, 1f);
        int which = 0;
        foreach ((float from, float to) in new[] { (-80f, 56f), (264f, 400f) })
        {
            for (int i = 0; i < 9; i++, which++)
            {
                float t = (i + 0.5f) / 9f, x = MathHelper.Lerp(from, to, t), y = 11f + 24f * t * (1f - t) * 2f;
                Color tone = Bulbs[which % Bulbs.Length];
                Fill(b, x - 1f, y, 3f, 4f, Color.Lerp(tone, new Color(60, 44, 70), 0.7f * (1f - lit)));
                DuoInk.Soft(b, Spot(x + 0.5f, y + 2f), 26f * Px, 26f * Px, tone, lit * (0.42f + 0.08f * MathF.Sin((float)Age * 0.0021f + which * 1.7f)));
            }
        }
    }

    private void DrawTwo(SpriteBatch b)
    {
        float lean = _isLeaning ? Ease(Math.Clamp((float)(Age - _leanAt) / 700f, 0f, 1f)) : 0f, bite = Age - _biteAt < 420 ? MathF.Sin((float)(Age - _biteAt) / 420f * MathF.PI) : 0f;
        float breath = MathF.Round(MathF.Sin((float)Age * 0.0016f) * 0.6f);
        DrawNeighbor(b, _mate, WardrobeModule.DayClothes(_mate), Whole(Spot(MateX - 9f * lean, Seated + 2f * lean + breath)), 0, 0);
        DrawFarmer(b, _me, Whole(Spot(MeX, Seated - bite * 1.5f)), 0, 0, Matrix.Identity);
        b.Draw(WardrobeModule.Art("assets/evening/sofa.png"), Spot(SofaX, SofaY), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        float swell = SwellOf(Popcorn);
        if (swell > 0.02f)
            DuoInk.Soft(b, Spot(225f, 120f), 46f * Px, 42f * Px, new Color(255, 214, 96), 0.5f * swell);
        float full = _handfuls / (float)Handfuls;
        // the popcorn goes down inside its bowl
        int gone = (int)MathF.Round((1f - full) * 9f);
        var piece = new Rectangle(PopcornPiece.X, PopcornPiece.Y + gone, PopcornPiece.Width, PopcornPiece.Height - gone);
        b.Draw(WardrobeModule.Art(EveningModule.BitsAsset), Whole(Spot(212f, 109f + gone - swell * 1.5f)), piece, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Veil * (_isOver ? 0.05f : 0.18f));
    }

    /// <summary>What the film says, under it, as at any theater.</summary>
    private void DrawWords(SpriteBatch b)
    {
        if (_words.Length == 0)
            return;
        float open = Math.Clamp((float)(Age - _textAt) / 240f, 0f, 1f);
        CloudText words = Words(_words, 262);
        float tall = words.Height / Px + 9f, top = Math.Min(176f - tall, 146f);
        Fill(b, 20f, top, 280f, tall, new Color(14, 8, 26) * (0.80f * open));
        words.Draw(b, Spot(160f, top + tall / 2f), Cream * open);
    }
}
