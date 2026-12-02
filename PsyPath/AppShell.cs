using PsyPath.UI;
using PsyPath.Views;

namespace PsyPath;

public class AppShell : Shell
{
    public const int ProfileTab = 3;
    static readonly (string Title, string Icon, Type Page)[] Destinations =
    {
        ("Главная", "tab_home.png", typeof(PathPage)),
        ("Опросники", "tab_quiz.png", typeof(QuestionnairesPage)),
        ("Справочник", "tab_book.png", typeof(ReferencePage)),
        ("Профиль", "tab_profile.png", typeof(ProfilePage))
    };

    readonly TabBar tabs = new();
    internal bool UsesMapTabs { get; } = Services.Islands.Active == null;

    // tab — какая вкладка открыта сразу (после смены размера текста — профиль)
    public AppShell(int tab = 0)
    {
        // фон, пока первая вкладка ещё не нарисована: без него на долю секунды виден чёрный
        BackgroundColor = Pal.Bg;
        Shell.SetNavBarIsVisible(this, false);
        Shell.SetTabBarBackgroundColor(this, Pal.Paper);
        Shell.SetTabBarForegroundColor(this, Pal.Violet);
        Shell.SetTabBarTitleColor(this, Pal.Violet);
        Shell.SetTabBarUnselectedColor(this, Pal.Ink2);

        if (UsesMapTabs) Shell.SetTabBarIsVisible(this, false);
        foreach (var (title, icon, page) in Destinations)
            tabs.Items.Add(MakeTab(title, icon, page));
        Items.Add(tabs);
        if (tab > 0 && tab < tabs.Items.Count) tabs.CurrentItem = tabs.Items[tab];
    }

    internal View MapTabs(Page page) => new MapTabBar(Destinations, page.GetType(), new MapPalette(Services.Islands.MapTheme), index =>
    {
        if (tabs.CurrentItem != tabs.Items[index])
            ((IShellItemController)tabs).ProposeSection(tabs.Items[index], true);
    });

    static ShellContent MakeTab(string title, string icon, Type pageType)
    {
        return new ShellContent
        {
            Title = title,
            Icon = icon,
            ContentTemplate = new DataTemplate(pageType)
        };
    }
}
