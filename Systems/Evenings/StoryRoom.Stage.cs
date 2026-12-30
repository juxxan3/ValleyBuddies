using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Wardrobe;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>What is seen inside the cloud: the nine places, whoever the story is about, and what happens to them.</summary>
internal sealed partial class StoryRoom
{
    private const int SceneWide = 176, SceneTall = 86;
    private const float StageX = 16f, StageY = 13f;

    private static readonly RasterizerState Clipped = new() { ScissorTestEnable = true };

    // the pieces of assets/evening/story_bits.png
    private static readonly Rectangle JarPiece = new(0, 40, 20, 20), StarPiece = new(24, 40, 28, 28), BoatPiece = new(56, 40, 44, 22), BookPiece = new(104, 40, 34, 20),
        CloudPiece = new(142, 40, 60, 34), SocksPiece = new(206, 40, 34, 20), HousePiece = new(0, 80, 44, 44), ChairPiece = new(112, 80, 20, 30), MugPiece = new(136, 80, 18, 20),
        IslandPiece = new(158, 80, 72, 20), RainbowPiece = new(0, 126, 112, 48), LanternPiece = new(116, 126, 22, 24), BulbPiece = new(140, 126, 22, 24), FlowerPiece = new(164, 126, 22, 24),
        HatPiece = new(188, 126, 22, 24);

    private static Rectangle Monster(bool isGlad) => new(isGlad ? 80 : 48, 0, 32, 34);
    private static Rectangle Chest(bool isOpen) => new(isOpen ? 148 : 112, 0, 36, 34);
    private static Rectangle Door(bool isOpen) => new(isOpen ? 212 : 184, 0, 28, 34);
    private static Rectangle Frog(bool isDry) => new(isDry ? 80 : 48, 80, 30, 40);

    /// <summary>Where the feet go in each painting, where the thing that happens stands, and where whoever finds it stops.</summary>
    private static readonly (float Ground, float There, float Here)[] Floors =
        { (79f, 130f, 74f), (76f, 130f, 46f), (63f, 132f, 46f), (79f, 130f, 46f), (74f, 122f, 62f), (79f, 126f, 46f), (81f, 128f, 46f), (80f, 128f, 46f), (81f, 128f, 46f) };

    /// <summary>The corner of each painting that is seen on a card.</summary>
    private static readonly Point[] Views = { new(22, 46), new(66, 12), new(130, 20), new(20, 44), new(112, 8), new(26, 20), new(8, 34), new(66, 32), new(122, 4) };

    private static readonly string[] PlaceSounds = { "woodyStep", "clam_tone", "waterSlosh", "leafrustle", "tinyWhip", "sandyStep", "coin", "snowyStep", "owl" };

    private double _placeAt = -1, _eventAt = -1, _replyAt = -1, _endAt = -1, _breakAt = -1, _sceneAt = -10000, _lastSince;
    private int _scene, _sceneBefore;
    private float _stage;

    private static Texture2D Bits => WardrobeModule.Art("assets/evening/story_bits.png");
    private static Texture2D Paintings => WardrobeModule.Art("assets/evening/story_places.png");

    private static Rectangle PaintingOf(int scene) => new(scene % 3 * SceneWide, scene / 3 * SceneTall, SceneWide, SceneTall);

    private Vector2 OnStage(float x, float y) => Spot(StageX + x, StageY + y);

    private int PlaceScene => _place.Length == 0 ? 0 : 1 + Array.IndexOf(StoryShelf.Places, _place);

    /// <summary>Something that comes up and goes a little too far before it settles.</summary>
    private static float Pop(double t)
    {
        float back = (float)Math.Clamp(t, 0, 1) - 1f;
        return 1f + 2.7f * back * back * back + 1.7f * back * back;
    }

    private static float Part(double since, double ms) => Ease((float)Math.Clamp(since / ms, 0, 1));

    // ------------------------------------------------------------------ as the story goes on
    private void PlayStage()
    {
        (float ground, float there, _) = Floors[PlaceScene];
        switch (_turn)
        {
            case Turn.Start:
                if (Game1.soundBank?.Exists(Games.GameKeepsakes.MusicBoxCue) == true)
                    Game1.playSound(Games.GameKeepsakes.MusicBoxCue);
                Burst(OnStage(72f, 60f), CloudBit.Puff, 8, 30f);
                break;
            case Turn.Place:
                _placeAt = Age;
                Game1.playSound(PlaceSounds[PlaceScene]);
                break;
            case Turn.Event:
                _eventAt = Age;
                Burst(OnStage(there, ground - 16f), CloudBit.Puff, 9, 32f);
                Game1.playSound(_what switch { "treasure" => "dwop", "monster" => "junimoMeep1", "fog" => "breathin", "storm" => "thunder_small", "party" => "yoba", "bear" => "gulp", "star" => SkyTune.StarCue, _ => "shwip" });
                break;
            case Turn.Reply:
                _replyAt = Age;
                Game1.playSound(_reply switch { "cozy" => "dwop", "scholarly" => "breathin", "playful" => "junimoMeep1", _ => "sandyStep" });
                break;
            case Turn.End:
                _endAt = Age;
                Game1.playSound("newRecipe");
                Burst(OnStage(there, ground - 26f), CloudBit.Heart, 5, 30f);
                Burst(OnStage(there, ground - 26f), CloudBit.Sparkle, 8, 44f);
                break;
        }
    }

    /// <summary>The cloud comes apart, and its puffs go up to the ceiling.</summary>
    private void BreakStage()
    {
        _breakAt = Age;
        for (int i = 0; i < 9; i++)
        {
            Burst(Spot(12f + i * 23f, 8f), CloudBit.Puff, 2, 26f, null, 1300);
            Burst(Spot(12f + i * 23f, 106f), CloudBit.Puff, 2, 26f, null, 1300);
        }
    }

    /// <summary>Whether this moment of the page has just gone by.</summary>
    private bool IsNow(double ms) => _lastSince < ms && Since >= ms;

    private void TickStage()
    {
        _stage = _breakAt >= 0 ? 1f - Part(Age - _breakAt, 800) : Part(Age - 60, 420);
        // pointing at a place shows it
        int shown = _turn == Turn.Where && Over >= Choice && Over - Choice < _choices.Length ? 1 + Array.IndexOf(StoryShelf.Places, _choices[Over - Choice]) : PlaceScene;
        if (shown != _scene)
            (_sceneBefore, _scene, _sceneAt) = (_scene, shown, Age);
        if (_turn == Turn.Event)
        {
            if (_what == "treasure" && IsNow(900))
                Game1.playSound("openChest");
            if (_what == "door" && (IsNow(700) || IsNow(960) || IsNow(2600) || IsNow(2860)))
                Game1.playSound("woodyStep");
            if (_what == "storm" && IsNow(1300))
                Game1.playSound("croak");
        }
        else if (_turn == Turn.Reply)
        {
            if (_reply == "scholarly" && IsNow(1500))
                Game1.playSound("dwop");
            if (_reply == "playful" && (IsNow(700) || IsNow(1200)))
                Game1.playSound("junimoMeep1");
        }
        else if (_turn == Turn.End)
        {
            if (_what == "door" && IsNow(120))
                Game1.playSound("doorCreak");
            if (_what == "star" && IsNow(500))
                Game1.playSound(SkyTune.StarCue);
        }
        _lastSince = Since;
    }

    // ------------------------------------------------------------------ drawing it
    private void DrawStage(SpriteBatch b, float age)
    {
        if (_stage <= 0.01f)
            return;
        float sway = MathF.Round(MathF.Sin(age * 0.0011f));
        Rectangle hole = Box((int)StageX - 7, (int)StageY - 7, SceneWide + 14, SceneTall + 14);
        GraphicsDevice device = b.GraphicsDevice;
        Rectangle before = device.ScissorRectangle;
        b.End();
        device.ScissorRectangle = Rectangle.Intersect(hole, device.Viewport.Bounds);
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp, null, Clipped);

        float mixed = Part(Age - _sceneAt, 520);
        if (mixed < 1f)
            b.Draw(Paintings, OnStage(0f, 0f), PaintingOf(_sceneBefore), Color.White * _stage, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        b.Draw(Paintings, OnStage(0f, 0f), PaintingOf(_scene), Color.White * (_stage * mixed), 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        DrawTale(b, age);

        b.End();
        device.ScissorRectangle = before;
        b.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        b.Draw(WardrobeModule.Art("assets/evening/story_frame.png"), Spot(0f, StageY - 16f + sway), null, Color.White * _stage, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
    }

    private void DrawTale(SpriteBatch b, float age)
    {
        string hero = _hero;
        // pointing at a card calls whoever is on it
        if (_turn == Turn.Who && Over >= Choice && Over - Choice < _choices.Length)
            hero = _choices[Over - Choice];
        if (hero.Length == 0)
            return;
        (float ground, float there, float here) = Floors[PlaceScene];
        double come = _placeAt < 0 ? 0 : Age - _placeAt, reply = _replyAt < 0 ? -1 : Age - _replyAt, end = _endAt < 0 ? -1 : Age - _endAt;
        bool isAtHome = _placeAt < 0, isWalking = !isAtHome && come < 1300;
        float x = isAtHome ? here : MathHelper.Lerp(-18f, here, Part(come, 1300)), hop = 0f;
        if (reply >= 0)
        {
            (float aside, bool isMoving) = _reply switch
            {
                "adventurous" => (32f * Part(reply - 200, 1500), reply is > 200 and < 1700),
                "shy" => (reply < 1000 ? -9f * Part(reply, 600) : -9f + 38f * Part(reply - 1000, 1500), reply is > 1000 and < 2500),
                "cozy" => (6f * Part(reply, 600), reply < 600),
                _ => (0f, false)
            };
            x += aside;
            isWalking |= isMoving;
            if (_reply == "playful" && reply < 3000)
                hop = MathF.Abs(MathF.Sin((float)reply * 0.008f)) * 9f;
        }
        if (end >= 0)
            hop = MathF.Abs(MathF.Sin((float)end * 0.006f)) * 5f * (end < 3600 ? 1f : 0f);
        else if (isAtHome)
            hop = MathF.Abs(MathF.Sin(age * 0.004f)) * 3f;

        if (_eventAt >= 0)
            DrawEventBehind(b, age, ground, there, end);
        bool isAtSea = _place == "sea";
        float rock = isAtSea ? MathF.Sin(age * 0.0022f) : 0f;
        Vector2 feet = OnStage(x, ground - MathF.Round(hop) + (isAtSea ? MathF.Round(rock) - 3f : 0f));
        if (!isAtSea && hero != "bee")
            b.Draw(Game1.shadowTexture, OnStage(x, ground), null, Color.White * (0.55f * _stage), 0f, new Vector2(6f, 3.5f), 2f * Px, SpriteEffects.None, 1f);
        if (_replyAt >= 0)
            DrawReplyBehind(b, x, ground, reply);
        DrawHero(b, hero, feet, 1f, isWalking ? (int)(age / 130f) % 4 : 0, isWalking || hero == "bee", _stage);
        if (isAtSea)
            Piece(b, BoatPiece, OnStage(x, ground + 9f + MathF.Round(rock)), Px, rock * 0.04f, _stage);
        if (_replyAt >= 0)
            DrawReply(b, age, hero, x, ground - hop, reply);
        if (_eventAt >= 0)
            DrawEventInFront(b, age, x, ground, there, end);
    }

    private void Piece(SpriteBatch b, Rectangle piece, Vector2 feet, float size, float turn = 0f, float strength = 1f) =>
        b.Draw(Bits, Whole(feet), piece, Color.White * strength, turn, new Vector2(piece.Width / 2f, piece.Height), size, SpriteEffects.None, 1f);

    // ------------------------------------------------------------------ who it is about
    /// <param name="size">1 is their size in the story.</param>
    private void DrawHero(SpriteBatch b, string hero, Vector2 feet, float size, int step, bool isMoving, float strength) => StoryCast.Draw(b, hero, feet, size, Px, Age, step, isMoving, strength);

    private static float TallOf(string hero) => hero switch { "crab" => 24f, "bee" => 33f, "cow" => 27f, _ => 31f };

    // ------------------------------------------------------------------ what they do
    private void DrawReplyBehind(SpriteBatch b, float x, float ground, double since)
    {
        if (_reply == "adventurous")
            DuoInk.Soft(b, OnStage(x + 16f, ground - 12f), 74f * Px, 64f * Px, new Color(255, 206, 120), 0.5f * Part(since, 400) * _stage);
    }

    private void DrawReply(SpriteBatch b, float age, string hero, float x, float feet, double since)
    {
        float tall = TallOf(hero);
        switch (_reply)
        {
            case "adventurous":
                Piece(b, LanternPiece, OnStage(x + 18f, feet - 1f), Px * Pop(since / 360) * 0.9f, MathF.Sin(age * 0.006f) * 0.08f, _stage);
                break;
            case "cozy":
                for (int i = 0; i < 2; i++)
                {
                    float open = Pop((since - 500 - i * 300) / 360);
                    if (since < 500 + i * 300)
                        continue;
                    // at sea, one goes in the boat and the other one is on the island already
                    Vector2 at = _place != "sea" ? OnStage(x + 26f + i * 20f, Floors[PlaceScene].Ground + 1f) : i == 0 ? OnStage(x + 14f, feet - 8f) : OnStage(Floors[PlaceScene].There - 27f, Floors[PlaceScene].Ground + 2f);
                    Piece(b, MugPiece, at, Px * open, 0f, _stage);
                    float t = (age / 1500f + i * 0.4f) % 1f;
                    CloudBits.Draw(b, i == 0 ? CloudBit.SteamA : CloudBit.SteamB, at + new Vector2(-2f, -22f - 9f * t) * Px, Color.White * (MathF.Sin(t * MathF.PI) * 0.9f * _stage), Px);
                }
                break;
            case "scholarly" when since < 1500:
                for (int i = 0; i < 3; i++)
                {
                    if (since > 250 + i * 300)
                        CloudBits.Draw(b, CloudBit.Dot, OnStage(x - 7f + i * 7f, feet - tall - 7f), Color.White * _stage, Px);
                }
                break;
            case "scholarly":
                DuoInk.Soft(b, OnStage(x, feet - tall - 14f), 50f * Px, 50f * Px, new Color(255, 236, 150), 0.5f * _stage);
                Piece(b, BulbPiece, OnStage(x, feet - tall - 3f), Px * Pop((since - 1500) / 360), 0f, _stage);
                break;
            case "shy":
                Piece(b, FlowerPiece, OnStage(x + 17f, feet), Px * Pop((since - 900) / 360) * (since > 900 ? 0.9f : 0f), 0.12f, _stage);
                if (since > 2500)
                    CloudBits.Draw(b, CloudBit.HeartSmall, OnStage(x + 4f, feet - tall - 6f - 2f * MathF.Sin(age * 0.004f)), Color.White * _stage, Px);
                break;
            case "playful":
                Piece(b, HatPiece, OnStage(x + (hero is "hen" or "rabbit" or "cow" ? 8f : 0f), feet - tall + 7f), Px * 0.7f * Pop(since / 360), 0.06f, _stage);
                if (since is > 500 and < 3600)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        float t = (age / 1100f + i * 0.5f) % 1f;
                        CloudBits.Draw(b, i == 0 ? CloudBit.Note : CloudBit.NotePair, OnStage(x + 12f + i * 10f + 4f * t, feet - tall - 4f - 14f * t), Color.White * (MathF.Sin(t * MathF.PI) * _stage), Px);
                    }
                }
                break;
        }
    }

    // ------------------------------------------------------------------ what happens
    private void DrawEventBehind(SpriteBatch b, float age, float ground, float there, double end)
    {
        double since = Age - _eventAt, laughs = _reply == "playful" && _replyAt >= 0 ? Age - _replyAt : -1;
        bool isOver = end >= 0;
        float open = Pop(since / 420), laugh = laughs is > 700 and < 3200 ? MathF.Sin(age * 0.022f) * 0.07f : 0f, glad = isOver && end < 3600 ? MathF.Abs(MathF.Sin((float)end * 0.007f)) * 5f : 0f;
        if (_place == "sea" && _what is not ("fog" or "storm"))
        {
            Piece(b, IslandPiece, OnStage(there, ground + 10f), Px, 0f, _stage * Part(since, 300));
            ground += 1f;
        }
        Vector2 At(float x, float y) => OnStage(x, ground - y);
        switch (_what)
        {
            case "treasure":
                Piece(b, Chest(since > 900), At(there, 0f), Px * open, laugh, _stage);
                if (isOver)
                {
                    Piece(b, SocksPiece, At(there, 34f + 10f * Part(end, 600)), Px * Pop(end / 420), MathF.Sin(age * 0.003f) * 0.08f, _stage);
                    Twinkle(b, age, there, ground - 54f, 24f);
                }
                break;
            case "monster":
                Piece(b, Monster(isOver), At(there, glad), Px * open, laugh + (isOver ? 0f : MathF.Sin(age * 0.004f) * 0.03f), _stage);
                if (isOver)
                {
                    // the dessert
                    ParsedItemData cake = ItemRegistry.GetDataOrErrorItem("(O)221");
                    b.Draw(cake.GetTexture(), Whole(At(there + (_reply == "cozy" ? 27f : -28f), 0f)), cake.GetSourceRect(), Color.White * _stage, 0f, new Vector2(8f, 16f), 1.5f * Px * Pop((end - 500) / 360) * (end > 500 ? 1f : 0f), SpriteEffects.None, 1f);
                }
                else
                {
                    float t = age / 1300f % 1f;
                    CloudBits.Draw(b, CloudBit.Drop, At(there - 10f, 13f - 12f * t), Color.White * ((1f - t) * _stage * Part(since - 500, 300)), Px * 0.8f);
                }
                break;
            case "fog" when isOver && (_place is "snow" or "night"):
                // the house was in the painting all the time: now its windows are seen
                DuoInk.Soft(b, _place == "snow" ? OnStage(83f, 48f) : OnStage(24f, 52f), 70f * Px, 56f * Px, new Color(255, 214, 120), 0.75f * Part(end - 300, 700) * _stage);
                Twinkle(b, age, _place == "snow" ? 83f : 24f, _place == "snow" ? 42f : 46f, 20f);
                break;
            case "fog" when isOver:
                Piece(b, HousePiece, At(there + 4f, 1f), Px * Pop(end / 560), 0f, _stage);
                break;
            case "storm":
                if (isOver)
                    Piece(b, RainbowPiece, At(86f, 6f), Px, 0f, _stage * Part(end - 300, 1000) * 0.95f);
                for (int i = 0; i < 2; i++)
                    Piece(b, Frog(isOver), At(there - 10f + i * 32f, i == 0 ? glad : 5f - glad > 0f && isOver ? 5f - glad : 0f), Px * Pop((since - i * 160) / 420) * (since > i * 160 ? 1f : 0f), laugh * (i == 0 ? 1f : -1f), _stage);
                break;
            case "party":
                DrawParty(b, age, ground, there, isOver, since);
                break;
            case "door":
                bool isKnocking = !isOver && (since % 2600 is > 700 and < 800 or > 960 and < 1060);
                Piece(b, Door(isOver), At(there, 0f), Px * open, laugh + (isKnocking ? 0.05f : 0f), _stage);
                break;
            case "bear":
                DrawBear(b, age, ground, there, open, glad, laugh, end);
                break;
            case "star":
                DrawFallenStar(b, age, ground, there, open, laugh, end);
                break;
        }
    }

    private void DrawEventInFront(SpriteBatch b, float age, float heroX, float ground, float there, double end)
    {
        double since = Age - _eventAt;
        bool isOver = end >= 0;
        if (_what == "fog")
        {
            float thick = Part(since, 900) * (isOver ? 1f - Part(end, 900) : 1f) * _stage;
            if (thick <= 0.01f)
                return;
            Fill(b, StageX - 7f, StageY - 7f, SceneWide + 14f, SceneTall + 14f, new Color(224, 230, 244) * (0.42f * thick));
            for (int i = 0; i < 12; i++)
            {
                float x = (Hash(i, 3) % 210 + age * (0.004f + 0.0016f * (i % 4))) % 230f - 26f, y = 16f + Hash(i, 7) % 64;
                DuoInk.Soft(b, OnStage(x, y), 86f * Px, 34f * Px, new Color(214, 222, 240), 0.42f * thick);
            }
        }
        else if (_what == "storm")
        {
            float wet = Part(since, 500) * (isOver ? 1f - Part(end, 700) : 1f) * _stage;
            if (wet <= 0.01f)
                return;
            Fill(b, StageX - 7f, StageY - 7f, SceneWide + 14f, SceneTall + 14f, new Color(24, 30, 66) * (0.34f * wet));
            for (int i = 0; i < 46; i++)
            {
                float y = (Hash(i, 11) % 100 + age * 0.17f) % 100f - 8f, x = (Hash(i, 5) % 200 - y * 0.18f + 200f) % 200f - 8f;
                Fill(b, StageX + MathF.Round(x), StageY + MathF.Round(y), 1f, 5f, new Color(176, 206, 246) * (0.75f * wet));
            }
            Piece(b, CloudPiece, OnStage(there - 4f + 4f * MathF.Sin(age * 0.0012f), 33f), Px, 0f, wet);
        }
        else if (_what == "door" && isOver && end < 1100)
        {
            // the sugar that was asked for
            float t = Part(end - 200, 800);
            ParsedItemData sugar = ItemRegistry.GetDataOrErrorItem("(O)245");
            b.Draw(sugar.GetTexture(), Whole(OnStage(MathHelper.Lerp(heroX + 12f, there, t), ground - 10f - 26f * MathF.Sin(t * MathF.PI))), sugar.GetSourceRect(), Color.White * _stage, 0f, new Vector2(8f, 8f), 1.4f * Px, SpriteEffects.None, 1f);
        }
    }

    /// <summary>Small lights around something nice.</summary>
    private void Twinkle(SpriteBatch b, float age, float x, float y, float wide)
    {
        for (int i = 0; i < 4; i++)
        {
            float t = (age / 1700f + i * 0.25f) % 1f, turn = i * 1.7f + 0.4f;
            CloudBits.Draw(b, CloudBit.Sparkle, OnStage(x + MathF.Cos(turn) * wide, y + MathF.Sin(turn) * wide * 0.5f), Color.White * (MathF.Sin(t * MathF.PI) * _stage), Px * 0.8f);
        }
    }

    private void DrawParty(SpriteBatch b, float age, float ground, float there, bool isOver, double since)
    {
        // a string with little lamps, from one side to the other
        for (int i = 0; i < 12; i++)
        {
            float x = 6f + i * 15f, y = 7f + 7f * MathF.Abs(MathF.Sin(i * 0.52f + 0.3f)), lit = 0.6f + 0.4f * MathF.Sin(age * 0.0024f + i * 1.9f);
            Color tone = (i % 4) switch { 0 => new Color(255, 214, 96), 1 => new Color(255, 140, 130), 2 => new Color(140, 214, 246), _ => new Color(170, 226, 130) };
            float shown = Part(since - i * 40, 200) * _stage;
            Fill(b, StageX + x, StageY + y - 2f, 1f, 2f, new Color(52, 22, 26) * shown);
            Fill(b, StageX + x - 1f, StageY + y, 3f, 4f, tone * shown);
            DuoInk.Soft(b, OnStage(x + 0.5f, y + 2f), 16f * Px, 16f * Px, tone, 0.5f * lit * shown);
        }
        // nobody moves until the end, and then even the chairs do
        for (int i = 0; i < 4; i++)
        {
            float x = there - 24f + i * 19f, open = Pop((since - i * 110) / 380) * (since > i * 110 ? 1f : 0f), beat = isOver ? MathF.Sin(age * 0.0075f + i * 1.6f) : 0f, up = MathF.Abs(beat) * 6f;
            Vector2 at = OnStage(x, ground - MathF.Round(up) - (i % 2) * 3f);
            if (i % 2 == 0)
                Piece(b, ChairPiece, at, Px * open, beat * 0.2f, _stage);
            else
                DrawHero(b, i == 1 ? _hero == "rabbit" ? "crab" : "rabbit" : _hero == "hen" ? "fish" : "hen", at, open, isOver ? (int)(age / 130f) % 4 : 0, false, _stage);
        }
        for (int i = 0; i < (isOver ? 4 : 1); i++)
        {
            float t = (age / 1500f + i * 0.27f) % 1f;
            CloudBits.Draw(b, i % 2 == 0 ? CloudBit.Note : CloudBit.NotePair, OnStage(there - 26f + i * 18f + 5f * MathF.Sin(t * 6f), ground - 34f - 20f * t), Color.White * (MathF.Sin(t * MathF.PI) * _stage), Px);
        }
    }

    /// <summary>The honey jar was there all the time, and everybody can see it but the bear.</summary>
    private void DrawBear(SpriteBatch b, float age, float ground, float there, float open, float glad, float laugh, double end)
    {
        there += 8f;
        int step = end >= 0 ? (int)(age / 160f) % 4 : 0;
        Vector2 feet = OnStage(there, ground + 2f - glad);
        b.Draw(StoryCast.Sheet("Characters\\Bear"), Whole(feet), new Rectangle(step * 32, 96, 32, 32), Color.White * _stage, laugh, new Vector2(16f, 31f), 2f * Px * open, SpriteEffects.None, 1f);
        float down = end < 0 ? 0f : Part(end - 350, 800);
        Vector2 head = new Vector2(there - 21f, ground - 39f - glad + 0.6f * MathF.Sin(age * 0.004f)), floor = new(there - 42f, ground + 2f);
        Vector2 jar = Vector2.Lerp(head, floor, down) - new Vector2(0f, 16f * MathF.Sin(down * MathF.PI));
        Piece(b, JarPiece, OnStage(jar.X, jar.Y), Px * open, (0.16f + laugh) * (1f - down) + down * MathF.PI * 2f, _stage);
    }

    private void DrawFallenStar(SpriteBatch b, float age, float ground, float there, float open, float laugh, double end)
    {
        float up = end < 0 ? 0f : Part(end - 500, 1600);
        var at = new Vector2(MathHelper.Lerp(there, 98f, up), MathHelper.Lerp(ground, 38f, up) - 14f * MathF.Sin(up * MathF.PI));
        float size = MathHelper.Lerp(open, 0.5f, up), wink = up >= 1f ? 0.75f + 0.25f * MathF.Sin(age * 0.004f) : 1f;
        DuoInk.Soft(b, OnStage(at.X, at.Y - 13f * size), 92f * Px * MathF.Max(0.5f, size), 80f * Px * MathF.Max(0.5f, size), new Color(255, 226, 130), 0.55f * wink * _stage);
        if (up is > 0f and < 1f)
        {
            for (int i = 1; i < 9; i++)
            {
                float back = Math.Max(0f, up - i * 0.035f);
                var was = new Vector2(MathHelper.Lerp(there, 98f, back), MathHelper.Lerp(ground, 38f, back) - 14f * MathF.Sin(back * MathF.PI) - 10f);
                CloudBits.Draw(b, CloudBit.Sparkle, OnStage(was.X, was.Y), Color.White * ((1f - i / 9f) * _stage), Px * 0.8f);
            }
        }
        Piece(b, StarPiece, OnStage(at.X, at.Y - (end < 0 ? MathF.Abs(MathF.Sin(age * 0.003f)) * 2f : 0f)), Px * size, up > 0f && up < 1f ? up * MathF.PI * 2f : laugh + 0.12f * MathF.Sin(age * 0.0021f), _stage);
        if (up >= 1f)
            Twinkle(b, age, 98f, 32f, 12f);
    }

    // ------------------------------------------------------------------ the cards
    private void DrawCardPicture(SpriteBatch b, string what, Rectangle inside, float swell)
    {
        int scene = _turn switch { Turn.Who => 0, Turn.Where => 1 + Array.IndexOf(StoryShelf.Places, what), _ => PlaceScene };
        int wide = inside.Width / Px, tall = inside.Height / Px;
        Rectangle painting = PaintingOf(scene);
        Point view = _turn == Turn.Where || scene == 0 ? Views[scene] : new Point(Math.Min(SceneWide - wide, 96), Math.Max(0, (int)Floors[scene].Ground - tall + 4));
        b.Draw(Paintings, new Vector2(inside.X, inside.Y), new Rectangle(painting.X + view.X, painting.Y + view.Y, wide, tall), Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        var feet = new Vector2(inside.Center.X, inside.Bottom - Px);
        if (_turn == Turn.Who)
            DrawHero(b, what, feet - new Vector2(0f, Px + (what == "bee" ? -6f * Px : 0f)), 0.9f, swell > 0.3f ? (int)(Age / 130) % 4 : 0, swell > 0.3f, 1f);
        if (_turn is not (Turn.What or Turn.Then))
            return;
        if (what == "bear")
        {
            b.Draw(StoryCast.Sheet("Characters\\Bear"), new Vector2(inside.Center.X - 16 * Px, inside.Bottom - 27 * Px), new Rectangle(0, 4, 32, 27), Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
            return;
        }
        Rectangle piece = what switch
        {
            "treasure" => Chest(false), "monster" => Monster(false), "fog" => HousePiece, "storm" => Frog(false), "party" => ChairPiece, "door" => Door(false), "star" => StarPiece,
            "adventurous" => LanternPiece, "cozy" => MugPiece, "scholarly" => BulbPiece, "shy" => FlowerPiece, _ => HatPiece
        };
        // what does not fit is cut at the lower edge, like the picture on a stamp
        int seen = Math.Min(piece.Height, tall - 2), narrow = Math.Min(piece.Width, wide);
        var part = new Rectangle(piece.X + (piece.Width - narrow) / 2, piece.Y, narrow, seen);
        float lift = piece.Height < tall - 2 ? 2f : 0f;
        b.Draw(Bits, new Vector2(inside.Center.X - narrow / 2 * Px, inside.Bottom - (seen + lift + MathF.Round(swell)) * Px), part, Color.White, 0f, Vector2.Zero, Px, SpriteEffects.None, 1f);
        if (what == "fog")
            b.Draw(Game1.staminaRect, inside, new Color(224, 230, 244) * 0.62f);
        else if (what == "party")
            CloudBits.Draw(b, CloudBit.NotePair, new Vector2(inside.X + 9 * Px, inside.Y + 9 * Px), Color.White, Px);
    }
}
