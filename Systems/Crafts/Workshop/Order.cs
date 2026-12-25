using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>What a piece has to have to be the one that was asked for.</summary>
internal enum OrderGoal { Cut, Tone, Hand }

/// <summary>How a piece does: whether its cut will do and how much there is of the color and of the hand, where 1 is enough.</summary>
internal readonly record struct Fitness(bool Cut, float Tone, float Hand)
{
    internal float Of(OrderGoal goal) => goal switch { OrderGoal.Cut => Cut ? 1f : 0f, OrderGoal.Tone => Tone, _ => Hand };

    internal bool Has(OrderGoal goal) => Of(goal) >= 1f;

    internal bool IsGood => Cut && Tone >= 1f && Hand >= 1f;
}

/// <summary>A note on the board: who wants what, until when it waits and what they will pay.</summary>
internal sealed class Order
{
    /// <summary>The key of an order without a story of its own.</summary>
    internal const string Plain = "any";

    /// <summary>How much of a piece has to be of the color, or painted at all.</summary>
    private const float EnoughTone = 0.35f, EnoughHand = 0.12f;
    private const int ManyTones = 5, FewTones = 2;

    internal string Key { get; init; } = Plain;

    internal string Who { get; init; } = string.Empty;

    internal string Trade { get; init; } = string.Empty;

    /// <summary>The cuts that will do; none when all of them will.</summary>
    internal int[] Cuts { get; init; } = Array.Empty<int>();

    /// <summary>The cut they would draw if any of them will do, or -1.</summary>
    internal int First { get; init; } = -1;

    /// <summary>The colors that will do; none when all of them will.</summary>
    internal OrderTone[] Tones { get; init; } = Array.Empty<OrderTone>();

    internal int From { get; init; }

    internal int Until { get; init; }

    internal int Pay { get; init; }

    /// <summary>A number of its own: it decides its paper, its drawing and, for a plain one, its words.</summary>
    internal int Look { get; init; }

    internal bool IsSeen { get; set; }

    internal bool IsPlain => Key == Plain;

    /// <summary>Whether two of them are the same note, even if it has been read again since.</summary>
    internal bool Is(Order? other) => other != null && Key == other.Key && Who == other.Who && Trade == other.Trade && From == other.From && Look == other.Look;

    // ------------------------------------------------------------------ kept as a line of text
    internal static Order Of(Wish wish, int from, int until, int pay, int look, bool isSeen = false) => new()
    {
        Key = wish.Key, Who = wish.Who, Trade = wish.Trade, Cuts = wish.Cuts, First = wish.First, Tones = wish.Tones, From = from, Until = until, Pay = pay, Look = look, IsSeen = isSeen,
    };

    internal string Write()
        => string.Join('|', Key, Who, Trade, string.Join('+', Tones), N(From), N(Until), N(Pay), N(Look), IsSeen ? "1" : "0");

    private static string N(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>Nothing if the line cannot be read, or if it is of a wish that does not exist any more.</summary>
    internal static Order? Read(string line)
    {
        string[] parts = line.Split('|');
        if (parts.Length < 9 || !Number(4, out int from) || !Number(5, out int until) || !Number(6, out int pay) || !Number(7, out int look))
            return null;
        bool isSeen = parts[8] == "1";
        if (parts[0] != Plain)
            return OrderWishes.All.FirstOrDefault(wish => wish.Key == parts[0]) is { } wish ? Of(wish, from, until, pay, look, isSeen) : null;
        if (Array.IndexOf(OrderWishes.Everything, parts[2]) < 0 || parts[1].Length == 0)
            return null;
        return new Order { Who = parts[1], Trade = parts[2], Tones = OrderWishes.TonesOf(parts[3].Replace('+', ',')), From = from, Until = until, Pay = pay, Look = look, IsSeen = isSeen };

        bool Number(int at, out int value) => int.TryParse(parts[at], NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    // ------------------------------------------------------------------ what it says
    internal string Name => NPC.GetDisplayName(Who);

    internal int Paper => Look % 3;

    internal string Ask => IsPlain ? I18n.Get($"order.any.{Trade}.ask", new { tone = ToneName }) : I18n.Get($"order.{Key}.ask");

    internal string Thanks => I18n.Get(IsPlain ? $"order.thanks.{1 + Look % 4}" : $"order.{Key}.thanks");

    internal string Later => I18n.Get(IsPlain ? $"order.later.{1 + Look / 4 % 4}" : $"order.{Key}.later");

    internal string MasterLine => I18n.Get($"order.master.{1 + Look % 2}");

    /// <summary>The color they want, or either of two.</summary>
    internal string ToneName => Tones.Length switch
    {
        0 => string.Empty,
        1 => OrderTones.NameOf(Tones[0]),
        _ => I18n.Get("order.goal.two", new { a = OrderTones.NameOf(Tones[0]), b = OrderTones.NameOf(Tones[1]) }),
    };

    internal IEnumerable<OrderGoal> Goals
    {
        get
        {
            if (Cuts.Length > 0)
                yield return OrderGoal.Cut;
            if (Tones.Length > 0)
                yield return OrderGoal.Tone;
            yield return OrderGoal.Hand;
        }
    }

    internal string Say(OrderGoal goal) => goal switch
    {
        OrderGoal.Cut => I18n.Get("order.goal.cut"),
        OrderGoal.Hand => I18n.Get("order.goal.hand"),
        _ => Tones[0] switch { OrderTone.Many => I18n.Get("order.goal.many"), OrderTone.Few => I18n.Get("order.goal.few"), _ => I18n.Get("order.goal.tone", new { tone = ToneName }) },
    };

    /// <summary>What they would say of a piece that is not what they asked for.</summary>
    internal string Missing(Fitness fit)
    {
        if (!fit.Cut)
            return I18n.Get("order.hint.cut");
        if (fit.Tone >= 1f)
            return I18n.Get("order.hint.hand");
        return Tones[0] switch { OrderTone.Many => I18n.Get("order.hint.many"), OrderTone.Few => I18n.Get("order.hint.few"), _ => I18n.Get("order.hint.tone", new { tone = ToneName }) };
    }

    // ------------------------------------------------------------------ whether a piece is the one
    /// <summary>The cut they have drawn: one that can be made already, if any of those they would take can.</summary>
    internal int Drawn(int open) => Cuts.Length > 0 ? Cuts.FirstOrDefault(cut => cut < open, Cuts[0]) : First >= 0 && First < open ? First : Look % Math.Clamp(open, 1, 4);

    /// <summary>
    /// Looks at a piece as its owner would: where it was painted, the color of the paint; where it was not, that of the cloth.
    /// </summary>
    internal Fitness Judge(ICraftTrade trade, CraftDesign design)
    {
        int cuts = trade is ICraftTwoWays two ? two.Cuts : trade.MoldCount;
        bool isCut = Cuts.Length == 0 || Array.IndexOf(Cuts, design.Mold % cuts) >= 0;

        Span<OrderTone> dyes = stackalloc OrderTone[CraftDesign.DyeCount];
        for (int i = 1; i < dyes.Length; i++)
            dyes[i] = OrderTones.Of(design.Dyes[i]);
        Span<int> seen = stackalloc int[OrderTones.Count], painted = stackalloc int[OrderTones.Count];
        seen.Clear();
        painted.Clear();
        Color[] mold = trade.GetMold(design.Mold);
        int all = 0, done = 0;
        for (int i = 0; i < mold.Length; i++)
        {
            if (mold[i].A == 0)
                continue;
            all++;
            int dye = design.Cells[i];
            OrderTone tone = dye == 0 ? OrderTones.Of(mold[i]) : dyes[dye];
            seen[(int)tone]++;
            if (dye == 0)
                continue;
            painted[(int)tone]++;
            done++;
        }
        if (all == 0)
            return new Fitness(isCut, 0f, 0f);

        float hand = Math.Min(1f, done / (all * EnoughHand));
        if (Tones.Length == 0)
            return new Fitness(isCut, 1f, hand);
        if (Tones[0] is OrderTone.Many or OrderTone.Few)
        {
            bool isMany = Tones[0] == OrderTone.Many;
            float least = Math.Max(1f, isMany ? all * 0.04f : done * 0.08f);
            int families = 0;
            foreach (int count in painted)
                families += count >= least ? 1 : 0;
            return new Fitness(isCut, isMany ? Math.Min(1f, families / (float)ManyTones) : families == 0 ? 0f : Math.Min(1f, FewTones / (float)families), hand);
        }
        int right = 0;
        foreach (OrderTone tone in Tones)
            right += seen[(int)tone];
        return new Fitness(isCut, Math.Min(1f, right / (all * EnoughTone)), hand);
    }
}
