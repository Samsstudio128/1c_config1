using System.Drawing;
using System.Windows.Forms;
using OneCBaseManager.Config;
using OneCBaseManager.Services;

namespace OneCBaseManager.UI;

/// <summary>Настройки применения: общий файл, профили, резервные копии, пути.</summary>
internal sealed class SettingsForm : Form
{
    private readonly AppConfig config;
    private readonly IEnvironmentInfo environment;
    private readonly TextBox fileNameBox = Ui.TextBox();
    private readonly CheckBox usersCheck = Ui.CheckBox("Обновлять личные настройки пользователей (ibases.v8i и 1CEStart.cfg)", true);
    private readonly CheckBox manageCheck = Ui.CheckBox("Общий список управляется программой (лишние базы удаляются)", true);
    private readonly CheckBox backupCheck = Ui.CheckBox("Создавать резервные копии перед изменениями (file.bak)", true);
    private readonly CheckBox dedupeCheck = Ui.CheckBox("Удалять дубли баз (одинаковое подключение или имя)", true);
    private readonly CheckBox updateCheck = Ui.CheckBox("Проверять обновления при запуске и предлагать скачать", true);
    private readonly ComboBox encodingBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Font = Theme.BaseFont };

    public AppConfig Result => config;

    public SettingsForm(AppConfig config, IEnvironmentInfo environment)
    {
        this.config = config;
        this.environment = environment;
        UiLayout.Prepare(this);
        Text = "Настройки";
        Icon = AppIcon.Value;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(600, 520);
        Font = Theme.BaseFont;
        BackColor = Theme.CardBack;

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(20, 16, 20, 12),
        };
        // Жёлтый акцент 1С: рисуем на самом layout, т.к. он закрывает клиент формы.
        // Верхний отступ (16) больше толщины полосы — текст не перекрывается.
        Ui.AccentStripe(layout);
        Controls.Add(layout);

        layout.Controls.Add(Ui.SectionLabel("Общий список баз"));
        layout.Controls.Add(Ui.Hint("Файл, который прописывается всем пользователям через CommonInfoBases в общем 1CEStart.cfg. Лежит в каталоге данных программы (%ProgramData%\\1CBaseManager\\1c-lists)."));
        layout.Controls.Add(new Label { Height = 6 });
        layout.Controls.Add(Ui.Hint("Имя файла"));
        fileNameBox.Text = config.CommonListFileName;
        fileNameBox.Width = 320;
        layout.Controls.Add(fileNameBox);
        layout.Controls.Add(new Label { Height = 4 });
        layout.Controls.Add(Ui.Hint("Кодировка файла списка"));
        encodingBox.Items.AddRange(new object[] { "UTF-8 с BOM (рекомендуется)", "UTF-8 без BOM" });
        encodingBox.SelectedIndex = config.CommonListEncoding.Contains("Bom", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
        encodingBox.Width = 320;
        layout.Controls.Add(encodingBox);
        layout.Controls.Add(new Label { Height = 8 });
        manageCheck.Checked = config.ManageCommonFile;
        usersCheck.Checked = config.UpdateUserProfiles;
        backupCheck.Checked = config.CreateBackups;
        dedupeCheck.Checked = config.RemoveDuplicateBases;
        updateCheck.Checked = config.CheckForUpdates;
        layout.Controls.Add(manageCheck);
        layout.Controls.Add(Ui.Hint("Если выключить: базы из общего файла только добавляются, но не удаляются. Ручные записи сохранятся."));
        layout.Controls.Add(new Label { Height = 8 });
        layout.Controls.Add(usersCheck);
        layout.Controls.Add(Ui.Hint("Если выключить: настраивается только компьютер целиком (общий список в общем 1CEStart.cfg), личные файлы пользователей не трогаются. Персональные базы («только выбранным») применяются в любом случае. Общие базы в личный ibases.v8i не дублируются — иначе в окне 1С было бы две одинаковые строки."));
        layout.Controls.Add(new Label { Height = 8 });
        layout.Controls.Add(backupCheck);
        layout.Controls.Add(dedupeCheck);
        layout.Controls.Add(Ui.Hint("Убирает повторяющиеся базы из общего списка и личных ibases.v8i: в окне запуска 1С иначе видно две одинаковые строки."));
        layout.Controls.Add(new Label { Height = 8 });
        layout.Controls.Add(updateCheck);
        layout.Controls.Add(Ui.Hint("Выключите, если загрузка из интернета запрещена политикой: проверка идёт при запуске программы."));
        layout.Controls.Add(new Label { Height = 16 });

        layout.Controls.Add(Ui.SectionLabel("Пути на этом компьютере"));
        layout.Controls.Add(pathRow("Общий 1CEStart.cfg", Path.Combine(environment.ProgramData1CStartDirectory, "1CEStart.cfg")));
        layout.Controls.Add(pathRow("Каталог данных", environment.DataDirectory));
        layout.Controls.Add(pathRow("Профили пользователей", environment.UsersRoot));
        layout.Controls.Add(pathRow("Права администратора", environment.IsElevated ? "есть" : "НЕТ — запись в ProgramData и профили может не работать"));
        layout.Controls.Add(new Label { Height = 16 });

        layout.Controls.Add(Ui.SectionLabel("Как это работает"));
        layout.Controls.Add(Ui.Hint(
            "1. Программа записывает общий файл списка баз.\n" +
            "2. В общий файл C:\\ProgramData\\1C\\1CEStart\\1CEStart.cfg добавляется строка CommonInfoBases=<путь>.\n" +
            "3. Пользователи после перезапуска 1С видят базы в окне запуска.\n" +
            "4. При включённой опции базы также дописываются в личные ibases.v8i профилей.\n\n" +
            "На сервере терминалов запускайте программу от имени администратора. Для парка компьютеров используйте config.json через групповую политику или установку."));

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(16, 8, 16, 12),
            BackColor = Theme.CardBack,
        };
        var cancel = Ui.Button("Отмена", onClick: (_, _) => { DialogResult = DialogResult.Cancel; Close(); });
        var ok = Ui.PrimaryButton("Применить");
        ok.Click += (_, _) => save();
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        Controls.Add(buttons);
    }

    private void save()
    {
        var fileName = fileNameBox.Text.Trim();
        if (fileName.Length == 0 || fileName.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0)
        {
            MessageBox.Show(this, "Имя файла задано неверно: уберите кавычки и служебные символы.", "Настройки",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!fileName.EndsWith(".v8i", StringComparison.OrdinalIgnoreCase))
        {
            fileName += ".v8i";
        }

        config.CommonListFileName = fileName;
        config.CommonListEncoding = encodingBox.SelectedIndex == 0 ? "Utf8Bom" : "Utf8NoBom";
        config.ManageCommonFile = manageCheck.Checked;
        config.UpdateUserProfiles = usersCheck.Checked;
        config.CreateBackups = backupCheck.Checked;
        config.RemoveDuplicateBases = dedupeCheck.Checked;
        config.CheckForUpdates = updateCheck.Checked;
        DialogResult = DialogResult.OK;
        Close();
    }

    private static Control pathRow(string label, string value)
    {
        var panel = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Margin = new Padding(0, 0, 0, 6) };
        panel.Controls.Add(new Label
        {
            Text = label,
            AutoSize = true,
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = Theme.TextSecondary,
        });
        panel.Controls.Add(new Label
        {
            Text = value,
            AutoSize = true,
            Font = new Font("Consolas", 9f),
            ForeColor = Theme.TextPrimary,
        });
        return panel;
    }
}
