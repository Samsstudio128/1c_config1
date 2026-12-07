using System.Drawing;
using System.Windows.Forms;

namespace OneCBaseManager.UI;

/// <summary>Цвета, шрифты и фабрики элементов — единый стиль интерфейса.</summary>
internal static class Theme
{
    public static readonly Color Accent = Color.FromArgb(183, 28, 28);
    public static readonly Color AccentDark = Color.FromArgb(142, 0, 0);
    public static readonly Color AccentLight = Color.FromArgb(229, 57, 53);
    public static readonly Color PageBack = Color.FromArgb(245, 246, 248);
    public static readonly Color CardBack = Color.White;
    public static readonly Color Border = Color.FromArgb(224, 224, 224);
    public static readonly Color TextPrimary = Color.FromArgb(33, 33, 33);
    public static readonly Color TextSecondary = Color.FromArgb(97, 97, 97);
    public static readonly Color Success = Color.FromArgb(46, 125, 50);
    public static readonly Color SuccessLight = Color.FromArgb(232, 245, 233);
    public static readonly Color Warning = Color.FromArgb(239, 108, 0);
    public static readonly Color Error = Color.FromArgb(198, 40, 40);
    public static readonly Color InfoBlue = Color.FromArgb(21, 101, 192);
    public static readonly Color LogBack = Color.FromArgb(30, 30, 30);
    public static readonly Color LogText = Color.FromArgb(236, 236, 236);

    public static readonly Font BaseFont = new("Segoe UI", 9.75f);
    public static readonly Font TitleFont = new("Segoe UI Semibold", 16f);
    public static readonly Font SubtitleFont = new("Segoe UI", 10f);
    public static readonly Font SectionFont = new("Segoe UI Semibold", 11f);
    public static readonly Font MonoFont = new("Consolas", 9.5f);
}

/// <summary>Фабрики элементов управления, чтобы окна не дублировали настройки стиля.</summary>
internal static class Ui
{
    public static Button Button(string text, Color? back = null, Color? fore = null, int width = 0, EventHandler? onClick = null)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(14, 7, 14, 7),
            FlatStyle = FlatStyle.Flat,
            BackColor = back ?? Color.White,
            ForeColor = fore ?? Theme.TextPrimary,
            Font = Theme.BaseFont,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
        };

        button.FlatAppearance.BorderColor = back is null ? Theme.Border : (Color)back;
        button.FlatAppearance.MouseOverBackColor = back is null ? Color.FromArgb(238, 238, 238) : ControlPaint.Light((Color)back, 0.1f);
        button.FlatAppearance.MouseDownBackColor = back is null ? Color.FromArgb(224, 224, 224) : ControlPaint.Dark((Color)back, 0.05f);

        if (width > 0)
        {
            button.AutoSize = false;
            button.Width = width;
        }

        if (onClick is not null)
        {
            button.Click += onClick;
        }

        return button;
    }

    public static Button PrimaryButton(string text, EventHandler? onClick = null) =>
        Button(text, Theme.Accent, Color.White, 0, onClick);

    public static Label Label(string text, Font? font = null, Color? color = null) => new()
    {
        Text = text,
        AutoSize = true,
        Font = font ?? Theme.BaseFont,
        ForeColor = color ?? Theme.TextPrimary,
        BackColor = Color.Transparent,
    };

    public static Label Hint(string text) => new()
    {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(560, 0),
        Font = new Font("Segoe UI", 8.75f),
        ForeColor = Theme.TextSecondary,
        BackColor = Color.Transparent,
    };

    public static TextBox TextBox(string text = "", bool readOnly = false) => new()
    {
        Text = text,
        ReadOnly = readOnly,
        Font = Theme.BaseFont,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = readOnly ? Color.FromArgb(245, 245, 245) : Color.White,
    };

    public static CheckBox CheckBox(string text, bool value) => new()
    {
        Text = text,
        Checked = value,
        AutoSize = true,
        Font = Theme.BaseFont,
        ForeColor = Theme.TextPrimary,
        BackColor = Color.Transparent,
    };

    public static Panel Card() => new()
    {
        BackColor = Theme.CardBack,
        Padding = new Padding(16),
    };

    /// <summary>Разделитель-линия.</summary>
    public static Panel Divider() => new()
    {
        Height = 1,
        Dock = DockStyle.Top,
        BackColor = Theme.Border,
    };

    /// <summary>Заголовок группы с линией.</summary>
    public static Label SectionLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = Theme.SectionFont,
        ForeColor = Theme.TextPrimary,
        BackColor = Color.Transparent,
    };
}
