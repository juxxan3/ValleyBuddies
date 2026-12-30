using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>
/// Twenty-four cards face down and twelve pairs. Everybody has the memory they have: some remember almost every card that
/// has been turned over, and some forget them in a moment.
/// </summary>
internal sealed class PairsGame : TableGame
{
    private const int Columns = 6, Rows = 4, First = 100;
    private const double FlipMs = 200;

    private static readonly Rectangle Back = new(0, 0, 22, 28), Front = new(22, 0, 22, 28);
    private static readonly string[] Pictures =
    {
        "(O)24", "(O)254", "(O)276", "(O)268", "(O)400", "(O)72", "(O)64", "(O)60", "(O)128", "(O)174", "(O)184", "(O)340",
        "(O)421", "(O)394", "(O)420", "(O)107", "(O)221", "(O)206", "(O)233", "(O)395", "(O)613", "(O)416", "(O)797", "(O)146"
    };

    private static readonly Dictionary<string, float> Memories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Maru"] = 0.92f, ["Penny"] = 0.86f, ["Harvey"] = 0.82f, ["Sebastian"] = 0.80f, ["Elliott"] = 0.72f, ["Leah"] = 0.72f, ["Abigail"] = 0.70f,
        ["Krobus"] = 0.70f, ["Haley"] = 0.66f, ["Emily"] = 0.62f, ["Shane"] = 0.52f, ["Alex"] = 0.48f, ["Sam"] = 0.42f,
    };

    /// <summary>How well somebody remembers, from nothing to one.</summary>
    internal static float MemoryOf(NPC who) => Memories.GetValueOrDefault(who.Name, 0.66f);

    private sealed class Card
    {
        public string Picture = string.Empty;
        public int Owner = -1;
        public bool IsUp;
        public double TurnedAt = -9999;
    }

    private readonly Card[] _cards = new Card[Columns * Rows];
    private readonly HashSet<int> _known = new();
    private readonly List<int> _open = new();
    private readonly float _memory;
    private double _closeAt = -1;

    internal PairsGame(NPC who) : base(who, "pairs")
    {
        _memory = Memories.GetValueOrDefault(who.Name, 0.66f);
        Begin(first: true);
    }

    protected override string TokenOf(int who) => who == You ? "(O)421" : "(O)394";

    protected override int Score(int who) => _cards.Count(card => card.Owner == who) / 2;

    protected override void Deal()
    {
        string[] some = Pictures.OrderBy(_ => Dice.Next()).Take(_cards.Length / 2).ToArray();
        string[] all = some.Concat(some).OrderBy(_ => Dice.Next()).ToArray();
        for (int i = 0; i < _cards.Length; i++)
            _cards[i] = new Card { Picture = all[i] };
        _known.Clear();
        _open.Clear();
        _closeAt = -1;
    }

    private bool IsShut(int card) => _cards[card] is { Owner: < 0, IsUp: false };

    protected override void Offer(List<int> things)
    {
        for (int i = 0; i < _cards.Length && _closeAt < 0; i++)
        {
            if (IsShut(i))
                things.Add(First + i);
        }
    }

    protected override Rectangle PieceBox(int id) => Box(BoardX + 2 + (id - First) % Columns * 24, BoardY + 2 + (id - First) / Columns * 32, 24, 32);

    protected override void Touch(int id) => TurnOver(id - First);

    protected override void PlayTheirs()
    {
        int pick = -1;
        if (_open.Count == 1)
        {
            pick = PartnerOf(_open[0]);
        }
        else
        {
            foreach (int card in _known)
            {
                if (IsShut(card) && PartnerOf(card) >= 0)
                    pick = card;
            }
        }
        if (pick < 0)
        {
            List<int> shut = Enumerable.Range(0, _cards.Length).Where(IsShut).ToList(), unknown = shut.Where(card => !_known.Contains(card)).ToList();
            pick = Any(unknown.Count > 0 ? unknown : shut);
        }
        TurnOver(pick);
    }

    /// <summary>The twin of a card, if they remember where it is.</summary>
    private int PartnerOf(int card)
    {
        foreach (int other in _known)
        {
            if (other != card && IsShut(other) && _cards[other].Picture == _cards[card].Picture)
                return other;
        }
        return -1;
    }

    private void TurnOver(int which)
    {
        if (which < 0 || !IsShut(which) || _open.Count > 1)
            return;
        Card card = _cards[which];
        (card.IsUp, card.TurnedAt) = (true, Age);
        _open.Add(which);
        Game1.playSound("shwip");
        if (Dice.NextDouble() < _memory)
            _known.Add(which);
        if (_open.Count == 2)
        {
            Wait();
            _closeAt = Age + (_cards[_open[0]].Picture == card.Picture ? 750 : 1350);
        }
        else if (Turn == They)
        {
            Think();
        }
        Connect();
    }

    protected override void Step()
    {
        if (_closeAt < 0 || Age < _closeAt)
            return;
        _closeAt = -1;
        Card one = _cards[_open[0]], other = _cards[_open[1]];
        if (one.Picture == other.Picture)
        {
            one.Owner = other.Owner = Turn;
            Game1.playSound("coin");
            foreach (int card in _open)
                Burst(MiddleOf(card), CloudBit.Star, 4, 14f);
            _open.Clear();
            if (Array.TrueForAll(_cards, static card => card.Owner >= 0))
            {
                EndGame();
                return;
            }
            Remark(Turn == You ? "yours" : "found", Turn == You ? CloudIcons.Special : CloudIcons.Happy);
            if (Turn == They)
                Think();
            Connect();
            return;
        }
        foreach (int card in _open)
            (_cards[card].IsUp, _cards[card].TurnedAt) = (false, Age);
        _open.Clear();
        Game1.playSound("shwip");
        // with the turns, one forgets
        _known.RemoveWhere(_ => Dice.NextDouble() < (1f - _memory) * 0.22f);
        Pass();
    }

    private Vector2 MiddleOf(int card) => Spot(BoardX + 14f + card % Columns * 24f, BoardY + 18f + card / Columns * 32f);

    protected override void DrawGame(SpriteBatch b)
    {
        DrawTray(b, new Color(44, 92, 84));
        for (int i = 0; i < _cards.Length; i++)
        {
            Card card = _cards[i];
            if (card.Owner >= 0)
                continue;
            float turn = (float)Math.Clamp((Age - card.TurnedAt) / FlipMs, 0, 1), wide = MathF.Abs(MathF.Cos(turn * MathF.PI));
            bool isFront = card.IsUp == turn > 0.5f;
            bool isOver = Over == First + i;
            Vector2 middle = MiddleOf(i) - new Vector2(0f, isOver ? 2f * Px : 0f);
            Fill(b, BoardX + 4f + i % Columns * 24f, BoardY + 31f + i / Columns * 32f, 20f, 2f, Color.Black * 0.22f);
            DrawPiece(b, isFront ? Front : Back, middle, Math.Max(0.06f, wide), 1f, isOver && !isFront ? new Color(255, 244, 206) : Color.White);
            if (isFront && wide > 0.1f)
                DrawThing(b, card.Picture, middle, 1f, wide);
        }
    }
}
