using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace OneCBaseManager.Models;

/// <summary>Тип подключения информационной базы.</summary>
public enum ConnectionMode
{
    /// <summary>Файловая база: путь к каталогу с файлом 1Cv8.1CD.</summary>
    File = 0,

    /// <summary>Клиент-серверная база: сервер кластера 1С и имя базы на сервере (Ref).</summary>
    Server = 1,

    /// <summary>Прочий тип (веб-сервис и т. п.), строка подключения хранится как есть.</summary>
    Other = 2,
}

/// <summary>
/// Описание одной информационной базы 1С.
/// Именно эти данные попадают в файл списка баз *.v8i:
/// имя секции, Connect=..., ID=... плюс необязательные ключи.
/// </summary>
public sealed class InfoBaseEntry
{
    private static readonly Regex ServerPattern = new(@"^[^\s"";/\\]+(:\d{1,5})?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Название базы в списке запуска 1С (секция в квадратных скобках).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Уникальный идентификатор базы (ID в v8i).</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    public ConnectionMode Mode { get; set; } = ConnectionMode.File;

    /// <summary>Сервер 1С для клиент-серверной базы; допускается порт: srv-1c или srv-1c:1541.</summary>
    public string Server { get; set; } = string.Empty;

    /// <summary>Имя базы на сервере 1С (Ref).</summary>
    public string ServerBaseName { get; set; } = string.Empty;

    /// <summary>Путь к каталогу файловой базы: C:\1c\buh или \\server\share\buh.</summary>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>Необязательная группа в дереве баз (ключ Folder в v8i).</summary>
    public string? Folder { get; set; }

    /// <summary>Строка подключения для неподдерживаемых типов (веб-сервис и др.).</summary>
    public string? RawConnect { get; set; }

    /// <summary>Прочие ключи секции v8i (OrderInList, App, Version и т. п.) — сохраняются как есть.</summary>
    public Dictionary<string, string> Extra { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Выключенная база остаётся в конфигурации, но не записывается в списки 1С.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Комментарий для администратора. Хранится только в config.json, в v8i не пишется.</summary>
    public string? Comment { get; set; }

    [JsonIgnore]
    public string ModeDisplay => Mode switch
    {
        ConnectionMode.File => "Файловая",
        ConnectionMode.Server => "Серверная",
        _ => "Другая",
    };

    [JsonIgnore]
    public string TargetDisplay => Mode switch
    {
        ConnectionMode.File => FilePath,
        ConnectionMode.Server => string.IsNullOrWhiteSpace(Server) ? string.Empty : $"{Server} / {ServerBaseName}",
        _ => RawConnect ?? string.Empty,
    };

    /// <summary>Собирает значение ключа Connect для файла v8i.</summary>
    public string BuildConnect()
    {
        return Mode switch
        {
            ConnectionMode.File => $"File=\"{FilePath}\";",
            ConnectionMode.Server => $"Srvr=\"{Server}\";Ref=\"{ServerBaseName}\";",
            _ => RawConnect ?? string.Empty,
        };
    }

    /// <summary>Проверяет корректность полей. Возвращает список сообщений об ошибках.</summary>
    public List<string> Validate()
    {
        var errors = new List<string>();
        var name = (Name ?? string.Empty).Trim();

        if (name.Length == 0)
        {
            errors.Add("не заполнено название в списке 1С");
        }
        else
        {
            if (name.IndexOfAny(new[] { '[', ']', '\r', '\n' }) >= 0)
            {
                errors.Add("название не должно содержать символы [ ] и переводы строк");
            }

            if (!string.Equals(name, Name, StringComparison.Ordinal))
            {
                errors.Add("название не должно начинаться или заканчиваться пробелом");
            }
        }

        if (Mode == ConnectionMode.File)
        {
            if (string.IsNullOrWhiteSpace(FilePath))
            {
                errors.Add("не указан путь к файловой базе");
            }
            else if (FilePath.IndexOfAny(new[] { '"', '\r', '\n' }) >= 0)
            {
                errors.Add("путь к базе содержит недопустимые символы");
            }
            else if (!IsAbsolutePath(FilePath))
            {
                errors.Add(@"путь к файловой базе должен быть абсолютным: C:\... или \\сервер\папка");
            }
        }
        else if (Mode == ConnectionMode.Server)
        {
            if (string.IsNullOrWhiteSpace(Server))
            {
                errors.Add("не указан сервер 1С");
            }
            else if (!ServerPattern.IsMatch(Server.Trim()))
            {
                errors.Add("адрес сервера указан неверно: ожидается имя или IP, при необходимости с портом (srv-1c или srv-1c:1541)");
            }

            if (string.IsNullOrWhiteSpace(ServerBaseName))
            {
                errors.Add("не указано имя базы на сервере (Ref)");
            }
            else if (ServerBaseName.IndexOfAny(new[] { '"', ';', '\r', '\n' }) >= 0)
            {
                errors.Add("имя базы на сервере не должно содержать кавычки и точку с запятой");
            }
        }
        else if (string.IsNullOrWhiteSpace(RawConnect))
        {
            errors.Add("не задана строка подключения базы");
        }

        return errors;
    }

    /// <summary>Абсолютный путь Windows: диск (C:\...) или UNC (\\сервер\папка).</summary>
    public static bool IsAbsolutePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return path.Length > 2;
        }

        return path.Length >= 3
               && char.IsLetter(path[0])
               && path[1] == ':'
               && (path[2] == '\\' || path[2] == '/');
    }

    /// <summary>Копия записи. Используется при импорте, чтобы не делить объекты между файлами.</summary>
    public InfoBaseEntry Clone()
    {
        return new InfoBaseEntry
        {
            Name = Name,
            Id = Id,
            Mode = Mode,
            Server = Server,
            ServerBaseName = ServerBaseName,
            FilePath = FilePath,
            Folder = Folder,
            RawConnect = RawConnect,
            Extra = new Dictionary<string, string>(Extra, StringComparer.OrdinalIgnoreCase),
            Enabled = Enabled,
            Comment = Comment,
        };
    }
}
