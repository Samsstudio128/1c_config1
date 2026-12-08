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

    /// <summary>Кнопка «Отменить последнее применение»: видна только когда есть что отменять.</summary>
    private Button? rollbackButton;

    /// <summary>Отчёт последнего успешного применения — снимок для отката.</summary>
    private ApplyReport? lastApplyReport;

    /// <summary>Плитка «всё ли в порядке» под шапкой.</summary>
    private FlowLayoutPanel? healthPanel;

    // Проверки «общий список подключён» и «сколько профилей» читают диск.
    // updateHealth вызывается на каждое изменение списка (галочка, переименование),
    // а на терминальном сервере C:\Users может быть на сети — кэшируем на 5 секунд.
    private DateTime healthDiskCacheAt = DateTime.MinValue;
    private bool healthLinkedCached;
    private int healthProfilesCached;
    private const int HealthCacheSeconds = 5;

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

        // Плитка состояния: короткий ответ на вопрос «всё ли в порядке?».
        // Раньше эти сведения приходилось собирать глазами по списку и журналу.
        healthPanel = buildHealthPanel();
        Controls.Add(healthPanel);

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
        // Откат: создаём, но в панель НЕ добавляем. Невидимая кнопка в FlowLayoutPanel
        // остаётся в раскладке с размером по умолчанию и перекрывает соседей —
        // её добавляет updateRollbackButton(), когда есть что отменять.
        rollbackButton = Ui.Button("Отменить применение", onClick: (_, _) => rollbackLastApply());
        rollbackButton.ForeColor = Theme.AccentDark;
        updateCheckButton = Ui.Button("Проверить обновления", onClick: (_, _) => checkUpdatesInteractive());
        updateButton = Ui.Button("Скачать обновление", onClick: (_, _) => showUpdate());
        // В панель НЕ добавляем: невидимая кнопка в FlowLayoutPanel остаётся
        // в раскладке и может перекрывать соседей. Добавим при появлении обновления.
        updateButton.Visible = false;
        updateButton.BackColor = Theme.YellowSoft;
        updateButton.ForeColor = Theme.AccentDark;
        updateButton.FlatAppearance.BorderColor = Theme.Yellow;
        foreach (var button in new[] { previewButton, rollbackButton, settingsButton, configButton, docsButton, checkButton, updateCheckButton, updateButton })
        {
            button.Margin = new Padding(0, 0, 8, 8);
        }

        // WrapContents переносит кнопки только при ОГРАНИЧЕННОЙ ширине, поэтому ширину
        // задаёт bottom.Resize, а высоту считает AutoSize.
        // AutoSize НЕ включаем: с ним FlowLayoutPanel растягивается под все кнопки
        // в одну строку и не переносит их, из-за чего на узком окне «Применить»
        // наезжает на «Отменить». Ширину задаёт BottomBarLayout, высоту он тоже
        // пересчитывает по числу получившихся строк (второй ряд больше не обрезается).
        var actions = new FlowLayoutPanel
        {
            AutoSize = false,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0),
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

        // Ширина нижней панели меняется вместе с формой, но Resize самой панели
        // не всегда приходит при первичной раскладке (например, в тестах, где форма
        // не показывается). Пересчитываем и на Layout формы: Apply защищён флагом,
        // поэтому рекурсии нет.
        Layout += (_, _) => bottomHelper?.Apply();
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
        updateHealth();
    }

    /// <summary>
    /// Плитка состояния. Показывает то, что нельзя увидеть в списке баз одним взглядом:
    /// подключён ли общий список, сколько профилей охвачено, когда применялось в последний раз.
    /// </summary>
    private FlowLayoutPanel buildHealthPanel()
    {
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 76,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Theme.PageBack,
            Padding = new Padding(16, 8, 16, 4),
        };

        healthTiles["bases"] = makeTile("Базы", "—", "Сколько баз включено из общего числа");
        healthTiles["common"] = makeTile("Общий список", "—", "Подключён ли общий список баз в 1CEStart.cfg");
        healthTiles["profiles"] = makeTile("Профили", "—", "Сколько профилей пользователей найдено на компьютере");
        healthTiles["applied"] = makeTile("Последнее применение", "—", "Когда настройки последний раз доходили до 1С");

        foreach (var tile in healthTiles.Values)
        {
            panel.Controls.Add(tile);
        }

        panel.HandleCreated += (_, _) => updateHealth();
        panel.Resize += (_, _) => layoutTiles(panel);

        return panel;
    }

    private readonly Dictionary<string, Panel> healthTiles = new();

    private Panel makeTile(string caption, string value, string hint)
    {
        var tile = new Panel
        {
            Width = 230,
            Height = 58,
            BackColor = Theme.CardBack,
            Margin = new Padding(0, 0, 10, 0),
            Padding = new Padding(12, 6, 12, 6),
            BorderStyle = BorderStyle.FixedSingle,
        };

        var captionLabel = new Label
        {
            Text = caption,
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Location = new Point(12, 6),
        };

        var valueLabel = new Label
        {
            Name = "value",
            Text = value,
            Font = new Font("Segoe UI Semibold", 12f),
            ForeColor = Theme.TextPrimary,
            AutoSize = false,
            Height = 26,
            Location = new Point(12, 24),
            Width = 200,
            AutoEllipsis = true,
        };

        tile.Controls.Add(captionLabel);
        tile.Controls.Add(valueLabel);
        toolTip.SetToolTip(tile, hint);
        toolTip.SetToolTip(valueLabel, hint);

        // Клик по плитке «Общий список» открывает файл — частый вопрос «а он точно есть?».
        tile.Cursor = Cursors.Hand;
        tile.Click += (_, _) => onTileClick(caption);
        valueLabel.Click += (_, _) => onTileClick(caption);

        return tile;
    }

    private void onTileClick(string caption)
    {
        if (caption == "Общий список")
        {
            var path = config.GetCommonListPath(environment);
            if (File.Exists(path))
            {
                openPath(path);
            }
            else
            {
                MessageBox.Show(this,
                    "Общий список ещё не создан. Нажмите «Применить для всех пользователей».",
                    "Общий список", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        else if (caption == "Базы")
        {
            showPreflight();
        }
    }

    /// <summary>Открывает файл или папку средствами Windows; ошибки не критичны.</summary>
    private void openPath(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
            }
            else if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            else
            {
                MessageBox.Show(this, "Файл не найден:\n" + path, "Открытие",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Не удалось открыть:\n" + ex.Message, "Открытие",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void layoutTiles(FlowLayoutPanel panel)
    {
        if (panel.Controls.Count == 0)
        {
            return;
        }

        var available = panel.ClientSize.Width - panel.Padding.Horizontal - 2;
        var gap = 10;
        var count = panel.Controls.Count;
        var width = Math.Max(150, (available - gap * (count - 1)) / count);

        foreach (Control tile in panel.Controls)
        {
            tile.Width = width;
            foreach (Control child in tile.Controls)
            {
                if (child.Name == "value")
                {
                    child.Width = width - 28;
                }
            }
        }
    }

    /// <summary>Забыть кэш проверок: после применения или отката состояние диска изменилось.</summary>
    private void invalidateHealthCache() => healthDiskCacheAt = DateTime.MinValue;

    private void updateHealth()
    {
        if (healthTiles.Count == 0)
        {
            return;
        }

        var enabled = config.Bases.Count(b => b.Enabled);
        var total = config.Bases.Count;

        setTile("bases",
            total == 0 ? "пусто" : $"{enabled} из {total}",
            enabled == 0 ? Theme.Error : (enabled < total ? Theme.Warning : Theme.Success));

        // Общий список: файл есть и прописан в общем 1CEStart.cfg.
        var commonPath = config.GetCommonListPath(environment);
        var cfgPath = PathUtil.Combine(environment.ProgramData1CStartDirectory, "1CEStart.cfg");
        var hasCommonFile = File.Exists(commonPath);

        var cacheFresh = (DateTime.UtcNow - healthDiskCacheAt).TotalSeconds < HealthCacheSeconds;
        if (!cacheFresh)
        {
            var linkedNow = false;
            if (File.Exists(cfgPath))
            {
                try
                {
                    var cfg = OneCStartConfigFile.Load(RealFileSystem.Instance, cfgPath);
                    linkedNow = cfg.GetValues(OneCStartConfigFile.CommonInfoBasesKey)
                        .Any(v => PathUtil.AreEqual(v.Trim(), commonPath));
                }
                catch
                {
                    linkedNow = false;
                }
            }

            healthLinkedCached = linkedNow;

            try
            {
                healthProfilesCached = new ConfigApplyService(RealFileSystem.Instance, environment)
                    .DiscoverUserProfiles().Count;
            }
            catch
            {
                healthProfilesCached = 0;
            }

            healthDiskCacheAt = DateTime.UtcNow;
        }

        var linked = healthLinkedCached;

        if (!config.ManageCommonFile)
        {
            setTile("common", "выключен", Theme.TextSecondary, "Управление общим списком отключено в настройках");
        }
        else if (!hasCommonFile)
        {
            setTile("common", "не создан", Theme.Warning, "Общий список появится после первого применения");
        }
        else if (!linked)
        {
            setTile("common", "не подключён", Theme.Warning, "Файл есть, но не прописан в 1CEStart.cfg — нажмите «Применить»");
        }
        else
        {
            setTile("common", "подключён", Theme.Success);
        }

        var profiles = healthProfilesCached;

        // Сколько профилей реально получают базы: через общий список — все.
        if (config.ManageCommonFile && linked)
        {
            setTile("profiles", $"{profiles} (общий)", Theme.Success);
        }
        else
        {
            setTile("profiles", profiles.ToString(), profiles == 0 ? Theme.Warning : Theme.TextPrimary,
                profiles == 0 ? "Профили не найдены — базы получат только те, у кого есть личные настройки" : null);
        }

        var applied = config.LastAppliedUtc;
        if (string.IsNullOrWhiteSpace(applied)
            || !DateTime.TryParse(applied, null, System.Globalization.DateTimeStyles.RoundtripKind, out var when))
        {
            setTile("applied", "не применялось", Theme.Warning, "Нажмите «Применить для всех пользователей»");
        }
        else
        {
            var age = DateTime.UtcNow - when.ToUniversalTime();
            var text = age.TotalMinutes < 2 ? "только что"
                : age.TotalHours < 1 ? $"{(int)age.TotalMinutes} мин назад"
                : age.TotalDays < 1 ? $"{(int)age.TotalHours} ч назад"
                : $"{(int)age.TotalDays} дн назад";
            setTile("applied", text, age.TotalDays <= 30 ? Theme.Success : Theme.Warning,
                "Локальное время: " + when.ToLocalTime().ToString("dd.MM.yyyy HH:mm"));
        }
    }

    private void setTile(string key, string value, Color color, string? hint = null)
    {
        if (!healthTiles.TryGetValue(key, out var tile))
        {
            return;
        }

        var label = tile.Controls.Find("value", searchAllChildren: false).FirstOrDefault();
        if (label is not null)
        {
            label.Text = value;
            label.ForeColor = color;
            if (hint is not null)
            {
                toolTip.SetToolTip(tile, hint);
                toolTip.SetToolTip(label, hint);
            }
        }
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
                invalidateHealthCache();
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

        // Новое применение делает прежний снимок отката неактуальным: он вернул бы
        // файлы к состоянию ещё более раннего запуска, чем ожидает пользователь.
        if (!dryRun && report.Success && report.Changes.Count > 0)
        {
            lastApplyReport = null;
            updateRollbackButton();
        }

        // Откат прямо из окна результата: администратор видит дифф и может
        // передумать, не разыскивая .bak вручную.
        var lastReport = report;
        using var resultForm = new ApplyResultForm(report, dryRun, logText, stored => rollbackReport(stored));
        resultForm.ShowDialog(this);

        if (!dryRun && report.Errors.Count == 0 && report.Changes.Count > 0)
        {
            // Сохраняем отчёт последнего применения для кнопки в главном окне:
            // окно результата можно закрыть, а передумать — позже.
            lastApplyReport = lastReport;
            updateRollbackButton();
        }

        if (!dryRun && report.Errors.Count == 0)
        {
            offerRestart1C();
        }
    }

    /// <summary>
    /// Возвращает файлы 1С к состоянию до применения. Используется и кнопкой
    /// в окне результата, и кнопкой на главном экране.
    /// </summary>
    private RollbackReport rollbackReport(ApplyReport report)
    {
        var service = new RollbackService(RealFileSystem.Instance, path =>
        {
            log("ОТКАТ: восстанавливаю " + path);
        });

        var result = service.Rollback(report);
        foreach (var line in result.Restored)
        {
            log("возвращён: " + line);
        }

        foreach (var line in result.Removed)
        {
            log("удалён созданный файл: " + line);
        }

        foreach (var line in result.Skipped)
        {
            log("пропущен: " + line);
        }

        foreach (var line in result.Errors)
        {
            log("ОШИБКА ОТКАТА: " + line);
        }

        store.Log("=== Откат применения: " + result.Summary + " ===");
        statusLabel.Text = result.Success ? "Изменения отменены" : "Откат выполнен частично";
        statusLabel.ForeColor = result.Success ? Theme.Success : Theme.Error;

        if (result.Success)
        {
            lastApplyReport = null;
            updateRollbackButton();

            // Применение отменено — значит настройки на компьютере НЕ актуальны.
            // Без сброса плитка показывала бы «применено 5 минут назад» и вводила
            // в заблуждение.
            config.LastAppliedUtc = null;
            saveSilently();
            invalidateHealthCache();
        }

        // Плитка показывает состояние диска: после отката общий список мог исчезнуть
        // или отвязаться от 1CEStart.cfg — без пересчёта она врала бы.
        updateHealth();

        return result;
    }

    /// <summary>Кнопка отката на главном экране видна только когда есть что отменять.</summary>
    private void updateRollbackButton()
    {
        if (rollbackButton is null || actionsPanel is null)
        {
            return;
        }

        var shouldShow = lastApplyReport is not null;
        var isShown = actionsPanel.Controls.Contains(rollbackButton);

        if (shouldShow && !isShown)
        {
            // Встаёт сразу после «Предпросмотра» — рядом с основным действием.
            var index = actionsPanel.Controls.IndexOf(previewButton);
            actionsPanel.Controls.Add(rollbackButton);
            if (index >= 0)
            {
                actionsPanel.Controls.SetChildIndex(rollbackButton, index + 1);
            }
        }
        else if (!shouldShow && isShown)
        {
            actionsPanel.Controls.Remove(rollbackButton);
        }

        bottomHelper?.Apply();
    }

    /// <summary>Откат по кнопке из главного окна: с подтверждением.</summary>
    private void rollbackLastApply()
    {
        var report = lastApplyReport;
        if (report is null)
        {
            return;
        }

        var restorable = RollbackService.RollbackableCount(report);
        var whole = restorable == report.Changes.Count;
        var answer = MessageBox.Show(this,
            "Вернуть файлы 1С в состояние ДО последнего применения?\n\n"
            + $"Затронуто файлов: {report.Changes.Count}.\n"
            + (whole
                ? string.Empty
                : $"Из них вернуть можно {restorable}: у остальных нет снимка состояния «до» "
                  + "(применение выполнено старой версией программы).\n")
            + "Если после этого менялись настройки, примените их заново.",
            "Отменить последнее применение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (answer == DialogResult.Yes)
        {
            rollbackReport(report);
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
