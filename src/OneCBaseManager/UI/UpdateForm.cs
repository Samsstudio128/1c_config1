using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using OneCBaseManager.Services;

namespace OneCBaseManager.UI;

/// <summary>Окно информации об обновлении.</summary>
internal sealed class UpdateForm : Form
{
    public UpdateForm(UpdateInfo info, string currentVersion)
    {
        UiLayout.Prepare(this);
        Text = "Доступно обновление";
        Icon = AppIcon.Value;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(640, 520);
        MinimumSize = new Size(520, 400);
        Font = Theme.BaseFont;
        BackColor = Theme.CardBack;
        ShowInTaskbar = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(20, 16, 20, 12),
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Ui.AccentStripe(layout);
        Controls.Add(layout);

        layout.Controls.Add(new Label
        {
            Text = $"Версия {info.SemanticVersion} (у вас {currentVersion})",
            Font = new Font("Segoe UI Semibold", 14f),
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
        });
        layout.Controls.Add(Ui.Hint(
            "Новая версия публикуется автоматически при каждом изменении. " +
            "Скачайте EXE и замените файл программы — настройки и config.json сохраняются."));
        layout.Controls.Add(new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.BaseFont,
            BackColor = Theme.PageBack,
            Text = string.IsNullOrWhiteSpace(info.Notes) ? "Описание изменений не указано." : info.Notes,
        });
        layout.Controls.Add(new Label
        {
            Text = info.Url,
            AutoSize = true,
            Font = new Font("Consolas", 8.75f),
            ForeColor = Theme.InfoBlue,
            Cursor = Cursors.Hand,
        });

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 10, 0, 0),
        };
        var open = Ui.PrimaryButton("Открыть страницу релиза", onClick: (_, _) => openUrl(info.Url));
        var close = Ui.Button("Позже", onClick: (_, _) => { DialogResult = DialogResult.Cancel; Close(); });
        buttons.Controls.Add(open);
        buttons.Controls.Add(close);
        layout.Controls.Add(buttons);

        AcceptButton = open;
        CancelButton = close;

        static void openUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                // не критично
            }
        }
    }
}
