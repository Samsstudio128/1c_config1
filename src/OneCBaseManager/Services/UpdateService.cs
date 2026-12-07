using System.Net.Http;
using System.Text.Json;

namespace OneCBaseManager.Services;

/// <summary>Результат проверки обновлений.</summary>
/// <param name="Info">Найденное обновление; null — нет новее или проверка не удалась.</param>
/// <param name="Succeeded">Удалось ли получить ответ от GitHub (отличает «нет обновлений» от «нет сети»).</param>
public sealed record UpdateCheckResult(UpdateInfo? Info, bool Succeeded);

/// <summary>Информация о доступном обновлении.</summary>
/// <param name="Tag">Тег релиза («v1.4.2»).</param>
/// <param name="SemanticVersion">Версия без префикса («1.4.2»).</param>
/// <param name="Url">Страница релиза на GitHub.</param>
/// <param name="Notes">Описание изменений.</param>
/// <param name="X64AssetUrl">Прямая ссылка на 1CBaseManager.exe (x64).</param>
/// <param name="X86AssetUrl">Прямая ссылка на 1CBaseManager-x86.exe.</param>
/// <param name="ChecksumUrl">Ссылка на 1CBaseManager.sha256.txt (контрольная сумма x64).</param>
/// <param name="X86ChecksumUrl">Ссылка на 1CBaseManager-x86.sha256.txt.</param>
public sealed record UpdateInfo(
    string Tag,
    string SemanticVersion,
    string Url,
    string? Notes,
    string? X64AssetUrl = null,
    string? X86AssetUrl = null,
    string? ChecksumUrl = null,
    string? X86ChecksumUrl = null)
{
    public string Display => $"Доступно обновление {SemanticVersion}";

    /// <summary>Ссылка на файл нужной разрядности: 64-битная программа берёт x64, 32-битная — x86.</summary>
    public string? AssetUrlFor(bool is64Bit) => is64Bit ? X64AssetUrl : X86AssetUrl;

    /// <summary>
    /// Контрольная сумма ИМЕННО своего файла. У x64 и x86 разные exe, значит и разные
    /// хеши: сверка x86-файла с x64-хешем всегда проваливалась бы.
    /// </summary>
    public string? ChecksumUrlFor(bool is64Bit) => is64Bit ? ChecksumUrl : X86ChecksumUrl;
}

/// <summary>
/// Проверка обновлений по GitHub Releases (публичный репозиторий, без токена).
/// Сравнивает текущую версию с последним релизом; сетевые ошибки не считаются ошибкой программы.
/// </summary>
public sealed class UpdateService
{
    public const string DefaultRepository = "Samsstudio128/1c_config1";

    private static readonly HttpClient HttpClient = createClient();

    private readonly Func<Uri, CancellationToken, Task<string?>> fetchJson;
    private readonly string repository;

    public UpdateService(
        Func<Uri, CancellationToken, Task<string?>>? fetchJson = null,
        string? repository = null)
    {
        this.fetchJson = fetchJson ?? fetchDefault;
        this.repository = string.IsNullOrWhiteSpace(repository) ? DefaultRepository : repository.Trim();
    }

    /// <summary>
    /// Результат проверки для ручного запуска: позволяет отличить «обновлений нет»
    /// от «проверить не удалось», чтобы показать пользователю правдивое сообщение.
    /// </summary>
    public async Task<UpdateCheckResult> CheckDetailedAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var uri = new Uri($"https://api.github.com/repos/{repository}/releases/latest");
            var json = await fetchJson(uri, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
            {
                return new UpdateCheckResult(null, false);
            }

            return new UpdateCheckResult(ParseRelease(json, AppVersion.Display, repository), true);
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult(null, false);
        }
        catch
        {
            return new UpdateCheckResult(null, false);
        }
    }

    /// <summary>Проверяет последний релиз. Возвращает null, если обновлений нет или проверить не удалось.</summary>
    public async Task<UpdateInfo?> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var uri = new Uri($"https://api.github.com/repos/{repository}/releases/latest");
            var json = await fetchJson(uri, cancellationToken).ConfigureAwait(false);
            return ParseRelease(json, AppVersion.Display, repository);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            // Нет сети, лимит GitHub, корпоративный прокси — просто не показываем обновление.
            return null;
        }
    }

    /// <summary>Разбирает JSON релиза GitHub и сравнивает версии. null — обновление не нужно.</summary>
    public static UpdateInfo? ParseRelease(string? json, string currentVersion, string? repository = null)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            // Битый ответ (ошибка прокси, HTML вместо JSON) — просто нет обновления.
            return null;
        }

        using (document)
        {
            return parseReleaseDocument(document.RootElement, currentVersion, repository);
        }
    }

    private static UpdateInfo? parseReleaseDocument(JsonElement root, string currentVersion, string? repository)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var tag = readString(root, "tag_name");
        if (string.IsNullOrWhiteSpace(tag))
        {
            return null;
        }

        var semantic = AppVersion.ToSemantic(tag);
        if (semantic == "0.0.0")
        {
            // Тег без версии (например, rolling-релиз «latest»): он оказался первым в
            // /releases/latest — значит, версионированный релиз новее нас не существует.
            // Без этой проверки любой такой релиз навсегда скрывал бы обновления.
            return null;
        }

        // Текущая версия может прийти как «1CBaseManager 1.0.0’ или «1.0.0+42» — нормализуем.
        var installed = AppVersion.ToSemantic(currentVersion);
        if (CompareVersions(semantic, installed) <= 0)
        {
            return null;
        }

        var url = readString(root, "html_url");
        if (string.IsNullOrWhiteSpace(url))
        {
            url = $"https://github.com/{repository ?? DefaultRepository}/releases";
        }

        var notes = readString(root, "body");
        var (x64, x86, checksum, x86Checksum) = readAssets(root);
        return new UpdateInfo(tag!, semantic, url!, trim(notes), x64, x86, checksum, x86Checksum);
    }

    /// <summary>Сравнивает версии вида «1.2.3» (префикс v и суффикс +build отбрасываются).</summary>
    public static int CompareVersions(string left, string right)
    {
        var a = parse(left);
        var b = parse(right);
        var length = Math.Max(a.Length, b.Length);
        for (var i = 0; i < length; i++)
        {
            var x = i < a.Length ? a[i] : 0;
            var y = i < b.Length ? b[i] : 0;
            if (x != y)
            {
                return x.CompareTo(y);
            }
        }

        return 0;

        static int[] parse(string version)
        {
            var semantic = AppVersion.ToSemantic(version);
            return semantic.Split('.').Select(part => int.TryParse(part, out var value) ? value : 0).ToArray();
        }
    }

    /// <summary>Версия новее текущей?</summary>
    public static bool IsNewer(string candidateVersion, string currentVersion) =>
        CompareVersions(candidateVersion, currentVersion) > 0;

    private static async Task<string?> fetchDefault(Uri uri, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("1CBaseManager/" + AppVersion.Semantic);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        using var response = await HttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private static HttpClient createClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        return client;
    }

    /// <summary>
    /// Достаёт прямые ссылки на файлы релиза. Имена совпадают с тем, что публикует CI,
    /// поэтому сравнение без учёта регистра и с поиском по имени файла в конце пути.
    /// </summary>
    private static (string? X64, string? X86, string? Checksum, string? X86Checksum) readAssets(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return (null, null, null, null);
        }

        string? x64 = null, x86 = null, checksum = null, x86Checksum = null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = readString(asset, "name");
            var url = readString(asset, "browser_download_url");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            if (name!.Equals("1CBaseManager.exe", StringComparison.OrdinalIgnoreCase))
            {
                x64 = url;
            }
            else if (name.Equals("1CBaseManager-x86.exe", StringComparison.OrdinalIgnoreCase))
            {
                x86 = url;
            }
            else if (name.Equals("1CBaseManager.sha256.txt", StringComparison.OrdinalIgnoreCase))
            {
                checksum = url;
            }
            else if (name.Equals("1CBaseManager-x86.sha256.txt", StringComparison.OrdinalIgnoreCase))
            {
                x86Checksum = url;
            }
        }

        return (x64, x86, checksum, x86Checksum);
    }

    private static string? readString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return value.GetString();
    }

    private static string? trim(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var normalized = text.Trim();
        return normalized.Length > 1500 ? normalized[..1500] + "…" : normalized;
    }
}
