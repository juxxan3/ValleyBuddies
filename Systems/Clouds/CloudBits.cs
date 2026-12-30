using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using ValleyBuddies.Systems.Crafts;

namespace ValleyBuddies.Systems.Clouds;

/// <summary>The small things that live around a cloud.</summary>
internal enum CloudBit
{
    Heart, HeartSmall, Note, NotePair, Z, ZSmall, Sparkle, Star, Drop, Flake, FlakeSmall, Bolt, SunA, SunB, Moon, Leaf, SteamA, SteamB, Rainbow, Petal, Dot, Paw, Check,

    /// <summary>A breath of wind that is kept, the place that it leaves when it is spent, and the flag of a strip.</summary>
    Puff, PuffHollow, Flag, FlagGold,

    /// <summary>The same two notes in white with a dark edge: they take any color and are seen at night.</summary>
    NoteBright, NotePairBright,

    /// <summary>The key of a keyboard with a zero on it; the other nine come right after.</summary>
    Key0
}

/// <summary>Hearts, drops, flakes, the sun and the moon: one small sheet, painted once on the CPU.</summary>
internal static class CloudBits
{
    private const int SheetWidth = 160, SheetHeight = 112;

    private static readonly Dictionary<CloudBit, Rectangle> Places = new();
    private static Texture2D? _sheet;
    private static int _penX, _penY, _rowHeight;

    internal static Texture2D Sheet
    {
        get
        {
            if (_sheet == null || _sheet.IsDisposed)
                PaintAll();
            return _sheet!;
        }
    }

    internal static Rectangle Source(CloudBit bit)
    {
        _ = Sheet;
        return Places[bit];
    }

    /// <summary>Draws one of them by its center.</summary>
    internal static void Draw(SpriteBatch b, CloudBit bit, Vector2 center, Color tint, float scale = CloudSheet.Pixel, float turn = 0f, float depth = 1f)
    {
        Rectangle source = Source(bit);
        b.Draw(Sheet, center, source, tint, turn, new Vector2(source.Width / 2f, source.Height / 2f), scale, SpriteEffects.None, depth);
    }

    private static void PaintAll()
    {
        Places.Clear();
        _penX = _penY = _rowHeight = 0;
        _sheet = new Texture2D(Game1.graphics.GraphicsDevice, SheetWidth, SheetHeight);
        _sheet.SetData(new Color[SheetWidth * SheetHeight]);

        const string love = "hE8506E LFFC9D4 dB8324F";
        Rows(CloudBit.Heart, love, ".hh.hh.", "hLLhhhh", "hLhhhhd", ".hhhhd.", "..hhd..", "...d...");
        Rows(CloudBit.HeartSmall, love, ".h.h.", "hLhhd", ".hhd.", "..d..");

        const string music = "n3E7C8E N8FD0D8";
        Rows(CloudBit.Note, music, "..nnn", "..nNn", "..n..", "..n..", "nnn..", "nNn..", "nnn..");
        Rows(CloudBit.NotePair, music, "..nnnnnn", "..nNNNNn", "..n....n", "..n....n", "nnn..nnn", "nNn..nNn", "nnn..nnn");

        const string song = "o4A3A5C wFFFFFF";
        Rows(CloudBit.NoteBright, song, "..ooooo", "..owwwo", "..owowo", "..owooo", "ooowo..", "owwwo..", "owwwo..", "ooooo..");
        Rows(CloudBit.NotePairBright, song, "..oooooooo", "..owwwwwwo", "..owoooowo", "..owo..owo", "ooowo..owo", "owwwooowwo", "owwwoowwwo", "ooooo.oooo");

        const string sleep = "z7A68B4";
        Rows(CloudBit.Z, sleep, "zzzzz", "...zz", "..zz.", ".zz..", "zzzzz");
        Rows(CloudBit.ZSmall, sleep, "zzzz", "..z.", ".z..", "zzzz");

        const string shine = "sFFD25E SFFFFFF wFFF3C4";
        Rows(CloudBit.Sparkle, shine, "...s...", "...s...", "..wSw..", "ssSSSss", "..wSw..", "...s...", "...s...");
        Rows(CloudBit.Star, shine, ".w.", "wSw", ".w.");
        Rows(CloudBit.Dot, shine, "wS", "Sw");

        Rows(CloudBit.Drop, "d5C8FD6 LBFE0FF D3E69AC", ".d.", ".d.", "dLd", "ddD", ".D.");
        const string ice = "fC2E4F8 FFFFFFF";
        Rows(CloudBit.Flake, ice, "f.f.f", ".fFf.", "fFFFf", ".fFf.", "f.f.f");
        Rows(CloudBit.FlakeSmall, ice, ".F.", "FFF", ".F.");
        Rows(CloudBit.Bolt, "yFFD84A YFFF6C0 oC98A1E", "...yyo", "..yyo.", ".yYo..", "yYYyyo", ".oyYo.", "..yo..", ".yo...", ".o....", "o.....");
        Rows(CloudBit.Leaf, "lE08A3A LF6C06A dA8551E", "..lld", ".lLld", "lLld.", "dd...");
        Rows(CloudBit.Petal, "pFFB4CE PFFE3EE dDE7FA4", ".pP.", "pPpd", ".pd.");
        Rows(CloudBit.SteamA, "sFFFFFF", ".s.", "s..", ".s.", "..s", ".s.", "s..");
        Rows(CloudBit.SteamB, "sFFFFFF", ".s.", "..s", ".s.", "s..", ".s.", "..s");
        Rows(CloudBit.Paw, "pB47A50", ".p.p.", "p...p", ".ppp.", "ppppp", ".p.p.");
        Rows(CloudBit.Check, "g5FAE4E L9BD884", "......g", ".....gL", "g...gL.", "Lg.gL..", ".LgL...", "..L....");

        Sun(CloudBit.SunA, 0f);
        Sun(CloudBit.SunB, MathF.PI / 8f);
        Moon();
        Rainbow();
        KeyCaps();

        const string wind = "o5A6088 wFFFFFF sC4DCF6";
        Rows(CloudBit.Puff, wind, "....ooo....", "..oowwwoo..", ".owwwwwwwo.", "owwwwwwwwwo", "owwwwwwwsso", ".osswwssso.", "..ooooooo..");
        Rows(CloudBit.PuffHollow, wind, "....ooo....", "..oosssoo..", ".ossssssso.", "ossssssssso", "ossssssssso", ".ossssssso.", "..ooooooo..");
        string[] flag = { ".o........", "ogo.......", "opooo.....", "oprrwoo...", "oprrwwroo.", "oprrwwrrro", "oprrwwroo.", "oprrwoo...", "opooo.....", "opo.......", ".o........" };
        Rows(CloudBit.Flag, "o3A224A gFFD868 pE8DCC8 rE24A42 wFFF6E8", flag);
        Rows(CloudBit.FlagGold, "o3A224A gFFF3B0 pE8DCC8 rFFC83C wFFF6D8", flag);
    }

    private static void KeyCaps()
    {
        string[] digits =
        {
            "ddd d.d d.d d.d ddd", ".d. dd. .d. .d. ddd", "ddd ..d ddd d.. ddd", "ddd ..d .dd ..d ddd", "d.d d.d ddd ..d ..d",
            "ddd d.. ddd ..d ddd", "ddd d.. ddd d.d ddd", "ddd ..d ..d .d. .d.", "ddd d.d ddd d.d ddd", "ddd d.d ddd ..d ddd"
        };
        for (int i = 0; i < digits.Length; i++)
        {
            string[] shape = digits[i].Split(' ');
            var rows = new string[10];
            rows[0] = rows[9] = ".ooooooo.";
            rows[8] = "ossssssso";
            for (int y = 1; y < 8; y++)
                rows[y] = y is >= 2 and <= 6 ? "oww" + shape[y - 2].Replace('.', 'w') + "wwo" : "owwwwwwwo";
            Rows((CloudBit)((int)CloudBit.Key0 + i), "o5A6088 wFFFFFF sC4C8E4 d454A72", rows);
        }
    }

    private static void Rows(CloudBit bit, string palette, params string[] rows)
    {
        int width = 0;
        foreach (string row in rows)
            width = Math.Max(width, row.Length);
        Put(bit, width, rows.Length, CraftArt.FromRows(width, rows.Length, palette, rows));
    }

    private static void Put(CloudBit bit, int width, int height, Color[] pixels)
    {
        if (_penX + width > SheetWidth)
        {
            _penX = 0;
            _penY += _rowHeight + 1;
            _rowHeight = 0;
        }
        var place = new Rectangle(_penX, _penY, width, height);
        _sheet!.SetData(0, place, pixels, 0, pixels.Length);
        Places[bit] = place;
        _penX += width + 1;
        _rowHeight = Math.Max(_rowHeight, height);
    }

    private static void Sun(CloudBit bit, float turn)
    {
        const int size = 21;
        var pixels = new Color[size * size];
        float c = size / 2f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - c, dy = y + 0.5f - c, d = MathF.Sqrt(dx * dx + dy * dy);
                if (d < 6.6f)
                {
                    pixels[y * size + x] = d > 5.5f ? new Color(214, 132, 44) : dx + dy < -4f ? new Color(255, 246, 190) : dx + dy > 4.5f ? new Color(250, 190, 74) : new Color(255, 218, 104);
                    continue;
                }
                float slice = (MathF.Atan2(dy, dx) + turn + MathF.Tau * 2f) % (MathF.PI / 4f) - MathF.PI / 8f;
                if (d is > 7.9f and < 10.4f && MathF.Abs(slice) * d < 1.05f)
                    pixels[y * size + x] = d > 9.4f ? new Color(236, 162, 62) : new Color(255, 206, 92);
            }
        }
        Put(bit, size, size, pixels);
    }

    private static void Moon()
    {
        const int size = 15;
        var pixels = new Color[size * size];
        float c = size / 2f;
        bool In(int x, int y)
        {
            float dx = x + 0.5f - c, dy = y + 0.5f - c, ex = dx - 3.4f, ey = dy + 1.8f;
            return dx * dx + dy * dy < 47f && ex * ex + ey * ey > 27f;
        }
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (!In(x, y))
                    continue;
                bool rim = !In(x - 1, y) || !In(x + 1, y) || !In(x, y - 1) || !In(x, y + 1);
                pixels[y * size + x] = rim ? new Color(196, 170, 96) : x < 5 ? new Color(255, 248, 214) : new Color(250, 226, 150);
            }
        }
        Put(CloudBit.Moon, size, size, pixels);
    }

    private static void Rainbow()
    {
        const int width = 58, height = 30;
        Color[] bands = { new(238, 104, 104), new(246, 160, 88), new(250, 218, 104), new(126, 200, 116), new(104, 164, 226), new(156, 126, 214) };
        var pixels = new Color[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float dx = x + 0.5f - width / 2f, dy = y + 0.5f - height, d = MathF.Sqrt(dx * dx + dy * dy);
                int band = (int)MathF.Floor((height - 1f - d) / 1.7f);
                if (band < 0 || band >= bands.Length)
                    continue;
                float fade = Math.Clamp((height - y - 1f) / 9f, 0f, 1f);
                pixels[y * width + x] = bands[band] * (0.92f * fade);
            }
        }
        Put(CloudBit.Rainbow, width, height, pixels);
    }
}
