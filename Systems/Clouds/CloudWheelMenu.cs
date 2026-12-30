using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>
/// The wheel of clouds: the companion leans out of a cloud in the middle and everything you can do together floats around,
/// each thing on its own little cloud. The face in the middle follows the option under the cursor, the chosen cloud bursts and
/// the others go back to where they came from.
/// </summary>
internal sealed class CloudWheelMenu : IClickableMenu
{
    /// <summary>How long the clouds take to go back once something was chosen.</summary>
    internal const int LeaveMs = 300;

    private const int GuardMs = 240;            // the click that opened the wheel does not choose anything
    private const int MedallionMs = 330;
    private const int FirstPetalMs = 130;
    private const int NextPetalMs = 28;
    private const int FlightMs = 140;
    private const int SwellMs = 190;
    private const int Pixel = CloudSheet.Pixel;
    private const int Puffs = 15;               // how far the puffs stick out of a body, more or less
    private const int Gap = 10;                 // between a picture and its words
    private const float Optical = 3f;           // the shaded belly of a cloud makes its middle look higher

    private const int Nothing = -1, Middle = 1000, Friends = 2000;

    /// <summary>One cloud of the wheel.</summary>
    private sealed class Petal
    {
        public Response? Answer;
        public Action? Own;                     // for the options that are not answers of the question
        public string Key = string.Empty, Name = string.Empty, Whole = string.Empty;
        public CloudText Words = null!;
        public CloudIcons.Look Look;
        public bool Checked, Left;
        public Rectangle Body;                  // picture and words, at rest
        public CloudSheet Sheet = null!;
        public float Swell;
        public bool Sang;
    }

    private readonly NPC _who;
    private readonly string _title;
    private readonly Response _last;            // what the question hears when nothing is chosen
    private readonly string? _back;             // what that answer says, when it is not a cloud of its own
    private readonly List<Petal> _petals = new();
    private readonly List<(NPC Npc, Rectangle Place)> _friends = new();
    private readonly Dictionary<string, CloudText> _hints = new(StringComparer.Ordinal);
    private readonly SkyKind _sky;
    private readonly CloudMood _clouds;
    private readonly CloudWheelMenu? _before;

    /// <summary>The clouds that lead from one wheel to the next, when they are too many for one.</summary>
    private const string More = "wheel_more", Back = "wheel_back";

    /// <summary>All the clouds of the question, in as many wheels as this window needs, and which one this is.</summary>
    private readonly List<List<Petal>> _wheels;
    private readonly int _wheel;

    private Vector2 _center;
    private float _scale = 4f;
    private int _picture = 48;
    private CloudText? _name;
    private Rectangle _hint;
    private CloudSheet _hintSheet = null!;
    private int _over = Nothing;
    private Point _mouse = new(-1, -1);
    private double _age;
    private int _face = CloudIcons.Neutral;
    private float _hop;
    private int _chosen = Nothing;
    private bool _answered;

    /// <summary>Whether another wheel comes right after this one, so the person in the middle does not go away.</summary>
    internal bool Continues { get; private set; }

    internal NPC Who => _who;

    /// <summary>From 0 to 1 while it opens.</summary>
    internal float Open => (float)Math.Clamp(_age / MedallionMs, 0, 1);

    /// <summary>The keys that can be chosen, for whoever wants to choose without a mouse.</summary>
    internal IEnumerable<string> Keys
    {
        get
        {
            foreach (Petal petal in _petals)
                yield return petal.Key;
            if (_back != null)
                yield return _last.responseKey;
        }
    }

    internal CloudWheelMenu(NPC who, string title, Response[] answers, bool everyAnswer, IReadOnlyList<(string Key, string Whole, Action Do)> extras, IReadOnlyList<NPC> friends, CloudWheelMenu? before)
        : base(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height)
    {
        _who = who;
        _title = title;
        _before = before;
        _sky = SkyDisc.Over(Game1.currentLocation);
        _clouds = SkyDisc.CloudsOf(_sky);
        if (before != null)
            _age = MedallionMs;

        // what is heard when nothing is chosen. With everyAnswer all of them have a cloud, and it is the one that can wait;
        // otherwise the last answer has no cloud, because going back to the middle is that answer
        _last = everyAnswer ? WayOut(answers) : answers[^1];
        _back = everyAnswer ? null : _last.responseText;
        for (int i = 0; i < answers.Length - (everyAnswer ? 0 : 1); i++)
            Add(answers[i].responseKey, answers[i].responseText, answers[i], null);
        foreach ((string key, string whole, Action act) in extras)
            Add(key, whole, null, act);
        foreach (NPC friend in friends)
            _friends.Add((friend, Rectangle.Empty));

        _wheels = Share(_petals);
        if (_wheels.Count > 1)
        {
            _petals.Clear();
            _petals.AddRange(_wheels[0]);
        }
        Arrange();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    /// <summary>The same question, with the clouds that had no room on the wheel before.</summary>
    private CloudWheelMenu(CloudWheelMenu before, int wheel)
        : base(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height)
    {
        (_who, _title, _last, _back, _sky, _clouds, _before) = (before._who, before._title, before._last, before._back, before._sky, before._clouds, before);
        (_wheels, _wheel, _age) = (before._wheels, wheel, MedallionMs);
        _friends.AddRange(before._friends);
        foreach (Petal petal in _wheels[wheel])
        {
            (petal.Sang, petal.Swell) = (false, 0f);
            _petals.Add(petal);
        }
        Arrange();
        if (Game1.options.SnappyMenus)
            snapToDefaultClickableComponent();
    }

    /// <summary>How many clouds this window has room for; none when it is too small for a wheel.</summary>
    internal static int Room()
    {
        (int wide, int tall) = PhoneScreen.View(PhoneScreen.Size);
        return wide < 800 ? 0 : Math.Max(0, (tall - 110) / 58) * 2;
    }

    /// <summary>What the question hears when nothing is chosen: nobody is told no by mistake if they can wait.</summary>
    private static Response WayOut(Response[] answers) =>
        Array.Find(answers, static answer => answer.responseKey is "later" || answer.responseKey.StartsWith("defer", StringComparison.Ordinal))
        ?? Array.Find(answers, static answer => answer.responseKey.StartsWith("keep_", StringComparison.Ordinal)) ?? answers[^1];

    /// <summary>What is not asked for every day: it is the first to go to the next wheel when there are too many clouds.</summary>
    private static bool IsForLater(string key) => key is "pick_child_farm_zone" or "place_child_coop" or "place_child_barn" or "edit_child_appearance" or "child_cottage_talk"
        or "spouse_family_hub" or "sky" or "wear" or "race" or "kart" || key.StartsWith("game_", StringComparison.Ordinal);

    /// <summary>A phone has room for fewer clouds than some companions need. Then they go on several wheels, and a cloud leads from one to the next.</summary>
    private List<List<Petal>> Share(List<Petal> all)
    {
        int room = Math.Max(4, Room());
        if (all.Count <= room)
            return new List<List<Petal>> { new(all) };
        List<Petal> rest = all.OrderBy(static petal => IsForLater(petal.Key)).ToList();     // the order of the others stays
        int often = rest.Count(static petal => !IsForLater(petal.Key));
        var wheels = new List<List<Petal>>();
        while (rest.Count > 0)
        {
            int many = Math.Min(rest.Count, room - 1);
            if (wheels.Count == 0 && often >= 4)
                many = Math.Min(many, often);
            wheels.Add(rest.GetRange(0, many));
            rest.RemoveRange(0, many);
        }
        for (int i = 0; i < wheels.Count; i++)
            wheels[i].Add(i < wheels.Count - 1 ? Make(More, I18n.Get("hatcloud.talk.more"), null, null) : Make(Back, I18n.Get("menu.back"), null, null));
        return wheels;
    }

    private void Add(string key, string text, Response? answer, Action? act)
    {
        Petal petal = Make(key, text, answer, act);
        // a hug comes right after a talk; the rest, in the order they were asked
        if (key == "affection" && _petals.Count > 0)
            _petals.Insert(1, petal);
        else
            _petals.Add(petal);
    }

    private Petal Make(string key, string text, Response? answer, Action? act)
    {
        bool marked = text.StartsWith("\u2713", StringComparison.Ordinal);
        string whole = marked ? text[1..].TrimStart() : text;
        string lookKey = key == "follow_toggle" && CloudWheel.IsFollowing(_who) ? "wait" : key;
        if (!CloudIcons.TryLook(lookKey, out CloudIcons.Look look))
            look = new CloudIcons.Look(string.Empty, "own:talk");

        string name = whole;
        if (look.Name.Length > 0)
        {
            string shortKey = "wheel." + look.Name, found = I18n.Get(shortKey);
            if (!string.Equals(found, shortKey, StringComparison.Ordinal))
                name = found;
        }
        if (name.EndsWith("...", StringComparison.Ordinal))
            name = name[..^3];

        return new Petal { Answer = answer, Own = act, Key = key, Name = name, Whole = whole, Look = look, Checked = marked };
    }

    // ------------------------------------------------------------------ where everything goes
    private void Arrange()
    {
        (xPositionOnScreen, yPositionOnScreen, width, height) = (0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height);
        // on a phone the wheel keeps its size at any zoom; on a computer these are the same numbers
        (int w, int h) = PhoneScreen.View(PhoneScreen.Size);

        // the friends one can talk to instead, in the corner
        for (int i = 0; i < _friends.Count; i++)
            _friends[i] = (_friends[i].Npc, new Rectangle(30 + i * 74, h - 86, 60, 60));

        // the words at the bottom: the question, or all that the option under the cursor says
        int widest = Math.Min(w - 2 * (70 + _friends.Count * 74), 860);
        float longest = 120f, tallest = 0f;
        _hints.Clear();
        foreach (string text in AllHints())
        {
            CloudText words = CloudText.Fit(Game1.smallFont, text, widest);
            _hints[text] = words;
            longest = Math.Max(longest, words.Width);
            tallest = Math.Max(tallest, words.Height);
        }
        int hintHeight = Math.Max(40, Round((int)tallest + 16));
        _hint = new Rectangle((w - (int)longest) / 2, h - 32 - hintHeight, (int)longest, hintHeight);

        // the medallion
        int floor = _hint.Y - 34, room = floor - 12;
        _scale = w >= 1600 && room >= 116 * 5 ? 5f : w >= 1200 && room >= 116 * 4 ? 4f : room >= 114 * 3 ? 3f : 2f;
        _center = new Vector2(w / 2, 12 + room / 2 - 4 * _scale);
        _name = null;

        // the clouds: half on each side, on a curve around it
        int left = (_petals.Count + 1) / 2;
        foreach (int side in new[] { 48, 32 })
        {
            _picture = side;
            bool fits = Column(0, left, true, room, floor);
            fits &= Column(left, _petals.Count, false, room, floor);
            if (fits)
                break;
        }

        Refresh();
        Connect(left);
    }

    /// <summary>Asks for the painted clouds again: those nobody asks for in a while are thrown away.</summary>
    private void Refresh()
    {
        _hintSheet = CloudSpeech.SheetFor(new Point((_hint.Width + 24) / Pixel, _hint.Height / Pixel), _clouds, 1);
        foreach (Petal petal in _petals)
            petal.Sheet = CloudSpeech.SheetFor(new Point(petal.Body.Width / Pixel, petal.Body.Height / Pixel), petal.Look.Mood, petal.Key.Length % 3);
    }

    private IEnumerable<string> AllHints()
    {
        yield return _title;
        if (_back != null)
            yield return _back;
        foreach (Petal petal in _petals)
            yield return petal.Whole;
        foreach (var friend in _friends)
            yield return friend.Npc.displayName;
    }

    /// <summary>Lays one side out from top to bottom. False when it had to be squeezed more than clouds allow.</summary>
    private bool Column(int from, int to, bool left, int room, int floor)
    {
        int count = to - from;
        if (count <= 0)
            return true;

        var heights = new int[count];
        float used = 0f;
        for (int i = 0; i < count; i++)
        {
            Petal petal = _petals[from + i];
            petal.Left = left;
            int most = Math.Max(90, (int)(_center.X - CloudMedallion.Reach * _scale - 22f) - _picture - Gap - 24 - Puffs - 14);
            petal.Words = CloudText.Fit(Game1.smallFont, petal.Name, most);
            heights[i] = Round((int)Math.Max(_picture - 4, petal.Words.Height + 16));
            used += heights[i] + Puffs * 2 - 2;
        }

        float gap = count > 1 ? Math.Clamp((room - used) / (count - 1), -14f, 6f * _scale - 10f) : 0f;
        float all = used + gap * (count - 1);
        float y = Math.Clamp(_center.Y + 3f * _scale - all / 2f, 10f, Math.Max(10f, floor - all));
        float reach = Math.Max(CloudMedallion.Reach * _scale + 30f, all / 2f + 30f);
        for (int i = 0; i < count; i++)
        {
            Petal petal = _petals[from + i];
            int body = Round(_picture + Gap + (int)petal.Words.Width + 14);
            float middle = y + Puffs + heights[i] / 2f;
            int near = (int)(_center.X + (left ? -1f : 1f) * Away(middle - _center.Y, heights[i] / 2f + Puffs, reach));
            petal.Body = new Rectangle(left ? near - body : near, (int)(y + Puffs), body, heights[i]);
            y += heights[i] + Puffs * 2 - 2 + gap;
        }
        return used <= room + 14 * (count - 1);
    }

    private static int Round(int pixels) => (pixels + Pixel - 1) / Pixel * Pixel;

    /// <summary>How far from the middle a cloud has to be, at this height, to leave the medallion free.</summary>
    private float Away(float dy, float half, float reach)
    {
        float ring = CloudMedallion.Reach * _scale;
        float curve = ring * MathF.Sqrt(Math.Max(0f, 1f - dy * dy / (reach * reach)));
        // the wreath itself, at the closest edge of the cloud
        float edge = Math.Max(0f, Math.Abs(dy) - half);
        curve = Math.Max(curve, edge < ring ? MathF.Sqrt(ring * ring - edge * edge) : 0f);
        if (dy + half > CloudMedallion.Bank.Top * _scale && dy - half < CloudMedallion.Bank.Bottom * _scale)
            curve = Math.Max(curve, 55f * _scale);
        return curve + Puffs + 6f;
    }

    private void Connect(int left)
    {
        allClickableComponents = new List<ClickableComponent>();
        float size = PhoneScreen.Size;
        int right = _petals.Count - left;
        for (int i = 0; i < _petals.Count; i++)
        {
            bool isLeft = i < left;
            int row = isLeft ? i : i - left, rows = isLeft ? left : right;
            allClickableComponents.Add(new ClickableComponent(PhoneScreen.Out(_petals[i].Body, size), _petals[i].Key)
            {
                myID = i,
                upNeighborID = row > 0 ? i - 1 : -1,
                downNeighborID = row < rows - 1 ? i + 1 : _friends.Count > 0 ? Friends : -1,
                leftNeighborID = isLeft ? -1 : Middle,
                rightNeighborID = isLeft ? Middle : -1
            });
        }
        int r = (int)(34 * _scale);
        allClickableComponents.Add(new ClickableComponent(PhoneScreen.Out(new Rectangle((int)_center.X - r, (int)_center.Y - r, r * 2, r * 2), size), "middle")
        {
            myID = Middle,
            leftNeighborID = left > 0 ? left / 2 : -1,
            rightNeighborID = right > 0 ? left + right / 2 : -1,
            downNeighborID = _friends.Count > 0 ? Friends : -1
        });
        for (int i = 0; i < _friends.Count; i++)
        {
            allClickableComponents.Add(new ClickableComponent(PhoneScreen.Out(_friends[i].Place, size), "friend")
            {
                myID = Friends + i,
                leftNeighborID = i > 0 ? Friends + i - 1 : -1,
                rightNeighborID = i < _friends.Count - 1 ? Friends + i + 1 : -1,
                upNeighborID = left > 0 ? left - 1 : Middle
            });
        }
    }

    public override void snapToDefaultClickableComponent()
    {
        currentlySnappedComponent = getComponentWithID(0);
        snapCursorToCurrentSnappedComponent();
    }

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) => Arrange();

    // ------------------------------------------------------------------ the life of the wheel
    private double Landing(int petal) => (_before == null ? FirstPetalMs : MedallionMs + 40) + petal * NextPetalMs + FlightMs;

    public override void update(GameTime time)
    {
        base.update(time);
        double before = _age;
        _age += time.ElapsedGameTime.TotalMilliseconds;
        float step = 1f - MathF.Exp(-(float)time.ElapsedGameTime.TotalMilliseconds * 0.018f);
        for (int i = 0; i < _petals.Count; i++)
        {
            Petal petal = _petals[i];
            petal.Swell += ((i == _over ? 1f : 0f) - petal.Swell) * step;
            if (!petal.Sang && _age >= Landing(i))
            {
                petal.Sang = true;
                if (i % 2 == 0)
                    Sound("dwop", 900 + i * 90, 0.28f);
            }
        }
        if ((int)(_age / 5000) != (int)(before / 5000))
            Refresh();
        _hop *= MathF.Exp(-(float)time.ElapsedGameTime.TotalMilliseconds * 0.012f);
        if (before == 0 && _before == null)
            Sound("shwip", 1000, 0.6f);
    }

    /// <summary>A quiet sound at a pitch of its own, 1200 being the sound as it was recorded.</summary>
    private static void Sound(string cue, int pitch, float volume) => LiveSound.Once(cue, volume, Math.Clamp(pitch, 0, 2400));

    /// <summary>What is under a point of the interface.</summary>
    private int At(int x, int y)
    {
        float size = PhoneScreen.Size;
        (x, y) = (PhoneScreen.In(x, size), PhoneScreen.In(y, size));
        for (int i = 0; i < _petals.Count; i++)
        {
            Rectangle body = _petals[i].Body;
            body.Inflate(Puffs - 3, Puffs - 5);
            if (body.Contains(x, y) && _age >= Landing(i))
                return i;
        }
        for (int i = 0; i < _friends.Count; i++)
        {
            if (_friends[i].Place.Contains(x, y))
                return Friends + i;
        }
        return Vector2.DistanceSquared(new Vector2(x, y), _center) < 38f * 38f * _scale * _scale ? Middle : Nothing;
    }

    private void Point(int over)
    {
        if (over == _over)
            return;
        _over = over;
        int face = over >= 0 && over < _petals.Count ? _petals[over].Look.Face : CloudIcons.Neutral;
        if (face == CloudIcons.Love && !CloudWheel.IsRomantic(_who))
            face = CloudIcons.Happy;
        if (face != _face)
        {
            _face = face;
            _hop = 2.4f;
        }
        if (over >= 0 && over < _petals.Count)
            Sound("toyPiano", Scale[over % Scale.Length], 0.32f);
        else if (over >= Friends)
            Sound("toyPiano", 1500, 0.32f);
    }

    /// <summary>Five notes that always sound well together: going over the clouds plays a tune.</summary>
    private static readonly int[] Scale = { 600, 800, 1000, 1300, 1500, 1800, 2000, 2200, 2000, 1800, 1500, 1300, 1000, 800 };

    public override void performHoverAction(int x, int y)
    {
        // a choice made with the keys stays until the mouse really moves
        if (_mouse.X == x && _mouse.Y == y && _over != Nothing)
            return;
        _mouse = new Point(x, y);
        Point(At(x, y));
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        if (_age >= GuardMs)
            Take(At(x, y));
    }

    public override void receiveRightClick(int x, int y, bool playSound = true)
    {
        if (_age >= GuardMs)
            Take(Middle);
    }

    public override void receiveGamePadButton(Buttons b)
    {
        if (_friends.Count > 0 && b is Buttons.LeftShoulder or Buttons.RightShoulder)
        {
            Take(Friends + (b == Buttons.LeftShoulder ? _friends.Count - 1 : 0));
            return;
        }
        base.receiveGamePadButton(b);
    }

    public override void receiveKeyPress(Keys key)
    {
        if (_age < GuardMs)
            return;
        int digit = key is >= Microsoft.Xna.Framework.Input.Keys.D0 and <= Microsoft.Xna.Framework.Input.Keys.D9 ? key - Microsoft.Xna.Framework.Input.Keys.D0
            : key is >= Microsoft.Xna.Framework.Input.Keys.NumPad0 and <= Microsoft.Xna.Framework.Input.Keys.NumPad9 ? key - Microsoft.Xna.Framework.Input.Keys.NumPad0 : -1;
        if (digit >= 0)
        {
            int at = digit == 0 ? 9 : digit - 1;
            if (at < _petals.Count)
                Take(at);
            return;
        }
        if (key == Microsoft.Xna.Framework.Input.Keys.Escape || Game1.options.doesInputListContain(Game1.options.menuButton, key))
        {
            Take(Middle);
            return;
        }
        if (_friends.Count > 0 && key is Microsoft.Xna.Framework.Input.Keys.Tab or Microsoft.Xna.Framework.Input.Keys.Q)
        {
            Take(Friends);
            return;
        }
        if (Game1.options.SnappyMenus)
        {
            base.receiveKeyPress(key);
            if (currentlySnappedComponent != null)
                Point(currentlySnappedComponent.myID);
            return;
        }
        if (key is Microsoft.Xna.Framework.Input.Keys.Enter or Microsoft.Xna.Framework.Input.Keys.Space || Game1.options.doesInputListContain(Game1.options.actionButton, key))
        {
            if (_over != Nothing)
                Take(_over);
            return;
        }

        bool Means(InputButton[] keys, Keys arrow) => key == arrow || Game1.options.doesInputListContain(keys, key);
        int from = _over is Nothing or >= Friends ? Middle : _over;
        ClickableComponent? here = getComponentWithID(from);
        if (here == null)
            return;
        int next = Means(Game1.options.moveUpButton, Microsoft.Xna.Framework.Input.Keys.Up) ? (from == Middle ? 0 : here.upNeighborID)
            : Means(Game1.options.moveDownButton, Microsoft.Xna.Framework.Input.Keys.Down) ? (from == Middle ? here.leftNeighborID : here.downNeighborID)
            : Means(Game1.options.moveLeftButton, Microsoft.Xna.Framework.Input.Keys.Left) ? here.leftNeighborID
            : Means(Game1.options.moveRightButton, Microsoft.Xna.Framework.Input.Keys.Right) ? here.rightNeighborID : -1;
        if (next >= 0)
            Point(next);
    }

    /// <summary>Chooses by key, as an answer of the question would.</summary>
    internal bool TakeKey(string key)
    {
        int at = _petals.FindIndex(p => p.Key == key);
        if (at < 0 && !_answered && _wheels.SelectMany(static wheel => wheel).FirstOrDefault(p => p.Key == key) is { } far)
        {
            Choose(far);
            return true;
        }
        if (at < 0 && _last.responseKey == key)
            at = Middle;
        if (at < 0)
            return false;
        Take(at);
        return true;
    }

    private void Take(int what)
    {
        if (_answered || what == Nothing)
            return;
        if (what == Middle)
        {
            Game1.playSound("bigDeSelect");
            Continues = _last.responseKey == "back" || _petals.Exists(p => p.Key is "oak" or "fetch_wood");
            Close(_last, null);
            return;
        }
        if (what >= Friends)
        {
            NPC friend = _friends[what - Friends].Npc;
            Game1.playSound("shwip");
            Close(_last, () => CloudWheel.OpenFor(friend));
            return;
        }

        _chosen = what;
        if (_petals[what].Key is More or Back)
            Turn();
        else
            Choose(_petals[what]);
    }

    private void Choose(Petal petal)
    {
        Continues = CloudWheel.OpensAnother(petal.Key);
        Game1.playSound("smallSelect");
        Sound("dwop", 1500, 0.8f);
        Close(petal.Answer ?? _last, petal.Own);
    }

    /// <summary>The question stays open and only the clouds change.</summary>
    private void Turn()
    {
        _answered = true;
        Continues = true;
        Game1.playSound("smallSelect");
        Sound("dwop", 1500, 0.8f);
        Game1.activeClickableMenu = new CloudWheelMenu(this, (_wheel + 1) % _wheels.Count);
    }

    private void Close(Response answer, Action? after)
    {
        _answered = true;
        CloudWheel.Leave(this);
        exitThisMenuNoSound();
        Game1.dialogueUp = false;
        Game1.currentSpeaker = null;
        if (!Game1.isWarping)
            Game1.player.CanMove = true;
        Game1.player.movementDirections.Clear();

        Game1.currentLocation.answerDialogue(answer);
        after?.Invoke();
    }

    /// <summary>Closed by somebody else: the question is over without an answer.</summary>
    protected override void cleanupBeforeExit()
    {
        if (!_answered)
        {
            _answered = true;
            Game1.dialogueUp = false;
            if (Game1.currentLocation != null)
                Game1.currentLocation.afterQuestion = null;
            if (!Game1.isWarping && !Game1.eventUp)
                Game1.player.CanMove = true;
        }
        base.cleanupBeforeExit();
    }

    // ------------------------------------------------------------------ drawing
    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    public override void draw(SpriteBatch b)
    {
        double now = Now;
        float open = Open, size = PhoneScreen.Size;
        CloudVeil.Draw(b, _sky, open, now);
        PhoneScreen.Open(b, size);
        if (_before != null && _age - MedallionMs < LeaveMs)
            _before.DrawPetalsLeaving(b, _age - MedallionMs, now);

        DrawMiddle(b, open, 1f, now);
        for (int i = 0; i < _petals.Count; i++)
        {
            if (i != _over)
                DrawPetal(b, i, now);
        }
        if (_over >= 0 && _over < _petals.Count)
            DrawPetal(b, _over, now);

        float words = (float)Math.Clamp((_age - (_before == null ? 200 : MedallionMs)) / 160, 0, 1);
        DrawHint(b, words, now);
        DrawFriends(b, words, now);
        PhoneScreen.Close(b, size);
        drawMouse(b);
    }

    private void DrawMiddle(SpriteBatch b, float open, float strength, double now)
    {
        CloudMedallion.Draw(b, _who, _face, _sky, _clouds, _center, _scale, open, strength, now, _hop);
        if (open < 0.8f)
            return;

        // the name and the hearts, on the bank
        float shown = strength * Math.Clamp((open - 0.8f) / 0.2f, 0f, 1f);
        string name = _who.displayName ?? _who.Name;
        SpriteFont font = _scale >= 4f && Game1.dialogueFont.MeasureString(name).X < 80f * _scale ? Game1.dialogueFont : Game1.smallFont;
        _name ??= CloudText.Fit(font, name, 2000);
        int hearts = CloudWheel.Hearts(_who, out int most);
        Rectangle bank = CloudMedallion.Bank;
        float middle = _center.Y + (bank.Y + bank.Height / 2f) * _scale - Optical;
        float size = _scale >= 4f && most * 24 < 84f * _scale ? 3f : 2f, row = most > 0 ? 6f * size + 8f : 0f;
        _name.Draw(b, new Vector2(_center.X, middle - row / 2f), CloudMoods.Ink(_clouds).Text * shown);

        float each = 8f * size, x = MathF.Round(_center.X - most * each / 2f), y = MathF.Round(middle + (_name.Height + row) / 2f - 6f * size);
        for (int i = 0; i < most; i++)
        {
            var source = new Rectangle(i < hearts ? 211 : 218, 428, 7, 6);
            float jump = i < hearts ? MathF.Max(0f, MathF.Sin((float)now * 0.005f - i * 0.5f)) * 1.8f : 0f;
            b.Draw(Game1.mouseCursors, new Vector2(x + i * each + size / 2f, y - jump), source, Color.White * shown, 0f, Vector2.Zero, size, SpriteEffects.None, 1f);
        }
    }

    private void DrawPetal(SpriteBatch b, int i, double now)
    {
        Petal petal = _petals[i];
        double since = _age - Landing(i);
        if (since < -FlightMs)
            return;

        var home = new Vector2(petal.Body.Center.X, petal.Body.Center.Y);
        if (since < 0)
        {
            float k = (float)(1 + since / FlightMs);
            DrawPuff(b, petal, 1f - (1f - k) * (1f - k), 1f);
            return;
        }

        home.Y += MathF.Sin((float)now * 0.0017f + i * 1.3f) * 2f;
        Rectangle source = since < SwellMs ? petal.Sheet.Birth((int)(since / SwellMs * CloudSheet.BirthFrames)) : petal.Sheet.Breath((int)(now / 220) + i);
        float size = Pixel * (1f + 0.07f * petal.Swell);
        var origin = new Vector2(source.Width / 2f, source.Height / 2f);
        if (petal.Swell > 0.4f)
            CloudWeather.Behind(b, petal.Look.Mood, petal.Body, 1f, petal.Swell, now);
        b.Draw(petal.Sheet.Texture, home + new Vector2(4f, 8f + 3f * petal.Swell), source, Color.Black * 0.22f, 0f, origin, size, SpriteEffects.None, 1f);
        b.Draw(petal.Sheet.Texture, home, source, Color.Lerp(new Color(232, 232, 244), Color.White, petal.Swell), 0f, origin, size, SpriteEffects.None, 1f);
        if (since < SwellMs * 0.55)
            return;

        Inside(b, petal, i, home, Color.White * (float)Math.Clamp((since - SwellMs * 0.55) / 90, 0, 1), now);
        if (petal.Swell > 0.6f)
            CloudWeather.InFront(b, petal.Look.Mood, petal.Body, 1f, (petal.Swell - 0.6f) / 0.4f, now, i + 3);
    }

    /// <summary>The picture on the side of the medallion and the words on the outside.</summary>
    private void Inside(SpriteBatch b, Petal petal, int i, Vector2 home, Color tint, double now)
    {
        float side = petal.Left ? 1f : -1f, grown = 1f + 0.07f * petal.Swell;
        float x = home.X + side * (petal.Body.Width / 2f - _picture / 2f - 1f) * grown;
        float turn = MathF.Sin((float)now * 0.011f) * 0.13f * petal.Swell;
        CloudIcons.Draw(b, petal.Look.Picture, new Vector2(x, home.Y - Optical - 5f * petal.Swell * MathF.Abs(MathF.Sin((float)now * 0.006f))), _picture, tint, 1f + 0.14f * petal.Swell, turn);
        if (petal.Checked)
            CloudBits.Draw(b, CloudBit.Check, new Vector2(x - side * (_picture / 2f - 4f), home.Y - _picture / 2f + 4f), tint, 3f);
        if (i < 10 && !Game1.options.SnappyMenus && !PhoneScreen.IsPhone)      // the number that chooses it, for whoever has a keyboard
            CloudBits.Draw(b, (CloudBit)((int)CloudBit.Key0 + (i + 1) % 10), new Vector2(x + side * (_picture / 2f + 7f), home.Y + petal.Body.Height / 2f - 3f), tint, 2f);

        float words = petal.Body.Width - _picture - Gap;
        petal.Words.Draw(b, new Vector2(home.X - side * (petal.Body.Width / 2f - words / 2f), home.Y - Optical), CloudMoods.Ink(petal.Look.Mood).Text * (tint.A / 255f));
    }

    /// <summary>A cloud on its way between the medallion and its place: only a puff yet.</summary>
    private void DrawPuff(SpriteBatch b, Petal petal, float along, float strength)
    {
        Vector2 at = Vector2.Lerp(_center, new Vector2(petal.Body.Center.X, petal.Body.Center.Y), along);
        at.Y -= MathF.Sin(along * MathF.PI) * 22f;
        Rectangle puff = petal.Sheet.Tail(0);
        b.Draw(petal.Sheet.Texture, at, puff, Color.White * strength, along * 1.5f, new Vector2(puff.Width / 2f, puff.Height / 2f), Pixel * (0.8f + along * 0.8f), SpriteEffects.None, 1f);
    }

    private void DrawHint(SpriteBatch b, float strength, double now)
    {
        if (strength <= 0f)
            return;
        string text = _over switch
        {
            Middle => _back ?? _title,
            >= Friends => _friends[_over - Friends].Npc.displayName,
            >= 0 => _petals[_over].Whole,
            _ => _title
        };
        Rectangle source = _hintSheet.Breath((int)(now / 260));
        var center = new Vector2(_hint.Center.X, _hint.Center.Y + (1f - strength) * 24f);
        var origin = new Vector2(source.Width / 2f, source.Height / 2f);
        b.Draw(_hintSheet.Texture, center + new Vector2(4f, 8f), source, Color.Black * (0.2f * strength), 0f, origin, Pixel, SpriteEffects.None, 1f);
        b.Draw(_hintSheet.Texture, center, source, Color.White * strength, 0f, origin, Pixel, SpriteEffects.None, 1f);
        if (_hints.TryGetValue(text, out CloudText? words))
            words.Draw(b, center - new Vector2(0f, Optical), CloudMoods.Ink(_clouds).Text * strength);
    }

    private void DrawFriends(SpriteBatch b, float strength, double now)
    {
        for (int i = 0; i < _friends.Count; i++)
        {
            (NPC friend, Rectangle place) = _friends[i];
            bool over = _over == Friends + i;
            CloudMedallion.Draw(b, friend, over ? CloudIcons.Happy : CloudIcons.Neutral, _sky, _clouds, new Vector2(place.Center.X, place.Center.Y + MathF.Sin((float)now * 0.002f + i) * 2f), over ? 1.15f : 1f, strength, strength, now, over ? 1f : 0f);
        }
    }

    // ------------------------------------------------------------------ going away
    /// <summary>What is left of the wheel after it was closed: it is drawn over the world and nobody has to wait for it.</summary>
    internal void DrawLeaving(SpriteBatch b, double since, bool middleStays, double fading, double now)
    {
        float left = middleStays ? 1f : 1f - (float)Math.Clamp(fading / (LeaveMs * 0.8), 0, 1);
        float size = PhoneScreen.Size;
        CloudVeil.Draw(b, _sky, left, now);
        PhoneScreen.Open(b, size);
        DrawMiddle(b, left >= 1f ? 1f : 0.35f + left * 0.6f, left, now);
        DrawPetalsLeaving(b, since, now);
        PhoneScreen.Close(b, size);
        if (!Game1.displayHUD)
            drawMouse(b);                       // the game does not draw it while everything else is hidden
    }

    private void DrawPetalsLeaving(SpriteBatch b, double since, double now)
    {
        float t = (float)Math.Clamp(since / LeaveMs, 0, 1);
        if (t >= 1f)
            return;
        for (int i = 0; i < _petals.Count; i++)
        {
            Petal petal = _petals[i];
            if (_age < Landing(i))
                continue;
            var home = new Vector2(petal.Body.Center.X, petal.Body.Center.Y);
            if (i == _chosen)
            {
                Rectangle broken = petal.Sheet.Farewell((int)(t * CloudSheet.FarewellFrames));
                var origin = new Vector2(broken.Width / 2f, broken.Height / 2f);
                b.Draw(petal.Sheet.Texture, home, broken, Color.White * (1f - t * t), 0f, origin, Pixel * 1.07f, SpriteEffects.None, 1f);
                CloudIcons.Draw(b, petal.Look.Picture, new Vector2(petal.Left ? petal.Body.Right - _picture / 2f : petal.Body.X + _picture / 2f, home.Y - t * 46f), _picture, Color.White * (1f - t * t), 1.14f + t * 0.5f);
                CloudWeather.Burst(b, petal.Look.Mood, petal.Body, t, 1f);
                continue;
            }

            float mine = Math.Clamp(t * 1.5f - i % 5 * 0.08f, 0f, 1f);
            if (mine < 0.45f)
            {
                Rectangle smaller = petal.Sheet.Birth((int)((1f - mine / 0.45f) * (CloudSheet.BirthFrames - 1)));
                b.Draw(petal.Sheet.Texture, home, smaller, Color.White, 0f, new Vector2(smaller.Width / 2f, smaller.Height / 2f), Pixel, SpriteEffects.None, 1f);
            }
            else if (mine < 1f)
            {
                float k = (mine - 0.45f) / 0.55f;
                DrawPuff(b, petal, 1f - k * k, 1f - k * 0.5f);
            }
        }
    }
}
