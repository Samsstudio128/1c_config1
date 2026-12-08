using OneCBaseManager.Config;

namespace OneCBaseManager.Services;

/// <summary>Что удалось и что не удалось вернуть.</summary>
public sealed class RollbackReport
{
    public List<string> Restored { get; } = new();

    public List<string> Removed { get; } = new();

    public List<string> Skipped { get; } = new();

    public List<string> Errors { get; } = new();

    public bool Success => Errors.Count == 0;

    public int ChangedCount => Restored.Count + Removed.Count;

    public string Summary => Errors.Count > 0
        ? $"возвращено файлов: {ChangedCount}, ошибок: {Errors.Count}"
        : ChangedCount == 0
            ? "файлы уже в исходном состоянии"
            : $"возвращено файлов: {ChangedCount}";
}

/// <summary>
/// Откат последнего применённого изменения: возвращает файлы 1С в состояние
/// «до применения».
///
/// Основа — снимок содержимого, который <see cref="ConfigApplyService"/> сохраняет
/// при каждом применении. Это надёжнее ручного восстановления из .bak: тот лежит
/// рядом с файлом, его легко перепутать с чужим, а снимок относится ровно к тому
/// применению, которое пользователь только что видел в отчёте.
/// </summary>
public sealed class RollbackService
{
    private readonly IFileSystem fileSystem;

    /// <summary>
    /// Вызывается перед записью файла: (путь, новое содержимое). Позволяет сервису
    /// применения сделать резервную копию и учесть откат в отчёте.
    /// </summary>
    private readonly Action<string>? beforeWrite;

    public RollbackService(IFileSystem? fileSystem = null, Action<string>? beforeWrite = null)
    {
        this.fileSystem = fileSystem ?? RealFileSystem.Instance;
        this.beforeWrite = beforeWrite;
    }

    /// <summary>
    /// Есть ли что откатывать. Элементы без снимка содержимого пропускаются:
    /// отчёт мог быть получен от старой версии программы, где снимка ещё не было.
    /// </summary>
    public static bool CanRollback(ApplyReport? report) =>
        report is not null && report.Changes.Any(c => c.ExistedBefore ? c.Before is not null : c.Before is not null || c.After is not null);

    /// <summary>Возвращает файлы из отчёта в состояние до применения.</summary>
    public RollbackReport Rollback(ApplyReport report)
    {
        var result = new RollbackReport();

        // Обратный порядок: если один и тот же файл менялся дважды, побеждает
        // самое раннее состояние «до», а не промежуточное.
        foreach (var change in Enumerable.Reverse(report.Changes))
        {
            try
            {
                RestoreOne(change, result);
            }
            catch (Exception ex)
            {
                result.Errors.Add($"{change.Path}: {ex.Message}");
            }
        }

        return result;
    }

    private void RestoreOne(FileChange change, RollbackReport result)
    {
        // Файла до применения не было — значит его создало применение, удаляем.
        if (!change.ExistedBefore)
        {
            if (fileSystem.FileExists(change.Path))
            {
                beforeWrite?.Invoke(change.Path);
                fileSystem.DeleteFile(change.Path);
                result.Removed.Add(change.Path);
            }
            else
            {
                result.Skipped.Add($"{change.Path}: уже отсутствует");
            }

            return;
        }

        if (change.Before is null)
        {
            result.Skipped.Add($"{change.Path}: состояние «до» неизвестно (применение выполнено старой версией)");
            return;
        }

        if (!fileSystem.FileExists(change.Path))
        {
            // Файл кто-то удалил после применения — восстанавливаем прежнее содержимое.
            beforeWrite?.Invoke(change.Path);
            fileSystem.WriteAllBytes(change.Path, TextFileFormat.Encode(change.Before, TextEncodingKind.Utf8Bom));
            result.Restored.Add(change.Path);
            return;
        }

        var currentBytes = fileSystem.ReadAllBytes(change.Path);
        var currentText = TextFileFormat.ReadText(currentBytes);
        if (string.Equals(currentText, change.Before, StringComparison.Ordinal))
        {
            result.Skipped.Add($"{change.Path}: уже в исходном состоянии");
            return;
        }

        beforeWrite?.Invoke(change.Path);

        // Кодировку сохраняем ту же, что была: 1CEStart.cfg обычно в UTF-16,
        // и запись UTF-8 сделала бы файл нечитаемым для 1С.
        var kind = TextFileFormat.Detect(currentBytes, out _);
        fileSystem.WriteAllBytes(change.Path, TextFileFormat.Encode(change.Before, kind));
        result.Restored.Add(change.Path);
    }
}
