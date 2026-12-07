using OneCBaseManager.Config;
using OneCBaseManager.Models;

namespace OneCBaseManager.Services;

/// <summary>Итог импорта списка баз из файла *.v8i.</summary>
public sealed class ImportResult
{
    /// <summary>Новые базы (которых ещё нет в конфигурации).</summary>
    public List<InfoBaseEntry> Added { get; } = new();

    /// <summary>Сколько записей уже было в конфигурации (по строке подключения).</summary>
    public List<string> SkippedDuplicates { get; } = new();

    /// <summary>Записи, которые не удалось разобрать.</summary>
    public List<string> SkippedInvalid { get; } = new();

    public int Total => Added.Count + SkippedDuplicates.Count + SkippedInvalid.Count;
}

/// <summary>
/// Импорт списка баз из файла *.v8i (личный ibases.v8i, общий список, «Сохранить ссылку в файл»).
/// Используется кнопкой «Импорт из файла» — быстро перенести уже настроенные базы в программу.
/// </summary>
public static class IBaseImportService
{
    /// <summary>Читает файл и возвращает только новые, корректные базы.</summary>
    public static ImportResult ImportFromFile(IFileSystem fileSystem, string path, IReadOnlyList<InfoBaseEntry> existing)
    {
        var result = new ImportResult();
        if (!fileSystem.FileExists(path))
        {
            result.SkippedInvalid.Add($"Файл не найден: {path}");
            return result;
        }

        var doc = V8iDocument.LoadFromBytes(fileSystem.ReadAllBytes(path), path);
        return Merge(doc.Entries, existing, result);
    }

    /// <summary>Импорт из уже разобранного документа (используется тестами).</summary>
    public static ImportResult ImportFromDocument(V8iDocument doc, IReadOnlyList<InfoBaseEntry> existing)
        => Merge(doc.Entries, existing, new ImportResult());

    private static ImportResult Merge(IEnumerable<InfoBaseEntry> entries, IReadOnlyList<InfoBaseEntry> existing, ImportResult result)
    {
        var knownConnects = new HashSet<string>(
            existing.Select(e => V8iDocument.NormalizeConnect(e.BuildConnect())),
            StringComparer.OrdinalIgnoreCase);
        var knownNames = new HashSet<string>(
            existing.Select(e => (e.Folder ?? string.Empty) + "\\" + e.Name),
            StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries)
        {
            var errors = entry.Validate();
            if (errors.Count > 0)
            {
                result.SkippedInvalid.Add($"{entry.Name}: {string.Join("; ", errors)}");
                continue;
            }

            var connect = V8iDocument.NormalizeConnect(entry.BuildConnect());
            var nameKey = (entry.Folder ?? string.Empty) + "\\" + entry.Name;
            if (knownConnects.Contains(connect) || knownNames.Contains(nameKey))
            {
                result.SkippedDuplicates.Add(entry.Name);
                continue;
            }

            knownConnects.Add(connect);
            knownNames.Add(nameKey);
            result.Added.Add(entry.Clone());
        }

        return result;
    }
}
