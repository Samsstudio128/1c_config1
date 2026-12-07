using OneCBaseManager.Config;
using OneCBaseManager.Services;

namespace OneCBaseManager.Services;

/// <summary>
/// Хранение конфигурации и журнала.
/// Основной путь: %ProgramData%\1CBaseManager\config.json (один файл для всех пользователей компьютера).
/// Портативный режим: config.json рядом с EXE — имеет приоритет, если существует.
/// </summary>
public sealed class ConfigStore
{
    private readonly IEnvironmentInfo environment;

    public ConfigStore(IEnvironmentInfo? environment = null)
    {
        this.environment = environment ?? new WindowsEnvironmentInfo();
    }

    public string PortablePath => System.IO.Path.Combine(AppContext.BaseDirectory, "config.json");

    public string ProgramDataPath => System.IO.Path.Combine(environment.DataDirectory, "config.json");

    /// <summary>Файл, который используем: портативный, если есть, иначе ProgramData.</summary>
    public string ConfigPath => File.Exists(PortablePath) ? PortablePath : ProgramDataPath;

    public bool IsPortable => File.Exists(PortablePath);

    public AppConfig Load()
    {
        var path = ConfigPath;
        if (!File.Exists(path))
        {
            var created = AppConfig.CreateDefault();
            TrySave(created);
            return created;
        }

        try
        {
            return AppConfig.Load(path);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Не удалось прочитать конфигурацию {path}: {ex.Message}. " +
                "Исправьте файл вручную или удалите его — программа создаст новую конфигурацию.", ex);
        }
    }

    public void Save(AppConfig config) => config.Save(ConfigPath);

    private void TrySave(AppConfig config)
    {
        try
        {
            Save(config);
        }
        catch
        {
            // Нет прав — конфигурация останется в памяти до первого сохранения с правами администратора.
        }
    }

    /// <summary>Копирует текущий config.json в указанный файл (экспорт для рассылки через GPO).</summary>
    public void Export(string destinationPath) => File.Copy(ConfigPath, destinationPath, overwrite: true);

    /// <summary>Импортирует конфигурацию из файла.</summary>
    public AppConfig Import(string sourcePath)
    {
        var config = AppConfig.Load(sourcePath);
        Save(config);
        return config;
    }

    /// <summary>Каталог журнала.</summary>
    public string LogDirectory => System.IO.Path.Combine(environment.DataDirectory, "logs");

    /// <summary>Пишет строку в журнал работы программы (не критично при ошибке).</summary>
    public void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var file = System.IO.Path.Combine(LogDirectory, $"1CBaseManager-{DateTime.Now:yyyyMMdd}.log");
            File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}", System.Text.Encoding.UTF8);
        }
        catch
        {
            // Журнал не должен мешать работе.
        }
    }
}
