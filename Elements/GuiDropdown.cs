using System;
using System.Collections.Generic;
using System.Numerics;
using Raylib_cs;

namespace RaylibGui;

/// <summary>
/// Selectable dropdown (combo box) widget whose popup list renders cleanly above windows and scissor bounds.
/// </summary>
public class GuiDropdown : GuiElement, IGuiPopupOverlay
{
    private readonly List<string> _items = new();
    private int _selectedIndex = -1;
    private int _hoveredIndex = -1;
    private float _scrollOffset;
    private bool _isOpen;

    public IReadOnlyList<string> Items => _items;
    public int SelectedIndex => _selectedIndex;
    public string SelectedItem => (_selectedIndex >= 0 && _selectedIndex < _items.Count) ? _items[_selectedIndex] : "";
    public string Placeholder { get; set; } = "Select...";
    public bool IsOpen => _isOpen;
    public int MaxVisibleItems { get; set; } = 6;
    public float ItemHeight { get; set; } = 30f;
    public Color HoverTextColor { get; set; } = Color.GOLD;
    public Action<GuiContext, int, string>? OnChanged { get; set; }
    public override bool CapturesPointer => base.CapturesPointer || _isOpen;

    /// <summary>Creates a dropdown selector with optional initial items and selection callback.</summary>
    public GuiDropdown(IEnumerable<string>? items = null, int selectedIndex = 0, Action<GuiContext, int, string>? onChanged = null)
    {
        OnChanged = onChanged;
        CanHover = true;
        Style.DrawBackground = true;
        Style.UseShaderPanel = true;
        Style.Padding = GuiEdges.Symmetric(4f, 10f);
        Style.TextAlign = GuiTextAlign.Left;
        Style.VerticalTextAlign = GuiVerticalAlign.Middle;
        if (items != null) SetItems(items, selectedIndex);
    }

    /// <summary>Replaces the list of selectable items and resets the selected index.</summary>
    public void SetItems(IEnumerable<string> items, int selectedIndex = 0)
    {
        _items.Clear();
        if (items != null)
        {
            foreach (string item in items)
                _items.Add(item ?? "");
        }
        _scrollOffset = 0f;
        _selectedIndex = _items.Count > 0 ? Math.Clamp(selectedIndex, 0, _items.Count - 1) : -1;
    }

    /// <summary>Selects an item by index and optionally invokes OnChanged.</summary>
    public void Select(int index, GuiContext? ctx = null, bool fireEvent = true)
    {
        if (index < 0 || index >= _items.Count) return;
        bool changed = _selectedIndex != index;
        _selectedIndex = index;
        if (changed && fireEvent && ctx != null)
            OnChanged?.Invoke(ctx, _selectedIndex, SelectedItem);
    }

    /// <summary>Selects the first item matching the given text (case-insensitive).</summary>
    public void SelectValue(string value, GuiContext? ctx = null, bool fireEvent = false)
    {
        for (int i = 0; i < _items.Count; i++)
        {
            if (string.Equals(_items[i], value, StringComparison.OrdinalIgnoreCase))
            {
                Select(i, ctx, fireEvent);
                return;
            }
        }
    }

    /// <summary>Opens this dropdown's popup overlay.</summary>
    public void Open(GuiContext ctx)
    {
        if (!IsEnabled || _items.Count == 0) return;
        if (ctx.ActivePopup != null && !ReferenceEquals(ctx.ActivePopup, this))
            ctx.ActivePopup.UpdateOverlay(ctx);

        _isOpen = true;
        _hoveredIndex = _selectedIndex;
        ctx.ActivePopup = this;
        float maxScroll = GetMaxScroll();
        if (_selectedIndex >= 0)
            _scrollOffset = Math.Clamp(_selectedIndex * ItemHeight - ItemHeight, 0f, maxScroll);
    }

    /// <summary>Closes this dropdown's popup overlay.</summary>
    public void Close(GuiContext? ctx = null)
    {
        _isOpen = false;
        _hoveredIndex = -1;
        if (ctx != null && ReferenceEquals(ctx.ActivePopup, this))
            ctx.ActivePopup = null;
    }

    /// <summary>Computes preferred dimensions based on the widest item label.</summary>
    public override Vector2 MeasureAutoSize(GuiContext ctx, Vector2 available)
    {
        int fontPx = ResolveFontSize(ctx, 12);
        int maxW = ctx.Fonts.MeasureText(Placeholder, fontPx);
        for (int i = 0; i < _items.Count; i++)
            maxW = Math.Max(maxW, ctx.Fonts.MeasureText(_items[i], fontPx));
        return new Vector2(MathF.Max(120f, maxW + Style.Padding.Horizontal + 34f), MathF.Max(32f, fontPx + Style.Padding.Vertical + 12f));
    }

    /// <summary>Returns the popup list rectangle positioned below (or flipped above) the control.</summary>
    public Rectangle GetPopupRect(GuiContext ctx)
    {
        int visCount = Math.Min(_items.Count, Math.Max(1, MaxVisibleItems));
        float popupH = visCount * ItemHeight + 8f;
        float y = ResolvedRect.y + ResolvedRect.height + 2f;
        if (y + popupH > ctx.ViewportHeight - 6f && ResolvedRect.y - popupH - 2f >= 4f)
            y = ResolvedRect.y - popupH - 2f;
        return new Rectangle(ResolvedRect.x, y, MathF.Max(80f, ResolvedRect.width), popupH);
    }

    private float GetMaxScroll()
    {
        int visCount = Math.Min(_items.Count, Math.Max(1, MaxVisibleItems));
        return MathF.Max(0f, (_items.Count - visCount) * ItemHeight);
    }

    protected override void UpdateSelf(GuiContext ctx)
    {
        bool wasHovered = IsHovered;
        base.UpdateSelf(ctx);
        if (IsHovered && !wasHovered && IsEnabled) ctx.OnHoverSound?.Invoke();
        IsPressed = IsEnabled && IsHovered && ctx.Input.LeftMouseDown;

        if (!IsEnabled && _isOpen)
        {
            Close(ctx);
            return;
        }

        if (IsEnabled && IsHovered && ctx.Input.TryConsumeClick())
        {
            ctx.OnClickSound?.Invoke();
            if (_isOpen) Close(ctx);
            else Open(ctx);
        }
    }

    void IGuiPopupOverlay.UpdateOverlay(GuiContext ctx)
    {
        if (!_isOpen) return;
        if (!IsVisible || !IsEnabled)
        {
            Close(ctx);
            return;
        }

        if (ctx.Input.IsKeyPressedThisFrame(KeyboardKey.KEY_ESCAPE))
        {
            ctx.Input.ConsumeKeyboard();
            Close(ctx);
            return;
        }

        Rectangle popup = GetPopupRect(ctx);
        Vector2 mouse = ctx.Input.MousePosition;
        bool inPopup = Raylib.CheckCollisionPointRec(mouse, popup);
        bool inHeader = Raylib.CheckCollisionPointRec(mouse, ResolvedRect);

        if (inPopup)
        {
            ctx.Input.TryClaimHover(this, interactive: true);
            ctx.IsPointerOverUi = true;

            float maxScroll = GetMaxScroll();
            if (maxScroll > 0.5f && ctx.Input.TryConsumeWheel(out float wheel))
                _scrollOffset = Math.Clamp(_scrollOffset - wheel * ItemHeight, 0f, maxScroll);

            float localY = mouse.Y - (popup.y + 4f) + _scrollOffset;
            int idx = (int)MathF.Floor(localY / ItemHeight);
            _hoveredIndex = (idx >= 0 && idx < _items.Count) ? idx : -1;

            if (ctx.Input.TryConsumeClick())
            {
                if (_hoveredIndex >= 0)
                {
                    ctx.OnClickSound?.Invoke();
                    Select(_hoveredIndex, ctx, fireEvent: true);
                }
                Close(ctx);
            }
            return;
        }

        if (ctx.Input.LeftClickPressed)
        {
            if (inHeader)
                ctx.Input.ConsumeClick();
            Close(ctx);
        }
    }

    protected override void DrawSelf(GuiContext ctx)
    {
        DrawStyledBackground(ctx, ResolvedRect, HoverLerp, _isOpen || IsSelected, focused: _isOpen ? 1f : 0f);

        Rectangle c = ContentRect;
        float chevronReserve = 22f;
        Rectangle textClip = new(c.x, c.y, MathF.Max(0f, c.width - chevronReserve), c.height);
        string display = _selectedIndex >= 0 ? SelectedItem : Placeholder;
        Color textCol = _selectedIndex >= 0
            ? (IsHovered || _isOpen ? HoverTextColor : Style.TextColor)
            : new Color(150, 162, 185, 210);

        if (textClip.width > 4f && textClip.height > 4f)
        {
            ctx.PushScissor(textClip);
            int heightCap = Math.Max(10, (int)MathF.Floor(textClip.height * 0.78f));
            int prefFont = Math.Min(ResolveFontSize(ctx, 12), heightCap);
            int fontPx = ctx.Fonts.FitFontSize(display, prefFont, 10, MathF.Max(12f, textClip.width - 2f));
            ctx.Fonts.DrawTextShadowed(display, textClip.x, textClip.y + (textClip.height - fontPx) * 0.5f, fontPx, textCol, 1f);
            ctx.PopScissor();
        }

        if (!ctx.IsHeadless && Raylib.IsWindowReady())
        {
            float cx = c.x + c.width - 9f;
            float cy = c.y + c.height * 0.5f;
            Color chevCol = (_isOpen || IsHovered) ? HoverTextColor : Style.TextColor;
            if (_isOpen)
            {
                Raylib.DrawLineEx(new Vector2(cx - 5f, cy + 2.5f), new Vector2(cx, cy - 2.5f), 2f, chevCol);
                Raylib.DrawLineEx(new Vector2(cx, cy - 2.5f), new Vector2(cx + 5f, cy + 2.5f), 2f, chevCol);
            }
            else
            {
                Raylib.DrawLineEx(new Vector2(cx - 5f, cy - 2.5f), new Vector2(cx, cy + 2.5f), 2f, chevCol);
                Raylib.DrawLineEx(new Vector2(cx, cy + 2.5f), new Vector2(cx + 5f, cy - 2.5f), 2f, chevCol);
            }
        }
    }

    void IGuiPopupOverlay.DrawOverlay(GuiContext ctx)
    {
        if (!_isOpen || ctx.IsHeadless || !Raylib.IsWindowReady()) return;

        Rectangle popup = GetPopupRect(ctx);
        ctx.Sprites.DrawStyledPanel(
            popup, null, null, 0f, false, Style.AccentColor,
            new Color(18, 22, 34, 250), Style.SelectedBorderColor, 1.6f, 6f,
            focused: 1f, useCustomBg: Style.UseCustomShaderBg);

        float maxScroll = GetMaxScroll();
        float barReserve = maxScroll > 0.5f ? 8f : 0f;
        Rectangle inner = new(popup.x + 4f, popup.y + 4f, MathF.Max(1f, popup.width - 8f - barReserve), MathF.Max(1f, popup.height - 8f));
        ctx.PushScissor(inner);

        int prefFont = Math.Min(ResolveFontSize(ctx, 12), Math.Max(10, (int)MathF.Floor(ItemHeight * 0.72f)));
        Color accent = AccentToColor(Style.AccentColor);
        for (int i = 0; i < _items.Count; i++)
        {
            float iy = inner.y + i * ItemHeight - _scrollOffset;
            if (iy + ItemHeight <= inner.y || iy >= inner.y + inner.height) continue;

            Rectangle row = new(inner.x, iy, inner.width, ItemHeight);
            if (i == _hoveredIndex)
                Raylib.DrawRectangleRounded(row, 0.25f, 4, new Color(accent.r, accent.g, accent.b, (byte)85));
            else if (i == _selectedIndex)
                Raylib.DrawRectangleRounded(row, 0.25f, 4, new Color(255, 204, 64, 52));

            int fit = ctx.Fonts.FitFontSize(_items[i], prefFont, 10, MathF.Max(12f, row.width - 14f));
            Color col = i == _hoveredIndex ? Color.WHITE : (i == _selectedIndex ? Color.GOLD : Style.TextColor);
            ctx.Fonts.DrawTextShadowed(_items[i], row.x + 8f, row.y + (row.height - fit) * 0.5f, fit, col, 1f);
        }
        ctx.PopScissor();

        if (maxScroll > 0.5f)
        {
            float trackH = inner.height;
            float thumbH = MathF.Max(16f, trackH * (inner.height / (_items.Count * ItemHeight)));
            float thumbY = inner.y + (_scrollOffset / maxScroll) * (trackH - thumbH);
            Raylib.DrawRectangle((int)(popup.x + popup.width - 7f), (int)thumbY, 4, (int)thumbH, accent);
        }
    }

    /// <summary>Returns true if the point lies inside this dropdown button.</summary>
    public override bool HitTestTree(Vector2 point) =>
        IsVisible && Raylib.CheckCollisionPointRec(point, ResolvedRect);

    /// <summary>Closes any active popup owned by this dropdown before disposing.</summary>
    public override void Dispose()
    {
        _isOpen = false;
        base.Dispose();
    }
}
