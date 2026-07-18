using System.Globalization;

namespace PandaWOW.Launcher.Localization;

public static class LocalizationCatalog
{
    private const string DefaultLauncherLanguage = "en-US";
    private const string DefaultGameLanguage = "enUS";

    private static readonly Dictionary<string, string> GameLanguageFallbackMap =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["uk"] = "ruRU",
            ["ja"] = "enUS",
        };
    public static IReadOnlyList<LanguageOption> LauncherLanguages { get; } =
    [
        new("en-US", "English"), new("de-DE", "Deutsch"),
        new("es-ES", "Español"), new("fr-FR", "Français"),
        new("ru-RU", "Русский"), new("uk-UA", "Українська"),
        new("ko-KR", "한국어"), new("zh-Hans-CN", "简体中文")
    ];

    public static IReadOnlyList<LanguageOption> GameLanguages { get; } =
    [
        new("enUS", "English"), new("deDE", "Deutsch"),
        new("esES", "Español (EU)"), new("esMX", "Español (América Latina)"),
        new("frFR", "Français"), new("itIT", "Italiano"),
        new("koKR", "한국어"), new("ptBR", "Português (Brasil)"),
        new("ptPT", "Português"), new("ruRU", "Русский"),
        new("zhCN", "简体中文"), new("zhTW", "繁體中文")
    ];

    public static string ResolveLauncherLanguage(CultureInfo? culture = null)
    {
        culture ??= CultureInfo.InstalledUICulture;

        foreach (var language in LauncherLanguages)
        {
            if (language.Code.Equals(culture.Name, StringComparison.OrdinalIgnoreCase))
            {
                return language.Code;
            }
        }

        var twoLetter = culture.TwoLetterISOLanguageName;
        if (twoLetter.Equals("zh", StringComparison.OrdinalIgnoreCase)
            && (culture.Name.Contains("TW", StringComparison.OrdinalIgnoreCase)
                || culture.Name.Contains("Hant", StringComparison.OrdinalIgnoreCase)))
        {
            return DefaultLauncherLanguage;
        }

        foreach (var language in LauncherLanguages)
        {
            if (language.Code.StartsWith(twoLetter, StringComparison.OrdinalIgnoreCase))
            {
                return language.Code;
            }
        }

        return DefaultLauncherLanguage;
    }

    public static string ResolveGameLanguage(CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentUICulture;
        var full = culture.Name.Replace("-", string.Empty);
        var twoLetter = culture.TwoLetterISOLanguageName;

        foreach (var language in GameLanguages)
        {
            if (language.Code.Equals(full, StringComparison.OrdinalIgnoreCase))
            {
                return language.Code;
            }
        }

        foreach (var language in GameLanguages)
        {
            if (language.Code.StartsWith(twoLetter, StringComparison.OrdinalIgnoreCase))
            {
                return language.Code;
            }
        }

        if (GameLanguageFallbackMap.TryGetValue(twoLetter, out var mapped))
        {
            foreach (var language in GameLanguages)
            {
                if (language.Code.Equals(mapped, StringComparison.OrdinalIgnoreCase))
                {
                    return language.Code;
                }
            }
        }

        return DefaultGameLanguage;
    }

    public static LauncherText GetText(string code)
    {
        var result = new Dictionary<string, string>(
            Translations[DefaultLauncherLanguage],
            StringComparer.Ordinal);
        foreach (var (key, value) in ExtraTranslations[DefaultLauncherLanguage])
        {
            result[key] = value;
        }
        if (Translations.TryGetValue(code, out var text))
        {
            foreach (var (key, value) in text)
            {
                result[key] = value;
            }
        }
        if (ExtraTranslations.TryGetValue(code, out var extra))
        {
            foreach (var (key, value) in extra)
            {
                result[key] = value;
            }
        }
        return new LauncherText(result);
    }

    private static readonly IReadOnlyDictionary<string, Dictionary<string, string>>
        ExtraTranslations =
            new Dictionary<string, Dictionary<string, string>>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["en-US"] = new()
                {
                    ["TransferGameData"] = "Transfer data from the game",
                    ["BridgeAddonDebug"] = "Bridge addon debug",
                    ["FullCheck"] = "FULL CHECK",
                    ["UpdateWine"] = "UPDATE WINE",
                    ["Realm"] = "Realm",
                    ["SavedAccounts"] = "Saved accounts",
                    ["AddAccount"] = "ADD ACCOUNT",
                    ["DeleteAccount"] = "DELETE",
                    ["CancelOperation"] = "CANCEL",
                    ["PleaseWait"] = "Please wait…",
                    ["AttentionRequired"] = "Attention required",
                    ["ErrorLogTitle"] = "Error details",
                    ["ErrorLogHint"] = "Click for detailed log",
                    ["ErrorLogMore"] = "Details…",
                    ["CopyErrorLog"] = "COPY",
                    ["CloseErrorLog"] = "CLOSE",
                    ["Error"] = "Error",
                    ["OperationCancelled"] = "Operation cancelled",
                    ["GameRunning"] = "GAME RUNNING",
                    ["GameRunningDetail"] = "The launcher is monitoring the game process.",
                    ["GameExited"] = "Game closed",
                    ["GameCrashed"] = "The game exited unexpectedly",
                    ["RepairAfterCrash"] = "Run Repair if the client keeps crashing.",
                    ["RemainingTime"] = "about {0} remaining",
                    ["CheckingClient"] = "Checking client",
                    ["CheckingUpdates"] = "Checking updates",
                    ["StartingGame"] = "Starting game",
                    ["DownloadingAndStarting"] = "Downloading and starting",
                    ["Characters"] = "CHARACTERS",
                    ["CharactersDescription"] = "Equipment, bags, bank and progress",
                    ["CharactersUnavailable"] = "Available after the first PandaWoW Bridge import",
                    ["NewsCategory"] = "NEWS",
                    ["NewsDefaultTitle"] = "PandaWOW news",
                    ["OpenFullPublication"] = "Open the full publication",
                    ["CalendarCategory"] = "CALENDAR",
                    ["CalendarEventDescription"] = "In-game calendar event.",
                    ["EventNowEndsToday"] = "Live now · ends today",
                    ["EventNowDaysRemaining"] = "Live now · {0} day(s) remaining",
                    ["EventStartsToday"] = "Starts today · {0}",
                    ["EventStartsInDays"] = "Starts in {0} day(s)",
                    ["NewsUnavailableTitle"] = "News is temporarily unavailable",
                    ["NewsUnavailableSummary"] = "Open the PandaWOW forum to see the latest publications.",
                    ["ForumLabel"] = "FORUM",
                    ["MissingArticleLink"] = "This news item has no full publication link.",
                    ["ArticleLoadFailed"] = "Could not load the full text. Open the publication in your browser.",
                    ["LinkOpenFailed"] = "Could not open the link"
                    ,
                    ["UpdateLauncher"] = "UPDATE LAUNCHER",
                    ["LauncherUpdateTitle"] = "Launcher update",
                    ["LauncherUpdatePrompt"] = "PandaWOW Launcher {0} is available. Install it now?",
                    ["UpdateLauncherNow"] = "UPDATE",
                    ["SkipLauncherUpdate"] = "SKIP THIS VERSION",
                    ["CheckingLauncherUpdate"] = "Checking launcher update",
                    ["DownloadingLauncherUpdate"] = "Downloading launcher update",
                    ["LauncherUpToDate"] = "The latest launcher version is already installed.",
                    ["LauncherUpdateUnavailable"] = "Launcher updates are available on Windows only."
                    ,
                    ["LauncherUpdateDescription"] = "WHAT'S NEW",
                    ["LauncherUpdateNoDescription"] = "No release description was provided."
                    ,
                    ["UpdateLauncherHoldHint"] = "Hold to install the latest GitHub release even if it is the same or older.",
                    ["RefreshLogonStatus"] = "Check logon server now",
                    ["LogonStatusChecking"] = "Checking logon…",
                    ["LogonStatusOnline"] = "online",
                    ["LogonStatusOffline"] = "offline",
                    ["LogonStatusTimeout"] = "timeout",
                    ["LogonAuthOk"] = "OK",
                    ["LogonAuthUnknownAccount"] = "Unknown account",
                    ["LogonAuthIncorrectPassword"] = "Incorrect password",
                    ["LogonAuthBanned"] = "Banned",
                    ["LogonAuthSuspended"] = "Suspended",
                    ["LogonAuthVersionInvalid"] = "Version invalid",
                    ["LogonAuthVersionUpdate"] = "Version update required",
                    ["LogonAuthAlreadyOnline"] = "Already online",
                    ["LogonAuthInvalidProtocol"] = "Protocol response",
                    ["LogonAuthUnexpectedResponse"] = "Unexpected response"
                },
                ["ru-RU"] = new()
                {
                    ["TransferGameData"] = "Передавать данные из игры",
                    ["BridgeAddonDebug"] = "Отладка аддона Bridge",
                    ["FullCheck"] = "ПОЛНАЯ ПРОВЕРКА",
                    ["UpdateWine"] = "ОБНОВИТЬ WINE",
                    ["Realm"] = "Игровой мир",
                    ["SavedAccounts"] = "Сохранённые аккаунты",
                    ["AddAccount"] = "ДОБАВИТЬ",
                    ["DeleteAccount"] = "УДАЛИТЬ",
                    ["CancelOperation"] = "ОТМЕНА",
                    ["PleaseWait"] = "Пожалуйста, подождите…",
                    ["AttentionRequired"] = "Требуется внимание",
                    ["ErrorLogTitle"] = "Подробности ошибки",
                    ["ErrorLogHint"] = "Нажмите для подробного лога",
                    ["ErrorLogMore"] = "Подробнее…",
                    ["CopyErrorLog"] = "КОПИРОВАТЬ",
                    ["CloseErrorLog"] = "ЗАКРЫТЬ",
                    ["Error"] = "Ошибка",
                    ["OperationCancelled"] = "Операция отменена",
                    ["GameRunning"] = "ИГРА ЗАПУЩЕНА",
                    ["GameRunningDetail"] = "Лаунчер следит за игровым процессом.",
                    ["GameExited"] = "Игра завершена",
                    ["GameCrashed"] = "Игра завершилась с ошибкой",
                    ["RepairAfterCrash"] = "Если сбой повторяется, запустите восстановление файлов.",
                    ["RemainingTime"] = "осталось примерно {0}",
                    ["CheckingClient"] = "Проверка клиента",
                    ["CheckingUpdates"] = "Проверка обновлений",
                    ["StartingGame"] = "Запуск игры",
                    ["DownloadingAndStarting"] = "Скачивание и запуск",
                    ["Characters"] = "ПЕРСОНАЖИ",
                    ["CharactersDescription"] = "Экипировка, сумки, банк и прогресс",
                    ["CharactersUnavailable"] = "Станет доступно после первого импорта PandaWoW Bridge",
                    ["NewsCategory"] = "НОВОСТЬ",
                    ["NewsDefaultTitle"] = "Новость PandaWOW",
                    ["OpenFullPublication"] = "Открыть полную публикацию",
                    ["CalendarCategory"] = "КАЛЕНДАРЬ",
                    ["CalendarEventDescription"] = "Событие игрового календаря.",
                    ["EventNowEndsToday"] = "Идёт сейчас · закончится сегодня",
                    ["EventNowDaysRemaining"] = "Идёт сейчас · до окончания {0} дн.",
                    ["EventStartsToday"] = "Начнётся сегодня · {0}",
                    ["EventStartsInDays"] = "Начнётся через {0} дн.",
                    ["NewsUnavailableTitle"] = "Новости временно недоступны",
                    ["NewsUnavailableSummary"] = "Откройте форум PandaWOW, чтобы увидеть последние публикации.",
                    ["ForumLabel"] = "ФОРУМ",
                    ["MissingArticleLink"] = "У новости отсутствует ссылка на полную публикацию.",
                    ["ArticleLoadFailed"] = "Не удалось загрузить полный текст. Откройте публикацию в браузере.",
                    ["LinkOpenFailed"] = "Не удалось открыть ссылку"
                    ,
                    ["UpdateLauncher"] = "ОБНОВИТЬ ЛАУНЧЕР",
                    ["LauncherUpdateTitle"] = "Обновление лаунчера",
                    ["LauncherUpdatePrompt"] = "Доступна версия PandaWOW Launcher {0}. Установить её сейчас?",
                    ["UpdateLauncherNow"] = "ОБНОВИТЬ",
                    ["SkipLauncherUpdate"] = "ПРОПУСТИТЬ ВЕРСИЮ",
                    ["CheckingLauncherUpdate"] = "Проверка обновления лаунчера",
                    ["DownloadingLauncherUpdate"] = "Скачивание обновления лаунчера",
                    ["LauncherUpToDate"] = "Уже установлена актуальная версия лаунчера.",
                    ["LauncherUpdateUnavailable"] = "Обновление лаунчера доступно только в Windows."
                    ,
                    ["LauncherUpdateDescription"] = "ОПИСАНИЕ РЕЛИЗА",
                    ["LauncherUpdateNoDescription"] = "Описание релиза отсутствует."
                    ,
                    ["UpdateLauncherHoldHint"] = "Удерживайте, чтобы установить последний GitHub-релиз, даже если версия совпадает или старее.",
                    ["RefreshLogonStatus"] = "Проверить logon сейчас",
                    ["LogonStatusChecking"] = "Проверка logon…",
                    ["LogonStatusOnline"] = "онлайн",
                    ["LogonStatusOffline"] = "офлайн",
                    ["LogonStatusTimeout"] = "таймаут",
                    ["LogonAuthOk"] = "OK",
                    ["LogonAuthUnknownAccount"] = "Неизвестный аккаунт",
                    ["LogonAuthIncorrectPassword"] = "Неверный пароль",
                    ["LogonAuthBanned"] = "Забанен",
                    ["LogonAuthSuspended"] = "Приостановлен",
                    ["LogonAuthVersionInvalid"] = "Неверная версия",
                    ["LogonAuthVersionUpdate"] = "Нужно обновление версии",
                    ["LogonAuthAlreadyOnline"] = "Уже в сети",
                    ["LogonAuthInvalidProtocol"] = "Ответ протокола",
                    ["LogonAuthUnexpectedResponse"] = "Неожиданный ответ"
                },
                ["de-DE"] = new()
                {
                    ["RefreshLogonStatus"] = "Logon-Server jetzt prüfen",
                    ["LogonStatusChecking"] = "Logon wird geprüft…",
                    ["LogonStatusOnline"] = "online",
                    ["LogonStatusOffline"] = "offline",
                    ["LogonStatusTimeout"] = "Zeitüberschreitung",
                    ["LogonAuthOk"] = "OK",
                    ["LogonAuthUnknownAccount"] = "Unbekanntes Konto",
                    ["LogonAuthIncorrectPassword"] = "Falsches Passwort",
                    ["LogonAuthBanned"] = "Gesperrt",
                    ["LogonAuthSuspended"] = "Ausgesetzt",
                    ["LogonAuthVersionInvalid"] = "Ungültige Version",
                    ["LogonAuthVersionUpdate"] = "Versionsupdate erforderlich",
                    ["LogonAuthAlreadyOnline"] = "Bereits online",
                    ["LogonAuthInvalidProtocol"] = "Protokollantwort",
                    ["LogonAuthUnexpectedResponse"] = "Unerwartete Antwort"
                },
                ["es-ES"] = new()
                {
                    ["RefreshLogonStatus"] = "Comprobar logon ahora",
                    ["LogonStatusChecking"] = "Comprobando logon…",
                    ["LogonStatusOnline"] = "en línea",
                    ["LogonStatusOffline"] = "sin conexión",
                    ["LogonStatusTimeout"] = "tiempo de espera",
                    ["LogonAuthOk"] = "OK",
                    ["LogonAuthUnknownAccount"] = "Cuenta desconocida",
                    ["LogonAuthIncorrectPassword"] = "Contraseña incorrecta",
                    ["LogonAuthBanned"] = "Bloqueada",
                    ["LogonAuthSuspended"] = "Suspendida",
                    ["LogonAuthVersionInvalid"] = "Versión no válida",
                    ["LogonAuthVersionUpdate"] = "Se requiere actualizar la versión",
                    ["LogonAuthAlreadyOnline"] = "Ya en línea",
                    ["LogonAuthInvalidProtocol"] = "Respuesta del protocolo",
                    ["LogonAuthUnexpectedResponse"] = "Respuesta inesperada"
                },
                ["fr-FR"] = new()
                {
                    ["RefreshLogonStatus"] = "Vérifier le logon maintenant",
                    ["LogonStatusChecking"] = "Vérification du logon…",
                    ["LogonStatusOnline"] = "en ligne",
                    ["LogonStatusOffline"] = "hors ligne",
                    ["LogonStatusTimeout"] = "délai dépassé",
                    ["LogonAuthOk"] = "OK",
                    ["LogonAuthUnknownAccount"] = "Compte inconnu",
                    ["LogonAuthIncorrectPassword"] = "Mot de passe incorrect",
                    ["LogonAuthBanned"] = "Banni",
                    ["LogonAuthSuspended"] = "Suspendu",
                    ["LogonAuthVersionInvalid"] = "Version invalide",
                    ["LogonAuthVersionUpdate"] = "Mise à jour de version requise",
                    ["LogonAuthAlreadyOnline"] = "Déjà en ligne",
                    ["LogonAuthInvalidProtocol"] = "Réponse du protocole",
                    ["LogonAuthUnexpectedResponse"] = "Réponse inattendue"
                },
                ["uk-UA"] = new()
                {
                    ["RefreshLogonStatus"] = "Перевірити logon зараз",
                    ["LogonStatusChecking"] = "Перевірка logon…",
                    ["LogonStatusOnline"] = "онлайн",
                    ["LogonStatusOffline"] = "офлайн",
                    ["LogonStatusTimeout"] = "таймаут",
                    ["LogonAuthOk"] = "OK",
                    ["LogonAuthUnknownAccount"] = "Невідомий акаунт",
                    ["LogonAuthIncorrectPassword"] = "Невірний пароль",
                    ["LogonAuthBanned"] = "Забанений",
                    ["LogonAuthSuspended"] = "Призупинений",
                    ["LogonAuthVersionInvalid"] = "Невірна версія",
                    ["LogonAuthVersionUpdate"] = "Потрібне оновлення версії",
                    ["LogonAuthAlreadyOnline"] = "Вже в мережі",
                    ["LogonAuthInvalidProtocol"] = "Відповідь протоколу",
                    ["LogonAuthUnexpectedResponse"] = "Несподівана відповідь"
                },
                ["ko-KR"] = new()
                {
                    ["RefreshLogonStatus"] = "지금 로그인 서버 확인",
                    ["LogonStatusChecking"] = "로그인 서버 확인 중…",
                    ["LogonStatusOnline"] = "온라인",
                    ["LogonStatusOffline"] = "오프라인",
                    ["LogonStatusTimeout"] = "시간 초과",
                    ["LogonAuthOk"] = "OK",
                    ["LogonAuthUnknownAccount"] = "알 수 없는 계정",
                    ["LogonAuthIncorrectPassword"] = "잘못된 비밀번호",
                    ["LogonAuthBanned"] = "차단됨",
                    ["LogonAuthSuspended"] = "정지됨",
                    ["LogonAuthVersionInvalid"] = "잘못된 버전",
                    ["LogonAuthVersionUpdate"] = "버전 업데이트 필요",
                    ["LogonAuthAlreadyOnline"] = "이미 온라인",
                    ["LogonAuthInvalidProtocol"] = "프로토콜 응답",
                    ["LogonAuthUnexpectedResponse"] = "예기치 않은 응답"
                },
                ["zh-Hans-CN"] = new()
                {
                    ["RefreshLogonStatus"] = "立即检查登录服务器",
                    ["LogonStatusChecking"] = "正在检查登录服务器…",
                    ["LogonStatusOnline"] = "在线",
                    ["LogonStatusOffline"] = "离线",
                    ["LogonStatusTimeout"] = "超时",
                    ["LogonAuthOk"] = "OK",
                    ["LogonAuthUnknownAccount"] = "未知账户",
                    ["LogonAuthIncorrectPassword"] = "密码错误",
                    ["LogonAuthBanned"] = "已封禁",
                    ["LogonAuthSuspended"] = "已暂停",
                    ["LogonAuthVersionInvalid"] = "版本无效",
                    ["LogonAuthVersionUpdate"] = "需要更新版本",
                    ["LogonAuthAlreadyOnline"] = "已在线",
                    ["LogonAuthInvalidProtocol"] = "协议响应",
                    ["LogonAuthUnexpectedResponse"] = "意外响应"
                }
            };

    private static Dictionary<string, string> T(params string[] v)
    {
        string[] keys =
        [
            "Website", "Forum", "Account", "RaidLogs", "Login", "Eyebrow",
            "HeroTitle", "HeroSubtitle", "LatestNews", "AllNews", "News",
            "NewsDescription", "Settings", "SettingsDescription", "Addons",
            "AddonsDescription", "Repair", "RepairDescription",             "LauncherLanguage",
            "GameLanguage", "Use64BitClient",
            "EnableConsole", "EnableDxvk", "DxvkHud",
            "GraphicsApi", "GraphicsApiAuto", "GraphicsApiD3d9",
            "GraphicsApiD3d11", "GraphicsApiOpenGl",
            "Save", "SettingsSaved", "ClientState", "Play",
            "Update", "LoadingArticle", "OpenPublication",
            "LoginDialogTitle", "LoginField", "PasswordField", "TwoFactorHint",
            "Ok", "Cancel", "LoginValidationError", "EmailValidationError",
            "UpdateAddonsCatalog", "AddonsPackVersion", "AddonsCatalogUpToDate",
            "AddonsCatalogUpdated", "AddonsNotInstalled", "AddonsRequiresClient"
        ];
        return keys.Zip(v).ToDictionary(pair => pair.First, pair => pair.Second);
    }

    private static readonly IReadOnlyDictionary<string, Dictionary<string, string>> Translations =
        new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["en-US"] = T(
                "WEBSITE", "FORUM", "ACCOUNT", "RAID LOGS", "LOG IN",
                "PANDAWOW • GAME WORLD", "YOUR ADVENTURE\nSTARTS HERE",
                "Install the client, follow updates and enter the game.",
                "LATEST NEWS", "ALL NEWS  →", "NEWS", "Latest publications and updates",
                "SETTINGS", "Game path and launch options", "ADDONS",
                "Addon catalog and installation", "REPAIR", "Check and restore game files",
                "Launcher language", "Game language",
                "64-bit client",
                "Enable console", "Enable DXVK", "DXVK HUD",
                "Graphics API", "Auto", "DirectX 9", "DirectX 11", "OpenGL",
                "SAVE", "Settings saved", "CLIENT STATUS",
                "PLAY", "UPDATE", "Loading full article…", "OPEN PUBLICATION",
                "SIGN IN", "Email", "Password",
                "If two-factor authentication is enabled, enter the code in the game client.",
                "OK", "Cancel", "Enter email and password.", "Enter a valid email.",
                "UPDATE CATALOG", "Pack version: {0}", "Catalog is up to date",
                "Catalog updated to {0}",
                "Catalog not loaded",
                "Install the client first."),
            ["de-DE"] = T(
                "WEBSEITE", "FORUM", "KONTO", "RAID-LOGS", "ANMELDEN",
                "PANDAWOW • SPIELWELT", "DEIN ABENTEUER\nBEGINNT HIER",
                "Installiere den Client, verfolge Updates und starte ins Spiel.",
                "NEUESTE NACHRICHTEN", "ALLE NACHRICHTEN  →", "NACHRICHTEN",
                "Neueste Beiträge und Updates", "EINSTELLUNGEN",
                "Spielpfad und Startoptionen", "ADDONS", "Addon-Katalog und Installation",
                "REPARIEREN", "Spieldateien prüfen und wiederherstellen",
                "Launcher-Sprache", "Spielsprache",
                "64-Bit-Client",
                "Konsole aktivieren", "DXVK aktivieren", "DXVK-HUD",
                "Grafik-API", "Auto", "DirectX 9", "DirectX 11", "OpenGL",
                "SPEICHERN", "Einstellungen gespeichert", "CLIENT-STATUS",
                "SPIELEN", "AKTUALISIEREN",
                "Vollständiger Artikel wird geladen…", "BEITRAG ÖFFNEN",
                "ANMELDEN", "Email", "Passwort",
                "Bei aktivierter Zwei-Faktor-Authentifizierung geben Sie den Code im Spielclient ein.",
                "OK", "Abbrechen", "Email und Passwort eingeben.", "Gültige Email eingeben.",
                "KATALOG AKTUALISIEREN", "Paketversion: {0}", "Katalog ist aktuell",
                "Katalog aktualisiert auf {0}",
                "Katalog nicht geladen",
                "Installieren Sie zuerst den Client."),
            ["es-ES"] = T(
                "SITIO", "FORO", "CUENTA", "REGISTROS DE BANDA", "ENTRAR",
                "PANDAWOW • MUNDO DE JUEGO", "TU AVENTURA\nEMPIEZA AQUÍ",
                "Instala el cliente, sigue las novedades y entra al juego.",
                "ÚLTIMAS NOTICIAS", "TODAS LAS NOTICIAS  →", "NOTICIAS",
                "Últimas publicaciones y novedades", "AJUSTES",
                "Ruta del juego y opciones de inicio", "ADDONS",
                "Catálogo e instalación de addons", "REPARAR",
                "Comprobar y restaurar archivos", "Idioma del launcher",
                "Idioma del juego",
                "Cliente de 64 bits",
                "Activar consola", "Activar DXVK", "HUD de DXVK",
                "API gráfica", "Auto", "DirectX 9", "DirectX 11", "OpenGL", "GUARDAR",
                "Ajustes guardados", "ESTADO DEL CLIENTE",
                "JUGAR", "ACTUALIZAR", "Cargando noticia completa…", "ABRIR PUBLICACIÓN",
                "ENTRAR", "Email", "Contraseña",
                "Si la autenticación en dos pasos está activada, introduce el código en el cliente del juego.",
                "Aceptar", "Cancelar", "Introduce email y contraseña.", "Introduce un email válido.",
                "ACTUALIZAR CATÁLOGO", "Versión del paquete: {0}", "El catálogo está actualizado",
                "Catálogo actualizado a {0}",
                "Catálogo no cargado",
                "Instala el cliente primero."),
            ["fr-FR"] = T(
                "SITE", "FORUM", "COMPTE", "JOURNAUX DE RAID", "CONNEXION",
                "PANDAWOW • MONDE DE JEU", "VOTRE AVENTURE\nCOMMENCE ICI",
                "Installez le client, suivez les mises à jour et entrez en jeu.",
                "DERNIÈRES ACTUALITÉS", "TOUTES LES ACTUALITÉS  →", "ACTUALITÉS",
                "Dernières publications et mises à jour", "PARAMÈTRES",
                "Dossier du jeu et options de lancement", "ADDONS",
                "Catalogue et installation des addons", "RÉPARER",
                "Vérifier et restaurer les fichiers", "Langue du launcher",
                "Langue du jeu",
                "Client 64 bits",
                "Activer la console", "Activer DXVK", "HUD DXVK",
                "API graphique", "Auto", "DirectX 9", "DirectX 11", "OpenGL", "ENREGISTRER",
                "Paramètres enregistrés", "ÉTAT DU CLIENT",
                "JOUER", "METTRE À JOUR", "Chargement de l’article complet…", "OUVRIR LA PUBLICATION",
                "CONNEXION", "Email", "Mot de passe",
                "Si l’authentification à deux facteurs est activée, saisissez le code dans le client de jeu.",
                "OK", "Annuler", "Saisissez l’email et le mot de passe.", "Saisissez un email valide.",
                "METTRE À JOUR LE CATALOGUE", "Version du pack : {0}", "Le catalogue est à jour",
                "Catalogue mis à jour vers {0}",
                "Catalogue non chargé",
                "Installez d’abord le client."),
            ["ru-RU"] = T(
                "САЙТ", "ФОРУМ", "ЛИЧНЫЙ КАБИНЕТ", "ЛОГИ РЕЙДОВ", "ВОЙТИ",
                "PANDAWOW • ИГРОВОЙ МИР", "ВАШЕ ПРИКЛЮЧЕНИЕ\nНАЧИНАЕТСЯ ЗДЕСЬ",
                "Установите клиент, следите за обновлениями и отправляйтесь в игру.",
                "ПОСЛЕДНИЕ НОВОСТИ", "ВСЕ НОВОСТИ  →", "НОВОСТИ",
                "Последние публикации и обновления", "НАСТРОЙКИ",
                "Путь к игре и параметры запуска", "АДДОНЫ",
                "Каталог и установка дополнений", "ИСПРАВИТЬ",
                "Проверить и восстановить файлы", "Язык лаунчера",
                "Язык игры",
                "x64 клиент",
                "Включить консоль", "Включить DXVK", "DXVK HUD",
                "Графический API", "Авто", "DirectX 9", "DirectX 11", "OpenGL", "СОХРАНИТЬ",
                "Настройки сохранены", "СОСТОЯНИЕ КЛИЕНТА",
                "В ИГРУ", "ОБНОВИТЬ", "Загрузка полной новости…", "ОТКРЫТЬ ПУБЛИКАЦИЮ",
                "ВХОД", "Email", "Пароль",
                "При включённой двухфакторной авторизации код нужно будет ввести в игровом клиенте.",
                "ОК", "Отмена", "Введите email и пароль.", "Введите корректный email.",
                "ОБНОВИТЬ КАТАЛОГ", "Версия пака: {0}", "Каталог актуален",
                "Каталог обновлён до {0}",
                "Каталог не загружен",
                "Сначала установите клиент."),
            ["uk-UA"] = T(
                "САЙТ", "ФОРУМ", "ОСОБИСТИЙ КАБІНЕТ", "ЛОГИ РЕЙДІВ", "УВІЙТИ",
                "PANDAWOW • ІГРОВИЙ СВІТ", "ВАША ПРИГОДА\nПОЧИНАЄТЬСЯ ТУТ",
                "Встановіть клієнт, стежте за оновленнями та вирушайте у гру.",
                "ОСТАННІ НОВИНИ", "УСІ НОВИНИ  →", "НОВИНИ",
                "Останні публікації та оновлення", "НАЛАШТУВАННЯ",
                "Шлях до гри та параметри запуску", "АДДОНИ",
                "Каталог і встановлення доповнень", "ВИПРАВИТИ",
                "Перевірити та відновити файли", "Мова лаунчера",
                "Мова гри",
                "x64 клієнт",
                "Увімкнути консоль", "Увімкнути DXVK", "DXVK HUD",
                "Графічний API", "Авто", "DirectX 9", "DirectX 11", "OpenGL", "ЗБЕРЕГТИ",
                "Налаштування збережено", "СТАН КЛІЄНТА",
                "У ГРУ", "ОНОВИТИ", "Завантаження повної новини…", "ВІДКРИТИ ПУБЛІКАЦІЮ",
                "ВХІД", "Email", "Пароль",
                "Якщо увімкнено двофакторну авторизацію, код потрібно буде ввести в ігровому клієнті.",
                "ОК", "Скасувати", "Введіть email і пароль.", "Введіть коректний email.",
                "ОНОВИТИ КАТАЛОГ", "Версія паку: {0}", "Каталог актуальний",
                "Каталог оновлено до {0}",
                "Каталог не завантажено",
                "Спочатку встановіть клієнт."),
            ["ko-KR"] = T(
                "웹사이트", "포럼", "계정", "레이드 로그", "로그인",
                "PANDAWOW • 게임 세계", "당신의 모험이\n여기서 시작됩니다",
                "클라이언트를 설치하고 업데이트를 확인한 뒤 게임을 시작하세요.",
                "최신 뉴스", "모든 뉴스  →", "뉴스", "최신 게시물 및 업데이트",
                "설정", "게임 경로 및 실행 옵션", "애드온", "애드온 목록 및 설치",
                "복구", "게임 파일 확인 및 복구", "런처 언어",
                "게임 언어",
                "64비트 클라이언트",
                "콘솔 사용", "DXVK 사용", "DXVK HUD",
                "그래픽 API", "자동", "DirectX 9", "DirectX 11", "OpenGL",
                "저장", "설정이 저장되었습니다", "클라이언트 상태",
                "게임 시작", "업데이트", "전체 뉴스 불러오는 중…", "게시물 열기",
                "로그인", "Email", "비밀번호",
                "2단계 인증이 활성화된 경우 코드는 게임 클라이언트에서 입력해야 합니다.",
                "확인", "취소", "이메일과 비밀번호를 입력하세요.", "올바른 이메일을 입력하세요.",
                "카탈로그 업데이트", "팩 버전: {0}", "카탈로그가 최신입니다",
                "카탈로그가 {0}(으)로 업데이트되었습니다",
                "카탈로그가 로드되지 않았습니다",
                "먼저 클라이언트를 설치하세요."),
            ["zh-Hans-CN"] = T(
                "网站", "论坛", "账户", "团队日志", "登录",
                "PANDAWOW • 游戏世界", "您的冒险\n从这里开始",
                "安装客户端，关注更新并进入游戏。",
                "最新消息", "全部消息  →", "消息", "最新公告和更新",
                "设置", "游戏路径和启动选项", "插件", "插件目录和安装",
                "修复", "检查并修复游戏文件", "启动器语言",
                "游戏语言",
                "64 位客户端",
                "启用控制台", "启用 DXVK", "DXVK HUD",
                "图形 API", "自动", "DirectX 9", "DirectX 11", "OpenGL",
                "保存", "设置已保存", "客户端状态",
                "进入游戏", "更新", "正在加载完整消息…", "打开原文",
                "登录", "Email", "密码",
                "如果启用了双重身份验证，请在游戏客户端中输入验证码。",
                "确定", "取消", "请输入邮箱和密码。", "请输入有效的邮箱。",
                "更新目录", "插件包版本：{0}", "目录已是最新",
                "目录已更新至 {0}",
                "目录未加载",
                "请先安装客户端。"),
        };
}
