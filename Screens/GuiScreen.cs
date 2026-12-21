using System;
using System.Numerics;
using Raylib_cs;

namespace RaylibGui;

/// <summary>
/// Logical GUI layer / floating window owning a root layout tree, ZIndex, focus state, and modal behavior.
/// Elements are placed cleanly inside via Add(...) / AddRange(...).
/// </summary>
public class GuiScreen : IDisposable
{
    public string Id { get; }
    public int ZIndex { get; set; }
    public long FocusOrder { get; internal set; }

    public bool IsVisible { get; set; } = true;
    public bool IsEnabled { get; set; } = true;
    public bool IsModal { get; set; }
    public bool BlocksInputBehind { get; set; }
    public bool CanFocus { get; set; } = true;
    public bool BringToFrontOnClick { get; set; } = true;
    public bool IsFocused { get; internal set; }
    public bool UseShaderFocus { get; set; } = true;
    public float FocusLerp { get; private set; }

    [Flags]
    private enum ResizeEdge
    {
        None = 0,
        Left = 1,
        Right = 2,
        Bottom = 4
    }

    private float _expandedWindowHeight;
    private ResizeEdge _hoveredResizeEdges;
    private ResizeEdge _activeResizeEdges;
    private Vector2 _resizeStartMouse;
    private Rectangle _resizeStartRect;

    public bool IsWindow { get; set; }
    public Rectangle WindowRect { get; set; }
    public bool IsCollapsed { get; private set; }
    public bool IsResizable { get; set; }
    public Vector2 MinWindowSize { get; set; } = new(180f, 120f);
    public Vector2 MaxWindowSize { get; set; } = Vector2.Zero;
    public float ResizeBorderThickness { get; set; } = 6f;
    public bool IsResizing => _activeResizeEdges != ResizeEdge.None;
    public bool DrawModalBackdrop { get; set; } = true;
    public Color ModalBackdropColor { get; set; } = new(6, 9, 16, 178);

    public GuiContainer Root { get; }

    public Action<GuiContext>? ShowCallback { get; set; }
    public Action<GuiContext>? HideCallback { get; set; }
    public Action<GuiContext>? FocusCallback { get; set; }
    public Action<GuiContext>? BlurCallback { get; set; }
    public Action<GuiContext>? UpdateCallback { get; set; }
    public Action<GuiContext>? DrawCallback { get; set; }

    /// <summary>Creates a new screen layer with the given identifier and Z-order.</summary>
    public GuiScreen(string id, int zIndex = 0)
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
        ZIndex = zIndex;
        Root = new GuiContainer(GuiDisplay.Column, drawBackground: false)
        {
            Id = $"{id}_root"
        };
        Root.SetOwnerScreenRecursive(this);
    }

    /// <summary>Adds a child element to this screen's root container.</summary>
    public GuiScreen Add(GuiElement element)
    {
        Root.AddChild(element);
        return this;
    }

    /// <summary>Adds multiple child elements to this screen's root container.</summary>
    public GuiScreen AddRange(params GuiElement[] elements)
    {
        for (int i = 0; i < elements.Length; i++)
            Root.AddChild(elements[i]);
        return this;
    }

    /// <summary>Removes and optionally disposes all elements inside this screen.</summary>
    public void Clear(bool dispose = true) => Root.ClearChildren(dispose);

    /// <summary>Searches this screen's element tree for the first matching ID.</summary>
    public GuiElement? FindById(string id) => Root.FindById(id);

    /// <summary>Sets this screen's Z-order priority.</summary>
    public GuiScreen WithZIndex(int zIndex) { ZIndex = zIndex; return this; }
    /// <summary>Configures modal behavior and optional dimmed backdrop rendering.</summary>
    public GuiScreen Modal(bool isModal = true, bool drawBackdrop = true) { IsModal = isModal; BlocksInputBehind = isModal || BlocksInputBehind; DrawModalBackdrop = drawBackdrop; return this; }
    /// <summary>Configures whether this screen accepts focus and rises to front on click.</summary>
    public GuiScreen Focusable(bool canFocus = true, bool bringToFront = true) { CanFocus = canFocus; BringToFrontOnClick = bringToFront; return this; }
    /// <summary>Configures whether pointer events stop on this screen and do not pass behind it.</summary>
    public GuiScreen BlockBehind(bool block = true) { BlocksInputBehind = block; return this; }
    /// <summary>Sets initial screen visibility.</summary>
    public GuiScreen Visible(bool visible) { IsVisible = visible; return this; }
    /// <summary>Configures this screen as a floating window at an explicit pixel rectangle.</summary>
    public GuiScreen AsWindow(Rectangle initialRect) { IsWindow = true; BlocksInputBehind = true; WindowRect = initialRect; return this; }
    /// <summary>Configures this screen as a floating window sized and anchored via CSS-style units.</summary>
    public GuiScreen AsWindow(GuiLength width, GuiLength height, GuiAnchor anchor = GuiAnchor.Center)
    {
        IsWindow = true;
        BlocksInputBehind = true;
        Root.Style.Width = width;
        Root.Style.Height = height;
        Root.Style.Anchor = anchor;
        WindowRect = default;
        return this;
    }

    /// <summary>Enables or disables interactive edge/corner resizing for this floating window.</summary>
    public GuiScreen Resizable(bool resizable = true, float minWidth = 180f, float minHeight = 120f)
    {
        IsResizable = resizable;
        MinWindowSize = new Vector2(MathF.Max(80f, minWidth), MathF.Max(60f, minHeight));
        return this;
    }

    /// <summary>Collapses or expands this floating window, preserving its expanded height.</summary>
    public void SetCollapsed(bool collapsed)
    {
        if (!IsWindow || IsCollapsed == collapsed) return;
        IsCollapsed = collapsed;
        if (collapsed)
        {
            _expandedWindowHeight = MathF.Max(MinWindowSize.Y, WindowRect.height);
            _activeResizeEdges = ResizeEdge.None;
            _hoveredResizeEdges = ResizeEdge.None;
        }
        else if (_expandedWindowHeight > 1f)
        {
            WindowRect = new Rectangle(WindowRect.x, WindowRect.y, WindowRect.width, _expandedWindowHeight);
        }

        GuiDraggableHeader? header = FindHeader();
        if (header != null) header.IsCollapsed = collapsed;
    }

    private GuiDraggableHeader? FindHeader()
    {
        for (int i = 0; i < Root.Children.Count; i++)
        {
            if (Root.Children[i] is GuiDraggableHeader h) return h;
        }
        return null;
    }

    /// <summary>Computes layout geometry for this screen and its child elements.</summary>
    public virtual void Layout(GuiContext ctx)
    {
        if (IsWindow)
        {
            if (WindowRect.width <= 1f || WindowRect.height <= 1f)
                WindowRect = GuiLayoutEngine.ComputeWindowInitialRect(this, ctx);
            else
                ClampWindowToViewport(ctx.ViewportWidth, ctx.ViewportHeight);

            if (IsCollapsed)
            {
                GuiDraggableHeader? header = FindHeader();
                float hdrH = header != null
                    ? header.MeasureAutoSize(ctx, new Vector2(WindowRect.width, ctx.ViewportHeight)).Y
                    : 38f;
                float collapsedH = hdrH + Root.Style.Padding.Vertical;
                WindowRect = new Rectangle(WindowRect.x, WindowRect.y, WindowRect.width, collapsedH);
                GuiLayoutEngine.ApplyRect(Root, WindowRect);
                if (header != null)
                    GuiLayoutEngine.ComputeLayout(header, Root.ContentRect, ctx);
                return;
            }

            GuiLayoutEngine.ComputeLayout(Root, WindowRect, ctx);
        }
        else
        {
            GuiLayoutEngine.ComputeLayout(Root, new Rectangle(0f, 0f, ctx.ViewportWidth, ctx.ViewportHeight), ctx);
        }
    }

    /// <summary>Clamps this floating window's rectangle so it stays within viewport bounds.</summary>
    public void ClampWindowToViewport(float viewportW, float viewportH)
    {
        float w = MathF.Min(WindowRect.width, viewportW);
        float h = MathF.Min(WindowRect.height, viewportH);
        float x = Math.Clamp(WindowRect.x, 0f, MathF.Max(0f, viewportW - w));
        float y = Math.Clamp(WindowRect.y, 0f, MathF.Max(0f, viewportH - h));
        WindowRect = new Rectangle(x, y, w, h);
    }

    /// <summary>Returns true if the screen intercepts the specified screen-space point.</summary>
    public virtual bool HitTest(Vector2 point)
    {
        if (!IsVisible || !IsEnabled)
            return false;

        if (IsWindow)
            return Raylib.CheckCollisionPointRec(point, WindowRect);

        if (Root.HitTestTree(point))
            return true;

        return IsModal && BlocksInputBehind;
    }

    /// <summary>Called when the screen becomes visible.</summary>
    public virtual void OnShow(GuiContext ctx) => ShowCallback?.Invoke(ctx);
    /// <summary>Called when the screen is hidden.</summary>
    public virtual void OnHide(GuiContext ctx) => HideCallback?.Invoke(ctx);
    /// <summary>Called when the screen gains focus.</summary>
    public virtual void OnFocus(GuiContext ctx) => FocusCallback?.Invoke(ctx);
    /// <summary>Called when the screen loses focus.</summary>
    public virtual void OnBlur(GuiContext ctx) => BlurCallback?.Invoke(ctx);

    /// <summary>Updates focus animation, optional resize drag, callbacks, and child element interactions.</summary>
    public virtual void OnUpdate(GuiContext ctx)
    {
        float targetFocus = (IsFocused && CanFocus) ? 1f : 0f;
        FocusLerp = Math.Clamp(FocusLerp + (targetFocus - FocusLerp) * MathF.Min(1f, ctx.DeltaTime * 14f), 0f, 1f);
        UpdateCallback?.Invoke(ctx);

        if (IsWindow && IsResizable && !IsCollapsed)
            UpdateResize(ctx);
        else
        {
            _hoveredResizeEdges = ResizeEdge.None;
            _activeResizeEdges = ResizeEdge.None;
        }

        if (IsResizing) return;

        if (IsWindow && IsCollapsed)
        {
            GuiDraggableHeader? header = FindHeader();
            header?.Update(ctx);
            return;
        }

        Root.Update(ctx);
    }

    private ResizeEdge HitTestResizeEdges(Vector2 point)
    {
        Rectangle r = WindowRect;
        const float cornerSize = 16f;
        if (point.X < r.x - 2f || point.X > r.x + r.width + 2f || point.Y < r.y - 2f || point.Y > r.y + r.height + 2f)
            return ResizeEdge.None;

        bool onRight = point.X >= r.x + r.width - ResizeBorderThickness;
        bool onLeft = point.X <= r.x + ResizeBorderThickness;
        bool onBottom = point.Y >= r.y + r.height - ResizeBorderThickness;
        bool inBottomRight = point.X >= r.x + r.width - cornerSize && point.Y >= r.y + r.height - cornerSize;
        bool inBottomLeft = point.X <= r.x + cornerSize && point.Y >= r.y + r.height - cornerSize;
        float headerBottom = FindHeader()?.ResolvedRect is { height: > 0f } hr ? (hr.y + hr.height) : (r.y + 38f);

        if (inBottomRight) return ResizeEdge.Right | ResizeEdge.Bottom;
        if (inBottomLeft) return ResizeEdge.Left | ResizeEdge.Bottom;

        ResizeEdge edges = ResizeEdge.None;
        if (onBottom) edges |= ResizeEdge.Bottom;
        if (point.Y >= headerBottom)
        {
            if (onRight) edges |= ResizeEdge.Right;
            else if (onLeft) edges |= ResizeEdge.Left;
        }
        return edges;
    }

    private void UpdateResize(GuiContext ctx)
    {
        Vector2 mouse = ctx.Input.MousePosition;
        if (_activeResizeEdges == ResizeEdge.None)
        {
            _hoveredResizeEdges = (!ctx.Input.PointerBlockedForLayer && !ctx.Input.IsHoverClaimed)
                ? HitTestResizeEdges(mouse)
                : ResizeEdge.None;

            if (_hoveredResizeEdges != ResizeEdge.None)
            {
                ctx.Input.TryClaimHover(Root, interactive: false);
                ctx.IsPointerOverUi = true;
                ctx.DesiredCursor = CursorForEdges(_hoveredResizeEdges);
                if (ctx.Input.TryConsumeClick())
                {
                    if (CanFocus) ctx.Screens.Focus(this, ctx);
                    _activeResizeEdges = _hoveredResizeEdges;
                    _resizeStartMouse = mouse;
                    _resizeStartRect = WindowRect;
                }
            }
            return;
        }

        if (!ctx.Input.LeftMouseDown)
        {
            _activeResizeEdges = ResizeEdge.None;
            return;
        }

        ctx.DesiredCursor = CursorForEdges(_activeResizeEdges);
        Vector2 delta = mouse - _resizeStartMouse;
        float minW = MathF.Max(80f, MinWindowSize.X);
        float minH = MathF.Max(60f, MinWindowSize.Y);
        float maxW = MaxWindowSize.X > 0f ? MathF.Min(MaxWindowSize.X, ctx.ViewportWidth) : ctx.ViewportWidth;
        float maxH = MaxWindowSize.Y > 0f ? MathF.Min(MaxWindowSize.Y, ctx.ViewportHeight) : ctx.ViewportHeight;

        float x = _resizeStartRect.x;
        float y = _resizeStartRect.y;
        float w = _resizeStartRect.width;
        float h = _resizeStartRect.height;

        if ((_activeResizeEdges & ResizeEdge.Right) != 0)
            w = Math.Clamp(_resizeStartRect.width + delta.X, minW, MathF.Max(minW, MathF.Min(maxW, ctx.ViewportWidth - x)));

        if ((_activeResizeEdges & ResizeEdge.Left) != 0)
        {
            float rightEdge = _resizeStartRect.x + _resizeStartRect.width;
            x = Math.Clamp(_resizeStartRect.x + delta.X, 0f, rightEdge - minW);
            w = Math.Clamp(rightEdge - x, minW, maxW);
            x = rightEdge - w;
        }

        if ((_activeResizeEdges & ResizeEdge.Bottom) != 0)
            h = Math.Clamp(_resizeStartRect.height + delta.Y, minH, MathF.Max(minH, MathF.Min(maxH, ctx.ViewportHeight - y)));

        WindowRect = new Rectangle(x, y, w, h);
        _expandedWindowHeight = h;
    }

    private static MouseCursor CursorForEdges(ResizeEdge e)
    {
        if (e == (ResizeEdge.Right | ResizeEdge.Bottom)) return MouseCursor.MOUSE_CURSOR_RESIZE_NWSE;
        if (e == (ResizeEdge.Left | ResizeEdge.Bottom)) return MouseCursor.MOUSE_CURSOR_RESIZE_NESW;
        if ((e & (ResizeEdge.Left | ResizeEdge.Right)) != 0) return MouseCursor.MOUSE_CURSOR_RESIZE_EW;
        if ((e & ResizeEdge.Bottom) != 0) return MouseCursor.MOUSE_CURSOR_RESIZE_NS;
        return MouseCursor.MOUSE_CURSOR_DEFAULT;
    }

    private void DrawResizeGrip(GuiContext ctx)
    {
        if (ctx.IsHeadless || !Raylib.IsWindowReady()) return;
        Rectangle r = WindowRect;
        bool active = _hoveredResizeEdges != ResizeEdge.None || _activeResizeEdges != ResizeEdge.None;
        Color gripCol = active ? GuiElement.AccentToColor(Root.Style.AccentColor, 240) : new Color(150, 170, 200, 145);

        float rx = r.x + r.width - 4f;
        float ry = r.y + r.height - 4f;
        for (int i = 0; i < 3; i++)
        {
            float off = 4f + i * 4f;
            Raylib.DrawLineEx(new Vector2(rx - off, ry), new Vector2(rx, ry - off), 1.6f, gripCol);
        }
    }

    /// <summary>Draws the optional modal backdrop, root element tree, optional resize grip, and draw callback.</summary>
    public virtual void OnDraw(GuiContext ctx)
    {
        if (IsModal && DrawModalBackdrop && !ctx.IsHeadless && Raylib.IsWindowReady())
        {
            ctx.Shaders.EndShader();
            Raylib.DrawRectangle(0, 0, (int)MathF.Ceiling(ctx.ViewportWidth), (int)MathF.Ceiling(ctx.ViewportHeight), ModalBackdropColor);
        }

        Root.Draw(ctx);
        if (IsWindow && IsResizable && !IsCollapsed)
            DrawResizeGrip(ctx);
        DrawCallback?.Invoke(ctx);
    }

    /// <summary>Disposes this screen and its child elements.</summary>
    public virtual void Dispose() => Root.Dispose();
}
