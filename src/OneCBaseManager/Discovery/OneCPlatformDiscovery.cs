using OneCBaseManager.Services;

namespace OneCBaseManager.Discovery;

/// <summary>Найденная установленная версия платформы 1С.</summary>
public sealed record OneCPlatform(string Version, string ExecutablePath, string InstallationDirectory)
{
    public string Display => $"{Version} — {InstallationDirectory}";
}

/// <summary>
/// Поиск установленных платформ 1С: %ProgramFiles%\1cv8\&lt;версия&gt;\bin\1cv8.exe,
/// %ProgramFiles(x86)%\1cv8\..., а также общий запускатель 1cestart.exe.
/// </summary>
public static class OneCPlatformDiscovery
{
    /// <summary>Каталоги, где обычно установлена 1С.</summary>
    public static IEnumerable<string> GetCandidateRoots(IEnvironmentInfo env)
    {
        var roots = new List<string>
        {
            PathUtil.Combine(Path.GetPathRoot(env.ExecutablePath1CStart) ?? @"C:\", @"Program Files\1cv8"),
            PathUtil.Combine(Path.GetPathRoot(env.ExecutablePath1CStart) ?? @"C:\", @"Program Files (x86)\1cv8"),
        };

        return roots.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Версии платформы из каталогов Program Files.</summary>
    public static List<OneCPlatform> Discover(IFileSystem fileSystem, IEnvironmentInfo env)
    {
        var result = new List<OneCPlatform>();

        foreach (var root in GetCandidateRoots(env))
        {
            if (!fileSystem.DirectoryExists(root))
            {
                continue;
            }

            foreach (var dir in fileSystem.EnumerateDirectories(root))
            {
                var version = PathUtil.GetFileName(dir);
                var exe = PathUtil.Combine(dir, "bin\\1cv8.exe");
                if (fileSystem.FileExists(exe))
                {
                    result.Add(new OneCPlatform(version, exe, dir));
                }
            }
        }

        return result
            .GroupBy(p => p.Version, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderByDescending(p => p.Version, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
