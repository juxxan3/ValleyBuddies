using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Air.Craft;
using ValleyBuddies.Systems.Crafts;
using ValleyBuddies.Systems.Keepsakes;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>
/// A picture, a face and a sky for each thing two friends can do. The pictures are real things: objects of the game, tools,
/// the keepsakes of this mod; only what has no object (a hand that waves, a hug) is drawn here.
/// </summary>
internal static class CloudIcons
{
    /// <summary>Faces of a portrait sheet.</summary>
    internal const int Neutral = 0, Happy = 1, Sad = 2, Special = 3, Love = 4;

    /// <summary>
    /// <c>Name</c> is the short text of the option (i18n "wheel." + Name). <c>Picture</c> is "(O)458" for an item,
    /// "keep:whistle" for a keepsake, "cursors:x,y,w,h" for the game's cursor sheet and "own:hand" for one drawn here.
    /// </summary>
    internal readonly record struct Look(string Name, string Picture, CloudMood Mood = CloudMood.Day, int Face = Happy);

    private static readonly Dictionary<string, Look> Looks = new(StringComparer.Ordinal)
    {
        // the first wheel
        ["chat"] = new("chat", "own:talk"),
        ["night_chat"] = new("chat", "own:talk", CloudMood.Night),
        ["greet"] = new("greet", "own:hand", CloudMood.Sunny),
        ["follow_toggle"] = new("follow", "(B)504", CloudMood.Sunny),
        ["wait"] = new("wait", "(F)0", CloudMood.Day, Neutral),
        ["whistle_regroup"] = new("whistle", "keep:whistle", CloudMood.Music),
        ["work_submenu"] = new("work", "(T)Hoe", CloudMood.Breeze),
        ["activities_submenu"] = new("activities", "keep:cocoa_flask", CloudMood.Yummy),
        ["night_activities_submenu"] = new("night", "keep:firefly_jar", CloudMood.Night),
        ["invite_date"] = new("date", "(O)458", CloudMood.Love, Love),
        ["beach_pebbles"] = new("pebbles", "keep:river_stone", CloudMood.Snow),
        ["secret_spirits"] = new("spirits", "(O)257", CloudMood.Sleepy, Special),
        ["cave_tactics"] = new("tactics", "(W)4", CloudMood.Storm, Special),
        ["companion_backpack"] = new("backpack", "cursors:257,1436,9,13", CloudMood.Day, Neutral),
        ["companion_journal"] = new("journal", "(O)Book_Friendship", CloudMood.Love),
        ["dismiss"] = new("goodbye", "own:hand", CloudMood.Sad, Sad),
        ["leave_night"] = new("goodnight", "own:hand", CloudMood.Night, Sad),
        ["stay_in_house"] = new("sleepover", "own:moon", CloudMood.Sleepy),
        ["setup_camp"] = new("camp", "(O)TentKit", CloudMood.Night),
        ["pack_picnic"] = new("pack_picnic", "keep:picnic_basket", CloudMood.Yummy),
        ["child_progress"] = new("family", "keep:postcard", CloudMood.Shiny),
        ["spouse_family_hub"] = new("family", "keep:postcard", CloudMood.Shiny),
        ["pick_child_farm_zone"] = new("zone", "(O)472", CloudMood.Breeze),
        ["place_child_coop"] = new("coop", "(O)176", CloudMood.Sunny),
        ["place_child_barn"] = new("barn", "(O)184", CloudMood.Sunny),
        ["edit_child_appearance"] = new("looks", "(O)428", CloudMood.Shiny),
        ["child_cottage_talk"] = new("cottage", "keep:hand_map", CloudMood.Sunny),
        ["child_asks"] = new("chat", "own:heart", CloudMood.Love, Love),
        ["wheel_more"] = new("", "own:talk", CloudMood.Sunny, Neutral),
        ["wheel_back"] = new("", "own:steps", CloudMood.Day, Neutral),
        ["pay"] = new("", "(O)GoldCoin", CloudMood.Shiny),
        ["pick_farm_zone"] = new("", "(O)472", CloudMood.Breeze),
        ["auto_farm_zone"] = new("", "own:hand", CloudMood.Sunny),
        ["copay_pick_coop"] = new("", "(O)176", CloudMood.Sunny),
        ["copay_pick_barn"] = new("", "(O)184", CloudMood.Sunny),
        ["wood_50"] = new("", "(O)388", CloudMood.Breeze),
        ["wood_100"] = new("", "(O)388", CloudMood.Breeze),
        ["stone_50"] = new("", "(O)390", CloudMood.Day),
        ["stone_100"] = new("", "(O)390", CloudMood.Day),
        // the trips
        ["prepare"] = new("", "cursors:257,1436,9,13", CloudMood.Sunny),
        ["passport"] = new("", "keep:postcard", CloudMood.Shiny),
        ["connection"] = new("", "own:letter", CloudMood.Day, Neutral),
        ["close"] = new("", "own:hand", CloudMood.Day, Neutral),
        ["approve_marriage"] = new("", "own:heart", CloudMood.Love, Love),
        ["vb_offline_invite_yes"] = new("", "(B)504", CloudMood.Sunny),
        ["vb_offline_invite_no"] = new("", "own:hand", CloudMood.Sad, Sad),
        ["vb_spouse_family_hub"] = new("family", "keep:postcard", CloudMood.Shiny),
        ["affection"] = new("hug", "own:heart", CloudMood.Love, Love),
        ["kid_ride"] = new("kid.ride", "cray:ride", CloudMood.Sunny),
        ["kid_hide"] = new("kid.hide", "cray:hide", CloudMood.Breeze),
        ["kid_peek"] = new("kid.peek", "cray:peek", CloudMood.Sunny),
        ["kid_hug"] = new("kid.hug", "cray:hug", CloudMood.Love),
        ["kid_rock"] = new("kid.rock", "cray:night", CloudMood.Sleepy),
        ["kid_album"] = new("kid.album", "cray:album", CloudMood.Shiny),
        ["kid_leave"] = new("kid.leave", "own:hand", CloudMood.Day),
        ["kid_walk"] = new("kid.walk", "cray:walk", CloudMood.Sunny),
        ["kid_home"] = new("kid.home", "cray:home", CloudMood.Day),
        ["kid_learn"] = new("kid.learn", "cray:learn", CloudMood.Shiny),

        // in the shop of a grown child
        ["cloud_yes"] = new("", "own:heart", CloudMood.Love, Love),

        // what to do when something goes wrong at home
        ["mishap_heal"] = new("", "own:heart", CloudMood.Love, Love),
        ["mishap_later"] = new("", "own:hand", CloudMood.Day, Sad),
        ["mishap_duck"] = new("", "home:band_duck", CloudMood.Sunny),
        ["mishap_heart"] = new("", "home:band_heart", CloudMood.Love),
        ["mishap_big"] = new("", "home:band_big", CloudMood.Shiny),
        ["mishap_eat"] = new("", "home:pan_burnt", CloudMood.Storm),
        ["mishap_again"] = new("", "home:pan", CloudMood.Yummy, Love),
        ["mishap_fruit"] = new("", "(O)613", CloudMood.Sunny),
        ["mishap_0"] = new("", "(O)199", CloudMood.Yummy),
        ["mishap_1"] = new("", "home:bowl", CloudMood.Day, Neutral),
        ["mishap_2"] = new("", "own:wind", CloudMood.Rain, Neutral),
        ["mishap_3"] = new("", "(O)260", CloudMood.Storm, Sad),
        ["mishap_tea"] = new("", "home:kettle", CloudMood.Yummy),
        ["mishap_cookies"] = new("", "(O)223", CloudMood.Yummy),
        ["mishap_beard"] = new("", "home:beard", CloudMood.Sunny),
        ["mishap_hat"] = new("", "home:foam_hat", CloudMood.Shiny),
        ["mishap_yes"] = new("", "own:heart", CloudMood.Love, Love),
        ["mishap_no"] = new("", "own:hand", CloudMood.Day, Sad),
        ["mishap_out"] = new("", "own:tree", CloudMood.Sunny),
        ["mishap_stay"] = new("", "own:heart", CloudMood.Love, Love),
        ["mishap_fix"] = new("", "own:steps", CloudMood.Day, Neutral),
        ["mishap_leave"] = new("", "home:pot", CloudMood.Rain, Love),
        ["mishap_boo"] = new("", "home:ouch", CloudMood.Storm),
        ["mishap_water"] = new("", "home:drop", CloudMood.Rain),
        ["mishap_air"] = new("", "own:wind", CloudMood.Breeze),
        ["cloud_no"] = new("", "own:hand", CloudMood.Day, Sad),
        ["cloud_never"] = new("", "own:moon", CloudMood.Day, Neutral),
        ["cloud_tell"] = new("", "own:talk", CloudMood.Sunny),
        ["cloud_bad"] = new("", "own:heart", CloudMood.Rain, Sad),
        ["cloud_jar"] = new("", "(O)344", CloudMood.Shiny),
        ["cloud_puff"] = new("", "own:wind", CloudMood.Breeze),
        ["cloud_come"] = new("", "own:steps", CloudMood.Sunny),
        ["cloud_stay"] = new("", "cray:home", CloudMood.Day),
        ["cloud_more"] = new("", "own:talk", CloudMood.Day, Neutral),
        ["cloud_name"] = new("", "own:quill", CloudMood.Shiny),
        ["cloud_hatback"] = new("", "(H)1", CloudMood.Day, Neutral),
        ["cloud_alone"] = new("", "own:moon", CloudMood.Sleepy, Neutral),
        ["cloud_leave"] = new("", "own:hand", CloudMood.Day, Neutral),
        ["cloud_party"] = new("", "(H)57", CloudMood.Shiny, Love),
        ["cloud_night"] = new("", "own:moon", CloudMood.Night, Neutral),
        ["cloud_notnow"] = new("", "own:hand", CloudMood.Day, Sad),
        ["cloud_calendar"] = new("", "(F)1402", CloudMood.Shiny),
        ["cloud_mate"] = new("", "(O)458", CloudMood.Love, Love),
        ["cloud_outside"] = new("", "own:heart", CloudMood.Shiny, Love),
        ["cloud_nobody"] = new("", "own:wind", CloudMood.Breeze, Neutral),
        ["cloud_told"] = new("", "own:heart", CloudMood.Love, Love),
        ["cloud_later"] = new("", "own:moon", CloudMood.Day, Neutral),
        ["cloud_treat"] = new("", "(O)612", CloudMood.Yummy),
        ["cloud_trick"] = new("", "(H)48", CloudMood.Storm),
        ["cloud_wish"] = new("", "own:quill", CloudMood.Shiny, Love),
        ["cloud_tellday"] = new("", "(O)221", CloudMood.Shiny, Love),
        ["cloud_skip"] = new("", "own:hand", CloudMood.Day, Neutral),
        ["cloud_why_tired"] = new("", "own:moon", CloudMood.Sleepy, Sad),
        ["cloud_why_alone"] = new("", "own:tree", CloudMood.Rain, Sad),
        ["cloud_why_miss"] = new("", "own:letter", CloudMood.Sad, Sad),
        ["cloud_why_wrong"] = new("", "(O)168", CloudMood.Storm, Sad),
        ["cloud_why_dunno"] = new("", "own:wind", CloudMood.Day, Sad),
        ["cloud_then_jar"] = new("", "(O)344", CloudMood.Shiny),
        ["cloud_then_laugh"] = new("", "own:talk", CloudMood.Sunny),
        ["cloud_then_near"] = new("", "own:heart", CloudMood.Love, Love),
        ["cloud_then_leave"] = new("", "own:hand", CloudMood.Day),
        ["cloud_shape_hen"] = new("", "own:chicken", CloudMood.Sunny),
        ["cloud_shape_cat"] = new("", "cursors:160,208,16,16", CloudMood.Sunny),
        ["cloud_shape_dog"] = new("", "cursors:208,208,16,16", CloudMood.Sunny),
        ["cloud_shape_fish"] = new("", "(O)142", CloudMood.Sunny),
        ["cloud_shape_cow"] = new("", "(O)184", CloudMood.Sunny),
        ["cloud_shape_cake"] = new("", "(O)221", CloudMood.Yummy),
        ["cloud_shape_rabbit"] = new("", "(O)446", CloudMood.Sunny),
        ["cloud_shape_boot"] = new("", "(B)504", CloudMood.Day),
        ["cloud_shape_pumpkin"] = new("", "(O)276", CloudMood.Yummy),
        ["shop_moment"] = new("shop.moment", "own:heart", CloudMood.Love),
        ["shop_buy"] = new("shop.buy", "keep:picnic_basket", CloudMood.Yummy),
        ["shop_order"] = new("shop.order", "(O)Book_Friendship", CloudMood.Breeze),
        ["shop_pick"] = new("shop.pick", "(O)MysteryBox", CloudMood.Shiny),
        ["shop_sell"] = new("shop.sell", "chest", CloudMood.Breeze),
        ["shop_gift"] = new("shop.gift", "own:crate", CloudMood.Love),
        ["shop_news"] = new("shop.news", "(O)GoldCoin", CloudMood.Shiny),
        ["shop_chat"] = new("chat", "own:talk", CloudMood.Sunny),
        ["shop_leave"] = new("shop.leave", "own:hand", CloudMood.Day, Neutral),
        ["shop_sorry"] = new("", "own:hand", CloudMood.Day, Neutral),
        ["shop_coins"] = new("", "(O)GoldCoin", CloudMood.Shiny),
        ["shop_deal"] = new("", "own:talk", CloudMood.Sunny),
        ["shop_place_child"] = new("", "own:steps", CloudMood.Sunny),
        ["shop_place_me"] = new("", "cray:home", CloudMood.Shiny),
        ["shop_place_later"] = new("", "own:moon", CloudMood.Sleepy, Neutral),
        ["shop_place_home"] = new("", "cray:supper", CloudMood.Day, Neutral),
        ["sky"] = new("sky", "keep:star_chart", CloudMood.Night, Love),
        ["wear"] = new("wear", "own:shirt", CloudMood.Shiny),
        ["game_stones"] = new("pebbles", "keep:river_stone", CloudMood.Rain),
        ["game_snow"] = new("snowballs", "own:snowball", CloudMood.Snow),
        ["game_water"] = new("balloons", "own:balloon", CloudMood.Sunny),
        ["game_leaves"] = new("leaves", "own:leaf", CloudMood.Breeze),
        ["game_kites"] = new("kites", "own:kite", CloudMood.Breeze),
        ["game_dance"] = new("dance", "own:couple", CloudMood.Music),
        ["game_boat"] = new("boat", "own:boat", CloudMood.Shiny),
        ["swim"] = new("swim", "own:swim", CloudMood.Sunny),
        ["swim_out"] = new("swim_out", "own:parasol", CloudMood.Sunny),
        ["game_golf"] = new("golf", "own:golf", CloudMood.Breeze),
        ["game_ball"] = new("ball", "own:beachball", CloudMood.Sunny),
        ["games"] = new("games", "own:dice", CloudMood.Breeze),
        ["games_no"] = new("", "own:hand", CloudMood.Breeze),
        ["evening_yes"] = new("", "own:heart", CloudMood.Love, Love),
        ["evening_Film"] = new("", "(F)1466", CloudMood.Night),
        ["evening_Fruit"] = new("", "(O)613", CloudMood.Night),
        ["evening_Pairs"] = new("", "(O)421", CloudMood.Night),
        ["evening_Nests"] = new("", "(O)176", CloudMood.Night),
        ["evening_Fences"] = new("", "(O)322", CloudMood.Night),
        ["evening_Pancakes"] = new("", "(O)211", CloudMood.Night),
        ["evening_Glasses"] = new("", "(O)464", CloudMood.Night),
        ["evening_Dance"] = new("", "own:couple", CloudMood.Night),
        ["race"] = new("race", "kart", CloudMood.Breeze),
        ["kart"] = new("", "kart", CloudMood.Sunny),
        ["past_always"] = new("", "own:heart", CloudMood.Love, Love),
        ["past_good"] = new("", "own:hand", CloudMood.Sunny),
        ["past_tell"] = new("", "own:talk", CloudMood.Shiny, Special),

        // somebody who puts your chests in order, and what you answer
        ["tidy_chests"] = new("tidy", "own:crate", CloudMood.Sunny),
        ["vb_tidy_chests"] = new("tidy", "own:crate", CloudMood.Sunny),
        ["tidy_yes"] = new("", "own:crate", CloudMood.Sunny),
        ["tidy_plan"] = new("", "(O)Book_Friendship", CloudMood.Shiny),
        ["tidy_always"] = new("", "own:heart", CloudMood.Love, Love),
        ["tidy_onlyasked"] = new("", "own:talk", CloudMood.Day, Neutral),
        ["tidy_later"] = new("", "own:moon", CloudMood.Day, Neutral),
        ["tidy_never"] = new("", "chest", CloudMood.Sad, Sad),
        ["tidy_go"] = new("", "own:crate", CloudMood.Sunny),
        ["tidy_stop"] = new("", "own:hand", CloudMood.Day, Neutral),
        ["tidy_other"] = new("", "own:talk", CloudMood.Sunny),
        ["tidy_all"] = new("", "own:crate", CloudMood.Shiny),
        ["tidy_place_0"] = new("", "chest", CloudMood.Sunny),
        ["tidy_place_1"] = new("", "chest", CloudMood.Sunny),
        ["tidy_place_2"] = new("", "chest", CloudMood.Sunny),
        ["tidy_less"] = new("", "cursors:193,373,9,9", CloudMood.Breeze, Special),
        ["tidy_no"] = new("", "own:hand", CloudMood.Day, Neutral),

        // chores
        ["debris"] = new("debris", "(O)771", CloudMood.Breeze),
        ["chop_trees"] = new("trees", "(T)Axe", CloudMood.Breeze),
        ["chop_twigs"] = new("twigs", "(O)388", CloudMood.Breeze),
        ["mine"] = new("rocks", "(T)Pickaxe", CloudMood.Day),
        ["water"] = new("water", "(T)WateringCan", CloudMood.Rain),
        ["harvest"] = new("harvest", "(O)276", CloudMood.Yummy),
        ["pet"] = new("animals", "own:chicken", CloudMood.Love),
        ["fetch_chest"] = new("fetch", "chest", CloudMood.Shiny),

        // time together
        ["coffee"] = new("coffee", "(O)395", CloudMood.Yummy),
        ["photo"] = new("photo", "keep:camera", CloudMood.Shiny),
        ["picnic"] = new("picnic", "keep:picnic_basket", CloudMood.Yummy),
        ["admire"] = new("admire", "(O)421", CloudMood.Sunny),
        ["cinematic_moment"] = new("moment", "(O)809", CloudMood.Shiny, Special),

        // trees, chests, flowers
        ["all"] = new("any_tree", "(O)388", CloudMood.Breeze),
        ["oak"] = new("oak", "(O)309", CloudMood.Breeze),
        ["maple"] = new("maple", "(O)310", CloudMood.Breeze),
        ["pine"] = new("pine", "(O)311", CloudMood.Breeze),
        ["mahogany"] = new("mahogany", "(O)292", CloudMood.Breeze),
        ["fetch_wood"] = new("wood", "(O)388", CloudMood.Shiny),
        ["fetch_stone"] = new("stone", "(O)390", CloudMood.Shiny),
        ["fetch_fiber"] = new("fiber", "(O)771", CloudMood.Shiny),
        ["fetch_crops"] = new("crops", "(O)276", CloudMood.Shiny),
        ["fetch_last"] = new("last", "chest", CloudMood.Shiny),
        ["harvest_with_flowers"] = new("with_flowers", "(O)595", CloudMood.Love),
        ["harvest_no_flowers"] = new("no_flowers", "(O)276", CloudMood.Yummy),

        // in the mines
        ["stance_balanced"] = new("balanced", "(O)286", CloudMood.Day, Neutral),
        ["stance_ladder"] = new("ladders", "ladder", CloudMood.Shiny),
        ["stance_guard"] = new("guard", "(W)4", CloudMood.Storm, Special),
        ["stance_stay_back"] = new("careful", "(O)773", CloudMood.Love, Neutral),

        // places for a date: their own names are short enough
        ["Beach"] = new("", "own:parasol", CloudMood.Sunny, Love),
        ["Mountain"] = new("", "own:peak", CloudMood.Breeze, Love),
        ["Forest"] = new("", "own:tree", CloudMood.Sunny, Love),
        ["Saloon"] = new("", "(O)346", CloudMood.Music, Love),
        ["ArchaeologyHouse"] = new("", "(O)102", CloudMood.Sleepy, Love),
        ["Town"] = new("", "(O)595", CloudMood.Love, Love),
        ["BathHouse_Entry"] = new("", "(O)StardropTea", CloudMood.Rain, Love),
        ["Woods"] = new("", "(O)257", CloudMood.Breeze, Love),
        ["IslandSouth"] = new("", "(O)88", CloudMood.Sunny, Love)
    };

    /// <summary>An answer that is a thing: its picture is the thing itself, and its name the one it has.</summary>
    internal const string Pick = "pick_";

    internal static bool TryLook(string key, out Look look)
    {
        if (Looks.TryGetValue(key, out look))
            return true;                // before anything else: some keys only look like a thing to pick
        if (!key.StartsWith(Pick, StringComparison.Ordinal))
        {
            // the questions of the family: what is accepted, what can wait and what is not wanted
            look = Begins(key, "approve", "accept") ? new Look(string.Empty, "own:hand", CloudMood.Sunny)
                : Begins(key, "defer", "later") ? new Look(string.Empty, "own:moon", CloudMood.Sleepy, Neutral)
                : Begins(key, "decline", "stay_home") ? new Look(string.Empty, "own:steps", CloudMood.Day, Sad) : default;
            return look.Picture != null;
        }
        look = new Look(string.Empty, key[Pick.Length..], CloudMood.Shiny);
        return true;
    }

    private static bool Begins(string key, string one, string other) => key.StartsWith(one, StringComparison.Ordinal) || key.StartsWith(other, StringComparison.Ordinal);

    internal static IEnumerable<KeyValuePair<string, Look>> All => Looks;

    /// <summary>The picture itself, or false when this game does not have that thing.</summary>
    internal static bool TryPicture(string picture, out Texture2D texture, out Rectangle source)
    {
        texture = Game1.mouseCursors;
        source = Rectangle.Empty;
        if (picture.StartsWith("own:", StringComparison.Ordinal))
        {
            source = Own(picture[4..]);
            texture = OwnSheet;
            return !source.IsEmpty;
        }
        if (picture.StartsWith("cray:", StringComparison.Ordinal))
        {
            source = Childhood.Crayons.Piece(picture[5..]) ?? Rectangle.Empty;
            texture = Childhood.Crayons.Sheet;
            return !source.IsEmpty;
        }
        if (picture.StartsWith("home:", StringComparison.Ordinal))
        {
            if (!Mishaps.MishapArt.Pieces.TryGetValue(picture[5..], out Mishaps.MishapArt.Piece piece))
                return false;
            source = piece.Frame(0);
            texture = Mishaps.MishapArt.Sheet;
            return true;
        }
        if (picture == "kart")
        {
            texture = Karts.Portrait;
            source = texture.Bounds;
            return true;
        }
        if (picture.StartsWith("cursors:", StringComparison.Ordinal))
        {
            string[] part = picture[8..].Split(',');
            source = new Rectangle(int.Parse(part[0]), int.Parse(part[1]), int.Parse(part[2]), int.Parse(part[3]));
            return true;
        }

        string id = picture.StartsWith("keep:", StringComparison.Ordinal) ? KeepsakeCatalog.Get(picture[5..]).QualifiedId : picture switch { "chest" => "(BC)130", "ladder" => "(BC)71", _ => picture };
        var data = ItemRegistry.GetData(id);
        if (data == null)
            return false;
        texture = data.GetTexture();
        source = data.GetSourceRect();
        if (source.Height > 16)
        {
            // tall things: only the part that is not empty
            int empty = picture == "ladder" ? 8 : picture == "chest" ? 11 : 9;
            source = new Rectangle(source.X, source.Y + empty, source.Width, source.Height - empty - (picture == "chest" ? 1 : 0));
        }
        return true;
    }

    /// <summary>Draws a picture by its center, as large as fits in a square of <paramref name="side"/>, without breaking its pixels.</summary>
    internal static void Draw(SpriteBatch b, string picture, Vector2 center, int side, Color tint, float swell = 1f, float turn = 0f)
    {
        if (!TryPicture(picture, out Texture2D texture, out Rectangle source))
            return;
        float scale = Math.Max(1f, MathF.Round(side / (float)Math.Max(source.Width, source.Height)));
        if (source.Height * scale > side * 1.25f)
            scale = Math.Max(1f, scale - 1f);
        scale *= swell;
        var origin = new Vector2(source.Width / 2f, source.Height / 2f);
        b.Draw(texture, center + new Vector2(2f, 4f), source, Color.Black * (0.22f * tint.A / 255f), turn, origin, scale, SpriteEffects.None, 1f);
        b.Draw(texture, center, source, tint, turn, origin, scale, SpriteEffects.None, 1f);
    }

    // ------------------------------------------------------------------ the few that are drawn here
    private const int Cell = 16;
    private static readonly string[] OwnNames = { "talk", "hand", "heart", "moon", "chicken", "umbrella", "sunset", "snowman", "parasol", "tree", "peak", "pond", "horse", "steps", "snowball", "balloon", "leaf", "kite", "shirt", "couple", "boat", "camera", "letter", "quill", "plane", "wind", "lever", "crate", "swim", "golf", "beachball", "dice" };
    private static Texture2D? _own;

    private static Texture2D OwnSheet
    {
        get
        {
            if (_own == null || _own.IsDisposed)
                PaintOwn();
            return _own!;
        }
    }

    private static Rectangle Own(string name)
    {
        int at = Array.IndexOf(OwnNames, name);
        return at < 0 ? Rectangle.Empty : new Rectangle(at * Cell, 0, Cell, Cell);
    }

    private static void PaintOwn()
    {
        _own = new Texture2D(Game1.graphics.GraphicsDevice, Cell * OwnNames.Length, Cell);
        _own.SetData(new Color[_own.Width * _own.Height]);
        Put(0, "o4A4270 wFFFFFF bE9F0FF sB9C8EA h6D7FC4",
            "................",
            "...ooooooooo....",
            "..owwwwwwwwwo...",
            ".owwwwwwwwwwwo..",
            ".owwwwwwwwwbbo..",
            ".owhhwhhwhhbbo..",
            ".owhhwhhwhhbbo..",
            ".owwwwwwwbbbbo..",
            ".owwwwwbbbbbbo..",
            "..osbbbbbbbbo...",
            "...oooossoooo...",
            "......osso......",
            ".....osso.......",
            ".....oso........",
            ".....oo.........",
            "................");
        Put(1, "o6B3A1E sFFD9A8 hFFECCB dE8AE74 r5C7FD0 R86A6EC",
            ".....oo.oo......",
            "..oo.ohosho.....",
            "..ohoohsohso.oo.",
            "..oshoshoshoosho",
            "...oshsssssoosho",
            ".o..osssssssssdo",
            "oho.ohsssssssdo.",
            "oshoosssssssddo.",
            ".oshsssssssddo..",
            "..osssssssdddo..",
            "...osssssdddo...",
            "....odddddddo...",
            "....orrrrrro....",
            "....orRRRrro....",
            "....orrrrrro....",
            ".....oooooo.....");
        Put(2, "o7A1430 rE23A5C lFF8CA6 wFFE1E9 dB01F42",
            "................",
            "..oooo....oooo..",
            ".orrrro..orrrro.",
            "orlwrrroorrrrrro",
            "orwwlrrrrrrrrrro",
            "orllrrrrrrrrrrdo",
            "orrrrrrrrrrrrrdo",
            "orrrrrrrrrrrrddo",
            ".orrrrrrrrrrddo.",
            "..orrrrrrrrddo..",
            "...orrrrrrddo...",
            "....orrrrddo....",
            ".....orrddo.....",
            "......oddo......",
            ".......oo.......",
            "................");
        Put(3, "o3C3470 mFFF3C4 lFFFFFF dE8C878 zA79BE6",
            ".....ooooo......",
            "...oommmoo......",
            "..olmmoo........",
            ".olmmoo....zzzz.",
            ".olmmo.......z..",
            "olmmo.......z...",
            "olmmo......zzzz.",
            "olmmo...........",
            "olmmmo...zzz....",
            "olmmmmo....z....",
            ".ommmmmo..z....o",
            ".odmmmmmoozzz.oo",
            "..odmmmmmmoooodo",
            "...oddmmmmmmddo.",
            ".....ooddddoo...",
            ".......oooo.....");
        Put(4, "o4A2A1A wFFFFFF gE2DCE8 sBDB2CC rE0403A yF2A93C k2A1A1A",
            "................",
            ".........or.r...",
            "........orrrr...",
            "........owwwo...",
            ".......owwkwoo..",
            ".oo....owwwwyyo.",
            "owwo..owwwwroo..",
            "owwwoowwwwwro...",
            "ogwwwwwwwwwo....",
            ".ogwwsswwwwo....",
            ".ogwwwsswwgo....",
            "..oggwwwwgo.....",
            "...ooggggo......",
            ".....yoyo.......",
            ".....y.y........",
            "....yy.yy.......");
        Put(5, "o6B1F34 rE8506E lFFB0C0 dB8324F hF0C888",
            ".......oo.......",
            "....ooorrooo....",
            "..oorrlrrrrdoo..",
            ".orrllrrrrrrddo.",
            ".orllrrrrrrrrdo.",
            "orllrrrrrrrrrddo",
            "orrrrrrrrrrrrddo",
            "orroorroorroordo",
            ".oo..oo.ho..oo..",
            "........ho......",
            "........ho......",
            "........ho......",
            ".....o..ho......",
            "....oho.ho......",
            "....ohhhho......",
            ".....oooo.......");
        Put(6, "o8A3E30 wFFF8D0 yFFDC6E rFF9C4A b4A66C4 cB4CCFA",
            "................",
            ".......yy.......",
            "..y....yy....y..",
            "...y........y...",
            "......oooo......",
            "....oowwwwoo....",
            "...owwyyyyyro...",
            "yy.owyyyyyrro.yy",
            "..owyyyyyyrrro..",
            "..owyyyyyrrrro..",
            "oooooooooooooooo",
            "bccbbbbccccbbbbb",
            "obbbccccbbbbccbo",
            ".obbbbbbbbccbbo.",
            "..oobbbbbbbboo..",
            "....oooooooo....");
        Put(7, "o5A6A9A wFFFFFF sC4D4F0 k2E2A3E rE0484A nF2933C",
            ".....kkkkkk.....",
            ".....kkkkkk.....",
            ".....rrrrrr.....",
            "...kkkkkkkkkk...",
            "....owwwwwwo....",
            "...owkwwwkwso...",
            "...owwwnnwwso...",
            "...owwkwkwsso...",
            "....orrrrrro....",
            "..oowwrrwwssoo..",
            ".owwwwwrwwwssso.",
            "owwwwwkwwwwwssso",
            "owwwwwwwwwwwssso",
            "owwwwwkwwwwsssso",
            ".owwwwwwwwsssso.",
            "..oooooooooooo..");
        Put(8, "o5E2A3A rF0526A wFFF6EC hC98A52 bF6DFA0 cFFF4CF sF0D08A tFFFFFF dC79A5C",
            ".......oo.......",
            ".....oorwoo.....",
            "...oorrrwwwoo...",
            "..orrwrrrwwrwo..",
            ".orrrwwrrrwwrrwo",
            ".orrwwwrrrwwwrro",
            ".oooooooooooooo.",
            ".......hh.......",
            ".......hh.......",
            "bbbbbbbhhbbbbbbb",
            "bccbbbbhhbbccbbb",
            "bbbbccbhhbbbbbcc",
            "ssssssshhsssssss",
            ".stsssshhssstss.",
            "..sssssddsssss..",
            "....ssssssss....");
        Put(9, "o24402A l9BD66A g5CAB4C d3B8044 b9A6238 k6E4226",
            "......oooo......",
            "....oolllgoo....",
            "...olllgggggo...",
            "..ollgggggggdo..",
            "..olggglggggdo..",
            ".olgggllggggddo.",
            ".olggggggglgddo.",
            ".oggglgggglggdo.",
            ".odggggggggdddo.",
            "..oddggddggddo..",
            "...oodddddddoo..",
            ".....oobboo.....",
            "......obko......",
            "......obko......",
            ".....obbkko.....",
            ".....oooooo.....");
        Put(10, "o3E4568 wFFFFFF sC9D8F2 m8E93B8 d6A6E96 g6DB35C",
            "................",
            ".......oo.......",
            "......owwo......",
            ".....owwwso.....",
            ".....owwwsso....",
            "....owwwwsso....",
            "...owwmwwsmso...",
            "...ommmwmdmdo...",
            "..ommmmmmdddoo..",
            ".ommmmmmmddddwo.",
            ".ommmmmmdddddwso",
            "ommmmmmmddddddmo",
            "oggmmgmddgdddgdo",
            "oggggggggggggggo",
            ".ogggggggggggo..",
            "..oooooooooooo..");
        Put(11, "o2C4A7A b5FA8E8 lA9DCFF wFFFFFF g6CBF5E d3F8E4A pFF9FC6 yFFE08A",
            "................",
            "................",
            ".......pp.......",
            "......pyyp......",
            "...oooopppooo...",
            ".oollbgggggbboo.",
            "ollbbggggggdbbbo",
            "obbbbgggggddbbbo",
            "obbwwbdddddbblbo",
            "obbbbbbbbbbbllbo",
            "obbbbwwwbbbbbbbo",
            ".obbbbbbbbbwwbo.",
            ".oobbllbbbbbboo.",
            "...oobbbbbboo...",
            ".....oooooo.....",
            "................");
        Put(12, "o3B1F14 b9C5A33 lC98350 d70401F mF2D48A nCB9A4C wFFFFFF k1E1210 pF0B8A0",
            ".....oo..oo.....",
            "....oblo.olo....",
            "....obbooblo....",
            "...ommbbbbbbo...",
            "..ommnbbbbbbbo..",
            "..omnbbbwkbbbbo.",
            ".ommnbbbkkbbbbbo",
            ".omnnbbbbbbbllpo",
            ".ommnbbbbbbllppo",
            ".omnnbbbbdooppko",
            ".ommnbbbddo.oppo",
            ".omnnbbbddo..oo.",
            "ommnnbbbbdo.....",
            "omnnbbbbbddo....",
            "onnbbbbbbbdo....",
            "oooooooooooo....");
        Put(13, "o5A3426 bA86A42 lDCA06A d8A5234",
            "................",
            "..........ooo...",
            ".........olbbo..",
            ".........olbbo..",
            ".........olbdo..",
            "...ooo...obbdo..",
            "..olbbo...ooo...",
            "..olbbo..olbo...",
            "..olbdo..obdo...",
            "..obbdo...oo....",
            "...ooo..........",
            "..olbo..........",
            "..obdo..........",
            "...oo...........",
            "................",
            "................");
        // a snowball that has just been thrown
        Put(14, "o5E70A8 wFFFFFF bECF3FF sC4D4F2 d9AB0DE",
            "................",
            "......ooooo.....",
            "....oowwwwwoo...",
            "...owwwwwbbbbo..",
            "..owwwwbbbbbbbo.",
            "..owwwbbbbbbbso.",
            ".oowwbbbbbbbbsso",
            "..owbbbbbsbbssdo",
            ".oobbbbbbbbsssdo",
            "..obbsbbbbsssddo",
            ".o.obbbbssssddo.",
            "....odssssdddo..",
            ".oo..ooddddoo...",
            "..o....oooo.....",
            "................",
            "................");
        Put(15, "o7A1E3C rF0526A lFF9CAC wFFFFFF dBE2E50 bA9DCFF",
            ".....ooooo......",
            "...oorrrrroo....",
            "..orllrrrrrdo...",
            ".orlwlrrrrrrdo..",
            ".orlwrrrrrrrdo..",
            "orlrrrrrrrrrddo.",
            "orrrrrrrrrrrddo.",
            "orrrrrrrrrrrddo.",
            "orrrrrrrrrrdddo.",
            ".orrrrrrrrdddo.b",
            ".orrrrrrrrdddo.b",
            "..odrrrrrdddo...",
            "...oodddddoo..b.",
            ".....oododo..b..",
            "......odo...bb..",
            ".....oo.oo......");
        Put(16, "o6E1E1C lFFA060 bE8562E dB83A20 s8A2A1C",
            ".......oo.......",
            "......olbo......",
            "..oo..olbo..oo..",
            "..olo.olbo.obo..",
            "..olbooblooobbo.",
            ".oolbblblbbbbdo.",
            "olbbbblblbblbdoo",
            ".olbbblblblbbddo",
            "..oolbblllbbdoo.",
            "...olbbblbbbdo..",
            "..olbbbblbbbbdo.",
            "..oddoobloodddo.",
            "...oo..oso.ooo..",
            ".......oso......",
            "........so......",
            "........oo......");
        Put(17, "o3A2A66 rF0526A lFF9CAC yFFD25E wFFF0B0 b5AA8F0 cA9DCFF",
            "..........oooooo",
            "........oorrlwyo",
            ".......orrrrlyyo",
            "......orrrrlyyyo",
            ".....orrrrlyyyo.",
            "....orrrrobbyyo.",
            "....orrrobbbyo..",
            "....orrobbbcbo..",
            "....orobbbccbo..",
            "....oobbbccbo...",
            "....obbbbbbo....",
            "...oooooooo.....",
            "..o.............",
            "yy.o............",
            "yyo.rr..........",
            "...orr..........");
        Put(18, "o3A2450 l8FD2F0 b5AA8DC d3F7DB8 wFFF6DC rF0526A pFFB0C0",
            "................",
            "....ooo..ooo....",
            "..oolwwoowwloo..",
            ".ollbowwwwobbdo.",
            "ollbbboooobbbbdo",
            "olbbbbbbbbbbbbdo",
            "obbobbbbbbbboddo",
            ".oo.obrpbrrdo.oo",
            "....orprrrrdo...",
            "....orrrrrrdo...",
            "....obrrrrbdo...",
            "....obbrrbbdo...",
            "....obbbbbbdo...",
            "....owbwbwbwo...",
            "....odddddddo...",
            ".....ooooooo....");
        Put(19, "o4A2238 h5C3A22 HB07038 sFFD3A6 rE0506E RFF90A4 b3E62A8 B6C94DC k2A2238",
            "................",
            "....ooo.ooo.....",
            "...ohhhoHHHo....",
            "...ohssossHo....",
            "...ohssossHHo...",
            "....oooooooHo...",
            "..oobbbssrrooo..",
            ".osoBbbbrRrosso.",
            ".osobBbbrRro.oo.",
            "..o.obbbrrRo....",
            "....obborrRro...",
            "....okkorrrRro..",
            "...okkorrRrrrro.",
            "...okokorrrRrro.",
            "..okko.oosoosoo.",
            "..ooo...oo.oo...");
        Put(20, "o4A2414 mA8682E M8A4E22 lD69A4E yFFE28A YFFF8D6 g6A4A2A w9ADCF6 WE4F8FF b4C96D8",
            "................",
            "...ooo..........",
            "..oyYyo.........",
            "..oyYyo...o.....",
            "...ooo...ogo....",
            "...o......ogo...",
            "...o.......ogo..",
            "oo.o........oo..",
            "omooooooooooomo.",
            "olllllllllllllo.",
            ".ommmmmmmmmmmo..",
            ".oMMMMMMMMMMMo..",
            "w.oMMMMMMMMMo.w.",
            "WwbooooooooobwW.",
            "bWwwbbWWwwbbwWb.",
            ".bbWWwwbbbWWbb..");
        Put(21, "o32203E b5F6E9C B8E9FC8 d434E78 wE9F0FF l5FB2DC L9FE4F6 WFFFFFF rE23A5C yF6CD4C",
            "................",
            "......oooooo....",
            ".ooo.oBBBBBBo...",
            ".orooobbbbbbooo.",
            "oBBBBBBBBBBBBBBo",
            "obbbboooooobbyyo",
            "obbbowwwwwwobyyo",
            "obbowllllllwobbo",
            "obbowlWLlllwobbo",
            "obbowlLllllwobbo",
            "obbowllllLlwobbo",
            "obbowlllLllwobbo",
            "obbbowwwwwwobbbo",
            "oddddooooooddddo",
            ".oooooooooooooo.",
            "................");
        Put(22, "o5E3426 wFFF9EA sF0DDBA dDCC096 rD63E50 RFF8E8E m9A2438",
            "................",
            "................",
            ".oooooooooooooo.",
            "owwwwwwwwwwwwwwo",
            "odwwwwwwwwwwwwdo",
            "osddwwwwwwwwddso",
            "ossoddwwwwddosso",
            "osssoodwwdoossso",
            "osssssmmmmssssso",
            "ossssmRrrrmsssso",
            "ossssmrrrrmsssso",
            "osssssmmmmssssso",
            "osssssssssssssso",
            "oddddddddddddddo",
            ".oooooooooooooo.",
            "................");
        Put(23, "o3A2A54 lFFFFFF bD5DEF6 d9FB0DE n7A4A2A i3E5AB8 I7F9AE8",
            "...........oooo.",
            ".........oolllo.",
            "........ollllbo.",
            ".......olllbbo..",
            "......olllbllo..",
            ".....olllbllo...",
            ".....ollbllbo...",
            "....ollbllbo....",
            "....olblbbo.....",
            "...oldllbo......",
            "...oddooo.......",
            "...ono..........",
            "..ono......ii...",
            "..on....iiiIii..",
            ".ii.iiiii...iii.",
            "..iii...........");
        Put(24, "o3A2432 rC8393F Rf0705A dF2E2BC DFFF8E2 s9C8468 w8A5A34 g5E6478 Gb4bccc bA8D4F0",
            "................",
            "...oooooooooo...",
            "..oRRRrDrRRRRo..",
            "..orrrrdrrrrro..",
            "...ooosossooo...",
            ".oo...o..o......",
            "orro.oo..ooooo..",
            "orRooDDooDDDDoo.",
            "orrrdDDDDDDDDogo",
            ".oddddddddddddog",
            "..oosssdddddddog",
            "...orrrrrrsssogo",
            "....ooooooooooo.",
            "......os..so....",
            ".....ogGoogGo...",
            "......oo..oo....");
        Put(25, "o5C7CB4 wFFFFFF bD2E4F8 dA8C6EA",
            "................",
            "......oooo......",
            ".....owwwwo.....",
            "....owboobwo....",
            "....obo..owo....",
            ".....o...owo.oo.",
            ".ooooooooowooowo",
            "owwwwwwwwwboobwo",
            "obbbbbbbbbo..oo.",
            ".ooooooooooo....",
            "...owwwwwwwwo...",
            "...obbbbbbbwbo..",
            "....oooooooowbo.",
            ".........oo.owo.",
            ".........obwwbo.",
            "..........oooo..");
        Put(26, "o2E2438 rD8443E RFF9A84 k4A4660 K6E6A88 m9C98B8 MD0D0E6 w7A4C2C WA87042",
            ".....oooo.......",
            "....orRRro......",
            "....orRrro......",
            "....orrrro......",
            ".....oooo.......",
            "......omo.......",
            "......omo.......",
            ".......omo......",
            ".......omo......",
            ".......omMo.....",
            "....oooomMooo...",
            "...oKKKkooKKKo..",
            "...okkkkkkkkko..",
            "..oWWWWWWWWWWWo.",
            "..owwwwwwwwwwwo.",
            "...ooooooooooo..");
        // a crate of boards with a carrot, a blue bottle and something red peeking out
        Put(27, "o4A2618 lE8AE72 mC4864A sA06434 n8A4A26 cF08A32 CFFB868 g58A83C b4C8CD8 B9CD0F8 rD84A4A RFF8C80",
            "......g.........",
            ".....gog...oo...",
            "....oggo..oBbo..",
            "...oCcco..obbo..",
            "..oorrooo.obbo..",
            "..oRrrocCoBbbbo.",
            "..orrrocccobbbo.",
            ".oooooooooooooo.",
            ".ollllllllllllo.",
            ".ommmmmmmmmmmso.",
            ".oooooooooooooo.",
            ".olnlllllllnllo.",
            ".omsmmmmmmmsmmo.",
            ".oooooooooooooo.",
            ".ommmmmmmmmmsso.",
            "..oooooooooooo..");
        Put(28, "o4A2030 rD8483E RF07A68 wFFFFFF sC9D3E6",
            "................",
            ".....oooooo.....",
            "...oowRRRRwoo...",
            "..owwwRRRRwwwo..",
            ".oowwwRRRRwwwoo.",
            ".owwwwoooowwwwo.",
            ".oRRwo....owRRo.",
            "orrrro....orrrro",
            "orrrro....orrrro",
            ".orrso....osrro.",
            ".ossssoooosssso.",
            ".oosssrrrrsssoo.",
            "..osssrrrrssso..",
            "...oosrrrrsoo...",
            ".....oooooo.....",
            "................");
        Put(29, "o4A2030 wF4EAD0 rB79C86 sF2826A bDC4C50 yA83248 gFFFFFF h8FD05A iCBD3E6 m5FAE48 n3C8042",
            "....oo..........",
            "...owro.........",
            "...owrsoo.......",
            "...owrssso......",
            "...owrbbssoo.o..",
            "...owrbbbbssoso.",
            "...owrbbbbbssso.",
            "...owrbbyybyyo..",
            "...owryyyoyyo...",
            "...owrooooggo...",
            "..oowrhhhgggio..",
            ".ohhwrhhhggiiho.",
            "ommmwrmmmmiimmmo",
            ".onnnnnnnnnnnno.",
            "..oonnnnnnnnoo..",
            "....oooooooo....");
        Put(30, "o4A2030 wFFFFFF r4FA6E0 sFFD45E bE8545A yD3DCEE gB23A52",
            ".....oooooo.....",
            "....owwrrrro....",
            "...owwrrrrrro...",
            "..owwwrrrrrrwo..",
            ".osswwrrrwwwwwo.",
            "ossssbbwwwwwwwwo",
            "ossssbbwwwwwwwwo",
            "oswwwwbbwwwwwwyo",
            "owwwwwbbbwwwwyyo",
            "owwwwwbbbbbwyyyo",
            "owwwwbbbbbbgyyyo",
            ".owwwbbbbbgggyo.",
            "..owwbbbbggggo..",
            "...owbbbggggo...",
            "....obbggggo....",
            ".....oooooo.....");
        Put(31, "o4A2A30 wFFFFFF sCDD5E8 rD84A4A yFFD36A dE0A63C",
            "................",
            "..ooooooooo.....",
            ".owwwwwwwwwo....",
            ".owrwwwwwwso....",
            ".owwwwwwwwso....",
            ".owwwwrwwwso....",
            ".owwwwwwwwso....",
            ".owwwwwwwrso....",
            ".owwwwwwwwsoooo.",
            ".osssssssoyyyyyo",
            "..oooooooooyyryo",
            ".........oyyyyyo",
            ".........oyryyyo",
            ".........odddddo",
            "..........ooooo.",
            "................");
    }

    private static void Put(int at, string palette, params string[] rows)
    {
        Color[] pixels = CraftArt.FromRows(Cell, Cell, palette, rows);
        _own!.SetData(0, new Rectangle(at * Cell, 0, Cell, Cell), pixels, 0, pixels.Length);
    }
}
