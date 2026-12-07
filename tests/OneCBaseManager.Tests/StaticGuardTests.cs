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
}
