using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Air.Engine;
using ValleyBuddies.Systems.Air.Flight;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Air.Drives;

/// <summary>
/// The bench of the garage: the kart turns on a cloud with the two of them inside. Here it is bought, painted and given a horn, and
/// from here one drives away in it.
/// </summary>
internal sealed class KartBook : SkyRoom
{
    private const int Get = 1, Back = 2, Horn = 3, Shop = 4, Main0 = 200, Trim0 = 300;
    private const int BoardWide = 116, BoardTall = 116;

    private readonly Farmer _me;
    private readonly Crew _crew;
    private readonly Heavens _heavens;
    private Cart _cart;
    private bool _isMine, _drives, _isTurning;
    private float _clock, _turn = 2.5f, _push, _party = -1f, _dip = 1f, _open;
    private double _sureUntil;
    private int _grip;
    private Point _corner;

    /// <param name="isClosed">The curtain is closed already, because one comes from the workshop.</param>
    internal static bool Open(bool isClosed = false)
    {
        if (!FlightHost.Enabled || Game1.activeClickableMenu != null && !isClosed || Game1.eventUp || Garage.Yard == null)
            return false;
        Game1.activeClickableMenu = new KartBook(isClosed);
        return true;
    }

    private KartBook(bool isClosed) : base(null, CloudMood.Sunny, isClosed)
    {
        _me = Game1.player;
        _isMine = OwnKart.Of(_me) != null;
        _cart = OwnKart.Of(_me) ?? new Cart(OwnKart.Fresh, 0);
        _crew = new Crew(_me, FlightHost.MateOf(_me));
        _heavens = new Heavens(SkyMood.Gold, (int)Game1.season);
        Arrange();
    }

    /// <summary>Whether the kart is waiting where the farmer is, to leave in it at once.</summary>
    private bool CanDrive => _isMine && OwnKart.Where(_me) is { } stall && stall.Place == _me.currentLocation.NameOrUniqueName && DriveHost.CanStart(_me.currentLocation);

    // ------------------------------------------------------------------ where everything is
    protected override void Arrange()
    {
        base.Arrange();
        _corner = new Point(width - (BoardWide + 9) * Unit, Math.Max(17 * Unit, (height - (BoardTall + 14) * Unit) / 2 + 5 * Unit));
        Connect();
    }

    private CloudText GetText => Fit(_isMine ? I18n.Get(CanDrive ? "air.kart.drive" : "air.kart.ready")
        : I18n.Get(Age < _sureUntil ? "air.book.sure" : "air.book.buy", new { price = Utility.getNumberWithCommas(OwnKart.Price) }), (BoardWide - 24) * Unit);

    private CloudText BackText => Fit(I18n.Get("air.book.back"), 60 * Unit);

    private CloudText ShopText => Fit(I18n.Get("air.shop.open"), 60 * Unit);

    private CloudText HornText => Fit(I18n.Get("air.kart.horn", new { horn = I18n.Get("air.kart.horn." + OwnKart.Horns[_cart.Horn].Name) }), (BoardWide - 30) * Unit);

    protected override void Tell(List<int> things)
    {
        if (!IsOpen)
            return;
        things.Add(Get);
        things.Add(Back);
        things.Add(Horn);
        if (_isMine)
            things.Add(Shop);
        for (int k = 0; k < Fleet.Colors.Length; k++)
        {
            things.Add(Main0 + k);
            things.Add(Trim0 + k);
        }
    }

    /// <summary>The width that is left for the kart, beside the board.</summary>
    private int Room => _corner.X - 4 * Unit;

    protected override Rectangle BoxOf(int id)
    {
        switch (id)
        {
            case Get:
                Point size = ButtonSize(GetText);
                return new Rectangle(_corner.X + BoardWide * Unit / 2 - size.X / 2, _corner.Y + (BoardTall - 9) * Unit, size.X, size.Y);
            case Horn:
                Point horn = ButtonSize(HornText);
                return new Rectangle(_corner.X + BoardWide * Unit / 2 - horn.X / 2, _corner.Y + 84 * Unit, horn.X, horn.Y);
            case Back:
                Point back = ButtonSize(BackText);
                return new Rectangle(6 * Unit, height - back.Y - 4 * Unit, back.X, back.Y);
            case Shop:
                Point shop = ButtonSize(ShopText);
                return new Rectangle(8 * Unit + ButtonSize(BackText).X, height - shop.Y - 4 * Unit, shop.X, shop.Y);
            default:
                int row = id >= Trim0 ? 1 : 0, k = id - (row == 0 ? Main0 : Trim0);
                float step = (BoardWide - 12f) / Fleet.Colors.Length;
                return new Rectangle((int)(_corner.X + (6f + k * step) * Unit), _corner.Y + (54 + row * 17) * Unit, (int)(step * Unit), 8 * Unit);
        }
    }

    protected override int Natural => Get;

    protected override bool IsUp(int id) => id == Main0 + Array.IndexOf(Fleet.Colors, _cart.Paint.Main) || id == Trim0 + Array.IndexOf(Fleet.Colors, _cart.Paint.Trim);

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
                Game1.playSound("bigSelect");
                StaysClosed = true;
                Leave(static () => Workbench.Open(isKart: true, isClosed: true, then: static () => Open(isClosed: true)));
                break;
            case Get when !_isMine:
                Buy();
                break;
            case Get:
                _drives = CanDrive;
                GoBack();
                break;
            case Horn:
                Change(_cart with { Horn = (_cart.Horn + 1) % OwnKart.Horns.Length });
                DriveHost.Honk(_cart, 1f);
                _party = 0f;
                break;
            default:
                int dye = Fleet.Colors[id - (id >= Trim0 ? Trim0 : Main0)];
                Paint paint = id >= Trim0 ? _cart.Paint with { Trim = dye } : _cart.Paint with { Main = dye };
                if (paint == _cart.Paint)
                    break;
                Change(_cart with { Paint = paint });
                _dip = 0f;
                Game1.playSound("slimeHit");
                break;
        }
    }

    /// <summary>The one that is already theirs keeps it at once.</summary>
    private void Change(Cart cart)
    {
        _cart = cart;
        if (_isMine)
            OwnKart.Keep(_me, cart);
        Arrange();
    }

    private void Buy()
    {
        if (_me.Money < OwnKart.Price)
        {
            No(Get);
            return;
        }
        if (Age >= _sureUntil)
        {
            _sureUntil = Age + 5000;
            Game1.playSound("smallSelect");
            return;
        }
        _sureUntil = 0;
        _me.Money -= OwnKart.Price;
        _isMine = true;
        OwnKart.Keep(_me, _cart);
        Game1.playSound("purchaseClick");
        DelayedAction.playSoundAfterDelay("reward", 260);
        _party = 0f;
        Burst(new Vector2(Room / 2f, height * 0.45f), CloudBit.Heart, 18, 30f, lasts: 1200);
        Burst(new Vector2(Room / 2f, height * 0.45f), CloudBit.Sparkle, 18, 44f, lasts: 1000);
        Arrange();
    }

    protected override void Finish()
    {
        base.Finish();
        if (_drives)
            DelayedAction.functionAfterDelay(static () => DriveHost.Start(), 60);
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

    // ------------------------------------------------------------------ the kart
    protected override bool Prepare() => _crew.Ready && _heavens.Ready;

    protected override void Step(float dt)
    {
        _clock += dt;
        _open = Math.Clamp((float)(Since - 350) / 420f, 0f, 1f);
        _dip = MathF.Min(1f, _dip + dt * 2.4f);
        if (!_isTurning)
        {
            _push *= 1f - Flyer.Ease(dt, 2.2f);
            _turn += _push + dt * 0.32f;
        }
        if (_party >= 0f && (_party += dt / 0.7f) >= 1f)
            _party = -1f;
    }

    protected override void Film(Scene scene)
    {
        VoxelModel model = Karts.Of(_cart.Paint);
        float hop = (_party < 0f ? 0f : MathF.Sin(_party * MathF.PI) * 0.55f) + MathF.Sin(_dip * MathF.PI) * 0.14f, wave = MathF.Sin(_clock * 1.5f) * 0.08f;
        var cloud = new Vector3(0f, 0f, 12f + wave);
        const float away = 5.1f, above = 1.75f;
        (float s, float c) = MathF.SinCos(_turn);
        // the kart goes in the middle of what the board leaves free
        float aside = (width / 2f - Room / 2f) / (height / 400f) / 407f;
        scene.Lens = View.Look(cloud + new Vector3(-s * away, c * away, above), _turn + aside, 0.26f, 0f, 1f);
        scene.Clock = _clock;
        scene.Air = 1f;
        _heavens.Put(scene);
        Loose.Gather(scene, _clock);
        float lean = MathF.Sin(_clock * 1.1f) * 0.025f;
        Swarm.Add(Fieldworks.Cushion, new Pose(cloud, 0f, 0f, lean), scene.Lens, 0f, scene.Dots, scale: 0.92f);
        var pose = new Pose(cloud + new Vector3(0f, 0f, hop), 0f, 0f, lean);
        Swarm.Add(model, pose, scene.Lens, 0f, scene.Dots);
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
        float ease = GameBoard.Ease(_open), come = Math.Clamp((float)(Since - 820) / 260f, 0f, 1f);
        var corner = new Vector2(_corner.X + (1f - ease) * (BoardWide + 30) * Unit, _corner.Y);
        Body(b, corner + new Vector2(BoardWide, BoardTall) * (Unit / 2f), BoardWide * Unit, BoardTall * Unit, CloudMood.Day);
        CloudInk ink = CloudMoods.Ink(CloudMood.Day);
        Vector2 Spot(float x, float y) => corner + new Vector2(x, y) * Unit;
        Large(b, I18n.Get("air.kart.title"), Spot(BoardWide / 2f, 5f), 1.35f, (BoardWide - 6) * Unit, 22 * Unit, Gold, 1f, (int)(Since / 26) + 1);
        Fit(I18n.Get("air.kart.text"), (BoardWide - 10) * Unit).Draw(b, Whole(Spot(BoardWide / 2f, 29f)), ink.Text);
        Fit(I18n.Get("air.book.main"), 100 * Unit).Draw(b, Whole(Spot(BoardWide / 2f, 50f)), ink.Text);
        Fit(I18n.Get("air.book.trim"), 100 * Unit).Draw(b, Whole(Spot(BoardWide / 2f, 67f)), ink.Text);
        float slide = corner.X - _corner.X;
        for (int row = 0; row < 2; row++)
        {
            int picked = row == 0 ? _cart.Paint.Main : _cart.Paint.Trim;
            for (int k = 0; k < Fleet.Colors.Length; k++)
            {
                int id = (row == 0 ? Main0 : Trim0) + k;
                Rectangle box = BoxOf(id);
                Vector2 at = Whole(new Vector2(box.Center.X + slide, box.Center.Y - SwellOf(id) * Unit));
                PlaneBook.Drop(b, at, Fleet.Colors[k], Fleet.Colors[k] == picked, SwellOf(id), Unit);
            }
        }
        if (ease >= 1f)
        {
            Button(b, Horn, HornText, come, usual: CloudMood.Breeze);
            Button(b, Get, GetText, come, _isMine || _me.Money >= OwnKart.Price, CloudMood.Shiny);
        }
        Button(b, Back, BackText, come, usual: CloudMood.Day);
        if (_isMine)
            Button(b, Shop, ShopText, come, usual: CloudMood.Shiny);
        DevicePieces.DrawMoney(b, 16, 16);
    }
}
