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
    private readonly SplitContainer split;
    private readonly FlowLayoutPanel actionsPanel;
    private readonly Label configPathLabel = new() { AutoSize = true, Font = new Font("Consolas", 8.5f), ForeColor = Theme.TextSecondary };
    private readonly Label countLabel = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 9.5f), ForeColor = Theme.TextPrimary };
    private readonly Label statusLabel = new() { AutoSize = false, Font = new Font("Segoe UI Semibold", 9.5f) };
    private readonly Button applyButton;
    private readonly Button previewButton;
    private readonly ToolTip toolTip = new();
    private readonly TextBox logBox;
    private readonly UpdateService updateService = new();
    private readonly Button updateButton;
    private readonly Button updateCheckButton;
    private UpdateInfo? availableUpdate;
    private BottomBarLayout? bottomHelper;

    public MainForm(ConfigStore store, IEnvironmentInfo environment, string version = "", bool autoApply = false)
    {
        this.store = store;
        this.environment = environment;
        config = loadConfig();

        // Размерности ниже заданы для 96 DPI (100 %), дальше WinForms масштабирует сам.
        UiLayout.Prepare(this);

        Text = "Менеджер баз 1С — подключение баз всем пользователям"
               + (string.IsNullOrWhiteSpace(version) ? string.Empty : $"  (v{version})");
        Icon = AppIcon.Value;
        StartPosition = FormStartPosition.CenterScreen;
        // 1024×660 при масштабе 125–150 % превращались в 1280–1536 px и не влезали
        // на ноутбуки: окно обрезалось снизу. Минимум скромнее — раскладки перенесутся.
        MinimumSize = new Size(860, 560);
        Size = new Size(1180, 740);
        Font = Theme.BaseFont;
        BackColor = Theme.PageBack;

        // Шапка
        var header = new Panel { Dock = DockStyle.Top, Height = 84, BackColor = Theme.AccentDark };
        var title = new Label
        {
            Text = "Менеджер баз 1С",
            Font = new Font("Segoe UI Semibold", 18f),
            ForeColor = Theme.TextOnDark,
            AutoSize = true,
            Location = new Point(22, 14),
        };
        var subtitle = new Label
        {
            Text = "Подключение информационных баз всем пользователям компьютера или терминального сервера",
            Font = new Font("Segoe UI", 9.75f),
            ForeColor = Theme.SubtitleOnDark,
            // AutoSize несовместим с растягиванием по якорю: ширину задаём в Resize.
            AutoSize = false,
            Height = 24,
            Location = new Point(24, 52),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            AutoEllipsis = true,
        };
        var adminLabel = new Label
        {
            Text = environment.IsElevated ? "✓ права администратора" : "⚠ без прав администратора",
            Font = new Font("Segoe UI Semibold", 9f),
            ForeColor = Theme.TextOnDark,
            BackColor = environment.IsElevated ? Theme.Success : Theme.Warning,
            AutoSize = true,
            Padding = new Padding(10, 5, 10, 5),
            Cursor = environment.IsElevated ? Cursors.Default : Cursors.Hand,
        };
        adminLabel.Location = new Point(Width - 230, 26);
        adminLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        // Жёлтая полоса по верхнему краю шапки — фирменный акцент 1С.
        Ui.AccentStripe(header);
        header.Controls.Add(title);
        header.Controls.Add(subtitle);
        header.Controls.Add(adminLabel);
        // Плашка прав прижата к правому краю и не уезжает под подзаголовок;
        // подзаголовок занимает всё место левее неё.
        header.Resize += (_, _) =>
        {
            adminLabel.Left = Math.Max(title.Right + 16, header.ClientSize.Width - adminLabel.Width - 20);
            subtitle.Width = Math.Max(180, adminLabel.Left - subtitle.Left - 16);
        };
        if (!environment.IsElevated)
        {
            toolTip.SetToolTip(adminLabel, "Нажмите, чтобы перезапустить программу с правами администратора (UAC). Нужно для записи в ProgramData и профили пользователей.");
            adminLabel.Click += (_, _) => restartElevated();
        }

        Controls.Add(header);

        // Нижняя панель действий.
        // Раньше кнопки стояли на фиксированных X-координатах (330, 460, 570, …).
        // Шрифты в пунктах растут вместе с масштабом Windows (125–150 %), а координаты — нет,
        // поэтому кнопки наезжали друг на друга, а подпись статуса уходила под них.
        // Теперь кнопки в FlowLayoutPanel (переносятся на новую строку при нехватке ширины),
        // а статус — отдельной строкой снизу: он не отнимает ширину у кнопок и не наезжает.
        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = false,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Theme.CardBack,
            Padding = new Padding(16, 10, 16, 8),
            Margin = new Padding(0),
            Height = 88,
        };

        applyButton = Ui.PrimaryButton(
            environment.IsElevated
                ? "  Применить для всех пользователей  "
                : "  🛡 Применить (нужны права администратора)  ",
            onClick: (_, _) => requestApply());
        applyButton.Font = new Font("Segoe UI Semibold", 10.5f);
        applyButton.AutoSize = true;
        applyButton.Padding = new Padding(18, 9, 18, 9);
        applyButton.Margin = new Padding(0, 0, 8, 8);

        previewButton = Ui.Button("Предпросмотр", onClick: (_, _) => apply(dryRun: true));
        var settingsButton = Ui.Button("Настройки…", onClick: (_, _) => openSettings());
        var configButton = Ui.Button("Открыть config.json", onClick: (_, _) => openConfigFile());
        var docsButton = Ui.Button("Инструкция", onClick: (_, _) => openDocs());
        var checkButton = Ui.Button("Проверить всё", onClick: (_, _) => showPreflight());
        // Постоянная кнопка проверки обновлений. Раньше кнопка появлялась ТОЛЬКО когда
        // обновление уже найдено, поэтому при последней версии пользователь её не видел
        // и не мог проверить вручную.
        updateCheckButton = Ui.Button("Проверить обновления", onClick: (_, _) => checkUpdatesInteractive());
        updateButton = Ui.Button("Скачать обновление", onClick: (_, _) => showUpdate());
        // В панель НЕ добавляем: невидимая кнопка в FlowLayoutPanel остаётся
        // в раскладке и может перекрывать соседей. Добавим при появлении обновления.
        updateButton.Visible = false;
        updateButton.BackColor = Theme.YellowSoft;
        updateButton.ForeColor = Theme.AccentDark;
        updateButton.FlatAppearance.BorderColor = Theme.Yellow;
        foreach (var button in new[] { previewButton, settingsButton, configButton, docsButton, checkButton, updateCheckButton, updateButton })
        {
            button.Margin = new Padding(0, 0, 8, 8);
        }

        // WrapContents переносит кнопки только при ОГРАНИЧЕННОЙ ширине, поэтому ширину
        // задаёт bottom.Resize, а высоту считает AutoSize.
        var actions = new FlowLayoutPanel
        {
            AutoSize = false,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0),
            Height = 44,
        };
        actionsPanel = actions;
        actions.Width = 1100;
        actions.Controls.Add(applyButton);
        actions.Controls.Add(previewButton);
        actions.Controls.Add(settingsButton);
        actions.Controls.Add(configButton);
        actions.Controls.Add(docsButton);
        actions.Controls.Add(checkButton);
        actions.Controls.Add(updateCheckButton);

        statusLabel.Height = 22;
        statusLabel.Margin = new Padding(2, 0, 0, 0);
        statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        statusLabel.AutoSize = false;
        statusLabel.Text = environment.IsElevated ? "Готово" : "⚠ Запустите программу от имени администратора";
        statusLabel.ForeColor = environment.IsElevated ? Theme.Success : Theme.Warning;

        bottom.Controls.Add(actions);
        bottom.Controls.Add(statusLabel);

        bottomHelper = new BottomBarLayout(bottom, actions, statusLabel);
        bottom.Resize += (_, _) => bottomHelper?.Apply();
        // Первая раскладка — после того как форма получила настоящую ширину.
        Shown += (_, _) => bottomHelper?.Apply();
        Controls.Add(bottom);

        // Основная область: список + журнал
        split = new SplitContainer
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
        var listHeader = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 38,
            ColumnCount = 2,
            BackColor = Theme.CardBack,
            Padding = new Padding(12, 0, 12, 0),
        };
        listHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        listHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        countLabel.AutoSize = false;
        countLabel.Height = 30;
        countLabel.Margin = new Padding(0, 6, 16, 0);
        countLabel.TextAlign = ContentAlignment.MiddleLeft;
        // Путь к config.json не должен наезжать на счётчик баз: он занимает остаток
        // строки и обрезается многоточием.
        configPathLabel.AutoSize = false;
        configPathLabel.Height = 30;
        configPathLabel.Margin = new Padding(0, 6, 0, 0);
        configPathLabel.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        configPathLabel.TextAlign = ContentAlignment.MiddleRight;
        configPathLabel.AutoEllipsis = true;
        listHeader.Controls.Add(countLabel, 0, 0);
        listHeader.Controls.Add(configPathLabel, 1, 0);
        listPanel = new BasesListPanel(config.Bases, environment) { Dock = DockStyle.Fill };
        listPanel.Changed += (_, _) => onListChanged();
        listCard.Controls.Add(listPanel);
        listCard.Controls.Add(listHeader);
        split.Panel1.Controls.Add(listCard);

        var logCard = new Panel { Dock = DockStyle.Fill, BackColor = Theme.CardBack, Padding = new Padding(1) };
        var logHeader = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 34,
            ColumnCount = 2,
            BackColor = Theme.CardBack,
            Padding = new Padding(12, 0, 8, 0),
        };
        logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var logTitle = new Label
        {
            Text = "Журнал",
            Font = new Font("Segoe UI Semibold", 9.5f),
            AutoSize = false,
            Height = 26,
            Margin = new Padding(0, 4, 8, 0),
            TextAlign = ContentAlignment.MiddleLeft,
        };
        logBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            Font = Theme.MonoFont,
            BackColor = Theme.PageBack,
            ForeColor = Theme.TextPrimary,
            WordWrap = false,
        };
        // «Очистить» прижимается к правому краю: раньше фиксированные X=100 и ширина
        // заголовка в пунктах «наезжали» друг на друга при масштабе 125–150 %.
        var clearLog = Ui.Button("Очистить", onClick: (_, _) => logBox.Clear());
        clearLog.AutoSize = false;
        clearLog.Width = 110;
        clearLog.Height = 26;
        clearLog.Margin = new Padding(0, 4, 0, 0);
        clearLog.Anchor = AnchorStyles.Right;
        logHeader.Controls.Add(logTitle, 0, 0);
        logHeader.Controls.Add(clearLog, 1, 0);
        logCard.Controls.Add(logBox);
        logCard.Controls.Add(logHeader);
        split.Panel2.Controls.Add(logCard);
        split.SplitterDistance = 330;
        split.Resize += (_, _) => UiLayout.ClampSplitter(split);
        // Окно могло быть уменьшено под экран: держим разделитель в допустимых пределах.
        Shown += (_, _) => UiLayout.ClampSplitter(split);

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
        else if (config.CheckForUpdates)
        {
            // Проверку можно выключить в настройках: в закрытых сетях загрузка из интернета запрещена.
            Shown += (_, _) => checkUpdatesQuietly();
        }
    }

    /// <summary>
    /// Читает конфигурацию. При ошибке файл НЕ затирается: сохранение пустого
    /// конфига уничтожило бы список баз пользователя без возможности отката.
    /// Битый файл переименовывается в config.json.broken-&lt;время&gt;, чтобы его можно
    /// было починить руками, и пользователь получает об этом явное сообщение.
    /// </summary>
    private AppConfig loadConfig()
    {
        try
        {
            return store.Load();
        }
        catch (Exception ex)
        {
            log("ОШИБКА чтения конфигурации: " + ex.Message);

            var savedAs = preserveBrokenConfig();

            MessageBox.Show(
                "Не удалось прочитать конфигурацию — файл повреждён или недоступен.\n\n"
                + ex.Message
                + (savedAs is null
                    ? "\n\nФайл оставлен на месте без изменений."
                    : "\n\nКопия исходного файла сохранена:\n" + savedAs)
                + "\n\nПрограмма запустится с пустым списком баз. "
                + "Если базы уже подключены — закройте программу, исправьте файл конфигурации "
                + "и запустите снова.",
                "Менеджер баз 1С", MessageBoxButtons.OK, MessageBoxIcon.Warning);

            return AppConfig.CreateDefault();
        }
    }

    /// <summary>Копирует нечитаемый config.json рядом, чтобы данные не пропали. Возвращает путь копии.</summary>
    private string? preserveBrokenConfig()
    {
        try
        {
            var path = store.ConfigPath;
            if (!File.Exists(path))
            {
                return null;
            }

            var copy = $"{path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(path, copy, overwrite: false);
            return copy;
        }
        catch (Exception ex)
        {
            log("Не удалось сохранить копию повреждённой конфигурации: " + ex.Message);
            return null;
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

        // Пустой список при уже подключённом общем файле стирает базы у ВСЕХ
        // пользователей. Спрашиваем явно и только тогда разрешаем.
        var allowEmpty = false;
        if (config.ManageCommonFile && config.Bases.Count == 0 && File.Exists(config.GetCommonListPath(environment)))
        {
            var answer = MessageBox.Show(this,
                "Список баз пуст, а общий список уже подключён пользователям.\n\n"
                + "Применение УДАЛИТ базы из общего списка и отключит его — "
                + "у всех пользователей этого компьютера базы исчезнут из 1С.\n\n"
                + "Действительно очистить список для всех?",
                "Очистка списка баз для всех", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (answer != DialogResult.Yes)
            {
                statusLabel.Text = "Применение отменено: пустой список";
                statusLabel.ForeColor = Theme.TextSecondary;
                log("Применение отменено: список баз пуст, очистка не подтверждена.");
                return;
            }

            allowEmpty = true;
        }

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
            var service = new ConfigApplyService(RealFileSystem.Instance, environment)
            {
                AllowEmptyList = allowEmpty,
            };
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

            showUpdateAvailable(info);
            log($"{info.Display}: {info.Url}");
        }
        catch
        {
            // нет сети — не мешаем работе
        }
    }

    /// <summary>
    /// Ручная проверка обновлений. В отличие от тихой проверки при старте, здесь
    /// пользователь всегда видит результат: есть обновление, версия последняя или
    /// проверить не удалось.
    /// </summary>
    private async void checkUpdatesInteractive()
    {
        if (!updateCheckButton.Enabled)
        {
            return;
        }

        updateCheckButton.Enabled = false;
        var previousText = updateCheckButton.Text;
        updateCheckButton.Text = "Проверка…";

        try
        {
            var result = await updateService.CheckDetailedAsync();

            if (IsDisposed)
            {
                return;
            }

            var info = result.Info;
            if (info is not null)
            {
                showUpdateAvailable(info);
                log($"{info.Display}: {info.Url}");

                if (MessageBox.Show(this,
                        $"Доступна версия {info.SemanticVersion} (у вас {AppVersion.Display}).\n\n" +
                        "Скачать и установить сейчас?",
                        "Обновление", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    showUpdate();
                }

                return;
            }

            // Info == null означает и «версия последняя», и «проверить не удалось»:
            // Succeeded различает эти случаи, чтобы не врать пользователю.
            if (result.Succeeded)
            {
                MessageBox.Show(this,
                    $"Установлена последняя версия ({AppVersion.Display}).",
                    "Обновление", MessageBoxButtons.OK, MessageBoxIcon.Information);
                log("Проверка обновлений: установлена последняя версия " + AppVersion.Display);
            }
            else
            {
                MessageBox.Show(this,
                    "Не удалось проверить обновления: нет связи с GitHub.\n\n" +
                    "Программа работает как обычно — обновление можно скачать вручную " +
                    "со страницы релизов.",
                    "Обновление", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                log("Проверка обновлений: нет связи с GitHub");
            }
        }
        catch (Exception ex)
        {
            log("Проверка обновлений не удалась: " + ex.Message);
            if (!IsDisposed)
            {
                MessageBox.Show(this,
                    "Не удалось проверить обновления:\n" + ex.Message,
                    "Обновление", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            if (!IsDisposed)
            {
                updateCheckButton.Text = previousText;
                updateCheckButton.Enabled = true;
            }
        }
    }

    /// <summary>Показывает кнопку скачивания и запоминает найденное обновление.</summary>
    private void showUpdateAvailable(UpdateInfo info)
    {
        availableUpdate = info;
        updateButton.Text = $"Скачать {info.SemanticVersion}";

        // Кнопка живёт в панели постоянно, но показываем её только при наличии обновления:
        // невидимая кнопка в FlowLayoutPanel всё равно занимает место в раскладке.
        updateButton.Visible = true;
        if (!actionsPanel.Controls.Contains(updateButton))
        {
            actionsPanel.Controls.Add(updateButton);
        }

        bottomHelper?.Apply();
    }

    private void showUpdate()
    {
        if (availableUpdate is null)
        {
            return;
        }

        using var form = new UpdateForm(availableUpdate, AppVersion.Display);
        var result = form.ShowDialog(this);

        if (result == DialogResult.OK)
        {
            // Скачан новый файл и запущен служебный режим замены: закрываемся, чтобы
            // освободить exe. Дальше программа стартует уже новой версией сама.
            Close();
        }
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

    /// <summary>
    /// Показывает инструкцию ВНУТРИ программы. Раньше искался файл ИНСТРУКЦИЯ.md рядом
    /// с EXE и открывался браузером: при скачивании одного exe файла нет, и кнопка
    /// показывала «файл не найден». Теперь текст встроен в сборку.
    /// </summary>
    private void openDocs()
    {
        var text = EmbeddedDocs.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            // Ресурс недоступен (урезанная сборка): остаётся найти файл рядом.
            var paths = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "ИНСТРУКЦИЯ.md"),
                Path.Combine(AppContext.BaseDirectory, "INSTRUCTION.md"),
                Path.Combine(AppContext.BaseDirectory, "docs", "GUIDE.md"),
            };

            var doc = paths.FirstOrDefault(File.Exists);
            if (doc is not null)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(doc) { UseShellExecute = true });
                    return;
                }
                catch (Exception ex)
                {
                    log("Не удалось открыть инструкцию: " + ex.Message);
                }
            }

            MessageBox.Show(this,
                "Текст инструкции в этой сборке недоступен.\n" +
                "Документация находится в репозитории: docs/GUIDE.md.",
                "Инструкция", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var form = new DocsForm(text);
        form.ShowDialog(this);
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
