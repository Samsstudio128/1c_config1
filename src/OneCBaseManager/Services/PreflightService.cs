using OneCBaseManager.Config;
using OneCBaseManager.Models;

namespace OneCBaseManager.Services;

/// <summary>Важность результата проверки.</summary>
public enum CheckSeverity
{
    Ok = 0,
    Warning = 1,
    Error = 2,
}

/// <summary>Одна проверка перед применением.</summary>
public sealed record CheckItem(string Title, CheckSeverity Severity, string Message)
{
    public string Badge => Severity switch
    {
        CheckSeverity.Error => "✖",
        CheckSeverity.Warning => "⚠",
        _ => "✓",
    };
}

/// <summary>Итог предпроверки конфигурации.</summary>
public sealed class PreflightReport
{
    public List<CheckItem> Items { get; } = new();

    public bool HasErrors => Items.Any(i => i.Severity == CheckSeverity.Error);

    public bool HasWarnings => Items.Any(i => i.Severity == CheckSeverity.Warning);

    public int Errors => Items.Count(i => i.Severity == CheckSeverity.Error);

    public int Warnings => Items.Count(i => i.Severity == CheckSeverity.Warning);

    /// <summary>Можно ли продолжать применение: ошибок нет.</summary>
    public bool CanApply => !HasErrors;

    /// <summary>Код возврата для --check: 0 — всё хорошо, 3 — предупреждения, 1 — ошибки.</summary>
    public int ExitCode => HasErrors ? 1 : HasWarnings ? 3 : 0;

    public string Summary => HasErrors
        ? $"Ошибок: {Errors}, предупреждений: {Warnings} — применение заблокировано"
        : HasWarnings ? $"Предупреждений: {Warnings} — можно продолжать" : "Проверка пройдена, проблем нет";

    public void Add(string title, CheckSeverity severity, string message) => Items.Add(new CheckItem(title, severity, message));
}

/// <summary>Параметры предпроверки.</summary>
public sealed class PreflightOptions
{
    /// <summary>Проверять доступность баз по сети (медленнее, но выявляет недоступные серверы/пути).</summary>
    public bool CheckConnectivity { get; set; } = true;

    /// <summary>Таймаут проверки одной базы, мс.</summary>
    public int TimeoutMs { get; set; } = 1500;

    /// <summary>Проверять права администратора (для --apply и GUI-применения).</summary>
    public bool CheckElevation { get; set; } = true;
}

/// <summary>
/// Предпроверка конфигурации перед применением: ошибки конфигурации, дубли подключений,
/// доступность баз, права администратора, запись в каталог данных, профили пользователей,
/// наличие платформы 1С и читаемость общего 1CEStart.cfg.
/// Ошибки блокируют применение, предупреждения — нет.
/// </summary>
public sealed class PreflightService
{
    private readonly IFileSystem fileSystem;
    private readonly IEnvironmentInfo environment;
    private readonly Func<InfoBaseEntry, Task<BaseCheckResult>> connectivityCheck;

    public PreflightService(
        IFileSystem? fileSystem = null,
        IEnvironmentInfo? environment = null,
        Func<InfoBaseEntry, Task<BaseCheckResult>>? connectivityCheck = null)
    {
        this.fileSystem = fileSystem ?? RealFileSystem.Instance;
        this.environment = environment ?? new WindowsEnvironmentInfo();
        this.connectivityCheck = connectivityCheck ?? (entry => ConnectionTester.CheckAsync(entry));
    }

    public async Task<PreflightReport> RunAsync(AppConfig config, PreflightOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new PreflightOptions();
        var report = new PreflightReport();
        config.Normalize();

        checkConfiguration(config, report);
        checkEnvironment(config, report, options);
        await checkConnectivityAsync(config, report, options, cancellationToken).ConfigureAwait(false);

        return report;
    }

    private static void checkConfiguration(AppConfig config, PreflightReport report)
    {
        var errors = config.Validate();
        if (errors.Count == 0)
        {
            report.Add("Конфигурация", CheckSeverity.Ok, $"Базы: {config.Bases.Count}, включено: {config.Bases.Count(b => b.Enabled)}.");
        }
        else
        {
            foreach (var error in errors)
            {
                report.Add("Конфигурация", CheckSeverity.Error, error);
            }
        }

        // Одна и та же база 1С, подключённая дважды (например, с разными названиями) — почти всегда ошибка.
        var enabled = config.Bases.Where(b => b.Enabled).ToList();
        var byConnect = enabled
            .GroupBy(b => V8iDocument.NormalizeConnect(b.BuildConnect()), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .ToList();

        foreach (var group in byConnect)
        {
            var names = string.Join(", ", group.Select(b => $"«{b.Name}»"));
            report.Add("Дубли подключения", CheckSeverity.Warning,
                $"{names} подключаются к одной и той же базе 1С. Обычно нужна только одна запись.");
        }

        if (byConnect.Count == 0 && enabled.Count > 0)
        {
            report.Add("Дубли подключения", CheckSeverity.Ok, "Повторов нет.");
        }

        // Кому какие базы достанутся — важная проверка перед применением.
        var personal = enabled.Where(b => b.Audience == BaseAudience.SelectedUsers).ToList();
        if (personal.Count > 0)
        {
            var total = personal.Sum(b => b.Users.Count);
            var lines = personal.Select(b => $"«{b.Name}» — {b.Users.Count} польз.: {string.Join(", ", b.Users.Take(3))}"
                                              + (b.Users.Count > 3 ? "…" : string.Empty));
            report.Add("Кому подключается",
                total == 0 ? CheckSeverity.Error : CheckSeverity.Ok,
                total == 0
                    ? "Есть персональные базы без выбранных пользователей."
                    : $"Персональных баз: {personal.Count}. " + string.Join("; ", lines));
        }

        if (enabled.Any(b => b.IsCommon))
        {
            report.Add("Кому подключается", CheckSeverity.Ok,
                $"Общих баз: {enabled.Count(b => b.IsCommon)} — видны всем пользователям, включая новых.");
        }

        // Базы, у которых совпадает имя в списке.
        var duplicateNames = enabled
            .GroupBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .ToList();
        foreach (var group in duplicateNames)
        {
            report.Add("Имена баз", CheckSeverity.Error,
                $"Имя «{group.Key}» встречается {group.Count()} раза — 1С показывает только одно.");
        }
    }

    private void checkEnvironment(AppConfig config, PreflightReport report, PreflightOptions options)
    {
        // Запись в каталог данных программы.
        var probePath = PathUtil.Combine(environment.DataDirectory, ".write-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            fileSystem.WriteAllBytes(probePath, new byte[] { 1 });
            fileSystem.DeleteFile(probePath);
            report.Add("Каталог данных", CheckSeverity.Ok, $"Запись доступна: {environment.DataDirectory}");
        }
        catch (Exception ex)
        {
            report.Add("Каталог данных", CheckSeverity.Error,
                $"Нет записи в {environment.DataDirectory}: {ex.Message}. Запустите от имени администратора.");
        }

        // Права администратора.
        if (options.CheckElevation)
        {
            report.Add("Права администратора",
                environment.IsElevated ? CheckSeverity.Ok : CheckSeverity.Warning,
                environment.IsElevated
                    ? "Программа запущена с повышением прав."
                    : "Без прав администратора запись в ProgramData и профили может не работать — программа предложит повышение при применении.");
        }

        // Каталог общего 1CEStart.cfg.
        try
        {
            if (fileSystem.DirectoryExists(environment.ProgramData1CStartDirectory))
            {
                var cfgPath = PathUtil.Combine(environment.ProgramData1CStartDirectory, "1CEStart.cfg");
                if (fileSystem.FileExists(cfgPath))
                {
                    var cfg = OneCStartConfigFile.Load(fileSystem, cfgPath);
                    report.Add("Общий 1CEStart.cfg", CheckSeverity.Ok,
                        $"Читается, кодировка: {cfg.Encoding}. Строк: {cfg.Lines.Count}.");
                }
                else
                {
                    report.Add("Общий 1CEStart.cfg", CheckSeverity.Ok,
                        "Файла ещё нет — он будет создан при применении.");
                }
            }
            else
            {
                report.Add("Общий 1CEStart.cfg", CheckSeverity.Warning,
                    $"Каталог {environment.ProgramData1CStartDirectory} не найден — будет создан при применении. " +
                    "Проверьте, что 1С установлена на этом компьютере.");
            }
        }
        catch (Exception ex)
        {
            report.Add("Общий 1CEStart.cfg", CheckSeverity.Error,
                "Не удалось прочитать 1CEStart.cfg: " + ex.Message);
        }

        // Профили пользователей.
        try
        {
            var applyService = new ConfigApplyService(fileSystem, environment);
            var profiles = applyService.DiscoverUserProfiles();
            if (profiles.Count == 0)
            {
                report.Add("Профили пользователей", CheckSeverity.Warning,
                    $"В {environment.UsersRoot} не найдено ни одного профиля — общий список всё равно подействует на всех пользователей.");
            }
            else
            {
                report.Add("Профили пользователей", CheckSeverity.Ok,
                    $"Найдено профилей: {profiles.Count} ({string.Join(", ", profiles.Select(PathUtil.GetFileName))}).");
            }
        }
        catch (Exception ex)
        {
            report.Add("Профили пользователей", CheckSeverity.Warning, "Не удалось перечислить профили: " + ex.Message);
        }

        // Платформа 1С.
        try
        {
            var platforms = Discovery.OneCPlatformDiscovery.Discover(fileSystem, environment);
            report.Add("Платформа 1С",
                platforms.Count > 0 ? CheckSeverity.Ok : CheckSeverity.Warning,
                platforms.Count > 0
                    ? "Найдены версии: " + string.Join(", ", platforms.Select(p => p.Version))
                    : "Установленные платформы не найдены в Program Files\\1cv8. Список баз всё равно будет создан, но 1С может не запуститься.");
        }
        catch (Exception ex)
        {
            report.Add("Платформа 1С", CheckSeverity.Warning, "Не удалось выполнить поиск платформы: " + ex.Message);
        }

        _ = config;
    }

    private async Task checkConnectivityAsync(AppConfig config, PreflightReport report, PreflightOptions options, CancellationToken cancellationToken)
    {
        if (!options.CheckConnectivity)
        {
            report.Add("Доступность баз", CheckSeverity.Ok, "Проверка доступности отключена в настройках.");
            return;
        }

        var entries = config.Bases.Where(b => b.Enabled).ToList();
        if (entries.Count == 0)
        {
            return;
        }

        var timeout = Math.Max(200, options.TimeoutMs);
        var tasks = entries.Select(async entry =>
        {
            try
            {
                var result = await connectivityCheck(entry).WaitAsync(TimeSpan.FromMilliseconds(timeout * 3), cancellationToken).ConfigureAwait(false);
                return (entry, result);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return (entry, new BaseCheckResult(entry.Name, false, "Проверка не удалась: " + ex.Message));
            }
        }).ToList();

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);

        foreach (var (entry, result) in results)
        {
            // Недоступность — предупреждение, а не ошибка: проверка выполняется с этого компьютера,
            // а у пользователей доступ может быть другим (или сеть временно недоступна).
            report.Add($"Доступность «{entry.Name}»",
                result.Ok ? CheckSeverity.Ok : CheckSeverity.Warning,
                result.Message);
        }
    }
}
