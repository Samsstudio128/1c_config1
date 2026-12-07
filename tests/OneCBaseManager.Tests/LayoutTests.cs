using System.Drawing;
using System.Windows.Forms;
using OneCBaseManager.Config;
using OneCBaseManager.Models;
using OneCBaseManager.Services;
using OneCBaseManager.UI;
using Xunit;

namespace OneCBaseManager.Tests;

/// <summary>
/// Регрессии раскладки интерфейса. Раньше формы собирались на фиксированных
/// X-координатах, а шрифты в пунктах росли вместе с масштабом Windows — кнопки
/// наезжали друг на друга, подписи уходили под соседей, окно не влезало на экран.
///
/// Эти тесты создают настоящие окна и проверяют геометрию. WinForms требует
/// STA-поток, поэтому каждое окно создаётся через <see cref="Sta.Run"/>.
/// </summary>
[Collection("winforms")]
public class LayoutTests
{
    /// <summary>Все дочерние контролы (включая вложенные).</summary>
    private static IEnumerable<Control> descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var nested in descendants(child))
            {
                yield return nested;
            }
        }
    }

    private static void layout(Form form)
    {
        form.CreateControl();
        form.PerformLayout();
        foreach (var control in descendants(form))
        {
            control.PerformLayout();
        }
    }

    private static MainForm newMainForm() =>
        new(new ConfigStore(new FakeEnvironment()), new FakeEnvironment(), "1.2.0");

    [Fact]
    public void MainWindow_BottomButtons_DoNotOverlap()
    {
        var failures = Sta.Run(() =>
        {
            var problems = new List<string>();
            using var form = newMainForm();
            layout(form);

            foreach (var (width, height) in new[] { (1180, 740), (1024, 680), (900, 620) })
            {
                form.Size = new Size(width, height);
                layout(form);

                var bottom = descendants(form)
                    .OfType<FlowLayoutPanel>()
                    .FirstOrDefault(p => p.Dock == DockStyle.Bottom && p.Parent == form);
                if (bottom is null)
                {
                    problems.Add($"Не найдена нижняя панель при {width}×{height}");
                    continue;
                }

                // Не Visible: у не показанной формы оно всегда false (учитывает родителей).
                // Скрытые кнопки (в т.ч. «Обновление») исключены из раскладки и имеют нулевой размер.
                var buttons = descendants(bottom).OfType<Button>()
                    .Where(b => b.Width > 0 && b.Height > 0)
                    .ToList();
                if (buttons.Count < 6)
                {
                    problems.Add($"При {width}×{height} найдено кнопок: {buttons.Count}");
                    continue;
                }

                var items = buttons
                    .Select(b => (b.Text, b.Parent!.RectangleToScreen(b.Bounds)))
                    .ToList();

                for (var i = 0; i < items.Count; i++)
                {
                    for (var j = i + 1; j < items.Count; j++)
                    {
                        var inter = Rectangle.Intersect(items[i].Item2, items[j].Item2);
                        if (inter.Width > 1 && inter.Height > 1)
                        {
                            problems.Add($"При {width}×{height} перекрываются «{items[i].Item1}» и «{items[j].Item1}»");
                        }
                    }
                }

                // Кнопки не должны вылезать за панель.
                var panelScreen = bottom.Parent!.RectangleToScreen(bottom.Bounds);
                foreach (var (text, bounds) in items)
                {
                    if (bounds.Right > panelScreen.Right + 2)
                    {
                        problems.Add($"При {width}×{height} кнопка «{text}» вылезает за панель");
                    }
                }
            }

            return problems;
        });

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void MainWindow_FitsOnSmallScreen()
    {
        var result = Sta.Run(() =>
        {
            using var form = newMainForm();
            form.CreateControl();
            form.PerformLayout();
            UiLayout.FitToWorkingArea(form);
            form.PerformLayout();
            var area = Screen.FromControl(form).WorkingArea;
            return (form.Width, form.Height, form.MinimumSize.Width, form.MinimumSize.Height,
                    area.Width, area.Height);
        });

        var (width, height, minWidth, minHeight, areaWidth, areaHeight) = result;
        Assert.True(width <= areaWidth, $"Ширина окна {width} больше рабочей области {areaWidth}");
        Assert.True(height <= areaHeight, $"Высота окна {height} больше рабочей области {areaHeight}");
        Assert.True(minWidth <= areaWidth, "MinimumSize шире экрана — окно нельзя уменьшить");
        Assert.True(minHeight <= areaHeight, "MinimumSize выше экрана — низ окна обрезается");
    }

    [Fact]
    public void LogHeader_TitleAndClearButton_DoNotOverlap()
    {
        var failures = Sta.Run(() =>
        {
            var problems = new List<string>();
            using var form = newMainForm();
            layout(form);

            var logHeader = descendants(form)
                .OfType<TableLayoutPanel>()
                .FirstOrDefault(h => descendants(h).OfType<Label>().Any(l => l.Text == "Журнал"));
            if (logHeader is null)
            {
                problems.Add("Не найден заголовок журнала");
                return problems;
            }

            var title = descendants(logHeader).OfType<Label>().First(l => l.Text == "Журнал");
            var clear = descendants(logHeader).OfType<Button>().First();
            var a = title.Parent!.RectangleToScreen(title.Bounds);
            var b = clear.Parent!.RectangleToScreen(clear.Bounds);
            var inter = Rectangle.Intersect(a, b);
            if (inter.Width > 1 && inter.Height > 1)
            {
                problems.Add($"«Журнал» и «Очистить» перекрываются: {a} / {b}");
            }

            return problems;
        });

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void DialogForms_FitOnSmallScreen()
    {
        var failures = Sta.Run(() =>
        {
            var problems = new List<string>();
            var report = new PreflightReport();
            report.Add("Проверка", CheckSeverity.Warning, "Пример предупреждения");

            var forms = new List<Form>
            {
                new PreflightForm(report, connectivityChecked: true),
                new SettingsForm(new AppConfig(), new FakeEnvironment()),
                new ImportBasesForm(Array.Empty<InfoBaseEntry>()),
                new UpdateForm(new UpdateInfo("v1.3.0", "1.3.0", "https://example.invalid", "Заметки"), "1.2.0"),
                new ApplyResultForm(new ApplyReport(), dryRun: true, "журнал"),
                new BaseEditForm(null),
                new BaseEditForm(new InfoBaseEntry
                {
                    Name = "Бухгалтерия",
                    Mode = ConnectionMode.Server,
                    Server = "srv-1c",
                    ServerBaseName = "buh",
                }),
            };

            try
            {
                foreach (var form in forms)
                {
                    form.CreateControl();
                    form.PerformLayout();
                    UiLayout.FitToWorkingArea(form);
                    form.PerformLayout();

                    var name = form.GetType().Name;
                    var area = Screen.FromControl(form).WorkingArea;
                    if (form.Width > area.Width)
                    {
                        problems.Add($"{name}: ширина {form.Width} > {area.Width}");
                    }

                    if (form.Height > area.Height)
                    {
                        problems.Add($"{name}: высота {form.Height} > {area.Height}");
                    }

                    if (form.MinimumSize.Width > area.Width || form.MinimumSize.Height > area.Height)
                    {
                        problems.Add($"{name}: MinimumSize {form.MinimumSize} больше экрана {area.Size}");
                    }

                    var buttons = descendants(form).OfType<Button>()
                        .Where(b => b.Width > 0 && b.Height > 0)
                        .ToList();
                    for (var i = 0; i < buttons.Count; i++)
                    {
                        for (var j = i + 1; j < buttons.Count; j++)
                        {
                            var a = buttons[i].Parent!.RectangleToScreen(buttons[i].Bounds);
                            var b = buttons[j].Parent!.RectangleToScreen(buttons[j].Bounds);
                            var inter = Rectangle.Intersect(a, b);
                            if (inter.Width > 1 && inter.Height > 1)
                            {
                                problems.Add($"{name}: кнопки «{buttons[i].Text}» и «{buttons[j].Text}» перекрываются");
                            }
                        }
                    }
                }
            }
            finally
            {
                foreach (var form in forms)
                {
                    form.Dispose();
                }
            }

            return problems;
        });

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void ListColumns_FitNarrowWindow()
    {
        var (total, client) = Sta.Run(() =>
        {
            using var panel = new BasesListPanel(new List<InfoBaseEntry>());
            panel.Size = new Size(700, 400);
            panel.CreateControl();
            panel.PerformLayout();

            var list = Assert.Single(descendants(panel).OfType<ListView>());
            UiLayout.FitColumns(list, 0.04, 0.19, 0.09, 0.27, 0.11, 0.16, 0.14);
            return (list.Columns.Cast<ColumnHeader>().Sum(c => c.Width), list.ClientSize.Width);
        });

        Assert.True(total <= client + 20, $"Колонки ({total}) не влезают в список ({client})");
    }

    [Fact]
    public void SplitterClamp_DoesNotThrow_OnSmallHeight()
    {
        Sta.Run<object?>(() =>
        {
            using var split = new SplitContainer { Orientation = Orientation.Horizontal, Size = new Size(800, 200) };
            split.CreateControl();
            UiLayout.ClampSplitter(split);
            UiLayout.ClampSplitter(split);
            return null;
        });
    }
}
