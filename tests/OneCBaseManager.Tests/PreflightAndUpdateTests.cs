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

public class UpdateDownloadTests
{
    private const string ReleaseWithAssets = """
        {
          "tag_name": "v1.5.0",
          "html_url": "https://github.com/Samsstudio128/1c_config1/releases/tag/v1.5.0",
          "body": "Исправлено",
          "assets": [
            { "name": "1CBaseManager.exe", "browser_download_url": "https://example/1CBaseManager.exe" },
            { "name": "1CBaseManager-x86.exe", "browser_download_url": "https://example/1CBaseManager-x86.exe" },
            { "name": "1CBaseManager.sha256.txt", "browser_download_url": "https://example/sha.txt" },
            { "name": "1CBaseManager-x86.sha256.txt", "browser_download_url": "https://example/sha-x86.txt" }
          ]
        }
        """;

    [Fact]
    public void ParseRelease_FindsAssetUrls()
    {
        var info = UpdateService.ParseRelease(ReleaseWithAssets, "1.4.0");

        Assert.NotNull(info);
        Assert.Equal("https://example/1CBaseManager.exe", info!.X64AssetUrl);
        Assert.Equal("https://example/1CBaseManager-x86.exe", info.X86AssetUrl);
        Assert.Equal("https://example/sha.txt", info.ChecksumUrl);
    }

    [Fact]
    public void AssetUrlFor_PicksArchitecture()
    {
        var info = UpdateService.ParseRelease(ReleaseWithAssets, "1.4.0")!;

        // 32-битная программа не должна качать 64-битный файл: он просто не запустится.
        Assert.Equal(info.X64AssetUrl, info.AssetUrlFor(is64Bit: true));
        Assert.Equal(info.X86AssetUrl, info.AssetUrlFor(is64Bit: false));
    }

    [Fact]
    public void ParseRelease_WithoutAssets_LeavesUrlsNull()
    {
        // Старые релизы без assets: версия видна, но скачать нечего — только страница релиза.
        var json = """{ "tag_name": "v1.5.0", "html_url": "https://example/rel" }""";
        var info = UpdateService.ParseRelease(json, "1.4.0");

        Assert.NotNull(info);
        Assert.Null(info!.X64AssetUrl);
        Assert.Null(info.AssetUrlFor(is64Bit: true));
    }

    [Fact]
    public void ParseSha256_ExtractsHash()
    {
        const string hash = "A1B2C3D4E5F60718293A4B5C6D7E8F90A1B2C3D4E5F60718293A4B5C6D7E8F90";

        Assert.Equal(hash, UpdateDownloader.parseSha256(hash + "  1CBaseManager.exe"));
        Assert.Equal(hash, UpdateDownloader.parseSha256(hash.ToLowerInvariant() + "  file.exe"));
        Assert.Null(UpdateDownloader.parseSha256("не хеш"));
        Assert.Null(UpdateDownloader.parseSha256(""));
        Assert.Null(UpdateDownloader.parseSha256(null));
    }

    [Fact]
    public async Task Download_VerifiesChecksumAndWritesFile()
    {
        var fs = new FakeFileSystem();
        var payload = new byte[4096];
        Random.Shared.NextBytes(payload);
        var expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));

        var downloader = new UpdateDownloader(
            fs,
            fetchBytes: (_, _) => Task.FromResult<byte[]?>(payload),
            fetchText: (_, _) => Task.FromResult<string?>(expected + "  1CBaseManager.exe"));

        var info = UpdateService.ParseRelease(ReleaseWithAssets, "1.4.0")!;
        var result = await downloader.DownloadAsync(info, is64Bit: true, @"C:\App");

        Assert.True(result.Trusted, "SHA256 совпал — файлу можно доверять");
        Assert.EndsWith("1CBaseManager-1.5.0.exe", result.ExePath);
        Assert.True(fs.FileExists(result.ExePath));
        Assert.Equal(payload, fs.ReadAllBytes(result.ExePath));
    }

    [Fact]
    public async Task Download_ChecksumMismatch_IsNotTrusted()
    {
        var fs = new FakeFileSystem();
        var downloader = new UpdateDownloader(
            fs,
            fetchBytes: (_, _) => Task.FromResult<byte[]?>(new byte[4096]),
            fetchText: (_, _) => Task.FromResult<string?>(new string('0', 64) + "  file.exe"));

        var info = UpdateService.ParseRelease(ReleaseWithAssets, "1.4.0")!;
        var result = await downloader.DownloadAsync(info, is64Bit: true, @"C:\App");

        // Файл скачан, но доверия нет: пользователь должен узнать об этом.
        Assert.False(result.Trusted);
        Assert.True(fs.FileExists(result.ExePath));
    }

    [Fact]
    public async Task Download_TinyFile_IsRejected()
    {
        var fs = new FakeFileSystem();
        var downloader = new UpdateDownloader(fs, fetchBytes: (_, _) => Task.FromResult<byte[]?>(new byte[10]));

        var info = UpdateService.ParseRelease(ReleaseWithAssets, "1.4.0")!;

        // Ответ-заглушка (HTML ошибки) не должна подменять программу.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => downloader.DownloadAsync(info, is64Bit: true, @"C:\App"));
        Assert.Empty(fs.Files);
    }

    [Fact]
    public async Task Download_WithoutAsset_Throws()
    {
        var fs = new FakeFileSystem();
        var downloader = new UpdateDownloader(fs, fetchBytes: (_, _) => Task.FromResult<byte[]?>(null));
        var json = """{ "tag_name": "v1.5.0", "html_url": "https://example/rel" }""";
        var info = UpdateService.ParseRelease(json, "1.4.0")!;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => downloader.DownloadAsync(info, is64Bit: true, @"C:\App"));
    }

    [Fact]
    public void TryApply_ReplacesCurrentExe()
    {
        var fs = new FakeFileSystem();
        fs.WriteAllBytes(@"C:\App\1CBaseManager-1.5.0.exe", new byte[] { 1, 2, 3 });
        fs.WriteAllBytes(@"C:\App\1CBaseManager.exe", new byte[] { 9, 9 });
        var downloader = new UpdateDownloader(fs);

        Assert.True(downloader.TryApply(@"C:\App\1CBaseManager-1.5.0.exe", @"C:\App\1CBaseManager.exe"));
        Assert.Equal(new byte[] { 1, 2, 3 }, fs.ReadAllBytes(@"C:\App\1CBaseManager.exe"));

        downloader.DeleteDownloaded(@"C:\App\1CBaseManager-1.5.0.exe");
        Assert.False(fs.FileExists(@"C:\App\1CBaseManager-1.5.0.exe"));
    }
    [Fact]
    public void ChecksumUrlFor_UsesOwnArchitecture()
    {
        var info = UpdateService.ParseRelease(ReleaseWithAssets, "1.4.0")!;

        // У x64 и x86 файлов разные хеши: сверять x86-файл с x64-суммой нельзя.
        Assert.Equal("https://example/sha.txt", info.ChecksumUrlFor(is64Bit: true));
        Assert.Equal("https://example/sha-x86.txt", info.ChecksumUrlFor(is64Bit: false));
        Assert.Equal("https://example/sha-x86.txt", info.X86ChecksumUrl);
    }

    [Fact]
    public void ParseSha256_HandlesUtf8Bom()
    {
        // PowerShell 5.1 (Out-File -Encoding utf8) пишет BOM. Trim() его не удаляет,
        // и раньше токен получался длиной 65 — проверка хеша проваливалась всегда.
        const string hash = "A1B2C3D4E5F60718293A4B5C6D7E8F90A1B2C3D4E5F60718293A4B5C6D7E8F90";

        Assert.Equal(hash, UpdateDownloader.parseSha256("﻿" + hash + "  1CBaseManager.exe"));
        Assert.Equal(hash, UpdateDownloader.parseSha256("﻿" + hash));
    }

    [Fact]
    public async Task Download_X86_UsesX86Checksum()
    {
        var fs = new FakeFileSystem();
        var payload = new byte[4096];
        Random.Shared.NextBytes(payload);
        var expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
        var requested = new List<string>();

        var downloader = new UpdateDownloader(
            fs,
            fetchBytes: (uri, _) =>
            {
                requested.Add(uri.ToString());
                return Task.FromResult<byte[]?>(payload);
            },
            fetchText: (uri, _) =>
            {
                requested.Add(uri.ToString());
                return Task.FromResult<string?>("﻿" + expected + "  1CBaseManager.exe");
            });

        var info = UpdateService.ParseRelease(ReleaseWithAssets, "1.4.0")!;
        await downloader.DownloadAsync(info, is64Bit: false, @"C:\App");

        // Скачан x86-файл, и контрольная сумма взята тоже x86.
        Assert.Contains("https://example/1CBaseManager-x86.exe", requested);
        Assert.Contains("https://example/sha-x86.txt", requested);
        Assert.DoesNotContain("https://example/sha.txt", requested);
    }
}

public class UpdateCheckResultTests
{
    [Fact]
    public async Task CheckDetailed_SuccessWithoutUpdate_ReportsSucceeded()
    {
        // Версия заведомо старая относительно сборки (0.0.1), поэтому обновления нет,
        // но ответ получен: Succeeded=true, Info=null — «последняя версия», а не «нет сети».
        var json = """
            {
              "tag_name": "v0.0.1",
              "html_url": "https://example/rel",
              "assets": []
            }
            """;
        var service = new UpdateService(fetchJson: (_, _) => Task.FromResult<string?>(json));

        var result = await service.CheckDetailedAsync();

        Assert.True(result.Succeeded);
        Assert.Null(result.Info);
    }

    [Fact]
    public async Task CheckDetailed_NoResponse_ReportsFailure()
    {
        // fetchJson вернул null (нет сети): Succeeded=false, иначе пользователю
        // соврали бы «у вас последняя версия».
        var service = new UpdateService(fetchJson: (_, _) => Task.FromResult<string?>(null));

        var result = await service.CheckDetailedAsync();

        Assert.False(result.Succeeded);
        Assert.Null(result.Info);
    }

    [Fact]
    public async Task CheckDetailed_NewerVersion_ReturnsInfo()
    {
        var json = """
            {
              "tag_name": "v9.9.9",
              "html_url": "https://example/rel",
              "assets": []
            }
            """;
        var service = new UpdateService(fetchJson: (_, _) => Task.FromResult<string?>(json));

        var result = await service.CheckDetailedAsync();

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Info);
        Assert.Equal("9.9.9", result.Info!.SemanticVersion);
    }
}

public class EmbeddedDocsTests
{
    [Fact]
    public void Guide_IsEmbeddedInAssembly()
    {
        // «Инструкция» открывается внутри программы из встроенного ресурса:
        // файла ИНСТРУКЦИЯ.md рядом с одним EXE нет, и раньше кнопка не работала.
        var text = OneCBaseManager.UI.EmbeddedDocs.Text;

        Assert.False(string.IsNullOrWhiteSpace(text));
        Assert.Contains("1С", text);
        Assert.True(text!.Length > 1000, "инструкция подозрительно короткая: " + text.Length);
    }
}
