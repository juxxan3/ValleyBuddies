using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Config;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>What somebody is thinking about: a picture inside a small cloud over their head, with no words.</summary>
internal static class CloudThought
{
    /// <summary>What the other players are told.</summary>
    public sealed class Note
    {
        public string Who { get; set; } = string.Empty;
        public string Picture { get; set; } = string.Empty;
        public int Ms { get; set; }
        public int Mood { get; set; }
    }

    private const int BirthFrameMs = 46, BreathFrameMs = 260, FarewellMs = 380;
    private const int PictureSide = 48;

    /// <summary>The size of the cloud, in painted pixels.</summary>
    private static readonly Point Body = new(14, 13);

    private sealed class Thought
    {
        public string Picture = string.Empty;
        public CloudMood Mood;
        public double Born, Ends, LastDrawn;
        public float Seen;
        public Rectangle Box;
    }

    // by name and not by person: with a split screen every half has its own copy of the neighbors
    private static readonly Dictionary<string, Thought> Thoughts = new(StringComparer.Ordinal);
    private static readonly List<string> Over = new();

    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    /// <summary>The people of the place, and the little ones that the game does not know about.</summary>
    private static IEnumerable<NPC> Everybody() => System.Linq.Enumerable.Concat(System.Linq.Enumerable.Concat(Game1.currentLocation.characters, Childhood.Grandchildren.All), Childhood.SchoolDays.All);

    internal static void Initialize() => TogetherPost.On<Note>("Thought", (_, note) => Put(note.Who, note.Picture, note.Ms, (CloudMood)note.Mood));

    // ------------------------------------------------------------------ having one
    /// <summary>Somebody starts to think about this, and every player sees it.</summary>
    internal static void Show(NPC who, string picture, int ms, CloudMood mood = CloudMood.Day)
    {
        if (!TogetherOptions.Current.LivingClouds || string.IsNullOrEmpty(picture))
            return;
        Put(who.Name, picture, ms, mood);
        TogetherPost.Send("Thought", new Note { Who = who.Name, Picture = picture, Ms = ms, Mood = (int)mood });
    }

    private static void Put(string who, string picture, int ms, CloudMood mood)
    {
        double now = Now;
        if (Thoughts.TryGetValue(who, out Thought? old) && old.Picture == picture && old.Mood == mood && now < old.Ends)
        {
            old.Ends = Math.Max(old.Ends, now + ms);        // the same thought goes on
            return;
        }
        Thoughts[who] = new Thought { Picture = picture, Mood = mood, Born = now, Ends = now + ms };
    }

    internal static bool IsThinking(string who) => Thoughts.TryGetValue(who, out Thought? thought) && Now < thought.Ends;

    /// <summary>The thought ends now, with its puffs drifting apart.</summary>
    internal static void Let(string who)
    {
        if (Thoughts.TryGetValue(who, out Thought? thought))
            thought.Ends = Math.Min(thought.Ends, Now + FarewellMs);
    }

    /// <summary>Whoever has the thought under this point of the world.</summary>
    internal static NPC? At(Vector2 worldPixel)
    {
        if (Thoughts.Count == 0 || Game1.currentLocation == null)
            return null;
        double now = Now;
        foreach (NPC who in Everybody())
        {
            if (Thoughts.TryGetValue(who.Name, out Thought? thought) && now - thought.LastDrawn < 100 && thought.Seen > 0.6f && thought.Box.Contains(worldPixel))
                return who;
        }
        return null;
    }

    // ------------------------------------------------------------------ drawing
    internal static void Draw(SpriteBatch b)
    {
        if (Thoughts.Count == 0 || Game1.currentLocation == null || Game1.eventUp || !TogetherOptions.Current.LivingClouds)
            return;
        double now = Now;
        foreach (NPC who in Everybody())
        {
            if (!who.IsInvisible && Thoughts.TryGetValue(who.Name, out Thought? thought))
                Draw(b, who, thought, now);
        }
    }

    private static void Draw(SpriteBatch b, NPC who, Thought thought, double now)
    {
        float past = (float)Math.Clamp(now - thought.LastDrawn, 0, 60);
        if (now - thought.LastDrawn > 400)
            thought.Seen = 0f;
        thought.LastDrawn = now;

        // words and faces go first, and a talk around the wheel is private
        bool shy = who.IsEmoting || CloudSpeech.IsTalking(who);
        thought.Seen = Math.Clamp(thought.Seen + (shy ? -past : past) / 160f, 0f, 1f);
        float opacity = thought.Seen * Math.Clamp((ModEntry.Config?.BubbleOpacityPercent ?? 95) / 100f, 0.3f, 1f);
        if (Game1.activeClickableMenu is CloudWheelMenu wheel)
            opacity *= 1f - wheel.Open;
        if (opacity < 0.02f)
            return;

        CloudSheet sheet = CloudSpeech.SheetFor(Body, thought.Mood, who.Name.Length % 2);
        int age = (int)(now - thought.Born);
        bool leaving = now > thought.Ends - FarewellMs;
        float gone = leaving ? (float)Math.Clamp((now - thought.Ends + FarewellMs) / FarewellMs, 0, 1) : 0f;
        Rectangle source = leaving
            ? sheet.Farewell((int)(gone * CloudSheet.FarewellFrames))
            : age < BirthFrameMs * CloudSheet.BirthFrames ? sheet.Birth(age / BirthFrameMs) : sheet.Breath(age / BreathFrameMs);

        Vector2 head = CloudSpeech.HeadOf(who);
        float sway = MathF.Sin((float)now * 0.0019f + who.Name.Length) * 3f;
        var middle = new Vector2(MathF.Round(head.X + 26f), MathF.Round(head.Y - 66f + sway));
        Color paper = (DevicePieces.IsLit && thought.Mood != CloudMood.Night ? new Color(226, 226, 242) : Color.White) * (opacity * (1f - gone * gone));
        var size = new Vector2(sheet.FrameWidth, sheet.FrameHeight) * CloudSheet.Pixel;
        Vector2 corner = middle - size / 2f;
        corner = new Vector2(MathF.Round(corner.X), MathF.Round(corner.Y));
        thought.Box = new Rectangle((int)middle.X - 52 + Game1.viewport.X, (int)middle.Y - 48 + Game1.viewport.Y, 104, 96);

        b.Draw(sheet.Texture, corner + new Vector2(4f, 8f), source, Color.Black * (0.13f * opacity * (1f - gone)), 0f, Vector2.Zero, CloudSheet.Pixel, SpriteEffects.None, 1f);
        // two loose puffs from the hair to the cloud
        for (int i = 1; i < CloudSheet.TailPuffs; i++)
        {
            if (age < (CloudSheet.TailPuffs - 1 - i) * 60 || gone > 0.4f)
                continue;
            Rectangle puff = sheet.Tail(i);
            Vector2 at = head + (i == 1 ? new Vector2(12f, -16f) : new Vector2(0f, 2f)) + new Vector2(MathF.Sin((float)now * 0.003f + i * 2f) * 2f, sway * 0.4f);
            b.Draw(sheet.Texture, new Vector2(MathF.Round(at.X), MathF.Round(at.Y)), puff, paper, 0f, new Vector2(puff.Width / 2f, puff.Height / 2f), CloudSheet.Pixel, SpriteEffects.None, 1f);
        }
        b.Draw(sheet.Texture, corner, source, paper, 0f, Vector2.Zero, CloudSheet.Pixel, SpriteEffects.None, 1f);

        float grown = Math.Clamp((age - 170) / 160f, 0f, 1f) * (1f - gone);
        if (grown <= 0.02f)
            return;
        float back = grown - 1f, swell = 1f + 2.2f * back * back * back + 1.2f * back * back;
        float nod = MathF.Sin((float)now * 0.0032f + who.Name.Length) * 0.05f;
        CloudIcons.Draw(b, thought.Picture, middle + new Vector2(0f, MathF.Sin((float)now * 0.0027f) * 2f), PictureSide, Color.White * (opacity * grown), swell, nod);
    }

    // ------------------------------------------------------------------ keeping house
    internal static void Tidy()
    {
        if (Thoughts.Count == 0)
            return;
        double now = Now;
        Over.Clear();
        foreach (var pair in Thoughts)
        {
            if (now > pair.Value.Ends)
                Over.Add(pair.Key);
        }
        foreach (string who in Over)
            Thoughts.Remove(who);
    }

    internal static void Reset() => Thoughts.Clear();
}
