using System;
using System.Numerics;
using Raylib_cs;

namespace RaylibGui;

/// <summary>
/// Draggable shader-backed window title bar supporting corner radius, optional close button,
/// animated collapse toggle button, drag grip dots, and viewport clamping.
/// </summary>
public class GuiDraggableHeader : GuiElement
{
    private bool _isDragging;
    private Vector2 _dragOffset;
    private float _closeHoverLerp;
    private float _collapseHoverLerp;
    private float _collapseAnimLerp;

    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public bool ShowCloseButton { get; set; }
    public bool ShowCollapseButton { get; set; }
    public bool ShowDragGrip { get; set; } = true;
    public bool RoundBottomCorners { get; set; }
    public bool IsCollapsed { get; set; }
    public bool ClampToViewport { get; set; } = true;
    public GuiElement? DragTargetElement { get; set; }
    public Action<GuiContext>? OnClose { get; set; }
    public Action<GuiContext, bool>? OnCollapsedChanged { get; set; }
    public bool IsDragging => _isDragging;
    public bool IsCloseHovered { get; private set; }
    public bool IsClosePressed { get; private set; }
    public bool IsCollapseHovered { get; private set; }
    public bool IsCollapsePressed { get; private set; }
    public override bool CapturesPointer => base.CapturesPointer || _isDragging || IsCloseHovered || IsCollapseHovered;

    /// <summary>Creates a draggable window header bar with shader styling and optional close/collapse buttons.</summary>
    public GuiDraggableHeader(
        string title = "",
        Action<GuiContext>? onClose = null,
        bool showCloseButton = true,
        bool showCollapseButton = false)
    {
        Title = title ?? "";
        OnClose = onClose;
        ShowCloseButton = onClose != null && showCloseButton;
        ShowCollapseButton = showCollapseButton;
        CanHover = true;
        Style.DrawBackground = true;
        Style.UseShaderPanel = true;
        Style.CornerRadius = 6f;
        Style.BackgroundColor = new Color(26, 34, 52, 248);
        Style.BorderColor = new Color(110, 140, 195, 220);
        Style.Height = GuiLength.Px(38f);
        Style.Padding = GuiEdges.Symmetric(6f, 12f);
        Style.Width = GuiLength.Fill();
    }

    /// <summary>Toggles collapsed state and syncs the owning floating window if attached.</summary>
    public void ToggleCollapsed(GuiContext? ctx = null)
    {
        IsCollapsed = !IsCollapsed;
        if (OwnerScreen is { IsWindow: true } win)
            win.SetCollapsed(IsCollapsed);

        if (ctx != null)
            OnCollapsedChanged?.Invoke(ctx, IsCollapsed);
    }

    /// <summary>Returns the preferred bar dimensions.</summary>
    public override Vector2 MeasureAutoSize(GuiContext ctx, Vector2 available) =>
        new(MathF.Max(140f, available.X), MathF.Max(34f, Style.Height.Resolve(available.Y, ctx.ViewportWidth, ctx.ViewportHeight, 38f)));

    /// <summary>Returns the clickable rectangle of the close button.</summary>
    public Rectangle GetCloseButtonRect()
    {
        float size = MathF.Max(20f, ResolvedRect.height - 12f);
        return new Rectangle(ResolvedRect.x + ResolvedRect.width - size - 8f, ResolvedRect.y + (ResolvedRect.height - size) * 0.5f, size, size);
    }

    /// <summary>Returns the clickable rectangle of the collapse toggle button.</summary>
    public Rectangle GetCollapseButtonRect()
    {
        float size = MathF.Max(20f, ResolvedRect.height - 12f);
        float rightInset = ShowCloseButton ? (size + 14f) : 8f;
        return new Rectangle(ResolvedRect.x + ResolvedRect.width - size - rightInset, ResolvedRect.y + (ResolvedRect.height - size) * 0.5f, size, size);
    }

    protected override void UpdateSelf(GuiContext ctx)
    {
        if (OwnerScreen is { IsWindow: true } ownerWin)
            IsCollapsed = ownerWin.IsCollapsed;

        Vector2 mouse = ctx.Input.MousePosition;
        float dt = ctx.DeltaTime;
        bool overClose = ShowCloseButton && IsEnabled && !ctx.Input.PointerBlockedForLayer && Raylib.CheckCollisionPointRec(mouse, GetCloseButtonRect());
        bool overCollapse = !overClose && ShowCollapseButton && IsEnabled && !ctx.Input.PointerBlockedForLayer && Raylib.CheckCollisionPointRec(mouse, GetCollapseButtonRect());

        if (overClose && !ctx.Input.IsHoverClaimed)
        {
            IsCloseHovered = ctx.Input.TryClaimHover(this, interactive: true);
            IsCollapseHovered = false;
            IsCollapsePressed = false;
            IsHovered = false;
            IsClosePressed = IsCloseHovered && ctx.Input.LeftMouseDown;
            ctx.IsPointerOverUi = true;
            if (IsCloseHovered && ctx.Input.TryConsumeClick())
            {
                ctx.OnClickSound?.Invoke();
                if (OnClose != null)
                    OnClose.Invoke(ctx);
                else if (OwnerScreen != null)
                    ctx.Screens.SetVisible(OwnerScreen, false, ctx, focus: false);

                _isDragging = false;
                IsClosePressed = false;
                StepButtonLerps(dt);
                return;
            }
        }
        else if (overCollapse && !ctx.Input.IsHoverClaimed)
        {
            IsCollapseHovered = ctx.Input.TryClaimHover(this, interactive: true);
            IsCloseHovered = false;
            IsClosePressed = false;
            IsHovered = false;
            IsCollapsePressed = IsCollapseHovered && ctx.Input.LeftMouseDown;
            ctx.IsPointerOverUi = true;
            if (IsCollapseHovered && ctx.Input.TryConsumeClick())
            {
                ctx.OnClickSound?.Invoke();
                ToggleCollapsed(ctx);
                _isDragging = false;
                IsCollapsePressed = false;
                StepButtonLerps(dt);
                return;
            }
        }
        else
        {
            IsCloseHovered = false;
            IsClosePressed = false;
            IsCollapseHovered = false;
            IsCollapsePressed = false;
            base.UpdateSelf(ctx);
        }

        StepButtonLerps(dt);

        if (IsEnabled && IsHovered && ctx.Input.TryConsumeClick())
        {
            if (OwnerScreen != null && OwnerScreen.CanFocus)
                ctx.Screens.Focus(OwnerScreen, ctx);

            _isDragging = true;
            _dragOffset = mouse - GetTargetOrigin();
        }

        if (!ctx.Input.LeftMouseDown)
            _isDragging = false;

        IsPressed = _isDragging;
        if (_isDragging)
            SetTargetOrigin(mouse - _dragOffset, ctx.ViewportWidth, ctx.ViewportHeight);
    }

    private void StepButtonLerps(float dt)
    {
        float f = MathF.Min(1f, dt * 16f);
        _closeHoverLerp = Math.Clamp(_closeHoverLerp + ((IsCloseHovered ? 1f : 0f) - _closeHoverLerp) * f, 0f, 1f);
        _collapseHoverLerp = Math.Clamp(_collapseHoverLerp + ((IsCollapseHovered ? 1f : 0f) - _collapseHoverLerp) * f, 0f, 1f);
        _collapseAnimLerp = Math.Clamp(_collapseAnimLerp + ((IsCollapsed ? 1f : 0f) - _collapseAnimLerp) * f, 0f, 1f);
        if (IsCloseHovered || IsCollapseHovered)
            HoverLerp = Math.Clamp(HoverLerp + (0f - HoverLerp) * MathF.Min(1f, dt * 14f), 0f, 1f);
    }

    private Vector2 GetTargetOrigin()
    {
        if (DragTargetElement != null) return new Vector2(DragTargetElement.ResolvedRect.x, DragTargetElement.ResolvedRect.y);
        if (OwnerScreen is { IsWindow: true }) return new Vector2(OwnerScreen.WindowRect.x, OwnerScreen.WindowRect.y);
        return new Vector2(ResolvedRect.x, ResolvedRect.y);
    }

    private void SetTargetOrigin(Vector2 nextPos, float viewportW, float viewportH)
    {
        if (DragTargetElement != null)
        {
            float w = DragTargetElement.ResolvedRect.width;
            float h = DragTargetElement.ResolvedRect.height;
            float x = ClampToViewport ? Math.Clamp(nextPos.X, 0f, MathF.Max(0f, viewportW - w)) : nextPos.X;
            float y = ClampToViewport ? Math.Clamp(nextPos.Y, 0f, MathF.Max(0f, viewportH - h)) : nextPos.Y;
            DragTargetElement.Style.Position = GuiPositionMode.Absolute;
            DragTargetElement.Style.Anchor = GuiAnchor.TopLeft;
            DragTargetElement.Style.Left = GuiLength.Px(x);
            DragTargetElement.Style.Top = GuiLength.Px(y);
            return;
        }

        if (OwnerScreen is { IsWindow: true } win)
        {
            Rectangle wr = win.WindowRect;
            float x = ClampToViewport ? Math.Clamp(nextPos.X, 0f, MathF.Max(0f, viewportW - wr.width)) : nextPos.X;
            float y = ClampToViewport ? Math.Clamp(nextPos.Y, 0f, MathF.Max(0f, viewportH - wr.height)) : nextPos.Y;
            win.WindowRect = new Rectangle(x, y, wr.width, wr.height);
        }
    }

    protected override void DrawSelf(GuiContext ctx)
    {
        if (ctx.IsHeadless || !Raylib.IsWindowReady()) return;

        Rectangle r = ResolvedRect;
        Color bg = _isDragging ? new Color(36, 52, 82, 252) : (IsHovered ? new Color(32, 44, 68, 250) : Style.BackgroundColor);
        float focusAmt = OwnerScreen?.FocusLerp ?? (OwnerScreen?.IsFocused == true ? 1f : 0f);
        float botRadius = (RoundBottomCorners || IsCollapsed) ? Style.CornerRadius : 0f;

        ctx.Sprites.DrawHeaderBar(
            r, Material, HoverLerp, _isDragging, focusAmt,
            Style.AccentColor, bg, Style.BorderColor,
            topRadius: Style.CornerRadius, bottomRadius: botRadius,
            useShader: Style.UseShaderPanel, useCustomBg: Style.UseCustomShaderBg);

        float leftPad = 12f;
        if (ShowDragGrip)
        {
            Color gripCol = new(165, 185, 215, OwnerScreen?.IsFocused == true ? 185 : 110);
            float gx = r.x + 10f;
            float gy = r.y + r.height * 0.5f - 6f;
            for (int row = 0; row < 3; row++)
            {
                Raylib.DrawRectangle((int)gx, (int)(gy + row * 5f), 2, 2, gripCol);
                Raylib.DrawRectangle((int)(gx + 4f), (int)(gy + row * 5f), 2, 2, gripCol);
            }
            leftPad = 24f;
        }

        int btnCount = (ShowCloseButton ? 1 : 0) + (ShowCollapseButton ? 1 : 0);
        float btnSize = MathF.Max(20f, r.height - 12f);
        float rightReserve = btnCount > 0 ? (btnCount * (btnSize + 6f) + 10f) : 10f;
        Rectangle textClip = new(r.x + leftPad, r.y + 2f, MathF.Max(0f, r.width - leftPad - rightReserve), MathF.Max(0f, r.height - 4f));

        if (textClip.width > 12f)
        {
            ctx.PushScissor(textClip);
            int fontPx = ResolveFontSize(ctx, 12);
            int subReserve = 0;
            int subFont = 0;
            if (!string.IsNullOrEmpty(Subtitle) && textClip.width > 160f)
            {
                subFont = Math.Max(9, (int)MathF.Round(fontPx * 0.68f));
                subReserve = ctx.Fonts.MeasureText(Subtitle, subFont) + 12;
            }
            int fit = ctx.Fonts.FitFontSize(Title, fontPx, 10, MathF.Max(20f, textClip.width - subReserve));
            Color titleCol = OwnerScreen?.IsFocused == true ? Color.GOLD : Style.TextColor;
            ctx.Fonts.DrawTextShadowed(Title, textClip.x, r.y + (r.height - fit) * 0.5f, fit, titleCol, 1f);

            if (subReserve > 0)
            {
                float sx = textClip.x + textClip.width - (subReserve - 12);
                ctx.Fonts.DrawText(Subtitle, sx, r.y + (r.height - subFont) * 0.5f, subFont, new Color(175, 192, 220, 225));
            }
            ctx.PopScissor();
        }

        if (ShowCollapseButton)
            ctx.Sprites.DrawCollapseButton(GetCollapseButtonRect(), _collapseHoverLerp, IsCollapsePressed, _collapseAnimLerp, Style.AccentColor);

        if (ShowCloseButton)
            ctx.Sprites.DrawCloseButton(GetCloseButtonRect(), _closeHoverLerp, IsClosePressed);
    }

    /// <summary>Returns true if the point lies inside this visible header bar.</summary>
    public override bool HitTestTree(Vector2 point) =>
        IsVisible && Raylib.CheckCollisionPointRec(point, ResolvedRect);
}
