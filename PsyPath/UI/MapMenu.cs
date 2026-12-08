using Microsoft.Maui.Controls.Shapes;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
#if ANDROID
using Microsoft.Maui.Platform;
#endif

namespace PsyPath.UI;

internal sealed class MapPalette
{
    public static readonly Color SeaBubble = Color.FromArgb("#4A2E4F");
    public static readonly Color SeaWater = Color.FromArgb("#DFB2DC");
    static readonly Color[] SeaTabs =
    [
        Color.FromArgb("#8C3B72"), Color.FromArgb("#EB8A8E"),
        SeaWater, Color.FromArgb("#F4A9A8")
    ];

    public static MapPalette Sea { get; } = new();

    public Color Ink { get; }
    public Color Muted { get; }
    public Color Primary { get; }
    public Color OnWater { get; }
    public Color Surface { get; }
    public Color Glass { get; }
    public Color Outline { get; }
    public Color Navigation { get; }
    public Color Track { get; }
    public Color ProgressEnd { get; }

    MapPalette()
    {
        Ink = Color.FromArgb("#241820");
        Muted = Color.FromArgb("#543E4B");
        Primary = Color.FromArgb("#6E235C");
        OnWater = Color.FromArgb("#51203F");
        Surface = Colors.White;
        Glass = Pal.Surface(Surface, .25f);
        Navigation = Pal.Surface(Surface, .35f);
        Outline = Colors.White.WithAlpha(.50f);
        Track = Pal.Surface(Surface, .80f);
        ProgressEnd = SeaTabs[1];
    }

    public MapPalette(Theme theme)
    {
        Ink = OnWater = theme.Ink;
        Muted = theme.Ink2;
        Primary = theme.Primary;
        Surface = theme.Paper;
        Glass = Pal.Surface(Surface, theme.Dark ? .90f : .25f);
        Navigation = Pal.Surface(Surface, theme.Dark ? .92f : .35f);
        Outline = theme.Line.WithAlpha(.85f);
        Track = Pal.Surface(Surface, .80f);
        ProgressEnd = theme.Link;
    }

    public (Color Fill, Color Ink) SeaTab(int index) => (SeaTabs[index], index == 0 ? Colors.White : Ink);

    public Border Pill(View content, Color? color = null) => new()
    {
        Content = content,
        BackgroundColor = color ?? Glass,
        Stroke = new SolidColorBrush(Outline),
        StrokeThickness = 1,
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(28) }
    };
}

internal static class MapMenu
{
    public static Label Label(string value, double size, Color color, string font = "MapLabel",
        double spacing = 0)
    {
        var label = Ui.Text(value, size, color, true, TextAlignment.Center);
        label.FontFamily = font;
        label.CharacterSpacing = spacing;
        label.VerticalTextAlignment = TextAlignment.Center;
        return label;
    }
}

internal sealed class ProgressRing(Color color, double radius, double progress) : SKCanvasView
{
    // Размер задаёт плашка. Холст только рисует контур поверх неё.
    protected override Size MeasureOverride(double widthConstraint, double heightConstraint) => Size.Zero;

    public static Grid Wrap(Border title, int passed, int total, Color color, double radius)
    {
        var host = new Grid();
        host.Children.Add(title);
        if (passed > 0 && total > 0)
            host.Children.Add(new ProgressRing(color, radius, Math.Clamp((double)passed / total, 0, 1))
            {
                InputTransparent = true
            });
        return host;
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        if (Width <= 0) return;
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var scale = e.Info.Width / (float)Width;
        using var paint = new SKPaint
        {
            Color = new SKColor((byte)(color.Red * 255), (byte)(color.Green * 255), (byte)(color.Blue * 255)),
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f * scale, StrokeCap = SKStrokeCap.Round
        };
        float left = paint.StrokeWidth / 2, top = left;
        float right = e.Info.Width - left, bottom = e.Info.Height - top;
        if (right <= left || bottom <= top) return;
        float center = (left + right) / 2;
        float r = Math.Min((float)radius * scale, Math.Min(right - left, bottom - top) / 2);
        using var outline = new SKPath();
        outline.MoveTo(center, top);
        outline.LineTo(right - r, top);
        outline.ArcTo(new SKRect(right - r * 2, top, right, top + r * 2), -90, 90, false);
        outline.LineTo(right, bottom - r);
        outline.ArcTo(new SKRect(right - r * 2, bottom - r * 2, right, bottom), 0, 90, false);
        outline.LineTo(left + r, bottom);
        outline.ArcTo(new SKRect(left, bottom - r * 2, left + r * 2, bottom), 90, 90, false);
        outline.LineTo(left, top + r);
        outline.ArcTo(new SKRect(left, top, left + r * 2, top + r * 2), 180, 90, false);
        outline.Close();
        if (progress >= 1)
        {
            canvas.DrawPath(outline, paint);
            return;
        }
        using var measure = new SKPathMeasure(outline);
        using var segment = new SKPath();
        if (measure.GetSegment(0, (float)progress * measure.Length, segment, true))
            canvas.DrawPath(segment, paint);
    }
}

// Слои двигаются внутри неподвижной области нажатия с нативной семантикой кнопки.
internal sealed class MenuButton : Grid
{
    static readonly Easing Release = new(t => 1 - Math.Pow(1 - t, 3));
    static readonly Easing Hover = new(t => 1 + 1.5 * Math.Pow(t - 1, 3) + 0.5 * Math.Pow(t - 1, 2));
    readonly Button target;

    public event Action<bool>? HoverChanged;

    public MenuButton(Border face, string name, Action click, Color accent, double radius = 28, double hitHeight = 48,
        bool raised = false, Thickness padding = default)
    {
        MinimumHeightRequest = hitHeight;
        target = MakeTarget(name, hitHeight);
        target.Clicked += (_, _) => click();
        var layers = new Grid { InputTransparent = true, Margin = padding };
        AutomationProperties.SetExcludedWithChildren(layers, true);
        if (raised) AddDepth(layers, face, radius);
        layers.Children.Add(face);
        Children.Add(layers);
        Children.Add(target);
        ConnectHover();
        var outline = new Border
        {
            Stroke = new SolidColorBrush(accent), StrokeThickness = 2,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(radius) },
            InputTransparent = true, IsVisible = false
        };
        Children.Add(outline);
        target.Focused += (_, _) => outline.IsVisible = true;
        target.Unfocused += (_, _) => outline.IsVisible = false;
    }

    void AddDepth(Grid layers, Border face, double radius)
    {
        var shade = new RoundRectangle { CornerRadius = new CornerRadius(radius), Fill = Colors.Black.WithAlpha(.18f) };
        var edge = new RoundRectangle { CornerRadius = new CornerRadius(radius), TranslationY = 4 };
        layers.Children.Add(shade);
        layers.Children.Add(edge);
        bool hovered = false, pressed = false, opaque = false;

        void Move(uint duration, Easing easing)
        {
            face.AbortAnimation("buttonDepth");
            double front = !opaque ? 0 : pressed ? 4 : hovered ? 2 : 0;
            double shadow = !opaque ? 0 : pressed ? 5 : hovered ? 7 : 6;
            if (!opaque || duration == 0 || Anim.Reduced)
            {
                face.TranslationY = front;
                shade.TranslationY = shadow;
                return;
            }
            var depth = new Animation();
            depth.Add(0, 1, new Animation(y => face.TranslationY = y, face.TranslationY, front));
            depth.Add(0, 1, new Animation(y => shade.TranslationY = y, shade.TranslationY, shadow));
            depth.Commit(face, "buttonDepth", 16, duration, easing);
        }

        void SetDepth()
        {
            var fill = face.BackgroundColor;
            opaque = fill?.Alpha == 1 && target.IsEnabled;
            edge.IsVisible = shade.IsVisible = opaque;
            if (opaque)
            {
                var middle = new Color(fill!.Red * .76f, fill.Green * .76f, fill.Blue * .76f);
                var sides = new Color(fill.Red * .62f, fill.Green * .62f, fill.Blue * .62f);
                edge.Fill = new LinearGradientBrush(new GradientStopCollection
                {
                    new(sides, 0), new(middle, .08f), new(middle, .92f), new(sides, 1)
                }, new Point(0, 0), new Point(1, 0));
            }
            Move(0, Easing.Linear);
        }

        target.Pressed += (_, _) => { pressed = true; Move(34, Easing.Linear); };
        target.Released += (_, _) => { pressed = false; Move(360, Release); };
        target.Unfocused += (_, _) => { pressed = false; Move(160, Release); };
        target.Unloaded += (_, _) => { pressed = hovered = false; Move(0, Easing.Linear); };
        target.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(IsEnabled)) return;
            pressed = false;
            SetDepth();
        };
        face.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(BackgroundColor)) SetDepth();
        };
        HoverChanged += value =>
        {
            hovered = value;
            if (!pressed) Move(value ? 200u : 300u, value ? Hover : Release);
        };
        SetDepth();
    }

    void ConnectHover()
    {
#if ANDROID
        // PointerGestureRecognizer на Android подключает свой Touch-обработчик к Button.
        // Hover слушаем отдельно, чтобы ButtonHandler получал касания и нажатия.
        void OnHover(object? sender, Android.Views.View.HoverEventArgs args)
        {
            switch (args.Event?.ActionMasked)
            {
                case Android.Views.MotionEventActions.HoverEnter:
                    HoverChanged?.Invoke(true);
                    break;
                case Android.Views.MotionEventActions.HoverExit:
                    HoverChanged?.Invoke(false);
                    break;
            }
            args.Handled = false;
        }
        target.HandlerChanging += (_, args) =>
        {
            if (args.OldHandler?.PlatformView is Android.Views.View view) view.Hover -= OnHover;
        };
        target.HandlerChanged += (_, _) =>
        {
            if (target.Handler?.PlatformView is Android.Views.View view) view.Hover += OnHover;
        };
#else
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => HoverChanged?.Invoke(true);
        pointer.PointerExited += (_, _) => HoverChanged?.Invoke(false);
        GestureRecognizers.Add(pointer);
#endif
    }

    static Button MakeTarget(string name, double hitHeight)
    {
        var button = new Button { BackgroundColor = Colors.Transparent, Padding = 0, MinimumHeightRequest = hitHeight };
        SemanticProperties.SetDescription(button, name);
#if ANDROID
        button.HandlerChanged += (_, _) =>
        {
            if (button.Handler?.PlatformView is Google.Android.Material.Button.MaterialButton view)
            {
                view.SetMinWidth(0);
                view.SetMinimumWidth(0);
                view.SetMinHeight(0);
                view.SetMinimumHeight(0);
                view.StateListAnimator = null;
                view.RippleColor = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
            }
        };
#endif
        return button;
    }

    public void SetDescription(string description) => SemanticProperties.SetDescription(target, description);
    public void SetHint(string hint) => SemanticProperties.SetHint(target, hint);

    public void SetSelected()
    {
#if ANDROID
        void Select() { if (target.Handler?.PlatformView is Android.Views.View view) view.Selected = true; }
        target.HandlerChanged += (_, _) => Select();
        Select();
#endif
    }
}

internal sealed class MapTabBar : Border
{
    const string SelectionAnimation = "tabSelection";
    const double CompactWidth = 48;
    const double IconSize = 22;
    const double LabelSpacing = 6;
    readonly Grid row = new() { ColumnSpacing = 3 };
    readonly (RoundRectangle Highlight, HorizontalStackLayout Content, Label Title)[] faces;
    readonly double[] expansion;
    double[]? pendingExpansion;

    public int SelectedIndex { get; }

    public MapTabBar((string Title, string Icon, Type Page)[] tabs, Type activePage, MapPalette palette, bool sea,
        Action<int, double[]> select)
    {
        BackgroundColor = palette.Navigation;
        Stroke = new SolidColorBrush(palette.Outline);
        StrokeThickness = 1;
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(36) };
        Padding = new Thickness(5);
        MaximumWidthRequest = 608;
        HorizontalOptions = LayoutOptions.Fill;

        SelectedIndex = Math.Max(0, Array.FindIndex(tabs, tab => tab.Page == activePage));
        expansion = new double[tabs.Length];
        expansion[SelectedIndex] = 1;
        faces = new (RoundRectangle, HorizontalStackLayout, Label)[tabs.Length];
        for (int i = 0; i < tabs.Length; i++)
        {
            var (title, asset, _) = tabs[i];
            bool selected = i == SelectedIndex;
            int index = i;
            var icon = new Image
            {
                Source = asset, WidthRequest = IconSize, HeightRequest = IconSize,
                VerticalOptions = LayoutOptions.Center
            };
            var label = MapMenu.Label(title, 13, palette.Ink, "BodyBold");
            label.MaxLines = 1;
            label.LineBreakMode = LineBreakMode.TailTruncation;
            label.IsVisible = false;
            var content = new HorizontalStackLayout
            {
                HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
                Children = { icon, label }
            };
            var highlight = new RoundRectangle
            {
                Fill = new SolidColorBrush(sea
                    ? Pal.Surface(palette.SeaTab(i).Fill, .50f)
                    : Pal.Surface(palette.Primary, .26f)),
                Stroke = new SolidColorBrush(palette.Primary.WithAlpha(.52f)),
                StrokeThickness = 1,
                CornerRadius = new CornerRadius(24),
                Margin = new Thickness(2),
                Opacity = expansion[i]
            };
            faces[i] = (highlight, content, label);
            var layers = new Grid { IsClippedToBounds = true, Children = { highlight, content } };
            var face = new Border { Content = layers, StrokeThickness = 0 };
            var button = new MenuButton(face, title, () =>
            {
                if (!selected) select(index, (double[])expansion.Clone());
            }, palette.Primary, radius: 24);
            Color ink = sea ? palette.Ink : selected ? palette.Primary : palette.Muted;
            void SetTint(bool hovered)
            {
                var tint = !sea && hovered && !selected ? palette.Ink : ink;
#if ANDROID
                if (icon.Handler?.PlatformView is Android.Widget.ImageView image)
                    image.SetColorFilter(tint.ToPlatform());
#endif
            }
            icon.HandlerChanged += (_, _) => SetTint(false);
            button.HoverChanged += SetTint;
            icon.Unloaded += (_, _) => SetTint(false);
            if (selected) button.SetSelected();
            row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Grid.SetColumn(button, i);
            row.Children.Add(button);
        }
        Content = row;
        row.SizeChanged += (_, _) =>
        {
            LayoutTabs();
            StartWhenReady();
        };
        row.Loaded += (_, _) => StartWhenReady();
        Unloaded += (_, _) =>
        {
            pendingExpansion = null;
            row.AbortAnimation(SelectionAnimation);
            SetExpansion(expansion, 1);
        };
    }

    public void AnimateFrom(double[] previous)
    {
        row.AbortAnimation(SelectionAnimation);
        bool animate = !Anim.Reduced && previous[SelectedIndex] < .99;
        pendingExpansion = animate ? previous : null;
        SetExpansion(previous, animate ? 0 : 1);
        StartWhenReady();
    }

    void StartWhenReady()
    {
        if (pendingExpansion is not { } previous || !row.IsLoaded || row.Width <= 0) return;
        pendingExpansion = null;
        new Animation(progress => SetExpansion(previous, progress))
            .Commit(row, SelectionAnimation, 16, 260, Easing.CubicOut);
    }

    void SetExpansion(double[] previous, double progress)
    {
        for (int i = 0; i < expansion.Length; i++)
        {
            double target = i == SelectedIndex ? 1 : 0;
            expansion[i] = previous[i] + (target - previous[i]) * progress;
        }
        LayoutTabs();
    }

    void LayoutTabs()
    {
        if (row.Width <= 0) return;
        double width = Math.Max(0, row.Width - row.ColumnSpacing * (faces.Length - 1));
        double extra = Math.Clamp(width - CompactWidth * faces.Length, 0, 120);
        double compact = (width - extra) / faces.Length;
        double labelWidth = Math.Max(0, compact + extra - IconSize - LabelSpacing - 12);
        for (int i = 0; i < faces.Length; i++)
        {
            double open = expansion[i];
            double tabWidth = compact + extra * open;
            row.ColumnDefinitions[i].Width = new GridLength(tabWidth);
            var (highlight, content, title) = faces[i];
            highlight.Opacity = open;
            content.Spacing = LabelSpacing * open;
            // Подпись проявляется, когда для неё уже освободилось место.
            title.Opacity = Math.Clamp((open - .55) / .45, 0, 1);
            title.IsVisible = open > .01;
            title.MaximumWidthRequest = labelWidth * open;
        }
    }
}

internal sealed class RadianceWater : SKCanvasView
{
    public RadianceWater()
    {
        InputTransparent = true;
        EnableTouchEvents = false;
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);
        var canvas = e.Surface.Canvas;
        float w = e.Info.Width, h = e.Info.Height;
        if (w == 0 || h == 0) return;
        using var paint = new SKPaint { IsAntialias = true };
        using (var gradient = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, h),
            new[] { SKColor.Parse("#DFB2DC"), SKColor.Parse("#E896A8"), SKColor.Parse("#D99AC5") },
            new[] { 0f, 0.5f, 1f }, SKShaderTileMode.Clamp))
        {
            paint.Shader = gradient;
            canvas.DrawRect(0, 0, w, h, paint);
        }
        void Glow(float x, float y, float radius, string color, byte alpha)
        {
            using var shader = SKShader.CreateRadialGradient(new SKPoint(w * x, h * y), h * radius,
                new[] { SKColor.Parse(color).WithAlpha(alpha), SKColor.Parse(color).WithAlpha(0) }, null, SKShaderTileMode.Clamp);
            paint.Shader = shader;
            canvas.DrawRect(0, 0, w, h, paint);
        }
        Glow(.18f, .15f, .50f, "#DFB2DC", 217);
        Glow(.85f, .28f, .48f, "#F4A9A8", 199);
        Glow(.25f, .65f, .52f, "#EB8A8E", 166);
        Glow(.82f, .85f, .52f, "#E882B0", 184);
        paint.Shader = null;
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeCap = SKStrokeCap.Round;
        paint.StrokeWidth = Math.Min(w, h) / 500;
        paint.Color = SKColors.White.WithAlpha(64);
        for (int i = 0; i < 38; i++)
        {
            float x = w * ((i * 37 + 13) % 97) / 97;
            float y = h * (i + 1) / 40;
            float length = Math.Min(w, h) * (3 + i % 4) / 100;
            canvas.DrawLine(x, y, x + length, y, paint);
            if (i % 3 == 0) canvas.DrawLine(x + length * .35f, y + length * .2f, x + length * 1.22f, y + length * .2f, paint);
        }
    }
}
