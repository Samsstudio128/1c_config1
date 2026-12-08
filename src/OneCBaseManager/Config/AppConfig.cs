using System.Text.Json;
using System.Text.Json.Serialization;
using OneCBaseManager.Models;
using OneCBaseManager.Services;

namespace OneCBaseManager.Config;

/// <summary>
/// Конфигурация программы — единственный источник правды по списку баз.
/// Хранится как JSON рядом с программой в %ProgramData%\1CBaseManager\config.json,
/// поэтому один и тот же файл можно разложить на серверы через групповую политику.
/// </summary>
public sealed class AppConfig
{
    /// <summary>Версия формата конфигурации.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Список информационных баз для подключения.</summary>
    public List<InfoBaseEntry> Bases { get; set; } = new();

    /// <summary>
    /// Имя общего файла списка баз. Кладётся в %ProgramData%\1CBaseManager\1c-lists
    /// и прописывается в 1CEStart.cfg через параметр CommonInfoBases.
    /// </summary>
    public string CommonListFileName { get; set; } = "1CBaseManager.v8i";

    /// <summary>
    /// Обновлять личные файлы пользователей (ibases.v8i и 1CEStart.cfg).
    /// Выключение означает «настраивать только компьютер целиком»: общий список
    /// и общий 1CEStart.cfg пишутся, а профили не трогаются. Персональные базы
    /// (аудитория «только выбранным») в этом случае всё равно применяются —
    /// иначе они не попали бы никуда.
    /// </summary>
    public bool UpdateUserProfiles { get; set; } = true;

    /// <summary>
    /// Удалять дубли баз (одинаковое подключение или одинаковое имя в одной папке)
    /// из общего списка и личных ibases.v8i. Дубли в окне запуска 1С выглядят как
    /// две одинаковые базы, поэтому по умолчанию включено.
    /// </summary>
    public bool RemoveDuplicateBases { get; set; } = true;

    /// <summary>
    /// Управлять общим файлом полностью: удалять из него базы, которых нет в конфигурации.
    /// Если false — общий файл только дополняется.
    /// </summary>
    public bool ManageCommonFile { get; set; } = true;

    /// <summary>
    /// Проверять обновления при запуске и предлагать скачать новую версию.
    /// Отключается в корпоративной сети, где загрузка из интернета запрещена.
    /// </summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Делать резервные копии изменяемых файлов (*.bak с меткой времени).</summary>
    public bool CreateBackups { get; set; } = true;

    /// <summary>Кодировка общего файла списка баз: Utf8 или Utf8Bom.</summary>
    public string CommonListEncoding { get; set; } = "Utf8Bom";

    /// <summary>Последняя операция применения (для журнала).</summary>
    public string? LastAppliedUtc { get; set; }

    /// <summary>Проверяет конфигурацию на ошибки: дубли имён, некорректные поля.</summary>
    public List<string> Validate()
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(CommonListFileName)
            || CommonListFileName.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0)
        {
            errors.Add("Имя общего файла списка баз задано неверно (допустимы буквы, цифры, точка, дефис, подчёркивание).");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<Guid>();
        for (var i = 0; i < Bases.Count; i++)
        {
            var entry = Bases[i];
            var entryErrors = entry.Validate();
            foreach (var error in entryErrors)
            {
                errors.Add($"База «{(string.IsNullOrWhiteSpace(entry.Name) ? $"№{i + 1}" : entry.Name)}»: {error}.");
            }

            var key = (entry.Folder ?? string.Empty) + "\\" + entry.Name;
            if (!names.Add(key))
            {
                errors.Add($"База «{entry.Name}» добавлена дважды — имена в списке должны быть уникальны.");
            }

            if (entry.Id != Guid.Empty && !ids.Add(entry.Id))
            {
                errors.Add($"База «{entry.Name}»: ID {entry.Id} уже используется другой базой. Удалите ID в карточке, чтобы он был создан заново.");
            }
        }

        var enabled = Bases.Where(b => b.Enabled).ToList();
        if (enabled.Count == 0)
        {
            errors.Add("Нет ни одной включённой базы — подключать нечего.");
        }

        return errors;
    }

    /// <summary>Возвращает путь к общему файлу списка баз.</summary>
    public string GetCommonListPath(IEnvironmentInfo env) =>
        Path.Combine(env.DataDirectory, "1c-lists", CommonListFileName);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public static AppConfig FromJson(string json) =>
        JsonSerializer.Deserialize<AppConfig>(json, Options) ?? throw new InvalidOperationException("Файл конфигурации пуст или повреждён.");

    public static AppConfig Load(string path)
    {
        if (!File.Exists(path))
        {
            return CreateDefault();
        }

        var config = FromJson(File.ReadAllText(path));
        config.Normalize();
        return config;
    }

    /// <summary>
    /// Сохраняет конфигурацию атомарно: пишем во временный файл, затем подменяем.
    /// Прямая запись в config.json при обрыве питания/зависании оставляет обрезанный
    /// JSON — программа теряет список баз. С подменой файл всегда либо старый, либо новый.
    /// </summary>
    public void Save(string path)
    {
        Normalize();
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = ToJson();
        var encoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var temp = path + ".tmp";

        try
        {
            File.WriteAllText(temp, json, encoding);

            if (File.Exists(path))
            {
                // File.Replace сохраняет атрибуты и работает на NTFS одной операцией.
                File.Replace(temp, path, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temp, path);
            }
        }
        catch (Exception) when (File.Exists(temp))
        {
            // Запасной путь (сетевой диск, файловая система без Replace):
            // пробуем обычную запись, иначе оставляем как есть и сообщаем наверх.
            try
            {
                File.Copy(temp, path, overwrite: true);
                File.Delete(temp);
            }
            catch
            {
                throw;
            }
        }
        finally
        {
            try
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
            catch
            {
                // Временный файл удалится при следующем сохранении.
            }
        }
    }

    /// <summary>Приводит данные к аккуратному виду после ручного редактирования JSON.</summary>
    public void Normalize()
    {
        Bases ??= new List<InfoBaseEntry>();
        CommonListFileName = string.IsNullOrWhiteSpace(CommonListFileName) ? "1CBaseManager.v8i" : CommonListFileName.Trim();
        if (!CommonListFileName.EndsWith(".v8i", StringComparison.OrdinalIgnoreCase))
        {
            CommonListFileName += ".v8i";
        }

        foreach (var entry in Bases)
        {
            entry.Name = (entry.Name ?? string.Empty).Trim();
            entry.Server = (entry.Server ?? string.Empty).Trim();
            entry.ServerBaseName = (entry.ServerBaseName ?? string.Empty).Trim();
            entry.FilePath = PathUtil.Normalize(entry.FilePath ?? string.Empty);
            entry.Folder = string.IsNullOrWhiteSpace(entry.Folder) ? null : entry.Folder.Trim();
            entry.Extra = new Dictionary<string, string>(entry.Extra ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);

            // Нормализуем аудиторию: имена профилей — без пути и пробелов, без дублей.
            // Старые config.json (без поля) читаются как «всем пользователям».
            entry.Users = (entry.Users ?? new List<string>())
                .Select(u => (u ?? string.Empty).Trim())
                .Where(u => u.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (entry.Audience == BaseAudience.SelectedUsers && entry.Users.Count == 0)
            {
                // Пустой список выбранных — не «никому», а прежнее поведение: всем.
                entry.Audience = BaseAudience.AllUsers;
            }
        }
    }

    /// <summary>Пустая конфигурация с примером (демонстрационная база).</summary>
    public static AppConfig CreateDefault()
    {
        return new AppConfig
        {
            Bases = new List<InfoBaseEntry>
            {
                new()
                {
                    Name = "Пример: серверная база",
                    Mode = ConnectionMode.Server,
                    Server = "srv-1c",
                    ServerBaseName = "buh",
                    Comment = "Замените на реальные данные. Название в списке, сервер и имя базы на сервере.",
                    Enabled = false,
                },
                new()
                {
                    Name = "Пример: файловая база",
                    Mode = ConnectionMode.File,
                    FilePath = @"C:\1C\bases\buh",
                    Comment = "Для файловой базы указывается путь к каталогу, в котором находится файл 1Cv8.1CD.",
                    Enabled = false,
                },
            },
        };
    }
}
