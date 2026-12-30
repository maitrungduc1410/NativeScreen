using System.Globalization;
using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using NativeScreen.Core;
using Windows.UI;

namespace NativeScreen.App;

/// <summary>
/// What the info button behind the video size opens: the sum that leads to the size, with a picture for the row under the
/// pointer, and why (spec/06 ADR-134). Port of ExportSizePopover.swift.
/// </summary>
internal sealed class ExportSizePopover : StackPanel
{
    private const double BoxWidth = 332;
    private const double BoxHeight = 100;
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(180);

    /// <summary>The row under the pointer. Each one has its own picture, no two look the same.</summary>
    private enum Part { None, Recording, Crop, AspectRatio, Padding, Sides, TopAndBottom, FullSize, Resize, Video }

    private readonly ProjectDocument document;
    private readonly ExportSettings settings;
    private readonly ExportSizeDetails details;
    private readonly string aspectRatio;
    private readonly bool fillsCanvas;
    private readonly bool hasEvenSpace;

    private readonly Canvas picture = new() { Width = BoxWidth, Height = BoxHeight, FlowDirection = FlowDirection.LeftToRight };
    // Drawn and moved by the compositor, all in one clock. As XAML elements the pieces moved in steps of whole pixels and
    // the clip ran ahead of them, so the border and the content came apart (spec/06 ADR-134).
    private readonly Canvas shapes = new() { Width = BoxWidth, Height = BoxHeight };
    private readonly Compositor compositor;
    private readonly CompositionEasingFunction easing;
    private readonly Piece space;
    private readonly Piece left;
    private readonly Piece right;
    private readonly Piece top;
    private readonly Piece bottom;
    private readonly Piece recording;
    private readonly Piece recordingLight;
    private readonly Piece outline;
    private readonly Piece before;
    private readonly StackPanel label = new() { Spacing = 2 };
    private Part hovered;

    /// <param name="useHevc">Changes the codec. Null when HEVC would not make a larger video on this PC.</param>
    public ExportSizePopover(ProjectDocument document, ExportSettings settings, ExportSizeDetails details, string aspectRatio, bool hasCamera, bool cameraOnly, Action? useHevc)
    {
        this.document = document;
        this.settings = settings;
        this.details = details;
        this.aspectRatio = aspectRatio;
        fillsCanvas = cameraOnly && document.Camera.CameraOnlyFraming.FillsCanvas();
        // In a split screen or a device frame the space around the recording is not the same on both sides.
        var isSplit = document.Camera.Enabled && hasCamera && !cameraOnly && document.Camera.LayoutMode == CameraLayoutMode.SplitScreen;
        hasEvenSpace = !isSplit && (!document.FrameStyle.DeviceMockup.Enabled || cameraOnly);

        Width = BoxWidth;
        Spacing = 14;
        Children.Add(Ui.Text("How this size is calculated", 14, "Ink95", true));
        compositor = ElementCompositionPreview.GetElementVisual(shapes).Compositor;
        easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0, 0), new Vector2(0.58f, 1));
        var video = compositor.CreateShapeVisual();
        video.Size = new Vector2((float)BoxWidth, (float)BoxHeight);
        var lines = compositor.CreateShapeVisual();
        lines.Size = video.Size;
        space = Add(video, 5, Accent);
        left = Add(video, 0, Accent);
        right = Add(video, 0, Accent);
        top = Add(video, 0, Accent);
        bottom = Add(video, 0, Accent);
        recording = Add(video, 3, AppTheme.Current == ElementTheme.Light ? Color.FromArgb(255, 204, 201, 224) : Color.FromArgb(255, 69, 66, 92));
        recordingLight = Add(video, 3, Accent);
        // The same shape as the space, so everything inside is cut exactly at the edge of the video.
        video.Clip = compositor.CreateGeometricClip(space.Geometry);
        outline = Add(lines, 5, Accent, isLine: true);
        before = Add(lines, 5, ((SolidColorBrush)Ui.Pal("Ink60")).Color, isLine: true);
        before.Shape.StrokeDashArray.Add(4);
        before.Shape.StrokeDashArray.Add(3);
        var layers = compositor.CreateContainerVisual();
        layers.Children.InsertAtTop(video);
        layers.Children.InsertAtTop(lines);
        ElementCompositionPreview.SetElementChildVisual(shapes, layers);
        picture.Children.Add(shapes);
        picture.Children.Add(label);
        // The scale of the monitor is known only now.
        picture.Loaded += (_, _) => Draw(moves: false);

        A11y.Decorative(picture);
        Children.Add(picture);
        Children.Add(Sum());
        Children.Add(Explanation(useHevc));
        Draw(moves: false);
    }

    private static readonly Color Accent = Color.FromArgb(255, 112, 87, 250);

    private sealed record Piece(CompositionSpriteShape Shape, CompositionRoundedRectangleGeometry Geometry, CompositionColorBrush Ink, Color Color, float Radius);

    private Piece Add(ShapeVisual visual, float radius, Color color, bool isLine = false)
    {
        var geometry = compositor.CreateRoundedRectangleGeometry();
        geometry.CornerRadius = new Vector2(radius);
        var ink = compositor.CreateColorBrush(Color.FromArgb(0, color.R, color.G, color.B));
        var shape = compositor.CreateSpriteShape(geometry);
        if (isLine)
        {
            shape.StrokeBrush = ink;
        }
        else
        {
            shape.FillBrush = ink;
        }

        visual.Shapes.Add(shape);
        return new Piece(shape, geometry, ink, color, radius);
    }

    // MARK: Rows

    /// <summary>From top to bottom: the recording, what is added around it, the resize, the video.</summary>
    private StackPanel Sum()
    {
        var rows = new StackPanel { Margin = new Thickness(-8, 0, -8, 0) };
        rows.Children.Add(Row("Your recording", Pixels(details.Recording), Part.Recording));
        if (details.Picture != details.Recording)
        {
            rows.Children.Add(Row("After crop", Pixels(details.Picture), Part.Crop));
        }

        rows.Children.Add(Row("Aspect ratio", aspectRatio, Part.AspectRatio));
        rows.Children.Add(Row("Padding", PaddingLabel(), Part.Padding));
        if (hasEvenSpace)
        {
            if (SpaceBeside > 0)
            {
                rows.Children.Add(Row("Left and right", Twice(SpaceBeside), Part.Sides, nested: true));
            }

            if (SpaceAbove > 0)
            {
                rows.Children.Add(Row("Top and bottom", Twice(SpaceAbove), Part.TopAndBottom, nested: true));
            }
        }

        if (!details.KeepsPixels)
        {
            rows.Children.Add(Row("Full size", Pixels(details.FullSize), Part.FullSize));
            rows.Children.Add(Row(details.Scale < 1 ? "Reduced to" : "Enlarged to", Percent(details.Scale), Part.Resize));
        }

        rows.Children.Add(new Border { Height = 1, Background = Ui.Pal("Ink10"), Margin = new Thickness(8, 5, 8, 5) });
        rows.Children.Add(Row("Final video", Pixels(details.Output), Part.Video, strong: true));
        return rows;
    }

    private Grid Row(string title, string value, Part part, bool strong = false, bool nested = false)
    {
        // The transparent fill makes the whole row react to the pointer.
        var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(nested ? 22 : 8, 4, 8, 4), CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Colors.Transparent) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var name = Ui.Text(title, 12.5, strong ? "Ink95" : "Ink60", strong);
        var amount = Ui.Text(value, 12.5, strong ? "Ink95" : "Ink88", strong);
        amount.TextWrapping = TextWrapping.NoWrap;
        amount.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(amount, 1);
        row.Children.Add(name);
        row.Children.Add(amount);
        row.PointerEntered += (_, _) =>
        {
            row.Background = Ui.Pal("Ink07");
            name.Foreground = amount.Foreground = Ui.Pal("Ink95");
            hovered = part;
            Draw(moves: true);
        };
        void Leave()
        {
            row.Background = new SolidColorBrush(Colors.Transparent);
            name.Foreground = Ui.Pal(strong ? "Ink95" : "Ink60");
            amount.Foreground = Ui.Pal(strong ? "Ink95" : "Ink88");
            // The pointer can enter the next row before it leaves this one.
            if (hovered == part)
            {
                hovered = Part.None;
                Draw(moves: true);
            }
        }

        row.PointerExited += (_, _) => Leave();
        row.PointerCanceled += (_, _) => Leave();
        return row;
    }

    // MARK: Picture

    private readonly record struct Box(double X, double Y, double Width, double Height)
    {
        public double Right => X + Width;
        public double Bottom => Y + Height;

        public static Box Centered(double width, double height) => new((BoxWidth - width) / 2, (BoxHeight - height) / 2, width, height);

        /// <summary>With its edges on whole pixels of the screen, so they are sharp once the motion ends.</summary>
        public Box Snapped(double scale)
        {
            var (x, y) = (Math.Round(X * scale) / scale, Math.Round(Y * scale) / scale);
            return new Box(x, y, Math.Round(Right * scale) / scale - x, Math.Round(Bottom * scale) / scale - y);
        }

        public Box Inset(double amount) => new(X + amount, Y + amount, Math.Max(0, Width - 2 * amount), Math.Max(0, Height - 2 * amount));
    }

    /// <summary>
    /// The video with the recording in it, in the real proportions. The size before the resize and the final one share a
    /// scale, so the resize is visible.
    /// </summary>
    private void Draw(bool moves)
    {
        var (full, output) = (details.FullSize, details.Output);
        var unit = Math.Min(BoxWidth / Math.Max(full.Width, output.Width), BoxHeight / Math.Max(full.Height, output.Height));
        var fullFrame = Box.Centered(full.Width * unit, full.Height * unit);
        var outputFrame = Box.Centered(output.Width * unit, output.Height * unit);
        // Before the crop there is only the recording.
        var isUncropped = hovered == Part.Recording && details.Picture != details.Recording;
        var fit = Math.Min(BoxWidth / details.Recording.Width, BoxHeight / details.Recording.Height);
        var frame = isUncropped ? Box.Centered(details.Recording.Width * fit, details.Recording.Height * fit)
            : hovered is Part.Resize or Part.Video ? outputFrame
            : hovered == Part.FullSize || details.Scale < 1 ? fullFrame
            : outputFrame;
        var inner = frame;
        if (!isUncropped)
        {
            // A picture that fills the canvas can be larger than the video.
            var screen = details.ScreenRect;
            var left = Math.Clamp(screen.X / output.Width, 0, 1);
            var top = Math.Clamp(screen.Y / output.Height, 0, 1);
            var right = Math.Clamp((screen.X + screen.Width) / output.Width, left, 1);
            var bottom = Math.Clamp((screen.Y + screen.Height) / output.Height, top, 1);
            inner = new Box(frame.X + left * frame.Width, frame.Y + top * frame.Height, (right - left) * frame.Width, (bottom - top) * frame.Height);
        }

        var pixels = picture.XamlRoot?.RasterizationScale ?? 1;
        (frame, inner, fullFrame) = (frame.Snapped(pixels), inner.Snapped(pixels), fullFrame.Snapped(pixels));
        var isRecordingLit = hovered is Part.Recording or Part.Crop or Part.FullSize;
        var isSpaceLit = hovered is Part.Padding or Part.FullSize;
        // The final video is one piece, the ratio is only an outline.
        var showsRecording = hovered is not (Part.Video or Part.AspectRatio);

        moves &= !A11y.ReduceMotion;
        Place(space, frame, hovered == Part.AspectRatio ? 0.06 : hovered == Part.Video ? 0.85 : isSpaceLit ? 0.70 : 0.20, moves);
        var beside = hovered == Part.Sides ? 0.70 : 0;
        var above = hovered == Part.TopAndBottom ? 0.70 : 0;
        Place(left, frame with { Width = inner.X - frame.X }, beside, moves);
        Place(right, frame with { X = inner.Right, Width = frame.Right - inner.Right }, beside, moves);
        Place(top, frame with { Height = inner.Y - frame.Y }, above, moves);
        Place(bottom, frame with { Y = inner.Bottom, Height = frame.Bottom - inner.Bottom }, above, moves);
        Place(recording, inner, showsRecording ? 1 : 0, moves);
        Place(recordingLight, inner, showsRecording && isRecordingLit ? 0.70 : 0, moves);
        PlaceLine(outline, frame, hovered == Part.AspectRatio ? 2 : 1, hovered == Part.AspectRatio ? 1 : 0.80, moves);
        PlaceLine(before, fullFrame, 1, hovered == Part.Resize ? before.Color.A / 255.0 : 0, moves);

        var area = showsRecording && hovered != Part.FullSize ? inner : frame;
        PlaceLabel(area, frame, hovered == Part.Resize ? Math.Max(frame.Width, fullFrame.Width) : frame.Width, isRecordingLit || hovered == Part.Video);
    }

    private void Place(Piece piece, Box box, double opacity, bool moves)
    {
        Move(piece.Geometry, "Offset", new Vector2((float)box.X, (float)box.Y), moves);
        Move(piece.Geometry, "Size", new Vector2((float)Math.Max(0, box.Width), (float)Math.Max(0, box.Height)), moves);
        var color = Color.FromArgb((byte)Math.Round(opacity * 255), piece.Color.R, piece.Color.G, piece.Color.B);
        if (moves)
        {
            var animation = compositor.CreateColorKeyFrameAnimation();
            animation.InsertKeyFrame(1, color, easing);
            animation.Duration = Duration;
            piece.Ink.StartAnimation("Color", animation);
        }
        else
        {
            piece.Ink.StopAnimation("Color");
            piece.Ink.Color = color;
        }
    }

    /// <summary>A line inside the edge of the box. The compositor draws lines centered on it.</summary>
    private void PlaceLine(Piece piece, Box box, double thickness, double opacity, bool moves)
    {
        piece.Shape.StrokeThickness = (float)thickness;
        piece.Geometry.CornerRadius = new Vector2(piece.Radius - (float)thickness / 2);
        Place(piece, box.Inset(thickness / 2), opacity, moves);
    }

    private void Move(CompositionRoundedRectangleGeometry geometry, string property, Vector2 value, bool moves)
    {
        if (moves)
        {
            // Starts where the piece is now, also in the middle of another motion.
            var animation = compositor.CreateVector2KeyFrameAnimation();
            animation.InsertKeyFrame(1, value, easing);
            animation.Duration = Duration;
            geometry.StartAnimation(property, animation);
            return;
        }

        geometry.StopAnimation(property);
        if (property == "Offset")
        {
            geometry.Offset = value;
        }
        else
        {
            geometry.Size = value;
        }
    }

    /// <summary>
    /// Measures the real text, so it holds for every language: inside, inside with the title on two lines, else on the right.
    /// The number never wraps.
    /// </summary>
    private void PlaceLabel(Box area, Box frame, double takenWidth, bool onAccent)
    {
        var (title, value) = LabelTexts();
        title = title is null ? null : Loc.T(title);
        foreach (var text in new[] { title, title is null ? null : BrokenInTwo(title) }.Distinct())
        {
            Fill(text, value, onAccent ? new SolidColorBrush(Colors.White) : Ui.Pal("Ink88"), TextAlignment.Center, double.PositiveInfinity, 1);
            if (label.DesiredSize.Width <= area.Width - 12 && label.DesiredSize.Height <= area.Height - 4)
            {
                Put(area.X + (area.Width - label.DesiredSize.Width) / 2, area.Y + (area.Height - label.DesiredSize.Height) / 2);
                return;
            }
        }

        // A narrow recording in a wide video has no room on the right either.
        var beside = (BoxWidth - takenWidth) / 2 - 12;
        var isBeside = beside >= 60;
        var room = isBeside ? beside : Math.Max(1, frame.Width - 8);
        var alignment = isBeside ? TextAlignment.Left : TextAlignment.Center;
        Fill(null, value, Ui.Pal("Ink88"), alignment, double.PositiveInfinity, 1);
        Fill(title, value, Ui.Pal("Ink88"), alignment, room, value is null ? 1 : Math.Clamp(room / Math.Max(1, label.DesiredSize.Width), 0.7, 1));
        Put(isBeside ? (BoxWidth + takenWidth) / 2 + 12 : (BoxWidth - label.DesiredSize.Width) / 2, (BoxHeight - label.DesiredSize.Height) / 2);

        void Put(double x, double y)
        {
            Canvas.SetLeft(label, x);
            Canvas.SetTop(label, y);
        }
    }

    private void Fill(string? title, string? value, Brush ink, TextAlignment alignment, double width, double scale)
    {
        label.Children.Clear();
        foreach (var text in new[] { title, value })
        {
            if (text is not null)
            {
                label.Children.Add(new TextBlock
                {
                    Text = text,
                    FontSize = 12.5 * scale,
                    FontWeight = Microsoft.UI.Text.FontWeights.Medium,
                    Foreground = ink,
                    TextAlignment = alignment,
                    TextWrapping = ReferenceEquals(text, value) || double.IsInfinity(width) ? TextWrapping.NoWrap : TextWrapping.Wrap,
                    MaxWidth = width
                });
            }
        }

        label.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
    }

    /// <summary>Repeats the value of the row, so the picture says what it shows.</summary>
    private (string? Title, string? Value) LabelTexts() => hovered switch
    {
        Part.Recording => ("Your recording", Pixels(details.Recording)),
        Part.Crop => ("After crop", Pixels(details.Picture)),
        Part.AspectRatio => (null, aspectRatio),
        Part.FullSize => ("Full size", Pixels(details.FullSize)),
        Part.Resize => (null, Percent(details.Scale)),
        Part.Video => ("Final video", Pixels(details.Output)),
        Part.Padding or Part.Sides or Part.TopAndBottom => ("Your recording", null),
        _ => ("Your recording", details.KeepsPixels ? null : Percent(details.Scale))
    };

    /// <summary>The text with a line break at the space closest to its middle.</summary>
    private static string BrokenInTwo(string text)
    {
        var spaces = Enumerable.Range(0, text.Length).Where(index => text[index] == ' ').ToList();
        if (spaces.Count == 0)
        {
            return text;
        }

        var space = spaces.MinBy(index => Math.Abs(index - text.Length / 2.0));
        return text[..space] + "\n" + text[(space + 1)..];
    }

    // MARK: Texts

    private StackPanel Explanation(Action? useHevc)
    {
        var texts = new StackPanel { Spacing = 8 };
        foreach (var text in Reasons())
        {
            texts.Children.Add(Ui.Text(text, 12.5, "Ink60"));
        }

        if (useHevc is not null)
        {
            // Side by side: a taller popover has no room below the button and would cover the panel.
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(Ui.Text("HEVC allows a larger video, but not every player can open it.", 12.5, "Ink60"));
            var button = Ui.Option("Use HEVC", true, useHevc);
            button.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(button, 1);
            row.Children.Add(button);
            texts.Children.Add(row);
        }

        return texts;
    }

    private List<string> Reasons()
    {
        var resolution = Loc.T(ExportSettings.ResolutionLabel(settings.ResolutionHeight));
        if (details.Rule == ExportSizeRule.KeptOwnSize)
        {
            return
            [
                Loc.F("The recording is only slightly smaller than %@, so it keeps its own size.", resolution),
                Loc.F("Filling %@ would enlarge it by %@ and make text a little soft.", resolution, Percent(details.InsteadOf.Height / (double)details.Picture.Height - 1))
            ];
        }

        if (details.Rule == ExportSizeRule.Limited)
        {
            var format = settings.Format == ExportFormat.Gif ? "GIF" : settings.Mp4Codec == Mp4CodecOption.H265 ? "HEVC" : "H.264";
            return [Loc.F("The full size has more pixels than %@ allows, so the whole video is reduced to %@, including your recording.", format, Percent(details.Scale))];
        }

        if (details.KeepsPixels)
        {
            List<string> texts = [Loc.T("Every pixel of your recording is kept, so text stays as sharp as it was recorded.")];
            if (details.Output.Width > details.Picture.Width || details.Output.Height > details.Picture.Height)
            {
                texts.Add(Loc.T("The space around the recording is added to it, so the video is larger than the recording."));
            }

            return texts;
        }

        return
        [
            Loc.F(details.Scale > 1
                ? "To fill %@, the recording is enlarged to %@. Text can look a little soft."
                : "To fit into %@, the recording is reduced to %@. Small text can look less sharp.", resolution, Percent(details.Scale)),
            Loc.T("Choose Original to keep every pixel of your recording.")
        ];
    }

    // What is added on each side, in pixels of the recording, before any resize.
    private double SpaceBeside => (details.FullSize.Width - details.Picture.Width) / 2.0;

    private double SpaceAbove => (details.FullSize.Height - details.Picture.Height) / 2.0;

    private string PaddingLabel()
    {
        var ratio = fillsCanvas ? 0 : document.Canvas.PaddingRatio;
        var shorter = Math.Min(details.Picture.Width, details.Picture.Height);
        // A recording turned against the aspect ratio gets its padding from the longer side.
        return ratio > 0.0005 && hasEvenSpace && Math.Abs(Math.Min(SpaceBeside, SpaceAbove) - shorter * ratio) < 1.5
            ? Loc.F("%@ of the shorter side", Percent(ratio))
            : Percent(ratio);
    }

    private static string Twice(double space) => $"2 × {space.ToString("#,0.#", CultureInfo.CurrentCulture)}px";

    private static string Pixels((int Width, int Height) size) => $"{size.Width.ToString("N0", CultureInfo.CurrentCulture)} × {size.Height.ToString("N0", CultureInfo.CurrentCulture)}";

    private static string Percent(double value) => value.ToString("P0", CultureInfo.CurrentCulture);
}
