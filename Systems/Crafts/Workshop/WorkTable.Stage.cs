using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Netcode;
using StardewValley;
using StardewValley.Objects;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Crafts.Workshop;

/// <summary>
/// From the drawing to the thing: the lights go down around the piece, the hands do their work, and what comes out is seen
/// under the light, worn if it can be worn, with its price on a tag and somebody who says what they think of it.
/// </summary>
internal sealed partial class WorkTable
{
    private enum Act { Painting, Entering, Working, Judging, Result, Returning }

    private const int Hands = 100, Skip = 101, KeepIt = 110, GiveIt = 111, WearIt = 112, AgainIt = 113, Cheaper = 114, Dearer = 115, PriceTag = 116;
    private const double EnterMs = 360, JudgeMs = 420, ReturnMs = 240, PlainWorkMs = 1100, RiseMs = 520;

    /// <summary>The stars of the work: the way to the plaque, the way to the piece, and how long after one another.</summary>
    private const double StarFlyMs = 400, StarTurnMs = 75, StarWaitMs = 160;

    private Act _act = Act.Painting;
    private double _actSince;
    private float _focus, _veil;
    private Bench? _bench;
    private HandWork? _hands;
    private CraftsModule.Work? _work;
    private bool _isPressing, _isSkipping, _isHandedOver = true;
    private Keys _heldKey;
    private Action? _next;
    private int _ask, _usual;
    private double _tagPush = -9999, _heldAt = -1;
    private NPC? _judge;
    private CloudNote? _note;
    private string _title = string.Empty;
    private readonly List<int> _buttons = new();
    private Rectangle _part;
    private Texture2D? _shape, _flat;
    private int _landed;

    private bool IsBusy => _act != Act.Painting;

    /// <summary>The finished piece: clothes, laid out as they were cut.</summary>
    private Texture2D Finished => _flat ?? Piece;

    /// <summary>Whether the work leaves stars; who skips it has none.</summary>
    private bool HasStars => !_isSkipping && _hands is { Marks.Count: > 0 };

    private double JudgingMs => HasStars ? StarWaitMs + StarFlyMs + StarTurnMs * _hands!.Marks.Count + 120 : JudgeMs;

    /// <summary>Whether the piece is somewhere else than on the cloth of the table.</summary>
    private bool HidesPiece => _act == Act.Result || _act is Act.Working or Act.Judging && _hands != null;

    private double Since => Age - _actSince;

    private void Enter(Act act)
    {
        (_act, _actSince) = (act, Age);
        Over = Nothing;
        Connect();
    }

    // ------------------------------------------------------------------ what can be touched
    /// <summary>Whether it is the turn of the table; if not, what can be touched in the meantime.</summary>
    private bool TellStage(List<int> things)
    {
        switch (_act)
        {
            case Act.Painting:
                return true;
            case Act.Working:
                things.Add(Close);
                things.Add(Skip);
                things.Add(Hands);
                return false;
            case Act.Result:
                things.AddRange(_buttons);
                if (_work?.Piece != null)
                {
                    things.Add(Cheaper);
                    things.Add(Dearer);
                    things.Add(PriceTag);
                }
                return false;
            default:
                return false;
        }
    }

    /// <summary>From one choice to the next, in squares. Five of them are a little closer, to leave a place for the face that speaks.</summary>
    private float ButtonGap => _buttons.Count > 4 ? 53f : 62f;

    private Rectangle BoxOfStage(int id)
    {
        switch (id)
        {
            case Hands:
                return Box(70, 4, 148, 136);
            case Skip:
                return Box(282, 17, 34, 18);
            case Cheaper:
                return Box(247, 80, 14, 13);
            case Dearer:
                return Box(275, 80, 14, 13);
            case PriceTag:
                return Box(246, 56, 44, 22);
            default:
                int place = _buttons.IndexOf(id);
                return place < 0 ? Rectangle.Empty : Box(160 + (int)((place - (_buttons.Count - 1) / 2f) * ButtonGap) - 13, 119, 26, 26);
        }
    }

    // ------------------------------------------------------------------ starting
    private void Begin()
    {
        if (IsBusy || IsLeaving)
            return;
        if (_isDown)
            Lift();
        if (!Game1.player.Items.ContainsId(_trade.MaterialId))
        {
            Game1.playSound("cancel");
            Notice(I18n.Get("crafts.need", new { item = _material.DisplayName }));
            return;
        }

        _peek = null;
        _notice = null;
        Refresh();
        _bench = new Bench(_trade, _board.Design.Clone(), _side) { Cloth = Compose(), Burst = (at, bit, count, strength, tint, lasts) => Burst(Spot(at.X, at.Y), bit, count, strength, tint, lasts) };
        SetBench();
        _hands = HandWork.For(_bench);
        StageLight.Prepare();
        (_isPressing, _isSkipping) = (false, false);
        Enter(Act.Entering);
        Game1.playSound("shwip");
    }

    private void SetBench()
    {
        if (_bench is not { } bench)
            return;
        (bench.Corner, bench.Px, bench.Piece, bench.View) = (new Vector2(Left, Top), Px, Piece, _trade.PreviewViews[0]);
    }

    private Vector2 ArtHand => new((Mouse.X - Left) / (float)Px, (Mouse.Y - Top) / (float)Px);

    // ------------------------------------------------------------------ the time
    /// <summary>True while the table has to wait.</summary>
    private bool UpdateStage(GameTime time)
    {
        float past = (float)time.ElapsedGameTime.TotalMilliseconds;
        _focus += ((_act is Act.Painting or Act.Returning ? 0f : 1f) - _focus) * (1f - MathF.Exp(-past * 0.011f));
        _veil += ((_act == Act.Result ? 1f : 0f) - _veil) * (1f - MathF.Exp(-past * 0.012f));
        switch (_act)
        {
            case Act.Painting:
                return false;
            case Act.Entering when Since >= EnterMs:
                Enter(Act.Working);
                if (Game1.options.gamepadControls)
                {
                    // the stick is still on the plaque, and there is no time to lose
                    Mouse = BoxOf(Hands).Center;
                    Game1.setMousePosition(Mouse.X, Mouse.Y, ui_scale: true);
                    Point(Hands);
                }
                break;
            case Act.Working:
                SetBench();
                if (_heldKey != Keys.None && !Game1.input.GetKeyboardState().IsKeyDown(_heldKey))
                    LetGo();
                if (_hands == null ? Since >= PlainWorkMs : _isSkipping || _hands.IsDone)
                {
                    LetGo();
                    _landed = 0;
                    Enter(Act.Judging);
                    Game1.playSound("dwop", 700);
                }
                else if (_hands != null)
                {
                    _hands.Update(past, ArtHand, _isPressing);
                }
                break;
            case Act.Judging when Since >= JudgingMs:
                Judge();
                break;
            case Act.Judging when HasStars:
                CountStars();
                break;
            case Act.Result:
                UpdateResult();
                break;
            case Act.Returning when Since >= ReturnMs:
                Action? next = _next;
                _next = null;
                Enter(Act.Painting);
                next?.Invoke();
                return IsBusy;
        }
        return true;
    }

    /// <summary>How far a star has gone from the plaque to the piece, from 0 to 1.</summary>
    private float StarGone(int number) => _act != Act.Judging ? 0f : (float)Math.Clamp((Since - StarWaitMs - number * StarTurnMs) / StarFlyMs, 0, 1);

    /// <summary>The stars go into the piece one after another, each one a note higher.</summary>
    private void CountStars()
    {
        while (_landed < _hands!.Marks.Count && StarGone(_landed) >= 1f)
        {
            int star = StarOf(_hands.Marks[_landed].How);
            if (star > 0)
            {
                Game1.playSound("miniharp_note", 900 + _landed * 200);
                Burst(new Vector2(BoxOf(Cloth).Center.X, BoxOf(Cloth).Center.Y), star == 3 ? CloudBit.Star : CloudBit.Sparkle, 6, 26f, null, 620);
            }
            _landed++;
        }
    }

    /// <summary>The piece is made, or lost.</summary>
    private void Judge()
    {
        float care = _isSkipping || _hands == null ? 0f : _hands.Care;
        _work = CraftsModule.Make(_trade, _board.Design.Clone(), care);
        if (_work == null)
        {
            // the material left the bag while the hands were busy: another player, a chest...
            Game1.playSound("cancel");
            Notice(I18n.Get("crafts.need", new { item = _material.DisplayName }));
            Return();
            return;
        }

        _title = I18n.Get(_work.Spoiled ? "crafts.ruined" : _work.Quality switch { CraftDesign.MasterQuality => "crafts.master.title", CraftDesign.GoldQuality => "crafts.quality.gold.title", CraftDesign.SilverQuality => "crafts.quality.silver.title", _ => "crafts.done" });
        _buttons.Clear();
        if (_work.Piece != null)
        {
            _isHandedOver = false;
            _usual = CraftsModule.Registry != null && CraftsModule.Registry.TryRead(_work.Piece.ItemId, out _, out CraftDesign made, out _) ? CraftTags.BaseOf(_trade, made) : CraftTags.Base(_trade.IdLetter);
            _ask = _usual;
            FindReady(_work.Piece);
            if (_ready != null)
                _buttons.Add(SendIt);
            _buttons.Add(KeepIt);
            if (_live.HasFriends)
                _buttons.Add(GiveIt);
            if (_work.Piece is Clothing or Hat or Boots or Ring)
                _buttons.Add(WearIt);
        }
        else
        {
            _buttons.Add(KeepIt);
        }
        if (Game1.player.Items.ContainsId(_trade.MaterialId))
            _buttons.Add(AgainIt);
        _level = _work.LevelNow;
        // a paper pattern that has just been opened is left ready to be used
        if (_work.NewMold)
            _sheet = Math.Min(_open, _cuts - 1);
        _open = CraftsModule.MoldsOpen(Game1.player, _trade);
        List<NPC> near = LiveView.Near();
        _judge = _live.Wearer ?? (near.Count > 0 ? near[0] : null);
        _note = null;
        _tagPush = Age + 760;
        CutAround();

        Enter(Act.Result);
        Game1.playSound(_work.Spoiled ? "trashcan" : "reward");
        if (_work.LeveledUp)
            DelayedAction.playSoundAfterDelay("newArtifact", 700);
        if (_work.Master)
            DelayedAction.playSoundAfterDelay("yoba", 350);
        else if (_work.Quality > 0)
            DelayedAction.playSoundAfterDelay("discoverMineral", 350);
        Vector2 middle = Spot(160f, 70f);
        if (_work.Spoiled)
            Burst(middle, CloudBit.Dot, 14, 34f, new Color(120, 112, 116), 760);
        else
            Burst(middle, _work.Quality > 0 ? CloudBit.Star : CloudBit.Sparkle, 14 + _work.Quality * 6, 62f, null, 1100);
    }

    /// <summary>The finished piece without the empty cloth around it, and its silhouette. Shirts and trousers are laid out flat.</summary>
    private void CutAround()
    {
        _flat?.Dispose();
        _shape?.Dispose();
        _flat = null;
        bool isWorn = _work?.Piece != null && _live.HasBody;
        if (_bench is { } bench && FlatGarment.Lay(bench, isWorn ? 70 : 90, isWorn ? 64 : 74) is { } garment)
        {
            _flat = CraftRegistry.ToTexture(garment.Pixels, garment.Wide, garment.Tall);
            _part = new Rectangle(0, 0, garment.Wide, garment.Tall);
            var outline = new Color[garment.Pixels.Length];
            for (int i = 0; i < outline.Length; i++)
                outline[i] = garment.Pixels[i].A != 0 ? Color.White : Color.Transparent;
            _shape = CraftRegistry.ToTexture(outline, garment.Wide, garment.Tall);
            return;
        }

        Color[] pixels = _trade.BuildPixels(_board.Design, out int across, out _);
        Rectangle view = _ways > 1 ? FoldedPiece : _trade.PreviewViews[0];
        int left = view.Right, top = view.Bottom, right = -1, bottom = -1;
        for (int y = view.Y; y < view.Bottom; y++)
        {
            for (int x = view.X; x < view.Right; x++)
            {
                if (pixels[y * across + x].A == 0)
                    continue;
                (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
            }
        }
        _part = right < 0 ? view : new Rectangle(left, top, right - left + 1, bottom - top + 1);
        var shape = new Color[_part.Width * _part.Height];
        for (int i = 0; i < shape.Length; i++)
            shape[i] = pixels[(_part.Y + i / _part.Width) * across + _part.X + i % _part.Width].A != 0 ? Color.White : Color.Transparent;
        _shape = CraftRegistry.ToTexture(shape, _part.Width, _part.Height);
    }

    /// <summary>The edge of light around a piece tells how well it came out; the one of a masterpiece goes through every color.</summary>
    private Color RimOf(int quality) => quality switch
    {
        CraftDesign.MasterQuality => Color.Lerp(Utility.GetPrismaticColor(), Color.White, 0.25f),
        CraftDesign.GoldQuality => new Color(255, 206, 92),
        CraftDesign.SilverQuality => new Color(204, 222, 252),
        _ => new Color(255, 244, 218),
    };

    private void UpdateResult()
    {
        double now = Now;
        if (_note == null && _judge != null && Since > 1500)
        {
            string line = _work!.Spoiled ? "ruined" : _work.Quality switch { CraftDesign.MasterQuality => "master", 0 => "done", _ => "fine" };
            string text = I18n.Get($"table.say.{line}.{1 + Game1.random.Next(line == "done" ? 4 : 2)}", new { npcName = _judge.displayName, playerName = GrownChildRegistryService.ResolveFarmerAddressName(_judge, Game1.player) });
            _note = new CloudNote(_judge, text, _work.Spoiled ? CloudMood.Sad : _work.Quality > 0 ? CloudMood.Shiny : CloudMood.Sunny, 66 * Px, px: Px);
        }
        // the price goes on changing while the button is held
        if (_heldAt >= 0 && Age - _heldAt > 420)
        {
            _heldAt += 90;
            if (Over is Cheaper or Dearer)
                Price(Over == Dearer ? 1 : -1);
        }
        double every = _work is { Master: true } ? 170 : 430;
        if (_work is { Quality: > 0 } && (int)(now / every) != (int)((now - 17) / every))
            Burst(Spot(92f + Game1.random.Next(136), 30f + Game1.random.Next(80)), _work.Master && Game1.random.Next(3) == 0 ? CloudBit.Star : CloudBit.Sparkle, 1, 2f, null, 700);
    }

    // ------------------------------------------------------------------ the hand
    private bool PressStage(int x, int y)
    {
        if (!IsBusy)
            return false;
        int id = At(x, y);
        if (id == Hands || id == Nothing && _act == Act.Working)
        {
            // from the plaque to the piece there is a way to go, and the hammer does not wait: any place is good
            if (!_isPressing)
            {
                _isPressing = true;
                _hands?.Press(ArtHand, byKeys: false);
            }
        }
        else if (id != Nothing)
        {
            DoStage(id);
            _heldAt = id is Cheaper or Dearer ? Age : -1;
        }
        return true;
    }

    private bool HoldStage(int x, int y) => IsBusy;

    private bool ReleaseStage(int x, int y)
    {
        _heldAt = -1;
        LetGo();
        return IsBusy;
    }

    /// <summary>With the keyboard the work is held as with the mouse: until the key comes up.</summary>
    private void HoldKey(Keys key)
    {
        if (_isPressing)
            return;
        (_isPressing, _heldKey) = (true, key);
        _hands?.Press(ArtHand, byKeys: true);
    }

    private void LetGo()
    {
        _heldKey = Keys.None;
        if (!_isPressing)
            return;
        _isPressing = false;
        _hands?.Release();
    }

    /// <summary>Whoever plays with the keys keeps the finished piece with the same key, once it has been seen.</summary>
    protected override int Natural => _act != Act.Result || Since < 1500 ? Nothing : IsThere(SendIt) ? SendIt : IsThere(KeepIt) ? KeepIt : Nothing;

    private void DoStage(int id)
    {
        switch (id)
        {
            case Skip:
                _isSkipping = true;
                Game1.playSound("shwip");
                return;
            case Close:
                GoBack();
                return;
            case Cheaper or Dearer:
                Price(id == Dearer ? 1 : -1);
                return;
            case PriceTag:
                _tagPush = Age;
                Game1.playSound("dwop");
                return;
            case KeepIt:
                HandOver();
                Game1.playSound(_work?.Piece != null ? "coin" : "smallSelect");
                Return();
                return;
            case AgainIt:
                HandOver();
                _next = Begin;
                Return();
                return;
            case WearIt:
                PutOn();
                Return();
                return;
            case GiveIt:
                Give();
                return;
            case SendIt:
                Deliver();
                return;
        }
    }

    private void Price(int way)
    {
        // one press is a twentieth of the usual price; Shift moves five at once
        int step = CraftTags.Step(_usual) * (Game1.input.GetKeyboardState().IsKeyDown(Keys.LeftShift) ? 5 : 1), wanted = CraftTags.Clamp(_ask + way * step, _usual);
        Game1.playSound(wanted == _ask ? "cancel" : "smallSelect");
        _tagPush = wanted == _ask ? _tagPush : Age;
        _ask = wanted;
    }

    /// <summary>Escape: the work is left as a drawing, or the finished piece is kept.</summary>
    private bool BackStage()
    {
        switch (_act)
        {
            case Act.Painting:
                return false;
            case Act.Working:
                Game1.playSound("bigDeSelect");
                Return();
                return true;
            case Act.Result:
                DoStage(KeepIt);
                return true;
            default:
                return true;
        }
    }

    private void Return()
    {
        _hands?.Dispose();
        _hands = null;
        _note = null;
        (_isPressing, _heldAt, _heldKey) = (false, -1, Keys.None);
        Enter(Act.Returning);
    }

    private void FinishStage()
    {
        HandOver();
        _hands?.Dispose();
        _hands = null;
    }

    // ------------------------------------------------------------------ whose it is now
    /// <summary>Takes the finished piece from the table, with the price its maker wrote on the tag. Once.</summary>
    private Item? TakePiece()
    {
        if (_isHandedOver || _work?.Piece is not { } piece)
            return null;
        _isHandedOver = true;
        CraftTags.Write(piece, _ask, _usual);
        return piece;
    }

    private void HandOver() => ToTheBag(TakePiece());

    /// <summary>You wear it yourself; what you had on goes to the bag.</summary>
    private void PutOn()
    {
        Farmer me = Game1.player;
        Item? piece = TakePiece(), old = null;
        switch (piece)
        {
            case Hat hat:
                old = me.Equip(hat, me.hat);
                break;
            case Boots boots:
                old = me.Equip(boots, me.boots);
                break;
            case Ring ring:
                NetRef<Ring> hand = me.leftRing.Value != null && me.rightRing.Value == null ? me.rightRing : me.leftRing;
                old = me.Equip(ring, hand);
                break;
            case Clothing clothing:
                old = me.Equip(clothing, clothing.clothesType.Value == Clothing.ClothesType.SHIRT ? me.shirtItem : me.pantsItem);
                break;
            default:
                old = piece;
                break;
        }
        ToTheBag(old);
        Game1.playSound("dwop");
    }

    /// <summary>Straight to the fitting room with it.</summary>
    private void Give()
    {
        NPC? who = _live.Wearer ?? _live.NextWearer;
        Item? piece = TakePiece();
        if (who == null || piece == null)
        {
            ToTheBag(piece);
            Return();
            return;
        }
        ToTheBag(piece);
        if (Game1.player.Items.Contains(piece))
            Leave(() =>
            {
                // they go out to the world with it on
                ShopRoom.Forget();
                FittingMenu.Open(who);
            });
        else
            Return();
        Game1.playSound("give_gift");
    }

    // ------------------------------------------------------------------ words
    private (string First, string Second) StageWords()
    {
        if (_act != Act.Result)
            return Over == Skip ? (I18n.Get("table.skip"), I18n.Get("table.skip.tip")) : (I18n.Get(_trade.Key is "pants" or "ring" or "glass" ? $"table.working.{_trade.Key}" : $"crafts.working.{_trade.Key}"), _hands != null ? I18n.Get(_hands.Words) : string.Empty);
        CraftsModule.Work work = _work!;
        switch (Over)
        {
            case KeepIt:
                return (I18n.Get(work.Piece != null ? "table.keep" : "crafts.keep_painting"), work.Piece != null ? I18n.Get("table.keep.tip") : string.Empty);
            case GiveIt:
                return (I18n.Get("table.give", new { name = (_live.Wearer ?? _live.NextWearer)?.displayName ?? string.Empty }), I18n.Get("table.give.tip"));
            case WearIt:
                return (I18n.Get("table.wear"), I18n.Get("table.wear.tip"));
            case SendIt when _ready is { } order:
                return (I18n.Get("order.result", new { name = order.Name }), I18n.Get("order.card.done"));
            case AgainIt:
                return (I18n.Get(work.Piece != null ? "table.again" : "table.retry"), I18n.Get("crafts.sign_tip", new { item = _material.DisplayName }));
            case Cheaper or Dearer or PriceTag:
                int mood = CraftTags.Mood(_ask, _usual, work.Quality);
                return (I18n.Get(mood == 0 ? "crafts.price.easy" : mood == 1 ? "crafts.price.fair" : "crafts.price.hard"), I18n.Get("crafts.price.usual", new { gold = _usual }));
        }
        return work.Piece != null ? (work.Piece.DisplayName, I18n.Get(work.KeptMaterial ? "crafts.kept_material" : "table.result.tip", new { item = _material.DisplayName })) : (I18n.Get("crafts.ruined"), I18n.Get("crafts.ruined_tip", new { item = _material.DisplayName }));
    }

    // ------------------------------------------------------------------ drawing
    private void DrawStage(SpriteBatch b, Texture2D bits)
    {
        if (_focus < 0.004f)
            return;
        // dark everywhere but over the work; when the piece is shown, everywhere
        Color dark = Dark * (0.68f * _focus + 0.2f * _veil);
        Rectangle stage = BoxOf(Hands);
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, stage.Y), dark);
        b.Draw(Game1.staminaRect, new Rectangle(0, stage.Bottom, width, height - stage.Bottom), dark);
        b.Draw(Game1.staminaRect, new Rectangle(0, stage.Y, stage.X, stage.Height), dark);
        b.Draw(Game1.staminaRect, new Rectangle(stage.Right, stage.Y, width - stage.Right, stage.Height), dark);
        if (_veil > 0.004f)
            b.Draw(Game1.staminaRect, stage, Dark * (0.88f * _veil));

        if (_act is Act.Working or Act.Judging)
            DrawWork(b, bits);
        else if (_act == Act.Result)
            DrawResult(b, bits);
    }

    private void DrawWork(SpriteBatch b, Texture2D bits)
    {
        if (_hands != null)
        {
            _hands.Draw(b, WorkArt.Sheet);
            DrawStars(b, bits, _hands);
        }
        if (_act == Act.Working)
        {
            Rectangle skip = BoxOf(Skip);
            float swell = SwellOf(Skip);
            DrawPiece(b, WorkArt.Sheet, WorkArt.SkipSign, new Vector2(skip.Center.X + 2f * swell * Px, skip.Center.Y), Px, (0.5f + swell) * Px);
            DrawCorners(b, bits);
        }
    }

    /// <summary>The plaque keeps one star for every step; when the work is done they all go into the piece.</summary>
    private void DrawStars(SpriteBatch b, Texture2D bits, HandWork hands)
    {
        Rectangle box = BoxOf(Sign);
        var middle = new Vector2(box.Center.X, box.Center.Y);
        DrawPiece(b, bits, PlaquePiece, middle, Px);
        Vector2 piece = new(BoxOf(Cloth).Center.X, BoxOf(Cloth).Center.Y);
        float gap = Math.Min(15f, 80f / hands.Steps);
        if (_act == Act.Judging && HasStars)
        {
            float got = _landed / (float)hands.Steps;
            StageLight.Draw(b, piece, Px * (0.2f + 0.4f * got), new Color(250, 206, 142) * (0.62f * got), Now);
        }
        for (int i = 0; i < hands.Steps; i++)
        {
            Vector2 slot = middle + new Vector2(MathF.Round((i - (hands.Steps - 1) / 2f) * gap), 0f) * Px;
            DrawStar(b, 0, slot, 1f);
            if (i >= hands.Marks.Count)
                continue;
            HandWork.Step step = hands.Marks[i];
            int star = StarOf(step.How);
            if (star == 0 || _isSkipping && _act == Act.Judging)
                continue;
            float since = hands.Age - step.When, come = (float)Math.Clamp(since / StarFlyMs, 0, 1), go = StarGone(i);
            if (go >= 1f)
                continue;
            if (go > 0f)
            {
                DrawStar(b, star, Vector2.Lerp(slot, piece, go * go) - new Vector2(0f, MathF.Sin(go * MathF.PI) * 30f * Px), 1f + 0.4f * go);
                continue;
            }
            // it flies from the work to its hollow, and falls into place
            float pop = (float)Math.Clamp((since - StarFlyMs) / 180, 0, 1), size = come < 1f ? 0.5f + 0.9f * come : 1.4f - 0.4f * Ease(pop);
            Vector2 at = come < 1f ? Vector2.Lerp(Spot(step.At.X, step.At.Y), slot, Ease(come)) - new Vector2(0f, MathF.Sin(come * MathF.PI) * 18f * Px) : slot;
            DrawStar(b, star, at, size);
        }

        void DrawStar(SpriteBatch batch, int which, Vector2 at, float size)
        {
            Rectangle look = WorkArt.Stars[which];
            batch.Draw(WorkArt.Sheet, new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), look, Color.White, 0f, new Vector2(look.Width / 2f, look.Height / 2f), Px * size, SpriteEffects.None, 1f);
        }
    }

    private void DrawResult(SpriteBatch b, Texture2D bits)
    {
        CraftsModule.Work work = _work!;
        double now = Now, since = Since;
        bool isWorn = work.Piece != null && _live.HasBody;
        float rise = Ease((float)Math.Clamp(since / RiseMs, 0, 1)), size = Math.Min((isWorn ? 58f : 88f) * Px / _part.Width, (isWorn ? 60f : 74f) * Px / _part.Height);
        size = _flat != null ? Px : size >= 2f ? MathF.Floor(size) : size;
        Vector2 middle = Spot(isWorn ? 126f : 160f, 68f), from = new(BoxOf(Cloth).Center.X, BoxOf(Cloth).Center.Y);
        var tint = work.Quality switch { CraftDesign.MasterQuality => new Color(255, 214, 120), CraftDesign.GoldQuality => new Color(255, 200, 96), CraftDesign.SilverQuality => new Color(196, 214, 250), _ => new Color(250, 206, 142) };
        if (work.Piece != null)
        {
            float open = rise * (1f + 0.03f * MathF.Sin((float)now * 0.003f));
            StageLight.Draw(b, Spot(160f, 68f), Px * open, tint * (0.78f + 0.07f * work.Quality), now);
            if (work.Quality > 1)
                StageLight.Draw(b, Spot(160f, 68f), Px * open * 1.3f, tint * (work.Master ? 0.4f : 0.2f), -now * 0.7 + 90000);
        }

        // the piece rises from the table to the light
        float bob = MathF.Round(MathF.Sin((float)now * 0.0024f) * 1.5f) * Px * rise, start = _flat != null ? Px * 1.6f : BoxOf(Cloth).Width / (float)_trade.Width, scale = MathHelper.Lerp(start, size, rise);
        Vector2 at = Vector2.Lerp(from, middle, rise) + new Vector2(0f, bob);
        var half = new Vector2(_part.Width / 2f, _part.Height / 2f);
        if (work.Piece != null)
        {
            // its shadow, an edge of light and a dark line, and the piece
            b.Draw(_shape!, at + new Vector2(2f * Px, 4f * Px), null, Color.Black * (0.4f * rise), 0f, half, scale, SpriteEffects.None, 1f);
            Around(2 * Px, RimOf(work.Quality) * rise);
            Around(Px, new Color(52, 22, 30));
            b.Draw(Finished, at, _part, Color.White, 0f, half, scale, SpriteEffects.None, 1f);
            if (isWorn)
                _live.DrawBody(b, Spot(194f, 106f) - new Vector2(0f, MathF.Abs(MathF.Sin((float)Math.Min(since, 1800) / 1800f * MathF.PI * 3f)) * (float)Math.Max(0, 1 - since / 1800) * 9f * Px), Px * 1.35f * rise);
        }
        else
        {
            // what is left of it: gray, crooked and falling apart
            float fall = (float)Math.Clamp(since / 900, 0, 1), shake = MathF.Sin((float)since * 0.05f) * (1f - fall) * 2f * Px;
            b.Draw(Finished, at + new Vector2(shake, fall * 7f * Px), _part, Color.Lerp(Color.White, new Color(96, 88, 92), fall), fall * 0.22f, half, scale * (1f - 0.12f * fall), SpriteEffects.None, 1f);
        }

        DrawOutcome(b, _title, work.Quality, work.Spoiled, since);
        DrawLevel(b, bits, since, work);
        if (work.Piece != null)
            DrawTag(b, bits, since, isWorn ? Spot(207f, 74f) : middle + new Vector2(half.X * size - 3f * Px, bob - 6f * Px));
        DrawButtons(b, bits, since);

        if (_judge != null)
        {
            Vector2 face = Spot(28f, 122f);
            float open = (float)Math.Clamp((since - 700) / 300, 0, 1);
            CloudMedallion.DrawSmall(b, _judge, work.Spoiled ? 2 : CloudIcons.Happy, SkyKind.Home, work.Spoiled ? CloudMood.Sad : CloudMood.Sunny, face, open, 1f, now, _note is { IsLeaving: false } && since < 4200 ? MathF.Abs(MathF.Sin((float)now * 0.012f)) * 4f : 0f, -1f, Px * 0.34f);
            if (_note != null)
                _note.Draw(b, new Vector2(Math.Max(face.X, _note.Width / 2f + 34f * Math.Max(1f, Px / 4f)), face.Y - 13f * Px - _note.Height / 2f), face - new Vector2(0f, 8f * Px), now);
        }

        void Around(int far, Color color)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx != 0 || dy != 0)
                        b.Draw(_shape!, at + new Vector2(dx * far, dy * far), null, color, 0f, half, scale, SpriteEffects.None, 1f);
                }
            }
        }
    }

    /// <summary>What has been learnt: the level, a thread that grows with every piece, and what is left.</summary>
    private void DrawLevel(SpriteBatch b, Texture2D bits, double since, CraftsModule.Work work)
    {
        float open = Ease((float)Math.Clamp((since - 500) / 380, 0, 1));
        if (open <= 0f)
            return;
        int made = CraftsModule.Made(Game1.player, _trade), left = CraftsModule.LeftToNext(made);
        float slide = (1f - open) * -30f * Px;
        var ink = new Color(255, 240, 206) * open;
        Vector2 at = Spot(47f, 34f) + new Vector2(slide, 0f);
        string head = work.LeveledUp ? I18n.Get("crafts.level_up", new { trade = I18n.Get($"crafts.{_trade.Key}.trade"), level = work.LevelNow }) : I18n.Get("table.level", new { level = work.LevelNow });
        CloudText title = Words(head, 84);
        float beat = work.LeveledUp ? 0.5f + 0.5f * MathF.Sin((float)Now * 0.008f) : 0f;
        Shaded(title, at, Color.Lerp(ink, Gold * open, beat));

        float y = at.Y + title.Height / 2f + 5f * Px;
        var bar = new Rectangle((int)at.X - 30 * Px, (int)y, 60 * Px, 5 * Px);
        float full = MathHelper.Lerp(CraftsModule.WayToNext(Math.Max(0, made - (work.Spoiled ? 0 : 1))), CraftsModule.WayToNext(made), Ease((float)Math.Clamp((since - 900) / 700, 0, 1)));
        if (work.LeveledUp && since < 1500)
            full = Ease((float)Math.Clamp((since - 900) / 600, 0, 1));
        DrawSpool(b, bar, full, open);

        string rest = work.NewMold ? I18n.Get("crafts.new_mold") : left > 0 ? I18n.Get("crafts.book.next", new { left }) : I18n.Get("crafts.book.master");
        bool shows = work.NewMold && _pattern != null;
        CloudText more = Words(rest, shows ? 58 : 84);
        Shaded(more, shows ? new Vector2(at.X + 13f * Px, bar.Bottom + 15f * Px) : new Vector2(at.X, bar.Bottom + 4f * Px + more.Height / 2f), new Color(226, 200, 164) * open);
        if (shows)
        {
            // the new pattern is on its sheet, and its padlock opens and falls
            float shown = Ease((float)Math.Clamp((since - 1100) / 300, 0, 1)), drop = (float)Math.Clamp((since - 1900) / 700, 0, 1);
            float patternSize = MathF.Max(1f, MathF.Floor(22f * Px / Math.Max(_pattern!.Width, _pattern.Height))) * shown;
            Vector2 sheet = new(at.X - 30f * Px, bar.Bottom + 15f * Px);
            for (int side = 0; side < 4; side++)
                b.Draw(_patternMask!, sheet + new Vector2(side switch { 0 => -Px, 1 => Px, _ => 0 }, side switch { 2 => -Px, 3 => Px, _ => 0 }), null, Gold * shown, 0f, new Vector2(_pattern.Width / 2f, _pattern.Height / 2f), patternSize, SpriteEffects.None, 1f);
            b.Draw(_pattern, sheet, null, Color.Lerp(new Color(120, 100, 96), Color.White, drop) * shown, 0f, new Vector2(_pattern.Width / 2f, _pattern.Height / 2f), patternSize, SpriteEffects.None, 1f);
            if (drop < 1f)
                DrawPiece(b, bits, LockPiece, sheet + new Vector2(drop * 9f * Px + MathF.Sin((float)since * 0.05f) * (drop > 0f ? 0f : Px * 0.5f), drop * drop * 34f * Px - drop * 14f * Px), Px * shown, 0f, drop * 2.4f, SpriteEffects.None, 1f - drop * drop);
        }

        void Shaded(CloudText text, Vector2 middle, Color color)
        {
            text.Draw(b, middle + new Vector2(Math.Max(2f, Px / 2f)), Color.Black * (0.6f * open));
            text.Draw(b, middle, color);
        }
    }

    /// <summary>The price on its tag, hanging from a thread, and two arrows to change it.</summary>
    private void DrawTag(SpriteBatch b, Texture2D bits, double since, Vector2 tie)
    {
        float open = Ease((float)Math.Clamp((since - 760) / 260, 0, 1));
        if (open <= 0f)
            return;
        float push = (float)Math.Clamp((Age - _tagPush) / 1500, 0, 1), turn = MathF.Sin((float)(Age - _tagPush) * 0.011f) * 0.16f * (1f - push) * (Age >= _tagPush ? 1f : 0f) + MathF.Sin((float)Now * 0.0016f) * 0.02f;
        Vector2 hole = Spot(253f, 67f + (1f - open) * -40f);
        // the thread that ties it to the piece
        int dots = (int)(Vector2.Distance(tie, hole) / Math.Max(1f, Px * 0.5f)) + 1, thick = Math.Max(2, Px * 3 / 4);
        for (int i = 0; i <= dots; i++)
        {
            float t = i / (float)dots;
            Vector2 at = Vector2.Lerp(tie, hole, t) + new Vector2(0f, MathF.Sin(t * MathF.PI) * 9f * Px);
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X, (int)at.Y, thick, thick), ((i / 3 & 1) == 0 ? new Color(250, 232, 190) : new Color(206, 164, 108)) * open);
        }
        var origin = new Vector2(7f, 11f);
        b.Draw(bits, hole + new Vector2(Px, 2f * Px), TagPiece, Color.Black * (0.35f * open), turn, origin, Px, SpriteEffects.None, 1f);
        b.Draw(bits, hole, TagPiece, Color.White * open, turn, origin, Px, SpriteEffects.None, 1f);
        int mood = CraftTags.Mood(_ask, _usual, _work!.Quality);
        string price = I18n.Get("crafts.price.gold", new { gold = _ask });
        (SpriteFont font, float larger) = CloudText.LettersOf(Px);
        Vector2 letters = font.MeasureString(price);
        // letters turn with the paper
        b.DrawString(font, price, hole + Turned(new Vector2(17f, 0f) * Px, turn), (mood == 0 ? new Color(40, 120, 60) : mood == 1 ? new Color(86, 44, 28) : new Color(176, 52, 36)) * open, turn, letters / 2f, Math.Min(larger, 31f * Px / letters.X), SpriteEffects.None, 1f);
        DrawArrow(b, bits, Cheaper, isBack: true);
        DrawArrow(b, bits, Dearer, isBack: false);

        static Vector2 Turned(Vector2 v, float turn) => new(v.X * MathF.Cos(turn) - v.Y * MathF.Sin(turn), v.X * MathF.Sin(turn) + v.Y * MathF.Cos(turn));
    }

    /// <summary>What to do with it: each choice is a thing on a round of wood, with its name under it.</summary>
    private void DrawButtons(SpriteBatch b, Texture2D bits, double since)
    {
        for (int i = 0; i < _buttons.Count; i++)
        {
            int id = _buttons[i];
            float open = Ease((float)Math.Clamp((since - 900 - i * 110) / 240, 0, 1)), swell = SwellOf(id);
            if (open <= 0f)
                continue;
            if (id == SendIt)
                StageLight.Draw(b, new Vector2(BoxOf(id).Center.X, BoxOf(id).Center.Y), Px * 0.36f * open, new Color(255, 206, 110) * 0.8f, Now);
            (Vector2 middle, float size) = DrawRound(b, id, open);
            string label;
            switch (id)
            {
                case SendIt when _ready is { } order:
                    if (Game1.getCharacterFromName(order.Who) is { } owner)
                        CloudMedallion.DrawSmall(b, owner, swell > 0.5f ? CloudIcons.Love : CloudIcons.Happy, SkyKind.Home, CloudMood.Love, middle, 1f, open, Now, swell * 2f, -1f, 11f * size / CloudMedallion.SmallReach);
                    else
                        DrawPiece(b, WardrobeModule.Art(OrderBoard.BitsAsset), ParcelIcon, middle, size, swell * Px);
                    label = I18n.Get("order.result", new { name = order.Name });
                    break;
                case GiveIt when (_live.Wearer ?? _live.NextWearer) is { } who:
                    CloudMedallion.DrawSmall(b, who, swell > 0.5f ? CloudIcons.Happy : CloudIcons.Neutral, SkyKind.Home, CloudMood.Day, middle, 1f, open, Now, swell * 2f, -1f, 11f * size / CloudMedallion.SmallReach);
                    label = who.displayName;
                    break;
                case WearIt:
                    CloudMedallion.DrawSmall(b, Game1.player, SkyKind.Home, CloudMood.Day, middle, 1f, open, Now, swell * 2f, 11f * size / CloudMedallion.SmallReach);
                    label = I18n.Get("table.wear");
                    break;
                case AgainIt:
                    Rectangle material = _material.GetSourceRect();
                    b.Draw(_material.GetTexture(), middle, material, Color.White * open, swell * 0.2f, new Vector2(material.Width / 2f, material.Height / 2f), size, SpriteEffects.None, 1f);
                    label = I18n.Get(_work?.Piece != null ? "table.again" : "table.retry");
                    break;
                default:
                    if (_work?.Piece != null)
                        b.Draw(Game1.mouseCursors, middle, BagPiece, Color.White * open, 0f, new Vector2(4.5f, 6.5f), size * 1.3f, SpriteEffects.None, 1f);
                    else
                        DrawPiece(b, bits, ToolPiece(0), middle, size, swell * Px);
                    label = I18n.Get(_work?.Piece != null ? "table.keep" : "crafts.keep_painting");
                    break;
            }
            DrawUnder(b, id, label, (int)(ButtonGap - 2f), open);
        }
    }
}
