using System;
using System.Collections.Generic;
using System.Numerics;
using Raylib_cs;

namespace RaylibGui;

internal interface IGuiPopupOverlay
{
    bool IsOpen { get; }
    void UpdateOverlay(GuiContext ctx);
    void DrawOverlay(GuiContext ctx);
}

/// <summary>
/// Root runtime context for a standalone RaylibGui instance.
/// Owns input, shader/sprite/font pipelines, theme, factory, screen manager, scissor stack, and typed host services.
/// </summary>
public sealed class GuiContext : IDisposable
{
    private readonly Dictionary<Type, object> _services = new();
    private readonly Stack<Rectangle> _scissorStack = new();
    private MouseCursor _appliedCursor = MouseCursor.MOUSE_CURSOR_DEFAULT;

    public IGuiAssetResolver AssetResolver { get; set; }
    public bool IsHeadless { get; }
    public GuiTheme Theme { get; set; }
    public GuiInputState Input { get; } = new();
    public GuiShaderPipeline Shaders { get; }
    public GuiSpritePipeline Sprites { get; }
    public GuiFontPipeline Fonts { get; }
    public GuiFactory Factory { get; }
    public GuiScreenManager Screens { get; }

    public float ViewportWidth { get; private set; } = 1280f;
    public float ViewportHeight { get; private set; } = 720f;
    public float DeltaTime { get; private set; } = 1f / 60f;
    public float ElapsedTime { get; private set; }
    public bool IsPointerOverUi { get; internal set; }
    public int ScissorDepth => _scissorStack.Count;
    public Rectangle CurrentScissor => _scissorStack.Count > 0 ? _scissorStack.Peek() : new Rectangle(0f, 0f, ViewportWidth, ViewportHeight);

    public bool HasActivePopup => ActivePopup != null;
    internal IGuiPopupOverlay? ActivePopup { get; set; }
    internal MouseCursor DesiredCursor { get; set; } = MouseCursor.MOUSE_CURSOR_DEFAULT;

    public Action? OnClickSound { get; set; }
    public Action? OnHoverSound { get; set; }

    /// <summary>Creates a new standalone GUI context with optional asset resolver, theme, and headless mode.</summary>
    public GuiContext(
        IGuiAssetResolver? assetResolver = null,
        GuiTheme? theme = null,
        bool isHeadless = false)
    {
        AssetResolver = assetResolver ?? new FileSystemGuiAssetResolver();
        Theme = theme ?? GuiTheme.DarkDefault();
        IsHeadless = isHeadless;

        Shaders = new GuiShaderPipeline(AssetResolver, isHeadless);
        Sprites = new GuiSpritePipeline(AssetResolver, Shaders, isHeadless);
        Fonts = new GuiFontPipeline(isHeadless);
        Factory = new GuiFactory(this);
        Screens = new GuiScreenManager();
    }

    /// <summary>Initializes GPU shaders and font resources for the active Raylib window.</summary>
    public void Initialize()
    {
        if (IsHeadless || !Raylib.IsWindowReady())
            return;

        ViewportWidth = MathF.Max(1f, Raylib.GetScreenWidth());
        ViewportHeight = MathF.Max(1f, Raylib.GetScreenHeight());
        Shaders.Initialize();
        Fonts.Initialize(AssetResolver);
    }

    /// <summary>Advances frame timing, viewport size, input polling, and shader globals.</summary>
    public void BeginFrame(float? dtOverride = null, float? viewportW = null, float? viewportH = null)
    {
        if (!IsHeadless && Raylib.IsWindowReady())
        {
            DeltaTime = dtOverride ?? MathF.Max(0f, Raylib.GetFrameTime());
            ViewportWidth = viewportW ?? MathF.Max(1f, Raylib.GetScreenWidth());
            ViewportHeight = viewportH ?? MathF.Max(1f, Raylib.GetScreenHeight());
            Input.BeginFrame(DeltaTime);
        }
        else
        {
            DeltaTime = dtOverride ?? (1f / 60f);
            if (viewportW.HasValue) ViewportWidth = MathF.Max(1f, viewportW.Value);
            if (viewportH.HasValue) ViewportHeight = MathF.Max(1f, viewportH.Value);
        }

        ElapsedTime += DeltaTime;
        IsPointerOverUi = false;
        DesiredCursor = MouseCursor.MOUSE_CURSOR_DEFAULT;
        ClearScissors();
        Shaders.BeginFrame(ElapsedTime, new Vector2(ViewportWidth, ViewportHeight));
    }

    /// <summary>Pushes a scissor rectangle intersected with any active parent scissor.</summary>
    public void PushScissor(Rectangle rect)
    {
        Rectangle clipped = _scissorStack.Count > 0 ? IntersectRect(_scissorStack.Peek(), rect) : rect;
        _scissorStack.Push(clipped);
        if (IsHeadless || !Raylib.IsWindowReady()) return;

        Shaders.EndShader();
        ApplyScissorGpu(clipped);
    }

    /// <summary>Pops the top scissor rectangle and restores the parent scissor or disables clipping.</summary>
    public void PopScissor()
    {
        if (_scissorStack.Count == 0) return;
        _scissorStack.Pop();
        if (IsHeadless || !Raylib.IsWindowReady()) return;

        Shaders.EndShader();
        if (_scissorStack.Count > 0)
            ApplyScissorGpu(_scissorStack.Peek());
        else
            Raylib.EndScissorMode();
    }

    /// <summary>Clears any remaining scissor rectangles and disables GPU scissor mode.</summary>
    public void ClearScissors()
    {
        bool hadActive = _scissorStack.Count > 0;
        _scissorStack.Clear();
        if (hadActive && !IsHeadless && Raylib.IsWindowReady())
        {
            Shaders.EndShader();
            Raylib.EndScissorMode();
        }
    }

    internal void ApplyDesiredCursor()
    {
        if (IsHeadless || !Raylib.IsWindowReady() || DesiredCursor == _appliedCursor) return;
        _appliedCursor = DesiredCursor;
        Raylib.SetMouseCursor(DesiredCursor);
    }

    private static Rectangle IntersectRect(Rectangle a, Rectangle b)
    {
        float x1 = MathF.Max(a.x, b.x);
        float y1 = MathF.Max(a.y, b.y);
        float x2 = MathF.Min(a.x + a.width, b.x + b.width);
        float y2 = MathF.Min(a.y + a.height, b.y + b.height);
        return new Rectangle(x1, y1, MathF.Max(0f, x2 - x1), MathF.Max(0f, y2 - y1));
    }

    private static void ApplyScissorGpu(Rectangle r)
    {
        int sx = (int)MathF.Floor(r.x);
        int sy = (int)MathF.Floor(r.y);
        int sw = Math.Max(0, (int)MathF.Ceiling(r.x + r.width) - sx);
        int sh = Math.Max(0, (int)MathF.Ceiling(r.y + r.height) - sy);
        Raylib.BeginScissorMode(sx, sy, sw, sh);
    }

    /// <summary>Registers a host service instance accessible to callbacks by type.</summary>
    public void SetService<T>(T value) where T : class
    {
        ArgumentNullException.ThrowIfNull(value);
        _services[typeof(T)] = value;
    }

    /// <summary>Retrieves a registered host service or throws if missing.</summary>
    public T GetService<T>() where T : class
    {
        if (_services.TryGetValue(typeof(T), out object? obj) && obj is T typed)
            return typed;
        throw new InvalidOperationException($"GuiContext service of type '{typeof(T).Name}' is not registered.");
    }

    /// <summary>Attempts to retrieve a registered host service by type.</summary>
    public bool TryGetService<T>(out T value) where T : class
    {
        if (_services.TryGetValue(typeof(T), out object? obj) && obj is T typed)
        {
            value = typed;
            return true;
        }
        value = null!;
        return false;
    }

    /// <summary>Unregisters a host service of the specified type.</summary>
    public void RemoveService<T>() where T : class => _services.Remove(typeof(T));

    /// <summary>Runs layout, focus routing, and widget updates across all visible screens.</summary>
    public void Update() => Screens.Update(this);

    /// <summary>Renders all visible screens back-to-front in screen space.</summary>
    public void Draw() => Screens.Draw(this);

    /// <summary>Disposes all screens, cached sprites, fonts, shaders, and service references.</summary>
    public void Dispose()
    {
        ClearScissors();
        ActivePopup = null;
        Screens.Dispose();
        Sprites.Dispose();
        Fonts.Dispose();
        Shaders.Dispose();
        _services.Clear();
    }
}
