using OneCBaseManager.Config;
using OneCBaseManager.Models;
using OneCBaseManager.Services;
using Xunit;

namespace OneCBaseManager.Tests;

public class ConfigApplyServiceTests
{
    private static AppConfig ConfigWith(params InfoBaseEntry[] entries)
    {
        var config = new AppConfig
        {
            Bases = entries.ToList(),
            UpdateUserProfiles = true,
            ManageCommonFile = true,
            CommonListFileName = "1CBaseManager.v8i",
        };
        return config;
    }

    private static InfoBaseEntry ServerBase(string name = "Бухгалтерия", string server = "srv-1c", string @ref = "buh") => new()
    {
        Name = name,
        Mode = ConnectionMode.Server,
        Server = server,
        ServerBaseName = @ref,
    };

    [Fact]
    public void Apply_CreatesCommonListAndMachineCfg()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var service = new ConfigApplyService(fs, env);
        var config = ConfigWith(ServerBase());
        config.UpdateUserProfiles = false;

        var report = service.Apply(config);

        Assert.True(report.Success, string.Join("\n", report.Errors));
        Assert.Equal(2, report.Changes.Count);

        var commonList = Path.Combine(env.DataDirectory, "1c-lists", "1CBaseManager.v8i");
        Assert.True(fs.FileExists(commonList));
        Assert.Contains("Srvr=\"srv-1c\";Ref=\"buh\";", fs.ReadText(commonList));

        var machineCfgPath = Path.Combine(env.ProgramData1CStartDirectory, "1CEStart.cfg");
        Assert.True(fs.FileExists(machineCfgPath));
        Assert.Contains("CommonInfoBases=" + commonList, fs.ReadText(machineCfgPath));

        Assert.Equal(0xFF, fs.ReadAllBytes(machineCfgPath)[0]);
    }

    [Fact]
    public void Apply_WritesBothUserProfiles()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var service = new ConfigApplyService(fs, env);
        var config = ConfigWith(ServerBase());

        var report = service.Apply(config);

        var adminList = Path.Combine(env.CurrentUserProfile, @"AppData\Roaming\1C\1CEStart\ibases.v8i");
        var userList = @"C:\Users\user\AppData\Roaming\1C\1CEStart\ibases.v8i";
        var commonList = Path.Combine(env.DataDirectory, "1c-lists", "1CBaseManager.v8i");
        // Общий список подключается каждому профилю, но сама база в личный
        // ibases.v8i не дублируется — иначе в окне 1С было бы две строки.
        Assert.Contains("Srvr=\"srv-1c\";Ref=\"buh\";", fs.ReadText(commonList));
        Assert.False(fs.FileExists(userList) && fs.ReadText(userList).Contains("[Бухгалтерия]"));
        Assert.False(fs.FileExists(adminList) && fs.ReadText(adminList).Contains("[Бухгалтерия]"));

        var userCfg = @"C:\Users\user\AppData\Roaming\1C\1CEStart\1CEStart.cfg";
        Assert.True(fs.FileExists(userCfg));

        // Общий список + машина + личный 1CEStart.cfg для каждого из двух профилей.
        // Личные ibases.v8i не пишутся: общая база в них больше не дублируется.
        Assert.Equal(4, report.Changes.Count);
    }

    [Fact]
    public void Preview_DoesNotWriteFiles()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var service = new ConfigApplyService(fs, env);
        var config = ConfigWith(ServerBase());

        var report = service.Preview(config);

        Assert.True(report.Success);
        Assert.True(report.HasChanges);
        Assert.False(fs.FileExists(Path.Combine(env.DataDirectory, "1c-lists", "1CBaseManager.v8i")));
        Assert.False(fs.FileExists(Path.Combine(env.ProgramData1CStartDirectory, "1CEStart.cfg")));
    }

    [Fact]
    public void Apply_IsIdempotent()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var service = new ConfigApplyService(fs, env);
        var config = ConfigWith(ServerBase());

        service.Apply(config);
        var second = service.Apply(config);

        Assert.True(second.Success);
        Assert.Empty(second.Changes);
    }

    [Fact]
    public void Apply_DoesNotTouchPersonalBases_InUserList()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var userList = @"C:\Users\user\AppData\Roaming\1C\1CEStart\ibases.v8i";
        fs.WriteText(userList, """
            [Личная база]
            Connect=File="C:\personal";
            ID=99999999-9999-9999-9999-999999999999
            """);
        var service = new ConfigApplyService(fs, env);

        var report = service.Apply(ConfigWith(ServerBase()));

        Assert.True(report.Success, string.Join("\n", report.Errors));
        var text = fs.ReadText(userList);

        // Ручная база пользователя сохраняется...
        Assert.Contains("[Личная база]", text);
        // ...а общая «Бухгалтерия» в личный список не дублируется: она приходит
        // из общего списка, иначе в окне 1С было бы две одинаковые строки.
        Assert.DoesNotContain("[Бухгалтерия]", text);
    }

    [Fact]
    public void Apply_DisablingProfileUpdates_LeavesUserLists()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var service = new ConfigApplyService(fs, env);
        var config = ConfigWith(ServerBase());
        config.UpdateUserProfiles = false;

        var report = service.Apply(config);

        Assert.True(report.Success);
        Assert.False(fs.FileExists(@"C:\Users\user\AppData\Roaming\1C\1CEStart\ibases.v8i"));
        Assert.Equal(2, report.Changes.Count); // общий файл + общий 1CEStart.cfg
    }

    [Fact]
    public void Apply_CreatesBackups()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var cfgPath = Path.Combine(env.ProgramData1CStartDirectory, "1CEStart.cfg");
        fs.WriteAllBytes(cfgPath, TextFileFormat.Encode("InstalledLocation=C:\\Program Files\\1cv8\r\n", TextEncodingKind.Utf16Le));
        var service = new ConfigApplyService(fs, env);

        var report = service.Apply(ConfigWith(ServerBase()));

        Assert.True(report.Success);
        var backup = fs.Files.Keys.SingleOrDefault(k => k.StartsWith(cfgPath + ".", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".bak"));
        Assert.NotNull(backup);
    }

    [Fact]
    public void Apply_RemovesObsoleteCommonInfoBasesFromOurFolder()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var cfgPath = Path.Combine(env.ProgramData1CStartDirectory, "1CEStart.cfg");
        var old = "CommonInfoBases=C:\\ProgramData\\1CBaseManager\\1c-lists\\old-name.v8i\r\n";
        fs.WriteAllBytes(cfgPath, TextFileFormat.Encode(old, TextEncodingKind.Utf16Le));
        var service = new ConfigApplyService(fs, env);

        var report = service.Apply(ConfigWith(ServerBase()));

        Assert.True(report.Success);
        var text = fs.ReadText(cfgPath);
        Assert.DoesNotContain("old-name.v8i", text);
        Assert.Contains("1CBaseManager.v8i", text);
    }

    [Fact]
    public void Apply_InvalidConfig_ReturnsErrors_WithoutWriting()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var service = new ConfigApplyService(fs, env);
        var config = ConfigWith(new InfoBaseEntry { Name = "Без сервера", Mode = ConnectionMode.Server });

        var report = service.Apply(config);

        Assert.False(report.Success);
        Assert.NotEmpty(report.Errors);
        Assert.Empty(report.Changes);
        Assert.False(fs.FileExists(Path.Combine(env.DataDirectory, "1c-lists", "1CBaseManager.v8i")));
    }

    [Fact]
    public void Apply_KeepsForeignSectionsInCommonList_WhenNotManaged()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var commonList = Path.Combine(env.DataDirectory, "1c-lists", "1CBaseManager.v8i");
        fs.WriteText(commonList, """
            [Ручная база]
            Connect=File="C:\manual";
            ID=aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa
            """);
        var config = ConfigWith(ServerBase());
        config.ManageCommonFile = false;
        var service = new ConfigApplyService(fs, env);

        var report = service.Apply(config);

        Assert.True(report.Success);
        var text = fs.ReadText(commonList);
        Assert.Contains("[Ручная база]", text);
        Assert.Contains("[Бухгалтерия]", text);
    }

    [Fact]
    public void Apply_NewUserProfile_GetsBasesOnNextRun()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var service = new ConfigApplyService(fs, env);
        service.Apply(ConfigWith(ServerBase()));

        // Появился новый пользователь.
        fs.EnsureDirectory(@"C:\Users\novikov\AppData\Roaming\1C\1CEStart");
        var report = service.Apply(ConfigWith(ServerBase()));

        Assert.True(report.Success);

        // Новый пользователь получает общую базу через общий список: программа
        // прописывает ему в личный 1CEStart.cfg ссылку CommonInfoBases.
        // Копия в ibases.v8i не нужна — иначе в окне 1С было бы две строки.
        var cfg = @"C:\Users\novikov\AppData\Roaming\1C\1CEStart\1CEStart.cfg";
        Assert.True(fs.FileExists(cfg));
        Assert.Contains("CommonInfoBases=", fs.ReadText(cfg));
        Assert.Contains("1CBaseManager.v8i", fs.ReadText(cfg));
    }

    [Fact]
    public void Apply_DisabledBase_NotWritten()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var service = new ConfigApplyService(fs, env);
        var disabled = ServerBase("Отключённая");
        disabled.Enabled = false;

        var report = service.Apply(ConfigWith(ServerBase(), disabled));

        Assert.True(report.Success);
        var commonList = Path.Combine(env.DataDirectory, "1c-lists", "1CBaseManager.v8i");
        Assert.DoesNotContain("Отключённая", fs.ReadText(commonList));
    }
}

public class PathUtilTests
{
    [Theory]
    [InlineData(@"C:\ProgramData\1CBaseManager", @"C:\ProgramData\1CBaseManager\config.json", @"C:\ProgramData\1CBaseManager\config.json")]
    [InlineData(@"\\server\share", @"1c\bases", @"\\server\share\1c\bases")]
    [InlineData(@"C:\", @"lists\a.v8i", @"C:\lists\a.v8i")]
    [InlineData(@"C:\temp", @"C:\lists\a.v8i", @"C:\lists\a.v8i")]
    [InlineData(@"C:\temp", @"\\srv\share\a.v8i", @"\\srv\share\a.v8i")]
    public void Combine_WorksForWindowsPaths(string basePath, string relative, string expected)
    {
        Assert.Equal(expected, PathUtil.Combine(basePath, relative));
    }

    [Fact]
    public void Normalize_RemovesTrailingSlashAndDuplicates()
    {
        Assert.Equal(@"C:\1c\buh", PathUtil.Normalize(@"C:\1c\\buh\"));
        Assert.Equal(@"\\srv\share\buh", PathUtil.Normalize(@"\\srv\share\buh\"));
    }

    [Fact]
    public void GetDirectoryName_WindowsPaths()
    {
        Assert.Equal(@"C:\Users\user\AppData\Roaming\1C\1CEStart", PathUtil.GetDirectoryName(@"C:\Users\user\AppData\Roaming\1C\1CEStart\ibases.v8i"));
        Assert.Equal(@"C:\", PathUtil.GetDriveRoot(@"C:\1C\buh"));
    }

    [Fact]
    public void GetFileName_ReturnsLastSegment()
    {
        Assert.Equal("ibases.v8i", PathUtil.GetFileName(@"C:\Users\user\ibases.v8i"));
        Assert.Equal("cluster.v8i", PathUtil.GetFileName(@"\\srv01\1c-lists\cluster.v8i"));
    }
}

public class InfoBaseEntryTests
{
    [Fact]
    public void Validate_ServerBase_RequiresServerAndRef()
    {
        var entry = new InfoBaseEntry { Name = "База", Mode = ConnectionMode.Server };
        var errors = entry.Validate();
        Assert.Contains(errors, e => e.Contains("сервер"));
        Assert.Contains(errors, e => e.Contains("имя базы на сервере"));
    }

    [Fact]
    public void Validate_ServerWithPort_IsValid()
    {
        var entry = new InfoBaseEntry { Name = "База", Mode = ConnectionMode.Server, Server = "srv-1c:1541", ServerBaseName = "buh" };
        Assert.Empty(entry.Validate());
    }

    [Theory]
    [InlineData(@"C:\1C\buh", true)]
    [InlineData(@"\\server\share\buh", true)]
    [InlineData("relative\\path", false)]
    [InlineData("", false)]
    public void IsAbsolutePath_ChecksWindowsPaths(string path, bool expected)
    {
        Assert.Equal(expected, InfoBaseEntry.IsAbsolutePath(path));
    }

    [Fact]
    public void BuildConnect_FormatsBothModes()
    {
        Assert.Equal("Srvr=\"srv\";Ref=\"buh\";", new InfoBaseEntry { Mode = ConnectionMode.Server, Server = "srv", ServerBaseName = "buh" }.BuildConnect());
        Assert.Equal("File=\"C:\\buh\";", new InfoBaseEntry { Mode = ConnectionMode.File, FilePath = @"C:\buh" }.BuildConnect());
    }
}
