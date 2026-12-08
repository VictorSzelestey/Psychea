using System.Text.Json;
using PsyPath.Models;
using PsyPath.Services;
using PsyPath.UI;

namespace PsyPath.Views;

public class QuestionnairePage : BasePage
{
    readonly Questionnaire quiz;
    readonly Random rnd = new();
    readonly List<int> answers = new();
    // порядок вариантов у каждого вопроса: при возврате назад варианты не перемешиваются заново
    readonly Dictionary<int, List<int>> orders = new();
    int index;
    bool locked;
    Beast? beast;
    bool visible;
    bool sharing;
    // кнопка «◀ НАЗАД» открытого вопроса: системная «Назад» делает то же, а не закрывает опросник
    Func<Task>? stepBack;

    public QuestionnairePage(Questionnaire quiz) : base(true)
    {
        this.quiz = quiz;
        LoadDraft();
        ShowIntro();
    }

    internal QuestionnairePage(QHistoryItem attempt) : base(true)
    {
        quiz = new Questionnaire { Id = attempt.Id, Title = attempt.Title };
        var stack = ResultStack();
        var card = ResultCard();
        card.Children.Add(Ui.Text(attempt.Date, 12, Pal.Ink2));
        string? description = AppState.IsTemperamentQuiz(attempt.Id) ? AppState.TemperamentDescription(attempt) : null;
        bool temperament = AppState.IsTemperamentQuiz(attempt.Id) &&
            (description != null || AppState.TemperOf(attempt.Headline) != null);
        if (temperament) AddTemperament(card, attempt.Headline, description);
        else card.Children.Add(Ui.Text(attempt.Headline, 14, Pal.Ink, true));
        foreach (var line in attempt.Lines) card.Children.Add(Ui.Text("▸ " + line, 12));
        stack.Children.Add(card);
        if (temperament) stack.Children.Add(ShareResult(card, attempt.Headline, true));
        stack.Children.Add(DoneButton());
        SetBody(Wrap(new ScrollView { Content = stack }));
    }

    // незаконченное прохождение на этом телефоне: номер вопроса, ответы и порядок вариантов.
    // Опросник закрыли случайно — при следующем входе можно продолжить с того же вопроса
    sealed record Draft(int Index, List<int> Answers, Dictionary<int, List<int>> Orders);

    string DraftKey => "quiz_draft_" + quiz.Id;

    void LoadDraft()
    {
        try
        {
            string json = Preferences.Default.Get(DraftKey, "");
            if (json.Length == 0 || JsonSerializer.Deserialize<Draft>(json) is not { } d) return;
            // опросник поменяли в админке — старые ответы к нему не подходят
            int n = quiz.Questions.Count;
            if (d.Answers.Count > n || d.Index >= n || d.Index < 0) { ClearDraft(); return; }
            answers.AddRange(d.Answers);
            foreach (var (k, v) in d.Orders) orders[k] = v;
            index = d.Index;
        }
        catch (Exception ex)
        {
            CrashLog.Write("Questionnaire", ex);
            ClearDraft();
        }
    }

    void SaveDraft() => Preferences.Default.Set(DraftKey, JsonSerializer.Serialize(new Draft(index, answers, orders)));

    void ClearDraft() => Preferences.Default.Remove(DraftKey);

    protected override bool OnBackButtonPressed()
    {
        if (NoteOpen || stepBack == null) return base.OnBackButtonPressed();
        _ = stepBack();
        return true;
    }

    protected override Music.Zone MusicZone => Music.Zone.Quiz;

    protected override void OnAppearing()
    {
        base.OnAppearing();
        visible = true;
        if (!sharing) beast?.Start();
    }

    protected override void OnDisappearing()
    {
        visible = false;
        base.OnDisappearing();
        beast?.Stop();
    }

    static View Wrap(View content)
    {
        var root = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) }
        };
        Grid.SetRow(content, 1);
        root.Children.Add(content);
        return root;
    }

    void ShowIntro()
    {
        var stack = new VerticalStackLayout { Spacing = 14, Padding = new Thickness(18, 14, 18, 30) };
        stack.Children.Add(new Heading(quiz.Title.ToUpperInvariant(), 22));
        stack.Children.Add(Ui.Mascot(150, idle: true));
        stack.Children.Add(Ui.Box(Ui.Text(quiz.About, 14), Pal.Paper, 14));
        stack.Children.Add(Ui.Text($"Вопросов: {quiz.Questions.Count}", 12, Pal.Ink2, true));
        if (!string.IsNullOrEmpty(quiz.Source))
            stack.Children.Add(Ui.Text("Источник: " + quiz.Source, 11, Pal.Ink2));

        stepBack = null;
        bool resume = answers.Count > 0;
        var go = new Btn(resume ? $"ПРОДОЛЖИТЬ С ВОПРОСА {Math.Min(index, answers.Count) + 1} ▶" : "НАЧАТЬ ▶", Pal.Violet, Pal.OnAccent);
        go.Clicked += async (s, e) =>
        {
            if (locked) return;
            locked = true;
            go.Enabled = false;
            // прежние ответы остаются выбранными; продолжаем с первого неотвеченного или того, где остановились
            index = Math.Min(index, answers.Count);
            await ShowQuestion();
        };
        stack.Children.Add(go);

        if (resume)
        {
            stack.Children.Add(Form.Link("НАЧАТЬ ЗАНОВО", Pal.TealInk, async () =>
            {
                if (locked) return;
                locked = true;
                answers.Clear();
                orders.Clear();
                index = 0;
                ClearDraft();
                await ShowQuestion();
            }, TextAlignment.Center));
        }

        var back = Ui.Text("НАЗАД", 12, Pal.Ink2, true, TextAlignment.Center);
        Ui.OnTap(back, async () => await Pop());
        stack.Children.Add(back);

        SetBody(Wrap(new ScrollView { Content = stack }));
    }

    async Task ShowQuestion()
    {
        locked = true;
        if (index >= quiz.Questions.Count)
        {
            stepBack = null;
            ClearDraft();
            await ShowResult();
            return;
        }
        var q = quiz.Questions[index];
        int questionIndex = index;
        // вернулись назад — прежний ответ уже выбран, его можно оставить или поменять
        int? selectedValue = index < answers.Count ? answers[index] : null;
        var choices = new List<(Btn Button, int Value, string Text)>();
        CrashLog.Write("Questionnaire", $"id={quiz.Id}; question={index + 1}/{quiz.Questions.Count}");

        var head = new VerticalStackLayout { Spacing = 0 };
        head.Children.Add(new Bar(Pal.Violet) { Value = (double)index / quiz.Questions.Count, Margin = new Thickness(18, 12, 18, 0) });
        var counter = Ui.Text($"ВОПРОС {index + 1:00}/{quiz.Questions.Count}", 11, Pal.Ink2, true, TextAlignment.End);
        counter.Margin = new Thickness(18, 4, 18, 0);
        head.Children.Add(counter);

        var body = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(18, 10, 18, 28) };
        body.Children.Add(Ui.Text(q.Q, 19, Pal.Ink, true));

        var next = new Btn("ДАЛЬШЕ", Pal.Violet, Pal.OnAccent, 16, true, new Thickness(0, 0, 0, 7),
            new Thickness(16, 12), 52) { Enabled = selectedValue != null };
        next.SetHint("Выбери ответ, затем переходи к следующему вопросу");
        next.Clicked += async (s, e) =>
        {
            if (locked || index != questionIndex || selectedValue == null) return;
            locked = true;
            next.Enabled = false;
            if (index < answers.Count) answers[index] = selectedValue.Value;
            else answers.Add(selectedValue.Value);
            index++;
            if (index < quiz.Questions.Count) SaveDraft();
            await ShowQuestion();
        };

        // назад — к прошлому вопросу, с первого — к описанию опросника; ответы сохраняются
        var back = new Btn("◀ НАЗАД", Pal.Paper2, Pal.Ink, 16, true, new Thickness(0, 0, 0, 7),
            new Thickness(16, 12), 52);
        back.SetStroke(Pal.Line);
        back.SetHint(index == 0 ? "Вернуться к описанию опросника" : "Вернуться к прошлому вопросу");
        async Task StepBack()
        {
            if (locked || index != questionIndex) return;
            locked = true;
            // выбранный, но не подтверждённый ответ тоже запоминается
            if (selectedValue != null)
            {
                if (index < answers.Count) answers[index] = selectedValue.Value;
                else answers.Add(selectedValue.Value);
            }
            if (index == 0)
            {
                SaveDraft();
                locked = false;
                ShowIntro();
                return;
            }
            index--;
            SaveDraft();
            await ShowQuestion();
        }
        back.Clicked += async (s, e) => await StepBack();
        stepBack = StepBack;

        void AddAnswer(string text, int value)
        {
            var button = new Btn(text, Pal.Paper, Pal.Ink, quiz.IsYesNo ? 18 : 15, true, new Thickness(0, 0, 0, 7),
                new Thickness(16, 14), 56);
            button.SetStroke(Pal.Line);
            choices.Add((button, value, text));
            button.Clicked += (s, e) =>
            {
                if (locked || index != questionIndex) return;
                selectedValue = value;
                Mark();
                next.Enabled = true;
                // ответ на открытом вопросе сохраняется сразу, ещё до «Дальше»
                if (index < answers.Count) answers[index] = value;
                else if (index == answers.Count) answers.Add(value);
                SaveDraft();
            };
            body.Children.Add(button);
        }

        void Mark()
        {
            foreach (var choice in choices)
            {
                bool selected = choice.Value == selectedValue;
                choice.Button.SetColors(selected ? Pal.Amber : Pal.Paper);
                choice.Button.SetStroke(selected ? Pal.Violet : Pal.Line);
                choice.Button.Text = selected ? "✓ " + choice.Text : choice.Text;
                choice.Button.SetDescription(choice.Text + (selected ? ", выбран" : ", не выбран"));
            }
        }

        if (quiz.IsYesNo)
        {
            AddAnswer("ДА", 1);
            AddAnswer("НЕТ", 0);
        }
        else
        {
            if (!orders.TryGetValue(index, out var order))
            {
                var indices = Enumerable.Range(0, q.Options.Count);
                orders[index] = order = (quiz.OrderedOptions ? indices : indices.OrderBy(_ => rnd.Next())).ToList();
            }
            foreach (int i in order)
                AddAnswer(q.Options[i].Text, i);
        }
        if (selectedValue != null) Mark();

        var root = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) }
        };
        root.Children.Add(head);
        var scroll = new ScrollView { Content = body };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        var footer = new Grid
        {
            ColumnSpacing = 10,
            Padding = new Thickness(18, 8, 18, 24),
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(new GridLength(1.4, GridUnitType.Star)) }
        };
        footer.Children.Add(back);
        Grid.SetColumn(next, 1);
        footer.Children.Add(next);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        await SwapBody(root);
        // пока идёт анимация, ответы не принимаются
        locked = false;
    }

    async Task ShowResult()
    {
        var res = AppState.Score(quiz, answers);
        AppState.SaveResult(quiz, res);

        Sound.Play("win");
        var stack = ResultStack();
        var card = ResultCard();
        stack.Children.Add(card);

        bool temperament = AppState.IsTemperamentQuiz(quiz.Id) && (res.Main != null || res.TypeTitle.Length > 0);
        if (temperament) AddTemperament(card, res.Headline, res.Main?.Scale.Description ?? res.TypeText);

        if (res.Main != null) DominantView(card, stack, res, temperament);
        else ScalesView(card, res, temperament);
        card.Children.Add(Ui.Text("ПСИХЕЯ // УЧЕБНЫЙ ОПРОСНИК, НЕ ДИАГНОЗ", 10, Pal.Ink2, true, TextAlignment.Center));

        if (!string.IsNullOrEmpty(quiz.Disclaimer))
            stack.Children.Add(Ui.Text(quiz.Disclaimer, 11, Pal.Ink2));

        stack.Children.Add(DoneButton());
        stack.Children.Add(ShareResult(card, res.Headline, temperament));

        await SwapBody(Wrap(new ScrollView { Content = stack }));

        int saved = Streak.TakeFreezeNotice();
        if (saved > 0) await Dlg.Alert(this, "СЕРИЯ СПАСЕНА", $"Заморозка закрыла пропущенные дни: {saved}. Серия продолжается — {AppState.P.Streak} дн.");
        int days = Streak.TakeCelebration();
        if (days > 0) StreakBurst.Show(Root, days);
    }

    static VerticalStackLayout ResultStack() => new() { Spacing = 14, Padding = new Thickness(18, 10, 18, 30) };

    VerticalStackLayout ResultCard()
    {
        var card = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(0, 0, 0, 6), BackgroundColor = Pal.Paper };
        card.Children.Add(new Heading("РЕЗУЛЬТАТ", 24));
        card.Children.Add(Ui.Text(quiz.Title.ToUpperInvariant(), 12, Pal.Ink2, true));
        return card;
    }

    void AddTemperament(VerticalStackLayout card, string title, string? about)
    {
        if (AppState.TemperOf(title) is Temper kind)
        {
            beast = new Beast(kind, 150);
            card.Children.Add(beast);
            if (visible) beast.Start();
        }
        card.Children.Add(Ui.Text($"Твой темперамент: {title}", 20, Pal.Ink, true, TextAlignment.Center));
        if (!string.IsNullOrWhiteSpace(about))
            card.Children.Add(Ui.Text(about, 14, Pal.Ink, align: TextAlignment.Center));
    }

    Btn DoneButton()
    {
        var done = new Btn("ГОТОВО", Pal.Violet, Pal.OnAccent);
        done.Clicked += async (_, _) => await Pop();
        return done;
    }

    View ShareResult(View card, string headline, bool temperament) =>
        Form.Link(temperament ? "Поделиться темпераментом" : "ПОДЕЛИТЬСЯ РЕЗУЛЬТАТОМ", Pal.TealInk, async () =>
        {
            if (sharing) return;
            sharing = true;
            beast?.Stop();
            try
            {
                string title = temperament ? $"Психея: мой темперамент — {headline}" : "Психея: " + quiz.Title;
                if (!await ShareCard.Share(card, title) && visible)
                    await Dlg.Alert(this, "НЕ ВЫШЛО", "Не удалось сделать картинку. Попробуй ещё раз.");
            }
            finally
            {
                sharing = false;
                if (visible) beast?.Start();
            }
        }, TextAlignment.Center);

    // в карточку для картинки — вывод и шкалы, подробности — ниже на экране
    void DominantView(VerticalStackLayout card, VerticalStackLayout stack, QOutcome res, bool temperament)
    {
        var main = res.Main!.Scale;
        if (!temperament)
            card.Children.Add(Ui.Text(main.Name.ToUpperInvariant(), 30, Pal.RedInk, true, TextAlignment.Center));
        card.Children.Add(Ui.Text(main.Tagline, 14, Pal.Ink2, true, TextAlignment.Center));

        double sum = Math.Max(1, res.Scores.Sum(x => x.Value));
        var rows = res.Scores.Select((x, i) => (
            x.Scale.Name,
            x.Value / sum,
            Math.Round(x.Value * 100 / sum) + "%",
            Pal.Cycle(i)));
        card.Children.Add(Ui.Card(Ui.Bars(rows), Pal.Paper, 14));

        string blend = AppState.BlendText(quiz, res);
        if (!string.IsNullOrEmpty(blend))
            stack.Children.Add(Ui.Card(Ui.Text(blend, 13), Pal.Amber, 12));

        if (!temperament) stack.Children.Add(Ui.Card(Ui.Text(main.Description, 14), Pal.Paper2, 12));
        if (main.Strengths.Count > 0) stack.Children.Add(Ui.Bullets("СИЛЬНЫЕ СТОРОНЫ", main.Strengths));
        if (main.WatchOut.Count > 0) stack.Children.Add(Ui.Bullets("НА ЧТО ОБРАТИТЬ ВНИМАНИЕ", main.WatchOut));
        if (main.StudyTips.Count > 0) stack.Children.Add(Ui.Bullets("КАК ТЕБЕ УЧИТЬСЯ", main.StudyTips));
        if (!string.IsNullOrEmpty(main.PsychFit))
            stack.Children.Add(Ui.Bullets("ЧТО ПОДОЙДЁТ В ПСИХОЛОГИИ", new[] { main.PsychFit }));
    }

    void ScalesView(VerticalStackLayout stack, QOutcome res, bool temperament)
    {
        if (!temperament && res.TypeTitle.Length > 0)
        {
            stack.Children.Add(Ui.Text(res.TypeTitle.ToUpperInvariant(), 30, Pal.RedInk, true, TextAlignment.Center));
            stack.Children.Add(Ui.Text(res.TypeText, 14, Pal.Ink2, false, TextAlignment.Center));
        }

        int i = 0;
        foreach (var sc in res.Scores)
        {
            var box = new VerticalStackLayout { Spacing = 6 };
            box.Children.Add(Ui.Text(sc.Scale.Name.ToUpperInvariant(), 14, Pal.Ink, true));
            box.Children.Add(Ui.Text($"{sc.Value} из {sc.Max}", 12, Pal.Ink2, true));
            box.Children.Add(new Bar(Pal.Cycle(i)) { Value = sc.Max == 0 ? 0 : (double)sc.Value / sc.Max });
            if (sc.Range != null)
            {
                box.Children.Add(Ui.Text(sc.Range.Title, 16, Pal.RedInk, true));
                box.Children.Add(Ui.Text(sc.Range.Text, 13));
            }
            stack.Children.Add(Ui.Box(box, Pal.Paper, 12));
            i++;
        }
    }
}
