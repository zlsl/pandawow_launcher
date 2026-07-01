namespace PandaWOW.Launcher.Models;

public sealed record RaidFilterOption(int Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record RaidClassOption(int? ClassId, int? SpecId, string Name)
{
    public override string ToString() => Name;
}

public sealed record RaidBossInfo(
    int Id,
    int MapId,
    string RaidName,
    string Name,
    string Icon);

public static class RaidLogsCatalog
{
    public static IReadOnlyList<RaidFilterOption> Difficulties { get; } =
    [
        new(0, "Все сложности"),
        new(3, "10 NM"),
        new(4, "25 NM"),
        new(5, "10 HC"),
        new(6, "25 HC"),
        new(7, "LFR"),
        new(14, "FLEX")
    ];

    public static IReadOnlyList<RaidFilterOption> Realms { get; } =
    [
        new(0, "Все миры"),
        new(10, "PandaWoW x100"),
        new(5, "PandaWoW x5"),
        new(3, "PandaWoW Fun")
    ];

    public static IReadOnlyList<RaidFilterOption> Roles { get; } =
    [
        new(9, "Все роли"),
        new(0, "Танк"),
        new(1, "Лекарь"),
        new(2, "Боец")
    ];

    public static IReadOnlyList<RaidClassOption> Classes { get; } =
    [
        new(null, null, "Все классы"),
        new(1, null, "Воин"), new(1, 71, "Воин · Оружие"),
        new(1, 72, "Воин · Неистовство"), new(1, 73, "Воин · Защита"),
        new(2, null, "Паладин"), new(2, 65, "Паладин · Свет"),
        new(2, 66, "Паладин · Защита"), new(2, 70, "Паладин · Воздаяние"),
        new(3, null, "Охотник"), new(3, 253, "Охотник · Повелитель зверей"),
        new(3, 254, "Охотник · Стрельба"), new(3, 255, "Охотник · Выживание"),
        new(4, null, "Разбойник"), new(4, 259, "Разбойник · Ликвидация"),
        new(4, 260, "Разбойник · Бой"), new(4, 261, "Разбойник · Скрытность"),
        new(5, null, "Жрец"), new(5, 256, "Жрец · Послушание"),
        new(5, 257, "Жрец · Свет"), new(5, 258, "Жрец · Тьма"),
        new(6, null, "Рыцарь смерти"), new(6, 250, "Рыцарь смерти · Кровь"),
        new(6, 251, "Рыцарь смерти · Лёд"), new(6, 252, "Рыцарь смерти · Нечестивость"),
        new(7, null, "Шаман"), new(7, 262, "Шаман · Стихии"),
        new(7, 263, "Шаман · Совершенствование"), new(7, 264, "Шаман · Исцеление"),
        new(8, null, "Маг"), new(8, 62, "Маг · Тайная магия"),
        new(8, 63, "Маг · Огонь"), new(8, 64, "Маг · Лёд"),
        new(9, null, "Чернокнижник"), new(9, 265, "Чернокнижник · Колдовство"),
        new(9, 266, "Чернокнижник · Демонология"), new(9, 267, "Чернокнижник · Разрушение"),
        new(10, null, "Монах"), new(10, 268, "Монах · Хмелевар"),
        new(10, 269, "Монах · Танцующий с ветром"), new(10, 270, "Монах · Ткач туманов"),
        new(11, null, "Друид"), new(11, 102, "Друид · Баланс"),
        new(11, 103, "Друид · Сила зверя"), new(11, 104, "Друид · Страж"),
        new(11, 105, "Друид · Исцеление")
    ];

    public static IReadOnlyList<RaidBossInfo> Bosses { get; } =
    [
        B(1602, 1136, "Осада Оргриммара", "Глубиний", "boss_immerseus"),
        B(1598, 1136, "Осада Оргриммара", "Павшие защитники", "boss_golden_lotus_council"),
        B(1624, 1136, "Осада Оргриммара", "Норусхен", "boss_norushen"),
        B(1604, 1136, "Осада Оргриммара", "Ша Гордыни", "boss_sha_of_pride"),
        B(1622, 1136, "Осада Оргриммара", "Галакрас", "boss_galakras"),
        B(1600, 1136, "Осада Оргриммара", "Железный исполин", "boss_iron_juggernaut"),
        B(1606, 1136, "Осада Оргриммара", "Кор'кронские тёмные шаманы", "boss_korkron_dark_shaman"),
        B(1603, 1136, "Осада Оргриммара", "Генерал Назгрим", "boss_general_nazgrim"),
        B(1595, 1136, "Осада Оргриммара", "Малкорок", "boss_malkorok"),
        B(1594, 1136, "Осада Оргриммара", "Трофеи Пандарии", "boss_spolis_of_pandaria"),
        B(1599, 1136, "Осада Оргриммара", "Ток Кровожадный", "boss_thok_the_bloodthirsty"),
        B(1601, 1136, "Осада Оргриммара", "Мастер осады Черноплавс", "boss_siegecrafter_blackfuse"),
        B(1593, 1136, "Осада Оргриммара", "Идеалы клакси", "boss_klaxxi_paragons"),
        B(1623, 1136, "Осада Оргриммара", "Гаррош Адский Крик", "boss_garrosh_hellscream"),
        B(1577, 1098, "Престол Гроз", "Джин'рок Разрушитель", "boss_jinrokh_the_breaker"),
        B(1575, 1098, "Престол Гроз", "Хорридон", "boss_horridon"),
        B(1570, 1098, "Престол Гроз", "Совет старейшин", "boss_council_of_elders"),
        B(1565, 1098, "Престол Гроз", "Тортос", "boss_tortos"),
        B(1578, 1098, "Престол Гроз", "Мегера", "boss_megaera"),
        B(1573, 1098, "Престол Гроз", "Цзи-Кунь", "boss_ji_kun"),
        B(1572, 1098, "Престол Гроз", "Дуруму Позабытый", "boss_durumu"),
        B(1574, 1098, "Престол Гроз", "Изначалий", "boss_primordius"),
        B(1576, 1098, "Престол Гроз", "Тёмный Анимус", "boss_dark_animus"),
        B(1559, 1098, "Престол Гроз", "Кон Железный", "boss_iron_qon"),
        B(1560, 1098, "Престол Гроз", "Наложницы-близнецы", "boss_empyreal_queens"),
        B(1579, 1098, "Престол Гроз", "Лэй Шэнь", "boss_lei_shen"),
        B(1580, 1098, "Престол Гроз", "Ра-ден", "boss_ra_den"),
        B(1409, 996, "Терраса Вечной Весны", "Вечные защитники", "boss_protector_kaolan"),
        B(1505, 996, "Терраса Вечной Весны", "Цулон", "boss_tsulong"),
        B(1506, 996, "Терраса Вечной Весны", "Лэй Ши", "boss_lei_shi"),
        B(1431, 996, "Терраса Вечной Весны", "Ша Страха", "boss_sha_of_fear"),
        B(1507, 1009, "Сердце Страха", "Императорский визирь Зор'лок", "boss_imperial_vizier_zorlok"),
        B(1504, 1009, "Сердце Страха", "Повелитель клинков Та'як", "boss_blade_lord_tayak"),
        B(1463, 1009, "Сердце Страха", "Гаралон", "boss_garalon"),
        B(1498, 1009, "Сердце Страха", "Повелитель ветров Мел'джарак", "boss_wind_lord_meljarak"),
        B(1499, 1009, "Сердце Страха", "Ваятель янтаря Ун'сок", "boss_amber_shaper_unsok"),
        B(1501, 1009, "Сердце Страха", "Великая императрица Шек'зир", "boss_grand_empress_shekzeer"),
        B(1395, 1008, "Подземелья Могу'шан", "Каменные стражи", "boss_cobalt_guardian"),
        B(1390, 1008, "Подземелья Могу'шан", "Фэн Проклятый", "boss_feng_the_accursed"),
        B(1434, 1008, "Подземелья Могу'шан", "Душелов Гара'джал", "boss_garajal_the_spiritbinder"),
        B(1436, 1008, "Подземелья Могу'шан", "Призрачные короли", "boss_zian_of_the_endless_shadow"),
        B(1500, 1008, "Подземелья Могу'шан", "Элегон", "boss_elegon"),
        B(1407, 1008, "Подземелья Могу'шан", "Воля императора", "boss_jan_xi")
    ];

    public static string DifficultyName(int id) =>
        Difficulties.FirstOrDefault(item => item.Id == id)?.Name ?? $"#{id}";

    public static string RealmName(int id) =>
        Realms.FirstOrDefault(item => item.Id == id)?.Name ?? $"Realm {id}";

    public static RaidBossInfo? FindBoss(int encounterId) =>
        Bosses.FirstOrDefault(item => item.Id == encounterId);

    public static string ClassColor(int id) => id switch
    {
        1 => "#C79C6E", 2 => "#F58CBA", 3 => "#ABD473", 4 => "#FFF569",
        5 => "#FFFFFF", 6 => "#C41F3B", 7 => "#0070DE", 8 => "#69CCF0",
        9 => "#9482C9", 10 => "#00FF96", 11 => "#FF7D0A", _ => "#D7DEE9"
    };

    private static RaidBossInfo B(
        int id,
        int mapId,
        string raid,
        string name,
        string icon) => new(id, mapId, raid, name, icon);
}
