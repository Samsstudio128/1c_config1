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
/// Кому подключается база.
///
/// Базы из общего списка (CommonInfoBases в общем 1CEStart.cfg) автоматически видны
/// всем пользователям компьютера, включая тех, кто появится позже. Базы, включённые
/// только выбранным пользователям, в общий список не попадают — они дописываются
/// в личные ibases.v8i этих профилей. Это и позволяет выбрать «только этим», а «все,
/// включая новых» — это запись в общий список (по умолчанию).
/// </summary>
public enum BaseAudience
{
    /// <summary>Всем пользователям компьютера, включая новых (общий список + личные настройки).</summary>
    AllUsers = 0,

    /// <summary>Только перечисленным профилям (их личные ibases.v8i и 1CEStart.cfg).</summary>
    SelectedUsers = 1,

    /// <summary>
    /// Только новым пользователям: запись в общий список без правки личных ibases.v8i
    /// существующих. ВАЖНО: общий список видят и существующие пользователи (так работает 1С),
    /// поэтому режим подходит, когда личные списки трогать нельзя.
    /// </summary>
    NewUsersOnly = 2,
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

    /// <summary>Кому подключать базу: всем (в т. ч. новым), выбранным или только новым.</summary>
    public BaseAudience Audience { get; set; } = BaseAudience.AllUsers;

    /// <summary>
    /// Включена ли база для конкретного пользователя (для <see cref="BaseAudience.SelectedUsers"/>).
    /// Хранит имена профилей Windows без пути: «ivanov», «petrov».
    /// </summary>
    public List<string> Users { get; set; } = new();

    /// <summary>База попадает в общий список (видна всем, включая новых пользователей).</summary>
    [JsonIgnore]
    public bool IsCommon => Audience is BaseAudience.AllUsers or BaseAudience.NewUsersOnly;

    /// <summary>База должна быть дописана в личные списки выбранных пользователей.</summary>
    [JsonIgnore]
    public bool IsPersonal => Audience == BaseAudience.SelectedUsers;

    /// <summary>Понятное описание аудитории для подсказок в интерфейсе.</summary>
    [JsonIgnore]
    public string AudienceDisplay => Audience switch
    {
        BaseAudience.AllUsers => "Все пользователи (включая новых)",
        BaseAudience.NewUsersOnly => "Только новые пользователи",
        _ => Users.Count == 0 ? "Выбранные пользователи (не выбрано ни одного)" : "Выбранные: " + string.Join(", ", Users),
    };

    /// <summary>Принадлежит ли база пользователю с указанным профилем.</summary>
    public bool IsVisibleFor(string profileName)
    {
        return Audience switch
        {
            BaseAudience.AllUsers => true,
            BaseAudience.NewUsersOnly => false,
            _ => Users.Any(u => string.Equals(u, profileName, StringComparison.OrdinalIgnoreCase)),
        };
    }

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
            ConnectionMode.Server => BuildServerConnect(),
            _ => RawConnect ?? string.Empty,
        };
    }

    /// <summary>
    /// Клиент-серверное подключение. Порт кластера в 1С — ОТДЕЛЬНЫЙ ключ Port,
    /// а не часть имени сервера: «Srvr="srv-1c:1541"» 1С не понимает и база
    /// не открывается. Администраторы часто пишут порт через двоеточие,
    /// поэтому принимаем оба вида, а в файл всегда пишем правильный.
    /// </summary>
    private string BuildServerConnect()
    {
        var host = (Server ?? string.Empty).Trim();
        var port = string.Empty;

        var colon = host.LastIndexOf(':');
        if (colon > 0 && int.TryParse(host[(colon + 1)..], out var parsedPort) && parsedPort is > 0 and <= 65535)
        {
            port = parsedPort.ToString();
            host = host[..colon];
        }

        // Порт по умолчанию (1540) не пишем: так делает сама 1С, и строка короче.
        if (port.Length > 0 && port != "1540")
        {
            return $"Srvr=\"{host}\";Port=\"{port}\";Ref=\"{ServerBaseName}\";";
        }

        return $"Srvr=\"{host}\";Ref=\"{ServerBaseName}\";";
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

        if (Audience == BaseAudience.SelectedUsers && Users.Count == 0)
        {
            errors.Add("выбрано «только выбранным пользователям», но не отмечен ни один пользователь");
        }

        if (Users.Any(u => string.IsNullOrWhiteSpace(u) || u.IndexOfAny(new[] { '\\', '/', ':', '"' }) >= 0))
        {
            errors.Add("в списке пользователей есть пустое или недопустимое имя профиля");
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
            Audience = Audience,
            Users = new List<string>(Users ?? new List<string>()),
        };
    }
}
