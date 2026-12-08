using PsyPath.Models;
using PsyPath.UI;

namespace PsyPath.Services;

// остров на главной: разделы уроков, тема и картинка. Number — порядок открытия.
// Image — картинки island_<Image>.webp и island_<Image>_gray.webp, Box — где остров на карте (доли её стороны),
// Decor — чем украшены кружки уроков на острове. Soon — остров показан, но пока закрыт для всех
public record Island(int Number, string Name, string Image, int[] Sections, string Theme, Rect Box, string Decor, bool Soon = false);

// четыре острова вместо общего списка разделов: открыт первый, следующий — когда пройдены все уроки предыдущего.
// Заработанные открытия сохраняются, а администратор может отдельно изменить доступ к острову.
public static class Islands
{
    public static readonly Island[] All =
    {
        new(1, "Остров психологии", "reason", new[] { 1, 2, 13 }, "lilac", new Rect(0.16, 0.754, 0.44, 0.233), "crystal"),
        new(2, "Джунгли физиологии", "jungle", new[] { 17, 18, 19 }, "jungle", new Rect(0.4, 0.506, 0.44, 0.233), "vine"),
        new(3, "Остров зависимостей", "night", new[] { 20, 21, 22 }, "cosmo", new Rect(0.16, 0.258, 0.44, 0.233), "star"),
        new(4, "Астрал", "astral", new[] { 14, 15, 16 }, "astral", new Rect(0.37, 0.002, 0.50, 0.251), "gold")
    };

    // остров, на котором сейчас игрок; null — карта. Не сохраняется: приложение открывается на карте
    public static Island? Active { get; private set; }

    public static Island? Find(int number) => All.FirstOrDefault(i => i.Number == number);

    // На каждой тропе только разделы её программы и в заданном островом порядке.
    public static List<Section> SectionsOf(Island island) =>
        island.Sections.SelectMany(id => AppState.Lessons.Sections.Where(section => section.Id == id).Take(1)).ToList();

    public static List<Lesson> LessonsOf(Island island) => SectionsOf(island).SelectMany(s => s.Lessons).ToList();

    // В Джунглях уровень рейтинга не подменяет прохождение уроков новой программы.
    public static bool IsMastered(Island island, Lesson lesson) => island.Number != 2 && AppState.IsMastered(lesson);

    public static bool IsPassed(Island island, Lesson lesson) => AppState.IsDone(lesson) || IsMastered(island, lesson);

    public static bool Finished(Island island)
    {
        var lessons = LessonsOf(island);
        return lessons.Count > 0 && lessons.All(lesson => IsPassed(island, lesson));
    }

    public static bool IsOpen(Island island) =>
        !island.Soon && (island.Number == 1 ||
            AppState.P.AdminIslandAccess.GetValueOrDefault(island.Number, AppState.P.Islands.Contains(island.Number)));

    // открывает остров, предыдущий которого пройден; true — что-то открылось и прогресс надо сохранить
    public static bool Update()
    {
        bool changed = false;
        for (int i = 1; i < All.Length; i++)
        {
            var island = All[i];
            if (island.Soon || AppState.P.Islands.Contains(island.Number) ||
                !AppState.P.AdminIslandAccess.GetValueOrDefault(island.Number, true)) continue;
            var prev = All[i - 1];
            if (!IsOpen(prev) || !Finished(prev)) continue;
            AppState.P.Islands.Add(island.Number);
            changed = true;
        }
        return changed;
    }

    // открытые острова, для которых карта ещё не показала, как падает замок
    public static List<Island> NotShown() =>
        All.Where(i => i.Number > 1 && IsOpen(i) && !AppState.P.IslandsShown.Contains(i.Number)).ToList();

    public static Theme ThemeOf(Island island) => Themes.Find(island.Theme);

    public static Theme MapTheme => Themes.All.FirstOrDefault(t => t.Id == AppState.P.Theme && t.Island == 0) ?? Themes.Find("rose");

    // Тема меню: на острове — его, в архипелаге — выбранная в магазине. У карты своя палитра.
    public static Theme CurrentTheme => Active != null ? ThemeOf(Active) : MapTheme;

    // тема острова доступна в магазине, когда остров открыт; остальные темы — по цене
    public static bool ThemeOpen(Theme t) => t.Island == 0 || (Find(t.Island) is { } island && IsOpen(island));

    // на остров или обратно на карту (null): тема и музыка меняются, экраны перестраивает вызывающий
    public static void Enter(Island? island)
    {
        Active = island;
        Pal.Apply(CurrentTheme);
        _ = Music.UseTheme();
    }
}
