using System.Drawing;
using System.Windows.Forms;

namespace OneCBaseManager.UI;

/// <summary>
/// Окно инструкции внутри программы. Текст берётся из встроенного ресурса,
/// поэтому работает и без файлов рядом с EXE. Markdown показывается как есть,
/// но с моноширинным шрифтом и кнопкой сохранения в файл.
/// </summary>
internal sealed class DocsForm : Form
{
    private readonly TextBox viewer;

    public DocsForm(string text)
    {
        UiLayout.Prepare(this);
        Text = "Инструкция — Менеджер баз 1С";
        Icon = AppIcon.Value;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(960, 760);
        MinimumSize = new Size(560, 420);
        Font = Theme.BaseFont;
        BackColor = Theme.CardBack;
        ShowInTaskbar = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(16, 12, 16, 12),
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Ui.AccentStripe(layout);
        Controls.Add(layout);

        layout.Controls.Add(Ui.Hint(
            "Инструкция встроена в программу. Текст можно выделить и скопировать (Ctrl+C) " +
            "или сохранить в файл кнопкой «Сохранить как…»."));

        viewer = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            WordWrap = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.MonoFont,
            BackColor = Theme.PageBack,
            ForeColor = Theme.TextPrimary,
            Text = text,
            Margin = new Padding(0, 8, 0, 8),
        };
        viewer.SelectionStart = 0;
        viewer.SelectionLength = 0;
        layout.Controls.Add(viewer);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 8, 0, 0),
        };
        var close = Ui.Button("Закрыть", onClick: (_, _) => Close());
        var save = Ui.Button("Сохранить как…", onClick: (_, _) => saveAs(text));
        var top = Ui.Button("В начало", onClick: (_, _) =>
        {
            viewer.SelectionStart = 0;
            viewer.ScrollToCaret();
        });
        buttons.Controls.Add(close);
        buttons.Controls.Add(save);
        buttons.Controls.Add(top);
        layout.Controls.Add(buttons);

        CancelButton = close;
    }

    private void saveAs(string text)
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Сохранить инструкцию",
            Filter = "Markdown (*.md)|*.md|Текстовый файл (*.txt)|*.txt",
            FileName = "ИНСТРУКЦИЯ.md",
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            File.WriteAllText(dialog.FileName, text, System.Text.Encoding.UTF8);
            MessageBox.Show(this, "Инструкция сохранена:\n" + dialog.FileName,
                "Инструкция", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Не удалось сохранить файл:\n" + ex.Message,
                "Инструкция", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
