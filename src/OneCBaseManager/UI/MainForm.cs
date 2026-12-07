using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using OneCBaseManager.Config;
using OneCBaseManager.Models;
using OneCBaseManager.Services;

namespace OneCBaseManager.UI;

/// <summary>Главное окно программы: список баз слева, параметры применения справа.</summary>
internal sealed class MainForm : Form
{
    private readonly ConfigStore store;
    private readonly IEnvironmentInfo environment;
    private AppConfig config;

    private readonly BasesListPanel listPanel;
    private readonly Label configPathLabel = new() { AutoSize = true, Font = new Font("Consolas", 8.5f), ForeColor = Theme.TextSecondary };
    private readonly Label countLabel = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 9.5f), ForeColor = Theme.TextPrimary };
    private readonly Label statusLabel = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 9.5f) };
    private readonly Button applyButton;
    private readonly Button previewButton;
    private readonly ToolTip toolTip = new();
    private readonly TextBox logBox;
    private readonly UpdateService updateService = new();
    private readonly Button updateButton;
    private UpdateInfo? availableUpdate;

    public MainForm(ConfigStore store, IEnvironmentInfo environment, string version = "", bool autoApply = false)
    {
        this.store = store;
        this.environment = environment;
        config = loadConfig();

        Text = "Менеджер баз 1С — подключение баз всем пользователям"
               + (string.IsNullOrWhiteSpace(version) ? string.Empty : $"  (v{version})");
        Icon = AppIcon.Value;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1024, 660);
        Size = new Size(1180, 740);
        Font = Theme.BaseFont;
        BackColor = Theme.PageBack;

        // Шапка
        var header = new Panel { Dock = DockStyle.Top, Height = 84, BackColor = Theme.AccentDark };
        var title = new Label
        {
            Text = "Менеджер баз 1С",
            Font = new Font("Segoe UI Semibold", 18f),
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(22, 14),
        };
        var subtitle = new Label
        {
            Text = "Подключение информационных баз всем пользователям компьютера или терминального сервера",
            Font = new Font("Segoe UI", 9.75f),
            ForeColor = Color.FromArgb(255, 224, 224),
            AutoSize = true,
            Location = new Point(24, 52),
        };
        var adminLabel = new Label
        {
            Text = environment.IsElevated ? "✓ права администратора" : "⚠ без прав администратора",
            Font = new Font("Segoe UI Semibold", 9f),
            ForeColor = Color.White,
            BackColor = environment.IsElevated ? Theme.Success : Theme.Warning,
            AutoSize = true,
            Padding = new Padding(10, 5, 10, 5),
            Cursor = environment.IsElevated ? Cursors.Default : Cursors.Hand,
        };
        adminLabel.Location = new Point(Width - 230, 26);
        adminLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        header.Controls.Add(title);
        header.Controls.Add(subtitle);
        header.Controls.Add(adminLabel);
        if (!environment.IsElevated)
        {
            toolTip.SetToolTip(adminLabel, "Нажмите, чтобы перезапустить программу с правами администратора (UAC). Нужно для записи в ProgramData и профили пользователей.");
            adminLabel.Click += (_, _) => restartElevated();
        }

        Controls.Add(header);

        // Нижняя панель действий
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 70, BackColor = Theme.CardBack, Padding = new Padding(16, 12, 16, 12) };
        applyButton = Ui.PrimaryButton(
            environment.IsElevated
                ? "  Применить для всех пользователей  "
                : "  🛡 Применить (нужны права администратора)  ",
            onClick: (_, _) => requestApply());
        applyButton.Font = new Font("Segoe UI Semibold", 10.5f);
        applyButton.AutoSize = true;
        applyButton.Padding = new Padding(18, 9, 18, 9);
        applyButton.Location = new Point(16, 12);
        previewButton = Ui.Button("Предпросмотр", onClick: (_, _) => apply(dryRun: true));
        previewButton.Location = new Point(330, 14);
        var settingsButton = Ui.Button("Настройки…", onClick: (_, _) => openSettings());
        settingsButton.Location = new Point(460, 14);
        var configButton = Ui.Button("Открыть config.json", onClick: (_, _) => openConfigFile());
        configButton.Location = new Point(570, 14);
        var docsButton = Ui.Button("Инструкция", onClick: (_, _) => openDocs());
        docsButton.Location = new Point(720, 14);
        var checkButton = Ui.Button("Проверить всё", onClick: (_, _) => showPreflight());
        checkButton.Location = new Point(850, 14);
        updateButton = Ui.Button("Обновление", onClick: (_, _) => showUpdate());
        updateButton.Visible = false;
        updateButton.Location = new Point(980, 14);
        updateButton.BackColor = Color.FromArgb(232, 240, 254);
        updateButton.ForeColor = Theme.InfoBlue;
        statusLabel.Location = new Point(810, 18);
        statusLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        statusLabel.Text = environment.IsElevated ? "Готово" : "Запустите от имени администратора";
        statusLabel.ForeColor = environment.IsElevated ? Theme.Success : Theme.Warning;
        bottom.Controls.Add(applyButton);
        bottom.Controls.Add(previewButton);
        bottom.Controls.Add(settingsButton);
        bottom.Controls.Add(configButton);
        bottom.Controls.Add(docsButton);
        bottom.Controls.Add(checkButton);
        bottom.Controls.Add(updateButton);
        bottom.Controls.Add(statusLabel);
        bottom.Resize += (_, _) => statusLabel.Left = bottom.Width - statusLabel.Width - 20;
        Controls.Add(bottom);

        // Основная область: список + журнал
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 6,
            BackColor = Theme.PageBack,
            FixedPanel = FixedPanel.Panel2,
        };
        Controls.Add(split);
        split.BringToFront();

        var listCard = new Panel { Dock = DockStyle.Fill, BackColor = Theme.CardBack, Padding = new Padding(1) };
        var listHeader = new Panel { Dock = DockStyle.Top, Height = 38, BackColor = Theme.CardBack, Padding = new Padding(12, 0, 12, 0) };
        countLabel.Location = new Point(12, 11);
        configPathLabel.Location = new Point(220, 12);
        configPathLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        listHeader.Controls.Add(countLabel);
        listHeader.Controls.Add(configPathLabel);
        listHeader.Resize += (_, _) => configPathLabel.Left = Math.Max(220, listHeader.Width - configPathLabel.Width - 16);
        listPanel = new BasesListPanel(config.Bases) { Dock = DockStyle.Fill };
        listPanel.Changed += (_, _) => onListChanged();
        listCard.Controls.Add(listPanel);
        listCard.Controls.Add(listHeader);
        split.Panel1.Controls.Add(listCard);

        var logCard = new Panel { Dock = DockStyle.Fill, BackColor = Theme.CardBack, Padding = new Padding(1) };
        var logHeader = new Panel { Dock = DockStyle.Top, Height = 32, BackColor = Theme.CardBack, Padding = new Padding(12, 0, 8, 0) };
        var logTitle = new Label { Text = "Журнал", Font = new Font("Segoe UI Semibold", 9.5f), AutoSize = true, Location = new Point(12, 8) };
        logBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            Font = Theme.MonoFont,
            BackColor = Color.FromArgb(250, 250, 250),
            ForeColor = Theme.TextPrimary,
            WordWrap = false,
        };
        var clearLog = Ui.Button("Очистить", onClick: (_, _) => logBox.Clear());
        clearLog.AutoSize = false;
        clearLog.Height = 24;
        clearLog.Location = new Point(100, 4);
        logHeader.Controls.Add(logTitle);
        logHeader.Controls.Add(clearLog);
        logCard.Controls.Add(logBox);
        logCard.Controls.Add(logHeader);
        split.Panel2.Controls.Add(logCard);
        split.SplitterDistance = 330;

        listPanel.Refresh(config.Bases);
        updateCounters();
        log($"Конфигурация: {store.ConfigPath}");
        log(environment.IsElevated ? "Права администратора: есть." : "ВНИМАНИЕ: нет прав администратора. Запись в %ProgramData% может быть недоступна.");
        log("Готово к работе. Добавьте базы (или «Импорт из файла») и нажмите «Применить для всех пользователей».");
        if (!string.IsNullOrWhiteSpace(version))
        {
            log("Версия программы: " + version);
        }
        try
        {
            var platforms = Discovery.OneCPlatformDiscovery.Discover(RealFileSystem.Instance, environment);
            log(platforms.Count == 0
                ? "Установленные платформы 1С не найдены в Program Files."
                : "Найдены платформы 1С: " + string.Join("; ", platforms.Select(p => p.Version)));
        }
        catch
        {
            // не критично
        }

        FormClosing += (_, e) => saveSilently();

        if (autoApply)
        {
            Shown += (_, _) => apply(dryRun: false);
        }
        else
        {
            Shown += (_, _) => checkUpdatesQuietly();
        }
    }

    private AppConfig loadConfig()
    {
        try
        {
            return store.Load();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось прочитать конфигурацию:\n{ex.Message}\n\nБудет создана новая конфигурация.",
                "Менеджер баз 1С", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            var fresh = AppConfig.CreateDefault();
            return fresh;
        }
    }

    private void onListChanged()
    {
        saveSilently();
        updateCounters();
    }

    private void updateCounters()
    {
        var enabled = config.Bases.Count(b => b.Enabled);
        countLabel.Text = $"Базы: {config.Bases.Count} (включено {enabled})";
        configPathLabel.Text = store.ConfigPath;
    }

    private void saveSilently()
    {
        try
        {
            store.Save(config);
        }
        catch (Exception ex)
        {
            log("ОШИБКА сохранения конфигурации: " + ex.Message);
        }
    }

    /// <summary>Проверяет права и при необходимости перезапускает программу с UAC, сразу применяя конфигурацию.</summary>
    private void requestApply()
    {
        if (environment.IsElevated)
        {
            apply(dryRun: false);
            return;
        }

        var answer = MessageBox.Show(this,
            "Для записи списка баз в %ProgramData% и профили пользователей нужны права администратора.\n\n" +
            "Перезапустить программу с повышением прав и сразу применить изменения?",
            "Нужны права администратора", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer == DialogResult.Yes && ElevationHelper.TryRestartElevated("--elevated"))
        {
            Close();
        }
    }

    /// <summary>Перезапуск из значка в шапке.</summary>
    private void restartElevated()
    {
        if (ElevationHelper.TryRestartElevated())
        {
            Close();
        }
    }

    private void apply(bool dryRun)
    {
        var errors = config.Validate();
        if (errors.Count > 0)
        {
            MessageBox.Show(this, "Исправьте ошибки в конфигурации:\n\n• " + string.Join("\n• ", errors),
                "Проверка конфигурации", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        saveSilently();

        // Предпроверка: конфигурация, окружение, доступность баз.
        if (!runPreflight())
        {
            statusLabel.Text = "Применение отменено: есть ошибки";
            statusLabel.ForeColor = Theme.Error;
            return;
        }

        Cursor = Cursors.WaitCursor;
        statusLabel.Text = dryRun ? "Предпросмотр…" : "Применение…";
        statusLabel.ForeColor = Theme.InfoBlue;
        Application.DoEvents();

        ApplyReport report;
        var logStart = logBox.TextLength;
        try
        {
            var service = new ConfigApplyService(RealFileSystem.Instance, environment);
            log((dryRun ? "=== ПРЕДПРОСМОТР ===" : "=== ПРИМЕНЕНИЕ ===") + $" баз: {config.Bases.Count(b => b.Enabled)}, общий файл: {config.GetCommonListPath(environment)}");
            foreach (var profile in service.DiscoverUserProfiles())
            {
                log("Профиль пользователя: " + profile);
            }

            report = service.Apply(config, dryRun);
            foreach (var change in report.Changes)
            {
                log($"{(dryRun ? "будет изменён" : "изменён")}: {change.Path} — {change.Change}");
            }

            foreach (var warning in report.Warnings)
            {
                log("ПРЕДУПРЕЖДЕНИЕ: " + warning);
            }

            foreach (var error in report.Errors)
            {
                log("ОШИБКА: " + error);
            }

            if (!dryRun && report.Success)
            {
                saveSilently();
                log($"Готово. {report.Summary}");
            }
        }
        catch (Exception ex)
        {
            report = new ApplyReport();
            report.Errors.Add(ex.Message);
            log("ИСКЛЮЧЕНИЕ: " + ex);
        }
        finally
        {
            Cursor = Cursors.Default;
        }

        statusLabel.Text = report.Errors.Count > 0 ? "Ошибка" : dryRun ? "Предпросмотр готов" : "Применено";
        statusLabel.ForeColor = report.Errors.Count > 0 ? Theme.Error : Theme.Success;
        if (statusLabel.Parent is { } statusParent)
        {
            statusLabel.Left = statusParent.Width - statusLabel.Width - 20;
        }

        var logText = logBox.Text[logStart..];
        store.Log("=== " + (dryRun ? "Предпросмотр" : "Применение") + " ===");
        foreach (var line in logText.Split('\n'))
        {
            if (line.Trim().Length > 0)
            {
                store.Log(line.Trim());
            }
        }

        using var resultForm = new ApplyResultForm(report, dryRun, logText);
        resultForm.ShowDialog(this);

        if (!dryRun && report.Errors.Count == 0)
        {
            offerRestart1C();
        }
    }

    /// <summary>
    /// Запускает предпроверку и показывает отчёт. Возвращает true, если можно применять.
    /// </summary>
    private bool runPreflight()
    {
        PreflightReport? report = null;
        var checkConnectivity = true;

        while (true)
        {
            report = runPreflightCore(checkConnectivity);
            using var form = new PreflightForm(report, checkConnectivity);
            var result = form.ShowDialog(this);

            if (result == DialogResult.Retry)
            {
                checkConnectivity = form.RerunWithConnectivity;
                continue;
            }

            return form.ContinueRequested;
        }
    }

    private PreflightReport runPreflightCore(bool checkConnectivity)
    {
        Cursor = Cursors.WaitCursor;
        statusLabel.Text = "Проверка конфигурации…";
        statusLabel.ForeColor = Theme.InfoBlue;
        Application.DoEvents();
        try
        {
            log(checkConnectivity
                ? "Предпроверка: конфигурация, окружение, доступность баз (это может занять несколько секунд)…"
                : "Предпроверка: конфигурация и окружение (без проверки доступности)…");

            var service = new PreflightService(RealFileSystem.Instance, environment);
            var report = service.RunAsync(config, new PreflightOptions { CheckConnectivity = checkConnectivity })
                .GetAwaiter().GetResult();

            foreach (var item in report.Items)
            {
                var line = $"{item.Badge} {item.Title}: {item.Message}";
                if (item.Severity == CheckSeverity.Error)
                {
                    log("ОШИБКА ПРОВЕРКИ: " + line);
                }
                else if (item.Severity == CheckSeverity.Warning)
                {
                    log("ПРЕДУПРЕЖДЕНИЕ: " + line);
                }
            }

            log("Итог проверки: " + report.Summary);
            return report;
        }
        catch (Exception ex)
        {
            var failed = new PreflightReport();
            failed.Add("Предпроверка", CheckSeverity.Error, ex.Message);
            log("ОШИБКА ПРОВЕРКИ: " + ex.Message);
            return failed;
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    /// <summary>Кнопка «Проверить всё» — проверка без применения.</summary>
    private void showPreflight()
    {
        var report = runPreflightCore(checkConnectivity: true);
        using var form = new PreflightForm(report, connectivityChecked: true);
        form.ShowDialog(this);
    }

    /// <summary>Проверка обновлений при старте (не блокирует работу).</summary>
    private async void checkUpdatesQuietly()
    {
        try
        {
            var info = await updateService.CheckAsync();
            if (info is null || IsDisposed)
            {
                return;
            }

            availableUpdate = info;
            log($"{info.Display}: {info.Url}");
            updateButton.Text = $"Обновление: {info.SemanticVersion}";
            updateButton.Visible = true;
            updateButton.ForeColor = Theme.InfoBlue;
        }
        catch
        {
            // нет сети — не мешаем работе
        }
    }

    private void showUpdate()
    {
        if (availableUpdate is null)
        {
            return;
        }

        using var form = new UpdateForm(availableUpdate, AppVersion.Display);
        form.ShowDialog(this);
    }

    private void offerRestart1C()
    {
        var answer = MessageBox.Show(this,
            "Базы подключены. Изменения подхватятся при следующем запуске 1С.\n\n" +
            "Если 1С уже запущена — её нужно перезапустить. Открыть окно запуска 1С сейчас?",
            "Готово", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes)
        {
            return;
        }

        var startPath = find1CStart();
        if (startPath is null)
        {
            MessageBox.Show(this, "Не удалось найти 1cestart.exe. Запустите 1С обычным ярлыком.",
                "Менеджер баз 1С", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(startPath) { UseShellExecute = true });
            log("Запущена программа 1С: " + startPath);
        }
        catch (Exception ex)
        {
            log("Не удалось запустить 1С: " + ex.Message);
        }
    }

    private string? find1CStart()
    {
        var candidates = new List<string> { environment.ExecutablePath1CStart };
        foreach (var root in Discovery.OneCPlatformDiscovery.GetCandidateRoots(environment))
        {
            candidates.Add(Path.Combine(root, "common", "1cestart.exe"));
        }

        candidates.Add(Path.Combine(AppContext.BaseDirectory, "1cestart.exe"));
        return candidates.FirstOrDefault(File.Exists);
    }

    private void openSettings()
    {
        using var form = new SettingsForm(config, environment);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            config = form.Result;
            saveSilently();
            updateCounters();
            log("Настройки сохранены.");
        }
    }

    private void openConfigFile()
    {
        try
        {
            if (store.IsPortable)
            {
                store.Log("Портативная конфигурация: " + store.PortablePath);
            }

            if (!File.Exists(store.ConfigPath))
            {
                saveSilently();
            }

            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{store.ConfigPath}\"") { UseShellExecute = true });
            log("Открыт файл конфигурации: " + store.ConfigPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Не удалось открыть файл: " + ex.Message, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void openDocs()
    {
        var paths = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "ИНСТРУКЦИЯ.md"),
            Path.Combine(AppContext.BaseDirectory, "docs", "GUIDE.md"),
            Path.Combine(AppContext.BaseDirectory, "docs", "GUIDE.html"),
        };
        var doc = paths.FirstOrDefault(File.Exists);
        if (doc is null)
        {
            MessageBox.Show(this,
                "Файл инструкции не найден рядом с программой.\n" +
                "Документация находится в репозитории: docs/GUIDE.md.",
                "Инструкция", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(doc) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            log("Не удалось открыть инструкцию: " + ex.Message);
        }
    }

    private void log(string message)
    {
        if (logBox.IsDisposed)
        {
            return;
        }

        logBox.AppendText($"{DateTime.Now:HH:mm:ss}  {message}{Environment.NewLine}");
    }
}
