using OneCBaseManager.Config;
using OneCBaseManager.Models;
using OneCBaseManager.Services;
using Xunit;

namespace OneCBaseManager.Tests;

public class PreflightServiceTests
{
    private static AppConfig ConfigWith(params InfoBaseEntry[] entries) => new()
    {
        Bases = entries.ToList(),
        UpdateUserProfiles = true,
        ManageCommonFile = true,
    };

    private static InfoBaseEntry ServerBase(string name = "Бухгалтерия", string server = "srv", string @ref = "buh") => new()
    {
        Name = name,
        Mode = ConnectionMode.Server,
        Server = server,
        ServerBaseName = @ref,
    };

    private static PreflightService Service(FakeFileSystem fs, FakeEnvironment env, bool connectivityOk = true) =>
        new(fs, env, _ => Task.FromResult(new BaseCheckResult("база", connectivityOk, connectivityOk ? "ок" : "недоступна")));

    [Fact]
    public async Task ValidConfig_CanApply()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var report = await Service(fs, env).RunAsync(ConfigWith(ServerBase()));

        Assert.True(report.CanApply);
        Assert.False(report.HasErrors);

        // В фейковой ФС нет Program Files\1cv8 — это предупреждение, а не ошибка.
        var platform = Assert.Single(report.Items.Where(i => i.Title == "Платформа 1С"));
        Assert.Equal(CheckSeverity.Warning, platform.Severity);
        Assert.Equal(3, report.ExitCode);
    }

    [Fact]
    public async Task ValidConfig_WithoutWarnings_ExitCodeZero()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        // Создаём «установленную платформу», чтобы убрать единственное предупреждение окружения.
        fs.EnsureDirectory(@"C:\Program Files\1cv8\8.3.27.1786\bin");
        fs.WriteAllBytes(@"C:\Program Files\1cv8\8.3.27.1786\bin\1cv8.exe", new byte[] { 1 });

        var report = await Service(fs, env).RunAsync(ConfigWith(ServerBase()));

        Assert.True(report.CanApply);
        Assert.False(report.HasWarnings);
        Assert.Equal(0, report.ExitCode);
    }

    [Fact]
    public async Task InvalidConfig_HasErrors_AndBlocks()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var report = await Service(fs, env).RunAsync(ConfigWith(new InfoBaseEntry { Name = "Без сервера", Mode = ConnectionMode.Server }));

        Assert.False(report.CanApply);
        Assert.True(report.HasErrors);
        Assert.Equal(1, report.ExitCode);
    }

    [Fact]
    public async Task DuplicateConnect_IsWarningNotError()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var report = await Service(fs, env).RunAsync(ConfigWith(
            ServerBase("Бухгалтерия (рабочая)"),
            ServerBase("Бухгалтерия (копия)")));

        Assert.True(report.CanApply);
        Assert.Contains(report.Items, i => i.Title == "Дубли подключения" && i.Severity == CheckSeverity.Warning);
        Assert.Equal(3, report.ExitCode);
    }

    [Fact]
    public async Task UnavailableBase_IsWarning()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var report = await Service(fs, env, connectivityOk: false).RunAsync(ConfigWith(ServerBase()));

        Assert.True(report.CanApply);
        Assert.Contains(report.Items, i => i.Title.StartsWith("Доступность") && i.Severity == CheckSeverity.Warning);
    }

    [Fact]
    public async Task ConnectivityDisabled_SkipsNetworkChecks()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var report = await Service(fs, env).RunAsync(ConfigWith(ServerBase()), new PreflightOptions { CheckConnectivity = false });

        Assert.Contains(report.Items, i => i.Title == "Доступность баз" && i.Severity == CheckSeverity.Ok);
    }

    [Fact]
    public async Task NoWriteAccess_IsError()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        var service = new PreflightService(new ThrowingFileSystem(fs), env, _ => Task.FromResult(new BaseCheckResult("b", true, "ok")));

        var report = await service.RunAsync(ConfigWith(ServerBase()));

        Assert.Contains(report.Items, i => i.Title == "Каталог данных" && i.Severity == CheckSeverity.Error);
        Assert.False(report.CanApply);
    }

    [Fact]
    public async Task NotElevated_IsWarning()
    {
        var env = FakeEnvironment.CreateStandard(out var fs);
        env.IsElevated = false;

        var report = await Service(fs, env).RunAsync(ConfigWith(ServerBase()));

        Assert.Contains(report.Items, i => i.Title == "Права администратора" && i.Severity == CheckSeverity.Warning);
        Assert.True(report.CanApply);
    }

    /// <summary>ФС, которая не даёт писать — имитация запуска без администратора.</summary>
    private sealed class ThrowingFileSystem : IFileSystem
    {
        private readonly FakeFileSystem inner;

        public ThrowingFileSystem(FakeFileSystem inner) => this.inner = inner;

        public bool FileExists(string path) => inner.FileExists(path);
        public bool DirectoryExists(string path) => inner.DirectoryExists(path);
        public byte[] ReadAllBytes(string path) => inner.ReadAllBytes(path);
        public void WriteAllBytes(string path, byte[] bytes) =>
            throw new UnauthorizedAccessException("Доступ запрещён (тест)");
        public void CreateDirectory(string path) => inner.CreateDirectory(path);
        public void CopyFile(string s, string d, bool o) => inner.CopyFile(s, d, o);
        public void DeleteFile(string path) => inner.DeleteFile(path);
        public DateTime GetLastWriteTimeUtc(string path) => inner.GetLastWriteTimeUtc(path);
        public void SetLastWriteTimeUtc(string path, DateTime value) => inner.SetLastWriteTimeUtc(path, value);
        public IEnumerable<string> EnumerateDirectories(string path) => inner.EnumerateDirectories(path);
        public IEnumerable<string> EnumerateFiles(string path) => inner.EnumerateFiles(path);
    }
}

public class UpdateServiceTests
{
    private const string ReleaseJson = """
        {
          "tag_name": "v1.1.0",
          "name": "Менеджер баз 1С v1.1.0",
          "html_url": "https://github.com/Samsstudio128/1c_config1/releases/tag/v1.1.0",
          "body": "Добавлен импорт баз",
          "draft": false,
          "prerelease": false
        }
        """;

    [Theory]
    [InlineData("1.0.0", "1.1.0", -1)] // 1.0.0 старше 1.1.0
    [InlineData("1.1.0", "1.1.0", 0)]
    [InlineData("1.2.0", "1.1.9", 1)]
    [InlineData("1.0.0", "1.0.10", -1)]
    [InlineData("2.0.0", "1.99.99", 1)]
    [InlineData("1.0.0", "v1.1.0", -1)]
    [InlineData("1.0.0+42", "1.0.0", 0)]
    public void CompareVersions_Works(string left, string right, int expectedSign)
    {
        Assert.Equal(expectedSign, Math.Sign(UpdateService.CompareVersions(left, right)));
    }

    [Fact]
    public void ParseRelease_NewerVersion_ReturnsUpdate()
    {
        var info = UpdateService.ParseRelease(ReleaseJson, "1.0.0");

        Assert.NotNull(info);
        Assert.Equal("1.1.0", info!.SemanticVersion);
        Assert.Equal("v1.1.0", info.Tag);
        Assert.Contains("Добавлен импорт", info.Notes);
    }

    [Fact]
    public void ParseRelease_SameVersion_ReturnsNull()
    {
        Assert.Null(UpdateService.ParseRelease(ReleaseJson, "1.1.0"));
        Assert.Null(UpdateService.ParseRelease(ReleaseJson, "1.1.0+42"));
    }

    [Fact]
    public void ParseRelease_OlderInstalled_ReturnsNull()
    {
        Assert.Null(UpdateService.ParseRelease(ReleaseJson, "1.5.0"));
    }

    [Fact]
    public void ParseRelease_BrokenJson_ReturnsNull()
    {
        Assert.Null(UpdateService.ParseRelease("{ это не json", "1.0.0"));
        Assert.Null(UpdateService.ParseRelease("<html>ошибка прокси</html>", "1.0.0"));
        Assert.Null(UpdateService.ParseRelease(null, "1.0.0"));
        Assert.Null(UpdateService.ParseRelease("{}", "1.0.0"));
    }

    [Fact]
    public async Task CheckAsync_NetworkError_ReturnsNull()
    {
        var service = new UpdateService((_, _) => throw new HttpRequestException("нет сети"));
        Assert.Null(await service.CheckAsync());
    }

    [Fact]
    public void ParseRelease_UntaggedLatestRelease_ReturnsNull()
    {
        // Регрессия: rolling-релиз с тегом «latest» (без версии) оказывался первым
        // в /releases/latest, ToSemantic давал 0.0.0, и авто-обновление переставало
        // предлагать новые версии вообще.
        const string json = """
        {
          "tag_name": "latest",
          "name": "Последняя сборка (latest)",
          "html_url": "https://github.com/Samsstudio128/1c_config1/releases/tag/latest",
          "body": "Автоматическая сборка",
          "draft": false,
          "prerelease": false
        }
        """;

        Assert.Null(UpdateService.ParseRelease(json, "1.0.0"));
        Assert.Null(UpdateService.ParseRelease(json, "1.2.0"));
    }

    [Fact]
    public async Task CheckAsync_UsesFetchResult()
    {
        // Версия релиза в фикстуре заведомо выше любой реальной версии сборки:
        // тест не должен зависеть от версии, с которой собран EXE (на теге v1.2.0 «1.1.0» уже не новее).
        var json = ReleaseJson.Replace("v1.1.0", "v99.0.0").Replace("Менеджер баз 1С v1.1.0", "Менеджер баз 1С v99.0.0");
        var service = new UpdateService((uri, _) =>
        {
            Assert.Contains("Samsstudio128/1c_config1", uri.ToString());
            return Task.FromResult<string?>(json);
        });
        var info = await service.CheckAsync();
        Assert.NotNull(info);
        Assert.Equal("99.0.0", info!.SemanticVersion);
    }
}
