using System.Drawing;
using System.Windows.Forms;
using OneCBaseManager.Models;
using OneCBaseManager.Services;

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
    private readonly CheckBox enabledCheck = Ui.CheckBox("База включена", true);
    private readonly RadioButton allUsersRadio = new() { Text = "Всем пользователям компьютера, включая новых", AutoSize = true, ForeColor = Theme.TextPrimary };
    private readonly RadioButton selectedUsersRadio = new() { Text = "Только выбранным пользователям", AutoSize = true, ForeColor = Theme.TextPrimary };
    // Dock НЕ Fill: внутри TableLayoutPanel контрол с Dock=Fill растягивается на всю
    // строку и игнорирует Height — список получался нерабочей высоты и наезжал на кнопки.
    private readonly CheckedListBox usersList = new()
    {
        CheckOnClick = true,
        Height = 132,
        IntegralHeight = false,
        Font = Theme.BaseFont,
        BorderStyle = BorderStyle.FixedSingle,
        Dock = DockStyle.Top,
        Margin = new Padding(0),
    };
    private readonly Label usersHint = new()
    {
        AutoSize = true,
        MaximumSize = new Size(500, 0),
        Font = new Font("Segoe UI", 8.75f),
        ForeColor = Theme.TextSecondary,
    };
    private readonly Button refreshUsersButton;
    private readonly List<Control> usersButtonsRef = new();
    private readonly IEnvironmentInfo? environment;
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

    public BaseEditForm(InfoBaseEntry? entry, IEnvironmentInfo? environment = null)
    {
        original = entry;
        this.environment = environment;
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
        ClientSize = new Size(600, 760);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            Padding = new Padding(20, 16, 20, 12),
            AutoScroll = true,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // Жёлтый акцент 1С: layout закрывает клиент формы, поэтому полосу рисуем на нём.
        Ui.AccentStripe(layout);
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
        serverLayout.Controls.Add(labeledField("Сервер 1С * (имя или IP, при нестандартном порте — srv-1c:1541)", serverBox), 0, 0);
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

        // Кому подключать базу
        layout.Controls.Add(fieldLabel("Кому подключать базу *"));
        var audienceRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
        allUsersRadio.Checked = true;
        audienceRow.Controls.Add(allUsersRadio);
        layout.Controls.Add(audienceRow);
        layout.Controls.Add(selectedUsersRadio);

        var usersButtons = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Margin = new Padding(0, 4, 0, 4),
        };
        refreshUsersButton = Ui.Button("Обновить список", onClick: (_, _) => loadUsers());
        var allOn = Ui.Button("Отметить всех", onClick: (_, _) => setAllUsers(true));
        var allOff = Ui.Button("Снять всех", onClick: (_, _) => setAllUsers(false));
        usersButtons.Controls.Add(refreshUsersButton);
        usersButtons.Controls.Add(allOn);
        usersButtons.Controls.Add(allOff);
        usersButtonsRef.Add(usersButtons);

        // Кладём элементы прямо в layout: TableLayoutPanel корректно убирает
        // скрытые (Visible=false) строки, а вложенный Panel с Dock занимал место
        // и накладывал кнопки друг на друга.
        usersList.Height = 132;
        usersList.MinimumSize = new Size(0, 90);
        layout.Controls.Add(usersButtons);
        layout.Controls.Add(usersList);
        layout.Controls.Add(usersHint);

        allUsersRadio.CheckedChanged += (_, _) => updateAudienceState();
        selectedUsersRadio.CheckedChanged += (_, _) => updateAudienceState();

        // По умолчанию — «всем», значит список пользователей скрыт сразу.
        usersButtonsRef.ForEach(c => c.Visible = false);
        usersList.Visible = false;
        usersHint.Visible = false;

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
            selectedUsersRadio.Checked = entry.Audience == BaseAudience.SelectedUsers;
            allUsersRadio.Checked = entry.Audience != BaseAudience.SelectedUsers;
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

    /// <summary>Показывает список пользователей только для режима «только выбранным».</summary>
    private void updateAudienceState()
    {
        var selected = selectedUsersRadio.Checked;
        usersButtonsRef.ForEach(c => c.Visible = selected);
        usersList.Visible = selected;
        usersHint.Visible = selected;
        usersHint.Text = "Пользователи берутся из профилей на этом компьютере (C:\\Users). "
                         + "База будет дописана в личный список только отмеченным; остальные её не увидят.";
        if (selected && usersList.Items.Count == 0)
        {
            loadUsers();
        }
    }

    /// <summary>Заполняет список профилями пользователей компьютера.</summary>
    private void loadUsers()
    {
        // Отметки, которые были в списке ДО перезагрузки, плюс сохранённые в базе.
        // Раньше терялись отмеченные пользователи, которых сейчас нет на компьютере
        // (или они скрыты фильтром): после «Обновить список» база молча оставалась
        // без адресатов, а сохранение падало с «не отмечен ни один пользователь».
        var previously = checkedUsers();
        if (original is not null)
        {
            previously.AddRange(original.Users);
        }

        usersList.BeginUpdate();
        usersList.Items.Clear();
        try
        {
            var service = new ConfigApplyService(RealFileSystem.Instance, environment ?? new WindowsEnvironmentInfo());
            var names = service.DiscoverUserProfiles()
                .Select(Services.PathUtil.GetFileName)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Профили, которые уже были отмечены, но сейчас не найдены, показываем
            // отдельной пометкой: иначе отметка исчезает вместе со списком.
            var missing = previously
                .Where(p => !names.Contains(p, StringComparer.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var name in names)
            {
                var index = usersList.Items.Add(name);
                if (previously.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    usersList.SetItemChecked(index, true);
                }
            }

            foreach (var name in missing)
            {
                var index = usersList.Items.Add(name + MissingProfileSuffix);
                usersList.SetItemChecked(index, true);
            }

            if (usersList.Items.Count == 0)
            {
                usersHint.Text = "Профили пользователей не найдены. Программа ищет папки в C:\\Users; "
                                 + "на этом компьютере их нет — отметьте «Всем пользователям».";
            }
        }
        catch (Exception ex)
        {
            usersHint.Text = "Не удалось получить список пользователей: " + ex.Message;
        }
        finally
        {
            usersList.EndUpdate();
        }
    }

    /// <summary>Постфикс у профиля, которого сейчас нет на компьютере (только для показа).</summary>
    private const string MissingProfileSuffix = " (профиль не найден)";

    private List<string> checkedUsers() =>
        usersList.CheckedItems.Cast<object>()
            .Select(o => o.ToString() ?? string.Empty)
            // Срезаем пометку «(профиль не найден)»: в конфигурацию пишется чистое имя,
            // иначе пользователь сохранился бы как «ivanov (профиль не найден)» и не совпал
            // с папкой профиля.
            .Select(s => s.EndsWith(MissingProfileSuffix, StringComparison.Ordinal)
                ? s[..^MissingProfileSuffix.Length]
                : s)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private void setAllUsers(bool value)
    {
        for (var i = 0; i < usersList.Items.Count; i++)
        {
            usersList.SetItemChecked(i, value);
        }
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
        entry.Audience = selectedUsersRadio.Checked ? BaseAudience.SelectedUsers : BaseAudience.AllUsers;
        entry.Users = selectedUsersRadio.Checked ? checkedUsers() : new List<string>();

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
