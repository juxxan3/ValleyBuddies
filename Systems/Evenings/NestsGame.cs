using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>
/// Twelve covered baskets. In ten there are eggs, and in two there is a hen who does not want visits. One goes on uncovering
/// baskets while one dares, and if the hen comes out the eggs of that turn are lost. Fifteen eggs win.
/// </summary>
internal sealed class NestsGame : TableGame
{
    private const int Columns = 4, Count = 12, First = 100, Keep = 200, Goal = 15, Hen = 0;

    private static readonly Rectangle Shut = new(44, 0, 30, 26), Open = new(74, 0, 30, 26);

    /// <summary>With how many eggs in the hand each one stops.</summary>
    private static readonly Dictionary<string, int> Nerves = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Sam"] = 9, ["Abigail"] = 8, ["Alex"] = 8, ["Emily"] = 7, ["Shane"] = 6, ["Sebastian"] = 6, ["Leah"] = 5, ["Maru"] = 5, ["Elliott"] = 5,
        ["Krobus"] = 4, ["Haley"] = 4, ["Penny"] = 4, ["Harvey"] = 3,
    };

    private readonly int[] _inside = new int[Count], _kept = new int[2];
    private readonly double[] _openAt = new double[Count];
    private int _hand;
    private double _nextAt = -1, _henAt = -9999;
    private Texture2D? _hen;

    internal NestsGame(NPC who) : base(who, "nests") => Begin(first: true);

    protected override string TokenOf(int who) => who == You ? "(O)176" : "(O)180";

    protected override int Score(int who) => _kept[who];

    protected override void Deal()
    {
        _kept[0] = _kept[1] = 0;
        Lay();
    }

    /// <summary>Everything covered again, and nobody knows where the hen is.</summary>
    private void Lay()
    {
        int[] all = new[] { Hen, Hen, 1, 1, 1, 1, 1, 1, 2, 2, 2, 3 }.OrderBy(_ => Dice.Next()).ToArray();
        for (int i = 0; i < Count; i++)
            (_inside[i], _openAt[i]) = (all[i], -1);
        (_hand, _nextAt) = (0, -1);
    }

    protected override void Offer(List<int> things)
    {
        if (_nextAt >= 0)
            return;
        for (int i = 0; i < Count; i++)
        {
            if (_openAt[i] < 0)
                things.Add(First + i);
        }
        if (_hand > 0)
            things.Add(Keep);
    }

    protected override Rectangle PieceBox(int id) => id == Keep ? Box(28, 120, RoundSide, RoundSide) : Box(BoardX + 2 + (id - First) % Columns * 36, BoardY + 4 + (id - First) / Columns * 41, 36, 40);

    protected override void Touch(int id)
    {
        if (id == Keep)
            KeepEggs();
        else
            Uncover(id - First);
    }

    protected override void PlayTheirs()
    {
        int nerve = Nerves.GetValueOrDefault(Who.Name, 6) + Math.Max(0, _kept[You] - _kept[They]) / 4;
        if (_hand >= nerve)
        {
            KeepEggs();
            return;
        }
        Uncover(Any(Enumerable.Range(0, Count).Where(basket => _openAt[basket] < 0).ToList()));
    }

    private void KeepEggs()
    {
        _kept[Turn] += _hand;
        _hand = 0;
        Game1.playSound("Ship");
        Wait();
        _nextAt = Age + 700;
        Connect();
    }

    private void Uncover(int which)
    {
        if (_openAt[which] >= 0 || _nextAt >= 0)
            return;
        _openAt[which] = Age;
        if (_inside[which] == Hen)
        {
            (_hand, _henAt, _nextAt) = (0, Age, Age + 2300);
            Wait();
            Game1.playSound("cluck");
            Burst(MiddleOf(which), CloudBit.Puff, 6, 20f);
            Speak(Turn == You ? "hen" : "ouch", Turn == You ? CloudIcons.Happy : CloudIcons.Special, CloudMood.Shiny);
            Connect();
            return;
        }
        _hand += _inside[which];
        Game1.playSound("pickUpItem");
        if (_kept[Turn] + _hand >= Goal)
        {
            _kept[Turn] += _hand;
            _hand = 0;
            EndGame();
            return;
        }
        if (Turn == They)
            Think();
        Connect();
    }

    protected override void Step()
    {
        if (_nextAt < 0 || Age < _nextAt || Winner >= 0)
            return;
        Lay();
        Game1.playSound("dwop");
        Pass();
    }

    private Vector2 MiddleOf(int basket) => Spot(BoardX + 20f + basket % Columns * 36f, BoardY + 26f + basket / Columns * 41f);

    protected override void DrawGame(SpriteBatch b)
    {
        DrawTray(b, new Color(122, 82, 52));
        for (int row = 1; row < 6; row++)
            Fill(b, BoardX, BoardY + row * 22f, 148f, 1f, new Color(92, 58, 38));
        for (int i = 0; i < Count; i++)
        {
            Vector2 middle = MiddleOf(i);
            bool isOver = Over == First + i;
            Fill(b, BoardX + 7f + i % Columns * 36f, BoardY + 36f + i / Columns * 41f, 26f, 3f, Color.Black * 0.20f);
            if (_openAt[i] < 0)
            {
                DrawPiece(b, Shut, middle - new Vector2(0f, isOver ? 2f * Px : 0f), 1f, 1f, isOver ? new Color(255, 246, 214) : Color.White);
                continue;
            }
            DrawPiece(b, Open, middle);
            float since = (float)(Age - _openAt[i]), jump = MathF.Abs(MathF.Sin(Math.Min(since, 420f) / 420f * MathF.PI)) * 9f;
            if (_inside[i] == Hen)
                DrawHen(b, middle - new Vector2(0f, (5f + jump) * Px), since);
            else
                DrawEggs(b, _inside[i], middle - new Vector2(0f, (3f + jump * 0.5f) * Px));
        }
        if (Winner < 0 && _hand > 0)
        {
            if (Turn == You)
                DrawButton(b, Keep, I18n.Get("nests.keep", new { eggs = _hand }), "(O)176");
            else
                DrawCount(b, _hand, Spot(41f, 132f), Px * 2f, Gold);
        }
    }

    private void DrawEggs(SpriteBatch b, int eggs, Vector2 middle)
    {
        if (eggs == 3)
        {
            DrawThing(b, "(O)928", middle);
        }
        else
        {
            for (int k = 0; k < eggs; k++)
                DrawThing(b, k == 0 ? "(O)176" : "(O)180", middle + new Vector2((k * 2 - eggs + 1) * 4f * Px, 0f), 0.86f);
        }
        DrawCount(b, eggs, middle + new Vector2(11f * Px, 9f * Px), Px, Gold);
    }

    private void DrawHen(SpriteBatch b, Vector2 middle, float since)
    {
        _hen ??= Game1.content.Load<Texture2D>("Animals\\White Chicken");
        float shake = since < 1500f ? MathF.Sin(since * 0.05f) * 1.2f * Px : 0f;
        b.Draw(_hen, Whole(middle + new Vector2(shake, 0f)), new Rectangle((int)(since / 120f) % 4 * 16, 0, 16, 16), Color.White, 0f, new Vector2(8f), Px * 1.25f, SpriteEffects.None, 1f);
    }
}
