using OneCBaseManager.Config;
using OneCBaseManager.Models;

namespace OneCBaseManager.Services;

/// <summary>Что представляет собой изменённый файл.</summary>
public enum ConfigFileRole
{
    /// <summary>Общий список баз, которым управляет программа.</summary>
    CommonList,

    /// <summary>Общий 1CEStart.cfg для всех пользователей компьютера.</summary>
    Machine1CEStartCfg,

    /// <summary>Личный список баз пользователя ibases.v8i.</summary>
    UserIBases,

    /// <summary>Личный 1CEStart.cfg пользователя.</summary>
    User1CEStartCfg,
}

/// <summary>Одно изменение файла.</summary>
public sealed class FileChange
{
    public required string Path { get; init; }

    public required ConfigFileRole Role { get; init; }

    /// <summary>Краткое описание изменения (добавлено/обновлено/удалено...).</summary>
    public required string Change { get; init; }

    /// <summary>Построчные различия (для предпросмотра).</summary>
    public IReadOnlyList<DiffLine> DiffLines { get; init; } = Array.Empty<DiffLine>();

    /// <summary>Текст диффа для журнала и копирования в буфер.</summary>
    public string Diff => DiffLines.Count == 0
        ? "без изменений"
        : string.Join(Environment.NewLine, DiffLines.Select(line => line.ToString()));

    /// <summary>Содержимое файла ДО изменения. Нужно для отката и честного диффа.</summary>
    public string? Before { get; init; }

    /// <summary>Содержимое файла ПОСЛЕ изменения.</summary>
    public string? After { get; init; }

    /// <summary>Файл существовал до применения (иначе откат = удалить файл).</summary>
    public bool ExistedBefore { get; init; } = true;

    /// <summary>
    /// Кодировка файла до применения. Нужна откату: если файл к этому моменту
    /// удалён, угадать её по содержимому нельзя, а 1CEStart.cfg в UTF-8
    /// 1С не прочитает. <see cref="TextEncodingKind.Utf8Bom"/> — по умолчанию
    /// для новых файлов списков.
    /// </summary>
    public TextEncodingKind Encoding { get; init; } = TextEncodingKind.Utf8Bom;

    public string? BackupPath { get; init; }

    public override string ToString() => $"{Path} — {Change}";
}

/// <summary>Итог одной операции применения.</summary>
public sealed class ApplyReport
{
    public List<FileChange> Changes { get; } = new();

    public List<string> Warnings { get; } = new();

    public List<string> Errors { get; } = new();

    public bool HasChanges => Changes.Count > 0;

    public bool Success => Errors.Count == 0;

    public string Summary
    {
        get
        {
            if (Errors.Count > 0)
            {
                return $"Ошибки: {Errors.Count}";
            }

            return Changes.Count == 0 ? "Изменений нет" : $"Изменено файлов: {Changes.Count}";
        }
    }
}

/// <summary>
/// Главный сервис: применяет конфигурацию на компьютер —
/// 1) пишет общий файл списка баз;
/// 2) прописывает его в общем 1CEStart.cfg (CommonInfoBases) — все пользователи компьютера;
/// 3) дописывает базы в личные ibases.v8i пользователей (если включено);
/// 4) пишет личный 1CEStart.cfg текущего пользователя (для терминальных сессий).
/// </summary>
public sealed class ConfigApplyService
{
    private readonly IFileSystem fileSystem;
    private readonly IEnvironmentInfo environment;

    public ConfigApplyService(IFileSystem? fileSystem = null, IEnvironmentInfo? environment = null)
    {
        this.fileSystem = fileSystem ?? RealFileSystem.Instance;
        this.environment = environment ?? new WindowsEnvironmentInfo();
    }

    /// <summary>Путь к общему файлу списка баз.</summary>
    public string CommonListPath(AppConfig config) => config.GetCommonListPath(environment);

    /// <summary>Строит план без записи — для предпросмотра в интерфейсе.</summary>
    public ApplyReport Preview(AppConfig config) => Apply(config, dryRun: true);

    /// <summary>
    /// Создавать ли .bak перед изменением файлов. Устанавливается из конфигурации
    /// при каждом применении; по умолчанию включено.
    /// </summary>
    private bool createBackups = true;

    /// <summary>
    /// Разрешить применение ПУСТОГО списка баз, когда общий список уже существует.
    /// Пустой список стирает общий файл и отключает CommonInfoBases у всех пользователей —
    /// это массовое отключение 1С на компьютере/сервере. Требуем явного подтверждения.
    /// </summary>
    public bool AllowEmptyList { get; set; }

    /// <summary>Применяет конфигурацию к компьютеру.</summary>
    public ApplyReport Apply(AppConfig config, bool dryRun = false)
    {
        var report = new ApplyReport();
        config.Normalize();
        createBackups = config.CreateBackups;

        // Защита от массового отключения: пустой список баз затрёт общий файл и уберёт
        // CommonInfoBases у всех пользователей. Такое может случиться при повреждённом
        // config.json или случайном удалении всех строк — это должен решать человек.
        var emptyListClearsShared = config.ManageCommonFile
                                    && config.Bases.Count == 0
                                    && fileSystem.FileExists(CommonListPath(config));

        if (emptyListClearsShared && !AllowEmptyList)
        {
            report.Errors.Add(
                "Список баз пуст, а общий файл уже подключён. Применение удалило бы базы у ВСЕХ "
                + "пользователей. Если это действительно нужно — подтвердите очистку отдельно.");
            return report;
        }

        var validationErrors = config.Validate();

        // Пользователь явно подтвердил очистку — не блокируем его общей проверкой
        // «нет ни одной включённой базы».
        if (emptyListClearsShared && AllowEmptyList)
        {
            validationErrors.RemoveAll(e => e.Contains("Нет ни одной включённой базы"));
        }

        if (validationErrors.Count > 0)
        {
            report.Errors.AddRange(validationErrors);
            return report;
        }

        try
        {
            applyCommonList(config, report, dryRun);
            applyMachineStartConfig(config, report, dryRun);

            // Личные списки правим, если включена общая опция ИЛИ есть базы под аудитории.
            if (config.UpdateUserProfiles || config.Bases.Any(b => b.Enabled && b.Audience != BaseAudience.AllUsers))
            {
                foreach (var profile in DiscoverUserProfiles())
                {
                    // Сбой у ОДНОГО пользователя (файл занят, нет прав, битый профиль)
                    // не должен срывать обработку остальных: иначе одна заблокированная
                    // папка оставляет всех прочих без подключения.
                    try
                    {
                        applyUserProfile(config, profile, report, dryRun, isCurrentUser: PathUtil.AreEqual(profile, environment.CurrentUserProfile));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        report.Warnings.Add(
                            $"Профиль «{PathUtil.GetFileName(profile)}» пропущен: {ex.Message}. " +
                            "Остальные пользователи обработаны.");
                    }
                }
            }

            if (!dryRun)
            {
                config.LastAppliedUtc = DateTime.UtcNow.ToString("u");
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            report.Errors.Add("Нет прав на запись. Запустите программу от имени администратора. " + ex.Message);
        }
        catch (IOException ex)
        {
            report.Errors.Add("Ошибка ввода-вывода: " + ex.Message);
        }

        return report;
    }

    /// <summary>Профили пользователей компьютера, в которых есть каталог 1CEStart.</summary>
    public List<string> DiscoverUserProfiles()
    {
        var result = new List<string>();
        var current = environment.CurrentUserProfile;

        if (!string.IsNullOrWhiteSpace(current) && fileSystem.DirectoryExists(current))
        {
            result.Add(current);
        }

        if (fileSystem.DirectoryExists(environment.UsersRoot))
        {
            foreach (var dir in fileSystem.EnumerateDirectories(environment.UsersRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var name = PathUtil.GetFileName(dir);
                if (name.Equals("Default", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("Default User", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("All Users", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("Public", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!result.Any(x => PathUtil.AreEqual(x, dir)))
                {
                    result.Add(dir);
                }
            }
        }

        return result;
    }

    /// <summary>Путь личного списка баз в профиле.</summary>
    public string GetUserIBasesPath(string profile)
    {
        var appData = PathUtil.Combine(profile, "AppData\\Roaming");
        // Старые профили (Windows XP/2003): Application Data.
        if (!fileSystem.DirectoryExists(appData) && fileSystem.DirectoryExists(PathUtil.Combine(profile, "Application Data")))
        {
            appData = PathUtil.Combine(profile, "Application Data");
        }

        return PathUtil.Combine(appData, "1C\\1CEStart\\ibases.v8i");
    }

    /// <summary>Путь личного 1CEStart.cfg в профиле.</summary>
    public string GetUserStartCfgPath(string profile)
    {
        var appData = PathUtil.Combine(profile, "AppData\\Roaming");
        if (!fileSystem.DirectoryExists(appData) && fileSystem.DirectoryExists(PathUtil.Combine(profile, "Application Data")))
        {
            appData = PathUtil.Combine(profile, "Application Data");
        }

        return PathUtil.Combine(appData, "1C\\1CEStart\\1CEStart.cfg");
    }

    private void applyCommonList(AppConfig config, ApplyReport report, bool dryRun)
    {
        var path = CommonListPath(config);
        V8iDocument doc;
        if (fileSystem.FileExists(path))
        {
            doc = V8iDocument.LoadFromBytes(fileSystem.ReadAllBytes(path), path);
        }
        else
        {
            doc = new V8iDocument { Encoding = parseEncoding(config.CommonListEncoding) };
        }

        var before = doc.Serialize();
        // В общий список попадают только базы «для всех» и «только новые»:
        // персональные базы видны лишь выбранным и в общий файл не пишутся.
        var commonBases = config.Bases.Where(b => b.IsCommon).ToList();
        var result = doc.ApplyManagedEntries(commonBases, keepForeignSections: !config.ManageCommonFile);

        // Общий файл — тоже список баз: дубли в нём видны всем пользователям.
        // Но когда файлом НЕ управляем (ManageCommonFile=false), обещание —
        // «только дополняем, ручные записи сохраняются». Удаление дублей противоречит
        // обещанию: чужие секции могут отличаться только регистром/пробелами в Connect.
        // Поэтому чистим дубли только в управляемом режиме.
        if (config.RemoveDuplicateBases && config.ManageCommonFile)
        {
            var dedupe = doc.RemoveDuplicates();
            foreach (var name in dedupe.Removed)
            {
                if (!result.Removed.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    result.Removed.Add(name);
                }
            }
        }

        var after = doc.Serialize();
        var exists = fileSystem.FileExists(path);

        // Файл уже есть и содержимое не изменилось — ничего не пишем (повторный запуск идемпотентен).
        if (exists && !result.HasChanges)
        {
            return;
        }

        string? backup = null;
        if (!dryRun)
        {
            backup = createBackup(path, report);
            doc.Save(fileSystem, path);
        }

        report.Changes.Add(new FileChange
        {
            Path = path,
            Role = ConfigFileRole.CommonList,
            Change = "общий список баз: " + result.Summary(),
            DiffLines = TextDiff.Compute(before, after),
            Before = before,
            After = after,
            ExistedBefore = exists,
            Encoding = doc.Encoding,
            BackupPath = backup,
        });
    }

    private void applyMachineStartConfig(AppConfig config, ApplyReport report, bool dryRun)
    {
        var cfgPath = PathUtil.Combine(environment.ProgramData1CStartDirectory, "1CEStart.cfg");
        var commonListPath = CommonListPath(config);
        var cfg = OneCStartConfigFile.Load(fileSystem, cfgPath);
        var existedBeforeCfg = fileSystem.FileExists(cfgPath);
        var before = cfg.Serialize();

        // Удаляем устаревшие ссылки на наши файлы (например, при смене имени файла списка).
        cfg.RemoveValuesUnder(OneCStartConfigFile.CommonInfoBasesKey, PathUtil.Combine(environment.DataDirectory, "1c-lists"));

        // Если общих баз нет (все назначены выбранным пользователям),
        // общий список не подключаем: иначе базы стали бы видны всем.
        if (config.Bases.Any(b => b.IsCommon))
        {
            cfg.AddValue(OneCStartConfigFile.CommonInfoBasesKey, commonListPath);
        }

        var after = cfg.Serialize();

        if (string.Equals(before, after, StringComparison.Ordinal))
        {
            return;
        }

        string? backup = null;
        if (!dryRun)
        {
            backup = createBackup(cfgPath, report);
            cfg.Save(fileSystem);
        }

        report.Changes.Add(new FileChange
        {
            Path = cfgPath,
            Role = ConfigFileRole.Machine1CEStartCfg,
            Change = $"подключён общий список баз (CommonInfoBases={commonListPath})",
            DiffLines = TextDiff.Compute(before, after),
            Before = before,
            After = after,
            ExistedBefore = existedBeforeCfg,
            Encoding = cfg.Encoding,
            BackupPath = backup,
        });
    }

    private void applyUserProfile(AppConfig config, string profile, ApplyReport report, bool dryRun, bool isCurrentUser)
    {
        // 1. Личный список ibases.v8i: добавляем базы, не трогая личные базы пользователя.
        var v8iPath = GetUserIBasesPath(profile);
        V8iDocument doc;
        if (fileSystem.FileExists(v8iPath))
        {
            try
            {
                doc = V8iDocument.LoadFromBytes(fileSystem.ReadAllBytes(v8iPath), v8iPath);
            }
            catch (Exception ex)
            {
                report.Warnings.Add($"Не удалось прочитать {v8iPath}: {ex.Message}. Файл пропущен.");
                return;
            }
        }
        else
        {
            doc = new V8iDocument { Encoding = TextEncodingKind.Utf8Bom };
        }

        var before = doc.Serialize();
        var existedBefore = fileSystem.FileExists(v8iPath);
        var profileName = PathUtil.GetFileName(profile);

        // Базы, которые должен видеть ИМЕННО этот пользователь:
        //  — «всем» и «только новым» видны через общий список (CommonInfoBases в
        //    общем и личном 1CEStart.cfg) — в личный ibases.v8i их НЕ дублируем;
        //  — персональные базы — только тем, кто отмечен в карточке базы.
        //
        // Раньше при UpdateUserProfiles=true в личный список дописывались ВСЕ базы,
        // включая общие. У каждого пользователя получались две одинаковые строки
        // в окне запуска 1С: одна из общего списка, вторая из личного.
        var personal = config.Bases
            .Where(b => b.Enabled && b.Audience == BaseAudience.SelectedUsers && b.IsVisibleFor(profileName))
            .ToList();

        var toMerge = new List<Models.InfoBaseEntry>();

        // Если общий список не используется (выключено управление общим файлом),
        // общих баз у пользователя иначе не будет — их нужно писать в личный список.
        if (config.ManageCommonFile)
        {
            toMerge.AddRange(personal);
        }
        else if (config.UpdateUserProfiles)
        {
            toMerge.AddRange(config.Bases.Where(b => b.Enabled && b.IsVisibleFor(profileName)));
        }
        else
        {
            toMerge.AddRange(personal);
        }

        // Уникальные по имени+папке, чтобы не передавать одну базу дважды.
        toMerge = toMerge
            .GroupBy(b => (b.Folder ?? string.Empty) + "\\" + b.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        var merge = doc.MergeMissingEntries(toMerge);

        // Удаление у тех, кому база больше не положена.
        // Сравниваем по подключению и ID, а не по имени: базу могли переименовать.
        var notForProfile = config.Bases
            .Where(b => b.Enabled && !b.IsVisibleFor(profileName))
            .ToList();

        var toRemove = new List<Models.InfoBaseEntry>(notForProfile);

        // Устаревшие копии общих баз. Версии до исправления дописывали базы «для всех»
        // и в личный ibases.v8i — у пользователя в окне запуска 1С было две одинаковые
        // строки. Теперь общие базы в личный список не пишутся, а уже созданные копии
        // надо убрать, иначе дубли останутся у всех, кто обновит программу.
        if (config.ManageCommonFile)
        {
            toRemove.AddRange(config.Bases.Where(b => b.Enabled && b.IsCommon));
        }

        if (toRemove.Count > 0)
        {
            var removed = doc.RemoveManagedEntries(toRemove);
            foreach (var name in removed.Removed)
            {
                if (!merge.Removed.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    merge.Removed.Add(name);
                }
            }
        }

        // Дедупликация личного списка: пользователь мог сам добавить ту же базу,
        // и в окне запуска 1С появлялись две одинаковые строки.
        if (config.RemoveDuplicateBases)
        {
            var dedupe = doc.RemoveDuplicates();
            foreach (var name in dedupe.Removed)
            {
                if (!merge.Removed.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    merge.Removed.Add(name);
                }
            }
        }

        var after = doc.Serialize();

        if (merge.HasChanges)
        {
            string? backup = null;
            if (!dryRun)
            {
                backup = createBackup(v8iPath, report);
                doc.Save(fileSystem, v8iPath);
            }

            report.Changes.Add(new FileChange
            {
                Path = v8iPath,
                Role = ConfigFileRole.UserIBases,
                Change = $"личный список баз: {merge.Summary()}",
                DiffLines = TextDiff.Compute(before, after),
                Before = before,
                After = after,
                ExistedBefore = existedBefore,
                Encoding = doc.Encoding,
                BackupPath = backup,
            });
        }

        // 2. Личный 1CEStart.cfg: чтобы список работал и в терминальной сессии пользователя.
        var userCfgPath = GetUserStartCfgPath(profile);
        if (PathUtil.AreEqual(profile, environment.CurrentUserProfile))
        {
            userCfgPath = PathUtil.Combine(environment.CurrentUserAppData1CStartDirectory, "1CEStart.cfg");
        }

        // Если у пользователя нет ни одной доступной базы, личные файлы не трогаем:
        // иначе ему прописался бы общий список, и он увидел бы чужие базы.
        var visible = config.Bases.Where(b => b.Enabled && b.IsVisibleFor(profileName)).ToList();
        if (visible.Count == 0)
        {
            return;
        }

        var userCfg = OneCStartConfigFile.Load(fileSystem, userCfgPath);
        var cfgBefore = userCfg.Serialize();
        var existedBeforeCfg = fileSystem.FileExists(userCfgPath);
        var commonListPath = CommonListPath(config);

        // Ссылку на общий список прописываем только тем, кому положены общие базы:
        // иначе пользователь, которому назначены лишь персональные базы, увидел бы все.
        if (config.Bases.Any(b => b.Enabled && b.IsCommon && b.IsVisibleFor(profileName)))
        {
            // Если общий файл для всех пользователей прописан и доступен, личная настройка
            // не обязательна. Но она не мешает: 1С объединяет общие и личные значения.
            userCfg.AddValue(OneCStartConfigFile.CommonInfoBasesKey, commonListPath);
        }
        else
        {
            // Убираем ссылку на наш общий список, если раньше она была проставлена.
            userCfg.RemoveValuesUnder(OneCStartConfigFile.CommonInfoBasesKey, PathUtil.Combine(environment.DataDirectory, "1c-lists"));
        }
        var cfgAfter = userCfg.Serialize();

        if (!string.Equals(cfgBefore, cfgAfter, StringComparison.Ordinal))
        {
            string? backup = null;
            if (!dryRun)
            {
                backup = createBackup(userCfgPath, report);
                userCfg.Save(fileSystem);
            }

            report.Changes.Add(new FileChange
            {
                Path = userCfgPath,
                Role = ConfigFileRole.User1CEStartCfg,
                Change = "личный 1CEStart.cfg: прописан общий список баз",
                DiffLines = TextDiff.Compute(cfgBefore, cfgAfter),
                Before = cfgBefore,
                After = cfgAfter,
                ExistedBefore = existedBeforeCfg,
                Encoding = userCfg.Encoding,
                BackupPath = backup,
            });
        }

        _ = isCurrentUser;
    }

    /// <summary>Создаёт резервную копию файла рядом с ним. Возвращает путь к копии.</summary>
    /// <summary>
    /// Убирает «file.new» — временный файл атомарной записи, оставшийся после сбоя
    /// (питание, диск). Настоящий файл при этом на месте; мусор рядом с ibases.v8i
    /// лишь путает администратора. Чистим независимо от настройки резервных копий.
    /// </summary>
    private static void removeLeftoverStagedFile(IFileSystem fileSystem, string path)
    {
        try
        {
            var staged = path + ".new";
            if (fileSystem.FileExists(staged))
            {
                fileSystem.DeleteFile(staged);
            }
        }
        catch
        {
            // Занят — не мешает работать, удалим при следующем применении.
        }
    }

    private string? createBackup(string path, ApplyReport report)
    {
        removeLeftoverStagedFile(fileSystem, path);

        // Настройка «Создавать резервные копии» раньше сохранялась, но нигде не
        // проверялась: копии делались всегда. Теперь выключение действительно
        // отключает их — это важно для машин, где .bak забивают диск.
        if (!createBackups)
        {
            return null;
        }

        try
        {
            if (!fileSystem.FileExists(path))
            {
                return null;
            }

            var backupPath = $"{path}.{DateTime.Now:yyyyMMdd-HHmmss}.bak";
            var counter = 1;
            while (fileSystem.FileExists(backupPath))
            {
                backupPath = $"{path}.{DateTime.Now:yyyyMMdd-HHmmss}-{counter++}.bak";
            }

            fileSystem.CopyFile(path, backupPath, overwrite: false);
            pruneOldBackups(path);
            return backupPath;
        }
        catch (Exception ex)
        {
            report.Warnings.Add($"Не удалось создать резервную копию {path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Оставляет не более 20 последних копий одного файла.</summary>
    private void pruneOldBackups(string path)
    {
        try
        {
            var dir = PathUtil.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir) || !fileSystem.DirectoryExists(dir))
            {
                return;
            }

            var fileName = PathUtil.GetFileName(path);
            var backups = fileSystem.EnumerateFiles(dir)
                .Where(f =>
                {
                    var name = PathUtil.GetFileName(f);
                    return name.StartsWith(fileName + ".", StringComparison.OrdinalIgnoreCase)
                           && name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase);
                })
                .OrderByDescending(f => PathUtil.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .Skip(20)
                .ToList();

            foreach (var backup in backups)
            {
                fileSystem.DeleteFile(backup);
            }
        }
        catch
        {
            // Чистка старых копий не критична.
        }
    }

    private static TextEncodingKind parseEncoding(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "utf8" or "utf-8" => TextEncodingKind.Utf8NoBom,
        "utf16" or "utf-16" or "unicode" => TextEncodingKind.Utf16Le,
        _ => TextEncodingKind.Utf8Bom,
    };
}
