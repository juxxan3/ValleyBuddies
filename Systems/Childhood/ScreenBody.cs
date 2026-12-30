using System;
using Microsoft.Xna.Framework;
using StardewValley;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>
/// Somebody who walks around on this screen without being in the list of people of any place: the game never saves them, and
/// nobody bumps into them. They can speak and think in clouds like everybody else.
/// </summary>
internal abstract class ScreenBody : NPC
{
    protected bool Goes;
    protected double StillUntil, CheersUntil, MovedAt, HopAt = -10000;

    protected ScreenBody(AnimatedSprite sprite, GameLocation place, Vector2 at, string name, string shown)
        : base(sprite, at, 2, name)
    {
        currentLocation = place;
        displayName = shown;
    }

    // the game would look for the face and the schedule of a neighbor
    public override bool IsVillager => false;

    protected static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    internal bool IsCheering => Now < CheersUntil;
    internal bool IsWalking => Goes;
    internal bool IsStaying => Now < StillUntil;

    internal void Cheer(int ms = 1500)
    {
        (CheersUntil, StillUntil, HopAt) = (Now + ms, Math.Max(StillUntil, Now + ms), Now);
        (Goes, FacingDirection) = (false, 2);
    }

    /// <summary>A little jump over whatever is in the way.</summary>
    internal void Skip()
    {
        if (Now - HopAt > 420)
            HopAt = Now;
    }

    internal void Stay(int ms) => (StillUntil, Goes) = (Math.Max(StillUntil, Now + ms), false);

    internal void Say(string words, int ms = 3200) => ModEntry.ConversationBridge.ShowCompanionBubble(this, words, ms);

    /// <summary>What the game does with the people of a place, only for the words over their head.</summary>
    internal void Breathe(GameTime time)
    {
        if (textAboveHeadTimer <= 0)
            return;
        int past = time.ElapsedGameTime.Milliseconds;
        if (textAboveHeadPreTimer > 0)
        {
            textAboveHeadPreTimer -= past;
            return;
        }
        textAboveHeadTimer -= past;
        textAboveHeadAlpha = textAboveHeadTimer > 500 ? Math.Min(1f, textAboveHeadAlpha + 0.1f) : Math.Max(0f, textAboveHeadAlpha - 0.04f);
    }

    /// <summary>They go after a point that moves with the clock. Whoever has stopped to talk runs until they are there again.</summary>
    internal void Toward(Vector2 goal, int facing)
    {
        Vector2 rest = goal - Position;
        float far = rest.Length();
        if (far > 640f || far < 0.6f)
        {
            Position = goal;
            if (Now - MovedAt > 120)
                (Goes, FacingDirection) = (false, facing);
            return;
        }
        bool isLate = far > 26f;
        Position += rest / far * Math.Min(far, isLate ? 3.6f : 2.3f);
        (Goes, MovedAt) = (true, Now);
        FacingDirection = !isLate ? facing : Math.Abs(rest.X) > Math.Abs(rest.Y) ? rest.X > 0f ? 1 : 3 : rest.Y > 0f ? 2 : 0;
    }

    internal float Hop => Now - HopAt is >= 0 and < 1200 and var since ? -Math.Abs(MathF.Sin((float)since / 1200f * MathF.PI * 3f)) * 18f : 0f;
}
