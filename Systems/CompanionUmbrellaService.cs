namespace ValleyBuddies.Systems;

using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using ValleyBuddies.Execution;
using ValleyBuddies.Utilities;

/// <summary>
/// v6.4.0 Visible Pixel-Art Rain Umbrellas for active companions and outdoor spouses.
/// Zero Harmony patches, 100% save-safe, procedural in-memory Texture2D with clean Dispose on title return.
/// </summary>
public sealed class CompanionUmbrellaService
{
    public static CompanionUmbrellaService Instance { get; } = new();

    public enum UmbrellaPreviewMode
    {
        Auto,
        ForceOn,
        ForceOff
    }

    private Texture2D? _canopyTexture;
    private Texture2D? _frameTexture;

    public UmbrellaPreviewMode PreviewMode { get; private set; } = UmbrellaPreviewMode.Auto;
    public bool ForcePreviewMode => PreviewMode == UmbrellaPreviewMode.ForceOn;

    private CompanionUmbrellaService() { }

    public void SetPreviewMode(UmbrellaPreviewMode mode)
    {
        PreviewMode = mode;
    }

    public void Reset()
    {
        PreviewMode = UmbrellaPreviewMode.Auto;
        DisposeTextures();
    }

    public void DisposeTextures()
    {
        try
        {
            if (_canopyTexture != null && !_canopyTexture.IsDisposed)
                _canopyTexture.Dispose();
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        _canopyTexture = null;

        try
        {
            if (_frameTexture != null && !_frameTexture.IsDisposed)
                _frameTexture.Dispose();
        }
        catch (System.Exception vbQuiet) { ValleyBuddies.Utilities.Quiet.Note(vbQuiet); }
        _frameTexture = null;
    }

    /// <summary>
    /// Draws pixel-art umbrellas over eligible companions and outdoor spouses during RenderSteps.World_Sorted.
    /// </summary>
    public void DrawUmbrellas(SpriteBatch b, GameLocation? loc)
    {
        if (b == null || loc == null || !Context.IsWorldReady)
            return;

        if (PreviewMode == UmbrellaPreviewMode.ForceOff)
            return;

        var cfg = ModEntry.Config;
        if (cfg == null || !cfg.EnableMod)
            return;

        if (!ForcePreviewMode)
        {
            if (!cfg.EnableCompanionUmbrellas)
                return;
            if (!LocationClimateHelper.IsRainingEffectively(loc))
                return;
        }

        if (!loc.IsOutdoors || NpcActionExecutor.IsCaveOrMineLocation(loc))
            return;

        if (loc.characters == null || loc.characters.Count == 0)
            return;

        EnsureTextures(Game1.graphics.GraphicsDevice);
        if (_canopyTexture == null || _frameTexture == null)
            return;

        const float scale = 3.5f;
        const float originX = 10f;
        const float originY = 18f;

        for (int i = 0; i < loc.characters.Count; i++)
        {
            NPC? npc = loc.characters[i];
            if (npc == null || !npc.IsVillager)
                continue;
            if (npc.isSleeping.Value || npc.swimming.Value || npc.IsInvisible || npc.EventActor)
                continue;

            bool eligible = NpcActionExecutor.Instance.IsManagedCompanion(npc.Name)
                || IsSpouseOrRoommateOfAnyFarmer(npc);
            if (!eligible)
                continue;

            // Anchor just above NPC head with gentle walking bob
            float bobY = npc.isMoving()
                ? (float)Math.Sin((ModEntry.CurrentTick + (ulong)(i * 7)) * 0.25) * 2.5f
                : 0f;

            float sideOffsetX = npc.FacingDirection switch
            {
                1 => 6f,   // Right
                3 => -6f,  // Left
                _ => 2f
            };

            Vector2 worldPos = new Vector2(
                npc.Position.X + 32f + sideOffsetX,
                npc.Position.Y - 46f + bobY);

            Vector2 screenPos = Game1.GlobalToLocal(Game1.viewport, worldPos);

            // Depth slightly above the NPC's own layerDepth so it covers their head cleanly while sorting behind foreground roofs
            float layerDepth = Math.Clamp((npc.StandingPixel.Y + 26f) / 10000f, 0.002f, 0.998f);
            float frameDepth = Math.Min(0.999f, layerDepth + 0.0001f);

            Color canopyTint = GetUmbrellaColor(npc);

            b.Draw(
                _canopyTexture,
                screenPos,
                null,
                canopyTint,
                0f,
                new Vector2(originX, originY),
                scale,
                SpriteEffects.None,
                layerDepth);

            b.Draw(
                _frameTexture,
                screenPos,
                null,
                Color.White,
                0f,
                new Vector2(originX, originY),
                scale,
                SpriteEffects.None,
                frameDepth);
        }
    }

    private static bool IsSpouseOrRoommateOfAnyFarmer(NPC npc)
    {
        var farmers = Game1.getAllFarmers();
        if (farmers == null) return false;
        foreach (var f in farmers)
        {
            if (f == null) continue;
            if (!string.IsNullOrWhiteSpace(f.spouse)
                && f.isMarriedOrRoommates()
                && string.Equals(f.spouse, npc.Name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (f.friendshipData.TryGetValue(npc.Name, out var fd) && fd != null && (fd.IsMarried() || fd.IsRoommate()))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Resolves character-specific or personality-archetype umbrella tint color.
    /// </summary>
    public static Color GetUmbrellaColor(NPC npc)
    {
        string name = (npc?.Name ?? string.Empty).Trim();
        if (name.Equals("Abigail", StringComparison.OrdinalIgnoreCase))
            return new Color(152, 86, 218); // Purple
        if (name.Equals("Sebastian", StringComparison.OrdinalIgnoreCase) || name.Equals("Krobus", StringComparison.OrdinalIgnoreCase))
            return new Color(68, 72, 86); // Dark charcoal
        if (name.Equals("Penny", StringComparison.OrdinalIgnoreCase) || name.Equals("Haley", StringComparison.OrdinalIgnoreCase))
            return new Color(242, 196, 74); // Warm gold
        if (name.Equals("Leah", StringComparison.OrdinalIgnoreCase) || name.Equals("Linus", StringComparison.OrdinalIgnoreCase))
            return new Color(68, 142, 78); // Forest green
        if (name.Equals("Elliott", StringComparison.OrdinalIgnoreCase) || name.Equals("Willy", StringComparison.OrdinalIgnoreCase))
            return new Color(54, 96, 166); // Navy blue
        if (name.Equals("Emily", StringComparison.OrdinalIgnoreCase))
            return new Color(52, 198, 190); // Turquoise
        if (name.Equals("Maru", StringComparison.OrdinalIgnoreCase) || name.Equals("Harvey", StringComparison.OrdinalIgnoreCase))
            return new Color(172, 54, 74); // Maroon / Garnet
        if (name.Equals("Sophia", StringComparison.OrdinalIgnoreCase))
            return new Color(244, 166, 200); // Pastel pink

        string arch = npc != null ? NpcPersonalityDialogueService.GetPersonalityArchetype(npc) : "general";
        return arch switch
        {
            "adventurous" => new Color(204, 84, 66),
            "technical" => new Color(82, 128, 178),
            "poetic" => new Color(130, 114, 196),
            "cozy" => new Color(218, 138, 88),
            "social" => new Color(236, 122, 136),
            _ => new Color(84, 158, 144)
        };
    }

    private void EnsureTextures(GraphicsDevice device)
    {
        if (_canopyTexture != null && !_canopyTexture.IsDisposed
            && _frameTexture != null && !_frameTexture.IsDisposed)
        {
            return;
        }

        DisposeTextures();

        const int w = 20;
        const int h = 20;
        Color[] canopyPixels = new Color[w * h];
        Color[] framePixels = new Color[w * h];

        // Pixel-art 20x20 umbrella blueprint:
        // '#' = dark outline, 'T' = top tip/ferrule, 'H' = bright canopy highlight,
        // 'C' = mid canopy fill, 'S' = darker canopy rib/scallop shade, 'W' = wooden shaft/handle
        string[] art =
        {
            ".........TT.........",
            ".......##CC##.......",
            ".....##HHCCSS##.....",
            "....#HHHCCCCSSS#....",
            "...#HH#CCCCCC#SS#...",
            "..#HHH#CCCCCC#SSS#..",
            ".#HHHH#CCCCCC#SSSS#.",
            ".#CCCC#CCCCCC#CCCC#.",
            ".#SSSS#SSSSSS#SSSS#.",
            "..####..####..####..",
            ".........WW.........",
            ".........WW.........",
            ".........WW.........",
            ".........WW.........",
            ".........WW.........",
            ".........WW.........",
            ".........WW.........",
            "........WWW.........",
            ".......WW...........",
            "....................",
        };

        Color outlineCol = new Color(36, 28, 34, 240);
        Color tipCol = new Color(210, 196, 164, 255);
        Color woodCol = new Color(138, 86, 48, 255);
        Color woodDark = new Color(92, 54, 28, 255);

        Color canopyHighlight = new Color(255, 255, 255, 250);
        Color canopyMid = new Color(224, 224, 224, 250);
        Color canopyShade = new Color(180, 180, 188, 250);

        for (int y = 0; y < h; y++)
        {
            string row = art[y];
            for (int x = 0; x < w; x++)
            {
                int idx = y * w + x;
                char ch = row[x];
                switch (ch)
                {
                    case 'H':
                        canopyPixels[idx] = canopyHighlight;
                        break;
                    case 'C':
                        canopyPixels[idx] = canopyMid;
                        break;
                    case 'S':
                        canopyPixels[idx] = canopyShade;
                        break;
                    case '#':
                        framePixels[idx] = outlineCol;
                        break;
                    case 'T':
                        framePixels[idx] = tipCol;
                        break;
                    case 'W':
                        framePixels[idx] = (x % 2 == 0) ? woodDark : woodCol;
                        break;
                }
            }
        }

        _canopyTexture = new Texture2D(device, w, h);
        _canopyTexture.SetData(canopyPixels);

        _frameTexture = new Texture2D(device, w, h);
        _frameTexture.SetData(framePixels);
    }
}
