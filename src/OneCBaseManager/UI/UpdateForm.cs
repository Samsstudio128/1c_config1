using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using OneCBaseManager.Services;

namespace OneCBaseManager.UI;

/// <summary>
/// Окно обновления: показывает версию и список изменений, скачивает EXE с прогрессом
/// и перезапускает программу уже новой версией.
/// </summary>
internal sealed class UpdateForm : Form
{
    private readonly UpdateInfo info;
    private readonly string currentVersion;
    private readonly UpdateDownloader downloader;
    private readonly bool is64Bit;

    private readonly Button installButton;
    private readonly Button laterButton;
    private readonly ProgressBar progress;
    private readonly Label statusLabel;

    private DownloadResult? downloaded;
    private CancellationTokenSource? cancellation;
    private bool busy;

    /// <summary>ShowDialog уже вернул управление (окно закрыто программно).</summary>
    private bool dialogShown;

    public UpdateForm(UpdateInfo info, string currentVersion, UpdateDownloader? downloader = null)
    {
        this.info = info;
        this.currentVersion = currentVersion;
        this.downloader = downloader ?? new UpdateDownloader();
        is64Bit = Environment.Is64BitProcess;

        UiLayout.Prepare(this);
        Text = "Доступно обновление";
        Icon = AppIcon.Value;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(660, 540);
        MinimumSize = new Size(540, 420);
        Font = Theme.BaseFont;
        BackColor = Theme.CardBack;
        ShowInTaskbar = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Padding = new Padding(20, 16, 20, 12),
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Ui.AccentStripe(layout);
        Controls.Add(layout);

        layout.Controls.Add(new Label
        {
            Text = $"Версия {info.SemanticVersion} (у вас {currentVersion})",
            Font = new Font("Segoe UI Semibold", 14f),
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
        });

        // Разрядность определяем сами: 32-битная программа не запустит 64-битный файл.
        var architecture = is64Bit ? "64-битная (x64)" : "32-битная (x86)";
        layout.Controls.Add(Ui.Hint(
            $"Скачается файл программы {architecture} — около 66 МБ. После установки программа " +
            "перезапустится сама. Настройки и config.json не затрагиваются."));

        layout.Controls.Add(new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.BaseFont,
            BackColor = Theme.PageBack,
            Text = string.IsNullOrWhiteSpace(info.Notes) ? "Описание изменений не указано." : info.Notes,
        });

        progress = new ProgressBar
        {
            Dock = DockStyle.Top,
            Height = 18,
            Minimum = 0,
            Maximum = 100,
            Style = ProgressBarStyle.Continuous,
            Visible = false,
        };
        layout.Controls.Add(progress);

        statusLabel = Ui.Hint(string.Empty);
        statusLabel.Dock = DockStyle.Top;
        layout.Controls.Add(statusLabel);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 10, 0, 0),
        };
        installButton = Ui.PrimaryButton("Скачать и установить", (_, _) => install());
        // Один обработчик на все состояния: «Позже» закрывает окно, «Отмена» прерывает загрузку.
        // Отдельные подписки копились бы с каждым нажатием и работали непредсказуемо.
        laterButton = Ui.Button("Позже", onClick: (_, _) => onLater());
        buttons.Controls.Add(installButton);
        buttons.Controls.Add(laterButton);
        buttons.Controls.Add(Ui.Button("Страница релиза", onClick: (_, _) => openUrl(info.Url)));
        layout.Controls.Add(buttons);

        AcceptButton = installButton;
        CancelButton = laterButton;
        // Только отменяем: уничтожать источник здесь нельзя — загрузка ещё
        // пользуется его токеном. Освобождает его сам install() в finally,
        // когда загрузка действительно закончилась.
        FormClosing += (_, _) => cancellation?.Cancel();
    }

    /// <summary>Скачивает файл, затем закрывает программу и запускает замену.</summary>
    private async void install()
    {
        if (busy)
        {
            return;
        }

        busy = true;
        var source = new CancellationTokenSource();
        cancellation = source;
        installButton.Enabled = false;
        laterButton.Text = "Отмена";

        try
        {
            statusLabel.Text = "Скачивание…";
            progress.Visible = true;
            // Progress<T> вызывает обработчик через SynchronizationContext, то есть
            // ПОСЛЕ текущего метода. Если окно уже закрыто, контрол уничтожен —
            // присваивание в value бросает ObjectDisposedException в чужом контексте.
            var reporter = new Progress<double>(value =>
            {
                if (!IsDisposed)
                {
                    progress.Value = (int)(value * 100);
                }
            });

            downloaded = await downloader.DownloadAsync(
                info,
                is64Bit,
                AppContext.BaseDirectory,
                reporter,
                source.Token);

            // Окно закрыли во время загрузки (крестик, Esc, Alt+F4): продолжение
            // install() работать с контролами уже не может. Файл докачан — сообщим
            // об этом только в журнал через владельца, окно не трогаем.
            if (IsDisposed || dialogShown)
            {
                return;
            }

            progress.Value = 100;
            statusLabel.Text = downloaded.Trusted
                ? "Файл скачан, SHA256 совпал с официальным. Перезапуск…"
                : "Файл скачан. SHA256 не удалось сверить — установка без проверки. Перезапуск…";

            await Task.Delay(700);
            if (IsDisposed || dialogShown)
            {
                return;
            }

            restartWithNewFile(downloaded.ExePath);
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed)
            {
                resetAfterCancel();
            }
        }
        catch (Exception ex)
        {
            if (IsDisposed || dialogShown)
            {
                // Окно уже закрыто: показывать модальное сообщение поверх главного
                // окна без повода нельзя — пользователь сам закрыл обновление.
                return;
            }

            statusLabel.ForeColor = Theme.Error;
            statusLabel.Text = "Не удалось скачать: " + ex.Message;
            MessageBox.Show(this,
                "Не удалось скачать обновление.\n\n" + ex.Message +
                "\n\nМожно скачать вручную со страницы релиза.",
                "Обновление", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            busy = false;
            installButton.Enabled = true;
            installButton.Text = "Повторить";
            laterButton.Text = "Позже";
        }
        finally
        {
            // Загрузка закончилась (успехом, отменой или ошибкой) — источник больше
            // не нужен никому. Уничтожаем именно свой: при «Повторить» поле уже
            // указывает на новый.
            if (ReferenceEquals(cancellation, source))
            {
                cancellation = null;
            }

            source.Dispose();
        }
    }

    /// <summary>«Позже» закрывает окно; во время загрузки та же кнопка отменяет её.</summary>
    private void onLater()
    {
        if (busy)
        {
            cancellation?.Cancel();
            return;
        }

        if (dialogShown)
        {
            // Во время загрузки DialogResult уже выставлен, поэтому ShowDialog вернул
            // управление, а пользователь продолжал видеть окно. Второй Close() пытается
            // закрыть уже закрытую форму — WinForms бросает исключение из обработчика
            // кнопки, и программа падает с необработанной ошибкой.
            return;
        }

        Close();
    }

    private void resetAfterCancel()
    {
        busy = false;
        installButton.Enabled = true;
        installButton.Text = "Скачать и установить";
        laterButton.Text = "Позже";
        progress.Visible = false;
        statusLabel.ForeColor = Theme.TextSecondary;
        statusLabel.Text = "Скачивание отменено.";
    }

    /// <summary>
    /// Запускает копию программы в служебном режиме и закрывается: работающий exe
    /// Windows перезаписать не даёт, поэтому замену делает отдельный процесс.
    /// </summary>
    private void restartWithNewFile(string downloadedExe)
    {
        var currentExe = Environment.ProcessPath ?? Application.ExecutablePath;

        // Программа может лежать в Program Files: тогда замену не выполнить без прав.
        // Предупреждаем ДО закрытия окна, иначе пользователь останется без обновления
        // и без объяснения, что произошло.
        var directory = Path.GetDirectoryName(currentExe);
        if (string.IsNullOrEmpty(directory) || !canWriteTo(directory))
        {
            statusLabel.ForeColor = Theme.Warning;
            statusLabel.Text = "Файл скачан, но каталог программы защищён от записи.";
            MessageBox.Show(this,
                "Файл обновления скачан:\n" + downloadedExe +
                "\n\nЗаменить программу автоматически нельзя: нет прав на запись в её каталог.\n" +
                "Запустите программу от имени администратора и повторите обновление — " +
                "или замените файл вручную.",
                "Обновление", MessageBoxButtons.OK, MessageBoxIcon.Information);
            busy = false;
            installButton.Enabled = true;
            installButton.Text = "Повторить";
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(currentExe)
            {
                UseShellExecute = true,
                ArgumentList =
                {
                    "--apply-update",
                    "--update-source", downloadedExe,
                    "--update-target", currentExe,
                },
            });
        }
        catch (Exception ex)
        {
            statusLabel.ForeColor = Theme.Error;
            statusLabel.Text = "Не удалось запустить замену: " + ex.Message;
            MessageBox.Show(this,
                "Файл скачан, но запустить замену не удалось:\n" + ex.Message +
                $"\n\nСкачанный файл: {downloadedExe}\nЗамените файл программы вручную.",
                "Обновление", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            busy = false;
            installButton.Enabled = true;
            return;
        }

        // Закрываемся без вопросов: служебный процесс ждёт освобождения файла.
        // Главное окно закроет вызывающий код (MainForm.showUpdate) — здесь только DialogResult.OK,
        // иначе окно закрывалось бы дважды и ShowDialog вернул бы Cancel.
        dialogShown = true;
        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>Можно ли писать в каталог (проверка пробным файлом).</summary>
    private static bool canWriteTo(string directory)
    {
        try
        {
            var probe = Path.Combine(directory, ".write-test-" + Guid.NewGuid().ToString("N"));
            using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                stream.WriteByte(0);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void openUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // не критично
        }
    }
}
