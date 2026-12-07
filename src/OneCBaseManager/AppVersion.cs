using System.Reflection;

namespace OneCBaseManager;

/// <summary>Версия программы для заголовка окна и ключа --version.</summary>
internal static class AppVersion
{
    /// <summary>Например, «1.0.0» или «1.0.0+42» (номер сборки CI).</summary>
    public static string Display { get; } = buildDisplay();

    private static string buildDisplay()
    {
        var assembly = typeof(AppVersion).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informational))
        {
            // CI передаёт «1.0.0+<номер сборки>»; версия сборки полезна в заголовке окна.
            return informational!;
        }

        var version = assembly.GetName().Version;
        return version is null ? "неизвестно" : $"{version.Major}.{version.Minor}.{version.Build}";
    }
}
