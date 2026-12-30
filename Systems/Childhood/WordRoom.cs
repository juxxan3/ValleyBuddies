using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Evenings;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>
/// The first word: the player chooses which one to teach and how to say it, and the baby tries three times until it comes out,
/// in their own way.
/// </summary>
internal sealed class WordRoom : FamilyRoom
{
    private static readonly string[] Cards = { "hen", "cow", "fish", "pumpkin", "mom", "dad" };

    /// <summary>A grandchild is taught what grandparents are called.</summary>
    private static readonly string[] OfGrandparents = { "hen", "cow", "fish", "pumpkin", "bee", "grandpa" };
    private static readonly string[] Ways = { "slow", "act", "song" };
    private const int Card = 10, Way = 30;
    private const float Floor = 131f, BabyX = 160f, YouX = 222f, MateX = 92f;
    private static readonly Rectangle Glass = new(20, 18, 68, 58);

    private enum Beat { Waits, Cards, Ways, Tries, Said, Mate, End }

    private readonly Farmer _me;
    private readonly Little _child;
    private readonly NPC? _mate;
    private readonly Action<string> _after;
    private readonly string[] _cards;
    private readonly List<string> _used = new();

    private Beat _step;
    private string _word = string.Empty, _way = string.Empty;
    private bool _isAnswered, _isSaid;
    private double _hopAt = -10000, _babyHopAt = -10000;

    /// <param name="after">With the word, once it has been said.</param>
    internal WordRoom(Farmer me, Little child, NPC? mate, Action<string> after, bool isGrandchild = false)
    {
        (_me, _child, _mate, _after) = (me, child, mate, after);
        _cards = isGrandchild ? OfGrandparents : Cards;
        Arrange();
        _step = Beat.Waits;
        Read("word.waits", Names);
        Say("babble", CloudMood.Sunny);
    }

    private object Names => new
    {
        childName = _child.Name,
        npcName = _mate?.displayName ?? string.Empty,
        word = _word.Length == 0 ? string.Empty : _word == "grandpa" ? _me.Name : NameOf(_word),
        playerName = _me.Name,
        mine = Babble(_me.Name)
    };

    /// <summary>A name as a baby says it: its first sound, twice.</summary>
    internal static string Babble(string name)
    {
        string letters = string.Concat((name ?? string.Empty).Where(char.IsLetter));
        if (letters.Length < 2)
            return letters.Length == 0 ? "Bababa" : letters + letters.ToLowerInvariant();
        int vowel = letters.IndexOfAny("aeiouAEIOUáéíóúÁÉÍÓÚаеёиоуыэюяАЕЁИОУЫЭЮЯ".ToCharArray());
        string sound = vowel switch { < 0 => letters[..2], 0 => letters[..2], _ => letters.Substring(vowel - 1, 2) };
        return char.ToUpperInvariant(sound[0]) + sound[1..].ToLowerInvariant() + sound.ToLowerInvariant();
    }

    internal static string NameOf(string word) => I18n.Get("grown_child.scene.word." + word);

    // ------------------------------------------------------------------ what can be touched
    protected override void Tell(List<int> things)
    {
        if (_step == Beat.Cards)
            things.AddRange(Enumerable.Range(Card, _cards.Length));
        else if (_step == Beat.Ways)
            things.AddRange(Enumerable.Range(0, Ways.Length).Where(i => !_used.Contains(Ways[i])).Select(static i => Way + i));
    }

    protected override Rectangle BoxOf(int id) => id switch
    {
        >= Card and < Card + 6 => Box(17 + (id - Card) * 48, 137, 46, 40),
        >= Way and < Way + 3 => Box(20 + (id - Way) * 95, 144, 90, 24),
        _ => Rectangle.Empty
    };

    protected override int Behind(int x, int y) => _step is Beat.Cards or Beat.Ways ? Nothing : Page;

    protected override int Natural => _step == Beat.Cards ? Card : _step == Beat.Ways ? Way : Page;

    protected override void Finish()
    {
        if (_isSaid)
            _after(_word);
    }

    // ------------------------------------------------------------------ as it goes on
    private void Begin(Beat step)
    {
        _step = step;
        Turn();
    }

    private void Say(string key, CloudMood mood)
    {
        _babyHopAt = Age;
        Speak(null, "word." + key, mood, new Vector2(BabyX, Floor - 34f), -6f, Names);
    }

    protected override void Do(int id)
    {
        if (id is >= Card and < Card + 6 && _step == Beat.Cards)
        {
            _word = _cards[id - Card];
            Game1.playSound("smallSelect");
            Begin(Beat.Ways);
            return;
        }
        if (id is >= Way and < Way + 3 && _step == Beat.Ways)
        {
            Teach(Ways[id - Way]);
            return;
        }
        if (Hurry())
            return;
        switch (_step)
        {
            case Beat.Waits:
                Begin(Beat.Cards);
                break;
            case Beat.Said when Since > 1500 && _mate != null:
                Begin(Beat.Mate);
                Speak(_mate, "word.mate", CloudMood.Love, new Vector2(MateX, Floor - 60f), 0f, Names);
                break;
            case Beat.Said or Beat.Mate when Since > 1500:
                Begin(Beat.End);
                Read("word.end", Names);
                break;
            case Beat.End:
                LeaveOnce();
                break;
        }
    }

    private void Teach(string way)
    {
        _way = way;
        _used.Add(way);
        _isAnswered = false;
        Begin(Beat.Tries);
        _hopAt = Age;
        Speak(null, way == "song" ? "word.song" : $"word.{_word}.{way}", way == "song" ? CloudMood.Music : CloudMood.Day, new Vector2(YouX, Floor - 60f), 0f, Names);
        if (way == "song")
        {
            foreach (int tone in new[] { 0, 4, 7 })
                SkyTune.Sing(tone, 0.6f);
        }
        else
        {
            Game1.playSound("dwop");
        }
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (IsLeaving || _step != Beat.Tries)
            return;
        if (!_isAnswered && Since > 2300)
        {
            _isAnswered = true;
            if (_used.Count == Ways.Length)
            {
                (_step, _isSaid) = (Beat.Said, true);
                Turn();
                Say(_word + ".said", CloudMood.Love);
                Game1.playSound("newArtifact");
                Game1.playSound(SkyTune.StarCue);
                Burst(Spot(BabyX, Floor - 24f), CloudBit.Star, 12, 40f);
                Burst(Spot(BabyX, Floor - 20f), CloudBit.HeartSmall, 8, 26f);
                return;
            }
            Say(_used.Count == 1 ? "look" : _word + ".part", CloudMood.Sunny);
            Game1.playSound("dwoop");
        }
        else if (_isAnswered && Since > 4300)
        {
            Begin(Beat.Ways);
        }
    }

    // ------------------------------------------------------------------ how it is drawn
    public override void draw(SpriteBatch b)
    {
        float age = (float)Age;
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        Texture2D views = WardrobeModule.Art("assets/evening/growth_views.png");
        b.Draw(views, Spot(Glass.X, Glass.Y), new Rectangle(Math.Clamp(Game1.seasonIndex, 0, 3) * Glass.Width, 0, Glass.Width, Glass.Height), Game1.isRaining ? new Color(170, 186, 214) : Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(WardrobeModule.Art("assets/evening/growth_room.png"), Spot(-80f, -40f), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        DuoInk.Soft(b, Spot(54f, 46f), 130f * Px, 110f * Px, new Color(255, 232, 170), 0.3f);

        DrawBaby(b, age);
        Vector2 mine = Spot(YouX, Floor + 2f);
        // acting it out is hopping about like whatever it is
        float hop = _step == Beat.Tries && _way == "act" && Since < 2100 ? MathF.Round(MathF.Abs(MathF.Sin((float)Since * 0.0105f)) * 6f) : HopOf(_hopAt);
        DrawShade(b, mine);
        DrawFarmer(b, _me, Whole(mine - new Vector2(0f, hop * Px)), 3, 0, Matrix.Identity, isCarrying: false);
        if (_mate != null)
        {
            Vector2 theirs = Whole(Spot(MateX, Floor + 2f));
            DrawShade(b, theirs);
            DrawNeighbor(b, _mate, null, theirs, 1, 0);
        }

        if (_step == Beat.Cards)
        {
            for (int i = 0; i < _cards.Length; i++)
                DrawCard(b, i);
        }
        else if (_step == Beat.Ways)
        {
            for (int i = 0; i < Ways.Length; i++)
                DrawWay(b, i);
        }
        else
        {
            if (_word.Length > 0 && _step < Beat.End)
                DrawHeld(b, age);
            DrawPage(b, hasMore: true);
        }
        DrawNotes(b);
        DrawSparks(b);
        DrawDark(b);
        if (!IsDone)
            drawMouse(b, false, Over is >= Card and < Way + 3 ? DevicePieces.GrabCursor : -1);
    }

    private void DrawBaby(SpriteBatch b, float age)
    {
        if (_child.Sheet is not { Width: >= 88 } sheet)
            return;
        // sitting on the rug with their blocks, and then looking at you with both hands free
        bool isPlaying = _step is Beat.Waits or Beat.Cards;
        int frame = isPlaying ? 40 + (int)(age / 320f) % 4 : _step >= Beat.Said ? 44 + new[] { 1, 0, 2, 0 }[(int)(age / 170f) % 4] : 44;
        DuoInk.Soft(b, Spot(BabyX, Floor), 48f * Px, 12f * Px, new Color(20, 8, 30), 0.4f);
        b.Draw(sheet, Whole(Spot(BabyX - 22f, Floor - 32f - HopOf(_babyHopAt) * 0.6f)), new Rectangle(frame % 4 * 22, frame / 4 * 16, 22, 16), Color.White, 0f, Vector2.Zero, 2f * Px, SpriteEffects.None, 1f);
    }

    /// <summary>A drawing made with crayons of what the word means.</summary>
    private static void DrawPicture(SpriteBatch b, string word, Vector2 middle, float size) => Crayons.Draw(b, word, middle, size);

    private void DrawCard(SpriteBatch b, int i)
    {
        float up = Pop((Since - 80 - i * 60) / 320);
        if (up <= 0f)
            return;
        Rectangle box = BoxOf(Card + i);
        float swell = SwellOf(Card + i);
        box.Y += (int)((1f - up) * 40f * Px - swell * 3f * Px);
        PaperSign.DrawCard(b, Px, box);
        DrawPicture(b, _cards[i], new Vector2(box.Center.X, box.Y + 15.5f * Px), Px);
        Words(NameOf(_cards[i]), 42).Draw(b, new Vector2(box.Center.X, box.Bottom - 8f * Px), PaperSign.Ink);
    }

    private void DrawWay(SpriteBatch b, int i)
    {
        if (_used.Contains(Ways[i]))
            return;
        float up = Pop((Since - 60 - i * 70) / 320);
        if (up <= 0f)
            return;
        Rectangle box = BoxOf(Way + i);
        box.Y += (int)((1f - up) * 40f * Px - SwellOf(Way + i) * 3f * Px);
        PaperSign.DrawCard(b, Px, box);
        Words(I18n.Get("grown_child.scene.word.way." + Ways[i]), 82).Draw(b, new Vector2(box.Center.X, box.Center.Y), PaperSign.Ink);
    }

    /// <summary>The drawing you hold up while you say it.</summary>
    private void DrawHeld(SpriteBatch b, float age)
    {
        bool isUp = _step == Beat.Tries && !_isAnswered;
        Vector2 at = Spot(YouX - 27f, Floor - (isUp ? 34f : 30f) + MathF.Round(MathF.Sin(age * 0.004f)));
        DrawPicture(b, _word, at, 0.9f * Px);
    }
}
