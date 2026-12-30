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
/// Four in a row with fruit of the season, on the table by the large window. Each neighbor plays as they are: some think
/// several moves ahead and some drop the fruit where they like it best. How many each one has won is remembered.
/// </summary>
internal sealed class FruitRow : PaintedRoom
{
    private const int Column = 10, Again = 30, Enough = 31;
    private const int BoardX = 84, BoardY = 34, Cell = 20, You = 0, They = 1, Draw = 2;
    private const string Record = "juxxan3.ValleyBuddies/fruit/";
    private const float Eye = 878f;

    private static readonly Rectangle Window = new(80, 12, 160, 80), DiscPiece = new(104, 0, 18, 18);
    private static readonly Color Gold = new(255, 214, 96), Night = new(12, 10, 44), Lamp = new(255, 196, 118), Yours = new(255, 246, 222), Theirs = new(226, 150, 176);

    /// <summary>How far each one looks, and how often they play without thinking.</summary>
    private static readonly Dictionary<string, (int Deep, float Slips)> Minds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Maru"] = (8, 0f), ["Sebastian"] = (7, 0.03f), ["Harvey"] = (6, 0.05f), ["Penny"] = (5, 0.06f), ["Abigail"] = (5, 0.10f), ["Elliott"] = (4, 0.10f), ["Leah"] = (4, 0.08f),
        ["Krobus"] = (4, 0.12f), ["Emily"] = (3, 0.14f), ["Haley"] = (3, 0.10f), ["Shane"] = (3, 0.14f), ["Alex"] = (2, 0.16f), ["Sam"] = (2, 0.22f),
    };

    internal static (int Deep, float Slips) MindOf(string name) => Minds.GetValueOrDefault(name, (4, 0.10f));

    private sealed class Fruit
    {
        public int Column, Row, Who;
        public double At;
        public bool IsHeard;
    }

    private readonly NPC _who;
    private readonly Farmer _me = Game1.player;
    private readonly string _name;
    private readonly string[] _fruits;
    private readonly List<Fruit> _dropped = new();
    private FruitBrain _brain = new();
    private List<Point> _line = new();
    private CloudNote? _note;
    private int _turn, _look = CloudIcons.Happy, _winner = -1, _aim = 3, _spokeAt;
    private double _moveAt = -1, _overAt = -1;
    private readonly int[] _won = new int[3];
    private bool _isPlayed;

    internal FruitRow(NPC who)
    {
        _who = who;
        _name = EveningModule.NameFor(who, _me);
        _fruits = Game1.season switch
        {
            Season.Spring => new[] { "(O)400", "(O)91" },
            Season.Summer => new[] { "(O)258", "(O)268" },
            Season.Fall => new[] { "(O)613", "(O)398" },
            _ => new[] { "(O)414", "(O)635" }
        };
        if (_me.modData.TryGetValue(Record + who.Name, out string? kept) && kept.Split(':') is { Length: 3 } parts)
        {
            for (int i = 0; i < 3; i++)
                _ = int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out _won[i]);
        }
        Title = I18n.Get("fruit.title");
        SeeValley();
        Arrange();
        Begin(first: true);
    }

    private object Tokens => new { playerName = _name, npcName = _who.displayName };

    private void Begin(bool first)
    {
        _brain = new FruitBrain();
        _dropped.Clear();
        _line = new List<Point>();
        (_winner, _overAt, _spokeAt) = (-1, -1, 0);
        // whoever lost the last one begins; the very first is yours
        _turn = first ? (_won[0] + _won[1] + _won[2]) % 2 : _turn;
        Speak("fruit.start", CloudIcons.Happy, CloudMood.Sunny, 2);
        if (_turn == They)
            Think(1500);
        Connect();
    }

    private void Speak(string key, int look, CloudMood mood, int many = 1)
    {
        _look = look;
        string words = EveningModule.Line(_who, key, Tokens, many);
        _note = new CloudNote(_who, words, mood, 74 * Px, CloudNote.TimeFor(words), Px);
    }

    private void Think(double extra = 0) => _moveAt = Age + 750 + extra + Game1.random.Next(700);

    // ------------------------------------------------------------------ what can be touched
    protected override void Tell(List<int> things)
    {
        if (_winner >= 0)
        {
            things.Add(Again);
            things.Add(Enough);
            return;
        }
        if (_turn != You)
            return;
        for (int i = 0; i < FruitBrain.Columns; i++)
        {
            if (_brain.CanDrop(i))
                things.Add(Column + i);
        }
    }

    protected override Rectangle BoxOf(int id) => id switch
    {
        Again => Box(12, 118, RoundSide, RoundSide),
        Enough => Box(50, 118, RoundSide, RoundSide),
        >= Column and < Again => Box(BoardX + 4 + (id - Column) * Cell, 12, Cell, 152),
        _ => Rectangle.Empty
    };

    protected override int Natural => _winner >= 0 ? Again : _turn == You && _brain.CanDrop(_aim) ? Column + _aim : Nothing;

    protected override void Point(int over)
    {
        if (over is >= Column and < Again)
            _aim = over - Column;
        base.Point(over);
    }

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
            return;
        }
        if (id == Again)
        {
            Game1.playSound("smallSelect");
            _turn = _winner == You ? They : You;
            Begin(first: false);
            return;
        }
        if (_turn == You && _winner < 0)
            Drop(id - Column, You);
    }

    // ------------------------------------------------------------------ the game
    private void Drop(int column, int who)
    {
        if (!_brain.CanDrop(column))
            return;
        bool saved = _brain.Wins(column, 1 - who);
        int row = _brain.Drop(column, who);
        _dropped.Add(new Fruit { Column = column, Row = row, Who = who, At = Age });
        Game1.playSound("shwip");
        _moveAt = -1;
        if (_brain.HasWon(who))
        {
            _line = _brain.Line(who);
            Finish(who);
            return;
        }
        if (_brain.IsFull)
        {
            Finish(Draw);
            return;
        }
        // now and then they say something about it
        if (_brain.Count - _spokeAt >= 5)
        {
            if (saved)
                Speak(who == You ? "fruit.blocked" : "fruit.block", who == You ? CloudIcons.Special : CloudIcons.Happy, CloudMood.Shiny, 2);
            else if (who == You && _brain.Count > 8 && Game1.random.Next(3) == 0)
                Speak("fruit.think", CloudIcons.Neutral, CloudMood.Day, 2);
            if (_note is { IsBeingSaid: false } == false)
                _spokeAt = _brain.Count;
        }
        _turn = 1 - who;
        if (_turn == They)
            Think();
        Connect();
    }

    private void Finish(int winner)
    {
        (_winner, _overAt, _moveAt) = (winner, Age, -1);
        _won[winner]++;
        _me.modData[Record + _who.Name] = string.Create(CultureInfo.InvariantCulture, $"{_won[0]}:{_won[1]}:{_won[2]}");
        if (!_isPlayed)
        {
            _isPlayed = true;
            _me.changeFriendship(15, _who);
            Tomorrow.SleepWell(_me, wasFun: true);
        }
        Connect();
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (IsLeaving)
            return;
        foreach (Fruit fruit in _dropped)
        {
            if (!fruit.IsHeard && Age - fruit.At >= FallMs(fruit.Row))
            {
                fruit.IsHeard = true;
                Game1.playSound("woodyStep");
            }
        }
        if (_overAt >= 0 && Age - _overAt > 950)
        {
            _overAt = -1;
            Game1.playSound(_winner switch { You => "reward", They => "yoba", _ => "dwop" });
            Speak(_winner switch { You => "fruit.lose", They => "fruit.win", _ => "fruit.draw" }, _winner == You ? CloudIcons.Special : CloudIcons.Happy, _winner == Draw ? CloudMood.Day : CloudMood.Shiny, 2);
            foreach (Point cell in _line)
                Burst(CenterOf(cell.X, cell.Y), CloudBit.Star, 4, 16f);
        }
        if (_turn == They && _winner < 0 && _moveAt >= 0 && Age >= _moveAt)
        {
            (int deep, float slips) = Minds.GetValueOrDefault(_who.Name, (4, 0.10f));
            Drop(_brain.Choose(They, deep, slips, Game1.random), They);
        }
    }

    private static double FallMs(int row) => 150 + 62 * (FruitBrain.Rows - row);

    // ------------------------------------------------------------------ how it is seen
    private Vector2 CenterOf(int column, int row) => Spot(BoardX + 4 + column * Cell + 10f, BoardY + 4 + (FruitBrain.Rows - 1 - row) * Cell + 10f);

    private void DrawFruit(SpriteBatch b, int who, Vector2 middle, float strength = 1f)
    {
        b.Draw(WardrobeModule.Art(EveningModule.BitsAsset), Whole(middle), DiscPiece, (who == You ? Yours : Theirs) * strength, 0f, new Vector2(9f), Px, SpriteEffects.None, 1f);
        ParsedItemData fruit = ItemRegistry.GetDataOrErrorItem(_fruits[who]);
        b.Draw(fruit.GetTexture(), Whole(middle), fruit.GetSourceRect(), Color.White * strength, 0f, new Vector2(8f), Px * 0.88f, SpriteEffects.None, 1f);
    }

    public override void draw(SpriteBatch b)
    {
        float age = (float)Age;
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        DrawValley(b, Window, 68f, 68f, Window.Bottom + 4f, age);
        b.Draw(KitchenArt.Room, Spot(-80f - Eye, -40f), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Night * 0.40f);
        Put(b, KitchenArt.Bits, KitchenArt.Table, 34f, 140f);
        DuoInk.Soft(b, Spot(160f, 90f), 330f * Px, 250f * Px, Lamp, 0.30f);

        DrawBoard(b);
        DrawTally(b);
        DrawThem(b);
        DrawSparks(b);
        if (_winner >= 0)
        {
            DrawAnswer(b, Again, "fruit.again");
            DrawAnswer(b, Enough, "fruit.enough");
        }
        DrawTitle(b);
        DrawDark(b);
        drawMouse(b, false, Over != Nothing ? DevicePieces.GrabCursor : -1);
    }

    private void DrawBoard(SpriteBatch b)
    {
        // the one that is about to be dropped waits over its column
        if (_turn == You && _winner < 0 && _brain.CanDrop(_aim))
        {
            Fill(b, BoardX + 4 + _aim * Cell, BoardY + 4, Cell, FruitBrain.Rows * Cell, Gold * 0.12f);
            DrawFruit(b, You, Spot(BoardX + 14 + _aim * Cell, BoardY - 11f + MathF.Sin((float)Age * 0.005f) * 1.4f));
        }
        Fill(b, BoardX + 2, BoardY + 2, 144f, 124f, new Color(52, 30, 44));
        foreach (Fruit fruit in _dropped)
        {
            Vector2 to = CenterOf(fruit.Column, fruit.Row);
            double since = Age - fruit.At, fall = FallMs(fruit.Row);
            float t = (float)Math.Min(1, since / fall), from = Spot(0f, BoardY - 11f).Y, y = MathHelper.Lerp(from, to.Y, t * t);
            if (since > fall && since < fall + 220)
                y -= MathF.Sin((float)(since - fall) / 220f * MathF.PI) * 3f * Px;
            if (_overAt < 0 && _winner >= 0 && _line.Contains(new Point(fruit.Column, fruit.Row)))
                y -= MathF.Abs(MathF.Sin((float)Age * 0.006f + fruit.Column * 0.7f)) * 2f * Px;
            DrawFruit(b, fruit.Who, new Vector2(to.X, y));
        }
        b.Draw(WardrobeModule.Art("assets/evening/fruitboard.png"), Spot(BoardX, BoardY), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        if (_overAt < 0 && _winner is You or They)
        {
            foreach (Point cell in _line)
                DuoInk.Soft(b, CenterOf(cell.X, cell.Y), 30f * Px, 30f * Px, Gold, 0.5f + 0.2f * MathF.Sin((float)Age * 0.006f));
        }
    }

    /// <summary>Whose each fruit is, and how many games each one has won so far.</summary>
    private void DrawTally(SpriteBatch b)
    {
        PaperSign.DrawCard(b, Px, Box(4, 42, 74, 64));
        for (int who = 0; who < 2; who++)
        {
            float y = 58f + who * 26f;
            if (_winner < 0 && _turn == who)
                Fill(b, 7f, y - 11f, 68f, 22f, Gold * 0.35f);
            DrawFruit(b, who, Spot(18f, y));
            CloudText name = Words(who == You ? I18n.Get("fruit.you") : _who.displayName, 34);
            name.Draw(b, Spot(45f, y), PaperSign.Ink);
            DrawCount(b, _won[who], Spot(68f, y), Px, new Color(255, 236, 190));
        }
    }

    private void DrawThem(SpriteBatch b)
    {
        SkyKind sky = SkyDisc.Over(_me.currentLocation);
        float scale = Math.Max(2f, MathF.Floor(Px * 0.78f)), open = (float)Math.Clamp((Age - 150) / 420, 0, 1);
        Vector2 center = Spot(278f, 62f);
        CloudMedallion.Draw(b, _who, _look, sky, CloudMood.Night, center, scale, open, 1f, Now, 0f);
        _note?.Draw(b, Spot(276f, 122f + _note.Height / (2f * Px) * 0.4f), center + new Vector2(0f, 20f * Px), Now);
    }

    private void DrawAnswer(SpriteBatch b, int id, string key)
    {
        float open = Ease(Math.Clamp((float)(Age - _overAt) / 300f, 0f, 1f));
        (Vector2 middle, float size) = DrawRound(b, id, open);
        if (id == Again)
            DrawFruitIcon(b, middle, size);
        else
            CloudBits.Draw(b, CloudBit.Moon, middle, Color.White * open, size);
        DrawUnder(b, id, I18n.Get(key), 38, open, isOnTag: true);
    }

    private void DrawFruitIcon(SpriteBatch b, Vector2 middle, float size)
    {
        ParsedItemData fruit = ItemRegistry.GetDataOrErrorItem(_fruits[You]);
        b.Draw(fruit.GetTexture(), Whole(middle), fruit.GetSourceRect(), Color.White, 0f, new Vector2(8f), size, SpriteEffects.None, 1f);
    }
}
