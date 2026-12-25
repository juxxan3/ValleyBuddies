using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;
using ValleyBuddies.Utilities;

namespace ValleyBuddies.Systems.Keepsakes;

/// <summary>
/// The photo album: one photo at a time, big, with who is in it, where and when it was taken and by whom.
/// From here another frame of a photo can be made, and the player's own photos can be thrown away (asking twice).
/// Mouse, keyboard and gamepad (arrows and buttons are snappy components); the layout follows the window.
/// </summary>
public sealed class PhotoAlbumMenu : IClickableMenu
{
    private const int Pad = 40, TitleTall = 76, CaptionTall = 92, ButtonTall = 60, FirstId = 7450;

    private List<PhotoStudio.Photo> _photos;
    private int _index, _scale = 4;
    private bool _sure;
    private string _note = string.Empty;
    private double _noteMs, _turnMs;
    private ClickableTextureComponent _back = null!, _forward = null!;
    private ClickableComponent _copy = null!, _discard = null!;

    public PhotoAlbumMenu(int slot)
        : base(0, 0, 100, 100, showUpperRightCloseButton: true)
    {
        _photos = PhotoStudio.All();
        _index = Math.Max(0, _photos.FindIndex(photo => photo.Slot == slot));
        if (slot == 0)
            _index = Math.Max(0, _photos.Count - 1);
        Layout();
        if (Game1.options.SnappyMenus)
        {
            populateClickableComponentList();
            snapToDefaultClickableComponent();
        }
    }

    private PhotoStudio.Photo? Shown => _index >= 0 && _index < _photos.Count ? _photos[_index] : null;

    private bool Mine => Shown != null && Shown.OwnerId == Game1.player.UniqueMultiplayerID;

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) => Layout();

    private void Layout()
    {
        _scale = 4;
        while (_scale > 2 && (PhotoStudio.WideWidth * _scale + Pad * 2 + 160 > Game1.uiViewport.Width
            || PhotoStudio.WideHeight * _scale + Pad * 2 + TitleTall + CaptionTall + ButtonTall > Game1.uiViewport.Height))
            _scale--;
        width = PhotoStudio.WideWidth * _scale + Pad * 2 + 144;
        height = PhotoStudio.WideHeight * _scale + Pad * 2 + TitleTall + CaptionTall + ButtonTall;
        xPositionOnScreen = (Game1.uiViewport.Width - width) / 2;
        yPositionOnScreen = (Game1.uiViewport.Height - height) / 2;
        initializeUpperRightCloseButton();

        Rectangle photo = PhotoBounds();
        int midY = photo.Center.Y - 22;
        _back = new ClickableTextureComponent(new Rectangle(photo.X - 60, midY, 48, 44), Game1.mouseCursors, new Rectangle(352, 495, 12, 11), 4f)
        {
            myID = FirstId, rightNeighborID = FirstId + 1, downNeighborID = FirstId + 2,
        };
        _forward = new ClickableTextureComponent(new Rectangle(photo.Right + 12, midY, 48, 44), Game1.mouseCursors, new Rectangle(365, 495, 12, 11), 4f)
        {
            myID = FirstId + 1, leftNeighborID = FirstId, downNeighborID = FirstId + 3,
        };
        int buttonWide = (photo.Width - 24) / 2, buttonY = yPositionOnScreen + height - Pad - ButtonTall + 4;
        _copy = new ClickableComponent(new Rectangle(photo.X, buttonY, buttonWide, ButtonTall - 8), "copy")
        {
            myID = FirstId + 2, rightNeighborID = FirstId + 3, upNeighborID = FirstId,
        };
        _discard = new ClickableComponent(new Rectangle(photo.Right - buttonWide, buttonY, buttonWide, ButtonTall - 8), "discard")
        {
            myID = FirstId + 3, leftNeighborID = FirstId + 2, upNeighborID = FirstId + 1,
        };
        allClickableComponents = null;
    }

    private Rectangle PhotoBounds()
    {
        int wide = PhotoStudio.WideWidth * _scale, tall = PhotoStudio.WideHeight * _scale;
        return new Rectangle(xPositionOnScreen + (width - wide) / 2, yPositionOnScreen + Pad + TitleTall, wide, tall);
    }

    public override void snapToDefaultClickableComponent()
    {
        currentlySnappedComponent = _forward;
        snapCursorToCurrentSnappedComponent();
    }

    public override void populateClickableComponentList()
    {
        allClickableComponents = new List<ClickableComponent> { _back, _forward, _copy, _discard };
        if (upperRightCloseButton != null)
            allClickableComponents.Add(upperRightCloseButton);
    }

    public override void update(GameTime time)
    {
        base.update(time);
        double ms = time.ElapsedGameTime.TotalMilliseconds;
        _turnMs = Math.Max(0, _turnMs - ms);
        _noteMs = Math.Max(0, _noteMs - ms);
    }

    private void Turn(int by)
    {
        if (_photos.Count < 2)
            return;
        _index = (_index + by + _photos.Count) % _photos.Count;
        _sure = false;
        _turnMs = 180;
        Game1.playSound("shwip");
    }

    private void Say(string text)
    {
        _note = text;
        _noteMs = 2600;
    }

    public override void receiveKeyPress(Keys key)
    {
        if (!Game1.options.SnappyMenus)
        {
            if (Game1.options.doesInputListContain(Game1.options.moveLeftButton, key))
            {
                Turn(-1);
                return;
            }

            if (Game1.options.doesInputListContain(Game1.options.moveRightButton, key))
            {
                Turn(1);
                return;
            }
        }

        base.receiveKeyPress(key);
    }

    public override void receiveGamePadButton(Buttons button)
    {
        if (button == Buttons.LeftShoulder || button == Buttons.LeftTrigger)
            Turn(-1);
        else if (button == Buttons.RightShoulder || button == Buttons.RightTrigger)
            Turn(1);
        else
            base.receiveGamePadButton(button);
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        base.receiveLeftClick(x, y, playSound);
        PhotoStudio.Photo? photo = Shown;
        if (_back.containsPoint(x, y))
        {
            Turn(-1);
        }
        else if (_forward.containsPoint(x, y))
        {
            Turn(1);
        }
        else if (photo != null && _copy.containsPoint(x, y))
        {
            _sure = false;
            if (Game1.player.Money < PhotoStudio.CopyPrice)
            {
                Game1.playSound("cancel");
                Say(I18n.Get("keepsake.photo.album.no_money"));
            }
            else if (PhotoStudio.FrameCopy(Game1.player, photo.Slot))
            {
                Game1.playSound("purchase");
                Say(I18n.Get("keepsake.photo.album.framed"));
            }
            else
            {
                Game1.playSound("cancel");
                Say(I18n.Get("keepsake.photo.album.no_room"));
            }
        }
        else if (photo != null && Mine && _discard.containsPoint(x, y))
        {
            if (!_sure)
            {
                _sure = true;
                Game1.playSound("smallSelect");
                return;
            }

            _sure = false;
            PhotoStudio.Discard(Game1.player, photo.Slot);
            Game1.playSound("trashcan");
            _photos = PhotoStudio.All();
            if (_photos.Count == 0)
            {
                exitThisMenu();
                return;
            }

            _index = Math.Min(_index, _photos.Count - 1);
        }
        else
        {
            _sure = false;
        }
    }

    public override void draw(SpriteBatch b)
    {
        b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * .55f);
        drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), xPositionOnScreen, yPositionOnScreen, width, height, Color.White);
        int cx = xPositionOnScreen + width / 2;
        SpriteText.drawStringHorizontallyCenteredAt(b, I18n.Get("keepsake.photo.album.title"), cx, yPositionOnScreen + Pad - 10);

        Rectangle at = PhotoBounds();
        PhotoStudio.Photo? photo = Shown;
        // The page: a paper mat with a soft shadow, and the photo on it
        b.Draw(Game1.staminaRect, new Rectangle(at.X - 6, at.Y - 2, at.Width + 16, at.Height + 14), Color.Black * .18f);
        b.Draw(Game1.staminaRect, new Rectangle(at.X - 10, at.Y - 10, at.Width + 20, at.Height + 20), new Color(244, 236, 214));
        b.Draw(Game1.staminaRect, new Rectangle(at.X - 2, at.Y - 2, at.Width + 4, at.Height + 4), new Color(70, 48, 36));
        Texture2D? picture = photo != null ? PhotoStudio.WideOf(photo.Slot) : null;
        if (picture != null && !picture.IsDisposed)
        {
            float fade = 1f - (float)(_turnMs / 180.0) * .6f;
            b.Draw(picture, at, null, Color.White * fade, 0f, Vector2.Zero, SpriteEffects.None, .86f);
        }
        else
        {
            b.Draw(Game1.staminaRect, at, new Color(214, 204, 180));
        }

        if (photo != null)
        {
            string names = string.Join(", ", photo.People.Select(name => Game1.getCharacterFromName(name, mustBeVillager: false)?.displayName ?? name));
            string place = Game1.getLocationFromName(photo.Place)?.DisplayName ?? photo.Place;
            var date = new WorldDate { TotalDays = photo.Day };
            string when = Utility.getDateStringFor(date.DayOfMonth, date.SeasonIndex, date.Year);
            string first = names.Length > 0 ? I18n.Get("keepsake.photo.album.with", new { names, place }) : place;
            string second = I18n.Get("keepsake.photo.album.by", new { date = when, name = photo.OwnerName });
            DrawCentered(b, first, cx, at.Bottom + 22, at.Width + 100, Game1.textColor);
            DrawCentered(b, second, cx, at.Bottom + 54, at.Width + 100, Game1.textColor * .75f);
            string count = $"{_index + 1} / {_photos.Count}";
            Utility.drawTextWithShadow(b, count, Game1.smallFont, new Vector2(xPositionOnScreen + width - Pad - Game1.smallFont.MeasureString(count).X, yPositionOnScreen + Pad + 14), Game1.textColor * .8f);
        }

        if (_photos.Count > 1)
        {
            _back.draw(b);
            _forward.draw(b);
        }

        DrawButton(b, _copy, I18n.Get("keepsake.photo.album.copy", new { price = PhotoStudio.CopyPrice }), photo != null);
        DrawButton(b, _discard, I18n.Get(_sure ? "keepsake.photo.album.sure" : "keepsake.photo.album.discard"), Mine, _sure);
        if (_noteMs > 0)
            DrawCentered(b, _note, cx, _copy.bounds.Y - 30, at.Width + 100, new Color(120, 60, 30) * (float)Math.Min(1.0, _noteMs / 400.0));

        base.draw(b);
        drawMouse(b);
    }

    private static void DrawCentered(SpriteBatch b, string text, int cx, int y, int room, Color color)
    {
        Vector2 size = Game1.smallFont.MeasureString(text);
        float scale = Math.Min(1f, room / Math.Max(1f, size.X));
        Utility.drawTextWithShadow(b, text, Game1.smallFont, new Vector2(cx - size.X * scale / 2f, y), color, scale);
    }

    private static void DrawButton(SpriteBatch b, ClickableComponent button, string text, bool enabled, bool warm = false)
    {
        Rectangle at = button.bounds;
        bool over = enabled && at.Contains(Game1.getMouseX(ui_scale: true), Game1.getMouseY(ui_scale: true));
        Color tint = !enabled ? Color.Gray * .6f : warm ? new Color(255, 196, 170) : over ? Color.Wheat : Color.White;
        drawTextureBox(b, Game1.mouseCursors, new Rectangle(432, 439, 9, 9), at.X, at.Y, at.Width, at.Height, tint, 4f, drawShadow: false);
        Vector2 size = Game1.smallFont.MeasureString(text);
        float scale = Math.Min(1f, (at.Width - 28) / Math.Max(1f, size.X));
        Utility.drawTextWithShadow(b, text, Game1.smallFont, new Vector2(at.Center.X - size.X * scale / 2f, at.Center.Y - size.Y * scale / 2f + 2), Game1.textColor * (enabled ? 1f : .5f), scale);
    }
}
