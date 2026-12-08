using System.Diagnostics;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Dispatching;
using PsyPath.Services;

namespace PsyPath.UI;

// Удержание воды ведёт лодку, а короткое касание лодки открывает подсказку.
public class IslandMap : ContentView
{
    const double MapScale = 1.20;
    const double CaptionHeight = 34 * MapScale;
    const double CaptionWidth = .74 * MapScale;
    const double RowSpacing = 3 * MapScale;
    const double BoatWidthRatio = .19;
    const double SailSpeed = 180;
    static readonly TimeSpan HoldDelay = TimeSpan.FromMilliseconds(220);
    readonly AbsoluteLayout layer = new();
    readonly Grid water = new();
    readonly Dictionary<int, (Image Gray, View Lock, Label Caption, MenuButton Button, View? GateLight)> locked = new();
    readonly List<(Island Island, Rect ArtSlot, AbsoluteLayout Art, Grid Caption)> shores = new();
    readonly List<(Island Island, Rect[] Bands)> land = new();
    readonly IDispatcherTimer steering;
    readonly Image boat;
    readonly Border prompt;
    readonly Island dockIsland = Islands.All.Last(Islands.IsOpen);
    Rect[] boatBands = [];
    Point boatPosition, touchOrigin, touchTarget;
    Point? boatGrabOffset;
    Size boatSize;
    Size mapSize;
    double scrollTop, viewportHeight;
    double touchSlop = 8;
    long pressedAt, lastSailTick;
    Island? pressedIsland;
    int promptTransition;
    bool pressActive, sailing;
    bool promptOpen;
    bool picking;
    bool revealing;

    public event Action<Island>? Opened;
    public event Action<Island>? LessonsOpened;

    public IslandMap()
    {
        var palette = MapPalette.Sea;
        steering = Dispatcher.CreateTimer();
        steering.IsRepeating = true;
        steering.Interval = TimeSpan.FromMilliseconds(16);
        steering.Tick += (_, _) => Steer();
        var terrain = new AbsoluteLayout { InputTransparent = true };
        layer.Children.Add(Place(terrain, new Rect(0, 0, 1, 1)));
        layer.Children.Add(Place(water, new Rect(0, 0, 1, 1)));

        foreach (var island in Islands.All)
        {
            bool open = Islands.IsOpen(island);
            // остров, который открылся, пока карта не показывалась, рисуется закрытым: замок упадёт в Reveal
            bool showLocked = !open || !AppState.P.IslandsShown.Contains(island.Number) && island.Number > 1;

            var box = island.Box;
            double center = box.X + box.Width / 2;
            double artWidth = box.Width * MapScale;
            var artSlot = new Rect(center - artWidth / 2, 0, artWidth, 1);
            var art = new AbsoluteLayout { InputTransparent = true };
            art.Children.Add(Place(new ShoreFoam(island.Image), artSlot));
            View? gateLight = null;
            if (island.Image == "astral")
            {
                gateLight = new AstralGateLight { Opacity = showLocked ? 0 : 1 };
                art.Children.Add(Place(gateLight, artSlot));
            }
            art.Children.Add(Place(new Image { Source = $"island_{island.Image}.webp", Aspect = Aspect.AspectFit, InputTransparent = true }, artSlot));
            var gray = new Image { Source = $"island_{island.Image}_gray.webp", Aspect = Aspect.AspectFit, InputTransparent = true, Opacity = showLocked ? 1 : 0 };
            art.Children.Add(Place(gray, artSlot));

            var caption = MapMenu.Label(Caption(island, !showLocked), 9 * MapScale, palette.Ink, "MapHeadline");
            caption.MaxLines = 2;
            caption.LineBreakMode = LineBreakMode.TailTruncation;
            var pill = palette.Pill(caption);
            pill.Padding = new Thickness(8 * MapScale, 2 * MapScale);
            pill.MinimumHeightRequest = 20 * MapScale;
            var lessons = Islands.LessonsOf(island);
            var islandTheme = Islands.ThemeOf(island);
            var badge = ProgressRing.Wrap(pill, lessons.Count(lesson => Islands.IsPassed(island, lesson)), lessons.Count,
                islandTheme.Dark ? islandTheme.Hill : islandTheme.Primary, 28);
            var face = new Border { Content = badge, StrokeThickness = 0, VerticalOptions = LayoutOptions.Start };

            var button = new MenuButton(face, caption.Text, () => Tap(island), palette.Primary, hitHeight: CaptionHeight)
            {
                HorizontalOptions = LayoutOptions.Center
            };
            var pillHost = new Grid { InputTransparent = true, CascadeInputTransparent = false };
            pillHost.Children.Add(button);

            // замок есть только у закрытого острова: у прозрачного осталась бы его тень
            if (showLocked)
            {
                var lockBadge = LockBadge(island.Soon);
                art.Children.Add(Place(lockBadge, new Rect(box.X + box.Width / 2 - 0.07, .10, 0.14, .43)));
                locked[island.Number] = (gray, lockBadge, caption, button, gateLight);
            }
            shores.Add((island, artSlot, art, pillHost));
            terrain.Children.Add(art);
            layer.Children.Add(pillHost);
        }

        boat = new Image { Source = "map_manul.webp", Aspect = Aspect.AspectFit };
        SemanticProperties.SetDescription(boat, "Манул в лодке");
        SemanticProperties.SetHint(boat, "Открывает подсказку. Чтобы плыть, удерживай воду или перетащи лодку.");
        ConnectInput();
        layer.Children.Add(boat);

        prompt = CreatePrompt(palette);
        prompt.IsVisible = false;
        prompt.SizeChanged += (_, _) => PlacePrompt();
        layer.Children.Add(prompt);

        Content = layer;
        HeightRequest = 520 * MapScale;
        layer.SizeChanged += (_, _) => LayoutBoat();
        Unloaded += (_, _) => CancelSteering();
    }

    Border CreatePrompt(MapPalette palette)
    {
        var lessonIsland = Islands.All.FirstOrDefault(island =>
            Islands.IsOpen(island) && Islands.LessonsOf(island).Any(lesson => !Islands.IsPassed(island, lesson)));
        var text = new VerticalStackLayout { Spacing = 5, VerticalOptions = LayoutOptions.Center };
        text.Children.Add(Ui.Text("Изучай психологию вместе с манулом!", 17, palette.Ink, true));
        text.Children.Add(Ui.Text(lessonIsland != null ? "Маленькие шаги — большие перемены ♥" :
            "Ты прошёл всё, что сейчас доступно. Новые острова скоро появятся!", 12, palette.Muted));

        var intro = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) }
        };
        intro.Children.Add(text);
        var cat = Ui.Mood("love", 83);
        cat.WidthRequest = 83 * 1061d / 1175;
        cat.VerticalOptions = LayoutOptions.Center;
        cat.InputTransparent = true;
        Grid.SetColumn(cat, 1);
        intro.Children.Add(cat);

        var content = new VerticalStackLayout { Spacing = 6 };
        content.Children.Add(intro);
        if (lessonIsland != null)
        {
            var go = palette.Pill(MapMenu.Label("Плыть к уроку", 14, Colors.White), palette.Primary);
            go.StrokeThickness = 0;
            content.Children.Add(new MenuButton(go, "Плыть к уроку", () => Tap(lessonIsland, lessons: true), palette.Primary));
            content.Children.Add(Ui.Text(lessonIsland.Name, 12, palette.Muted, true, TextAlignment.Center));
        }
        var card = palette.Pill(content, palette.Surface);
        card.Padding = new Thickness(12);
        return card;
    }

    public void Fit(double width, double viewportHeight)
    {
        if (width <= 0 || viewportHeight <= 0) return;
        this.viewportHeight = viewportHeight;
        var height = Math.Max(Math.Max(520, Math.Min(width * 1.32, 660)), viewportHeight) * MapScale;
        if (Math.Abs(HeightRequest - height) > .5) HeightRequest = height;
        PlacePrompt();
    }

    public void ScrollTo(double y)
    {
        scrollTop = y;
        PlacePrompt();
    }

    void TogglePrompt()
    {
        Sound.Play("tap");
        _ = ShowPrompt(!promptOpen);
    }

    void ConnectInput()
    {
#if ANDROID
        ConnectTouch(water, isBoat: false);
        ConnectTouch(boat, isBoat: true);
#else
        Ui.OnTap(boat, TogglePrompt);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, args) =>
        {
            if (args.GetPosition(layer) is not Point target) return;
            if (IslandAt(target) is { } island) Tap(island);
            else DismissPrompt();
        };
        water.GestureRecognizers.Add(tap);
#endif
    }

#if ANDROID
    void ConnectTouch(View source, bool isBoat)
    {
        void OnTouch(object? sender, Android.Views.View.TouchEventArgs args)
        {
            if (sender is Android.Views.View view)
                args.Handled = HandleTouch(view, args.Event, isBoat);
        }

        source.HandlerChanging += (_, args) =>
        {
            if (args.OldHandler?.PlatformView is not Android.Views.View view) return;
            CancelSteering();
            view.Touch -= OnTouch;
            if (isBoat) view.Click -= OnBoatClick;
        };
        source.HandlerChanged += (_, _) =>
        {
            if (source.Handler?.PlatformView is not Android.Views.View view) return;
            view.Touch += OnTouch;
            if (!isBoat) return;
            view.Click += OnBoatClick;
            view.Focusable = true;
            view.SoundEffectsEnabled = false;
        };
    }

    void OnBoatClick(object? sender, EventArgs args) => TogglePrompt();

    bool HandleTouch(Android.Views.View view, Android.Views.MotionEvent? touch, bool isBoat)
    {
        if (touch == null) return false;
        double density = view.Resources?.DisplayMetrics?.Density ?? 1;
        var position = new Point(touch.GetX() / density, touch.GetY() / density);
        if (isBoat) position = new Point(position.X + boat.TranslationX, position.Y + boat.TranslationY);
        switch (touch.ActionMasked)
        {
            case Android.Views.MotionEventActions.Down:
                if (picking || mapSize.Width <= 0) return false;
                var configuration = Android.Views.ViewConfiguration.Get(view.Context!);
                touchSlop = (configuration?.ScaledTouchSlop ?? 8 * density) / density;
                touchOrigin = touchTarget = position;
                pressedIsland = isBoat ? null : IslandAt(position);
                pressedAt = Stopwatch.GetTimestamp();
                pressActive = true;
                if (isBoat)
                {
                    boatGrabOffset = new Point(boatPosition.X - position.X, boatPosition.Y - position.Y);
                    LockMapScroll(true);
                }
                if (pressedIsland == null) steering.Start();
                break;
            case Android.Views.MotionEventActions.Move:
                touchTarget = position;
                break;
            case Android.Views.MotionEventActions.Up:
                bool tap = pressActive && !sailing && Stopwatch.GetElapsedTime(pressedAt) < HoldDelay &&
                    touchOrigin.Distance(position) <= touchSlop;
                var island = pressedIsland;
                CancelSteering();
                if (tap && isBoat) view.PerformClick();
                else if (tap && island != null && IslandAt(position) == island) Tap(island);
                else if (tap) DismissPrompt();
                break;
            case Android.Views.MotionEventActions.Cancel:
            case Android.Views.MotionEventActions.Outside:
            case Android.Views.MotionEventActions.PointerDown:
                CancelSteering();
                break;
        }
        return true;
    }
#endif

    void LockMapScroll(bool locked)
    {
#if ANDROID
        if (layer.Handler?.PlatformView is Android.Views.View view)
            view.Parent?.RequestDisallowInterceptTouchEvent(locked);
#endif
    }

    internal void CancelSteering()
    {
        steering.Stop();
        if (sailing || boatGrabOffset.HasValue) LockMapScroll(false);
        pressActive = sailing = false;
        boatGrabOffset = null;
        pressedIsland = null;
    }

    Island? IslandAt(Point target)
    {
        foreach (var (island, bands) in land)
            if (bands.Any(band => band.Contains(target))) return island;
        return null;
    }

    void LayoutBoat()
    {
        var size = new Size(layer.Width, layer.Height);
        if (size.Width <= 0 || size.Height <= 0 || size == mapSize) return;
        CancelSteering();
        double artHeight = size.Height * dockIsland.Box.Height - CaptionHeight - RowSpacing;
        if (artHeight <= 0) return;
        var dock = shores.First(s => s.Island == dockIsland);
        double width = Math.Min(size.Width * BoatWidthRatio, artHeight * .55 * IslandCoast.BoatAspect);
        boatSize = new Size(width, width / IslandCoast.BoatAspect);
        boatBands = IslandCoast.Fit("boat", new Rect(0, 0, boatSize.Width, boatSize.Height));
        var start = new Point(
            dock.ArtSlot.Center.X < .5 ? dock.ArtSlot.Right * size.Width + width / 2 : dock.ArtSlot.Left * size.Width - width / 2,
            dock.Island.Box.Top * size.Height + artHeight - boatSize.Height / 2);
        var preferred = mapSize.Width > 0
            ? new Point(boatPosition.X * size.Width / mapSize.Width, boatPosition.Y * size.Height / mapSize.Height)
            : start;
        mapSize = size;
        land.Clear();
        foreach (var (island, slot, art, caption) in shores)
        {
            double top = island.Box.Top * size.Height;
            double height = island.Box.Height * size.Height - CaptionHeight - RowSpacing;
            double center = slot.Center.X;
            double captionWidth = Math.Min(CaptionWidth, 2 * Math.Min(center, 1 - center) - .02) * size.Width;
            AbsoluteLayout.SetLayoutBounds(art, new Rect(0, top, size.Width, height));
            AbsoluteLayout.SetLayoutBounds(caption, new Rect(center * size.Width - captionWidth / 2,
                top + height + RowSpacing, captionWidth, CaptionHeight));
            land.Add((island, IslandCoast.Fit(island.Image,
                new Rect(slot.X * size.Width, top, slot.Width * size.Width, height))));
        }
        AbsoluteLayout.SetLayoutBounds(boat, new Rect(0, 0, boatSize.Width, boatSize.Height));
        preferred = KeepOnMap(preferred);
        MoveBoat(IsWater(preferred) ? preferred : KeepOnMap(start));
    }

    Point KeepOnMap(Point p) => new(
        Math.Clamp(p.X, boatSize.Width / 2, mapSize.Width - boatSize.Width / 2),
        Math.Clamp(p.Y, boatSize.Height / 2, mapSize.Height - boatSize.Height / 2));

    bool IsWater(Point p)
    {
        double x = p.X - boatSize.Width / 2, y = p.Y - boatSize.Height / 2;
        var frame = new Rect(x, y, boatSize.Width, boatSize.Height);
        foreach (var (_, bands) in land)
        {
            foreach (var band in bands)
            {
                if (!band.IntersectsWith(frame)) continue;
                foreach (var part in boatBands)
                    if (band.IntersectsWith(new Rect(x + part.X, y + part.Y, part.Width, part.Height))) return false;
            }
        }
        return true;
    }

    void Steer()
    {
        if (!pressActive) return;
        long now = Stopwatch.GetTimestamp();
        if (!sailing)
        {
            bool draggingBoat = boatGrabOffset.HasValue && touchOrigin.Distance(touchTarget) > touchSlop;
            if (!draggingBoat && Stopwatch.GetElapsedTime(pressedAt, now) < HoldDelay) return;
            sailing = true;
            LockMapScroll(true);
            DismissPrompt();
            lastSailTick = now;
        }

        double elapsed = Math.Min(Stopwatch.GetElapsedTime(lastSailTick, now).TotalSeconds, .05);
        lastSailTick = now;
        var from = boatPosition;
        var target = boatGrabOffset is { } offset
            ? new Point(touchTarget.X + offset.X, touchTarget.Y + offset.Y)
            : touchTarget;
        var to = KeepOnMap(target);
        double distance = from.Distance(to);
        double travel = Math.Min(distance, SailSpeed * elapsed);
        if (travel < .01) return;

        // Мелкие шаги не дают лодке перескочить тонкую часть берега между кадрами.
        int steps = (int)Math.Ceiling(travel / 2);
        Point last = from;
        for (int i = 1; i <= steps; i++)
        {
            double fraction = travel / distance * i / steps;
            var next = new Point(from.X + (to.X - from.X) * fraction, from.Y + (to.Y - from.Y) * fraction);
            if (!IsWater(next)) break;
            last = next;
        }
        if (last != from) MoveBoat(last);
    }

    void MoveBoat(Point position)
    {
        boatPosition = position;
        boat.TranslationX = position.X - boatSize.Width / 2;
        boat.TranslationY = position.Y - boatSize.Height / 2;
        PlacePrompt();
    }

    internal bool DismissPrompt()
    {
        if (!promptOpen) return false;
        _ = ShowPrompt(false);
        return true;
    }

    async Task ShowPrompt(bool show)
    {
        if (picking || mapSize.Width <= 0) return;
        int transition = ++promptTransition;
        promptOpen = show;
        prompt.CancelAnimations();
        if (show)
        {
            if (!prompt.IsVisible) { prompt.Scale = .86; prompt.Opacity = 0; }
            prompt.IsVisible = true;
            PlacePrompt();
        }
        prompt.InputTransparent = !show;
        await Task.WhenAll(prompt.Zoom(show ? 1 : .86, show ? 250u : 180u, Easing.CubicOut),
            prompt.Fade(show ? 1 : 0, show ? 220u : 150u));
        if (!show && transition == promptTransition) prompt.IsVisible = false;
    }

    void PlacePrompt()
    {
        if (!prompt.IsVisible || mapSize.Width <= 16) return;
        double width = Math.Min(270, mapSize.Width - 16), height = prompt.Height > 0 ? prompt.Height : 104;
        double x = Math.Clamp(boatPosition.X - width / 2, 8, mapSize.Width - width - 8);
        double top = Math.Max(0, scrollTop) + 4;
        double bottom = Math.Min(mapSize.Height, scrollTop + (viewportHeight > 0 ? viewportHeight : mapSize.Height)) - 4;
        double below = boatPosition.Y + boatSize.Height / 2 + 6;
        double above = boatPosition.Y - boatSize.Height / 2 - height - 6;
        bool fitsBelow = below + height <= bottom;
        double y = Math.Clamp(fitsBelow ? below : above, top, Math.Max(top, bottom - height));
        prompt.AnchorX = Math.Clamp((boatPosition.X - x) / width, 0, 1);
        prompt.AnchorY = fitsBelow ? 0 : 1;
        var bounds = new Rect(x, y, width, AbsoluteLayout.AutoSize);
        if (AbsoluteLayout.GetLayoutBounds(prompt) != bounds) AbsoluteLayout.SetLayoutBounds(prompt, bounds);
    }

    static string Caption(Island island, bool open)
    {
        if (island.Soon) return island.Name.ToUpperInvariant() + " · СКОРО";
        if (!open) return island.Name.ToUpperInvariant();
        var lessons = Islands.LessonsOf(island);
        if (lessons.Count == 0) return island.Name.ToUpperInvariant();
        return $"{island.Name.ToUpperInvariant()} · {lessons.Count(lesson => Islands.IsPassed(island, lesson))}/{lessons.Count}";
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

    void Tap(Island island, bool lessons = false)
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
        CancelSteering();
        picking = true;
        if (lessons) LessonsOpened?.Invoke(island);
        else Opened?.Invoke(island);
    }

    // подпись всплывает над местом нажатия и тает — не окно, игру она не останавливает
    void Float(string text, Rect over)
    {
        var label = Ui.Text(text, 13, Color.FromArgb("#FFFFFF"), true, TextAlignment.Center);
        var bubble = new Border
        {
            Content = label,
            BackgroundColor = Pal.Surface(MapPalette.SeaBubble, .88f),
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
                var gateLight = l.GateLight?.Fade(1, 620) ?? Task.CompletedTask;
                await Task.WhenAll(fall, color, gateLight);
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
