using Microsoft.Extensions.Logging;
using PsyPath.Services;
using SkiaSharp.Views.Maui.Controls.Hosting;

namespace PsyPath;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        CrashLog.Initialize(Path.Combine(FileSystem.AppDataDirectory, "Psychea", "logs"),
            $"version={AppInfo.Current.VersionString}; build={AppInfo.Current.BuildString}; runtime={Environment.Version}");
        var builder = MauiApp.CreateBuilder();
        builder.Logging.AddProvider(new CrashLogProvider());
        builder
            .UseMauiApp<App>()
            .UseSkiaSharp()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("DejaVuSansMono.ttf", "Mono");
                fonts.AddFont("DejaVuSansMono-Bold.ttf", "MonoBold");
                fonts.AddFont("Nunito-Regular.ttf", "Body");
                fonts.AddFont("Nunito-ExtraBold.ttf", "BodyBold");
                fonts.AddFont("Nunito-Bold.ttf", "MapLabel");
                fonts.AddFont("Rubik-Bold.ttf", "MapHeadline");
                fonts.AddFont("JetBrainsMono-SemiBold.ttf", "MapNumbers");
            });

        return builder.Build();
    }
}
