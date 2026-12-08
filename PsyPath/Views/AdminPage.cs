using PsyPath.Services;
using PsyPath.UI;

namespace PsyPath.Views;

// главный экран админки: переходы к пользователям, статистике и контенту
public class AdminPage : AdminBase
{
    public AdminPage()
    {
        Show("АДМИН", Message("ЗАГРУЗКА…"));
    }

    protected override void Refresh()
    {
        if (Api.User?.CanEditContent != true)
        {
            Show("КОНТЕНТ", Message("Нет доступа к управлению контентом.", Pal.RedInk));
            return;
        }
        var stack = List();
        if (Api.User.IsAdmin)
        {
            var users = new Btn("ПОЛЬЗОВАТЕЛИ ▶", Pal.Paper2);
            users.Clicked += async (_, _) => await Push(new AdminUsersPage());
            stack.Children.Add(users);
            var stats = new Btn("Статистика", Pal.Paper2);
            stats.Clicked += async (_, _) => await Push(new AdminStatsPage());
            stack.Children.Add(stats);
            var promo = new Btn("ПРОМОКОДЫ ▶", Pal.Paper2);
            promo.Clicked += async (_, _) => await Push(new AdminPromoPage());
            stack.Children.Add(promo);
            stack.Children.Add(CrystalsCard());
        }
        AddContentLinks(stack);
        Show(Api.User.IsAdmin ? "АДМИН" : "КОНТЕНТ", stack, animate: true);
    }

    // кристаллы себе: проверить магазин без прохождения уроков. Только у админа
    View CrystalsCard()
    {
        var box = new VerticalStackLayout { Spacing = 8 };
        box.Children.Add(Ui.Text("КРИСТАЛЛЫ АДМИНУ", 12, Pal.RedInk, true));
        var balance = Ui.Lcd(Crystals.Balance.ToString(), 16, Icons.Crystal, Pal.Teal, Pal.Cyan);
        balance.HorizontalOptions = LayoutOptions.Center;
        balance.Padding = new Thickness(18, 8);
        box.Children.Add(balance);

        var row = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) }
        };
        int col = 0;
        foreach (int n in new[] { 100, 1000 })
        {
            var give = new Btn($"+{n}", Pal.Violet, Pal.OnAccent, 15);
            give.Clicked += (_, _) =>
            {
                if (Api.User?.IsAdmin != true) return;
                Crystals.Earn(n);
                AppState.Save();
                Sound.Play("ok");
                ((Label)((HorizontalStackLayout)balance.Content!).Children[1]).Text = Crystals.Balance.ToString();
            };
            Grid.SetColumn(give, col++);
            row.Children.Add(give);
        }
        box.Children.Add(row);
        box.Children.Add(Ui.Text("Начисляются на этот аккаунт и уходят на сервер вместе с прогрессом.", 11, Pal.Ink2));
        return Ui.Card(box, Pal.Paper, 12);
    }

    void AddContentLinks(VerticalStackLayout stack)
    {
        stack.Children.Add(Ui.Text("Добавляй и редактируй материалы, которые увидят пользователи приложения.", 14));
        foreach (var (name, title) in new[] { ("reference", "СПРАВОЧНИК"), ("lessons", "УРОКИ"),
            ("questionnaires", "ОПРОСНИКИ"), ("rating", "РЕЙТИНГ И УРОВНИ") })
        {
            var edit = new Btn(title + " ✎", Pal.Amber) { MinimumHeightRequest = 48 };
            edit.Clicked += async (_, _) => await Push(new AdminContentPage(name));
            stack.Children.Add(edit);
        }
    }
}
