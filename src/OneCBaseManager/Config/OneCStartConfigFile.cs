using OneCBaseManager.Services;

namespace OneCBaseManager.Config;

/// <summary>
/// Файл настроек программы запуска 1С (1CEStart.cfg), общий для всех пользователей:
/// %ProgramData%\1C\1CEStart\1CEStart.cfg.
/// Формат: строки «Параметр=Значение», по документации 1С — UTF-16LE.
/// Порядок строк сохраняется; правятся только нужные параметры, остальное не трогается.
/// </summary>
public sealed class OneCStartConfigFile
{
    public const string CommonInfoBasesKey = "CommonInfoBases";
    public const string CommonCfgLocationKey = "CommonCfgLocation";

    private readonly List<string> lines = new();

    /// <summary>Кодировка, в которой файл существовал до правки (null — файла не было).</summary>
    private TextEncodingKind? sourceEncoding;

    public static string DefaultPath(IEnvironmentInfo env) =>
        System.IO.Path.Combine(env.ProgramData1CStartDirectory, "1CEStart.cfg");

    public bool Exists { get; private set; }

    public string Path { get; private set; } = string.Empty;

    /// <summary>Кодировка исходного файла (или UTF-16LE, если файла не было).</summary>
    public TextEncodingKind Encoding => sourceEncoding ?? TextEncodingKind.Utf16Le;

    public IReadOnlyList<string> Lines => lines;

    public static OneCStartConfigFile Load(IFileSystem fileSystem, string path)
    {
        var file = new OneCStartConfigFile { Path = path };
        if (!fileSystem.FileExists(path))
        {
            return file;
        }

        file.Exists = true;
        var bytes = fileSystem.ReadAllBytes(path);
        file.sourceEncoding = TextFileFormat.Detect(bytes, out _);
        var text = TextFileFormat.Decode(bytes, file.sourceEncoding.Value);

        var rawLines = TextFileFormat.NormalizeNewLines(text).Split('\n').ToList();
        if (rawLines.Count > 0 && rawLines[^1].Length == 0)
        {
            rawLines.RemoveAt(rawLines.Count - 1);
        }

        // Убираем возможный BOM, попавший внутрь текста.
        if (rawLines.Count > 0 && rawLines[0].StartsWith('\uFEFF'))
        {
            rawLines[0] = rawLines[0][1..];
        }

        file.lines.AddRange(rawLines);
        return file;
    }

    /// <summary>Значения параметра (строк может быть несколько).</summary>
    public List<string> GetValues(string key) => lines
        .Select(l => TryParse(l, out var k, out var value) ? (Ok: string.Equals(k, key, StringComparison.OrdinalIgnoreCase), Value: value) : (Ok: false, Value: string.Empty))
        .Where(p => p.Ok && p.Value.Length > 0)
        .Select(p => p.Value)
        .ToList();

    /// <summary>
    /// Добавляет значение параметра, если его ещё нет (сравнение путей без учёта регистра).
    /// Возвращает true, если файл изменился.
    /// </summary>
    public bool AddValue(string key, string value)
    {
        if (HasValue(key, value))
        {
            return false;
        }

        lines.Add($"{key}={value}");
        return true;
    }

    /// <summary>Удаляет строки параметра с указанным значением. Возвращает число удалённых.</summary>
    public int RemoveValue(string key, string value) => lines.RemoveAll(l =>
        TryParse(l, out var k, out var v)
        && string.Equals(k, key, StringComparison.OrdinalIgnoreCase)
        && ValuesEqual(v, value));

    /// <summary>
    /// Удаляет все значения параметра, указывающие на файлы внутри каталога (например, на устаревшие
    /// копии нашего общего списка). Возвращает число удалённых строк.
    /// </summary>
    public int RemoveValuesUnder(string key, string directory)
    {
        var dir = PathUtil.Normalize(directory).TrimEnd('\\') + "\\";
        return lines.RemoveAll(l =>
            TryParse(l, out var k, out var v)
            && string.Equals(k, key, StringComparison.OrdinalIgnoreCase)
            && PathUtil.Normalize(v).StartsWith(dir, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Есть ли параметр с таким значением.</summary>
    public bool HasValue(string key, string value) => GetValues(key).Any(v => ValuesEqual(v, value));

    private static bool ValuesEqual(string a, string b) =>
        PathUtil.AreEqual(a.Trim(), b.Trim()) || string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    public string Serialize() => lines.Count == 0 ? string.Empty : string.Join("\n", lines) + "\n";

    /// <summary>
    /// Сохраняет файл. Новый файл и файл в UTF-16 — UTF-16LE с BOM (как требует справка 1С).
    /// Существовавший UTF-8 файл остаётся UTF-8, чтобы не ломать ручные правки администратора.
    /// </summary>
    public void Save(IFileSystem fileSystem, TextEncodingKind? forceEncoding = null)
    {
        var kind = forceEncoding ?? Encoding;
        if (kind is TextEncodingKind.Utf16Be)
        {
            kind = TextEncodingKind.Utf16Le;
        }

        fileSystem.WriteAllBytes(Path, TextFileFormat.Encode(Serialize(), kind));
    }

    private static bool TryParse(string line, out string key, out string value)
    {
        key = string.Empty;
        value = string.Empty;
        var trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith(';') || trimmed.StartsWith('#'))
        {
            return false;
        }

        var index = trimmed.IndexOf('=');
        if (index <= 0)
        {
            return false;
        }

        key = trimmed[..index].Trim();
        value = trimmed[(index + 1)..].Trim();
        return true;
    }
}
