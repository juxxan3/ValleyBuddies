using System;
using System.Security.Cryptography;
using Microsoft.Xna.Framework;

namespace ValleyBuddies.Systems.Crafts;

/// <summary>
/// A hand-painted design: a mold (the silhouette), fifteen dyes mixed by the player, and one dye index per canvas cell.
/// It is never an image file. It travels as a short text code next to the item.
/// </summary>
public sealed class CraftDesign
{
    private const byte Version = 2;
    private const int HeaderBytes = 4;
    public const int DyeCount = 16;                 // index 0 = no paint (the mold shows through)
    private const int PaletteBytes = (DyeCount - 1) * 3;
    public const int MaxSide = 64;

    /// <summary>The dyes a new design starts with. The player can remix every one of them.</summary>
    private static readonly Color[] DefaultDyes =
    {
        Color.Transparent,
        new(250, 246, 232), new(34, 32, 52), new(138, 143, 154), new(196, 62, 62), new(232, 122, 54),
        new(246, 205, 76), new(110, 178, 74), new(46, 112, 84), new(84, 178, 204), new(58, 92, 170),
        new(124, 84, 176), new(226, 132, 174), new(140, 90, 56), new(222, 184, 138), new(62, 160, 160),
    };

    public int Mold { get; private set; }
    public int Width { get; }
    public int Height { get; }
    public Color[] Dyes { get; }
    public byte[] Cells { get; }

    private CraftDesign(int mold, int width, int height, Color[] dyes, byte[] cells)
    {
        Mold = mold;
        Width = width;
        Height = height;
        Dyes = dyes;
        Cells = cells;
    }

    public static CraftDesign Blank(int mold, int width, int height) => new(mold, width, height, (Color[])DefaultDyes.Clone(), new byte[width * height]);

    /// <summary>
    /// A masterpiece: the work of a master's best day. It is written in the top bit of the mold number, so it is part
    /// of the design code and of its fingerprint, and it travels with the piece without one extra letter.
    /// </summary>
    public bool Master { get => Quality == MasterQuality; set => Quality = value ? MasterQuality : 0; }

    /// <summary>
    /// How well the piece came out: 0 ordinary, 1 silver, 2 gold, 3 masterpiece. It is decided by luck and skill when the
    /// piece is made and written in the three top bits of the mold number (no trade has more than 31 molds).
    /// </summary>
    public int Quality { get; set; }

    public const int SilverQuality = 1, GoldQuality = 2, MasterQuality = 3;
    private const int MasterBit = 0x80, GoldBit = 0x40, SilverBit = 0x20, MoldMask = 0x1F;

    public CraftDesign Clone() => new(Mold, Width, Height, (Color[])Dyes.Clone(), (byte[])Cells.Clone()) { Quality = Quality };

    public void SetMold(int mold) => Mold = mold;

    /// <summary>Header, the fifteen dyes and two cells per byte, as URL-safe base64.</summary>
    public string Encode()
    {
        byte[] raw = new byte[HeaderBytes + PaletteBytes + (Cells.Length + 1) / 2];
        raw[0] = Version;
        raw[1] = (byte)((Mold & MoldMask) | (Quality == MasterQuality ? MasterBit : Quality == GoldQuality ? GoldBit : Quality == SilverQuality ? SilverBit : 0));
        raw[2] = (byte)Width;
        raw[3] = (byte)Height;
        for (int i = 1; i < DyeCount; i++)
        {
            raw[HeaderBytes + (i - 1) * 3] = Dyes[i].R;
            raw[HeaderBytes + (i - 1) * 3 + 1] = Dyes[i].G;
            raw[HeaderBytes + (i - 1) * 3 + 2] = Dyes[i].B;
        }

        for (int i = 0; i < Cells.Length; i++)
            raw[HeaderBytes + PaletteBytes + i / 2] |= (byte)((Cells[i] & 0xF) << (i % 2 == 0 ? 4 : 0));
        return Convert.ToBase64String(raw).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    /// <summary>Strict decoder: anything that is not exactly a design of the expected size is refused.</summary>
    public static bool TryDecode(string? code, int moldCount, int width, int height, out CraftDesign design)
    {
        design = Blank(0, width, height);
        if (string.IsNullOrEmpty(code) || code.Length > 4096)
            return false;

        byte[] raw;
        try
        {
            string padded = code.Replace('-', '+').Replace('_', '/');
            raw = Convert.FromBase64String(padded + new string('=', (4 - padded.Length % 4) % 4));
        }
        catch (FormatException)
        {
            return false;
        }

        int cells = width * height;
        if (raw.Length != HeaderBytes + PaletteBytes + (cells + 1) / 2 || raw[0] != Version || (raw[1] & MoldMask) >= moldCount || raw[2] != width || raw[3] != height)
            return false;

        design.Mold = raw[1] & MoldMask;
        design.Quality = (raw[1] & MasterBit) != 0 ? MasterQuality : (raw[1] & GoldBit) != 0 ? GoldQuality : (raw[1] & SilverBit) != 0 ? SilverQuality : 0;
        for (int i = 1; i < DyeCount; i++)
            design.Dyes[i] = new Color(raw[HeaderBytes + (i - 1) * 3], raw[HeaderBytes + (i - 1) * 3 + 1], raw[HeaderBytes + (i - 1) * 3 + 2]);
        for (int i = 0; i < cells; i++)
            design.Cells[i] = (byte)(raw[HeaderBytes + PaletteBytes + i / 2] >> (i % 2 == 0 ? 4 : 0) & 0xF);
        return true;
    }

    /// <summary>Short fingerprint of a design code. It is the part of the item id that tells designs apart.</summary>
    public static string Fingerprint(string code)
    {
        byte[] hash = SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(code));
        return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }
}

/// <summary>What the design book keeps for each piece: the design and who made it. Names are cleaned before they are stored or shown.</summary>
public sealed class CraftRecord
{
    public string Code { get; set; } = string.Empty;
    public string Maker { get; set; } = string.Empty;
    public string Farm { get; set; } = string.Empty;

    public static string Clean(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        System.Text.StringBuilder clean = new();
        foreach (char c in name.Trim())
        {
            if (clean.Length >= 20)
                break;
            if (char.IsLetterOrDigit(c) || c == ' ' || c == '\'' || c == '-')
                clean.Append(c);
        }

        return clean.ToString().Trim();
    }
}
