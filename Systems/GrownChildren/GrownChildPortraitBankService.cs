using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Text.Json;
using StardewModdingAPI;
using StardewValley;

namespace ValleyBuddies.Systems.GrownChildren;

/// <summary>
/// Manages the curated 128x192 portrait bank (assets/grown_children/portraits_manifest.json),
/// auto-discovered community PNGs (assets/grown_children/custom_portraits/*.png),
/// safe 64x64 -> 128x192 CPU expansion, CPU sprite-bust fallback, and trait-based ranking.
/// </summary>
public sealed class GrownChildPortraitBankService
{
    public static GrownChildPortraitBankService Instance { get; } = new();

    public const int PortraitSheetWidth = 128;
    public const int PortraitSheetHeight = 192;
    public const int PortraitCellSize = 64;
    private const long MaxPortraitFileBytes = 16L * 1024L * 1024L;
    private const int MinPortraitDimension = 16;
    private const int MaxPortraitDimension = 2048;
    private static readonly byte[] PngMagicHeader = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    private string _modDir = string.Empty;
    private readonly List<ChildPortraitEntry> _curatedEntries = new();
    private readonly List<ChildPortraitEntry> _customEntries = new();
    private readonly Dictionary<string, ChildPortraitEntry> _entriesById = new(StringComparer.OrdinalIgnoreCase);

    private GrownChildPortraitBankService() { }

    public int CuratedCount => _curatedEntries.Count;
    public int CustomCount => _customEntries.Count;

    public IReadOnlyList<ChildPortraitEntry> GetAllEntries()
    {
        var all = new List<ChildPortraitEntry>(_curatedEntries.Count + _customEntries.Count);
        all.AddRange(_curatedEntries);
        all.AddRange(_customEntries);
        return all;
    }

    public void Initialize(string modDirectoryPath)
    {
        _modDir = modDirectoryPath ?? string.Empty;
        ReloadCatalog();
    }

    public void ReloadCatalog()
    {
        _curatedEntries.Clear();
        _customEntries.Clear();
        _entriesById.Clear();

        if (string.IsNullOrWhiteSpace(_modDir))
            return;

        string root = Path.Combine(_modDir, "assets", "grown_children");
        string manifestPath = Path.Combine(root, "portraits_manifest.json");
        string portraitsDir = Path.Combine(root, "portraits");
        string customDir = Path.Combine(root, "custom_portraits");

        // 1. Load curated manifest entries (only those whose PNG exists on disk)
        if (File.Exists(manifestPath))
        {
            try
            {
                string raw = File.ReadAllText(manifestPath);
                var parsed = JsonSerializer.Deserialize<List<ChildPortraitEntry>>(raw, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });
                if (parsed != null)
                {
                    foreach (var entry in parsed)
                    {
                        if (entry == null || string.IsNullOrWhiteSpace(entry.Id) || string.IsNullOrWhiteSpace(entry.File))
                            continue;

                        string filePath = Path.Combine(portraitsDir, entry.File);
                        if (!IsPathStrictlyInsideDirectory(portraitsDir, filePath) || !IsValidPngFile(filePath))
                            continue;

                        entry.IsCustomUserFile = false;
                        _curatedEntries.Add(entry);
                        _entriesById[entry.Id] = entry;
                    }
                }
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildPortraits] Error reading portraits_manifest.json: {ex.Message}", LogLevel.Warn);
            }
        }

        // 2. Auto-discover community PNGs in custom_portraits/*.png (no JSON editing required)
        if (Directory.Exists(customDir))
        {
            try
            {
                foreach (string pngPath in Directory.GetFiles(customDir, "*.png", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    if (!IsPathStrictlyInsideDirectory(customDir, pngPath) || !IsValidPngFile(pngPath))
                        continue;

                    string fileName = Path.GetFileName(pngPath);
                    string nameNoExt = Path.GetFileNameWithoutExtension(pngPath);
                    if (string.IsNullOrWhiteSpace(nameNoExt))
                        continue;
                    string id = $"custom:{nameNoExt}";
                    var customEntry = new ChildPortraitEntry
                    {
                        Id = id,
                        File = fileName,
                        Gender = "Neutral",
                        SkinTone = "Medium",
                        HairColor = "Brown",
                        HairLength = "Medium",
                        Vibe = "Cozy",
                        HasGlasses = false,
                        IsCustomUserFile = true
                    };
                    _customEntries.Add(customEntry);
                    _entriesById[id] = customEntry;
                }
            }
            catch (Exception ex)
            {
                ModEntry.ModMonitor?.Log($"[GrownChildPortraits] Error scanning custom_portraits/: {ex.Message}", LogLevel.Warn);
            }
        }
    }

    public bool TryGetEntry(string? portraitId, out ChildPortraitEntry? entry)
    {
        entry = null;
        if (string.IsNullOrWhiteSpace(portraitId))
            return false;
        return _entriesById.TryGetValue(portraitId, out entry);
    }

    /// <summary>
    /// Loads the selected portrait (curated or community custom), safely expands 64x64 single-frame PNGs
    /// into a full 128x192 6-cell portrait sheet in CPU, or builds a crisp 4x sprite-bust fallback so Portrait is NEVER null.
    /// </summary>
    public Texture2D LoadOrFallbackPortrait(GrownChildProfile profile)
    {
        var appearance = profile?.Appearance ?? new GrownChildAppearance();
        string? portraitId = appearance.PortraitId;

        if (!string.IsNullOrWhiteSpace(portraitId) && _entriesById.TryGetValue(portraitId, out var entry))
        {
            string folder = entry.IsCustomUserFile ? "custom_portraits" : "portraits";
            string baseDir = Path.Combine(_modDir, "assets", "grown_children", folder);
            string fullPath = Path.Combine(baseDir, entry.File);
            if (IsPathStrictlyInsideDirectory(baseDir, fullPath) && IsValidPngFile(fullPath))
            {
                try
                {
                    using var stream = File.OpenRead(fullPath);
                    using var loaded = Texture2D.FromStream(Game1.graphics.GraphicsDevice, stream);
                    if (loaded.Width < MinPortraitDimension || loaded.Height < MinPortraitDimension
                        || loaded.Width > MaxPortraitDimension || loaded.Height > MaxPortraitDimension)
                    {
                        ModEntry.ModMonitor?.Log($"[GrownChildPortraits] Skipping '{entry.File}' due to invalid dimensions {loaded.Width}x{loaded.Height}.", LogLevel.Warn);
                    }
                    else
                    {
                        return NormalizePortraitTo128x192(loaded, profile?.ChildNpcId ?? entry.Id);
                    }
                }
                catch (Exception ex)
                {
                    ModEntry.ModMonitor?.Log($"[GrownChildPortraits] Failed loading '{entry.File}': {ex.Message}", LogLevel.Warn);
                }
            }
        }

        // Clean nearest-neighbor 4x bust fallback from the CPU-baked 64x128 sprite
        return BuildSpriteBustFallbackPortrait(appearance, profile?.ChildNpcId ?? "Fallback");
    }

    /// <summary>
    /// Ranks all curated + custom portraits for the editor's optional "Suggest similar" button.
    /// </summary>
    public List<ChildPortraitEntry> RankPortraitsForAppearance(GrownChildAppearance appearance, string? personalityVibe = null)
    {
        appearance ??= new GrownChildAppearance();
        string desiredGender = !string.IsNullOrWhiteSpace(appearance.Pronouns)
            ? appearance.Pronouns
            : (appearance.IsMale ? "Male" : "Female");
        string estimatedSkinTone = EstimateSkinToneBucket(appearance.SkinIndex);
        string estimatedHairColor = EstimateHairColorBucket(GrownChildAppearance.ParseHexColor(appearance.HairColorHex, new Color(90, 56, 37)));
        bool hasGlasses = IsGlassesAccessory(appearance.AccessoryIndex);

        var scored = new List<(ChildPortraitEntry Entry, int Score)>();
        foreach (var entry in GetAllEntries())
        {
            int score = 0;

            if (string.Equals(entry.Gender, desiredGender, StringComparison.OrdinalIgnoreCase))
                score += 40;
            else if (string.Equals(entry.Gender, "Neutral", StringComparison.OrdinalIgnoreCase))
                score += 20;

            if (string.Equals(entry.SkinTone, estimatedSkinTone, StringComparison.OrdinalIgnoreCase))
                score += 30;
            else if (AreAdjacentSkinTones(entry.SkinTone, estimatedSkinTone))
                score += 15;

            if (string.Equals(entry.HairColor, estimatedHairColor, StringComparison.OrdinalIgnoreCase))
                score += 20;

            if (entry.HasGlasses == hasGlasses)
                score += 10;

            if (!string.IsNullOrWhiteSpace(personalityVibe)
                && string.Equals(entry.Vibe, personalityVibe, StringComparison.OrdinalIgnoreCase))
                score += 10;

            scored.Add((entry, score));
        }

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Entry.IsCustomUserFile ? 1 : 0)
            .ThenBy(x => x.Entry.Id, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Entry)
            .ToList();
    }

    private static Texture2D NormalizePortraitTo128x192(Texture2D source, string debugName)
    {
        // Premultiply loaded FromStream PNG (Texture2D.FromStream yields non-premultiplied RGBA)
        Color[] srcPixels = new Color[source.Width * source.Height];
        source.GetData(srcPixels);
        for (int i = 0; i < srcPixels.Length; i++)
        {
            Color c = srcPixels[i];
            if (c.A < 255)
            {
                srcPixels[i] = new Color(
                    (byte)((c.R * c.A) / 255),
                    (byte)((c.G * c.A) / 255),
                    (byte)((c.B * c.A) / 255),
                    c.A);
            }
        }

        // Standard 128x192 (or taller 2-column sheet like 128x256): return premultiplied copy directly
        if (source.Width == PortraitSheetWidth && source.Height >= PortraitSheetHeight)
        {
            var exact = new Texture2D(Game1.graphics.GraphicsDevice, source.Width, source.Height)
            {
                Name = $"VB_ChildPortrait_{debugName}"
            };
            exact.SetData(srcPixels);
            return exact;
        }

        Color[] dst = new Color[PortraitSheetWidth * PortraitSheetHeight];

        // Multi-cell 64x64 sheets (e.g., 128x128 [4 expressions], 128x64 [2], 64x128 [2], 192x192):
        // preserve all existing expressions in row-major order and pad only missing cells with cell 0.
        bool isMultiCellSheet =
            source.Width % PortraitCellSize == 0
            && source.Height % PortraitCellSize == 0
            && source.Width <= 256
            && source.Height <= 256
            && !(source.Width == 256 && source.Height == 256) // 256x256 is typically a single HD portrait
            && (source.Width / PortraitCellSize) * (source.Height / PortraitCellSize) >= 2;

        if (isMultiCellSheet)
        {
            int srcCols = source.Width / PortraitCellSize;
            int srcRows = source.Height / PortraitCellSize;
            int srcCount = srcCols * srcRows;

            for (int cell = 0; cell < 6; cell++)
            {
                int srcCell = cell < srcCount ? cell : 0;
                int sx0 = (srcCell % srcCols) * PortraitCellSize;
                int sy0 = (srcCell / srcCols) * PortraitCellSize;
                int dx0 = (cell % 2) * PortraitCellSize;
                int dy0 = (cell / 2) * PortraitCellSize;

                for (int y = 0; y < PortraitCellSize; y++)
                {
                    int sRow = (sy0 + y) * source.Width + sx0;
                    int dRow = (dy0 + y) * PortraitSheetWidth + dx0;
                    for (int x = 0; x < PortraitCellSize; x++)
                    {
                        dst[dRow + x] = srcPixels[sRow + x];
                    }
                }
            }
        }
        else
        {
            // Single-frame portrait (64x64, smaller, or HD 256x256/512x512): scale/fit cleanly into 64x64 and tile into 6 cells
            Color[] single64 = new Color[PortraitCellSize * PortraitCellSize];
            if (source.Width <= PortraitCellSize && source.Height <= PortraitCellSize)
            {
                int padX = (PortraitCellSize - source.Width) / 2;
                int padY = (PortraitCellSize - source.Height) / 2;
                for (int y = 0; y < source.Height; y++)
                {
                    int sRow = y * source.Width;
                    int dRow = (padY + y) * PortraitCellSize + padX;
                    for (int x = 0; x < source.Width; x++)
                        single64[dRow + x] = srcPixels[sRow + x];
                }
            }
            else
            {
                for (int y = 0; y < PortraitCellSize; y++)
                {
                    int sy = Math.Clamp((y * source.Height) / PortraitCellSize, 0, source.Height - 1);
                    int sRow = sy * source.Width;
                    int dRow = y * PortraitCellSize;
                    for (int x = 0; x < PortraitCellSize; x++)
                    {
                        int sx = Math.Clamp((x * source.Width) / PortraitCellSize, 0, source.Width - 1);
                        single64[dRow + x] = srcPixels[sRow + sx];
                    }
                }
            }

            for (int cell = 0; cell < 6; cell++)
            {
                int dx0 = (cell % 2) * PortraitCellSize;
                int dy0 = (cell / 2) * PortraitCellSize;
                for (int y = 0; y < PortraitCellSize; y++)
                {
                    int sRow = y * PortraitCellSize;
                    int dRow = (dy0 + y) * PortraitSheetWidth + dx0;
                    for (int x = 0; x < PortraitCellSize; x++)
                        dst[dRow + x] = single64[sRow + x];
                }
            }
        }

        var expanded = new Texture2D(Game1.graphics.GraphicsDevice, PortraitSheetWidth, PortraitSheetHeight)
        {
            Name = $"VB_ChildPortrait_Expanded_{debugName}"
        };
        expanded.SetData(dst);
        return expanded;
    }

    private static Texture2D BuildSpriteBustFallbackPortrait(GrownChildAppearance appearance, string debugName)
    {
        Color[] spritePixels = GrownChildSpriteBaker.Instance.GetOrBakePixels(appearance);
        Color[] portrait = new Color[PortraitSheetWidth * PortraitSheetHeight];

        // Frame 0 (Down facing, top-left 16x32 of 64x128 sheet), sample top 16x16 bust scaled 4x -> 64x64
        Color bg = new Color(242, 224, 194, 255);
        Color border = new Color(188, 146, 98, 255);

        for (int cell = 0; cell < 6; cell++)
        {
            int cellX = (cell % 2) * PortraitCellSize;
            int cellY = (cell / 2) * PortraitCellSize;

            // Cozy parchment backing
            for (int py = 0; py < PortraitCellSize; py++)
            {
                int rowOff = (cellY + py) * PortraitSheetWidth + cellX;
                bool isEdge = py == 0 || py == PortraitCellSize - 1;
                for (int px = 0; px < PortraitCellSize; px++)
                {
                    portrait[rowOff + px] = (isEdge || px == 0 || px == PortraitCellSize - 1) ? border : bg;
                }
            }

            // 4x nearest-neighbor upscale of the 16x16 upper bust (rows 2..17 of Frame 0)
            for (int sy = 0; sy < 16; sy++)
            {
                int spriteY = Math.Clamp(sy + 2, 0, GrownChildSpriteBaker.FrameHeight - 1);
                for (int sx = 0; sx < 16; sx++)
                {
                    Color sp = spritePixels[spriteY * GrownChildSpriteBaker.SheetWidth + sx];
                    if (sp.A == 0) continue;

                    for (int dy = 0; dy < 4; dy++)
                    {
                        int outY = cellY + sy * 4 + dy;
                        int rowOff = outY * PortraitSheetWidth + cellX + sx * 4;
                        for (int dx = 0; dx < 4; dx++)
                        {
                            if (sp.A == 255)
                            {
                                portrait[rowOff + dx] = sp;
                            }
                            else
                            {
                                Color dp = portrait[rowOff + dx];
                                float sA = sp.A / 255f;
                                float inv = 1f - sA;
                                portrait[rowOff + dx] = new Color(
                                    (byte)Math.Clamp((int)MathF.Round(sp.R + dp.R * inv), 0, 255),
                                    (byte)Math.Clamp((int)MathF.Round(sp.G + dp.G * inv), 0, 255),
                                    (byte)Math.Clamp((int)MathF.Round(sp.B + dp.B * inv), 0, 255),
                                    (byte)255);
                            }
                        }
                    }
                }
            }
        }

        var tex = new Texture2D(Game1.graphics.GraphicsDevice, PortraitSheetWidth, PortraitSheetHeight)
        {
            Name = $"VB_ChildPortrait_Bust_{debugName}"
        };
        tex.SetData(portrait);
        return tex;
    }

    private static string EstimateSkinToneBucket(int skinIndex)
    {
        return skinIndex switch
        {
            <= 2 => "Light",
            <= 5 => "Warm",
            <= 9 => "Medium",
            <= 14 => "Tan",
            _ => "Deep"
        };
    }

    private static bool AreAdjacentSkinTones(string a, string b)
    {
        string[] order = { "Light", "Warm", "Medium", "Tan", "Deep" };
        int ia = Array.FindIndex(order, s => s.Equals(a, StringComparison.OrdinalIgnoreCase));
        int ib = Array.FindIndex(order, s => s.Equals(b, StringComparison.OrdinalIgnoreCase));
        return ia >= 0 && ib >= 0 && Math.Abs(ia - ib) == 1;
    }

    private static string EstimateHairColorBucket(Color c)
    {
        float r = c.R / 255f, g = c.G / 255f, b = c.B / 255f;
        float max = MathF.Max(r, MathF.Max(g, b));
        float min = MathF.Min(r, MathF.Min(g, b));
        float delta = max - min;

        if (max < 0.24f) return "Black";
        if (delta < 0.14f && max > 0.65f) return "Silver";

        float hue = 0f;
        if (delta > 0.001f)
        {
            if (max == r) hue = 60f * (((g - b) / delta) % 6f);
            else if (max == g) hue = 60f * (((b - r) / delta) + 2f);
            else hue = 60f * (((r - g) / delta) + 4f);
            if (hue < 0f) hue += 360f;
        }

        if (hue >= 70f && hue <= 345f && delta > 0.20f) return "Fantasy";
        if (hue <= 22f || hue >= 348f) return max > 0.45f ? "Red" : "Brown";
        if (hue > 22f && hue <= 55f) return max > 0.68f ? "Blonde" : "Brown";
        return "Brown";
    }

    private static bool IsPathStrictlyInsideDirectory(string baseDir, string candidatePath)
    {
        if (string.IsNullOrWhiteSpace(baseDir) || string.IsNullOrWhiteSpace(candidatePath))
            return false;

        try
        {
            string fullBase = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string fullCandidate = Path.GetFullPath(candidatePath);
            return fullCandidate.StartsWith(fullBase, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsValidPngFile(string fullPath)
    {
        try
        {
            var info = new FileInfo(fullPath);
            if (!info.Exists || info.Length < PngMagicHeader.Length || info.Length > MaxPortraitFileBytes)
                return false;

            Span<byte> header = stackalloc byte[8];
            using var fs = File.OpenRead(fullPath);
            if (fs.Read(header) < PngMagicHeader.Length)
                return false;

            for (int i = 0; i < PngMagicHeader.Length; i++)
            {
                if (header[i] != PngMagicHeader[i])
                    return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsGlassesAccessory(int accessoryIndex)
    {
        return accessoryIndex is 6 or 7 or 8 or 9 or 10 or 11 or 12;
    }
}
