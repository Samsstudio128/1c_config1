using System.Drawing;
using System.Windows.Forms;
using OneCBaseManager.Models;
using OneCBaseManager.Services;

namespace OneCBaseManager.UI;

/// <summary>
/// Массовое назначение аудитории сразу нескольким базам.
///
/// Зачем: при 20–50 базах проставлять «кому подключать» по одной карточке — долго
/// и легко ошибиться. Здесь выбираются базы, затем одна аудитория на все.
/// </summary>
internal sealed class BulkAudienceForm : Form
{
    private const string MissingSuffix = " (профиль не найден)";

    private readonly List<InfoBaseEntry> entries;
    private readonly IEnvironmentInfo environment;
    private readonly CheckedListBox basesList = new()
    {
        CheckOnClick = true,
        Dock = DockStyle.Fill,
        IntegralHeight = false,
        Font = Theme.BaseFont,
        BorderStyle = BorderStyle.FixedSingle,
    };

    private readonly RadioButton allRadio = new()
    {
        Text = "Всем пользователям компьютера, включая новых",
        AutoSize = true,
        Checked = true,
        ForeColor = Theme.TextPrimary,
    };

    private readonly RadioButton selectedRadio = new()
    {
        Text = "Только выбранным пользователям",
        AutoSize = true,
        ForeColor = Theme.TextPrimary,
    };

    private readonly CheckedListBox usersList = new()
    {
        CheckOnClick = true,
        Height = 120,
        IntegralHeight = false,
        Font = Theme.BaseFont,
        BorderStyle = BorderStyle.FixedSingle,
        Dock = DockStyle.Top,
        Enabled = false,
    };

    private readonly Label summary = new()
    {
        AutoSize = true,
        MaximumSize = new Size(560, 0),
        Font = new Font("Segoe UI", 8.75f),
        ForeColor = Theme.TextSecondary,
    };

    /// <summary>Сколько баз изменено (для сообщения после закрытия).</summary>
    public int ChangedCount { get; private set; }

    public BulkAudienceForm(IReadOnlyList<InfoBaseEntry> entries, IEnvironmentInfo? environment = null)
    {
        this.entries = entries.ToList();
        this.environment = environment ?? new WindowsEnvironmentInfo();

        UiLayout.Prepare(this);
        Text = "Кому подключать: несколько баз";
        Icon = AppIcon.Value;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(640, 560);
        MinimumSize = new Size(560, 480);
        Font = Theme.BaseFont;
        BackColor = Theme.PageBack;

        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 1,
            Padding = new Padding(18, 16, 18, 8),
            BackColor = Theme.PageBack,
            AutoScroll = true,
        };

        body.Controls.Add(new Label
        {
            Text = "Отметьте базы, которым нужно назначить аудиторию:",
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 10f),
            ForeColor = Theme.TextPrimary,
            Margin = new Padding(0, 0, 0, 6),
        });

        foreach (var entry in this.entries)
        {
            basesList.Items.Add(entry.Name, false);
        }

        body.Controls.Add(new Panel { Height = 8 });
        body.Controls.Add(basesList);
        body.Controls.Add(new Panel { Height = 12 });

        var allOn = Ui.Button("Отметить все", onClick: (_, _) => setAllBases(true));
        var allOff = Ui.Button("Снять все", onClick: (_, _) => setAllBases(false));
        var baseButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        baseButtons.Controls.Add(allOn);
        baseButtons.Controls.Add(allOff);
        body.Controls.Add(baseButtons);

        body.Controls.Add(new Panel { Height = 10 });
        body.Controls.Add(new Label
        {
            Text = "Новая аудитория:",
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 10f),
            ForeColor = Theme.TextPrimary,
            Margin = new Padding(0, 0, 0, 6),
        });

        allRadio.CheckedChanged += (_, _) => updateState();
        selectedRadio.CheckedChanged += (_, _) => updateState();
        body.Controls.Add(allRadio);
        body.Controls.Add(selectedRadio);

        var usersPanel = new Panel { Dock = DockStyle.Top, Height = 150, Margin = new Padding(24, 4, 0, 0) };
        usersList.Height = 120;
        var refresh = Ui.Button("Обновить список", onClick: (_, _) => loadUsers());
        var usersButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false };
        usersButtons.Controls.Add(refresh);
        usersButtons.Controls.Add(Ui.Button("Отметить всех", onClick: (_, _) => setAllUsers(true)));
        usersButtons.Controls.Add(Ui.Button("Снять всех", onClick: (_, _) => setAllUsers(false)));
        usersPanel.Controls.Add(usersList);
        usersPanel.Controls.Add(usersButtons);
        body.Controls.Add(usersPanel);

        summary.Margin = new Padding(0, 10, 0, 0);
        body.Controls.Add(summary);
        Controls.Add(body);

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(16, 8, 16, 14),
            BackColor = Theme.CardBack,
        };

        var apply = Ui.PrimaryButton("Применить к выбранным", onClick: (_, _) => applyChanges());
        var cancel = Ui.Button("Отмена", onClick: (_, _) => DialogResult = DialogResult.Cancel);
        bottom.Controls.Add(apply);
        bottom.Controls.Add(cancel);
        Controls.Add(bottom);

        AcceptButton = apply;
        CancelButton = cancel;

        loadUsers();
        updateState();
    }

    private void setAllBases(bool value)
    {
        for (var i = 0; i < basesList.Items.Count; i++)
        {
            basesList.SetItemChecked(i, value);
        }

        updateState();
    }

    private void setAllUsers(bool value)
    {
        for (var i = 0; i < usersList.Items.Count; i++)
        {
            usersList.SetItemChecked(i, value);
        }

        updateState();
    }

    private void loadUsers()
    {
        var previously = checkedUsers();
        usersList.BeginUpdate();
        usersList.Items.Clear();
        try
        {
            var service = new ConfigApplyService(RealFileSystem.Instance, environment);
            var names = service.DiscoverUserProfiles()
                .Select(PathUtil.GetFileName)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var name in names)
            {
                usersList.Items.Add(name, previously.Contains(name, StringComparer.OrdinalIgnoreCase));
            }

            // Отмеченных, но отсутствующих сейчас пользователей не теряем: их профиль
            // может быть отключён или недоступен, а база должна остаться им назначенной.
            foreach (var missing in previously.Where(p => !names.Contains(p, StringComparer.OrdinalIgnoreCase)))
            {
                usersList.Items.Add(missing + MissingSuffix, true);
            }
        }
        finally
        {
            usersList.EndUpdate();
        }
    }

    private List<string> checkedUsers() =>
        usersList.CheckedItems.Cast<object>()
            .Select(o => o.ToString() ?? string.Empty)
            .Select(s => s.EndsWith(MissingSuffix, StringComparison.Ordinal)
                ? s[..^MissingSuffix.Length]
                : s)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private void updateState()
    {
        usersList.Enabled = selectedRadio.Checked;

        var selectedBases = basesList.CheckedItems.Count;
        var users = selectedRadio.Checked ? checkedUsers().Count : 0;
        summary.ForeColor = selectedRadio.Checked && users == 0 ? Theme.Error : Theme.TextSecondary;
        summary.Text = selectedBases == 0
            ? "Отметьте хотя бы одну базу."
            : selectedRadio.Checked && users == 0
                ? $"Баз отмечено: {selectedBases}. Отметьте хотя бы одного пользователя — иначе базу не получит никто."
                : $"Баз отмечено: {selectedBases}. Аудитория: "
                  + (allRadio.Checked ? "все пользователи (включая новых)." : $"выбранные пользователи ({users}).");
    }

    private void applyChanges()
    {
        if (basesList.CheckedItems.Count == 0)
        {
            MessageBox.Show(this, "Отметьте хотя бы одну базу.", "Массовое изменение",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (selectedRadio.Checked && checkedUsers().Count == 0)
        {
            MessageBox.Show(this,
                "Выбрано «только выбранным пользователям», но не отмечен ни один.\n"
                + "Такая база не попадёт ни к кому, а проверка конфигурации не даст её применить.",
                "Массовое изменение", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var chosen = new HashSet<string>(
            basesList.CheckedItems.Cast<object>().Select(o => o.ToString() ?? string.Empty),
            StringComparer.OrdinalIgnoreCase);

        var users = checkedUsers();
        var count = 0;
        foreach (var entry in entries.Where(e => chosen.Contains(e.Name)))
        {
            entry.Audience = allRadio.Checked ? BaseAudience.AllUsers : BaseAudience.SelectedUsers;
            if (allRadio.Checked)
            {
                entry.Users.Clear();
            }
            else
            {
                entry.Users = users.ToList();
            }

            count++;
        }

        ChangedCount = count;
        DialogResult = DialogResult.OK;
        Close();
    }
}
