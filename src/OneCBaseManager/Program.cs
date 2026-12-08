using System.Diagnostics;
using OneCBaseManager.Config;
using OneCBaseManager.Services;
using OneCBaseManager.UI;

namespace OneCBaseManager;

/// <summary>
/// Менеджер баз 1С. Точка входа.
/// Режимы:
///   без параметров              — графический интерфейс;
///   --apply                     — применить конфигурацию без интерфейса (для GPO/расписания);
///   --apply --dry-run           — только показать, что будет изменено;
///   --config &lt;path&gt;            — взять конфигурацию из указанного файла;
///   --check                     — только предпроверка конфигурации;
///   --version                   — вывести версию.
/// Код возврата: 0 — успех, 1 — ошибка конфигурации, 2 — ошибка применения.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var options = CommandLineOptions.Parse(args);

        if (options.ShowVersion)
        {
            // Тихий консольный режим: WinExe с Gui-подсистемой, консоли может не быть,
            // поэтому пишем в StdOut явно (работает при RedirectStandardOutput из скриптов/CI).
            WriteConsoleLine(AppVersion.CliLine);
            return 0;
        }

        if (options.ShowHelp)
        {
            WriteConsoleLine(CommandLineOptions.HelpText);
            return 0;
        }

        if (options.Apply)
        {
            // Для GPO/RMM вывод не обязателен, но если консоль есть — пишем в неё.
            TryAttachConsole();
            RedirectConsoleToParent();
        }

        if (options.ApplyUpdate)
        {
            // Служебный режим самозамены: интерфейс не нужен, окна не показываем.
            return RunApplyUpdate(options);
        }

        ApplicationConfiguration.Initialize();
        var environment = new WindowsEnvironmentInfo();

        if (options.CheckOnly)
        {
            TryAttachConsole();
            RedirectConsoleToParent();
            return RunPreflight(options, environment);
        }

        if (options.Apply)
        {
            return RunHeadless(options, environment);
        }

        try
        {
            var store = new ConfigStore(environment);
            Application.Run(new MainForm(store, environment, AppVersion.Display, options.AutoApply));
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show("Критическая ошибка: " + ex,
                "Менеджер баз 1С", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    /// <summary>
    /// Служебный режим самозамены: копирует скачанный exe на место текущего и запускает его.
    /// Вызывается, когда программа уже закрыта (запущенный файл Windows перезаписать не даёт).
    /// </summary>
    private static int RunApplyUpdate(CommandLineOptions options)
    {
        TryAttachConsole();
        RedirectConsoleToParent();

        var source = options.UpdateSource;
        var target = options.UpdateTarget ?? Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target))
        {
            WriteConsoleLine("--apply-update: нужны --update-source и --update-target.");
            return 1;
        }

        // Даём основному процессу время освободить файл: его закрывают сразу после запуска нас.
        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (!IsFileFree(target!))
            {
                Thread.Sleep(250);
                continue;
            }

            // Замена через резервную копию: File.Copy(src, target) пишет ПРЯМО в целевой файл.
            // Если на середине кончится место или пропадёт питание, останется обрезанный exe —
            // программа перестанет запускаться, и восстановить её будет нечем.
            // Поэтому: сначала отводим текущий файл в .old, затем ставим новый, затем убираем .old.
            var backup = target + ".old";
            try
            {
                if (File.Exists(backup))
                {
                    File.Delete(backup);
                }

                File.Move(target!, backup);

                // Move не работает между дисками (скачанный файл может лежать на другом),
                // поэтому переносим во временный файл рядом с целью и подменяем.
                var staged = target + ".new";
                try
                {
                    File.Copy(source!, staged, overwrite: true);
                    File.Move(staged, target!);
                }
                catch
                {
                    TryDelete(staged);
                    throw;
                }

                TryDelete(source!);
            }
            catch (IOException)
            {
                // Не удалось (файл занят/нет прав) — возвращаем старый файл на место,
                // чтобы программа точно осталась рабочей.
                RestoreBackup(backup, target!);
                Thread.Sleep(250);
                continue;
            }
            catch (Exception ex)
            {
                RestoreBackup(backup, target!);
                WriteConsoleLine("Не удалось заменить файл программы: " + ex.Message);
                return 2;
            }

            try
            {
                File.Delete(backup);
            }
            catch
            {
                // Останется .old рядом — не мешает запуску, удалится при следующем обновлении.
            }

            WriteConsoleLine("Обновление установлено: " + target);
            Process.Start(new ProcessStartInfo(target!) { UseShellExecute = true });
            return 0;
        }

        WriteConsoleLine("Не удалось заменить файл программы: он всё ещё занят.");
        return 2;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Останется рядом — не мешает работе.
        }
    }

    /// <summary>Можно ли переименовать файл: занятый exe переименовать нельзя.</summary>
    private static bool IsFileFree(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Возвращает старый exe на место, если подмена не удалась.</summary>
    private static void RestoreBackup(string backup, string target)
    {
        try
        {
            if (File.Exists(backup) && !File.Exists(target))
            {
                File.Move(backup, target);
            }
        }
        catch
        {
            // Оставляем .old рядом: пользователь сможет переименовать вручную.
        }
    }

    /// <summary>
    /// Пишет строку в стандартный вывод без зависимости от Console.Out (для WinExe).
    /// Если stdout закрыт/отсутствует — молча выходит.
    /// </summary>
    private static void WriteConsoleLine(string text)
    {
        try
        {
            using var stdout = Console.OpenStandardOutput();
            using var writer = new StreamWriter(stdout, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            {
                AutoFlush = true,
                NewLine = "\n",
            };
            writer.WriteLine(text);
        }
        catch
        {
            // Вывода нет — это нормально для двойного щелчка по EXE.
        }
    }

    private const int Utf8CodePage = 65001;

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleOutputCP(uint codePage);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCP(uint codePage);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    private const int AttachParentProcess = -1;

    private static void TryAttachConsole()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            if (!AttachConsole(AttachParentProcess))
            {
                // Консоли нет — вывод уйдёт в никуда, это нормально для фонового запуска.
                return;
            }
        }
        catch
        {
            // не критично
            return;
        }

        // Мы пишем в StdOut UTF-8. Консоль по умолчанию живёт в кодовой странице 866,
        // и русский текст из --check/--version выглядел кракозябрами. Переключаем
        // и вывод, и ввод на UTF-8 (65001); старая копия программы в той же консоли
        // этого не делала — потому и был виден мусор.
        try
        {
            SetConsoleOutputCP(Utf8CodePage);
            SetConsoleCP(Utf8CodePage);
        }
        catch
        {
            // не критично: текст останется в прежней кодировке
        }
    }

    /// <summary>
    /// Направляет Console.* в консоль родительского процесса (cmd/PowerShell).
    /// Если консоли нет (двойной щелчок по EXE) — вывод просто пропадает, программа продолжает работу.
    /// </summary>
    private static void RedirectConsoleToParent()
    {
        if (!OperatingSystem.IsWindows() || Console.IsOutputRedirected)
        {
            return;
        }

        try
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput(), System.Text.Encoding.UTF8) { AutoFlush = true };
            var stderr = new StreamWriter(Console.OpenStandardError(), System.Text.Encoding.UTF8) { AutoFlush = true };
            Console.SetOut(stdout);
            Console.SetError(stderr);
        }
        catch
        {
            // Консоли нет — это нормально.
        }
    }

    /// <summary>Режим --check: только проверка конфигурации, без записи файлов.</summary>
    private static int RunPreflight(CommandLineOptions options, IEnvironmentInfo environment)
    {
        try
        {
            var store = new ConfigStore(environment);
            var config = string.IsNullOrWhiteSpace(options.ConfigPath)
                ? store.Load()
                : AppConfig.Load(options.ConfigPath);

            var service = new PreflightService(RealFileSystem.Instance, environment);
            var report = service.RunAsync(config, new PreflightOptions
            {
                CheckConnectivity = !options.NoConnectivity,
            }).GetAwaiter().GetResult();

            foreach (var item in report.Items.OrderByDescending(i => i.Severity))
            {
                var stream = item.Severity == CheckSeverity.Error ? Console.Error : Console.Out;
                stream.WriteLine($"{item.Badge} {item.Title}: {item.Message}");
            }

            Console.WriteLine(report.Summary);
            return report.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Критическая ошибка проверки: " + ex);
            return 2;
        }
    }

    private static int RunHeadless(CommandLineOptions options, IEnvironmentInfo environment)
    {
        try
        {
            var store = new ConfigStore(environment);
            var config = string.IsNullOrWhiteSpace(options.ConfigPath)
                ? store.Load()
                : AppConfig.Load(options.ConfigPath);

            var errors = config.Validate();
            if (errors.Count > 0)
            {
                foreach (var error in errors)
                {
                    Console.Error.WriteLine("Ошибка конфигурации: " + error);
                }

                return 1;
            }

            // Предпроверка перед записью: ошибки блокируют, предупреждения — нет.
            var preflight = new PreflightService(RealFileSystem.Instance, environment);
            var preflightReport = preflight.RunAsync(config, new PreflightOptions
            {
                CheckConnectivity = !options.NoConnectivity,
            }).GetAwaiter().GetResult();

            foreach (var item in preflightReport.Items)
            {
                if (item.Severity != CheckSeverity.Ok)
                {
                    Console.WriteLine($"{item.Badge} {item.Title}: {item.Message}");
                }
            }

            if (!preflightReport.CanApply)
            {
                Console.Error.WriteLine("Предпроверка не пройдена: " + preflightReport.Summary);
                return 1;
            }

            var service = new ConfigApplyService(RealFileSystem.Instance, environment);
            var report = service.Apply(config, options.DryRun);

            foreach (var change in report.Changes)
            {
                Console.WriteLine($"{(options.DryRun ? "Будет изменён" : "Изменён")}: {change.Path} — {change.Change}");
            }

            foreach (var warning in report.Warnings)
            {
                Console.WriteLine("Предупреждение: " + warning);
            }

            foreach (var error in report.Errors)
            {
                Console.Error.WriteLine("Ошибка: " + error);
            }

            if (!options.DryRun)
            {
                store.Log("Автоматический режим: " + report.Summary);
            }

            Console.WriteLine(report.Summary);
            return report.Success ? 0 : 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Критическая ошибка: " + ex);
            return 2;
        }
    }
}

/// <summary>Параметры командной строки.</summary>
internal sealed class CommandLineOptions
{
    public bool Apply { get; private set; }

    public bool DryRun { get; private set; }

    public bool ShowVersion { get; private set; }

    public bool ShowHelp { get; private set; }

    public string? ConfigPath { get; private set; }

    /// <summary>--elevated: после перезапуска с UAC сразу применить конфигурацию.</summary>
    public bool AutoApply { get; private set; }

    /// <summary>--check: только предпроверка конфигурации, без применения.</summary>
    public bool CheckOnly { get; private set; }

    /// <summary>--no-connectivity: не проверять доступность баз по сети.</summary>
    public bool NoConnectivity { get; private set; }

    /// <summary>
    /// --apply-update: служебный режим самозамены. Программа уже закрыта, копирует
    /// скачанный файл на место текущего и запускает его. Пользователю не показывается.
    /// </summary>
    public bool ApplyUpdate { get; private set; }

    /// <summary>--update-source / --update-target: пути для --apply-update.</summary>
    public string? UpdateSource { get; private set; }

    public string? UpdateTarget { get; private set; }

    public static CommandLineOptions Parse(string[] args)
    {
        var options = new CommandLineOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i].Trim();
            switch (arg.ToLowerInvariant())
            {
                case "--apply":
                case "/apply":
                    options.Apply = true;
                    break;
                case "--dry-run":
                case "--dryrun":
                    options.DryRun = true;
                    break;
                case "--elevated":
                    options.AutoApply = true;
                    break;
                case "--check":
                case "/check":
                    options.CheckOnly = true;
                    break;
                case "--no-connectivity":
                    options.NoConnectivity = true;
                    break;
                case "--apply-update":
                    options.ApplyUpdate = true;
                    break;
                case "--update-source":
                    if (i + 1 < args.Length)
                    {
                        options.UpdateSource = args[++i];
                    }

                    break;
                case "--update-target":
                    if (i + 1 < args.Length)
                    {
                        options.UpdateTarget = args[++i];
                    }

                    break;
                case "--version":
                case "/version":
                    options.ShowVersion = true;
                    break;
                case "--help":
                case "-h":
                case "/?":
                    options.ShowHelp = true;
                    break;
                case "--config":
                case "/config":
                    if (i + 1 < args.Length)
                    {
                        options.ConfigPath = args[++i];
                    }

                    break;
                case "-v":
                    options.ShowVersion = true;
                    break;
                default:
                    if (arg.StartsWith("--config=", StringComparison.OrdinalIgnoreCase))
                    {
                        options.ConfigPath = arg["--config=".Length..];
                    }
                    else if (arg.StartsWith('-') && arg.Length > 1)
                    {
                        // Неизвестный ключ — показываем справку, чтобы не работать «наугад».
                        Console.Error.WriteLine("Неизвестный параметр: " + arg);
                        options.ShowHelp = true;
                    }

                    break;
            }
        }

        return options;
    }

    public const string HelpText = @"Менеджер баз 1С — подключение информационных баз 1С всем пользователям.

Использование:
  1CBaseManager.exe                 открыть графический интерфейс
  1CBaseManager.exe --apply         применить config.json (для GPO/RMM/расписания)
  1CBaseManager.exe --check         проверить конфигурацию и доступность баз (без записи)
  1CBaseManager.exe --check --no-connectivity   проверка без обращения к сети
  1CBaseManager.exe --apply --dry-run   показать изменения без записи
  1CBaseManager.exe --config <файл>     взять конфигурацию из указанного файла
  1CBaseManager.exe --version      версия
  1CBaseManager.exe --apply-update --update-source <скачанный.exe> --update-target <текущий.exe>
                                   служебный режим: заменить файл программы (вызывается автоматически)
  1CBaseManager.exe --help         эта справка

Коды возврата:
  0 — успех;
  1 — ошибка конфигурации (или --apply: конфигурация не прошла проверку);
  2 — ошибка применения;
  3 — только предупреждения (--check).
Требуются права администратора: программа пишет в %ProgramData% и профили пользователей.";
}
