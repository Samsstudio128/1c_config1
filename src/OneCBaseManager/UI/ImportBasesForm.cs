using System.Drawing;
using System.Windows.Forms;
using OneCBaseManager.Config;
using OneCBaseManager.Models;
using OneCBaseManager.Services;

namespace OneCBaseManager.UI;

/// <summary>
/// Импорт баз из файла списка *.v8i (например, %APPDATA%\1C\1CEStart\ibases.v8i
/// с рабочей станции или «Сохранить ссылку в файл» из окна запуска 1С).
/// </summary>
internal sealed class ImportBasesForm : Form
{
    private readonly IReadOnlyList<InfoBaseEntry> existing;
    private readonly ListBox foundList = new()
    {
        Dock = DockStyle.Fill,
        Font = Theme.BaseFont,
        BorderStyle = BorderStyle.FixedSingle,
        SelectionMode = SelectionMode.None,
    };

    private readonly Label pathLabel = new()
    {
        AutoSize = false,
        Height = 24,
        Dock = DockStyle.Top,
        Font = new Font("Consolas", 9f),
        ForeColor = Theme.TextPrimary,
        BackColor = Theme.CardBack,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(4, 0, 0, 0),
        Text = "Файл не выбран",
    };

    private readonly Label summaryLabel = new()
    {
        AutoSize = true,
        Font = Theme.BaseFont,
        ForeColor = Theme.TextSecondary,
    };

    private readonly Button importButton;
    private ImportResult? result;

    /// <summary>Выбранные для добавления базы (после нажатия «Импортировать»).</summary>
    public IReadOnlyList<InfoBaseEntry> SelectedEntries =>
        result?.Added.Where(e => e.Enabled).ToList() ?? (IReadOnlyList<InfoBaseEntry>)Array.Empty<InfoBaseEntry>();

    public ImportBasesForm(IReadOnlyList<InfoBaseEntry> existing)
    {
        this.existing = existing;
        UiLayout.Prepare(this);
        Text = "Импорт баз из файла списка (*.v8i)";
        Icon = AppIcon.Value;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(720, 560);
        MinimumSize = new Size(640, 460);
        Font = Theme.BaseFont;
        BackColor = Theme.CardBack;
        ShowInTaskbar = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            Padding = new Padding(20, 16, 20, 12),
            RowCount = 6,
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Ui.AccentStripe(layout);
        Controls.Add(layout);

        layout.Controls.Add(Ui.SectionLabel("Откуда взять список"));
        layout.Controls.Add(Ui.Hint(
            "Личный список пользователя: %APPDATA%\\1C\\1CEStart\\ibases.v8i. " +
            "Общий список: *.v8i из сетевой папки. Также подходит файл, сохранённый в окне запуска 1С " +
            "командой «Сохранить ссылку в файл». Базы, которые уже есть в конфигурации, повторно не добавляются."));

        var fileRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, WrapContents = false, Margin = new Padding(0, 8, 0, 8) };
        var browse = Ui.Button("Выбрать файл…", onClick: (_, _) => browseFile());
        var loadUsers = Ui.Button("Взять мой ibases.v8i", onClick: (_, _) => loadPersonal());
        fileRow.Controls.Add(browse);
        fileRow.Controls.Add(loadUsers);
        layout.Controls.Add(fileRow);

        layout.Controls.Add(pathLabel);

        var listCard = new Panel { Dock = DockStyle.Fill, BackColor = Theme.CardBack, Padding = new Padding(1) };
        listCard.Controls.Add(foundList);
        layout.Controls.Add(listCard);

        layout.Controls.Add(summaryLabel);

        importButton = Ui.PrimaryButton("Импортировать", onClick: (_, _) => import());
        importButton.Enabled = false;
        var cancel = Ui.Button("Отмена", onClick: (_, _) => { DialogResult = DialogResult.Cancel; Close(); });
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 10, 0, 0),
        };
        buttons.Controls.Add(importButton);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons);

        AcceptButton = importButton;
        CancelButton = cancel;
    }

    private void browseFile()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Выберите файл списка баз 1С",
            Filter = "Список баз 1С (*.v8i)|*.v8i|Все файлы (*.*)|*.*",
            CheckFileExists = true,
        };

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var personal = Path.Combine(appData, "1C", "1CEStart");
        if (Directory.Exists(personal))
        {
            dialog.InitialDirectory = personal;
        }

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            load(dialog.FileName);
        }
    }

    private void loadPersonal()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var personal = Path.Combine(appData, "1C", "1CEStart", "ibases.v8i");
        if (!File.Exists(personal))
        {
            MessageBox.Show(this, "Личный список баз текущего пользователя не найден:\n" + personal,
                "Импорт", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        load(personal);
    }

    private void load(string path)
    {
        try
        {
            pathLabel.Text = path;
            var doc = V8iDocument.Load(path);
            var importResult = IBaseImportService.ImportFromDocument(doc, existing);
            showResult(importResult);
        }
        catch (Exception ex)
        {
            foundList.Items.Clear();
            summaryLabel.Text = "Не удалось прочитать файл: " + ex.Message;
            summaryLabel.ForeColor = Theme.Error;
            importButton.Enabled = false;
            result = null;
        }
    }

    private void showResult(ImportResult importResult)
    {
        result = importResult;
        foundList.BeginUpdate();
        foundList.Items.Clear();

        foreach (var entry in importResult.Added)
        {
            foundList.Items.Add($"{(entry.Enabled ? "✓" : " ") } {entry.Name}  —  {entry.ModeDisplay}: {entry.TargetDisplay}");
        }

        foreach (var duplicate in importResult.SkippedDuplicates)
        {
            foundList.Items.Add($"= {duplicate}  —  уже есть в конфигурации");
        }

        foreach (var invalid in importResult.SkippedInvalid)
        {
            foundList.Items.Add($"✖ {invalid}");
        }

        foundList.EndUpdate();

        summaryLabel.ForeColor = importResult.Added.Count > 0 ? Theme.Success : Theme.TextSecondary;
        summaryLabel.Text = importResult.Total == 0
            ? "В файле не найдено ни одной базы."
            : $"Новых баз: {importResult.Added.Count}, уже было: {importResult.SkippedDuplicates.Count}, " +
              $"с ошибками: {importResult.SkippedInvalid.Count}.";

        importButton.Enabled = importResult.Added.Count > 0;
    }

    private void import()
    {
        if (result is null || result.Added.Count == 0)
        {
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }
}
