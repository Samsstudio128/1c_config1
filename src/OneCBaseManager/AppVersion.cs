using System.Reflection;
using System.Text.RegularExpressions;

namespace OneCBaseManager;

/// <summary>Версия программы для заголовка окна, ключа --version и подсказок.</summary>
public static class AppVersion
{
    // Версия должна НАЧИНАТЬСЯ с цифры (допускается префикс тега «v»): «v3.4.5», «1.0.0+42».
    // Нельзя искать число где угодно в строке: «1CBaseManager 1.0.0» дал бы «1.0.0» из «1C…»? нет —
    // но «10.5.2» без границ разбиралось бы неверно, а «1.0.0» в середине — тоже.
    private static readonly Regex VersionPattern = new(@"^(?:1CBaseManager\s+)?[vV]?(\d+)\.(\d+)\.(\d+)", RegexOptions.Compiled);

    /// <summary>Например, «1.0.0» или «1.0.0+42» (номер сборки CI).</summary>
    public static string Display => format(Assembly.GetExecutingAssembly());

    /// <summary>Первые три числа («1.0.0») — для сверки с тегом в CI.</summary>
    public static string Semantic => toSemantic(Display);

    /// <summary>Строка запуска ключа --version: только версия, удобно парсить скриптам.</summary>
    public static string CliLine => $"1CBaseManager {Semantic}";

    /// <summary>Полная строка для журнала и интерфейса.</summary>
    public static string FullLine => $"Менеджер баз 1С, версия {Display}";

    /// <summary>Извлекает «major.minor.patch» из произвольной строки версии.</summary>
    public static string ToSemantic(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "0.0.0";
        }

        var match = VersionPattern.Match(raw.Trim());
        return match.Success
            ? $"{match.Groups[1].Value}.{match.Groups[2].Value}.{match.Groups[3].Value}"
            : "0.0.0";
    }

    private static string format(Assembly assembly)
    {
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            return informational!;
        }

        var version = assembly.GetName().Version;
        return version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }

    private static string toSemantic(string display) => ToSemantic(display);
}
