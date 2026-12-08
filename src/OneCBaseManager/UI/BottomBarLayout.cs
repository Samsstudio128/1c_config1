using System.Drawing;
using System.Windows.Forms;

namespace OneCBaseManager.UI;

/// <summary>
/// Раскладка нижней панели главного окна: строка кнопок сверху, строка статуса снизу.
///
/// Зачем отдельный класс: панель пересчитывает высоту после переноса кнопок
/// (<see cref="FlowLayoutPanel.WrapContents"/>), а изменение высоты снова вызывает
/// Resize — без защиты получилась бы рекурсия. Здесь она исключена флагом.
/// </summary>
internal sealed class BottomBarLayout
{
    private readonly FlowLayoutPanel bar;
    private readonly FlowLayoutPanel actions;
    private readonly Label status;
    private bool applying;

    public BottomBarLayout(FlowLayoutPanel bar, FlowLayoutPanel actions, Label status)
    {
        this.bar = bar;
        this.actions = actions;
        this.status = status;
    }

    /// <summary>Пересчитывает ширину строки кнопок и высоту всей панели.</summary>
    public void Apply()
    {
        if (applying || bar.IsDisposed)
        {
            return;
        }

        applying = true;
        try
        {
            // Внутренние поля панели: 16 слева + 16 справа.
            var width = Math.Max(200, bar.ClientSize.Width - bar.Padding.Horizontal);
            if (actions.Width != width)
            {
                actions.Width = width;
                // При WrapContents смена ширины перекладывает кнопки — просим
                // пересчитать раскладку сразу, не дожидаясь следующего события.
                actions.PerformLayout();
            }

            status.Width = width;

            // Высота строки кнопок зависит от числа рядов после переноса
            // (8 кнопок на узком окне занимают две строки). Без этого второй
            // ряд обрезался, и кнопки выглядели наложенными друг на друга.
            var actionsHeight = Math.Max(44, actions.PreferredSize.Height);
            if (Math.Abs(actions.Height - actionsHeight) > 1)
            {
                actions.Height = actionsHeight;
            }

            // После переноса кнопок строк может стать больше — подгоняем высоту панели,
            // чтобы нижний ряд не обрезался и не отнимал лишнее место у списка баз.
            var needed = actions.Height + status.Height
                         + bar.Padding.Vertical
                         + actions.Margin.Vertical
                         + status.Margin.Vertical;
            var target = Math.Max(60, needed);
            if (Math.Abs(bar.Height - target) > 1)
            {
                bar.Height = target;
            }
        }
        finally
        {
            applying = false;
        }
    }
}
