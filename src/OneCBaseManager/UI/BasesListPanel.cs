using System.Drawing;
using System.Windows.Forms;
using OneCBaseManager.Models;

namespace OneCBaseManager.UI;

/// <summary>Список баз с кнопками управления. Возвращает изменения через событие.</summary>
internal sealed class BasesListPanel : Panel
{
    private readonly ListView list = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        GridLines = false,
        BorderStyle = BorderStyle.None,
        Font = Theme.BaseFont,
        HideSelection = false,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
        ShowItemToolTips = true,
    };

    private readonly Label emptyLabel = new()
    {
        Text = "Баз пока нет.\r\nНажмите «Добавить базу», чтобы указать название, сервер и имя базы на сервере\r\nили путь к каталогу файловой базы.",
        AutoSize = false,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleCenter,
        Font = new Font("Segoe UI", 10f),
        ForeColor = Theme.TextSecondary,
        BackColor = Theme.CardBack,
        Visible = false,
    };

    private readonly List<InfoBaseEntry> bases;
    private readonly Services.IEnvironmentInfo? environment;

    public event EventHandler? Changed;

    public BasesListPanel(List<InfoBaseEntry> bases, Services.IEnvironmentInfo? environment = null)
    {
        this.bases = bases;
        this.environment = environment;
        BackColor = Theme.CardBack;
        Padding = new Padding(0);

        list.Columns.Add("✓", 34, HorizontalAlignment.Center);
        list.Columns.Add("Название", 230);
        list.Columns.Add("Тип", 110);
        list.Columns.Add("Сервер / путь к базе", 380);
        list.Columns.Add("Имя на сервере", 150);
        list.Columns.Add("Кому", 190);
        list.Columns.Add("Комментарий", 200);
        // Фиксированные ширины в сумме дают >1000 px и на узком окне не помещаются.
        // Пересчитываем доли при изменении размера списка.
        // Control.Shown есть только у Form, поэтому ловим создание handle (реальный размер
        // уже известен) и последующие изменения размера.
        list.HandleCreated += (_, _) =>
        {
            fitColumns();
            // Фирменные цвета списка. Выделение берётся из системного Accent —
            // единственное, что меняется без владельческой отрисовки; фон строк
            // задаётся через Item.BackColor (жёлтая «зебра» в Refresh).
            list.BackColor = Theme.CardBack;
            list.ForeColor = Theme.TextPrimary;
        };
        list.Resize += (_, _) => fitColumns();
        list.DoubleClick += (_, _) => edit();
        list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete)
            {
                remove();
            }
            else if (e.KeyCode == Keys.Enter)
            {
                edit();
            }
        };

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(12, 10, 12, 10),
            BackColor = Theme.CardBack,
            WrapContents = false,
        };
        toolbar.Controls.Add(Ui.PrimaryButton("+ Добавить базу", (_, _) => add()));
        toolbar.Controls.Add(Ui.Button("Импорт из файла (*.v8i)…", onClick: (_, _) => importFromFile()));
        toolbar.Controls.Add(Ui.Button("Изменить", onClick: (_, _) => edit()));
        toolbar.Controls.Add(Ui.Button("Удалить", onClick: (_, _) => remove()));
        toolbar.Controls.Add(Ui.Button("Вверх", onClick: (_, _) => move(-1)));
        toolbar.Controls.Add(Ui.Button("Вниз", onClick: (_, _) => move(1)));
        toolbar.Controls.Add(Ui.Button("Проверить доступность", onClick: (_, _) => checkSelected()));
        toolbar.Controls.Add(Ui.Button("Кому подключать…", onClick: (_, _) => bulkAudience()));

        // AutoSize по высоте: при масштабе 150 % текст подсказки занимает 2 строки,
        // и фиксированные 34 px обрезали вторую.
        var hint = new Label
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            Text = "Двойной щелчок по строке — редактировать. Delete — удалить. Выделите несколько строк (Ctrl) и нажмите «Кому подключать…», чтобы назначить аудиторию сразу всем.",
            Font = new Font("Segoe UI", 8.75f),
            ForeColor = Theme.TextSecondary,
            Padding = new Padding(12, 4, 12, 6),
            BackColor = Theme.CardBack,
        };

        Controls.Add(list);
        Controls.Add(emptyLabel);
        Controls.Add(toolbar);
        Controls.Add(hint);

        Refresh(bases);
    }

    public void Refresh(IReadOnlyList<InfoBaseEntry> source)
    {
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var entry in source)
        {
            var item = new ListViewItem(entry.Enabled ? "✓" : "")
            {
                Tag = entry,
                ToolTipText = entry.TargetDisplay,
            };
            item.SubItems.Add(entry.Name);
            item.SubItems.Add(entry.ModeDisplay);
            item.SubItems.Add(entry.Mode == ConnectionMode.File ? entry.FilePath : entry.Server);
            item.SubItems.Add(entry.Mode == ConnectionMode.Server ? entry.ServerBaseName : "—");
            item.SubItems.Add(audienceText(entry));
            item.SubItems.Add(entry.Comment ?? string.Empty);

            if (!entry.Enabled)
            {
                item.ForeColor = Theme.TextSecondary;
            }

            // Мягкая жёлтая «зебра»: строки легче читать, цвет — фирменный 1С.
            item.UseItemStyleForSubItems = true;
            if (list.Items.Count % 2 == 1)
            {
                item.BackColor = Theme.YellowSoft;
            }

            list.Items.Add(item);
        }

        list.EndUpdate();
        emptyLabel.Visible = list.Items.Count == 0;
        emptyLabel.BringToFront();
    }

    /// <summary>Короткое описание аудитории для колонки «Кому».</summary>
    private static string audienceText(InfoBaseEntry entry) => entry.Audience switch
    {
        BaseAudience.AllUsers => "Все (включая новых)",
        BaseAudience.NewUsersOnly => "Только новые",
        _ => entry.Users.Count == 0 ? "Никому (не выбрано)" : entry.Users.Count <= 2
            ? string.Join(", ", entry.Users)
            : $"{string.Join(", ", entry.Users.Take(2))} +{entry.Users.Count - 2}",
    };

    private void fitColumns() =>
        UiLayout.FitColumns(list, 0.04, 0.19, 0.09, 0.27, 0.11, 0.16, 0.14);

    private void add()
    {
        using var form = new BaseEditForm(null, environment);
        if (form.ShowDialog(FindForm()) == DialogResult.OK && form.Result is not null)
        {
            bases.Add(form.Result);
            refreshAndNotify();
        }
    }

    /// <summary>Импорт баз из готового списка *.v8i: личного ibases.v8i или общего списка.</summary>
    private void importFromFile()
    {
        using var form = new ImportBasesForm(bases);
        if (form.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var imported = form.SelectedEntries;
        if (imported.Count == 0)
        {
            return;
        }

        bases.AddRange(imported.Select(e => e.Clone()));
        refreshAndNotify();
        MessageBox.Show(FindForm(),
            $"Импортировано баз: {imported.Count}. Проверьте пути и серверы, затем нажмите «Применить для всех пользователей».",
            "Импорт завершён", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void edit()
    {
        if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Tag is not InfoBaseEntry entry)
        {
            info("Выберите базу в списке.");
            return;
        }

        using var form = new BaseEditForm(entry, environment);
        if (form.ShowDialog(FindForm()) == DialogResult.OK && form.Result is not null)
        {
            var index = bases.IndexOf(entry);
            if (index >= 0)
            {
                bases[index] = form.Result;
            }

            refreshAndNotify();
        }
    }

    private void remove()
    {
        if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Tag is not InfoBaseEntry entry)
        {
            return;
        }

        if (MessageBox.Show(FindForm(), $"Удалить базу «{entry.Name}» из списка?", "Удаление",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        bases.Remove(entry);
        refreshAndNotify();
    }

    /// <summary>
    /// Массовое назначение аудитории: выделенные строки, а если ничего не выделено —
    /// диалог предложит выбрать базы самому. Так кнопка полезна в обоих случаях.
    /// </summary>
    private void bulkAudience()
    {
        if (bases.Count == 0)
        {
            MessageBox.Show(FindForm(), "Список баз пуст — назначать нечего.", "Кому подключать",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var selected = list.SelectedItems.Cast<ListViewItem>()
            .Select(item => item.Tag as InfoBaseEntry)
            .Where(entry => entry is not null)
            .Select(entry => entry!)
            .ToList();

        var targets = selected.Count > 0 ? selected : bases;

        using var form = new BulkAudienceForm(targets, environment);
        if (form.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        refreshAndNotify();
        MessageBox.Show(FindForm(),
            $"Аудитория изменена у баз: {form.ChangedCount}.\n"
            + "Нажмите «Применить для всех пользователей», чтобы изменения дошли до 1С.",
            "Кому подключать", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void move(int delta)
    {
        if (list.SelectedItems.Count == 0 || list.SelectedItems[0].Tag is not InfoBaseEntry entry)
        {
            return;
        }

        var index = bases.IndexOf(entry);
        var target = index + delta;
        // Проверка диапазона ДО swap: при index < 0 обращение bases[index] бросило бы исключение.
        if (index < 0 || target < 0 || target >= bases.Count || target >= list.Items.Count)
        {
            return;
        }

        (bases[index], bases[target]) = (bases[target], bases[index]);
        refreshAndNotify();
        list.Items[target].Selected = true;
        list.Items[target].Focused = true;
    }

    private async void checkSelected()
    {
        var entries = list.SelectedItems.Count > 0
            ? list.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<InfoBaseEntry>().ToList()
            : bases.ToList();

        if (entries.Count == 0)
        {
            info("Список баз пуст.");
            return;
        }

        var lines = new List<string>();
        Cursor = Cursors.WaitCursor;
        try
        {
            var tasks = entries.Select(e => Services.ConnectionTester.CheckAsync(e)).ToList();
            var results = await Task.WhenAll(tasks);
            foreach (var result in results)
            {
                lines.Add($"{(result.Ok ? "✔" : "✖")} {result.Name}: {result.Message}");
            }
        }
        finally
        {
            Cursor = Cursors.Default;
        }

        MessageBox.Show(FindForm(), string.Join(Environment.NewLine + Environment.NewLine, lines),
            "Проверка доступности", MessageBoxButtons.OK,
            lines.Any(l => l.StartsWith("✖")) ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    private void refreshAndNotify()
    {
        Refresh(bases);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static void info(string text) =>
        MessageBox.Show(text, "Менеджер баз 1С", MessageBoxButtons.OK, MessageBoxIcon.Information);
}
