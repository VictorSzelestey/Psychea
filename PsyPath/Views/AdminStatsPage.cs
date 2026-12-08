using System.Text.Json;
using PsyPath.Services;
using PsyPath.UI;

namespace PsyPath.Views;

public sealed class AdminStatsPage : AdminBase
{
    const string TitleText = "СТАТИСТИКА";

    public AdminStatsPage() => Show(TitleText, Message("ЗАГРУЗКА…"));

    protected override void Refresh() => _ = Load();

    Task Load() => LoadStatistics(async cancel =>
    {
        var owner = Api.User;
        if (owner?.IsAdmin != true)
        {
            Show(TitleText, Message("Нет доступа", Pal.RedInk));
            return;
        }

        var statsTask = Api.AdminStats();
        var summaryTask = Api.AdminSummary();
        await Task.WhenAll(statsTask, summaryTask);
        if (cancel.IsCancellationRequested || Api.User != owner) return;

        var stats = await statsTask;
        var summary = await summaryTask;
        RetryOffline(stats, Load);
        var stack = List();
        if (summary.Ok)
        {
            var totals = summary.Body;
            stack.Children.Add(Ui.Card(Ui.Text(
                $"Аккаунтов {totals.GetProperty("users")} · администраторов {totals.GetProperty("admins")} · менеджеров {totals.GetProperty("managers")}",
                13, Pal.Ink, true), Pal.Paper, 12));
            if (summary.Status == 0) stack.Children.Add(Message(summary.Error));
        }
        if (stats.Ok)
        {
            stack.Children.Add(Overview(stats.Body.GetProperty("overview")));
            stack.Children.Add(LessonStats(stats.Body.GetProperty("lessons")));
            stack.Children.Add(QuestionnaireStats(stats.Body.GetProperty("questionnaires")));
        }
        else stack.Children.Add(Message(stats.Error, Pal.RedInk));
        Show(TitleText, stack, animate: stats.Ok);
    });

    static View Overview(JsonElement overview)
    {
        var avg = overview.GetProperty("avgRating");
        var labels = new[]
        {
            $"ПОЛЬЗОВАТЕЛЕЙ {overview.GetProperty("usersTotal").GetInt64()}",
            $"АКТИВНЫ 7Д {overview.GetProperty("active7d").GetInt64()}",
            $"СР. РЕЙТИНГ {(avg.ValueKind == JsonValueKind.Number ? avg.GetDecimal().ToString("0") : "—")}",
            $"УРОКОВ {overview.GetProperty("lessonsFinished").GetInt64()}",
            $"ОПРОСНИКОВ {overview.GetProperty("questionnairesTaken").GetInt64()}"
        };
        var grid = new Grid
        {
            ColumnSpacing = 8,
            RowSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) }
        };
        for (int i = 0; i < labels.Length; i++)
        {
            var cell = Ui.Lcd(labels[i], 13);
            Grid.SetRow(cell, i / 2);
            Grid.SetColumn(cell, i % 2);
            grid.Children.Add(cell);
        }
        return grid;
    }

    static View LessonStats(JsonElement data)
    {
        var lessons = new VerticalStackLayout { Spacing = 8 };
        lessons.Children.Add(Ui.Text("УРОКИ: ПРОХОЖДЕНИЯ И ТОЧНОСТЬ", 12, Pal.RedInk, true));
        var titles = AppState.Lessons.Sections.SelectMany(s => s.Lessons).DistinctBy(l => l.Id).ToDictionary(l => l.Id, l => l.Title);
        var rows = data.EnumerateArray().Select(lesson =>
        {
            string id = lesson.GetProperty("lessonId").GetString() ?? "";
            double accuracy = (double)lesson.GetProperty("avgAccuracy").GetDecimal();
            return (titles.GetValueOrDefault(id, id), accuracy / 100, $"{accuracy:0}% ×{lesson.GetProperty("attempts").GetInt64()}", Pal.Teal);
        }).ToList();
        if (rows.Count == 0) lessons.Children.Add(Ui.Text("Пока никто не проходил уроки.", 12, Pal.Ink2));
        else lessons.Children.Add(Ui.Bars(rows));
        return Ui.Card(lessons, Pal.Paper, 12);
    }

    static View QuestionnaireStats(JsonElement data)
    {
        var quiz = new VerticalStackLayout { Spacing = 4 };
        quiz.Children.Add(Ui.Text("ОПРОСНИКИ: РЕЗУЛЬТАТЫ", 12, Pal.RedInk, true));
        var titles = AppState.Questionnaires.DistinctBy(q => q.Id).ToDictionary(q => q.Id, q => q.Title);
        var groups = data.EnumerateArray().GroupBy(q => q.GetProperty("questionnaireId").GetString() ?? "").ToList();
        if (groups.Count == 0) quiz.Children.Add(Ui.Text("Пока никто не проходил опросники.", 12, Pal.Ink2));
        foreach (var group in groups)
        {
            quiz.Children.Add(Ui.Text(titles.GetValueOrDefault(group.Key, group.Key).ToUpperInvariant(), 13, Pal.Ink, true));
            foreach (var result in group)
                quiz.Children.Add(Ui.Text($"▸ {result.GetProperty("headline").GetString()} — {result.GetProperty("times").GetInt64()}", 12));
        }
        return Ui.Card(quiz, Pal.Paper, 12);
    }
}
