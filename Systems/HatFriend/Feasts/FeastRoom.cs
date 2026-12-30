using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Characters;
using StardewValley.GameData;
using StardewValley.Locations;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.HatFriend.Feasts;

/// <summary>
/// A party that she gives in the yard for whoever plays here, on one of the great days of the real calendar. Each of them is another
/// story, with the people of this farm in it.
/// </summary>
internal sealed partial class FeastRoom : StageRoom
{
    internal const string SongCue = "juxxan.valleybuddies_feast_", ChimeCue = "juxxan.valleybuddies_chime";

    private static readonly Rectangle Clock = new(0, 0, 60, 118), Cake = new(61, 0, 72, 46), Tree = new(134, 0, 112, 138), Table = new(247, 0, 68, 44), Petals = new(0, 139, 116, 100),
        Letter = new(0, 240, 34, 24), Bulb = new(35, 240, 7, 10), Bow = new(268, 240, 13, 10);

    /// <summary>The five colours of the lights and of what hangs from the tree.</summary>
    private static readonly Color[] Tones = { new(255, 108, 104), new(255, 212, 96), new(112, 212, 236), new(196, 150, 255), new(255, 158, 200) };

    // where the garlands hang from
    private static readonly Vector2 PostA = new(153f, 30f), PostB = new(333f, 30f), Far = new(-78f, 16f);

    private const float YardX = 60f, YardFoot = 108f;

    /// <summary>Where she stands so that nobody covers her, and the middle of the sky that the house leaves free.</summary>
    private const float HostX = 80f, HostFoot = 148f, SkyX = 232f, SkyWide = 152f;

    // ------------------------------------------------------------------ who comes
    private enum Tie { Partner, Child, Grown, Friend }

    private sealed class Guest
    {
        internal Tie Tie;
        internal NPC? Who;
        internal Little? Small;
        internal Farmer? Other;
        internal string Name = string.Empty;

        /// <summary>A baby does not talk, and nobody puts words in the mouth of a friend who is playing too.</summary>
        internal bool CanTalk => Small is not { IsBaby: true } && (Other == null || Tie == Tie.Partner);
    }

    private readonly Feast _feast;
    private readonly int _year;
    private readonly bool _isLate, _isWithHer;
    private readonly HatHome _home;
    private readonly HatBody? _voice;
    private readonly HatLook _look = new();
    private readonly Farmer _me = Game1.player;
    private readonly List<Guest> _guests;
    private readonly Pet? _pet;
    private readonly FireShow _fires = new();
    private readonly bool _hadHud;

    /// <summary>It has been seen from beginning to end.</summary>
    internal bool IsHeld { get; private set; }

    /// <summary>The present that was chosen, if there was something to choose.</summary>
    internal Item? Chosen { get; private set; }

    /// <param name="isWithHer">On Valentine's Day: whether she is the one who has dinner, and not the waitress.</param>
    internal FeastRoom(Feast feast, int year, bool isLate, HatHome home, HatBody? voice, bool isWithHer = false)
    {
        (_feast, _year, _isLate, _home, _voice, _isWithHer) = (feast, year, isLate, home, voice, isWithHer);
        _guests = Invite(_me);
        _pet = _me.getPet();
        Tokens["cloudName"] = home.ShownName;
        Tokens["playerName"] = _me.Name;
        Tokens["year"] = year;
        _look.Hat = home.Hat.Length > 0 ? home.Hat : HatArt.Straw;
        _hadHud = Game1.displayHUD;
        Game1.displayHUD = false;
        Open();
        // two of the parties start in the dark, and nobody makes a sound
        if (feast is Feast.Birthday or Feast.NewYear)
            Silence();
        else
            StartSong(Song);
    }

    protected override string KeyOf(string key) => "hatcloud.feast." + key;

    private static string T(string key, object? tokens = null) => I18n.Get("hatcloud.feast." + key, tokens);

    protected override IEnumerable<Beat> Tale() => _feast switch
    {
        Feast.Birthday => Birthday(),
        Feast.Christmas => Christmas(),
        Feast.Valentine => _isWithHer ? DinnerWithHer() : DinnerForTwo(),
        Feast.Flowers => Flowers(),
        _ => NewYear()
    };

    protected override void Told() => IsHeld = true;

    protected override void Finish()
    {
        base.Finish();
        Game1.displayHUD |= _hadHud;
        StopSong();
    }

    // ------------------------------------------------------------------ the music
    private bool _sings;

    private string Song => SongCue + (_feast switch { Feast.Christmas => "christmas", Feast.Valentine => "dinner", _ => "party" });

    /// <summary>Not even the music of the valley.</summary>
    private void Silence()
    {
        _sings = true;
        Game1.changeMusicTrack("none", track_interruptable: false, MusicContext.MiniGame);
    }

    private void StartSong(string cue)
    {
        if (Game1.soundBank?.Exists(cue) != true)
            return;
        _sings = true;
        Game1.changeMusicTrack(cue, track_interruptable: false, MusicContext.MiniGame);
        _me.songsHeard.Remove(cue);
    }

    private void StopSong()
    {
        if (!_sings)
            return;
        _sings = false;
        Game1.stopMusicTrack(MusicContext.MiniGame);
    }

    // ------------------------------------------------------------------ the guests
    /// <summary>Whoever shares the life of the player, their children of all ages, and the friends that they see most until the yard looks full.</summary>
    private static List<Guest> Invite(Farmer me)
    {
        var all = new List<Guest>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        void Add(Guest guest)
        {
            if (names.Add(guest.Who?.Name ?? guest.Name))
                all.Add(guest);
        }

        static bool IsSeen(NPC? who) => who is { Sprite.Texture.IsDisposed: false };
        if (PartnerOf(me) is { } mate && IsSeen(mate))
            Add(new Guest { Tie = Tie.Partner, Who = mate, Name = mate.displayName });
        else if (me.team.GetSpouse(me.UniqueMultiplayerID) is { } id && Game1.getOnlineFarmers().FirstOrDefault(each => each.UniqueMultiplayerID == id) is { } other)
            Add(new Guest { Tie = Tie.Partner, Other = other, Name = other.Name });
        foreach (Child child in SmallOnes(me).Take(3))
        {
            if (IsSeen(child))
                Add(new Guest { Tie = Tie.Child, Small = Little.Of(child), Name = child.displayName });
        }
        foreach (NPC? grown in FamilyLife.Mine(me).Select(static child => FamilyLife.NpcOf(child)).Take(2))
        {
            if (IsSeen(grown))
                Add(new Guest { Tie = Tie.Grown, Who = grown, Name = grown!.displayName });
        }
        foreach (Farmer other in Game1.getOnlineFarmers())
        {
            // whoever plays with you is there too
            if (other.UniqueMultiplayerID != me.UniqueMultiplayerID && all.Count < 5)
                Add(new Guest { Tie = Tie.Friend, Other = other, Name = other.Name });
        }
        foreach (string name in me.friendshipData.Pairs.Where(static pair => pair.Value.Points >= 500).OrderByDescending(static pair => pair.Value.Points).Select(static pair => pair.Key))
        {
            if (all.Count >= 5)
                break;
            if (Game1.getCharacterFromName(name) is { IsVillager: true, IsInvisible: false } friend and not Child && IsSeen(friend) && friend.Sprite.SpriteWidth <= 32)
                Add(new Guest { Tie = Tie.Friend, Who = friend, Name = friend.displayName });
        }
        return all;
    }

    /// <summary>The small children of a farmer, wherever they are in the house.</summary>
    internal static IEnumerable<Child> SmallOnes(Farmer me) => Utility.getHomeOfFarmer(me) is { } house ? Childhood.ChildhoodModule.Mine(house, me) : Enumerable.Empty<Child>();

    /// <summary>Whom they are married to, or going out with.</summary>
    internal static NPC? PartnerOf(Farmer me)
    {
        if (me.getSpouse() is { } mate)
            return mate;
        string? date = me.friendshipData.Pairs.Where(static pair => pair.Value.IsDating()).OrderByDescending(static pair => pair.Value.Points).Select(static pair => pair.Key).FirstOrDefault();
        return date == null ? null : Game1.getCharacterFromName(date);
    }

    private Guest? The(Tie tie) => _guests.FirstOrDefault(guest => guest.Tie == tie && guest.CanTalk);

    private bool HasFamily => _guests.Any(static guest => guest.Tie != Tie.Friend);

    private readonly Dictionary<Guest, Body> _places = new();

    private Body PutGuest(Guest guest, float x, int facing, float foot)
    {
        Body body = guest.Small != null ? Put(guest.Small, x, facing, foot) : guest.Other != null ? Put(guest.Other, x, facing, foot) : Put(guest.Who!, x, facing, foot);
        return _places[guest] = body;
    }

    /// <summary>What somebody says: the neighbours that can be married have words of their own.</summary>
    private Beat SaysGuest(Guest guest, string moment, CloudMood mood = CloudMood.Sunny)
    {
        string role = guest.Tie switch { Tie.Partner => "partner", Tie.Child => "child", Tie.Grown => "grown", _ => "friend" }, own = $"{moment}.{guest.Who?.Name}";
        return Say(_places[guest], guest.Who != null && I18n.Has("hatcloud.feast." + own) ? own : $"{moment}.{role}", mood);
    }

    // ------------------------------------------------------------------ the yard
    private Body _her = null!, _you = null!;
    private bool _isNight = true;
    private double _litAt = -1;

    /// <summary>The yard at night, with the house of the player behind. Nothing is lit yet.</summary>
    private void AtTheYard(Season? season = null)
    {
        Go("stage_party_" + (season ?? Game1.season).ToString().ToLowerInvariant());
        _isNight = true;
        if (HouseOf(_me) is { } house)
            Things.Add(new Thing { Paint = (b, foot, _) => PaintHouse(b, foot, house), X = YardX, Foot = YardFoot });
        // in front of the house and behind everybody
        Things.Add(new Thing { Paint = PaintGarlands, X = 160f, Foot = YardFoot + 1f });
        if ((season ?? Game1.season) == Season.Winter)
            (Falls, FallsIn) = (CloudBit.FlakeSmall, new Color(226, 234, 255));
    }

    private static Building? HouseOf(Farmer me)
    {
        Farm farm = Game1.getFarm();
        GameLocation home = Utility.getHomeOfFarmer(me);
        return home is Cabin ? farm.buildings.FirstOrDefault(each => ReferenceEquals(each.GetIndoors(), home)) : farm.GetMainFarmHouse();
    }

    private void PaintHouse(SpriteBatch b, Vector2 foot, Building house)
    {
        if (house.texture?.Value is not { IsDisposed: false } picture)
            return;
        Rectangle piece = house.getSourceRect();
        float size = piece.Width > 176 ? Px * 176f / piece.Width : Px;
        b.Draw(picture, Whole(foot), piece, _litAt >= 0 ? new Color(142, 132, 184) : new Color(100, 104, 160), 0f, new Vector2(piece.Width / 2f, piece.Height), size, SpriteEffects.None, 1f);
        DuoInk.Soft(b, foot - new Vector2(0f, 14f * Px), 78f * Px, 58f * Px, new Color(255, 190, 110), 0.30f);
    }

    private Body PutHer(float x, float foot, string eyes = "open", string mouth = "smile", string? arms = null)
    {
        _look.Wear(eyes, mouth, arms);
        return _her = Put(PaintHer, _voice, x, foot, 50f);
    }

    /// <summary>How high she is over her feet, how much she leans, and how full her cheeks are.</summary>
    private float _high = 3f, _turn, _cheeks;
    private double _tipsAt = -10000;

    private void PaintHer(SpriteBatch b, Vector2 feet, Body who)
    {
        float size = MathF.Max(2f, MathF.Round(1.5f * Px)), sway = MathF.Sin((float)Age / 430f) * 1.4f, tip = Age - _tipsAt is var since and < 700 ? MathF.Sin((float)since / 700f * MathF.PI * 4f) * 0.16f * (1f - (float)since / 700f) : 0f;
        string mouth = _look.Mouth;
        if (IsTalking && _isSheTalking && mouth is not ("laugh" or "ah"))
            _look.Mouth = (int)(Age / 105) % 2 == 0 ? "a" : mouth == "o" ? "oh" : mouth;
        Vector2 at = feet - new Vector2(0f, (_high + sway) * Px);
        if (_petals > 0f)
            PaintPetals(b, at);
        HatArt.Draw(b, _look, at, size, Age, 1f, who.Strength, _turn + tip, new Vector2(1f + _cheeks, 1f - _cheeks * 0.3f));
        _look.Mouth = mouth;
        if (_hasBow)
            b.Draw(PartyBits, Whole(at - new Vector2(0f, 8.5f * size)), Bow, Color.White, 0f, new Vector2(6.5f, 5f), Px, SpriteEffects.None, 1f);
    }

    private bool _isSheTalking, _hasBow;

    /// <summary>She says something, with a face for it.</summary>
    private Beat Hers(string key, string eyes = "open", string mouth = "smile", string? arms = null, CloudMood mood = CloudMood.Sunny, bool hops = true)
    {
        _look.Wear(eyes, mouth, arms);
        _isSheTalking = true;
        Beat beat = Say(_her, key, mood, hops);
        return beat;
    }

    private static Texture2D PartyBits => WardrobeModule.Art("assets/clouds/party_bits.png");

    private Thing PutBit(Rectangle piece, float x, float foot, bool isHidden = false)
    {
        var thing = new Thing { Sheet = PartyBits, Piece = piece, X = x, Foot = foot, Wide = piece.Width, Tall = piece.Height, IsHidden = isHidden };
        Things.Add(thing);
        return thing;
    }

    /// <summary>The lights go on one after another, from the house to the end of the yard.</summary>
    private void LightUp()
    {
        _litAt = Age;
        LiveSound.Once("toolCharge", 0.5f, 1500);
    }

    /// <summary>Everybody jumps a little, each at their own time.</summary>
    private void Cheer(bool isLoud = true)
    {
        int i = 0;
        foreach (Body who in People)
            who.HopAt = Age + i++ * 45 % 260;
        if (isLoud)
            LiveSound.Once(Games.DanceGame.ApplauseCue, 0.5f);
    }

    private readonly List<(Vector2 At, Vector2 Way, Color Tone, double Born)> _papers = new();

    /// <summary>Little papers of all colours, that fall slowly.</summary>
    private void Throw(float x, float y, int many = 46)
    {
        for (int i = 0; i < many; i++)
        {
            float way = -MathF.PI * (0.12f + 0.76f * Hash(i, 71) / 65535f), force = 40f + 74f * Hash(i, 73) / 65535f;
            _papers.Add((new Vector2(x, y), new Vector2(MathF.Cos(way), MathF.Sin(way)) * force, Tones[i % Tones.Length], Age));
        }
    }

    private void DrawPapers(SpriteBatch b)
    {
        for (int i = _papers.Count - 1; i >= 0; i--)
        {
            (Vector2 from, Vector2 way, Color tone, double born) = _papers[i];
            float s = (float)(Age - born) / 1000f, slow = 1f - MathF.Exp(-s * 2.6f);
            if (s > 4.2f)
            {
                _papers.RemoveAt(i);
                continue;
            }
            Vector2 at = from + way * (slow / 1.15f) + new Vector2(MathF.Sin(s * 3.1f + i) * 5f * MathF.Min(1f, s), 17f * s * MathF.Min(1f, s) + (s > 1f ? (s - 1f) * 9f : 0f));
            bool isTurned = (int)(s * 7f + i) % 2 == 0;
            Fill(b, MathF.Round(at.X), MathF.Round(at.Y), isTurned ? 2f : 1f, isTurned ? 1f : 2f, tone * Math.Min(1f, (4.2f - s) * 1.4f));
        }
    }

    // ------------------------------------------------------------------ party hats
    private bool _hasHats, _isChristmas;

    protected override void Adorn(SpriteBatch b, Body who, Vector2 feet, int step)
    {
        if (!_hasHats || who.Paint != null)
            return;
        float size = 2f * Px;
        Vector2 brim;
        if (who.Me != null)
        {
            if (who.Me.hat.Value != null)
                return;
            // the game itself puts the hats of a farmer there
            brim = feet + new Vector2(0f, -25f + (who.Me.IsMale ? 0f : 1f)) * size;
        }
        else
        {
            Texture2D? sheet = who.Small?.Sheet ?? who.Who?.Sprite?.Texture;
            if (sheet == null || who.Who != null && WardrobeModule.Wearing(who.Who.Name, WearSlot.Hat) != null)
                return;
            Rectangle piece;
            if (who.Small is { } small)
            {
                piece = small.Piece(who.Facing, step, Age, who.IsCarrying, isStill: step == 0);
            }
            else
            {
                int wide = who.Who!.Sprite.SpriteWidth, tall = who.Who.Sprite.SpriteHeight, side = who.Facing switch { 0 => 2, 1 => 1, 3 => 3, _ => 0 };
                piece = new Rectangle(step * wide, side * tall, wide, tall);
            }
            Point head = Heads.Of(sheet, piece);
            brim = feet + new Vector2(head.X - piece.Width / 2f, head.Y - piece.Height + (who.Small is { IsBaby: true } ? 1f : 3f)) * size;
        }
        string id = _isChristmas ? "(H)25" : "(H)" + (57 + (People.IndexOf(who) & 0xFF) % 3);
        var data = ItemRegistry.GetDataOrErrorItem(id);
        Rectangle source = data.GetSourceRect();
        int row = who.Facing switch { 1 => 20, 3 => 40, 0 => 60, _ => 0 };
        b.Draw(data.GetTexture(), Whole(brim), new Rectangle(source.X, source.Y + row, 20, 20), Color.White * who.Strength, 0f, new Vector2(10f, _isChristmas ? 13f : 12f), size, SpriteEffects.None, 1f);
    }

    // ------------------------------------------------------------------ what is behind and in front
    protected override void Beyond(SpriteBatch b)
    {
        if (!_isNight)
            return;
        // the sky moves less than the ground when everybody looks up
        float down = -110f + Lift * 0.6f - Lift;
        b.Draw(WardrobeModule.Art("assets/evening/stage_party_sky.png"), Whole(Spot(-80f, down)), null, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        for (int i = 0; i < 22; i++)
        {
            float shine = MathF.Sin((float)Age * 0.0012f * (1f + Hash(i, 5) % 7 * 0.12f) + i * 2.3f);
            if (shine < 0.35f)
                continue;
            float x = Hash(i, 11) % 460 - 70, y = Hash(i, 13) % 150 + down + 4f;
            Fill(b, x, y, 1f, 1f, new Color(255, 250, 230) * shine);
            Fill(b, x - 1f, y, 3f, 1f, new Color(220, 226, 255) * (0.35f * shine));
            Fill(b, x, y - 1f, 1f, 3f, new Color(220, 226, 255) * (0.35f * shine));
        }
        _fires.Draw(b, Age, spot => Spot(spot.X, spot.Y - Lift), Px);
    }

    protected override void InFront(SpriteBatch b)
    {
        // so many lights warm up the floor
        if (_isNight && _litAt >= 0)
            DuoInk.Soft(b, Spot(196f, 138f), 300f * Px, 104f * Px, new Color(255, 206, 140), 0.10f * Math.Clamp((float)(Age - _litAt) / 1600f, 0f, 1f));
        DrawPapers(b);
        DrawExtras(b);
    }

    /// <summary>What only one of the parties has over everything else.</summary>
    private Action<SpriteBatch>? _extras;

    private void DrawExtras(SpriteBatch b) => _extras?.Invoke(b);

    private void PaintGarlands(SpriteBatch b, Vector2 foot, float size)
    {
        DrawGarland(b, Far, PostA, 30f, 0, 13);
        DrawGarland(b, PostA, PostB, 22f, 13, 11);
    }

    private void DrawGarland(SpriteBatch b, Vector2 from, Vector2 to, float sag, int first, int many)
    {
        float YOf(float t) => MathHelper.Lerp(from.Y, to.Y, t) + sag * 4f * t * (1f - t) + MathF.Sin((float)Age * 0.0009f + first) * 0.8f * t * (1f - t) * 4f;
        int wide = (int)(to.X - from.X);
        for (int x = 0; x < wide; x += 2)
            Fill(b, from.X + x, MathF.Round(YOf(x / (float)wide)), 2f, 1f, new Color(26, 20, 40));
        for (int i = 0; i < many; i++)
        {
            float t = (i + 0.5f) / many, x = MathF.Round(from.X + wide * t), y = MathF.Round(YOf(t)) + 1f;
            Color tone = Tones[(first + i) % Tones.Length];
            bool isLit = _litAt >= 0 && Age - _litAt > (first + i) * 58;
            float beat = 0.86f + 0.14f * MathF.Sin((float)Age * 0.0021f + i * 1.9f);
            if (isLit)
                DuoInk.Soft(b, Spot(x, y + 6f), 34f * Px, 34f * Px, tone, 0.34f * beat);
            b.Draw(PartyBits, Whole(Spot(x, y)), Bulb, isLit ? Color.Lerp(tone, Color.White, 0.25f * beat) : Color.Lerp(tone, new Color(44, 40, 72), 0.78f), 0f, new Vector2(3.5f, 0f), Px, SpriteEffects.None, 1f);
        }
    }

    // ------------------------------------------------------------------ looking up
    private float _liftFrom, _liftTo;
    private double _liftAt = -1, _liftFor = 1;

    private void Raise(float squares, double ms) => (_liftFrom, _liftTo, _liftAt, _liftFor) = (Lift, squares, Age, ms);

    /// <summary>Everybody turns around to look at the sky, and the picture goes up with them.</summary>
    private void LookUp(float squares = 46f, double ms = 2600)
    {
        Raise(squares, ms);
        foreach (Body who in People)
        {
            if (who.Paint == null)
                who.Facing = squares > 0f ? 0 : 2;
        }
        if (squares > 0f)
            _look.Wear("up", "smile");
    }

    public override void update(GameTime time)
    {
        base.update(time);
        if (!IsTalking)
            _isSheTalking = false;
        if (_liftAt >= 0)
        {
            float t = (float)Math.Clamp((Age - _liftAt) / _liftFor, 0, 1);
            Lift = MathHelper.Lerp(_liftFrom, _liftTo, Ease(t));
            if (t >= 1f)
                _liftAt = -1;
        }
        if (_flyAt >= 0)
        {
            float t = (float)Math.Clamp((Age - _flyAt) / _flyFor, 0, 1), soft = Ease(t);
            (_her.X, _her.Foot) = (MathHelper.Lerp(_flyFrom.X, _flyTo.X, soft), MathHelper.Lerp(_flyFrom.Y, _flyTo.Y, soft) - MathF.Sin(t * MathF.PI) * 9f);
            _turn = MathF.Sin(t * MathF.PI) * Math.Clamp((_flyTo.X - _flyFrom.X) / 260f, -0.2f, 0.2f);
            if (t >= 1f)
                (_flyAt, _turn) = (-1, 0f);
        }
        _fires.Tick(Age, 1f);
        _lives?.Invoke();
        if (_liftAt >= 0 || _flyAt >= 0)
            FollowSpeaker();
    }

    /// <summary>What each party does by itself, every moment.</summary>
    private Action? _lives;

    // ------------------------------------------------------------------ her flights
    private Vector2 _flyFrom, _flyTo;
    private double _flyAt = -1, _flyFor = 1;

    private void Fly(float x, float foot, double ms = 1100)
    {
        (_flyFrom, _flyTo, _flyAt, _flyFor) = (new Vector2(_her.X, _her.Foot), new Vector2(x, foot), Age, ms);
        _look.Eyes = x > _her.X + 8f ? "right" : x < _her.X - 8f ? "left" : "open";
    }

    private Beat Lands()
    {
        double rest = _flyAt < 0 ? 0 : _flyFor - (Age - _flyAt);
        return Wait(Math.Max(0, rest) + 60);
    }

    // ------------------------------------------------------------------ fireworks
    /// <summary>The place of a shot in the sky, in the squares of the window once everybody is looking up.</summary>
    private void Fire(double after, float x, float y, FireShow.Kind kind, int tone, float size, (Vector2, Color)[]? dots = null)
    {
        Color one = FireShow.Party[tone % FireShow.Party.Length], two = FireShow.Party[(tone + 2) % FireShow.Party.Length];
        _fires.Add(Age + after, new Vector2(x + (160f - x) * 0.18f, 112f), new Vector2(x, y), kind, one, two, size, dots);
    }

    /// <summary>A word made of lights over the hills, as large as it fits beside the house; false when it cannot be written like this.</summary>
    private bool FireWord(double after, string text, float y, float largest = 5f)
    {
        if (FireShow.Word(text, FireShow.Party) is not { } dots)
            return false;
        float size = MathF.Floor(MathF.Min(largest, SkyWide / FireShow.WidthOf(dots)) * Px) / Px;
        if (size < 1.6f)
            return false;
        _fires.Add(Age + after, new Vector2(SkyX, 112f), new Vector2(SkyX, y), FireShow.Kind.Figure, new Color(255, 226, 150), Color.White, size, dots);
        return true;
    }

    private void FireHeart(double after, float x, float y, float size) =>
        _fires.Add(Age + after, new Vector2(x, 112f), new Vector2(x, y), FireShow.Kind.Figure, new Color(255, 120, 150), Color.White, size, FireShow.Heart(new Color(255, 104, 136), new Color(255, 196, 206)));

    /// <summary>Herself up there.</summary>
    private void FireCloud(double after, float x, float y, float size) =>
        _fires.Add(Age + after, new Vector2(x, 112f), new Vector2(x, y), FireShow.Kind.Figure, new Color(230, 238, 255), Color.White, size, FireShow.Cloud());
}
