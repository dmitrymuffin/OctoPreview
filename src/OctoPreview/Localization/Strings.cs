using System.Collections.Generic;

namespace OctoPreview.Localization;

public enum Language
{
    English,
    Russian,
}

/// <summary>
/// UI text in the two supported languages.
///
/// There were four. Chinese and Spanish were machine-shaped guesses nobody who
/// speaks them had read, and with 362 keys - a good number of them built by
/// joining a prefix to a value, so no compiler can see a gap - the only honest
/// choice was to stop claiming them. They come back from a glossary, done by
/// somebody who speaks the language, or they do not come back.
///
/// One flat table rather than resource files: every string is visible side by side
/// here, which is what makes a missing or drifted translation obvious. Lookup falls
/// back to English, and then to the key itself, so a gap shows up as readable text
/// instead of an empty control.
///
/// Language is chosen at startup. Applying it live would mean rebuilding the whole
/// window - including the hotkey fields and the group editor mid-edit - which is
/// not worth the failure modes for a setting changed once.
/// </summary>
public static class L
{
    public static Language Current { get; set; } = Language.English;

    /// <summary>
    /// The language a setup with no settings of its own starts in: Russian on a
    /// Windows shown in Russian, English on any other (owner, 28.12: two
    /// languages for now, and Russian only where the system is Russian itself -
    /// not Ukrainian, not Kazakh, not anything written in the same letters).
    /// Asked once, at the first start; the choice in the settings wins after.
    /// </summary>
    public static string SystemCode(System.Globalization.CultureInfo? shown = null) =>
        string.Equals((shown ?? System.Globalization.CultureInfo.CurrentUICulture).TwoLetterISOLanguageName, "ru", System.StringComparison.OrdinalIgnoreCase)
            ? "ru"
            : "en";

    /// <summary>
    /// A config that asks for a language this build no longer has falls back to
    /// English rather than to the key names, which is what an unknown code used
    /// to do to every label on screen.
    /// </summary>
    public static Language Parse(string? code) => code?.ToLowerInvariant() switch
    {
        "ru" => Language.Russian,
        _    => Language.English,
    };

    public static string CodeOf(Language language) => language switch
    {
        Language.Russian => "ru",
        _ => "en",
    };

    /// <summary>Name of each language written in that language.</summary>
    public static string NameOf(Language language) => language switch
    {
        Language.Russian => "Русский",
        _ => "English",
    };

    public static string T(string key)
    {
        if (!Table.TryGetValue(key, out var row)) return key;

        var index = (int)Current;
        if (index < row.Length && !string.IsNullOrEmpty(row[index])) return row[index];

        return row.Length > 0 && !string.IsNullOrEmpty(row[0]) ? row[0] : key;
    }

    public static string T(string key, params object[] args) => string.Format(T(key), args);

    /// <summary>A name the player gave, or the stand-in for one they left empty.</summary>
    public static string Named(string name) => name.Length > 0 ? name : T("Unnamed");

    /// <summary>
    /// The same lookup in a language that is not the current one. Used for the
    /// restart prompt, which has to be readable in the language just picked - the
    /// player who selects Русский cannot be asked to parse an English button first.
    /// </summary>
    public static string In(Language language, string key)
    {
        if (!Table.TryGetValue(key, out var row)) return key;

        var index = (int)language;
        if (index < row.Length && !string.IsNullOrEmpty(row[index])) return row[index];

        return row.Length > 0 && !string.IsNullOrEmpty(row[0]) ? row[0] : key;
    }

    /// <summary>
    /// The whole table, for the test that guards it. A good number of keys are
    /// built by joining a prefix to an enum value - "Blink" + mode, "Kind" +
    /// rule - and no compiler can see those, so a gap in them is invisible
    /// until it renders as a bare key on somebody's screen.
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> All => Table;

    // Order of each row: English, Russian.
    private static readonly Dictionary<string, string[]> Table = new()
    {
        ["TabPreviews"] = new[] { "Previews & groups", "Превью и группы" },
        ["TabGlobal"]   = new[] { "Settings", "Настройки" },
        ["TabClientSettings"] = new[] { "Settings transfer", "Перенос настроек" },
        ["NavCollapse"] = new[] { "Collapse the menu to icons", "Свернуть меню до иконок" },
        ["NavExpand"]   = new[] { "Expand the menu", "Развернуть меню" },
        ["NavPin"]      = new[] { "Keep the menu open", "Закрепить меню развёрнутым" },
        ["ClientSettingsSearching"] = new[] { "Looking for game settings…", "Поиск настроек игры…" },
        ["ClientSettingsNone"] = new[] { "No game settings found in {0}.", "Настройки игры не найдены в {0}." },
        ["ClientSettingsFrom"] = new[] { "From", "Откуда" },
        ["ClientSettingsTo"] = new[] { "To", "Куда" },
        ["ClientSettingsProfileItem"] = new[] { "{0} / {1} — {2} pilots", "{0} / {1} — пилотов: {2}" },
        ["ClientSettingsPackItem"] = new[] { "From file: {0} — {1} pilots", "Из файла: {0} — пилотов: {1}" },
        ["ClientSettingsImport"] = new[] { "Load from a file", "Загрузить из файла" },
        ["ClientSettingsForget"] = new[] { "Remove this file", "Убрать этот файл" },
        ["ClientSettingsIdle"] = new[] { "No clients running: settings can be copied.", "Клиенты закрыты: можно копировать настройки." },
        ["ClientSettingsAccount"] = new[] { "Pilot's account", "Аккаунт пилота" },
        ["ClientSettingsRefLearnt"] = new[]
        {
            "worked out automatically (matches: {0})",
            "определён автоматически (совпадений: {0})",
        },
        ["ClientSettingsRefSaid"] = new[] { "set by you", "указан вами" },
        ["ClientSettingsExport"] = new[] { "Save the source to a file", "Сохранить источник в файл" },
        ["ClientSettingsHoldsCharacter"] = new[]
        {
            "Contains: positions of {0} windows, panels, list and inventory views — {1} KB",
            "Содержит: расположение {0} окон, панели, вид списков и инвентаря — {1} КБ",
        },
        ["ClientSettingsHoldsAccount"] = new[]
        {
            "Contains: overview ({0} presets, {1} tabs), {2} shortcuts, {3} \"don't ask again\" answers, sound, general interface settings — {4} KB",
            "Содержит: обзор ({0} пресетов, {1} вкладок), {2} горячих клавиш, {3} ответов «не спрашивать снова», звук, общие настройки интерфейса — {4} КБ",
        },
        ["ClientSettingsUnreadable"] = new[]
        {
            "The settings file doesn't read ({0}) and won't be copied.",
            "Файл настроек не читается ({0}) и не будет скопирован.",
        },
        ["PilotLibraryShow"] = new[] { "Expand pilot list", "Развернуть список пилотов" },
        ["PilotLibraryHide"] = new[] { "Collapse pilot list", "Свернуть список пилотов" },
        ["PilotLibraryEmpty"] = new[] { "No pilots yet", "Пилотов пока нет" },
        ["ClientSettingsAllPilots"] = new[] { "all pilots", "все пилоты" },
        ["ClientSettingsAccountId"] = new[] { "account {0}", "аккаунт {0}" },
        ["ClientSettingsAccountSaved"] = new[] { "saved {0}", "сохранён {0}" },
        ["ClientSettingsSumWindows"] = new[] { "{0}'s window layout goes to: {1}.", "Раскладку окон {0} получат: {1}." },
        ["ClientSettingsSumAccounts"] = new[] { "Account settings go to: {0}.", "Настройки аккаунта получат: {0}." },
        ["ClientSettingsSumAlso"] = new[] { "Pilots of the same accounts get it too: {0}.", "Их получат и пилоты тех же аккаунтов: {0}." },
        ["ClientSettingsSumNoRefAccount"] = new[]
        {
            "The source's account is unknown — account settings won't be copied.",
            "Аккаунт источника неизвестен — настройки аккаунта не скопируются.",
        },
        ["ClientSettingsSumBackup"] = new[]
        {
            "A backup is saved before copying.",
            "Перед копированием сохранится резервная копия.",
        },
        ["ClientSettingsApply"] = new[] { "Copy", "Копировать" },
        ["ClientSettingsRestore"] = new[] { "Backups", "Резервные копии" },
        ["ClientSettingsRestoreNone"] = new[]
        {
            "No backups yet.",
            "Резервных копий пока нет.",
        },
        ["ClientSettingsRestoreCounts"] = new[] { "pilots: {0}, accounts: {1}", "пилотов: {0}, аккаунтов: {1}" },
        ["ClientSettingsRestoreProfile"] = new[] { "Profile: {0}", "Профиль: {0}" },
        ["ClientSettingsRestorePilots"] = new[] { "Window layout: {0}", "Раскладка окон: {0}" },
        ["ClientSettingsRestoreAccounts"] = new[] { "Account settings: {0}", "Настройки аккаунта: {0}" },
        ["ClientSettingsNoteTransfer"] = new[] { "before copying from {0}", "перед копированием с {0}" },
        ["ClientSettingsNoteWhole"] = new[] { "before copying profile {0} over {1}", "перед копированием профиля {0} поверх {1}" },
        ["ClientSettingsNoteRestore"] = new[] { "before restoring from {0}", "перед восстановлением копии от {0}" },
        ["ClientSettingsBackups"] = new[] { "Open the folder", "Открыть папку" },
        ["ClientSettingsConfirmTitle"] = new[] { "Settings transfer", "Перенос настроек" },
        ["ClientSettingsConfirm"] = new[]
        {
            "Source: {0}\n\n{1}\n\nCopy now?",
            "Источник: {0}\n\n{1}\n\nКопировать?",
        },
        ["ClientSettingsUndoConfirm"] = new[] { "Restore the backup from {0}?\n\n{1}\n\nThese files will be overwritten. Their current state is saved first, so this can be undone too.", "Восстановить копию от {0}?\n\n{1}\n\nЭти файлы будут перезаписаны. Их текущее состояние сначала сохранится, так что восстановление тоже можно отменить." },
        ["ClientSettingsUndone"] = new[] { "Restored {0} files from the backup of {1}.", "Восстановлено файлов: {0}, из копии от {1}." },
        ["ClientSettingsErrClients"] = new[]
        {
            "A client is running. Close every client and try again.",
            "Запущен клиент. Закройте все клиенты и повторите.",
        },
        ["ClientSettingsErrSource"] = new[]
        {
            "The source file can't be used: {0}. Nothing was changed.",
            "Файл источника нельзя использовать: {0}. Ничего не изменено.",
        },
        ["ClientSettingsErrOutside"] = new[]
        {
            "Refused: {0} isn't a game settings file. Nothing was changed.",
            "{0} — не файл настроек игры. Ничего не изменено.",
        },
        ["ClientSettingsErrBackup"] = new[]
        {
            "The backup couldn't be written ({0}), so nothing was changed.",
            "Не удалось создать резервную копию ({0}), поэтому ничего не изменено.",
        },
        ["ClientSettingsErrCopy"] = new[]
        {
            "Copying stopped, files written: {0}. {1}. The backup is kept.",
            "Копирование прервано, записано файлов: {0}. {1}. Резервная копия сохранена.",
        },
        ["ClientSettingsErrNoBackup"] = new[] { "The backup can't be read: {0}.", "Не удаётся прочитать копию: {0}." },
        ["ClientSettingsAutoLast"] = new[] { "Last run: {0}", "Последний запуск: {0}" },
        ["ClientSettingsAutoTitle"] = new[] { "Window layout", "Раскладка окон" },
        ["ClientSettingsAutoDone"] = new[]
        {
            "{0}'s window layout applied to pilots: {1}. A backup was saved.",
            "Раскладка окон {0} применена к пилотам: {1}. Резервная копия сохранена.",
        },
        ["ClientSettingsAutoFailed"] = new[] { "Couldn't apply the window layout: {0}", "Не удалось применить раскладку окон: {0}" },
        ["ClientSettingsAutoNoReference"] = new[]
        {
            "The rule's source ({0}) is no longer in its profile. Nothing was written.",
            "Источника из правила ({0}) больше нет в профиле. Ничего не записано.",
        },
        ["ClientSettingsSets"] = new[]
        {
            "Sets",
            "Наборы",
        },
        ["ClientSettingsSet"] = new[]
        {
            "Set",
            "Набор",
        },
        ["ClientSettingsSetName"] = new[]
        {
            "Set {0}",
            "Набор {0}",
        },
        ["ClientSettingsSetNameField"] = new[]
        {
            "Set name",
            "Название набора",
        },
        ["ClientSettingsSetsLine"] = new[]
        {
            "A set has its own source and its own pilots. Sets do not change each other, and a pilot is in one set only.",
            "У набора свой источник и свои пилоты. Наборы не меняют друг друга, пилот входит только в один набор.",
        },
        ["ClientSettingsSetNew"] = new[]
        {
            "New set from the selection",
            "Новый набор из выбранных",
        },
        ["ClientSettingsSetTaken"] = new[]
        {
            "The set is created. Some of its pilots were in other sets and left them: {0}.",
            "Набор создан. Часть пилотов была в других наборах и вышла из них: {0}.",
        },
        ["ClientSettingsSetSource"] = new[]
        {
            "Source: {0}",
            "Источник: {0}",
        },
        ["ClientSettingsSetNoSource"] = new[]
        {
            "The set has no source. Pick one in the first column.",
            "У набора нет источника. Выберите его в первой колонке.",
        },
        ["ClientSettingsSetLead"] = new[]
        {
            "Make {0} the source of the set",
            "Сделать источником набора: {0}",
        },
        ["ClientSettingsSetLed"] = new[]
        {
            "The source of set \"{0}\" is now {1}.",
            "Источник набора «{0}» теперь {1}.",
        },
        ["ClientSettingsSetOwn"] = new[]
        {
            "Own layout, not changed automatically: {0}.",
            "Своя раскладка, автоматически не меняется: {0}.",
        },
        ["ClientSettingsSetOwnBack"] = new[]
        {
            "Return to the set's layout",
            "Вернуть к раскладке набора",
        },
        ["ClientSettingsSetKept"] = new[] { "Set \"{0}\" will no longer change these automatically: {1}.", "Набор «{0}» не будет менять автоматически: {1}." },
        ["ClientSettingsSetDelete"] = new[]
        {
            "Delete the set",
            "Удалить набор",
        },
        ["ClientSettingsSetDeleteConfirm"] = new[]
        {
            "Delete set \"{0}\"?\n\nThe pilots' settings will not change.",
            "Удалить набор «{0}»?\n\nНастройки пилотов не изменятся.",
        },
        ["ClientSettingsWholeSet"] = new[] { "whole set", "весь набор" },
        ["ClientSettingsSetNone"] = new[]
        {
            "no set",
            "без набора",
        },
        ["ClientSettingsInSet"] = new[]
        {
            "set \"{0}\"",
            "набор «{0}»",
        },
        ["ClientSettingsOwnLayout"] = new[]
        {
            "own layout",
            "своя раскладка",
        },
        ["ClientSettingsAutoLine"] = new[]
        {
            "When the last client closes, the source's window layout is applied to the pilots of the set.",
            "Когда закроется последний клиент, раскладка окон источника применится к пилотам набора.",
        },
        ["ClientSettingsSumSetLead"] = new[]
        {
            "{1} will become the source of set \"{0}\".",
            "Источником набора «{0}» станет {1}.",
        },
        ["ClientSettingsSumSetOwn"] = new[]
        {
            "In the automatic set \"{0}\": {1}. After copying, the set will not change their layout.",
            "В автоматическом наборе «{0}»: {1}. После копирования набор не будет менять их раскладку.",
        },
        ["ClientSettingsSumSetSource"] = new[]
        {
            "{0} is the source of the automatic set \"{1}\", so its pilots will get this layout too.",
            "{0} — источник автоматического набора «{1}», поэтому эту раскладку получат и его пилоты.",
        },
        ["ClientSettingsUndoAuto"] = new[]
        {
            "Automatic layout will be turned off for sets: {0}. Otherwise it would replace the layout again after clients close.",
            "Автоматическая раскладка будет выключена у наборов: {0}. Иначе она снова заменит раскладку после закрытия клиентов.",
        },
        ["ClientSettingsAutoNowOff"] = new[]
        {
            "Automatic layout is turned off for sets: {0}.",
            "Автоматическая раскладка выключена у наборов: {0}.",
        },
        ["ClientSettingsNoteAuto"] = new[]
        {
            "automatically after clients closed: {0}, from {1}",
            "автоматически после закрытия клиентов: {0}, с {1}",
        },
        ["CloseLayoutNoRule"] = new[]
        {
            "Create a set first in Settings transfer: choose from whom and to whom and press \"New set from the selection\".",
            "Сначала создайте набор в разделе «Перенос настроек»: выберите, с кого и кому, и нажмите «Новый набор из выбранных».",
        },
        ["CloseLayoutWaiting"] = new[] { "Closing the clients. When the last one has closed, the window layout will be applied to sets: {0}.", "Клиенты закрываются. Когда закроется последний, раскладка окон применится к наборам: {0}." },
        ["ClientSettingsWholeHelp"] = new[]
        {
            "Every pilot and account file from \"{0}\" over \"{1}\": {2} files. The current files of \"{1}\" are saved to a dated backup first.",
            "Все пилоты и аккаунты из «{0}» поверх «{1}», файлов: {2}.",
        },
        ["ClientSettingsWholeApply"] = new[] { "Copy the whole profile", "Скопировать профиль целиком" },
        ["ClientSettingsWholeConfirm"] = new[]
        {
            "Copy everything from \"{0}\" over \"{1}\" ({2} files)?\n\nThe current files of \"{1}\" are saved to a dated backup first.",
            "Скопировать всё из «{0}» поверх «{1}» ({2} файлов)?\n\nТекущие файлы «{1}» сначала сохранятся в резервную копию с датой.",
        },
        ["ClientSettingsWhoUnknown"] = new[] { "unknown", "неизвестен" },
        ["ClientSettingsWhoNone"] = new[] { "unknown yet", "пока неизвестен" },
        ["ClientSettingsImported"] = new[] { "Imported: {0}. It's now under \"From\".", "Загружено: {0}. Файл добавлен в список «Откуда»." },
        ["ClientSettingsImportFailed"] = new[] { "Couldn't import this file: {0}", "Не удалось загрузить файл: {0}" },
        ["ClientSettingsExported"] = new[] { "Saved to {0}.", "Сохранено в {0}." },
        ["ClientSettingsExportFailed"] = new[] { "Couldn't save: {0}", "Не удалось сохранить: {0}" },
        ["AlertScopeGeneral"] = new[] { "General", "Общие" },
        ["AlertScopeMeter"] = new[] { "Readings", "Показания" },
        ["AlertSoundSection"] = new[] { "Sound", "Звук" },
        ["AlertSoundOn"] = new[] { "Play a sound", "Воспроизводить звук" },
        ["ClientSettingsSubUnknown"] = new[] { "account unknown", "аккаунт неизвестен" },
        ["ClientSettingsStepFrom"] = new[] { "1   From", "1   С кого" },
        ["ClientSettingsStepTo"] = new[] { "2   To", "2   Кому" },
        ["ClientSettingsSetAccount"] = new[] { "set account", "указать аккаунт" },
        ["ClientSettingsNobodyToReceive"] = new[] { "There's nobody else in this profile.", "В этом профиле больше никого нет." },
        ["ClientSettingsStepWhat"] = new[] { "3   Summary", "3   Что будет" },
        ["ClientSettingsSumPickFrom"] = new[]
        {
            "Pick the pilot to copy from on the left.",
            "Выберите слева пилота, с которого копировать.",
        },
        ["ClientSettingsPlayedToday"] = new[] { "saved today at {0}", "сохранены сегодня в {0}" },
        ["ClientSettingsPlayedYesterday"] = new[] { "saved yesterday at {0}", "сохранены вчера в {0}" },
        ["ClientSettingsPlayedDaysAgo"] = new[] { "saved {0} days ago", "сохранены {0} дн. назад" },
        ["ClientSettingsPlayedOn"] = new[] { "saved {0}", "сохранены {0}" },
        ["ClientSettingsSumPickTo"] = new[] { "From {0}. Now check whom to copy to.", "С {0}. Отметьте, кому копировать." },
        ["ClientSettingsSumWindowsOnly"] = new[] { "{0}: window layout only — account unknown.", "{0}: только раскладка окон — аккаунт неизвестен." },
        ["HintMore"] = new[] { "More", "Подробнее" },
        ["HintLess"] = new[] { "Less", "Свернуть" },
        ["TitleBarMinimise"] = new[] { "Minimize", "Свернуть" },
        ["TitleBarMaximise"] = new[] { "Maximize", "Развернуть" },
        ["TitleBarRestore"] = new[] { "Restore down", "Свернуть в окно" },
        ["TitleBarClose"] = new[] { "Close", "Закрыть" },
        ["TagHint"] = new[] { "pilot, system or word…", "пилот, система или слово…" },
        ["TagField"] = new[] { "Search the report", "Поиск по отчёту" },
        ["TagPilot"] = new[] { "pilot", "пилот" },
        ["TagSystem"] = new[] { "system", "система" },
        ["TagWho"] = new[] { "who", "кто" },
        ["TagModule"] = new[] { "module", "модуль" },
        ["TagChannel"] = new[] { "channel", "канал" },
        ["TagAmount"] = new[] { "amount", "сумма" },
        ["TagText"] = new[] { "text", "текст" },
        ["TagNot"] = new[] { "not {0}", "без {0}" },
        ["RangePick"] = new[] { "pick the days", "выберите дни" },
        ["RangeClear"] = new[] { "Clear", "Сбросить" },
        ["RangeHowTo"] = new[] { "first day, then last", "первый день, затем последний" },
        ["RangeFromTime"] = new[] { "from", "с" },
        ["RangeToTime"] = new[] { "to", "до" },
        ["LabelFromGame"] = new[] { "as in game", "как в игре" },
        ["PlaceAutomatic"] = new[] { "automatic", "автоматически" },
        ["PlaceOwn"] = new[] { "own place", "своё место" },
        ["PlaceTakeOwn"] = new[] { "set own", "задать своё" },
        ["OwnSetBy"] = new[] { "set by", "задаёт" },
        ["OwnGroupNamed"] = new[] { "group {0}", "группа {0}" },
        ["OwnSettings"] = new[] { "Own settings", "Свои настройки" },
        ["OwnSettingsNone"] = new[] { "Nobody has settings of their own: every preview looks as set here.", "Своих настроек ни у кого нет: все превью выглядят так, как задано здесь." },
        ["OwnLabel"] = new[] { "label \"{0}\"", "подпись «{0}»" },
        ["OwnSize"] = new[] { "size {0}", "размер {0}" },
        ["OwnRing"] = new[] { "frame", "рамка" },
        ["OwnKind.group"] = new[] { "group", "группа" },
        ["OwnKind.account"] = new[] { "account", "аккаунт" },
        ["OwnKind.pilot"] = new[] { "pilot", "пилот" },
        ["OwnDrop"] = new[] { "Reset {0} to everyone's settings", "Вернуть всё как у всех: {0}" },
        ["OwnDropAsk"] = new[] { "Reset to everyone's settings?", "Вернуть всё как у всех?" },
        ["OwnDropYes"] = new[] { "Reset", "Вернуть" },
        ["KeepAlive"] = new[] { "Do not minimize the client", "Не сворачивать клиент" },
        ["ClientBlockTitle"] = new[] { "Client", "Клиент" },
        ["FirstRunTitle"] = new[] { "Welcome to OctoPreview", "Добро пожаловать в OctoPreview" },
        ["FirstRunText"] = new[] { "Bring over your EVE-O Preview, EVE-X Preview or OctoPreview settings?", "Перенести настройки EVE-O Preview, EVE-X Preview или OctoPreview?" },
        ["FirstRunImport"] = new[] { "Choose file", "Выбрать файл" },
        ["FirstRunSkip"] = new[] { "Skip", "Пропустить" },
        ["FirstRunLater"] = new[] { "The import is in the app's settings.", "Импорт можно найти в настройках приложения." },
        ["FirstRunPlanTitle"] = new[] { "Import from {0}", "Импорт из {0}" },
        ["FirstRunTake"] = new[] { "Import", "Импортировать" },
        ["FirstRunBack"] = new[] { "Back", "Назад" },
        ["MoveSection"] = new[] { "Settings backup", "Резервная копия настроек" },
        ["MoveExport"] = new[] { "Save to a file", "Сохранить в файл" },
        ["MoveImport"] = new[] { "Load from a file", "Загрузить из файла" },
        ["MoveHint"] = new[] { "Every setting in one file: profiles, groups, previews, notifications, keys, accounts and your own sounds. To move them to another PC, press \"Load from a file\" there, drop the file on the window, or put it beside OctoPreview.exe before the first start.", "Все настройки в один файл: профили, группы, превью, уведомления, клавиши, аккаунты и свои звуки. Чтобы перенести их на другой ПК, нажмите там «Загрузить из файла», перетащите файл в окно программы или положите его рядом с OctoPreview.exe до первого запуска." },
        ["MoveFilter"]    = new[] { "OctoPreview settings", "Настройки OctoPreview" },
        ["ClientSettingsFilter"] = new[] { "EVE settings", "Настройки EVE" },
        ["MoveSaved"]     = new[] { "Saved: {0}", "Сохранено: {0}" },
        ["MoveSaveFailed"] = new[] { "Could not save: {0}", "Не удалось сохранить: {0}" },
        ["MoveNotOurs"]   = new[] { "This is not a settings file of OctoPreview: {0}", "Это не файл настроек OctoPreview: {0}" },
        ["MoveAskTitle"] = new[] { "Settings backup", "Резервная копия настроек" },
        ["MoveFound"] = new[] { "A settings backup was found beside the program.", "Рядом с программой найдена резервная копия настроек." },
        ["MoveAsk"]       = new[]
        {
            "File {0}, saved {1} by {2}.\n\nProfiles: {3}, groups: {4}, pilots: {5}, accounts: {6}, notifications on: {7}, own sounds: {8}.\n\nReplace the current settings with these? The current ones are kept as a backup copy in the program's folder, and OctoPreview restarts.",
            "Файл {0}, сохранён {1}, {2}.\n\nПрофилей: {3}, групп: {4}, пилотов: {5}, аккаунтов: {6}, включённых уведомлений: {7}, своих звуков: {8}.\n\nЗаменить ими текущие настройки? Текущие сохранятся резервной копией в папке программы, OctoPreview перезапустится.",
        },
        ["MoveApplyFailed"] = new[] { "Couldn't apply the settings: {0}. The current ones are unchanged.", "Не удалось применить настройки: {0}. Текущие остались без изменений." },
        ["MoveWillReplace"] = new[] { "All settings will be replaced with the ones from the file:", "Все настройки будут заменены настройками из файла:" },
        ["MoveHoldsProfiles"] = new[] { "profiles: {0}", "профилей: {0}" },
        ["MoveHoldsGroups"] = new[] { "groups: {0}", "групп: {0}" },
        ["MoveHoldsPilots"] = new[] { "pilots: {0}", "пилотов: {0}" },
        ["MoveHoldsAccounts"] = new[] { "accounts: {0}", "аккаунтов: {0}" },
        ["MoveHoldsRules"] = new[] { "notifications on: {0}", "включённых уведомлений: {0}" },
        ["MoveKeepsCurrent"] = new[] { "The current settings are kept as a backup copy in the program's folder, and OctoPreview restarts.", "Текущие настройки сохранятся резервной копией в папке программы, OctoPreview перезапустится." },
        ["ImportSection"] = new[] { "Import from EVE-O Preview, EVE-X Preview or OctoPreview", "Импорт из EVE-O Preview, EVE-X Preview или OctoPreview" },
        ["ImportButton"] = new[] { "Choose file", "Выбрать файл" },
        ["ImportNotKnown"] = new[]
        {
            "This isn't an EVE-O Preview or EVE-X Preview settings file.",
            "Это не файл настроек EVE-O Preview или EVE-X Preview.",
        },
        ["ImportNotFit"] = new[] { "This file doesn't fit. \"EVE-O Preview.json\" or \"EVE-X-Preview.json\" is needed — it's usually in that program's folder.", "Файл не подошёл. Нужен «EVE-O Preview.json» или «EVE-X-Preview.json» — он обычно лежит в папке этой программы." },
        ["ImportEmpty"] = new[] { "There are no pilots and no groups in this file.", "В файле нет ни пилотов, ни групп." },
        ["ImportOwnSame"] = new[] { "These are the settings OctoPreview is using now.", "Это настройки, с которыми OctoPreview работает сейчас." },
        ["ProblemCode"] = new[] { "(error {0})", "(код ошибки {0})" },
        ["ImportDone"] = new[] { "Profile \"{0}\" is created and active. Your previous one is in Previews & groups.", "Профиль «{0}» создан и активен. Прежний можно вернуть в разделе «Превью и группы»." },
        ["ImportWillMake"] = new[] { "A new profile \"{0}\" will be created and activated:", "Будет создан и активирован профиль «{0}»:" },
        ["ImportPreviews"] = new[] { "  previews of {0} pilots in their old positions", "  превью {0} пилотов на прежних местах" },
        ["ImportSize"] = new[] { "  size: {0:0} px wide ({1} on the scale)", "  размер: {0:0} px в ширину ({1} по шкале)" },
        ["ImportOpacity"] = new[] { "  opacity {0}%", "  непрозрачность: {0}%" },
        ["ImportActive"] = new[] { "  active frame: {0}", "  активная рамка: {0}" },
        ["ImportGroup"] = new[] { "  group \"{0}\": {1} pilots, keys: {2}", "  группа «{0}»: {1} пилотов, клавиши: {2}" },
        ["ImportNoKeys"] = new[] { "none", "нет" },
        ["ImportOtherProfiles"] = new[]
        {
            "  (its last used profile; the others, {0}, can be imported the same way after switching to them there)",
            "  (последний использованный профиль; остальные — {0} — можно импортировать так же, переключившись на них там)",
        },
        ["ImportNotCarried"] = new[] { "Not imported:", "Не импортируется:" },
        ["ImportCurrentKept"] = new[] { "Your current profile stays as it is.", "Текущий профиль остаётся без изменений." },
        ["ImportEveOPerClient"] = new[]
        {
            "per-client preview layouts — the shared layout is taken",
            "отдельная раскладка превью под каждый активный клиент — берётся общая",
        },
        ["ImportOwnHotkeys"] = new[] { "a hotkey per pilot — here it is set for a pilot in a group", "клавиша на каждого пилота — здесь она задаётся пилоту в группе" },
        ["ImportClientWindows"] = new[]
        {
            "positions of the game's own windows — OctoPreview doesn't move them",
            "положение окон самой игры — OctoPreview их не перемещает",
        },
        ["ImportMinimise"] = new[] { "\"minimize inactive clients\" — a separate option in Previews & groups", "«сворачивать неактивные клиенты» — отдельная настройка в разделе «Превью и группы»" },
        ["ImportChord"] = new[] { "the two-key combination {0} — not supported here", "двухклавишная комбинация {0} — здесь не поддерживается" },
        ["StatusBuild"] = new[] { "build {0}", "сборка {0}" },
        ["SafeStartTitle"] = new[] { "OctoPreview: safe start", "OctoPreview: безопасный запуск" },
        ["SafeStartHeading"] = new[] { "How should OctoPreview start?", "Как запустить OctoPreview?" },
        ["SafeStartBody"] = new[]
        {
            "Shift was held during startup. If the app won't start normally, the settings file may be the reason:\n{0}",
            "При запуске был зажат Shift. Если программа не запускается как обычно, причина может быть в файле настроек:\n{0}",
        },
        ["SafeStartNormal"] = new[] { "Start normally", "Запустить как обычно" },
        ["SafeStartNormalHelp"] = new[] { "As if Shift hadn't been held.", "Как будто Shift не был зажат." },
        ["SafeStartNoOverlays"] = new[] { "Start without previews (once)", "Запустить без превью" },
        ["SafeStartNoOverlaysHelp"] = new[] { "No previews, lists or hotkeys: just the settings window, to fix what needs fixing. The next start is normal.", "Без превью, списков и горячих клавиш: только окно настроек, чтобы исправить нужное. Следующий запуск будет обычным." },
        ["SafeStartFresh"] = new[] { "Set the settings aside and start fresh", "Начать с чистыми настройками" },
        ["SafeStartFreshHelp"] = new[]
        {
            "The settings file isn't deleted, just renamed with today's date. The app starts with default settings.",
            "Файл настроек не удаляется, а переименовывается с сегодняшней датой. Программа запустится с настройками по умолчанию.",
        },
        ["SafeStartPutAside"] = new[]
        {
            "The settings were set aside as:\n{0}\n\nTo get them back, rename this file to config.json.",
            "Настройки отложены в файл:\n{0}\n\nЧтобы вернуть их, переименуйте этот файл обратно в config.json.",
        },
        ["SafeStartPutAsideFailed"] = new[]
        {
            "The settings couldn't be set aside ({0}). Starting with them.",
            "Не удалось отложить настройки ({0}). Запуск с текущими настройками.",
        },
        ["SafeStartTag"] = new[] { "safe start: no previews or hotkeys", "безопасный запуск: без превью и горячих клавиш" },
        ["ClientSettingsAlreadyLike"] = new[] { "already identical", "уже совпадает" },
        ["ClientSettingsFew"] = new[] { "{0} and {1} more", "{0} и ещё {1}" },
        ["ClientSettingsAccounts"] = new[] { "the ticked accounts ({0})", "отмеченные аккаунты ({0})" },
        ["ClientSettingsSumAlready"] = new[] { "Already the same, skipped: {0}.", "Уже совпадают, пропущены: {0}." },
        ["ClientSettingsSumNothingNew"] = new[]
        {
            "Everything checked already matches the source. Nothing to copy.",
            "Всё отмеченное уже совпадает с источником. Копировать нечего.",
        },
        ["ClientSettingsDoneChecked"] = new[]
        {
            "Copied and checked, files: {0}. Backup: {1}.",
            "Скопировано и проверено файлов: {0}. Резервная копия: {1}.",
        },
        ["ClientSettingsDoneUnlike"] = new[]
        {
            "Written, but on verification only {0} of {1} match; mismatched: {2}. Close every client and copy again, or restore backup {3}.",
            "Записано, но при проверке совпали {0} из {1}; не совпадают: {2}. Закройте все клиенты и скопируйте ещё раз, либо восстановите копию {3}.",
        },
        ["ClientSettingsRunningShort"] = new[]
        {
            "Clients running: {0}. Close them to copy.",
            "Запущено клиентов: {0}. Закройте их, чтобы копировать.",
        },
        ["ClientSettingsRouteShort"] = new[] { "{0} → {1}", "{0} → {1}" },
        ["ClientSettingsMore"] = new[] { "More", "Ещё" },
        ["ClientSettingsMoreTitle"] = new[] { "Profiles and files", "Профили и файлы" },
        ["ClientSettingsRestoreAll"] = new[] { "All ({0})", "Все ({0})" },
        ["ClientSettingsRestoreFewer"] = new[] { "Show less", "Свернуть" },
        ["ClientSettingsUndoShort"] = new[] { "Restore", "Восстановить" },
        ["ClientSettingsAutoNothing"] = new[]
        {
            "{0}'s window layout: every pilot already has it.",
            "Раскладка окон {0}: у всех пилотов уже такая же.",
        },
        ["ClientSettingsAutoNotClosed"] = new[]
        {
            "Not every client closed within {0} min. The window layout wasn't applied.",
            "Не все клиенты закрылись за {0} мин. Раскладка окон не применена.",
        },
        ["ClientSettingsAutoTitleLong"] = new[] { "Automatically after clients close", "Автоматически после закрытия клиентов" },
        ["ClientSettingsSubWith"] = new[] { "same account as {0}", "один аккаунт с {0}" },
        ["ClientSettingsSubWithMany"] = new[] { "same account as {0} +{1}", "один аккаунт с {0} +{1}" },
        ["ClientSettingsMakeReference"] = new[] { "Make the source", "Сделать источником" },
        ["TabLogs"]     = new[] { "Reports", "Отчёты" },
        ["TagBeta"]     = new[] { "beta", "beta" },

        // ---- Logs: sessions and fights ---------------------------------------
        ["LogsReports"] = new[] { "Builder", "Конструктор" },
        ["LogsSessions"] = new[] { "Sessions", "Сессии" },
        ["LogsFights"] = new[] { "Fights", "Бои" },
        ["LogsFight"] = new[] { "Fight", "Бой" },
        ["LogsEarlier"] = new[] { "One more month", "Ещё месяц" },
        ["LogsReach"] = new[] { "last {0} days", "за {0} дн." },
        ["LogsCapped"] = new[] { "Too many lines: the oldest days of the period are left out.", "Строк слишком много: самые давние дни периода не вошли." },
        ["LogsReading"] = new[] { "Reading the logs…", "Чтение логов…" },
        ["LogsReadingFiles"] = new[] { "Reading the logs: {0} of {1} files", "Чтение логов: {0} из {1} файлов" },
        ["LogsReadFailed"] = new[] { "The logs could not be read (error {0}).", "Не удалось прочитать логи (код ошибки {0})." },
        ["LogsNoSessions"] = new[] { "No PvE in the logs of the last {0} days.", "За {0} дн. в логах нет PvE." },
        ["LogsNoFights"] = new[] { "No fights with capsuleers in the logs of the last {0} days.", "За {0} дн. в логах нет боёв с игроками." },
        ["LogsToday"] = new[] { "today", "сегодня" },
        ["LogsYesterday"] = new[] { "yesterday", "вчера" },
        ["LogsWorkCombat"] = new[] { "PvE", "PvE" },
        ["LogsWorkMining"] = new[] { "mining", "добыча" },
        ["LogsWorkMixed"] = new[] { "PvE and mining", "PvE и добыча" },
        ["LogsFightLine"] = new[] { "pilots: {0} · enemies: {1} · {2}", "пилотов: {0} · противников: {1} · {2}" },
        ["LogsJoinedPill"] = new[] { "joined from {0}", "склеено из {0}" },
        ["LogsTotals"] = new[] { "Totals", "Итоги" },
        ["LogsOverTime"] = new[] { "Over time", "По времени" },
        ["LogsTargets"] = new[] { "Targets", "Цели" },
        ["LogsAttackers"] = new[] { "Who shot us", "Кто стрелял по нам" },
        ["LogsRepairers"] = new[] { "Who repaired us", "Кто ремонтировал нас" },
        ["LogsWeapons"] = new[] { "Weapons", "Оружие" },
        ["LogsOres"] = new[] { "Ore", "Руда" },
        ["LogsPilots"] = new[] { "Pilots", "Пилоты" },
        ["LogsEnemies"] = new[] { "Enemies", "Противники" },
        ["LogsRest"] = new[] { "{0} more", "ещё {0}" },
        ["LogsLess"] = new[] { "show less", "свернуть" },
        ["LogsAllPilots"] = new[] { "All pilots", "Все пилоты" },
        ["LogsPilotsCount"] = new[] { "pilots: {0}", "пилотов: {0}" },
        ["LogsFleetHint"] = new[] { "The sessions of your pilots that ran at the same time, as one.", "Сессии ваших пилотов, которые шли одновременно, одним отчётом." },
        ["LogsStatRepShare"] = new[] { "{0}% of incoming damage", "{0}% от входящего урона" },
        ["LogsStatTackles"] = new[] { "our scrams, points", "наш скрам, поинт" },
        ["LogsStatNeuts"] = new[] { "our neuts", "наш нейт" },
        ["LogsStatJams"] = new[] { "our jams", "наш джам" },
        ["LogsColShare"] = new[] { "share", "доля" },
        ["LogsColCapOut"] = new[] { "cap given, GJ", "капа, ГДж" },
        ["LogsColNeut"] = new[] { "neut, GJ", "нейт, ГДж" },
        ["LogsColSalvaged"] = new[] { "wrecks", "вреки" },
        ["LogsColRepIn"] = new[] { "reps received", "получено ремонта" },
        ["RoleDamage"] = new[] { "Damage", "Урон" },
        ["RoleLogistics"] = new[] { "Logistics", "Логисты" },
        ["RoleSupport"] = new[] { "Support", "Поддержка" },
        ["RoleMining"] = new[] { "Mining", "Добыча" },
        ["RoleSalvage"] = new[] { "Salvage", "Сальваг" },
        ["RoleOther"] = new[] { "Others", "Остальные" },
        ["EarnTitle"] = new[] { "PvE time and bounty", "Время PvE и баунти" },
        ["EarnRowToday"] = new[] { "today: PvE {0} · bounty {1} ISK", "сегодня: PvE {0} · баунти {1} ISK" },
        ["EarnRowTime"] = new[] { "today: PvE {0}", "сегодня: PvE {0}" },
        ["EarnRowNone"] = new[] { "today: no PvE yet", "сегодня: PvE ещё не было" },
        ["EarnFromLogs"] = new[] { "by the logs of the last {0} days", "по логам за {0} дн." },
        ["EarnDays"] = new[] { "{0} days", "{0} дн." },
        ["EarnPerHour"] = new[] { "per hour of PvE: {0}", "в час PvE: {0}" },
        ["EarnPveTime"] = new[] { "PvE time", "время PvE" },
        ["EarnHintBounty"] = new[] { "The bounty is taken from the game logs and may not match the wallet. It is what the game logged as added to your next payout. Loot, mission rewards and sales are not in the logs.", "Баунти взято из логов игры и с кошельком может не сойтись. Это то, что игра записала как добавленное к выплате. Лут, награды миссий и продажи в логи не попадают." },
        ["EarnHintSites"] = new[] { "PvE time is counted by the fight with NPCs: from the first shot to the last while no pause is longer than 2 min. Each such stretch is called a site here, so the number of sites is an estimate.", "Время PvE считается по бою с НПС: от первого выстрела до последнего, пока паузы не дольше 2 мин. Каждый такой отрезок здесь назван сайтом, поэтому число сайтов приблизительное." },
        ["EarnByDay"] = new[] { "Bounty by day", "Баунти по дням" },
        ["EarnTimeByDay"] = new[] { "PvE time by day", "Время PvE по дням" },
        ["EarnTimeByPilot"] = new[] { "PvE time by pilot", "Время PvE по пилотам" },
        ["EarnByPilot"] = new[] { "Bounty by pilot", "Баунти по пилотам" },
        ["EarnBySystem"] = new[] { "Bounty by system", "Баунти по системам" },
        ["EarnSites"] = new[] { "sites: {0}", "сайтов: {0}" },
        ["LogsStatOut"] = new[] { "outgoing damage", "исходящий урон" },
        ["LogsStatIn"] = new[] { "incoming damage", "входящий урон" },
        ["LogsStatRepIn"] = new[] { "incoming reps", "входящий ремонт" },
        ["LogsStatRepOut"] = new[] { "outgoing reps", "исходящий ремонт" },
        ["LogsStatDps"] = new[] { "DPS in combat: {0}", "DPS в бою: {0}" },
        ["LogsStatPeak"] = new[] { "peak: {0} at {1}", "пик: {0} в {1}" },
        ["LogsStatSites"] = new[] { "sites", "сайты" },
        ["LogsStatInCombat"] = new[] { "in combat: {0}", "в бою: {0}" },
        ["LogsStatBounty"] = new[] { "bounty", "баунти" },
        ["LogsStatMined"] = new[] { "mined", "добыто" },
        ["LogsStatUnits"] = new[] { "units: {0}", "единиц: {0}" },
        ["LogsStatSomeUnknown"] = new[] { "some ore has no known volume", "объём части руды неизвестен" },
        ["LogsStatHoldFull"] = new[] { "hold full", "трюм полон" },
        ["LogsStatDepleted"] = new[] { "asteroids depleted", "астероид истощён" },
        ["LogsStatTackled"] = new[] { "scrammed, pointed", "скрам, поинт на нас" },
        ["LogsStatJammed"] = new[] { "jammed", "джам на нас" },
        ["LogsStatNeuted"] = new[] { "neuted", "нейт на нас" },
        ["LogsKeyOut"] = new[] { "outgoing damage, /s", "исходящий урон, /с" },
        ["LogsKeyIn"] = new[] { "incoming damage, /s", "входящий урон, /с" },
        ["LogsKeyRep"] = new[] { "incoming reps, /s", "входящий ремонт, /с" },
        ["LogsKeyMined"] = new[] { "mined so far, m³", "добыто с начала, м³" },
        ["LogsColPilot"] = new[] { "pilot", "пилот" },
        ["LogsColOut"] = new[] { "outgoing", "исходящий" },
        ["LogsColIn"] = new[] { "incoming", "входящий" },
        ["LogsColRepOut"] = new[] { "reps", "ремонт" },
        ["LogsColQuiet"] = new[] { "not shooting", "не стрелял" },
        ["LogsColEnemy"] = new[] { "enemy", "противник" },
        ["LogsColShip"] = new[] { "ship", "корабль" },
        ["LogsColToThem"] = new[] { "to them", "по нему" },
        ["LogsColFromThem"] = new[] { "from them", "от него" },
        ["LogsColWeapon"] = new[] { "weapon", "оружие" },
        ["LogsColShots"] = new[] { "shots", "выстрелы" },
        ["LogsColMissed"] = new[] { "missed", "промахи" },
        ["LogsColDamage"] = new[] { "damage", "урон" },
        ["LogsColLanding"] = new[] { "hits", "попадания" },
        ["LogsColOre"] = new[] { "ore", "руда" },
        ["LogsColUnits"] = new[] { "units", "единицы" },
        ["LogsJoinSession"] = new[] { "Join with the next", "Склеить со следующей" },
        ["LogsJoinFight"] = new[] { "Join with the next", "Склеить со следующим" },
        ["LogsSplit"] = new[] { "Split", "Разделить" },
        ["LogsCopyText"] = new[] { "Copy as text", "Копировать текстом" },
        ["LogsCopied"] = new[] { "Copied", "Скопировано" },
        ["LogsCopyFailed"] = new[] { "Not copied ({0})", "Не скопировано ({0})" },
        ["LogsBreakHint"] = new[] { "Ends after 15 min without events.", "Заканчивается после 15 мин без событий." },
        ["LogsJoinedHint"] = new[] { "Joined by hand: stays one until split.", "Склеено вручную: останется одним, пока не разделите." },
        ["KillWall"] = new[] { "Kill wall", "Стена киллов" },
        ["KillWallSub"] = new[] { "kills: {0} · losses: {1}", "киллов: {0} · потерь: {1}" },
        ["KillWallOff"] = new[] { "killmails are off", "киллмейлы выключены" },
        ["KillWallKilled"] = new[] { "kills: {0} · {1} ISK", "киллов: {0} · {1} ISK" },
        ["KillWallLost"] = new[] { "losses: {0} · {1} ISK", "потерь: {0} · {1} ISK" },
        ["KillsBlock"] = new[] { "Kills and losses", "Киллы и потери" },
        ["KillShowAll"] = new[] { "all", "все" },
        ["KillShowKills"] = new[] { "kills", "киллы" },
        ["KillShowLosses"] = new[] { "losses", "потери" },
        ["KillDay"] = new[] { "24 h", "сутки" },
        ["KillWeek"] = new[] { "7 days", "7 дней" },
        ["KillMonth"] = new[] { "30 days", "30 дней" },
        ["KillsOffTitle"] = new[] { "Killmails", "Киллмейлы" },
        ["KillsOffText"] = new[]
        {
            "The game's logs do not record a death, so kills and losses come from zKillboard. " +
            "While an EVE client is running, OctoPreview reads zKillboard's public stream of every killmail in the game and keeps those with your pilots - nothing about you is sent for that. " +
            "When it starts after a long break, and when you press \"Refresh\", it asks zKillboard about each of your pilots that was in the game in the last 30 days, by character ID, " +
            "and asks EVE Online for the names of the pilots, ships and systems in the answer. zKillboard sees which pilots are asked about from one address. " +
            "No login is needed. The logs stay on this computer.",
            "Логи игры не записывают гибель корабля, поэтому киллы и потери берутся с zKillboard. " +
            "Пока запущен клиент EVE, OctoPreview читает общий поток zKillboard со всеми киллмейлами игры и оставляет те, где есть ваши пилоты, — о вас при этом ничего не отправляется. " +
            "При запуске после долгого перерыва и по кнопке «Обновить» OctoPreview запрашивает у zKillboard каждого вашего пилота, который был в игре за последние 30 дней, по ID пилота, " +
            "а у EVE Online — имена пилотов, кораблей и систем из ответа. zKillboard видит, какие пилоты запрашиваются с одного адреса. " +
            "Вход в аккаунт не нужен. Логи остаются на этом компьютере.",
        },
        ["KillsAllow"] = new[] { "Turn on killmails", "Включить киллмейлы" },
        ["KillsRefresh"] = new[] { "Refresh", "Обновить" },
        ["KillsNone"] = new[] { "No killmails for this period. New ones appear by themselves while the game is running.", "За этот период киллмейлов нет. Новые появятся сами, пока запущена игра." },
        ["KillsLive"] = new[] { "online", "онлайн" },
        ["KillsLiveBehind"] = new[] { "online: catching up", "онлайн: догоняет поток" },
        ["KillsLiveWaiting"] = new[] { "online paused: no EVE client", "онлайн на паузе: нет клиентов EVE" },
        ["KillsLiveTrouble"] = new[] { "online interrupted", "онлайн прерван" },
        ["KillsNoneShown"] = new[] { "No such killmails in this period.", "За этот период таких киллмейлов нет." },
        ["KillsAsking"] = new[] { "Asking zKillboard: pilot {0} of {1}…", "Запрос к zKillboard: пилот {0} из {1}…" },
        ["KillsDone"] = new[] { "Updated at {0} · new: {1}", "Обновлено в {0} · новых: {1}" },
        ["KillsFresh"] = new[] { "zKillboard will have nothing newer before {0}", "zKillboard отдаст новое не раньше {0}" },
        ["KillsNoPilots"] = new[] { "No pilots in the game's logs of the last 30 days.", "В логах игры нет пилотов за последние 30 дней." },
        ["KillsFailed"] = new[] { "Killmails were not updated in full", "Киллмейлы обновились не полностью" },
        ["KillsSource"] = new[] { "Source: zKillboard", "Источник: zKillboard" },
        ["KillsNever"] = new[] { "not asked yet", "ещё не запрашивались" },
        ["KillsAskedAt"] = new[] { "asked {0}", "запрошено {0}" },
        ["KillOurs"] = new[] { "yours: {0}", "ваших: {0}" },
        ["KillLoss"] = new[] { "loss", "потеря" },
        ["KillKill"] = new[] { "kill", "килл" },
        ["KillNoName"] = new[] { "ID {0}", "ID {0}" },
        ["KillFactAttackers"] = new[] { "attackers: {0}, yours: {1}", "атакующих: {0}, ваших: {1}" },
        ["KillFactAttackersOnly"] = new[] { "attackers: {0}", "атакующих: {0}" },
        ["KillFromLogs"] = new[] { "From the logs", "По логам" },
        ["KillNoLogs"] = new[] { "The logs on this computer have no lines about this kill.", "В логах этого компьютера нет строк об этом килле." },
        ["KillFirstShot"] = new[] { "first shot", "первый выстрел" },
        ["KillToDeath"] = new[] { "from first shot to kill", "от первого выстрела до килла" },
        ["KillToLoss"] = new[] { "from first shot to loss", "от первого выстрела до потери" },
        ["KillTackle"] = new[] { "scram, point", "скрам, поинт" },
        ["KillScram"] = new[] { "scram", "скрам" },
        ["KillPoint"] = new[] { "point", "поинт" },
        ["KillNeut"] = new[] { "neut", "нейт" },
        ["KillJam"] = new[] { "jam", "джам" },
        ["KillRepairs"] = new[] { "repairs", "ремонт" },
        ["KillCapEmpty"] = new[] { "capacitor empty", "капа на нуле" },
        ["KillBeforeEnd"] = new[] { "{0} before the end", "за {0} до конца" },
        ["KillReturned"] = new[] { "damage dealt back", "урон в ответ" },
        ["KillReturnedKill"] = new[] { "damage from the target", "урон от цели" },
        ["KillNeutOut"] = new[] { "neut on the target", "нейт по цели" },
        ["KillJamOut"] = new[] { "jam on the target", "джам по цели" },
        ["KillMoments"] = new[] { "How it went", "Ход боя" },
        ["KillColWhen"] = new[] { "time, event", "время, событие" },
        ["KillColSum"] = new[] { "total", "итог" },
        ["KillKeyTaken"] = new[] { "damage taken so far", "получено урона с начала" },
        ["KillKeyDealt"] = new[] { "damage dealt so far", "нанесено урона с начала" },
        ["KillKeyRepaired"] = new[] { "repaired so far", "отремонтировано с начала" },
        ["KillDpsOut"] = new[] { "DPS on the target", "DPS по цели" },
        ["KillDpsIn"] = new[] { "incoming DPS", "входящий DPS" },
        ["KillShots"] = new[] { "shots: {0}", "выстрелов: {0}" },
        ["KillLogsOf"] = new[] { "logs: {0} of {1} of your pilots", "логи: {0} из {1} ваших пилотов" },
        ["KillApart"] = new[] { "killmail and logs differ by {0}%", "киллмейл и логи расходятся на {0}%" },
        ["KillAgree"] = new[] { "killmail and logs agree", "киллмейл и логи сходятся" },
        ["KillBuilt"] = new[] { "Damage on the target", "Урон по цели" },
        ["KillBuiltLoss"] = new[] { "Damage taken", "Полученный урон" },
        ["KillAttackers"] = new[] { "Attackers", "Атакующие" },
        ["KillColWho"] = new[] { "who", "кто" },
        ["KillColByMail"] = new[] { "by killmail", "по киллмейлу" },
        ["KillColByLogs"] = new[] { "by logs", "по логам" },
        ["KillFinal"] = new[] { "final blow", "добил" },
        ["KillMoreAttackers"] = new[] { "and {0} more", "и ещё {0}" },
        ["KillBack"] = new[] { "Back", "Назад" },
        ["KillOpenZkill"] = new[] { "Open on zKillboard", "Открыть на zKillboard" },
        ["KillHint"] = new[] { "The killmail says who did how much. The logs add how it went: who held and drained the target, when the capacitor ran dry, who repaired.", "Киллмейл говорит, кто сколько нанёс. Логи добавляют ход боя: кто держал и нейтил цель, когда кончилась капа, кто ремонтировал." },
        ["KillmailsRow"] = new[] { "Load killmails from zKillboard", "Загружать киллмейлы с zKillboard" },
        ["KillmailsRowLine"] = new[] { "For the kill wall in Reports. While EVE is running, reads zKillboard's stream of all killmails and keeps yours; by the \"Refresh\" button asks about your pilots by character ID. No login.", "Для стены киллов в разделе «Отчёты». Пока запущена EVE, читает общий поток киллмейлов zKillboard и оставляет ваши; по кнопке «Обновить» — запрос по ID ваших пилотов. Без входа в аккаунт." },
        ["UnitThousand"] = new[] { "k", "тыс." },
        ["UnitMillion"] = new[] { "M", "млн" },
        ["UnitBillion"] = new[] { "B", "млрд" },
        ["UnitCubic"] = new[] { "m³", "м³" },
        ["LengthHoursMinutes"] = new[] { "{0} h {1} min", "{0} ч {1} мин" },
        ["LengthMinutes"] = new[] { "{0} min", "{0} мин" },
        ["LengthSeconds"] = new[] { "{0} s", "{0} с" },


        // ---- Log tool ------------------------------------------------------
        ["LogBuilding"] = new[] { "Reading the log folder…", "Чтение логов…" },
        ["LogNothing"] = new[] { "No matches.", "Ничего не найдено." },
        ["LogFound"]   = new[] { "{0} of {1} lines", "строк: {0} из {1}" },
        ["LogSum"]     = new[] { "total {0}", "сумма: {0}" },

        ["TimeHint"] = new[] { "hh:mm", "чч:мм" },

        ["CopyRows"]     = new[] { "Copy", "Копировать" },
        ["SelectedRows"] = new[] { "lines selected: {0} · Ctrl+C to copy", "выделено строк: {0} · Ctrl+C — копировать" },
        ["CopyTextOnly"] = new[] { "Copy message text only", "Копировать только текст" },
        ["CopyAll"]      = new[] { "Copy all results ({0})", "Копировать всё найденное ({0})" },
        ["CopyCapped"] = new[] { "copied {0} of {1} lines — the clipboard limit", "скопировано строк: {0} из {1} — предел буфера обмена" },
        ["CopiedRows"] = new[] { "copied {0} lines", "скопировано строк: {0}" },


        ["RangeReset"]   = new[] { "Clear", "Сбросить" },

        ["ChipDamageIn"]  = new[] { "incoming damage", "входящий урон" },
        ["ChipDamageOut"] = new[] { "outgoing damage", "исходящий урон" },
        ["ChipRepIn"] = new[] { "incoming reps", "входящий ремонт" },
        ["ChipRepOut"] = new[] { "outgoing reps", "исходящий ремонт" },
        ["ChipTackle"] = new[] { "scram, point", "скрам, поинт" },
        ["ChipDecloak"]   = new[] { "decloak", "деклок" },
        ["ChipMove"]      = new[] { "location change", "перемещение" },
        ["ChipMining"] = new[] { "mining", "добыча" },
        ["ChipChat"]      = new[] { "chat", "чат" },

        ["CropRegion"] = new[] { "Add crop", "Добавить кроп" },
        ["RegionOpacity"] = new[] { "Opacity", "Непрозрачность" },
        ["RegionClickThrough"] = new[] { "Clicks go through", "Клики сквозь кроп" },
        ["RegionClickToSwitch"] = new[] { "A click switches to the pilot", "Клик переключает на пилота" },
        ["RegionShowAlerts"] = new[] { "Notifications on the crop", "Уведомления на кропе" },

        ["FloatingPreviews"] = new[] { "Floating previews", "Плавающие превью" },
        ["ShowFloating"] = new[] { "Show previews", "Показать превью" },
        ["HideFloating"] = new[] { "Hide previews", "Скрыть превью" },


        ["HideActive"]   = new[] { "Hide the active client's preview", "Скрывать превью активного клиента" },
        ["HideInactive"] = new[] { "Hide previews when EVE isn't in focus", "Скрывать превью, когда EVE не в фокусе" },

        ["SlotLoggedOut"] = new[] { "{0} · not in game", "{0} · не в игре" },
        ["SlotEmpty"]     = new[] { "no pilot", "нет пилота" },
        ["SlotNumbered"]  = new[] { "Window {0} · no pilot", "Окно {0} · нет пилота" },

        ["TabProfiles"]  = new[] { "Profiles", "Профили" },
        ["NewProfile"]   = new[] { "Profile {0}", "Профиль {0}" },
        ["ProfileReset"] = new[] { "Clear", "Очистить" },
        ["ProfileResetTitle"] = new[] { "Clear this profile?", "Очистить профиль?" },
        ["ProfileResetBody"] = new[] { "\"{0}\" goes back to the start: preview placement ({1}) is reset. Every group will work in it again.\n\nThis can't be undone.", "Профиль «{0}» вернётся к исходному виду: сбросится расположение превью ({1}). Все группы снова будут в нём работать.\n\nОтменить это нельзя." },
        ["ProfileResetBodyCrops"] = new[] { "\"{0}\" goes back to the start: preview placement ({1}) and crops ({2}) are reset. Every group will work in it again.\n\nThis can't be undone.", "Профиль «{0}» вернётся к исходному виду: сбросятся расположение превью ({1}) и кропы ({2}). Все группы снова будут в нём работать.\n\nОтменить это нельзя." },
        ["ProfileNoGroups"] = new[]
        {
            "No groups yet.",
            "Групп пока нет.",
        },
        ["TrayProfile"] = new[] { "Profile", "Профиль" },

        ["TabAlerts"]    = new[] { "Notifications", "Уведомления" },
        ["AlertSound"]   = new[] { "sound", "звук" },
        ["DiagnosticsSection"] = new[] { "Diagnostics", "Диагностика" },
        ["ResetAll"] = new[] { "Reset", "Сбросить" },
        ["ResetAllTitle"] = new[] { "Reset everything?", "Сбросить всё?" },
        ["ResetAllBody"] = new[] { "This deletes {0} preview positions, {1} groups with their hotkeys and {2} profiles, along with every color, label and notification rule, and starts OctoPreview again as if freshly installed.\n\nThe current settings are copied to {3} in the same folder first, so they can be restored by hand.", "Будут удалены: позиций превью — {0}, групп с клавишами — {1}, профилей — {2}, а также все цвета, подписи и правила уведомлений. OctoPreview запустится заново, как после первой установки.\n\nТекущие настройки сначала копируются в {3} в той же папке, так что их можно вернуть вручную." },
        ["ResetAllBodyCrops"] = new[] { "This deletes {0} preview positions, {1} groups with their hotkeys and {2} profiles, along with every color, label, crop and notification rule, and starts OctoPreview again as if freshly installed.\n\nThe current settings are copied to {3} in the same folder first, so they can be restored by hand.", "Будут удалены: позиций превью — {0}, групп с клавишами — {1}, профилей — {2}, а также все цвета, подписи, кропы и правила уведомлений. OctoPreview запустится заново, как после первой установки.\n\nТекущие настройки сначала копируются в {3} в той же папке, так что их можно вернуть вручную." },
        ["ResetAllFailed"] = new[]
        {
            "Couldn't reset the settings. Nothing was changed; the reason is in errors.log.",
            "Не удалось сбросить настройки. Ничего не изменено; причина в errors.log.",
        },
        ["LogEvents"]     = new[] { "Log every event to a file", "Записывать все события в файл" },
        ["DevLog"] = new[] { "Verbose log (developer)", "Подробный лог (для разработчика)" },
        ["TrayCollect"] = new[] { "Collect diagnostics", "Собрать диагностику" },
        ["SoftwareRender"] = new[] { "Software rendering (no GPU)", "Программная отрисовка (без GPU)" },
        ["RenderRestartTitle"] = new[] { "OctoPreview restarted", "OctoPreview перезапущен" },
        ["RenderRestartBody"] = new[] { "Rendering stopped: the graphics device was lost. It is now done in software, without the GPU. Turn that off in Settings, under Diagnostics.", "Отрисовка остановилась: потеряно графическое устройство. Теперь она программная, без GPU. Отключить можно в «Настройках», блок «Диагностика»." },
        ["DiagnosticsOpen"] = new[] { "Open folder", "Открыть папку" },
        ["DiagnosticsZip"] = new[] { "Collect diagnostics", "Собрать диагностику" },
        ["DiagnosticsDone"] = new[]
        {
            "Collected: {0}. The file is on your desktop and open in Explorer.",
            "Собрано: {0}. Файл на рабочем столе, папка уже открыта в Проводнике.",
        },
        ["DiagnosticsFailed"] = new[] { "Couldn't collect the diagnostics. The reason is in errors.log in the logs folder.", "Не удалось собрать диагностику. Причина — в errors.log в папке логов." },
        ["StatusLogsSilent"] = new[] { "no logs: {0}", "без логов: {0}" },
        ["StatusLocalSilent"] = new[] { "no Local log: {0}", "без лога локала: {0}" },
        ["StatusAndMore"]    = new[] { "and {0} more", "и ещё {0}" },
        ["LogCheckTitle"] = new[] { "Check", "Проверка" },
        ["LogCheckOff"]      = new[] { "The game's logs are not being read: notifications are off.", "Логи игры не читаются: уведомления выключены." },
        ["LogCheckNobody"]   = new[] { "No pilot is in the game. The check starts once they log in.", "В игре пока никого. Проверка начнётся, когда пилоты войдут." },
        ["LogCheckGame"]     = new[] { "game log", "лог игры" },
        ["LogCheckLocal"]    = new[] { "Local", "локал" },
        ["LogStateRead"]     = new[] { "read", "читается" },
        ["LogStateMissing"]  = new[] { "no file", "нет файла" },
        ["LogStateWaiting"]  = new[] { "waiting", "ожидание" },
        ["LogCheckGameHint"] = new[]
        {
            "No game log: EVE is not writing its logs to a file, or writes them to another folder. Without it that pilot has no notifications or readings.",
            "Нет лога игры: EVE не пишет логи в файл или пишет их в другую папку. Без него у пилота нет уведомлений и показаний.",
        },
        ["LogCheckLocalHint"] = new[]
        {
            "No Local log: chat logging to a file is off in EVE, or the client is in a language other than English or Russian. Without it the system is not seen after a wormhole.",
            "Нет лога локала: в EVE выключена запись чата в файл или клиент не на английском и не на русском. Без него система не видна после прохода через червоточину.",
        },
        ["StatusBroadcaster"] = new[] { "{0} running: ban risk", "запущен {0}: риск бана" },
        ["StatusSwitchStuck"] = new[] { "client won't switch", "клиент не переключается" },
        ["StatusElevation"] = new[]
        {
            "client has higher privileges: run OctoPreview as administrator",
            "клиент запущен с правами выше: запустите OctoPreview от администратора",
        },
        ["ElevationToastTitle"] = new[] { "Can't switch to a client", "Клиент не переключается" },
        ["ElevationToastBody"] = new[]
        {
            "A client runs with higher privileges than OctoPreview, so hotkeys can't bring it forward. Run OctoPreview as administrator, or launch the client without elevation.",
            "Клиент запущен с более высокими правами, чем OctoPreview, поэтому горячие клавиши не могут вывести его вперёд. Запустите OctoPreview от имени администратора или запускайте клиент без повышения прав.",
        },
        ["FairPlayTitle"] = new[]
        {
            "Fair play",
            "Честная игра",
        },
        ["FairPlayBody"] = new[]
        {
            "OctoPreview shows previews and switches clients one press at a time: one press always reaches one client. It never broadcasts input, never reads or writes game memory, and uses only window titles and the game's log files.\n\nInput broadcasters (ISBoxer / Inner Space, HotKeyNet and the like) break the game's EULA and can get your account banned. Don't run them alongside OctoPreview. If one is running, OctoPreview warns you but keeps working.",
            "OctoPreview показывает превью и переключает клиенты по одному нажатию: одно нажатие всегда попадает в один клиент. Программа не рассылает ввод, не читает и не изменяет память игры и использует только заголовки окон и файлы логов игры.\n\nБродкастеры ввода (ISBoxer / Inner Space, HotKeyNet и подобные) нарушают EULA игры, и за них можно получить бан. Не запускайте их вместе с OctoPreview. Если такая программа запущена, OctoPreview предупредит, но продолжит работать.",
        },
        ["FairPlayAccept"] = new[]
        {
            "Got it",
            "Понятно",
        },
        ["LookRow"] = new[] { "in the compact list", "в компактном списке" },
        ["WordSize"]  = new[] { "word size", "размер слова" },
        ["WordAtCentre"] = new[] { "middle", "по центру" },
        ["WordAtTop"]    = new[] { "top", "сверху" },
        ["WordAtBottom"] = new[] { "bottom", "снизу" },
        ["WordColourDefault"] = new[] { "white", "белый" },
        ["AlertVolume"] = new[] { "volume", "громкость" },
        ["AlertVolumeAll"] = new[] { "master volume", "общая громкость" },
        ["AlertCooldown"] = new[] { "at most once per", "не чаще чем раз в" },
        ["AlertGj"] = new[] { "GJ", "ГДж" },
        ["AlertPickSound"] = new[] { "Choose file", "Выбрать файл" },
        ["AlertClearSound"] = new[] { "Use built-in", "Вернуть встроенный" },
        ["AlertSoundFilter"] = new[] { "Sound files", "Звуковые файлы" },
        ["AlertSeconds"] = new[] { "s", "с" },
        // The readings in the name line. Short: the line is eighteen pixels tall.
        // One shape for all three: what it is, then how much. Per second goes without saying.
        ["CaptionPvpDps"] = new[] { "PVP {0}", "PVP {0}" },
        ["CaptionPveDps"] = new[] { "PVE {0}", "PVE {0}" },
        ["CaptionHeal"]   = new[] { "LOGI {0}", "LOGI {0}" },
        ["CaptionDamageOut"] = new[] { "DMG {0}", "DMG {0}" },
        ["CaptionRepsOut"]   = new[] { "REP {0}", "REP {0}" },

        ["KindTackleScram"]      = new[] { "Scrammed", "Скрам на нас" },
        ["KindTacklePoint"]      = new[] { "Pointed (disruptor)", "Поинт на нас" },
        ["KindDamageInPvp"]      = new[] { "Incoming damage (PvP)", "Входящий урон (PvP)" },
        ["KindDamageInPve"]      = new[] { "Incoming damage (PvE)", "Входящий урон (PvE)" },
        ["KindRemoteRepairReceived"] = new[] { "Incoming reps", "Входящий ремонт" },
        ["KindDecloak"]          = new[] { "Decloaked", "Деклок" },
        ["KindJammed"]           = new[] { "Incoming jam (ECM)", "Входящий джам" },
        ["KindJamByUs"]          = new[] { "Outgoing jam (landed)", "Исходящий джам" },
        ["DeveloperMode"]   = new[] { "Developer mode", "Режим разработчика" },
        ["DeveloperModeOn"] = new[]
        {
            "Developer mode is on. It can be turned off under Diagnostics.",
            "Режим разработчика включён. Выключить можно в блоке «Диагностика».",
        },
        ["AnotherBuildRunning"]  = new[]
        {
            "Another version of OctoPreview is running ({0}).\n\nClose it and start this one again.",
            "Запущена другая версия OctoPreview ({0}).\n\nЗакройте её и запустите эту снова.",
        },
        ["KindCapDrainedFromUs"] = new[] { "Neuted", "Нейт на нас" },
        ["KindDisconnect"]       = new[] { "Disconnected", "Разрыв связи" },
        ["KindTargetLocksBroken"] = new[] { "Locks broken (burst jam)", "Сбит захват (бёрст-джам)" },
        ["KindHoldFull"]          = new[] { "Cargo hold full", "Трюм полон" },
        ["KindDepleted"]          = new[] { "Resource depleted", "Ресурс истощён" },
        ["KindWormholeCollapsed"] = new[] { "Wormhole collapsed", "Червоточина схлопнулась" },
        ["KindNotShooting"] = new[] { "Pilot not shooting", "Пилот не стреляет" },
        ["NotShootingHint"] = new[] { "Lights on a pilot who shot in this fight and has been quiet longer than the pause below while nearly all the other pilots of the group in the same system keep shooting. A pilot who takes long pauses between shots anyway is given longer. Logi and pilots outside the fight are left alone. Goes out with the first shot.", "Загорается у пилота, который стрелял в этом бою и молчит дольше паузы ниже, пока почти все остальные пилоты его группы в той же системе стреляют. Пилоту, который и так делает долгие паузы между выстрелами, даётся больше. Логистов и пилотов вне боя не трогает. Гаснет с первым выстрелом." },
        ["KindIntel"]             = new[] { "System named in intel", "Система в интел-канале" },
        ["IntelHint"]             = new[]
        {
            "Notifies when somebody writes one of the listed systems in one of the chosen chat channels. One message is one notification, however many clients have the channel open.",
            "Срабатывает, когда в одном из выбранных чат-каналов кто-то написал систему из списка. Одно сообщение — одно уведомление, сколько бы клиентов ни держали канал открытым.",
        },
        ["IntelChannelsTitle"]    = new[] { "Channels", "Каналы" },
        ["IntelChannelsLine"]     = new[]
        {
            "The channels the game has kept logs for in the last 30 days.",
            "Каналы, для которых игра вела логи за последние 30 дней.",
        },
        ["IntelNoChannels"]       = new[]
        {
            "No channel logs yet. Open the channel in the game and it will appear here.",
            "Логов каналов пока нет. Откройте канал в игре, и он появится здесь.",
        },
        ["IntelSystemsTitle"]     = new[] { "Systems", "Системы" },
        ["IntelSystemsLine"] = new[] { "Separated by spaces or commas, case doesn't matter: RO-0PZ 1ACJ-6.", "Через пробел или запятую, регистр не важен: RO-0PZ 1ACJ-6." },
        ["IntelNearTitle"] = new[] { "Similar spelling", "Похожее написание" },
        ["IntelNearLine"]         = new[]
        {
            "Also counts a name without the hyphen, with O for 0 or with one typo: RO0PZ, RO-OPZ, RO-0PX.",
            "Засчитывает и название без дефиса, с O вместо 0 или с одной опечаткой: RO0PZ, RO-OPZ, RO-0PX.",
        },
        ["IntelClearTitle"]       = new[] { "Skip messages with clr or clear", "Пропускать сообщения с clr и clear" },
        ["IntelOwnTitle"]         = new[] { "Messages from your own pilots", "Сообщения своих пилотов" },
        ["IntelOwnLine"]          = new[]
        {
            "Also notifies when one of your pilots names the system.",
            "Срабатывает и тогда, когда систему написал ваш пилот.",
        },
        ["NotShootingSilenceTitle"] = new[] { "Pause before it lights", "Пауза до уведомления" },
        ["NotShootingMissileTitle"] = new[] { "Extra for missiles", "Добавка для ракет" },
        ["NotShootingMissileHint"] = new[] { "A missile reaches the log when it hits, so after a new target a missile pilot is quiet for the whole flight.", "Ракета попадает в лог, когда долетит, поэтому после смены цели пилот с ракетами молчит всё время полёта." },

        // The rules are laid out by what they are about, so a miner and a
        // fleet pilot each find their own without reading the other's.
        ["AlertGroupCombat"] = new[] { "Combat", "В бою" },
        ["AlertGroupMining"] = new[] { "Mining", "Добыча" },
        ["AlertGroupSpace"]  = new[] { "Space", "В космосе" },
        ["AlertGroupOther"]  = new[] { "Other", "Прочее" },
        ["AlertGroupLink"]   = new[] { "Connection", "Связь" },
        ["ReadingsSection"]  = new[] { "Readings", "Показания" },
        ["ReadingsOnCompact"] = new[] { "in the compact list", "в компактном списке" },
        ["ReadingRowPvp"]       = new[] { "incoming damage from players", "входящий урон от игроков" },
        ["ReadingRowPve"]       = new[] { "incoming damage from NPCs", "входящий урон от НПС" },
        ["ReadingRowHeal"] = new[] { "incoming reps", "входящий ремонт" },
        ["ReadingRowDamageOut"] = new[] { "outgoing damage", "исходящий урон" },
        ["ReadingRowRepsOut"] = new[] { "outgoing reps", "исходящий ремонт" },
        ["ReadingRowNeutIn"]    = new[] { "neut on us, GJ/s", "нейт на нас, ГДж/с" },
        ["ReadingRowCapIn"]     = new[] { "incoming capacitor, GJ/s", "входящая капа, ГДж/с" },
        ["ReadingRowCapOut"]    = new[] { "outgoing capacitor, GJ/s", "исходящая капа, ГДж/с" },
        ["MeterTryNeut"]    = new[] { "neut", "нейт на нас" },
        ["MeterTryCap"]     = new[] { "incoming capacitor", "входящая капа" },
        ["CaptionNeutIn"]   = new[] { "NEUT {0}", "NEUT {0}" },
        ["CaptionCapIn"]    = new[] { "CAP {0}", "CAP {0}" },
        ["CaptionCapOut"]   = new[] { "CAP\u2192 {0}", "CAP\u2192 {0}" },
        ["KindCapTransferReceived"] = new[] { "Incoming capacitor", "Входящая капа" },

        // ---- quick reports -------------------------------------------------
        ["QuickHelp"]       = new[]
        {
            "Two clicks: pick the pilot and the period, then what to count. The logs are read once; switching between reports is instant.",
            "Два клика: выберите пилота и период, затем что посчитать. Логи читаются один раз; переключение между отчётами мгновенное.",
        },
        ["QuickAllPilots"]  = new[] { "all pilots", "все пилоты" },
        ["QuickLastFightTip"] = new[]
        {
            "The last stretch of the past day where combat lines kept coming no more than 5 minutes apart.",
            "Последний отрезок за сутки, где строки боя шли с перерывами не дольше 5 минут.",
        },
        ["QuickDamageOut"]  = new[] { "Outgoing damage", "Исходящий урон" },
        ["QuickDamageIn"]   = new[] { "Incoming damage", "Входящий урон" },
        ["QuickRepairIn"] = new[] { "Incoming reps", "Входящий ремонт" },
        ["QuickRepairOut"] = new[] { "Outgoing reps", "Исходящий ремонт" },
        ["QuickCapacitor"]  = new[] { "Neut and capacitor", "Нейт и капа" },
        ["QuickEwar"]       = new[] { "EWAR on us", "EWAR на нас" },
        ["QuickFight"]      = new[] { "Fight summary", "Сводка боя" },
        ["QuickBuilding"]   = new[] { "Reading the logs…", "Чтение логов…" },
        ["QuickNothing"]    = new[] { "Nothing of the kind in the logs for this period.", "За этот период ничего нет." },
        ["QuickNoFight"]    = new[] { "No combat in the logs of the past day.", "За сутки боёв нет." },
        ["QuickCopy"]       = new[] { "Copy", "Копировать" },
        ["QuickCopyTip"]    = new[] { "The report as text, for a chat.", "Отчёт текстом, чтобы вставить в чат." },
        ["QuickHeader"]     = new[] { "{0} · {1} · {2}–{3} EVE time ({4})", "{0} · {1} · {2}–{3} по времени EVE ({4})" },
        ["QuickTotal"]      = new[] { "total {0} {1} · {2}/s on average · peak {3} in a second", "итого {0} {1} · в среднем {2}/с · пик {3} за секунду" },
        ["QuickFightTotal"] = new[] { "outgoing damage {0} {2} · incoming damage {1} {2}", "исходящий урон {0} {2} · входящий урон {1} {2}" },
        ["QuickTotalTimes"] = new[] { "{0} times in all", "всего: {0}" },
        ["QuickMore"]       = new[] { "…and {0} more", "…и ещё {0}" },
        ["QuickMinutesSeconds"] = new[] { "{0} min {1} s", "{0} мин {1} с" },
        ["QuickHoursMinutes"]   = new[] { "{0} h {1} min", "{0} ч {1} мин" },
        ["QuickUnitHp"]     = new[] { "HP", "HP" },
        ["QuickUnitGj"]     = new[] { "GJ", "ГДж" },
        ["QuickUnitTimes"]  = new[] { "times", "раз" },
        ["QuickUnitSecond"] = new[] { "s", "с" },
        ["QuickByPilot"]    = new[] { "By pilot", "По пилотам" },
        ["QuickByTarget"]   = new[] { "By target", "По целям" },
        ["QuickByAttacker"] = new[] { "Who shot", "Кто стрелял" },
        ["QuickByWeapon"]   = new[] { "By weapon", "По оружию" },
        ["QuickByModule"]   = new[] { "By module", "По модулям" },
        ["QuickByRepper"]   = new[] { "Who repaired", "Кто ремонтировал" },
        ["QuickByRepaired"] = new[] { "Who was repaired", "Кого ремонтировали" },
        ["QuickNeutOnMe"]   = new[] { "Neut on us", "Нейт на нас" },
        ["QuickCapIn"]      = new[] { "Incoming capacitor", "Входящая капа" },
        ["QuickCapOut"]     = new[] { "Outgoing capacitor", "Исходящая капа" },
        ["QuickPvpPve"]     = new[] { "Players and NPCs", "Игроки и НПС" },
        ["QuickFromPlayers"] = new[] { "players", "игроки" },
        ["QuickFromNpcs"]   = new[] { "NPCs", "НПС" },
        ["QuickTotals"]     = new[] { "Totals", "Итоги" },
        ["QuickTopTargets"] = new[] { "Top targets", "Топ целей" },
        ["QuickTopAttackers"] = new[] { "Who shot most", "Кто стрелял больше всех" },
        ["QuickTopReppers"] = new[] { "Who repaired most", "Кто ремонтировал больше всех" },
        ["QuickFlowDamageOut"]   = new[] { "outgoing damage", "исходящий урон" },
        ["QuickFlowDamageIn"]    = new[] { "incoming damage", "входящий урон" },
        ["QuickFlowDamageInPvp"] = new[] { "  of it from players", "  из него от игроков" },
        ["QuickFlowRepairIn"] = new[] { "incoming reps", "входящий ремонт" },
        ["QuickFlowRepairOut"] = new[] { "outgoing reps", "исходящий ремонт" },
        ["QuickFlowNeutIn"]      = new[] { "neut on us", "нейт на нас" },
        ["QuickFlowCapIn"]       = new[] { "incoming capacitor", "входящая капа" },
        ["QuickColPilot"]   = new[] { "pilot", "пилот" },
        ["QuickColTarget"]  = new[] { "target", "цель" },
        ["QuickColAttacker"] = new[] { "who", "кто" },
        ["QuickColRepper"]  = new[] { "who", "кто" },
        ["QuickColRepaired"] = new[] { "whom", "кому" },
        ["QuickColFrom"]    = new[] { "from", "от кого" },
        ["QuickColTo"]      = new[] { "to", "кому" },
        ["QuickColWeapon"]  = new[] { "weapon", "оружие" },
        ["QuickColModule"]  = new[] { "module", "модуль" },
        ["QuickColDamage"]  = new[] { "damage", "урон" },
        ["QuickColRepair"]  = new[] { "repair", "ремонт" },
        ["QuickColGj"]      = new[] { "GJ", "ГДж" },
        ["QuickColShare"]   = new[] { "share", "доля" },
        ["QuickColHits"]    = new[] { "hits", "попаданий" },
        ["QuickColCycles"]  = new[] { "cycles", "циклов" },
        ["QuickColTimes"]   = new[] { "times", "раз" },
        ["QuickColMax"]     = new[] { "max", "макс." },
        ["QuickColWhat"]    = new[] { "what", "что" },
        ["QuickColFirst"]   = new[] { "first", "первый" },
        ["QuickColLast"]    = new[] { "last", "последний" },
        ["QuickColTotal"]   = new[] { "total", "итого" },
        ["QuickColRate"]    = new[] { "on average", "в среднем" },
        ["ReadingsReactionSeconds"] = new[] { "≈ {0:0.0} s averaging", "усреднение ≈ {0:0.0} с" },
        ["ReadingsInCaption"] = new[] { "in the name bar", "в строке имени" },
        ["ReadingsOnTile"]   = new[] { "on the preview", "на превью" },
        ["ReadingsTint"] = new[] { "tint the preview in proportion", "заливка превью по силе" },

        // ---- current system label ------------------------------------------
        ["SystemSection"]    = new[] { "Current system", "Текущая система" },

        // ---- the DPS meter -----------------------------------------------------
        ["ReadingsModel"]        = new[] { "display", "отображение" },
        ["ReadingsModelNumbers"] = new[] { "numbers", "числа" },
        ["ReadingsModelBalance"] = new[] { "balance", "весы" },
        ["ReadingsModelBars"]    = new[] { "two bars", "две шкалы" },
        ["ReadingsReaction"]     = new[] { "reaction", "реакция" },
        ["ReadingsFullScale"]    = new[] { "full scale", "полная шкала" },
        ["MeterPerSecond"]   = new[] { "/s", "/с" },
        ["MeterTrySection"]  = new[] { "Test", "Проверка" },
        ["MeterTryPilot"]    = new[] { "pilot", "пилот" },
        ["MeterTryDamage"]   = new[] { "incoming damage", "входящий урон" },
        ["MeterTryRepair"] = new[] { "incoming reps", "входящий ремонт" },
        ["MeterTryShape"]    = new[] { "pattern", "форма" },
        ["MeterTrySteady"]   = new[] { "steady", "ровно" },
        ["MeterTryRamp"]     = new[] { "ramp up", "нарастание" },
        ["MeterTryRandom"]   = new[] { "random", "случайно" },
        ["MeterTryStart"]    = new[] { "Start", "Запустить" },
        ["MeterTryStop"]     = new[] { "Stop", "Остановить" },
        ["SystemOnTile"]     = new[] { "on the preview", "на превью" },
        ["SystemInCaption"]  = new[] { "in the name bar", "в строке имени" },
        ["SystemOnCompact"]  = new[] { "in the compact list", "в компактном списке" },
        ["SystemWhen"]       = new[] { "when", "когда" },
        ["SystemAlways"]     = new[] { "always", "всегда" },
        ["SecondsShort"]     = new[] { "s", "с" },
        ["StatusAwaySafeStart"] = new[] { "previews off: safe start", "превью выключены: безопасный запуск" },
        ["StatusAwaySafeStartTip"] = new[] { "Started safely: no preview or list is opened until OctoPreview is started again.", "Безопасный запуск: превью и списки не открываются до следующего запуска OctoPreview." },
        ["StatusAwayPutAway"] = new[] { "previews put away", "превью убраны" },
        ["StatusAwayPutAwayTip"] = new[] { "Put away with \"Hide previews\" or {0}. The same button or key brings them back.", "Убраны кнопкой «Скрыть превью» или клавишей {0}. Та же кнопка или клавиша возвращает их." },
        ["StatusAwayPutAwayNoKeyTip"] = new[] { "Put away with \"Hide previews\" (Previews & groups → All previews). The same button brings them back.", "Убраны кнопкой «Скрыть превью» (Превью и группы → Все превью). Та же кнопка возвращает их." },
        ["StatusAwayEveNotInFront"] = new[] { "previews hidden: EVE not in focus", "превью скрыты: EVE не в фокусе" },
        ["StatusAwayEveNotInFrontTip"] = new[] { "\"Hide previews when EVE isn't in focus\" is on, and another window is in front — this one, for instance. They come back as soon as an EVE client is in front. The switch is in Previews & groups → All previews.", "Включено «Скрывать превью, когда EVE не в фокусе», а впереди другое окно — например, это. Превью вернутся, как только впереди окажется клиент EVE. Переключатель — в «Превью и группы» → «Все превью»." },
        ["StatusLoad"]       = new[] { "load", "нагрузка" },
        ["LoadNumbers"]      = new[] { "Show the load as numbers in the menu", "Показывать нагрузку цифрами в меню" },
        ["Mouse1"]           = new[] { "LMB", "ЛКМ" },
        ["Mouse2"]           = new[] { "RMB", "ПКМ" },
        ["Mouse3"]           = new[] { "MMB", "СКМ" },
        ["Mouse4"]           = new[] { "Mouse 4", "Мышь 4" },
        ["Mouse5"]           = new[] { "Mouse 5", "Мышь 5" },
        ["ShowPortraits"]    = new[] { "Show pilot portraits and module icons", "Показывать портреты пилотов и иконки модулей" },
        ["ShowPortraitsLine"] = new[] { "Loaded from EVE's image server (images.evetech.net) by pilot and module ID. No login.", "Загружаются с сервера картинок EVE (images.evetech.net) по ID пилотов и модулей. Без входа в аккаунт." },
        ["KrakenRow"]        = new[] { "Tentacles behind the window", "Щупальца на фоне" },

        // ---- updates: the row in Settings → General, and the status line ----
        ["UpdatesRow"]       = new[] { "Check for updates", "Проверять обновления" },
        ["UpdatesLine"]      = new[] { "Only a request to GitHub; nothing about you is sent.", "Только запрос к GitHub, о вас ничего не отправляется." },
        ["UpdateChecking"]   = new[] { "Checking…", "Проверка…" },
        ["UpdateLatest"]     = new[] { "This is the latest version. Checked at {0}.", "Это последняя версия. Проверено в {0}." },
        ["UpdateCheckFailed"] = new[] { "Couldn't check at {0}. It will try again in 15 minutes.", "Не удалось проверить в {0}. Следующая попытка — через 15 минут." },
        ["UpdateAvailable"]  = new[] { "Version {0} is available.", "Доступна версия {0}." },
        ["UpdateInstall"]    = new[] { "Download and restart", "Скачать и перезапустить" },
        ["UpdateOpenPage"]   = new[] { "Open the release page", "Открыть страницу версии" },
        ["UpdateDownloading"] = new[] { "Downloading version {0}: {1}%", "Скачивание версии {0}: {1}%" },
        ["UpdateDownloadFailed"] = new[] { "Version {0} didn't download. Try again later.", "Версия {0} не скачалась. Попробуйте позже." },
        ["UpdateRestarting"] = new[] { "Installing version {0}, OctoPreview will start again…", "Установка версии {0}, OctoPreview запустится снова…" },
        ["UpdateApplyFailed"] = new[] { "Couldn't start the update. The version stays the same.", "Не удалось запустить обновление. Версия осталась прежней." },
        ["UpdatePageFailed"] = new[] { "Couldn't open the browser. The page: {0}", "Не удалось открыть браузер. Страница: {0}" },
        ["StatusUpdate"]     = new[] { "new version: {0} (see Settings)", "новая версия: {0} (см. «Настройки»)" },
        ["UpdateClosing"]    = new[] { "Installing version {0}, OctoPreview will close…", "Установка версии {0}, OctoPreview закроется…" },

        // The update screen: at the start, and on the way out when the player asked for that.
        ["UpdateScreenTitle"]     = new[] { "OctoPreview update", "Обновление OctoPreview" },
        ["UpdateScreenHeading"]   = new[] { "Version {0} is available", "Доступна версия {0}" },
        ["UpdateScreenLaunch"]    = new[] { "You have version {0}. Update now, or decide when you close OctoPreview.", "У вас версия {0}. Обновите сейчас или решите при закрытии OctoPreview." },
        ["UpdateScreenLaunchZip"] = new[] { "You have version {0}. This copy was unpacked from a zip, so the new version has to be downloaded from its page on GitHub.", "У вас версия {0}. Эта копия распакована из архива, поэтому новую версию нужно скачать с её страницы на GitHub." },
        ["UpdateScreenExit"]      = new[] { "OctoPreview is closing. Update it on the way out?", "OctoPreview закрывается. Обновить его перед выходом?" },
        ["UpdateScreenExitZip"] = new[] { "OctoPreview is closing. This copy was unpacked from a zip, so the new version has to be downloaded from its page on GitHub.", "OctoPreview закрывается. Эта копия распакована из архива, поэтому новую версию нужно скачать с её страницы на GitHub." },
        ["UpdateNowRestart"]      = new[] { "Update and restart", "Обновить и перезапустить" },
        ["UpdateAskOnClose"]      = new[] { "Ask when I close", "Спросить при закрытии" },
        ["UpdateSkip"]            = new[] { "Skip this version", "Пропустить эту версию" },
        ["UpdateSkipHelp"]        = new[] { "A skipped version isn't offered here again, but stays in Settings.", "Пропущенная версия здесь больше не предлагается, но остаётся в «Настройках»." },
        ["UpdateAndClose"]        = new[] { "Update and close", "Обновить и закрыть" },
        ["UpdatePageAndClose"]    = new[] { "Open the release page and close", "Открыть страницу версии и закрыть" },
        ["UpdateJustClose"]       = new[] { "Close without updating", "Закрыть без обновления" },
        ["UpdateSkipAndClose"]    = new[] { "Skip this version and close", "Пропустить эту версию и закрыть" },
        ["UpdateMenu"] = new[] { "Update", "Обновить" },
        ["UpdateMenuName"] = new[] { "Update to version {0}", "Обновить до версии {0}" },
        ["UpdateMenuDownloading"] = new[] { "Downloading", "Скачивание" },
        ["UpdateMenuInstalling"] = new[] { "Installing", "Установка" },
        ["ClientSettingsCarryWindows"]     = new[] { "Window layout", "Раскладка окон" },
        ["ClientSettingsCarryWindowsLine"] = new[] { "Where each window is, what is open and pinned, how lists look.", "Где какие окна, что открыто и закреплено, вид списков." },
        ["ClientSettingsKeepChat"]         = new[] { "Leave chat windows alone", "Окна чата не трогать" },
        ["ClientSettingsKeepChatLine"]     = new[] { "Each pilot keeps their own chat windows and channels; everything else is laid out as the source has it.", "У каждого пилота остаются свои окна чата и каналы, остальное — как у источника." },
        ["ClientSettingsSumKeepChat"]      = new[] { "Chat windows stay as each pilot has them.", "Окна чата у каждого останутся свои." },
        ["ClientSettingsErrChat"]          = new[] { "The pilot's chat windows couldn't be kept: {0}. Nothing was changed.", "Не удалось оставить окна чата пилота: {0}. Ничего не изменено." },
        ["ClientSettingsCarryAccount"]     = new[] { "Account settings", "Настройки аккаунта" },
        ["ClientSettingsCarryAccountLine"] = new[] { "Overview, game keys, sound, module order — shared by every pilot of the account.", "Обзор, клавиши игры, звук, порядок модулей — общие для всех пилотов аккаунта." },
        ["ClientSettingsSumPickWhat"] = new[] { "Choose what to copy.", "Выберите, что копировать." },
        ["ClientSettingsAskNames"]         = new[] { "Learn the names ({0})", "Узнать имена ({0})" },
        ["ClientSettingsNamesLearnt"]      = new[] { "Names learned from EVE Online: {0} of {1}.", "Имена получены от EVE Online: {0} из {1}." },
        ["ClientSettingsNamesFailed"]      = new[] { "Could not ask EVE Online for the names: {0}", "Не удалось получить имена от EVE Online: {0}" },
        ["ClientSettingsSumAccountUnknown"] = new[] { "{0}: account unknown — nothing copied.", "{0}: аккаунт неизвестен — ничего не скопируется." },
        ["AccentRow"]        = new[] { "Accent color", "Цвет акцента" },
        ["AccentCopper"]     = new[] { "copper", "медь" },
        ["AccentDryRose"]    = new[] { "dry rose", "сухая роза" },
        ["AccentPlum"]       = new[] { "plum", "слива" },
        ["AccentBone"]       = new[] { "bone", "кость" },
        ["BackdropLive"]     = new[] { "moving", "шевелятся" },
        ["BackdropStill"]    = new[] { "still", "замерли" },
        ["BackdropOff"]      = new[] { "off", "выключены" },
        ["PictureSection"]   = new[] { "Previews during a notification", "Превью при уведомлении" },
        ["PictureChoiceAlways"] = new[] { "Keep the picture: notifications only in the compact list and the name bar, where turned on", "Оставлять картинку: уведомления только в компактном списке и строке имени, если там включены" },
        ["PictureChoiceHideOnEvent"] = new[] { "Hide the picture while a notification is on: tint and word on the preview", "Скрывать картинку на время уведомления: заливка и слово на превью" },
        ["PictureChoiceNever"] = new[] { "No picture at all: name, notifications and readings only", "Без картинки: только имя, уведомления и показания" },
        ["LookPictureOn"]    = new[] { "The preview keeps its picture — no tint or word on it.", "Картинка превью не скрывается — заливки и слова на ней не будет." },
        ["LookPictureFix"]   = new[] { "Hide the picture during a notification", "Скрывать картинку на время уведомления" },
        ["PictureMode"]      = new[] { "client picture", "картинка клиента" },
        ["PictureAlways"]    = new[] { "show always", "показывать всегда" },
        ["PictureHideOnEvent"] = new[] { "hide on a notification", "скрывать при уведомлении" },
        ["PictureNever"]     = new[] { "do not show", "не показывать" },
        ["PictureReturn"]    = new[] { "picture back after", "картинка вернётся через" },
        ["PictureReturnTip"] = new[]
        {
            "Seconds after the last event before the picture comes back; it also waits for the notification to end. Not less than 2, so a fight does not make the preview flash.",
            "Через сколько секунд после последнего события вернётся картинка; уведомление при этом должно погаснуть. Не меньше 2, чтобы в бою превью не мигало.",
        },
        ["SystemPreview"]    = new[] { "Show example", "Показать на превью" },

        ["AlertRuleSection"] = new[] { "Rule", "Правило" },
        ["LookSection"]      = new[] { "Appearance", "Вид" },
        ["LookPreset"]       = new[] { "look", "вид" },
        ["LookQuiet"]        = new[] { "quiet", "тихо" },
        ["LookNoticeable"]   = new[] { "noticeable", "заметно" },
        ["LookAlarm"]        = new[] { "alarm", "тревога" },
        ["LookOwnLine"]      = new[] { "own look", "свой вид" },
        ["ActiveShowAndSound"] = new[] { "show and sound", "показ и звук" },
        ["ActiveShowOnly"]   = new[] { "show, no sound", "только показ" },
        ["ActiveNothing"]    = new[] { "nothing", "ничего" },
        ["ActiveSoundOnly"]  = new[] { "sound only", "только звук" },
        ["FeedTitle"]        = new[] { "Notification feed", "Лента уведомлений" },
        ["FeedEmpty"]        = new[] { "No notifications yet.", "Уведомлений пока нет." },
        ["FeedShow"] = new[] { "Show feed", "Показать ленту" },
        ["FeedHide"] = new[] { "Hide feed", "Скрыть ленту" },
        ["RuleOff"]          = new[] { "off", "выключено" },
        ["AlertTest"]        = new[] { "Play", "Прослушать" },
        ["LookShow"]         = new[] { "Show on previews", "Показать на превью" },
        ["LookFill"]         = new[] { "tint", "заливка" },
        ["LookOverlay"]      = new[] { "word on the preview", "слово на превью" },
        ["LookFillStrength"] = new[] { "tint opacity", "непрозрачность заливки" },
        ["ColourDefault"]    = new[] { "default", "по умолчанию" },
        ["LookBlink"]        = new[] { "animation", "анимация" },
        ["BlinkSteady"]      = new[] { "steady", "ровно" },
        ["BlinkBlink"]       = new[] { "blink", "мигание" },
        ["BlinkPulse"]       = new[] { "pulse", "пульсация" },
        ["LookPeriod"]       = new[] { "period", "период" },
        ["LookMs"]           = new[] { "ms", "мс" },
        ["LookDuration"]     = new[] { "duration", "длительность" },
        ["LookWhileLasts"]   = new[] { "while it lasts", "пока длится" },
        ["LookCaption"]      = new[] { "in the name bar", "в строке имени" },
        ["LookColour"]       = new[] { "color", "цвет" },
        ["LogPath"] = new[] { "Folder", "Папка" },
        ["LogRefresh"]    = new[] { "Build report", "Построить отчёт" },
        ["LogRefreshing"] = new[] { "Building…", "Построение…" },
        ["ReportCancel"] = new[] { "Stop", "Остановить" },
        ["LogExport"] = new[] { "Save logs to a file", "Сохранить логи в файл" },
        ["LogExporting"]    = new[] { "Saving…", "Сохранение…" },
        ["LogExportFilter"] = new[] { "EVE logs", "Логи EVE" },
        ["LogExportDone"] = new[] { "Saved: {0} files, {1} pilots, {2}–{3} EVE time — {4}", "Сохранено: файлов: {0}, пилотов: {1}, {2}–{3} по времени EVE — {4}" },
        ["LogExportNothing"] = new[]
        {
            "The chosen pilots have no logs in this period. Nothing was saved.",
            "У выбранных пилотов нет логов за этот период. Ничего не сохранено.",
        },
        ["LogExportFailed"] = new[] { "The logs could not be saved: {0}", "Не удалось сохранить логи: {0}" },
        ["ReportPeriod"]  = new[] { "period", "период" },
        ["ReportPilots"]  = new[] { "pilots", "пилоты" },
        ["ReportPilotsAll"] = new[] { "None ticked: the report is for everyone.", "Никто не отмечен — отчёт по всем." },
        ["ReportLines"]   = new[] { "Lines", "Строки" },
        ["ReportInclude"] = new[] { "include", "включать" },
        ["PeriodToday"]     = new[] { "today", "сегодня" },
        ["PeriodYesterday"] = new[] { "yesterday", "вчера" },
        ["PeriodWeek"]      = new[] { "7 days", "7 дней" },
        ["PeriodMonth"]     = new[] { "30 days", "30 дней" },
        ["PeriodQuarter"]   = new[] { "90 days", "90 дней" },
        ["PeriodCustom"]    = new[] { "custom dates", "свои даты" },
        ["PeriodLastFight"] = new[] { "last fight", "последний бой" },
        ["ReportSection"]   = new[] { "Report", "Отчёт" },
        ["AdvancedSearch"]  = new[] { "Advanced search", "Расширенный поиск" },
        ["KindsCombat"]     = new[] { "combat", "бой" },
        ["KindsMining"] = new[] { "mining", "добыча" },
        ["KindsNavigation"] = new[] { "navigation", "навигация" },
        ["KindsOther"]      = new[] { "other", "прочее" },
        ["KindsChat"]       = new[] { "chat", "чат" },
        ["KindsChatTip"] = new[] { "Chat logs are where the pilot's system comes from, but they also hold private conversations. Off, the report has no systems.", "Из чат-логов берётся система, в которой был пилот, но там же и личная переписка. Если выключить, в отчёте не будет систем." },
        ["ReportPickDates"] = new[] { "Set dates", "Укажите даты" },
        ["ReportNeedsDates"] = new[] { "Set the start and the end of the period.", "Укажите начало и конец периода." },
        ["ReportNone"] = new[]
        {
            "No report yet. Pick the pilots and the period, then a card above or \"Build report\".",
            "Выберите пилотов и период, затем карточку или «Построить отчёт».",
        },
        ["ReportBuilt"] = new[] { "{0} lines from {1} files in {2:F1} s, built at {3}", "строк: {0} · файлов: {1} · {2:F1} с · в {3}" },
        ["ReportProgress"] = new[] { "{0} of {1} files", "файлов: {0} из {1}" },
        ["ReportTruncated"] = new[]
        {
            "Stopped at {0} lines. Narrow the period or filters to see the rest.",
            "Остановлен на {0} строках. Сузьте период или фильтры, чтобы увидеть остальное.",
        },
        ["ReportCancelled"] = new[] { "stopped early", "остановлен вручную" },
        ["WatchSection"] = new[] { "Global notification settings", "Общие настройки уведомлений" },
        ["LogPathPick"] = new[] { "Choose folder", "Выбрать папку" },
        ["LogPathReset"] = new[] { "Default", "По умолчанию" },
        ["LogPathFound"] = new[] { "files: {0}", "файлов: {0}" },
        ["LogPathMissing"] = new[] { "folder not found", "папка не найдена" },


        // The pinned row above the pilot list, which opens ScopeAll. It carries the
        // words the settings tab used to: that tab is "Settings" now, and two tabs
        // called Global in one window sent people to the wrong one.
        ["BenchedByHot"] = new[] { "in hot group", "в горячей группе" },
        ["KeyToggleCrops"]    = new[] { "show / hide crops", "показать / скрыть кропы" },
        ["KeyNextClient"]     = new[] { "next client", "следующий клиент" },
        ["KeyPreviousClient"] = new[] { "previous client", "предыдущий клиент" },
        ["KeyToggleLock"]     = new[] { "pin previews", "закрепить превью" },
        ["PauseKeysLower"] = new[] { "pause hotkeys", "пауза горячих клавиш" },

        ["GestureBlock"] = new[] { "Preview gestures", "Жесты на превью" },
        ["NoMembers"] = new[] { "Empty for now. Drag a pilot here.", "Пока пусто. Перетащите сюда пилота." },
        ["EmptyHot"]    = new[] { "Clear", "Очистить" },
        ["HideCropsActive"]   = new[] { "Hide the active client's crops", "Скрывать кропы активного клиента" },
        ["HideCropsInactive"] = new[] { "Hide crops when EVE isn't in focus", "Скрывать кропы, когда EVE не в фокусе" },
        ["RegionOn"]  = new[] { "Turn on", "Включить" },
        ["RegionOff"] = new[] { "Turn off", "Выключить" },
        ["CropCount"] = new[] { "{0} crops", "кропов: {0}" },
        ["OwnSizeShort"] = new[] { "custom size", "свой размер" },
        ["StateRunning"] = new[] { "in game", "в игре" },
        ["StateOffline"] = new[] { "not in game", "не в игре" },

        ["HotGroupName"]  = new[] { "Hot", "Горячая" },
        ["HotBadge"]    = new[] { "hot", "горячая" },


        // Two colours, three levels. The captions are the same words at every
        // level so the player learns them once.
        ["Backdrop"]      = new[] { "Backdrop", "Фон" },
        ["ActiveFrame"]   = new[] { "Active frame", "Активная рамка" },
        ["ActiveStyleLabel"]       = new[] { "Style", "Стиль" },
        ["ActiveStyleStatic"] = new[] { "static", "статичная" },
        ["ActiveStylePulse"] = new[] { "pulse", "пульсация" },
        ["ActiveStyleBlink"] = new[] { "blink", "мигание" },
        ["ActiveStyleMarchingAnts"] = new[] { "marching ants", "бегущий пунктир" },
        ["ActiveStyleGlow"] = new[] { "glow", "свечение" },
        ["ActiveStyleRgb"] = new[] { "rainbow", "переливы" },
        ["ColourInherit"]    = new[] { "inherit", "наследовать" },
        ["ColourFromGlobal"] = new[] { "as everyone", "как у всех" },
        ["ColourFromGroup"]  = new[] { "as group {0}", "как у группы {0}" },
        ["ColourFromAccount"]= new[] { "as account", "как у аккаунта" },
        ["RuleOnTitle"]          = new[] { "On", "Включено" },
        ["ActiveClientTitle"]    = new[] { "On the active client", "На активном клиенте" },
        ["AlertMinTitle"]        = new[] { "Threshold", "Порог" },
        ["AlertOnlyFromPlayersTitle"] = new[] { "Players only", "Только от игроков" },
        ["AlertSoundTitle"]      = new[] { "Sound", "Звук" },
        ["AlertBuiltInSound"]    = new[] { "built-in", "встроенный" },
        ["AlertsOnButton"]       = new[] { "Notifications on", "Уведомления включены" },
        ["AlertsOffButton"]      = new[] { "Notifications off", "Уведомления выключены" },
        ["AlertSoundOnTip"]      = new[] { "Notification sounds are on. Press to mute them all.", "Звуки уведомлений включены. Нажмите, чтобы выключить все." },
        ["AlertSoundOffTip"]     = new[] { "All sounds are muted. Press to turn them back on.", "Все звуки выключены. Нажмите, чтобы включить." },
        ["SystemShowTitle"]      = new[] { "Show the system", "Показывать систему" },
        ["SystemAfterJumpShort"] = new[] { "after a jump", "после прыжка" },
        ["SystemSecondsTitle"]   = new[] { "For how long", "Сколько показывать" },
        ["SystemHideTitle"]      = new[] { "Hide from the name bar during a notification", "Скрывать в строке имени при уведомлении" },
        ["AlertPreviewTile"]     = new[] { "Preview", "Обычный вид" },
        ["AlertPreviewRow"]      = new[] { "Compact list", "Компактный список" },
        ["LookWhere"]            = new[] { "Where it shows", "Где показывать" },
        ["WordPlaceTitle"]       = new[] { "Where the word sits", "Расположение слова" },
        ["WordColourTitle"]      = new[] { "Word color", "Цвет слова" },
        ["GroupDelete"] = new[] { "Delete", "Удалить" },
        ["GroupDuplicate"] = new[] { "Duplicate", "Дублировать" },
        ["GroupCopyName"]        = new[] { "{0} (copy)", "{0} (копия)" },
        ["GroupDeleteAsk"]       = new[] { "Delete the group \"{0}\"?", "Удалить группу «{0}»?" },
        ["GroupKeysTitle"]       = new[] { "Keys", "Клавиши" },
        ["GroupColourWinsTitle"] = new[] { "Group colors over pilots' own", "Цвета группы важнее цветов пилотов" },
        ["GroupCompactTitle"]    = new[] { "Compact list", "Компактный список" },
        ["GroupCompactSharedTitle"] = new[] { "In one window with other lists", "В одном окне с другими списками" },
        ["GroupResumeTitle"]     = new[] { "Resume from the last pilot", "Продолжать с последнего пилота" },
        ["ColourNone"]    = new[] { "none", "нет" },
        ["ColourFromScreen"] = new[] { "From screen", "С экрана" },
        ["ColourOwn"]     = new[] { "Own, #RRGGBB", "Свой, #RRGGBB" },
        ["ColourDropper"] = new[] { "Pick a color from the screen", "Взять цвет с экрана" },
        ["ColourDropperHint"] = new[] { "click to pick, Esc to cancel", "клик — взять, Esc — отмена" },


        // --- the merged previews page ---------------------------------------

        ["Label"]       = new[] { "Label", "Подпись" },


        ["BlankGroup"] = new[] { "Windows without a pilot (login)", "Окна без пилота (логин)" },
        ["FlowRow"]    = new[] { "in a row", "в строку" },
        ["FlowColumn"] = new[] { "in a column", "в столбец" },
        ["NewGroup"]   = new[] { "Group {0}", "Группа {0}" },
        ["Delete"]     = new[] { "Delete", "Удалить" },
        ["Forward"]    = new[] { "Next", "Вперёд" },
        ["Back"]       = new[] { "Previous", "Назад" },
        ["Skip"]       = new[] { "skip", "пропуск" },

        ["Groups"]           = new[] { "Groups", "Группы" },
        ["PreviewKeysSection"]   = new[] { "Keys", "Клавиши" },
        ["LookWordTitle"]        = new[] { "Word on the preview", "Слово на превью" },
        ["PreviewVisibilitySection"] = new[] { "Visibility", "Видимость" },
        ["PreviewLookSection"]   = new[] { "Preview look", "Вид превью" },
        ["ActiveStyleTitle"]     = new[] { "Frame style", "Стиль рамки" },
        ["SkipGestureTitle"]     = new[] { "Skip in the group", "Пропуск в группе" },
        ["HotGestureTitle"]      = new[] { "Into the hot group", "В горячую группу" },
        ["AnchorTopLeft"]      = new[] { "top left", "сверху слева" },
        ["AnchorTopCentre"]    = new[] { "top center", "сверху по центру" },
        ["AnchorTopRight"]     = new[] { "top right", "сверху справа" },
        ["AnchorMiddleLeft"]   = new[] { "middle left", "посередине слева" },
        ["AnchorCustom"]       = new[] { "custom placement", "своё расположение" },
        ["AnchorMiddleRight"]  = new[] { "middle right", "посередине справа" },
        ["AnchorBottomLeft"]   = new[] { "bottom left", "снизу слева" },
        ["AnchorBottomCentre"] = new[] { "bottom center", "снизу по центру" },
        ["AnchorBottomRight"]  = new[] { "bottom right", "снизу справа" },
        ["ClashForward"] = new[] { "{0} (next)", "{0} (вперёд)" },
        ["ClashBack"] = new[] { "{0} (previous)", "{0} (назад)" },
        ["ClashMember"] = new[] { "{0} ({1})", "{0} ({1})" },
        ["ClashGroupWins"] = new[] { "The key is taken by group {0} — the group goes first.", "Клавиша занята группой {0} — сначала сработает группа." },
        ["ClashGlobalWins"] = new[] { "The key is taken by group {0} — the group won't get it.", "Клавиша занята группой {0} — группа её не получит." },


        ["PressKey"] = new[] { "press a key or mouse button…", "нажмите клавишу или кнопку мыши…" },
        ["Unbound"]  = new[] { "not set", "не назначено" },


        ["MinimisedTitle"] = new[] { "Can't crop", "Нельзя создать кроп" },
        ["MinimisedBody"] = new[] { "{0} is minimized. Restore the client first: a minimized window has no picture.", "{0} свёрнут. Разверните клиент: у свёрнутого окна нет картинки." },

        ["RemoveRegion"] = new[] { "Delete", "Удалить" },


        ["StatusClients"] = new[] { "Clients running: {0}", "Клиентов запущено: {0}" },
        ["StatusLogsNone"] = new[] { "logs not found", "логи не найдены" },
        ["StatusLogsLive"] = new[] { "logs are read", "логи читаются" },
        ["StatusLost"] = new[] { "gone: {0}", "пропали: {0}" },
        ["LostClient"]     = new[] { "{0}: client is gone", "{0}: клиент пропал" },
        ["LostBlankWindow"] = new[] { "login screen", "экран входа" },
        ["StatusDropped"]  = new[] { "disconnected: {0}", "нет связи: {0}" },
        ["StatusLogsOff"]   = new[] { "logs off", "логи выключены" },
        ["StatusWatchOff"]  = new[] { "notifications off", "уведомления выключены" },
        ["HealthDropped"]    = new[] { "disconnected", "нет связи" },
        ["HealthHung"]       = new[] { "not responding", "не отвечает" },
        ["HealthCloaked"]    = new[] { "other desktop", "другой рабочий стол" },
        ["StatusMinimised"] = new[] { "A minimized client has no picture: its preview stays blank until the window is restored.", "У свёрнутого клиента нет картинки: его превью останется пустым, пока окно не развернут." },
        ["StatusLogsBad"]  = new[] { "logs NOT FOUND: {0}", "логи НЕ НАЙДЕНЫ: {0}" },
        ["StatusHotkeys"] = new[] { "hotkeys taken: {0}", "горячие клавиши заняты: {0}" },
        ["StatusGpuLimit"]   = new[] { "graphics card at its limit: {0} s, the clients lose frames", "видеокарта на пределе: {0} с, клиенты теряют кадры" },
        ["StatusGpuLimitWas"] = new[] { "graphics card was at its limit: {0}, {1} s", "видеокарта была на пределе: {0}, {1} с" },
        ["StatusMemoryLow"] = new[] { "memory running low: {0} of {1} GB taken, a client may close", "память на исходе: занято {0} из {1} ГБ, клиент может закрыться" },
        ["StatusKeysPaused"] = new[] { "hotkeys paused, {0} turns them back on", "горячие клавиши на паузе, включить: {0}" },
        ["StatusResourcesOwn"] = new[] { "OctoPreview:", "OctoPreview:" },
        ["StatusResourcesDwm"] = new[] { "previews:", "превью:" },
        ["StatusResourcesEve"] = new[] { "EVE \u00D7{0}:", "EVE \u00D7{0}:" },
        ["MeterCpu"]   = new[] { "CPU {0}%", "CPU {0}%" },
        ["MeterGpu"]   = new[] { "GPU {0}%", "GPU {0}%" },
        ["MeterRamMb"] = new[] { "RAM {0} MB", "RAM {0} МБ" },
        ["MeterRamGb"] = new[] { "RAM {0} GB", "RAM {0} ГБ" },
        ["StatusResourcesHigh"] = new[] { "OctoPreview is using more than it should — see {0}", "OctoPreview потребляет больше обычного — см. {0}" },

        // ---- global tab ----
        ["Language"]     = new[] { "Language", "Язык" },
        ["GeneralSection"] = new[] { "General", "Общие" },
        ["AppSettingsSection"] = new[] { "OctoPreview settings", "Настройки OctoPreview" },
        ["GameLogsSection"] = new[] { "Game logs", "Логи игры" },
        ["OnCloseRow"] = new[] { "When the window is closed", "При закрытии окна" },
        ["DiagnosticsRow"] = new[] { "For the developer", "Для разработчика" },
        ["ResetRow"] = new[] { "Reset settings", "Сброс настроек" },
        ["UninstallRow"] = new[] { "Removing the program", "Удаление программы" },
        ["UninstallButton"] = new[] { "Remove OctoPreview", "Удалить OctoPreview" },
        ["UninstallTitle"] = new[] { "Removing OctoPreview", "Удаление OctoPreview" },
        ["UninstallAsk"] = new[] { "Remove OctoPreview from this computer?", "Удалить OctoPreview с этого компьютера?" },
        ["UninstallSettingsAsk"] = new[] { "Remove the settings as well: profiles, groups and preview positions?\n\nIf you answer \"No\", they stay on this computer and a new install picks them up.", "Удалить и настройки: профили, группы и расположение превью?\n\nЕсли ответить «Нет», они останутся на этом компьютере, и новая установка их подхватит." },
        ["UninstallFailed"] = new[] { "Couldn't start the removal. OctoPreview can also be removed in Windows settings, under Apps.", "Не удалось запустить удаление. OctoPreview можно удалить и в параметрах Windows, в разделе «Приложения»." },
        ["OpenShort"] = new[] { "Open", "Открыть" },
        ["RestartNow"]   = new[] { "Restart now", "Перезапустить" },

        ["CloseExit"] = new[] { "exit the app", "выходить из программы" },
        ["CloseTray"] = new[] { "minimize to tray", "сворачиваться в трей" },
        ["ScopeGlobal"]   = new[] { "everywhere", "везде" },
        ["ScopeEve"] = new[] { "only when EVE or a preview is in focus", "только когда EVE или превью в фокусе" },

        ["MinimizeInactive"]   = new[] { "Minimize inactive clients", "Сворачивать неактивные клиенты" },

        ["OnStart"]       = new[] { "On start", "При запуске" },
        ["AutostartRow"] = new[] { "Start with Windows", "Запускать вместе с Windows" },
        ["AutostartFailed"] = new[] { "Windows didn't let the autostart be changed.", "Windows не дала изменить автозапуск." },
        ["StartWindow"] = new[] { "open the window", "открывать окно" },
        ["StartTray"] = new[] { "start in the tray", "запускаться в трее" },

        ["TrayOpen"] = new[] { "Open", "Открыть" },
        ["TrayCloseClients"] = new[] { "Close all clients", "Закрыть все клиенты" },
        ["TrayCloseAndLayout"] = new[] { "Close all clients and apply layout", "Закрыть все клиенты и применить раскладку" },
        ["CloseClientsTitle"] = new[] { "Close all clients?", "Закрыть все клиенты?" },
        ["CloseClientsBody"] = new[] { "Every EVE client will be closed.", "Все клиенты EVE будут закрыты." },
        ["CloseClientsConfirm"] = new[] { "Close all", "Закрыть все" },
        ["DontShowAgain"] = new[] { "Don't ask again", "Больше не спрашивать" },
        ["Cancel"] = new[] { "Cancel", "Отмена" },
        ["Close"] = new[] { "Close", "Закрыть" },
        ["CloseClientsNone"] = new[] { "No EVE clients are running.", "Нет запущенных клиентов EVE." },
        ["TrayExit"] = new[] { "Exit", "Выход" },

        ["Support"]     = new[] { "Support the author", "Поддержка автора" },
        ["SupportHelp"] = new[]
        {
            "ISK donations go to the pilot below. Copy the name and send it in game.",
            "ISK можно перевести этому пилоту в игре.",
        },
        ["Copy"]             = new[] { "Copy", "Копировать" },

        // The notice in the words the Developer License Agreement gives (section 7.1). Not translated: it is theirs.
        // The studio is Fenris Creations since 2026, but the agreement still stands in the name of CCP hf. and
        // still gives these words (read 28.12.2026); when it changes, this line follows it. NOTICE names both.
        ["CcpNotice"] = new[]
        {
            "© 2014 CCP hf. All rights reserved. \"EVE\", \"EVE Online\", \"CCP\", and all related logos and images are trademarks or registered trademarks of CCP hf.",
            "© 2014 CCP hf. All rights reserved. \"EVE\", \"EVE Online\", \"CCP\", and all related logos and images are trademarks or registered trademarks of CCP hf.",
        },
        ["Copied"]           = new[] { "Copied", "Скопировано" },

        // ---- "Previews & groups": the navigator and the inspector ----
        ["PilotsCount"]          = new[] { "pilots: {0}", "пилотов: {0}" },
        ["MembersCount"]         = new[] { "in the group: {0}", "в группе: {0}" },
        ["GroupsCount"]          = new[] { "groups: {0}", "групп: {0}" },
        ["ProfileCaption"]       = new[] { "Profile", "Профиль" },
        ["AllPreviews"]          = new[] { "All previews", "Все превью" },
        ["PreviewSettingsButton"] = new[] { "All previews", "Все превью" },
        ["AddGroupButton"] = new[] { "Add group", "Добавить группу" },
        ["ProfileNew"]           = new[] { "New profile", "Новый профиль" },
        ["ProfileNewNote"]       = new[] { "copy of the current one", "копия текущего" },
        ["ProfileImport"] = new[] { "Import", "Импортировать" },
        ["ProfileImportNote"]    = new[] { "EVE-O, EVE-X", "EVE-O, EVE-X" },
        ["ProfileOpen"]          = new[] { "Open the profile", "Открыть профиль" },
        ["ProfileOpenShort"] = new[] { "Open", "Открыть" },
        ["ProfileBaseCount"]     = new[] { "base, pilots: {0}", "базовый, пилотов: {0}" },
        ["ProfileActiveCount"]   = new[] { "active, pilots: {0}", "активен, пилотов: {0}" },

        ["GroupFold"]            = new[] { "Fold the group", "Свернуть группу" },
        ["GroupWorksIn"]         = new[] { "Works in profile \"{0}\"", "Работает в профиле «{0}»" },
        ["NoMembersHot"] = new[] { "Empty for now. Pilots get here by the \"Into the hot group\" gesture.", "Пока пусто. Пилоты попадают сюда жестом «В горячую группу»." },
        ["MemberKeyTip"]         = new[] { "The pilot's own key in this group", "Своя клавиша пилота в этой группе" },
        ["MemberKeyPilot"] = new[] { "pilot's key", "клавиша пилота" },
        ["MemberKeyAccount"] = new[] { "account's key", "клавиша аккаунта" },
        ["MemberRemoveTip"]      = new[] { "Take out of the group", "Убрать из группы" },
        ["MemberRemoveAsk"] = new[] { "Remove \"{0}\" from \"{1}\"?", "Убрать «{0}» из группы «{1}»?" },
        ["MembersRemoveAsk"]     = new[] { "Remove the selected pilots from \"{0}\": {1}?", "Убрать из группы «{0}» выделенных пилотов: {1}?" },
        ["KeyClear"]             = new[] { "Clear the key", "Очистить клавишу" },

        ["Rename"]               = new[] { "Rename", "Переименовать" },
        ["RenameField"]          = new[] { "Name", "Название" },
        ["StateStuck"]           = new[] { "client doesn't switch", "клиент не переключается" },
        ["OwnPlace"]             = new[] { "own placement", "своё расположение" },
        ["LabelLower"]           = new[] { "label", "подпись" },
        ["LabelAsCharacter"]     = new[] { "pilot name", "имя пилота" },
        ["SizeLower"]            = new[] { "size", "размер" },
        ["OpacityLower"]         = new[] { "opacity", "непрозрачность" },
        ["BackdropLower"]        = new[] { "backdrop", "фон" },
        ["ActiveFrameLower"]     = new[] { "active frame", "активная рамка" },
        ["RoundCorners"]         = new[] { "Rounded corners (Windows 11)", "Скруглённые углы (Windows 11)" },
        ["SkipLookTitle"]        = new[] { "Skipped pilot", "Пропущенный пилот" },
        ["SkipFadeTitle"] = new[] { "Transparency", "Прозрачность" },
        ["SkipOpacityLower"] = new[] { "opacity, %", "непрозрачность, %" },
        ["SkipCrossTitle"]       = new[] { "Cross", "Крест" },
        ["SkipStrikeTitle"] = new[] { "Struck-through name", "Зачёркнутое имя" },
        ["PlacementLower"]       = new[] { "placement", "расположение" },
        ["PilotInNoGroup"]       = new[] { "The pilot isn't in any group.", "Пилот не в группах." },
        ["AccountInNoGroup"] = new[] { "The account isn't in any group.", "Аккаунт не в группах." },
        ["PlaceOf"]              = new[] { "{0} of {1}", "{0} из {1}" },
        ["NotInThisProfile"]     = new[] { "not in this profile", "не в этом профиле" },
        ["AddToGroup"]           = new[] { "+ to group", "+ в группу" },
        ["KeepAliveNoteOn"]      = new[] { "The other clients in the background are minimized.", "Остальные клиенты позади сворачиваются." },
        ["KeepAliveNoteOff"]     = new[] { "Minimizing is off for everyone.", "Сворачивание выключено для всех." },
        ["MinimizeTurnOn"]       = new[] { "Turn on for all", "Включить для всех" },
        ["MinimizeTurnOff"]      = new[] { "Turn off for all", "Выключить для всех" },
        ["CropsDeveloper"]       = new[] { "Crops (developer mode)", "Кропы (режим разработчика)" },
        ["CropsHint"]            = new[] { "No crops yet.", "Кропов пока нет." },
        ["SwitchToClient"]       = new[] { "Switch to client", "Переключиться на клиент" },
        ["ForgetPilotButton"]    = new[] { "Forget pilot", "Забыть пилота" },
        ["PilotAwayHint"]        = new[] { "Not in the game. The settings apply when the pilot logs in.", "Пилот не в игре. Настройки сработают, когда он войдёт." },

        ["HotGroupSystem"]       = new[] { "system, cleared on start", "системная, очищается при запуске" },
        ["ForwardLower"]         = new[] { "next", "вперёд" },
        ["BackLower"]            = new[] { "previous", "назад" },
        ["GroupByAccounts"]      = new[] { "Accounts", "Аккаунты" },
        ["AccountOfPilot"]       = new[] { "{0}’s account", "Аккаунт · {0}" },
        ["AccountUnknownName"]   = new[] { "Account with no pilots", "Аккаунт без пилотов" },
        ["AccountSharedPreview"] = new[] { "Preview placement and size are shared by the account.", "Расположение и размер превью общие для аккаунта." },
        ["AccountEntity"]        = new[] { "Account", "Аккаунт" },
        ["GroupNewAccount"]      = new[] { "Add account", "Добавить аккаунт" },
        ["NewAccountName"]       = new[] { "Account {0}", "Аккаунт {0}" },
        ["LibraryPilots"]        = new[] { "Pilots", "Пилоты" },
        ["AccountsCount"]        = new[] { "accounts: {0}", "аккаунтов: {0}" },
        ["AccountsLoose"]        = new[] { "without an account: {0}", "без аккаунта: {0}" },
        ["AccountEmptyDrop"] = new[] { "Empty for now. Drag pilots here from the Pilots list.", "Пока пусто. Перетащите сюда пилотов из списка «Пилоты»." },
        ["AccountsNone"]         = new[] { "No accounts yet. Add one and drag pilots onto it.", "Аккаунтов пока нет. Добавьте аккаунт и перетащите на него пилотов." },
        ["AccountUnlink"]        = new[] { "Unlink from the account", "Отвязать от аккаунта" },
        ["AccountsUnlinked"]     = new[] { "Without an account", "Без аккаунта" },
        ["AccountsDelete"]       = new[] { "Delete account", "Удалить аккаунт" },
        ["AccountsDeleteAsk"]    = new[] { "Delete \"{0}\"? Its pilots stay in the groups one by one; the shared preview placement goes.", "Удалить «{0}»? Пилоты останутся в группах по одному, общее расположение превью пропадёт." },
        ["GroupAccountPilots"]   = new[] { "Pilots on this account", "Пилоты аккаунта" },
        ["SkippedCount"]         = new[] { "skipped:", "пропуск:" },
        ["GroupDeleteHint"]      = new[] { "Pilots stay in the list; the group's keys and colors go.", "Пилоты останутся в списке, клавиши и цвета группы пропадут." },
        ["HotGroupFootHint"]     = new[] { "Can't be deleted.", "Не удаляется." },

        ["KeyToggleOverlays"]    = new[] { "show / hide previews", "показать / скрыть превью" },
        ["LookSizeColours"]      = new[] { "Size and colors", "Размер и цвета" },
        ["CompactListPart"] = new[] { "Compact list", "Компактный список" },
        ["FrameStyleLower"]      = new[] { "style", "стиль" },
        ["SpeedLower"]           = new[] { "speed", "скорость" },
        ["ThicknessLower"]       = new[] { "thickness", "толщина" },
        ["PeekLower"] = new[] { "preview size", "размер превью" },
        ["FlowLower"]            = new[] { "direction", "направление" },
        ["AnchorLower"]          = new[] { "place on the screen", "место на экране" },
        ["BackToStackButton"]    = new[] { "Arrange automatically", "Выстроить автоматически" },
        ["PlacementPart"] = new[] { "Placement", "Расположение" },
        ["ClientsBlock"]         = new[] { "Clients", "Клиенты" },
        ["HotkeyScopeLower"]     = new[] { "where hotkeys work", "где работают горячие клавиши" },

        ["ProfileIsActive"]      = new[] { "active", "активен" },
        ["ProfileNotActive"]     = new[] { "not active", "не активен" },
        ["ProfileBaseStays"]     = new[] { "base, can't be deleted", "базовый, не удаляется" },
        ["ProfileGroupsBlock"]   = new[] { "Groups of this profile", "Группы этого профиля" },
        ["ProfileMakeActive"]    = new[] { "Make active", "Сделать активным" },
        ["ProfileDuplicate"]     = new[] { "Duplicate", "Дублировать" },
        ["ProfileClearHint"] = new[] { "Clearing resets placement, size and colors.", "Очистка сбросит расположение, размер и цвета." },
        ["ProfileClearHintCrops"] = new[] { "Clearing resets placement, crops, size and colors.", "Очистка сбросит расположение, кропы, размер и цвета." },
        ["ProfileDeleteHint"]    = new[] { "Deleting doesn't touch the groups or the pilots.", "Удаление не трогает группы и пилотов." },

        ["PictureMoved"]         = new[] { "Whether the client's picture stays during a notification, and when it comes back, is set with all previews, under \"Visibility\".", "Настраивается в «Все превью» → «Видимость»." },
        ["PictureOpenVisibility"] = new[] { "Open \"Visibility\"", "Открыть «Видимость»" },
    };
}
