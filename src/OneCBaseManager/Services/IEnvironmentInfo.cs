namespace OneCBaseManager.Services;

/// <summary>
/// Системное окружение: где лежат данные программы, системные каталоги 1С, кто текущий пользователь.
/// Отдельный интерфейс — чтобы тесты подменяли окружение фиктивным.
/// </summary>
public interface IEnvironmentInfo
{
    /// <summary>Каталог данных программы (по умолчанию C:\ProgramData\1CBaseManager).</summary>
    string DataDirectory { get; }

    /// <summary>Общий конфигурационный каталог программы запуска 1С: %ProgramData%\1C\1CEStart.</summary>
    string ProgramData1CStartDirectory { get; }

    /// <summary>Каталог профилей пользователей: %SystemDrive%\Users.</summary>
    string UsersRoot { get; }

    /// <summary>Профиль текущего пользователя (%APPDATA%\..).</summary>
    string CurrentUserProfile { get; }

    /// <summary>Каталог данных текущего пользователя 1С: %APPDATA%\1C\1CEStart.</summary>
    string CurrentUserAppData1CStartDirectory { get; }

    /// <summary>Имя текущего пользователя Windows.</summary>
    string CurrentUserName { get; }

    /// <summary>Программа запущена с правами администратора.</summary>
    bool IsElevated { get; }

    /// <summary>Версии платформы 1С, найденные на компьютере.</summary>
    string ExecutablePath1CStart { get; }
}

/// <summary>Реальное окружение Windows.</summary>
public sealed class WindowsEnvironmentInfo : IEnvironmentInfo
{
    public WindowsEnvironmentInfo()
    {
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (string.IsNullOrWhiteSpace(programData))
        {
            programData = @"C:\ProgramData";
        }

        DataDirectory = Path.Combine(programData, "1CBaseManager");
        ProgramData1CStartDirectory = Path.Combine(programData, "1C", "1CEStart");
        UsersRoot = Path.GetFullPath(@"C:\Users");
        CurrentUserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        CurrentUserAppData1CStartDirectory = Path.Combine(appData, "1C", "1CEStart");
        CurrentUserName = Environment.UserName;
        IsElevated = CheckElevation();
        ExecutablePath1CStart = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "1cv8", "common", "1cestart.exe");
    }

    public string DataDirectory { get; }

    public string ProgramData1CStartDirectory { get; }

    public string UsersRoot { get; }

    public string CurrentUserProfile { get; }

    public string CurrentUserAppData1CStartDirectory { get; }

    public string CurrentUserName { get; }

    public bool IsElevated { get; }

    public string ExecutablePath1CStart { get; }

    private static bool CheckElevation()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(identity);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
