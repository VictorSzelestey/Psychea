using Microsoft.Maui.Controls.Shapes;
using PsyPath.Services;

namespace PsyPath.UI;

// карта на главной: четыре острова сверху вниз на воде и лодка у открытого берега.
// Закрытый остров накрыт своей серой копией и замком; при открытии замок падает, а серая копия тает.
// Нажатие на открытый остров — Opened, на закрытый — всплывающая подпись поверх карты
public class IslandMap : ContentView
{
    const double MapScale = 1.20;
    const double CaptionHeight = 34 * MapScale;
    const double CaptionWidth = .74 * MapScale;
    readonly AbsoluteLayout layer = new();
    readonly Dictionary<int, (Image Gray, View Lock, Label Caption, MenuButton Button)> locked = new();
    bool picking;
    bool revealing;

    public event Action<Island>? Opened;

    public IslandMap()
    {
        var palette = new MapPalette(Islands.MapTheme);
        var boat = new Image { Source = "map_manul.png", Aspect = Aspect.AspectFit };
        var boatSlot = Islands.Boat;
        var lastOpen = Islands.All.Last(Islands.IsOpen);
        SemanticProperties.SetDescription(boat, "Манул в лодке");
        Ui.OnTap(boat, () =>
        {
            Sound.Play("tap");
            _ = boat.Bounce();
            Float("Выбери остров — поплыли!", boatSlot);
        });

        foreach (var island in Islands.All)
        {
            bool open = Islands.IsOpen(island);
            // остров, который открылся, пока карта не показывалась, рисуется закрытым: замок упадёт в Reveal
            bool showLocked = !open || !AppState.P.IslandsShown.Contains(island.Number) && island.Number > 1;

            var box = island.Box;
            double center = box.X + box.Width / 2;
            double artWidth = box.Width * MapScale;
            var artSlot = new Rect(center - artWidth / 2, 0, artWidth, 1);
            var art = new AbsoluteLayout();
            art.Children.Add(Place(new ShoreFoam(island.Image), artSlot));
            art.Children.Add(Place(new Image { Source = $"island_{island.Image}.png", Aspect = Aspect.AspectFit, InputTransparent = true }, artSlot));
            var gray = new Image { Source = $"island_{island.Image}_gray.png", Aspect = Aspect.AspectFit, InputTransparent = true, Opacity = showLocked ? 1 : 0 };
            art.Children.Add(Place(gray, artSlot));

            var caption = MapMenu.Label(Caption(island, !showLocked), 9 * MapScale, palette.Ink, "MapHeadline");
            caption.MaxLines = 2;
            caption.LineBreakMode = LineBreakMode.TailTruncation;
            var pill = palette.Pill(caption);
            pill.Padding = new Thickness(8 * MapScale, 2 * MapScale);
            pill.MinimumHeightRequest = 20 * MapScale;
            pill.VerticalOptions = LayoutOptions.Start;

            var hit = new BoxView { Color = Colors.Transparent };
            SemanticProperties.SetDescription(hit, island.Name + (open ? ", открыт" : ", закрыт"));
            AutomationProperties.SetIsInAccessibleTree(hit, true);
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => Tap(island);
            hit.GestureRecognizers.Add(tap);
            art.Children.Add(Place(hit, Inset(artSlot, 0.12)));

            var button = new MenuButton(pill, caption.Text, () => Tap(island), palette.Primary, hitHeight: CaptionHeight)
            {
                HorizontalOptions = LayoutOptions.Center
            };
            var pillHost = new Grid();
            pillHost.Children.Add(button);
            var captions = new AbsoluteLayout();
            double captionWidth = Math.Min(CaptionWidth, 2 * Math.Min(center, 1 - center) - .02);
            captions.Children.Add(Place(pillHost, new Rect(center - captionWidth / 2, 0, captionWidth, 1)));

            // замок есть только у закрытого острова: у прозрачного осталась бы его тень
            if (showLocked)
            {
                var lockBadge = LockBadge(island.Soon);
                art.Children.Add(Place(lockBadge, new Rect(box.X + box.Width / 2 - 0.07, .10, 0.14, .43)));
                locked[island.Number] = (gray, lockBadge, caption, button);
            }
            if (island == lastOpen)
            {
                double dockX = center < .5 ? artSlot.X + artSlot.Width : artSlot.X - boatSlot.Width;
                double boatHeight = .66 / MapScale;
                art.Children.Add(Place(boat, new Rect(dockX, 1 - boatHeight, boatSlot.Width, boatHeight)));
            }

            var row = new Grid
            {
                RowSpacing = 3 * MapScale,
                RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(new GridLength(CaptionHeight)) }
            };
            row.Children.Add(art);
            Grid.SetRow(captions, 1);
            row.Children.Add(captions);
            layer.Children.Add(Place(row, new Rect(0, box.Y, 1, box.Height)));
        }

        // лодка покачивается на волнах несколько раз при появлении карты
        Anim.Idle(boat, 3, 2600, cycles: 4);

        Content = layer;
        HeightRequest = 520 * MapScale;
    }

    public void Fit(double width, double viewportHeight)
    {
        if (width <= 0 || viewportHeight <= 0) return;
        var height = Math.Max(Math.Max(520, Math.Min(width * 1.32, 660)), viewportHeight) * MapScale;
        if (Math.Abs(HeightRequest - height) > .5) HeightRequest = height;
    }

    static string Caption(Island island, bool open)
    {
        if (island.Soon) return island.Name.ToUpperInvariant() + " · СКОРО";
        if (!open) return island.Name.ToUpperInvariant();
        var lessons = Islands.LessonsOf(island);
        return $"{island.Name.ToUpperInvariant()} · {lessons.Count(AppState.IsPassed)}/{lessons.Count}";
    }

    // пропорциональные координаты AbsoluteLayout: x и y — доля свободного места, а не стороны, поэтому пересчёт
    static View Place(View v, Rect r)
    {
        double x = r.Width >= 1 ? 0 : r.X / (1 - r.Width);
        double y = r.Height >= 1 ? 0 : r.Y / (1 - r.Height);
        AbsoluteLayout.SetLayoutFlags(v, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.All);
        AbsoluteLayout.SetLayoutBounds(v, new Rect(x, y, r.Width, r.Height));
        return v;
    }

    static Rect Inset(Rect box, double k) =>
        new(box.X + box.Width * k, box.Y + box.Height * k, box.Width * (1 - 2 * k), box.Height * (1 - 2 * k));

    static View LockBadge(bool soon)
    {
        var icon = new PixelIcon(Icons.Lock, Color.FromArgb("#FFFFFF"), 26, Color.FromArgb("#7A6E86"))
        {
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };
        var badge = new Border
        {
            Content = icon,
            BackgroundColor = soon ? Color.FromArgb("#B9A15C") : Color.FromArgb("#7A6E86"),
            Stroke = new SolidColorBrush(Color.FromArgb("#FFFFFF")),
            StrokeThickness = 3,
            StrokeShape = new Ellipse()
        };
        return new Lifted(badge, -1, Colors.Black, new Thickness(5, 3, 5, 7)) { InputTransparent = true };
    }

    void Tap(Island island)
    {
        if (island.Soon)
        {
            Sound.Play("bad");
            if (locked.TryGetValue(island.Number, out var soon)) _ = soon.Lock.Shake();
            Float("Пока закрыто", island.Box);
            return;
        }
        if (!Islands.IsOpen(island))
        {
            Sound.Play("bad");
            if (locked.TryGetValue(island.Number, out var l)) _ = l.Lock.Shake();
            var prev = Islands.Find(island.Number - 1);
            Float(prev != null ? $"Пройди «{prev.Name}», чтобы открыть" : "Пока закрыто", island.Box);
            return;
        }
        if (picking) return;
        picking = true;
        Opened?.Invoke(island);
    }

    // подпись всплывает над местом нажатия и тает — не окно, игру она не останавливает
    void Float(string text, Rect over)
    {
        var label = Ui.Text(text, 13, Color.FromArgb("#FFFFFF"), true, TextAlignment.Center);
        var bubble = new Border
        {
            Content = label,
            BackgroundColor = Color.FromArgb("#4A2E4F").WithAlpha(0.88f),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(14) },
            Padding = new Thickness(12, 6),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true
        };
        var host = new Grid { InputTransparent = true };
        host.Children.Add(bubble);
        // по ширине подпись может выйти за остров, но не за карту
        layer.Children.Add(Place(host, new Rect(Math.Clamp(over.X + over.Width / 2 - 0.35, 0, 0.3), over.Y + over.Height * 0.3, 0.7, 0.14)));
        _ = FloatAway(host);
    }

    async Task FloatAway(View v)
    {
        v.Opacity = 0;
        v.TranslationY = 10;
        await Task.WhenAll(v.Fade(1, 180), v.Move(0, 0, 220, Easing.CubicOut));
        await Task.Delay(Anim.Reduced ? 1600 : 1100);
        await Task.WhenAll(v.Fade(0, 420), v.Move(0, -26, 420, Easing.CubicIn));
        layer.Children.Remove(v);
    }

    // открытые, но ещё не показанные острова: замок трясётся и падает, серая копия тает, подпись меняется.
    // Потом остров считается показанным
    public async Task Reveal()
    {
        var fresh = Islands.NotShown();
        if (fresh.Count == 0 || revealing) return;
        revealing = true;
        await Task.Delay(Anim.Reduced ? 0 : 450);
        foreach (var island in fresh)
        {
            if (locked.TryGetValue(island.Number, out var l))
            {
                await l.Lock.Shake();
                Sound.Play("win");
                var fall = Task.WhenAll(
                    l.Lock.Move(0, 90, 620, Easing.CubicIn),
                    l.Lock.Spin(38, 620),
                    l.Lock.Fade(0, 620));
                var color = l.Gray.Fade(0, 1100);
                await Task.WhenAll(fall, color);
                // упавший замок убирается целиком: у прозрачного осталась бы тень
                l.Lock.IsVisible = false;
                l.Caption.Text = Caption(island, true);
                l.Button.SetDescription(l.Caption.Text);
                Float($"Открыто: {island.Name}!", island.Box);
                locked.Remove(island.Number);
            }
            AppState.P.IslandsShown.Add(island.Number);
        }
        AppState.Save();
        revealing = false;
    }
}
