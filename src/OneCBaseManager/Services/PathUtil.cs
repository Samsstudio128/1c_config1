namespace OneCBaseManager.Services;

/// <summary>
/// Работа с путями без привязки к разделителю текущей ОС.
/// Внутри программы все пути Windows-нотации: C:\..., \\server\share, — поэтому
/// сравнение и склейка выполняются вручную (на Linux-агентах тоже).
/// </summary>
public static class PathUtil
{
    /// <summary>
    /// Склеивает части пути через обратный слэш.
    /// Если второй аргумент уже абсолютный (C:\... или \\сервер\...), он возвращается как есть.
    /// </summary>
    public static string Combine(string basePath, string relative)
    {
        if (string.IsNullOrEmpty(basePath))
        {
            return Normalize(relative);
        }

        if (relative.Length > 1 && (relative[1] == ':' || relative.StartsWith(@"\\", StringComparison.Ordinal)))
        {
            return Normalize(relative);
        }

        return Normalize(basePath.TrimEnd('\\', '/') + "\\" + relative.TrimStart('\\', '/'));
    }

    /// <summary>
    /// Приводит путь к единому виду: / → \, убирает двойные разделители (кроме начальных UNC),
    /// убирает завершающий разделитель. Регистр не меняет.
    /// </summary>
    public static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        var p = path.Replace('/', '\\').Trim();
        var isUnc = p.StartsWith(@"\\", StringComparison.Ordinal);
        var prefix = isUnc ? @"\\" : string.Empty;
        if (isUnc)
        {
            p = p[2..];
        }

        while (p.Contains(@"\\", StringComparison.Ordinal))
        {
            p = p.Replace(@"\\", @"\", StringComparison.Ordinal);
        }

        if (p.EndsWith('\\') && p.Length > 1 && !IsDriveRoot(p))
        {
            p = p.TrimEnd('\\');
        }

        return prefix + p;
    }

    /// <summary>Сравнение путей как в Windows: без учёта регистра.</summary>
    public static bool AreEqual(string? a, string? b) =>
        string.Equals(Normalize(a ?? string.Empty), Normalize(b ?? string.Empty), StringComparison.OrdinalIgnoreCase);

    public static bool IsDriveRoot(string path) => path.Length == 3 && char.IsLetter(path[0]) && path[1] == ':' && path[2] == '\\';

    /// <summary>Имя файла из Windows-пути.</summary>
    public static string GetFileName(string path)
    {
        var p = Normalize(path);
        var index = p.LastIndexOf('\\');
        return index >= 0 ? p[(index + 1)..] : p;
    }

    /// <summary>Каталог из Windows-пути.</summary>
    public static string GetDirectoryName(string path)
    {
        var p = Normalize(path);
        var index = p.LastIndexOf('\\');
        if (index <= 0)
        {
            return string.Empty;
        }

        var dir = p[..index];
        return IsDriveRoot(dir + "\\") ? dir : dir;
    }

    /// <summary>Имя Windows-диска (C:) из абсолютного пути или null.</summary>
    public static string? GetDriveRoot(string path)
    {
        var p = Normalize(path);
        return p.Length >= 2 && char.IsLetter(p[0]) && p[1] == ':' ? $"{char.ToUpperInvariant(p[0])}:\\" : null;
    }

    /// <summary>UNC-путь (\\сервер\папка)?</summary>
    public static bool IsUnc(string path) => Normalize(path).StartsWith(@"\\", StringComparison.Ordinal);

    /// <summary>Заменяет недопустимые для имени файла символы — для бэкапов и логов.</summary>
    public static string MakeSafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }).Distinct();
        var chars = value.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var result = new string(chars).Trim();
        return result.Length == 0 ? "file" : (result.Length > 120 ? result[..120] : result);
    }
}
