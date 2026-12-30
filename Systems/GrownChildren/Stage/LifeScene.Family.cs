using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Menus;
using ValleyBuddies.Systems.Childhood;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.GrownChildren.Legacy;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.GrownChildren.Stage;

/// <summary>A grandchild is on the way, and then is here and needs a name.</summary>
internal sealed partial class LifeScene
{
    /// <summary>A name that has just been written by hand, for the scene to go on where it was.</summary>
    internal static string? Written { get; private set; }

    private IEnumerable<Beat> News()
    {
        AtTheirHome();
        Body child = Put(_child, 132f, 1), partner = Put(Partner, 164f, 1), me = Put(_me, 222f, 3);
        yield return Tells("news.waits");
        Face(child, partner);
        yield return Says(partner, "news.you");
        yield return Says(child, "news.no", CloudMood.Sunny);
        (child.Facing, partner.Facing) = (1, 1);
        yield return Says(partner, "news.baby", CloudMood.Love);
        Bell();
        Burst(Spot(148f, 80f), CloudBit.Heart, 14, 46f);
        Hop(me);
        yield return Wait(1300);
        yield return Ask(Pick("news.hug"), Pick("news.crib"), Pick("news.cry"));
        _what = new[] { "hug", "crib", "cry" }[Answer];
        if (_what == "hug")
        {
            Walk(me, 186f, 8);
            yield return Arrive();
            Hearts(child, 10);
        }
        yield return Says(_what == "crib" ? partner : child, "news." + _what + ".answer", _what == "cry" ? CloudMood.Rain : CloudMood.Love);
        yield return Says(child, "news.name", CloudMood.Sunny);
        yield return Tells("news.end");
        Closer(_child, 60);
        Closer(Partner, 60);
    }

    private IEnumerable<Beat> Newborn()
    {
        Go("cradle_room");
        _glass = HomeGlass;
        Little baby = GrownChildLegacyModule.LittleOf(_me, _profile);
        Body child = Put(_child, 62f, 1), partner = Put(Partner, 34f, 1), me = Put(_me, 330f, 3);
        Thing back = Put("cradle_bits", new Rectangle(0, 0, 100, 44), 160f, 102f), front = Put("cradle_bits", new Rectangle(0, 46, 100, 40), 160f, 135f);
        (back.Depth, front.Depth) = (126f, 134f);
        bool isAwake = false;
        Thing sleeper = Put((b, foot, size) =>
        {
            if (baby.Sheet is { Width: >= 88 } sheet)
                b.Draw(sheet, Whole(foot), new Rectangle((isAwake ? (int)(Age / 300) % 4 : 4 + (int)(Age / 900) % 2) % 4 * 22, isAwake ? 0 : 16, 22, 16), Color.White, 0f, new Vector2(11f, 16f), 2f * Px, Microsoft.Xna.Framework.Graphics.SpriteEffects.None, 1f);
        }, 160f, 104f, 44f, 32f);
        sleeper.Depth = 130f;
        if (Written == null)
        {
            yield return Tells("birth.waits");
            Walk(me, 232f);
            yield return Arrive();
            yield return Says(child, "birth.come", CloudMood.Sleepy);
            yield return Says(partner, "birth.nose", CloudMood.Love);
            yield return Says(child, "birth.name");
            string[] names = GrownChildLegacyModule.NamesFor(_me, _profile, 3);
            yield return Ask(names.Select(static name => new Card(name)).Append(Pick("birth.other")).ToArray());
            if (Answer == names.Length)
            {
                // the place to write is another window: the story goes on when it is closed
                EndOnce();
                Leave(() => DevicePieces.AskName(Name, T("birth.write"), names[0]));
                yield return Wait(100000);
            }
            Tokens["grandchild"] = names[Answer];
        }
        else
        {
            (me.X, me.Facing) = (232f, 3);
            (Tokens["grandchild"], Written) = (Written, null);
        }
        string chosen = Tokens["grandchild"].ToString()!;
        _what = string.Empty;
        _leaves.Add(() => GrownChildLegacyModule.Name(_me, _profile, chosen));
        yield return Says(child, "birth.hello", CloudMood.Love);
        isAwake = true;
        Game1.playSound("dwoop");
        Hop(partner, null);
        yield return Say(new Body { X = 160f, Foot = 100f, Small = baby }, "cradle.waa", CloudMood.Sad);
        yield return Says(partner, "birth.likes", CloudMood.Sunny);
        yield return Says(child, "birth.arms", CloudMood.Love);
        yield return Tells("birth.end");
        Closer(_child, 80);
        Closer(Partner, 80);
        Next = () => FamilyLife.Rock(_me, _profile);
    }

    private void Name(string name)
    {
        name = string.Concat((name ?? string.Empty).Trim().Where(static letter => letter is not ('|' or '=' or '{' or '}' or '/' or '^' or '#' or '"'))).Trim();
        Written = name.Length == 0 ? GrownChildLegacyModule.NamesFor(_me, _profile, 1)[0] : name[..System.Math.Min(name.Length, 16)];
        // straight from one window to the other, so that no other talk can get in between
        Game1.activeClickableMenu = new LifeScene(_moment, _me, _profile, _child, _partner, _mate);
    }
}
