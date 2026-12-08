namespace OneCBaseManager.Services;

/// <summary>
/// Абстракция над файловой системой. Нужна, чтобы логику применения можно было
/// полноценно протестировать на Linux-агенте без Windows и без прав администратора.
/// </summary>
public interface IFileSystem
{
    bool FileExists(string path);

    bool DirectoryExists(string path);

    byte[] ReadAllBytes(string path);

    void WriteAllBytes(string path, byte[] bytes);

    void CreateDirectory(string path);

    void CopyFile(string sourcePath, string destinationPath, bool overwrite);

    void DeleteFile(string path);

    DateTime GetLastWriteTimeUtc(string path);

    void SetLastWriteTimeUtc(string path, DateTime value);

    IEnumerable<string> EnumerateDirectories(string path);

    IEnumerable<string> EnumerateFiles(string path);
}

/// <summary>Настоящая файловая система Windows.</summary>
public sealed class RealFileSystem : IFileSystem
{
    public static RealFileSystem Instance { get; } = new();

    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    /// <summary>
    /// Запись через временный файл: обрыв питания или сбой диска посреди
    /// File.WriteAllBytes оставили бы обрезанный .v8i — и 1С потеряла бы ВСЕ базы
    /// пользователя. Пишем рядом во «*.new», затем подменяем одним переименованием.
    /// </summary>
    public void WriteAllBytes(string path, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var staged = path + ".new";
        const FileAttributes keep = FileAttributes.Normal;

        try
        {
            File.WriteAllBytes(staged, bytes);

            // File.Move с перезаписью атомарен в пределах тома: читатель видит либо
            // старый файл целиком, либо новый. Атрибуты (только чтение) сохраняем:
            // иначе подмена молча снимала бы защиту с файла.
            if (File.Exists(path))
            {
                var attributes = File.GetAttributes(path) & ~FileAttributes.ReparsePoint;
                File.Move(staged, path, overwrite: true);
                File.SetAttributes(path, attributes == 0 ? keep : attributes);
            }
            else
            {
                File.Move(staged, path);
            }
        }
        catch
        {
            try
            {
                if (File.Exists(staged))
                {
                    File.Delete(staged);
                }
            }
            catch
            {
                // Останется «*.new» рядом — не мешает чтению и перезапишется позже.
            }

            throw;
        }
    }

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void CopyFile(string sourcePath, string destinationPath, bool overwrite)
    {
        var dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.Copy(sourcePath, destinationPath, overwrite);
    }

    public void DeleteFile(string path) => File.Delete(path);

    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    public void SetLastWriteTimeUtc(string path, DateTime value) => File.SetLastWriteTimeUtc(path, value);

    public IEnumerable<string> EnumerateDirectories(string path) => Directory.EnumerateDirectories(path);

    public IEnumerable<string> EnumerateFiles(string path) => Directory.EnumerateFiles(path);
}
