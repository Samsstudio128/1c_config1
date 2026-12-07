using System.Drawing;
using System.Windows.Forms;
using OneCBaseManager.Services;

namespace OneCBaseManager.UI;

/// <summary>
/// Окно предпроверки конфигурации: список проверок с цветными статусами.
/// Возвращает, можно ли применять изменения, и запускает применение по кнопке.
/// </summary>
internal sealed class PreflightForm : Form
{
    private readonly PreflightReport report;
    private readonly CheckBox connectivityCheck;

    /// <summary>Пользователь нажал «Применить несмотря на предупреждения» или «Продолжить».</summary>
    public bool ContinueRequested { get; private set; }

    /// <summary>Повторить проверку с проверкой доступности.</summary>
    public bool RerunWithConnectivity { get; private set; }

    public PreflightForm(PreflightReport report, bool connectivityChecked)
    {
        this.report = report;
        Text = "Проверка конфигурации перед применением";
        Icon = AppIcon.Value;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(880, 620);
        MinimumSize = new Size(720, 480);
        Font = Theme.BaseFont;
        BackColor = Theme.PageBack;
        ShowInTaskbar = false;

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 74,
            BackColor = report.HasErrors ? Theme.Error : report.HasWarnings ? Theme.Warning : Theme.Success,
            Padding = new Padding(20, 12, 20, 10),
        };
        header.Controls.Add(new Label
        {
            Text = report.HasErrors ? "Есть ошибки — применять нельзя"
                : report.HasWarnings ? "Можно применять, есть предупреждения"
                : "Всё в порядке — можно применять",
            Font = new Font("Segoe UI Semibold", 14f),
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(20, 10),
        });
        header.Controls.Add(new Label
        {
            Text = report.Summary,
            Font = new Font("Segoe UI", 9.5f),
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(22, 44),
        });
        Controls.Add(header);

        var list = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            BorderStyle = BorderStyle.None,
            Font = Theme.BaseFont,
            HideSelection = false,
            ShowItemToolTips = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
        };
        list.Columns.Add("", 34, HorizontalAlignment.Center);
        list.Columns.Add("Проверка", 210);
        list.Columns.Add("Результат", 600);

        foreach (var item in report.Items.OrderByDescending(i => i.Severity))
        {
            var row = new ListViewItem(item.Badge) { ToolTipText = item.Message };
            row.SubItems.Add(item.Title);
            row.SubItems.Add(item.Message);
            row.ForeColor = item.Severity switch
            {
                CheckSeverity.Error => Theme.Error,
                CheckSeverity.Warning => Theme.Warning,
                _ => Theme.TextPrimary,
            };
            list.Items.Add(row);
        }

        var listCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(8) };
        listCard.Controls.Add(list);
        Controls.Add(listCard);

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(16, 10, 16, 12),
            BackColor = Theme.CardBack,
        };

        var apply = Ui.PrimaryButton(
            report.HasErrors ? "Применить всё равно (не рекомендуется)" : "Продолжить и применить",
            onClick: (_, _) => { ContinueRequested = true; DialogResult = DialogResult.OK; Close(); });
        apply.Enabled = !report.HasErrors;
        var close = Ui.Button("Закрыть", onClick: (_, _) => { DialogResult = DialogResult.Cancel; Close(); });
        connectivityCheck = Ui.CheckBox("Проверять доступность баз по сети", connectivityChecked);
        connectivityCheck.Enabled = !connectivityChecked;
        var rerun = Ui.Button("Повторить проверку", onClick: (_, _) =>
        {
            RerunWithConnectivity = connectivityCheck.Checked;
            DialogResult = DialogResult.Retry;
            Close();
        });

        bottom.Controls.Add(apply);
        bottom.Controls.Add(close);
        bottom.Controls.Add(rerun);
        bottom.Controls.Add(connectivityCheck);
        Controls.Add(bottom);

        AcceptButton = apply.Enabled ? apply : close;
        CancelButton = close;
    }
}
