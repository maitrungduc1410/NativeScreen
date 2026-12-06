using System.Runtime.InteropServices;
using NativeScreen.Core;
using SharpGen.Runtime.Win32;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct3D11;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace NativeScreen.Rendering;

/// <summary>Direct2D and DirectWrite drawing for what has no shader: SVG cursors, captions and keycaps.</summary>
public sealed class OverlayRasterizer : IDisposable
{
    private readonly ID3D11Device device;
    private readonly ID2D1Factory1 factory;
    private readonly ID2D1Device d2dDevice;
    private readonly ID2D1DeviceContext5 context;
    private readonly IDWriteFactory writeFactory;
    private readonly Dictionary<string, (RenderLayer Layer, double HotspotX, double HotspotY)> sprites = [];
    private readonly string cursorRoot = Path.Combine(AppContext.BaseDirectory, "Assets", "Cursors", "sets");

    public OverlayRasterizer(ID3D11Device device)
    {
        this.device = device;
        factory = D2D1.D2D1CreateFactory<ID2D1Factory1>();
        using var dxgi = device.QueryInterface<IDXGIDevice>();
        d2dDevice = factory.CreateDevice(dxgi);
        using var plain = d2dDevice.CreateDeviceContext(DeviceContextOptions.None);
        context = plain.QueryInterface<ID2D1DeviceContext5>();
        writeFactory = DWrite.DWriteCreateFactory<IDWriteFactory>();
    }

    public ID2D1DeviceContext5 Context => context;

    public IDWriteFactory WriteFactory => writeFactory;

    public ID2D1Factory1 Factory => factory;

    /// <summary>In every theme hand, the view box above this height (from the top) holds only the index finger (ADR-95).</summary>
    public const double HandFingerSeam01 = 0.30;

    private readonly HashSet<string> handSprites = [];

    /// <summary>True when the sprite <see cref="CursorSprite"/> draws for this kind is a theme hand, whose index finger can fold.</summary>
    public bool IsThemeHand(CursorConfig config, string cursorType) =>
        !config.AlwaysUsePointer && MapKind(cursorType) == "pointinghand" && handSprites.Contains(SpriteKey(config, cursorType));

    private static string SpriteKey(CursorConfig config, string cursorType) =>
        $"{CursorSpriteName.NormalizeThemeId(config.ThemeId)}|{config.VariantId}|{(config.AlwaysUsePointer ? "arrow" : cursorType)}";

    /// <summary>Same mapping as the macOS sprite provider: telemetry kind to file kind, falling back to the pointer.</summary>
    public (RenderLayer Layer, double HotspotX, double HotspotY)? CursorSprite(CursorConfig config, string cursorType)
    {
        var theme = CursorSpriteName.NormalizeThemeId(config.ThemeId);
        var type = config.AlwaysUsePointer ? "arrow" : cursorType;
        var key = SpriteKey(config, cursorType);
        if (sprites.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var files = ThemeFiles(theme);
        if (files.Count == 0)
        {
            return null;
        }

        var mapped = MapKind(type);
        // A theme without the kind draws its fallback (spec/06 ADR-115), else the arrow.
        var kind = files.Exists(item => item.Name.Kind == mapped) ? mapped : FallbackSpriteKind(mapped) ?? mapped;
        // Hands and bars follow the selected pointer variant when the theme draws them per variant (spec/06 ADR-29).
        var pointer = PointerFile(files, config.VariantId);
        var chosen = kind == "pointer" && pointer.Path is not null
            ? pointer
            : files.Find(item => item.Name.Kind == kind && pointer.Path is not null && item.Name.Variant == pointer.Name.Variant);
        if (chosen.Path is null)
        {
            chosen = files.Find(item => item.Name.Kind == kind);
        }
        if (chosen.Path is null)
        {
            chosen = pointer.Path is not null ? pointer : files.Find(item => item.Name.Kind == "pointer");
        }

        if (chosen.Path is null)
        {
            chosen = files[0];
        }

        var layer = SvgLayer(chosen.Path);
        AddSvgDropShadow(layer, SpriteSize);
        var result = (layer, chosen.Name.HotspotX, chosen.Name.HotspotY);
        sprites[key] = result;
        if (chosen.Name.Kind == "pointinghand")
        {
            handSprites.Add(key);
        }
        return result;
    }


    private const int SpriteSize = 256;
    private readonly Dictionary<string, List<(string Path, CursorSpriteName Name)>> themeFiles = [];

    /// <summary>The theme's sprite files, pointer first, then by kind and variant.</summary>
    private List<(string Path, CursorSpriteName Name)> ThemeFiles(string theme)
    {
        if (themeFiles.TryGetValue(theme, out var cached))
        {
            return cached;
        }

        var directory = Path.Combine(cursorRoot, theme);
        var files = !Directory.Exists(directory) ? [] : Directory.GetFiles(directory, "*.svg")
            .Select(path => (Path: path, Name: CursorSpriteName.Parse(Path.GetFileName(path), theme)))
            .OrderBy(item => item.Name.Kind == "pointer" ? 0 : 1)
            .ThenBy(item => item.Name.Kind, StringComparer.Ordinal)
            .ThenBy(item => item.Name.Variant)
            .ToList();
        themeFiles[theme] = files;
        return files;
    }

    private static (string Path, CursorSpriteName Name) PointerFile(List<(string Path, CursorSpriteName Name)> files, string? variantId) =>
        variantId is { } variant
            ? files.Find(item => Path.GetFileName(item.Path).StartsWith(variant + "__", StringComparison.Ordinal))
            : default;

    /// <summary>An SVG sprite drawn into a 256 px layer, without the shadow its filter asks for.</summary>
    private RenderLayer SvgLayer(string path)
    {
        var layer = new RenderLayer(device, SpriteSize, SpriteSize);
        Draw(layer, () =>
        {
            using var stream = MemoryStream(File.ReadAllBytes(path));
            using var svg = context.CreateSvgDocument(stream, new Size(100, 100));
            // The files are authored on a 100×100 view box and Direct2D honors their width and height attributes.
            context.Transform = System.Numerics.Matrix3x2.CreateScale(SpriteSize / 100f);
            context.DrawSvgDocument(svg);
            context.Transform = System.Numerics.Matrix3x2.Identity;
        });
        return layer;
    }

    private readonly HashSet<string> unusableCustomCursors = [];
    private readonly Dictionary<string, string> customCursorKeys = [];

    /// <summary>
    /// The user's picture for this cursor kind (spec/07 Pass 4): the arrow (every kind with `alwaysUsePointer`) or the hand,
    /// drawn into a 256 px square at 72% with its hotspot on the same fraction of the square. Null uses the theme.
    /// </summary>
    public (RenderLayer Layer, double HotspotX, double HotspotY)? CustomCursorSprite(CursorConfig config, string cursorType, string? packageDirectory)
    {
        var custom = config.AlwaysUsePointer ? config.CustomPointer : MapKind(cursorType) switch
        {
            "pointer" => config.CustomPointer,
            "pointinghand" => config.CustomHand,
            _ => null
        };
        if (custom is null || packageDirectory is null || custom.ImagePath.Length == 0)
        {
            return null;
        }

        var key = FormattableString.Invariant($"custom|{packageDirectory}|{custom.ImagePath}|{custom.Hotspot01.X}|{custom.Hotspot01.Y}");
        if (sprites.TryGetValue(key, out var cached))
        {
            return cached;
        }

        // A missing or unreadable picture is remembered: otherwise every frame would look for it and decode it again.
        if (unusableCustomCursors.Contains(key))
        {
            return null;
        }

        var path = Path.Combine(packageDirectory, custom.ImagePath);
        ImageTexture? loaded = null;
        try
        {
            loaded = File.Exists(path) ? ImageTexture.Load(path, 1024, orient: true) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SharpGen.Runtime.SharpGenException)
        {
            loaded = null;
        }

        if (loaded is not { Width: > 0, Height: > 0 } picture)
        {
            unusableCustomCursors.Add(key);
            return null;
        }

        // One sprite per slot: moving the tip makes a new one, and the old one goes.
        var slot = (ReferenceEquals(custom, config.CustomHand) ? "hand|" : "pointer|") + packageDirectory;
        if (customCursorKeys.TryGetValue(slot, out var previous) && previous != key && sprites.Remove(previous, out var old))
        {
            old.Layer.Dispose();
        }

        customCursorKeys[slot] = key;

        var scale = SpriteSize / (double)Math.Max(picture.Width, picture.Height) * 0.72;
        var layer = PictureLayer(picture, picture.Width * scale, picture.Height * scale, custom.Hotspot01);
        var result = (layer, custom.Hotspot01.X, custom.Hotspot01.Y);
        sprites[key] = result;
        return result;
    }

    private readonly Dictionary<string, RecordedCursorImageIndex?> recordedIndexes = [];

    /// <summary>
    /// A cursor kept as a picture when it was recorded (`image:&lt;id&gt;`, spec/06 ADR-116), in the 256 px square at 256 / 48 px
    /// per point (shrunk to fit above 48 pt) with its hotspot at the same fraction. Null for other kinds and missing pictures.
    /// </summary>
    public (RenderLayer Layer, double HotspotX, double HotspotY)? RecordedCursorSprite(string cursorType, string? packageDirectory)
    {
        if (packageDirectory is null || RecordedCursorImageIndex.ImageId(cursorType) is not { } id)
        {
            return null;
        }

        var telemetry = Path.Combine(packageDirectory, "recording", "telemetry");
        var key = $"recorded|{telemetry}|{id}";
        if (sprites.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (unusableCustomCursors.Contains(key))
        {
            return null;
        }

        if (!recordedIndexes.TryGetValue(telemetry, out var index))
        {
            index = RecordedCursorImageIndex.Load(telemetry);
            recordedIndexes[telemetry] = index;
        }

        var entry = index?.Images.Find(image => image.Id == id);
        ImageTexture? loaded = null;
        if (entry is { PointWidth: > 0, PointHeight: > 0 } && !Path.IsPathRooted(entry.File))
        {
            try
            {
                var path = Path.Combine(telemetry, entry.File);
                loaded = File.Exists(path) ? ImageTexture.Load(path, 1024) : null;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SharpGen.Runtime.SharpGenException)
            {
                loaded = null;
            }
        }

        if (entry is null || loaded is not { Width: > 0, Height: > 0 } picture)
        {
            unusableCustomCursors.Add(key);
            return null;
        }

        var fit = Math.Min(SpriteSize / entry.PointWidth, SpriteSize / entry.PointHeight);
        var pixelsPerPoint = Math.Min(SpriteSize / 48.0, fit);
        var layer = PictureLayer(picture, entry.PointWidth * pixelsPerPoint, entry.PointHeight * pixelsPerPoint, entry.Hotspot01);
        var result = (layer, entry.Hotspot01.X, entry.Hotspot01.Y);
        sprites[key] = result;
        return result;
    }

    /// <summary>A picture drawn into a 256 px layer at the given size, its hotspot on the same fraction of the square.</summary>
    private RenderLayer PictureLayer(ImageTexture picture, double drawnWidth, double drawnHeight, Point01 hotspot01)
    {
        var left = (float)(hotspot01.X * (SpriteSize - drawnWidth));
        var top = (float)(hotspot01.Y * (SpriteSize - drawnHeight));
        var layer = new RenderLayer(device, SpriteSize, SpriteSize);
        Draw(layer, () =>
        {
            var pinned = GCHandle.Alloc(picture.Pixels, GCHandleType.Pinned);
            try
            {
                using var bitmap = context.CreateBitmap(
                    new SizeI(picture.Width, picture.Height),
                    pinned.AddrOfPinnedObject(),
                    (uint)(picture.Width * 4),
                    new BitmapProperties1(new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied)));
                context.DrawBitmap(bitmap, new Rect(left, top, (float)drawnWidth, (float)drawnHeight), 1, Vortice.Direct2D1.InterpolationMode.HighQualityCubic, null, null);
            }
            finally
            {
                pinned.Free();
            }
        });
        return layer;
    }

    /// <summary>One turn of a wait or progress ring takes this long; Pixel's dot goes round in the same time (spec/06 ADR-117).</summary>
    public const double SpinnerTurnSeconds = 1.0;

    // Angles a ring is redrawn at: a quarter degree, finer than any frame shows.
    private const int SpinnerAngles = 1440;

    private sealed class Spinner(RenderLayer output, ID2D1CommandList[] rings, bool turns, Point01 center01, ID2D1Bitmap1? pointer, double hotspotX, double hotspotY, Vortice.Direct2D1.Effects.Shadow shadow) : IDisposable
    {
        public RenderLayer Output { get; } = output;
        public ID2D1CommandList[] Rings { get; } = rings;
        public bool Turns { get; } = turns;
        public Point01 Center01 { get; } = center01;
        public ID2D1Bitmap1? Pointer { get; } = pointer;
        public double HotspotX { get; } = hotspotX;
        public double HotspotY { get; } = hotspotY;
        public Vortice.Direct2D1.Effects.Shadow ShadowEffect { get; } = shadow;
        public long Frame { get; set; } = -1;

        public void Dispose()
        {
            ShadowEffect.Dispose();
            foreach (var ring in Rings)
            {
                ring.Dispose();
            }

            Pointer?.Dispose();
            Output.Dispose();
        }
    }

    private readonly Dictionary<string, Spinner?> spinners = [];

    /// <summary>
    /// A wait or progress cursor at a time in the video (spec/06 ADR-117): the theme pointer for progress (nothing for wait),
    /// the ring turned clockwise around its file hotspot at one turn per second (Pixel: the step for that time, unturned), and
    /// the sprite shadow added after turning. Null when the kind is neither, the theme has no ring, or every kind is the arrow.
    /// </summary>
    public (RenderLayer Layer, double HotspotX, double HotspotY)? SpinnerSprite(CursorConfig config, string cursorType, double timelineMs)
    {
        if (config.AlwaysUsePointer)
        {
            return null;
        }

        var kind = MapKind(cursorType);
        if (kind is not ("wait" or "progress"))
        {
            return null;
        }

        var theme = CursorSpriteName.NormalizeThemeId(config.ThemeId);
        var key = $"{theme}|{config.VariantId}|{kind}";
        if (!spinners.TryGetValue(key, out var spinner))
        {
            spinner = MakeSpinner(config, theme, kind, cursorType);
            spinners[key] = spinner;
        }

        if (spinner is null)
        {
            return null;
        }

        // The angle comes from the timeline time, so the export matches the preview and scrubbing lands on the same frame.
        var turns = Math.Max(0, timelineMs) / 1000.0 / SpinnerTurnSeconds;
        var frame = spinner.Turns
            ? (long)((turns - Math.Floor(turns)) * SpinnerAngles) % SpinnerAngles
            : (long)(turns * spinner.Rings.Length) % spinner.Rings.Length;
        if (frame != spinner.Frame)
        {
            DrawSpinner(spinner, frame);
            spinner.Frame = frame;
        }

        return (spinner.Output, spinner.HotspotX, spinner.HotspotY);
    }

    private Spinner? MakeSpinner(CursorConfig config, string theme, string kind, string cursorType)
    {
        var files = ThemeFiles(theme);
        var pointer = PointerFile(files, config.VariantId);
        (string Path, CursorSpriteName Name) Sprite(string spriteKind)
        {
            var match = files.Find(item => item.Name.Kind == spriteKind && pointer.Path is not null && item.Name.Variant == pointer.Name.Variant);
            return match.Path is not null ? match : files.Find(item => item.Name.Kind == spriteKind);
        }

        var steps = new List<string>();
        while (Sprite($"{kind}step{steps.Count}") is { Path: { } step })
        {
            steps.Add(step);
        }

        var ring = Sprite(kind + "spinner");
        if (steps.Count == 0 && ring.Path is null || CursorSprite(config, cursorType) is not { } whole)
        {
            return null;
        }

        var paths = steps.Count > 0 ? steps : [ring.Path!];
        var rings = new ID2D1CommandList[paths.Count];
        for (var i = 0; i < paths.Count; i++)
        {
            rings[i] = SvgCommands(paths[i]);
        }

        ID2D1Bitmap1? pointerBitmap = null;
        if (kind == "progress" && CursorSprite(config, "arrow") is { } arrow)
        {
            using var surface = arrow.Layer.Texture.QueryInterface<IDXGISurface>();
            pointerBitmap = context.CreateBitmapFromDxgiSurface(
                surface,
                new BitmapProperties1(new PixelFormat(arrow.Layer.Format, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.None));
        }

        // The sprite shadow of every cursor file: black at 50%, sigma 3 and 2.4 down in view box units.
        var shadow = new Vortice.Direct2D1.Effects.Shadow(context)
        {
            BlurStandardDeviation = 3 * SpriteSize / 100f,
            Color = new System.Numerics.Vector4(0, 0, 0, 0.5f)
        };
        return new Spinner(
            new RenderLayer(device, SpriteSize, SpriteSize),
            rings,
            steps.Count == 0,
            steps.Count > 0 ? new Point01(0.5, 0.5) : new Point01(ring.Name.HotspotX, ring.Name.HotspotY),
            pointerBitmap,
            whole.HotspotX,
            whole.HotspotY,
            shadow);
    }

    private void DrawSpinner(Spinner spinner, long frame)
    {
        var ring = spinner.Turns ? spinner.Rings[0] : spinner.Rings[frame];
        // Clockwise on screen, which is a positive angle with rows going down.
        var turn = spinner.Turns
            ? System.Numerics.Matrix3x2.CreateRotation(
                (float)(frame / (double)SpinnerAngles * 2 * Math.PI),
                new System.Numerics.Vector2((float)(spinner.Center01.X * SpriteSize), (float)(spinner.Center01.Y * SpriteSize)))
            : System.Numerics.Matrix3x2.Identity;
        Draw(spinner.Output, () =>
        {
            if (spinner.Pointer is { } pointer)
            {
                context.DrawImage(pointer);
            }

            // The blur is round, so blurring the turned ring is the shadow of the ring after turning; only the drop stays down.
            spinner.ShadowEffect.SetInput(0, ring, true);
            using (var shadow = spinner.ShadowEffect.Output)
            {
                context.Transform = turn * System.Numerics.Matrix3x2.CreateTranslation(0, 2.4f * SpriteSize / 100f);
                context.DrawImage(shadow);
            }

            context.Transform = turn;
            context.DrawImage(ring);
            context.Transform = System.Numerics.Matrix3x2.Identity;
        });
    }

    /// <summary>An SVG sprite recorded once as Direct2D commands, so it can be drawn turned without losing sharpness.</summary>
    private ID2D1CommandList SvgCommands(string path)
    {
        var list = context.CreateCommandList();
        context.Target = list;
        context.AntialiasMode = AntialiasMode.PerPrimitive;
        context.BeginDraw();
        using (var stream = MemoryStream(File.ReadAllBytes(path)))
        using (var svg = context.CreateSvgDocument(stream, new Size(100, 100)))
        {
            context.Transform = System.Numerics.Matrix3x2.CreateScale(SpriteSize / 100f);
            context.DrawSvgDocument(svg);
            context.Transform = System.Numerics.Matrix3x2.Identity;
        }

        context.EndDraw();
        context.Target = null;
        list.Close();
        return list;
    }

    /// <summary>Clears a layer and draws into it. Direct2D shares the device, so the compositor must not be mid-pass.</summary>
    public void Draw(RenderLayer layer, Action draw)
    {
        using var surface = layer.Texture.QueryInterface<IDXGISurface>();
        using var bitmap = context.CreateBitmapFromDxgiSurface(
            surface,
            new BitmapProperties1(new PixelFormat(layer.Format, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target | BitmapOptions.CannotDraw));
        context.Target = bitmap;
        context.AntialiasMode = AntialiasMode.PerPrimitive;
        context.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
        context.BeginDraw();
        context.Clear(new Color4(0, 0, 0, 0));
        draw();
        context.EndDraw();
        context.Target = null;
    }

    public void Dispose()
    {
        foreach (var spinner in spinners.Values)
        {
            spinner?.Dispose();
        }

        foreach (var sprite in sprites.Values)
        {
            sprite.Layer.Dispose();
        }

        writeFactory.Dispose();
        context.Dispose();
        d2dDevice.Dispose();
        factory.Dispose();
    }

    // Direct2D ignores SVG filters. Every cursor file uses the same one: black at 50%, stdDeviation 3, dy 2.4 (view box units).
    private void AddSvgDropShadow(RenderLayer layer, int size)
    {
        const double viewBoxScale = 2.56;
        var immediate = device.ImmediateContext;
        var pixels = ImageTexture.ReadBack(device, immediate, layer.Texture, size, size);
        var sigma = 3 * viewBoxScale;
        var radius = (int)Math.Ceiling(sigma * 3);
        var weights = new float[radius + 1];
        var total = 0f;
        for (var i = 0; i <= radius; i++)
        {
            weights[i] = (float)Math.Exp(-(i * i) / (2 * sigma * sigma));
            total += i == 0 ? weights[i] : 2 * weights[i];
        }

        var alpha = new float[size * size];
        var scratch = new float[size * size];
        for (var i = 0; i < alpha.Length; i++)
        {
            alpha[i] = pixels[i * 4 + 3] / 255f;
        }

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var sum = 0f;
                for (var k = -radius; k <= radius; k++)
                {
                    sum += alpha[y * size + Math.Clamp(x + k, 0, size - 1)] * weights[Math.Abs(k)];
                }

                scratch[y * size + x] = sum / total;
            }
        }

        var offset = (int)Math.Round(2.4 * viewBoxScale);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var sum = 0f;
                for (var k = -radius; k <= radius; k++)
                {
                    sum += scratch[Math.Clamp(y - offset + k, 0, size - 1) * size + x] * weights[Math.Abs(k)];
                }

                var shadow = sum / total * 0.5f;
                var o = (y * size + x) * 4;
                var keep = 1 - pixels[o + 3] / 255f;
                pixels[o + 3] = (byte)Math.Clamp(pixels[o + 3] + shadow * keep * 255f + 0.5f, 0, 255);
                pixels[o] = pixels[o];
            }
        }

        immediate.UpdateSubresource(pixels, layer.Texture, 0, (uint)(size * 4));
    }

    /// <summary>Recorded cursor kind to sprite kind, the same table as the macOS sprite provider (spec/02 §3.1, spec/06 ADR-115).</summary>
    public static string MapKind(string raw) => raw switch
    {
        "arrow" or "default" => "pointer",
        // Older recordings on both platforms wrote `pointer` for the hand (spec/06 ADR-73).
        "pointingHand" or "pointinghand" or "pointer" => "pointinghand",
        "iBeam" or "ibeam" or "ibeamstroke" => "ibeamstroke",
        "crosshair" or "cross" => "cross",
        "closedHand" or "closedhand" => "closedhand",
        "openHand" or "openhand" => "openhand",
        "resizeLeftRight" => "resizeew",
        "resizeUpDown" => "resizens",
        "resizeNWSE" => "resizenwse",
        "resizeNESW" => "resizenesw",
        "resizeN" or "resizeS" or "resizeE" or "resizeW" or "resizeNE" or "resizeNW" or "resizeSE" or "resizeSW" => raw.ToLowerInvariant(),
        "move" => "move",
        "notAllowed" => "notallowed",
        "wait" => "wait",
        "progress" => "progress",
        "help" => "help",
        "copy" => "copy",
        "link" => "link",
        "contextMenu" => "contextmenu",
        "zoomIn" => "zoomin",
        "zoomOut" => "zoomout",
        _ => "pointer"
    };

    /// <summary>
    /// Sprite to use when a theme does not draw a kind: the open hand becomes the closed one, a one-way resize arrow the two-way
    /// one on its axis; null means the arrow.
    /// </summary>
    private static string? FallbackSpriteKind(string kind) => kind switch
    {
        "openhand" => "closedhand",
        "resizee" or "resizew" => "resizeew",
        "resizen" or "resizes" => "resizens",
        "resizenw" or "resizese" => "resizenwse",
        "resizene" or "resizesw" => "resizenesw",
        _ => null
    };

    private static ComStream MemoryStream(byte[] data)
    {
        var pointer = SHCreateMemStream(data, (uint)data.Length);
        if (pointer == 0)
        {
            throw new InvalidOperationException("SHCreateMemStream failed.");
        }

        return new ComStream(pointer);
    }

    [DllImport("shlwapi.dll")]
    private static extern nint SHCreateMemStream(byte[] data, uint size);
}
