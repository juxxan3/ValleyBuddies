using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Characters;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// Whoever came with you. They wait behind the counter with an opinion about everything that goes into the pot, run along it
/// while you cook, and are the first at the table.
/// </summary>
internal sealed partial class KitchenRoom
{
    private const int MostGuests = 4, BackRow = 117, CounterEnd = 872, TableX = 1038, Hellos = 4;
    private const double LookEveryMs = 1000, HelloMs = 650, RestMs = 5200;

    /// <summary>Behind the counter of the pantry, and at both sides of the fire.</summary>
    private static readonly int[] CounterSpots = { 128, 168, 208 }, HearthSpots = { 584, 850 };

    /// <summary>Behind the table, from its middle: the player first.</summary>
    private static readonly Point[] Seats = { new(-54, 137), new(54, 137), new(-88, 140), new(88, 140), new(-121, 146) };

    private static readonly Point PetSpot = new(898, 170);

    private enum Taste { Love, Like, Fine, Dislike, Hate }

    private sealed class Guest
    {
        internal Guest(NPC who, float x) => (Who, X, Sheet) = (who, x, WardrobeModule.DayClothes(who));

        internal NPC Who { get; }

        internal string? Sheet { get; }

        internal float X;

        /// <summary>As the game counts them: 1 right, 2 towards us, 3 left.</summary>
        internal int Facing = 2;
        internal bool IsRunning;
        internal double HopAt = -9999;
    }

    /// <summary>Who has already said hello today.</summary>
    private static readonly HashSet<string> Greeted = new();

    private readonly List<Guest> _guests = new();
    private readonly HashSet<string> _loved = new();
    private Pet? _pet;
    private CloudNote? _note;
    private int _speaker = Nothing, _hellos;
    private double _nextWord, _footstep;

    private void ComeIn()
    {
        foreach (NPC friend in LiveView.Near())
        {
            if (_guests.Count < MostGuests && friend.Sprite?.Texture != null)
                _guests.Add(new Guest(friend, _guests.Count < CounterSpots.Length ? CounterSpots[_guests.Count] : HearthSpots[0]));
        }
        _pet = Game1.player.getPet();
        FindLoved();
    }

    /// <summary>What of the bag would make somebody happy: it has a little heart in the crate.</summary>
    private void FindLoved()
    {
        _loved.Clear();
        foreach (Guest guest in _guests)
        {
            foreach ((SObject item, _) in _bag)
            {
                if (TasteOf(guest.Who, item) == Taste.Love)
                    _loved.Add(item.ItemId);
            }
        }
    }

    private static Taste TasteOf(NPC who, Item item) => who.getGiftTasteForThisItem(item) switch
    {
        NPC.gift_taste_love or NPC.gift_taste_stardroptea => Taste.Love,
        NPC.gift_taste_like => Taste.Like,
        NPC.gift_taste_dislike => Taste.Dislike,
        NPC.gift_taste_hate => Taste.Hate,
        _ => Taste.Fine,
    };

    // ------------------------------------------------------------------ where they are
    private static Vector2 SeatOf(int seat) => new(TableX + Seats[seat].X, Seats[seat].Y);

    private float GoalOf(int i) => _act switch
    {
        Act.Choosing or Act.Returning => i < CounterSpots.Length ? CounterSpots[i] : HearthSpots[0],
        Act.Boarding or Act.Cutting or Act.Cooking when i < HearthSpots.Length => HearthSpots[i],
        _ => SeatOf(i + 1).X,
    };

    /// <summary>The floor under them: a line behind the counter, and nearer to us around the table.</summary>
    private static float RowOf(float x, int seat) => MathHelper.Lerp(BackRow, Seats[seat].Y, Math.Clamp((x - CounterEnd) / 60f, 0f, 1f));

    /// <summary>Where they look when they stand still: at what your hands are doing.</summary>
    private int LookOf(int i) => _act switch
    {
        Act.Boarding or Act.Cutting => 3,
        Act.Cooking when _work?.Stop == KitchenWork.Marble => 3,
        Act.Cooking => i == 0 ? 1 : 3,
        _ => 2,
    };

    private void UpdateGuests(float past)
    {
        bool isRunning = false;
        for (int i = 0; i < _guests.Count; i++)
        {
            Guest guest = _guests[i];
            float left = GoalOf(i) - guest.X;
            guest.IsRunning = MathF.Abs(left) > 0.4f;
            if (!guest.IsRunning)
            {
                guest.Facing = LookOf(i);
                continue;
            }
            isRunning = true;
            guest.X += MathF.Sign(left) * Math.Min(MathF.Abs(left), Math.Clamp(60f + MathF.Abs(left) * 4.6f, 60f, 1100f) * past / 1000f);
            guest.Facing = left > 0f ? 1 : 3;
        }
        if (isRunning && Age > _footstep)
        {
            _footstep = Age + 105;
            HandWork.Say("woodyStep", 1400 + (int)(Age / 105 % 2) * 200, 0.16f);
        }
        if (_note?.IsGone(Now) == true)
            _note = null;

        // each of them says hello, one after another
        if (_act == Act.Choosing && Age > HelloMs && _note == null && _hellos < Math.Min(_guests.Count, CounterSpots.Length))
            Greet(_hellos++);
    }

    // ------------------------------------------------------------------ what they say
    private void Say(int i, string text, CloudMood mood)
    {
        _speaker = i;
        double lasts = CloudNote.TimeFor(text);
        // at the pantry a narrow one fits beside who is alone, and a low one over several hides the least of the shelves
        int widest = _act is not (Act.Choosing or Act.Returning) ? 84 : _guests.Count == 1 ? 63 : 116;
        _note = new CloudNote(_guests[i].Who, text, mood, Math.Min(width - 40 * Px, widest * Px), lasts, Px);
        _nextWord = Age + lasts + RestMs;
    }

    private static string Any(string key, int many) => $"{key}.{1 + Game1.random.Next(many)}";

    /// <summary>What this person says of something, if they have words of their own for it, or what anybody would.</summary>
    private string LineOf(int i, string key, int many) => I18n.Has($"{key}.{_guests[i].Who.Name}") ? $"{key}.{_guests[i].Who.Name}" : Any(key, many);

    private string NameFor(int i) => GrownChildRegistryService.ResolveFarmerAddressName(_guests[i].Who, Game1.player);

    /// <summary>The first time of the day in their own words; after that, now and then.</summary>
    private void Greet(int i)
    {
        string mark = $"{Game1.stats.DaysPlayed}|{_guests[i].Who.Name}";
        bool isFirst = !Greeted.Contains(mark);
        if (!isFirst && (i > 0 || Game1.random.Next(2) == 0))
            return;
        if (Greeted.Count > 60)
            Greeted.Clear();
        Greeted.Add(mark);
        _guests[i].HopAt = Age;
        Say(i, I18n.Get(isFirst ? LineOf(i, "kitchen.hello", Hellos) : Any("kitchen.hello", Hellos), new { name = NameFor(i) }), CloudMood.Sunny);
    }

    private static CloudMood MoodOf(Taste taste) => taste switch { Taste.Love => CloudMood.Love, Taste.Like => CloudMood.Yummy, Taste.Dislike or Taste.Hate => CloudMood.Sad, _ => CloudMood.Day };

    private Vector2 HeadOf(int i) => Spot(_guests[i].X, RowOf(_guests[i].X, i + 1) - 56f);

    /// <summary>A little of what they feel comes out over their heads.</summary>
    private void Show(int i, Taste taste)
    {
        (CloudBit bit, int count) = taste switch { Taste.Love => (CloudBit.Heart, 6), Taste.Like => (CloudBit.Note, 3), Taste.Dislike => (CloudBit.Drop, 2), Taste.Hate => (CloudBit.Drop, 5), _ => (CloudBit.Dot, 0) };
        if (count > 0)
            Burst(HeadOf(i), bit, count, 14f, null, 1000);
        if (taste is Taste.Love or Taste.Like)
            _guests[i].HopAt = Age + 70 * i;
    }

    /// <summary>What goes in first is what the dish is made of, so everybody has something to say about it.</summary>
    private void React(SObject food)
    {
        int loudest = Nothing, most = 0;
        for (int i = 0; i < Math.Min(_guests.Count, CounterSpots.Length); i++)
        {
            Taste taste = TasteOf(_guests[i].Who, food);
            Show(i, taste);
            int strength = taste switch { Taste.Love => 4, Taste.Hate => 3, Taste.Dislike => 2, _ => 1 };
            if (strength > most)
                (most, loudest) = (strength, i);
        }
        if (loudest != Nothing && (most > 1 || Morsel.IsStone(food) || Age > _nextWord - RestMs / 2))
            Judge(loudest, food);
    }

    private void Judge(int i, SObject food)
    {
        Taste taste = TasteOf(_guests[i].Who, food);
        string key = Morsel.IsStone(food) ? LineOf(i, "kitchen.taste.stone", 3) : taste switch
        {
            Taste.Love => Any("kitchen.taste.love", 3),
            Taste.Like => Any("kitchen.taste.like", 3),
            Taste.Dislike => Any("kitchen.taste.dislike", 2),
            Taste.Hate => Any("kitchen.taste.hate", 2),
            _ => Any("kitchen.taste.fine", 2),
        };
        Say(i, I18n.Get(key, new { item = food.DisplayName, name = NameFor(i) }), MoodOf(taste));
    }

    /// <summary>Somebody is asked what they would like: of what is on the board or, if it is empty, of what there is.</summary>
    private void Ask(int i)
    {
        if (i >= _guests.Count)
            return;
        _guests[i].HopAt = Age;
        if (ItemOf(_picked[0]) is { } chosen)
        {
            Show(i, TasteOf(_guests[i].Who, chosen));
            Judge(i, chosen);
            return;
        }
        SObject? wished = null;
        Taste best = Taste.Fine;
        foreach ((SObject item, _) in _bag)
        {
            if (TasteOf(_guests[i].Who, item) is var taste && taste < best)
                (best, wished) = (taste, item);
        }
        Say(i, wished == null ? I18n.Get(Any("kitchen.hungry", 2)) : I18n.Get(Any("kitchen.wish", 3), new { item = wished.DisplayName }), CloudMood.Yummy);
    }

    /// <summary>They are watching your hands.</summary>
    private void Cheer(float how)
    {
        if (_guests.Count == 0 || _act is not (Act.Cutting or Act.Cooking))
            return;
        bool isGood = how >= 0.85f;
        if (isGood)
        {
            for (int i = 0; i < _guests.Count; i++)
                _guests[i].HopAt = Age + 90 * i;
        }
        // whoever is on the same side of the kitchen
        int who = _guests.Count > 1 && Stop == KitchenWork.Hearth && Game1.random.Next(2) == 0 ? 1 : 0;
        if (Age > _nextWord - RestMs / 2 && (isGood ? Game1.random.Next(3) > 0 : how < 0.35f))
            Say(who, I18n.Get(isGood ? Any("kitchen.cheer", 4) : Any("kitchen.oops", 3), new { name = NameFor(who) }), isGood ? CloudMood.Sunny : CloudMood.Day);
    }

    // ------------------------------------------------------------------ drawing them
    /// <summary>Those who are behind the counter, with the counter over them again; or those who are around the table.</summary>
    private void DrawGuests(SpriteBatch b, bool isAtTable)
    {
        for (int i = _guests.Count - 1; i >= 0; i--)
        {
            Guest guest = _guests[i];
            if (guest.X > CounterEnd != isAtTable || !IsSeen(guest.X - 16f, 32f))
                continue;
            Vector2 feet = Whole(Spot(guest.X, RowOf(guest.X, i + 1)));
            if (isAtTable)
                DrawShade(b, feet);
            DrawNeighbor(b, guest.Who, guest.Sheet, feet - new Vector2(0f, HopOf(guest.HopAt) * Px), guest.Facing, guest.IsRunning ? (int)(Age / 85) % 4 : 0);
            if (!isAtTable)
                Cover(b, (int)guest.X);
        }
    }

    /// <summary>What is nearer to us than who passes behind it.</summary>
    private void Cover(SpriteBatch b, int x)
    {
        bool isByFire = x is > 592 and < 848;
        Again(x - 20, isByFire ? 90 : 98, 40, isByFire ? 60 : 52);
        if (x < 126)
            Again(0, 58, 108, 40);
        if (x is > 208 and < 340)
            Again(226, 55, 94, 43);

        void Again(int left, int top, int wide, int tall) => b.Draw(KitchenArt.Room, Whole(Spot(left, top)), new Rectangle(left + 80, top + 40, wide, tall), Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
    }

    /// <summary>
    /// The words, over the head of who says them and inside of the window. Who is alone at the pantry says them to a side, over
    /// the tiles: above there are the shelves, and everything on them can be chosen.
    /// </summary>
    private void DrawNote(SpriteBatch b)
    {
        if (_note == null || _speaker < 0 || _speaker >= _guests.Count)
            return;
        Vector2 head = HeadOf(_speaker);
        if (head.X < -20 * Px || head.X > width + 20 * Px)
            return;
        float halfWide = _note.Width / 2f, halfTall = _note.Height / 2f, air = 4f * Px;
        float x = Math.Clamp(head.X, halfWide + air, Math.Max(halfWide + air, width - halfWide - air)), y = Math.Max(halfTall + air, head.Y - halfTall - 8f * Px);
        // while there is work, the signs of the corner stay in sight
        if (_act is Act.Boarding or Act.Cutting or Act.Cooking && x + halfWide > BoxOf(Skip).X)
            y = Math.Max(y, BoxOf(Skip).Bottom + halfTall + 2f * Px);
        var (middle, mouth) = (new Vector2(x, y), head - new Vector2(0f, 2f * Px));
        float aside = _guests.Count == 1 ? Ease(1f - Math.Clamp(MathF.Abs(_guests[0].X - CounterSpots[0]) / 46f, 0f, 1f)) : 0f;
        if (aside > 0f)
        {
            middle = Vector2.Lerp(middle, new Vector2(head.X + 23f * Px + halfWide, Spot(0f, 80f).Y), aside);
            mouth = Vector2.Lerp(mouth, head + new Vector2(17f, 24f) * Px, aside);
        }
        _note.Draw(b, middle, mouth, Now, IsLeaving ? 0.5f : 1f);
    }
}
