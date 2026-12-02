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

    public MapPalette(Theme theme)
    {
        bool rose = theme.Id == "rose";
        // Светлые темы используют более тёмные оттенки текста поверх розовой воды.
        Ink = rose ? Color.FromArgb("#241820") : theme.Dark ? theme.Ink : Darken(theme.Ink, .74f);
        Muted = rose ? Color.FromArgb("#543E4B") : theme.Dark ? theme.Ink2 : Darken(theme.Ink2, .60f);
        Primary = rose ? Color.FromArgb("#6E235C") : theme.Dark ? theme.Primary : Darken(theme.Primary, .68f);
        OnWater = rose ? Color.FromArgb("#51203F") : theme.Dark ? theme.Bg : Ink;
        Surface = rose ? Colors.White : theme.Dark ? theme.Paper : theme.Accent;
        Glass = Surface.WithAlpha(theme.Dark ? .90f : .25f);
        Navigation = Surface.WithAlpha(theme.Dark ? .92f : .35f);
        Outline = rose ? Colors.White.WithAlpha(.50f) : theme.Line.WithAlpha(.85f);
        Track = Surface.WithAlpha(.80f);
        ProgressEnd = rose ? Color.FromArgb("#EB8A8E") : theme.Dark ? theme.Link : theme.Primary;
    }

    static Color Darken(Color color, float amount) => new(color.Red * amount, color.Green * amount, color.Blue * amount);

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

// Слои двигаются внутри неподвижной области нажатия с нативной семантикой кнопки.
internal sealed class MenuButton : Grid
{
    static readonly Easing Release = new(t => 1 - Math.Pow(1 - t, 3));
    static readonly Easing Hover = new(t => 1 + 1.5 * Math.Pow(t - 1, 3) + 0.5 * Math.Pow(t - 1, 2));
    readonly Button target;

    public event Action<bool>? HoverChanged;

    public MenuButton(Border face, string name, Action click, Color accent, double radius = 28, double hitHeight = 48)
    {
        MinimumHeightRequest = hitHeight;
        target = MakeTarget(name, hitHeight);
        target.Clicked += (_, _) => click();
        var layers = new Grid { InputTransparent = true };
        AutomationProperties.SetExcludedWithChildren(layers, true);
        if (face.BackgroundColor.Alpha == 1)
        {
            var shade = new RoundRectangle { CornerRadius = new CornerRadius(radius), Fill = Colors.Black.WithAlpha(0.18f) };
            var edge = new RoundRectangle
            {
                CornerRadius = new CornerRadius(radius),
                Fill = new LinearGradientBrush(new GradientStopCollection
                {
                    new(accent.WithAlpha(0.22f), 0),
                    new(accent.WithAlpha(0.10f), 0.08f),
                    new(accent.WithAlpha(0.10f), 0.92f),
                    new(accent.WithAlpha(0.22f), 1)
                }, new Point(0, 0), new Point(1, 0))
            };
            layers.Margin = new Thickness(0, 5, 0, 4);
            if (face.HeightRequest > 0)
            {
                layers.HeightRequest = face.HeightRequest;
                layers.VerticalOptions = LayoutOptions.Center;
            }
            var clip = new RectangleGeometry();
            var lowerLayers = new Grid { Clip = clip };
            lowerLayers.SizeChanged += (_, _) =>
            {
                double top = Math.Max(0, lowerLayers.Height - 11);
                clip.Rect = new Rect(0, top, lowerLayers.Width, 15);
            };
            lowerLayers.Children.Add(shade);
            lowerLayers.Children.Add(edge);
            layers.Children.Add(lowerLayers);
            shade.TranslationY = 2;
            face.TranslationY = -4;
            bool hovered = false;
            bool pressed = false;
            void Move(uint duration, Easing easing)
            {
                _ = shade.Move(0, pressed ? 1 : hovered ? 3 : 2, duration, easing);
                _ = face.Move(0, pressed ? 0 : hovered ? -2 : -4, duration, easing);
            }
            target.Pressed += (_, _) => { pressed = true; Move(34, Easing.Linear); };
            target.Released += (_, _) => { pressed = false; Move(600, Release); };
            target.Unloaded += (_, _) =>
            {
                face.CancelAnimations();
                shade.CancelAnimations();
                pressed = hovered = false;
                face.TranslationY = -4;
                shade.TranslationY = 2;
            };
            HoverChanged += value =>
            {
                hovered = value;
                if (!pressed) Move(value ? 250u : 600u, value ? Hover : Release);
            };
        }
        layers.Children.Add(face);
        Children.Add(layers);
        Children.Add(target);
        ConnectHover();
        var stroke = face.Stroke;
        var thickness = face.StrokeThickness;
        target.Focused += (_, _) => { face.Stroke = new SolidColorBrush(accent); face.StrokeThickness = 2; };
        target.Unfocused += (_, _) => { face.Stroke = stroke; face.StrokeThickness = thickness; };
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
    public MapTabBar((string Title, string Icon, Type Page)[] tabs, Type activePage, MapPalette palette, Action<int> select)
    {
        BackgroundColor = palette.Navigation;
        Stroke = new SolidColorBrush(palette.Outline);
        StrokeThickness = 1;
        StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(36) };
        Padding = new Thickness(5);
        MaximumWidthRequest = 608;
        HorizontalOptions = LayoutOptions.Fill;

        var row = new Grid { ColumnSpacing = 3 };
        for (int i = 0; i < tabs.Length; i++)
        {
            var (title, asset, page) = tabs[i];
            bool selected = page == activePage;
            int index = i;
            var icon = new Image { Source = asset, WidthRequest = 20, HeightRequest = 20, HorizontalOptions = LayoutOptions.Center };
            var label = MapMenu.Label(title, 11, palette.Muted);
            label.LineBreakMode = LineBreakMode.TailTruncation;
            label.MaxLines = 1;
            var stack = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
            stack.Children.Add(icon);
            stack.Children.Add(label);
            var face = palette.Pill(stack, Colors.Transparent);
            face.StrokeThickness = 0;
            var button = new MenuButton(face, title, () => select(index), palette.Primary);
#if ANDROID
            void SetTint(bool hovered)
            {
                if (icon.Handler?.PlatformView is Android.Widget.ImageView image)
                    image.SetColorFilter((selected ? palette.Primary : hovered ? palette.Ink : palette.Muted).ToPlatform());
            }
            icon.HandlerChanged += (_, _) => SetTint(false);
            button.HoverChanged += SetTint;
            icon.Unloaded += (_, _) => SetTint(false);
#endif
            if (selected) button.SetSelected();
            row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Grid.SetColumn(button, i);
            row.Children.Add(button);
        }
        Content = row;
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
