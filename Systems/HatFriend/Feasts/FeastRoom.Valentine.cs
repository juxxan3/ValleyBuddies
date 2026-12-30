using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend.Feasts;

/// <summary>A dinner by candlelight: with whoever shares the life of the player, or with her, who had never had one.</summary>
internal sealed partial class FeastRoom
{
    private const float DinnerX = 190f, DinnerFoot = 160f;
    private static readonly string[] Dishes = { "(O)727", "(O)224", "(O)242", "(O)218", "(O)233", "(O)234", "(O)222", "(O)200", "(O)604", "(O)213", "(O)206", "(O)239" };

    private readonly List<Thing> _table = new();
    private Body _date = null!;
    private double _heartAt;

    private void LayTheTable()
    {
        Thing cloth = PutBit(Table, DinnerX, DinnerFoot);
        cloth.Depth = DinnerFoot;
        var candle = new Thing { Paint = PaintDinnerCandle, X = DinnerX, Foot = DinnerFoot - 36f, Depth = DinnerFoot + 0.2f, Wide = 8f, Tall = 20f };
        Things.Add(candle);
        _table.AddRange(new[] { cloth, candle });
    }

    private void PaintDinnerCandle(SpriteBatch b, Vector2 foot, float size)
    {
        float x = DinnerX - 1f, y = DinnerFoot - 36f, lick = MathF.Sin((float)Age * 0.011f);
        DuoInk.Soft(b, Spot(x + 1f, y - 16f), 110f * Px, 90f * Px, new Color(255, 190, 110), 0.34f + 0.03f * lick);
        Fill(b, x - 4f, y - 2f, 10f, 2f, new Color(214, 170, 76));
        Fill(b, x - 2f, y - 4f, 6f, 2f, new Color(250, 214, 120));
        Fill(b, x - 1f, y - 14f, 4f, 10f, new Color(120, 84, 96));
        Fill(b, x, y - 14f, 2f, 10f, new Color(255, 246, 228));
        Fill(b, x + 1f, y - 14f, 1f, 10f, new Color(232, 212, 202));
        Fill(b, x, y - 19f, 2f, 4f, new Color(255, 166, 64));
        Fill(b, x + (lick > 0f ? 1f : 0f), y - 21f, 1f, 3f, new Color(255, 214, 104));
        Fill(b, x, y - 17f, 1f, 2f, new Color(255, 250, 216));
    }

    /// <summary>Three dishes to choose from, and one of them is on the table a moment later.</summary>
    private IEnumerable<Beat> Order(NPC? forWhom)
    {
        Random dice = Utility.CreateDaySaveRandom(_year, 214);
        List<Item> all = Dishes.OrderBy(_ => dice.Next()).Select(static id => ItemRegistry.Create(id)).ToList(), three = new();
        if (forWhom != null)
            three.Add(all.OrderBy(item => LifeScene.RankOf(forWhom, item)).First());
        three.AddRange(all.Where(item => !three.Contains(item)).Take(3 - three.Count).ToList());
        three = three.OrderBy(_ => dice.Next()).ToList();
        yield return Ask(three.Select(static item => new Card(item.DisplayName, item)).ToArray());
        Hush();
        Item dish = three[Math.Clamp(Answer, 0, 2)];
        Tokens["dish"] = dish.DisplayName;
        for (int side = -1; side <= 1; side += 2)
        {
            Thing plate = Put(dish, DinnerX + side * 20f, DinnerFoot - 30f, 1.1f, isHidden: true);
            plate.Depth = DinnerFoot + 0.1f;
            _table.Add(plate);
            Show(plate, side < 0 ? "dwop" : null);
        }
        _dish = dish;
    }

    private Item? _dish;

    private void ClearTheTable()
    {
        foreach (Thing thing in _table)
            Things.Remove(thing);
        _table.Clear();
        _you.IsDancing = _date.IsDancing = true;
        _lives = Waltz;
        _heartAt = Age;
        StartSong(Games.DanceGame.WaltzCue);
    }

    /// <summary>One around the other, and both around the yard.</summary>
    private void Waltz()
    {
        float way = (float)Age * 0.0013f, round = (float)Age * 0.00042f;
        var middle = new Vector2(190f + MathF.Cos(round) * 34f, 150f + MathF.Sin(round) * 7f);
        void Place(Body who, float at)
        {
            (who.X, who.Foot) = (middle.X + MathF.Cos(at) * 19f, middle.Y + MathF.Sin(at) * 5f);
            who.Facing = MathF.Abs(MathF.Cos(at)) > 0.6f ? MathF.Cos(at) > 0f ? 3 : 1 : MathF.Sin(at) > 0f ? 0 : 2;
        }
        Place(_you, way);
        Place(_date, way + MathF.PI);
        if (ReferenceEquals(_date, _her))
        {
            _turn = MathF.Sin((float)Age * 0.0033f) * 0.2f;
            _look.Eyes = _her.X > _you.X ? "left" : "right";
        }
        if (Age - _heartAt < 1100 || !IsSilent)
            return;
        _heartAt = Age;
        Burst(Spot(middle.X, middle.Y - 58f), _isWithHer ? CloudBit.NotePairBright : CloudBit.HeartSmall, 3, 14f, _isWithHer ? Tones[(int)(Age / 1100) % Tones.Length] : null, 1700);
    }

    private void StopDancing()
    {
        _lives = null;
        _turn = 0f;
        _you.IsDancing = _date.IsDancing = false;
        StartSong(Song);
    }

    // ------------------------------------------------------------------ with whoever they love
    private IEnumerable<Beat> DinnerForTwo()
    {
        AtTheYard();
        _litAt = 0;
        _hasBow = true;
        Guest mate = _guests.First(static guest => guest.Tie == Tie.Partner);
        Tokens["mate"] = mate.Name;
        LayTheTable();
        _you = Put(_me, 138f, 1, 156f);
        _date = PutGuest(mate, 242f, 3, 156f);
        PutHer(66f, 146f, "closed", "smile");

        yield return Text("valentine.page");
        yield return Hers("valentine.waitress", "serious", "smile", "chest");
        yield return Hers("valentine.menu", "open", "smile", "carry");
        foreach (Beat beat in Order(mate.Who))
            yield return beat;
        Fly(112f, 140f, 700);
        yield return Lands();
        yield return Hers("valentine.serve", "happy", "smile", "carry");
        Fly(66f, 146f, 800);
        yield return Lands();
        _look.Wear("closed", "smile");
        int rank = mate.Who == null || _dish == null ? 1 : LifeScene.RankOf(mate.Who, _dish);
        yield return Say(_date, rank == 0 ? "valentine.dish.love" : rank == 1 ? "valentine.dish.like" : "valentine.dish.fine", CloudMood.Yummy);
        yield return SaysGuest(mate, "valentine", CloudMood.Love);
        Hearts(_date);
        yield return Wait(900);
        yield return Hers("valentine.sorry", "wink", "side", "wave0");
        yield return Dim(ClearTheTable);
        _look.Wear("open", "smile", "cover");
        yield return Wait(2600);
        yield return Hers("valentine.peek", "closed", "smile", "cover");
        Hush();
        yield return Wait(2600);
        yield return Hers("valentine.little", "right", "side", hops: false);
        Hush();
        _look.Wear("right", "smile");
        yield return Wait(5200);
        StopDancing();
        Face(_you, _date);
        Hearts(_you, 6);
        Hearts(_date, 6);
        yield return Wait(900);

        LookUp();
        FireHeart(900, SkyX, 36f, 4f);
        Fire(1700, 172f, 34f, FireShow.Kind.Ball, 5, 20f);
        Fire(2300, 296f, 34f, FireShow.Kind.Ball, 0, 20f);
        yield return Wait(3600);
        yield return Hers("valentine.end", "happy", "smile", null, CloudMood.Love);
        FireHeart(0, 192f, 34f, 2.5f);
        FireHeart(500, 274f, 34f, 2.5f);
        yield return Wait(3600);
    }

    // ------------------------------------------------------------------ with her
    private IEnumerable<Beat> DinnerWithHer()
    {
        AtTheYard();
        _litAt = 0;
        _hasBow = true;
        LayTheTable();
        _you = Put(_me, 138f, 1, 156f);
        _date = PutHer(244f, 156f, "happy", "smile");
        if (_pet?.Sprite?.Texture is { IsDisposed: false })
            Things.Add(new Thing { Paint = PaintPet, X = 92f, Foot = 164f, Wide = 32f, Tall = 32f });

        yield return Text("valentine.her.page");
        yield return Hers("valentine.her.first", "tight", "wavy", "chest");
        yield return Hers("valentine.her.menu", "open", "smile");
        foreach (Beat beat in Order(null))
            yield return beat;
        yield return Hers("valentine.her.dish", "happy", "laugh", null, CloudMood.Yummy);
        yield return Hers("valentine.her.secret", "left", "side", "chest");
        yield return Hers("valentine.her.not", "open", "smile");
        yield return Hers("valentine.her.you", "happy", "smile", "chest", CloudMood.Love);
        Hearts(_her, 6);
        yield return Wait(800);
        yield return Hers("valentine.her.dance", "big", "laugh", "raised");
        yield return Dim(ClearTheTable);
        _look.Wear("happy", "laugh");
        yield return Wait(5000);
        yield return Hers("valentine.her.step", "happy", "laugh");
        Hush();
        yield return Wait(5200);
        StopDancing();
        yield return Wait(300);

        LookUp();
        FireHeart(900, SkyX, 36f, 4f);
        yield return Wait(3000);
        yield return Hers("valentine.her.heart", "up", "smile", "raised", CloudMood.Shiny);
        yield return Hers("valentine.her.end", "happy", "smile", "chest", CloudMood.Love);
        FireHeart(0, 192f, 34f, 2.5f);
        FireCloud(500, 270f, 34f, 3f);
        yield return Wait(3800);
    }
}
