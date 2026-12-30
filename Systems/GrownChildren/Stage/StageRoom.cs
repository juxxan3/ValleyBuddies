using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Stage;

/// <summary>
/// A painted place with people in it whose story is written in order, one thing after another: somebody walks in, somebody says
/// something, there is something to choose or something to touch.
/// </summary>
internal abstract class StageRoom : FamilyRoom
{
    private const int FirstCard = 10, FirstThing = 30;
    protected const float Ground = 131f;

    // ------------------------------------------------------------------ who and what there is
    /// <summary>Somebody on the stage: a neighbour, the player, or a little one.</summary>
    protected sealed class Body
    {
        internal NPC? Who;
        internal Farmer? Me;
        internal Little? Small;
        internal float X, Foot = Ground, Strength = 1f;
        internal int Facing = 2;
        internal bool IsCarrying, IsDancing;
        internal double HopAt = -10000;
        internal float From, To;
        internal double GoesAt = -1, GoesFor;

        /// <summary>What it covers, when that is not decided by where it stands.</summary>
        internal float? Depth;

        /// <summary>For whoever is not drawn like the others: how, by the middle of their feet, how high their mouth is and whose voice they have.</summary>
        internal Action<SpriteBatch, Vector2, Body>? Paint;
        internal float? High;
        internal NPC? Voice;

        /// <summary>For whoever has no room over their head: where their words come from, by the usual place, and how far aside they go.</summary>
        internal Vector2 Lips;
        internal float? Lean;

        internal bool IsWalking => GoesAt >= 0;

        /// <summary>How large they are drawn, where 1 is the usual.</summary>
        internal float Grown = 1f;

        internal Vector2 Mouth => new Vector2(X, Foot - (High ?? (Small == null ? 61f : Small.IsBaby ? 34f : 42f) * Grown)) + Lips;
    }

    /// <summary>Something on the stage. What it stands on is its <see cref="Foot"/>, and that decides what it covers.</summary>
    protected sealed class Thing
    {
        internal Texture2D? Sheet;
        internal Rectangle Piece;
        internal Item? Item;

        /// <summary>For what is not a picture: how it is drawn, by the middle of its foot.</summary>
        internal Action<SpriteBatch, Vector2, float>? Paint;
        internal float X, Foot = Ground, Size = 1f, Wide = 16f, Tall = 16f;
        internal bool IsHidden, IsLit;
        internal double PopAt = -10000;
        internal float? Depth;
    }

    /// <summary>One of the answers.</summary>
    protected sealed record Card(string Words, Item? Item = null, string? Drawing = null);

    // ------------------------------------------------------------------ what happens
    private enum Kind { Page, Words, Wait, Cards, Things, Dark }

    protected sealed class Beat
    {
        internal int What;
        internal double Lasts;
        internal Card[] Cards = Array.Empty<Card>();
        internal Thing[] Things = Array.Empty<Thing>();
        internal Action? Then;
        internal bool IsOver;

        /// <summary>For what is over by itself, and for what can be touched again and again while the time lasts.</summary>
        internal Func<bool>? IsReady;
        internal Action<Thing>? Each;
    }

    private IEnumerator<Beat>? _tale;
    private Beat? _now;
    private bool _isToldToTheEnd;
    private CloudText[] _labels = Array.Empty<CloudText>();
    private Texture2D? _painting;
    private double _darkAt = -1;

    protected readonly List<Body> People = new();
    protected readonly List<Thing> Things = new();
    protected Dictionary<string, object> Tokens = new(StringComparer.Ordinal);

    /// <summary>Which card was picked last, and which thing was touched last.</summary>
    protected int Answer { get; private set; } = -1;
    protected Thing? Touched { get; private set; }

    /// <summary>What colour the air has: nothing by day, blue at night.</summary>
    protected Color Air = Color.Transparent;

    /// <summary>What falls or floats outdoors.</summary>
    protected CloudBit? Falls;
    protected Color FallsIn = Color.White;

    /// <summary>How many squares the whole place has come down, because everybody is looking up.</summary>
    protected float Lift;

    protected abstract IEnumerable<Beat> Tale();

    /// <summary>Once the whole story has been seen.</summary>
    protected abstract void Told();

    /// <summary>What is seen through the holes of the painting.</summary>
    protected virtual void Beyond(SpriteBatch b)
    {
    }

    protected void Open()
    {
        Arrange();
        _tale = Tale().GetEnumerator();
        Advance();
    }

    protected override void Finish()
    {
        if (_isToldToTheEnd)
            Told();
    }

    // ------------------------------------------------------------------ to write a story
    /// <summary>Another place. The painting is one of those in assets/evening.</summary>
    protected void Go(string? painting)
    {
        _painting = painting == null ? null : WardrobeModule.Art($"assets/evening/{painting}.png");
        People.Clear();
        Things.Clear();
        (Air, Falls) = (Color.Transparent, null);
    }

    protected Body Put(NPC who, float x, int facing = 2, float foot = Ground)
    {
        var body = new Body { Who = who, X = x, Facing = facing, Foot = foot, Grown = Doll / 2f };
        People.Add(body);
        return body;
    }

    protected Body Put(Farmer who, float x, int facing = 2, float foot = Ground)
    {
        var body = new Body { Me = who, X = x, Facing = facing, Foot = foot, Grown = Doll / 2f };
        People.Add(body);
        return body;
    }

    protected Body Put(Little who, float x, int facing = 2, float foot = Ground)
    {
        var body = new Body { Small = who, X = x, Facing = facing, Foot = foot, Grown = Doll / 2f };
        People.Add(body);
        return body;
    }

    /// <summary>Somebody who is drawn in their own way.</summary>
    protected Body Put(Action<SpriteBatch, Vector2, Body> paint, NPC? voice, float x, float foot, float high)
    {
        var body = new Body { Paint = paint, Voice = voice, X = x, Foot = foot, High = high };
        People.Add(body);
        return body;
    }

    protected Thing Put(string sheet, Rectangle piece, float x, float foot, bool isHidden = false)
    {
        var thing = new Thing { Sheet = WardrobeModule.Art($"assets/evening/{sheet}.png"), Piece = piece, X = x, Foot = foot, Wide = piece.Width, Tall = piece.Height, IsHidden = isHidden };
        Things.Add(thing);
        return thing;
    }

    protected Thing Put(Item item, float x, float foot, float size = 1f, bool isHidden = false)
    {
        var thing = new Thing { Item = item, X = x, Foot = foot, Size = size, Wide = 16f * size, Tall = 16f * size, IsHidden = isHidden };
        Things.Add(thing);
        return thing;
    }

    protected Thing Put(Action<SpriteBatch, Vector2, float> paint, float x, float foot, float wide, float tall, bool isHidden = false)
    {
        var thing = new Thing { Paint = paint, X = x, Foot = foot, Wide = wide, Tall = tall, IsHidden = isHidden };
        Things.Add(thing);
        return thing;
    }

    /// <summary>It comes up with a little jump.</summary>
    protected void Show(Thing thing, string? cue = "dwop")
    {
        (thing.IsHidden, thing.PopAt) = (false, Age);
        if (cue != null)
            Game1.playSound(cue);
    }

    protected void Walk(Body who, float x, double msPerSquare = 13)
    {
        (who.From, who.To, who.GoesAt, who.GoesFor) = (who.X, x, Age, Math.Max(1, Math.Abs(x - who.X) * msPerSquare));
        if (Math.Abs(x - who.X) > 1f)
            who.Facing = x > who.X ? 1 : 3;
    }

    protected void Hop(Body who, string? cue = "dwop")
    {
        who.HopAt = Age;
        if (cue != null)
            Game1.playSound(cue);
    }

    /// <summary>Both turn to look at each other.</summary>
    protected static void Face(Body one, Body other) => (one.Facing, other.Facing) = one.X < other.X ? (1, 3) : (3, 1);

    protected static void Bell()
    {
        Game1.playSound(Sky.SkyTune.StarCue);
        Game1.playSound("yoba");
    }

    protected void Hearts(Body who, int many = 8) => Burst(Spot(who.X, who.Foot - 40f + Lift), CloudBit.Heart, many, 30f);

    /// <summary>A page to read.</summary>
    protected Beat Text(string key)
    {
        Read(key, Tokens);
        return new Beat { What = (int)Kind.Page };
    }

    /// <summary>Somebody says something, and it stays there until the player goes on.</summary>
    protected Beat Say(Body who, string key, CloudMood mood = CloudMood.Day, bool hops = true)
    {
        Turn();
        if (hops)
            who.HopAt = Age;
        Speak(who.Who ?? who.Voice, key, mood, who.Mouth + new Vector2(0f, Lift), who.Lean ?? (who.X < 90f ? 26f : who.X > 230f ? -26f : 0f), Tokens);
        _speaker = who;
        if (who.Who == null && who.Voice == null)
            Game1.playSound(who.Small == null ? "dwop" : "dwoop");
        return new Beat { What = (int)Kind.Words };
    }

    private Body? _speaker;

    /// <summary>The words go wherever the one who says them is now.</summary>
    protected void FollowSpeaker()
    {
        if (_speaker != null)
            MoveWords(_speaker.Mouth + new Vector2(0f, Lift));
    }

    protected Beat Wait(double ms)
    {
        Turn(keepsWords: true);
        return new Beat { What = (int)Kind.Wait, Lasts = ms };
    }

    /// <summary>Until something is over by itself.</summary>
    protected Beat Until(Func<bool> isReady)
    {
        Turn(keepsWords: true);
        return new Beat { What = (int)Kind.Wait, Lasts = double.MaxValue, IsReady = isReady };
    }

    /// <summary>While this lasts these can be touched as many times as one likes.</summary>
    protected Beat Meanwhile(double ms, Action<Thing> each, params Thing[] things)
    {
        Turn(keepsWords: true);
        Touched = null;
        foreach (Thing thing in things)
            thing.IsLit = true;
        return new Beat { What = (int)Kind.Things, Lasts = ms, Things = things, Each = each };
    }

    /// <summary>Until nobody is walking.</summary>
    protected Beat Arrive() => Wait(People.Where(static who => who.IsWalking).Select(who => who.GoesFor - (Age - who.GoesAt)).DefaultIfEmpty(0).Max() + 60);

    protected Beat Ask(params Card[] cards)
    {
        Turn(keepsWords: true);
        Answer = -1;
        int wide = CardWide(cards.Length) - 10;
        _labels = cards.Select(card => Words(card.Words, wide)).ToArray();
        return new Beat { What = (int)Kind.Cards, Cards = cards };
    }

    /// <summary>One of these has to be touched.</summary>
    protected Beat Touch(params Thing[] things)
    {
        Turn(keepsWords: true);
        Touched = null;
        foreach (Thing thing in things)
            thing.IsLit = true;
        return new Beat { What = (int)Kind.Things, Things = things };
    }

    /// <summary>It gets dark, something changes, and there is light again.</summary>
    protected Beat Dim(Action then)
    {
        Turn();
        _darkAt = Age;
        return new Beat { What = (int)Kind.Dark, Lasts = 900, Then = then };
    }

    // ------------------------------------------------------------------ as it goes on
    private void Advance()
    {
        Beat? before = _now;
        _now = null;
        if (before != null)
        {
            foreach (Thing thing in before.Things)
                thing.IsLit = false;
        }
        if (_tale!.MoveNext())
        {
            _now = _tale.Current;
            Connect();
            return;
        }
        _isToldToTheEnd = true;
        LeaveOnce();
    }

    /// <summary>The thing under the hand, of those that can be touched.</summary>
    protected Thing? Pointed => _now != null && Over >= FirstThing && Over - FirstThing < _now.Things.Length ? _now.Things[Over - FirstThing] : null;

    private Kind Doing => _now == null ? Kind.Wait : (Kind)_now.What;

    protected override void Tell(List<int> things)
    {
        if (_now == null)
            return;
        things.AddRange(Enumerable.Range(FirstCard, _now.Cards.Length));
        things.AddRange(Enumerable.Range(FirstThing, _now.Things.Length));
    }

    private static int CardWide(int many) => (292 - 5 * (many - 1)) / Math.Max(1, many);

    protected override Rectangle BoxOf(int id)
    {
        if (_now == null)
            return Rectangle.Empty;
        if (id >= FirstThing && id - FirstThing < _now.Things.Length)
        {
            Thing thing = _now.Things[id - FirstThing];
            float wide = Math.Max(20f, thing.Wide * thing.Size), tall = Math.Max(20f, thing.Tall * thing.Size);
            return Box((int)(thing.X - wide / 2f) - 2, (int)(thing.Foot + Lift - tall) - 2, (int)wide + 4, (int)tall + 4);
        }
        int which = id - FirstCard, many = _now.Cards.Length;
        if (which < 0 || which >= many)
            return Rectangle.Empty;
        int side = CardWide(many), high = CardTall;
        return Box(14 + which * (side + 5), 176 - high, side, high);
    }

    private int CardTall
    {
        get
        {
            int words = _labels.Length == 0 ? 8 : (int)Math.Ceiling(_labels.Max(static label => label.Height) / (float)Px);
            return words + 14 + (_now!.Cards.Any(static card => card.Item != null) ? 20 : _now.Cards.Any(static card => card.Drawing != null) ? 25 : 0);
        }
    }

    protected override int Behind(int x, int y) => Doing is Kind.Cards or Kind.Things ? Nothing : Page;

    protected override int Natural => Doing switch { Kind.Cards => FirstCard, Kind.Things => FirstThing, _ => Page };

    protected override void Do(int id)
    {
        if (_now is not { IsOver: false } now)
            return;
        if (id >= FirstThing && id - FirstThing < now.Things.Length)
        {
            Touched = now.Things[id - FirstThing];
            if (now.Each is { } each)
                each(Touched);
            else
                now.IsOver = true;
            return;
        }
        if (id >= FirstCard && id - FirstCard < now.Cards.Length)
        {
            Answer = id - FirstCard;
            Game1.playSound("smallSelect");
            now.IsOver = true;
            return;
        }
        switch (Doing)
        {
            case Kind.Page:
                now.IsOver = !Hurry();
                break;
            case Kind.Words when IsTalking && Since > 250:
                HurryWords();
                break;
            case Kind.Words when Since > 500:
                now.IsOver = true;
                break;
        }
    }

    public override void update(GameTime time)
    {
        base.update(time);
        foreach (Body who in People)
        {
            if (!who.IsWalking)
                continue;
            float t = (float)Math.Clamp((Age - who.GoesAt) / who.GoesFor, 0, 1);
            who.X = MathHelper.Lerp(who.From, who.To, t);
            if (t >= 1f)
                who.GoesAt = -1;
        }
        if (IsLeaving || IsDone || _now is not { } now)
            return;
        if (now.Then is { } then && Since > now.Lasts / 2)
        {
            now.Then = null;
            then();
        }
        if (now.IsOver || now.IsReady?.Invoke() == true || (now.What is (int)Kind.Wait or (int)Kind.Dark || now.Each != null) && Since > now.Lasts)
            Advance();
    }

    // ------------------------------------------------------------------ how it is drawn
    public override void draw(SpriteBatch b)
    {
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Dark);
        int top = Top;
        Top += (int)MathF.Round(Lift * Px);
        Beyond(b);
        if (_painting != null)
            b.Draw(_painting, Spot(-80f, -40f), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        // whatever stands further away goes first
        foreach (object each in People.Select(static who => (Foot: who.Depth ?? who.Foot, Each: (object)who)).Concat(Things.Where(static thing => !thing.IsHidden).Select(static thing => (Foot: thing.Depth ?? thing.Foot, Each: (object)thing))).OrderBy(static pair => pair.Foot).Select(static pair => pair.Each).ToList())
        {
            if (each is Body body)
                DrawBody(b, body);
            else
                DrawThing(b, (Thing)each);
        }
        if (Air.A > 0)
            Fill(b, -80f, -40f - Lift, 480f, 260f, Air);
        InFront(b);
        Top = top;
        DrawFalling(b);
        if (Doing == Kind.Cards)
            DrawCards(b);
        else
            DrawPage(b, hasMore: true);
        DrawNotes(b);
        if (Doing == Kind.Words && !IsTalking && Since > 600)
            DrawMore(b);
        DrawSparks(b);
        if (_darkAt >= 0 && Age - _darkAt is var dark and < 900)
            Fill(b, -80f, -40f, 480f, 260f, Color.Black * Math.Clamp(1.5f * MathF.Sin((float)(dark / 900) * MathF.PI), 0f, 1f));
        DrawDark(b);
        if (!IsDone)
            drawMouse(b, false, Over >= FirstCard && Over != Page ? DevicePieces.GrabCursor : -1);
    }

    /// <summary>Whatever is in front of everybody.</summary>
    protected virtual void InFront(SpriteBatch b)
    {
    }

    private void DrawBody(SpriteBatch b, Body who)
    {
        Vector2 feet = Whole(Spot(who.X, who.Foot + 1f));
        DrawShade(b, feet);
        int step = who.IsWalking || who.IsDancing ? (int)(Age / 150) % 4 : 0;
        Vector2 at = Whole(feet - new Vector2(0f, HopOf(who.HopAt) * Px));
        if (who.Paint != null)
            who.Paint(b, at, who);
        else if (who.Small != null)
            who.Small.Draw(b, at, who.Facing, step, Doll * Px, who.Strength, (float)Age, who.IsCarrying);
        else if (who.Me != null)
            DrawFarmer(b, who.Me, at, who.Facing, step, Matrix.Identity, who.IsCarrying);
        else if (who.Who != null)
            DrawNeighbor(b, who.Who, null, at, who.Facing, step, who.Strength);
        Adorn(b, who, at, step);
    }

    /// <summary>Whatever somebody wears over their own drawing.</summary>
    protected virtual void Adorn(SpriteBatch b, Body who, Vector2 feet, int step)
    {
    }

    private void DrawThing(SpriteBatch b, Thing thing)
    {
        float up = thing.PopAt > -5000 ? Pop((Age - thing.PopAt) / 300) : 1f;
        if (up <= 0f)
            return;
        Vector2 foot = Spot(thing.X, thing.Foot);
        if (thing.IsLit)
        {
            float beat = 0.5f + 0.5f * MathF.Sin((float)Age * 0.006f);
            DuoInk.Soft(b, foot - new Vector2(0f, thing.Tall * thing.Size * Px / 2f), (thing.Wide * thing.Size + 34f) * Px, (thing.Tall * thing.Size + 30f) * Px, new Color(255, 236, 160), 0.45f + 0.35f * beat);
        }
        int id = _now == null ? -1 : FirstThing + Array.IndexOf(_now.Things, thing);
        float size = thing.Size * up * (1f + 0.07f * SwellOf(id));
        if (thing.Paint != null)
            thing.Paint(b, foot, size);
        else if (thing.Item != null)
            DrawItem(b, thing.Item, Whole(foot - new Vector2(0f, 8f * thing.Size * Px)), size * Px);
        else if (thing.Sheet != null)
            b.Draw(thing.Sheet, Whole(foot), thing.Piece, Color.White, 0f, new Vector2(thing.Piece.Width / 2f, thing.Piece.Height), size * Px, SpriteEffects.None, 1f);
    }

    private void DrawCards(SpriteBatch b)
    {
        Card[] cards = _now!.Cards;
        for (int i = 0; i < cards.Length && i < _labels.Length; i++)
        {
            float up = Pop((Since - 60 - i * 70) / 320);
            if (up <= 0f)
                continue;
            Rectangle box = BoxOf(FirstCard + i);
            box.Y += (int)((1f - up) * 60f * Px - SwellOf(FirstCard + i) * 3f * Px);
            PaperSign.DrawCard(b, Px, box);
            float below = box.Center.Y;
            if (cards[i].Item is { } item)
            {
                DrawItem(b, item, Whole(new Vector2(box.Center.X, box.Y + 14f * Px)), 1.25f * Px);
                below = box.Bottom - 7f * Px - _labels[i].Height / 2f;
            }
            else if (cards[i].Drawing is { } drawing)
            {
                Childhood.Crayons.Draw(b, drawing, new Vector2(box.Center.X, box.Y + 16f * Px), Px);
                below = box.Bottom - 6f * Px - _labels[i].Height / 2f;
            }
            _labels[i].Draw(b, new Vector2(box.Center.X, below), PaperSign.Ink);
        }
    }

    /// <summary>A little arrow that nods: a click goes on.</summary>
    private void DrawMore(SpriteBatch b)
    {
        float nod = MathF.Round(MathF.Abs(MathF.Sin((float)Age * 0.004f)) * 2f);
        for (int i = 0; i < 5; i++)
        {
            Fill(b, 303f + i + nod, 164f + i, 1f, 11f - 2f * i, new Color(60, 26, 34));
            if (i < 4)
                Fill(b, 304f + i + nod, 166f + i, 1f, 7f - 2f * i, PaperSign.Pale);
        }
    }

    private void DrawFalling(SpriteBatch b)
    {
        if (Falls is not { } bit)
            return;
        for (int i = 0; i < 26; i++)
        {
            float speed = 9f + Hash(i, 3) % 9, sway = 6f * MathF.Sin((float)Age * 0.0011f + i);
            float y = ((float)Age * 0.001f * speed + Hash(i, 5) % 220) % 220f - 30f, x = Hash(i, 7) % 440 - 60 + sway;
            CloudBits.Draw(b, bit, Spot(x, y), FallsIn * 0.85f, Px);
        }
    }
}
