using System.Drawing;
using System.Windows.Forms;
using OneCBaseManager.Models;

namespace OneCBaseManager.UI;

/// <summary>
/// Карточка информационной базы: название, тип, сервер и имя базы на сервере
/// либо путь к каталогу файловой базы.
/// </summary>
internal sealed class BaseEditForm : Form
{
    private readonly InfoBaseEntry? original;

    private readonly TextBox nameBox = Ui.TextBox();
    private readonly RadioButton fileRadio = new() { Text = "Файловая (путь на диске)", AutoSize = true, ForeColor = Theme.TextPrimary };
    private readonly RadioButton serverRadio = new() { Text = "Клиент-серверная (сервер 1С)", AutoSize = true, ForeColor = Theme.TextPrimary };
    private readonly TextBox pathBox = Ui.TextBox();
    private readonly TextBox serverBox = Ui.TextBox();
    private readonly TextBox serverBaseBox = Ui.TextBox();
    private readonly TextBox folderBox = Ui.TextBox();
    private readonly TextBox commentBox = Ui.TextBox();
    private readonly TextBox idBox = Ui.TextBox(readOnly: true);
    private readonly CheckBox enabledCheck = Ui.CheckBox("База включена (подключать всем пользователям)", true);
    private readonly Panel serverPanel;
    private readonly Panel filePanel;
    private readonly Label validationLabel = new()
    {
        AutoSize = true,
        MaximumSize = new Size(520, 0),
        ForeColor = Theme.Error,
        Font = Theme.BaseFont,
    };

    public InfoBaseEntry? Result { get; private set; }

    public BaseEditForm(InfoBaseEntry? entry)
    {
        original = entry;
        UiLayout.Prepare(this);
        Text = entry is null ? "Новая информационная база" : "Информационная база";
        Icon = AppIcon.Value;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.CardBack;
        Font = Theme.BaseFont;
        ClientSize = new Size(560, 610);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            Padding = new Padding(20, 16, 20, 12),
            AutoScroll = true,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(layout);

        // Название
        layout.Controls.Add(fieldLabel("Название в списке баз 1С *"));
        nameBox.Dock = DockStyle.Top;
        nameBox.Width = 500;
        nameBox.TextChanged += (_, _) => updateState();
        layout.Controls.Add(nameBox);
        layout.Controls.Add(Ui.Hint("Именно это название увидят пользователи в окне запуска 1С. Например: «Бухгалтерия (рабочая)»."));
        layout.Controls.Add(spacer(10));

        // Тип
        layout.Controls.Add(fieldLabel("Тип подключения"));
        var typeRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        fileRadio.CheckedChanged += (_, _) => updateState();
        typeRow.Controls.Add(fileRadio);
        typeRow.Controls.Add(new Label { Width = 18 });
        typeRow.Controls.Add(serverRadio);
        layout.Controls.Add(typeRow);
        layout.Controls.Add(spacer(10));

        // Файловая база
        filePanel = new Panel { AutoSize = true, Dock = DockStyle.Top, Visible = false, Margin = new Padding(0) };
        var fileLayout = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 3 };
        fileLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        fileLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fileLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pathBox.Dock = DockStyle.Fill;
        pathBox.TextChanged += (_, _) => updateState();
        var browseButton = Ui.Button("Обзор…", onClick: (_, _) => browseFolder());
        var browseUncButton = Ui.Button("Сетевой путь…", width: 0, onClick: (_, _) => browseFolder());
        browseButton.AutoSize = false;
        browseButton.Width = 110;
        browseButton.Dock = DockStyle.Fill;
        browseUncButton.Visible = false;
        fileLayout.Controls.Add(pathBox, 0, 0);
        fileLayout.Controls.Add(browseButton, 1, 0);
        filePanel.Controls.Add(fileLayout);
        filePanel.Controls.Add(Ui.Hint(@"Путь к каталогу, где лежит база: например C:\1C\bases\buh или \\server\1c\buh. Обязательно проверьте, что каталог виден с компьютеров пользователей."));
        layout.Controls.Add(filePanel);

        // Серверная база
        serverPanel = new Panel { AutoSize = true, Dock = DockStyle.Top, Visible = false, Margin = new Padding(0) };
        var serverLayout = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 2 };
        serverLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        serverLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        serverBox.Dock = DockStyle.Fill;
        serverBaseBox.Dock = DockStyle.Fill;
        serverBox.TextChanged += (_, _) => updateState();
        serverBaseBox.TextChanged += (_, _) => updateState();
        serverLayout.Controls.Add(labeledField("Сервер 1С * (имя или IP)", serverBox), 0, 0);
        serverLayout.Controls.Add(labeledField("Имя базы на сервере * (Ref)", serverBaseBox), 1, 0);
        serverPanel.Controls.Add(serverLayout);
        var hint = new Label
        {
            Text = "Кластер: srv-1c или srv-1c:1541.  Имя базы на сервере — значение Ref из кластера (без пробелов, латиницей): buh, zik.",
            AutoSize = true,
            MaximumSize = new Size(500, 0),
            Font = new Font("Segoe UI", 8.75f),
            ForeColor = Theme.TextSecondary,
            Dock = DockStyle.Top,
        };
        serverPanel.Controls.Add(hint);
        layout.Controls.Add(serverPanel);
        layout.Controls.Add(spacer(10));

        // Папка и комментарий
        layout.Controls.Add(fieldLabel("Группа в дереве баз (необязательно)"));
        folderBox.Dock = DockStyle.Top;
        layout.Controls.Add(folderBox);
        layout.Controls.Add(spacer(10));

        layout.Controls.Add(fieldLabel("Комментарий администратора (необязательно)"));
        commentBox.Dock = DockStyle.Top;
        layout.Controls.Add(commentBox);
        layout.Controls.Add(spacer(10));

        layout.Controls.Add(enabledCheck);

        // ID
        layout.Controls.Add(spacer(10));
        layout.Controls.Add(fieldLabel("ID базы (создаётся автоматически, менять не нужно)"));
        layout.Controls.Add(idBox);
        layout.Controls.Add(spacer(6));
        layout.Controls.Add(validationLabel);

        // Кнопки
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(16, 8, 16, 12),
            BackColor = Theme.CardBack,
        };
        var cancel = Ui.Button("Отмена", onClick: (_, _) => { DialogResult = DialogResult.Cancel; Close(); });
        var ok = Ui.PrimaryButton("Сохранить");
        ok.Click += (_, _) => save();
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        Controls.Add(buttons);

        // Заполнение
        if (entry is null)
        {
            serverRadio.Checked = true;
            idBox.Text = "будет создан автоматически";
            ActiveControl = nameBox;
        }
        else
        {
            nameBox.Text = entry.Name;
            fileRadio.Checked = entry.Mode == ConnectionMode.File;
            serverRadio.Checked = entry.Mode != ConnectionMode.File;
            pathBox.Text = entry.FilePath;
            serverBox.Text = entry.Server;
            serverBaseBox.Text = entry.ServerBaseName;
            folderBox.Text = entry.Folder ?? string.Empty;
            commentBox.Text = entry.Comment ?? string.Empty;
            enabledCheck.Checked = entry.Enabled;
            idBox.Text = entry.Id == Guid.Empty ? "будет создан автоматически" : entry.Id.ToString("D");
        }

        updateState();
    }

    private void updateState()
    {
        var isFile = fileRadio.Checked;
        filePanel.Visible = isFile;
        serverPanel.Visible = !isFile;
        validationLabel.Text = string.Empty;
    }

    private void browseFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = @"Выберите каталог файловой базы (внутри должен быть файл 1Cv8.1CD). Для сетевого пути введите \\сервер\папка вручную.",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            pathBox.Text = dialog.SelectedPath;
        }
    }

    private void save()
    {
        var entry = original?.Clone() ?? new InfoBaseEntry();
        entry.Name = nameBox.Text.Trim();
        entry.Mode = fileRadio.Checked ? ConnectionMode.File : ConnectionMode.Server;
        entry.FilePath = Services.PathUtil.Normalize(pathBox.Text);
        entry.Server = serverBox.Text.Trim();
        entry.ServerBaseName = serverBaseBox.Text.Trim();
        entry.Folder = string.IsNullOrWhiteSpace(folderBox.Text) ? null : folderBox.Text.Trim();
        entry.Comment = string.IsNullOrWhiteSpace(commentBox.Text) ? null : commentBox.Text.Trim();
        entry.Enabled = enabledCheck.Checked;

        var errors = entry.Validate();
        if (errors.Count > 0)
        {
            validationLabel.Text = "• " + string.Join(Environment.NewLine + "• ", errors);
            return;
        }

        Result = entry;
        DialogResult = DialogResult.OK;
        Close();
    }

    private static Label fieldLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font("Segoe UI", 9f, FontStyle.Regular),
        ForeColor = Theme.TextPrimary,
        Margin = new Padding(0, 4, 0, 2),
    };

    private static Control labeledField(string label, Control control)
    {
        var panel = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 1, Margin = new Padding(0, 0, 8, 0) };
        panel.Controls.Add(fieldLabel(label));
        control.Dock = DockStyle.Top;
        panel.Controls.Add(control);
        return panel;
    }

    private static Control spacer(int height) => new Panel { Height = height, Dock = DockStyle.Top };
}
