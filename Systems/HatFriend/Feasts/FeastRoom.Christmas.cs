using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend.Feasts;

/// <summary>Everybody decorates a tree in the snow, she turns out to be the star, and there is a present to open.</summary>
internal sealed partial class FeastRoom
{
    private const float TreeX = 236f, TreeFoot = 152f;

    /// <summary>Where the five ornaments go, from the pot of the tree.</summary>
    private static readonly Vector2[] Places = { new(-24f, -34f), new(20f, -46f), new(-12f, -64f), new(12f, -80f), new(-3f, -101f) };

    private static readonly Rectangle[] Balls = Enumerable.Range(0, 5).Select(static i => new Rectangle(117 + i * 14, 139, 13, 15)).ToArray();
    private static readonly Rectangle[] Boxes = { new(187, 139, 32, 36), new(220, 139, 28, 40), new(249, 139, 36, 32) }, Opened = { new(286, 139, 32, 36), new(319, 139, 28, 40), new(348, 139, 36, 32) };

    /// <summary>The first notes of a song that everybody knows, in the key of the one that is heard: one for each ornament.</summary>
    private static readonly int[] Jingle = { 7, 7, 7, 10, 3 };

    private double _starAt = -1;

    private IEnumerable<Beat> Christmas()
    {
        // it snows here tonight, whatever season it is
        AtTheYard(Season.Winter);
        (_hasHats, _isChristmas) = (true, true);
        if (_home.Hat.Length == 0)
            _look.Hat = "(H)25";
        _look.HasScarf = true;
        PutHer(HostX, HostFoot, "happy", "smile");
        _you = Put(_me, 176f, 2, 154f);
        var free = new Queue<(float X, float Foot)>(new[] { (286f, 158f), (142f, 159f), (304f, 146f), (118f, 143f), (192f, 136f), (160f, 136f), (276f, 138f) });
        foreach (Guest guest in _guests)
        {
            (float x, float foot) = guest.Tie == Tie.Partner ? (206f, 157f) : free.Dequeue();
            PutGuest(guest, x, 2, foot);
        }
        if (_pet?.Sprite?.Texture is { IsDisposed: false })
            Things.Add(new Thing { Paint = PaintPet, X = 34f, Foot = 167f, Wide = 32f, Tall = 32f });
        Things.Add(new Thing { Sheet = PartyBits, Piece = Tree, X = TreeX, Foot = TreeFoot, Wide = Tree.Width, Tall = Tree.Height });
        Things.Add(new Thing { Paint = PaintTreeLights, X = TreeX, Foot = TreeFoot + 0.1f });

        yield return Text(Game1.season == Season.Winter ? "christmas.page.winter" : "christmas.page");
        LightUp();
        yield return Wait(900);
        DateTime today = RealDays.Now;
        yield return Hers(_isLate ? "christmas.late" : (today.Month, today.Day) == (12, 24) ? "christmas.eve" : "christmas.day", "happy", "laugh", "raised", CloudMood.Shiny);
        if (Game1.season != Season.Winter)
            yield return Hers("christmas.snow", "wink", "laugh");
        yield return Hers("christmas.help", "big", "smile", "carry");

        // five ornaments, wherever each one likes
        List<Thing> spots = Places.Select(place => new Thing { Paint = PaintSpot, X = TreeX + place.X, Foot = TreeFoot + place.Y + 8f, Depth = TreeFoot + 0.3f, Wide = 14f, Tall = 16f }).ToList();
        Things.AddRange(spots);
        for (int i = 0; i < Balls.Length; i++)
        {
            yield return Touch(spots.Where(static spot => !spot.IsHidden).ToArray());
            if (Touched is not { } spot)
                break;
            Hush();
            spot.IsHidden = true;
            Thing ball = PutBit(Balls[i], spot.X, spot.Foot, isHidden: true);
            ball.Depth = TreeFoot + 0.4f;
            Show(ball, null);
            SkyBell(Jingle[i]);
            Burst(Spot(spot.X, spot.Foot - 7f), CloudBit.Sparkle, 7, 13f, Tones[i]);
            if (People.Count > 0)
                People[i % People.Count].HopAt = Age;
            yield return Wait(320);
            if (i == 1 && (The(Tie.Child) ?? The(Tie.Grown)) is { } young)
                yield return SaysGuest(young, "christmas");
            if (i == 3 && (The(Tie.Partner) ?? The(Tie.Friend)) is { } close)
                yield return SaysGuest(close, "christmas");
        }

        // there is no star
        yield return Hers("christmas.star", "sad", "side", "chest");
        yield return Wait(700);
        yield return Hers("christmas.idea", "big", "ah", "raised");
        Hush();
        _her.Depth = TreeFoot + 0.5f;
        // up there nothing fits over her: her words come out beside her
        (_her.High, _her.Lips, _her.Lean, _high) = (0f, new Vector2(-30f, 12f), -44f, 0f);
        Fly(TreeX, TreeFoot - 116f, 2100);
        Raise(16f, 2100);
        yield return Lands();
        _look.HasBoots = false;
        _look.Wear("happy", "smile", "raised");
        _starAt = Age;
        SkyBell(12);
        LiveSound.Once("yoba", 0.7f);
        Burst(Spot(TreeX, TreeFoot - 132f), CloudBit.Sparkle, 16, 40f, new Color(255, 236, 160), 1500);
        Cheer(isLoud: false);
        yield return Wait(1100);
        yield return Hers("christmas.cloud", "sly", "smile", "raised");

        // a present
        List<Thing> boxes = Boxes.Select((piece, i) => PutBit(piece, 190f + i * 42f, 162f - i % 2 * 2f, isHidden: true)).ToList();
        foreach (Thing box in boxes)
        {
            box.Depth = 172f;
            Show(box, "dwop");
            yield return Wait(170);
        }
        yield return Hers("christmas.pick", "big", "smile", "raised");
        yield return Touch(boxes.ToArray());
        Hush();
        int which = Math.Max(0, boxes.IndexOf(Touched ?? boxes[0]));
        Chosen = ItemRegistry.Create(which switch { 0 => "(F)1733", 1 => "(F)1440", _ => "(F)1760" });
        LiveSound.Once("openBox", 0.9f);
        boxes[which].Piece = Opened[which];
        boxes[which].PopAt = Age;
        Burst(Spot(boxes[which].X, boxes[which].Foot - 30f), CloudBit.Star, 10, 26f, new Color(255, 226, 130), 1200);
        Thing gift = Put(Chosen, boxes[which].X, boxes[which].Foot - 34f, 1.5f, isHidden: true);
        gift.Depth = 174f;
        Show(gift, "newRecipe");
        yield return Hers("christmas.wrapped", "wink", "laugh", "raised");

        // the quiet part
        Hush();
        gift.IsHidden = true;
        LookUp(30f, 3000);
        yield return Wait(2800);
        yield return Hers("christmas.best", "half", "smile", "raised", CloudMood.Love, hops: false);
        yield return Hers("christmas.here", "happy", "smile", "raised", CloudMood.Love, hops: false);
        FallsIn = Color.White;
        yield return Wait(2600);
        yield return Hers("christmas.place", "happy", "smile", "raised", CloudMood.Love, hops: false);
        yield return Wait(1200);
    }

    private static void SkyBell(int semitones) => Sky.SkyTune.Sing(semitones, 0.9f);

    /// <summary>A place on the tree that is still empty.</summary>
    private void PaintSpot(SpriteBatch b, Vector2 foot, float size)
    {
        float beat = 0.6f + 0.4f * MathF.Sin((float)Age * 0.005f + foot.X);
        CloudBits.Draw(b, CloudBit.Sparkle, foot - new Vector2(0f, 7f * Px), new Color(255, 244, 190) * beat, Px * 0.9f * size);
    }

    /// <summary>The little lights of the tree, and the great one at the top.</summary>
    private void PaintTreeLights(SpriteBatch b, Vector2 foot, float size)
    {
        if (_litAt < 0)
            return;
        for (int row = 0; row < 4; row++)
        {
            float y = TreeFoot - 138f + new[] { 36f, 62f, 88f, 116f }[row], half = new[] { 22f, 33f, 40f, 51f }[row];
            for (int i = 0; i < 4 + row; i++)
            {
                float t = (i + 0.5f) / (4 + row) * 2f - 1f, beat = 0.5f + 0.5f * MathF.Sin((float)Age * 0.0028f + i * 2.1f + row * 1.3f);
                DuoInk.Soft(b, Spot(TreeX + t * half, y + MathF.Sin(t * 3f) * 2f), 13f * Px, 13f * Px, Tones[(i + row) % Tones.Length], 0.25f + 0.40f * beat);
            }
        }
        if (_starAt < 0)
            return;
        float grown = Math.Clamp((float)(Age - _starAt) / 900f, 0f, 1f), shine = 0.9f + 0.1f * MathF.Sin((float)Age * 0.003f);
        Vector2 top = Spot(TreeX, TreeFoot - 134f);
        DuoInk.Soft(b, top, 150f * Px * grown, 130f * Px * grown, new Color(255, 226, 140), 0.42f * shine);
        for (int i = 0; i < 4; i++)
            DuoInk.Soft(b, top, 170f * Px * grown, 5f * Px, new Color(255, 240, 190), 0.30f * shine, i * MathF.PI / 4f + 0.2f);
    }
}
