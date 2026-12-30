using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Objects;
using ValleyBuddies.Config;
using ValleyBuddies.Execution;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Effects;
using ValleyBuddies.Systems.Games;
using ValleyBuddies.Systems.GrownChildren;
using ValleyBuddies.Systems.Wardrobe;
using ValleyBuddies.Utilities;
using SObject = StardewValley.Object;

namespace ValleyBuddies.Systems.Evenings;

/// <summary>
/// The evening at home on the computer of each player: the table with its two plates, the candle, the click that sits you
/// down to eat, what they would like to do afterwards, and the talk before going to sleep. Whoever runs the farm moves the
/// people of the house, in <see cref="NpcActionExecutor"/>.
/// </summary>
internal static class EveningModule
{
    internal const string BitsAsset = "assets/evening/bits.png";

    /// <summary>How long a dinner takes, and each of its bites.</summary>
    private const double SupperMs = 5200, BiteMs = 1300;
    private const string CandleLight = "juxxan3.ValleyBuddies_Candle", ToldKey = "juxxan3.ValleyBuddies/supperTold";
    private const float Reach = 176f;

    /// <summary>When whoever waits at the table cannot keep their eyes open any longer.</summary>
    private const int AsleepAt = 2150;

    private static readonly Rectangle PlatePiece = new(0, 28, 18, 12), CoverPiece = new(20, 28, 18, 16), NotePiece = new(72, 28, 12, 12);

    private sealed class Night
    {
        public int Day = -1;
        public bool IsTold, HasEaten, HasAnswered, HasTalked;
        public NPC? Cook;
        public SObject? Dish;
        public double Since = -1;
        public int Bites;
        public (Action What, double At)? Next;
    }

    private static readonly PerScreen<Night> Nights = new(static () => new Night());

    /// <summary>When the two plates of a table began to be emptied, by the name of who cooked.</summary>
    private static readonly Dictionary<string, double> Eating = new();
    private static double _radioUntil;

    internal static bool IsOn => TogetherOptions.Current.HomeEvenings;

    /// <summary>
    /// From six o'clock there is dinner, and then whatever the two decide. The questions and the pranks that open by themselves
    /// are for the rest of the day.
    /// </summary>
    internal static bool IsTimeForTwo(NPC who) => IsOn && Game1.timeOfDay >= 1800 && who.currentLocation is FarmHouse;

    /// <summary>Whether they are cooking dinner or at the table with it, so they do not start talking about something else.</summary>
    internal static bool IsAtSupper(NPC who) => Supper.Of(who) is { Stage: SupperStage.Cooking or SupperStage.Carried or SupperStage.Served or SupperStage.Eating or SupperStage.Waited };

    internal static bool IsAsleepAtTable(NPC who) => Game1.timeOfDay >= AsleepAt && Supper.Of(who) is { Stage: SupperStage.Waited };

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    private static Night Tonight
    {
        get
        {
            Night night = Nights.Value;
            if (night.Day == Game1.Date.TotalDays)
                return night;
            return Nights.Value = new Night { Day = Game1.Date.TotalDays };
        }
    }

    internal static void Initialize(IModHelper helper)
    {
        TogetherPost.On<string>("evening.eat", static (from, who) =>
        {
            if (Context.IsMainPlayer)
                NpcActionExecutor.Instance.SitDownToSupper(who, from);
        });
        TogetherPost.On<string>("evening.busy", static (from, who) =>
        {
            if (Context.IsMainPlayer)
                NpcActionExecutor.Instance.SpendTheEvening(who, from);
        });
        helper.Events.GameLoop.DayEnding += static (_, _) => EndDay();
        helper.Events.GameLoop.Saving += static (_, _) => EndDay();
    }

    /// <summary>Nothing of tonight is saved.</summary>
    private static void EndDay()
    {
        Eating.Clear();
        _radioUntil = 0;
        OpenEyes(everybody: true);
        // what somebody was saying when the lights went out is not finished the next morning
        Utility.ForEachVillager(static who =>
        {
            who.clearTextAboveHead();
            if (!Context.IsMainPlayer)
                return true;
            who.modData.Remove(Supper.Key);
            who.modData.Remove(DayFacts.Key);
            return true;
        });
    }

    internal static void Forget()
    {
        Eating.Clear();
        _radioUntil = 0;
        Dozing.Clear();
        AsleepPictures.Clear();
        Supper.Forget();
        Nights.ResetAllScreens();
    }

    // ------------------------------------------------------------------ whoever waits at home
    /// <summary>Those who are married to a farmer, or live with them.</summary>
    private static IEnumerable<NPC> Partners(Farmer me)
    {
        foreach (string name in NpcActionExecutor.GetAllSpousesAndRoommatesForFarmer(me))
        {
            if (!string.IsNullOrEmpty(name) && NpcActionExecutor.FindNpc(name) is { } who)
                yield return who;
        }
    }

    internal static string NameFor(NPC who, Farmer me) => GrownChildRegistryService.ResolveFarmerAddressName(who, me);

    /// <summary>What somebody says: their own words when they have them, and the ones of everybody when they do not.</summary>
    internal static string Line(NPC who, string key, object tokens, int many = 1)
    {
        string own = key + "." + who.Name;
        if (!I18n.Has(own))
            return I18n.Get(many > 1 ? $"{key}.v{Turn(key, many)}" : key, tokens);
        int all = 1;
        while (all < 9 && I18n.Has($"{own}.{all + 1}"))
            all++;
        int which = Turn(own, all);
        return I18n.Get(which > 1 ? $"{own}.{which}" : own, tokens);
    }

    private static readonly Dictionary<string, int> Turns = new(StringComparer.Ordinal);

    /// <summary>The words take turns, so the same ones are not heard twice in a row, tonight nor tomorrow.</summary>
    private static int Turn(string key, int all)
    {
        int last = Turns.TryGetValue(key, out int said) ? said : Game1.Date.TotalDays;
        Turns[key] = ++last;
        return 1 + last % all;
    }

    /// <summary>One of the several ways of saying something that anybody would say.</summary>
    internal static string Turned(string key, int many, object? tokens = null) => tokens == null ? I18n.Get($"{key}.v{Turn(key, many)}") : I18n.Get($"{key}.v{Turn(key, many)}", tokens);

    /// <summary>Whoever shares this house with the farmer, if they are in it and awake.</summary>
    internal static NPC? AtHome(FarmHouse house) =>
        Partners(Game1.player).FirstOrDefault(who => ReferenceEquals(who.currentLocation, house) && !who.IsInvisible && !who.isSleeping.Value && !IsAtSupper(who));

    /// <summary>The one who comes running when there is something to see: from the house, or from the farm.</summary>
    internal static NPC? Nearby(Farmer me) =>
        Partners(me).FirstOrDefault(static who => who.currentLocation is FarmHouse or Farm && !who.IsInvisible && !who.isSleeping.Value);

    internal static bool IsRadioOn(GameLocation place) => place is FarmHouse && Now < _radioUntil;

    // ------------------------------------------------------------------ as time goes by
    internal static void Tick(uint ticks)
    {
        Night night = Tonight;
        OpenEyes();
        if (night.Since >= 0)
            Eat(night);
        if (night.Next is { } next && Now >= next.At && Moment.IsFree && !GameHost.IsOn)
        {
            night.Next = null;
            next.What();
        }
        if (ticks % 15 != 0 || !IsOn || Game1.timeOfDay < 1800)
            return;

        Farmer me = Game1.player;
        KeepCandle();
        foreach (NPC who in Partners(me))
        {
            if (Supper.Of(who) is not { } supper || supper.For != me.UniqueMultiplayerID)
                continue;
            // the first time of all, somebody has to say how it is done
            if (supper.Stage == SupperStage.Served && !me.modData.ContainsKey(ToldKey) && ReferenceEquals(me.currentLocation, who.currentLocation) && Moment.IsFree)
            {
                me.modData[ToldKey] = "1";
                Game1.addHUDMessage(new HUDMessage(I18n.Get("evening.hud.how"), HUDMessage.newQuest_type) { timeLeft = 9000f });
            }
            if (supper.Stage == SupperStage.Served && !night.IsTold && !ReferenceEquals(me.currentLocation, who.currentLocation) && Moment.IsFree)
            {
                night.IsTold = true;
                Game1.addHUDMessage(new HUDMessage(I18n.Get("evening.hud.ready", new { npcName = who.displayName })) { timeLeft = 5200f });
            }
            // what they feel like doing is seen over their head until somebody answers
            if (supper.Stage == SupperStage.Eaten && supper.Wish != EveningPlan.None && !night.HasAnswered && ticks % 240 == 0 && Moment.IsFree && !who.isSleeping.Value
                && ReferenceEquals(me.currentLocation, who.currentLocation) && !GameHost.IsOn)
            {
                (string picture, CloudMood mood) = EveningPlans.ThoughtOf(supper.Wish);
                CloudThought.Show(who, picture, 4600, mood);
            }
        }
    }

    /// <summary>The little flame lights the table for as long as there is something on it.</summary>
    private static void KeepCandle()
    {
        Vector2? at = null;
        if (Game1.currentLocation is FarmHouse house)
        {
            foreach (NPC who in house.characters)
            {
                if (Supper.Of(who) is { Stage: SupperStage.Served or SupperStage.Eating or SupperStage.Kept or SupperStage.Waited } supper && TableAt(house, supper.Table) is { } table)
                    at = table.GetBoundingBox().Center.ToVector2() - new Vector2(0f, 70f);
            }
        }
        if (at is not { } flame)
            Game1.currentLightSources.Remove(CandleLight);
        else if (!Game1.currentLightSources.ContainsKey(CandleLight))
            Game1.currentLightSources[CandleLight] = new LightSource(CandleLight, LightSource.sconceLight, flame, 1.5f, new Color(0, 46, 112));
    }

    // ------------------------------------------------------------------ the table
    internal static Furniture? TableAt(GameLocation place, Vector2 tile)
    {
        foreach (Furniture each in place.furniture)
        {
            if (each.TileLocation == tile && each.furniture_type.Value is (Furniture.table or Furniture.longTable))
                return each;
        }
        return null;
    }

    /// <summary>Where a thing stands on a table: the corner of a picture of sixteen dots.</summary>
    private static Vector2 OnTable(Furniture table, int aside)
    {
        Rectangle box = table.GetBoundingBox();
        return new Vector2(box.Center.X + aside - 32, box.Center.Y - (table.drawHeldObjectLow.Value ? 32 : 85));
    }

    internal static void Draw(SpriteBatch b, GameLocation place)
    {
        if (place is not FarmHouse house || Game1.timeOfDay < 1800)
            return;
        foreach (NPC who in house.characters)
        {
            if (who.IsInvisible || Supper.Of(who) is not { } supper)
                continue;
            if (supper.Stage == SupperStage.Carried)
                DrawCarried(b, who, supper);
            else if (supper.Stage is SupperStage.Served or SupperStage.Eating or SupperStage.Kept or SupperStage.Waited && TableAt(house, supper.Table) is { } table)
            {
                if (IsAsleepAtTable(who))
                    CloseEyes(who);
                DrawTable(b, who, supper, table);
                if (supper.Stage != SupperStage.Kept)
                    DrawSeated(b, who, house);
            }
        }
    }

    /// <summary>The picture of each one asleep, and who has it on now on this computer.</summary>
    private static readonly Dictionary<string, int> AsleepPictures = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, NPC> Dozing = new(StringComparer.Ordinal);

    /// <summary>With their eyes closed and their head a little lower, breathing slowly.</summary>
    private static void CloseEyes(NPC who)
    {
        Dozing[who.Name] = who;
        who.drawOffset = new Vector2(0f, Now % 3200 < 1600 ? 8f : 12f);
        if (who.Sprite is not { Texture: { } picture } sprite || sprite.SpriteWidth <= 0 || sprite.SpriteHeight <= 0)
            return;
        if (!AsleepPictures.TryGetValue(who.Name, out int asleep))
        {
            asleep = -1;
            foreach ((string name, string frames) in Game1.content.Load<Dictionary<string, string>>("Data\\animationDescriptions"))
            {
                if (name.Equals(who.Name + "_sleep", StringComparison.OrdinalIgnoreCase) && int.TryParse(frames.Split('/')[0].Split(' ')[0], out int first))
                    asleep = first;
            }
            AsleepPictures[who.Name] = asleep;
        }
        if (asleep < 0 || asleep >= picture.Width / sprite.SpriteWidth * (picture.Height / sprite.SpriteHeight) || sprite.currentFrame == asleep && sprite.CurrentAnimation == null)
            return;
        sprite.CurrentAnimation = null;
        sprite.CurrentFrame = asleep;
    }

    /// <summary>Whoever has woken up looks as always.</summary>
    private static void OpenEyes(bool everybody = false)
    {
        if (Dozing.Count == 0)
            return;
        foreach ((string name, NPC who) in new List<KeyValuePair<string, NPC>>(Dozing))
        {
            if (!everybody && IsAsleepAtTable(who))
                continue;
            Dozing.Remove(name);
            who.drawOffset = Vector2.Zero;
            if (who.Sprite is { } sprite && AsleepPictures.TryGetValue(name, out int asleep) && sprite.currentFrame == asleep)
            {
                sprite.CurrentFrame = who.FacingDirection switch { 1 => 4, 0 => 8, 3 => 12, _ => 0 };
            }
        }
    }

    /// <summary>
    /// Neighbors have no picture of themselves sitting on a chair, and the chair hides whoever stands on its tile. From the hips up
    /// they are drawn again in front of it, so they are seen sitting at the table.
    /// </summary>
    private static void DrawSeated(SpriteBatch b, NPC who, FarmHouse house)
    {
        if (who.FacingDirection == 0 || who.Sprite is not { Texture: { } picture } sprite)
            return;
        foreach (Furniture each in house.furniture)
        {
            Rectangle box = each.GetBoundingBox();
            if (each.furniture_type.Value is not (Furniture.chair or Furniture.bench or Furniture.armchair or Furniture.couch) || !box.Contains(who.StandingPixel))
                continue;
            Rectangle body = sprite.SourceRect;
            body.Height = body.Height * 11 / 16;
            Vector2 at = who.getLocalPosition(Game1.viewport) + new Vector2(who.GetSpriteWidthForPositioning() * 2, who.GetBoundingBox().Height / 2);
            b.Draw(picture, at, body, Color.White, 0f, new Vector2(sprite.SpriteWidth / 2, sprite.SpriteHeight * 0.75f), 4f, SpriteEffects.None, box.Bottom / 10000f);
            return;
        }
    }

    private static void DrawCarried(SpriteBatch b, NPC who, Supper supper)
    {
        // whoever walks away from us hides what they carry
        if (who.FacingDirection == 0)
            return;
        int aside = who.FacingDirection switch { 1 => 22, 3 => -22, _ => 0 };
        Vector2 at = Game1.GlobalToLocal(who.Position + new Vector2(aside + 8f, -22f + (who.isMoving() ? 2f * MathF.Sin((float)Now * 0.014f) : 0f)));
        ParsedItemData dish = ItemRegistry.GetDataOrErrorItem(supper.Dish);
        b.Draw(dish.GetTexture(), at, dish.GetSourceRect(), Color.White, 0f, Vector2.Zero, 3f, SpriteEffects.None, (who.StandingPixel.Y + 2) / 10000f);
        DrawSteam(b, at + new Vector2(24f, 4f), (who.StandingPixel.Y + 3) / 10000f);
    }

    private static void DrawTable(SpriteBatch b, NPC who, Supper supper, Furniture table)
    {
        double now = Now;
        float depth = (table.GetBoundingBox().Bottom + 2) / 10000f, eaten = 0f;
        if (supper.Stage == SupperStage.Eating)
        {
            if (!Eating.TryGetValue(who.Name, out double since))
                Eating[who.Name] = since = now;
            eaten = (float)Math.Clamp((now - since) / SupperMs, 0, 1);
        }
        Texture2D bits = WardrobeModule.Art(BitsAsset);
        bool isKept = supper.IsCovered;
        // a plate that is waited for is eaten alone, on this computer
        Night night = Nights.Value;
        float mine = isKept && night.Since >= 0 && ReferenceEquals(night.Cook, who) ? (float)Math.Clamp((now - night.Since) / SupperMs, 0, 1) : eaten;
        bool isCovered = isKept && !(ReferenceEquals(night.Cook, who) && (night.Since >= 0 || night.HasEaten));

        if (!supper.AreTheirsEaten)
            DrawPlate(b, bits, supper.Dish, Game1.GlobalToLocal(OnTable(table, supper.Theirs)), eaten, depth, isHot: true);
        Vector2 yours = Game1.GlobalToLocal(OnTable(table, supper.Yours));
        if (isCovered)
        {
            b.Draw(bits, yours + new Vector2(-4f, 6f), CoverPiece, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, depth + 0.00002f);
            if (supper.Stage == SupperStage.Kept)
                b.Draw(bits, yours + new Vector2(52f, 26f), NotePiece, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, depth + 0.00003f);
            float shine = MathF.Sin((float)now * 0.003f);
            if (shine > 0.6f)
                CloudBits.Draw(b, CloudBit.Sparkle, yours + new Vector2(20f, 18f), Color.White * ((shine - 0.6f) * 2.4f), 3f, 0f, depth + 0.00004f);
        }
        else
        {
            DrawPlate(b, bits, supper.Dish, yours, night.HasEaten && night.Since < 0 && ReferenceEquals(night.Cook, who) ? 1f : mine, depth, isHot: !isKept);
        }

        // a candle in the middle, if there is nothing else there and the plates leave it room
        if (table.heldObject.Value == null && Math.Abs(supper.Yours - supper.Theirs) >= 76)
        {
            Vector2 middle = Game1.GlobalToLocal(OnTable(table, (supper.Yours + supper.Theirs) / 2));
            b.Draw(bits, middle + new Vector2(16f, -20f), new Rectangle(40 + (int)(now / 130) % 3 * 10, 28, 8, 20), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, depth);
        }
    }

    /// <summary>A plate and what is left on it: it goes down bite by bite.</summary>
    private static void DrawPlate(SpriteBatch b, Texture2D bits, string id, Vector2 at, float eaten, float depth, bool isHot)
    {
        b.Draw(bits, at + new Vector2(-4f, 24f), PlatePiece, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, depth);
        int gone = (int)(MathF.Floor(eaten * 4f) * 4f);
        if (gone >= 16)
            return;
        ParsedItemData dish = ItemRegistry.GetDataOrErrorItem(id);
        Rectangle source = dish.GetSourceRect();
        b.Draw(dish.GetTexture(), at + new Vector2(0f, gone * 4f), new Rectangle(source.X, source.Y + gone, source.Width, source.Height - gone), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, depth + 0.00001f);
        if (isHot && eaten < 0.6f)
            DrawSteam(b, at + new Vector2(32f, 0f), depth + 0.00002f);
    }

    private static void DrawSteam(SpriteBatch b, Vector2 at, float depth)
    {
        for (int i = 0; i < 2; i++)
        {
            float t = (float)((Now / 1900 + i * 0.5) % 1);
            CloudBits.Draw(b, i == 0 ? CloudBit.SteamA : CloudBit.SteamB, at + new Vector2(MathF.Sin(t * 6f + i * 2f) * 6f, -t * 40f), Color.White * (0.7f * MathF.Sin(t * MathF.PI)), 3f, 0f, depth);
        }
    }

    // ------------------------------------------------------------------ sitting down to eat
    /// <summary>The table that waits for this farmer, if the point is on it.</summary>
    private static (NPC Cook, Supper Supper, Furniture Table)? PlateAt(Vector2 world)
    {
        Farmer me = Game1.player;
        if (me.currentLocation is not FarmHouse house || Tonight.HasEaten || Tonight.Since >= 0)
            return null;
        foreach (NPC who in house.characters)
        {
            if (Supper.Of(who) is not { Stage: SupperStage.Served or SupperStage.Kept or SupperStage.Waited } supper || supper.For != me.UniqueMultiplayerID || TableAt(house, supper.Table) is not { } table)
                continue;
            Rectangle box = table.GetBoundingBox();
            var seen = new Rectangle(box.X, box.Y - 56, box.Width, box.Height + 56);
            Vector2 plate = OnTable(table, supper.Yours);
            if ((seen.Contains(world) || new Rectangle((int)plate.X - 4, (int)plate.Y - 8, 76, 80).Contains(world)) && Away(box, me.getStandingPosition()) <= Reach)
                return (who, supper, table);
        }
        return null;
    }

    private static float Away(Rectangle box, Vector2 at) =>
        Vector2.Distance(at, new Vector2(Math.Clamp(at.X, box.Left, box.Right), Math.Clamp(at.Y, box.Top, box.Bottom)));

    /// <summary>Whoever is thinking about what to do after dinner, if the point is on them or on their cloud.</summary>
    private static (NPC Who, EveningPlan Wish)? WishAt(Vector2 world)
    {
        Farmer me = Game1.player;
        if (Tonight.HasAnswered || me.currentLocation is not FarmHouse house)
            return null;
        foreach (NPC who in house.characters)
        {
            if (Supper.Of(who) is { Stage: SupperStage.Eaten } supper && supper.Wish != EveningPlan.None && supper.For == me.UniqueMultiplayerID && CloudThought.IsThinking(who.Name) && !who.isSleeping.Value
                && Vector2.Distance(who.Tile, me.Tile) < 9f && (ReferenceEquals(CloudThought.At(world), who) || TogetherModule.IsOn(who.Position, world)))
                return (who, supper.Wish);
        }
        return null;
    }

    internal static bool IsUnder(Vector2 world) => IsOn && Game1.timeOfDay >= 1800 && (PlateAt(world) != null || WishAt(world) != null);

    /// <summary>A click on the plate, or on what they are thinking about.</summary>
    internal static bool Press(Vector2 world, Vector2 tile, bool isMouse)
    {
        if (!IsOn || Game1.timeOfDay < 1800 || Game1.player.ActiveObject != null && !isMouse)
            return false;
        Vector2 hand = tile * 64f + new Vector2(32f);
        if (((isMouse ? PlateAt(world) : null) ?? PlateAt(hand)) is not { } found)
        {
            if (((isMouse ? WishAt(world) : null) ?? WishAt(hand)) is not { } wish)
                return false;
            Propose(wish.Who, wish.Wish);
            return true;
        }
        if (found.Supper.Stage == SupperStage.Served)
        {
            SitDown(found.Cook, found.Supper);
            return true;
        }
        // they are waking up
        if (found.Supper.Stage == SupperStage.Waited)
            return true;
        // the note goes first
        Farmer me = Game1.player;
        Game1.playSound("shwip");
        var tokens = new { playerName = NameFor(found.Cook, me), npcName = found.Cook.displayName, dish = ItemRegistry.GetDataOrErrorItem(found.Supper.Dish).DisplayName };
        Game1.drawObjectDialogue(I18n.Get("evening.note.found", new { npcName = found.Cook.displayName, note = Line(found.Cook, "evening.note", tokens) }));
        Tonight.Next = (() => SitDown(found.Cook, found.Supper), Now + 120);
        return true;
    }

    private static void SitDown(NPC cook, Supper supper)
    {
        Night night = Tonight;
        Farmer me = Game1.player;
        if (night.HasEaten || night.Since >= 0 || ItemRegistry.Create(supper.Dish, 1, 0, allowNull: true) is not SObject dish)
            return;
        (night.Cook, night.Dish, night.Since, night.Bites) = (cook, dish, Now, 0);
        CloudSpeech.Pop(cook);
        cook.clearTextAboveHead();
        me.Halt();
        if (!me.IsSitting() && TableAt(cook.currentLocation ?? me.currentLocation, supper.Table) is { } table)
        {
            me.faceGeneralDirection(table.GetBoundingBox().Center.ToVector2());
            TakeChair(me, cook, table);
        }
        me.freezePause = (int)SupperMs + 200;
        if (Context.IsMainPlayer)
            NpcActionExecutor.Instance.SitDownToSupper(cook.Name, me.UniqueMultiplayerID);
        else
            TogetherPost.Send("evening.eat", cook.Name);
    }

    /// <summary>Sits down in a free chair of the table, if there is one within a step.</summary>
    private static void TakeChair(Farmer me, NPC cook, Furniture table)
    {
        Rectangle around = table.GetBoundingBox();
        around.Inflate(72, 72);
        Vector2 feet = me.getStandingPosition();
        Furniture? chair = me.currentLocation.furniture
            .Where(each => each.furniture_type.Value is Furniture.chair or Furniture.bench or Furniture.armchair or Furniture.couch && around.Intersects(each.GetBoundingBox())
                && !each.GetBoundingBox().Intersects(cook.GetBoundingBox()) && Away(each.GetBoundingBox(), feet) < 60f)
            .MinBy(each => Away(each.GetBoundingBox(), feet));
        if (chair != null)
            DevicePieces.Sit(me, chair);
    }

    /// <summary>One bite after another, and at the end it does what that dish always does.</summary>
    private static void Eat(Night night)
    {
        Farmer me = Game1.player;
        double past = Now - night.Since;
        if (night.Bites < 4 && past >= night.Bites * BiteMs + 200)
        {
            night.Bites++;
            Game1.playSound("eat");
        }
        if (past < SupperMs)
            return;
        night.Since = -1;
        night.HasEaten = true;
        if (night.Dish is not { } dish || night.Cook is not { } cook)
            return;
        me.freezePause = 0;
        DevicePieces.Eat(me, dish);
        me.changeFriendship(15, cook);
        LittleThings.Hearts(me.currentLocation, me.getStandingPosition() - new Vector2(0f, 90f), 3);
    }

    // ------------------------------------------------------------------ and now what?
    /// <summary>They have an idea for tonight; you say yes, or have a better one.</summary>
    internal static void Propose(NPC who, EveningPlan wish)
    {
        Farmer me = Game1.player;
        CloudThought.Let(who.Name);
        var answers = new List<Response> { new("evening_yes", I18n.Get("evening.answer.yes")) };
        foreach (EveningPlan other in new[] { EveningPlan.Film, EveningPlan.Fruit, EveningPlan.Pairs, EveningPlan.Nests, EveningPlan.Fences, EveningPlan.Pancakes, EveningPlan.Glasses, EveningPlan.Dance })
        {
            if (other != wish && (other != EveningPlan.Dance || TogetherOptions.Current.SeasonGames))
                answers.Add(new Response("evening_" + other, I18n.Get("evening.answer." + (other == EveningPlan.Fruit ? "four" : other.ToString().ToLowerInvariant()))));
        }
        answers.Add(new Response("evening_no", I18n.Get("evening.answer.no")));
        string words = Line(who, "evening.ask." + wish.ToString().ToLowerInvariant(), new { playerName = NameFor(who, me), npcName = who.displayName });
        me.currentLocation.createQuestionDialogue(words, answers.ToArray(), (_, key) =>
        {
            EveningPlan plan = key == "evening_yes" ? wish : key.StartsWith("evening_", StringComparison.Ordinal) && Enum.TryParse(key[8..], out EveningPlan chosen) ? chosen : EveningPlan.None;
            Tonight.HasAnswered = true;
            if (plan == EveningPlan.None)
                ModEntry.ConversationBridge.ShowCompanionBubble(who, Line(who, "evening.nevermind", new { playerName = NameFor(who, me) }), 3200);
            else
                Tonight.Next = (() => Begin(who, plan), Now + 160);
        }, who);
        CloudWheel.TakeOver(who, everyAnswer: true);
    }

    /// <summary>The two of you, and nothing else to do tonight.</summary>
    internal static bool Begin(NPC who, EveningPlan plan)
    {
        Tonight.HasAnswered = true;
        if (Context.IsMainPlayer)
            NpcActionExecutor.Instance.SpendTheEvening(who.Name, Game1.player.UniqueMultiplayerID);
        else
            TogetherPost.Send("evening.busy", who.Name);
        switch (plan)
        {
            case EveningPlan.Film:
                return HomeFilm.Open(who);
            case EveningPlan.Fruit:
                Game1.activeClickableMenu = new FruitRow(who);
                return true;
            case EveningPlan.Pairs:
                Game1.activeClickableMenu = new PairsGame(who);
                return true;
            case EveningPlan.Nests:
                Game1.activeClickableMenu = new NestsGame(who);
                return true;
            case EveningPlan.Fences:
                Game1.activeClickableMenu = new FencesGame(who);
                return true;
            case EveningPlan.Pancakes:
                Game1.activeClickableMenu = new PancakeGame(who);
                return true;
            case EveningPlan.Glasses:
                Game1.activeClickableMenu = new GlassesGame(who);
                return true;
            case EveningPlan.Dance:
                // somebody turns the radio on
                _radioUntil = Now + 20000;
                Tomorrow.SleepWell(Game1.player, wasFun: true);
                return GameHost.Ask(GameKind.Dance, who);
            default:
                return false;
        }
    }

    // ------------------------------------------------------------------ before going to sleep
    /// <summary>The game asks whether you want to go to sleep: with somebody at the other side of the bed, there is something else to say.</summary>
    internal static void MenuChanged(IClickableMenu? now)
    {
        if (!IsOn || !TogetherOptions.Current.PillowTalk || now is not DialogueBox { isQuestion: true } || Game1.currentLocation is not FarmHouse house || house.lastQuestionKey != "Sleep" || Tonight.HasTalked)
            return;
        if (Bedmate(house) is not { } mate)
            return;
        string question = Game1.content.LoadString("Strings\\Locations:FarmHouse_Bed_GoToSleep");
        Response[] plain = DevicePieces.YesOrNo(house);
        house.createQuestionDialogue(question, new[] { plain[0], new Response("evening_talk", I18n.Get("evening.bed.talk", new { npcName = mate.displayName })), plain[^1] }, (_, key) =>
        {
            if (key == "evening_talk")
                Tonight.Next = (() => OpenTalk(mate), Now + 60);
            else if (key == plain[0].responseKey)
                Sleep(house);
        });
    }

    /// <summary>Whoever sleeps at the other side of the bed, if they are at home.</summary>
    internal static NPC? Bedmate(FarmHouse house)
    {
        Farmer me = Game1.player;
        return Partners(me).FirstOrDefault(who => ReferenceEquals(who.currentLocation, house) && !who.IsInvisible && me.friendshipData.TryGetValue(who.Name, out Friendship? bond) && bond.IsMarried() && !bond.IsRoommate());
    }

    internal static void OpenTalk(NPC mate)
    {
        Tonight.HasTalked = true;
        Game1.activeClickableMenu = new PillowRoom(mate);
    }

    internal static void Sleep(GameLocation house) => DevicePieces.Answer(house, "Sleep_Yes");

    internal static void NewDay()
    {
        Nights.Value = new Night { Day = Game1.Date.TotalDays };
        Tomorrow.WakeUp(Game1.player);
    }
}
