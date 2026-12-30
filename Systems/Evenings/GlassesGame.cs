using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Utilities;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Systems.Duo;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>
/// v13.4.0 Seven glasses with water, and each one sounds different. By turns, one repeats the whole melody and adds a note, until somebody
/// makes a mistake. In the end the whole song that the two of them have made is heard, and the next time it is what they begin with.
/// </summary>
internal sealed class GlassesGame : TableGame
{
    private const int First = 100, Count = 7, Longest = 32, WorthKeeping = 6;
    private const string Sheet = "assets/evening/glasses.png";

    /// <summary>Notes that sound well together in any order.</summary>
    private static readonly int[] Notes = { -7, -5, -3, 0, 2, 5, 7 };
    private static readonly Color[] Tones =
    {
        new(255, 128, 136), new(255, 172, 104), new(255, 226, 110), new(158, 230, 124), new(124, 228, 232), new(140, 176, 255), new(208, 152, 255)
    };

    private readonly List<int> _song = new();
    private readonly double[] _rungAt = Enumerable.Repeat(-9999d, Count).ToArray();
    private readonly int[] _added = new int[2];
    private readonly float _memory;
    private readonly string _keep;
    private double _nextAt = -1, _heardAt = -1;
    private int _next, _slip = -1, _loser = -1, _heard;
    private List<int>? _plays;
    private bool _isEnd;

    internal GlassesGame(NPC who) : base(who, "glasses")
    {
        _memory = PairsGame.MemoryOf(who);
        _keep = "juxxan3.ValleyBuddies/glasses.song/" + who.Name;
        Begin(first: true);
        if (!Me.modData.TryGetValue(_keep, out string? kept))
            return;
        // the song of the last time, before beginning a new one
        List<int> old = kept.Split(',').Select(note => int.TryParse(note, NumberStyles.Integer, CultureInfo.InvariantCulture, out int glass) ? glass : -1).Where(glass => glass is >= 0 and < Count).ToList();
        if (old.Count < WorthKeeping)
            return;
        Perform(old, 1500);
        Speak("ours", CloudIcons.Happy, CloudMood.Shiny);
        if (Turn == They)
            Think(2600 + old.Count * 300);
    }

    protected override string TokenOf(int who) => who == You ? "(O)464" : "(O)463";

    protected override int Score(int who) => _added[who];

    protected override void Deal()
    {
        _song.Clear();
        (_added[You], _added[They], _next, _nextAt, _slip, _loser, _plays, _isEnd) = (0, 0, 0, -1, -1, -1, null, false);
    }

    protected override void Offer(List<int> things)
    {
        for (int i = 0; i < Count && _plays == null && _loser < 0; i++)
            things.Add(First + i);
    }

    protected override Rectangle PieceBox(int id) => Box(87 + (id - First) * 20, 108, 20, 48);

    private void Ring(int glass, float volume = 1f)
    {
        _rungAt[glass] = Age;
        SkyTune.Sing(Notes[glass], volume);
    }

    // ------------------------------------------------------------------ the turns
    protected override void Touch(int id)
    {
        int glass = id - First;
        if (_next < _song.Count && _song[_next] != glass)
        {
            Miss(glass);
            return;
        }
        Ring(glass);
        _next++;
        if (_next > _song.Count)
            Add(glass);
    }

    private void Add(int glass)
    {
        _song.Add(glass);
        _added[Turn]++;
        Burst(StarAt(_song.Count - 1, _song), CloudBit.Star, 3, 10f, Tones[glass]);
        if (_song.Count >= Longest)
        {
            Close(Draw);
            return;
        }
        if (_song.Count is 8 or 16 or 24)
            Remark("long", CloudIcons.Special);
        _next = 0;
        Pass();
    }

    protected override void PlayTheirs()
    {
        // the longer it is, the easier it is to forget a note
        float safe = 4f + _memory * 7f, risk = Math.Clamp((_song.Count - safe) * 0.13f, _song.Count > 4 ? 0.015f : 0f, 0.85f);
        _slip = Dice.NextDouble() < risk ? Dice.Next(_song.Count / 2, _song.Count) : -1;
        (_next, _nextAt) = (0, Age);
    }

    private void PlayNext()
    {
        if (_next < _song.Count)
        {
            int glass = _song[_next];
            if (_next == _slip)
            {
                Miss(glass == 0 ? 1 : glass == Count - 1 ? Count - 2 : glass + (Dice.Next(2) * 2 - 1));
                return;
            }
            Ring(glass);
            _next++;
            _nextAt = Age + Math.Max(240, 440 - _song.Count * 12) * (_next == _song.Count ? 1.5 : 1);
            return;
        }
        // a new note near the last one, as somebody who hums
        int last = _song.Count > 0 ? _song[^1] : Dice.Next(1, Count - 1), added;
        do
            added = Math.Clamp(last + Dice.Next(-2, 3), 0, Count - 1);
        while (_song.Count > 1 && added == last && _song[^2] == last);
        _nextAt = -1;
        Ring(added);
        _next++;
        Add(added);
    }

    private void Miss(int glass)
    {
        (_loser, _nextAt, _heardAt) = (Turn, -1, -1);
        _rungAt[glass] = Age;
        Wait();
        Shake(First + glass);
        Game1.playSound("cancel");
        Speak(Turn == You ? "miss" : "ouch", CloudIcons.Special, CloudMood.Shiny);
        Close(1 - _loser);
    }

    /// <summary>The whole song once, and then whoever has won.</summary>
    private void Close(int winner)
    {
        (_loser, _isEnd) = (winner == Draw ? Draw : 1 - winner, true);
        Wait();
        if (_song.Count >= WorthKeeping)
            Me.modData[_keep] = string.Join(",", _song);
        Perform(new List<int>(_song), _song.Count > 0 ? 1700 : 600);
        Connect();
    }

    private void Perform(List<int> song, double after)
    {
        (_plays, _heard, _heardAt) = (song, 0, Age + after);
        Connect();
    }

    protected override void Step()
    {
        if (_plays is { } song)
        {
            if (Age < _heardAt)
                return;
            if (_heard < song.Count)
            {
                int glass = song[_heard];
                Ring(glass);
                // the second voice goes under the first one
                if (_heard % 2 == 0)
                    SkyTune.Sing(Notes[Math.Max(0, glass - 2)] - (glass > 3 ? 5 : 0), 0.4f);
                _heard++;
                _heardAt = Age + (_heard == song.Count ? 1100 : _heard % 4 == 0 ? 420 : 290);
                return;
            }
            _plays = null;
            if (_isEnd)
                EndGame(_loser == Draw ? Draw : 1 - _loser);
            Connect();
            return;
        }
        if (_nextAt >= 0 && Age >= _nextAt && Turn == They && Winner < 0)
            PlayNext();
    }

    // ------------------------------------------------------------------ how it is seen
    /// <summary>Each note has its place in the sky of the window: the high ones are higher.</summary>
    private Vector2 StarAt(int which, List<int> song)
    {
        float step = Math.Min(11f, 132f / Math.Max(1, song.Count));
        return Spot(160f - step * (song.Count - 1) / 2f + which * step, 80f - song[which] * 6.5f);
    }

    protected override void DrawGame(SpriteBatch b)
    {
        List<int> song = _plays ?? _song;
        int lit = _plays != null ? _heard : _next;
        for (int i = 0; i < Math.Min(lit, song.Count); i++)
        {
            Vector2 at = StarAt(i, song);
            if (i > 0)
            {
                Vector2 from = StarAt(i - 1, song);
                for (float t = 0.25f; t < 0.9f; t += 0.25f)
                    b.Draw(Game1.staminaRect, new Rectangle((int)MathHelper.Lerp(from.X, at.X, t), (int)MathHelper.Lerp(from.Y, at.Y, t), Px, Px), Color.White * 0.55f);
            }
            float beat = 1f + 0.12f * MathF.Sin((float)Age * 0.006f + i);
            Color tone = Tones[song[i]];
            DuoInk.Soft(b, at, 22f * Px * beat, 22f * Px * beat, tone, 0.5f);
            CloudBits.Draw(b, CloudBit.Star, at, Color.Lerp(Color.White, tone, 0.55f), Px * (i == lit - 1 ? 2.2f : 1.6f) * beat);
        }
        for (int i = 0; i < Count; i++)
        {
            double since = Age - _rungAt[i];
            float ring = since < 700 ? 1f - (float)since / 700f : 0f;
            bool isOver = Over == First + i;
            Vector2 foot = Spot(97f + i * 20f, 152f) + new Vector2(ShakeOf(First + i), 0f);
            Fill(b, 89f + i * 20f, 150f, 16f, 3f, Color.Black * 0.25f);
            if (ring > 0f)
                CloudBits.Draw(b, CloudBit.NoteBright, foot - new Vector2(0f, (44f + (1f - ring) * 16f) * Px), Tones[i] * ring, Px);
            b.Draw(WardrobeModule.Art(Sheet), Whole(foot - new Vector2(0f, isOver || ring > 0.75f ? Px : 0f)), new Rectangle(i * 20, 0, 20, 34),
                Color.Lerp(isOver ? Color.White : new Color(232, 232, 246), Color.White, ring), MathF.Sin((float)since * 0.045f) * ring * 0.07f, new Vector2(10f, 33f), Px * (1f + ring * 0.05f), SpriteEffects.None, 1f);
        }
        if (Winner < 0 && _plays == null && _loser < 0)
        {
            DrawCaption(b, Turn == They ? I18n.Get("glasses.listen", new { name = Who.displayName })
                : _next < _song.Count ? I18n.Get("glasses.repeat", new { done = _next, all = _song.Count }) : I18n.Get("glasses.add"));
        }
        else if (_isEnd && _song.Count > 0)
        {
            DrawCaption(b, I18n.Get("glasses.song", new { count = _song.Count }));
        }
    }
}
