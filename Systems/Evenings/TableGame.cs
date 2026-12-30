using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>
/// A game for two on the table by the large window. The turns, the points, what they say and how it ends are the same for all;
/// each game only says what is on the table and how it is played.
/// </summary>
internal abstract class TableGame : PaintedRoom
{
    protected const int BoardX = 84, BoardY = 34, You = 0, They = 1, Draw = 2;
    protected const string Pieces = "assets/evening/table.png";
    private const int Again = 930, Enough = 931;
    private const float Eye = 878f;

    private static readonly Rectangle Window = new(80, 12, 160, 80), DiscPiece = new(104, 0, 18, 18);
    private static readonly Color Night = new(12, 10, 44), Lamp = new(255, 196, 118), Yours = new(255, 246, 222), Theirs = new(226, 150, 176);
    protected static readonly Color Gold = new(255, 214, 96);

    protected readonly NPC Who;
    protected readonly Farmer Me = Game1.player;
    protected readonly Random Dice = Game1.random;
    protected int Turn, Winner = -1;
    private readonly string _key, _record, _name;
    private readonly int[] _won = new int[3];
    private CloudNote? _note;
    private int _look = CloudIcons.Happy;
    private double _moveAt = -1, _overAt = -1, _spokeAt;
    private bool _isReady, _isPlayed;

    /// <param name="key">The beginning of the texts of this game, and of the note where the games won are kept.</param>
    protected TableGame(NPC who, string key)
    {
        (Who, _key, _name) = (who, key, EveningModule.NameFor(who, Game1.player));
        _record = "juxxan3.ValleyBuddies/" + key + "/" + who.Name;
        if (Me.modData.TryGetValue(_record, out string? kept) && kept.Split(':') is { Length: 3 } parts)
        {
            for (int i = 0; i < 3; i++)
                _ = int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out _won[i]);
        }
        Title = I18n.Get(key + ".title");
        SeeValley();
        Arrange();
    }

    // ------------------------------------------------------------------ what each game says
    /// <summary>Everything back on the table.</summary>
    protected abstract void Deal();

    /// <summary>What can be touched in the turn of the player.</summary>
    protected abstract void Offer(List<int> things);

    protected abstract Rectangle PieceBox(int id);

    protected abstract void Touch(int id);

    /// <summary>It is their turn and they have already thought about it.</summary>
    protected abstract void PlayTheirs();

    protected abstract int Score(int who);

    protected abstract void DrawGame(SpriteBatch b);

    /// <summary>The small picture that says whose each thing is.</summary>
    protected abstract string TokenOf(int who);

    /// <summary>What goes on by itself while nobody touches anything.</summary>
    protected virtual void Step()
    {
    }

    // ------------------------------------------------------------------ the turns
    protected void Begin(bool first)
    {
        (_isReady, Winner, _overAt, _moveAt, _spokeAt) = (true, -1, -1, -1, Age);
        // whoever lost the last one begins; the very first is yours
        if (first)
            Turn = (_won[0] + _won[1] + _won[2]) % 2;
        Deal();
        Speak("start", CloudIcons.Happy, CloudMood.Sunny);
        if (Turn == They)
            Think(2600);
        Connect();
    }

    protected T Any<T>(List<T> some) => some[Dice.Next(some.Count)];

    protected void Think(double extra = 0) => _moveAt = Age + 700 + extra + Dice.Next(600);

    protected void Wait() => _moveAt = -1;

    protected void Pass()
    {
        Turn = 1 - Turn;
        _moveAt = -1;
        if (Turn == They)
            Think();
        Connect();
    }

    protected void Speak(string what, int look, CloudMood mood)
    {
        (_look, _spokeAt) = (look, Age);
        string words = EveningModule.Line(Who, _key + "." + what, new { playerName = _name, npcName = Who.displayName }, 2);
        _note = new CloudNote(Who, words, mood, 74 * Px, CloudNote.TimeFor(words), Px);
    }

    /// <summary>Something they say only now and then.</summary>
    protected void Remark(string what, int look)
    {
        if (Age - _spokeAt > 9000 && Dice.Next(2) == 0)
            Speak(what, look, CloudMood.Shiny);
    }

    /// <param name="won">Who has won, when it is not whoever has more.</param>
    protected void EndGame(int? won = null)
    {
        int mine = Score(You), theirs = Score(They);
        (Winner, _overAt, _moveAt) = (won ?? (mine > theirs ? You : theirs > mine ? They : Draw), Age, -1);
        _won[Winner]++;
        Me.modData[_record] = string.Create(CultureInfo.InvariantCulture, $"{_won[0]}:{_won[1]}:{_won[2]}");
        if (!_isPlayed)
        {
            _isPlayed = true;
            Me.changeFriendship(15, Who);
            Tomorrow.SleepWell(Me, wasFun: true);
        }
        Connect();
    }

    // ------------------------------------------------------------------ what can be touched
    protected override void Tell(List<int> things)
    {
        if (!_isReady)
            return;
        if (Winner >= 0)
        {
            things.Add(Again);
            things.Add(Enough);
        }
        else if (Turn == You)
        {
            Offer(things);
        }
    }

    protected override Rectangle BoxOf(int id) => id switch
    {
        Again => Box(12, 118, RoundSide, RoundSide),
        Enough => Box(50, 118, RoundSide, RoundSide),
        _ => id > 0 ? PieceBox(id) : Rectangle.Empty
    };

    protected override int Natural => Winner >= 0 ? Again : Nothing;

    protected override void GoBack()
    {
        Game1.playSound("bigDeSelect");
        Leave();
    }

    public override void receiveRightClick(int x, int y, bool playSound = true) => GoBack();

    protected override void Do(int id)
    {
        if (id == Enough)
        {
            GoBack();
        }
        else if (id == Again)
        {
            Game1.playSound("smallSelect");
            Turn = Winner == You ? They : You;
            Begin(first: false);
        }
        else if (Turn == You && Winner < 0)
        {
            Touch(id);
        }
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (IsLeaving || !_isReady)
            return;
        Step();
        if (_overAt >= 0 && Age - _overAt > 950)
        {
            _overAt = -1;
            Game1.playSound(Winner switch { You => "reward", They => "yoba", _ => "dwop" });
            Speak(Winner switch { You => "lose", They => "win", _ => "draw" }, Winner == You ? CloudIcons.Special : CloudIcons.Happy, Winner == Draw ? CloudMood.Day : CloudMood.Shiny);
            if (Winner != Draw)
                Burst(Spot(18f, 58f + Winner * 26f), CloudBit.Star, 10, 26f);
        }
        if (Turn == They && Winner < 0 && _moveAt >= 0 && Age >= _moveAt)
        {
            _moveAt = -1;
            PlayTheirs();
        }
    }

    // ------------------------------------------------------------------ how it is seen
    protected void DrawPiece(SpriteBatch b, Rectangle piece, Vector2 middle, float wide = 1f, float size = 1f, Color? tint = null) =>
        b.Draw(WardrobeModule.Art(Pieces), Whole(middle), piece, tint ?? Color.White, 0f, new Vector2(piece.Width / 2f, piece.Height / 2f), new Vector2(Px * wide * size, Px * size), SpriteEffects.None, 1f);

    protected void DrawThing(SpriteBatch b, string id, Vector2 middle, float size = 1f, float wide = 1f)
    {
        ParsedItemData thing = ItemRegistry.GetDataOrErrorItem(id);
        Rectangle source = thing.GetSourceRect();
        b.Draw(thing.GetTexture(), Whole(middle), source, Color.White, 0f, new Vector2(source.Width / 2f, source.Height / 2f), new Vector2(Px * size * wide, Px * size), SpriteEffects.None, 1f);
    }

    protected void DrawToken(SpriteBatch b, int who, Vector2 middle, float size = 1f)
    {
        b.Draw(WardrobeModule.Art(EveningModule.BitsAsset), Whole(middle), DiscPiece, who == You ? Yours : Theirs, 0f, new Vector2(9f), Px * size, SpriteEffects.None, 1f);
        DrawThing(b, TokenOf(who), middle, 0.86f * size);
    }

    public override void draw(SpriteBatch b)
    {
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        DrawValley(b, Window, 68f, 68f, Window.Bottom + 4f, (float)Age);
        b.Draw(KitchenArt.Room, Spot(-80f - Eye, -40f), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Night * 0.40f);
        Put(b, KitchenArt.Bits, KitchenArt.Table, 34f, 140f);
        DuoInk.Soft(b, Spot(160f, 90f), 330f * Px, 250f * Px, Lamp, 0.30f);

        DrawGame(b);
        DrawTally(b);
        DrawThem(b);
        DrawSparks(b);
        if (Winner >= 0)
        {
            DrawAnswer(b, Again, "fruit.again");
            DrawAnswer(b, Enough, "fruit.enough");
        }
        DrawTitle(b);
        DrawDark(b);
        drawMouse(b, false, Over != Nothing ? DevicePieces.GrabCursor : -1);
    }

    /// <summary>The wooden tray on which each game is laid out.</summary>
    protected void DrawTray(SpriteBatch b, Color floor)
    {
        Fill(b, BoardX, BoardY, 148f, 130f, floor);
        b.Draw(WardrobeModule.Art("assets/evening/tray.png"), Spot(BoardX - 4f, BoardY - 4f), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
    }

    /// <summary>A round button of this game, with its label.</summary>
    protected void DrawButton(SpriteBatch b, int id, string label, string picture)
    {
        (Vector2 middle, float size) = DrawRound(b, id, 1f);
        ParsedItemData thing = ItemRegistry.GetDataOrErrorItem(picture);
        b.Draw(thing.GetTexture(), Whole(middle), thing.GetSourceRect(), Color.White, 0f, new Vector2(8f), size, SpriteEffects.None, 1f);
        DrawUnder(b, id, label, 60, 1f, isOnTag: true);
    }

    /// <summary>Something short on the edge of the table, in letters that are read over the wood.</summary>
    protected void DrawCaption(SpriteBatch b, string text)
    {
        CloudText words = Words(text, 190);
        Vector2 at = Spot(159f, 172f);
        float wide = words.Width / Px + 14f, tall = 13f;
        Fill(b, 159f - wide / 2f, 172f - tall / 2f - 1f, wide, tall + 2f, new Color(58, 26, 34) * 0.55f);
        Fill(b, 159f - wide / 2f + 1f, 172f - tall / 2f, wide - 2f, tall, new Color(96, 50, 44) * 0.92f);
        words.Draw(b, at, new Color(255, 240, 210));
    }

    /// <summary>Whose turn it is, how much each one has, and the games won so far.</summary>
    private void DrawTally(SpriteBatch b)
    {
        PaperSign.DrawCard(b, Px, Box(4, 42, 74, 72));
        for (int who = 0; who < 2; who++)
        {
            float y = 58f + who * 25f;
            if (Winner < 0 && Turn == who)
                Fill(b, 7f, y - 11f, 68f, 22f, Gold * 0.35f);
            DrawToken(b, who, Spot(18f, y));
            Words(who == You ? I18n.Get("fruit.you") : Who.displayName, 34).Draw(b, Spot(45f, y), PaperSign.Ink);
            DrawCount(b, Score(who), Spot(68f, y), Px, new Color(255, 236, 190));
        }
        Words(I18n.Get("table.won", new { you = _won[You], they = _won[They] }), 66).Draw(b, Spot(41f, 104f), PaperSign.Ink * 0.8f);
    }

    private void DrawThem(SpriteBatch b)
    {
        float scale = Math.Max(2f, MathF.Floor(Px * 0.78f)), open = (float)Math.Clamp((Age - 150) / 420, 0, 1);
        Vector2 center = Spot(278f, 62f);
        CloudMedallion.Draw(b, Who, _look, SkyDisc.Over(Me.currentLocation), CloudMood.Night, center, scale, open, 1f, Now, 0f);
        _note?.Draw(b, Spot(276f, 122f + _note.Height / (2f * Px) * 0.4f), center + new Vector2(0f, 20f * Px), Now);
    }

    private void DrawAnswer(SpriteBatch b, int id, string key)
    {
        float open = Ease(Math.Clamp((float)(Age - _overAt) / 300f, 0f, 1f));
        (Vector2 middle, float size) = DrawRound(b, id, open);
        if (id == Again)
        {
            ParsedItemData thing = ItemRegistry.GetDataOrErrorItem(TokenOf(You));
            b.Draw(thing.GetTexture(), Whole(middle), thing.GetSourceRect(), Color.White, 0f, new Vector2(8f), size, SpriteEffects.None, 1f);
        }
        else
        {
            CloudBits.Draw(b, CloudBit.Moon, middle, Color.White * open, size);
        }
        DrawUnder(b, id, I18n.Get(key), 38, open, isOnTag: true);
    }
}
