using OneCBaseManager.Config;
using OneCBaseManager.Services;

namespace OneCBaseManager.Tests;

/// <summary>Файловая система в памяти: тесты идут на Linux без Windows-путей.</summary>
public sealed class FakeFileSystem : IFileSystem
{
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Пути, запись в которые должна падать (имитация заблокированного файла,
    /// прав доступа, файла, открытого другой программой).
    /// </summary>
    public HashSet<string> FailWritesFor { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool FileExists(string path) => Files.ContainsKey(PathUtil.Normalize(path));

    public bool DirectoryExists(string path) => Directories.Contains(PathUtil.Normalize(path));

    public byte[] ReadAllBytes(string path) => Files[PathUtil.Normalize(path)];

    public void WriteAllBytes(string path, byte[] bytes)
    {
        var normalized = PathUtil.Normalize(path);
        if (FailWritesFor.Contains(normalized))
        {
            throw new IOException("Файл занят другим процессом: " + normalized);
        }

        Files[normalized] = bytes;
        var dir = PathUtil.GetDirectoryName(normalized);
        while (!string.IsNullOrEmpty(dir))
        {
            Directories.Add(dir);
            dir = PathUtil.GetDirectoryName(dir);
        }
    }

    public void CreateDirectory(string path) => Directories.Add(PathUtil.Normalize(path));

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite)
    {
        var source = PathUtil.Normalize(sourcePath);
        var destination = PathUtil.Normalize(destinationPath);
        if (!Files.ContainsKey(source))
        {
            throw new FileNotFoundException(source);
        }

        if (!overwrite && Files.ContainsKey(destination))
        {
            throw new IOException("Файл уже существует: " + destination);
        }

        Files[destination] = (byte[])Files[source].Clone();
    }

    public void DeleteFile(string path) => Files.Remove(PathUtil.Normalize(path));

    public DateTime GetLastWriteTimeUtc(string path) => DateTime.UtcNow;

    public void SetLastWriteTimeUtc(string path, DateTime value)
    {
    }

    public IEnumerable<string> EnumerateDirectories(string path)
    {
        var normalized = PathUtil.Normalize(path);
        return Directories.Where(d => d.StartsWith(normalized + "\\", StringComparison.OrdinalIgnoreCase) && d[(normalized.Length + 1)..].IndexOf('\\') < 0);
    }

    public IEnumerable<string> EnumerateFiles(string path)
    {
        var normalized = PathUtil.Normalize(path);
        return Files.Keys.Where(f => PathUtil.GetDirectoryName(f).Equals(normalized, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Добавляет каталог и все родительские каталоги.</summary>
    public void EnsureDirectory(string path)
    {
        var dir = PathUtil.Normalize(path);
        while (!string.IsNullOrEmpty(dir))
        {
            Directories.Add(dir);
            dir = PathUtil.GetDirectoryName(dir);
        }
    }

    public string ReadText(string path) => TextFileFormat.ReadText(ReadAllBytes(path));

    public void WriteText(string path, string text) => WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(text));
}
