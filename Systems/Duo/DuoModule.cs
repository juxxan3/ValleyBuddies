using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Monsters;
using StardewValley.Tools;
using ValleyBuddies.Config;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Keepsakes;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Systems.Walking;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Duo;

/// <summary>
/// Fighting side by side fills five stars, sooner with the friends who know you better. With the five lit, one key makes the
/// two of you strike together, each neighbor in their own way. Everything here happens on the computer of whoever fights;
/// the host only keeps the companion still meanwhile.
/// </summary>
internal static class DuoModule
{
    /// <summary>Stars that a strike needs.</summary>
    internal const int Stars = 5;

    private const float Near = 18f, Anywhere = 400f;                // tiles between the two of them, to fight together and to be called
    private const int Wide = 11, Tall = 8;                          // tiles around the player that the strike reaches
    private const double AskAgainMs = 700, ShownMs = 1500;

    /// <summary>Asks the host to leave a companion alone for a moment, and to put them beside whoever calls.</summary>
    public sealed class Stay
    {
        public string Who { get; set; } = string.Empty;
        public int Ticks { get; set; }
        public bool Comes { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
    }

    private sealed class Gauge
    {
        public float Filled;                                        // from 0 to 1
        public double Changed = -9999, Ready = -1;
    }

    /// <summary>What each player of this computer has.</summary>
    private sealed class Mine
    {
        public readonly Dictionary<string, Gauge> Gauges = new(StringComparer.Ordinal);
        public readonly Dictionary<Monster, int> Health = new();
        public readonly HashSet<string> StruckToday = new(StringComparer.Ordinal);
        public GameLocation? Place;
        public double Asked = -9999, Told = -9999;
        public string? Posing;                                      // the strike waits for the face of the farmer
        public int Waited, WholeOn = -1;
        public DuoFace.Art? Face;
        public bool FaceTried;
    }

    private static readonly PerScreen<Mine> Own = new(() => new Mine());
    private static readonly Dictionary<string, ulong> Still = new(StringComparer.Ordinal);
    private static readonly List<Monster> Gone = new();
    private static IMonitor? _monitor;

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal static bool Enabled => TogetherOptions.Current.DuoStrikes;

    internal static void Initialize(IMonitor monitor)
    {
        _monitor = monitor;
        DuoShow.Initialize();
        TogetherPost.On<Stay>("DuoStay", (from, note) => Keep(note, Game1.GetPlayer(from)?.currentLocation));
    }

    // ------------------------------------------------------------------ keeping the companion still
    /// <summary>What every computer does with the note: nobody moves them, and the host brings them if they were called.</summary>
    private static void Keep(Stay note, GameLocation? place)
    {
        Still[note.Who] = ModEntry.CurrentTick + (ulong)Math.Max(0, note.Ticks);
        if (!note.Comes || !Context.IsMainPlayer || place?.getCharacterFromName(note.Who) is not { } who)
            return;
        who.Halt();
        who.controller = null;
        who.temporaryController = null;
        who.Position = new Vector2(note.X, note.Y);
    }

    private static void Tell(Stay note)
    {
        Keep(note, Game1.currentLocation);
        TogetherPost.Send("DuoStay", note);
    }

    /// <summary>A place at the side of the player where the enemies are not, or nothing if they are already side by side.</summary>
    private static Vector2? Beside(Farmer me, NPC who, List<Monster> enemies)
    {
        Vector2 feet = Trail.FeetOf(me), now = Trail.FeetOf(who) - feet, middle = Vector2.Zero;
        foreach (Monster monster in enemies)
            middle += (monster.getStandingPosition() - me.getStandingPosition()) / enemies.Count;
        if (Math.Abs(now.X) is > 48f and < 150f && Math.Abs(now.Y) < 60f)
            return null;
        float away = middle.X > 0f ? -1f : 1f;
        Vector2? best = null;
        float least = float.MaxValue;
        foreach (float x in new[] { 72f, 60f, 96f, 0f })
        {
            for (int side = -1; side <= 1; side += 2)
            {
                foreach (float y in new[] { 0f, -26f, 26f, 60f, -60f })
                {
                    if (x == 0f && Math.Abs(y) < 50f)
                        continue;
                    var step = new Vector2(x * side, y);
                    float cost = Math.Abs(y) + Math.Abs(x - 72f) + (side == (int)away ? 0f : 40f);
                    if (cost >= least || !Stride.Stands(me.currentLocation, who, feet + step) || !Stride.Clear(me.currentLocation, who, feet, feet + step))
                        continue;
                    (best, least) = (feet + step, cost);
                }
            }
        }
        // from the middle of their feet to the corner the game keeps
        return best is { } spot ? spot - (Trail.FeetOf(who) - who.Position) : null;
    }

    /// <summary>Whether somebody is in the middle of a strike, and nobody has to move them.</summary>
    internal static bool Holds(string who) => Still.TryGetValue(who, out ulong until) && ModEntry.CurrentTick < until;

    // ------------------------------------------------------------------ what the card and the clouds ask
    /// <summary>How full the stars of somebody are, from 0 to 1.</summary>
    internal static float FilledOf(string who) => Own.Value.Gauges.TryGetValue(who, out Gauge? gauge) ? gauge.Filled : 0f;

    internal static bool IsReady(string who) => FilledOf(who) >= 1f;

    /// <summary>For how long this one has been ready, in milliseconds; -1 when it is not.</summary>
    internal static double ReadyFor(string who) => Own.Value.Gauges.TryGetValue(who, out Gauge? gauge) && gauge.Filled >= 1f ? Now - gauge.Ready : -1;

    internal static bool IsBusy => DuoShow.IsOn || Own.Value.Posing != null || Game1.activeClickableMenu is DuoCutIn;

    /// <summary>How many monsters fill the stars: fewer with those who know you better.</summary>
    private static float Needs(NPC who)
    {
        if (CloudWheel.IsRomantic(who))
            return 5f;
        int hearts = CloudWheel.Hearts(who, out _);
        return hearts >= 8 ? 6f : hearts >= 4 ? 7f : 9f;
    }

    // ------------------------------------------------------------------ time
    internal static void NewDay()
    {
        Mine mine = Own.Value;
        mine.Gauges.Clear();
        mine.Health.Clear();
        mine.StruckToday.Clear();
    }

    internal static void Forget()
    {
        DuoShow.Forget();
        DuoInk.Forget();
        Own.ResetAllScreens();
        Still.Clear();
    }

    internal static void Tick(uint tick)
    {
        DuoShow.Tick();
        Mine mine = Own.Value;
        if (mine.Posing != null)
        {
            // one drawing of the world is enough for the face; if there is none, the scene goes on without it
            if (mine.FaceTried || ++mine.Waited > 12)
                Open(mine);
            return;
        }
        if (!Enabled || Game1.eventUp || Game1.currentLocation == null || DuoShow.IsOn)
            return;
        if (tick % 10 == 0 && Game1.activeClickableMenu == null)
            Watch(mine);
        if (Now - mine.Asked < AskAgainMs && Game1.activeClickableMenu == null)
            Ask(mine, again: true);
    }

    /// <summary>What the monsters of this place have lost since the last look goes to the stars of whoever is beside you.</summary>
    private static void Watch(Mine mine)
    {
        GameLocation place = Game1.currentLocation;
        if (!ReferenceEquals(place, mine.Place))
        {
            mine.Place = place;
            mine.Health.Clear();
        }
        float gained = 0f;
        foreach (NPC npc in place.characters)
        {
            if (npc is not Monster monster)
                continue;
            int health = Math.Max(0, monster.Health);
            if (mine.Health.TryGetValue(monster, out int before) && health < before)
                gained += Worth(monster, before - health);
            mine.Health[monster] = health;
        }
        if (mine.Health.Count > 0)
        {
            Gone.Clear();
            foreach (KeyValuePair<Monster, int> known in mine.Health)
            {
                if (place.characters.Contains(known.Key))
                    continue;
                gained += Worth(known.Key, known.Value);
                Gone.Add(known.Key);
            }
            foreach (Monster monster in Gone)
                mine.Health.Remove(monster);
            Gone.Clear();
        }
        if (gained > 0f)
            Fill(mine, gained);
    }

    /// <summary>A whole monster is worth one; the great ones, one for every two hundred points.</summary>
    private static float Worth(Monster monster, int lost) => Math.Max(lost / (float)Math.Max(1, monster.MaxHealth), lost / 200f);

    private static void Fill(Mine mine, float gained)
    {
        foreach (NPC who in KeepsakesModule.MyCompanionsHere(Game1.player, Near))
        {
            if (!DuoArts.CanStrike(who))
                continue;
            if (!mine.Gauges.TryGetValue(who.Name, out Gauge? gauge))
                mine.Gauges[who.Name] = gauge = new Gauge();
            if (gauge.Filled >= 1f)
                continue;
            gauge.Filled = Math.Min(1f, gauge.Filled + gained / Needs(who));
            gauge.Changed = Now;
            if (gauge.Filled >= 0.999f)
                BeReady(who, gauge);
        }
    }

    private static void BeReady(NPC who, Gauge gauge)
    {
        gauge.Filled = 1f;
        gauge.Ready = gauge.Changed = Now;
        if (Game1.soundBank?.Exists("yoba") == true && Game1.playSound("yoba", 1500, out ICue cue))
            cue.Volume = 0.7f;
        Line(who, "ready", 6, 3200);
    }

    /// <summary>One of the things they say, by the start of its key.</summary>
    private static void Line(NPC who, string kind, int many, int ms)
    {
        string text = I18n.Get($"duo.{kind}.{Game1.random.Next(1, many + 1)}", new { playerName = Game1.player.Name, npcName = who.displayName ?? who.Name });
        ModEntry.ConversationBridge.ShowCompanionBubble(who, text, ms);
    }

    // ------------------------------------------------------------------ asking for it
    /// <summary>The key was pressed. True when it was for this, so nobody else has to answer to it.</summary>
    internal static bool Press()
    {
        Mine mine = Own.Value;
        if (!Enabled || IsBusy || Game1.eventUp || ReadyOne(mine) == null)
            return false;
        mine.Asked = Now;
        Ask(mine, again: false);
        return true;
    }

    /// <summary>The nearest of the ones who are ready. It does not matter how far they have gone: they come when they are called.</summary>
    private static NPC? ReadyOne(Mine mine)
    {
        NPC? best = null;
        float nearest = float.MaxValue;
        foreach (NPC who in KeepsakesModule.MyCompanionsHere(Game1.player, Anywhere))
        {
            float far = Vector2.Distance(who.Tile, Game1.player.Tile);
            if (far < nearest && mine.Gauges.TryGetValue(who.Name, out Gauge? gauge) && gauge.Filled >= 1f)
                (best, nearest) = (who, far);
        }
        return best;
    }

    private static void Ask(Mine mine, bool again)
    {
        // in the middle of a swing it waits until the swing is over
        if (!Context.CanPlayerMove || Game1.player.UsingTool || Game1.player.isEating || Game1.player.health <= 0)
            return;
        mine.Asked = -9999;
        if (ReadyOne(mine) is not { } who)
            return;
        if (Enemies().Count == 0)
        {
            if (!again && Now - mine.Told > 3500)
            {
                mine.Told = Now;
                Line(who, "save", 3, 2800);
            }
            return;
        }
        Start(who);
    }

    /// <summary>From here on nothing can go wrong for them: the monsters stay where they are and nobody can hurt the player.</summary>
    internal static void Start(NPC who)
    {
        Mine mine = Own.Value;
        if (IsBusy)
            return;
        if (mine.Gauges.TryGetValue(who.Name, out Gauge? gauge))
            gauge.Filled = 0f;
        Farmer me = Game1.player;
        me.Halt();
        me.freezePause = 900;
        Protect(me, 6000);
        foreach (Monster monster in Enemies())
            monster.stunTime.Value = Math.Max(monster.stunTime.Value, 5200);
        Tell(new Stay { Who = who.Name, Ticks = 330 });
        who.Halt();

        if (TogetherOptions.Current.DuoScene == TogetherOptions.SceneOff)
        {
            Vector2 was = who.getStandingPosition();
            Call(who);
            Strike(who, was);
            return;
        }
        mine.Posing = who.Name;
        mine.Waited = 0;
        mine.Face = null;
        mine.FaceTried = false;
    }

    /// <summary>Wherever they were, they fight at your side.</summary>
    private static void Call(NPC who)
    {
        if (Beside(Game1.player, who, Enemies()) is { } spot)
            Tell(new Stay { Who = who.Name, Ticks = 330, Comes = true, X = spot.X, Y = spot.Y });
    }

    /// <summary>Called when the world has been drawn: the farmer sits for the portrait.</summary>
    internal static void TakeFace(SpriteBatch b)
    {
        Mine mine = Own.Value;
        if (mine.Posing == null || mine.FaceTried)
            return;
        mine.FaceTried = true;
        mine.Face = DuoFace.OfFarmer(b, Game1.player, _monitor);
    }

    private static void Open(Mine mine)
    {
        string name = mine.Posing!;
        mine.Posing = null;
        NPC? who = Game1.currentLocation?.getCharacterFromName(name);
        if (who == null || Game1.activeClickableMenu != null || Game1.eventUp)
            return;
        bool whole = TogetherOptions.Current.DuoScene == TogetherOptions.SceneWhole && mine.WholeOn != Game1.Date.TotalDays;
        mine.WholeOn = Game1.Date.TotalDays;
        DuoShow.HideHud();
        Vector2 was = who.getStandingPosition();
        Game1.activeClickableMenu = new DuoCutIn(DuoArts.Of(who), who, mine.Face, whole, IsShining(who), () => Strike(who, was, dark: true));
        Call(who);                                          // behind the faces nobody sees it
    }

    /// <summary>With the twelve stars of their sky lit, the figure they draw fights too.</summary>
    private static bool IsShining(NPC who) => SkyMemory.Of(Game1.player, who.Name).Stars.Count >= SkyFigure.Full;

    // ------------------------------------------------------------------ the strike
    /// <summary>The monsters that are close enough to the player to be on the screen.</summary>
    private static List<Monster> Enemies()
    {
        var found = new List<Monster>();
        Vector2 me = Game1.player.getStandingPosition();
        foreach (NPC npc in Game1.currentLocation.characters)
        {
            if (npc is Monster { IsInvisible: false } monster && monster.Health > 0 && Reaches(me, monster))
                found.Add(monster);
        }
        return found;
    }

    private static bool Reaches(Vector2 me, Monster monster)
    {
        Vector2 far = monster.getStandingPosition() - me;
        return Math.Abs(far.X) < Wide * 64f && Math.Abs(far.Y) < Tall * 64f;
    }

    private static void Strike(NPC who, Vector2 was, bool dark = false)
    {
        Farmer me = Game1.player;
        if (!ReferenceEquals(who.currentLocation, me.currentLocation))
            return;
        DuoArt art = DuoArts.Of(who);
        (Vector2 center, Vector2[] spots) = Aim(me, who, Enemies());

        bool shining = IsShining(who);
        DuoShow.Stage stage = DuoShow.Begin(who, me, art, center, spots, Game1.random.Next(1, 100000), shining, mine: true, WeaponOf(me));
        stage.Power = PowerOf(who, me, art, shining);
        stage.Dark = dark;
        if (Vector2.Distance(was, who.getStandingPosition()) > 130f)
            stage.CameFrom = was;
        me.freezePause = (int)stage.Length + 40;
        Protect(me, (int)stage.Length + 1500);
        stage.Over = () => After(who);
    }

    /// <summary>
    /// Where each enemy is, the nearest ones first, and the middle of it all: as close as it can be to the middle of the
    /// enemies, but on the screen, and to one side of the two of them, so nothing enormous falls on their heads.
    /// </summary>
    internal static (Vector2 Center, Vector2[] Spots) Aim(Farmer me, NPC who, List<Monster> enemies)
    {
        Vector2 home = me.getStandingPosition(), mate = who.getStandingPosition(), middle = Vector2.Zero;
        enemies.Sort((x, y) => Vector2.DistanceSquared(x.Position, me.Position).CompareTo(Vector2.DistanceSquared(y.Position, me.Position)));
        var spots = new Vector2[Math.Min(9, enemies.Count)];
        for (int i = 0; i < enemies.Count; i++)
        {
            Point body = enemies[i].GetBoundingBox().Center;
            if (i < spots.Length)
                spots[i] = new Vector2(body.X, body.Y - 12f);
            middle += new Vector2(body.X, body.Y);
        }
        middle = enemies.Count > 0 ? middle / enemies.Count : home + new Vector2(mate.X > home.X ? -200f : 200f, 40f);

        static float Crowds(Vector2 at, Vector2 someone) => Math.Max(0f, 240f - ((at - someone) * new Vector2(1f, 1.7f)).Length()) * 3f;

        Vector2 best = home;
        float least = float.MaxValue;
        for (int x = -11; x <= 11; x++)
        {
            for (int y = -5; y <= 5; y++)
            {
                Vector2 at = home + new Vector2(x * 30f, y * 34f);
                float cost = Vector2.Distance(at, middle) + Crowds(at, home) + Crowds(at, mate) + (Utility.isOnScreen(at, -150) ? 0f : 900f);
                if (cost < least)
                    (best, least) = (at, cost);
            }
        }
        return (best, spots.Length > 0 ? spots : new[] { best });
    }

    /// <summary>What the farmer fights with: what they have in their hands, or the best they carry.</summary>
    internal static string WeaponOf(Farmer me)
    {
        if (me.CurrentTool is MeleeWeapon held)
            return held.GetDrawnItemId();
        MeleeWeapon? best = null;
        float most = -1f;
        foreach (Item? item in me.Items)
        {
            if (item is not MeleeWeapon weapon)
                continue;
            float worth = weapon.isScythe() ? 0f : weapon.minDamage.Value + weapon.maxDamage.Value;
            if (worth > most)
                (best, most) = (weapon, worth);
        }
        return best?.GetDrawnItemId() ?? string.Empty;
    }

    /// <summary>The better weapon of the two, and what they mean to each other.</summary>
    private static int PowerOf(NPC who, Farmer me, DuoArt art, bool shining)
    {
        float best = 20f;
        foreach (Item? item in me.Items)
        {
            if (item is MeleeWeapon weapon && !weapon.isScythe())
                best = Math.Max(best, (weapon.minDamage.Value + weapon.maxDamage.Value) / 2f);
        }
        ResolvedCompanionGear gear = CompanionGearResolver.Resolve(who.Name, me);
        if (gear.HasWeapon)
            best = Math.Max(best, (gear.WeaponMinDamage + gear.WeaponMaxDamage) / 2f);
        return (int)(best * (2.2f + 0.14f * CloudWheel.Hearts(who, out _)) * art.Power * (shining ? 1.25f : 1f));
    }

    private static void Protect(Farmer me, int ms)
    {
        me.temporarilyInvincible = true;
        me.flashDuringThisTemporaryInvincibility = false;
        me.temporaryInvincibilityTimer = 0;
        me.currentTemporaryInvincibilityDuration = ms;
    }

    /// <summary>One of the three blows lands: a fifth of the strength each of the first two, and the rest in the last.</summary>
    internal static void Land(DuoShow.Stage stage, int blow)
    {
        bool last = blow == 2;
        int hurt = Math.Max(1, (int)(stage.Power * (last ? 0.6f : 0.2f)));
        foreach (Monster monster in Enemies())
        {
            int health = monster.Health;
            Point middle = monster.GetBoundingBox().Center;
            if (monster.isInvincible())
            {
                // somebody hit them just before, and with the world stopped they would stay out of reach until the end
                monster.invincibleCountdown = 0;
                monster.stopGlowing();
            }
            // a single point, so nobody pays for the one beside them; as a projectile, no rock is in the way, and the last one
            // counts as a bomb: it opens shells and leaves no mummy half dead
            stage.Place.damageMonster(new Rectangle(middle.X, middle.Y, 1, 1), (int)(hurt * 0.92f), (int)(hurt * 1.08f) + 1, isBomb: last, knockBackModifier: last ? 1.4f : 0f, addedPrecision: 100, critChance: 0f, critMultiplier: 1f, triggerMonsterInvincibleTimer: false, stage.Owner, isProjectile: true);
            stage.Hurt += Math.Max(0, health - Math.Max(0, monster.Health));
            if (monster.Health > 0)
                monster.stunTime.Value = last ? stage.Art.Stun : Math.Max(monster.stunTime.Value, 2600);
        }
        if (!last)
            return;

        if (stage.Art.Heal > 0f)
        {
            Farmer me = stage.Owner;
            int more = Math.Min(me.maxHealth - me.health, (int)(me.maxHealth * stage.Art.Heal));
            if (more > 0)
            {
                me.health += more;
                stage.Place.debris.Add(new Debris(more, me.getStandingPosition(), Color.LimeGreen, 1f, me));
            }
            me.Stamina = Math.Min(me.MaxStamina, me.Stamina + 80f * stage.Art.Heal);
        }
        if (stage.Art.Shape is DuoShape.Hammer or DuoShape.Bombs && stage.Place is MineShaft or VolcanoDungeon)
            BreakStones(stage);
    }

    /// <summary>The hammers and the bombs also open the way: only stones, and only in the caves.</summary>
    private static void BreakStones(DuoShow.Stage stage)
    {
        var middle = new Point((int)(stage.Center.X / 64f), (int)(stage.Center.Y / 64f));
        for (int x = -4; x <= 4; x++)
        {
            for (int y = -3; y <= 3; y++)
            {
                var tile = new Vector2(middle.X + x, middle.Y + y);
                if (x * x / 16f + y * y / 9f <= 1.05f && stage.Place.objects.TryGetValue(tile, out StardewValley.Object? stone) && stone.IsBreakableStone() && stone.onExplosion(stage.Owner))
                    stage.Place.destroyObject(tile, stage.Owner);
            }
        }
    }

    private static void After(NPC who)
    {
        Mine mine = Own.Value;
        Farmer me = Game1.player;
        mine.Health.Clear();                                // what the strike has done does not pay for the next one
        Tell(new Stay { Who = who.Name });
        if (me.freezePause > 0)
            me.freezePause = 1;
        Line(who, "after", 6, 3000);
        if (mine.StruckToday.Add(who.Name) && me.friendshipData.ContainsKey(who.Name))
            me.changeFriendship(10, who);
        SkyMoments.Tell(me, who.Name, "duo");
    }

    // ------------------------------------------------------------------ over their heads
    /// <summary>
    /// The five stars over the head of a companion: they are seen for a moment when one of them grows, and all the time, going
    /// around the key, once the strike is ready. When the companion is out of sight, or in the middle of a sentence, the key is
    /// over the head of the farmer.
    /// </summary>
    internal static void Draw(SpriteBatch b)
    {
        Mine mine = Own.Value;
        if (!Enabled || mine.Gauges.Count == 0 || IsBusy || Game1.eventUp || Game1.activeClickableMenu != null)
            return;
        double now = Now;
        bool overMe = false;
        foreach ((string name, Gauge gauge) in mine.Gauges)
        {
            bool ready = gauge.Filled >= 1f;
            double since = now - (ready ? gauge.Ready : gauge.Changed);
            if (gauge.Filled <= 0f || !ready && since > ShownMs)
                continue;
            NPC? who = Game1.currentLocation?.getCharacterFromName(name);
            if (who == null)
                continue;
            Vector2 head = CloudSpeech.HeadOf(who) - new Vector2(0f, 46f);
            bool free = !who.IsInvisible && !CloudSpeech.IsTalking(who) && !who.IsEmoting && !CloudThought.IsThinking(who.Name)
                && CloudSpeech.IsClear(head - new Vector2(0f, 14f), Game1.viewport.Width, Game1.viewport.Height);
            if (free)
            {
                if (ready)
                    DrawReady(b, head - new Vector2(0f, 14f), since, now);
                else
                    DrawGrowing(b, head, gauge.Filled, since, now);
            }
            else if (ready && !overMe && !Game1.player.IsEmoting)
            {
                overMe = true;
                DrawReady(b, Game1.player.getLocalPosition(Game1.viewport) + new Vector2(32f, -124f), since, now);
            }
        }
    }

    private static void DrawGrowing(SpriteBatch b, Vector2 head, float filled, double since, double now)
    {
        float shown = (float)Math.Clamp(Math.Min(since / 120, (ShownMs - since) / 260), 0, 1);
        for (int i = 0; i < Stars; i++)
        {
            float way = (i - 2) * 0.34f, light = Math.Clamp(filled * Stars - i, 0f, 1f);
            Vector2 at = head + new Vector2(MathF.Sin(way) * 74f, (1f - MathF.Cos(way)) * 74f - 8f);
            at = new Vector2(MathF.Round(at.X), MathF.Round(at.Y));
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X - 6, (int)at.Y - 6, 12, 12), new Color(24, 20, 48) * (0.75f * shown));
            b.Draw(Game1.staminaRect, new Rectangle((int)at.X - 3, (int)at.Y - 3, 6, 6), new Color(120, 124, 176) * shown);
            if (light > 0f)
                SkyInk.Star(b, at, light >= 1f ? SkyInk.Medium : SkyInk.Small, false, shown * (0.4f + 0.6f * light), light >= 1f ? 4f : 3f, now, i);
        }
    }

    private static void DrawReady(SpriteBatch b, Vector2 at, double since, double now)
    {
        float open = (float)Math.Clamp(since / 320, 0, 1), swell = 1f + 0.5f * (1f - open) * MathF.Sin(open * MathF.PI), hop = MathF.Abs(MathF.Sin((float)now * 0.0052f)) * 7f;
        at -= new Vector2(0f, hop);
        SkyInk.Shine(b, at, SkyInk.Large, false, 0.55f * open, 6f);
        for (int i = 0; i < Stars; i++)
        {
            float way = i * MathF.Tau / Stars + (float)now * 0.0022f;
            SkyInk.Star(b, at + new Vector2(MathF.Cos(way) * 46f, MathF.Sin(way) * 25f) * (1.6f - 0.6f * open), SkyInk.Medium, false, open, 4f, now, i);
        }
        DrawKey(b, at, swell, open);
    }

    /// <summary>The key of the strike, as it is on the keyboard or on the gamepad.</summary>
    internal static void DrawKey(SpriteBatch b, Vector2 at, float swell, float open) => DrawCap(b, KeyName(), at, swell, open);

    /// <summary>Any key, drawn as the ones of a keyboard.</summary>
    internal static void DrawCap(SpriteBatch b, string key, Vector2 at, float swell, float open)
    {
        Vector2 size = Game1.smallFont.MeasureString(key);
        int wide = Math.Max(40, (int)size.X + 22), tall = 40;
        var cap = new Rectangle((int)(at.X - wide / 2f * swell), (int)(at.Y - tall / 2f * swell), (int)(wide * swell), (int)(tall * swell));
        // a key of the keyboard
        b.Draw(Game1.staminaRect, new Rectangle(cap.X - 4, cap.Y, cap.Width + 8, cap.Height + 4), new Color(52, 30, 40) * open);
        b.Draw(Game1.staminaRect, new Rectangle(cap.X, cap.Y - 4, cap.Width, cap.Height + 12), new Color(52, 30, 40) * open);
        b.Draw(Game1.staminaRect, cap, new Color(206, 176, 128) * open);
        b.Draw(Game1.staminaRect, new Rectangle(cap.X, cap.Y, cap.Width, cap.Height - 6), new Color(255, 240, 206) * open);
        b.DrawString(Game1.smallFont, key, new Vector2((int)(at.X - size.X / 2f + 1f), (int)(at.Y - size.Y / 2f - 1f)), new Color(92, 44, 36) * open);
    }

    /// <summary>What the key is called for whoever is playing now, with a keyboard or a gamepad.</summary>
    internal static string KeyName()
    {
        string any = string.Empty;
        foreach (Keybind bind in TogetherOptions.Current.DuoKey.Keybinds)
        {
            if (!bind.IsBound || bind.Buttons.Length == 0)
                continue;
            bool pad = bind.Buttons[0].TryGetController(out _);
            string name = string.Join("+", Array.ConvertAll(bind.Buttons, static button => button switch
            {
                SButton.LeftStick => "L3",
                SButton.RightStick => "R3",
                SButton.LeftShoulder => "LB",
                SButton.RightShoulder => "RB",
                SButton.LeftTrigger => "LT",
                SButton.RightTrigger => "RT",
                _ => button.ToString()
            }));
            if (pad == Game1.options.gamepadControls)
                return name;
            any = any.Length == 0 ? name : any;
        }
        return any.Length == 0 ? "?" : any;
    }

    // ------------------------------------------------------------------ for the tests
    internal static void FillNow(NPC who)
    {
        Gauge gauge = Own.Value.Gauges.TryGetValue(who.Name, out Gauge? known) ? known : Own.Value.Gauges[who.Name] = new Gauge();
        BeReady(who, gauge);
    }
}
