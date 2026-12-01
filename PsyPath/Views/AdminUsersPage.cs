using PsyPath.Services;
using PsyPath.UI;

namespace PsyPath.Views;

public class AdminUsersPage : AdminBase
{
    int page;
    bool loading;
    public AdminUsersPage()
    {
        Show("ПОЛЬЗОВАТЕЛИ", Message("ЗАГРУЗКА…"));
    }

    protected override void Refresh() => _ = Load();

    async Task Load()
    {
        if (loading) return;
        if (Api.User?.IsAdmin != true)
        {
            Show("ПОЛЬЗОВАТЕЛИ", Message("Нет доступа к управлению пользователями.", Pal.RedInk));
            return;
        }
        loading = true;
        var r = await Api.AdminUsers(page);
        var summary = await Api.AdminSummary();
        loading = false;
        RetryOffline(r, Load);
        if (Api.User?.IsAdmin != true) { Show("ПОЛЬЗОВАТЕЛИ", Message("Нет доступа")); return; }
        if (!r.Ok)
        {
            Show("ПОЛЬЗОВАТЕЛИ", Message(r.Error, Pal.RedInk));
            return;
        }

        var stack = List();
        int count = 0;
        foreach (var u in r.Body.EnumerateArray())
        {
            count++;
            string role = u.GetProperty("role").GetString() ?? "";
            string caption = role switch { "admin" => "  //  АДМИН", "manager" => "  //  МЕНЕДЖЕР", _ => "  //  ПОЛЬЗОВАТЕЛЬ" };
            var lastActive = u.GetProperty("lastActive");
            var box = new VerticalStackLayout { Spacing = 3 };
            box.Children.Add(Ui.Text(
                $"{u.GetProperty("displayName").GetString()}  @{u.GetProperty("login").GetString()}" + caption,
                14, Pal.Ink, true));
            box.Children.Add(Ui.Text(
                $"РЕЙТИНГ {u.GetProperty("rating").GetDouble():0}  //  XP {u.GetProperty("totalXp").GetInt32()}  //  СЕРИЯ {u.GetProperty("streak").GetInt32()}",
                12, Pal.Ink2, true));
            box.Children.Add(Ui.Text(
                $"Уроков: {u.GetProperty("lessonsFinished").GetInt64()}, точность {u.GetProperty("accuracy").GetInt32()}%, " +
                $"активность: {(lastActive.ValueKind == System.Text.Json.JsonValueKind.String ? lastActive.GetString() : "—")}",
                11));
            var card = Ui.Card(box, role == "admin" ? Pal.Paper2 : Pal.Paper, 12);
            long id = u.GetProperty("id").GetInt64();
            Ui.OnTap(card, async () => await Push(new AdminUserPage(id)));
            stack.Children.Add(card);
        }
        stack.Children.Insert(0, Message(r.Error));
        if (summary.Ok)
        {
            var o = summary.Body;
            stack.Children.Insert(0, Message($"Всего {o.GetProperty("users")} · Администраторы {o.GetProperty("admins")} · Менеджеры {o.GetProperty("managers")}"));
        }
        if (page > 0) stack.Children.Add(Form.Link("◀ Предыдущая", Pal.Ink, async () => { page--; await Load(); }));
        if (count == 25) stack.Children.Add(Form.Link("Следующая ▶", Pal.Ink, async () => { page++; await Load(); }));
        Show("ПОЛЬЗОВАТЕЛИ", stack, animate: true);
    }
}
