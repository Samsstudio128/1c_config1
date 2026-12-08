using OneCBaseManager.Config;

namespace OneCBaseManager.Services;

/// <summary>Строка различий: тип и текст.</summary>
public sealed record DiffLine(DiffKind Kind, string Text)
{
    /// <summary>Символ для показа: «+», «−», « » и «…» для пропущенных одинаковых строк.</summary>
    public string Prefix => Kind switch
    {
        DiffKind.Added => "+",
        DiffKind.Removed => "−",
        DiffKind.Skipped => "…",
        _ => " ",
    };

    public override string ToString() => Prefix + (Text.Length == 0 ? string.Empty : " " + Text);
}

public enum DiffKind
{
    Same,
    Added,
    Removed,
    Skipped,
}

/// <summary>
/// Построчные различия двух текстов (алгоритм LCS).
///
/// Зачем нужен свой: прежний <c>buildDiff</c> сравнивал строки как множества и терял
/// порядок. Если менялось одно слово в строке, показывались две строки («− старая»,
/// «+ новая») без привязки к месту, а переставленные блоки выглядели как «без изменений».
/// Для подтверждения записи в файлы 1С нужен честный дифф.
/// </summary>
public static class TextDiff
{
    /// <summary>
    /// Сравнивает тексты построчно. Длинные совпадающие участки сворачиваются
    /// в одну строку <see cref="DiffKind.Skipped"/>, чтобы в окне не было сотен
    /// одинаковых строк.
    /// </summary>
    public static IReadOnlyList<DiffLine> Compute(string? before, string? after, int contextLines = 2)
    {
        var oldLines = Split(before);
        var newLines = Split(after);

        // ALGORITHM: LCS (наибольшая общая подпоследовательность) на матрице.
        // Файлы списков баз — сотни строк, поэтому O(n·m) по памяти приемлем,
        // но всё же ограничим: для очень больших файлов сравниваем по «якорям».
        if ((long)oldLines.Length * newLines.Length > 4_000_000)
        {
            return Coarse(oldLines, newLines);
        }

        var lcs = BuildLcs(oldLines, newLines);
        var raw = new List<DiffLine>();
        var i = 0;
        var j = 0;

        foreach (var (oldIndex, newIndex) in lcs)
        {
            while (i < oldIndex)
            {
                raw.Add(new DiffLine(DiffKind.Removed, oldLines[i++]));
            }

            while (j < newIndex)
            {
                raw.Add(new DiffLine(DiffKind.Added, newLines[j++]));
            }

            raw.Add(new DiffLine(DiffKind.Same, oldLines[i]));
            i++;
            j++;
        }

        while (i < oldLines.Length)
        {
            raw.Add(new DiffLine(DiffKind.Removed, oldLines[i++]));
        }

        while (j < newLines.Length)
        {
            raw.Add(new DiffLine(DiffKind.Added, newLines[j++]));
        }

        return Collapse(raw, contextLines);
    }

    /// <summary>
    /// Есть ли содержательные изменения. Сравнение идёт с нормализацией переводов
    /// строк — так же, как в <see cref="Compute"/>: иначе «a\nb» и «a\r\nb» давали
    /// бы «изменения есть» при пустом диффе и заголовке «+0 / −0».
    /// </summary>
    public static bool HasChanges(string? before, string? after) =>
        !string.Equals(Normalize(before), Normalize(after), StringComparison.Ordinal);

    /// <summary>Текст в том же виде, в каком его сравнивает дифф (без хвостового перевода).</summary>
    private static string Normalize(string? text) => string.Join("\n", Split(text));

    private static string[] Split(string? text) =>
        string.IsNullOrEmpty(text)
            ? Array.Empty<string>()
            : TextFileFormat.NormalizeNewLines(text).TrimEnd('\n').Split('\n');

    private static List<(int Old, int New)> BuildLcs(string[] oldLines, string[] newLines)
    {
        var n = oldLines.Length;
        var m = newLines.Length;
        var table = new int[n + 1, m + 1];

        for (var a = n - 1; a >= 0; a--)
        {
            for (var b = m - 1; b >= 0; b--)
            {
                table[a, b] = string.Equals(oldLines[a], newLines[b], StringComparison.Ordinal)
                    ? table[a + 1, b + 1] + 1
                    : Math.Max(table[a + 1, b], table[a, b + 1]);
            }
        }

        var result = new List<(int, int)>();
        var x = 0;
        var y = 0;
        while (x < n && y < m)
        {
            if (string.Equals(oldLines[x], newLines[y], StringComparison.Ordinal))
            {
                result.Add((x, y));
                x++;
                y++;
            }
            else if (table[x + 1, y] >= table[x, y + 1])
            {
                x++;
            }
            else
            {
                y++;
            }
        }

        return result;
    }

    /// <summary>Сворачивает длинные одинаковые участки: оставляет по N строк вокруг изменений.</summary>
    private static List<DiffLine> Collapse(List<DiffLine> raw, int contextLines)
    {
        var keep = new bool[raw.Count];
        for (var index = 0; index < raw.Count; index++)
        {
            if (raw[index].Kind == DiffKind.Same)
            {
                continue;
            }

            var from = Math.Max(0, index - contextLines);
            var to = Math.Min(raw.Count - 1, index + contextLines);
            for (var k = from; k <= to; k++)
            {
                keep[k] = true;
            }
        }

        // Изменений нет — показываем начало файла, чтобы окно не пустовало.
        // Если строк больше трёх, добавляем «…»: иначе выглядит так, будто файл
        // состоит из трёх строк, и непонятно, что остальное не показано.
        if (raw.All(line => line.Kind == DiffKind.Same))
        {
            if (raw.Count <= 3)
            {
                return raw;
            }

            return raw.Take(3).Append(new DiffLine(DiffKind.Skipped, string.Empty)).ToList();
        }

        var result = new List<DiffLine>(raw.Count);
        var skipping = false;
        for (var index = 0; index < raw.Count; index++)
        {
            if (keep[index])
            {
                skipping = false;
                result.Add(raw[index]);
            }
            else if (!skipping)
            {
                skipping = true;
                result.Add(new DiffLine(DiffKind.Skipped, string.Empty));
            }
        }

        return result;
    }

    /// <summary>Грубое сравнение для огромных файлов: только появившиеся и исчезнувшие строки.</summary>
    private static List<DiffLine> Coarse(string[] oldLines, string[] newLines)
    {
        var result = new List<DiffLine>();
        var oldSet = new HashSet<string>(oldLines, StringComparer.Ordinal);
        var newSet = new HashSet<string>(newLines, StringComparer.Ordinal);

        foreach (var line in oldLines)
        {
            if (!newSet.Contains(line))
            {
                result.Add(new DiffLine(DiffKind.Removed, line));
            }
        }

        foreach (var line in newLines)
        {
            if (!oldSet.Contains(line))
            {
                result.Add(new DiffLine(DiffKind.Added, line));
            }
        }

        return result.Count == 0 ? new List<DiffLine> { new(DiffKind.Same, string.Empty) } : result;
    }
}
