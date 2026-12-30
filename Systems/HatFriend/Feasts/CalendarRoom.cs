using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Crafts.Workshop;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend.Feasts;

/// <summary>
/// The calendar of the real world that she carries in her suitcase. The first time it is only to choose a birthday, a day and a
/// month. Later on it shows what there is to celebrate, and whoever plays here can write their own days on it.
/// </summary>
internal sealed class CalendarRoom : PaintedRoom
{
    private const int Earlier = 1, Later = 2, Done = 3, FirstTool = 10, FirstDay = 100;
    private const int SheetX = 6, SheetY = 5, CloudX = 270, CloudFoot = 117;
    private const float Column = 201f / 7f;
    private static readonly Color Ink = new(84, 52, 52), Soft = new(168, 128, 112), Red = new(196, 52, 60);
    private static readonly string[] Tools = { "cake", "heart", "star", "candle", "erase" };

    /// <summary>The picture of each day, in the row of stickers.</summary>
    private static readonly Dictionary<Feast, int> Stickers = new()
    {
        [Feast.Birthday] = 0, [Feast.NewYear] = 4, [Feast.Christmas] = 5, [Feast.Valentine] = 6, [Feast.Flowers] = 7, [Feast.Halloween] = 8, [Feast.Candle] = 3, [Feast.Easter] = 10,
        [Feast.Valley] = 2, [Feast.Friends] = 1, [Feast.Animals] = 11, [Feast.Fools] = 12, [Feast.Mother] = 1, [Feast.Father] = 1
    };

    private readonly bool _isPicking;
    private readonly HatHome _home;
    private readonly HatLook _look = new();
    private readonly NPC? _voice;
    private int _year, _month, _day;
    private CloudNote? _note;
    private double _stuckAt = -10000;

    /// <summary>Whether a birthday was chosen just now.</summary>
    internal bool IsWritten { get; private set; }

    /// <summary>A day that has been marked and still needs a name.</summary>
    internal MarkedDay? Unnamed { get; private set; }

    /// <summary>The month that is seen, to open it again in the same place.</summary>
    internal DateTime Page => new(_year, _month, 1);

    internal CalendarRoom(HatHome home, bool isPicking, NPC? voice, DateTime? page = null)
    {
        (_home, _isPicking, _voice) = (home, isPicking, voice);
        DateTime now = page ?? RealDays.Now;
        (_year, _month) = (now.Year, now.Month);
        if (isPicking && RealDays.HasBirthday)
            (_month, _day) = (RealDays.Book.BirthMonth, RealDays.Book.BirthDay);
        _look.HasBoots = false;
        _look.Hat = home.Hat.Length > 0 ? home.Hat : HatArt.Straw;
        Arrange();
        Game1.playSound("shwip");
        Say(isPicking ? "calendar.pick" : "calendar.look", "happy", "smile");
    }

    private static string T(string key, object? tokens = null) => I18n.Get("hatcloud." + key, tokens);

    private void Say(string key, string eyes, string mouth, CloudMood mood = CloudMood.Sunny, object? tokens = null) => Tells(T(key, tokens), eyes, mouth, mood);

    private void Tells(string words, string eyes, string mouth, CloudMood mood = CloudMood.Sunny)
    {
        _note = new CloudNote(_voice, words, mood, 83 * Px, 60000000, Px);
        _look.Wear(eyes, mouth);
    }

    // ------------------------------------------------------------------ the days of a month
    /// <summary>For a birthday every day that there can be, also the one that comes only every four years.</summary>
    private int Days => _isPicking ? DateTime.DaysInMonth(2024, _month) : DateTime.DaysInMonth(_year, _month);

    private static int WeekFrom => (int)RealDays.Culture.DateTimeFormat.FirstDayOfWeek;

    private int Before => _isPicking ? 0 : ((int)new DateTime(_year, _month, 1).DayOfWeek - WeekFrom + 7) % 7;

    private (float X, float Y) CellOf(int day)
    {
        int at = Before + day - 1;
        return (SheetX + 6f + at % 7 * Column, SheetY + (_isPicking ? 40f : 47f) + at / 7 * (_isPicking ? 23f : 19f));
    }

    private float CellTall => _isPicking ? 23f : 19f;

    private Feast FeastOn(int day) => RealDays.OnDay(new DateTime(_year, _month, day)).FirstOrDefault();

    // ------------------------------------------------------------------ what can be touched
    protected override void Tell(List<int> things)
    {
        things.Add(Earlier);
        things.Add(Later);
        for (int day = 1; day <= Days; day++)
            things.Add(FirstDay + day);
        if (!_isPicking && _day > 0)
        {
            for (int i = 0; i < Tools.Length; i++)
                things.Add(FirstTool + i);
        }
        things.Add(Done);
    }

    protected override Rectangle BoxOf(int id)
    {
        switch (id)
        {
            case Earlier:
                return Box(SheetX + 12, SheetY + 10, 18, 18);
            case Later:
                return Box(SheetX + 184, SheetY + 10, 18, 18);
            case Done:
                return Box(226, 153, 88, 19);
        }
        if (id < FirstDay)
            return Box(226 + (id - FirstTool) * 18, 128, 17, 19);
        (float x, float y) = CellOf(id - FirstDay);
        Vector2 at = Spot(x, y), to = Spot(x + Column, y + CellTall);
        return new Rectangle((int)at.X, (int)at.Y, (int)(to.X - at.X), (int)(to.Y - at.Y));
    }

    protected override int Natural => _day > 0 ? FirstDay + _day : FirstDay + 1;

    protected override void Do(int id)
    {
        switch (id)
        {
            case Earlier or Later:
                Turn(id == Later ? 1 : -1);
                return;
            case Done:
                Close();
                return;
        }
        if (id >= FirstDay)
            Choose(id - FirstDay);
        else
            Stick(id - FirstTool);
    }

    private void Turn(int by)
    {
        var page = new DateTime(_year, _month, 1).AddMonths(by);
        // a birthday has no year
        (_year, _month, _day) = (_isPicking ? _year : page.Year, page.Month, 0);
        Game1.playSound(TradesBook.PageCue);
        Connect();
        if (!_isPicking)
            Say("calendar.look", "happy", "smile");
    }

    private void Choose(int day)
    {
        bool isSure = _isPicking && _day == day;
        _day = day;
        Game1.playSound("smallSelect");
        Connect();
        if (isSure)
        {
            Close();
            return;
        }
        if (_isPicking)
        {
            Say("calendar.picked", "big", "smile", CloudMood.Shiny, new { date = RealDays.Written(_month, day) });
            return;
        }
        Describe(day);
    }

    /// <summary>What there is on a day, in her own words.</summary>
    private void Describe(int day)
    {
        var date = new DateTime(_year, _month, day);
        MarkedDay? mark = RealDays.MarkOn(date);
        Feast feast = FeastOn(day);
        if (mark is { Name.Length: > 0 })
            Say("calendar.yours", "half", "smile", CloudMood.Love, new { date = RealDays.Written(_month, day), name = mark.Name });
        else if (feast != Feast.None && RealDays.IsHidden(feast))
            Say("calendar.hidden", "serious", "side", CloudMood.Day, new { date = RealDays.Written(_month, day) });
        else if (feast != Feast.None)
            Say("calendar.day." + feast.ToString().ToLowerInvariant(), feast is Feast.Candle ? "half" : "happy", "smile", CloudMood.Shiny);
        else
            Say("calendar.empty", "open", "smile", CloudMood.Sunny, new { date = RealDays.Written(_month, day) });
    }

    private void Stick(int tool)
    {
        if (_day <= 0)
            return;
        DatesBook book = RealDays.Book;
        var date = new DateTime(_year, _month, _day);
        Feast feast = FeastOn(_day);
        MarkedDay? mark = RealDays.MarkOn(date);
        _stuckAt = Age;
        if (Tools[tool] == "cake")
        {
            (book.BirthMonth, book.BirthDay, book.WasAsked) = (_month, _day, true);
            book.Hidden.Remove(Feast.Birthday.ToString());
            RealDays.Save();
            Game1.playSound(OrderBoard.PinCue);
            Say("birthday.written", "happy", "laugh", CloudMood.Shiny, new { date = RealDays.Written(_month, _day) });
            return;
        }
        if (Tools[tool] == "erase")
        {
            Game1.playSound("shwip");
            if (mark != null)
            {
                book.Marks.Remove(mark);
                Say("calendar.erased", "open", "smile");
            }
            else if (feast == Feast.Birthday)
            {
                (book.BirthMonth, book.BirthDay) = (0, 0);
                Say("calendar.erased", "open", "smile");
            }
            else if (feast == Feast.None)
            {
                Say("calendar.nothing", "sly", "side");
            }
            else if (book.Hidden.Remove(feast.ToString()))
            {
                Say("calendar.shown", "happy", "smile");
            }
            else
            {
                book.Hidden.Add(feast.ToString());
                Say("calendar.quiet", "half", "smile");
            }
            RealDays.Save();
            return;
        }
        if (mark == null)
        {
            mark = new MarkedDay { Month = _month, Day = _day };
            book.Marks.Add(mark);
        }
        mark.Kind = Tools[tool];
        RealDays.Save();
        Game1.playSound(OrderBoard.PinCue);
        Unnamed = mark;
        Leave();
    }

    private void Close()
    {
        if (_isPicking && _day > 0)
        {
            DatesBook book = RealDays.Book;
            (book.BirthMonth, book.BirthDay) = (_month, _day);
            RealDays.Save();
            IsWritten = true;
            Game1.playSound(OrderBoard.PinCue);
        }
        else
        {
            Game1.playSound("bigDeSelect");
        }
        Leave();
    }

    protected override void GoBack()
    {
        _day = 0;
        Close();
    }

    // ------------------------------------------------------------------ drawing
    public override void draw(SpriteBatch b)
    {
        b.Draw(Game1.staminaRect, new Rectangle(0, 0, width, height), Game1.timeOfDay >= 1900 ? new Color(48, 52, 104) : new Color(150, 200, 236));
        b.Draw(WardrobeModule.Art("assets/evening/stage_house.png"), new Vector2(Left - 80 * Px, Top - 40 * Px), null, new Color(206, 196, 214), 0f, Vector2.Zero, Px, SpriteEffects.FlipHorizontally, 1f);
        DrawSheet(b);
        DrawCloud(b);
        if (!_isPicking && _day > 0)
            DrawTools(b);
        DrawPlank(b, Done, T(!_isPicking ? "calendar.close" : _day > 0 ? "calendar.this" : "calendar.skip"), 82);
        DrawSparks(b);
        DrawDark(b);
        if (!IsLeaving)
            drawMouse(b, false, Over == Nothing ? -1 : DevicePieces.GrabCursor);
    }

    private void DrawSheet(SpriteBatch b)
    {
        Texture2D art = WardrobeModule.Art("assets/clouds/calendar.png");
        Vector2 corner = Spot(SheetX, SheetY);
        b.Draw(art, corner + new Vector2(2f, 3f) * Px, null, Color.Black * 0.28f, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        if (_isPicking)
        {
            // a birthday has no days of the week: only the sheet and its red strip
            b.Draw(art, corner, new Rectangle(0, 0, 214, 34), Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
            for (int y = 34; y < 162; y += 12)
                b.Draw(art, corner + new Vector2(0f, y * Px), new Rectangle(0, 34, 214, Math.Min(12, 162 - y)), Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
            b.Draw(art, corner + new Vector2(0f, 162f * Px), new Rectangle(0, 162, 214, 8), Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        }
        else
        {
            b.Draw(art, corner, null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        }

        CultureInfo culture = RealDays.Culture;
        string month = culture.TextInfo.ToTitleCase(culture.DateTimeFormat.GetMonthName(_month));
        DrawLarge(b, _isPicking ? month : $"{month} {_year}", Spot(SheetX + 107f, SheetY + 19.5f), 1.5f, 140, 18, new Color(255, 246, 226), new Color(120, 24, 40));
        foreach (int id in new[] { Earlier, Later })
        {
            Rectangle box = BoxOf(id);
            float swell = 1f + SwellOf(id) * 0.25f;
            b.Draw(Game1.mouseCursors, new Vector2(box.Center.X, box.Center.Y), Game1.getSourceRectForStandardTileSheet(Game1.mouseCursors, id == Earlier ? 44 : 33), Color.White, 0f, new Vector2(32f), Px * 0.27f * swell, SpriteEffects.None, 1f);
        }
        if (!_isPicking)
        {
            string[] names = culture.DateTimeFormat.AbbreviatedDayNames;
            for (int i = 0; i < 7; i++)
                Words(names[(i + WeekFrom) % 7].TrimEnd('.'), 26).Draw(b, Spot(SheetX + 6f + (i + 0.5f) * Column, SheetY + 41f), (i + WeekFrom) % 7 == 0 ? Red : Soft);
        }

        DateTime today = RealDays.Now.Date;
        for (int day = 1; day <= Days; day++)
        {
            Rectangle box = BoxOf(FirstDay + day);
            float swell = SwellOf(FirstDay + day);
            bool isChosen = day == _day, isToday = !_isPicking && today == new DateTime(_year, _month, day);
            if (isChosen || swell > 0.02f)
                b.Draw(Game1.staminaRect, new Rectangle(box.X + Px, box.Y + Px, box.Width - Px, box.Height - Px), new Color(255, 214, 120) * (isChosen ? 0.95f : 0.5f * swell));
            if (isToday)
                Frame(b, box, Red);
            if (_isPicking)
            {
                Words(day.ToString(culture), 24).Draw(b, new Vector2(box.Center.X, box.Center.Y), Ink);
                continue;
            }
            DrawDay(b, day, box, isToday);
        }
    }

    private void DrawDay(SpriteBatch b, int day, Rectangle box, bool isToday)
    {
        var date = new DateTime(_year, _month, day);
        Feast feast = FeastOn(day);
        MarkedDay? mark = RealDays.MarkOn(date);
        bool hasPicture = feast != Feast.None || mark != null;
        Words(day.ToString(RealDays.Culture), 24).Draw(b, new Vector2(hasPicture ? box.X + 7f * Px : box.Center.X, box.Center.Y), isToday || date.DayOfWeek == DayOfWeek.Sunday ? Red : Ink);
        if (!hasPicture)
            return;
        float pop = day == _day && Age - _stuckAt < 300 ? 1f + 0.5f * MathF.Sin((float)(Age - _stuckAt) / 300f * MathF.PI) : 1f;
        var middle = new Vector2(box.X + 20f * Px, box.Center.Y);
        int which = mark != null ? Array.IndexOf(Tools, mark.Kind) : Stickers[feast];
        DrawSticker(b, which, middle, pop, mark == null && RealDays.IsHidden(feast) ? 0.25f : 1f);
    }

    /// <summary>One of the ten stickers, or an egg, a bow or a smile for the days that have something else.</summary>
    private void DrawSticker(SpriteBatch b, int which, Vector2 middle, float size, float strength = 1f)
    {
        Rectangle piece = which switch { 10 => new Rectangle(184, 240, 13, 16), 11 => new Rectangle(268, 240, 13, 10), _ => new Rectangle(43 + Math.Clamp(which, 0, 9) * 14, 240, 14, 14) };
        if (which == 12)
        {
            HatArt.Draw(b, new HatLook { Eyes = "wink", Mouth = "laugh", HasBoots = false }, middle + new Vector2(0f, 9f * Px), Px * 0.36f * size, Age, 1f, strength);
            return;
        }
        b.Draw(WardrobeModule.Art("assets/clouds/party_bits.png"), Whole(middle), piece, Color.White * strength, 0f, new Vector2(piece.Width / 2f, piece.Height / 2f), Px * size, SpriteEffects.None, 1f);
    }

    private void Frame(SpriteBatch b, Rectangle box, Color color)
    {
        void Line(int x, int y, int w, int h) => b.Draw(Game1.staminaRect, new Rectangle(x, y, w, h), color);
        (int x, int y, int w, int h) = (box.X + Px, box.Y + Px, box.Width - Px, box.Height - Px);
        Line(x, y, w, Px);
        Line(x, y + h - Px, w, Px);
        Line(x, y, Px, h);
        Line(x + w - Px, y, Px, h);
    }

    private void DrawTools(SpriteBatch b)
    {
        for (int i = 0; i < Tools.Length; i++)
        {
            Rectangle box = BoxOf(FirstTool + i);
            float swell = SwellOf(FirstTool + i);
            b.Draw(Game1.staminaRect, new Rectangle(box.X, box.Y + Px, box.Width, box.Height), new Color(70, 32, 40));
            b.Draw(Game1.staminaRect, new Rectangle(box.X + Px, box.Y + Px, box.Width - 2 * Px, box.Height - 2 * Px), Color.Lerp(new Color(246, 226, 190), Color.White, swell));
            DrawSticker(b, i == 4 ? 9 : i, new Vector2(box.Center.X, box.Center.Y), 1f + swell * 0.18f);
        }
    }

    private void DrawCloud(SpriteBatch b)
    {
        string mouth = _look.Mouth;
        if (_note is { IsBeingSaid: true })
            _look.Mouth = (int)(Age / 110) % 2 == 0 ? "a" : mouth;
        Vector2 feet = Spot(CloudX, CloudFoot + MathF.Sin((float)Age / 430f) * 1.5f);
        float breath = MathF.Sin((float)Age / 520f) * 0.018f;
        HatArt.Draw(b, _look, feet, Px * 1.1f, Age, 1f, press: new Vector2(1f - breath, 1f + breath));
        _look.Mouth = mouth;
        _note?.Draw(b, Spot(CloudX, 27f), Spot(CloudX, CloudFoot - 40f), Now);
    }
}
