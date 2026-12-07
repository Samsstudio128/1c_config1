using System.Drawing;
using System.Windows.Forms;

namespace OneCBaseManager.UI;

/// <summary>
/// Масштабирование интерфейса под DPI и разрешение экрана.
///
/// Зачем это нужно. Формы в проекте собираются кодом (без конструктора WinForms-дизайнера),
/// поэтому у них не были заданы <see cref="Form.AutoScaleDimensions"/> и
/// <see cref="Form.AutoScaleMode"/>. В результате координаты контролов оставались
/// в «пикселях 96 DPI», а шрифты задаются в пунктах и растут вместе с масштабом Windows
/// (125 %, 150 %). Кнопки становились крупнее, а отступы между ними — нет, и элементы
/// наезжали друг на друга; <c>MinimumSize</c> после масштабирования превышал высоту экрана
/// и низ окна обрезался.
///
/// Решение: включить Dpi-масштабирование (размерности в коде заданы для 96 DPI),
/// подгонять размер окна под рабочую область экрана, а жёсткие координаты заменить
/// раскладками (FlowLayoutPanel/TableLayoutPanel) — тогда при нехватке ширины элементы
/// переносятся на новую строку, а не перекрываются.
/// </summary>
internal static class UiLayout
{
    /// <summary>Размерности форм в коде заданы для 96 DPI (масштаб Windows 100 %).</summary>
    public const int DesignDpi = 96;

    /// <summary>
    /// Включает пропорциональное масштабирование формы и подгонку под экран.
    /// Вызывать первым делом в конструкторе формы, до добавления контролов.
    /// </summary>
    public static void Prepare(Form form)
    {
        form.AutoScaleDimensions = new SizeF(DesignDpi, DesignDpi);
        form.AutoScaleMode = AutoScaleMode.Dpi;

        // Раньше размера окна может не быть: масштабирование происходит при создании
        // handle, и тогда MinimumSize (тоже умноженный на DPI) способен превысить экран.
        form.HandleCreated += (_, _) => FitToWorkingArea(form);
        form.Shown += (_, _) =>
        {
            FitToWorkingArea(form);
            if (form.StartPosition != FormStartPosition.Manual)
            {
                form.StartPosition = form.Owner is null
                    ? FormStartPosition.CenterScreen
                    : FormStartPosition.CenterParent;
            }
        };
    }

    /// <summary>
    /// Не даёт окну вылезти за рабочую область экрана (важно для ноутбуков 1366×768
    /// и для масштаба 150 %, где «дизайнерские» размеры умножаются на 1,5).
    /// </summary>
    public static void FitToWorkingArea(Form form, int margin = 8)
    {
        if (form.IsDisposed || form.WindowState != FormWindowState.Normal)
        {
            return;
        }

        var area = Screen.FromControl(form).WorkingArea;
        var maxWidth = Math.Max(360, area.Width - margin * 2);
        var maxHeight = Math.Max(280, area.Height - margin * 2);

        // MinimumSize масштабируется вместе с формой и может оказаться больше экрана:
        // тогда окно нельзя ни уменьшить, ни показать целиком.
        var minimum = form.MinimumSize;
        if (minimum.Width > maxWidth || minimum.Height > maxHeight)
        {
            form.MinimumSize = new Size(
                Math.Min(minimum.Width, maxWidth),
                Math.Min(minimum.Height, maxHeight));
        }

        var width = Math.Min(form.Width, maxWidth);
        var height = Math.Min(form.Height, maxHeight);
        if (width == form.Width && height == form.Height)
        {
            return;
        }

        form.Size = new Size(
            Math.Max(width, form.MinimumSize.Width),
            Math.Max(height, form.MinimumSize.Height));
        form.Location = new Point(
            area.Left + Math.Max(0, (area.Width - form.Width) / 2),
            area.Top + Math.Max(0, (area.Height - form.Height) / 2));
    }

    /// <summary>
    /// Держит разделитель журнала в допустимых пределах. Если окно уменьшили
    /// (в том числе из-за подгонки под экран), сохранённое положение может стать
    /// недопустимым — присвоение вне диапазона бросает исключение.
    /// </summary>
    public static void ClampSplitter(SplitContainer split, int minPanel1 = 160, int minPanel2 = 96)
    {
        if (split.IsDisposed)
        {
            return;
        }

        var total = split.Height - split.SplitterWidth;
        // Места меньше, чем нужно двум панелям минимум: не трогаем, WinForms сам подстроит.
        if (total <= minPanel1 + minPanel2 || total <= 0)
        {
            return;
        }

        var max = total - minPanel2;
        var value = Math.Min(Math.Max(split.SplitterDistance, minPanel1), max);
        if (value == split.SplitterDistance)
        {
            return;
        }

        try
        {
            split.SplitterDistance = value;
        }
        catch (InvalidOperationException)
        {
            // Размеры ещё не устоялись — не критично.
        }
        catch (ArgumentOutOfRangeException)
        {
            // То же самое: раскладка пересчитается при следующем изменении размера.
        }
    }

    /// <summary>
    /// Распределяет ширину колонок ListView по долям от ширины клиентской области.
    /// Колонки ListView не масштабируются вместе с формой, поэтому на узком экране
    /// фиксированные ширины (34 + 230 + 110 + 380 + …) не помещаются.
    /// </summary>
    public static void FitColumns(ListView list, params double[] shares)
    {
        if (list.IsDisposed || list.Columns.Count == 0 || list.Columns.Count != shares.Length)
        {
            return;
        }

        var available = list.ClientSize.Width;
        if (available <= 0)
        {
            return;
        }

        var total = 0.0;
        foreach (var share in shares)
        {
            total += Math.Max(0.01, share);
        }

        var widths = new int[shares.Length];
        var used = 0;
        for (var i = 0; i < shares.Length - 1; i++)
        {
            widths[i] = Math.Max(40, (int)Math.Round(available * Math.Max(0.01, shares[i]) / total));
            used += widths[i];
        }

        // Последняя колонка забирает остаток — так не остаётся пустой полосы справа.
        widths[^1] = Math.Max(40, available - used - 2);

        list.BeginUpdate();
        try
        {
            for (var i = 0; i < widths.Length; i++)
            {
                list.Columns[i].Width = widths[i];
            }
        }
        finally
        {
            list.EndUpdate();
        }
    }
}
