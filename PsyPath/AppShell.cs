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
    (int Destination, double[] Expansion)? tabTransition;

    // tab — какая вкладка открыта сразу (после смены размера текста — профиль)
    public AppShell(int tab = 0, bool showIslandLessons = false)
    {
        // фон, пока первая вкладка ещё не нарисована: без него на долю секунды виден чёрный
        BackgroundColor = tab == 0 && Services.Islands.Active == null ? MapPalette.SeaWater : Services.Islands.CurrentTheme.Bg;
        Shell.SetNavBarIsVisible(this, false);
        Shell.SetTabBarIsVisible(this, false);
        foreach (var (title, icon, page) in Destinations)
            tabs.Items.Add(MakeTab(title, icon, page, showIslandLessons));
        Items.Add(tabs);
        if (tab > 0 && tab < tabs.Items.Count) tabs.CurrentItem = tabs.Items[tab];
    }

    internal MapTabBar MapTabs(Page page)
    {
        bool sea = page is PathPage && Services.Islands.Active == null;
        var palette = sea ? MapPalette.Sea : new MapPalette(Services.Islands.CurrentTheme);
        return new MapTabBar(Destinations, page.GetType(), palette, sea, SelectTab);
    }

    void SelectTab(int index, double[] expansion)
    {
        if (tabs.CurrentItem == tabs.Items[index]) return;
        tabTransition = (index, expansion);
        if (!((IShellItemController)tabs).ProposeSection(tabs.Items[index], true))
            tabTransition = null;
    }

    internal void AnimateTabs(MapTabBar bar)
    {
        if (tabTransition is not { } transition || transition.Destination != bar.SelectedIndex) return;
        tabTransition = null;
        bar.AnimateFrom(transition.Expansion);
    }

    static ShellContent MakeTab(string title, string icon, Type pageType, bool showIslandLessons)
    {
        return new ShellContent
        {
            Title = title,
            Icon = icon,
            ContentTemplate = pageType == typeof(PathPage)
                ? new DataTemplate(() => new PathPage(showIslandLessons))
                : new DataTemplate(pageType)
        };
    }
}
