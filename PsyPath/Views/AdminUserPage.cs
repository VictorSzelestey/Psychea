using System.Globalization;
using System.Text.Json;
using PsyPath.Services;
using PsyPath.UI;

namespace PsyPath.Views;

// карточка одного пользователя: прогресс, все его опросники с баллами по шкалам, пройденные уроки
public class AdminUserPage : AdminBase
{
    readonly long id;
    bool accountActionInProgress;

    public AdminUserPage(long id)
    {
        this.id = id;
        Show("ПОЛЬЗОВАТЕЛЬ", Message("ЗАГРУЗКА…"));
    }

    protected override void Refresh() => _ = Load();

    Task Load() => LoadStatistics(async cancel =>
    {
        if (Api.User?.IsAdmin != true)
        {
            Show("ПОЛЬЗОВАТЕЛЬ", Message("Управление пользователями доступно только администратору.", Pal.RedInk));
            return;
        }
        var owner = Api.User;
        var r = await Api.AdminUser(id);
        if (cancel.IsCancellationRequested) return;
        if (Api.User != owner) { Show("ПОЛЬЗОВАТЕЛЬ", Message("Нет доступа")); return; }
        RetryOffline(r, Load);
        if (!r.Ok)
        {
            Show("ПОЛЬЗОВАТЕЛЬ", Message(r.Error, Pal.RedInk));
            return;
        }

        var u = r.Body.GetProperty("user");
        var stack = List();

        stack.Children.Add(Message(r.Error));
        var head = new VerticalStackLayout { Spacing = 2 };
        head.Children.Add(Ui.Text(u.GetProperty("displayName").GetString()!.ToUpperInvariant(), 18, Pal.Ink, true));
        string role = u.GetProperty("role").GetString() ?? "user";
        string caption = role switch { "admin" => "АДМИН", "manager" => "МЕНЕДЖЕР", _ => "ПОЛЬЗОВАТЕЛЬ" };
        string login = u.GetProperty("login").GetString() ?? "";
        head.Children.Add(Ui.Text("@" + login + "  //  " + caption, 12, Pal.Ink2, true));
        head.Children.Add(Ui.Text($"Регистрация: {Date(u.GetProperty("createdAt"))}, последний вход: {Date(u.GetProperty("lastLoginAt"))}", 11, Pal.Ink2));
        stack.Children.Add(Ui.Box(head, Pal.Paper, 12));

        if (r.Status != 0)
        {
            stack.Children.Add(ActionButton("Написать сообщение", Pal.Paper2, Pal.Ink, async () =>
            {
                var text = await DisplayPromptAsync($"Сообщение для @{login}", "Текст уведомления", "Отправить", "Отмена", maxLength: 2000);
                if (string.IsNullOrWhiteSpace(text) || Api.User != owner) return;
                var sent = await Api.MessageUser(id, text);
                await Dlg.Alert(this, "СООБЩЕНИЕ", sent.Ok ? "Сообщение отправлено" : sent.Error);
            }));
            stack.Children.Add(ActionButton("Действия с аккаунтом", Pal.Paper2, Pal.Ink, () => AccountMenu(owner, login, role)));
            if (u.TryGetProperty("islandAccess", out var access) && access.ValueKind == JsonValueKind.Object)
                stack.Children.Add(IslandsCard(u, access, owner));
        }

        if (r.Status != 0 && role is ("user" or "manager"))
        {
            bool manager = role != "manager";
            stack.Children.Add(RoleButton(
                manager ? "НАЗНАЧИТЬ МЕНЕДЖЕРОМ" : "СНЯТЬ РОЛЬ МЕНЕДЖЕРА", Pal.Paper2, Pal.Ink,
                manager ? "manager" : "user",
                manager ? "НАЗНАЧИТЬ МЕНЕДЖЕРА?" : "СНЯТЬ РОЛЬ?",
                manager
                    ? "Пользователь сможет добавлять и редактировать справочник, уроки и опросники. Управление пользователями останется только у администратора."
                    : "Пользователь потеряет доступ к редактированию контента. Его прогресс сохранится.",
                manager ? "Роль менеджера назначена." : "Роль менеджера снята."));

            // админа потом снять нельзя — поэтому отдельная кнопка и прямое предупреждение
            stack.Children.Add(RoleButton(
                "НАЗНАЧИТЬ АДМИНОМ", Pal.RedInk, Pal.OnAccent, "admin", "НАЗНАЧИТЬ АДМИНА?",
                "Пользователь получит все права: управление пользователями, назначение админов и редактирование контента. Снять роль администратора потом будет нельзя.",
                "Роль администратора назначена."));
        }

        var grid = new Grid
        {
            ColumnSpacing = 8,
            RowSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) }
        };
        void Cell(string text, int row, int col, string[]? icon = null)
        {
            var lcd = Ui.Lcd(text, 13, icon);
            Grid.SetRow(lcd, row);
            Grid.SetColumn(lcd, col);
            grid.Children.Add(lcd);
        }
        Cell($"РЕЙТИНГ {u.GetProperty("rating").GetDouble():0}", 0, 0);
        Cell($"{u.GetProperty("totalXp").GetInt32()} XP", 0, 1, Icons.Bolt);
        Cell($"{u.GetProperty("streak").GetInt32()} ДН.", 1, 0, Icons.Flame);
        Cell($"ТОЧНОСТЬ {u.GetProperty("accuracy").GetInt32()}%", 1, 1);
        stack.Children.Add(grid);

        var pending = AdminStore.Pending(id);
        if (pending != null) stack.Children.Add(Message($"{(pending.Conflict ? "Конфликт · требуется решение" : "Ожидает отправки")} · Рейтинг {pending.Rating} · XP {pending.TotalXp}"));
        if (pending?.Conflict == true && r.Status != 0)
            stack.Children.Add(Form.Link("Оставить данные сервера", Pal.Ink, async () =>
            {
                AdminStore.AcceptServer(owner.Id, pending.Operation);
                await Load();
            }));
        if (u.TryGetProperty("revision", out var revision) && (pending == null || pending.Conflict && r.Status != 0))
            stack.Children.Add(Form.Link(pending == null ? "Изменить показатели" : "Сверить и повторить правку", Pal.TealInk, async () =>
            {
                var rating = await DisplayPromptAsync("Рейтинг", "От 0 до 1000", "Далее", "Отмена", keyboard: Keyboard.Numeric,
                    initialValue: u.GetProperty("rating").GetDouble().ToString(CultureInfo.CurrentCulture));
                if (rating == null) return;
                var xp = await DisplayPromptAsync("Опыт", "Всего XP", "Сохранить", "Отмена", keyboard: Keyboard.Numeric,
                    initialValue: u.GetProperty("totalXp").ToString());
                if (xp == null) return;
                if (!double.TryParse(rating, out double value) || !double.IsFinite(value) || value is < 0 or > 1000 || !int.TryParse(xp, out int points) || points < 0)
                { await Dlg.Alert(this, "ПОКАЗАТЕЛИ", "Проверь введённые значения"); return; }
                if (!AdminStore.Queue(owner.Id, new(Guid.NewGuid(), id, revision.GetDateTime(), value, points)))
                { await Dlg.Alert(this, "ПОКАЗАТЕЛИ", "Очередь уже занята"); return; }
                await AdminStore.Flush();
                await Load();
            }));
        if (r.Status == 0) { Show("ПОЛЬЗОВАТЕЛЬ", stack); return; }
        stack.Children.Add(Ui.Text("ОПРОСНИКИ", 12, Pal.RedInk, true));
        var quizzes = r.Body.GetProperty("questionnaires").EnumerateArray().ToList();
        if (quizzes.Count == 0) stack.Children.Add(Ui.Text("Опросники ещё не проходил.", 12, Pal.Ink2));
        foreach (var q in quizzes) stack.Children.Add(QuizCard(q));

        stack.Children.Add(Ui.Text("УРОКИ", 12, Pal.RedInk, true));
        var lessons = r.Body.GetProperty("lessons").EnumerateArray().ToList();
        if (lessons.Count == 0) stack.Children.Add(Ui.Text("Уроки ещё не проходил.", 12, Pal.Ink2));
        var titles = AppState.Lessons.Sections.SelectMany(s => s.Lessons).DistinctBy(l => l.Id).ToDictionary(l => l.Id, l => l.Title);
        foreach (var l in lessons)
        {
            string lid = l.GetProperty("lessonId").GetString() ?? "";
            var box = new VerticalStackLayout { Spacing = 2 };
            box.Children.Add(Ui.Text("▸ " + titles.GetValueOrDefault(lid, lid), 13, Pal.Ink, true));
            box.Children.Add(Ui.Text(
                $"{Date(l.GetProperty("finishedAt"))}  //  точность {l.GetProperty("accuracy").GetInt32()}%, ошибок {l.GetProperty("mistakes").GetInt32()}, +{l.GetProperty("xp").GetInt32()} XP",
                11, Pal.Ink2));
            stack.Children.Add(Ui.Card(box, Pal.Paper, 10));
        }

        Show("ПОЛЬЗОВАТЕЛЬ", stack, animate: true);
    });

    async Task AccountMenu(ApiUser owner, string login, string role)
    {
        const string delete = "Удалить аккаунт";
        const string reset = "Сбросить пароль";
        string[] actions = role == "admin" ? [] : [reset];
        var choice = await DisplayActionSheet($"Действия с @{login}", "Отмена", delete, actions);
        if (choice == reset)
        {
            if (!await Dlg.Confirm(this, reset,
                    $"Подтверди, что проверил личность владельца @{login}. Передай код лично владельцу.", "Выдать код", "Отмена")
                || Api.User != owner)
                return;
            var issued = await Api.IssuePasswordReset(id);
            if (Api.User != owner) return;
            if (!issued.Ok)
            {
                await Dlg.Alert(this, reset, issued.Error);
                return;
            }
            string? code = issued.Body.GetProperty("code").GetString();
            var expires = issued.Body.GetProperty("expiresAt").GetDateTimeOffset().ToLocalTime();
            await DisplayAlert("Одноразовый код", $"{code}\n\nДействует до {expires:HH:mm} по местному времени. Код показывается один раз.", "Готово");
            return;
        }
        if (choice != delete) return;
        if (!await Dlg.Confirm(this, delete, $"Удалить аккаунт @{login} вместе с прогрессом и результатами?", "Да", "Нет"))
            return;
        if (Api.User != owner) return;
        var result = await Api.AdminDeleteAccount(id);
        if (!result.Ok)
        {
            await Dlg.Alert(this, "АККАУНТ", result.Error);
            return;
        }
        if (Api.User != owner) return;
        AdminStore.DiscardDeletedAccount(id);
        if (owner.Id == id)
        {
            AdminStore.Forget(owner.Id);
            Api.Logout();
            AppState.ResetAll();
            await SwitchRoot(new NavigationPage(new LoginPage()));
        }
        else await Pop();
    }

    View IslandsCard(JsonElement user, JsonElement access, ApiUser owner)
    {
        var box = new VerticalStackLayout { Spacing = 8 };
        box.Children.Add(Ui.Text("ДОСТУП К ОСТРОВАМ", 12, Pal.RedInk, true));
        box.Children.Add(Ui.Text("Остров психологии открыт всегда.", 12, Pal.Ink2));
        var earned = user.TryGetProperty("islands", out var islands) && islands.ValueKind == JsonValueKind.Array
            ? islands.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out _))
                .Select(item => item.GetInt32()).ToHashSet()
            : new HashSet<int>();
        foreach (var island in Islands.All.Where(island => island.Number > 1 && !island.Soon))
        {
            var key = island.Number.ToString(CultureInfo.InvariantCulture);
            bool open = access.TryGetProperty(key, out var manual) && manual.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? manual.GetBoolean()
                : earned.Contains(island.Number);
            box.Children.Add(ActionButton($"{(open ? "Закрыть" : "Открыть")} «{island.Name}»",
                open ? Pal.Paper2 : Pal.Violet, open ? Pal.Ink : Pal.OnAccent, async () =>
                {
                    if (Api.User != owner) return;
                    var result = await Api.SetIslandAccess(id, island.Number, !open);
                    if (result.Ok) await Load();
                    else await Dlg.Alert(this, "ДОСТУП К ОСТРОВАМ", result.Error);
                }));
        }
        return Ui.Card(box, Pal.Paper, 12);
    }

    Btn ActionButton(string text, Color fill, Color ink, Func<Task> action)
    {
        var button = new Btn(text, fill, ink, 14) { MinimumHeightRequest = 48 };
        button.Clicked += async (_, _) =>
        {
            if (accountActionInProgress || Api.User?.IsAdmin != true) return;
            accountActionInProgress = true;
            button.Enabled = false;
            try { await action(); }
            finally { accountActionInProgress = false; button.Enabled = true; }
        };
        return button;
    }

    // кнопка смены роли: подтверждение, запрос, перезагрузка карточки
    Btn RoleButton(string text, Color fill, Color ink, string newRole, string title, string question, string done) =>
        ActionButton(text, fill, ink, async () =>
        {
            var owner = Api.User;
            if (!await Dlg.Confirm(this, title, question, "ПОДТВЕРДИТЬ", "ОТМЕНА") || Api.User != owner) return;
            var result = await Api.SetRole(id, newRole);
            if (!result.Ok) { await Dlg.Alert(this, "РОЛЬ НЕ ИЗМЕНЕНА", result.Error); return; }
            await Load();
            await Dlg.Alert(this, "ГОТОВО", done);
        });

    // результат опросника: заголовок и полоски по шкалам с их названиями из текущего контента
    static View QuizCard(JsonElement q)
    {
        string qid = q.GetProperty("questionnaireId").GetString() ?? "";
        var quiz = AppState.Questionnaires.FirstOrDefault(x => x.Id == qid);

        var box = new VerticalStackLayout { Spacing = 6 };
        box.Children.Add(Ui.Text((quiz?.Title ?? qid).ToUpperInvariant() + "  //  " + Date(q.GetProperty("takenAt")), 10, Pal.Ink2, true));
        box.Children.Add(Ui.Text(q.GetProperty("headline").GetString() ?? "", 14, Pal.Ink, true));

        var rows = new List<(string, double, string, Color)>();
        int i = 0;
        foreach (var s in q.GetProperty("scores").EnumerateArray())
        {
            string key = s.TryGetProperty("scale", out var k) ? k.GetString() ?? "" : "";
            int value = s.TryGetProperty("value", out var v) ? v.GetInt32() : 0;
            int max = s.TryGetProperty("max", out var m) ? m.GetInt32() : 0;
            var scale = quiz?.Scales.FirstOrDefault(x => x.Key == key);
            rows.Add(((scale?.Name ?? key), max == 0 ? 0 : (double)value / max, $"{value}/{max}", Pal.Cycle(i++)));
        }
        if (rows.Count > 0) box.Children.Add(Ui.Bars(rows));
        return Ui.Card(box, Pal.Paper, 12);
    }

    static string Date(JsonElement e) =>
        e.ValueKind == JsonValueKind.String
            ? DateTime.Parse(e.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime().ToString("dd.MM.yyyy HH:mm")
            : "—";
}
