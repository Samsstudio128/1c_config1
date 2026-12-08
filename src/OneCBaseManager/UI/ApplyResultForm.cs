using System.Drawing;
using System.Windows.Forms;
using OneCBaseManager.Services;

namespace OneCBaseManager.UI;

/// <summary>Окно результата применения: что изменено (с построчным диффом), предупреждения, ошибки, журнал.</summary>
internal sealed class ApplyResultForm : Form
{
    private readonly ApplyReport report;
    private readonly bool dryRun;
    private readonly string logText;
    private readonly Func<ApplyReport, RollbackReport>? rollback;
    private readonly TreeView fileTree = new();
    private readonly RichTextBox diffView = new();
    private readonly Label diffHeader = new();
    private Button? rollbackButton;

    public ApplyResultForm(
        ApplyReport report,
        bool dryRun,
        string logText,
        Func<ApplyReport, RollbackReport>? rollback = null)
    {
        this.report = report;
        this.dryRun = dryRun;
        this.logText = logText;
        this.rollback = rollback;

        UiLayout.Prepare(this);
        Text = dryRun ? "Предпросмотр изменений" : "Результат применения";
        Icon = AppIcon.Value;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1060, 700);
        MinimumSize = new Size(820, 520);
        Font = Theme.BaseFont;
        BackColor = Theme.PageBack;

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 78,
            BackColor = report.Errors.Count > 0 ? Theme.Error : (dryRun ? Theme.InfoBlue : Theme.Success),
            Padding = new Padding(20, 14, 20, 12),
        };
        var headerText = new Label
        {
            Text = report.Errors.Count > 0
                ? "Применение завершилось с ошибками"
                : dryRun ? "Предпросмотр: что будет изменено" : "Готово: базы подключены",
            Font = new Font("Segoe UI Semibold", 14f),
            ForeColor = Theme.TextOnDark,
            AutoSize = true,
            Location = new Point(20, 12),
        };
        var headerSub = new Label
        {
            Text = $"{DateTime.Now:dd.MM.yyyy HH:mm}  •  {report.Changes.Count} изменённых файлов  •  {report.Warnings.Count} предупреждений",
            Font = new Font("Segoe UI", 9.5f),
            ForeColor = Theme.TextOnDark,
            AutoSize = true,
            Location = new Point(22, 46),
        };
        header.Controls.Add(headerText);
        header.Controls.Add(headerSub);
        Ui.AccentStripe(header);
        Controls.Add(header);

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = Theme.BaseFont, Padding = new Point(14, 6) };
        Controls.Add(tabs);

        tabs.TabPages.Add(buildDiffTab());
        tabs.TabPages.Add(buildMessagesTab());
        tabs.TabPages.Add(buildLogTab());

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(16, 10, 16, 12),
            BackColor = Theme.CardBack,
        };

        var close = Ui.PrimaryButton("Закрыть", onClick: (_, _) => DialogResult = DialogResult.OK);
        var copyButton = Ui.Button("Скопировать отчёт", onClick: (_, _) => copyReport(report, logText));

        // Откат показываем только когда есть что откатывать и применение не было
        // предпросмотром: возвращать нечего, если файлы не менялись.
        if (!dryRun && rollback is not null && report.Changes.Count > 0 && RollbackService.CanRollback(report))
        {
            rollbackButton = Ui.Button("Отменить это применение", onClick: (_, _) => performRollback());
            rollbackButton.ForeColor = Theme.AccentDark;
            bottom.Controls.Add(close);
            bottom.Controls.Add(copyButton);
            bottom.Controls.Add(rollbackButton);
        }
        else
        {
            bottom.Controls.Add(close);
            bottom.Controls.Add(copyButton);
        }

        Controls.Add(bottom);

        AcceptButton = close;
        CancelButton = close;

        if (report.Changes.Count > 0)
        {
            fileTree.SelectedNode = fileTree.Nodes[0];
        }
    }

    /// <summary>Слева — файлы, справа — построчные различия выбранного файла.</summary>
    private TabPage buildDiffTab()
    {
        var tab = new TabPage("Что изменено") { BackColor = Theme.CardBack, Padding = new Padding(8) };

        fileTree.Dock = DockStyle.Left;
        fileTree.Width = 340;
        fileTree.BorderStyle = BorderStyle.None;
        fileTree.Font = Theme.BaseFont;
        fileTree.ShowLines = true;
        fileTree.HideSelection = false;
        fileTree.FullRowSelect = true;
        fileTree.BackColor = Theme.CardBack;
        fileTree.ForeColor = Theme.TextPrimary;
        fileTree.ShowNodeToolTips = true;

        foreach (var change in report.Changes)
        {
            var node = new TreeNode(change.Path)
            {
                NodeFont = new Font("Consolas", 9f),
                ToolTipText = change.Change,
                Tag = change,
            };
            node.Nodes.Add(new TreeNode($"{roleText(change.Role)}: {change.Change}"));
            node.Nodes.Add(new TreeNode("Строк изменено: " + change.DiffLines.Count(line => line.Kind != DiffKind.Same)));
            if (!string.IsNullOrEmpty(change.BackupPath))
            {
                node.Nodes.Add(new TreeNode("Резервная копия: " + change.BackupPath));
            }

            fileTree.Nodes.Add(node);
        }

        if (report.Changes.Count == 0)
        {
            fileTree.Nodes.Add("Изменений нет — всё уже настроено.");
        }

        fileTree.AfterSelect += (_, e) => showDiff(e.Node?.Tag as FileChange);
        fileTree.NodeMouseDoubleClick += (_, _) => fileTree.SelectedNode?.Toggle();

        fileTree.ExpandAll();

        diffHeader.Dock = DockStyle.Top;
        diffHeader.Height = 34;
        diffHeader.TextAlign = ContentAlignment.MiddleLeft;
        diffHeader.Padding = new Padding(10, 0, 0, 0);
        diffHeader.Font = new Font("Segoe UI Semibold", 9.5f);
        diffHeader.ForeColor = Theme.TextPrimary;
        diffHeader.BackColor = Theme.YellowSoft;
        diffHeader.Text = "Выберите файл слева — справа появится, что именно изменится.";

        diffView.Dock = DockStyle.Fill;
        diffView.ReadOnly = true;
        diffView.BorderStyle = BorderStyle.None;
        diffView.Font = new Font("Consolas", 9.5f);
        diffView.BackColor = Theme.DiffBack;
        diffView.ForeColor = Theme.TextPrimary;
        diffView.WordWrap = false;
        diffView.HideSelection = true;

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterDistance = 340,
            SplitterWidth = 6,
            FixedPanel = FixedPanel.Panel1,
            BackColor = Theme.Border,
        };
        split.Panel1.Controls.Add(fileTree);
        split.Panel2.Controls.Add(diffView);
        split.Panel2.Controls.Add(diffHeader);

        tab.Controls.Add(split);
        return tab;
    }

    /// <summary>Раскрашивает дифф: добавленные зелёным, удалённые красным.</summary>
    private void showDiff(FileChange? change)
    {
        diffView.Clear();

        if (change is null)
        {
            diffHeader.Text = "Выберите файл слева — справа появится, что именно изменится.";
            return;
        }

        var lines = change.DiffLines;
        var added = lines.Count(l => l.Kind == DiffKind.Added);
        var removed = lines.Count(l => l.Kind == DiffKind.Removed);

        diffHeader.Text = $"{roleText(change.Role)}  •  {change.Change}  •  +{added} / −{removed}";
        diffHeader.ForeColor = Theme.TextPrimary;

        if (lines.Count == 0)
        {
            appendLine("Файл не изменится.", Theme.TextSecondary, bold: false);
            return;
        }

        foreach (var line in lines)
        {
            switch (line.Kind)
            {
                case DiffKind.Added:
                    appendLine(line.ToString(), Theme.Success, bold: false, background: Theme.SuccessLight);
                    break;
                case DiffKind.Removed:
                    appendLine(line.ToString(), Theme.Error, bold: false, background: Theme.ErrorLight);
                    break;
                case DiffKind.Skipped:
                    appendLine("…", Theme.TextSecondary, bold: false);
                    break;
                default:
                    appendLine(line.ToString(), Theme.TextPrimary, bold: false);
                    break;
            }
        }
    }

    private void appendLine(string text, Color color, bool bold, Color? background = null)
    {
        diffView.SelectionStart = diffView.TextLength;
        diffView.SelectionLength = 0;
        diffView.SelectionColor = color;
        diffView.SelectionBackColor = background ?? Theme.DiffBack;
        diffView.SelectionFont = new Font(diffView.Font, bold ? FontStyle.Bold : FontStyle.Regular);
        diffView.AppendText(text + Environment.NewLine);
    }

    private TabPage buildMessagesTab()
    {
        var messages = new List<string>();
        messages.AddRange(report.Errors.Select(e => "[ОШИБКА] " + e));
        messages.AddRange(report.Warnings.Select(w => "[ПРЕДУПРЕЖДЕНИЕ] " + w));

        var tab = new TabPage($"Ошибки и предупреждения ({messages.Count})") { BackColor = Theme.CardBack };
        var box = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            Font = Theme.BaseFont,
            BackColor = Theme.CardBack,
            ForeColor = messages.Count == 0 ? Theme.TextSecondary : Theme.Error,
            Text = messages.Count == 0 ? "Ошибок и предупреждений нет." : string.Join(Environment.NewLine, messages),
        };
        tab.Controls.Add(box);
        return tab;
    }

    private TabPage buildLogTab()
    {
        var tab = new TabPage("Журнал") { BackColor = Theme.LogBack };
        var box = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            BorderStyle = BorderStyle.None,
            Font = Theme.MonoFont,
            BackColor = Theme.LogBack,
            ForeColor = Theme.LogText,
            Text = logText,
        };
        tab.Controls.Add(box);
        return tab;
    }

    /// <summary>
    /// Откат последнего применения. Спрашиваем подтверждение: действие меняет файлы
    /// у пользователей, и случайное нажатие не должно ничего откатывать.
    /// </summary>
    private void performRollback()
    {
        var restorable = RollbackService.RollbackableCount(report);
        var whole = restorable == report.Changes.Count;
        var answer = MessageBox.Show(this,
            "Вернуть файлы 1С в состояние ДО этого применения?\n\n"
            + $"Будет затронуто файлов: {report.Changes.Count}.\n"
            + (whole
                ? string.Empty
                : $"Из них вернуть можно {restorable}: у остальных нет снимка состояния «до» "
                  + "(применение выполнено старой версией программы).\n")
            + "Пользователи увидят прежний список баз. Действие можно выполнить повторно, "
            + "применив настройки заново.",
            "Отмена применения", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (answer != DialogResult.Yes)
        {
            return;
        }

        var result = rollback!(report);

        if (!result.Success)
        {
            MessageBox.Show(this,
                "Откат выполнен частично.\n\n" + string.Join(Environment.NewLine, result.Errors),
                "Отмена применения", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        else
        {
            // Честно сообщаем, если что-то не откатилось: «пропущен» — это не ошибка,
            // но и не «всё вернулось». Молчаливое «готово» привело бы к неверным выводам.
            var skipped = result.Skipped.Count > 0
                ? "\nНе тронуто файлов: " + result.Skipped.Count
                  + " (подробности в журнале)."
                : string.Empty;

            MessageBox.Show(this,
                $"Откат выполнен: {result.Summary}.\n"
                + (result.Removed.Count > 0 ? $"Удалено созданных файлов: {result.Removed.Count}.\n" : string.Empty)
                + skipped
                + "\nПрограмма вернулась к настройкам до применения.",
                "Отмена применения", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        if (rollbackButton is not null)
        {
            rollbackButton.Enabled = false;
            rollbackButton.Text = "Уже отменено";
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    private static void copyReport(ApplyReport report, string log)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Отчёт 1CBaseManager " + DateTime.Now.ToString("u"));
        foreach (var change in report.Changes)
        {
            sb.AppendLine(change.Path);
            sb.AppendLine("  " + change.Change);
            sb.AppendLine(change.Diff);
        }

        foreach (var error in report.Errors)
        {
            sb.AppendLine("[ОШИБКА] " + error);
        }

        foreach (var warning in report.Warnings)
        {
            sb.AppendLine("[ПРЕДУПРЕЖДЕНИЕ] " + warning);
        }

        sb.AppendLine();
        sb.AppendLine("Журнал:");
        sb.AppendLine(log);
        Clipboard.SetText(sb.ToString());
    }

    private static string roleText(ConfigFileRole role) => role switch
    {
        ConfigFileRole.CommonList => "общий список",
        ConfigFileRole.Machine1CEStartCfg => "общий 1CEStart.cfg",
        ConfigFileRole.UserIBases => "пользовательский ibases.v8i",
        ConfigFileRole.User1CEStartCfg => "пользовательский 1CEStart.cfg",
        _ => "файл",
    };
}
