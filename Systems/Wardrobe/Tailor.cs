using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Wardrobe;

/// <summary>
/// Dresses a villager: paints the garments over their own sheet, pixel by pixel, keeping the folds and the outline that
/// were drawn there. A shirt goes on one to one (the farmer and the villagers are drawn at the same size), trousers on a
/// skirt get legs of their own, and a sleeveless shirt shows the arms.
/// </summary>
internal static class Tailor
{
    private const int Wide = BodyMap.Wide, Tall = BodyMap.Tall;

    /// <summary>The farmer's waist, and the row where the farmer's boots begin on each side.</summary>
    private const int FarmerWaist = 22;
    private static readonly int[] FarmerSoles = { 27, 28, 28, 28 };

    /// <summary>Legs and boots of the farmer for the four sides and the four steps, with skin 0-2 and boots 3-6 from dark to light, 255 nothing.</summary>
    private static byte[][]? _legs;

    internal static bool HasLegs => _legs != null;

    /// <summary>Learns the farmer's legs from the game's own drawing, where the tones of skin and boots have a fixed place.</summary>
    internal static void LearnLegs(Color[] farmer, int width)
    {
        var tones = new Dictionary<uint, byte>();
        for (int i = 0; i < 3; i++)
            tones[farmer[260 + i].PackedValue] = (byte)i;
        for (int i = 0; i < 4; i++)
            tones[farmer[268 + i].PackedValue] = (byte)(3 + i);

        _legs = new byte[16][];
        for (int side = 0; side < 4; side++)
        {
            for (int step = 0; step < 4; step++)
            {
                int frame = Garments.Steps[side][step];
                byte[] legs = new byte[Wide * Tall];
                for (int y = 0; y < Tall; y++)
                {
                    for (int x = 0; x < Wide; x++)
                    {
                        int from = side == 3 ? Wide - 1 - x : x;
                        Color c = farmer[(frame / 6 * Tall + y) * width + frame % 6 * Wide + from];
                        legs[y * Wide + x] = c.A > 0 && tones.TryGetValue(c.PackedValue, out byte tone) ? tone : (byte)255;
                    }
                }

                _legs[side * 4 + step] = legs;
            }
        }
    }

    /// <summary>Paints an outfit on a copy of a sheet. Tells which pictures carry the hat, for what sticks out of them.</summary>
    internal static Color[] Dress(Color[] sheet, BodyMap map, Outfit outfit, bool onlyHat, out bool[] hatted)
    {
        Color[] done = (Color[])sheet.Clone();
        hatted = new bool[map.Frames];
        var light = new List<float>();
        for (int frame = 0; frame < map.Frames; frame++)
        {
            if (!map.Poses[frame].IsKnown)
                continue;
            if (!onlyHat)
            {
                if (outfit.Shirt != null)
                    PutShirt(sheet, done, map, frame, outfit.Shirt, light);
                bool newLegs = outfit.Pants != null && PutPants(sheet, done, map, frame, outfit.Pants, outfit.Boots, light);
                if (outfit.Boots != null && !newLegs)
                    PutBoots(sheet, done, map, frame, outfit.Boots, light);
            }

            if (outfit.Hat != null)
            {
                PutHat(done, map, frame, outfit.Hat);
                hatted[frame] = true;
            }
        }

        return done;
    }

    /// <summary>From the darkest to the lightest pixel of one garment in one picture.</summary>
    private readonly struct Range
    {
        internal readonly float Darkest, Shade, Middle, Lightest;
        internal readonly int Count;

        internal Range(Color[] sheet, BodyMap map, int frame, BodyPart part, List<float> light)
        {
            light.Clear();
            for (int y = 0; y < Tall; y++)
            {
                for (int x = 0; x < Wide; x++)
                {
                    int i = map.At(frame, x, y);
                    if (map.Parts[i] == part)
                        light.Add(BodyTones.Light(sheet[i]));
                }
            }

            Count = light.Count;
            Darkest = Shade = Middle = Lightest = 0f;
            if (Count == 0)
                return;
            light.Sort();
            Darkest = light[0];
            Shade = light[(int)(Count * .12f)];
            Middle = light[Count / 2];
            Lightest = light[^1];
        }

        /// <summary>Where a light stands between the darkest (0) and the lightest (1).</summary>
        internal float Of(float light, float ifFlat) => Lightest > Darkest ? (light - Darkest) / (Lightest - Darkest) : ifFlat;
    }

    private static bool IsEdge(Color[] sheet, BodyMap map, int frame, int x, int y)
        => x == 0 || x == Wide - 1 || y == Tall - 1
            || sheet[map.At(frame, x - 1, y)].A == 0 || sheet[map.At(frame, x + 1, y)].A == 0 || sheet[map.At(frame, x, y + 1)].A == 0;

    private static Color Tone(Color c, float k)
        => new((int)Math.Clamp(c.R * k, 0, 255), (int)Math.Clamp(c.G * k, 0, 255), (int)Math.Clamp(c.B * k, 0, 255), 255);

    // ── The shirt ─────────────────────────────────────────────────────────────────────────

    private static void PutShirt(Color[] sheet, Color[] done, BodyMap map, int frame, ShirtCut shirt, List<float> light)
    {
        var range = new Range(sheet, map, frame, BodyPart.Top, light);
        if (range.Count == 0)
            return;
        BodyPose pose = map.Poses[frame];
        Color[] view = shirt.Views[pose.Side], whole = Whole(view);
        int rows = map.Size.Waist - map.Size.Neck, chest = map.Chest[pose.Side];
        for (int y = 0; y < Tall; y++)
        {
            int down = Math.Max(0, y - pose.Dy - map.Size.Neck);
            if (rows < 7)
                down = down < rows && rows > 1 ? (int)MathF.Round(down * 7f / (rows - 1)) : 7;   // a short body still shows the whole drawing
            down = Math.Min(7, down);
            for (int x = 0; x < Wide; x++)
            {
                int i = map.At(frame, x, y), across = x - pose.Dx - chest;
                BodyPart part = map.Parts[i];
                if (part == BodyPart.Neckline)
                {
                    if (view[down * 8 + across].A > 0)
                        done[i] = view[down * 8 + across];
                    continue;
                }

                if (part != BodyPart.Top)
                    continue;
                float at = BodyTones.Light(sheet[i]), place = range.Of(at, .5f);
                if (across is >= 0 and < 8 && !IsEdge(sheet, map, frame, x, y))
                {
                    done[i] = Tone(whole[down * 8 + across], .94f + .1f * Math.Clamp((at - range.Middle) / 60f, -1f, 1f));
                    continue;
                }

                // sleeves and outline: the colour of the shirt at that height, with the light the arm already had
                if (!shirt.HasSleeves && across is < 1 or > 6)
                    done[i] = map.SkinTones[Math.Min(map.SkinTones.Length - 1, (int)(place * 1.4f * map.SkinTones.Length))];
                else
                    done[i] = Tone(whole[Math.Max(2, down) * 8 + (across < 4 ? 2 : 5)], .52f + .5f * Math.Min(1f, place * 1.5f));
            }
        }
    }

    /// <summary>The same 8 x 8 with no holes: every hole takes the closest cloth of its row, and an empty row the one below.</summary>
    private static Color[] Whole(Color[] view)
    {
        Color[] whole = (Color[])view.Clone();
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                for (int d = 1; whole[y * 8 + x].A == 0 && d < 8; d++)
                {
                    if (x - d >= 0 && view[y * 8 + x - d].A > 0)
                        whole[y * 8 + x] = view[y * 8 + x - d];
                    else if (x + d < 8 && view[y * 8 + x + d].A > 0)
                        whole[y * 8 + x] = view[y * 8 + x + d];
                }
            }
        }

        for (int y = 6; y >= 0; y--)
        {
            if (whole[y * 8].A == 0)
                Array.Copy(whole, (y + 1) * 8, whole, y * 8, 8);
        }

        for (int y = 1; y < 8; y++)
        {
            if (whole[y * 8].A == 0)
                Array.Copy(whole, (y - 1) * 8, whole, y * 8, 8);
        }

        return whole;
    }

    // ── Trousers and skirts ───────────────────────────────────────────────────────────────

    /// <summary>Returns true when the legs were drawn anew, shoes included.</summary>
    private static bool PutPants(Color[] sheet, Color[] done, BodyMap map, int frame, PantsCut pants, Color[]? boots, List<float> light)
    {
        var range = new Range(sheet, map, frame, BodyPart.Bottom, light);
        BodyPose pose = map.Poses[frame];
        Color[] still = pants.Of(pose.Side, 0);
        int first = Row(still, true), last = Row(still, false);
        if (range.Count == 0 || first < 0)
            return false;
        bool isSkirt = IsWholeRow(still, Math.Max(first, last - 1));
        int? step = map.StepOf(frame);
        if (map.WearsSkirt && !isSkirt && step != null && HasLegs)
        {
            DrawLegs(done, map, frame, pants, step.Value, boots ?? map.ShoeTones, last >= FarmerSoles[pose.Side] - 2);
            return true;
        }

        int soles = FarmerSoles[pose.Side], tall = Math.Max(1, map.Size.Ankle - map.Size.Waist);
        for (int y = 0; y < Tall; y++)
        {
            int down = y - pose.Dy - map.Size.Waist;
            for (int x = 0; x < Wide; x++)
            {
                int i = map.At(frame, x, y), across = x - pose.Dx - (map.Chest[pose.Side] - 4);
                if (map.Parts[i] == BodyPart.Bottom)
                {
                    float place = range.Of(BodyTones.Light(sheet[i]), .6f);
                    int from = first + (isSkirt ? Math.Max(0, down) : Math.Max(0, down) * (soles - first) / tall);
                    if (from > last)
                    {
                        // shorts leave the leg bare; a missing row at the hem is only the farmer's tall boot
                        if (map.WearsSkirt || from - last <= 1 && last >= soles - 1)
                            from = last;
                        else
                        {
                            done[i] = map.SkinTones[Math.Min(map.SkinTones.Length - 1, (int)(place * 1.3f * map.SkinTones.Length))];
                            continue;
                        }
                    }

                    Color? cloth = pants.Brush?.Invoke(Math.Clamp(across, 0, 15), Math.Max(0, down)) ?? Closest(still, from, across);
                    if (cloth == null)
                        continue;
                    float k = .86f + .2f * place;
                    if (place < .35f && IsEdge(sheet, map, frame, x, y))
                        k *= .72f;
                    done[i] = Tone(cloth.Value, k);
                }
                else if (sheet[i].A == 0 && isSkirt && !map.WearsSkirt && step != null && down >= 0)
                {
                    // a skirt over trousers: the flight of the cloth goes beyond the legs
                    int row = y - (map.Size.Waist - FarmerWaist);
                    Color flight = row is >= 0 and < Tall ? pants.Of(pose.Side, step.Value)[row * Wide + x] : default;
                    if (flight.A > 0)
                        done[i] = flight;
                }
            }
        }

        if (!isSkirt && !map.WearsSkirt && last < soles - 2)
            ShoeTheLiftedFoot(sheet, done, map, frame, boots ?? map.ShoeTones);
        return false;
    }

    /// <summary>With shorts on, the foot that is in the air wears its shoe too.</summary>
    private static void ShoeTheLiftedFoot(Color[] sheet, Color[] done, BodyMap map, int frame, Color[] shoe)
    {
        for (int x = 0; x < Wide; x++)
        {
            int y = Tall - 1;
            while (y > 0 && sheet[map.At(frame, x, y)].A == 0)
                y--;
            if (map.Parts[map.At(frame, x, y)] != BodyPart.Bottom || y - map.Poses[frame].Dy < map.Size.Ankle - 3)
                continue;
            done[map.At(frame, x, y)] = shoe[1];
            if (map.Parts[map.At(frame, x, y - 1)] == BodyPart.Bottom)
                done[map.At(frame, x, y - 1)] = shoe[2];
        }
    }

    /// <summary>From a skirt to trousers: legs of their own, with their skin and their shoes.</summary>
    private static void DrawLegs(Color[] done, BodyMap map, int frame, PantsCut pants, int step, Color[] shoe, bool isLong)
    {
        BodyPose pose = map.Poses[frame];
        int waist = map.Size.Waist + pose.Dy;
        Color[] cloth = pants.Of(pose.Side, step);
        byte[] legs = _legs![pose.Side * 4 + step];
        Span<Color> skin = stackalloc Color[] { map.SkinTones[0], map.SkinTones[map.SkinTones.Length / 2], map.SkinTones[^1], map.SkinTones[^1] };
        Span<bool> isFree = stackalloc bool[Wide * Tall];
        for (int y = Math.Max(0, waist); y < Tall; y++)
        {
            for (int x = 0; x < Wide; x++)
            {
                int i = map.At(frame, x, y);
                BodyPart part = map.Parts[i];
                bool isOldLeg = part is BodyPart.Bottom or BodyPart.Shoe || y >= waist + 3 && part is BodyPart.Skin or BodyPart.Neckline
                    || y >= waist + 2 && part == BodyPart.Other;
                if (isOldLeg)
                    done[i] = default;
                isFree[y * Wide + x] = isOldLeg || part == BodyPart.Nothing;
            }
        }

        for (int y = Math.Max(0, waist); y < Tall; y++)
        {
            for (int x = 0; x < Wide; x++)
            {
                if (!isFree[y * Wide + x])
                    continue;
                int i = map.At(frame, x, y), p = y * Wide + x;
                byte leg = legs[p];
                if (cloth[p].A > 0)
                    done[i] = Paint(pants, cloth[p], x, y - waist);
                else if (leg is >= 3 and < 7)
                {
                    // the farmer's boots are tall: the upper part of the boot is still leg for a villager
                    bool isUpper = y + 3 < Tall && legs[p + Wide] is >= 3 and < 7 && legs[p + Wide * 2] is >= 3 and < 7 && legs[p + Wide * 3] is >= 3 and < 7;
                    if (!isUpper)
                        done[i] = shoe[leg - 3];
                    else if (!isLong)
                        done[i] = skin[leg - 3];
                    else if (Hem(cloth, x, y) is { } hem)
                        done[i] = Tone(Paint(pants, hem, x, y - waist), leg switch { 3 => .62f, 4 => .8f, _ => 1f });
                }
                else if (leg < 3)
                    done[i] = skin[leg];
            }
        }
    }

    /// <summary>The cloth of our own tables is painted by its place on the body; any other keeps the colour it has.</summary>
    private static Color Paint(PantsCut pants, Color cloth, int across, int down)
        => pants.Brush?.Invoke(across, Math.Max(0, down)) is { } paint ? Crafts.CraftPaint.Shade(paint, cloth) : cloth;

    /// <summary>The last cloth above a point, or that of the closest column that has any.</summary>
    private static Color? Hem(Color[] cloth, int x, int y)
    {
        for (int d = 0; d < Wide; d++)
        {
            foreach (int at in stackalloc[] { x - d, x + d })
            {
                if (at is < 0 or >= Wide)
                    continue;
                for (int row = d == 0 ? y : Tall - 1; row >= 0; row--)
                {
                    if (cloth[row * Wide + at].A > 0)
                        return cloth[row * Wide + at];
                }
            }
        }

        return null;
    }

    private static int Row(Color[] picture, bool first)
    {
        for (int k = 0; k < 16; k++)
        {
            int y = first ? 16 + k : 31 - k;
            for (int x = 0; x < Wide; x++)
            {
                if (picture[y * Wide + x].A > 0)
                    return y;
            }
        }

        return -1;
    }

    private static bool IsWholeRow(Color[] picture, int y)
    {
        int first = -1, last = -1, count = 0;
        for (int x = 0; x < Wide; x++)
        {
            if (picture[y * Wide + x].A == 0)
                continue;
            if (first < 0)
                first = x;
            last = x;
            count++;
        }

        return count >= 9 && last - first + 1 == count;
    }

    private static Color? Closest(Color[] picture, int y, int x)
    {
        for (int d = 0; d < 20; d++)
        {
            if (x - d is >= 0 and < Wide && picture[y * Wide + x - d].A > 0)
                return picture[y * Wide + x - d];
            if (x + d is >= 0 and < Wide && picture[y * Wide + x + d].A > 0)
                return picture[y * Wide + x + d];
        }

        return null;
    }

    // ── Shoes ─────────────────────────────────────────────────────────────────────────────

    private static void PutBoots(Color[] sheet, Color[] done, BodyMap map, int frame, Color[] boots, List<float> light)
    {
        var range = new Range(sheet, map, frame, BodyPart.Shoe, light);
        if (range.Count == 0)
            return;
        for (int y = 0; y < Tall; y++)
        {
            for (int x = 0; x < Wide; x++)
            {
                int i = map.At(frame, x, y);
                if (map.Parts[i] == BodyPart.Shoe)
                    done[i] = boots[Math.Min(3, (int)(range.Of(BodyTones.Light(sheet[i]), .5f) * 3.99f))];
            }
        }
    }

    // ── The hat ───────────────────────────────────────────────────────────────────────────

    /// <summary>The corner of a hat inside a picture. It rests just over the eyes, as it does on the farmer.</summary>
    internal static Point HatCorner(int eyes, int dx, int dy) => new(dx - 2, eyes - 14 + dy);

    private static void PutHat(Color[] done, BodyMap map, int frame, HatCut hat)
    {
        BodyPose pose = map.Poses[frame];
        Point corner = HatCorner(map.Size.Eyes, pose.Dx, pose.Dy);
        Wear(hat, pose.Side, corner, Wide, Tall, map.Size.Neck - 3 + pose.Dy, (x, y) => map.At(frame, x, y), done);
    }

    /// <summary>Puts a hat on one picture: the hair above the brim goes under it, and its shadow falls on the face.</summary>
    internal static void Wear(HatCut hat, int side, Point corner, int wide, int tall, int hairEnds, Func<int, int, int> at, Color[] done)
    {
        Color[] view = hat.Views[side];
        if (!hat.KeepsHair)
        {
            int brim = 0, widest = 0;
            for (int y = 0; y < 20; y++)
            {
                int count = 0;
                for (int x = 0; x < 20; x++)
                    count += view[y * 20 + x].A > 200 ? 1 : 0;
                if (count > widest)
                {
                    widest = count;
                    brim = y;
                }
            }

            for (int y = 0; y < Math.Min(tall, hairEnds); y++)
            {
                if (y - corner.Y >= brim)
                    break;
                for (int x = 0; x < wide; x++)
                {
                    int hx = x - corner.X, hy = y - corner.Y;
                    if (hx is < 0 or >= 20 || hy < 0 || view[hy * 20 + hx].A <= 200)
                        done[at(x, y)] = default;
                }
            }
        }

        for (int hy = 0; hy < 20; hy++)
        {
            for (int hx = 0; hx < 20; hx++)
            {
                Color felt = view[hy * 20 + hx];
                int x = corner.X + hx, y = corner.Y + hy;
                if (felt.A == 0 || x < 0 || x >= wide || y < 0 || y >= tall)
                    continue;
                int i = at(x, y);
                Color under = done[i];
                if (felt.A > 200)
                    done[i] = felt;
                else if (under.A > 0)
                    done[i] = new Color(Over(felt.R, under.R, felt.A), Over(felt.G, under.G, felt.A), Over(felt.B, under.B, felt.A), under.A);
            }
        }
    }

    private static int Over(byte top, byte under, byte alpha) => Math.Min(255, top + under * (255 - alpha) / 255);
}
