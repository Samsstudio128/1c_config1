using OneCBaseManager.Services;

namespace OneCBaseManager.Tests;

/// <summary>Фиктивное окружение: пути Windows-нотации, не зависят от Linux-агента.</summary>
public sealed class FakeEnvironment : IEnvironmentInfo
{
    public string DataDirectory { get; set; } = @"C:\ProgramData\1CBaseManager";

    public string ProgramData1CStartDirectory { get; set; } = @"C:\ProgramData\1C\1CEStart";

    public string UsersRoot { get; set; } = @"C:\Users";

    public string CurrentUserProfile { get; set; } = @"C:\Users\admin";

    public string CurrentUserAppData1CStartDirectory => PathUtil.Combine(CurrentUserProfile, "AppData\\Roaming\\1C\\1CEStart");

    public string CurrentUserName => "admin";

    public bool IsElevated { get; set; } = true;

    public string ExecutablePath1CStart => @"C:\Program Files\1cv8\common\1cestart.exe";

    /// <summary>Создаёт в фейковой ФС типичные каталоги: ProgramData для 1С, профиль admin и пользователя user.</summary>
    public static FakeEnvironment CreateStandard(out FakeFileSystem fs)
    {
        fs = new FakeFileSystem();
        var env = new FakeEnvironment();
        fs.EnsureDirectory(env.ProgramData1CStartDirectory);
        fs.EnsureDirectory(PathUtil.Combine(env.CurrentUserProfile, "AppData\\Roaming\\1C\\1CEStart"));
        fs.EnsureDirectory(@$"C:\Users\user\AppData\Roaming\1C\1CEStart");
        fs.EnsureDirectory(env.UsersRoot);
        return env;
    }
}
