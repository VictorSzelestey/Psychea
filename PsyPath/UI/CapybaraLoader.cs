using System.Diagnostics;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PsyPath.UI;

// Движение и пропорции из copybar (Novaxlo, Uiverse).
internal sealed class CapybaraLoader : SKCanvasView
{
    static readonly SKColor Fur = new(204, 125, 45);
    static readonly SKColor Dark = new(83, 56, 28);
    // В крайнем кадре морда доходит до 14.15. Оставляем запас для неё и сглаженных краёв.
    static readonly SKRect Frame = new(-.35f, -.3f, 14.6f, 8.3f);
    readonly Stopwatch clock = new();
    IDispatcherTimer? timer;

    public CapybaraLoader()
    {
        WidthRequest = 168;
        HeightRequest = 96;
        HorizontalOptions = LayoutOptions.Center;
        VerticalOptions = LayoutOptions.End;
        InputTransparent = true;
        EnableTouchEvents = false;
        AutomationProperties.SetIsInAccessibleTree(this, false);
        Loaded += (_, _) => Start();
        Unloaded += (_, _) => Stop();
    }

    public void Start()
    {
        if (Anim.Reduced || timer != null) return;
        clock.Restart();
        timer = Dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(33);
        timer.Tick += Tick;
        timer.Start();
    }

    public void Stop()
    {
        if (timer == null) return;
        timer.Stop();
        timer.Tick -= Tick;
        timer = null;
        clock.Reset();
    }

    void Tick(object? sender, EventArgs e) => InvalidateSurface();

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        float scale = Math.Min(e.Info.Width / Frame.Width, e.Info.Height / Frame.Height);
        canvas.Translate((e.Info.Width - Frame.Width * scale) / 2 - Frame.Left * scale,
            (e.Info.Height - Frame.Height * scale) / 2 - Frame.Top * scale);
        canvas.Scale(scale);
        using var paint = new SKPaint { IsAntialias = true };

        void Round(float x, float y, float w, float h, float r, SKColor color)
        {
            paint.Color = color;
            canvas.DrawRoundRect(new SKRect(x, y, x + w, y + h), r, r, paint);
        }

        void Gradient(float x, float y, float w, float h, float r, float end)
        {
            using var shader = SKShader.CreateLinearGradient(new SKPoint(x, y), new SKPoint(x, y + h),
                [Fur, Dark], [0, end], SKShaderTileMode.Clamp);
            paint.Shader = shader;
            Round(x, y, w, h, r, SKColors.White);
            paint.Shader = null;
        }

        static float Step(double t) => 1 - MathF.Abs((float)(t % 1) * 2 - 1);
        double time = clock.Elapsed.TotalSeconds;
        float stride = Step(time);
        void Leg(float x, float w, float h, float angle, float shift = 0)
        {
            canvas.Save();
            canvas.Translate(x + w / 2 + shift, 7.5f - h / 2);
            canvas.RotateDegrees(angle);
            Round(-w / 2, -h / 2, w, h, w / 2, Dark);
            Gradient(-w / 2, -h / 2, w, h - .35f, w / 2, .8f);
            canvas.Restore();
        }

        Gradient(.24f * stride, 0, 11.9f, 7.5f, 3.4f, .9f);
        Gradient(.12f * stride, 2.5f, 6, 5, 2, .95f);
        Leg(3.25f, 1.75f, 3, -45 + 90 * stride, (stride - .5f) * .175f);
        Leg(.5f, 1.25f, 2, 45 - 90 * Step(Math.Max(0, time - .075)));

        canvas.Save();
        canvas.Translate(6.5f + .15f * stride, .5f);
        Round(-1, 0, 7.5f, 7, 3.5f, Dark);
        Round(0, 0, 7.5f, 7, 3.5f, Fur);
        Gradient(0, 0, 2, 2, 1, .9f);
        Gradient(5, 0, 2, 2, 1, .9f);
        Round(.5f, 1.05f, 1.35f, .7f, .35f, Dark);
        void Mark(float x, float y, float w, float h, float angle, SKColor color)
        {
            canvas.Save();
            canvas.Translate(x, y);
            canvas.RotateDegrees(angle);
            Round(-w / 2, -h / 2, w, h, h / 2, color);
            canvas.Restore();
        }
        Mark(2.5f, 3.25f, 2, .5f, 45, Dark);
        Mark(6.35f, 3.25f, 1.75f, .5f, -45, Dark);
        paint.Color = Dark;
        canvas.DrawOval(new SKRect(2.5f, 5, 6, 7), paint);
        Mark(3.55f, 6, .75f, .25f, 45, Fur);
        Mark(4.95f, 6, .75f, .25f, -45, Fur);
        canvas.Restore();

        canvas.Save();
        canvas.ClipRect(new SKRect(0, 7.5f, 14, 8));
        float road = (float)(time % 10) / 10;
        float opacity = timer == null ? 1 : Math.Clamp(Math.Min(road, 1 - road) * 20, 0, 1);
        for (int i = 0; i < 50; i++)
            Round(i - 35 * road, 7.5f, .57f, .5f, 0, Dark.WithAlpha((byte)(255 * opacity)));
        canvas.Restore();
    }
}
