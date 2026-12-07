using System.Net.Http;
using System.Text.Json;

namespace OneCBaseManager.Services;

/// <summary>Информация о доступном обновлении.</summary>
public sealed record UpdateInfo(string Tag, string SemanticVersion, string Url, string? Notes)
{
    public string Display => $"Доступно обновление {SemanticVersion}";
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
        return new UpdateInfo(tag!, semantic, url!, trim(notes));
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
