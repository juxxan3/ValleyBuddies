using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ValleyBuddies.Systems.Clouds;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// What needs no fire is tossed in the bowl to the beat of a little tune: six jumps, and each one that is on time plays the
/// next note.
/// </summary>
internal sealed class BowlWork : KitchenWork
{
    private const int Beats = 6;
    private const float BowlX = 366f, BowlY = 78f, FirstMs = 1500f, BeatMs = 640f, EarlyMs = 300f, LateMs = 290f, JumpMs = 560f, EndMs = 520f, RimX = 50f, RimY = 9f;

    private static readonly Vector2 Middle = new(440f, 97f);

    /// <summary>The tune: it goes up, waits and comes home.</summary>
    private static readonly int[] Tune = { 0, 4, 7, 9, 7, 12 };

    private readonly List<(Bit Bit, Vector2 Bed, float Since)> _inside = new();
    private readonly float[] _drift = new float[Morsel.Chunks * 2], _played = new float[Beats], _playedAt = new float[Beats];
    private float _jumpAt = -9999f, _jump, _pushAt = -9999f, _start, _sum, _swirl, _speed, _over = -1f, _ready;
    private int _beat;

    internal BowlWork(Bench bench, Recipe recipe) : base(bench, recipe) => _start = float.MaxValue;

    internal override int Stop => Marble;

    internal override Vector2? Mouth => Middle;

    internal override int Steps => Beats / 2;

    internal override string Words => IsBeaten ? "kitchen.do.whisk" : "kitchen.do.toss";

    /// <summary>Juices and creams are beaten instead of tossed.</summary>
    private bool IsBeaten => Cook.Kind is 12 or 13;

    internal override void Take(Bit bit)
    {
        int number = _inside.Count;
        float way = number * 2.4f, far = 0.25f + number % 4 * 0.22f;
        _inside.Add((bit, new Vector2(MathF.Cos(way) * RimX * far, MathF.Sin(way) * RimY * far), Age));
        Say(IsBeaten ? "dropItemInWater" : "dwop", 900 + number * 60, 0.5f);
        _ready = Age;
    }

    private float BeatAt(int number) => _start + number * BeatMs;

    protected override void Live(float past)
    {
        _swirl += past * _speed * 0.011f;
        _speed *= MathF.Exp(-past * 0.0019f);
        if (_over >= 0f)
        {
            if (Age - _over > EndMs)
                IsDone = true;
            return;
        }
        if (_start > 1e9f)
        {
            // it begins once everything is inside, or after a while if nothing came
            if (_inside.Count > 0 && Age - _ready > 350f || Age > 2500f)
                _start = Age + FirstMs - 600f;
            return;
        }
        if (Age > BeatAt(_beat) + LateMs)
            Land(0f);
    }

    protected override void Pressed()
    {
        if (_over >= 0f || _start > 1e9f)
            return;
        float away = Age - BeatAt(_beat);
        if (away < -EarlyMs)
        {
            // too soon to count, but the bowl is there to be touched
            _pushAt = Age;
            Say("clank", 1500, 0.25f);
            return;
        }
        Land(Near(away, 70f, 300f));
    }

    private void Land(float how)
    {
        _sum += how;
        if (how > 0.05f)
        {
            (_jumpAt, _jump, _pushAt) = (Age, 0.35f + 0.65f * how, Age);
            _speed = 1.1f * how + 0.3f;
            for (int i = 0; i < _drift.Length; i++)
                _drift[i] = Dice.Next(-12, 13);
            Say("miniharp_note", 700 + Tune[_beat] * 100, 0.35f + 0.6f * how);
            Say(IsBeaten ? "waterSlosh" : "shwip", 1000 + _beat * 70, 0.5f);
            if (how >= 0.85f)
                B.Burst(Middle - new Vector2(0f, 26f), CloudBit.Note, 2, 14f, null, 700);
        }
        else
        {
            Say("thudStep", 900, 0.5f);
        }
        (_played[_beat], _playedAt[_beat]) = (how, Age);
        _beat++;
        if ((_beat & 1) == 0)
        {
            Mark(_sum / 2f, Middle - new Vector2(0f, 20f));
            _sum = 0f;
        }
        if (_beat < Beats)
            return;
        _over = Age;
        B.Burst(Middle, CloudBit.Sparkle, 10, 36f, null, 760);
    }

    // ------------------------------------------------------------------ drawing
    internal override void Draw(SpriteBatch b, Texture2D art)
    {
        float come = 1f - Gone(0f, 360f), push = 1f - Math.Clamp((Age - _pushAt) / 240f, 0f, 1f), hop = MathF.Sin(push * MathF.PI) * 5f;
        float x = BowlX, y = BowlY + come * 130f - hop;
        Fill(b, x + 24f, BowlY + 69f + come * 130f, 100f, 5f, Color.Black * 0.24f);
        Put(b, Bits, KitchenArt.BowlBack, x, y);
        var inside = new Vector2(Middle.X, Middle.Y + come * 130f - hop);
        if (IsBeaten && !IsServed)
        {
            Rectangle swirl = KitchenArt.Swirl[(int)MathF.Floor(_swirl) & 7];
            float full = Math.Clamp(_inside.Count / 5f, 0.4f, 1f);
            b.Draw(Bits, B.Spot(inside.X, inside.Y + 2f), swirl, Color.Lerp(new Color(255, 250, 236), Cook.Tint, 0.35f + 0.65f * Math.Clamp(_beat / (float)Beats, 0f, 1f)), 0f, new Vector2(56f, 14f), new Vector2(full, 0.9f * full) * B.Px, SpriteEffects.None, 1f);
        }
        float t = Math.Clamp((Age - _jumpAt) / JumpMs, 0f, 1f), high = MathF.Sin(t * MathF.PI) * (IsBeaten ? 20f : 58f) * _jump;
        for (int i = 0; i < _inside.Count && !IsServed; i++)
        {
            (Bit bit, Vector2 rest, float since) = _inside[i];
            float own = high * (0.7f + 0.3f * MathF.Sin(i * 1.9f + 1f)), drift = _drift[i % _drift.Length] * MathF.Sin(t * MathF.PI) * _jump, size = IsBeaten ? MathF.Max(0.3f, 0.8f - 0.09f * _beat) : 1f;
            Vector2 at = inside + rest + new Vector2(drift, -own - 1f);
            Chunk(b, bit.Food, bit.Which, at, i + (int)(t * 4f), size * (0.7f + 0.3f * Gone(since, 160f)));
        }
        if (IsBeaten)
        {
            float shake = MathF.Sin(Age * 0.05f) * Math.Min(1f, _speed), lean = 0.32f + 0.22f * shake;
            Tool(b, KitchenArt.Whisk, inside + new Vector2(10f + 12f * shake, 3f), new Vector2(13f, 88f), lean);
        }
        Put(b, Bits, KitchenArt.BowlFront, x, y);
        DrawTune(b, y);
        DrawPuffs(b, art);
        if (_over >= 0f || _start > 1e9f)
            return;

        // when to toss it
        float before = BeatAt(_beat) - Age;
        if (before < BeatMs)
            Closing(b, new Vector2(Middle.X, 60f), Math.Max(0f, Math.Abs(before) - 40f) / 24f, 1.4f, Math.Clamp((BeatMs - before) / 120f, 0f, 1f), isBold: true);
    }

    /// <summary>The tune is painted on the bowl: every note that is played on time turns to gold.</summary>
    private void DrawTune(SpriteBatch b, float y)
    {
        for (int i = 0; i < Beats; i++)
        {
            bool isPlayed = i < _beat, isNext = i == _beat && _start < 1e9f;
            float jump = isPlayed ? MathF.Sin(Math.Clamp((Age - _playedAt[i]) / 260f, 0f, 1f) * MathF.PI) * 5f : 0f;
            float left = Middle.X - (Beats - 1) * 6.5f + i * 13f - 2.5f, top = MathF.Round(y + 50f - Tune[i] * 0.5f - jump);
            Color tone = !isPlayed ? new Color(84, 122, 196) * (isNext ? 1f : 0.5f) : _played[i] >= 0.5f ? new Color(255, 206, 74) : _played[i] > 0.05f ? new Color(236, 150, 84) : new Color(168, 156, 160);
            if (isPlayed || isNext)
                Note(1f, isPlayed ? new Color(104, 58, 30) : new Color(255, 252, 240));
            Note(0f, tone);

            void Note(float edge, Color color)
            {
                Fill(b, left + 2f - edge, top - edge, 3f + 2f * edge, 2f + 2f * edge, color);
                Fill(b, left + 2f - edge, top + 2f, 1f + 2f * edge, 3f, color);
                Fill(b, left - edge, top + 5f - edge, 3f + 2f * edge, 3f + 2f * edge, color);
            }
        }
    }
}
