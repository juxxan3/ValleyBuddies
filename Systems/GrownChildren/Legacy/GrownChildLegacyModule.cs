using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.GrownChildren.Stage;
using ValleyBuddies.Systems.GrownChildren.Town;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Legacy;

/// <summary>
/// The end of the road: a married grown child writes home that a baby is coming, the grandchild is born and gets a name,
/// and a few mornings later the player's own grandfather comes back once more to say what he thinks of it all.
/// The day after, Lewis hands over a second envelope the old man left for exactly this day.
///
/// Everything here belongs to one player: it reads that player's children and writes only that player's own
/// <see cref="Farmer.modData"/>, mail and flags, so it is safe in co-op and never touches the world.
/// The rest of the mod needs one line: <see cref="Register"/>.
/// </summary>
public static class GrownChildLegacyModule
{
    private const string DataPrefix = "ValleyBuddies/Legacy/";
    private const string EndingFlag = "ValleyBuddies_LegacyEnding";
    private const string SecondLetterId = "ValleyBuddies_LegacySecondLetter";
    private const string SaplingId = "(O)633";

    /// <summary>Days from the wedding to the news, from the news to the birth and from the birth to the visit.</summary>
    private const int DaysToNews = 28, DaysToBirth = 14, DaysToVisit = 3;

    private static readonly string[] Names = { "Alma", "Leo", "Iris", "Teo", "Nora", "Milo", "Lia", "Noa", "Elio", "Maia", "Abel", "Luna" };

    private static IMonitor? _monitor;
    private static bool _visitPending;
    private static int _waited;

    /// <summary>
    /// What is known about one grandchild. Lives in the grandparent's own mod data as "newsDay|birthDay|name|look|pace", where the look is "b" or "g"
    /// and the pace is "1" for those who take as long to grow as the children of the player: all the ones born since version 13.1.2.
    /// </summary>
    private readonly record struct Grandchild(int NewsDay, int BirthDay, string Name, string Look = "", bool IsSlow = false)
    {
        public bool Born => this.BirthDay > 0 && this.Name.Length > 0;

        public static Grandchild Parse(string? raw)
        {
            string[] parts = (raw ?? string.Empty).Split('|');
            if (parts.Length < 3 || !int.TryParse(parts[0], out int news) || !int.TryParse(parts[1], out int birth))
                return default;
            return new Grandchild(news, birth, parts[2], parts.Length > 3 ? parts[3] : string.Empty, parts.Length > 4 && parts[4] == "1");
        }

        public override string ToString() => $"{this.NewsDay}|{this.BirthDay}|{this.Name}|{this.Look}" + (this.IsSlow ? "|1" : string.Empty);
    }

    public static void Register(IModHelper helper, IMonitor monitor)
    {
        _monitor = monitor;
        helper.Events.GameLoop.DayStarted += (_, _) => Safely(OnDayStarted);
        helper.Events.GameLoop.OneSecondUpdateTicked += (_, _) => Safely(TryStartVisit);
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => _visitPending = false;
        helper.ConsoleCommands.Add("vb_legacy", "Grandchild and ending. Usage: vb_legacy status | news | birth | visit | reset", (_, args) => Safely(() => Command(args)));
    }

    /// <summary>The names of the grandchildren this player already has, for other parts of the mod.</summary>
    public static IEnumerable<string> GrandchildrenOf(Farmer grandparent)
    {
        return MyChildren(grandparent).Select(child => Read(grandparent, child)).Where(baby => baby.Born).Select(baby => baby.Name);
    }

    // ---------------------------------------------------------------- seen and lived with
    /// <summary>When the news came and when the baby was born, or zero.</summary>
    internal static (int News, int Birth) DaysOf(Farmer me, GrownChildProfile child) => Read(me, child) is var baby && baby.Born ? (baby.NewsDay, baby.BirthDay) : (baby.NewsDay, 0);

    internal static string NameOf(Farmer me, GrownChildProfile child) => Read(me, child).Name ?? string.Empty;

    internal static Little LittleOf(Farmer me, GrownChildProfile child)
    {
        Grandchild baby = Read(me, child);
        return Little.Of(baby.Name ?? string.Empty, IsGirl(child, baby), IsDark(child.Appearance?.SkinIndex ?? 0), AgeOf(baby));
    }

    /// <summary>How old they are, counted like the children of the player: they crawl from day 27 and walk from day 55. Whoever was already growing faster keeps their pace.</summary>
    internal static int AgeOf(Farmer me, GrownChildProfile child) => AgeOf(Read(me, child));

    private static int AgeOf(Grandchild baby)
    {
        int days = Math.Max(0, Game1.Date.TotalDays - baby.BirthDay);
        return baby.IsSlow ? days : days < 14 ? days * 27 / 14 : days < 28 ? 27 + (days - 14) * 2 : days + 27;
    }

    private static readonly Dictionary<int, bool> Dark = new();

    /// <summary>The little ones of the game only come in two tones: the one closest to that of their parent.</summary>
    private static bool IsDark(int skin)
    {
        if (Dark.TryGetValue(skin, out bool known))
            return known;
        var tones = Game1.content.Load<Microsoft.Xna.Framework.Graphics.Texture2D>("Characters\\Farmer\\skinColors");
        var data = new Microsoft.Xna.Framework.Color[tones.Width * tones.Height];
        // on a phone the drawings of the game have a margin around them, and only a piece of one can be read
        tones.GetData(0, new Microsoft.Xna.Framework.Rectangle(0, 0, tones.Width, tones.Height), data, 0, data.Length);
        var tone = data[Math.Clamp(skin, 0, tones.Height - 1) * tones.Width + 1];
        return Dark[skin] = tone.R * 0.3f + tone.G * 0.59f + tone.B * 0.11f < 125f;
    }

    private static bool IsGirl(GrownChildProfile child, Grandchild baby) => baby.Look switch { "g" => true, "b" => false, _ => (child.ChildNpcId.Sum(static letter => letter) + baby.NewsDay) % 2 == 0 };

    /// <summary>Some names that nobody in the family has.</summary>
    internal static string[] NamesFor(Farmer me, GrownChildProfile child, int many)
    {
        var taken = new HashSet<string>(GrandchildrenOf(me), StringComparer.OrdinalIgnoreCase) { child.DisplayName, me.Name };
        taken.Remove(NameOf(me, child));
        var dice = Utility.CreateRandom(Game1.uniqueIDForThisGame, child.ChildNpcId.GetHashCode(StringComparison.Ordinal) & 0xFFFF, Read(me, child).NewsDay);
        return Names.Where(name => !taken.Contains(name)).OrderBy(_ => dice.Next()).Take(many).ToArray();
    }

    internal static void Name(Farmer me, GrownChildProfile child, string name)
    {
        Grandchild baby = Read(me, child);
        if (baby.Born && !string.IsNullOrWhiteSpace(name))
            Save(me, child, baby with { Name = name });
    }

    private static string AlbumKey(GrownChildProfile child) => DataPrefix + child.ChildNpcId + "/album";

    internal static ChildAlbum AlbumOf(Farmer me, GrownChildProfile child) => ChildAlbum.Read(me.modData.TryGetValue(AlbumKey(child), out string? text) ? text : null);

    /// <summary>Something has been lived with the grandchild for the first time.</summary>
    internal static void Live(Farmer me, GrownChildProfile child, string moment, string what = "")
    {
        ChildAlbum album = AlbumOf(me, child);
        if (album.Add(moment, Game1.Date.TotalDays, what))
            me.modData[AlbumKey(child)] = album.Line();
    }

    private static void Safely(Action act)
    {
        try
        {
            act();
        }
        catch (Exception ex)
        {
            _monitor?.Log($"[GrownChildren][Legacy] {ex}", LogLevel.Warn);
        }
    }

    private static IEnumerable<GrownChildProfile> MyChildren(Farmer who)
    {
        return GrownChildRegistryService.Instance.GetAllProfiles()
            .Where(profile => profile != null && !string.IsNullOrWhiteSpace(profile.ChildNpcId) && profile.OwnerFarmerId == who.UniqueMultiplayerID);
    }

    private static Grandchild Read(Farmer who, GrownChildProfile child)
    {
        return who.modData.TryGetValue(DataPrefix + child.ChildNpcId, out string? raw) ? Grandchild.Parse(raw) : default;
    }

    private static void Save(Farmer who, GrownChildProfile child, Grandchild baby) => who.modData[DataPrefix + child.ChildNpcId] = baby.ToString();

    private static void OnDayStarted()
    {
        if (!Context.IsWorldReady)
            return;
        Farmer me = Game1.player;
        int today = Game1.Date.TotalDays;
        int firstBirth = int.MaxValue;
        foreach (GrownChildProfile child in MyChildren(me).ToList())
        {
            Grandchild baby = Read(me, child);
            if (baby.NewsDay == 0)
            {
                if (child.IsMarried && child.PartnerMarriedOnTotalDay > 0 && today >= child.PartnerMarriedOnTotalDay + DaysToNews)
                    Announce(me, child, today);
            }
            else if (!baby.Born)
            {
                if (today >= baby.NewsDay + DaysToBirth)
                    baby = Deliver(me, child, baby, today);
            }

            if (baby.Born)
                firstBirth = Math.Min(firstBirth, baby.BirthDay);
        }

        if (firstBirth != int.MaxValue && today >= firstBirth + DaysToVisit && !me.mailReceived.Contains(EndingFlag) && !GrownChildTownModule.StillBuilding)
        {
            _visitPending = true;
            _waited = 0;
        }
    }

    private static void Announce(Farmer me, GrownChildProfile child, int today)
    {
        Save(me, child, new Grandchild(today, 0, string.Empty));
        // they would rather say it face to face
        Write(me, child, FamilyLife.IsOn ? "come" : "expecting", string.Empty, today);
    }

    private static Grandchild Deliver(Farmer me, GrownChildProfile child, Grandchild baby, int today)
    {
        var taken = new HashSet<string>(GrandchildrenOf(me), StringComparer.OrdinalIgnoreCase);
        string[] free = Names.Where(name => !taken.Contains(name) && !name.Equals(child.DisplayName, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (free.Length == 0)
            free = Names;
        var pick = Utility.CreateRandom(Game1.uniqueIDForThisGame, child.ChildNpcId.GetHashCode(StringComparison.Ordinal) & 0xFFFF, baby.NewsDay);
        baby = baby with { BirthDay = today, Name = free[pick.Next(free.Length)], Look = pick.Next(2) == 0 ? "g" : "b", IsSlow = true };
        Save(me, child, baby);
        Write(me, child, FamilyLife.IsOn ? "waiting" : "born", FamilyLife.IsOn ? string.Empty : baby.Name, today);
        return baby;
    }

    private static string PartnerName(GrownChildProfile child)
    {
        string? name = Game1.getCharacterFromName(child.PartnerNpcId)?.displayName;
        return string.IsNullOrWhiteSpace(name) ? child.PartnerNpcId : name;
    }

    private static void Write(Farmer me, GrownChildProfile child, string kind, string grandchild, int today)
    {
        var tokens = new
        {
            parentTitle = GrownChildRegistryService.ResolveEffectiveParentTitle(child, me),
            childName = child.DisplayName,
            partner = PartnerName(child),
            grandchild,
            playerName = me.Name,
        };
        string body = I18n.Get($"grown_child.legacy.{kind}.text", tokens) + "^^   -" + child.DisplayName + "[#]" + I18n.Get($"grown_child.legacy.{kind}.title", tokens);
        Post(me, $"ValleyBuddies_Legacy_{kind}_{child.ChildNpcId}_{today}", body);
    }

    /// <summary>Puts a letter in this player's mailbox this very morning.</summary>
    private static void Post(Farmer me, string mailId, string body)
    {
        DynamicMailService.Instance?.RegisterAndScheduleLetter(mailId, body, me.UniqueMultiplayerID, ModEntry.MultiplayerSync);
        me.mailForTomorrow.Remove(mailId);
        if (!me.mailbox.Contains(mailId) && !me.mailReceived.Contains(mailId))
            me.mailbox.Add(mailId);
    }

    // ---------------------------------------------------------------- the visit

    /// <summary>Grandpa only comes while the player is still in bed at home, with nothing else going on. Otherwise he waits for another morning.</summary>
    private static void TryStartVisit()
    {
        if (!_visitPending || !Context.IsWorldReady)
            return;
        if (++_waited > 20 || Game1.timeOfDay > 630)
        {
            _visitPending = false;                             // the morning got busy: tomorrow
            return;
        }

        Farmer me = Game1.player;
        if (me.currentLocation is not StardewValley.Locations.FarmHouse home || Game1.eventUp || Game1.CurrentEvent != null || home.currentEvent != null
            || Game1.activeClickableMenu != null || Game1.dialogueUp || Game1.isWarping || Game1.fadeToBlack || Game1.newDay || Utility.isFestivalDay())
            return;

        GrownChildProfile? parent = MyChildren(me).Where(child => Read(me, child).Born).OrderBy(child => Read(me, child).BirthDay).FirstOrDefault();
        if (parent == null)
        {
            _visitPending = false;
            return;
        }

        _visitPending = false;
        Event visit = new(BuildVisit(me, parent, Read(me, parent).Name), null, "-1", me) { markEventSeen = false };
        bool done = false;
        visit.onEventFinished += () =>
        {
            if (done)
                return;
            done = true;
            Safely(() => AfterVisit(me));
        };
        home.startEvent(visit);
    }

    private static void AfterVisit(Farmer me)
    {
        if (!me.mailReceived.Contains(EndingFlag))
            me.mailReceived.Add(EndingFlag);
        if (me.mailReceived.Contains(SecondLetterId) || me.mailbox.Contains(SecondLetterId) || me.mailForTomorrow.Contains(SecondLetterId))
            return;
        string body = I18n.Get("grown_child.legacy.lewis.text") + $"%item id {SaplingId} 1 %%[#]" + I18n.Get("grown_child.legacy.lewis.title");
        DynamicMailService.Instance?.RegisterAndScheduleLetter(SecondLetterId, body, me.UniqueMultiplayerID, ModEntry.MultiplayerSync);
        if (!me.mailForTomorrow.Contains(SecondLetterId))
            me.mailForTomorrow.Add(SecondLetterId);
    }

    /// <summary>
    /// The same staging the game uses for Grandpa: his spirit in the dark, then the night sky. What he says is ours,
    /// and it changes with what this player really did: who they married, the child who left, the town, the baby.
    /// </summary>
    private static string BuildVisit(Farmer me, GrownChildProfile parent, string grandchild)
    {
        var tokens = new { childName = parent.DisplayName, grandchild, spouse = me.getSpouse()?.displayName ?? string.Empty };
        var first = new List<string> { "hello", "farm", "people" };
        if (tokens.spouse.Length > 0)
            first.Add("spouse");
        first.Add("child");
        if (GrownChildTownModule.Finished)
            first.Add("town");
        first.Add("baby");
        string[] second = { "generations", "envelope", "proud" };
        string Say(IEnumerable<string> keys) => string.Join("#$b#", keys.Select(key => Clean(I18n.Get($"grown_child.legacy.grandpa.{key}", tokens))));

        return string.Join("/",
            "grandpas_theme",
            "-2000 -1000",
            "farmer 13 23 2",
            "addTemporaryActor Grandpa 1 1 -100 -100 2 true",
            "skippable",
            "specificTemporarySprite grandpaSpirit",
            "viewport -1000 -1000 true",
            "pause 6000",
            $"speak Grandpa \"{Say(first)}\"",
            "specificTemporarySprite grandpaNight",
            "pause 4000",
            $"speak Grandpa \"{Say(second)}\"",
            "pause 1500",
            "globalFade",
            "removeTemporarySprites",
            "playMusic none",
            "pause 1000",
            "end bed");
    }

    /// <summary>A line inside an event script cannot carry the characters the script itself is written with.</summary>
    private static string Clean(string line) => line.Replace('/', ' ').Replace('"', '\'').Replace("^", " ");

    // ---------------------------------------------------------------- testing

    private static void Command(string[] args)
    {
        if (!Context.IsWorldReady)
            return;
        Farmer me = Game1.player;
        int today = Game1.Date.TotalDays;
        GrownChildProfile? child = MyChildren(me).FirstOrDefault(profile => profile.IsMarried) ?? MyChildren(me).FirstOrDefault();
        string what = args.Length > 0 ? args[0].ToLowerInvariant() : "status";
        if (child == null)
        {
            _monitor?.Log("[Legacy] This player has no grown child yet.", LogLevel.Info);
            return;
        }

        Grandchild baby = Read(me, child);
        switch (what)
        {
            case "news":
                Announce(me, child, today);
                break;
            case "birth":
                if (baby.NewsDay == 0)
                    baby = new Grandchild(today, 0, string.Empty);
                Deliver(me, child, baby, today);
                break;
            case "visit":
                if (!baby.Born)
                    Deliver(me, child, baby.NewsDay == 0 ? new Grandchild(today, 0, string.Empty) : baby, today);
                me.mailReceived.Remove(EndingFlag);
                _visitPending = true;
                _waited = 0;
                break;
            case "reset":
                me.modData.Remove(DataPrefix + child.ChildNpcId);
                me.mailReceived.Remove(EndingFlag);
                me.mailReceived.Remove(SecondLetterId);
                break;
        }

        baby = Read(me, child);
        _monitor?.Log($"[Legacy] child={child.DisplayName} married={child.IsMarried} news={baby.NewsDay} birth={baby.BirthDay} name={baby.Name} ending={me.mailReceived.Contains(EndingFlag)} townBuilding={GrownChildTownModule.StillBuilding}", LogLevel.Info);
    }
}
