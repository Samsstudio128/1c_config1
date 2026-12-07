using System.Drawing;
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
    [Fact]
    public void UiColors_AreOnlyDefinedInTheme()
    {
        // Фирменные цвета 1С собраны в UI/Theme.cs. Хардкод в окнах обходит тему:
        // перекраска «в 1С» разъезжается, а контраст никто не проверяет.
        var ui = Path.Combine(repoRoot(), "src", "OneCBaseManager", "UI");
        var offenders = Directory
            .EnumerateFiles(ui, "*.cs")
            .Where(f => !f.EndsWith("Theme.cs", StringComparison.OrdinalIgnoreCase))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"Color\.(FromArgb|White|Black|Gray|LightGray)"))
            .Select(Path.GetFileName)
            .ToList();

        Assert.True(offenders.Count == 0,
            "цвета должны задаваться через Theme: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Theme_TextContrastMeetsAa()
    {
        // Решение пользователя: читаемость важнее яркости. Проверяем ключевые пары
        // «текст/фон» по WCAG: мелкий текст должен быть не ниже AA (4.5:1).
        var theme = File.ReadAllText(Path.Combine(repoRoot(), "src", "OneCBaseManager", "UI", "Theme.cs"));

        Assert.True(ContrastOf(theme, "TextOnDark", "AccentDark") >= 4.5, "текст на шапке");
        Assert.True(ContrastOf(theme, "TextOnDark", "Accent") >= 4.5, "белый на главной кнопке");
        Assert.True(ContrastOf(theme, "TextPrimary", "PageBack") >= 4.5, "основной текст на фоне");
        Assert.True(ContrastOf(theme, "TextSecondary", "PageBack") >= 4.5, "вторичный текст на фоне");
        Assert.True(ContrastOf(theme, "TextPrimary", "YellowSoft") >= 4.5, "текст на жёлтой строке");
    }

    /// <summary>Контраст двух цветов темы по WCAG.</summary>
    private static double ContrastOf(string themeSource, string foreground, string background)
    {
        static Color parse(string source, string name)
        {
            // Цвет задаётся либо FromArgb(...), либо именем (Color.White).
            var m = Regex.Match(source, @"\b" + name + @"\s*=\s*Color\.FromArgb\((\d+),\s*(\d+),\s*(\d+)\)");
            if (m.Success)
            {
                return Color.FromArgb(
                    int.Parse(m.Groups[1].Value),
                    int.Parse(m.Groups[2].Value),
                    int.Parse(m.Groups[3].Value));
            }

            var named = Regex.Match(source, @"\b" + name + @"\s*=\s*Color\.(White|Black)\b");
            Assert.True(named.Success, $"в Theme.cs не найден цвет {name}");
            return named.Groups[1].Value == "White" ? Color.White : Color.Black;
        }

        static double luminance(Color c)
        {
            static double channel(int v)
            {
                var x = v / 255.0;
                return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * channel(c.R) + 0.7152 * channel(c.G) + 0.0722 * channel(c.B);
        }

        var a = luminance(parse(themeSource, foreground));
        var b = luminance(parse(themeSource, background));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }
}
