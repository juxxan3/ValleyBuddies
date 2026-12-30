using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Clouds;
using ValleyBuddies.Systems.Duo;
using ValleyBuddies.Systems.Sky;
using ValleyBuddies.Utilities;
using ValleyBuddies.Systems.Air.Races;

namespace ValleyBuddies.Systems.Games;

/// <summary>
/// Everything of the games that belongs to the screen: the curtain of clouds with the name of the game, the count, the board
/// with the two heads and the points, how it is played, and who has won.
/// </summary>
internal static class GameBoard
{
    private static readonly Color Gold = new(255, 216, 104), Edge = new(58, 34, 74);

    private static int Wide => Game1.uiViewport.Width;

    private static int Tall => Game1.uiViewport.Height;

    internal static float Ease(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>It goes a little too far and comes back.</summary>
    internal static float Spring(float t)
    {
        float back = Math.Clamp(t, 0f, 1f) - 1f;
        return 1f + 2.7f * back * back * back + 1.7f * back * back;
    }

    // ------------------------------------------------------------------ the curtain
    private const int PuffCell = 60, PuffSizes = 9;
    private static readonly Dictionary<CloudMood, Texture2D> Puffs = new();

    internal static void Forget()
    {
        foreach (Texture2D puff in Puffs.Values)
            puff.Dispose();
        Puffs.Clear();
        Fits.Clear();
    }

    /// <summary>The texts of these signs, already broken in rows: they are the same ones in every frame.</summary>
    private static readonly Dictionary<(string Text, int Widest), CloudText> Fits = new();

    private static CloudText Fit(string text, int widest)
    {
        if (Fits.TryGetValue((text, widest), out CloudText? done))
            return done;
        if (Fits.Count > 40)
            Fits.Clear();
        return Fits[(text, widest)] = CloudText.Fit(Game1.smallFont, text, widest);
    }

    private static Texture2D PuffsOf(CloudMood mood)
    {
        if (Puffs.TryGetValue(mood, out Texture2D? puffs) && !puffs.IsDisposed)
            return puffs;
        puffs = new Texture2D(Game1.graphics.GraphicsDevice, PuffCell * PuffSizes, PuffCell);
        var brush = new CloudBrush(PuffCell, PuffCell);
        CloudInk ink = CloudMoods.Ink(mood);
        // a curtain is quieter than a cloud: its lines are only a shade
        ink = ink with { Line = Color.Lerp(ink.Line, ink.Shade, 0.62f), Deep = Color.Lerp(ink.Deep, ink.Shade, 0.5f) };
        for (int i = 0; i < PuffSizes; i++)
        {
            float r = 3f + 24f * (i + 1) / PuffSizes;
            brush.Clear();
            brush.Puff(PuffCell / 2f, PuffCell / 2f, r);
            brush.Puff(PuffCell / 2f - r * 0.42f, PuffCell / 2f + r * 0.2f, r * 0.62f);
            brush.Ink(ink, PuffCell);
            puffs.SetData(0, new Rectangle(i * PuffCell, 0, PuffCell, PuffCell), brush.Pixels, 0, PuffCell * PuffCell);
        }
        return Puffs[mood] = puffs;
    }

    /// <summary>
    /// The clouds that cover the screen, from the edges to the middle; <paramref name="closed"/> goes from 0 to 1. When they go
    /// away it is the middle that opens first.
    /// </summary>
    internal static void Curtain(SpriteBatch b, CloudMood mood, float closed, double now)
    {
        if (closed <= 0f)
            return;
        Texture2D puffs = PuffsOf(mood);
        if (closed >= 0.999f)
            b.Draw(Game1.staminaRect, new Rectangle(0, 0, Wide, Tall), CloudMoods.Ink(mood).Body);
        const float step = 118f, spread = 1.15f;
        int rows = (int)(Tall / (step * 0.82f)) + 3, columns = (int)(Wide / step) + 3;
        var middle = new Vector2(Wide / 2f, Tall / 2f);
        float far = middle.Length();
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                float dice = (row * 7919 + column * 104729) % 997 / 997f;
                var at = new Vector2((column - 0.5f + (row % 2) * 0.5f) * step + dice * 22f, (row - 0.6f) * step * 0.82f + dice * 16f);
                float edge = Vector2.Distance(at, middle) / far, grown = closed * (1f + spread) - (1f - edge) * spread + (dice - 0.5f) * 0.16f;
                if (grown <= 0f)
                    continue;
                int size = Math.Min(PuffSizes - 1, (int)(grown * PuffSizes));
                at += new Vector2(MathF.Sin((float)now * 0.0013f + row), MathF.Cos((float)now * 0.0011f + column)) * 3f;
                b.Draw(puffs, new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), new Rectangle(size * PuffCell, 0, PuffCell, PuffCell), Color.White, 0f, new Vector2(PuffCell / 2f), 4f, SpriteEffects.None, 1f);
            }
        }
    }

    /// <summary>With the curtain closed: the two heads and the name of the game.</summary>
    internal static void Title(SpriteBatch b, SeasonGame game, SkyKind sky, CloudMood clouds, double since, double left, double now)
    {
        float open = (float)Math.Clamp(since / 300, 0, 1), shut = (float)Math.Clamp(left / 160, 0, 1);
        string name = I18n.Get("game.name." + game.Key);
        float larger = Fitting(name, Math.Min(Wide - 60, 1100), 2.1f), swell = Spring(open) * Ease(shut);
        int wide = DuoInk.Letters(null, name, 0, 0, larger, Gold, Edge), high = DuoInk.LettersHeight(name, larger);
        int y = (int)(Tall * 0.6f - high / 2f + (1f - Ease(open)) * 40f);
        if (open > 0.3f && shut > 0.5f)
            DuoInk.Letters(b, name, (Wide - wide) / 2, y, larger, Gold, Edge, (int)Math.Max(1, (since - 90) / 26));

        float hop = MathF.Abs(MathF.Sin((float)now * 0.006f)) * 5f, apart = 124f * swell;
        var middle = new Vector2(Wide / 2f, Tall * 0.36f);
        CloudMedallion.DrawSmall(b, game.Me, sky, clouds, middle - new Vector2(apart, 0f), open, shut, now, hop, 2f);
        CloudMedallion.DrawSmall(b, game.Who, CloudIcons.Happy, sky, clouds, middle + new Vector2(apart, 0f), open, shut, now, 5f - hop, scale: 2f);
        CloudIcons.Draw(b, PictureOf(game.Kind), middle + new Vector2(0f, 6f), 64, Color.White * shut, 0.4f + 0.6f * swell, MathF.Sin((float)now * 0.005f) * 0.16f);
    }

    /// <summary>The picture of each game, for the curtain and for the wheel.</summary>
    internal static string PictureOf(GameKind kind) => kind switch
    {
        GameKind.Stones => "keep:river_stone",
        GameKind.Snow => "own:snowball",
        GameKind.Water => "own:balloon",
        GameKind.Leaves => "own:leaf",
        GameKind.Dance => "own:couple",
        GameKind.Boat => "own:boat",
        GameKind.Golf => "own:golf",
        GameKind.Ball => "own:beachball",
        _ => "own:kite"
    };

    /// <summary>The largest letters with which a text is not wider than this.</summary>
    private static float Fitting(string text, int widest, float most)
    {
        float larger = most;
        while (larger > 0.8f && DuoInk.Letters(null, text, 0, 0, larger, Gold, Edge) > widest)
            larger -= 0.1f;
        return larger;
    }

    // ------------------------------------------------------------------ the count
    /// <summary>Three, two, one: each number in its own puff.</summary>
    internal static void Count(SpriteBatch b, int number, double since, double lasts, CloudMood clouds, double now)
    {
        var at = new Vector2(Wide / 2f, Tall * 0.4f);
        if (number > 0)
        {
            CloudSheet sheet = CloudSpeech.SheetFor(new Point(30, 28), clouds, number % 2);
            double leaves = lasts - 170;
            Rectangle source = since < 46 * CloudSheet.BirthFrames ? sheet.Birth((int)(since / 46)) : since > leaves ? sheet.Farewell((int)((since - leaves) / 170 * CloudSheet.FarewellFrames)) : sheet.Breath((int)(now / 190));
            b.Draw(sheet.Texture, Snap(at), source, Color.White * (since > leaves ? (float)Math.Clamp((lasts - since) / 170, 0, 1) : 1f), 0f, new Vector2(source.Width / 2f, source.Height / 2f), 4f, SpriteEffects.None, 1f);
            float open = Spring((float)((since - 90) / 200)), scale = 9f * open;
            if (since > 100 && since < leaves + 60)
                Number(b, number, at, scale, MyTone);
            return;
        }
        string go = I18n.Get("game.go");
        float t = (float)(since / lasts), larger = Fitting(go, Wide - 80, 2.4f);
        int wide = DuoInk.Letters(null, go, 0, 0, larger, Gold, Edge), high = DuoInk.LettersHeight(go, larger);
        if (t < 1f)
            DuoInk.Letters(b, go, (int)at.X - wide / 2, (int)(at.Y - high / 2f - Ease(t) * 26f), larger, Gold * (1f - Ease((t - 0.6f) / 0.4f)), Edge * (1f - Ease((t - 0.6f) / 0.4f)));
    }

    /// <summary>A number by its center, in figures as fat as the clouds and with the color of whoever has won it.</summary>
    internal static void Number(SpriteBatch b, int number, Vector2 center, float scale, Color tone)
    {
        if (scale < 0.5f)
            return;
        int digits = 1;
        for (int rest = Math.Max(0, number); rest >= 10; rest /= 10)
            digits++;
        float each = 8f * scale, x = center.X + (digits - 1) * each / 2f;
        for (int i = 0, rest = Math.Max(0, number); i < digits; i++, rest /= 10)
            GameInk.Draw(b, GameInk.Toy.Digit, rest % 10, new Vector2(x - i * each, center.Y), tone, scale);
    }

    /// <summary>The color of the points of the farmer.</summary>
    internal static readonly Color MyTone = new(255, 206, 92);

    /// <summary>The color of the points of the companion: their own.</summary>
    internal static Color TheirTone(NPC who)
    {
        Color own = DuoArts.Of(who).Light;
        // two golds would be one too many
        return Math.Abs(own.R - MyTone.R) + Math.Abs(own.G - MyTone.G) + Math.Abs(own.B - MyTone.B) < 90 ? new Color(150, 216, 255) : own;
    }

    internal static Vector2 Snap(Vector2 at) => new(MathF.Round(at.X), MathF.Round(at.Y));

    /// <summary>The body of a cloud with a soft shadow, to put things on it. The size is the one of what goes inside, in painted pixels.</summary>
    internal static void Body(SpriteBatch b, Vector2 middle, Point size, CloudMood clouds, int breath, float strength = 1f)
    {
        CloudSheet sheet = CloudSpeech.SheetFor(size, clouds, 1);
        Rectangle source = sheet.Breath(breath);
        var origin = new Vector2(source.Width / 2f, source.Height / 2f);
        b.Draw(sheet.Texture, Snap(middle + new Vector2(4f, 8f)), source, Color.Black * (0.14f * strength), 0f, origin, 4f, SpriteEffects.None, 1f);
        b.Draw(sheet.Texture, Snap(middle), source, Color.White * strength, 0f, origin, 4f, SpriteEffects.None, 1f);
    }

    // ------------------------------------------------------------------ the board
    /// <summary>How much of the screen the board takes, from the top and at each side of the middle.</summary>
    internal const int BoardHeight = 134, BoardHalf = 252;

    /// <summary>What the cloud with the rules takes at the bottom, at most.</summary>
    internal const int HelpHeight = 176, HelpHalf = 360;

    /// <summary>
    /// The two heads and their points on a long cloud at the top. Under them the sun, or the moon, crosses a little sky: when it
    /// sets, the time is over. The heads hop when they win a point.
    /// </summary>
    internal static void Board(SpriteBatch b, SeasonGame game, SkyKind sky, CloudMood clouds, float open, float left, double sinceMine, double sinceTheirs, double now)
    {
        if (open <= 0f)
            return;
        float y = 66f - (1f - Spring(open)) * 180f;
        var middle = new Vector2(Wide / 2f, y);
        CloudSheet sheet = CloudSpeech.SheetFor(new Point(90, 19), clouds, 1);
        Rectangle source = sheet.Breath((int)(now / 210));
        b.Draw(sheet.Texture, Snap(middle + new Vector2(4f, 8f)), source, Color.Black * 0.14f, 0f, new Vector2(source.Width / 2f, source.Height / 2f), 4f, SpriteEffects.None, 1f);
        b.Draw(sheet.Texture, Snap(middle), source, Color.White, 0f, new Vector2(source.Width / 2f, source.Height / 2f), 4f, SpriteEffects.None, 1f);

        float HopOf(double since) => since is >= 0 and < 520 ? MathF.Abs(MathF.Sin((float)since * 0.012f)) * 9f * (1f - (float)since / 520f) : 0f;
        float SwellOf(double since) => since is >= 0 and < 260 ? 1f + 0.45f * MathF.Sin((float)since / 260f * MathF.PI) : 1f;
        CloudMedallion.DrawSmall(b, game.Me, sky, clouds, middle + new Vector2(-190f, 4f), 1f, 1f, now, HopOf(sinceMine), 1.25f);
        CloudMedallion.DrawSmall(b, game.Who, sinceTheirs is >= 0 and < 900 ? CloudIcons.Happy : sinceMine is >= 0 and < 900 && !game.IsTogether ? CloudIcons.Sad : CloudIcons.Neutral, sky, clouds, middle + new Vector2(190f, 4f), 1f, 1f, now, HopOf(sinceTheirs), scale: 1.25f);

        if (game.IsTogether)
        {
            Number(b, game.Mine, middle + new Vector2(0f, -9f), 5f * SwellOf(Math.Max(sinceMine, 0) < 260 ? sinceMine : sinceTheirs), MyTone);
        }
        else
        {
            Number(b, game.Mine, middle + new Vector2(-82f, left >= 0f ? -9f : 0f), 5f * SwellOf(sinceMine), MyTone);
            Number(b, game.Theirs, middle + new Vector2(82f, left >= 0f ? -9f : 0f), 5f * SwellOf(sinceTheirs), TheirTone(game.Who));
            CloudBits.Draw(b, CloudBit.Heart, middle + new Vector2(0f, left >= 0f ? -10f : -2f), Color.White, 4f + 0.35f * MathF.Sin((float)now * 0.005f));
        }
        if (left >= 0f)
            Day(b, middle + new Vector2(0f, 30f), 118f, left, sky, now);
    }

    /// <summary>The way of the sun: what it has left behind is lit.</summary>
    private static void Day(SpriteBatch b, Vector2 at, float half, float left, SkyKind sky, double now)
    {
        const int dots = 23;
        float gone = 1f - left;
        for (int i = 0; i < dots; i++)
        {
            float t = i / (dots - 1f);
            var dot = new Vector2(at.X - half + t * half * 2f, at.Y + 7f - MathF.Sin(t * MathF.PI) * 9f);
            b.Draw(Game1.staminaRect, new Rectangle((int)dot.X - 2, (int)dot.Y - 2, 4, 4), t <= gone ? new Color(246, 176, 66) : new Color(168, 178, 214));
        }
        var sun = new Vector2(at.X - half + gone * half * 2f, at.Y + 7f - MathF.Sin(gone * MathF.PI) * 9f);
        bool night = sky is SkyKind.Night or SkyKind.Cave, late = left < 0.22f;
        float beat = late ? 1f + 0.22f * MathF.Abs(MathF.Sin((float)now * 0.009f)) : 1f;
        CloudBits.Draw(b, night ? CloudBit.Moon : (int)(now / 260) % 2 == 0 ? CloudBit.SunA : CloudBit.SunB, sun, late && !night ? new Color(255, 206, 190) : Color.White, 2.2f * beat);
    }

    /// <summary>How it is played, in a cloud at the bottom.</summary>
    internal static void Help(SpriteBatch b, SeasonGame game, CloudMood clouds, float open, double now)
    {
        if (open <= 0f)
            return;
        CloudText words = Fit(I18n.Get(PhoneScreen.IsPhone && game is DuelGame ? "touch.duel" : Game1.options.gamepadControls && game is GolfGame ? "game.help.golf_pad" : "game.help." + game.Key), Math.Min(620, Wide - 220));
        CloudSheet sheet = CloudSpeech.SheetFor(new Point((int)(words.Width / 4f) + 8, (int)(words.Height / 4f) + 6), clouds, 0);
        var at = new Vector2(Wide / 2f, Tall - 34f - sheet.BodyHeight * 2f + (1f - Ease(open)) * 200f);
        Rectangle source = sheet.Breath((int)(now / 210));
        b.Draw(sheet.Texture, Snap(at), source, Color.White, 0f, new Vector2(source.Width / 2f, source.Height / 2f), 4f, SpriteEffects.None, 1f);
        words.Draw(b, at + new Vector2(0f, -2f), CloudMoods.Ink(clouds).Text);
    }

    internal const double WayOutMs = 5600;

    /// <summary>A phone has no key to leave a game with: there it is a button.</summary>
    internal static Rectangle WayOutBox => new(18, Tall - 18 - (int)(80 * TouchReins.Size), (int)(160 * TouchReins.Size), (int)(80 * TouchReins.Size));

    /// <summary>A small reminder of the way out, in the corner.</summary>
    internal static void WayOut(SpriteBatch b, float open)
    {
        if (open <= 0f)
            return;
        if (PhoneScreen.IsPhone)
        {
            TouchReins.DrawBox(b, WayOutBox, I18n.Get("touch.quit"), open);
            return;
        }
        string key = Game1.options.gamepadControls ? "B" : "Esc";
        CloudText word = Fit(I18n.Get("game.leave"), 260);
        float wide = Math.Max(40f, Game1.smallFont.MeasureString(key).X + 22f), x = 18f, y = Tall - 34f;
        DuoModule.DrawCap(b, key, new Vector2(x + wide / 2f, y), 1f, open * 0.8f);
        var at = new Vector2(x + wide + 14f + word.Width / 2f, y);
        foreach (Vector2 off in new[] { new Vector2(2f, 0f), new Vector2(-2f, 0f), new Vector2(0f, 2f), new Vector2(0f, -2f) })
            word.Draw(b, at + off, Edge * (open * 0.7f));
        word.Draw(b, at, Color.White * (open * 0.92f));
    }

    // ------------------------------------------------------------------ who has won
    /// <summary>Where the two clouds of the end are: to play again, and to leave it for today.</summary>
    internal static Rectangle ChoiceBox(int which)
    {
        CloudText words = ChoiceText(which);
        int wide = (int)words.Width + 76, tall = 66;
        float x = Wide / 2f + (which == 0 ? -1f : 1f) * (Math.Max(ChoiceText(0).Width, ChoiceText(1).Width) / 2f + 62f), y = Tall * 0.85f;
        return new Rectangle((int)(x - wide / 2f), (int)(y - tall / 2f), wide, tall);
    }

    private static CloudText ChoiceText(int which) => Fit(I18n.Get(which == 0 ? "game.again" : "game.enough"), Math.Min(340, Wide / 2 - 120));

    /// <summary>What the companion thinks of it, beside their head.</summary>
    private static void Words(SpriteBatch b, string text, Vector2 head, CloudMood mood, double since, float strength, double now)
    {
        float from = head.X + 98f;
        CloudText words = Fit(text, (int)Math.Clamp(Wide - from - 76f, 130f, 330f));
        CloudSheet sheet = CloudSpeech.SheetFor(new Point((int)(words.Width / 4f) + 8, (int)(words.Height / 4f) + 7), mood, 2);
        var at = new Vector2(from + 24f + sheet.BodyWidth * 2f, head.Y - 14f + MathF.Sin((float)now * 0.0017f) * 3f);
        if (since <= 0)
            return;
        for (int i = 0; i < CloudSheet.TailPuffs; i++)
        {
            // from the mouth to the cloud
            if (since < (CloudSheet.TailPuffs - 1 - i) * 60)
                continue;
            Rectangle puff = sheet.Tail(i);
            b.Draw(sheet.Texture, Snap(new Vector2(at.X - sheet.BodyWidth * 2f - 22f - i * 17f, head.Y + 4f + i * 7f + MathF.Sin((float)now * 0.0034f + i * 1.9f) * 2f)), puff, Color.White * strength, 0f, new Vector2(puff.Width / 2f, puff.Height / 2f), 4f, SpriteEffects.None, 1f);
        }
        double age = since - 130;
        if (age <= 0)
            return;
        Rectangle source = age < 46 * CloudSheet.BirthFrames ? sheet.Birth((int)(age / 46)) : sheet.Breath((int)(now / 200));
        b.Draw(sheet.Texture, Snap(at + new Vector2(4f, 8f)), source, Color.Black * (0.16f * strength), 0f, new Vector2(source.Width / 2f, source.Height / 2f), 4f, SpriteEffects.None, 1f);
        b.Draw(sheet.Texture, Snap(at), source, Color.White * strength, 0f, new Vector2(source.Width / 2f, source.Height / 2f), 4f, SpriteEffects.None, 1f);
        if (age > 190)
            words.Draw(b, at + new Vector2(0f, -2f), CloudMoods.Ink(mood).Text * strength);
    }

    internal static void Result(SpriteBatch b, SeasonGame game, SkyKind sky, CloudMood clouds, string title, string mark, string said, bool best, double since, int choice, float gone, double now)
    {
        float open = (float)Math.Clamp(since / 360, 0, 1), strength = 1f - Ease(gone);
        CloudVeil.Draw(b, sky, 0.62f * Ease(open) * strength, now);
        float larger = Fitting(title, Wide - 90, 2f);
        int wide = DuoInk.Letters(null, title, 0, 0, larger, Gold, Edge), high = DuoInk.LettersHeight(title, larger);
        int top = (int)(Tall * 0.19f - high / 2f - (1f - Spring(open)) * 90f);
        DuoInk.Letters(b, title, (Wide - wide) / 2, top, larger, Gold * strength, Edge * strength);

        // the two of them, and whoever has won jumps
        bool won = game.IsTogether || game.Mine >= game.Theirs, lost = game.IsTogether || game.Theirs >= game.Mine;
        float hop = MathF.Abs(MathF.Sin((float)now * 0.0062f)) * 6f, apart = game.IsTogether ? 176f : 116f;
        var middle = new Vector2(Wide / 2f, Tall * 0.43f);
        CloudMedallion.DrawSmall(b, game.Me, sky, clouds, middle - new Vector2(apart, 0f), open, strength, now, won ? hop : 0f, 2f);
        CloudMedallion.DrawSmall(b, game.Who, lost ? CloudIcons.Happy : CloudIcons.Sad, sky, clouds, middle + new Vector2(apart, 0f), open, strength, now, lost ? 6f - hop : 0f, scale: 2f);
        if (said.Length > 0)
            Words(b, said, middle + new Vector2(apart, 0f), lost ? CloudMood.Sunny : clouds, since - 520, strength, now);
        if (game.IsTogether)
        {
            Number(b, game.Mine, middle, 8f * Spring((float)((since - 200) / 260)), MyTone * strength);
            for (int i = 0; i < 3; i++)
            {
                float shown = (float)Math.Clamp((since - 420 - i * 230) / 240, 0, 1);
                var at = new Vector2(Wide / 2f + (i - 1) * 74f, middle.Y + 116f - (i == 1 ? 10f : 0f));
                SkyInk.Dot(b, at, new Color(40, 34, 76) * (0.8f * strength * open), 5f);
                if (i < game.Medal && shown > 0f)
                    SkyInk.Star(b, at, SkyInk.Large, false, strength, 5f * Spring(shown), now, i);
            }
        }
        else
        {
            Number(b, game.Mine, middle + new Vector2(-116f, 106f), 6f * Spring((float)((since - 200) / 260)), MyTone * strength);
            Number(b, game.Theirs, middle + new Vector2(116f, 106f), 6f * Spring((float)((since - 260) / 260)), TheirTone(game.Who) * strength);
            CloudBits.Draw(b, CloudBit.Heart, middle, Color.White * strength, 5f * Spring(open));
        }

        CloudText line = Fit(mark, Wide - 200);
        var under = new Vector2(Wide / 2f, middle.Y + 166f);
        if (since > 300)
        {
            Color tone = (best ? Gold : Color.White) * strength;
            foreach (Vector2 off in new[] { new Vector2(2f, 0f), new Vector2(-2f, 0f), new Vector2(0f, 2f), new Vector2(0f, -2f) })
                line.Draw(b, under + off, Edge * strength);
            line.Draw(b, under, tone);
        }

        for (int i = 0; i < 2; i++)
        {
            Rectangle box = ChoiceBox(i);
            CloudText words = ChoiceText(i);
            bool over = choice == i;
            CloudSheet sheet = CloudSpeech.SheetFor(new Point((int)(words.Width / 4f) + 9, 11), over ? CloudMood.Sunny : clouds, i);
            float age = (float)(since - 420 - i * 90);
            if (age <= 0f)
                continue;
            Rectangle source = age < 46f * CloudSheet.BirthFrames ? sheet.Birth((int)(age / 46f)) : sheet.Breath((int)(now / 200) + i * 3);
            var at = new Vector2(box.Center.X, box.Center.Y - (over ? 4f + MathF.Abs(MathF.Sin((float)now * 0.005f)) * 4f : 0f));
            b.Draw(sheet.Texture, Snap(at + new Vector2(4f, 8f)), source, Color.Black * (0.16f * strength), 0f, new Vector2(source.Width / 2f, source.Height / 2f), 4f, SpriteEffects.None, 1f);
            b.Draw(sheet.Texture, Snap(at), source, Color.White * strength, 0f, new Vector2(source.Width / 2f, source.Height / 2f), 4f, SpriteEffects.None, 1f);
            if (age > 190f)
                words.Draw(b, at + new Vector2(0f, -2f), CloudMoods.Ink(over ? CloudMood.Sunny : clouds).Text * strength);
        }
    }

    /// <summary>The hand of the game: with the clock and the toolbar hidden, the game does not draw it.</summary>
    internal static void Pointer(SpriteBatch b, int cursor)
    {
        if (DevicePieces.WasMouseVisible)
            b.Draw(Game1.mouseCursors, new Vector2(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true)), Game1.getSourceRectForStandardTileSheet(Game1.mouseCursors, cursor, 16, 16), Color.White, 0f, Vector2.Zero, 4f + Game1.dialogueButtonScale / 150f, SpriteEffects.None, 1f);
    }
}
