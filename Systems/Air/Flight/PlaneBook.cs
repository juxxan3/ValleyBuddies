using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Ground;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Flight;

/// <summary>
/// The catalog of the planes: each one flies there over the clouds with the two of them inside, painted as one likes. It can be
/// turned around with the mouse, and here one buys it, paints it and chooses which one waits on the strip.
/// </summary>
internal sealed class PlaneBook : SkyRoom
{
    private const int Get = 1, Back = 2, Shop = 3, Plane0 = 10, Main0 = 200, Trim0 = 300;

    /// <summary>The cloud with everything that is told, in dots of the signs.</summary>
    private const int BoardWide = 116, BoardTall = 134;

    private readonly Farmer _me;
    private readonly Strip? _from;
    private readonly Crew _crew;
    private readonly Heavens _heavens;
    private readonly Paint[] _paints = new Paint[Fleet.All.Length];
    private readonly bool[] _mine = new bool[Fleet.All.Length];

    private int _at;
    private string _used = string.Empty;
    private Vector3 _where;
    private float _clock, _turn = 2.3f, _push, _come, _party = -1f, _leanOf;
    private double _shown;
    private bool _isTurning;
    private int _grip;
    private Point _corner;
    private float _open;

    /// <param name="from">The strip where one goes back to the chart; nothing when it is read in the hangar.</param>
    /// <param name="plane">The page where it opens; the one of the plane that is used, if none is asked for.</param>
    internal static void Open(Strip? from, bool isClosed = false, string? plane = null)
    {
        if (Game1.activeClickableMenu != null && !isClosed || Game1.eventUp)
            return;
        Game1.activeClickableMenu = new PlaneBook(from, isClosed, plane);
    }

    private PlaneBook(Strip? from, bool isClosed, string? page) : base(null, CloudMood.Sunny, isClosed)
    {
        (_me, _from) = (Game1.player, from);
        _crew = new Crew(_me, FlightHost.MateOf(_me));
        _heavens = new Heavens(SkyMood.Gold, (int)Game1.season);
        Count();
        for (int k = 0; k < Fleet.All.Length; k++)
        {
            if (Fleet.All[k].Id == (page ?? _used))
                _at = k;
        }
        Arrange();
    }

    /// <summary>What there is in the hangar.</summary>
    private void Count()
    {
        IReadOnlyList<(Plane Plane, Paint Paint)> owned = Fleet.OwnedBy(_me);
        for (int k = 0; k < Fleet.All.Length; k++)
        {
            _mine[k] = false;
            _paints[k] = _paints[k] == default ? Fleet.All[k].Fresh : _paints[k];
            foreach ((Plane plane, Paint paint) in owned)
            {
                if (plane.Id == Fleet.All[k].Id)
                    (_mine[k], _paints[k]) = (true, paint);
            }
        }
        _used = Fleet.Current(_me)?.Plane.Id ?? string.Empty;
    }

    private Plane Shown => Fleet.All[_at];

    // ------------------------------------------------------------------ where everything is
    protected override void Arrange()
    {
        base.Arrange();
        _corner = new Point(width - (BoardWide + 9) * Unit, Math.Max(LeastOver, (height - (BoardTall + 14) * Unit) / 2 + 5 * Unit));
        Connect();
    }

    /// <summary>Until when another press really buys: nobody spends half a million by mistake.</summary>
    private double _sureUntil;

    private bool IsSure => Age < _sureUntil;

    private CloudText GetText => Fit(_mine[_at] ? I18n.Get(Shown.Id == _used ? "air.book.ready" : "air.book.use") : I18n.Get(IsSure ? "air.book.sure" : "air.book.buy", new { price = Utility.getNumberWithCommas(Shown.Price) }), (BoardWide - 24) * Unit);

    private CloudText BackText => Fit(I18n.Get("air.book.back"), 60 * Unit);

    private CloudText ShopText => Fit(I18n.Get("air.shop.open"), 60 * Unit);

    protected override void Tell(List<int> things)
    {
        if (!IsOpen)
            return;
        things.Add(Get);
        things.Add(Back);
        if (_mine[_at])
            things.Add(Shop);
        for (int k = 0; k < Fleet.All.Length; k++)
            things.Add(Plane0 + k);
        for (int k = 0; k < Fleet.Colors.Length; k++)
        {
            things.Add(Main0 + k);
            things.Add(Trim0 + k);
        }
    }

    /// <summary>The width that is left for the planes, beside the board.</summary>
    private int Room => _corner.X - 4 * Unit;

    protected override Rectangle BoxOf(int id)
    {
        switch (id)
        {
            case Get:
                Point size = ButtonSize(GetText);
                return new Rectangle(_corner.X + BoardWide * Unit / 2 - size.X / 2, _corner.Y + (BoardTall - 9) * Unit, size.X, size.Y);
            case Back:
                Point back = ButtonSize(BackText);
                return new Rectangle(6 * Unit, height - back.Y - 4 * Unit, back.X, back.Y);
            case Shop:
                Point shop = ButtonSize(ShopText);
                return new Rectangle(8 * Unit + ButtonSize(BackText).X, height - shop.Y - 4 * Unit, shop.X, shop.Y);
            case >= Plane0 and < Main0:
                int each = Math.Min(46 * Unit, (Room - 8 * Unit) / Fleet.All.Length), tall = Math.Min(each, 30 * Unit), all = each * Fleet.All.Length;
                // under them there is room for a price, over the button
                return new Rectangle((Room - all) / 2 + (id - Plane0) * each, height - ButtonSize(BackText).Y - 13 * Unit - tall, each, tall);
            default:
                int row = id >= Trim0 ? 1 : 0, k = id - (row == 0 ? Main0 : Trim0);
                float step = (BoardWide - 12f) / Fleet.Colors.Length;
                return new Rectangle((int)(_corner.X + (6f + k * step) * Unit), _corner.Y + (88 + row * 17) * Unit, (int)(step * Unit), 8 * Unit);
        }
    }

    protected override int Natural => Get;

    protected override bool IsUp(int id) => id == Plane0 + _at || id == Main0 + Array.IndexOf(Fleet.Colors, _paints[_at].Main) || id == Trim0 + Array.IndexOf(Fleet.Colors, _paints[_at].Trim);

    // ------------------------------------------------------------------ touching
    protected override void Do(int id)
    {
        if (!IsOpen)
            return;
        switch (id)
        {
            case Back:
                GoBack();
                break;
            case Shop:
                string page = Shown.Id;
                Strip? from = _from;
                Game1.playSound("bigSelect");
                StaysClosed = true;
                Leave(() => Workbench.Open(page, isClosed: true, then: () => Open(from, isClosed: true, page)));
                break;
            case Get when !_mine[_at]:
                Buy();
                break;
            case Get when Shown.Id == _used:
                GoBack();
                break;
            case Get:
                Fleet.Choose(_me, Shown.Id);
                Game1.playSound("bigSelect");
                Cheer(6);
                Count();
                break;
            case >= Plane0 and < Main0:
                if (_at == id - Plane0)
                    break;
                _at = id - Plane0;
                (_come, _shown, _sureUntil) = (0f, Age, 0);
                Hum.Once(Hum.GustCue, 0.6f, 1300, "wand");
                Connect();
                break;
            default:
                Dip(id >= Trim0, Fleet.Colors[id - (id >= Trim0 ? Trim0 : Main0)]);
                break;
        }
    }

    /// <summary>Another color for the plane, or for its details. The ones of the hangar keep it at once.</summary>
    private void Dip(bool isTrim, int dye)
    {
        Paint paint = isTrim ? _paints[_at] with { Trim = dye } : _paints[_at] with { Main = dye };
        if (paint == _paints[_at])
            return;
        _paints[_at] = paint;
        Game1.playSound("slimeHit");
        if (_mine[_at])
            Fleet.Keep(_me, Shown, paint);
    }

    private void Buy()
    {
        if (_me.Money < Shown.Price)
        {
            No(Get);
            return;
        }
        if (!IsSure)
        {
            _sureUntil = Age + 5000;
            Game1.playSound("smallSelect");
            return;
        }
        _sureUntil = 0;
        _me.Money -= Shown.Price;
        Fleet.Keep(_me, Shown, _paints[_at]);
        Fleet.Choose(_me, Shown.Id);
        Game1.playSound("purchaseClick");
        DelayedAction.playSoundAfterDelay("reward", 260);
        Cheer(18);
        Count();
        Connect();
    }

    /// <summary>The plane does a roll, and hearts come out of it.</summary>
    private void Cheer(int hearts)
    {
        _party = 0f;
        Burst(new Vector2(Room / 2f, height * 0.42f), CloudBit.Heart, hearts, 30f, lasts: 1200);
        Burst(new Vector2(Room / 2f, height * 0.42f), CloudBit.Sparkle, hearts, 44f, lasts: 1000);
    }

    protected override void GoBack()
    {
        if (_from == null)
        {
            base.GoBack();
            return;
        }
        Game1.playSound("bigDeSelect");
        StaysClosed = true;
        Leave(() => SkyChart.Open(_from, isClosed: true));
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (IsOpen && !IsLeaving && At(x, y) == Nothing && x < Room)
            (_isTurning, _grip) = (true, x);
        base.receiveLeftClick(x, y, playSound);
    }

    public override void leftClickHeld(int x, int y)
    {
        if (!_isTurning)
            return;
        _push = Math.Clamp((x - _grip) * 0.011f, -0.6f, 0.6f);
        _turn += _push;
        _grip = x;
    }

    public override void releaseLeftClick(int x, int y) => _isTurning = false;

    /// <summary>The shoulders go through the planes, from wherever the hand is.</summary>
    public override void receiveGamePadButton(Buttons button)
    {
        if (button is Buttons.LeftShoulder or Buttons.RightShoulder && IsOpen && !IsLeaving)
            Do(Plane0 + (_at + (button == Buttons.LeftShoulder ? Fleet.All.Length - 1 : 1)) % Fleet.All.Length);
        else
            base.receiveGamePadButton(button);
    }

    // ------------------------------------------------------------------ the plane
    protected override bool Prepare()
    {
        if (!_crew.Ready || !_heavens.Ready)
            return false;
        _shown = Age;
        return true;
    }

    protected override void Step(float dt)
    {
        _clock += dt;
        _open = Math.Clamp((float)(Since - 350) / 420f, 0f, 1f);
        _come = MathF.Min(1f, _come + dt * 1.5f);
        _where += new Vector3(0f, -11f, 0f) * dt;
        if (!_isTurning)
        {
            _push *= 1f - Flyer.Ease(dt, 2.2f);
            _turn += _push + dt * 0.32f;
        }
        _leanOf += (Math.Clamp(-_push * 5f, -0.5f, 0.5f) - _leanOf) * Flyer.Ease(dt, 5f);
        if (_party >= 0f && (_party += dt / 0.9f) >= 1f)
            _party = -1f;
    }

    /// <summary>From how far a plane is looked at, in tiles: the whale needs more room than the others.</summary>
    internal static float AwayOf(string plane) => plane == "whale" ? 9.8f : 7.9f;

    protected override void Film(Scene scene)
    {
        // the one that comes takes the place of the other one from below
        float come = 1f - MathF.Pow(1f - _come, 3f), roll = _party < 0f ? 0f : MathF.Tau * _party * _party * (3f - 2f * _party);
        VoxelModel model = Shown.Model(_paints[_at]);
        Vector3 at = _where + new Vector3(0f, 0f, 12f + MathF.Sin(_clock * 1.7f) * 0.14f - (1f - come) * 6f);
        const float above = 2.1f;
        float away = AwayOf(Shown.Id);
        (float s, float c) = MathF.SinCos(_turn);
        // the plane goes in the middle of what the board leaves free
        float aside = (width / 2f - Room / 2f) / (height / 400f) / 407f;
        Vector3 eye = at + new Vector3(-s * away, c * away, above + (1f - come) * 5f);
        scene.Lens = View.Look(eye, _turn + aside, 0.31f, 0f, 1f);      // a little up in the picture: the others wait below
        scene.Clock = _clock;
        scene.Air = 1f;
        _heavens.Put(scene);
        Loose.Gather(scene, _clock);
        var pose = new Pose(at, 0f, MathF.Sin(_clock * 1.1f) * 0.04f, MathF.Sin(_clock * 0.8f) * 0.07f + _leanOf + roll);
        Swarm.Add(model, pose, scene.Lens, _clock * 34f, scene.Dots);
        _crew.Sit(model, pose, scene.Lens, scene.Dots, false);
    }

    // ------------------------------------------------------------------ the signs
    public override void draw(SpriteBatch b)
    {
        if (!_crew.Ready && Age > ShutMs)
            _crew.Sketch(b);                                // behind the curtain
        base.draw(b);
    }

    protected override void DrawSigns(SpriteBatch b)
    {
        float ease = GameBoard.Ease(_open);
        for (int k = 0; k < Fleet.All.Length; k++)
            DrawSmall(b, k, ease);
        Board(b, ease);
        Button(b, Back, BackText, Math.Clamp((float)(Since - 900) / 260f, 0f, 1f), usual: CloudMood.Day);
        if (_mine[_at])
            Button(b, Shop, ShopText, Math.Clamp((float)(Since - 900) / 260f, 0f, 1f), usual: CloudMood.Shiny);
        DevicePieces.DrawMoney(b, 16, 16);
    }

    /// <summary>One of the planes in the row below: the ones that wait in the hangar have a heart, and the others their price.</summary>
    private void DrawSmall(SpriteBatch b, int k, float ease)
    {
        Rectangle box = BoxOf(Plane0 + k);
        float swell = SwellOf(Plane0 + k), size = MathF.Min(box.Width * 0.86f, box.Height * 1.25f) / 84f * (0.9f + 0.18f * swell);
        var at = new Vector2(box.Center.X, box.Center.Y + (1f - ease) * 60f * Unit - swell * 1.5f * Unit);
        if (k == _at)
            Body(b, at + new Vector2(0f, 6f * Unit), Math.Min(box.Width - 14 * Unit, 24 * Unit), 8f * Unit, CloudMood.Sunny);
        Texture2D plane = AirPort.Resting(Fleet.All[k], _paints[k], (int)Season.Summer);
        b.Draw(plane, Whole(at), null, _mine[k] ? Color.White : new Color(214, 222, 244), 0f, AirPort.RestingHeart, size, SpriteEffects.None, 1f);
        var under = new Vector2(at.X, box.Bottom + (1f - ease) * 60f * Unit + Unit);
        if (_mine[k])
            CloudBits.Draw(b, Fleet.All[k].Id == _used ? CloudBit.Heart : CloudBit.HeartSmall, under - new Vector2(0f, Unit), Color.White, Unit * 0.8f);
        else
            Write(b, Fit(Short(Fleet.All[k].Price), box.Width - 4 * Unit), under, k == _at ? Gold : Color.White);
    }

    /// <summary>A price in few letters. Where the thousands are parted with a comma the decimals have a dot, and the other way round.</summary>
    private static string Short(int price)
    {
        string whole = Utility.getNumberWithCommas(price);
        if (price < 1_000_000)
            return whole;
        string number = (price / 1_000_000f).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        return I18n.Get(number == "1" ? "air.book.one_million" : "air.book.millions", new { number = whole.Contains(',') ? number : number.Replace('.', ',') });
    }

    /// <summary>The cloud where everything is told: how it flies, its colors and what it costs.</summary>
    private void Board(SpriteBatch b, float ease)
    {
        Vector2 corner = new(_corner.X + (1f - ease) * (BoardWide + 30) * Unit, _corner.Y), middle = corner + new Vector2(BoardWide, BoardTall) * (Unit / 2f);
        Body(b, middle, BoardWide * Unit, BoardTall * Unit, CloudMood.Day);
        CloudInk ink = CloudMoods.Ink(CloudMood.Day);
        Vector2 Spot(float x, float y) => corner + new Vector2(x, y) * Unit;
        // one's own is told with the pieces that it has got in the workshop
        Plane plane = _mine[_at] ? Tuning.On(Shown, Fleet.TuneOf(_me, Shown.Id)) : Shown;
        Large(b, I18n.Get("air.plane." + plane.Id), Spot(BoardWide / 2f, 5f), 1.35f, (BoardWide - 6) * Unit, 22 * Unit, Gold, 1f, (int)((Age - _shown) / 26) + 1);
        CloudText words = Fit(I18n.Get($"air.plane.{plane.Id}.text"), (BoardWide - 10) * Unit);
        words.Draw(b, Whole(Spot(BoardWide / 2f, 28f)), ink.Text);

        (string Key, float Value)[] all =
        {
            ("pace", (plane.Pace - 9f) / 12.5f), ("turn", (plane.Turn - 0.55f) / 0.79f), ("lift", (plane.Lift - 0.75f) / 0.65f), ("breath", (plane.Breath - 0.3f) / 1.9f)
        };
        for (int k = 0; k < all.Length; k++)
        {
            float y = 47f + k * 8.4f;
            CloudText label = Fit(I18n.Get("air.book." + all[k].Key), 52 * Unit);
            label.Draw(b, Whole(Spot(7f, y) + new Vector2(label.Width / 2f, 0f)), ink.Text);
            float full = Math.Clamp(all[k].Value, 0.06f, 1f) * 5f * GameBoard.Ease((float)(Age - _shown - k * 70) / 420f);
            for (int puff = 0; puff < 5; puff++)
            {
                Vector2 at = Whole(Spot(66f + puff * 10f, y));
                Dab(b, at, new Color(206, 222, 240), 1f, 0.9f, Unit);
                float part = Math.Clamp(full - puff, 0f, 1f);
                if (part > 0.05f)
                    Dab(b, at, new Color(255, 190, 70), 1f, 0.35f + 0.65f * part, Unit);
            }
        }

        Fit(I18n.Get("air.book.main"), 100 * Unit).Draw(b, Whole(Spot(BoardWide / 2f, 84f)), ink.Text);
        Fit(I18n.Get("air.book.trim"), 100 * Unit).Draw(b, Whole(Spot(BoardWide / 2f, 101f)), ink.Text);
        float slide = corner.X - _corner.X;
        for (int row = 0; row < 2; row++)
        {
            int picked = row == 0 ? _paints[_at].Main : _paints[_at].Trim;
            for (int k = 0; k < Fleet.Colors.Length; k++)
            {
                int id = (row == 0 ? Main0 : Trim0) + k;
                Rectangle box = BoxOf(id);
                Vector2 at = Whole(new Vector2(box.Center.X + slide, box.Center.Y - SwellOf(id) * Unit));
                Drop(b, at, Fleet.Colors[k], Fleet.Colors[k] == picked, SwellOf(id), Unit);
            }
        }
        if (ease >= 1f)
            Button(b, Get, GetText, Math.Clamp((float)(Since - 820) / 260f, 0f, 1f), _mine[_at] || _me.Money >= plane.Price, CloudMood.Shiny);
    }

    /// <summary>A drop of one of the colors, with its light, and with a ring when it is the one that is used.</summary>
    internal static void Drop(SpriteBatch b, Vector2 at, int dye, bool isPicked, float swell, int unit)
    {
        if (isPicked)
            Dab(b, at, new Color(74, 52, 110), 1f, 1.42f, unit);
        Dab(b, at, new Color { PackedValue = Dyes.Of(dye, 3) | 0xff000000u }, 1f, 1f + 0.12f * swell, unit);
        b.Draw(Game1.staminaRect, new Rectangle((int)at.X - unit, (int)at.Y - 2 * unit, unit, unit), new Color { PackedValue = Dyes.Of(dye, 5) | 0xff000000u });
    }

    /// <summary>A round drop of paint, about six dots wide.</summary>
    private static void Dab(SpriteBatch b, Vector2 at, Color tone, float strength, float size, int unit)
    {
        float dot = unit * size;
        void Box(float x, float y, float w, float h, Color color) => b.Draw(Game1.staminaRect, new Rectangle((int)MathF.Round(at.X + x * dot), (int)MathF.Round(at.Y + y * dot), (int)MathF.Round(w * dot), (int)MathF.Round(h * dot)), color * strength);
        Box(-2f, -3f, 4f, 6f, tone);
        Box(-3f, -2f, 6f, 4f, tone);
        Box(-2f, 2f, 4f, 1f, Color.Lerp(tone, Edge, 0.3f));
    }
}
