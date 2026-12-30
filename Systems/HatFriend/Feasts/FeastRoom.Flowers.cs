using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend.Feasts;

/// <summary>The day when yellow flowers are given: one after another, everybody brings one, until they do not fit in two arms.</summary>
internal sealed partial class FeastRoom
{
    private static readonly string[] Yellow = { "(O)421", "(O)18", "(O)22" };
    private const float FlowersX = 178f, FlowersFoot = 156f;

    /// <summary>The flowers that are already in the arms of the player, and the ones that are on their way.</summary>
    private readonly List<Item> _bunch = new();
    private readonly List<(Item Item, Vector2 From, double At)> _coming = new();
    private float _petals;
    private double _petalsAt = -1;

    // the pet, that brings one too
    private double _petAt = -1;
    private Item? _petFlower;

    private IEnumerable<Beat> Flowers()
    {
        Go("stage_flowers_" + Game1.season.ToString().ToLowerInvariant());
        _isNight = false;
        (Falls, FallsIn) = (CloudBit.Petal, new Color(255, 214, 90));
        _you = Put(_me, FlowersX, 2, FlowersFoot);
        Things.Add(new Thing { Paint = PaintBunch, X = FlowersX, Foot = FlowersFoot + 0.1f });
        PutHer(84f, 144f, "happy", "smile");
        _lives = Bring;

        yield return Text("flowers.page");
        yield return Hers("flowers.still", "wink", "smile", "wave0");
        _look.Wear("happy", "smile", "carry");
        Give(_her, 0);
        yield return Wait(700);
        Give(_her, 1);
        yield return Wait(700);

        // from one side and from the other
        for (int i = 0; i < _guests.Count; i++)
        {
            Guest guest = _guests[i];
            bool isRight = i % 2 == 0;
            Body body = PutGuest(guest, isRight ? 352f : -32f, isRight ? 3 : 1, FlowersFoot + 4f);
            Walk(body, FlowersX + (isRight ? 36f : -36f), guest.Tie == Tie.Child ? 9 : 11);
            yield return Arrive();
            body.Facing = isRight ? 3 : 1;
            if (guest.CanTalk)
                yield return SaysGuest(guest, guest.Tie == Tie.Friend ? "flowers." + (i % 2 == 0 ? "a" : "b") : "flowers");
            Give(body, i);
            yield return Wait(620);
            // and they wait there to see their face
            // where nobody covers her
            float place = isRight ? FlowersX + 66f + i / 2 * 32f : (i / 2) switch { 0 => 38f, 1 => 14f, _ => 130f };
            body.Foot = isRight ? FlowersFoot - 14f + i / 2 * 3f : FlowersFoot - 7f;
            Walk(body, place, 11);
        }
        if (_guests.Count < 3)
        {
            // few people, but she has two boots and a lot of patience
            yield return Hers("flowers.more", "happy", "laugh", "carry");
            for (int i = 0; i < 4; i++)
            {
                Fly(i % 2 == 0 ? -40f : 84f, 144f, 620);
                yield return Lands();
                if (i % 2 == 1)
                {
                    Give(_her, i);
                    Give(_her, i + 1);
                }
            }
            yield return Hers("flowers.cow", "sly", "side", "carry");
        }
        yield return Arrive();
        foreach (Body body in _places.Values)
            body.Facing = body.X < _you.X ? 1 : 3;
        if (_pet?.Sprite?.Texture is { IsDisposed: false })
        {
            _petAt = Age;
            _petFlower = ItemRegistry.Create(Yellow[2]);
            Things.Add(new Thing { Paint = PaintPetWithFlower, X = 0f, Foot = FlowersFoot + 12f });
            yield return Wait(2700);
            _coming.Add((_petFlower, new Vector2(FlowersX - 40f, FlowersFoot - 4f), Age));
            _petFlower = null;
            yield return Wait(520);
            yield return Hers("flowers.pet", "happy", "laugh");
        }

        // the last one is the largest
        yield return Hers("flowers.last", "big", "smile", "raised");
        Fly(-70f, 120f, 900);
        yield return Lands();
        yield return Wait(500);
        LiveSound.Once("leafrustle", 0.8f);
        _look.Wear("tight", "smile", "chest");
        _petalsAt = Age;
        _high = 6f;
        Fly(84f, 138f, 1700);
        yield return Lands();
        yield return Hers("flowers.biggest", "happy", "laugh", "raised", CloudMood.Shiny);
        Cheer();
        _bunch.Add(ItemRegistry.Create(Yellow[0]));
        yield return Wait(800);
        yield return Hers("flowers.wait", "half", "smile", null, CloudMood.Love);
        Hearts(_you, 10);
        yield return Wait(600);
        yield return Hers("flowers.all", "happy", "smile", "chest", CloudMood.Love);
        yield return Hers("flowers.end", "half", "smile", null, CloudMood.Love);
        Hearts(_her, 8);
        yield return Wait(1600);
    }

    private void Give(Body from, int which)
    {
        _coming.Add((ItemRegistry.Create(Yellow[Math.Abs(which) % Yellow.Length]), new Vector2(from.X, from.Foot - (from.High ?? 40f) * 0.55f), Age));
        LiveSound.Once("dwop", 0.6f, 1200 + _bunch.Count * 60);
    }

    /// <summary>Whatever has arrived goes to the arms of the player.</summary>
    private void Bring()
    {
        for (int i = _coming.Count - 1; i >= 0; i--)
        {
            if (Age - _coming[i].At < 480)
                continue;
            _bunch.Add(_coming[i].Item);
            _coming.RemoveAt(i);
            _you.HopAt = Age;
            Burst(Spot(FlowersX, FlowersFoot - 34f), CloudBit.Sparkle, 5, 14f, new Color(255, 236, 140));
            Sky.SkyTune.Sing(new[] { -7, -5, -3, -2, 0, 2, 4, 5 }[Math.Min(7, _bunch.Count - 1)], 0.6f);
        }
        _petals = _petalsAt < 0 ? 0f : Math.Clamp((float)(Age - _petalsAt) / 500f, 0.2f, 1f);
    }

    /// <summary>An armful that grows with each flower.</summary>
    private void PaintBunch(SpriteBatch b, Vector2 foot, float size)
    {
        float hop = HopOf(_you.HopAt);
        for (int i = 0; i < _bunch.Count; i++)
        {
            // the first ones in the middle, and the rest around them
            float way = i * 2.39996f - 1.2f, far = MathF.Sqrt(i) * 5.6f, sway = MathF.Sin((float)Age * 0.0018f + i) * 0.5f;
            Vector2 at = Spot(FlowersX + MathF.Cos(way) * far * 1.25f + sway, FlowersFoot - 27f - hop + MathF.Sin(way) * far * 0.72f);
            DrawItem(b, _bunch[i], Whole(at), 1.12f * Px);
        }
        foreach ((Item item, Vector2 from, double at) in _coming)
        {
            float t = Math.Clamp((float)(Age - at) / 480f, 0f, 1f);
            Vector2 on = Vector2.Lerp(from, new Vector2(FlowersX, FlowersFoot - 28f), t) - new Vector2(0f, MathF.Sin(t * MathF.PI) * 22f);
            DrawItem(b, item, Whole(Spot(on.X, on.Y)), 1.2f * Px);
        }
    }

    private void PaintPetWithFlower(SpriteBatch b, Vector2 foot, float size)
    {
        if (_pet?.Sprite?.Texture is not { IsDisposed: false } sheet)
            return;
        int wide = _pet.Sprite.SpriteWidth, tall = _pet.Sprite.SpriteHeight;
        float t = Math.Clamp((float)(Age - _petAt) / 2500f, 0f, 1f), x = MathHelper.Lerp(-30f, FlowersX - 52f, t);
        Rectangle piece = Game1.getSourceRectForStandardTileSheet(sheet, t < 1f ? 4 + (int)(Age / 110) % 4 : PetStays, wide, tall);
        if (!sheet.Bounds.Contains(piece))
            return;
        Vector2 at = Whole(Spot(x, FlowersFoot + 12f));
        DrawShade(b, at);
        b.Draw(sheet, at, piece, Color.White, 0f, new Vector2(wide / 2f, tall), 2f * Px, SpriteEffects.None, 1f);
        if (_petFlower != null)
            DrawItem(b, _petFlower, Whole(Spot(x + 20f, FlowersFoot - 10f)), 1f * Px);
    }

    /// <summary>What she is wearing today: a flower as large as she could find, with her in the middle.</summary>
    private void PaintPetals(SpriteBatch b, Vector2 feet)
    {
        float unit = MathF.Max(2f, MathF.Round(1.5f * Px));
        b.Draw(PartyBits, Whole(feet - new Vector2(0f, HatArt.Under * unit)), Petals, Color.White, _turn + MathF.Sin((float)Age * 0.0009f) * 0.06f, new Vector2(Petals.Width / 2f, Petals.Height / 2f), Px * _petals * 0.86f, SpriteEffects.None, 1f);
    }
}
