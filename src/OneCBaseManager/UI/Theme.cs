using System.Drawing;
using System.Windows.Forms;

namespace OneCBaseManager.UI;

/// <summary>Цвета, шрифты и фабрики элементов — единый стиль интерфейса.</summary>
internal static class Theme
{
    // ── Фирменная палитра 1С ────────────────────────────────────────────────
    // Жёлтый #FFDE00 и красный #C81C26 взяты из значка и фирменных цветов 1С.
    // Все пары «текст/фон» проверены на контраст WCAG: мелкий текст — не ниже AA
    // (4.5:1), поэтому читаемость не страдает при масштабе 125–150 %.
    public static readonly Color Accent = Color.FromArgb(200, 28, 38);       // кнопки, выделенная строка
    public static readonly Color AccentDark = Color.FromArgb(154, 20, 28);   // шапка окна
    public static readonly Color AccentLight = Color.FromArgb(228, 60, 60);  // наведение, рамки
    public static readonly Color Yellow = Color.FromArgb(255, 222, 0);       // фирменный жёлтый
    public static readonly Color YellowSoft = Color.FromArgb(255, 244, 199); // мягкая подсветка строк
    public static readonly Color PageBack = Color.FromArgb(252, 248, 238);   // тёплый фон страницы
    public static readonly Color CardBack = Color.White;
    public static readonly Color Border = Color.FromArgb(232, 220, 196);     // тёплый разделитель
    public static readonly Color TextPrimary = Color.FromArgb(43, 33, 32);
    public static readonly Color TextSecondary = Color.FromArgb(110, 96, 92);
    public static readonly Color TextOnDark = Color.White;
    public static readonly Color SubtitleOnDark = Color.FromArgb(255, 226, 170);
    public static readonly Color Success = Color.FromArgb(32, 110, 52);
    public static readonly Color SuccessLight = Color.FromArgb(232, 245, 233);
    public static readonly Color Warning = Color.FromArgb(190, 110, 0);
    public static readonly Color Error = Color.FromArgb(176, 32, 40);
    public static readonly Color InfoBlue = Color.FromArgb(21, 101, 192);
    /// <summary>Фон области диффа (как у листа бумаги, светлее карточки).</summary>
    public static readonly Color DiffBack = Color.White;

    /// <summary>Подсветка удалённой строки в диффе: бледно-красный, текст остаётся читаемым.</summary>
    public static readonly Color ErrorLight = Color.FromArgb(253, 235, 236);

    public static readonly Color LogBack = Color.FromArgb(38, 33, 32);
    public static readonly Color LogText = Color.FromArgb(238, 234, 230);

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
        // Вторичные кнопки при наведении подсвечиваются мягким жёлтым — фирменный акцент 1С.
        button.FlatAppearance.MouseOverBackColor = back is null ? Theme.YellowSoft : ControlPaint.Light((Color)back, 0.1f);
        button.FlatAppearance.MouseDownBackColor = back is null ? Color.FromArgb(250, 232, 160) : ControlPaint.Dark((Color)back, 0.05f);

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

    /// <summary>Главная кнопка: фирменный красный 1С, белый текст (контраст 5.75:1).</summary>
    public static Button PrimaryButton(string text, EventHandler? onClick = null) =>
        Button(text, Theme.Accent, Theme.TextOnDark, 0, onClick);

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

    /// <summary>
    /// Тонкая жёлтая полоса по верхнему краю панели — фирменный акцент 1С.
    /// Рисуется в Paint, а не дочерним элементом: докинг конкурировал бы
    /// с абсолютно позиционированными подписями и сдвигал их при масштабе.
    /// </summary>
    public static void AccentStripe(Control control, int thickness = 4)
    {
        control.Paint += (_, e) =>
        {
            using var brush = new SolidBrush(Theme.Yellow);
            e.Graphics.FillRectangle(brush, 0, 0, control.ClientSize.Width, thickness);
        };
    }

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
