using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace OneCBaseManager.Tests;

/// <summary>
/// Структурные проверки, которые ловят ошибки до компиляции CI
/// (в песочнице без .NET SDK они особенно полезны).
/// </summary>
public class StaticGuardTests
{
    private static string repoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "1CBaseManager.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string read(string relativePath) => File.ReadAllText(Path.Combine(repoRoot(), relativePath));

    [Fact]
    public void Workflow_OnKey_IsNotBooleanTrue()
    {
        var yaml = read(Path.Combine(".github", "workflows", "build.yml"));

        // Классическая ошибка: yaml.safe_dump превращает ключ "on" в true.
        Assert.DoesNotMatch(new Regex(@"^true:\s*$", RegexOptions.Multiline), yaml);
        Assert.Contains("on:", yaml);
    }

    [Fact]
    public void Workflow_ContainsSignAndX86Jobs()
    {
        var yaml = read(Path.Combine(".github", "workflows", "build.yml"));

        Assert.Contains("build-x86", yaml);
        Assert.Contains("Подпись EXE", yaml);
        Assert.Contains("Get-AuthenticodeSignature", yaml);
        // SHA256 должен считаться после подписи: строка Get-FileHash идёт после signtool в шаге подписи.
        var signIndex = yaml.IndexOf("Подпись EXE", StringComparison.Ordinal);
        var hashIndex = yaml.IndexOf("Get-FileHash", signIndex, StringComparison.Ordinal);
        Assert.True(hashIndex > signIndex, "SHA256 должен считаться после подписи");
    }

    [Fact]
    public void Program_HasCheckMode()
    {
        var source = read(Path.Combine("src", "OneCBaseManager", "Program.cs"));

        Assert.Contains("--check", source);
        Assert.Contains("RunPreflight", source);
    }

    [Fact]
    public void MainForm_AppliesPreflightBeforeApply()
    {
        var source = read(Path.Combine("src", "OneCBaseManager", "UI", "MainForm.cs"));
        var applyIndex = source.IndexOf("private void apply(bool dryRun)", StringComparison.Ordinal);
        var preflightIndex = source.IndexOf("if (!runPreflight())", applyIndex, StringComparison.Ordinal);

        Assert.True(applyIndex > 0);
        Assert.True(preflightIndex > applyIndex, "в apply() должна вызываться предпроверка");
    }

    [Fact]
    public void Manifest_IsNotUsed()
    {
        // Кастомный манифест ломал запуск single-file EXE (SxS) — его не должно быть.
        Assert.False(File.Exists(Path.Combine(repoRoot(), "src", "OneCBaseManager", "app.manifest")));
        Assert.DoesNotContain("ApplicationManifest", read(Path.Combine("src", "OneCBaseManager", "OneCBaseManager.csproj")));
    }

    [Fact]
    public void ReleaseTag_ContainsX86AndZipSteps()
    {
        var yaml = read(Path.Combine(".github", "workflows", "build.yml"));
        var releaseTag = yaml.IndexOf("release-tag:", StringComparison.Ordinal);

        Assert.True(releaseTag > 0);
        var tail = yaml.Substring(releaseTag);

        // Регрессия релиза v1.2.0: в release-tag не было подготовки x86-файлов и zip,
        // поэтому в релиз по тегу попадал только x64.
        Assert.Contains("Подготовить x86-файлы", tail);
        Assert.Contains("Собрать zip", tail);
        Assert.Contains("artifacts/1CBaseManager-x86.exe", tail);
        Assert.Contains("artifacts/1CBaseManager-win-x64.zip", tail);
    }

    [Fact]
    public void LatestRelease_DoesNotStealLatestBadge()
    {
        var yaml = read(Path.Combine(".github", "workflows", "build.yml"));
        var latestJob = yaml.IndexOf("release-latest:", StringComparison.Ordinal);
        var tagJob = yaml.IndexOf("release-tag:", StringComparison.Ordinal);

        Assert.True(latestJob > 0 && tagJob > latestJob);
        var latestBlock = yaml.Substring(latestJob, tagJob - latestJob);

        // make_latest: true на rolling-релизе latest перехватывает бейдж Latest,
        // и /releases/latest (авто-обновление) возвращает тег без версии.
        Assert.DoesNotContain("make_latest: true", latestBlock);
        Assert.Contains("make_latest: false", latestBlock);
    }

    [Fact]
    public void VerifyLatestTag_DoesNotDeleteTagAutomatically()
    {
        var yaml = read(Path.Combine(".github", "workflows", "verify-latest-tag.yml"));

        // Удаление тега переводит связанный релиз в черновик (известная ловушка GitHub),
        // поэтому DELETE допускается только в ветке ручного reassign_tag=true.
        var deleteIndex = yaml.IndexOf("git/refs/tags/latest", yaml.IndexOf("REASSIGN", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.True(deleteIndex > 0, "DELETE тега должен быть только после проверки REASSIGN");
        Assert.Contains("reassign_tag", yaml);
    }
}
