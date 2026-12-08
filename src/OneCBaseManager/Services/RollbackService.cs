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

    /// <summary>
    /// Делать .bak перед перезаписью: откат тоже меняет файлы, и ручные правки,
    /// сделанные после применения, иначе пропали бы безвозвратно.
    /// </summary>
    private readonly bool createBackups;

    public RollbackService(IFileSystem? fileSystem = null, Action<string>? beforeWrite = null, bool createBackups = true)
    {
        this.fileSystem = fileSystem ?? RealFileSystem.Instance;
        this.beforeWrite = beforeWrite;
        this.createBackups = createBackups;
    }

    /// <summary>Копия файла перед откатом: имя с меткой времени, рядом с оригиналом.</summary>
    private void backup(string path)
    {
        beforeWrite?.Invoke(path);

        if (!createBackups || !fileSystem.FileExists(path))
        {
            return;
        }

        try
        {
            var copy = $"{path}.{DateTime.Now:yyyyMMdd-HHmmss}.rollback.bak";
            var counter = 1;
            while (fileSystem.FileExists(copy))
            {
                copy = $"{path}.{DateTime.Now:yyyyMMdd-HHmmss}-{counter++}.rollback.bak";
            }

            fileSystem.CopyFile(path, copy, overwrite: false);
        }
        catch
        {
            // Бэкап не критичен: откат должен выполниться в любом случае.
        }
    }

    /// <summary>
    /// Сколько файлов отчёт действительно позволит вернуть. Отчёт мог прийти от старой
    /// версии программы (снимка «до» нет) или содержать изменения, которые нечего
    /// восстанавливать. Подтверждение отката должно называть это число, а не общее
    /// количество файлов в отчёте: иначе пользователь ждёт возврата всех.
    /// </summary>
    public static int RollbackableCount(ApplyReport? report)
    {
        if (report is null)
        {
            return 0;
        }

        return report.Changes.Count(c =>
        {
            if (!c.ExistedBefore)
            {
                // Созданный файл можно вернуть (удалить), если известен его «после».
                return c.After is not null || c.Before is not null;
            }

            return c.Before is not null;
        });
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
        // Файла до применения не было — его создало применение. Удаляем, но ТОЛЬКО
        // если содержимое всё ещё совпадает с тем, что записала программа.
        // Иначе после применения в файл писали вручную (или другая программа),
        // и удаление стёрло бы чужие данные.
        if (!change.ExistedBefore)
        {
            if (!fileSystem.FileExists(change.Path))
            {
                result.Skipped.Add($"{change.Path}: уже отсутствует");
                return;
            }

            var createdBytes = fileSystem.ReadAllBytes(change.Path);
            var createdText = TextFileFormat.ReadText(createdBytes);
            if (change.After is not null
                && !string.Equals(
                    TextFileFormat.NormalizeNewLines(createdText),
                    TextFileFormat.NormalizeNewLines(change.After),
                    StringComparison.Ordinal))
            {
                result.Skipped.Add(
                    $"{change.Path}: файл изменён после применения — оставлен, чтобы не потерять данные");
                return;
            }

            backup(change.Path);
            fileSystem.DeleteFile(change.Path);
            result.Removed.Add(change.Path);
            return;
        }

        if (change.Before is null)
        {
            result.Skipped.Add($"{change.Path}: состояние «до» неизвестно (применение выполнено старой версией)");
            return;
        }

        if (!fileSystem.FileExists(change.Path))
        {
            // Файл кто-то удалил после применения — восстанавливаем прежнее содержимое
            // в ТОЙ ЖЕ кодировке, что была до применения. Угадывать нельзя:
            // 1CEStart.cfg в UTF-8 1С не прочитает, и базы у пользователей пропадут.
            beforeWrite?.Invoke(change.Path);
            fileSystem.WriteAllBytes(change.Path, TextFileFormat.Encode(change.Before, change.Encoding));
            result.Restored.Add(change.Path);
            return;
        }

        var currentBytes = fileSystem.ReadAllBytes(change.Path);
        var currentText = TextFileFormat.ReadText(currentBytes);
        if (string.Equals(TextFileFormat.NormalizeNewLines(currentText), TextFileFormat.NormalizeNewLines(change.Before), StringComparison.Ordinal))
        {
            result.Skipped.Add($"{change.Path}: уже в исходном состоянии");
            return;
        }

        backup(change.Path);

        // Кодировку сохраняем ту же, что была: 1CEStart.cfg обычно в UTF-16,
        // и запись UTF-8 сделала бы файл нечитаемым для 1С.
        var kind = TextFileFormat.Detect(currentBytes, out _);
        fileSystem.WriteAllBytes(change.Path, TextFileFormat.Encode(change.Before, kind));
        result.Restored.Add(change.Path);
    }
}
