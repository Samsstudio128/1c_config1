using System.Drawing;
using System.Windows.Forms;
using OneCBaseManager.Services;

namespace OneCBaseManager.UI;

/// <summary>Окно результата применения: что изменено, предупреждения, ошибки, журнал.</summary>
internal sealed class ApplyResultForm : Form
{
    public ApplyResultForm(ApplyReport report, bool dryRun, string logText)
    {
        UiLayout.Prepare(this);
        Text = dryRun ? "Предпросмотр изменений" : "Результат применения";
        Icon = AppIcon.Value;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(900, 620);
        MinimumSize = new Size(720, 480);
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
        // Жёлтый акцент 1С остаётся и на цветной шапке статуса: сама шапка
        // зелёная/синяя/красная по смыслу, но стиль окна узнаваем.
        Ui.AccentStripe(header);
        Controls.Add(header);

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = Theme.BaseFont, Padding = new Point(14, 6) };
        Controls.Add(tabs);

        // Изменения файлов
        var changesTab = new TabPage("Изменённые файлы") { BackColor = Theme.CardBack };
        var tree = new TreeView
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            Font = Theme.BaseFont,
            ShowLines = true,
            HideSelection = false,
            ImageList = null,
        };
        foreach (var change in report.Changes)
        {
            var node = tree.Nodes.Add(change.Path);
            node.NodeFont = new Font("Consolas", 9f, FontStyle.Regular, GraphicsUnit.Point);
            node.Nodes.Add(new TreeNode($"{roleText(change.Role)}: {change.Change}"));
            if (!string.IsNullOrEmpty(change.BackupPath))
            {
                node.Nodes.Add(new TreeNode("Резервная копия: " + change.BackupPath));
            }

            node.Nodes.Add(new TreeNode("Изменения:\n" + change.Diff));
            node.Expand();
        }

        if (report.Changes.Count == 0)
        {
            tree.Nodes.Add("Изменений нет — всё уже настроено.");
        }

        changesTab.Controls.Add(tree);
        tabs.TabPages.Add(changesTab);

        // Предупреждения и ошибки
        var messages = new List<string>();
        messages.AddRange(report.Errors.Select(e => "[ОШИБКА] " + e));
        messages.AddRange(report.Warnings.Select(w => "[ПРЕДУПРЕЖДЕНИЕ] " + w));
        var msgTab = new TabPage($"Ошибки и предупреждения ({messages.Count})") { BackColor = Theme.CardBack };
        var msgBox = new TextBox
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
        msgTab.Controls.Add(msgBox);
        tabs.TabPages.Add(msgTab);

        // Журнал
        var logTab = new TabPage("Журнал") { BackColor = Theme.LogBack };
        var logBox = new TextBox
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
        logTab.Controls.Add(logBox);
        tabs.TabPages.Add(logTab);

        // Нижняя панель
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
        bottom.Controls.Add(close);
        bottom.Controls.Add(copyButton);
        Controls.Add(bottom);

        AcceptButton = close;
        CancelButton = close;

        static string roleText(ConfigFileRole role) => role switch
        {
            ConfigFileRole.CommonList => "общий список",
            ConfigFileRole.Machine1CEStartCfg => "общий 1CEStart.cfg",
            ConfigFileRole.UserIBases => "пользовательский ibases.v8i",
            ConfigFileRole.User1CEStartCfg => "пользовательский 1CEStart.cfg",
            _ => "файл",
        };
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
}
