using System.Text;
using System.Text.RegularExpressions;
using OneCBaseManager.Models;
using OneCBaseManager.Services;

namespace OneCBaseManager.Config;

/// <summary>
/// Файл списка информационных баз 1С (*.v8i, ibases.v8i).
/// Формат: UTF-8 (обычно с BOM), INI-подобные секции.
/// <code>
/// [Бухгалтерия]
/// Connect=Srvr="srv-1c";Ref="buh";
/// ID=00000000-0000-0000-0000-000000000000
/// OrderInList=16384
/// Folder=/
/// </code>
/// Разбор построчный, сохраняет порядок секций и «чужие» ключи, чтобы не ломать файл пользователя.
/// </summary>
public sealed class V8iDocument
{
    private static readonly Regex SectionPattern = new(@"^\s*\[(?<name>.+)\]\s*$", RegexOptions.Compiled);
    private static readonly Regex PairPattern = new(@"^\s*(?<key>[A-Za-z0-9_\.]+)\s*=(?<value>.*)$", RegexOptions.Compiled);
    // Значение может быть пустым (Srvr="";) — такие записи должны дойти до валидации и быть отклонены,
    // а не превращаться в «прочий тип».
    private static readonly Regex SrvrPattern = new("Srvr\\s*=\\s*\"?(?<v>[^\";]*)\"?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex PortPattern = new(@"Port\s*=\s*""(?<v>[^""]*)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RefPattern = new("Ref\\s*=\\s*\"?(?<v>[^\";]*)\"?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FilePattern = new("File\\s*=\\s*\"?(?<v>[^\";]*)\"?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex IdPattern = new("^(?<v>[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})$", RegexOptions.Compiled);

    /// <summary>Секции файла в исходном порядке.</summary>
    public List<V8iSection> Sections { get; } = new();

    /// <summary>Строки, не входящие ни в одну секцию (комментарии, «хвосты»), в исходном порядке.</summary>
    public List<string> Preamble { get; } = new();

    /// <summary>Кодировка, в которой был прочитан файл (для перезаписи без сюрпризов).</summary>
    public TextEncodingKind Encoding { get; set; } = TextEncodingKind.Utf8Bom;

    /// <summary>Путь к файлу, если документ откуда-то прочитан.</summary>
    public string? SourcePath { get; set; }

    public IReadOnlyList<InfoBaseEntry> Entries => Sections
        .Where(s => s.IsInfoBase && s.Entry is not null)
        .Select(s => s.Entry!)
        .ToList();

    public static V8iDocument Parse(string text, TextEncodingKind encoding = TextEncodingKind.Utf8Bom, string? sourcePath = null)
    {
        var doc = new V8iDocument { Encoding = encoding, SourcePath = sourcePath };
        V8iSection? current = null;

        foreach (var rawLine in TextFileFormat.NormalizeNewLines(text).Split('\n'))
        {
            var line = rawLine.TrimEnd();

            if (line.Trim().Length == 0)
            {
                if (current is null)
                {
                    doc.Preamble.Add(string.Empty);
                }
                else
                {
                    current.TrailingBlankLines++;
                }

                continue;
            }

            var sectionMatch = SectionPattern.Match(line);
            if (sectionMatch.Success)
            {
                current = new V8iSection(sectionMatch.Groups["name"].Value.Trim());
                doc.Sections.Add(current);
                continue;
            }

            var pairMatch = PairPattern.Match(line);
            if (pairMatch.Success)
            {
                if (current is null)
                {
                    // Строка вида «ключ=значение» до первой секции — сохраняем как есть.
                    doc.Preamble.Add(line);
                }
                else
                {
                    current.AddLine(pairMatch.Groups["key"].Value, pairMatch.Groups["value"].Value.Trim());
                }

                continue;
            }

            if (current is null)
            {
                doc.Preamble.Add(line);
            }
            else
            {
                current.RawLines.Add(line);
            }
        }

        foreach (var section in doc.Sections)
        {
            section.BuildEntry(doc.SourcePath);
        }

        return doc;
    }

    public static V8iDocument LoadFromBytes(byte[] bytes, string? sourcePath = null)
    {
        var kind = TextFileFormat.Detect(bytes, out _);
        var text = TextFileFormat.Decode(bytes, kind);
        return Parse(text, kind, sourcePath);
    }

    public static V8iDocument Load(string path) => LoadFromBytes(File.ReadAllBytes(path), path);

    public string Serialize()
    {
        var sb = new StringBuilder();

        foreach (var line in Preamble)
        {
            sb.Append(line).Append('\n');
        }

        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in Sections)
        {
            var name = section.Name;
            if (name.Length == 0)
            {
                // Пустое имя секции потерять нельзя: в файле пользователя могли быть
                // строки «[]» с ключами. Пропуск секции целиком = молчаливая потеря данных.
                // Пишем как есть — 1С такой файл читает, а данные сохраняются.
                sb.Append("[]\n");
                foreach (var line in section.RawLines)
                {
                    sb.Append(line).Append('\n');
                }

                sb.Append('\n', Math.Max(1, section.TrailingBlankLines));
                continue;
            }

            // Имена секций обязаны быть уникальными: 1С теряет дубли.
            if (!usedNames.Add(name))
            {
                var index = 2;
                while (!usedNames.Add($"{name} ({index})"))
                {
                    index++;
                }

                name = $"{name} ({index})";
            }

            sb.Append('[').Append(name).Append("]\n");

            if (section.TryGetLine("Connect", out _))
            {
                sb.Append("Connect=").Append(section.ConnectLine).Append('\n');
            }

            foreach (var line in section.RawLines)
            {
                sb.Append(line).Append('\n');
            }

            sb.Append('\n', Math.Max(1, section.TrailingBlankLines));
        }

        return sb.ToString().TrimEnd() + "\n";
    }

    public void Save(string path, TextEncodingKind? encoding = null)
    {
        var kind = encoding ?? Encoding;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, TextFileFormat.Encode(Serialize(), kind));
    }

    /// <summary>Сохраняет файл через абстракцию файловой системы (используется сервисом и тестами).</summary>
    public void Save(IFileSystem fileSystem, string path, TextEncodingKind? encoding = null)
    {
        var kind = encoding ?? Encoding;
        fileSystem.WriteAllBytes(path, TextFileFormat.Encode(Serialize(), kind));
    }

    /// <summary>
    /// Приводит общий (генерируемый программой) файл к списку баз.
    /// Секции, которые программа не создаёт, по умолчанию удаляются: общий список — управляемый.
    /// </summary>
    public MergeResult ApplyManagedEntries(IReadOnlyList<InfoBaseEntry> entries, bool keepForeignSections)
    {
        var result = new MergeResult();
        var desired = entries.Where(e => e.Enabled).ToList();
        var byKey = new Dictionary<string, InfoBaseEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in desired)
        {
            var key = string.IsNullOrEmpty(entry.Folder) ? entry.Name : entry.Folder + "\\" + entry.Name;
            // Одинаковые имена в одной папке недопустимы — для конфигурации это уже ошибка валидации выше.
            byKey.TryAdd(key, entry);
        }

        var existing = Sections.Where(s => s.IsInfoBase && s.Entry is not null).ToList();
        var matchedSections = new HashSet<V8iSection>();
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Обновляем секции, которые уже есть: имя+папка, иначе ID, иначе Connect.
        foreach (var section in existing)
        {
            var entry = section.Entry!;
            var key = string.IsNullOrEmpty(entry.Folder) ? entry.Name : entry.Folder + "\\" + entry.Name;

            InfoBaseEntry? desiredEntry = null;
            if (byKey.ContainsKey(key))
            {
                desiredEntry = byKey[key];
            }
            else
            {
                // Совпадение по ID или подключению — это ТА ЖЕ база под другим именем:
                // приводим её к имени из конфигурации (переименование в UI).
                // Но в режиме «только дополнять» переименовывать ЧУЖУЮ секцию нельзя:
                // пользователь мог назвать свою базу иначе, и это его выбор.
                // Ищем только записи, которые принадлежат конфигурации (по ID).
                desiredEntry = desired.FirstOrDefault(d => d.Id != Guid.Empty && d.Id == entry.Id);

                if (desiredEntry is null && !keepForeignSections)
                {
                    desiredEntry = desired.FirstOrDefault(d => string.Equals(
                        NormalizeConnect(d.BuildConnect()),
                        NormalizeConnect(entry.BuildConnect()),
                        StringComparison.OrdinalIgnoreCase));
                }
            }

            if (desiredEntry is null || matchedSections.Contains(section))
            {
                continue;
            }

            var oldConnect = section.ConnectLine;
            section.UpdateFrom(desiredEntry);
            matchedSections.Add(section);
            usedIds.Add(desiredEntry.Id.ToString("D"));

            if (!string.Equals(entry.Name, desiredEntry.Name, StringComparison.Ordinal))
            {
                result.Renamed.Add((entry.Name, desiredEntry.Name));
            }

            if (!string.Equals(oldConnect, section.ConnectLine, StringComparison.OrdinalIgnoreCase))
            {
                result.Updated.Add(desiredEntry.Name);
            }
        }

        // 2. Добавляем отсутствующие.
        foreach (var entry in desired)
        {
            var key = string.IsNullOrEmpty(entry.Folder) ? entry.Name : entry.Folder + "\\" + entry.Name;
            var already = Sections.Any(s => s.IsInfoBase && s.Entry is not null && string.Equals(
                string.IsNullOrEmpty(s.Entry!.Folder) ? s.Entry.Name : s.Entry.Folder + "\\" + s.Entry.Name,
                key,
                StringComparison.OrdinalIgnoreCase));

            if (already)
            {
                continue;
            }

            // ID должен быть уникален в пределах файла.
            var effective = entry;
            if (entry.Id == Guid.Empty || usedIds.Contains(entry.Id.ToString("D")))
            {
                effective = entry.Clone();
                effective.Id = Guid.NewGuid();
            }

            usedIds.Add(effective.Id.ToString("D"));
            Sections.Add(V8iSection.FromEntry(effective));
            result.Added.Add(effective.Name);
        }

        // 3. Удаляем лишние секции (если общий файл управляется программой).
        if (!keepForeignSections)
        {
            foreach (var section in existing)
            {
                if (!matchedSections.Contains(section))
                {
                    Sections.Remove(section);
                    result.Removed.Add(section.Entry?.Name ?? section.Name);
                }
            }
        }

        orderEntries();
        return result;

        void orderEntries()
        {
            var desiredOrder = desired.Select(d => d.Name).ToList();
            var ordered = Sections
                .Where(s => s.IsInfoBase)
                .OrderBy(s => indexOf(s, desiredOrder))
                .ThenBy(s => Sections.IndexOf(s))
                .ToList();

            var others = Sections.Where(s => !s.IsInfoBase).ToList();
            Sections.Clear();
            Sections.AddRange(ordered);
            Sections.AddRange(others);

            static int indexOf(V8iSection section, List<string> order)
            {
                var name = section.Entry?.Name ?? section.Name;
                var index = order.FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
                return index < 0 ? int.MaxValue : index;
            }
        }
    }

    /// <summary>
    /// Добавляет в файл «чужие» базы, которых нет в конфигурации (используется для файлов пользователей).
    /// </summary>
    public MergeResult MergeMissingEntries(IReadOnlyList<InfoBaseEntry> entries)
    {
        var result = new MergeResult();
        var usedIds = new HashSet<string>(
            Sections.Where(s => s.Entry is not null && s.Entry.Id != Guid.Empty).Select(s => s.Entry!.Id.ToString("D")),
            StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries.Where(e => e.Enabled))
        {
            var duplicate = Sections.Any(s => s.IsInfoBase && s.Entry is not null && (
                string.Equals(s.Entry.Name, entry.Name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(NormalizeConnect(s.Entry.BuildConnect()), NormalizeConnect(entry.BuildConnect()), StringComparison.OrdinalIgnoreCase)));

            if (duplicate)
            {
                continue;
            }

            var effective = entry;
            if (entry.Id == Guid.Empty || usedIds.Contains(entry.Id.ToString("D")))
            {
                effective = entry.Clone();
                effective.Id = Guid.NewGuid();
            }

            usedIds.Add(effective.Id.ToString("D"));
            Sections.Add(V8iSection.FromEntry(effective));
            result.Added.Add(effective.Name);
        }

        return result;
    }

    /// <summary>
    /// Удаляет из документа базы, которые программе больше не принадлежат пользователю:
    /// совпадают по ID или по строке подключения (тогда имя/папка не важны).
    /// Используется, когда база назначена другим пользователям, а из личного списка
    /// её нужно убрать (именно удалить, а не только перестать дописывать).
    /// </summary>
    public MergeResult RemoveManagedEntries(IReadOnlyList<InfoBaseEntry> entries)
    {
        var result = new MergeResult();
        var ids = new HashSet<Guid>(entries.Where(e => e.Id != Guid.Empty).Select(e => e.Id));
        var connects = new HashSet<string>(
            entries.Select(e => NormalizeConnect(e.BuildConnect())).Where(c => c.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(entries.Select(e => e.Name), StringComparer.OrdinalIgnoreCase);

        var toRemove = Sections
            .Where(s => s.IsInfoBase && s.Entry is not null && isOurs(s.Entry!))
            .ToList();

        foreach (var section in toRemove)
        {
            Sections.Remove(section);
            result.Removed.Add(section.Entry!.Name);
        }

        return result;

        bool isOurs(InfoBaseEntry entry)
        {
            if (entry.Id != Guid.Empty && ids.Contains(entry.Id))
            {
                return true;
            }

            var connect = NormalizeConnect(entry.BuildConnect());
            if (connect.Length > 0 && connects.Contains(connect))
            {
                return true;
            }

            // Имя совпадает, но подключение другое — это уже другая база, не трогаем.
            return false;
        }
    }

    /// <summary>
    /// Убирает дубли: две секции, ведущие к одной базе (одинаковое подключение) или
    /// с одинаковым именем в одной папке. Оставляется первая, остальные удаляются.
    /// Вызывается и для общего файла, и для личных списков пользователей — дубли
    /// в окне запуска 1С выглядят как две одинаковые базы.
    /// </summary>
    public MergeResult RemoveDuplicates()
    {
        var result = new MergeResult();
        var seenConnect = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenKey = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keep = new List<V8iSection>();

        foreach (var section in Sections)
        {
            if (!section.IsInfoBase || section.Entry is null)
            {
                keep.Add(section);
                continue;
            }

            var entry = section.Entry!;
            var connect = NormalizeConnect(entry.BuildConnect());
            var key = (string.IsNullOrEmpty(entry.Folder) ? string.Empty : entry.Folder) + "\\" + entry.Name;

            var duplicateByConnect = connect.Length > 0 && !seenConnect.Add(connect);
            var duplicateByKey = !seenKey.Add(key);

            if (duplicateByConnect || duplicateByKey)
            {
                // Оставляем секцию, которая сама не дубль; текущую отбрасываем.
                result.Removed.Add(entry.Name);
                continue;
            }

            keep.Add(section);
        }

        if (result.Removed.Count > 0)
        {
            Sections.Clear();
            Sections.AddRange(keep);
        }

        return result;
    }

    /// <summary>
    /// Удаляет запись с указанным подключением, даже если имя изменилось
    /// (например, база была «Бухгалтерия (старая)», а теперь не положена пользователю).
    /// </summary>
    public bool RemoveByConnect(string connect)
    {
        var normalized = NormalizeConnect(connect);
        if (normalized.Length == 0)
        {
            return false;
        }

        var sections = Sections
            .Where(s => s.IsInfoBase && s.Entry is not null && NormalizeConnect(s.Entry!.BuildConnect()) == normalized)
            .ToList();

        foreach (var section in sections)
        {
            Sections.Remove(section);
        }

        return sections.Count > 0;
    }

    /// <summary>Удаляет из документа базу по имени и строке подключения.</summary>
    public bool RemoveEntry(InfoBaseEntry entry)
    {
        var section = Sections.FirstOrDefault(s =>
            s.IsInfoBase
            && s.Entry is not null
            && string.Equals(s.Entry.Name, entry.Name, StringComparison.OrdinalIgnoreCase)
            && string.Equals(NormalizeConnect(s.Entry.BuildConnect()), NormalizeConnect(entry.BuildConnect()), StringComparison.OrdinalIgnoreCase));

        return section is not null && Sections.Remove(section);
    }

    /// <summary>
    /// Приводит строку подключения к сравнимому виду.
    ///
    /// Помимо регистра и пробелов убирается явный порт кластера по умолчанию:
    /// «Srvr="srv";Port="1540";Ref="buh";» и «Srvr="srv";Ref="buh";» — это ОДНА база.
    /// Без этого дедупликация не видела повтор и в окне 1С появлялись две строки.
    /// </summary>
    public static string NormalizeConnect(string? connect)
    {
        var value = (connect ?? string.Empty)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .TrimEnd(';')
            .ToLowerInvariant();

        if (value.Length == 0)
        {
            return value;
        }

        // Порт по умолчанию можно не писать — убираем, чтобы сравнение не зависело от формы записи.
        value = Regex.Replace(value, "port\s*=\s*\"?1540\"?\s*;?", string.Empty, RegexOptions.IgnoreCase);

        // Пустые значения не должны мешать: «Srvr="";» и отсутствие Srvr — одно и то же.
        value = Regex.Replace(value, "(srvr|ref|file|port)\s*=\s*\"\"\s*;?", string.Empty, RegexOptions.IgnoreCase);

        return value.TrimEnd(';');
    }

    internal static bool TryParseGuid(string? value, out Guid guid)
    {
        guid = Guid.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var match = IdPattern.Match(value.Trim());
        return match.Success && Guid.TryParse(match.Groups["v"].Value, out guid);
    }

    internal static ConnectionMode ParseConnect(string? connect, out string server, out string serverBase, out string filePath)
    {
        server = string.Empty;
        serverBase = string.Empty;
        filePath = string.Empty;

        if (string.IsNullOrWhiteSpace(connect))
        {
            return ConnectionMode.Other;
        }

        // Наличие Srvr= или Ref= (даже с пустым значением) означает клиент-серверную запись:
        // пустые поля должны отсекаться валидацией, а не превращать базу в «прочий тип».
        var srvMatch = SrvrPattern.Match(connect);
        var refMatch = RefPattern.Match(connect);
        if (srvMatch.Success || refMatch.Success)
        {
            server = srvMatch.Success ? srvMatch.Groups["v"].Value.Trim() : string.Empty;
            serverBase = refMatch.Success ? refMatch.Groups["v"].Value.Trim() : string.Empty;

            // Порт кластера хранится отдельным ключом Port="1541". Без него база
            // с нестандартным портом импортировалась бы с портом по умолчанию и
            // не подключалась. Складываем обратно в «сервер:порт» — так его
            // показывает и карточка базы.
            var portMatch = PortPattern.Match(connect);
            if (portMatch.Success && server.Length > 0)
            {
                var port = portMatch.Groups["v"].Value.Trim();
                if (port.Length > 0 && !server.Contains(':'))
                {
                    server = $"{server}:{port}";
                }
            }

            return ConnectionMode.Server;
        }

        var fileMatch = FilePattern.Match(connect);
        if (fileMatch.Success)
        {
            filePath = fileMatch.Groups["v"].Value.Trim();
            return ConnectionMode.File;
        }

        return ConnectionMode.Other;
    }
}

/// <summary>Одна секция файла *.v8i.</summary>
public sealed class V8iSection
{
    private readonly List<(string Key, string Value)> pairs = new();

    public V8iSection(string name)
    {
        Name = name;
    }

    /// <summary>Имя секции (то, что видит пользователь в списке баз).</summary>
    public string Name { get; set; }

    /// <summary>Строки вида ключ=значение в исходном порядке.</summary>
    public List<string> RawLines { get; } = new();

    public int TrailingBlankLines { get; set; }

    public InfoBaseEntry? Entry { get; private set; }

    public bool IsInfoBase => Entry is not null;

    public string ConnectLine => pairs.FirstOrDefault(p => string.Equals(p.Key, "Connect", StringComparison.OrdinalIgnoreCase)).Value ?? string.Empty;

    public string? Folder => pairs.FirstOrDefault(p => string.Equals(p.Key, "Folder", StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>Меняет папку (Folder) секции, не трогая остальные ключи.</summary>
    public void MoveToFolder(string? folder)
    {
        if (string.IsNullOrEmpty(folder))
        {
            RemoveLine("Folder");
        }
        else
        {
            SetLine("Folder", folder);
        }
    }

    public void AddLine(string key, string value)
    {
        pairs.Add((key, value));

        // Без этого RawLines остаётся пустым после Parse(), и Serialize() запишет
        // только Connect — молча стирая ID, Folder и прочие ключи пользователя.
        RebuildRawLines();
    }

    public bool TryGetLine(string key, out string value)
    {
        var pair = pairs.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
        value = pair.Value ?? string.Empty;
        return pair.Key is not null;
    }

    public void SetLine(string key, string value)
    {
        var index = pairs.FindIndex(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            pairs[index] = (pairs[index].Key, value);
        }
        else
        {
            pairs.Add((key, value));
        }

        RebuildRawLines();
    }

    public void RemoveLine(string key)
    {
        pairs.RemoveAll(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
        RebuildRawLines();
    }

    internal void BuildEntry(string? sourcePath)
    {
        var mode = V8iDocument.ParseConnect(ConnectLine, out var server, out var serverBase, out var filePath);
        if (mode == ConnectionMode.Other && ConnectLine.Trim().Length == 0)
        {
            // Секция без Connect — это не база (например, служебный заголовок или группа).
            Entry = null;
            return;
        }

        var entry = new InfoBaseEntry
        {
            Name = Name,
            Mode = mode,
            Server = server,
            ServerBaseName = serverBase,
            FilePath = filePath,
            Folder = Folder,
            RawConnect = mode == ConnectionMode.Other ? ConnectLine : null,
        };

        if (TryGetLine("ID", out var id) && V8iDocument.TryParseGuid(id, out var guid))
        {
            entry.Id = guid;
        }
        else
        {
            entry.Id = Guid.Empty;
        }

        foreach (var (key, value) in pairs)
        {
            if (key.Equals("Connect", StringComparison.OrdinalIgnoreCase)
                || key.Equals("ID", StringComparison.OrdinalIgnoreCase)
                || key.Equals("Folder", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            entry.Extra[key] = value;
        }

        _ = sourcePath;
        Entry = entry;
    }

    internal void UpdateFrom(InfoBaseEntry entry)
    {
        Name = entry.Name;
        if (entry.Mode == ConnectionMode.Other)
        {
            SetLine("Connect", entry.RawConnect ?? string.Empty);
        }
        else
        {
            SetLine("Connect", entry.BuildConnect());
        }

        SetId(entry.Id, keepExisting: true);
        SetFolder(entry.Folder);

        foreach (var (key, value) in entry.Extra)
        {
            if (key.Equals("Connect", StringComparison.OrdinalIgnoreCase)
                || key.Equals("ID", StringComparison.OrdinalIgnoreCase)
                || key.Equals("Folder", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            SetLine(key, value);
        }

        Entry = entry.Clone();
        Entry.Name = entry.Name;
    }

    internal void SetId(Guid id, bool keepExisting)
    {
        if (keepExisting && TryGetLine("ID", out var current) && V8iDocument.TryParseGuid(current, out _))
        {
            return;
        }

        var effective = id == Guid.Empty ? Guid.NewGuid() : id;
        SetLine("ID", effective.ToString("D"));
    }

    internal void SetFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            RemoveLine("Folder");
        }
        else
        {
            SetLine("Folder", folder);
        }
    }

    public static V8iSection FromEntry(InfoBaseEntry entry)
    {
        var section = new V8iSection(entry.Name);
        section.AddLine("Connect", entry.Mode == ConnectionMode.Other ? entry.RawConnect ?? string.Empty : entry.BuildConnect());
        section.AddLine("ID", (entry.Id == Guid.Empty ? Guid.NewGuid() : entry.Id).ToString("D"));

        if (!string.IsNullOrWhiteSpace(entry.Folder))
        {
            section.AddLine("Folder", entry.Folder!);
        }

        foreach (var (key, value) in entry.Extra)
        {
            if (key.Equals("Connect", StringComparison.OrdinalIgnoreCase)
                || key.Equals("ID", StringComparison.OrdinalIgnoreCase)
                || key.Equals("Folder", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            section.AddLine(key, value);
        }

        section.Entry = entry.Clone();
        section.RebuildRawLines();
        return section;
    }

    private void RebuildRawLines()
    {
        RawLines.Clear();
        foreach (var (key, value) in pairs)
        {
            if (key.Equals("Connect", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            RawLines.Add($"{key}={value}");
        }
    }
}

/// <summary>Результат слияния списка баз.</summary>
public sealed class MergeResult
{
    public List<string> Added { get; } = new();
    public List<string> Updated { get; } = new();
    public List<string> Removed { get; } = new();
    public List<(string OldName, string NewName)> Renamed { get; } = new();

    public bool HasChanges => Added.Count > 0 || Updated.Count > 0 || Removed.Count > 0 || Renamed.Count > 0;

    public string Summary()
    {
        var parts = new List<string>();
        if (Added.Count > 0) parts.Add($"добавлено: {Added.Count}");
        if (Updated.Count > 0) parts.Add($"обновлено: {Updated.Count}");
        if (Removed.Count > 0) parts.Add($"удалено: {Removed.Count}");
        if (Renamed.Count > 0) parts.Add($"переименовано: {Renamed.Count}");
        return parts.Count == 0 ? "без изменений" : string.Join(", ", parts);
    }
}
