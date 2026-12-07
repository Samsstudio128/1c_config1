using System.Diagnostics;
using System.Windows.Forms;

namespace OneCBaseManager.Services;

/// <summary>Повышение прав: перезапуск программы от имени администратора через UAC.</summary>
public static class ElevationHelper
{
    /// <summary>
    /// Запускает текущий EXE с тем же аргументом и просит UAC. Возвращает true, если запуск инициирован.
    /// </summary>
    public static bool TryRestartElevated(string? arguments = null)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe))
        {
            return false;
        }

        try
        {
            var info = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = arguments ?? string.Empty,
                UseShellExecute = true,
                Verb = "runas",
            };
            Process.Start(info);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Не удалось перезапустить с правами администратора: " + ex.Message +
                "\n\nЗапустите программу вручную: правый щелчок по EXE → «Запуск от имени администратора».",
                "Повышение прав", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }
}
