using OneCBaseManager.Config;
using OneCBaseManager.Models;
using OneCBaseManager.Services;
using Xunit;

namespace OneCBaseManager.Tests;

/// <summary>
/// Кому подключается база: всем (включая новых), только выбранным пользователям
/// или только новым. Проверяем модель, валидацию и то, что персональные базы
/// не попадают в общий список (иначе их увидели бы все).
/// </summary>
public class BaseAudienceTests
{
    private static InfoBaseEntry serverBase(string name, string refName) => new()
    {
        Name = name,
        Mode = ConnectionMode.Server,
        Server = "srv-1c",
        ServerBaseName = refName,
        Enabled = true,
    };

    [Fact]
    public void Default_IsAllUsers()
    {
        var entry = serverBase("Бухгалтерия", "buh");

        Assert.Equal(BaseAudience.AllUsers, entry.Audience);
        Assert.True(entry.IsCommon);
        Assert.False(entry.IsPersonal);
        Assert.True(entry.IsVisibleFor("кто-угодно"));
    }

    [Fact]
    public void NewUsersOnly_IsCommon_ButNotPersonal()
    {
        var entry = serverBase("Бухгалтерия", "buh");
        entry.Audience = BaseAudience.NewUsersOnly;

        Assert.True(entry.IsCommon);
        Assert.False(entry.IsPersonal);
        // В личный список существующих пользователей не дублируется.
        Assert.False(entry.IsVisibleFor("ivanov"));
    }

    [Fact]
    public void SelectedUsers_VisibleOnlyForThem()
    {
        var entry = serverBase("Зарплата", "zp");
        entry.Audience = BaseAudience.SelectedUsers;
        entry.Users = new List<string> { "ivanov", "petrov" };

        Assert.False(entry.IsCommon);
        Assert.True(entry.IsPersonal);
        Assert.True(entry.IsVisibleFor("ivanov"));
        Assert.True(entry.IsVisibleFor("IVANOV"));   // без учёта регистра
        Assert.True(entry.IsVisibleFor("petrov"));
        Assert.False(entry.IsVisibleFor("sidorov"));
    }

    [Fact]
    public void SelectedUsers_WithoutUsers_IsValidationError()
    {
        var entry = serverBase("Зарплата", "zp");
        entry.Audience = BaseAudience.SelectedUsers;
        entry.Users = new List<string>();

        var errors = entry.Validate();

        Assert.Contains(errors, e => e.Contains("не отмечен ни один пользователь"));
    }

    [Fact]
    public void SelectedUsers_WithValidUsers_IsValid()
    {
        var entry = serverBase("Зарплата", "zp");
        entry.Audience = BaseAudience.SelectedUsers;
        entry.Users = new List<string> { "ivanov" };

        Assert.Empty(entry.Validate());
    }

    [Fact]
    public void Clone_KeepsAudienceAndUsers()
    {
        var entry = serverBase("Зарплата", "zp");
        entry.Audience = BaseAudience.SelectedUsers;
        entry.Users = new List<string> { "ivanov" };

        var clone = entry.Clone();

        Assert.Equal(BaseAudience.SelectedUsers, clone.Audience);
        Assert.Equal(new[] { "ivanov" }, clone.Users);
        // Копия не должна делить список с оригиналом.
        clone.Users.Add("petrov");
        Assert.Single(entry.Users);
    }

    [Fact]
    public void AudienceDisplay_IsReadable()
    {
        var entry = serverBase("База", "b");
        Assert.Equal("Все пользователи (включая новых)", entry.AudienceDisplay);

        entry.Audience = BaseAudience.NewUsersOnly;
        Assert.Equal("Только новые пользователи", entry.AudienceDisplay);

        entry.Audience = BaseAudience.SelectedUsers;
        Assert.Contains("не выбрано", entry.AudienceDisplay);

        entry.Users = new List<string> { "ivanov", "petrov" };
        Assert.Contains("ivanov", entry.AudienceDisplay);
    }

    [Fact]
    public void Json_RoundTrip_KeepsAudience()
    {
        var config = new AppConfig();
        var entry = serverBase("Зарплата", "zp");
        entry.Audience = BaseAudience.SelectedUsers;
        entry.Users = new List<string> { "ivanov" };
        config.Bases.Add(entry);

        var json = config.ToJson();
        var loaded = AppConfig.FromJson(json);

        var restored = Assert.Single(loaded.Bases);
        Assert.Equal(BaseAudience.SelectedUsers, restored.Audience);
        Assert.Equal(new[] { "ivanov" }, restored.Users);
        // Вычисляемые свойства не должны сериализоваться в файл.
        Assert.DoesNotContain("IsCommon", json);
        Assert.DoesNotContain("AudienceDisplay", json);
    }

    [Fact]
    public void PersonalBase_IsNotWrittenToCommonList()
    {
        // Ключевая проверка: база «только выбранным» не должна попасть в общий файл,
        // иначе её увидели бы все пользователи компьютера.
        var env = FakeEnvironment.CreateStandard(out var fs);
        fs.EnsureDirectory(env.DataDirectory);
        fs.EnsureDirectory(PathUtil.Combine(env.DataDirectory, "1c-lists"));

        var config = new AppConfig { UpdateUserProfiles = false };
        config.Bases.Add(serverBase("Для всех", "all"));
        var personal = serverBase("Только Иванову", "ivanov");
        personal.Audience = BaseAudience.SelectedUsers;
        personal.Users = new List<string> { "admin" };
        config.Bases.Add(personal);

        var service = new ConfigApplyService(fs, env);
        service.Apply(config, dryRun: false);

        var commonPath = config.GetCommonListPath(env);
        Assert.True(fs.FileExists(commonPath), "Общий список должен быть создан");

        var text = System.Text.Encoding.UTF8.GetString(fs.Files[commonPath]);
        Assert.Contains("Для всех", text);
        Assert.DoesNotContain("Только Иванову", text);

        // Персональной базе положен личный список пользователя admin.
        var personalPath = service.GetUserIBasesPath(env.CurrentUserProfile);
        Assert.True(fs.FileExists(personalPath), "Персональная база должна попасть в личный список");
        var personalText = System.Text.Encoding.UTF8.GetString(fs.Files[personalPath]);
        Assert.Contains("Только Иванову", personalText);
    }

    [Fact]
    public void OnlyPersonalBases_DoNotConnectCommonListToMachine()
    {
        // Если все базы персональные, общий 1CEStart.cfg не должен ссылаться
        // на наш общий список: иначе базы стали бы видны всем.
        var env = FakeEnvironment.CreateStandard(out var fs);
        fs.EnsureDirectory(env.DataDirectory);
        fs.EnsureDirectory(PathUtil.Combine(env.DataDirectory, "1c-lists"));

        var config = new AppConfig { UpdateUserProfiles = false };
        var personal = serverBase("Только Иванову", "ivanov");
        personal.Audience = BaseAudience.SelectedUsers;
        personal.Users = new List<string> { "admin" };
        config.Bases.Add(personal);

        var service = new ConfigApplyService(fs, env);
        service.Apply(config, dryRun: false);

        var machineCfg = PathUtil.Combine(env.ProgramData1CStartDirectory, "1CEStart.cfg");
        if (fs.FileExists(machineCfg))
        {
            var text = System.Text.Encoding.Unicode.GetString(fs.Files[machineCfg]);
            Assert.DoesNotContain(config.CommonListFileName, text);
        }
    }
}
